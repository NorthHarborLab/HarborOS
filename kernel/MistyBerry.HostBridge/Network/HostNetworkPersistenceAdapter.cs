using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace MistyBerry.HostBridge.Network;

/// <summary>
/// 表示网络变更失败, 手动撤销或 30 秒死人开关超时后用于恢复宿主机原持久化文件与运行时状态的回滚动作契约
/// </summary>
internal interface INetworkRollbackAction
{
    /// <summary>
    /// 执行原子回滚恢复原配置文件, 持久化守护进程状态及内核运行时 IP 与路由
    /// </summary>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>表示回滚完成的任务</returns>
    Task RestoreAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// 适配 NetworkManager, systemd-networkd, netplan 与 ifupdown 四类宿主机持久化后端的配置生成, 运行时同步及完整备份回滚
/// </summary>
public sealed class HostNetworkPersistenceAdapter
{
    /// <summary>
    /// 定义 Netplan 强制要求的仅属主可读写 POSIX 权限位 0600
    /// </summary>
    public const UnixFileMode NetplanSecureFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>
    /// 定义常规系统网络配置文件的标准 POSIX 权限位 0644
    /// </summary>
    public const UnixFileMode StandardConfigFileMode =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;

    /// <summary>
    /// 保存注入的宿主机文件系统与命令执行环境
    /// </summary>
    private readonly IHostNetworkEnvironment _env;

    /// <summary>
    /// 初始化宿主机网络持久化与运行时同步适配器
    /// </summary>
    /// <param name="env">宿主机文件系统与命令执行环境</param>
    public HostNetworkPersistenceAdapter(IHostNetworkEnvironment env)
    {
        ArgumentNullException.ThrowIfNull(env);
        _env = env;
    }

    /// <summary>
    /// 生成 systemd-networkd 网卡配置文件 /etc/systemd/network/90-mistyberry-iface.network 的标准 INI 文本
    /// </summary>
    /// <param name="request">已校验并规范化后的物理网卡配置请求</param>
    /// <returns>完整的 systemd.network 单元文本</returns>
    public static string BuildSystemdNetworkUnitContent(HostNetNicApplyRequest request)
    {
        var spec = NormalizeRequest(request);
        var sb = new StringBuilder();
        sb.AppendLine("# Managed by MistyBerry HostBridge");
        sb.AppendLine("[Match]");
        sb.AppendLine($"Name={spec.InterfaceName}");
        sb.AppendLine();
        sb.AppendLine("[Link]");
        sb.AppendLine("RequiredForOnline=no");
        sb.AppendLine(spec.IsUp ? "ActivationPolicy=up" : "ActivationPolicy=down");
        if (spec.Mtu.HasValue)
        {
            sb.AppendLine($"MTUBytes={spec.Mtu.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        sb.AppendLine();
        sb.AppendLine("[Network]");
        if (string.Equals(spec.Ipv4Mode, "dhcp", StringComparison.Ordinal))
        {
            sb.AppendLine(string.Equals(spec.Ipv6Mode, "auto", StringComparison.Ordinal) ? "DHCP=yes" : "DHCP=ipv4");
        }
        else
        {
            sb.AppendLine("DHCP=no");
            foreach (var cidr in spec.StaticIpv4Cidrs)
            {
                sb.AppendLine($"Address={cidr}");
            }

            if (!string.IsNullOrEmpty(spec.GatewayIpv4))
            {
                sb.AppendLine($"Gateway={spec.GatewayIpv4}");
            }
        }

        if (string.Equals(spec.Ipv6Mode, "auto", StringComparison.Ordinal))
        {
            sb.AppendLine("IPv6AcceptRA=yes");
            sb.AppendLine("LinkLocalAddressing=yes");
        }
        else if (string.Equals(spec.Ipv6Mode, "static", StringComparison.Ordinal))
        {
            sb.AppendLine("IPv6AcceptRA=no");
            sb.AppendLine("LinkLocalAddressing=ipv6");
            foreach (var cidr6 in spec.StaticIpv6Cidrs)
            {
                sb.AppendLine($"Address={cidr6}");
            }

            if (!string.IsNullOrEmpty(spec.GatewayIpv6))
            {
                sb.AppendLine($"Gateway={spec.GatewayIpv6}");
            }
        }
        else
        {
            sb.AppendLine("IPv6AcceptRA=no");
            sb.AppendLine("LinkLocalAddressing=ipv4");
        }

        foreach (var dns in spec.DnsServers)
        {
            sb.AppendLine($"DNS={dns}");
        }

        return sb.ToString();
    }

    /// <summary>
    /// 生成 Netplan 网卡配置文件 /etc/netplan/90-mistyberry-iface.yaml 的 version 2 YAML 文本
    /// </summary>
    /// <param name="request">已校验并规范化后的物理网卡配置请求</param>
    /// <returns>完整的 Netplan v2 YAML 文本</returns>
    public static string BuildNetplanYamlContent(HostNetNicApplyRequest request)
    {
        var spec = NormalizeRequest(request);
        var sb = new StringBuilder();
        sb.AppendLine("# Managed by MistyBerry HostBridge");
        sb.AppendLine("network:");
        sb.AppendLine("  version: 2");
        sb.AppendLine("  ethernets:");
        sb.AppendLine($"    {spec.InterfaceName}:");
        if (!spec.IsUp)
        {
            sb.AppendLine("      activation-mode: off");
        }

        if (spec.Mtu.HasValue)
        {
            sb.AppendLine($"      mtu: {spec.Mtu.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        var isDhcp4 = string.Equals(spec.Ipv4Mode, "dhcp", StringComparison.Ordinal);
        var isAuto6 = string.Equals(spec.Ipv6Mode, "auto", StringComparison.Ordinal);
        sb.AppendLine($"      dhcp4: {(isDhcp4 ? "true" : "false")}");
        sb.AppendLine($"      dhcp6: {(isAuto6 ? "true" : "false")}");
        sb.AppendLine($"      accept-ra: {(isAuto6 ? "true" : "false")}");
        if (string.Equals(spec.Ipv6Mode, "disabled", StringComparison.Ordinal))
        {
            sb.AppendLine("      link-local: []");
        }

        var allStaticCidrs = new List<string>();
        if (!isDhcp4)
        {
            allStaticCidrs.AddRange(spec.StaticIpv4Cidrs);
        }

        if (string.Equals(spec.Ipv6Mode, "static", StringComparison.Ordinal))
        {
            allStaticCidrs.AddRange(spec.StaticIpv6Cidrs);
        }

        if (allStaticCidrs.Count > 0)
        {
            sb.AppendLine("      addresses:");
            foreach (var cidr in allStaticCidrs)
            {
                sb.AppendLine($"        - \"{cidr}\"");
            }
        }

        var hasGw4 = !isDhcp4 && !string.IsNullOrEmpty(spec.GatewayIpv4);
        var hasGw6 = string.Equals(spec.Ipv6Mode, "static", StringComparison.Ordinal) && !string.IsNullOrEmpty(spec.GatewayIpv6);
        if (hasGw4 || hasGw6)
        {
            sb.AppendLine("      routes:");
            if (hasGw4)
            {
                sb.AppendLine("        - to: default");
                sb.AppendLine($"          via: \"{spec.GatewayIpv4}\"");
            }

            if (hasGw6)
            {
                sb.AppendLine("        - to: \"::/0\"");
                sb.AppendLine($"          via: \"{spec.GatewayIpv6}\"");
            }
        }

        if (spec.DnsServers.Length > 0)
        {
            sb.AppendLine("      nameservers:");
            sb.AppendLine("        addresses:");
            foreach (var dns in spec.DnsServers)
            {
                sb.AppendLine($"          - \"{dns}\"");
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// 生成 Debian ifupdown 网卡配置文件 /etc/network/interfaces.d/mistyberry-iface.cfg 的标准文本
    /// </summary>
    /// <param name="request">已校验并规范化后的物理网卡配置请求</param>
    /// <returns>完整的 ifupdown 配置段落文本</returns>
    public static string BuildIfupdownConfigContent(HostNetNicApplyRequest request)
    {
        var spec = NormalizeRequest(request);
        var sb = new StringBuilder();
        sb.AppendLine("# Managed by MistyBerry HostBridge");
        if (spec.IsUp)
        {
            sb.AppendLine($"auto {spec.InterfaceName}");
        }

        if (string.Equals(spec.Ipv4Mode, "dhcp", StringComparison.Ordinal))
        {
            sb.AppendLine($"iface {spec.InterfaceName} inet dhcp");
            if (spec.Mtu.HasValue)
            {
                sb.AppendLine($"    mtu {spec.Mtu.Value.ToString(CultureInfo.InvariantCulture)}");
            }

            if (spec.DnsServers.Length > 0)
            {
                sb.AppendLine($"    dns-nameservers {string.Join(' ', spec.DnsServers)}");
            }
        }
        else
        {
            for (var i = 0; i < spec.StaticIpv4Cidrs.Length; i++)
            {
                sb.AppendLine($"iface {spec.InterfaceName} inet static");
                sb.AppendLine($"    address {spec.StaticIpv4Cidrs[i]}");
                if (i == 0)
                {
                    if (!string.IsNullOrEmpty(spec.GatewayIpv4))
                    {
                        sb.AppendLine($"    gateway {spec.GatewayIpv4}");
                    }

                    if (spec.Mtu.HasValue)
                    {
                        sb.AppendLine($"    mtu {spec.Mtu.Value.ToString(CultureInfo.InvariantCulture)}");
                    }

                    if (spec.DnsServers.Length > 0)
                    {
                        sb.AppendLine($"    dns-nameservers {string.Join(' ', spec.DnsServers)}");
                    }
                }
            }
        }

        if (string.Equals(spec.Ipv6Mode, "auto", StringComparison.Ordinal))
        {
            sb.AppendLine();
            sb.AppendLine($"iface {spec.InterfaceName} inet6 auto");
        }
        else if (string.Equals(spec.Ipv6Mode, "static", StringComparison.Ordinal))
        {
            for (var i = 0; i < spec.StaticIpv6Cidrs.Length; i++)
            {
                sb.AppendLine();
                sb.AppendLine($"iface {spec.InterfaceName} inet6 static");
                sb.AppendLine($"    address {spec.StaticIpv6Cidrs[i]}");
                if (i == 0 && !string.IsNullOrEmpty(spec.GatewayIpv6))
                {
                    sb.AppendLine($"    gateway {spec.GatewayIpv6}");
                }
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// 校验物理网卡配置请求并备份原文件及运行时状态, 写入检测到的宿主机持久化后端并同步内核运行时链路与地址
    /// </summary>
    /// <param name="request">物理网卡应用请求</param>
    /// <param name="currentIface">目标网卡当前采样快照</param>
    /// <param name="primaryBackend">宿主机主持久化后端标识</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>可在超时或失败时原样恢复配置与运行时的回滚检查点</returns>
    internal async Task<INetworkRollbackAction> ApplyNicConfigurationAsync(
        HostNetNicApplyRequest request,
        HostNetInterfaceSnapshot currentIface,
        string primaryBackend,
        CancellationToken cancellationToken = default)
    {
        if (!_env.HasPrivilege())
        {
            throw new HostBridgeException(
                503,
                "host_agent_required",
                "修改宿主机物理网卡持久化配置需要连接 root 特权守护进程 MistyBerry.HostAgent");
        }

        var spec = NormalizeRequest(request);
        var backend = ResolveEffectiveBackend(currentIface.PersistenceBackend, primaryBackend);
        var fileBackups = new List<BackedUpFile>();
        NmRollbackContext? nmBackup = null;

        try
        {
            switch (backend)
            {
                case "network-manager":
                    nmBackup = await ApplyNetworkManagerAsync(spec, currentIface, fileBackups, cancellationToken)
                        .ConfigureAwait(false);
                    break;
                case "systemd-networkd":
                    await ApplySystemdNetworkdAsync(spec, fileBackups, cancellationToken).ConfigureAwait(false);
                    break;
                case "netplan":
                    await ApplyNetplanAsync(spec, fileBackups, cancellationToken).ConfigureAwait(false);
                    break;
                case "ifupdown":
                    await ApplyIfupdownAsync(spec, currentIface, fileBackups, cancellationToken).ConfigureAwait(false);
                    break;
                default:
                    await SyncRuntimeIpStateAsync(spec, currentIface, cancellationToken).ConfigureAwait(false);
                    break;
            }
        }
        catch
        {
            var emergencyRollback = new NicRollbackCheckpoint(_env, backend, currentIface, fileBackups, nmBackup);
            try
            {
                await emergencyRollback.RestoreAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception)
            {
            }

            throw;
        }

        return new NicRollbackCheckpoint(_env, backend, currentIface, fileBackups, nmBackup);
    }

    /// <summary>
    /// 严格校验并规范化网卡配置变更请求中的全部模式, MTU, CIDR, 网关与 DNS 字段
    /// </summary>
    /// <param name="request">原始网卡配置请求</param>
    /// <returns>校验通过并规范化后的配置规格</returns>
    internal static NormalizedNicSpec NormalizeRequest(HostNetNicApplyRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var ifaceName = HostNetworkValidation.ValidateInterfaceName(request.InterfaceName);
        if (string.Equals(ifaceName, "lo", StringComparison.Ordinal))
        {
            throw new HostBridgeException(400, "nic_loopback_immutable", "禁止修改宿主机回环接口 lo");
        }

        var ipv4Mode = request.Ipv4Mode?.Trim().ToLowerInvariant() ?? "dhcp";
        if (ipv4Mode is not ("dhcp" or "static"))
        {
            throw new HostBridgeException(400, "invalid_ipv4_mode", "IPv4 模式仅支持 dhcp 或 static");
        }

        var ipv6Mode = request.Ipv6Mode?.Trim().ToLowerInvariant() ?? "auto";
        if (ipv6Mode is not ("auto" or "static" or "disabled"))
        {
            throw new HostBridgeException(400, "invalid_ipv6_mode", "IPv6 模式仅支持 auto, static 或 disabled");
        }

        if (request.Mtu.HasValue)
        {
            var minMtu = string.Equals(ipv6Mode, "disabled", StringComparison.Ordinal) ? 576 : 1280;
            if (request.Mtu.Value < minMtu || request.Mtu.Value > 9216)
            {
                throw new HostBridgeException(
                    400,
                    "invalid_mtu",
                    $"MTU 必须位于 {minMtu.ToString(CultureInfo.InvariantCulture)}..9216 字节范围内");
            }
        }

        var staticV4 = new List<string>();
        if (string.Equals(ipv4Mode, "static", StringComparison.Ordinal))
        {
            if (request.StaticIpv4Cidrs is null || request.StaticIpv4Cidrs.Length == 0)
            {
                throw new HostBridgeException(400, "static_ipv4_required", "静态 IPv4 模式至少需要配置一个 IPv4 CIDR 地址");
            }

            foreach (var rawCidr in request.StaticIpv4Cidrs)
            {
                var (_, _, normalized) = HostNetworkValidation.ValidateCidr(rawCidr, AddressFamily.InterNetwork, "invalid_ipv4_cidr");
                if (!staticV4.Contains(normalized, StringComparer.Ordinal))
                {
                    staticV4.Add(normalized);
                }
            }
        }

        string? gatewayV4 = null;
        if (!string.IsNullOrWhiteSpace(request.GatewayIpv4))
        {
            gatewayV4 = HostNetworkValidation.ValidateIpAddress(request.GatewayIpv4, AddressFamily.InterNetwork, "invalid_gateway_ipv4");
        }

        var staticV6 = new List<string>();
        if (string.Equals(ipv6Mode, "static", StringComparison.Ordinal))
        {
            if (request.StaticIpv6Cidrs is null || request.StaticIpv6Cidrs.Length == 0)
            {
                throw new HostBridgeException(400, "static_ipv6_required", "静态 IPv6 模式至少需要配置一个 IPv6 CIDR 地址");
            }

            foreach (var rawCidr6 in request.StaticIpv6Cidrs)
            {
                var (_, _, normalized6) = HostNetworkValidation.ValidateCidr(rawCidr6, AddressFamily.InterNetworkV6, "invalid_ipv6_cidr");
                if (!staticV6.Contains(normalized6, StringComparer.Ordinal))
                {
                    staticV6.Add(normalized6);
                }
            }
        }

        string? gatewayV6 = null;
        if (!string.IsNullOrWhiteSpace(request.GatewayIpv6))
        {
            gatewayV6 = HostNetworkValidation.ValidateIpAddress(request.GatewayIpv6, AddressFamily.InterNetworkV6, "invalid_gateway_ipv6");
        }

        var dnsList = new List<string>();
        if (request.DnsServers is not null)
        {
            foreach (var rawDns in request.DnsServers)
            {
                if (string.IsNullOrWhiteSpace(rawDns))
                {
                    continue;
                }

                var validDns = HostNetworkValidation.ValidateIpAddress(rawDns, expectedFamily: null, "invalid_dns_server");
                if (!dnsList.Contains(validDns, StringComparer.Ordinal))
                {
                    dnsList.Add(validDns);
                }
            }
        }

        return new NormalizedNicSpec(
            InterfaceName: ifaceName,
            IsUp: request.IsUp,
            Mtu: request.Mtu,
            Ipv4Mode: ipv4Mode,
            StaticIpv4Cidrs: staticV4.ToArray(),
            GatewayIpv4: gatewayV4,
            Ipv6Mode: ipv6Mode,
            StaticIpv6Cidrs: staticV6.ToArray(),
            GatewayIpv6: gatewayV6,
            DnsServers: dnsList.ToArray());
    }

    /// <summary>
    /// 结合接口当前归属, 宿主机主后端及可用工具链决定写入目标持久化后端
    /// </summary>
    /// <param name="interfaceBackend">接口快照检测到的后端</param>
    /// <param name="primaryBackend">宿主机主持久化后端</param>
    /// <returns>选定的持久化后端名称</returns>
    private string ResolveEffectiveBackend(string interfaceBackend, string primaryBackend)
    {
        if (!string.IsNullOrWhiteSpace(interfaceBackend)
            && !string.Equals(interfaceBackend, "unmanaged", StringComparison.Ordinal))
        {
            return interfaceBackend;
        }

        if (!string.IsNullOrWhiteSpace(primaryBackend)
            && !string.Equals(primaryBackend, "unmanaged", StringComparison.Ordinal))
        {
            return primaryBackend;
        }

        if (_env.CommandExists("nmcli") && _env.DirectoryExists("/etc/NetworkManager"))
        {
            return "network-manager";
        }

        if (_env.CommandExists("netplan") || _env.DirectoryExists("/etc/netplan"))
        {
            return "netplan";
        }

        if (_env.CommandExists("networkctl") || _env.DirectoryExists("/etc/systemd/network"))
        {
            return "systemd-networkd";
        }

        if (_env.FileExists("/etc/network/interfaces") || _env.DirectoryExists("/etc/network/interfaces.d") || _env.CommandExists("ifup"))
        {
            return "ifupdown";
        }

        return "unmanaged";
    }

    /// <summary>
    /// 通过 nmcli connection modify 与 up/disconnect 应用 NetworkManager 持久化配置并记录连接回滚参数
    /// </summary>
    /// <param name="spec">规范化网卡配置</param>
    /// <param name="currentIface">当前接口快照</param>
    /// <param name="fileBackups">文件备份收集器</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>NetworkManager 回滚上下文</returns>
    private async Task<NmRollbackContext> ApplyNetworkManagerAsync(
        NormalizedNicSpec spec,
        HostNetInterfaceSnapshot currentIface,
        List<BackedUpFile> fileBackups,
        CancellationToken cancellationToken)
    {
        string? conId = null;
        var createdNew = false;

        var showRes = await _env.RunCommandAsync(
                "nmcli",
                ["-t", "-f", "NAME,UUID,DEVICE", "connection", "show"],
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        if (showRes.ExitCode == 0 && !string.IsNullOrWhiteSpace(showRes.StdOut))
        {
            foreach (var rawLine in showRes.StdOut.Split('\n'))
            {
                var cols = rawLine.Trim().Split(':');
                if (cols.Length >= 3 && string.Equals(cols[2].Trim(), spec.InterfaceName, StringComparison.Ordinal))
                {
                    conId = !string.IsNullOrWhiteSpace(cols[1]) ? cols[1].Trim() : cols[0].Trim();
                    var profilePath = $"/etc/NetworkManager/system-connections/{cols[0].Trim()}.nmconnection";
                    if (_env.FileExists(profilePath))
                    {
                        CaptureFileBackup(profilePath, fileBackups);
                    }

                    break;
                }
            }
        }

        if (string.IsNullOrEmpty(conId))
        {
            conId = $"mistyberry-{spec.InterfaceName}";
            createdNew = true;
            var addRes = await _env.RunCommandAsync(
                    "nmcli",
                    ["connection", "add", "type", "ethernet", "ifname", spec.InterfaceName, "con-name", conId],
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            EnsureCommandSucceeded(addRes, "nmcli_add_failed", "创建 NetworkManager 网卡连接档案失败");
        }

        var restoreArgs = BuildNmcliModifyArgs(conId, BuildSpecFromSnapshot(currentIface));
        var applyArgs = BuildNmcliModifyArgs(conId, spec);
        var modRes = await _env.RunCommandAsync("nmcli", applyArgs, cancellationToken: cancellationToken).ConfigureAwait(false);
        EnsureCommandSucceeded(modRes, "nmcli_modify_failed", "修改 NetworkManager 网卡配置失败");

        if (spec.IsUp)
        {
            var upRes = await _env.RunCommandAsync("nmcli", ["connection", "up", conId], cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            EnsureCommandSucceeded(upRes, "nmcli_up_failed", "激活 NetworkManager 网卡连接失败");
        }
        else
        {
            _ = await _env.RunCommandAsync("nmcli", ["device", "disconnect", spec.InterfaceName], cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            if (_env.CommandExists("ip"))
            {
                _ = await _env.RunCommandAsync("ip", ["link", "set", "dev", spec.InterfaceName, "down"], cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        return new NmRollbackContext(conId, createdNew, restoreArgs, currentIface.IsUp);
    }

    /// <summary>
    /// 写入 /etc/systemd/network/90-mistyberry-iface.network 并调用 networkctl reload/reconfigure 与运行时同步
    /// </summary>
    /// <param name="spec">规范化网卡配置</param>
    /// <param name="fileBackups">文件备份收集器</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>异步任务</returns>
    private async Task ApplySystemdNetworkdAsync(
        NormalizedNicSpec spec,
        List<BackedUpFile> fileBackups,
        CancellationToken cancellationToken)
    {
        var unitPath = $"/etc/systemd/network/90-mistyberry-{spec.InterfaceName}.network";
        CaptureFileBackup(unitPath, fileBackups);

        var content = BuildSystemdNetworkUnitContent(spec.ToRequest());
        _env.WriteAllText(unitPath, content, StandardConfigFileMode);

        if (_env.CommandExists("networkctl"))
        {
            var reloadRes = await _env.RunCommandAsync("networkctl", ["reload"], cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            EnsureCommandSucceeded(reloadRes, "networkctl_reload_failed", "执行 networkctl reload 失败");

            if (spec.IsUp)
            {
                var reconfRes = await _env.RunCommandAsync(
                        "networkctl",
                        ["reconfigure", spec.InterfaceName],
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                EnsureCommandSucceeded(reconfRes, "networkctl_reconfigure_failed", "执行 networkctl reconfigure 失败");
            }
        }

        if (!spec.IsUp && _env.CommandExists("ip"))
        {
            _ = await _env.RunCommandAsync("ip", ["link", "set", "dev", spec.InterfaceName, "down"], cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 以 0600 严格权限写入 /etc/netplan/90-mistyberry-iface.yaml 并顺序执行 netplan generate 与 netplan apply
    /// </summary>
    /// <param name="spec">规范化网卡配置</param>
    /// <param name="fileBackups">文件备份收集器</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>异步任务</returns>
    private async Task ApplyNetplanAsync(
        NormalizedNicSpec spec,
        List<BackedUpFile> fileBackups,
        CancellationToken cancellationToken)
    {
        var yamlPath = $"/etc/netplan/90-mistyberry-{spec.InterfaceName}.yaml";
        CaptureFileBackup(yamlPath, fileBackups);

        var yamlContent = BuildNetplanYamlContent(spec.ToRequest());
        _env.WriteAllText(yamlPath, yamlContent, NetplanSecureFileMode);

        if (_env.CommandExists("netplan"))
        {
            var genRes = await _env.RunCommandAsync("netplan", ["generate"], cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            if (genRes.ExitCode != 0)
            {
                var detail = FirstNonEmpty(genRes.StdErr, genRes.StdOut, "netplan generate 语法校验未通过");
                throw new HostBridgeException(400, "netplan_generate_failed", detail);
            }

            var applyRes = await _env.RunCommandAsync("netplan", ["apply"], timeoutMs: 30000, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            EnsureCommandSucceeded(applyRes, "netplan_apply_failed", "执行 netplan apply 失败");
        }

        if (!spec.IsUp && _env.CommandExists("ip"))
        {
            _ = await _env.RunCommandAsync("ip", ["link", "set", "dev", spec.InterfaceName, "down"], cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 写入 /etc/network/interfaces.d/mistyberry-iface.cfg, 确保主配置文件包含 source 指令并通过 ip 命令同步运行时状态
    /// </summary>
    /// <param name="spec">规范化网卡配置</param>
    /// <param name="currentIface">当前接口快照</param>
    /// <param name="fileBackups">文件备份收集器</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>异步任务</returns>
    private async Task ApplyIfupdownAsync(
        NormalizedNicSpec spec,
        HostNetInterfaceSnapshot currentIface,
        List<BackedUpFile> fileBackups,
        CancellationToken cancellationToken)
    {
        const string mainInterfacesPath = "/etc/network/interfaces";
        var dropInPath = $"/etc/network/interfaces.d/mistyberry-{spec.InterfaceName}.cfg";

        CaptureFileBackup(mainInterfacesPath, fileBackups);
        CaptureFileBackup(dropInPath, fileBackups);

        if (_env.FileExists(mainInterfacesPath))
        {
            var mainContent = _env.ReadAllText(mainInterfacesPath);
            if (!ContainsInterfacesDropInSource(mainContent))
            {
                var updatedMain = mainContent.TrimEnd() + "\nsource /etc/network/interfaces.d/*\n";
                _env.WriteAllText(mainInterfacesPath, updatedMain, _env.GetFileMode(mainInterfacesPath) ?? StandardConfigFileMode);
            }
        }
        else
        {
            _env.WriteAllText(mainInterfacesPath, "# Managed by MistyBerry HostBridge\nsource /etc/network/interfaces.d/*\n", StandardConfigFileMode);
        }

        var cfgContent = BuildIfupdownConfigContent(spec.ToRequest());
        _env.WriteAllText(dropInPath, cfgContent, StandardConfigFileMode);

        await SyncRuntimeIpStateAsync(spec, currentIface, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 通过 iproute2 与 ifup 命令将目标链路状态, MTU, IPv4/IPv6 CIDR 与默认网关无闪烁同步到内核运行时
    /// </summary>
    /// <param name="spec">目标网卡规格</param>
    /// <param name="previousState">变更前接口快照</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>异步任务</returns>
    private async Task SyncRuntimeIpStateAsync(
        NormalizedNicSpec spec,
        HostNetInterfaceSnapshot previousState,
        CancellationToken cancellationToken)
    {
        if (!_env.CommandExists("ip"))
        {
            return;
        }

        if (spec.Mtu.HasValue)
        {
            _ = await _env.RunCommandAsync(
                    "ip",
                    ["link", "set", "dev", spec.InterfaceName, "mtu", spec.Mtu.Value.ToString(CultureInfo.InvariantCulture)],
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        if (!spec.IsUp)
        {
            var downRes = await _env.RunCommandAsync(
                    "ip",
                    ["link", "set", "dev", spec.InterfaceName, "down"],
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            EnsureCommandSucceeded(downRes, "ip_link_down_failed", $"关闭网卡 {spec.InterfaceName} 失败");
            return;
        }

        var upRes = await _env.RunCommandAsync(
                "ip",
                ["link", "set", "dev", spec.InterfaceName, "up"],
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        EnsureCommandSucceeded(upRes, "ip_link_up_failed", $"启用网卡 {spec.InterfaceName} 失败");

        if (string.Equals(spec.Ipv4Mode, "static", StringComparison.Ordinal))
        {
            // 先添加新地址再摘除旧地址, 避免相同网段改 IP 时出现瞬时无地址断流
            foreach (var cidr in spec.StaticIpv4Cidrs)
            {
                var addrRes = await _env.RunCommandAsync(
                        "ip",
                        ["addr", "replace", cidr, "dev", spec.InterfaceName],
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                EnsureCommandSucceeded(addrRes, "ip_addr_apply_failed", $"绑定 IPv4 地址 {cidr} 失败");
            }

            foreach (var oldCidr in previousState.Ipv4Addresses)
            {
                if (!spec.StaticIpv4Cidrs.Contains(oldCidr, StringComparer.Ordinal))
                {
                    _ = await _env.RunCommandAsync(
                            "ip",
                            ["addr", "del", oldCidr, "dev", spec.InterfaceName],
                            cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            if (!string.IsNullOrEmpty(spec.GatewayIpv4))
            {
                var gwRes = await _env.RunCommandAsync(
                        "ip",
                        ["route", "replace", "default", "via", spec.GatewayIpv4, "dev", spec.InterfaceName],
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                EnsureCommandSucceeded(gwRes, "ip_route_apply_failed", $"设置默认 IPv4 网关 {spec.GatewayIpv4} 失败");
            }
        }
        else if (_env.CommandExists("ifup"))
        {
            _ = await _env.RunCommandAsync("ifup", ["--force", spec.InterfaceName], timeoutMs: 25000, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        if (string.Equals(spec.Ipv6Mode, "disabled", StringComparison.Ordinal))
        {
            if (_env.CommandExists("sysctl"))
            {
                _ = await _env.RunCommandAsync(
                        "sysctl",
                        ["-w", $"net.ipv6.conf.{spec.InterfaceName}.disable_ipv6=1"],
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        else
        {
            if (_env.CommandExists("sysctl"))
            {
                _ = await _env.RunCommandAsync(
                        "sysctl",
                        ["-w", $"net.ipv6.conf.{spec.InterfaceName}.disable_ipv6=0"],
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }

            if (string.Equals(spec.Ipv6Mode, "static", StringComparison.Ordinal))
            {
                foreach (var cidr6 in spec.StaticIpv6Cidrs)
                {
                    var addr6Res = await _env.RunCommandAsync(
                            "ip",
                            ["-6", "addr", "replace", cidr6, "dev", spec.InterfaceName],
                            cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                    EnsureCommandSucceeded(addr6Res, "ip6_addr_apply_failed", $"绑定 IPv6 地址 {cidr6} 失败");
                }

                if (!string.IsNullOrEmpty(spec.GatewayIpv6))
                {
                    _ = await _env.RunCommandAsync(
                            "ip",
                            ["-6", "route", "replace", "default", "via", spec.GatewayIpv6, "dev", spec.InterfaceName],
                            cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        if (spec.DnsServers.Length > 0 && _env.CommandExists("resolvectl"))
        {
            var dnsArgs = new List<string>(2 + spec.DnsServers.Length) { "dns", spec.InterfaceName };
            dnsArgs.AddRange(spec.DnsServers);
            _ = await _env.RunCommandAsync("resolvectl", dnsArgs, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 判断 /etc/network/interfaces 是否已包含加载 interfaces.d 子目录配置的指令
    /// </summary>
    /// <param name="content">主 interfaces 文件内容</param>
    /// <returns>已包含 source 或 source-directory 指令时返回 true</returns>
    private static bool ContainsInterfacesDropInSource(string content)
    {
        foreach (var rawLine in content.Split('\n'))
        {
            var trimmed = rawLine.Trim();
            if (trimmed.StartsWith('#'))
            {
                continue;
            }

            if ((trimmed.StartsWith("source ", StringComparison.Ordinal)
                 || trimmed.StartsWith("source-directory ", StringComparison.Ordinal))
                && trimmed.Contains("interfaces.d", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 为目标路径在修改前记录完整文本与权限备份快照
    /// </summary>
    /// <param name="path">目标文件绝对路径</param>
    /// <param name="backups">文件备份列表</param>
    private void CaptureFileBackup(string path, List<BackedUpFile> backups)
    {
        if (backups.Any(b => string.Equals(b.Path, path, StringComparison.Ordinal)))
        {
            return;
        }

        if (_env.FileExists(path))
        {
            backups.Add(new BackedUpFile(path, Existed: true, _env.ReadAllText(path), _env.GetFileMode(path)));
        }
        else
        {
            backups.Add(new BackedUpFile(path, Existed: false, Content: null, FileMode: null));
        }
    }

    /// <summary>
    /// 由变更前网卡快照反向构造规范化配置规格以便生成 nmcli 与 ip 回滚参数
    /// </summary>
    /// <param name="snapshot">变更前接口快照</param>
    /// <returns>对应的规范化配置规格</returns>
    private static NormalizedNicSpec BuildSpecFromSnapshot(HostNetInterfaceSnapshot snapshot)
    {
        var v4Mode = snapshot.Ipv4Mode is "static" && snapshot.Ipv4Addresses.Length > 0 ? "static" : "dhcp";
        var nonLinkLocalV6 = snapshot.Ipv6Addresses
            .Where(static c => !c.StartsWith("fe80:", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var v6Mode = snapshot.Ipv6Mode switch
        {
            "disabled" => "disabled",
            "static" when nonLinkLocalV6.Length > 0 => "static",
            _ => "auto",
        };

        return new NormalizedNicSpec(
            InterfaceName: snapshot.Name,
            IsUp: snapshot.IsUp,
            Mtu: snapshot.Mtu > 0 ? snapshot.Mtu : null,
            Ipv4Mode: v4Mode,
            StaticIpv4Cidrs: snapshot.Ipv4Addresses,
            GatewayIpv4: snapshot.GatewayIpv4,
            Ipv6Mode: v6Mode,
            StaticIpv6Cidrs: nonLinkLocalV6,
            GatewayIpv6: snapshot.GatewayIpv6,
            DnsServers: snapshot.DnsServers);
    }

    /// <summary>
    /// 构造 nmcli connection modify 的确定性参数数组
    /// </summary>
    /// <param name="connectionId">NM 连接 UUID 或名称</param>
    /// <param name="spec">目标配置规格</param>
    /// <returns>nmcli 参数列表</returns>
    private static string[] BuildNmcliModifyArgs(string connectionId, NormalizedNicSpec spec)
    {
        var v4Dns = new List<string>();
        var v6Dns = new List<string>();
        foreach (var dns in spec.DnsServers)
        {
            if (IPAddress.TryParse(dns, out var ip) && ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
                v6Dns.Add(dns);
            }
            else
            {
                v4Dns.Add(dns);
            }
        }

        var args = new List<string>(24)
        {
            "connection",
            "modify",
            connectionId,
            "connection.autoconnect",
            spec.IsUp ? "yes" : "no",
            "802-3-ethernet.mtu",
            spec.Mtu.HasValue ? spec.Mtu.Value.ToString(CultureInfo.InvariantCulture) : "auto",
        };

        if (string.Equals(spec.Ipv4Mode, "dhcp", StringComparison.Ordinal))
        {
            args.AddRange(["ipv4.method", "auto", "ipv4.addresses", string.Empty, "ipv4.gateway", string.Empty]);
            args.AddRange(["ipv4.dns", string.Join(' ', v4Dns), "ipv4.ignore-auto-dns", v4Dns.Count > 0 ? "yes" : "no"]);
        }
        else
        {
            args.AddRange([
                "ipv4.method",
                "manual",
                "ipv4.addresses",
                string.Join(',', spec.StaticIpv4Cidrs),
                "ipv4.gateway",
                spec.GatewayIpv4 ?? string.Empty,
                "ipv4.dns",
                string.Join(' ', v4Dns),
                "ipv4.ignore-auto-dns",
                "yes",
            ]);
        }

        if (string.Equals(spec.Ipv6Mode, "auto", StringComparison.Ordinal))
        {
            args.AddRange(["ipv6.method", "auto", "ipv6.addresses", string.Empty, "ipv6.gateway", string.Empty, "ipv6.dns", string.Join(' ', v6Dns)]);
        }
        else if (string.Equals(spec.Ipv6Mode, "static", StringComparison.Ordinal))
        {
            args.AddRange([
                "ipv6.method",
                "manual",
                "ipv6.addresses",
                string.Join(',', spec.StaticIpv6Cidrs),
                "ipv6.gateway",
                spec.GatewayIpv6 ?? string.Empty,
                "ipv6.dns",
                string.Join(' ', v6Dns),
            ]);
        }
        else
        {
            args.AddRange(["ipv6.method", "disabled", "ipv6.addresses", string.Empty, "ipv6.gateway", string.Empty]);
        }

        return args.ToArray();
    }

    /// <summary>
    /// 校验外部网络管理命令是否返回 0 退出码, 失败时抛出带详情的 HostBridgeException
    /// </summary>
    /// <param name="result">命令执行结果</param>
    /// <param name="errorCode">稳定错误码</param>
    /// <param name="fallbackMessage">默认中文错误说明</param>
    private static void EnsureCommandSucceeded(HostNetworkCommandResult result, string errorCode, string fallbackMessage)
    {
        if (result.ExitCode != 0)
        {
            var detail = FirstNonEmpty(result.StdErr, result.StdOut, fallbackMessage);
            throw new HostBridgeException(500, errorCode, detail);
        }
    }

    /// <summary>
    /// 按优先级返回首个非空去空白文本
    /// </summary>
    /// <param name="first">首选文本</param>
    /// <param name="second">次选文本</param>
    /// <param name="fallback">兜底文本</param>
    /// <returns>非空字符串</returns>
    private static string FirstNonEmpty(string? first, string? second, string fallback)
    {
        if (!string.IsNullOrWhiteSpace(first))
        {
            return first.Trim();
        }

        if (!string.IsNullOrWhiteSpace(second))
        {
            return second.Trim();
        }

        return fallback;
    }

    /// <summary>
    /// 表示已完成校验与格式规范化的单张物理网卡配置目标规格
    /// </summary>
    /// <param name="InterfaceName">接口名称</param>
    /// <param name="IsUp">目标启用状态</param>
    /// <param name="Mtu">可选 MTU</param>
    /// <param name="Ipv4Mode">IPv4 模式</param>
    /// <param name="StaticIpv4Cidrs">静态 IPv4 CIDR 列表</param>
    /// <param name="GatewayIpv4">默认 IPv4 网关</param>
    /// <param name="Ipv6Mode">IPv6 模式</param>
    /// <param name="StaticIpv6Cidrs">静态 IPv6 CIDR 列表</param>
    /// <param name="GatewayIpv6">默认 IPv6 网关</param>
    /// <param name="DnsServers">DNS 服务器列表</param>
    internal sealed record NormalizedNicSpec(
        string InterfaceName,
        bool IsUp,
        int? Mtu,
        string Ipv4Mode,
        string[] StaticIpv4Cidrs,
        string? GatewayIpv4,
        string Ipv6Mode,
        string[] StaticIpv6Cidrs,
        string? GatewayIpv6,
        string[] DnsServers)
    {
        /// <summary>
        /// 将规范化规格还原为标准契约请求对象
        /// </summary>
        /// <returns>标准网卡应用请求实例</returns>
        public HostNetNicApplyRequest ToRequest() =>
            new(
                InterfaceName: InterfaceName,
                IsUp: IsUp,
                Mtu: Mtu,
                Ipv4Mode: Ipv4Mode,
                StaticIpv4Cidrs: StaticIpv4Cidrs,
                GatewayIpv4: GatewayIpv4,
                Ipv6Mode: Ipv6Mode,
                StaticIpv6Cidrs: StaticIpv6Cidrs,
                GatewayIpv6: GatewayIpv6,
                DnsServers: DnsServers);
    }

    /// <summary>
    /// 保存单个持久化配置文件在修改前的存在状态, 原始文本与 POSIX 权限位快照
    /// </summary>
    /// <param name="Path">文件绝对路径</param>
    /// <param name="Existed">修改前文件是否已存在</param>
    /// <param name="Content">修改前的完整文本内容</param>
    /// <param name="FileMode">修改前的 POSIX 权限位</param>
    internal sealed record BackedUpFile(
        string Path,
        bool Existed,
        string? Content,
        UnixFileMode? FileMode);

    /// <summary>
    /// 保存 NetworkManager 连接档案在修改前的恢复命令上下文
    /// </summary>
    /// <param name="ConnectionId">操作的连接名称或 UUID</param>
    /// <param name="CreatedNew">本次变更是否新建了原本不存在的连接档案</param>
    /// <param name="RestoreModifyArgs">用于还原连接属性的 nmcli 参数数组</param>
    /// <param name="WasUp">变更前接口是否处于 UP 激活状态</param>
    private sealed record NmRollbackContext(
        string ConnectionId,
        bool CreatedNew,
        string[] RestoreModifyArgs,
        bool WasUp);

    /// <summary>
    /// 封装单次物理网卡变更的完整文件备份, 持久化重载指令与内核运行时 IP/路由回滚检查点
    /// </summary>
    private sealed class NicRollbackCheckpoint : INetworkRollbackAction
    {
        /// <summary>
        /// 保存宿主机执行环境
        /// </summary>
        private readonly IHostNetworkEnvironment _env;

        /// <summary>
        /// 保存本次写入使用的持久化后端名称
        /// </summary>
        private readonly string _backend;

        /// <summary>
        /// 保存变更前的网卡完整运行时快照
        /// </summary>
        private readonly HostNetInterfaceSnapshot _originalIface;

        /// <summary>
        /// 保存按逆序恢复的持久化配置文件备份列表
        /// </summary>
        private readonly IReadOnlyList<BackedUpFile> _fileBackups;

        /// <summary>
        /// 保存可选 NetworkManager 连接恢复上下文
        /// </summary>
        private readonly NmRollbackContext? _nmBackup;

        /// <summary>
        /// 初始化物理网卡回滚检查点实例
        /// </summary>
        /// <param name="env">宿主机执行环境</param>
        /// <param name="backend">持久化后端标识</param>
        /// <param name="originalIface">变更前网卡快照</param>
        /// <param name="fileBackups">文件备份集合</param>
        /// <param name="nmBackup">可选 NM 连接备份</param>
        public NicRollbackCheckpoint(
            IHostNetworkEnvironment env,
            string backend,
            HostNetInterfaceSnapshot originalIface,
            IReadOnlyList<BackedUpFile> fileBackups,
            NmRollbackContext? nmBackup)
        {
            _env = env;
            _backend = backend;
            _originalIface = originalIface;
            _fileBackups = fileBackups;
            _nmBackup = nmBackup;
        }

        /// <summary>
        /// 恢复全部备份配置文件, 刷新持久化守护进程并将内核运行时链路, 地址与默认网关还原至变更前状态
        /// </summary>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>异步回滚任务</returns>
        public async Task RestoreAsync(CancellationToken cancellationToken = default)
        {
            // 1. 按逆序恢复或删除所有被触碰过的持久化配置文件
            for (var i = _fileBackups.Count - 1; i >= 0; i--)
            {
                var backup = _fileBackups[i];
                if (backup.Existed && backup.Content is not null)
                {
                    _env.WriteAllText(backup.Path, backup.Content, backup.FileMode);
                }
                else
                {
                    _env.DeleteFile(backup.Path);
                }
            }

            // 2. 触发对应持久化后端重新加载已恢复的配置档案
            switch (_backend)
            {
                case "network-manager" when _nmBackup is not null && _env.CommandExists("nmcli"):
                    if (_nmBackup.CreatedNew)
                    {
                        _ = await _env.RunCommandAsync(
                                "nmcli",
                                ["connection", "delete", _nmBackup.ConnectionId],
                                cancellationToken: cancellationToken)
                            .ConfigureAwait(false);
                    }
                    else
                    {
                        _ = await _env.RunCommandAsync("nmcli", _nmBackup.RestoreModifyArgs, cancellationToken: cancellationToken)
                            .ConfigureAwait(false);
                        if (_nmBackup.WasUp)
                        {
                            _ = await _env.RunCommandAsync(
                                    "nmcli",
                                    ["connection", "up", _nmBackup.ConnectionId],
                                    cancellationToken: cancellationToken)
                                .ConfigureAwait(false);
                        }
                        else
                        {
                            _ = await _env.RunCommandAsync(
                                    "nmcli",
                                    ["device", "disconnect", _originalIface.Name],
                                    cancellationToken: cancellationToken)
                                .ConfigureAwait(false);
                        }
                    }

                    break;

                case "systemd-networkd" when _env.CommandExists("networkctl"):
                    _ = await _env.RunCommandAsync("networkctl", ["reload"], cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                    if (_originalIface.IsUp)
                    {
                        _ = await _env.RunCommandAsync(
                                "networkctl",
                                ["reconfigure", _originalIface.Name],
                                cancellationToken: cancellationToken)
                            .ConfigureAwait(false);
                    }

                    break;

                case "netplan" when _env.CommandExists("netplan"):
                    _ = await _env.RunCommandAsync("netplan", ["generate"], cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                    _ = await _env.RunCommandAsync("netplan", ["apply"], timeoutMs: 30000, cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                    break;
            }

            // 3. 显式使用 iproute2 将内核运行时 MTU, 链路启停, IPv4/IPv6 CIDR 与默认网关同步回原始快照
            if (!_env.CommandExists("ip"))
            {
                return;
            }

            if (_originalIface.Mtu > 0)
            {
                _ = await _env.RunCommandAsync(
                        "ip",
                        ["link", "set", "dev", _originalIface.Name, "mtu", _originalIface.Mtu.ToString(CultureInfo.InvariantCulture)],
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }

            if (!_originalIface.IsUp)
            {
                _ = await _env.RunCommandAsync("ip", ["link", "set", "dev", _originalIface.Name, "down"], cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                return;
            }

            _ = await _env.RunCommandAsync("ip", ["link", "set", "dev", _originalIface.Name, "up"], cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            _ = await _env.RunCommandAsync("ip", ["addr", "flush", "dev", _originalIface.Name], cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            foreach (var v4 in _originalIface.Ipv4Addresses)
            {
                _ = await _env.RunCommandAsync("ip", ["addr", "replace", v4, "dev", _originalIface.Name], cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }

            foreach (var v6 in _originalIface.Ipv6Addresses)
            {
                if (!v6.StartsWith("fe80:", StringComparison.OrdinalIgnoreCase))
                {
                    _ = await _env.RunCommandAsync("ip", ["-6", "addr", "replace", v6, "dev", _originalIface.Name], cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            if (!string.IsNullOrEmpty(_originalIface.GatewayIpv4))
            {
                _ = await _env.RunCommandAsync(
                        "ip",
                        ["route", "replace", "default", "via", _originalIface.GatewayIpv4, "dev", _originalIface.Name],
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }

            if (!string.IsNullOrEmpty(_originalIface.GatewayIpv6))
            {
                _ = await _env.RunCommandAsync(
                        "ip",
                        ["-6", "route", "replace", "default", "via", _originalIface.GatewayIpv6, "dev", _originalIface.Name],
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }
}
