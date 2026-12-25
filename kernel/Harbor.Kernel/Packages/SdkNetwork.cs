using Harbor.AppSdk;
using Harbor.HostBridge;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;

namespace Harbor.Kernel.Packages;

/// <summary>
/// 提供受控宿主机网络快照与 Ladder 分流代理内核桥接端点
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 需要 Sudo 提权的 Ladder 写操作集合
    /// </summary>
    private static readonly HashSet<string> LadderWriteActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "apply",
        "apply-v2",
        "confirm",
        "rollback",
        "stop",
        "disconnect",
    };

    /// <summary>
    /// 查询宿主机网卡与活动监听端口快照
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>网络快照响应</returns>
    private async Task<IResult> NetworkSnapshotAsync(HttpContext ctx, HarborSdkContextResponse identity)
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
                return new HarborSdkNetworkInterfaceInfo(
                    nic.Name,
                    nic.OperationalStatus.ToString().ToLowerInvariant(),
                    macText,
                    addrs,
                    nic.NetworkInterfaceType == NetworkInterfaceType.Loopback);
            })
            .OrderBy(i => i.IsLoopback)
            .ThenBy(i => i.Name, StringComparer.Ordinal)
            .ToArray();

        var ports = new List<HarborSdkListeningPortInfo>();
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
            new HarborSdkNetworkSnapshotResponse(interfaces, ports, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()),
            Sdk.HarborSdkNetworkSnapshotResponse);
    }

    /// <summary>
    /// 转发受控 Ladder 分流内核操作并在写操作时强制核验 Sudo 提权
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>分流操作结果响应</returns>
    private async Task<IResult> LadderAsync(HttpContext ctx, HarborSdkContextResponse identity)
    {
        var input = await Input(ctx, Sdk.HarborSdkLadderRequest).ConfigureAwait(false);
        var caller = supervisor.Caller(identity.AppId, ctx.Request.Headers[HarborAppHost.HeaderTraceId]);
        if (LadderWriteActions.Contains(input.Action) && caller?.SudoActive != true)
        {
            return Error(ctx, 403, "sudo_elevation_required");
        }

        var json = HostBridgeJsonContext.Default;
        var parsed = JsonSerializer.Deserialize(input.PayloadJson, json.LadderRequest);
        if (parsed is null || !string.Equals(parsed.Action, input.Action, StringComparison.OrdinalIgnoreCase))
        {
            return Error(ctx, 400, "invalid_request");
        }

        var hostClient = agent ?? new UnixSocketHostClient(options.HostAgentSocketPath);
        var result = await hostClient.InvokeAsync(
            "host.ladder.exec",
            JsonSerializer.Serialize(parsed, json.LadderRequest),
            json.LadderResult,
            ctx.RequestAborted).ConfigureAwait(false);

        if (LadderWriteActions.Contains(input.Action))
        {
            await auditStore.RecordAsync(
                "host.network",
                $"ladder.{input.Action}",
                caller?.Username ?? $"app:{identity.AppId}",
                caller?.AccountId,
                $"app:{identity.AppId}",
                "success",
                parsed.Target,
                "unix",
                ct: ctx.RequestAborted).ConfigureAwait(false);
        }

        return Results.Json(
            new HarborSdkLadderResponse(JsonSerializer.Serialize(result, json.LadderResult)),
            Sdk.HarborSdkLadderResponse);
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
        List<HarborSdkListeningPortInfo> output)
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

            output.Add(new HarborSdkListeningPortInfo(protocol, local, port, owner?.Pid, owner?.ProcessName, owner?.Cwd));
        }
    }
}
