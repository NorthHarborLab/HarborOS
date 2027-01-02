using System.Globalization;
using System.Net.Sockets;
using MistyBerry.AppSdk;

namespace MistyBerry.Network.Server;

/// <summary>
/// 编排宿主机物理网卡配置, 30 秒防失联回滚, WireGuard 加密私库持久化, 热同步与客户端配置导出的核心协调服务
/// </summary>
internal sealed class NetworkCoordinator
{
    /// <summary>
    /// 认为 WireGuard 对端处于活跃在线状态的最近握手时间窗口上限 (180 秒)
    /// </summary>
    private const long PeerOnlineHandshakeThresholdSec = 180;

    /// <summary>
    /// Hub 模式自动分配监听端口时的起始端口号
    /// </summary>
    private const int DefaultWireGuardStartPort = 51820;

    /// <summary>
    /// 受保护的管理监听端口集合
    /// </summary>
    private static readonly int[] DefaultManagementPorts = [22, 81, 82, 83];

    /// <summary>
    /// 串行化网络变更, 私库写入与开机恢复的互斥信号量
    /// </summary>
    private readonly SemaphoreSlim _mutationGate;

    /// <summary>
    /// MistyBerry.Sqlite 私库仓库
    /// </summary>
    private readonly NetworkStore _store;

    /// <summary>
    /// SecretVault 托管根密钥的 AES-256-GCM 信封加密器
    /// </summary>
    private readonly EnvelopeVault _vault;

    /// <summary>
    /// 内核 /sdk/v1/host/net/* 套接字客户端
    /// </summary>
    private readonly KernelNetGatewayClient _netGateway;

    /// <summary>
    /// 内核通用 SDK 客户端 (用于写入防篡改审计记录)
    /// </summary>
    private readonly IMistyBerryKernelSdkClient _sdk;

    /// <summary>
    /// 初始化宿主机网卡与 WireGuard 核心协调服务
    /// </summary>
    /// <param name="mutationGate">全局变更互斥锁</param>
    /// <param name="store">私库持久化仓库</param>
    /// <param name="vault">信封加密器</param>
    /// <param name="netGateway">内核网络受控网关客户端</param>
    /// <param name="sdk">内核通用 SDK 客户端</param>
    public NetworkCoordinator(
        SemaphoreSlim mutationGate,
        NetworkStore store,
        EnvelopeVault vault,
        KernelNetGatewayClient netGateway,
        IMistyBerryKernelSdkClient sdk)
    {
        _mutationGate = mutationGate;
        _store = store;
        _vault = vault;
        _netGateway = netGateway;
        _sdk = sdk;
    }

    /// <summary>
    /// 采样实时宿主机网络快照并与私库 WireGuard 档案融合为完整前端总览响应 (绝不含任何私钥或预共享密钥明文)
    /// </summary>
    /// <param name="caller">当前已认证调用方身份</param>
    /// <param name="english">是否偏好英文错误消息</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完整宿主机网络与 WireGuard 组网总览</returns>
    public async Task<NetworkOverviewResponse> GetOverviewAsync(
        MistyBerryCallerIdentity caller,
        bool english,
        CancellationToken ct)
    {
        KernelHostNetSnapshot snapshot;
        bool connected;
        try
        {
            (snapshot, connected) = await _netGateway.GetSnapshotAsync(caller, english, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or SocketException or IOException or NetworkError { Status: >= 500 })
        {
            snapshot = new KernelHostNetSnapshot([], [], [], "unmanaged", [], null);
            connected = false;
        }

        return await BuildOverviewFromSnapshotAsync(snapshot, connected, caller, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 核验管理员与短时 Sudo 提权后应用宿主机物理网卡持久化配置并返回最新总览
    /// </summary>
    /// <param name="interfaceName">目标物理网卡名</param>
    /// <param name="input">网卡变更参数</param>
    /// <param name="caller">当前调用方身份</param>
    /// <param name="english">是否偏好英文消息</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>应用后的最新网络总览</returns>
    public async Task<NetworkOverviewResponse> ApplyNicAsync(
        string interfaceName,
        NicApplyInput input,
        MistyBerryCallerIdentity caller,
        bool english,
        CancellationToken ct)
    {
        await RequireElevatedAdminAsync(caller, "network.nic.apply", interfaceName, ct).ConfigureAwait(false);
        var cleanName = WireGuardCryptoAndIpam.ValidateHostInterfaceName(interfaceName, allowLoopback: false);

        if (input.Mtu is { } mtu && (mtu < 576 || mtu > 9216))
        {
            throw NetworkError.Invalid(
                "invalid_mtu",
                "物理网卡 MTU 必须在 576 到 9216 之间",
                "Physical NIC MTU must be between 576 and 9216");
        }

        var ipv4Mode = NormalizeChoice(input.Ipv4Mode, ["dhcp", "static"], "dhcp", "invalid_ipv4_mode", "IPv4 模式仅支持 dhcp 或 static", "IPv4 mode must be 'dhcp' or 'static'");
        var ipv6Mode = NormalizeChoice(input.Ipv6Mode, ["auto", "static", "disabled"], "auto", "invalid_ipv6_mode", "IPv6 模式仅支持 auto, static 或 disabled", "IPv6 mode must be 'auto', 'static' or 'disabled'");

        var staticIpv4 = (input.StaticIpv4Cidrs ?? [])
            .Where(static s => !string.IsNullOrWhiteSpace(s))
            .Select(static s => WireGuardCryptoAndIpam.NormalizeCidr(s, allowSingleHostWithoutSlash: false, AddressFamily.InterNetwork))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (ipv4Mode == "static" && input.IsUp && staticIpv4.Length == 0)
        {
            throw NetworkError.Invalid(
                "static_ipv4_required",
                "静态 IPv4 模式必须至少填写一个 IPv4 CIDR 地址",
                "Static IPv4 mode requires at least one IPv4 CIDR address");
        }

        var gatewayIpv4 = string.IsNullOrWhiteSpace(input.GatewayIpv4)
            ? null
            : WireGuardCryptoAndIpam.NormalizeIpAddress(input.GatewayIpv4, AddressFamily.InterNetwork);

        var staticIpv6 = (input.StaticIpv6Cidrs ?? [])
            .Where(static s => !string.IsNullOrWhiteSpace(s))
            .Select(static s => WireGuardCryptoAndIpam.NormalizeCidr(s, allowSingleHostWithoutSlash: false, AddressFamily.InterNetworkV6))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (ipv6Mode == "static" && input.IsUp && staticIpv6.Length == 0)
        {
            throw NetworkError.Invalid(
                "static_ipv6_required",
                "静态 IPv6 模式必须至少填写一个 IPv6 CIDR 地址",
                "Static IPv6 mode requires at least one IPv6 CIDR address");
        }

        var gatewayIpv6 = string.IsNullOrWhiteSpace(input.GatewayIpv6)
            ? null
            : WireGuardCryptoAndIpam.NormalizeIpAddress(input.GatewayIpv6, AddressFamily.InterNetworkV6);

        var dnsServers = (input.DnsServers ?? [])
            .Where(static s => !string.IsNullOrWhiteSpace(s))
            .Select(static s => WireGuardCryptoAndIpam.NormalizeIpAddress(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var requireConfirm = input.RequireConfirm ?? true;
        var sdkReq = new KernelHostNetNicApplyRequest(
            InterfaceName: cleanName,
            IsUp: input.IsUp,
            Mtu: input.Mtu,
            Ipv4Mode: ipv4Mode,
            StaticIpv4Cidrs: staticIpv4,
            GatewayIpv4: ipv4Mode == "static" ? gatewayIpv4 : null,
            Ipv6Mode: ipv6Mode,
            StaticIpv6Cidrs: staticIpv6,
            GatewayIpv6: ipv6Mode == "static" ? gatewayIpv6 : null,
            DnsServers: dnsServers,
            ClientIp: null,
            ManagementPorts: DefaultManagementPorts,
            RequireConfirm: requireConfirm);

        await _mutationGate.WaitAsync(ct).ConfigureAwait(false);
        var outcome = "failed";
        try
        {
            var result = await _netGateway.ApplyNicAsync(sdkReq, caller, english, ct).ConfigureAwait(false);
            outcome = "success";
            return await BuildOverviewFromApplyResultAsync(result, caller, english, ct).ConfigureAwait(false);
        }
        finally
        {
            _mutationGate.Release();
            await TryWriteAuditAsync(caller, "network.nic.apply", cleanName, outcome, $"ipv4={ipv4Mode},up={input.IsUp}").ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 确认保留处于 30 秒倒计时内的网络配置变更
    /// </summary>
    /// <param name="input">回滚确认令牌输入</param>
    /// <param name="caller">当前调用方身份</param>
    /// <param name="english">是否偏好英文消息</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>解除倒计时后的最新总览</returns>
    public async Task<NetworkOverviewResponse> ConfirmRollbackAsync(
        RollbackTokenInput? input,
        MistyBerryCallerIdentity caller,
        bool english,
        CancellationToken ct)
    {
        if (!caller.IsAdmin)
        {
            await TryWriteAuditAsync(caller, "network.rollback.confirm", "rollback", "denied", "not_admin").ConfigureAwait(false);
            throw NetworkError.AdminRequired();
        }

        var payload = new RollbackTokenInput(input?.RollbackToken?.Trim());
        await _mutationGate.WaitAsync(ct).ConfigureAwait(false);
        var outcome = "failed";
        try
        {
            var result = await _netGateway.ConfirmRollbackAsync(payload, caller, english, ct).ConfigureAwait(false);
            outcome = "success";
            return await BuildOverviewFromApplyResultAsync(result, caller, english, ct).ConfigureAwait(false);
        }
        finally
        {
            _mutationGate.Release();
            await TryWriteAuditAsync(caller, "network.rollback.confirm", "rollback", outcome, "").ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 立即回滚恢复处于 30 秒确认窗口内的网络配置变更
    /// </summary>
    /// <param name="input">可选回滚令牌输入</param>
    /// <param name="caller">当前调用方身份</param>
    /// <param name="english">是否偏好英文消息</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>回滚恢复后的最新总览</returns>
    public async Task<NetworkOverviewResponse> RevertRollbackAsync(
        RollbackTokenInput? input,
        MistyBerryCallerIdentity caller,
        bool english,
        CancellationToken ct)
    {
        if (!caller.IsAdmin)
        {
            await TryWriteAuditAsync(caller, "network.rollback.revert", "rollback", "denied", "not_admin").ConfigureAwait(false);
            throw NetworkError.AdminRequired();
        }

        var payload = new RollbackTokenInput(input?.RollbackToken?.Trim());
        await _mutationGate.WaitAsync(ct).ConfigureAwait(false);
        var outcome = "failed";
        try
        {
            var result = await _netGateway.RevertRollbackAsync(payload, caller, english, ct).ConfigureAwait(false);
            outcome = "success";
            return await BuildOverviewFromApplyResultAsync(result, caller, english, ct).ConfigureAwait(false);
        }
        finally
        {
            _mutationGate.Release();
            await TryWriteAuditAsync(caller, "network.rollback.revert", "rollback", outcome, "").ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 创建并加密持久化新的 WireGuard 虚拟网卡, 当 enabled 为 true 时立即在宿主机拉起
    /// </summary>
    /// <param name="input">新建接口输入参数</param>
    /// <param name="caller">已认证调用方身份</param>
    /// <param name="english">是否偏好英文消息</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>创建完成后的最新网络总览</returns>
    public async Task<NetworkOverviewResponse> CreateWireGuardInterfaceAsync(
        WireGuardInterfaceInput input,
        MistyBerryCallerIdentity caller,
        bool english,
        CancellationToken ct)
    {
        await RequireElevatedAdminAsync(caller, "network.wg.create", input.InterfaceName ?? "wg", ct).ConfigureAwait(false);
        var interfaceName = WireGuardCryptoAndIpam.ValidateWireGuardInterfaceName(input.InterfaceName);
        var mode = NormalizeChoice(input.Mode, ["hub", "site-to-site", "client"], "hub", "invalid_wg_mode", "组网模式仅支持 hub, site-to-site 或 client", "WireGuard mode must be 'hub', 'site-to-site' or 'client'");
        var displayName = NormalizeDisplayName(input.DisplayName, interfaceName);
        var enabled = input.Enabled ?? true;

        ValidateOptionalWireGuardMtu(input.Mtu);
        ValidateOptionalPort(input.ListenPort, "invalid_listen_port", "WireGuard 监听端口必须在 1 到 65535 之间", "WireGuard listen port must be between 1 and 65535");
        var (tableMode, customTable) = NormalizeTablePolicy(input.TableMode, input.CustomTable);
        var dnsServers = NormalizeIpArray(input.DnsServers);
        var publicEndpoint = WireGuardCryptoAndIpam.NormalizeEndpoint(input.PublicEndpoint, allowHostWithoutPort: true);
        var natOutInterface = string.IsNullOrWhiteSpace(input.NatOutInterface)
            ? null
            : WireGuardCryptoAndIpam.ValidateHostInterfaceName(input.NatOutInterface, allowLoopback: false);

        string[] addresses;
        string? clientPoolCidr;
        if (mode == "hub")
        {
            var (hubAddrs, hubPool) = WireGuardCryptoAndIpam.ResolveHubNetwork(input.Addresses, input.ClientPoolCidr);
            addresses = hubAddrs;
            clientPoolCidr = hubPool;
        }
        else
        {
            addresses = NormalizeCidrArray(input.Addresses, required: true);
            clientPoolCidr = string.IsNullOrWhiteSpace(input.ClientPoolCidr)
                ? null
                : WireGuardCryptoAndIpam.NormalizeCidr(input.ClientPoolCidr, allowSingleHostWithoutSlash: false, AddressFamily.InterNetwork);
        }

        await _mutationGate.WaitAsync(ct).ConfigureAwait(false);
        var outcome = "failed";
        try
        {
            if (await _store.GetInterfaceByNameAsync(interfaceName, ct).ConfigureAwait(false) is not null)
            {
                throw NetworkError.Conflict(
                    "interface_exists",
                    $"WireGuard 接口 '{interfaceName}' 已存在",
                    $"WireGuard interface '{interfaceName}' already exists");
            }

            var listenPort = input.ListenPort;
            if (!listenPort.HasValue && mode == "hub")
            {
                listenPort = await PickNextAvailableListenPortAsync(ct).ConfigureAwait(false);
            }

            var keyPair = await _netGateway.KeygenAsync(
                string.IsNullOrWhiteSpace(input.PrivateKey) ? null : input.PrivateKey.Trim(),
                caller,
                english,
                ct).ConfigureAwait(false);

            var id = Guid.NewGuid().ToString("N");
            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var encryptedPriv = await _vault.EncryptAsync(keyPair.PrivateKey, BuildInterfaceKeyAad(id), ct).ConfigureAwait(false);

            var record = new StoredWireGuardInterface(
                Id: id,
                InterfaceName: interfaceName,
                DisplayName: displayName,
                Mode: mode,
                Enabled: enabled,
                ListenPort: listenPort,
                Addresses: addresses,
                ClientPoolCidr: clientPoolCidr,
                Mtu: input.Mtu,
                DnsServers: dnsServers,
                PublicEndpoint: publicEndpoint,
                EnableNatMasquerade: input.EnableNatMasquerade ?? false,
                NatOutInterface: natOutInterface,
                AllowLanForwarding: input.AllowLanForwarding ?? false,
                TableMode: tableMode,
                CustomTable: customTable,
                PublicKey: keyPair.PublicKey,
                EncryptedPrivateKey: encryptedPriv,
                Version: 1,
                CreatedAtMs: nowMs,
                UpdatedAtMs: nowMs,
                Peers: []);

            await _store.InsertInterfaceWithPeersAsync(record, ct).ConfigureAwait(false);

            KernelHostNetApplyResult? applyResult = null;
            if (enabled)
            {
                try
                {
                    var applyReq = await BuildKernelApplyRequestAsync(record, keyPair.PrivateKey, input.RequireConfirm ?? false, ct).ConfigureAwait(false);
                    applyResult = await _netGateway.ApplyWireGuardAsync(applyReq, caller, english, ct).ConfigureAwait(false);
                }
                catch
                {
                    await _store.DeleteInterfaceAsync(id, expectedVersion: null, CancellationToken.None).ConfigureAwait(false);
                    throw;
                }
            }

            outcome = "success";
            return applyResult is not null
                ? await BuildOverviewFromApplyResultAsync(applyResult, caller, english, ct).ConfigureAwait(false)
                : await GetOverviewAsync(caller, english, ct).ConfigureAwait(false);
        }
        finally
        {
            _mutationGate.Release();
            await TryWriteAuditAsync(caller, "network.wg.create", interfaceName, outcome, $"mode={mode},enabled={enabled}").ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 校验乐观锁版本并更新 WireGuard 虚拟网卡配置, 若处于启用状态则立即热同步至宿主机内核
    /// </summary>
    /// <param name="id">接口档案唯一标识</param>
    /// <param name="input">更新参数</param>
    /// <param name="caller">已认证调用方身份</param>
    /// <param name="english">是否偏好英文消息</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>更新后的最新网络总览</returns>
    public async Task<NetworkOverviewResponse> UpdateWireGuardInterfaceAsync(
        string id,
        WireGuardInterfaceInput input,
        MistyBerryCallerIdentity caller,
        bool english,
        CancellationToken ct)
    {
        await RequireElevatedAdminAsync(caller, "network.wg.update", id, ct).ConfigureAwait(false);
        await _mutationGate.WaitAsync(ct).ConfigureAwait(false);
        var outcome = "failed";
        var auditTarget = id;
        try
        {
            var existing = await _store.GetInterfaceByIdAsync(id, ct).ConfigureAwait(false)
                ?? throw NetworkError.NotFound("未找到目标 WireGuard 虚拟网卡", "WireGuard interface was not found");
            auditTarget = existing.InterfaceName;

            if (input.Version.HasValue && input.Version.Value != existing.Version)
            {
                throw NetworkError.Conflict(
                    "version_conflict",
                    "该 WireGuard 接口已被其他会话修改, 请刷新后重试",
                    "WireGuard interface version changed; refresh and retry");
            }

            var interfaceName = string.IsNullOrWhiteSpace(input.InterfaceName)
                ? existing.InterfaceName
                : WireGuardCryptoAndIpam.ValidateWireGuardInterfaceName(input.InterfaceName);

            var mode = string.IsNullOrWhiteSpace(input.Mode)
                ? existing.Mode
                : NormalizeChoice(input.Mode, ["hub", "site-to-site", "client"], existing.Mode, "invalid_wg_mode", "组网模式仅支持 hub, site-to-site 或 client", "WireGuard mode must be 'hub', 'site-to-site' or 'client'");

            var displayName = input.DisplayName is not null
                ? NormalizeDisplayName(input.DisplayName, interfaceName)
                : existing.DisplayName;

            var enabled = input.Enabled ?? existing.Enabled;
            var mtu = input.Mtu ?? existing.Mtu;
            ValidateOptionalWireGuardMtu(mtu);

            var listenPort = input.ListenPort ?? existing.ListenPort;
            ValidateOptionalPort(listenPort, "invalid_listen_port", "WireGuard 监听端口必须在 1 到 65535 之间", "WireGuard listen port must be between 1 and 65535");

            var (tableMode, customTable) = NormalizeTablePolicy(
                input.TableMode ?? existing.TableMode,
                input.TableMode is not null ? input.CustomTable : (input.CustomTable ?? existing.CustomTable));

            var dnsServers = input.DnsServers is not null
                ? NormalizeIpArray(input.DnsServers)
                : existing.DnsServers;

            var publicEndpoint = input.PublicEndpoint is not null
                ? WireGuardCryptoAndIpam.NormalizeEndpoint(input.PublicEndpoint, allowHostWithoutPort: true)
                : existing.PublicEndpoint;

            var natOutInterface = input.NatOutInterface is not null
                ? (string.IsNullOrWhiteSpace(input.NatOutInterface) ? null : WireGuardCryptoAndIpam.ValidateHostInterfaceName(input.NatOutInterface, allowLoopback: false))
                : existing.NatOutInterface;

            string[] addresses;
            string? clientPoolCidr;
            if (mode == "hub")
            {
                var (hubAddrs, hubPool) = WireGuardCryptoAndIpam.ResolveHubNetwork(
                    input.Addresses ?? existing.Addresses,
                    input.ClientPoolCidr ?? existing.ClientPoolCidr);
                addresses = hubAddrs;
                clientPoolCidr = hubPool;
            }
            else
            {
                addresses = input.Addresses is not null
                    ? NormalizeCidrArray(input.Addresses, required: true)
                    : existing.Addresses;
                clientPoolCidr = input.ClientPoolCidr is not null
                    ? (string.IsNullOrWhiteSpace(input.ClientPoolCidr) ? null : WireGuardCryptoAndIpam.NormalizeCidr(input.ClientPoolCidr, allowSingleHostWithoutSlash: false, AddressFamily.InterNetwork))
                    : existing.ClientPoolCidr;
            }

            var publicKey = existing.PublicKey;
            var encryptedPriv = existing.EncryptedPrivateKey;
            string? plainPrivForApply = null;
            if (!string.IsNullOrWhiteSpace(input.PrivateKey))
            {
                var keyPair = await _netGateway.KeygenAsync(input.PrivateKey.Trim(), caller, english, ct).ConfigureAwait(false);
                publicKey = keyPair.PublicKey;
                plainPrivForApply = keyPair.PrivateKey;
                encryptedPriv = await _vault.EncryptAsync(keyPair.PrivateKey, BuildInterfaceKeyAad(existing.Id), ct).ConfigureAwait(false);
            }

            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var updatedDraft = existing with
            {
                InterfaceName = interfaceName,
                DisplayName = displayName,
                Mode = mode,
                Enabled = enabled,
                ListenPort = listenPort,
                Addresses = addresses,
                ClientPoolCidr = clientPoolCidr,
                Mtu = mtu,
                DnsServers = dnsServers,
                PublicEndpoint = publicEndpoint,
                EnableNatMasquerade = input.EnableNatMasquerade ?? existing.EnableNatMasquerade,
                NatOutInterface = natOutInterface,
                AllowLanForwarding = input.AllowLanForwarding ?? existing.AllowLanForwarding,
                TableMode = tableMode,
                CustomTable = customTable,
                PublicKey = publicKey,
                EncryptedPrivateKey = encryptedPriv,
                UpdatedAtMs = nowMs,
            };

            var saved = await _store.UpdateInterfaceAsync(updatedDraft, input.Version, replaceAllPeers: false, ct).ConfigureAwait(false);
            auditTarget = saved.InterfaceName;

            if (existing.Enabled && !string.Equals(existing.InterfaceName, saved.InterfaceName, StringComparison.Ordinal))
            {
                _ = await _netGateway.DownWireGuardAsync(existing.InterfaceName, caller, english, ct).ConfigureAwait(false);
            }

            KernelHostNetApplyResult? applyResult = null;
            if (saved.Enabled)
            {
                var requireConfirm = input.RequireConfirm ?? HasGlobalDefaultRoute(saved);
                var applyReq = await BuildKernelApplyRequestAsync(saved, plainPrivForApply, requireConfirm, ct).ConfigureAwait(false);
                applyResult = await _netGateway.ApplyWireGuardAsync(applyReq, caller, english, ct).ConfigureAwait(false);
            }
            else if (existing.Enabled)
            {
                applyResult = await _netGateway.DownWireGuardAsync(saved.InterfaceName, caller, english, ct).ConfigureAwait(false);
            }

            outcome = "success";
            return applyResult is not null
                ? await BuildOverviewFromApplyResultAsync(applyResult, caller, english, ct).ConfigureAwait(false)
                : await GetOverviewAsync(caller, english, ct).ConfigureAwait(false);
        }
        finally
        {
            _mutationGate.Release();
            await TryWriteAuditAsync(caller, "network.wg.update", auditTarget, outcome, "").ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 切换指定 WireGuard 虚拟网卡的启停状态并持久化该目标状态以供重启后自动恢复
    /// </summary>
    /// <param name="id">接口档案唯一标识</param>
    /// <param name="input">启停目标参数</param>
    /// <param name="caller">已认证调用方身份</param>
    /// <param name="english">是否偏好英文消息</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>切换完成后的最新网络总览</returns>
    public async Task<NetworkOverviewResponse> ToggleWireGuardInterfaceAsync(
        string id,
        WireGuardToggleInput input,
        MistyBerryCallerIdentity caller,
        bool english,
        CancellationToken ct)
    {
        await RequireElevatedAdminAsync(caller, "network.wg.toggle", id, ct).ConfigureAwait(false);
        await _mutationGate.WaitAsync(ct).ConfigureAwait(false);
        var outcome = "failed";
        var auditTarget = id;
        try
        {
            var existing = await _store.GetInterfaceByIdAsync(id, ct).ConfigureAwait(false)
                ?? throw NetworkError.NotFound("未找到目标 WireGuard 虚拟网卡", "WireGuard interface was not found");
            auditTarget = existing.InterfaceName;

            if (input.Version.HasValue && input.Version.Value != existing.Version)
            {
                throw NetworkError.Conflict(
                    "version_conflict",
                    "该 WireGuard 接口已被其他会话修改, 请刷新后重试",
                    "WireGuard interface version changed; refresh and retry");
            }

            KernelHostNetApplyResult applyResult;
            if (input.Enabled)
            {
                var requireConfirm = input.RequireConfirm ?? HasGlobalDefaultRoute(existing);
                var applyReq = await BuildKernelApplyRequestAsync(existing, knownPlainPrivateKey: null, requireConfirm, ct).ConfigureAwait(false);
                applyResult = await _netGateway.ApplyWireGuardAsync(applyReq, caller, english, ct).ConfigureAwait(false);
            }
            else
            {
                applyResult = await _netGateway.DownWireGuardAsync(existing.InterfaceName, caller, english, ct).ConfigureAwait(false);
            }

            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            _ = await _store.UpdateInterfaceAsync(
                existing with { Enabled = input.Enabled, UpdatedAtMs = nowMs },
                expectedVersion: input.Version,
                replaceAllPeers: false,
                ct).ConfigureAwait(false);

            outcome = "success";
            return await BuildOverviewFromApplyResultAsync(applyResult, caller, english, ct).ConfigureAwait(false);
        }
        finally
        {
            _mutationGate.Release();
            await TryWriteAuditAsync(caller, "network.wg.toggle", auditTarget, outcome, $"enabled={input.Enabled}").ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 拆除运行中的内核接口并从私库删除 WireGuard 档案及全部对端
    /// </summary>
    /// <param name="id">接口档案唯一标识</param>
    /// <param name="version">可选乐观锁版本号</param>
    /// <param name="caller">已认证调用方身份</param>
    /// <param name="english">是否偏好英文消息</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>删除后的最新网络总览</returns>
    public async Task<NetworkOverviewResponse> DeleteWireGuardInterfaceAsync(
        string id,
        int? version,
        MistyBerryCallerIdentity caller,
        bool english,
        CancellationToken ct)
    {
        await RequireElevatedAdminAsync(caller, "network.wg.delete", id, ct).ConfigureAwait(false);
        await _mutationGate.WaitAsync(ct).ConfigureAwait(false);
        var outcome = "failed";
        var auditTarget = id;
        try
        {
            var existing = await _store.GetInterfaceByIdAsync(id, ct).ConfigureAwait(false)
                ?? throw NetworkError.NotFound("未找到目标 WireGuard 虚拟网卡", "WireGuard interface was not found");
            auditTarget = existing.InterfaceName;

            if (version.HasValue && version.Value != existing.Version)
            {
                throw NetworkError.Conflict(
                    "version_conflict",
                    "该 WireGuard 接口已被其他会话修改, 请刷新后重试",
                    "WireGuard interface version changed; refresh and retry");
            }

            KernelHostNetApplyResult? downResult = null;
            if (existing.Enabled)
            {
                downResult = await _netGateway.DownWireGuardAsync(existing.InterfaceName, caller, english, ct).ConfigureAwait(false);
            }

            await _store.DeleteInterfaceAsync(existing.Id, version, ct).ConfigureAwait(false);
            outcome = "success";
            return downResult is not null
                ? await BuildOverviewFromApplyResultAsync(downResult, caller, english, ct).ConfigureAwait(false)
                : await GetOverviewAsync(caller, english, ct).ConfigureAwait(false);
        }
        finally
        {
            _mutationGate.Release();
            await TryWriteAuditAsync(caller, "network.wg.delete", auditTarget, outcome, "").ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 安全导入标准 WireGuard .conf 文本 (强制剥离 PreUp/PostUp/PreDown/PostDown 并返回双语告警)
    /// </summary>
    /// <param name="targetIdOrNew">现有档案 ID, 或传入 new/_new 以新建虚拟网卡</param>
    /// <param name="input">导入载荷</param>
    /// <param name="caller">已认证调用方身份</param>
    /// <param name="english">是否按英文返回告警与错误</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>最新网络总览与安全剥离告警数组</returns>
    public async Task<WireGuardImportResponse> ImportWireGuardConfigAsync(
        string? targetIdOrNew,
        WireGuardImportInput input,
        MistyBerryCallerIdentity caller,
        bool english,
        CancellationToken ct)
    {
        await RequireElevatedAdminAsync(caller, "network.wg.import", input.InterfaceName ?? targetIdOrNew ?? "wg-import", ct).ConfigureAwait(false);
        var parsed = WireGuardCryptoAndIpam.ParseStandardConfig(input.ConfigText, english);

        await _mutationGate.WaitAsync(ct).ConfigureAwait(false);
        var outcome = "failed";
        var auditTarget = input.InterfaceName ?? targetIdOrNew ?? "wg-import";
        try
        {
            StoredWireGuardInterface? existing = null;
            var routeToken = targetIdOrNew?.Trim();
            if (!string.IsNullOrEmpty(routeToken) &&
                !routeToken.Equals("new", StringComparison.OrdinalIgnoreCase) &&
                !routeToken.Equals("_new", StringComparison.OrdinalIgnoreCase) &&
                !routeToken.Equals("create", StringComparison.OrdinalIgnoreCase))
            {
                existing = await _store.GetInterfaceByIdAsync(routeToken, ct).ConfigureAwait(false)
                    ?? await _store.GetInterfaceByNameAsync(routeToken, ct).ConfigureAwait(false);
                if (existing is null && string.IsNullOrWhiteSpace(input.InterfaceName))
                {
                    throw NetworkError.NotFound("未找到要覆盖导入的目标 WireGuard 虚拟网卡", "Target WireGuard interface for import was not found");
                }
            }

            var interfaceName = !string.IsNullOrWhiteSpace(input.InterfaceName)
                ? WireGuardCryptoAndIpam.ValidateWireGuardInterfaceName(input.InterfaceName)
                : existing is not null
                    ? existing.InterfaceName
                    : WireGuardCryptoAndIpam.ValidateWireGuardInterfaceName(routeToken);

            auditTarget = interfaceName;
            var displayName = NormalizeDisplayName(input.DisplayName, existing?.DisplayName ?? interfaceName);
            var inferredMode = InferModeFromParsedConfig(parsed, input.Mode ?? existing?.Mode);
            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var targetId = existing?.Id ?? Guid.NewGuid().ToString("N");

            string plainPriv;
            string pubKey;
            string encryptedPriv;
            if (!string.IsNullOrWhiteSpace(parsed.PrivateKey))
            {
                var kp = await _netGateway.KeygenAsync(parsed.PrivateKey, caller, english, ct).ConfigureAwait(false);
                plainPriv = kp.PrivateKey;
                pubKey = kp.PublicKey;
                encryptedPriv = await _vault.EncryptAsync(plainPriv, BuildInterfaceKeyAad(targetId), ct).ConfigureAwait(false);
            }
            else if (existing is not null)
            {
                plainPriv = await _vault.DecryptAsync(existing.EncryptedPrivateKey, BuildInterfaceKeyAad(existing.Id), ct).ConfigureAwait(false);
                pubKey = existing.PublicKey;
                encryptedPriv = existing.EncryptedPrivateKey;
            }
            else
            {
                var kp = await _netGateway.KeygenAsync(privateKey: null, caller, english, ct).ConfigureAwait(false);
                plainPriv = kp.PrivateKey;
                pubKey = kp.PublicKey;
                encryptedPriv = await _vault.EncryptAsync(plainPriv, BuildInterfaceKeyAad(targetId), ct).ConfigureAwait(false);
            }

            var addresses = parsed.Addresses;
            string? clientPoolCidr = existing?.ClientPoolCidr;
            if (inferredMode == "hub")
            {
                var (hubAddrs, hubPool) = WireGuardCryptoAndIpam.ResolveHubNetwork(addresses, clientPoolCidr);
                addresses = hubAddrs;
                clientPoolCidr = hubPool;
            }
            else if (addresses.Length == 0)
            {
                throw NetworkError.Invalid(
                    "missing_interface_address",
                    "导入的 WireGuard [Interface] 段落缺少 Address 字段",
                    "Imported WireGuard [Interface] section is missing an Address field");
            }

            var seenPubKeys = new HashSet<string>(StringComparer.Ordinal);
            var storedPeers = new List<StoredWireGuardPeer>(parsed.Peers.Length);
            foreach (var p in parsed.Peers)
            {
                if (string.Equals(p.PublicKey, pubKey, StringComparison.Ordinal))
                {
                    throw NetworkError.Invalid(
                        "peer_matches_interface_key",
                        "对端 PublicKey 不能与本机接口公钥相同",
                        "Peer PublicKey cannot be identical to the local interface PublicKey");
                }

                if (!seenPubKeys.Add(p.PublicKey))
                {
                    throw NetworkError.Invalid(
                        "duplicate_peer_public_key",
                        $"导入的配置中包含重复的 Peer PublicKey: {p.PublicKey}",
                        $"Imported config contains duplicate Peer PublicKey: {p.PublicKey}");
                }

                var peerId = Guid.NewGuid().ToString("N");
                var encPsk = !string.IsNullOrWhiteSpace(p.PresharedKey)
                    ? await _vault.EncryptAsync(p.PresharedKey, BuildPeerPskAad(peerId), ct).ConfigureAwait(false)
                    : null;

                var assignedIp = inferredMode == "hub"
                    ? p.AllowedIps.FirstOrDefault(static c => c.EndsWith("/32", StringComparison.Ordinal) || c.EndsWith("/128", StringComparison.Ordinal))
                    : null;

                storedPeers.Add(new StoredWireGuardPeer(
                    Id: peerId,
                    InterfaceId: targetId,
                    Name: p.Name,
                    PublicKey: p.PublicKey,
                    EncryptedPresharedKey: encPsk,
                    EncryptedClientPrivateKey: null,
                    AssignedIp: assignedIp,
                    AllowedIps: p.AllowedIps,
                    Endpoint: p.Endpoint,
                    PersistentKeepaliveSec: p.PersistentKeepaliveSec,
                    Enabled: true,
                    CreatedAtMs: nowMs,
                    UpdatedAtMs: nowMs));
            }

            var draft = new StoredWireGuardInterface(
                Id: targetId,
                InterfaceName: interfaceName,
                DisplayName: displayName,
                Mode: inferredMode,
                Enabled: input.Enabled,
                ListenPort: parsed.ListenPort,
                Addresses: addresses,
                ClientPoolCidr: clientPoolCidr,
                Mtu: parsed.Mtu,
                DnsServers: parsed.DnsServers,
                PublicEndpoint: existing?.PublicEndpoint,
                EnableNatMasquerade: input.EnableNatMasquerade ?? existing?.EnableNatMasquerade ?? false,
                NatOutInterface: existing?.NatOutInterface,
                AllowLanForwarding: input.AllowLanForwarding ?? existing?.AllowLanForwarding ?? false,
                TableMode: parsed.TableMode,
                CustomTable: parsed.CustomTable,
                PublicKey: pubKey,
                EncryptedPrivateKey: encryptedPriv,
                Version: existing?.Version ?? 1,
                CreatedAtMs: existing?.CreatedAtMs ?? nowMs,
                UpdatedAtMs: nowMs,
                Peers: storedPeers.ToArray());

            StoredWireGuardInterface saved;
            if (existing is null)
            {
                saved = await _store.InsertInterfaceWithPeersAsync(draft, ct).ConfigureAwait(false);
            }
            else
            {
                saved = await _store.UpdateInterfaceAsync(draft, expectedVersion: null, replaceAllPeers: true, ct).ConfigureAwait(false);
                if (existing.Enabled && !string.Equals(existing.InterfaceName, saved.InterfaceName, StringComparison.Ordinal))
                {
                    _ = await _netGateway.DownWireGuardAsync(existing.InterfaceName, caller, english, ct).ConfigureAwait(false);
                }
            }

            KernelHostNetApplyResult? applyResult = null;
            if (saved.Enabled)
            {
                try
                {
                    var requireConfirm = input.RequireConfirm ?? HasGlobalDefaultRoute(saved);
                    var applyReq = await BuildKernelApplyRequestAsync(saved, plainPriv, requireConfirm, ct).ConfigureAwait(false);
                    applyResult = await _netGateway.ApplyWireGuardAsync(applyReq, caller, english, ct).ConfigureAwait(false);
                }
                catch
                {
                    if (existing is null)
                    {
                        await _store.DeleteInterfaceAsync(saved.Id, expectedVersion: null, CancellationToken.None).ConfigureAwait(false);
                    }

                    throw;
                }
            }
            else if (existing is { Enabled: true })
            {
                applyResult = await _netGateway.DownWireGuardAsync(saved.InterfaceName, caller, english, ct).ConfigureAwait(false);
            }

            outcome = "success";
            var overview = applyResult is not null
                ? await BuildOverviewFromApplyResultAsync(applyResult, caller, english, ct).ConfigureAwait(false)
                : await GetOverviewAsync(caller, english, ct).ConfigureAwait(false);

            return new WireGuardImportResponse(overview, parsed.Warnings);
        }
        finally
        {
            _mutationGate.Release();
            await TryWriteAuditAsync(caller, "network.wg.import", auditTarget, outcome, $"warnings={parsed.Warnings.Length}").ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 在指定 WireGuard 虚拟网卡下新增对端 (支持 Hub 模式自动生成客户端密钥对与 IPAM 自动分配 /32 地址) 并热同步生效
    /// </summary>
    /// <param name="interfaceId">虚拟网卡档案 ID</param>
    /// <param name="input">新增对端输入</param>
    /// <param name="caller">已认证调用方身份</param>
    /// <param name="english">是否偏好英文消息</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>最新总览, 新建对端 ID 及可选标准客户端 .conf</returns>
    public async Task<WireGuardPeerCreateResponse> CreateWireGuardPeerAsync(
        string interfaceId,
        WireGuardPeerInput input,
        MistyBerryCallerIdentity caller,
        bool english,
        CancellationToken ct)
    {
        await RequireElevatedAdminAsync(caller, "network.wg.peer.create", interfaceId, ct).ConfigureAwait(false);
        await _mutationGate.WaitAsync(ct).ConfigureAwait(false);
        var outcome = "failed";
        var auditTarget = interfaceId;
        try
        {
            var iface = await _store.GetInterfaceByIdAsync(interfaceId, ct).ConfigureAwait(false)
                ?? throw NetworkError.NotFound("未找到目标 WireGuard 虚拟网卡", "WireGuard interface was not found");
            auditTarget = iface.InterfaceName;

            var peerName = NormalizeDisplayName(input.Name, $"Peer {(iface.Peers.Length + 1).ToString(CultureInfo.InvariantCulture)}");
            var enabled = input.Enabled ?? true;
            var endpoint = WireGuardCryptoAndIpam.NormalizeEndpoint(input.Endpoint, allowHostWithoutPort: false);
            var keepalive = NormalizeKeepalive(input.PersistentKeepaliveSec);

            var shouldAutoGenerate = input.AutoGenerateKeys == true ||
                (string.IsNullOrWhiteSpace(input.PublicKey) && iface.Mode == "hub");

            var peerId = Guid.NewGuid().ToString("N");
            string peerPublicKey;
            string? plainClientPrivateKey = null;
            string? encryptedClientPrivateKey = null;
            string? plainPsk = null;

            if (shouldAutoGenerate)
            {
                var generated = await _netGateway.KeygenAsync(privateKey: null, caller, english, ct).ConfigureAwait(false);
                peerPublicKey = generated.PublicKey;
                plainClientPrivateKey = generated.PrivateKey;
                encryptedClientPrivateKey = await _vault.EncryptAsync(plainClientPrivateKey, BuildPeerClientKeyAad(peerId), ct).ConfigureAwait(false);

                if (!string.IsNullOrWhiteSpace(input.PresharedKey))
                {
                    plainPsk = WireGuardCryptoAndIpam.NormalizeWireGuardKey(
                        input.PresharedKey,
                        "invalid_preshared_key",
                        "预共享密钥必须为有效的 32 字节 Base64 字符串",
                        "PresharedKey must be a valid 32-byte Base64 string");
                }
                else if (input.GeneratePresharedKey != false)
                {
                    plainPsk = generated.PresharedKey;
                }
            }
            else
            {
                peerPublicKey = WireGuardCryptoAndIpam.NormalizeWireGuardKey(
                    input.PublicKey,
                    "invalid_peer_public_key",
                    "请填写有效的 32 字节 Base64 对端公钥",
                    "Enter a valid 32-byte Base64 Peer PublicKey");

                if (!string.IsNullOrWhiteSpace(input.PresharedKey))
                {
                    plainPsk = WireGuardCryptoAndIpam.NormalizeWireGuardKey(
                        input.PresharedKey,
                        "invalid_preshared_key",
                        "预共享密钥必须为有效的 32 字节 Base64 字符串",
                        "PresharedKey must be a valid 32-byte Base64 string");
                }
                else if (input.GeneratePresharedKey == true)
                {
                    var pskGen = await _netGateway.KeygenAsync(privateKey: null, caller, english, ct).ConfigureAwait(false);
                    plainPsk = pskGen.PresharedKey;
                }
            }

            if (string.Equals(peerPublicKey, iface.PublicKey, StringComparison.Ordinal))
            {
                throw NetworkError.Invalid(
                    "peer_matches_interface_key",
                    "对端公钥不能与当前本机 WireGuard 接口公钥相同",
                    "Peer PublicKey cannot match the local WireGuard interface PublicKey");
            }

            var encryptedPsk = plainPsk is not null
                ? await _vault.EncryptAsync(plainPsk, BuildPeerPskAad(peerId), ct).ConfigureAwait(false)
                : null;

            var (assignedIp, allowedIps) = ResolvePeerAddressing(iface, input.AssignedIp, input.AllowedIps, excludePeerId: null);
            var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            var newPeer = new StoredWireGuardPeer(
                Id: peerId,
                InterfaceId: iface.Id,
                Name: peerName,
                PublicKey: peerPublicKey,
                EncryptedPresharedKey: encryptedPsk,
                EncryptedClientPrivateKey: encryptedClientPrivateKey,
                AssignedIp: assignedIp,
                AllowedIps: allowedIps,
                Endpoint: endpoint,
                PersistentKeepaliveSec: keepalive,
                Enabled: enabled,
                CreatedAtMs: nowMs,
                UpdatedAtMs: nowMs);

            await _store.InsertPeerAsync(newPeer, ct).ConfigureAwait(false);

            KernelHostNetApplyResult? applyResult = null;
            if (iface.Enabled)
            {
                var refreshed = await _store.GetInterfaceByIdAsync(iface.Id, ct).ConfigureAwait(false) ?? iface;
                var applyReq = await BuildKernelApplyRequestAsync(refreshed, knownPlainPrivateKey: null, requireConfirm: HasGlobalDefaultRoute(refreshed), ct).ConfigureAwait(false);
                applyResult = await _netGateway.ApplyWireGuardAsync(applyReq, caller, english, ct).ConfigureAwait(false);
            }

            string? clientConfigText = null;
            string? fileName = null;
            if (plainClientPrivateKey is not null)
            {
                var rendered = WireGuardCryptoAndIpam.RenderClientConfig(iface, newPeer, plainClientPrivateKey, plainPsk);
                clientConfigText = rendered.ConfigText;
                fileName = rendered.FileName;
            }

            outcome = "success";
            var overview = applyResult is not null
                ? await BuildOverviewFromApplyResultAsync(applyResult, caller, english, ct).ConfigureAwait(false)
                : await GetOverviewAsync(caller, english, ct).ConfigureAwait(false);

            return new WireGuardPeerCreateResponse(overview, peerId, clientConfigText, fileName);
        }
        finally
        {
            _mutationGate.Release();
            await TryWriteAuditAsync(caller, "network.wg.peer.create", auditTarget, outcome, "").ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 更新指定 WireGuard 对端属性并在父接口处于启用状态时热同步内核配置
    /// </summary>
    /// <param name="interfaceId">虚拟网卡档案 ID</param>
    /// <param name="peerId">对端记录 ID</param>
    /// <param name="input">对端更新输入</param>
    /// <param name="caller">已认证调用方身份</param>
    /// <param name="english">是否偏好英文消息</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>更新并热同步后的最新总览</returns>
    public async Task<NetworkOverviewResponse> UpdateWireGuardPeerAsync(
        string interfaceId,
        string peerId,
        WireGuardPeerInput input,
        MistyBerryCallerIdentity caller,
        bool english,
        CancellationToken ct)
    {
        await RequireElevatedAdminAsync(caller, "network.wg.peer.update", $"{interfaceId}/{peerId}", ct).ConfigureAwait(false);
        await _mutationGate.WaitAsync(ct).ConfigureAwait(false);
        var outcome = "failed";
        var auditTarget = interfaceId;
        try
        {
            var iface = await _store.GetInterfaceByIdAsync(interfaceId, ct).ConfigureAwait(false)
                ?? throw NetworkError.NotFound("未找到目标 WireGuard 虚拟网卡", "WireGuard interface was not found");
            auditTarget = iface.InterfaceName;

            var existingPeer = iface.Peers.FirstOrDefault(p => string.Equals(p.Id, peerId, StringComparison.Ordinal))
                ?? throw NetworkError.NotFound("未找到目标 WireGuard 对端节点", "WireGuard peer was not found");

            var name = input.Name is not null
                ? NormalizeDisplayName(input.Name, existingPeer.Name)
                : existingPeer.Name;

            var enabled = input.Enabled ?? existingPeer.Enabled;
            var publicKey = !string.IsNullOrWhiteSpace(input.PublicKey)
                ? WireGuardCryptoAndIpam.NormalizeWireGuardKey(
                    input.PublicKey,
                    "invalid_peer_public_key",
                    "请填写有效的 32 字节 Base64 对端公钥",
                    "Enter a valid 32-byte Base64 Peer PublicKey")
                : existingPeer.PublicKey;

            if (string.Equals(publicKey, iface.PublicKey, StringComparison.Ordinal))
            {
                throw NetworkError.Invalid(
                    "peer_matches_interface_key",
                    "对端公钥不能与本机 WireGuard 接口公钥相同",
                    "Peer PublicKey cannot match the local WireGuard interface PublicKey");
            }

            var encryptedClientKey = string.Equals(publicKey, existingPeer.PublicKey, StringComparison.Ordinal)
                ? existingPeer.EncryptedClientPrivateKey
                : null;

            var encryptedPsk = existingPeer.EncryptedPresharedKey;
            if (input.ClearPresharedKey == true)
            {
                encryptedPsk = null;
            }
            else if (!string.IsNullOrWhiteSpace(input.PresharedKey))
            {
                var cleanPsk = WireGuardCryptoAndIpam.NormalizeWireGuardKey(
                    input.PresharedKey,
                    "invalid_preshared_key",
                    "预共享密钥必须为有效的 32 字节 Base64 字符串",
                    "PresharedKey must be a valid 32-byte Base64 string");
                encryptedPsk = await _vault.EncryptAsync(cleanPsk, BuildPeerPskAad(existingPeer.Id), ct).ConfigureAwait(false);
            }

            var endpoint = input.Endpoint is not null
                ? WireGuardCryptoAndIpam.NormalizeEndpoint(input.Endpoint, allowHostWithoutPort: false)
                : existingPeer.Endpoint;

            var keepalive = input.PersistentKeepaliveSec.HasValue
                ? NormalizeKeepalive(input.PersistentKeepaliveSec)
                : existingPeer.PersistentKeepaliveSec;

            var (assignedIp, allowedIps) = ResolvePeerAddressing(
                iface,
                input.AssignedIp ?? existingPeer.AssignedIp,
                input.AllowedIps ?? existingPeer.AllowedIps,
                excludePeerId: existingPeer.Id);

            var updatedPeer = existingPeer with
            {
                Name = name,
                PublicKey = publicKey,
                EncryptedPresharedKey = encryptedPsk,
                EncryptedClientPrivateKey = encryptedClientKey,
                AssignedIp = assignedIp,
                AllowedIps = allowedIps,
                Endpoint = endpoint,
                PersistentKeepaliveSec = keepalive,
                Enabled = enabled,
                UpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            };

            await _store.UpdatePeerAsync(updatedPeer, ct).ConfigureAwait(false);

            KernelHostNetApplyResult? applyResult = null;
            if (iface.Enabled)
            {
                var refreshed = await _store.GetInterfaceByIdAsync(iface.Id, ct).ConfigureAwait(false) ?? iface;
                var applyReq = await BuildKernelApplyRequestAsync(refreshed, knownPlainPrivateKey: null, requireConfirm: HasGlobalDefaultRoute(refreshed), ct).ConfigureAwait(false);
                applyResult = await _netGateway.ApplyWireGuardAsync(applyReq, caller, english, ct).ConfigureAwait(false);
            }

            outcome = "success";
            return applyResult is not null
                ? await BuildOverviewFromApplyResultAsync(applyResult, caller, english, ct).ConfigureAwait(false)
                : await GetOverviewAsync(caller, english, ct).ConfigureAwait(false);
        }
        finally
        {
            _mutationGate.Release();
            await TryWriteAuditAsync(caller, "network.wg.peer.update", auditTarget, outcome, $"peer={peerId}").ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 删除指定 WireGuard 对端并在父接口处于启用状态时热同步移除内核对端授权
    /// </summary>
    /// <param name="interfaceId">虚拟网卡档案 ID</param>
    /// <param name="peerId">对端记录 ID</param>
    /// <param name="caller">已认证调用方身份</param>
    /// <param name="english">是否偏好英文消息</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>删除对端后的最新网络总览</returns>
    public async Task<NetworkOverviewResponse> DeleteWireGuardPeerAsync(
        string interfaceId,
        string peerId,
        MistyBerryCallerIdentity caller,
        bool english,
        CancellationToken ct)
    {
        await RequireElevatedAdminAsync(caller, "network.wg.peer.delete", $"{interfaceId}/{peerId}", ct).ConfigureAwait(false);
        await _mutationGate.WaitAsync(ct).ConfigureAwait(false);
        var outcome = "failed";
        var auditTarget = interfaceId;
        try
        {
            var iface = await _store.GetInterfaceByIdAsync(interfaceId, ct).ConfigureAwait(false)
                ?? throw NetworkError.NotFound("未找到目标 WireGuard 虚拟网卡", "WireGuard interface was not found");
            auditTarget = iface.InterfaceName;

            await _store.DeletePeerAsync(iface.Id, peerId, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), ct).ConfigureAwait(false);

            KernelHostNetApplyResult? applyResult = null;
            if (iface.Enabled)
            {
                var refreshed = await _store.GetInterfaceByIdAsync(iface.Id, ct).ConfigureAwait(false) ?? iface;
                var applyReq = await BuildKernelApplyRequestAsync(refreshed, knownPlainPrivateKey: null, requireConfirm: false, ct).ConfigureAwait(false);
                applyResult = await _netGateway.ApplyWireGuardAsync(applyReq, caller, english, ct).ConfigureAwait(false);
            }

            outcome = "success";
            return applyResult is not null
                ? await BuildOverviewFromApplyResultAsync(applyResult, caller, english, ct).ConfigureAwait(false)
                : await GetOverviewAsync(caller, english, ct).ConfigureAwait(false);
        }
        finally
        {
            _mutationGate.Release();
            await TryWriteAuditAsync(caller, "network.wg.peer.delete", auditTarget, outcome, $"peer={peerId}").ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 核验管理员与短时 Sudo 提权后解密导出受托管对端的标准客户端 .conf 并记录安全审计
    /// </summary>
    /// <param name="interfaceId">虚拟网卡档案 ID</param>
    /// <param name="peerId">对端记录 ID</param>
    /// <param name="fullTunnel">可选覆盖是否生成全局路由 AllowedIPs</param>
    /// <param name="caller">已认证调用方身份</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>客户端配置文件名, 完整文本与二维码渲染标志</returns>
    public async Task<WireGuardClientConfigResponse> ExportClientConfigAsync(
        string interfaceId,
        string peerId,
        bool? fullTunnel,
        MistyBerryCallerIdentity caller,
        CancellationToken ct)
    {
        await RequireElevatedAdminAsync(caller, "network.wg.peer.export_config", $"{interfaceId}/{peerId}", ct).ConfigureAwait(false);

        var iface = await _store.GetInterfaceByIdAsync(interfaceId, ct).ConfigureAwait(false)
            ?? throw NetworkError.NotFound("未找到目标 WireGuard 虚拟网卡", "WireGuard interface was not found");

        var peer = iface.Peers.FirstOrDefault(p => string.Equals(p.Id, peerId, StringComparison.Ordinal))
            ?? throw NetworkError.NotFound("未找到目标 WireGuard 对端节点", "WireGuard peer was not found");

        if (string.IsNullOrWhiteSpace(peer.EncryptedClientPrivateKey))
        {
            await TryWriteAuditAsync(caller, "network.wg.peer.export_config", iface.InterfaceName, "failed", $"peer={peerId},missing_client_key").ConfigureAwait(false);
            throw new NetworkError(
                StatusCodes.Status404NotFound,
                "client_private_key_unavailable",
                "该对端未托管客户端私钥, 仅支持对由 MistyBerry 自动生成密钥的客户端导出完整配置或二维码",
                "Client private key is not managed by MistyBerry for this peer");
        }

        var clientPriv = await _vault.DecryptAsync(peer.EncryptedClientPrivateKey, BuildPeerClientKeyAad(peer.Id), ct).ConfigureAwait(false);
        var psk = !string.IsNullOrWhiteSpace(peer.EncryptedPresharedKey)
            ? await _vault.DecryptAsync(peer.EncryptedPresharedKey, BuildPeerPskAad(peer.Id), ct).ConfigureAwait(false)
            : null;

        var response = WireGuardCryptoAndIpam.RenderClientConfig(iface, peer, clientPriv, psk, fullTunnel);
        await TryWriteAuditAsync(caller, "network.wg.peer.export_config", iface.InterfaceName, "success", $"peer={peer.Name}").ConfigureAwait(false);
        return response;
    }

    /// <summary>
    /// 执行受控 ICMP Ping 或 TCP 端口连通性测速
    /// </summary>
    /// <param name="input">连通性探测请求</param>
    /// <param name="caller">当前已认证调用方身份</param>
    /// <param name="english">是否偏好英文消息</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>诊断结果与延迟</returns>
    public Task<NetworkDiagnoseResponse> DiagnoseAsync(
        NetworkDiagnoseInput input,
        MistyBerryCallerIdentity caller,
        bool english,
        CancellationToken ct)
    {
        var mode = NormalizeChoice(input.Mode, ["ping", "tcp"], "ping", "invalid_diagnose_mode", "诊断模式仅支持 ping 或 tcp", "Diagnostic mode must be 'ping' or 'tcp'");
        var target = WireGuardCryptoAndIpam.ValidateDiagnoseTarget(input.Target);

        int? port = null;
        if (mode == "tcp")
        {
            if (input.Port is not (>= 1 and <= 65535))
            {
                throw NetworkError.Invalid(
                    "port_required",
                    "TCP 端口探测模式必须指定 1 到 65535 之间的目标端口",
                    "TCP probe mode requires a valid target port between 1 and 65535");
            }

            port = input.Port;
        }

        var ifaceName = string.IsNullOrWhiteSpace(input.InterfaceName)
            ? null
            : WireGuardCryptoAndIpam.ValidateHostInterfaceName(input.InterfaceName, allowLoopback: true);

        var timeout = Math.Clamp(input.TimeoutSeconds ?? 5, 1, 15);
        return _netGateway.DiagnoseAsync(
            new KernelHostNetDiagnoseRequest(mode, target, port, ifaceName, timeout),
            caller,
            english,
            ct);
    }

    /// <summary>
    /// 供开机/守护进程启动后台服务调用, 读取私库全部 WireGuard 接口并调用内核 /sdk/v1/host/net/reconcile 幂等恢复重启前状态
    /// </summary>
    /// <param name="ct">进程停止取消令牌</param>
    /// <returns>恢复对账完成任务</returns>
    public async Task ReconcileBootStateAsync(CancellationToken ct)
    {
        if (!_netGateway.IsKernelHosted)
        {
            return;
        }

        await _mutationGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var storedInterfaces = await _store.ListInterfacesAsync(ct).ConfigureAwait(false);
            if (storedInterfaces.Length == 0)
            {
                return;
            }

            var upList = new List<KernelWireGuardApplyRequest>();
            var downList = new List<string>();

            foreach (var iface in storedInterfaces)
            {
                if (iface.Enabled)
                {
                    var req = await BuildKernelApplyRequestAsync(iface, knownPlainPrivateKey: null, requireConfirm: false, ct).ConfigureAwait(false);
                    upList.Add(req);
                }
                else
                {
                    downList.Add(iface.InterfaceName);
                }
            }

            await _netGateway.ReconcileWireGuardAsync(
                new KernelWireGuardReconcileRequest(upList.ToArray(), downList.ToArray()),
                ct).ConfigureAwait(false);
        }
        finally
        {
            _mutationGate.Release();
        }
    }

    /// <summary>
    /// 将内核变更结果转换为前端完整总览响应
    /// </summary>
    /// <param name="result">内核 apply/rollback 返回结果</param>
    /// <param name="caller">当前调用方身份</param>
    /// <param name="english">是否偏好英文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>最新网络总览</returns>
    private async Task<NetworkOverviewResponse> BuildOverviewFromApplyResultAsync(
        KernelHostNetApplyResult result,
        MistyBerryCallerIdentity caller,
        bool english,
        CancellationToken ct)
    {
        if (result.Snapshot is not null)
        {
            var snap = result.PendingRollback is not null && result.Snapshot.PendingRollback is null
                ? result.Snapshot with { PendingRollback = result.PendingRollback }
                : result.Snapshot;
            return await BuildOverviewFromSnapshotAsync(snap, _netGateway.IsKernelHosted, caller, ct).ConfigureAwait(false);
        }

        return await GetOverviewAsync(caller, english, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 融合宿主机实时快照与私库 WireGuard 档案并计算对端在线握手状态
    /// </summary>
    /// <param name="snapshot">内核返回的宿主机实时网络快照</param>
    /// <param name="connected">HostAgent 是否连通</param>
    /// <param name="caller">当前调用方身份</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>融合后的网络总览响应</returns>
    private async Task<NetworkOverviewResponse> BuildOverviewFromSnapshotAsync(
        KernelHostNetSnapshot snapshot,
        bool connected,
        MistyBerryCallerIdentity caller,
        CancellationToken ct)
    {
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var nowSec = nowMs / 1000L;

        var rawInterfaces = snapshot.Interfaces ?? [];
        var normalizedInterfaces = new HostInterfaceDto[rawInterfaces.Length];
        var liveByName = new Dictionary<string, HostInterfaceDto>(StringComparer.Ordinal);
        for (var i = 0; i < rawInterfaces.Length; i++)
        {
            var item = rawInterfaces[i];
            var clean = item with
            {
                Ipv4Addresses = item.Ipv4Addresses ?? [],
                Ipv6Addresses = item.Ipv6Addresses ?? [],
                DnsServers = item.DnsServers ?? [],
            };
            normalizedInterfaces[i] = clean;
            liveByName[clean.Name] = clean;
        }

        var storedProfiles = await _store.ListInterfacesAsync(ct).ConfigureAwait(false);
        var profileDtos = new WireGuardProfileDto[storedProfiles.Length];

        for (var i = 0; i < storedProfiles.Length; i++)
        {
            var stored = storedProfiles[i];
            var hasLive = liveByName.TryGetValue(stored.InterfaceName, out var liveIface);
            var isUp = hasLive && liveIface!.IsUp;

            var runtimePeersByKey = new Dictionary<string, WireGuardPeerRuntimeDto>(StringComparer.Ordinal);
            if (liveIface?.WireGuard?.Peers is { Length: > 0 } livePeers)
            {
                foreach (var lp in livePeers)
                {
                    if (!string.IsNullOrEmpty(lp.PublicKey))
                    {
                        runtimePeersByKey[lp.PublicKey] = lp;
                    }
                }
            }

            long peerRxSum = 0;
            long peerTxSum = 0;
            var peerDtos = new WireGuardPeerDto[stored.Peers.Length];
            for (var pIdx = 0; pIdx < stored.Peers.Length; pIdx++)
            {
                var sp = stored.Peers[pIdx];
                WireGuardPeerRuntimeDto? rp = null;
                var hasRuntime = isUp && runtimePeersByKey.TryGetValue(sp.PublicKey, out rp);
                var handshakeSec = hasRuntime ? rp!.LatestHandshakeUnixSec : 0L;
                var pRx = hasRuntime ? rp!.RxBytes : 0L;
                var pTx = hasRuntime ? rp!.TxBytes : 0L;
                peerRxSum += pRx;
                peerTxSum += pTx;

                var isOnline = isUp &&
                    sp.Enabled &&
                    handshakeSec > 0 &&
                    (nowSec - handshakeSec) <= PeerOnlineHandshakeThresholdSec;

                var effectiveEndpoint = !string.IsNullOrWhiteSpace(sp.Endpoint)
                    ? sp.Endpoint
                    : (hasRuntime ? rp!.Endpoint : null);

                peerDtos[pIdx] = new WireGuardPeerDto(
                    Id: sp.Id,
                    Name: sp.Name,
                    PublicKey: sp.PublicKey,
                    HasPresharedKey: !string.IsNullOrEmpty(sp.EncryptedPresharedKey),
                    HasClientPrivateKey: !string.IsNullOrEmpty(sp.EncryptedClientPrivateKey),
                    AssignedIp: sp.AssignedIp,
                    AllowedIps: sp.AllowedIps,
                    Endpoint: effectiveEndpoint,
                    PersistentKeepaliveSec: sp.PersistentKeepaliveSec,
                    Enabled: sp.Enabled,
                    LatestHandshakeUnixSec: handshakeSec,
                    RxBytes: pRx,
                    TxBytes: pTx,
                    IsOnline: isOnline);
            }

            var ifaceRx = hasLive && liveIface!.RxBytes > 0 ? liveIface.RxBytes : peerRxSum;
            var ifaceTx = hasLive && liveIface!.TxBytes > 0 ? liveIface.TxBytes : peerTxSum;
            var effectiveListenPort = stored.ListenPort ?? (liveIface?.WireGuard?.ListenPort is > 0 ? liveIface.WireGuard.ListenPort : null);

            profileDtos[i] = new WireGuardProfileDto(
                Id: stored.Id,
                InterfaceName: stored.InterfaceName,
                DisplayName: stored.DisplayName,
                Mode: stored.Mode,
                Enabled: stored.Enabled,
                IsUp: isUp,
                ListenPort: effectiveListenPort,
                Addresses: stored.Addresses,
                ClientPoolCidr: stored.ClientPoolCidr,
                Mtu: stored.Mtu ?? (hasLive ? liveIface!.Mtu : null),
                DnsServers: stored.DnsServers,
                PublicEndpoint: stored.PublicEndpoint,
                EnableNatMasquerade: stored.EnableNatMasquerade,
                NatOutInterface: stored.NatOutInterface,
                AllowLanForwarding: stored.AllowLanForwarding,
                TableMode: stored.TableMode,
                CustomTable: stored.CustomTable,
                PublicKey: stored.PublicKey,
                RxBytes: ifaceRx,
                TxBytes: ifaceTx,
                Peers: peerDtos,
                Version: stored.Version,
                UpdatedAtMs: stored.UpdatedAtMs);
        }

        return new NetworkOverviewResponse(
            HostAgentConnected: connected,
            Caller: new CallerSummaryDto(caller.Username, caller.IsAdmin, caller.SudoActive),
            PrimaryPersistenceBackend: string.IsNullOrWhiteSpace(snapshot.PrimaryPersistenceBackend)
                ? "unmanaged"
                : snapshot.PrimaryPersistenceBackend,
            ManagementInterfaces: snapshot.ManagementInterfaces ?? [],
            PendingRollback: snapshot.PendingRollback,
            Interfaces: normalizedInterfaces,
            WireGuardProfiles: profileDtos,
            Routes: snapshot.Routes ?? [],
            DnsServers: snapshot.DnsServers ?? [],
            SampledAtMs: nowMs);
    }

    /// <summary>
    /// 解密私库接口私钥与已启用对端的预共享密钥以构建发往内核 wg/apply 的内存请求载荷
    /// </summary>
    /// <param name="iface">私库保存的加密接口档案</param>
    /// <param name="knownPlainPrivateKey">若当前刚生成或导入已知私钥明文则直接复用</param>
    /// <param name="requireConfirm">是否启用 30 秒回滚确认</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>发往内核 /sdk/v1/host/net/wg/apply 的请求载荷</returns>
    private async Task<KernelWireGuardApplyRequest> BuildKernelApplyRequestAsync(
        StoredWireGuardInterface iface,
        string? knownPlainPrivateKey,
        bool requireConfirm,
        CancellationToken ct)
    {
        var plainPriv = !string.IsNullOrWhiteSpace(knownPlainPrivateKey)
            ? knownPlainPrivateKey
            : await _vault.DecryptAsync(iface.EncryptedPrivateKey, BuildInterfaceKeyAad(iface.Id), ct).ConfigureAwait(false);

        var enabledPeers = iface.Peers.Where(static p => p.Enabled).ToArray();
        var peerSpecs = new KernelWireGuardPeerApplySpec[enabledPeers.Length];
        for (var i = 0; i < enabledPeers.Length; i++)
        {
            var p = enabledPeers[i];
            var plainPsk = !string.IsNullOrWhiteSpace(p.EncryptedPresharedKey)
                ? await _vault.DecryptAsync(p.EncryptedPresharedKey, BuildPeerPskAad(p.Id), ct).ConfigureAwait(false)
                : null;

            peerSpecs[i] = new KernelWireGuardPeerApplySpec(
                PublicKey: p.PublicKey,
                PresharedKey: plainPsk,
                AllowedIps: p.AllowedIps,
                Endpoint: p.Endpoint,
                PersistentKeepaliveSec: p.PersistentKeepaliveSec ?? 0);
        }

        return new KernelWireGuardApplyRequest(
            InterfaceName: iface.InterfaceName,
            PrivateKey: plainPriv,
            ListenPort: iface.ListenPort,
            Addresses: iface.Addresses,
            Mtu: iface.Mtu,
            DnsServers: iface.DnsServers,
            TableMode: iface.TableMode,
            CustomTable: iface.CustomTable,
            EnableNatMasquerade: iface.EnableNatMasquerade,
            NatOutInterface: iface.NatOutInterface,
            AllowLanForwarding: iface.AllowLanForwarding,
            RequireConfirm: requireConfirm,
            Peers: peerSpecs);
    }

    /// <summary>
    /// 结合组网模式与现有对端占用情况解析对端 assignedIp 与 allowedIps
    /// </summary>
    /// <param name="iface">所属 WireGuard 接口记录</param>
    /// <param name="rawAssignedIp">可选显式指定的客户端分配 IP</param>
    /// <param name="rawAllowedIps">可选允许路由 CIDR 数组</param>
    /// <param name="excludePeerId">更新对端时排除自身 ID 的地址占用检查</param>
    /// <returns>规范化后的 assignedIp 与 allowedIps</returns>
    private static (string? AssignedIp, string[] AllowedIps) ResolvePeerAddressing(
        StoredWireGuardInterface iface,
        string? rawAssignedIp,
        string[]? rawAllowedIps,
        string? excludePeerId)
    {
        var cleanAllowed = (rawAllowedIps ?? [])
            .Where(static s => !string.IsNullOrWhiteSpace(s))
            .Select(static s => WireGuardCryptoAndIpam.NormalizeCidr(s, allowSingleHostWithoutSlash: true))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var occupied = iface.Peers
            .Where(p => !string.Equals(p.Id, excludePeerId, StringComparison.Ordinal))
            .SelectMany(static p => p.AssignedIp is not null ? p.AllowedIps.Append(p.AssignedIp) : p.AllowedIps)
            .ToArray();

        string? assignedIp = null;
        if (!string.IsNullOrWhiteSpace(rawAssignedIp))
        {
            assignedIp = WireGuardCryptoAndIpam.NormalizeCidr(rawAssignedIp, allowSingleHostWithoutSlash: true);
            if (occupied.Contains(assignedIp, StringComparer.OrdinalIgnoreCase))
            {
                throw NetworkError.Conflict(
                    "peer_ip_conflict",
                    $"隧道地址 {assignedIp} 已被其他对端占用",
                    $"Tunnel IP {assignedIp} is already assigned to another peer");
            }

            if (!cleanAllowed.Contains(assignedIp, StringComparer.OrdinalIgnoreCase))
            {
                cleanAllowed.Insert(0, assignedIp);
            }
        }
        else if (iface.Mode == "hub" && cleanAllowed.Count == 0)
        {
            assignedIp = WireGuardCryptoAndIpam.AllocateNextClientIpv4(iface.ClientPoolCidr, iface.Addresses, occupied);
            cleanAllowed.Add(assignedIp);
        }
        else if (iface.Mode == "hub")
        {
            assignedIp = cleanAllowed.FirstOrDefault(static c =>
                c.EndsWith("/32", StringComparison.Ordinal) || c.EndsWith("/128", StringComparison.Ordinal));
        }

        if (cleanAllowed.Count == 0)
        {
            throw NetworkError.Invalid(
                "allowed_ips_required",
                "对端必须至少包含一条有效的 AllowedIPs 网段",
                "Peer requires at least one valid AllowedIPs CIDR");
        }

        return (assignedIp, cleanAllowed.ToArray());
    }

    /// <summary>
    /// 强制核验交互式写操作调用方同时具备管理员身份与有效短时 Sudo 提权会话
    /// </summary>
    /// <param name="caller">当前调用方身份</param>
    /// <param name="action">审计动作名</param>
    /// <param name="target">审计目标名</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>核验完成任务</returns>
    private async Task RequireElevatedAdminAsync(
        MistyBerryCallerIdentity caller,
        string action,
        string target,
        CancellationToken ct)
    {
        _ = ct;
        if (!caller.IsAdmin)
        {
            await TryWriteAuditAsync(caller, action, target, "denied", "not_admin").ConfigureAwait(false);
            throw NetworkError.AdminRequired();
        }

        if (!caller.SudoActive)
        {
            await TryWriteAuditAsync(caller, action, target, "denied", "sudo_inactive").ConfigureAwait(false);
            throw NetworkError.SudoRequired();
        }
    }

    /// <summary>
    /// 限时写入结构化系统审计事件, 审计通道瞬态异常时不覆盖主操作结果
    /// </summary>
    /// <param name="caller">操作账号身份</param>
    /// <param name="action">动作名称</param>
    /// <param name="target">目标网卡或节点标识</param>
    /// <param name="outcome">执行结果 (success, failed, denied)</param>
    /// <param name="detail">脱敏细节</param>
    /// <returns>审计记录任务</returns>
    private async Task TryWriteAuditAsync(
        MistyBerryCallerIdentity caller,
        string action,
        string target,
        string outcome,
        string detail)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            var client = !string.IsNullOrWhiteSpace(caller.TraceId)
                ? _sdk.WithCallerTrace(caller.TraceId)
                : _sdk;
            var fullDetail = string.IsNullOrEmpty(detail)
                ? $"actor={caller.Username}({caller.AccountId.ToString(CultureInfo.InvariantCulture)})"
                : $"actor={caller.Username}({caller.AccountId.ToString(CultureInfo.InvariantCulture)}),{detail}";
            await client.WriteAuditAsync(
                new MistyBerrySdkAuditWriteRequest("network", action, target, outcome, fullDetail),
                cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is MistyBerrySdkException or HttpRequestException or OperationCanceledException or IOException)
        {
            // 审计写入失败不阻断已完成的宿主机网络状态响应
        }
    }

    /// <summary>
    /// 选择尚未被既有 WireGuard 档案占用的下一个默认 UDP 监听端口
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>空闲的默认 UDP 监听端口号</returns>
    private async Task<int> PickNextAvailableListenPortAsync(CancellationToken ct)
    {
        var existing = await _store.ListInterfacesAsync(ct).ConfigureAwait(false);
        var usedPorts = existing
            .Where(static i => i.ListenPort.HasValue)
            .Select(static i => i.ListenPort!.Value)
            .ToHashSet();

        for (var port = DefaultWireGuardStartPort; port < DefaultWireGuardStartPort + 500; port++)
        {
            if (!usedPorts.Contains(port))
            {
                return port;
            }
        }

        return DefaultWireGuardStartPort;
    }

    /// <summary>
    /// 判断指定 WireGuard 档案是否包含已启用的全局默认路由对端 (0.0.0.0/0 或 ::/0)
    /// </summary>
    /// <param name="iface">待检查的 WireGuard 档案</param>
    /// <returns>存在全局路由时返回 true</returns>
    private static bool HasGlobalDefaultRoute(StoredWireGuardInterface iface) =>
        iface.Peers.Any(static p => p.Enabled && p.AllowedIps.Any(static cidr =>
            cidr.Equals("0.0.0.0/0", StringComparison.Ordinal) ||
            cidr.Equals("::/0", StringComparison.Ordinal)));

    /// <summary>
    /// 根据导入的 .conf 内容特征或用户指定值推导 WireGuard 组网模式
    /// </summary>
    /// <param name="parsed">已解析的 .conf 结构</param>
    /// <param name="requestedMode">可选显式指定的模式</param>
    /// <returns>合法模式标识 (hub, site-to-site 或 client)</returns>
    private static string InferModeFromParsedConfig(ParsedWireGuardConfig parsed, string? requestedMode)
    {
        if (!string.IsNullOrWhiteSpace(requestedMode))
        {
            return NormalizeChoice(
                requestedMode,
                ["hub", "site-to-site", "client"],
                "client",
                "invalid_wg_mode",
                "组网模式仅支持 hub, site-to-site 或 client",
                "WireGuard mode must be 'hub', 'site-to-site' or 'client'");
        }

        if (parsed.Peers.Any(static p => p.AllowedIps.Any(static c => c is "0.0.0.0/0" or "::/0")))
        {
            return "client";
        }

        if (parsed.ListenPort.HasValue && parsed.Peers.All(static p => string.IsNullOrEmpty(p.Endpoint)))
        {
            return "hub";
        }

        return "site-to-site";
    }

    /// <summary>
    /// 规范化显示名称并截断超长空白
    /// </summary>
    /// <param name="rawName">输入名称</param>
    /// <param name="fallback">为空时的回退名称</param>
    /// <returns>长度在 1 到 64 之间的显示名称</returns>
    private static string NormalizeDisplayName(string? rawName, string fallback)
    {
        var trimmed = rawName?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return fallback;
        }

        if (trimmed.Length > 64)
        {
            throw NetworkError.Invalid("name_too_long", "名称长度不能超过 64 个字符", "Display name must not exceed 64 characters");
        }

        return trimmed;
    }

    /// <summary>
    /// 校验枚举型字符串取值
    /// </summary>
    /// <param name="raw">输入值</param>
    /// <param name="allowed">允许的小写枚举值列表</param>
    /// <param name="defaultValue">为空时的默认值</param>
    /// <param name="errorCode">校验失败错误码</param>
    /// <param name="zhMessage">中文错误说明</param>
    /// <param name="enMessage">英文错误说明</param>
    /// <returns>规范化的小写枚举字符串</returns>
    private static string NormalizeChoice(
        string? raw,
        ReadOnlySpan<string> allowed,
        string defaultValue,
        string errorCode,
        string zhMessage,
        string enMessage)
    {
        var candidate = string.IsNullOrWhiteSpace(raw) ? defaultValue : raw.Trim().ToLowerInvariant();
        foreach (var item in allowed)
        {
            if (string.Equals(candidate, item, StringComparison.Ordinal))
            {
                return item;
            }
        }

        throw NetworkError.Invalid(errorCode, zhMessage, enMessage);
    }

    /// <summary>
    /// 校验可选 WireGuard MTU (1280..9000)
    /// </summary>
    /// <param name="mtu">待校验 MTU 值</param>
    private static void ValidateOptionalWireGuardMtu(int? mtu)
    {
        if (mtu.HasValue && (mtu.Value < 1280 || mtu.Value > 9000))
        {
            throw NetworkError.Invalid(
                "invalid_mtu",
                "WireGuard 隧道 MTU 必须在 1280 到 9000 之间",
                "WireGuard tunnel MTU must be between 1280 and 9000");
        }
    }

    /// <summary>
    /// 校验可选 UDP/TCP 端口号位于 1..65535 区间
    /// </summary>
    /// <param name="port">待校验端口</param>
    /// <param name="errorCode">错误码</param>
    /// <param name="zhMessage">中文错误说明</param>
    /// <param name="enMessage">英文错误说明</param>
    private static void ValidateOptionalPort(int? port, string errorCode, string zhMessage, string enMessage)
    {
        if (port.HasValue && (port.Value < 1 || port.Value > 65535))
        {
            throw NetworkError.Invalid(errorCode, zhMessage, enMessage);
        }
    }

    /// <summary>
    /// 校验并规范化策略路由表模式与自定义表号
    /// </summary>
    /// <param name="rawTableMode">输入的 tableMode</param>
    /// <param name="customTable">输入的自定义表号</param>
    /// <returns>规范化的 tableMode 与 customTable</returns>
    private static (string TableMode, int? CustomTable) NormalizeTablePolicy(string? rawTableMode, int? customTable)
    {
        var mode = NormalizeChoice(
            rawTableMode,
            ["auto", "off", "custom"],
            "auto",
            "invalid_table_mode",
            "路由表策略仅支持 auto, off 或 custom",
            "Routing table mode must be 'auto', 'off' or 'custom'");

        if (mode == "custom")
        {
            if (customTable is not (>= 1 and <= 65535))
            {
                throw NetworkError.Invalid(
                    "invalid_custom_table",
                    "自定义策略路由表编号必须在 1 到 65535 之间",
                    "Custom routing table number must be between 1 and 65535");
            }

            return ("custom", customTable);
        }

        return (mode, null);
    }

    /// <summary>
    /// 校验并去重纯 IP 地址数组
    /// </summary>
    /// <param name="rawIps">输入 IP 列表</param>
    /// <returns>规范化后的 IP 数组</returns>
    private static string[] NormalizeIpArray(string[]? rawIps) =>
        (rawIps ?? [])
            .Where(static s => !string.IsNullOrWhiteSpace(s))
            .Select(static s => WireGuardCryptoAndIpam.NormalizeIpAddress(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    /// <summary>
    /// 校验并去重 CIDR 地址数组
    /// </summary>
    /// <param name="rawCidrs">输入 CIDR 列表</param>
    /// <param name="required">是否要求至少包含一项</param>
    /// <returns>规范化后的 CIDR 数组</returns>
    private static string[] NormalizeCidrArray(string[]? rawCidrs, bool required)
    {
        var list = (rawCidrs ?? [])
            .Where(static s => !string.IsNullOrWhiteSpace(s))
            .Select(static s => WireGuardCryptoAndIpam.NormalizeCidr(s, allowSingleHostWithoutSlash: false))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (required && list.Length == 0)
        {
            throw NetworkError.Invalid(
                "address_required",
                "请至少配置一个有效的接口 CIDR 地址 (例如 10.66.66.1/24)",
                "At least one valid interface CIDR address is required (e.g. 10.66.66.1/24)");
        }

        return list;
    }

    /// <summary>
    /// 校验并归一化保活间隔秒数 (0 或负数视为关闭返回 null)
    /// </summary>
    /// <param name="keepalive">输入的保活秒数</param>
    /// <returns>规范化后的正整数秒数或 null</returns>
    private static int? NormalizeKeepalive(int? keepalive)
    {
        if (!keepalive.HasValue || keepalive.Value == 0)
        {
            return null;
        }

        if (keepalive.Value < 0 || keepalive.Value > 65535)
        {
            throw NetworkError.Invalid(
                "invalid_keepalive",
                "保活间隔秒数必须在 0 到 65535 之间",
                "PersistentKeepalive must be between 0 and 65535 seconds");
        }

        return keepalive.Value;
    }

    /// <summary>
    /// 生成绑定接口私钥字段的 AES-GCM AAD 认证上下文
    /// </summary>
    /// <param name="interfaceId">接口主键 ID</param>
    /// <returns>接口私钥 AAD 字符串</returns>
    private static string BuildInterfaceKeyAad(string interfaceId) => $"wg-iface-priv:{interfaceId}";

    /// <summary>
    /// 生成绑定对端预共享密钥字段的 AES-GCM AAD 认证上下文
    /// </summary>
    /// <param name="peerId">对端主键 ID</param>
    /// <returns>预共享密钥 AAD 字符串</returns>
    private static string BuildPeerPskAad(string peerId) => $"wg-peer-psk:{peerId}";

    /// <summary>
    /// 生成绑定对端托管客户端私钥字段的 AES-GCM AAD 认证上下文
    /// </summary>
    /// <param name="peerId">对端主键 ID</param>
    /// <returns>客户端私钥 AAD 字符串</returns>
    private static string BuildPeerClientKeyAad(string peerId) => $"wg-peer-client-priv:{peerId}";
}
