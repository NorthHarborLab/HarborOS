using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace MistyBerry.HostBridge.Network;

/// <summary>
/// 受控管理内核 WireGuard 虚拟网卡, 纯标准输入密钥同步, 全局策略路由防失联回包以及独立 MISTYBERRY-WG-* 防火墙转发链
/// </summary>
public sealed class HostWireGuardManager
{
    /// <summary>
    /// 定义全局默认路由模式下与 MistyBerry Ladder 物理隔离的 WireGuard 专属策略路由表编号 51820
    /// </summary>
    public const int DefaultPolicyRoutingTable = 51820;

    /// <summary>
    /// 定义 WireGuard 加密外层 UDP 报文绕过隧道策略路由表所使用的十六进制防火墙标记 0xca6c
    /// </summary>
    public const string DefaultWireGuardFwMark = "0xca6c";

    /// <summary>
    /// 定义 filter 表中承载 WireGuard 隧道转发放行规则的独立自定义链名称
    /// </summary>
    public const string ForwardChainName = "MISTYBERRY-WG-FWD";

    /// <summary>
    /// 定义 nat 表中承载 WireGuard 出站源地址伪装规则的独立自定义链名称
    /// </summary>
    public const string NatChainName = "MISTYBERRY-WG-NAT";

    /// <summary>
    /// 定义管理网卡本机源地址原路回包策略规则的高优先级序号
    /// </summary>
    private const string ManagementReturnRulePref = "32600";

    /// <summary>
    /// 定义保留主路由表非默认直连网段 suppress_prefixlength 0 规则的优先级序号
    /// </summary>
    private const string MainSuppressDefaultRulePref = "32650";

    /// <summary>
    /// 定义非 FwMark 流量进入 WireGuard 专属策略路由表的规则优先级序号
    /// </summary>
    private const string TunnelFwMarkRulePref = "32700";

    /// <summary>
    /// 保存注入的宿主机命令执行环境
    /// </summary>
    private readonly IHostNetworkEnvironment _env;

    /// <summary>
    /// 按接口名跟踪当前已安装的策略路由规则以便热更新与下线时精确幂等卸载
    /// </summary>
    private readonly ConcurrentDictionary<string, InstalledPolicyState> _installedPolicies = new(StringComparer.Ordinal);

    /// <summary>
    /// 初始化受控 WireGuard 内核接口管理器
    /// </summary>
    /// <param name="env">宿主机命令执行环境</param>
    public HostWireGuardManager(IHostNetworkEnvironment env)
    {
        ArgumentNullException.ThrowIfNull(env);
        _env = env;
    }

    /// <summary>
    /// 校验请求并组装仅供 /usr/bin/wg syncconf 标准输入管道消费的纯内存配置文本, 绝不写入磁盘或命令行参数
    /// </summary>
    /// <param name="request">WireGuard 接口与对端配置请求</param>
    /// <param name="fwMark">可选策略路由 FwMark 十六进制标记</param>
    /// <returns>符合 wg(8) syncconf 语法的配置文本</returns>
    public static string BuildSyncconfStdinPayload(HostWireGuardApplyRequest request, string? fwMark = null)
    {
        var spec = NormalizeApplyRequest(request);
        var sb = new StringBuilder();
        sb.AppendLine("[Interface]");
        sb.AppendLine($"PrivateKey = {spec.PrivateKey}");
        if (spec.ListenPort is > 0)
        {
            sb.AppendLine($"ListenPort = {spec.ListenPort.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        if (!string.IsNullOrWhiteSpace(fwMark))
        {
            sb.AppendLine($"FwMark = {fwMark}");
        }

        foreach (var peer in spec.Peers)
        {
            sb.AppendLine();
            sb.AppendLine("[Peer]");
            sb.AppendLine($"PublicKey = {peer.PublicKey}");
            if (!string.IsNullOrEmpty(peer.PresharedKey))
            {
                sb.AppendLine($"PresharedKey = {peer.PresharedKey}");
            }

            if (!string.IsNullOrEmpty(peer.Endpoint))
            {
                sb.AppendLine($"Endpoint = {peer.Endpoint}");
            }

            if (peer.AllowedIps.Length > 0)
            {
                sb.AppendLine($"AllowedIPs = {string.Join(", ", peer.AllowedIps)}");
            }

            if (peer.PersistentKeepaliveSec > 0)
            {
                sb.AppendLine($"PersistentKeepalive = {peer.PersistentKeepaliveSec.ToString(CultureInfo.InvariantCulture)}");
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// 创建或热同步 WireGuard 虚拟网卡, 通过 stdin 灌入密钥, 配置策略路由与 MISTYBERRY-WG-* 链并返回回滚动作
    /// </summary>
    /// <param name="request">WireGuard 应用请求</param>
    /// <param name="currentSnapshot">变更前宿主机网络快照</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>可在超时或撤销时恢复原隧道或清理新建接口的回滚动作</returns>
    internal async Task<INetworkRollbackAction> ApplyAsync(
        HostWireGuardApplyRequest request,
        HostNetSnapshot currentSnapshot,
        CancellationToken cancellationToken = default)
    {
        if (!_env.HasPrivilege())
        {
            throw new HostBridgeException(
                503,
                "host_agent_required",
                "配置宿主机内核 WireGuard 虚拟网卡需要连接 root 特权守护进程 MistyBerry.HostAgent");
        }

        var spec = NormalizeApplyRequest(request);
        var existingIface = currentSnapshot.Interfaces.FirstOrDefault(
            i => string.Equals(i.Name, spec.InterfaceName, StringComparison.Ordinal));
        if (existingIface is not null && !string.Equals(existingIface.Kind, "wireguard", StringComparison.Ordinal))
        {
            throw new HostBridgeException(
                409,
                "interface_not_wireguard",
                $"宿主机已存在类型为 {existingIface.Kind} 的非 WireGuard 接口 {spec.InterfaceName}, 严禁覆盖");
        }

        // 变更前捕获已有 WireGuard 配置以便回滚时无损还原
        string? previousWgShowConf = null;
        _installedPolicies.TryGetValue(spec.InterfaceName, out var previousPolicy);
        if (existingIface is not null && _env.CommandExists("wg"))
        {
            var showConfRes = await _env.RunCommandAsync("wg", ["showconf", spec.InterfaceName], cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            if (showConfRes.ExitCode == 0 && !string.IsNullOrWhiteSpace(showConfRes.StdOut))
            {
                previousWgShowConf = showConfRes.StdOut;
            }
        }

        var hasIpv4Default = spec.AllAllowedIps.Any(static c => string.Equals(c.NormalizedCidr, "0.0.0.0/0", StringComparison.Ordinal));
        var hasIpv6Default = spec.AllAllowedIps.Any(static c => string.Equals(c.NormalizedCidr, "::/0", StringComparison.Ordinal));
        var usePolicyTable = !string.Equals(spec.TableMode, "off", StringComparison.Ordinal)
                             && (hasIpv4Default || hasIpv6Default || string.Equals(spec.TableMode, "custom", StringComparison.Ordinal));
        var policyTableId = string.Equals(spec.TableMode, "custom", StringComparison.Ordinal) && spec.CustomTable.HasValue
            ? spec.CustomTable.Value
            : DefaultPolicyRoutingTable;
        var fwMark = usePolicyTable ? DefaultWireGuardFwMark : null;

        var rollback = new WireGuardRollbackCheckpoint(
            this,
            spec.InterfaceName,
            existingIface,
            previousWgShowConf,
            previousPolicy);

        try
        {
            // 1. 若接口尚不存在则创建 wireguard 虚拟链路
            if (existingIface is null)
            {
                var addLinkRes = await _env.RunCommandAsync(
                        "ip",
                        ["link", "add", "dev", spec.InterfaceName, "type", "wireguard"],
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                EnsureCommandSucceeded(addLinkRes, "wireguard_link_create_failed", $"创建 WireGuard 接口 {spec.InterfaceName} 失败");
            }

            // 2. 通过标准输入管道 stdin 将配置喂给 wg syncconf <iface> /dev/stdin, 严禁命令行携带私钥或落盘 /etc/wireguard
            var stdinPayload = BuildSyncconfStdinPayload(request, fwMark);
            var syncRes = await _env.RunCommandAsync(
                    "wg",
                    ["syncconf", spec.InterfaceName, "/dev/stdin"],
                    stdinText: stdinPayload,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            if (syncRes.ExitCode != 0)
            {
                syncRes = await _env.RunCommandAsync(
                        "wg",
                        ["setconf", spec.InterfaceName, "/dev/stdin"],
                        stdinText: stdinPayload,
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                EnsureCommandSucceeded(syncRes, "wireguard_syncconf_failed", $"向内核同步 WireGuard 接口 {spec.InterfaceName} 密钥配置失败");
            }

            // 3. 同步 IPv4/IPv6 地址, MTU 与链路 UP 状态
            foreach (var cidr in spec.Addresses)
            {
                var isV6 = cidr.Address.AddressFamily == AddressFamily.InterNetworkV6;
                string[] addrArgs = isV6
                    ? ["-6", "addr", "replace", cidr.NormalizedCidr, "dev", spec.InterfaceName]
                    : ["addr", "replace", cidr.NormalizedCidr, "dev", spec.InterfaceName];
                var addrRes = await _env.RunCommandAsync("ip", addrArgs, cancellationToken: cancellationToken).ConfigureAwait(false);
                EnsureCommandSucceeded(addrRes, "wireguard_addr_failed", $"绑定 WireGuard 地址 {cidr.NormalizedCidr} 失败");
            }

            if (existingIface is not null)
            {
                var desiredSet = spec.Addresses.Select(static a => a.NormalizedCidr).ToHashSet(StringComparer.Ordinal);
                foreach (var oldV4 in existingIface.Ipv4Addresses)
                {
                    if (!desiredSet.Contains(oldV4))
                    {
                        _ = await _env.RunCommandAsync("ip", ["addr", "del", oldV4, "dev", spec.InterfaceName], cancellationToken: cancellationToken)
                            .ConfigureAwait(false);
                    }
                }

                foreach (var oldV6 in existingIface.Ipv6Addresses)
                {
                    if (!oldV6.StartsWith("fe80:", StringComparison.OrdinalIgnoreCase) && !desiredSet.Contains(oldV6))
                    {
                        _ = await _env.RunCommandAsync("ip", ["-6", "addr", "del", oldV6, "dev", spec.InterfaceName], cancellationToken: cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }

            if (spec.Mtu.HasValue)
            {
                var mtuRes = await _env.RunCommandAsync(
                        "ip",
                        ["link", "set", "dev", spec.InterfaceName, "mtu", spec.Mtu.Value.ToString(CultureInfo.InvariantCulture)],
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                EnsureCommandSucceeded(mtuRes, "wireguard_mtu_failed", $"设置 {spec.InterfaceName} MTU 失败");
            }

            var upRes = await _env.RunCommandAsync(
                    "ip",
                    ["link", "set", "dev", spec.InterfaceName, "up"],
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            EnsureCommandSucceeded(upRes, "wireguard_up_failed", $"启动 WireGuard 接口 {spec.InterfaceName} 失败");

            if (spec.DnsServers.Length > 0 && _env.CommandExists("resolvectl"))
            {
                var dnsArgs = new List<string>(2 + spec.DnsServers.Length) { "dns", spec.InterfaceName };
                dnsArgs.AddRange(spec.DnsServers);
                _ = await _env.RunCommandAsync("resolvectl", dnsArgs, cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            // 4. 先清理旧策略路由再安装新对端 AllowedIPs 路由与防失联原路回包规则
            await CleanupPolicyRoutingAsync(spec.InterfaceName, previousPolicy, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(spec.TableMode, "off", StringComparison.Ordinal))
            {
                if (usePolicyTable)
                {
                    var installed = await InstallPolicyRoutingAsync(
                            spec,
                            policyTableId,
                            fwMark!,
                            hasIpv4Default,
                            hasIpv6Default,
                            currentSnapshot,
                            cancellationToken)
                        .ConfigureAwait(false);
                    _installedPolicies[spec.InterfaceName] = installed;
                }
                else
                {
                    await InstallDirectPeerRoutesAsync(spec, currentSnapshot, cancellationToken).ConfigureAwait(false);
                }
            }

            // 5. 受控启用 ip_forward 并同步独立 MISTYBERRY-WG-FWD 与 MISTYBERRY-WG-NAT 自定义链
            await SyncIptablesChainsAsync(spec, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            try
            {
                await rollback.RestoreAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception)
            {
            }

            throw;
        }

        return rollback;
    }

    /// <summary>
    /// 校验目标为 WireGuard 虚拟网卡后清理其 MISTYBERRY-WG-* 规则, 策略路由并移除内核接口
    /// </summary>
    /// <param name="interfaceName">待下线的 WireGuard 接口名</param>
    /// <param name="currentSnapshot">当前宿主机网络快照</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>异步清理任务</returns>
    internal async Task BringDownAsync(
        string interfaceName,
        HostNetSnapshot currentSnapshot,
        CancellationToken cancellationToken = default)
    {
        if (!_env.HasPrivilege())
        {
            throw new HostBridgeException(
                503,
                "host_agent_required",
                "移除宿主机内核 WireGuard 虚拟网卡需要连接 root 特权守护进程 MistyBerry.HostAgent");
        }

        var safeName = HostNetworkValidation.ValidateWireGuardInterfaceName(interfaceName);
        var existing = currentSnapshot.Interfaces.FirstOrDefault(
            i => string.Equals(i.Name, safeName, StringComparison.Ordinal));
        if (existing is not null && !string.Equals(existing.Kind, "wireguard", StringComparison.Ordinal))
        {
            throw new HostBridgeException(
                409,
                "interface_not_wireguard",
                $"宿主机接口 {safeName} 的类型为 {existing.Kind}, 严禁当作 WireGuard 虚拟网卡删除");
        }

        await RemoveInterfaceIptablesRulesAsync(safeName, cancellationToken).ConfigureAwait(false);
        _installedPolicies.TryRemove(safeName, out var trackedPolicy);
        await CleanupPolicyRoutingAsync(safeName, trackedPolicy, cancellationToken).ConfigureAwait(false);

        if (existing is not null && _env.CommandExists("ip"))
        {
            var delRes = await _env.RunCommandAsync("ip", ["link", "del", "dev", safeName], cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            EnsureCommandSucceeded(delRes, "wireguard_delete_failed", $"移除 WireGuard 接口 {safeName} 失败");
        }
    }

    /// <summary>
    /// 安装全局路由独立策略表, 保护管理网卡入站连接原路回包与直连局域网优先匹配
    /// </summary>
    /// <param name="spec">规范化 WireGuard 规格</param>
    /// <param name="tableId">策略路由表编号如 51820</param>
    /// <param name="fwMark">防火墙标记如 0xca6c</param>
    /// <param name="enableV4Policy">是否安装 IPv4 策略规则</param>
    /// <param name="enableV6Policy">是否安装 IPv6 策略规则</param>
    /// <param name="snapshot">当前网络快照以提取管理网卡本机 IP</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>记录了已安装规则参数的跟踪对象</returns>
    private async Task<InstalledPolicyState> InstallPolicyRoutingAsync(
        NormalizedWireGuardSpec spec,
        int tableId,
        string fwMark,
        bool enableV4Policy,
        bool enableV6Policy,
        HostNetSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        var tableStr = tableId.ToString(CultureInfo.InvariantCulture);
        var addedV4Rules = new List<string[]>();
        var addedV6Rules = new List<string[]>();

        foreach (var allowed in spec.AllAllowedIps)
        {
            var isV6 = allowed.Address.AddressFamily == AddressFamily.InterNetworkV6;
            var networkCidr = HostNetworkValidation.ToNetworkCidr(allowed.NormalizedCidr);
            string[] routeArgs = isV6
                ? ["-6", "route", "replace", networkCidr, "dev", spec.InterfaceName, "table", tableStr]
                : ["route", "replace", networkCidr, "dev", spec.InterfaceName, "table", tableStr];
            _ = await _env.RunCommandAsync("ip", routeArgs, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        var mgmtSet = snapshot.ManagementInterfaces.ToHashSet(StringComparer.Ordinal);
        var mgmtInterfaces = snapshot.Interfaces.Where(i => mgmtSet.Contains(i.Name)).ToArray();

        if (enableV4Policy || (!enableV6Policy && string.Equals(spec.TableMode, "custom", StringComparison.Ordinal)))
        {
            // 保护所有管理网卡本机 IPv4 源地址的响应报文始终查 main 表原路回包
            foreach (var mgmt in mgmtInterfaces)
            {
                foreach (var cidr in mgmt.Ipv4Addresses)
                {
                    var slash = cidr.IndexOf('/', StringComparison.Ordinal);
                    var localIp = slash > 0 ? cidr[..slash] : cidr;
                    string[] fromRule = ["rule", "add", "from", $"{localIp}/32", "table", "main", "pref", ManagementReturnRulePref];
                    await AddIpRuleIdempotentAsync(isIpv6: false, fromRule, addedV4Rules, cancellationToken).ConfigureAwait(false);
                }
            }

            string[] suppressRule = ["rule", "add", "table", "main", "suppress_prefixlength", "0", "pref", MainSuppressDefaultRulePref];
            await AddIpRuleIdempotentAsync(isIpv6: false, suppressRule, addedV4Rules, cancellationToken).ConfigureAwait(false);

            string[] fwmarkRule = ["rule", "add", "not", "fwmark", fwMark, "table", tableStr, "pref", TunnelFwMarkRulePref];
            await AddIpRuleIdempotentAsync(isIpv6: false, fwmarkRule, addedV4Rules, cancellationToken).ConfigureAwait(false);
        }

        if (enableV6Policy)
        {
            foreach (var mgmt in mgmtInterfaces)
            {
                foreach (var cidr6 in mgmt.Ipv6Addresses)
                {
                    if (cidr6.StartsWith("fe80:", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var slash = cidr6.IndexOf('/', StringComparison.Ordinal);
                    var localIp6 = slash > 0 ? cidr6[..slash] : cidr6;
                    string[] fromRule6 = ["-6", "rule", "add", "from", $"{localIp6}/128", "table", "main", "pref", ManagementReturnRulePref];
                    await AddIpRuleIdempotentAsync(isIpv6: true, fromRule6, addedV6Rules, cancellationToken).ConfigureAwait(false);
                }
            }

            string[] suppressRule6 = ["-6", "rule", "add", "table", "main", "suppress_prefixlength", "0", "pref", MainSuppressDefaultRulePref];
            await AddIpRuleIdempotentAsync(isIpv6: true, suppressRule6, addedV6Rules, cancellationToken).ConfigureAwait(false);

            string[] fwmarkRule6 = ["-6", "rule", "add", "not", "fwmark", fwMark, "table", tableStr, "pref", TunnelFwMarkRulePref];
            await AddIpRuleIdempotentAsync(isIpv6: true, fwmarkRule6, addedV6Rules, cancellationToken).ConfigureAwait(false);
        }

        return new InstalledPolicyState(tableId, addedV4Rules.ToArray(), addedV6Rules.ToArray());
    }

    /// <summary>
    /// 在非全局子网组网模式下将不冲突的对端 AllowedIPs 网段下发至主路由表
    /// </summary>
    /// <param name="spec">规范化 WireGuard 规格</param>
    /// <param name="snapshot">当前网络快照</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>异步任务</returns>
    private async Task InstallDirectPeerRoutesAsync(
        NormalizedWireGuardSpec spec,
        HostNetSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        var ownNetworks = spec.Addresses
            .Select(static a => HostNetworkValidation.ToNetworkCidr(a.NormalizedCidr))
            .ToHashSet(StringComparer.Ordinal);

        var protectedMgmtNetworks = new HashSet<string>(StringComparer.Ordinal);
        var mgmtSet = snapshot.ManagementInterfaces.ToHashSet(StringComparer.Ordinal);
        foreach (var mgmt in snapshot.Interfaces.Where(i => mgmtSet.Contains(i.Name)))
        {
            foreach (var c in mgmt.Ipv4Addresses.Concat(mgmt.Ipv6Addresses))
            {
                if (!c.StartsWith("fe80:", StringComparison.OrdinalIgnoreCase))
                {
                    protectedMgmtNetworks.Add(HostNetworkValidation.ToNetworkCidr(c));
                }
            }
        }

        foreach (var allowed in spec.AllAllowedIps)
        {
            var netCidr = HostNetworkValidation.ToNetworkCidr(allowed.NormalizedCidr);
            if (ownNetworks.Contains(netCidr) || protectedMgmtNetworks.Contains(netCidr))
            {
                continue;
            }

            var isV6 = allowed.Address.AddressFamily == AddressFamily.InterNetworkV6;
            string[] routeArgs = isV6
                ? ["-6", "route", "replace", netCidr, "dev", spec.InterfaceName]
                : ["route", "replace", netCidr, "dev", spec.InterfaceName];
            _ = await _env.RunCommandAsync("ip", routeArgs, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 先尝试删除同名策略规则再添加并记录删除参数以保证幂等性
    /// </summary>
    /// <param name="isIpv6">是否为 IPv6 规则</param>
    /// <param name="addArgs">ip rule add 参数数组</param>
    /// <param name="recordedDeletes">收集对应 del 参数的列表</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>异步任务</returns>
    private async Task AddIpRuleIdempotentAsync(
        bool isIpv6,
        string[] addArgs,
        List<string[]> recordedDeletes,
        CancellationToken cancellationToken)
    {
        var delArgs = (string[])addArgs.Clone();
        var addIdx = isIpv6 ? 2 : 1;
        delArgs[addIdx] = "del";

        _ = await _env.RunCommandAsync("ip", delArgs, cancellationToken: cancellationToken).ConfigureAwait(false);
        var res = await _env.RunCommandAsync("ip", addArgs, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (res.ExitCode == 0)
        {
            recordedDeletes.Add(delArgs);
        }
    }

    /// <summary>
    /// 卸载指定接口关联的策略路由规则并清空其在策略路由表中的路由项
    /// </summary>
    /// <param name="interfaceName">WireGuard 接口名称</param>
    /// <param name="tracked">已记录的策略状态</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>异步任务</returns>
    private async Task CleanupPolicyRoutingAsync(
        string interfaceName,
        InstalledPolicyState? tracked,
        CancellationToken cancellationToken)
    {
        if (!_env.CommandExists("ip"))
        {
            return;
        }

        if (tracked is not null)
        {
            foreach (var delV4 in tracked.Ipv4DeleteRuleArgs)
            {
                _ = await _env.RunCommandAsync("ip", delV4, cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            foreach (var delV6 in tracked.Ipv6DeleteRuleArgs)
            {
                _ = await _env.RunCommandAsync("ip", delV6, cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            var tableStr = tracked.TableId.ToString(CultureInfo.InvariantCulture);
            _ = await _env.RunCommandAsync(
                    "ip",
                    ["route", "flush", "dev", interfaceName, "table", tableStr],
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            _ = await _env.RunCommandAsync(
                    "ip",
                    ["-6", "route", "flush", "dev", interfaceName, "table", tableStr],
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            // 守护进程重启后的兜底幂等清理: 清理默认 51820 表中指向该接口的路由与残留 fwmark 规则
            var defaultTableStr = DefaultPolicyRoutingTable.ToString(CultureInfo.InvariantCulture);
            _ = await _env.RunCommandAsync(
                    "ip",
                    ["route", "flush", "dev", interfaceName, "table", defaultTableStr],
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            _ = await _env.RunCommandAsync(
                    "ip",
                    ["-6", "route", "flush", "dev", interfaceName, "table", defaultTableStr],
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            var otherActiveUsesDefaultTable = _installedPolicies.Values.Any(static p => p.TableId == DefaultPolicyRoutingTable);
            if (!otherActiveUsesDefaultTable)
            {
                _ = await _env.RunCommandAsync(
                        "ip",
                        ["rule", "del", "not", "fwmark", DefaultWireGuardFwMark, "table", defaultTableStr, "pref", TunnelFwMarkRulePref],
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                _ = await _env.RunCommandAsync(
                        "ip",
                        ["-6", "rule", "del", "not", "fwmark", DefaultWireGuardFwMark, "table", defaultTableStr, "pref", TunnelFwMarkRulePref],
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// 受控开启内核转发并在独立自定义链 MISTYBERRY-WG-FWD 与 MISTYBERRY-WG-NAT 中幂等维护本接口规则而不触碰既有链或 DOCKER-USER
    /// </summary>
    /// <param name="spec">规范化 WireGuard 规格</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>异步任务</returns>
    private async Task SyncIptablesChainsAsync(NormalizedWireGuardSpec spec, CancellationToken cancellationToken)
    {
        await RemoveInterfaceIptablesRulesAsync(spec.InterfaceName, cancellationToken).ConfigureAwait(false);
        if (!spec.EnableNatMasquerade && !spec.AllowLanForwarding)
        {
            return;
        }

        if (_env.CommandExists("sysctl"))
        {
            _ = await _env.RunCommandAsync("sysctl", ["-w", "net.ipv4.ip_forward=1"], cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            if (spec.Addresses.Any(static a => a.Address.AddressFamily == AddressFamily.InterNetworkV6))
            {
                _ = await _env.RunCommandAsync("sysctl", ["-w", "net.ipv6.conf.all.forwarding=1"], cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        if (!_env.CommandExists("iptables"))
        {
            return;
        }

        var commentTag = $"mistyberry-wg:{spec.InterfaceName}";

        // 1. 维护 filter 表 MISTYBERRY-WG-FWD 链及 FORWARD 跳转
        await EnsureIptablesChainAndJumpAsync("filter", "FORWARD", ForwardChainName, cancellationToken).ConfigureAwait(false);
        var fwdInRes = await _env.RunCommandAsync(
                "iptables",
                ["-w", "-t", "filter", "-A", ForwardChainName, "-i", spec.InterfaceName, "-m", "comment", "--comment", commentTag, "-j", "ACCEPT"],
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        EnsureCommandSucceeded(fwdInRes, "wireguard_iptables_fwd_failed", $"写入 {ForwardChainName} 入站转发规则失败");

        string[] fwdOutArgs = spec.AllowLanForwarding
            ? ["-w", "-t", "filter", "-A", ForwardChainName, "-o", spec.InterfaceName, "-m", "comment", "--comment", commentTag, "-j", "ACCEPT"]
            : ["-w", "-t", "filter", "-A", ForwardChainName, "-o", spec.InterfaceName, "-m", "conntrack", "--ctstate", "RELATED,ESTABLISHED", "-m", "comment", "--comment", commentTag, "-j", "ACCEPT"];
        var fwdOutRes = await _env.RunCommandAsync("iptables", fwdOutArgs, cancellationToken: cancellationToken).ConfigureAwait(false);
        EnsureCommandSucceeded(fwdOutRes, "wireguard_iptables_fwd_failed", $"写入 {ForwardChainName} 回包转发规则失败");

        // 2. 维护 nat 表 MISTYBERRY-WG-NAT 链及 POSTROUTING 源地址伪装
        if (spec.EnableNatMasquerade)
        {
            await EnsureIptablesChainAndJumpAsync("nat", "POSTROUTING", NatChainName, cancellationToken).ConfigureAwait(false);
            var ipv4Networks = spec.Addresses
                .Where(static a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                .Select(static a => HostNetworkValidation.ToNetworkCidr(a.NormalizedCidr))
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            foreach (var netCidr in ipv4Networks)
            {
                string[] natArgs = !string.IsNullOrEmpty(spec.NatOutInterface)
                    ? ["-w", "-t", "nat", "-A", NatChainName, "-s", netCidr, "-o", spec.NatOutInterface, "-m", "comment", "--comment", commentTag, "-j", "MASQUERADE"]
                    : ["-w", "-t", "nat", "-A", NatChainName, "-s", netCidr, "!", "-o", spec.InterfaceName, "-m", "comment", "--comment", commentTag, "-j", "MASQUERADE"];
                var natRes = await _env.RunCommandAsync("iptables", natArgs, cancellationToken: cancellationToken).ConfigureAwait(false);
                EnsureCommandSucceeded(natRes, "wireguard_iptables_nat_failed", $"写入 {NatChainName} MASQUERADE 规则失败");
            }
        }
    }

    /// <summary>
    /// 确保指定 iptables 表中的独立自定义链已创建并在父链中存在唯一跳转引用
    /// </summary>
    /// <param name="table">表名 filter 或 nat</param>
    /// <param name="parentChain">挂载点父链名 FORWARD 或 POSTROUTING</param>
    /// <param name="customChain">MistyBerry WireGuard 自定义链名</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>异步任务</returns>
    private async Task EnsureIptablesChainAndJumpAsync(
        string table,
        string parentChain,
        string customChain,
        CancellationToken cancellationToken)
    {
        _ = await _env.RunCommandAsync("iptables", ["-w", "-t", table, "-N", customChain], cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        var checkJump = await _env.RunCommandAsync(
                "iptables",
                ["-w", "-t", table, "-C", parentChain, "-j", customChain],
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        if (checkJump.ExitCode != 0)
        {
            var insertJump = await _env.RunCommandAsync(
                    "iptables",
                    ["-w", "-t", table, "-I", parentChain, "1", "-j", customChain],
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            EnsureCommandSucceeded(insertJump, "wireguard_iptables_jump_failed", $"挂载 {customChain} 至 {parentChain} 失败");
        }
    }

    /// <summary>
    /// 从 MISTYBERRY-WG-FWD 与 MISTYBERRY-WG-NAT 链中精确移除带有 mistyberry-wg:iface 注释标签的本接口规则
    /// </summary>
    /// <param name="interfaceName">WireGuard 接口名称</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>异步任务</returns>
    private async Task RemoveInterfaceIptablesRulesAsync(string interfaceName, CancellationToken cancellationToken)
    {
        if (!_env.CommandExists("iptables"))
        {
            return;
        }

        var commentTag = $"mistyberry-wg:{interfaceName}";
        await DeleteTaggedChainRulesAsync("filter", ForwardChainName, commentTag, cancellationToken).ConfigureAwait(false);
        await DeleteTaggedChainRulesAsync("nat", NatChainName, commentTag, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 读取指定自定义链的 -S 导出行并逐条删除包含目标接口注释标签的规则
    /// </summary>
    /// <param name="table">iptables 表名</param>
    /// <param name="chain">自定义链名</param>
    /// <param name="commentTag">接口专属注释标签</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>异步任务</returns>
    private async Task DeleteTaggedChainRulesAsync(
        string table,
        string chain,
        string commentTag,
        CancellationToken cancellationToken)
    {
        var listRes = await _env.RunCommandAsync("iptables", ["-w", "-t", table, "-S", chain], cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        if (listRes.ExitCode != 0 || string.IsNullOrWhiteSpace(listRes.StdOut))
        {
            return;
        }

        var prefix = $"-A {chain} ";
        foreach (var rawLine in listRes.StdOut.Split('\n'))
        {
            var line = rawLine.Trim();
            if (!line.StartsWith(prefix, StringComparison.Ordinal) || !line.Contains(commentTag, StringComparison.Ordinal))
            {
                continue;
            }

            var tokens = TokenizeIptablesRuleSpec(line[prefix.Length..]);
            var delArgs = new List<string>(5 + tokens.Count) { "-w", "-t", table, "-D", chain };
            delArgs.AddRange(tokens);
            _ = await _env.RunCommandAsync("iptables", delArgs, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 解析 iptables -S 单行规则参数并剥离双引号包裹的值以还原精确 -D 参数数组
    /// </summary>
    /// <param name="specLine">去掉 -A 链名后的规则部分</param>
    /// <returns>拆分后的参数列表</returns>
    private static List<string> TokenizeIptablesRuleSpec(string specLine)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < specLine.Length; i++)
        {
            var ch = specLine[i];
            if (ch == '"')
            {
                inQuotes = !inQuotes;
                continue;
            }

            if (char.IsWhiteSpace(ch) && !inQuotes)
            {
                if (current.Length > 0)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                }

                continue;
            }

            current.Append(ch);
        }

        if (current.Length > 0)
        {
            tokens.Add(current.ToString());
        }

        return tokens;
    }

    /// <summary>
    /// 全面校验 WireGuard 应用请求的所有接口名, 密钥, 端口, MTU, 地址, 策略表及对端参数
    /// </summary>
    /// <param name="request">原始请求对象</param>
    /// <returns>规范化后的安全规格</returns>
    private static NormalizedWireGuardSpec NormalizeApplyRequest(HostWireGuardApplyRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var ifaceName = HostNetworkValidation.ValidateWireGuardInterfaceName(request.InterfaceName);

        if (!WireGuardCrypto.IsValidBase64Key(request.PrivateKey))
        {
            throw new HostBridgeException(400, "invalid_wireguard_private_key", "WireGuard 接口私钥必须为合法的 32 字节 Base64 字符串");
        }

        var privateKey = request.PrivateKey.Trim();

        if (request.ListenPort.HasValue && request.ListenPort.Value != 0 && (request.ListenPort.Value < 1 || request.ListenPort.Value > 65535))
        {
            throw new HostBridgeException(400, "invalid_listen_port", "WireGuard 监听端口必须位于 1..65535 范围内");
        }

        if (request.Mtu.HasValue && (request.Mtu.Value < 1280 || request.Mtu.Value > 9000))
        {
            throw new HostBridgeException(400, "invalid_wireguard_mtu", "WireGuard MTU 必须位于 1280..9000 字节范围内");
        }

        var addresses = new List<ParsedCidrItem>();
        if (request.Addresses is not null)
        {
            foreach (var rawAddr in request.Addresses)
            {
                if (string.IsNullOrWhiteSpace(rawAddr))
                {
                    continue;
                }

                var (ip, prefix, norm) = HostNetworkValidation.ValidateCidr(rawAddr, expectedFamily: null, "invalid_wireguard_address");
                if (addresses.All(a => !string.Equals(a.NormalizedCidr, norm, StringComparison.Ordinal)))
                {
                    addresses.Add(new ParsedCidrItem(ip, prefix, norm));
                }
            }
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

                var validDns = HostNetworkValidation.ValidateIpAddress(rawDns, expectedFamily: null, "invalid_wireguard_dns");
                if (!dnsList.Contains(validDns, StringComparer.Ordinal))
                {
                    dnsList.Add(validDns);
                }
            }
        }

        string? safeNatOut = null;
        if (!string.IsNullOrWhiteSpace(request.NatOutInterface))
        {
            safeNatOut = HostNetworkValidation.ValidateInterfaceName(request.NatOutInterface);
        }

        var tableMode = string.IsNullOrWhiteSpace(request.TableMode) ? "auto" : request.TableMode.Trim().ToLowerInvariant();
        if (tableMode is not ("auto" or "off" or "custom"))
        {
            throw new HostBridgeException(400, "invalid_table_mode", "路由表模式仅支持 auto, off 或 custom");
        }

        if (string.Equals(tableMode, "custom", StringComparison.Ordinal))
        {
            if (!request.CustomTable.HasValue
                || request.CustomTable.Value <= 0
                || request.CustomTable.Value is 52 or 220 or 253 or 254 or 255 or 20442
                || request.CustomTable.Value > 65535)
            {
                throw new HostBridgeException(
                    400,
                    "invalid_custom_table",
                    "自定义策略路由表编号必须为 1..65535 内的非保留表号且避开系统与 MistyBerry Ladder 保留表 (52/220/253..255/20442)");
            }
        }

        var peers = new List<NormalizedPeerSpec>();
        var allAllowed = new List<ParsedCidrItem>();
        var seenPeerKeys = new HashSet<string>(StringComparer.Ordinal);
        if (request.Peers is not null)
        {
            foreach (var rawPeer in request.Peers)
            {
                if (rawPeer is null)
                {
                    continue;
                }

                if (!WireGuardCrypto.IsValidBase64Key(rawPeer.PublicKey))
                {
                    throw new HostBridgeException(400, "invalid_peer_public_key", "对端 PublicKey 必须为合法的 32 字节 Base64 字符串");
                }

                var peerPub = rawPeer.PublicKey.Trim();
                if (!seenPeerKeys.Add(peerPub))
                {
                    throw new HostBridgeException(400, "duplicate_peer_public_key", $"存在重复的对端公钥: {peerPub}");
                }

                string? peerPsk = null;
                if (!string.IsNullOrWhiteSpace(rawPeer.PresharedKey))
                {
                    if (!WireGuardCrypto.IsValidBase64Key(rawPeer.PresharedKey))
                    {
                        throw new HostBridgeException(400, "invalid_peer_preshared_key", "对端 PresharedKey 必须为合法的 32 字节 Base64 字符串");
                    }

                    peerPsk = rawPeer.PresharedKey.Trim();
                }

                string? peerEndpoint = null;
                if (!string.IsNullOrWhiteSpace(rawPeer.Endpoint))
                {
                    peerEndpoint = HostNetworkValidation.ValidateWireGuardEndpoint(rawPeer.Endpoint);
                }

                if (rawPeer.PersistentKeepaliveSec is < 0 or > 65535)
                {
                    throw new HostBridgeException(400, "invalid_keepalive", "PersistentKeepalive 必须位于 0..65535 秒范围内");
                }

                var peerAllowed = new List<string>();
                if (rawPeer.AllowedIps is not null)
                {
                    foreach (var rawAllowed in rawPeer.AllowedIps)
                    {
                        if (string.IsNullOrWhiteSpace(rawAllowed))
                        {
                            continue;
                        }

                        var (ip, prefix, norm) = HostNetworkValidation.ValidateCidr(rawAllowed, expectedFamily: null, "invalid_allowed_ip");
                        if (!peerAllowed.Contains(norm, StringComparer.Ordinal))
                        {
                            peerAllowed.Add(norm);
                        }

                        if (allAllowed.All(a => !string.Equals(a.NormalizedCidr, norm, StringComparison.Ordinal)))
                        {
                            allAllowed.Add(new ParsedCidrItem(ip, prefix, norm));
                        }
                    }
                }

                peers.Add(new NormalizedPeerSpec(peerPub, peerPsk, peerEndpoint, peerAllowed.ToArray(), rawPeer.PersistentKeepaliveSec));
            }
        }

        return new NormalizedWireGuardSpec(
            InterfaceName: ifaceName,
            PrivateKey: privateKey,
            ListenPort: request.ListenPort,
            Addresses: addresses.ToArray(),
            Mtu: request.Mtu,
            DnsServers: dnsList.ToArray(),
            Peers: peers.ToArray(),
            AllAllowedIps: allAllowed.ToArray(),
            EnableNatMasquerade: request.EnableNatMasquerade,
            NatOutInterface: safeNatOut,
            AllowLanForwarding: request.AllowLanForwarding,
            TableMode: tableMode,
            CustomTable: request.CustomTable);
    }

    /// <summary>
    /// 校验命令退出码为零, 失败时抛出结构化异常
    /// </summary>
    /// <param name="result">命令结果</param>
    /// <param name="errorCode">错误码</param>
    /// <param name="fallbackMessage">默认中文说明</param>
    private static void EnsureCommandSucceeded(HostNetworkCommandResult result, string errorCode, string fallbackMessage)
    {
        if (result.ExitCode != 0)
        {
            var detail = !string.IsNullOrWhiteSpace(result.StdErr)
                ? result.StdErr.Trim()
                : (!string.IsNullOrWhiteSpace(result.StdOut) ? result.StdOut.Trim() : fallbackMessage);
            throw new HostBridgeException(500, errorCode, detail);
        }
    }

    /// <summary>
    /// 表示解析后的 CIDR 地址项
    /// </summary>
    /// <param name="Address">主机或网络 IP</param>
    /// <param name="PrefixLength">前缀长度</param>
    /// <param name="NormalizedCidr">规范化 CIDR 字符串</param>
    private sealed record ParsedCidrItem(
        IPAddress Address,
        int PrefixLength,
        string NormalizedCidr);

    /// <summary>
    /// 表示校验后的单个 WireGuard 对端规格
    /// </summary>
    /// <param name="PublicKey">对端公钥</param>
    /// <param name="PresharedKey">可选预共享密钥</param>
    /// <param name="Endpoint">可选远端地址端口</param>
    /// <param name="AllowedIps">允许的 CIDR 数组</param>
    /// <param name="PersistentKeepaliveSec">保活秒数</param>
    private sealed record NormalizedPeerSpec(
        string PublicKey,
        string? PresharedKey,
        string? Endpoint,
        string[] AllowedIps,
        int PersistentKeepaliveSec);

    /// <summary>
    /// 表示校验后的完整 WireGuard 接口同步规格
    /// </summary>
    /// <param name="InterfaceName">接口名称</param>
    /// <param name="PrivateKey">接口私钥</param>
    /// <param name="ListenPort">可选监听端口</param>
    /// <param name="Addresses">接口绑定地址数组</param>
    /// <param name="Mtu">可选 MTU</param>
    /// <param name="DnsServers">DNS 列表</param>
    /// <param name="Peers">对端规格数组</param>
    /// <param name="AllAllowedIps">全部对端汇总的唯一 AllowedIPs</param>
    /// <param name="EnableNatMasquerade">是否启用 NAT 伪装</param>
    /// <param name="NatOutInterface">可选指定出站物理网卡</param>
    /// <param name="AllowLanForwarding">是否允许局域网双向转发</param>
    /// <param name="TableMode">路由表模式</param>
    /// <param name="CustomTable">可选自定义路由表号</param>
    private sealed record NormalizedWireGuardSpec(
        string InterfaceName,
        string PrivateKey,
        int? ListenPort,
        ParsedCidrItem[] Addresses,
        int? Mtu,
        string[] DnsServers,
        NormalizedPeerSpec[] Peers,
        ParsedCidrItem[] AllAllowedIps,
        bool EnableNatMasquerade,
        string? NatOutInterface,
        bool AllowLanForwarding,
        string TableMode,
        int? CustomTable);

    /// <summary>
    /// 保存单个 WireGuard 接口已安装的策略路由表编号及精确卸载规则命令参数
    /// </summary>
    /// <param name="TableId">策略路由表编号</param>
    /// <param name="Ipv4DeleteRuleArgs">IPv4 ip rule del 参数集合</param>
    /// <param name="Ipv6DeleteRuleArgs">IPv6 ip -6 rule del 参数集合</param>
    private sealed record InstalledPolicyState(
        int TableId,
        string[][] Ipv4DeleteRuleArgs,
        string[][] Ipv6DeleteRuleArgs);

    /// <summary>
    /// 封装 WireGuard 接口变更的完整回滚恢复或新建卸载检查点
    /// </summary>
    private sealed class WireGuardRollbackCheckpoint : INetworkRollbackAction
    {
        /// <summary>
        /// 保存所属 WireGuard 管理器
        /// </summary>
        private readonly HostWireGuardManager _manager;

        /// <summary>
        /// 保存目标接口名称
        /// </summary>
        private readonly string _interfaceName;

        /// <summary>
        /// 保存变更前接口快照, 新建接口时为 null
        /// </summary>
        private readonly HostNetInterfaceSnapshot? _previousInterface;

        /// <summary>
        /// 保存变更前 wg showconf 导出的原始配置文本
        /// </summary>
        private readonly string? _previousWgShowConf;

        /// <summary>
        /// 保存变更前的策略路由安装状态
        /// </summary>
        private readonly InstalledPolicyState? _previousPolicy;

        /// <summary>
        /// 初始化 WireGuard 回滚检查点实例
        /// </summary>
        /// <param name="manager">所属管理器</param>
        /// <param name="interfaceName">接口名称</param>
        /// <param name="previousInterface">原接口快照</param>
        /// <param name="previousWgShowConf">原 wg showconf 配置文本</param>
        /// <param name="previousPolicy">原策略路由状态</param>
        public WireGuardRollbackCheckpoint(
            HostWireGuardManager manager,
            string interfaceName,
            HostNetInterfaceSnapshot? previousInterface,
            string? previousWgShowConf,
            InstalledPolicyState? previousPolicy)
        {
            _manager = manager;
            _interfaceName = interfaceName;
            _previousInterface = previousInterface;
            _previousWgShowConf = previousWgShowConf;
            _previousPolicy = previousPolicy;
        }

        /// <summary>
        /// 若变更前接口不存在则彻底清理并移除该虚拟网卡, 否则通过标准输入还原原 wg 配置与地址状态
        /// </summary>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>异步回滚任务</returns>
        public async Task RestoreAsync(CancellationToken cancellationToken = default)
        {
            var env = _manager._env;
            _manager._installedPolicies.TryRemove(_interfaceName, out var currentPolicy);
            await _manager.CleanupPolicyRoutingAsync(_interfaceName, currentPolicy, cancellationToken).ConfigureAwait(false);
            await _manager.RemoveInterfaceIptablesRulesAsync(_interfaceName, cancellationToken).ConfigureAwait(false);

            if (_previousInterface is null)
            {
                if (env.CommandExists("ip"))
                {
                    _ = await env.RunCommandAsync("ip", ["link", "del", "dev", _interfaceName], cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                }

                return;
            }

            if (!string.IsNullOrEmpty(_previousWgShowConf) && env.CommandExists("wg"))
            {
                _ = await env.RunCommandAsync(
                        "wg",
                        ["syncconf", _interfaceName, "/dev/stdin"],
                        stdinText: _previousWgShowConf,
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }

            if (env.CommandExists("ip"))
            {
                _ = await env.RunCommandAsync("ip", ["addr", "flush", "dev", _interfaceName], cancellationToken: cancellationToken)
                    .ConfigureAwait(false);

                foreach (var v4 in _previousInterface.Ipv4Addresses)
                {
                    _ = await env.RunCommandAsync("ip", ["addr", "replace", v4, "dev", _interfaceName], cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                }

                foreach (var v6 in _previousInterface.Ipv6Addresses)
                {
                    if (!v6.StartsWith("fe80:", StringComparison.OrdinalIgnoreCase))
                    {
                        _ = await env.RunCommandAsync("ip", ["-6", "addr", "replace", v6, "dev", _interfaceName], cancellationToken: cancellationToken)
                            .ConfigureAwait(false);
                    }
                }

                if (_previousInterface.Mtu > 0)
                {
                    _ = await env.RunCommandAsync(
                            "ip",
                            ["link", "set", "dev", _interfaceName, "mtu", _previousInterface.Mtu.ToString(CultureInfo.InvariantCulture)],
                            cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                }

                _ = await env.RunCommandAsync(
                        "ip",
                        ["link", "set", "dev", _interfaceName, _previousInterface.IsUp ? "up" : "down"],
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }

            if (_previousPolicy is not null)
            {
                _manager._installedPolicies[_interfaceName] = _previousPolicy;
            }
        }
    }
}
