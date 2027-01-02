using MistyBerry.HostBridge;
using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Gateway;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 承载宿主机网络接口, /proc/net 监听端口进程解析与 :83 本地开发预览单次票据签发接口
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 注册宿主机网络监控与 :83 预览票据路由
    /// </summary>
    /// <param name="routes">API 路由组</param>
    /// <param name="invoke">请求处理器包装委托</param>
    internal static void MapHostNetwork(RouteGroupBuilder routes, Func<Func<CoreApi, Task<IResult>>, RequestDelegate> invoke)
    {
        routes.MapGet("/system/host/network", invoke(api =>
            api.WithAccess("mistyberry-net", () => api.HostResult(api.GetHostNetworkSnapshot))));
        routes.MapPost("/system/host/network/preview-ticket", invoke(api =>
            api.WithAccess("mistyberry-net", async () => await api.IssueDevPreviewTicket(await api.Read(KernelJsonContext.Default.DevPreviewTicketInput)), "network.preview-ticket")));
    }

    /// <summary>
    /// 采集宿主机网络接口地址与活动 TCP/UDP 监听端口快照
    /// </summary>
    /// <returns>网络综合快照响应</returns>
    private async Task<IResult> GetHostNetworkSnapshot()
    {
        var interfaces = CollectNetworkInterfaces();
        var entries = HostBridge.IsSocketPresent
            ? await HostBridge.InvokeAsync("host.network.inodes", null, HostBridgeJsonContext.Default.HostSocketInodeEntryArray, Ct)
            : BuildSocketInodeProcessMap().ToArray();
        var inodeMap = entries.ToLookup(entry => entry.Inode);
        var ports = new List<ListeningPortDto>();
        ParseProcNetTable("/proc/net/tcp", "tcp", isIpv6: false, onlyListen: true, inodeMap, ports);
        ParseProcNetTable("/proc/net/tcp6", "tcp6", isIpv6: true, onlyListen: true, inodeMap, ports);
        ParseProcNetTable("/proc/net/udp", "udp", isIpv6: false, onlyListen: false, inodeMap, ports);
        ParseProcNetTable("/proc/net/udp6", "udp6", isIpv6: true, onlyListen: false, inodeMap, ports);

        var orderedPorts = ports
            .OrderBy(p => p.Port)
            .ThenBy(p => p.Protocol, StringComparer.Ordinal)
            .ThenBy(p => p.LocalAddress, StringComparer.Ordinal)
            .ThenBy(p => p.Pid)
            .ThenBy(p => p.ProcessName, StringComparer.Ordinal)
            .ThenBy(p => p.Cwd, StringComparer.Ordinal)
            .DistinctBy(p => (p.Protocol, p.LocalAddress, p.Port, p.Pid))
            .ToArray();
        var desktopConfig = ThreeOriginResolver.BuildDesktopConfig(context, options, KernelApplication.KernelVersion);
        var dto = new HostNetworkSnapshotDto(
            interfaces,
            orderedPorts,
            desktopConfig.DevPreviewOrigin,
            Now);
        return Results.Json(dto, KernelJsonContext.Default.HostNetworkSnapshotDto);
    }

    /// <summary>
    /// 为宿主机本地回环端口签发 60 秒单次 :83 开发预览加密引导票据
    /// </summary>
    /// <param name="input">目标端口与初始跳转路径</param>
    /// <returns>动态对齐当前访问 IP 的预览引导响应</returns>
    private Task<IResult> IssueDevPreviewTicket(DevPreviewTicketInput input)
    {
        if (input.Port < 1024 || input.Port > 65535 ||
            input.Port == options.ShellPort ||
            input.Port == options.PackagePort ||
            input.Port == options.DevPreviewPort)
        {
            return Task.FromResult(Error());
        }

        var redirect = string.IsNullOrWhiteSpace(input.RedirectPath) ? "/" : input.RedirectPath.Trim();
        if (!redirect.StartsWith('/') || redirect.StartsWith("//", StringComparison.Ordinal))
        {
            return Task.FromResult(Error());
        }

        AuditTarget = $"127.0.0.1:{input.Port}";
        var ticket = Tickets.IssueTicket(
            KernelApplication.DevPreviewTicketPurpose,
            $"port={input.Port.ToString(CultureInfo.InvariantCulture)}",
            TimeSpan.FromSeconds(60));
        var desktopConfig = ThreeOriginResolver.BuildDesktopConfig(context, options, KernelApplication.KernelVersion);
        var previewOrigin = desktopConfig.DevPreviewOrigin.TrimEnd('/');
        var bootstrapUrl = $"{previewOrigin}/_mistyberry/preview/bootstrap?ticket={Uri.EscapeDataString(ticket)}&redirect={Uri.EscapeDataString(redirect)}";
        var response = new DevPreviewTicketDto(
            input.Port,
            ticket,
            previewOrigin,
            bootstrapUrl,
            ExpiresInSeconds: 60);
        return Task.FromResult(Results.Json(response, KernelJsonContext.Default.DevPreviewTicketDto));
    }

    /// <summary>
    /// 枚举宿主机网卡链路状态, MAC 地址与单播 IPv4/IPv6 地址
    /// </summary>
    /// <returns>网络接口 DTO 数组</returns>
    private static NetworkInterfaceAddressDto[] CollectNetworkInterfaces()
    {
        var list = new List<NetworkInterfaceAddressDto>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            var props = nic.GetIPProperties();
            var addresses = props.UnicastAddresses
                .Where(u => u.Address.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6)
                .Select(u => $"{u.Address}/{u.PrefixLength}")
                .ToArray();
            var macBytes = nic.GetPhysicalAddress().GetAddressBytes();
            var mac = macBytes.Length == 0
                ? string.Empty
                : string.Join(':', macBytes.Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));
            list.Add(new NetworkInterfaceAddressDto(
                nic.Name,
                nic.OperationalStatus.ToString().ToLowerInvariant(),
                mac,
                addresses,
                nic.NetworkInterfaceType == NetworkInterfaceType.Loopback));
        }

        return list
            .OrderBy(i => i.IsLoopback)
            .ThenBy(i => i.Name, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// 扫描当前可见 /proc/[pid]/fd 符号链接以建立 socket inode 到进程 PID 和名称的映射表
    /// </summary>
    /// <returns>以 inode 编号为键的进程元组字典</returns>
    private static List<HostSocketInodeEntry> BuildSocketInodeProcessMap()
    {
        var map = new List<HostSocketInodeEntry>();
        if (!Directory.Exists("/proc"))
        {
            return map;
        }

        foreach (var procDir in Directory.EnumerateDirectories("/proc"))
        {
            var dirName = Path.GetFileName(procDir);
            if (!int.TryParse(dirName, out var pid) || pid <= 0)
            {
                continue;
            }

            var fdDir = Path.Combine(procDir, "fd");
            if (!Directory.Exists(fdDir))
            {
                continue;
            }

            string? procName = null;
            try
            {
                foreach (var fdEntry in Directory.EnumerateFileSystemEntries(fdDir))
                {
                    var target = new FileInfo(fdEntry).LinkTarget;
                    if (target is null || !target.StartsWith("socket:[", StringComparison.Ordinal) || !target.EndsWith(']'))
                    {
                        continue;
                    }

                    if (ulong.TryParse(target.AsSpan(8, target.Length - 9), out var inode) && inode > 0)
                    {
                        if (procName is null)
                        {
                            var commPath = Path.Combine(procDir, "comm");
                            procName = File.Exists(commPath) ? File.ReadAllText(commPath).Trim() : $"pid:{pid}";
                        }

                        map.Add(new(inode, pid, procName, new DirectoryInfo(Path.Combine(procDir, "cwd")).LinkTarget));
                    }
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
            }
        }

        return map;
    }

    /// <summary>
    /// 解析 Linux /proc/net 十六进制套接字表并提取监听端口与所属进程
    /// </summary>
    /// <param name="procFilePath">/proc/net 表文件路径</param>
    /// <param name="protocol">协议标签</param>
    /// <param name="isIpv6">是否为 128 位 IPv6 地址格式</param>
    /// <param name="onlyListen">是否仅保留 TCP LISTEN (0A) 状态</param>
    /// <param name="inodeMap">inode 到进程映射表</param>
    /// <param name="results">输出集合</param>
    private static void ParseProcNetTable(
        string procFilePath,
        string protocol,
        bool isIpv6,
        bool onlyListen,
        ILookup<ulong, HostSocketInodeEntry> inodeMap,
        List<ListeningPortDto> results)
    {
        if (!File.Exists(procFilePath))
        {
            return;
        }

        string[] lines;
        try
        {
            lines = File.ReadAllLines(procFilePath);
        }
        catch (IOException)
        {
            return;
        }

        for (var i = 1; i < lines.Length; i++)
        {
            var cols = lines[i].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (cols.Length < 10)
            {
                continue;
            }

            var stateHex = cols[3];
            if (onlyListen && !string.Equals(stateHex, "0A", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!onlyListen && !string.Equals(stateHex, "07", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var localParts = cols[1].Split(':');
            if (localParts.Length != 2 ||
                !int.TryParse(localParts[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var port) ||
                port <= 0)
            {
                continue;
            }

            if (!TryDecodeProcIpAddress(localParts[0], isIpv6, out var ipText, out var isLoopback))
            {
                continue;
            }

            ulong.TryParse(cols[9], out var inode);
            foreach (var owner in inodeMap[inode].DefaultIfEmpty())
            {
                results.Add(new ListeningPortDto(protocol, ipText, port, onlyListen ? "LISTEN" : "UNCONN",
                    owner?.Pid, owner?.ProcessName ?? "", isLoopback, owner?.Cwd));
            }
        }
    }

    /// <summary>
    /// 将 /proc/net 小端序十六进制地址解码为标准 IPv4 或 IPv6 文本并判定是否仅限本地回环
    /// </summary>
    /// <param name="hex">十六进制地址列</param>
    /// <param name="isIpv6">是否为 IPv6 32 字符十六进制</param>
    /// <param name="addressText">格式化后的 IP 文本</param>
    /// <param name="isLoopback">是否为回环地址</param>
    /// <returns>解码成功返回真</returns>
    private static bool TryDecodeProcIpAddress(string hex, bool isIpv6, out string addressText, out bool isLoopback)
    {
        addressText = string.Empty;
        isLoopback = false;
        if (!isIpv6)
        {
            if (hex.Length != 8 || !uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var raw4))
            {
                return false;
            }

            Span<byte> bytes4 = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(bytes4, raw4);
            var ip4 = new IPAddress(bytes4);
            addressText = ip4.ToString();
            isLoopback = IPAddress.IsLoopback(ip4);
            return true;
        }

        if (hex.Length != 32)
        {
            return false;
        }

        Span<byte> bytes6 = stackalloc byte[16];
        for (var word = 0; word < 4; word++)
        {
            if (!uint.TryParse(hex.AsSpan(word * 8, 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var seg))
            {
                return false;
            }

            BinaryPrimitives.WriteUInt32LittleEndian(bytes6.Slice(word * 4, 4), seg);
        }

        var ip6 = new IPAddress(bytes6);
        addressText = ip6.ToString();
        isLoopback = IPAddress.IsLoopback(ip6);
        return true;
    }
}
