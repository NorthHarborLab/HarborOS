using MistyBerry.AppSdk;
using MistyBerry.HostBridge;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 提供受控宿主机网络快照内核桥接端点
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 查询宿主机网卡与活动监听端口快照
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>网络快照响应</returns>
    private async Task<IResult> NetworkSnapshotAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        _ = identity;
        var interfaces = NetworkInterface.GetAllNetworkInterfaces()
            .Select(nic =>
            {
                var props = nic.GetIPProperties();
                var addrs = props.UnicastAddresses
                    .Where(u => u.Address.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6)
                    .Select(u => $"{u.Address}/{u.PrefixLength}")
                    .ToArray();
                var mac = nic.GetPhysicalAddress().GetAddressBytes();
                var macText = mac.Length == 0 ? string.Empty : string.Join(':', mac.Select(b => b.ToString("x2", System.Globalization.CultureInfo.InvariantCulture)));
                return new MistyBerrySdkNetworkInterfaceInfo(
                    nic.Name,
                    nic.OperationalStatus.ToString().ToLowerInvariant(),
                    macText,
                    addrs,
                    nic.NetworkInterfaceType == NetworkInterfaceType.Loopback);
            })
            .OrderBy(i => i.IsLoopback)
            .ThenBy(i => i.Name, StringComparer.Ordinal)
            .ToArray();

        var ports = new List<MistyBerrySdkListeningPortInfo>();
        if (agent is not null && agent.IsSocketPresent)
        {
            var inodes = await agent.InvokeAsync("host.network.inodes", null, HostBridgeJsonContext.Default.HostSocketInodeEntryArray, ctx.RequestAborted)
                .ConfigureAwait(false);
            var lookup = inodes.ToLookup(x => x.Inode);
            ParseProcPorts("/proc/net/tcp", "tcp", false, true, lookup, ports);
            ParseProcPorts("/proc/net/tcp6", "tcp6", true, true, lookup, ports);
            ParseProcPorts("/proc/net/udp", "udp", false, false, lookup, ports);
        }

        return Results.Json(
            new MistyBerrySdkNetworkSnapshotResponse(interfaces, ports, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()),
            Sdk.MistyBerrySdkNetworkSnapshotResponse);
    }

    /// <summary>
    /// 解析 Linux /proc/net 端口表并关联 socket inode 进程元数据
    /// </summary>
    /// <param name="path">proc 文件路径</param>
    /// <param name="protocol">协议名</param>
    /// <param name="ipv6">是否为 IPv6 表</param>
    /// <param name="listenOnly">是否仅保留 LISTEN 状态</param>
    /// <param name="lookup">inode 映射表</param>
    /// <param name="output">结果集合</param>
    private static void ParseProcPorts(
        string path,
        string protocol,
        bool ipv6,
        bool listenOnly,
        ILookup<ulong, HostSocketInodeEntry> lookup,
        List<MistyBerrySdkListeningPortInfo> output)
    {
        if (!File.Exists(path))
        {
            return;
        }

        foreach (var line in File.ReadLines(path).Skip(1))
        {
            var cols = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (cols.Length < 10)
            {
                continue;
            }

            if (listenOnly && cols[3] != "0A")
            {
                continue;
            }

            var addrParts = cols[1].Split(':');
            if (addrParts.Length != 2 || !int.TryParse(addrParts[1], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var port))
            {
                continue;
            }

            ulong.TryParse(cols[9], out var inode);
            var owner = lookup[inode].FirstOrDefault();
            var local = ipv6 ? "::" : "0.0.0.0";
            if (!ipv6 && addrParts[0].Length == 8 && uint.TryParse(addrParts[0], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var ipRaw))
            {
                local = new System.Net.IPAddress(BitConverter.GetBytes(ipRaw)).ToString();
            }

            output.Add(new MistyBerrySdkListeningPortInfo(protocol, local, port, owner?.Pid, owner?.ProcessName, owner?.Cwd));
        }
    }
}
