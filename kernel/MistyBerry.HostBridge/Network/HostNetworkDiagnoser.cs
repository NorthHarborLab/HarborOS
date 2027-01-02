using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace MistyBerry.HostBridge.Network;

/// <summary>
/// 执行零命令注入的受控 ICMP Ping 与 Socket TCP 建连延迟诊断工具
/// </summary>
internal sealed partial class HostNetworkDiagnoser
{
    /// <summary>
    /// 保存注入的宿主机命令执行环境
    /// </summary>
    private readonly IHostNetworkEnvironment _env;

    /// <summary>
    /// 初始化网络连通性诊断执行器
    /// </summary>
    /// <param name="env">宿主机执行环境</param>
    public HostNetworkDiagnoser(IHostNetworkEnvironment env)
    {
        _env = env;
    }

    /// <summary>
    /// 校验诊断请求参数并执行受控 Ping 或 TCP 连接测速
    /// </summary>
    /// <param name="request">连通诊断请求</param>
    /// <param name="snapshot">当前网络快照, 用于校验出站网卡并解析绑定源 IP</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>结构化诊断摘要, 输出与毫秒延迟</returns>
    public async Task<HostNetDiagnoseResult> DiagnoseAsync(
        HostNetDiagnoseRequest request,
        HostNetSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(snapshot);

        var mode = request.Mode?.Trim().ToLowerInvariant();
        if (mode is not ("ping" or "tcp"))
        {
            throw new HostBridgeException(400, "invalid_diagnose_mode", "网络诊断模式仅支持 ping 或 tcp");
        }

        var safeTarget = HostNetworkValidation.ValidateDiagnoseTarget(request.Target);
        var timeoutSec = Math.Clamp(request.TimeoutSeconds <= 0 ? 5 : request.TimeoutSeconds, 1, 15);

        string? safeInterface = null;
        HostNetInterfaceSnapshot? boundInterface = null;
        if (!string.IsNullOrWhiteSpace(request.InterfaceName))
        {
            safeInterface = HostNetworkValidation.ValidateInterfaceName(request.InterfaceName);
            boundInterface = snapshot.Interfaces.FirstOrDefault(i => string.Equals(i.Name, safeInterface, StringComparison.Ordinal));
            if (boundInterface is null)
            {
                throw new HostBridgeException(404, "interface_not_found", $"指定的出站网络接口不存在: {safeInterface}");
            }
        }

        if (string.Equals(mode, "ping", StringComparison.Ordinal))
        {
            return await ExecutePingAsync(safeTarget, safeInterface, timeoutSec, cancellationToken).ConfigureAwait(false);
        }

        if (!request.Port.HasValue || request.Port.Value is < 1 or > 65535)
        {
            throw new HostBridgeException(400, "invalid_diagnose_port", "TCP 诊断模式必须指定 1..65535 范围内的合法端口号");
        }

        return await ExecuteTcpProbeAsync(safeTarget, request.Port.Value, boundInterface, timeoutSec, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// 使用严格隔离参数列表与 -- 选项终止符调用系统 ping 执行 3 次有界 ICMP 探测
    /// </summary>
    /// <param name="target">已校验的合法 IP 或域名</param>
    /// <param name="interfaceName">可选已校验的出站网卡名</param>
    /// <param name="timeoutSeconds">单包等待超时秒数</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>Ping 诊断结果</returns>
    private async Task<HostNetDiagnoseResult> ExecutePingAsync(
        string target,
        string? interfaceName,
        int timeoutSeconds,
        CancellationToken cancellationToken)
    {
        var args = new List<string>(8)
        {
            "-n",
            "-c",
            "3",
            "-W",
            timeoutSeconds.ToString(CultureInfo.InvariantCulture),
        };
        if (!string.IsNullOrEmpty(interfaceName))
        {
            args.Add("-I");
            args.Add(interfaceName);
        }

        args.Add("--");
        args.Add(target);

        var totalTimeoutMs = (timeoutSeconds * 3 + 4) * 1000;
        var result = await _env.RunCommandAsync("ping", args, stdinText: null, totalTimeoutMs, cancellationToken)
            .ConfigureAwait(false);

        var combinedOutput = string.IsNullOrWhiteSpace(result.StdErr)
            ? result.StdOut.Trim()
            : $"{result.StdOut.Trim()}\n{result.StdErr.Trim()}".Trim();
        var latencyMs = ParsePingLatencyMs(result.StdOut);
        var ok = result.ExitCode == 0;
        var summary = ok
            ? (latencyMs.HasValue
                ? $"ICMP Ping {target} 连通正常 (平均延迟 {latencyMs.Value.ToString("0.##", CultureInfo.InvariantCulture)} ms)"
                : $"ICMP Ping {target} 连通正常")
            : $"ICMP Ping {target} 探测失败或超时";

        return new HostNetDiagnoseResult(ok, summary, combinedOutput, latencyMs);
    }

    /// <summary>
    /// 通过原生异步 Socket 执行有界超时的 TCP 三次握手测速
    /// </summary>
    /// <param name="target">已校验的合法 IP 或域名</param>
    /// <param name="port">目标端口 1..65535</param>
    /// <param name="boundInterface">可选绑定源地址的出站网卡快照</param>
    /// <param name="timeoutSeconds">连接超时秒数</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>TCP 测速诊断结果</returns>
    private static async Task<HostNetDiagnoseResult> ExecuteTcpProbeAsync(
        string target,
        int port,
        HostNetInterfaceSnapshot? boundInterface,
        int timeoutSeconds,
        CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

        try
        {
            IPAddress[] addresses;
            if (IPAddress.TryParse(target, out var directIp))
            {
                addresses = [directIp];
            }
            else
            {
                addresses = await Dns.GetHostAddressesAsync(target, timeoutCts.Token).ConfigureAwait(false);
            }

            if (addresses.Length == 0)
            {
                return new HostNetDiagnoseResult(
                    Ok: false,
                    Summary: $"无法解析域名 {target}",
                    Output: $"DNS resolution returned 0 addresses for {target}",
                    LatencyMs: null);
            }

            var remoteIp = addresses[0];
            using var socket = new Socket(remoteIp.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            if (boundInterface is not null && TryResolveInterfaceSourceIp(boundInterface, remoteIp.AddressFamily, out var localIp))
            {
                socket.Bind(new IPEndPoint(localIp, 0));
            }

            var startTicks = Stopwatch.GetTimestamp();
            await socket.ConnectAsync(new IPEndPoint(remoteIp, port), timeoutCts.Token).ConfigureAwait(false);
            var elapsedMs = Math.Round(Stopwatch.GetElapsedTime(startTicks).TotalMilliseconds, 2);

            return new HostNetDiagnoseResult(
                Ok: true,
                Summary: $"TCP {target}:{port.ToString(CultureInfo.InvariantCulture)} 连接成功 ({elapsedMs.ToString("0.##", CultureInfo.InvariantCulture)} ms)",
                Output: $"Connected to {remoteIp}:{port.ToString(CultureInfo.InvariantCulture)} in {elapsedMs.ToString("0.##", CultureInfo.InvariantCulture)} ms",
                LatencyMs: elapsedMs);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new HostNetDiagnoseResult(
                Ok: false,
                Summary: $"TCP {target}:{port.ToString(CultureInfo.InvariantCulture)} 连接超时 ({timeoutSeconds.ToString(CultureInfo.InvariantCulture)} s)",
                Output: $"TCP connection to {target}:{port.ToString(CultureInfo.InvariantCulture)} timed out after {timeoutSeconds.ToString(CultureInfo.InvariantCulture)} seconds",
                LatencyMs: null);
        }
        catch (SocketException ex)
        {
            return new HostNetDiagnoseResult(
                Ok: false,
                Summary: $"TCP {target}:{port.ToString(CultureInfo.InvariantCulture)} 连接失败 ({ex.SocketErrorCode})",
                Output: ex.Message,
                LatencyMs: null);
        }
    }

    /// <summary>
    /// 从出站网卡的当前 CIDR 列表中选取与目标地址族匹配的源 IP 用于 Socket 绑定
    /// </summary>
    /// <param name="iface">出站网卡快照</param>
    /// <param name="family">目标地址族</param>
    /// <param name="localIp">解析到的本机源 IP</param>
    /// <returns>找到可用本机源 IP 时返回 true</returns>
    private static bool TryResolveInterfaceSourceIp(
        HostNetInterfaceSnapshot iface,
        AddressFamily family,
        out IPAddress localIp)
    {
        var cidrs = family == AddressFamily.InterNetworkV6 ? iface.Ipv6Addresses : iface.Ipv4Addresses;
        foreach (var cidr in cidrs)
        {
            var slash = cidr.IndexOf('/', StringComparison.Ordinal);
            var ipText = slash > 0 ? cidr[..slash] : cidr;
            if (IPAddress.TryParse(ipText, out var parsed)
                && parsed.AddressFamily == family
                && !parsed.IsIPv6LinkLocal)
            {
                localIp = parsed;
                return true;
            }
        }

        localIp = IPAddress.None;
        return false;
    }

    /// <summary>
    /// 从 Linux iputils ping 输出中解析 rtt min/avg/max/mdev 平均往返毫秒数或单包 time= 指标
    /// </summary>
    /// <param name="stdout">ping 标准输出文本</param>
    /// <returns>平均延迟毫秒数或 null</returns>
    private static double? ParsePingLatencyMs(string stdout)
    {
        if (string.IsNullOrWhiteSpace(stdout))
        {
            return null;
        }

        var summaryMatch = PingRttSummaryRegex().Match(stdout);
        if (summaryMatch.Success
            && double.TryParse(summaryMatch.Groups["avg"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var avgMs))
        {
            return Math.Round(avgMs, 2);
        }

        var singleMatch = PingSingleTimeRegex().Match(stdout);
        if (singleMatch.Success
            && double.TryParse(singleMatch.Groups["time"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var singleMs))
        {
            return Math.Round(singleMs, 2);
        }

        return null;
    }

    /// <summary>
    /// 获取提取 ping 尾部 min/avg/max 统计摘要平均延迟的编译期正则表达式
    /// </summary>
    /// <returns>匹配 rtt/round-trip 统计行的正则实例</returns>
    [GeneratedRegex(@"(?:rtt|round-trip)\s+min/avg/max(?:/[a-z]+)?\s*=\s*[0-9.]+/(?<avg>[0-9.]+)/[0-9.]+", RegexOptions.CultureInvariant)]
    private static partial Regex PingRttSummaryRegex();

    /// <summary>
    /// 获取提取单次 ICMP 回复行 time= 毫秒值的编译期正则表达式
    /// </summary>
    /// <returns>匹配 time= 延迟的正则实例</returns>
    [GeneratedRegex(@"time[=<](?<time>[0-9.]+)\s*ms", RegexOptions.CultureInvariant)]
    private static partial Regex PingSingleTimeRegex();
}
