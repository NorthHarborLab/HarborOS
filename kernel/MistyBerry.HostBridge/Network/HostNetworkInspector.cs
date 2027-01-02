using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using MistyBerry.HostBridge.Firewall;

namespace MistyBerry.HostBridge.Network;

/// <summary>
/// 融合 Linux sysfs, iproute2 JSON, WireGuard 内核转储与 4 类持久化配置目录以构建完整的宿主机网络快照
/// </summary>
internal sealed class HostNetworkInspector
{
    /// <summary>
    /// 定义默认保护的 MistyBerry 管理与 SSH 端口集合
    /// </summary>
    private static readonly int[] DefaultProtectedPorts = [22, 81, 82, 83];

    /// <summary>
    /// 保存注入的宿主机文件系统与命令执行环境
    /// </summary>
    private readonly IHostNetworkEnvironment _env;

    /// <summary>
    /// 保存时钟提供程序用于记录采样时间戳
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// 初始化宿主机网络状态采样检查器
    /// </summary>
    /// <param name="env">文件系统与外部命令执行环境</param>
    /// <param name="timeProvider">时钟提供程序</param>
    public HostNetworkInspector(IHostNetworkEnvironment env, TimeProvider timeProvider)
    {
        _env = env;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// 采集宿主机当前网络接口, 路由表, DNS, 持久化后端归属与管理网卡识别快照
    /// </summary>
    /// <param name="query">可选客户端 IP 与管理端口上下文</param>
    /// <param name="pendingRollback">当前协调器挂起的回滚状态</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>完整宿主机网络快照</returns>
    public async Task<HostNetSnapshot> CaptureSnapshotAsync(
        HostNetSnapshotQuery? query,
        HostNetPendingRollback? pendingRollback,
        CancellationToken cancellationToken = default)
    {
        var linkMap = await ReadIpLinksAsync(cancellationToken).ConfigureAwait(false);
        var addrMap = await ReadIpAddressesAsync(cancellationToken).ConfigureAwait(false);
        var routes = await ReadAllRoutesAsync(cancellationToken).ConfigureAwait(false);
        var wgMap = await ReadWireGuardDumpAsync(cancellationToken).ConfigureAwait(false);
        var (globalDns, perLinkDns) = await ReadDnsConfigurationAsync(cancellationToken).ConfigureAwait(false);
        var persistenceContext = await ProbePersistenceContextAsync(cancellationToken).ConfigureAwait(false);

        var allNames = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var sysDir in _env.GetDirectories("/sys/class/net"))
        {
            var name = Path.GetFileName(sysDir);
            if (!string.IsNullOrWhiteSpace(name))
            {
                allNames.Add(name);
            }
        }

        foreach (var name in linkMap.Keys)
        {
            allNames.Add(name);
        }

        foreach (var name in addrMap.Keys)
        {
            allNames.Add(name);
        }

        var rawInterfaces = new List<RawInterfaceBuilder>(allNames.Count);
        foreach (var name in allNames)
        {
            linkMap.TryGetValue(name, out var linkInfo);
            addrMap.TryGetValue(name, out var addrInfo);
            wgMap.TryGetValue(name, out var wgInfo);
            perLinkDns.TryGetValue(name, out var linkDnsList);

            rawInterfaces.Add(BuildRawInterface(
                name,
                linkInfo,
                addrInfo,
                wgInfo,
                routes,
                linkDnsList ?? globalDns,
                persistenceContext));
        }

        var managementSet = IdentifyManagementInterfaces(rawInterfaces, routes, query);
        var primaryBackend = ResolvePrimaryPersistenceBackend(rawInterfaces, persistenceContext);

        var finalInterfaces = new HostNetInterfaceSnapshot[rawInterfaces.Count];
        for (var i = 0; i < rawInterfaces.Count; i++)
        {
            var item = rawInterfaces[i];
            finalInterfaces[i] = new HostNetInterfaceSnapshot(
                Name: item.Name,
                Kind: item.Kind,
                OperState: item.OperState,
                IsUp: item.IsUp,
                Carrier: item.Carrier,
                MacAddress: item.MacAddress,
                Mtu: item.Mtu,
                SpeedMbps: item.SpeedMbps,
                Ipv4Addresses: item.Ipv4Addresses,
                Ipv6Addresses: item.Ipv6Addresses,
                GatewayIpv4: item.GatewayIpv4,
                GatewayIpv6: item.GatewayIpv6,
                DnsServers: item.DnsServers,
                RxBytes: item.RxBytes,
                TxBytes: item.TxBytes,
                RxPackets: item.RxPackets,
                TxPackets: item.TxPackets,
                RxErrors: item.RxErrors,
                TxErrors: item.TxErrors,
                RxDropped: item.RxDropped,
                TxDropped: item.TxDropped,
                PersistenceBackend: item.PersistenceBackend,
                Ipv4Mode: item.Ipv4Mode,
                IsManagementInterface: managementSet.Contains(item.Name),
                WireGuard: item.WireGuard,
                Ipv6Mode: item.Ipv6Mode);
        }

        var managementNames = managementSet.OrderBy(static n => n, StringComparer.Ordinal).ToArray();
        return new HostNetSnapshot(
            Interfaces: finalInterfaces,
            Routes: routes.ToArray(),
            DnsServers: globalDns,
            PrimaryPersistenceBackend: primaryBackend,
            ManagementInterfaces: managementNames,
            PendingRollback: pendingRollback,
            SampledAtUnixMs: _timeProvider.GetUtcNow().ToUnixTimeMilliseconds());
    }

    /// <summary>
    /// 结合 sysfs 与 iproute2 元数据构建单个网络接口的中间状态
    /// </summary>
    /// <param name="name">接口名称</param>
    /// <param name="linkInfo">可选 ip -j -d link 解析项</param>
    /// <param name="addrInfo">可选 ip -j addr 解析项</param>
    /// <param name="wgInfo">可选 WireGuard 内核运行快照</param>
    /// <param name="routes">全局路由表</param>
    /// <param name="effectiveDns">接口关联 DNS 列表</param>
    /// <param name="persistence">宿主机持久化探测上下文</param>
    /// <returns>构建完成的接口中间模型</returns>
    private RawInterfaceBuilder BuildRawInterface(
        string name,
        ParsedIpLink? linkInfo,
        ParsedIpAddr? addrInfo,
        HostWireGuardRuntimeSnapshot? wgInfo,
        IReadOnlyList<HostNetRouteEntry> routes,
        string[] effectiveDns,
        PersistenceProbeContext persistence)
    {
        var sysDir = $"/sys/class/net/{name}";
        var hasSysDir = _env.DirectoryExists(sysDir);
        var ueventText = ReadSysText($"{sysDir}/uevent");
        var sysType = ReadSysInt($"{sysDir}/type");
        var kind = ClassifyInterfaceKind(name, sysDir, hasSysDir, ueventText, sysType, linkInfo, wgInfo);

        var operState = ReadSysText($"{sysDir}/operstate")?.ToLowerInvariant()
                        ?? linkInfo?.OperState?.ToLowerInvariant()
                        ?? "unknown";

        bool isUp;
        var sysFlagsHex = ReadSysText($"{sysDir}/flags");
        if (!string.IsNullOrEmpty(sysFlagsHex) && TryParseHexOrInt(sysFlagsHex, out var flagsVal))
        {
            isUp = (flagsVal & 0x1) != 0;
        }
        else if (linkInfo is not null)
        {
            isUp = linkInfo.IsUp;
        }
        else
        {
            isUp = string.Equals(operState, "up", StringComparison.OrdinalIgnoreCase);
        }

        bool carrier;
        var sysCarrier = ReadSysInt($"{sysDir}/carrier");
        if (sysCarrier.HasValue)
        {
            carrier = sysCarrier.Value == 1;
        }
        else if (linkInfo is not null)
        {
            carrier = isUp && !linkInfo.NoCarrier;
        }
        else
        {
            carrier = isUp && (kind is "loopback" or "wireguard" || string.Equals(operState, "up", StringComparison.Ordinal));
        }

        var rawMac = ReadSysText($"{sysDir}/address") ?? linkInfo?.MacAddress ?? string.Empty;
        var macAddress = kind is "wireguard" or "tun" && string.Equals(rawMac, "00:00:00:00:00:00", StringComparison.Ordinal)
            ? string.Empty
            : rawMac.ToLowerInvariant();

        var mtu = ReadSysInt($"{sysDir}/mtu") ?? linkInfo?.Mtu ?? 1500;
        var rawSpeed = ReadSysInt($"{sysDir}/speed");
        int? speedMbps = rawSpeed is > 0 and < 10_000_000 ? rawSpeed.Value : null;

        var rxBytes = ReadSysLong($"{sysDir}/statistics/rx_bytes") ?? linkInfo?.RxBytes ?? 0L;
        var txBytes = ReadSysLong($"{sysDir}/statistics/tx_bytes") ?? linkInfo?.TxBytes ?? 0L;
        var rxPackets = ReadSysLong($"{sysDir}/statistics/rx_packets") ?? linkInfo?.RxPackets ?? 0L;
        var txPackets = ReadSysLong($"{sysDir}/statistics/tx_packets") ?? linkInfo?.TxPackets ?? 0L;
        var rxErrors = ReadSysLong($"{sysDir}/statistics/rx_errors") ?? linkInfo?.RxErrors ?? 0L;
        var txErrors = ReadSysLong($"{sysDir}/statistics/tx_errors") ?? linkInfo?.TxErrors ?? 0L;
        var rxDropped = ReadSysLong($"{sysDir}/statistics/rx_dropped") ?? linkInfo?.RxDropped ?? 0L;
        var txDropped = ReadSysLong($"{sysDir}/statistics/tx_dropped") ?? linkInfo?.TxDropped ?? 0L;

        var ipv4Cidrs = addrInfo?.Ipv4Cidrs ?? [];
        var ipv6Cidrs = addrInfo?.Ipv6Cidrs ?? [];

        string? gatewayIpv4 = null;
        var bestV4Metric = int.MaxValue;
        string? gatewayIpv6 = null;
        var bestV6Metric = int.MaxValue;

        foreach (var route in routes)
        {
            if (!string.Equals(route.InterfaceName, name, StringComparison.Ordinal)
                || !string.Equals(route.Table, "main", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(route.Gateway))
            {
                continue;
            }

            var isDefault = string.Equals(route.Destination, "default", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(route.Destination, "0.0.0.0/0", StringComparison.Ordinal)
                            || string.Equals(route.Destination, "::/0", StringComparison.Ordinal);
            if (!isDefault)
            {
                continue;
            }

            if (!route.IsIpv6 && route.Metric <= bestV4Metric)
            {
                bestV4Metric = route.Metric;
                gatewayIpv4 = route.Gateway;
            }
            else if (route.IsIpv6 && route.Metric <= bestV6Metric)
            {
                bestV6Metric = route.Metric;
                gatewayIpv6 = route.Gateway;
            }
        }

        var (backend, ipv4Mode, ipv6Mode) = ResolveInterfacePersistence(
            name,
            kind,
            addrInfo,
            routes,
            persistence);

        var wgSnapshot = string.Equals(kind, "wireguard", StringComparison.Ordinal)
            ? (wgInfo ?? new HostWireGuardRuntimeSnapshot(string.Empty, 0, null, []))
            : null;

        return new RawInterfaceBuilder(
            Name: name,
            Kind: kind,
            OperState: operState,
            IsUp: isUp,
            Carrier: carrier,
            MacAddress: macAddress,
            Mtu: mtu,
            SpeedMbps: speedMbps,
            Ipv4Addresses: ipv4Cidrs,
            Ipv6Addresses: ipv6Cidrs,
            GatewayIpv4: gatewayIpv4,
            GatewayIpv6: gatewayIpv6,
            DnsServers: effectiveDns,
            RxBytes: rxBytes,
            TxBytes: txBytes,
            RxPackets: rxPackets,
            TxPackets: txPackets,
            RxErrors: rxErrors,
            TxErrors: txErrors,
            RxDropped: rxDropped,
            TxDropped: txDropped,
            PersistenceBackend: backend,
            Ipv4Mode: ipv4Mode,
            Ipv6Mode: ipv6Mode,
            WireGuard: wgSnapshot);
    }

    /// <summary>
    /// 按 sysfs, uevent 与 ip -d link 精确识别 8 类网络接口类型
    /// </summary>
    /// <param name="name">接口名</param>
    /// <param name="sysDir">接口在 /sys/class/net 下的目录</param>
    /// <param name="hasSysDir">是否存在 sysfs 目录</param>
    /// <param name="ueventText">uevent 文本内容</param>
    /// <param name="sysType">ARPHRD 数值类型</param>
    /// <param name="linkInfo">可选 ip -d link 元数据</param>
    /// <param name="wgInfo">可选 WireGuard 转储项</param>
    /// <returns>规范化的接口分类字符串</returns>
    private string ClassifyInterfaceKind(
        string name,
        string sysDir,
        bool hasSysDir,
        string? ueventText,
        int? sysType,
        ParsedIpLink? linkInfo,
        HostWireGuardRuntimeSnapshot? wgInfo)
    {
        if (string.Equals(name, "lo", StringComparison.Ordinal)
            || sysType == 772
            || string.Equals(linkInfo?.LinkType, "loopback", StringComparison.OrdinalIgnoreCase))
        {
            return "loopback";
        }

        var infoKind = linkInfo?.InfoKind?.ToLowerInvariant();
        var devType = ExtractUeventField(ueventText, "DEVTYPE")?.ToLowerInvariant();

        if (wgInfo is not null
            || string.Equals(infoKind, "wireguard", StringComparison.Ordinal)
            || string.Equals(devType, "wireguard", StringComparison.Ordinal))
        {
            return "wireguard";
        }

        if (string.Equals(infoKind, "bridge", StringComparison.Ordinal)
            || string.Equals(devType, "bridge", StringComparison.Ordinal)
            || _env.DirectoryExists($"{sysDir}/bridge"))
        {
            return "bridge";
        }

        if (string.Equals(infoKind, "tun", StringComparison.Ordinal)
            || string.Equals(infoKind, "tap", StringComparison.Ordinal)
            || string.Equals(devType, "tun", StringComparison.Ordinal)
            || _env.FileExists($"{sysDir}/tun_flags")
            || sysType == 65534)
        {
            return "tun";
        }

        if (string.Equals(infoKind, "vlan", StringComparison.Ordinal)
            || string.Equals(devType, "vlan", StringComparison.Ordinal)
            || _env.FileExists($"/proc/net/vlan/{name}"))
        {
            return "vlan";
        }

        if (string.Equals(infoKind, "veth", StringComparison.Ordinal)
            || string.Equals(devType, "veth", StringComparison.Ordinal)
            || name.StartsWith("veth", StringComparison.OrdinalIgnoreCase))
        {
            return "veth";
        }

        if (!string.IsNullOrEmpty(infoKind)
            && infoKind is not ("ether" or "wlan"))
        {
            return "virtual";
        }

        if (hasSysDir)
        {
            var sysTarget = _env.ReadLinkTarget(sysDir);
            if (!string.IsNullOrEmpty(sysTarget) && sysTarget.Contains("/devices/virtual/", StringComparison.Ordinal))
            {
                return "virtual";
            }

            if (_env.DirectoryExists($"{sysDir}/device") || _env.ReadLinkTarget($"{sysDir}/device") is not null)
            {
                return "physical";
            }

            if (!string.IsNullOrEmpty(sysTarget) && !sysTarget.Contains("/devices/virtual/", StringComparison.Ordinal))
            {
                return "physical";
            }

            return "virtual";
        }

        if (string.Equals(linkInfo?.LinkType, "ether", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(infoKind))
        {
            return "physical";
        }

        return "virtual";
    }

    /// <summary>
    /// 识别承载当前客户端会话路由或监听管理端口的宿主机网卡名称集合
    /// </summary>
    /// <param name="interfaces">全部已采集接口</param>
    /// <param name="routes">全局路由表</param>
    /// <param name="query">可选客户端 IP 与管理端口上下文</param>
    /// <returns>受保护的管理网卡名称集合</returns>
    private HashSet<string> IdentifyManagementInterfaces(
        IReadOnlyList<RawInterfaceBuilder> interfaces,
        IReadOnlyList<HostNetRouteEntry> routes,
        HostNetSnapshotQuery? query)
    {
        var management = new HashSet<string>(StringComparer.Ordinal);
        var byName = interfaces.ToDictionary(static i => i.Name, StringComparer.Ordinal);

        // 1. 若提供了非回环 ClientIp, 通过主路由表最长前缀匹配定位出站网卡
        if (!string.IsNullOrWhiteSpace(query?.ClientIp)
            && IPAddress.TryParse(query.ClientIp.Trim(), out var clientIp)
            && !IPAddress.IsLoopback(clientIp))
        {
            var routedIface = MatchLongestPrefixInterface(clientIp, routes, interfaces);
            if (!string.IsNullOrEmpty(routedIface))
            {
                management.Add(routedIface);
            }
        }

        // 2. 检查 /proc/net/tcp 与 tcp6 中管理端口如 22/81/82/83 绑定的本机特定 IP 或通配监听默认网关网卡
        var protectedPorts = new HashSet<int>(DefaultProtectedPorts);
        if (query?.ManagementPorts is not null)
        {
            foreach (var p in query.ManagementPorts)
            {
                if (p is >= 1 and <= 65535)
                {
                    protectedPorts.Add(p);
                }
            }
        }

        foreach (var sshPort in HostIptablesEngine.DetectListeningSshPorts())
        {
            protectedPorts.Add(sshPort);
        }

        var (specificListenIps, hasWildcardListen) = ReadListeningAddressesForPorts(protectedPorts);
        if (specificListenIps.Count > 0)
        {
            foreach (var iface in interfaces)
            {
                if (iface.Kind == "loopback")
                {
                    continue;
                }

                if (InterfaceOwnsAnyIp(iface, specificListenIps))
                {
                    management.Add(iface.Name);
                }
            }
        }

        // 3. 通配监听或离线环境下, 主路由表默认网关所在的活跃物理或桥接网卡属于管理承载面
        if (hasWildcardListen || management.Count == 0)
        {
            foreach (var route in routes)
            {
                if (!string.Equals(route.Table, "main", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var isDefault = string.Equals(route.Destination, "default", StringComparison.OrdinalIgnoreCase)
                                || string.Equals(route.Destination, "0.0.0.0/0", StringComparison.Ordinal)
                                || string.Equals(route.Destination, "::/0", StringComparison.Ordinal);
                if (isDefault
                    && byName.TryGetValue(route.InterfaceName, out var gwIface)
                    && gwIface.Kind is "physical" or "bridge" or "vlan")
                {
                    management.Add(gwIface.Name);
                }
            }
        }

        // 4. 若仍未识别到且宿主机仅有一块处于 UP 状态并配有地址的物理网卡, 将其标记为唯一管理网卡
        if (management.Count == 0)
        {
            var activePhysicals = interfaces
                .Where(static i => i.Kind == "physical" && i.IsUp && (i.Ipv4Addresses.Length > 0 || i.Ipv6Addresses.Length > 0))
                .ToArray();
            if (activePhysicals.Length == 1)
            {
                management.Add(activePhysicals[0].Name);
            }
        }

        return management;
    }

    /// <summary>
    /// 在主路由表与接口直连 CIDR 中按最长前缀匹配查找目标 IP 的承载网卡名称
    /// </summary>
    /// <param name="targetIp">目标 IP 地址</param>
    /// <param name="routes">路由表条目</param>
    /// <param name="interfaces">接口列表</param>
    /// <returns>匹配的网卡名称或 null</returns>
    private static string? MatchLongestPrefixInterface(
        IPAddress targetIp,
        IReadOnlyList<HostNetRouteEntry> routes,
        IReadOnlyList<RawInterfaceBuilder> interfaces)
    {
        string? bestIface = null;
        var bestPrefix = -1;
        var bestMetric = int.MaxValue;

        foreach (var route in routes)
        {
            if (!string.Equals(route.Table, "main", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!HostNetworkValidation.TryMatchRoutePrefix(targetIp, route.Destination, route.IsIpv6, out var prefix))
            {
                continue;
            }

            if (prefix > bestPrefix || (prefix == bestPrefix && route.Metric < bestMetric))
            {
                bestPrefix = prefix;
                bestMetric = route.Metric;
                bestIface = route.InterfaceName;
            }
        }

        if (bestPrefix <= 0)
        {
            var isV6 = targetIp.AddressFamily == AddressFamily.InterNetworkV6;
            foreach (var iface in interfaces)
            {
                if (iface.Kind == "loopback" || !iface.IsUp)
                {
                    continue;
                }

                var cidrs = isV6 ? iface.Ipv6Addresses : iface.Ipv4Addresses;
                foreach (var cidr in cidrs)
                {
                    if (HostNetworkValidation.TryMatchRoutePrefix(targetIp, cidr, isV6, out var prefix) && prefix > bestPrefix)
                    {
                        bestPrefix = prefix;
                        bestIface = iface.Name;
                    }
                }
            }
        }

        return bestIface;
    }

    /// <summary>
    /// 判断指定网卡是否绑定了候选 IP 集合中的任一地址
    /// </summary>
    /// <param name="iface">待检查接口</param>
    /// <param name="candidateIps">候选 IP 集合</param>
    /// <returns>命中任一地址时返回 true</returns>
    private static bool InterfaceOwnsAnyIp(RawInterfaceBuilder iface, HashSet<IPAddress> candidateIps)
    {
        foreach (var cidr in iface.Ipv4Addresses.Concat(iface.Ipv6Addresses))
        {
            var slash = cidr.IndexOf('/', StringComparison.Ordinal);
            var ipPart = slash > 0 ? cidr[..slash] : cidr;
            if (IPAddress.TryParse(ipPart, out var ip) && candidateIps.Contains(ip))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 从 /proc/net/tcp 与 /proc/net/tcp6 读取受保护端口当前监听的本机 IP 地址
    /// </summary>
    /// <param name="protectedPorts">受保护的端口号集合</param>
    /// <returns>特定本机监听 IP 集合与是否存在 0.0.0.0/:: 通配监听元组</returns>
    private (HashSet<IPAddress> SpecificIps, bool HasWildcard) ReadListeningAddressesForPorts(HashSet<int> protectedPorts)
    {
        var specific = new HashSet<IPAddress>();
        var wildcard = false;

        ParseProcTcpFile("/proc/net/tcp", isIpv6: false, protectedPorts, specific, ref wildcard);
        ParseProcTcpFile("/proc/net/tcp6", isIpv6: true, protectedPorts, specific, ref wildcard);

        return (specific, wildcard);
    }

    /// <summary>
    /// 解析单个 /proc/net/tcp 或 tcp6 套接字表中处于 LISTEN 状态 0A 的监听条目
    /// </summary>
    /// <param name="path">proc 文件路径</param>
    /// <param name="isIpv6">是否为 tcp6</param>
    /// <param name="protectedPorts">目标端口集合</param>
    /// <param name="specific">收集特定本机 IP 的集合</param>
    /// <param name="wildcard">命中通配监听时置为 true</param>
    private void ParseProcTcpFile(
        string path,
        bool isIpv6,
        HashSet<int> protectedPorts,
        HashSet<IPAddress> specific,
        ref bool wildcard)
    {
        if (!_env.FileExists(path))
        {
            return;
        }

        string content;
        try
        {
            content = _env.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        foreach (var rawLine in content.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith("sl", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 4 || !string.Equals(parts[3], "0A", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var local = parts[1];
            var colonIdx = local.IndexOf(':', StringComparison.Ordinal);
            if (colonIdx <= 0 || colonIdx == local.Length - 1)
            {
                continue;
            }

            if (!int.TryParse(local[(colonIdx + 1)..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var port)
                || !protectedPorts.Contains(port))
            {
                continue;
            }

            var hexIp = local[..colonIdx];
            if (!isIpv6 && hexIp.Length == 8 && uint.TryParse(hexIp, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v4Raw))
            {
                if (v4Raw == 0)
                {
                    wildcard = true;
                }
                else
                {
                    var ip = new IPAddress(v4Raw);
                    if (!IPAddress.IsLoopback(ip))
                    {
                        specific.Add(ip);
                    }
                }
            }
            else if (isIpv6 && hexIp.Length == 32)
            {
                if (string.Equals(hexIp, "00000000000000000000000000000000", StringComparison.Ordinal))
                {
                    wildcard = true;
                }
            }
        }
    }

    /// <summary>
    /// 调用 ip -j -d -s link show 读取全部接口链路种类, 状态标志与计数器
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>按接口名索引的链路元数据字典</returns>
    private async Task<Dictionary<string, ParsedIpLink>> ReadIpLinksAsync(CancellationToken cancellationToken)
    {
        var map = new Dictionary<string, ParsedIpLink>(StringComparer.Ordinal);
        if (!_env.CommandExists("ip"))
        {
            return map;
        }

        var result = await _env.RunCommandAsync("ip", ["-j", "-d", "-s", "link", "show"], cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        if (result.ExitCode != 0 || string.IsNullOrWhiteSpace(result.StdOut))
        {
            return map;
        }

        try
        {
            using var doc = JsonDocument.Parse(result.StdOut);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return map;
            }

            foreach (var elem in doc.RootElement.EnumerateArray())
            {
                var ifname = GetJsonString(elem, "ifname");
                if (string.IsNullOrWhiteSpace(ifname))
                {
                    continue;
                }

                var isUp = false;
                var noCarrier = false;
                if (elem.TryGetProperty("flags", out var flagsElem) && flagsElem.ValueKind == JsonValueKind.Array)
                {
                    foreach (var flagItem in flagsElem.EnumerateArray())
                    {
                        var flagStr = flagItem.GetString();
                        if (string.Equals(flagStr, "UP", StringComparison.OrdinalIgnoreCase))
                        {
                            isUp = true;
                        }
                        else if (string.Equals(flagStr, "NO-CARRIER", StringComparison.OrdinalIgnoreCase))
                        {
                            noCarrier = true;
                        }
                    }
                }

                string? infoKind = null;
                if (elem.TryGetProperty("linkinfo", out var linkInfoElem) && linkInfoElem.ValueKind == JsonValueKind.Object)
                {
                    infoKind = GetJsonString(linkInfoElem, "info_kind");
                }

                long rxBytes = 0, txBytes = 0, rxPackets = 0, txPackets = 0, rxErrors = 0, txErrors = 0, rxDropped = 0, txDropped = 0;
                if (elem.TryGetProperty("stats64", out var statsElem) && statsElem.ValueKind == JsonValueKind.Object)
                {
                    if (statsElem.TryGetProperty("rx", out var rxElem) && rxElem.ValueKind == JsonValueKind.Object)
                    {
                        rxBytes = GetJsonLong(rxElem, "bytes");
                        rxPackets = GetJsonLong(rxElem, "packets");
                        rxErrors = GetJsonLong(rxElem, "errors");
                        rxDropped = GetJsonLong(rxElem, "dropped");
                    }

                    if (statsElem.TryGetProperty("tx", out var txElem) && txElem.ValueKind == JsonValueKind.Object)
                    {
                        txBytes = GetJsonLong(txElem, "bytes");
                        txPackets = GetJsonLong(txElem, "packets");
                        txErrors = GetJsonLong(txElem, "errors");
                        txDropped = GetJsonLong(txElem, "dropped");
                    }
                }

                map[ifname] = new ParsedIpLink(
                    LinkType: GetJsonString(elem, "link_type"),
                    InfoKind: infoKind,
                    OperState: GetJsonString(elem, "operstate"),
                    MacAddress: GetJsonString(elem, "address"),
                    Mtu: GetJsonInt(elem, "mtu"),
                    IsUp: isUp,
                    NoCarrier: noCarrier,
                    RxBytes: rxBytes,
                    TxBytes: txBytes,
                    RxPackets: rxPackets,
                    TxPackets: txPackets,
                    RxErrors: rxErrors,
                    TxErrors: txErrors,
                    RxDropped: rxDropped,
                    TxDropped: txDropped);
            }
        }
        catch (JsonException)
        {
        }

        return map;
    }

    /// <summary>
    /// 调用 ip -j addr show 读取全部接口绑定的 IPv4/IPv6 CIDR 地址与动态租约标记
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>按接口名索引的地址元数据字典</returns>
    private async Task<Dictionary<string, ParsedIpAddr>> ReadIpAddressesAsync(CancellationToken cancellationToken)
    {
        var map = new Dictionary<string, ParsedIpAddr>(StringComparer.Ordinal);
        if (!_env.CommandExists("ip"))
        {
            return map;
        }

        var result = await _env.RunCommandAsync("ip", ["-j", "addr", "show"], cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        if (result.ExitCode != 0 || string.IsNullOrWhiteSpace(result.StdOut))
        {
            return map;
        }

        try
        {
            using var doc = JsonDocument.Parse(result.StdOut);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return map;
            }

            foreach (var elem in doc.RootElement.EnumerateArray())
            {
                var ifname = GetJsonString(elem, "ifname");
                if (string.IsNullOrWhiteSpace(ifname))
                {
                    continue;
                }

                var v4List = new List<string>();
                var v6List = new List<string>();
                var hasDynamicV4 = false;
                var hasDynamicV6 = false;

                if (elem.TryGetProperty("addr_info", out var addrArray) && addrArray.ValueKind == JsonValueKind.Array)
                {
                    foreach (var addr in addrArray.EnumerateArray())
                    {
                        var family = GetJsonString(addr, "family");
                        var local = GetJsonString(addr, "local");
                        var prefixLen = GetJsonInt(addr, "prefixlen");
                        if (string.IsNullOrWhiteSpace(local) || !prefixLen.HasValue)
                        {
                            continue;
                        }

                        var cidr = $"{local}/{prefixLen.Value.ToString(CultureInfo.InvariantCulture)}";
                        var isDynamic = addr.TryGetProperty("dynamic", out var dynElem) && dynElem.ValueKind == JsonValueKind.True;
                        if (string.Equals(family, "inet", StringComparison.Ordinal))
                        {
                            v4List.Add(cidr);
                            if (isDynamic)
                            {
                                hasDynamicV4 = true;
                            }
                        }
                        else if (string.Equals(family, "inet6", StringComparison.Ordinal))
                        {
                            v6List.Add(cidr);
                            if (isDynamic)
                            {
                                hasDynamicV6 = true;
                            }
                        }
                    }
                }

                map[ifname] = new ParsedIpAddr(v4List.ToArray(), v6List.ToArray(), hasDynamicV4, hasDynamicV6);
            }
        }
        catch (JsonException)
        {
        }

        return map;
    }

    /// <summary>
    /// 读取宿主机 IPv4 与 IPv6 单播路由表并过滤内核 local/broadcast 伪条目
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>合并后的路由列表</returns>
    private async Task<List<HostNetRouteEntry>> ReadAllRoutesAsync(CancellationToken cancellationToken)
    {
        var routes = new List<HostNetRouteEntry>();
        if (!_env.CommandExists("ip"))
        {
            return routes;
        }

        await AppendFamilyRoutesAsync(routes, isIpv6: false, cancellationToken).ConfigureAwait(false);
        await AppendFamilyRoutesAsync(routes, isIpv6: true, cancellationToken).ConfigureAwait(false);
        return routes;
    }

    /// <summary>
    /// 调用 ip [-6] -j route show table all 解析指定地址族的单播路由
    /// </summary>
    /// <param name="targetList">路由汇总列表</param>
    /// <param name="isIpv6">是否采集 IPv6</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>异步任务</returns>
    private async Task AppendFamilyRoutesAsync(
        List<HostNetRouteEntry> targetList,
        bool isIpv6,
        CancellationToken cancellationToken)
    {
        string[] args = isIpv6
            ? ["-6", "-j", "route", "show", "table", "all"]
            : ["-j", "route", "show", "table", "all"];

        var result = await _env.RunCommandAsync("ip", args, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0 || string.IsNullOrWhiteSpace(result.StdOut))
        {
            string[] fallbackArgs = isIpv6 ? ["-6", "-j", "route", "show"] : ["-j", "route", "show"];
            result = await _env.RunCommandAsync("ip", fallbackArgs, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (result.ExitCode != 0 || string.IsNullOrWhiteSpace(result.StdOut))
            {
                return;
            }
        }

        try
        {
            using var doc = JsonDocument.Parse(result.StdOut);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            foreach (var elem in doc.RootElement.EnumerateArray())
            {
                var table = GetJsonString(elem, "table") ?? "main";
                if (string.Equals(table, "local", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(table, "255", StringComparison.Ordinal)
                    || string.Equals(table, "0", StringComparison.Ordinal)
                    || string.Equals(table, "unspec", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var routeType = GetJsonString(elem, "type");
                if (routeType is "local" or "broadcast" or "anycast" or "multicast" or "unreachable")
                {
                    continue;
                }

                var dst = GetJsonString(elem, "dst") ?? "default";
                if (isIpv6 && dst.StartsWith("ff00:", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var dev = GetJsonString(elem, "dev") ?? string.Empty;
                if (string.IsNullOrEmpty(dev))
                {
                    continue;
                }

                targetList.Add(new HostNetRouteEntry(
                    Destination: dst,
                    Gateway: GetJsonString(elem, "gateway"),
                    InterfaceName: dev,
                    Protocol: GetJsonString(elem, "protocol") ?? "kernel",
                    Metric: GetJsonInt(elem, "metric") ?? 0,
                    Scope: GetJsonString(elem, "scope") ?? "global",
                    Table: table,
                    IsIpv6: isIpv6));
            }
        }
        catch (JsonException)
        {
        }
    }

    /// <summary>
    /// 调用 wg show all dump 一次性采样全部 WireGuard 接口的公钥, 端口, FwMark 与对端握手流量, 严格剥离私钥与预共享密钥明文
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>按接口名索引的 WireGuard 运行快照字典</returns>
    private async Task<Dictionary<string, HostWireGuardRuntimeSnapshot>> ReadWireGuardDumpAsync(
        CancellationToken cancellationToken)
    {
        var map = new Dictionary<string, HostWireGuardRuntimeSnapshot>(StringComparer.Ordinal);
        if (!_env.CommandExists("wg") || !_env.HasPrivilege())
        {
            return map;
        }

        var result = await _env.RunCommandAsync("wg", ["show", "all", "dump"], cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        if (result.ExitCode != 0 || string.IsNullOrWhiteSpace(result.StdOut))
        {
            return map;
        }

        var headerByIface = new Dictionary<string, (string PublicKey, int ListenPort, string? FwMark)>(StringComparer.Ordinal);
        var peersByIface = new Dictionary<string, List<HostWireGuardPeerRuntimeSnapshot>>(StringComparer.Ordinal);

        foreach (var rawLine in result.StdOut.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var cols = line.Split('\t');
            if (cols.Length == 5)
            {
                // 接口头格式: iface, private-key (丢弃), public-key, listen-port, fwmark
                var iface = cols[0];
                var pubKey = cols[2] == "(none)" ? string.Empty : cols[2];
                _ = int.TryParse(cols[3], NumberStyles.None, CultureInfo.InvariantCulture, out var listenPort);
                var fwMark = string.IsNullOrWhiteSpace(cols[4]) || string.Equals(cols[4], "off", StringComparison.OrdinalIgnoreCase)
                    ? null
                    : cols[4];
                headerByIface[iface] = (pubKey, listenPort, fwMark);
                if (!peersByIface.ContainsKey(iface))
                {
                    peersByIface[iface] = [];
                }
            }
            else if (cols.Length >= 9)
            {
                // 对端行格式: iface, public-key, preshared-key (仅转换布尔标记), endpoint, allowed-ips, handshake, rx, tx, keepalive
                var iface = cols[0];
                var peerPub = cols[1];
                var hasPsk = !string.IsNullOrWhiteSpace(cols[2]) && !string.Equals(cols[2], "(none)", StringComparison.Ordinal);
                var endpoint = string.IsNullOrWhiteSpace(cols[3]) || string.Equals(cols[3], "(none)", StringComparison.Ordinal)
                    ? null
                    : cols[3];
                var allowedIps = string.IsNullOrWhiteSpace(cols[4]) || string.Equals(cols[4], "(none)", StringComparison.Ordinal)
                    ? []
                    : cols[4].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                _ = long.TryParse(cols[5], NumberStyles.None, CultureInfo.InvariantCulture, out var handshakeSec);
                _ = long.TryParse(cols[6], NumberStyles.None, CultureInfo.InvariantCulture, out var rxBytes);
                _ = long.TryParse(cols[7], NumberStyles.None, CultureInfo.InvariantCulture, out var txBytes);
                var keepalive = 0;
                if (!string.Equals(cols[8], "off", StringComparison.OrdinalIgnoreCase))
                {
                    _ = int.TryParse(cols[8], NumberStyles.None, CultureInfo.InvariantCulture, out keepalive);
                }

                if (!peersByIface.TryGetValue(iface, out var list))
                {
                    list = [];
                    peersByIface[iface] = list;
                }

                list.Add(new HostWireGuardPeerRuntimeSnapshot(
                    PublicKey: peerPub,
                    HasPresharedKey: hasPsk,
                    Endpoint: endpoint,
                    AllowedIps: allowedIps,
                    LatestHandshakeUnixSec: handshakeSec,
                    RxBytes: rxBytes,
                    TxBytes: txBytes,
                    PersistentKeepaliveSec: keepalive));
            }
        }

        foreach (var (iface, header) in headerByIface)
        {
            var peers = peersByIface.TryGetValue(iface, out var list) ? list.ToArray() : [];
            map[iface] = new HostWireGuardRuntimeSnapshot(header.PublicKey, header.ListenPort, header.FwMark, peers);
        }

        return map;
    }

    /// <summary>
    /// 读取 /etc/resolv.conf, systemd-resolved 上游文件及 resolvectl dns 以解析全局与每网卡 DNS 配置
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>全局 DNS 数组与按网卡索引的 DNS 字典元组</returns>
    private async Task<(string[] GlobalDns, Dictionary<string, string[]> PerLinkDns)> ReadDnsConfigurationAsync(
        CancellationToken cancellationToken)
    {
        var globalDns = new List<string>();
        var perLink = new Dictionary<string, string[]>(StringComparer.Ordinal);

        AppendResolvConfNameservers("/run/systemd/resolve/resolv.conf", globalDns, skipLocalStub: true);
        AppendResolvConfNameservers("/etc/resolv.conf", globalDns, skipLocalStub: globalDns.Count > 0);

        if (_env.CommandExists("resolvectl"))
        {
            var res = await _env.RunCommandAsync("resolvectl", ["dns"], cancellationToken: cancellationToken).ConfigureAwait(false);
            if (res.ExitCode == 0 && !string.IsNullOrWhiteSpace(res.StdOut))
            {
                foreach (var rawLine in res.StdOut.Split('\n'))
                {
                    var line = rawLine.Trim();
                    var colonIdx = line.IndexOf(':', StringComparison.Ordinal);
                    if (colonIdx <= 0)
                    {
                        continue;
                    }

                    var header = line[..colonIdx].Trim();
                    var serversPart = line[(colonIdx + 1)..].Trim();
                    var linkDns = new List<string>();
                    foreach (var token in serversPart.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var clean = token.Contains('%', StringComparison.Ordinal)
                            ? token[..token.IndexOf('%', StringComparison.Ordinal)]
                            : token;
                        if (IPAddress.TryParse(clean, out var parsed))
                        {
                            var normalized = parsed.ToString();
                            linkDns.Add(normalized);
                            if (!globalDns.Contains(normalized, StringComparer.Ordinal))
                            {
                                globalDns.Add(normalized);
                            }
                        }
                    }

                    // 解析形如 Link 2 (eth0) 的括号内接口名
                    var openParen = header.LastIndexOf('(');
                    var closeParen = header.LastIndexOf(')');
                    if (openParen >= 0 && closeParen > openParen + 1 && linkDns.Count > 0)
                    {
                        var ifname = header[(openParen + 1)..closeParen].Trim();
                        perLink[ifname] = linkDns.ToArray();
                    }
                }
            }
        }

        return (globalDns.ToArray(), perLink);
    }

    /// <summary>
    /// 从 resolv.conf 格式文本文件中提取 nameserver 条目
    /// </summary>
    /// <param name="path">文件路径</param>
    /// <param name="collector">去重收集列表</param>
    /// <param name="skipLocalStub">是否跳过 127.0.0.53 本地存根解析器</param>
    private void AppendResolvConfNameservers(string path, List<string> collector, bool skipLocalStub)
    {
        if (!_env.FileExists(path))
        {
            return;
        }

        try
        {
            foreach (var rawLine in _env.ReadAllText(path).Split('\n'))
            {
                var line = rawLine.Trim();
                if (!line.StartsWith("nameserver", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2)
                {
                    continue;
                }

                var candidate = parts[1];
                if (candidate.Contains('%', StringComparison.Ordinal))
                {
                    candidate = candidate[..candidate.IndexOf('%', StringComparison.Ordinal)];
                }

                if (!IPAddress.TryParse(candidate, out var ip))
                {
                    continue;
                }

                var ipStr = ip.ToString();
                if (skipLocalStub && string.Equals(ipStr, "127.0.0.53", StringComparison.Ordinal))
                {
                    continue;
                }

                if (!collector.Contains(ipStr, StringComparer.Ordinal))
                {
                    collector.Add(ipStr);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// 探测宿主机上 NetworkManager, netplan, systemd-networkd 与 ifupdown 四类持久化后端的配置文件及设备接管状态
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>持久化探测上下文</returns>
    private async Task<PersistenceProbeContext> ProbePersistenceContextAsync(CancellationToken cancellationToken)
    {
        var nmRunning = false;
        var nmManagedDevices = new Dictionary<string, string>(StringComparer.Ordinal);
        if (_env.CommandExists("nmcli"))
        {
            var general = await _env.RunCommandAsync("nmcli", ["-t", "-f", "RUNNING", "general"], cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            nmRunning = general.ExitCode == 0 && general.StdOut.Trim().Equals("running", StringComparison.OrdinalIgnoreCase);

            if (nmRunning)
            {
                var devStatus = await _env.RunCommandAsync(
                        "nmcli",
                        ["-t", "-f", "DEVICE,STATE,CONNECTION", "device", "status"],
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                if (devStatus.ExitCode == 0 && !string.IsNullOrWhiteSpace(devStatus.StdOut))
                {
                    foreach (var rawLine in devStatus.StdOut.Split('\n'))
                    {
                        var line = rawLine.Trim();
                        var cols = line.Split(':');
                        if (cols.Length >= 2 && !string.IsNullOrWhiteSpace(cols[0]))
                        {
                            var state = cols[1].Trim();
                            if (!state.Equals("unmanaged", StringComparison.OrdinalIgnoreCase))
                            {
                                nmManagedDevices[cols[0].Trim()] = cols.Length >= 3 ? cols[2].Trim() : string.Empty;
                            }
                        }
                    }
                }
            }
        }

        var netplanModes = new Dictionary<string, (string Ipv4Mode, string Ipv6Mode)>(StringComparer.Ordinal);
        var hasNetplanFiles = false;
        var netplanUsesNmRenderer = false;
        if (_env.DirectoryExists("/etc/netplan"))
        {
            var yamlFiles = _env.GetFiles("/etc/netplan", "*.yaml")
                .Concat(_env.GetFiles("/etc/netplan", "*.yml"))
                .OrderBy(static f => f, StringComparer.Ordinal)
                .ToArray();
            hasNetplanFiles = yamlFiles.Length > 0;
            foreach (var file in yamlFiles)
            {
                try
                {
                    var text = _env.ReadAllText(file);
                    if (text.Contains("renderer: NetworkManager", StringComparison.OrdinalIgnoreCase))
                    {
                        netplanUsesNmRenderer = true;
                    }

                    ParseNetplanYamlInterfaces(text, netplanModes);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }

        var networkdModes = new Dictionary<string, (string Ipv4Mode, string Ipv6Mode)>(StringComparer.Ordinal);
        var hasNetworkdDir = _env.DirectoryExists("/etc/systemd/network") || _env.DirectoryExists("/run/systemd/network");
        if (_env.DirectoryExists("/etc/systemd/network"))
        {
            foreach (var file in _env.GetFiles("/etc/systemd/network", "*.network"))
            {
                try
                {
                    ParseSystemdNetworkFile(_env.ReadAllText(file), networkdModes);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }

        var ifupdownModes = new Dictionary<string, (string Ipv4Mode, string Ipv6Mode)>(StringComparer.Ordinal);
        var hasIfupdown = _env.FileExists("/etc/network/interfaces") || _env.DirectoryExists("/etc/network/interfaces.d");
        if (_env.FileExists("/etc/network/interfaces"))
        {
            try
            {
                ParseIfupdownFile(_env.ReadAllText("/etc/network/interfaces"), ifupdownModes);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        if (_env.DirectoryExists("/etc/network/interfaces.d"))
        {
            foreach (var file in _env.GetFiles("/etc/network/interfaces.d", "*"))
            {
                try
                {
                    ParseIfupdownFile(_env.ReadAllText(file), ifupdownModes);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }

        return new PersistenceProbeContext(
            NmRunning: nmRunning,
            NmManagedDevices: nmManagedDevices,
            HasNetplanCommand: _env.CommandExists("netplan"),
            HasNetplanFiles: hasNetplanFiles,
            NetplanUsesNmRenderer: netplanUsesNmRenderer,
            NetplanInterfaceModes: netplanModes,
            HasNetworkctlCommand: _env.CommandExists("networkctl"),
            HasNetworkdDir: hasNetworkdDir,
            NetworkdInterfaceModes: networkdModes,
            HasIfupCommand: _env.CommandExists("ifup"),
            HasIfupdownFiles: hasIfupdown,
            IfupdownInterfaceModes: ifupdownModes);
    }

    /// <summary>
    /// 判定单个网络接口所属的持久化后端与 IPv4/IPv6 地址模式
    /// </summary>
    /// <param name="name">接口名称</param>
    /// <param name="kind">接口种类</param>
    /// <param name="addrInfo">运行时地址信息</param>
    /// <param name="routes">全局路由表</param>
    /// <param name="ctx">宿主机持久化探测上下文</param>
    /// <returns>持久化后端标识, IPv4 模式与 IPv6 模式三元组</returns>
    private static (string Backend, string Ipv4Mode, string Ipv6Mode) ResolveInterfacePersistence(
        string name,
        string kind,
        ParsedIpAddr? addrInfo,
        IReadOnlyList<HostNetRouteEntry> routes,
        PersistenceProbeContext ctx)
    {
        var runtimeV4Mode = InferRuntimeIpv4Mode(name, addrInfo, routes);
        var runtimeV6Mode = InferRuntimeIpv6Mode(addrInfo);

        if (kind is "loopback" or "wireguard" or "veth" or "tun")
        {
            return ("unmanaged", runtimeV4Mode, runtimeV6Mode);
        }

        if (ctx.NetplanInterfaceModes.TryGetValue(name, out var npMode))
        {
            return ("netplan", CoalesceMode(npMode.Ipv4Mode, runtimeV4Mode), CoalesceMode(npMode.Ipv6Mode, runtimeV6Mode));
        }

        if (ctx.NmRunning && ctx.NmManagedDevices.ContainsKey(name))
        {
            return ("network-manager", runtimeV4Mode, runtimeV6Mode);
        }

        if (ctx.NetworkdInterfaceModes.TryGetValue(name, out var ndMode))
        {
            return ("systemd-networkd", CoalesceMode(ndMode.Ipv4Mode, runtimeV4Mode), CoalesceMode(ndMode.Ipv6Mode, runtimeV6Mode));
        }

        if (ctx.IfupdownInterfaceModes.TryGetValue(name, out var ifMode))
        {
            return ("ifupdown", CoalesceMode(ifMode.Ipv4Mode, runtimeV4Mode), CoalesceMode(ifMode.Ipv6Mode, runtimeV6Mode));
        }

        if (kind == "physical")
        {
            if (ctx.NmRunning)
            {
                return ("network-manager", runtimeV4Mode, runtimeV6Mode);
            }

            if (ctx.HasNetplanCommand && ctx.HasNetplanFiles && !ctx.NetplanUsesNmRenderer)
            {
                return ("netplan", runtimeV4Mode, runtimeV6Mode);
            }

            if (ctx.HasNetworkctlCommand && ctx.HasNetworkdDir)
            {
                return ("systemd-networkd", runtimeV4Mode, runtimeV6Mode);
            }

            if (ctx.HasIfupdownFiles)
            {
                return ("ifupdown", runtimeV4Mode, runtimeV6Mode);
            }
        }

        return ("unmanaged", runtimeV4Mode, runtimeV6Mode);
    }

    /// <summary>
    /// 结合物理网卡归属与宿主机守护进程活跃状态推导宿主机主用网络持久化后端
    /// </summary>
    /// <param name="interfaces">已构建的接口列表</param>
    /// <param name="ctx">持久化探测上下文</param>
    /// <returns>宿主机主持久化后端标识</returns>
    private static string ResolvePrimaryPersistenceBackend(
        IReadOnlyList<RawInterfaceBuilder> interfaces,
        PersistenceProbeContext ctx)
    {
        var physicalBackend = interfaces
            .Where(static i => i.Kind == "physical" && !string.Equals(i.PersistenceBackend, "unmanaged", StringComparison.Ordinal))
            .GroupBy(static i => i.PersistenceBackend, StringComparer.Ordinal)
            .OrderByDescending(static g => g.Count())
            .Select(static g => g.Key)
            .FirstOrDefault();

        if (!string.IsNullOrEmpty(physicalBackend))
        {
            return physicalBackend;
        }

        if (ctx.NmRunning)
        {
            return "network-manager";
        }

        if ((ctx.HasNetplanCommand && ctx.HasNetplanFiles) || ctx.NetplanInterfaceModes.Count > 0)
        {
            return "netplan";
        }

        if ((ctx.HasNetworkctlCommand && ctx.HasNetworkdDir) || ctx.NetworkdInterfaceModes.Count > 0)
        {
            return "systemd-networkd";
        }

        if (ctx.HasIfupdownFiles || ctx.HasIfupCommand)
        {
            return "ifupdown";
        }

        return "unmanaged";
    }

    /// <summary>
    /// 根据内核动态地址标记与 dhcp 协议路由推断运行时 IPv4 模式
    /// </summary>
    /// <param name="name">接口名</param>
    /// <param name="addrInfo">运行时地址</param>
    /// <param name="routes">路由列表</param>
    /// <returns>dhcp, static 或 unknown</returns>
    private static string InferRuntimeIpv4Mode(
        string name,
        ParsedIpAddr? addrInfo,
        IReadOnlyList<HostNetRouteEntry> routes)
    {
        if (addrInfo?.HasDynamicIpv4 == true)
        {
            return "dhcp";
        }

        if (routes.Any(r => !r.IsIpv6
                            && string.Equals(r.InterfaceName, name, StringComparison.Ordinal)
                            && string.Equals(r.Protocol, "dhcp", StringComparison.OrdinalIgnoreCase)))
        {
            return "dhcp";
        }

        if (addrInfo is not null && addrInfo.Ipv4Cidrs.Length > 0)
        {
            return "static";
        }

        return "unknown";
    }

    /// <summary>
    /// 根据运行时 IPv6 地址集合推断 IPv6 模式
    /// </summary>
    /// <param name="addrInfo">运行时地址</param>
    /// <returns>auto, static, disabled 或 unknown</returns>
    private static string InferRuntimeIpv6Mode(ParsedIpAddr? addrInfo)
    {
        if (addrInfo is null)
        {
            return "unknown";
        }

        if (addrInfo.Ipv6Cidrs.Length == 0)
        {
            return "disabled";
        }

        return addrInfo.HasDynamicIpv6 ? "auto" : "auto";
    }

    /// <summary>
    /// 优先取配置文件解析出的明确模式, 为 unknown 时回退运行时模式
    /// </summary>
    /// <param name="configured">配置模式</param>
    /// <param name="runtime">运行时模式</param>
    /// <returns>合并后的模式标识</returns>
    private static string CoalesceMode(string configured, string runtime)
    {
        return string.Equals(configured, "unknown", StringComparison.Ordinal) ? runtime : configured;
    }

    /// <summary>
    /// 轻量扫描 Netplan YAML 文本中的 ethernets 网卡节并提取 dhcp4/addresses 模式
    /// </summary>
    /// <param name="yamlText">Netplan YAML 内容</param>
    /// <param name="target">输出网卡模式映射</param>
    private static void ParseNetplanYamlInterfaces(
        string yamlText,
        Dictionary<string, (string Ipv4Mode, string Ipv6Mode)> target)
    {
        var inEthernets = false;
        var ethernetsIndent = -1;
        string? currentIface = null;
        var ifaceIndent = -1;
        var v4Mode = "unknown";
        var v6Mode = "unknown";

        void FlushCurrent()
        {
            if (!string.IsNullOrEmpty(currentIface))
            {
                target[currentIface] = (v4Mode, v6Mode);
            }
        }

        foreach (var rawLine in yamlText.Split('\n'))
        {
            var commentIdx = rawLine.IndexOf('#', StringComparison.Ordinal);
            var cleanLine = (commentIdx >= 0 ? rawLine[..commentIdx] : rawLine).TrimEnd('\r');
            if (string.IsNullOrWhiteSpace(cleanLine))
            {
                continue;
            }

            var indent = 0;
            while (indent < cleanLine.Length && cleanLine[indent] == ' ')
            {
                indent++;
            }

            var trimmed = cleanLine.Trim();
            if (!inEthernets)
            {
                if (string.Equals(trimmed, "ethernets:", StringComparison.Ordinal))
                {
                    inEthernets = true;
                    ethernetsIndent = indent;
                }

                continue;
            }

            if (indent <= ethernetsIndent)
            {
                FlushCurrent();
                currentIface = null;
                inEthernets = string.Equals(trimmed, "ethernets:", StringComparison.Ordinal);
                ethernetsIndent = inEthernets ? indent : -1;
                continue;
            }

            if (trimmed.EndsWith(':') && (currentIface is null || indent == ifaceIndent))
            {
                FlushCurrent();
                currentIface = trimmed[..^1].Trim().Trim('"', '\'');
                ifaceIndent = indent;
                v4Mode = "unknown";
                v6Mode = "unknown";
                continue;
            }

            if (currentIface is not null && indent > ifaceIndent)
            {
                if (trimmed.StartsWith("dhcp4:", StringComparison.OrdinalIgnoreCase))
                {
                    var val = trimmed[6..].Trim().ToLowerInvariant();
                    if (val is "true" or "yes")
                    {
                        v4Mode = "dhcp";
                    }
                    else if (val is "false" or "no" && v4Mode == "unknown")
                    {
                        v4Mode = "static";
                    }
                }
                else if (trimmed.StartsWith("dhcp6:", StringComparison.OrdinalIgnoreCase))
                {
                    var val = trimmed[6..].Trim().ToLowerInvariant();
                    if (val is "true" or "yes")
                    {
                        v6Mode = "auto";
                    }
                }
                else if (trimmed.StartsWith("addresses:", StringComparison.OrdinalIgnoreCase) && v4Mode != "dhcp")
                {
                    v4Mode = "static";
                }
            }
        }

        FlushCurrent();
    }

    /// <summary>
    /// 解析 systemd-networkd .network INI 单元文件中的 Match Name 与 Network DHCP/Address 配置
    /// </summary>
    /// <param name="iniText">单元文件内容</param>
    /// <param name="target">输出网卡模式映射</param>
    private static void ParseSystemdNetworkFile(
        string iniText,
        Dictionary<string, (string Ipv4Mode, string Ipv6Mode)> target)
    {
        var section = string.Empty;
        string? matchedName = null;
        var hasDhcpV4 = false;
        var hasAddress = false;
        var v6Mode = "unknown";

        foreach (var rawLine in iniText.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] is '#' or ';')
            {
                continue;
            }

            if (line[0] == '[' && line[^1] == ']')
            {
                section = line[1..^1].Trim();
                continue;
            }

            var eqIdx = line.IndexOf('=', StringComparison.Ordinal);
            if (eqIdx <= 0)
            {
                continue;
            }

            var key = line[..eqIdx].Trim();
            var val = line[(eqIdx + 1)..].Trim();

            if (section.Equals("Match", StringComparison.OrdinalIgnoreCase)
                && key.Equals("Name", StringComparison.OrdinalIgnoreCase)
                && !val.Contains('*', StringComparison.Ordinal))
            {
                matchedName = val;
            }
            else if (section.Equals("Network", StringComparison.OrdinalIgnoreCase))
            {
                if (key.Equals("DHCP", StringComparison.OrdinalIgnoreCase)
                    && val.ToLowerInvariant() is "yes" or "true" or "ipv4")
                {
                    hasDhcpV4 = true;
                }
                else if (key.Equals("Address", StringComparison.OrdinalIgnoreCase))
                {
                    hasAddress = true;
                }
                else if (key.Equals("IPv6AcceptRA", StringComparison.OrdinalIgnoreCase))
                {
                    v6Mode = val.ToLowerInvariant() is "yes" or "true" ? "auto" : "static";
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(matchedName))
        {
            var v4Mode = hasDhcpV4 ? "dhcp" : (hasAddress ? "static" : "unknown");
            target[matchedName] = (v4Mode, v6Mode);
        }
    }

    /// <summary>
    /// 解析 Debian ifupdown interfaces 配置文件中的 iface 接口名 inet 或 inet6 声明行
    /// </summary>
    /// <param name="text">配置文件文本</param>
    /// <param name="target">输出网卡模式映射</param>
    private static void ParseIfupdownFile(
        string text,
        Dictionary<string, (string Ipv4Mode, string Ipv6Mode)> target)
    {
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 4 && string.Equals(parts[0], "iface", StringComparison.Ordinal))
            {
                var iface = parts[1];
                var family = parts[2];
                var method = parts[3].ToLowerInvariant();
                target.TryGetValue(iface, out var current);
                var v4 = string.IsNullOrEmpty(current.Ipv4Mode) ? "unknown" : current.Ipv4Mode;
                var v6 = string.IsNullOrEmpty(current.Ipv6Mode) ? "unknown" : current.Ipv6Mode;

                if (string.Equals(family, "inet", StringComparison.Ordinal))
                {
                    v4 = method switch
                    {
                        "dhcp" => "dhcp",
                        "static" => "static",
                        _ => v4,
                    };
                }
                else if (string.Equals(family, "inet6", StringComparison.Ordinal))
                {
                    v6 = method switch
                    {
                        "auto" or "dhcp" => "auto",
                        "static" => "static",
                        _ => v6,
                    };
                }

                target[iface] = (v4, v6);
            }
        }
    }

    /// <summary>
    /// 从 sysfs uevent 键值对文本中读取指定键的值
    /// </summary>
    /// <param name="ueventText">uevent 原始内容</param>
    /// <param name="key">目标键名如 DEVTYPE</param>
    /// <returns>匹配的值或 null</returns>
    private static string? ExtractUeventField(string? ueventText, string key)
    {
        if (string.IsNullOrWhiteSpace(ueventText))
        {
            return null;
        }

        var prefix = key + "=";
        foreach (var line in ueventText.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith(prefix, StringComparison.Ordinal))
            {
                return trimmed[prefix.Length..].Trim();
            }
        }

        return null;
    }

    /// <summary>
    /// 安全读取 sysfs 单值属性文本并去除首尾空白
    /// </summary>
    /// <param name="path">sysfs 文件路径</param>
    /// <returns>文本内容或 null</returns>
    private string? ReadSysText(string path)
    {
        if (!_env.FileExists(path))
        {
            return null;
        }

        try
        {
            var val = _env.ReadAllText(path).Trim();
            return val.Length == 0 ? null : val;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// 安全读取 sysfs 32 位整型属性
    /// </summary>
    /// <param name="path">sysfs 文件路径</param>
    /// <returns>整数值或 null</returns>
    private int? ReadSysInt(string path)
    {
        var text = ReadSysText(path);
        return text is not null && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)
            ? v
            : null;
    }

    /// <summary>
    /// 安全读取 sysfs 64 位整型统计计数器
    /// </summary>
    /// <param name="path">sysfs 文件路径</param>
    /// <returns>长整型计数值或 null</returns>
    private long? ReadSysLong(string path)
    {
        var text = ReadSysText(path);
        return text is not null && long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)
            ? v
            : null;
    }

    /// <summary>
    /// 解析 0x 前缀十六进制或十进制接口标志位
    /// </summary>
    /// <param name="text">标志位字符串</param>
    /// <param name="value">解析结果</param>
    /// <returns>解析成功时返回 true</returns>
    private static bool TryParseHexOrInt(string text, out int value)
    {
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return int.TryParse(text[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        }

        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>
    /// 从 JsonElement 读取字符串属性或数值转字符串表示
    /// </summary>
    /// <param name="element">JSON 对象元素</param>
    /// <param name="propertyName">属性名</param>
    /// <returns>字符串值或 null</returns>
    private static string? GetJsonString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var prop))
        {
            return null;
        }

        return prop.ValueKind switch
        {
            JsonValueKind.String => prop.GetString(),
            JsonValueKind.Number => prop.GetRawText(),
            _ => null,
        };
    }

    /// <summary>
    /// 从 JsonElement 读取 32 位整数属性
    /// </summary>
    /// <param name="element">JSON 对象元素</param>
    /// <param name="propertyName">属性名</param>
    /// <returns>整数值或 null</returns>
    private static int? GetJsonInt(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var prop))
        {
            return null;
        }

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var val))
        {
            return val;
        }

        if (prop.ValueKind == JsonValueKind.String
            && int.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        return null;
    }

    /// <summary>
    /// 从 JsonElement 读取 64 位长整数属性
    /// </summary>
    /// <param name="element">JSON 对象元素</param>
    /// <param name="propertyName">属性名</param>
    /// <returns>长整数值, 缺失时返回 0</returns>
    private static long GetJsonLong(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var prop))
        {
            return 0L;
        }

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out var val))
        {
            return val;
        }

        return 0L;
    }

    /// <summary>
    /// 保存从 ip -j -d -s link 解析出的单接口链路信息
    /// </summary>
    /// <param name="LinkType">链路封装类型如 ether 或 loopback</param>
    /// <param name="InfoKind">驱动子类型如 wireguard, bridge, veth 或 vlan</param>
    /// <param name="OperState">运行状态文本</param>
    /// <param name="MacAddress">硬件地址</param>
    /// <param name="Mtu">最大传输单元</param>
    /// <param name="IsUp">是否具备 UP 标志</param>
    /// <param name="NoCarrier">是否带有 NO-CARRIER 标志</param>
    /// <param name="RxBytes">接收字节数</param>
    /// <param name="TxBytes">发送字节数</param>
    /// <param name="RxPackets">接收包数</param>
    /// <param name="TxPackets">发送包数</param>
    /// <param name="RxErrors">接收错误数</param>
    /// <param name="TxErrors">发送错误数</param>
    /// <param name="RxDropped">接收丢包数</param>
    /// <param name="TxDropped">发送丢包数</param>
    private sealed record ParsedIpLink(
        string? LinkType,
        string? InfoKind,
        string? OperState,
        string? MacAddress,
        int? Mtu,
        bool IsUp,
        bool NoCarrier,
        long RxBytes,
        long TxBytes,
        long RxPackets,
        long TxPackets,
        long RxErrors,
        long TxErrors,
        long RxDropped,
        long TxDropped);

    /// <summary>
    /// 保存从 ip -j addr 解析出的单接口地址集合
    /// </summary>
    /// <param name="Ipv4Cidrs">IPv4 CIDR 列表</param>
    /// <param name="Ipv6Cidrs">IPv6 CIDR 列表</param>
    /// <param name="HasDynamicIpv4">是否存在 DHCP 动态 IPv4 地址</param>
    /// <param name="HasDynamicIpv6">是否存在动态 SLAAC/DHCPv6 地址</param>
    private sealed record ParsedIpAddr(
        string[] Ipv4Cidrs,
        string[] Ipv6Cidrs,
        bool HasDynamicIpv4,
        bool HasDynamicIpv6);

    /// <summary>
    /// 保存宿主机四类持久化网络配置后端的探测上下文快照
    /// </summary>
    /// <param name="NmRunning">NetworkManager 守护进程是否正在运行</param>
    /// <param name="NmManagedDevices">nmcli 当前处于受管状态的设备与连接名映射</param>
    /// <param name="HasNetplanCommand">是否存在 netplan 命令</param>
    /// <param name="HasNetplanFiles">/etc/netplan 下是否存在 YAML 文件</param>
    /// <param name="NetplanUsesNmRenderer">Netplan 是否显式委派给 NetworkManager 渲染</param>
    /// <param name="NetplanInterfaceModes">Netplan 显式声明的接口模式字典</param>
    /// <param name="HasNetworkctlCommand">是否存在 networkctl 命令</param>
    /// <param name="HasNetworkdDir">是否存在 systemd-networkd 配置目录</param>
    /// <param name="NetworkdInterfaceModes">systemd-networkd 声明的接口模式字典</param>
    /// <param name="HasIfupCommand">是否存在 ifup 命令</param>
    /// <param name="HasIfupdownFiles">是否存在 /etc/network/interfaces 配置体系</param>
    /// <param name="IfupdownInterfaceModes">ifupdown 声明的接口模式字典</param>
    private sealed record PersistenceProbeContext(
        bool NmRunning,
        Dictionary<string, string> NmManagedDevices,
        bool HasNetplanCommand,
        bool HasNetplanFiles,
        bool NetplanUsesNmRenderer,
        Dictionary<string, (string Ipv4Mode, string Ipv6Mode)> NetplanInterfaceModes,
        bool HasNetworkctlCommand,
        bool HasNetworkdDir,
        Dictionary<string, (string Ipv4Mode, string Ipv6Mode)> NetworkdInterfaceModes,
        bool HasIfupCommand,
        bool HasIfupdownFiles,
        Dictionary<string, (string Ipv4Mode, string Ipv6Mode)> IfupdownInterfaceModes);

    /// <summary>
    /// 保存在完成管理网卡交叉识别前的单接口中间构建数据
    /// </summary>
    /// <param name="Name">接口名</param>
    /// <param name="Kind">接口种类</param>
    /// <param name="OperState">运行状态</param>
    /// <param name="IsUp">管理启用标记</param>
    /// <param name="Carrier">载波连通标记</param>
    /// <param name="MacAddress">硬件地址</param>
    /// <param name="Mtu">MTU 字节数</param>
    /// <param name="SpeedMbps">协商速率</param>
    /// <param name="Ipv4Addresses">IPv4 CIDR 数组</param>
    /// <param name="Ipv6Addresses">IPv6 CIDR 数组</param>
    /// <param name="GatewayIpv4">默认 IPv4 网关</param>
    /// <param name="GatewayIpv6">默认 IPv6 网关</param>
    /// <param name="DnsServers">DNS 数组</param>
    /// <param name="RxBytes">接收字节</param>
    /// <param name="TxBytes">发送字节</param>
    /// <param name="RxPackets">接收包数</param>
    /// <param name="TxPackets">发送包数</param>
    /// <param name="RxErrors">接收错误</param>
    /// <param name="TxErrors">发送错误</param>
    /// <param name="RxDropped">接收丢包</param>
    /// <param name="TxDropped">发送丢包</param>
    /// <param name="PersistenceBackend">持久化后端</param>
    /// <param name="Ipv4Mode">IPv4 模式</param>
    /// <param name="Ipv6Mode">IPv6 模式</param>
    /// <param name="WireGuard">WireGuard 快照</param>
    private sealed record RawInterfaceBuilder(
        string Name,
        string Kind,
        string OperState,
        bool IsUp,
        bool Carrier,
        string MacAddress,
        int Mtu,
        int? SpeedMbps,
        string[] Ipv4Addresses,
        string[] Ipv6Addresses,
        string? GatewayIpv4,
        string? GatewayIpv6,
        string[] DnsServers,
        long RxBytes,
        long TxBytes,
        long RxPackets,
        long TxPackets,
        long RxErrors,
        long TxErrors,
        long RxDropped,
        long TxDropped,
        string PersistenceBackend,
        string Ipv4Mode,
        string Ipv6Mode,
        HostWireGuardRuntimeSnapshot? WireGuard);
}
