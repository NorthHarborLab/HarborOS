using MistyBerry.AppSdk;
using System.Globalization;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MistyBerry.Ladder.Server;

/// <summary>
/// 在应用后端内直接对接本地控制套接字并通过通用 SDK 执行特权控制工具
/// </summary>
internal static class LadderAgent
{
    /// <summary>
    /// 仅由管理员读写的发布目录
    /// </summary>
    private const string Root = "/var/lib/mistyberry-ladder/";

    /// <summary>
    /// 只允许执行管理员预装的受限命令
    /// </summary>
    private const string Helper = "/opt/mistyberry/ladder/control";

    /// <summary>
    /// 管理员预装的分流内核路径
    /// </summary>
    private const string CoreBinary = "/opt/mistyberry/ladder/mihomo";

    /// <summary>
    /// 分流内核本地控制套接字路径
    /// </summary>
    private const string ControlSocket = "/run/mistyberry-ladder/control.sock";

    /// <summary>
    /// 同一宿主的窗口共享最近一次测速结果, 避免每秒重复请求完整代理清单
    /// </summary>
    /// <param name="ReadAt">读取时的单调时钟毫秒数</param>
    /// <param name="Delays">只读使用的节点延迟表, 零表示故障</param>
    private sealed record HealthSample(long ReadAt, Dictionary<string, int> Delays);

    /// <summary>
    /// 轮询最多复用五秒的非敏感状态, 完整刷新和手动测速后重新读取
    /// </summary>
    private static volatile HealthSample? _health;

    /// <summary>
    /// 状态采样与按需日志订阅共用固定 Unix 套接字, 禁止重定向和系统代理
    /// </summary>
    internal static readonly HttpClient ControlClient = new(new SocketsHttpHandler
    {
        UseProxy = false,
        UseCookies = false,
        AllowAutoRedirect = false,
        ConnectCallback = async (_, token) =>
        {
            var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try
            {
                await socket.ConnectAsync(new UnixDomainSocketEndPoint(ControlSocket), token).ConfigureAwait(false);
                return new NetworkStream(socket, true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
    }) { Timeout = TimeSpan.FromSeconds(7), MaxResponseContentBufferSize = 8388608 };

    /// <summary>
    /// 读取控制通道或应用经过重编译的配置
    /// </summary>
    /// <param name="request">受限操作参数</param>
    /// <param name="sdk">通用内核 SDK 客户端</param>
    /// <param name="ct">请求取消令牌</param>
    /// <returns>恢复状态及所需运行信息</returns>
    public static async Task<LadderResult> ExecuteAsync(LadderRequest request, IMistyBerryKernelSdkClient sdk, CancellationToken ct)
    {
        var installed = File.Exists(Helper) && File.Exists(CoreBinary);
        var conflict = "";
        var lines = Array.Empty<string>();
        var delay = 0;
        if (!OperatingSystem.IsLinux())
        {
            throw new LadderException(503, "ladder_linux", "需要 Linux 宿主");
        }

        if (request.Action == "dns-test")
        {
            return await LadderDnsTest.RunAsync(request, sdk, ct).ConfigureAwait(false);
        }

        if (request.Action is "apply" or "preview" or "apply-v2" or "preview-v2")
        {
            var config = LadderPolicyCompiler.Compile(request);
            LadderGeoCatalog.Attach(config, request.Geo);
            lines = config["rules"]!.AsArray().Select(x => x!.ToString()).ToArray();
            if (request.Policy!.Settings.Tun)
            {
                var occupied = Directory.Exists("/sys/class/net")
                    ? Directory.EnumerateDirectories("/sys/class/net")
                        .Where(x => File.Exists(Path.Combine(x, "tun_flags")) && Path.GetFileName(x) is not ("ladder0" or "tailscale0"))
                        .Select(Path.GetFileName).ToArray()
                    : [];
                if (!File.Exists("/dev/net/tun") || occupied.Length != 0)
                {
                    conflict = "缺少 TUN 或已有其他隧道: " + string.Join(", ", occupied);
                }
                else if (Directory.Exists("/sys/class/net/ladder0") && !File.Exists(ControlSocket))
                {
                    conflict = "ladder0 已被占用";
                }
            }

            if (conflict.Length != 0)
            {
                throw new LadderException(409, "ladder_tun_conflict", conflict);
            }

            if (request.Action is "apply" or "apply-v2")
            {
                LadderEngine.Require(request.Policy);
                await RunAsync(request with { Action = "apply" }, config.ToJsonString(), sdk, ct).ConfigureAwait(false);
            }
        }
        else if (request.Action is "confirm" or "rollback" or "stop")
        {
            await RunAsync(request, "", sdk, ct).ConfigureAwait(false);
        }
        else if (request.Action == "logs")
        {
            var log = Root + "events";
            if (File.Exists(log))
            {
                lines = File.ReadLines(log).TakeLast(100).Reverse().ToArray();
            }
        }
        else if (request.Action == "disconnect" && Guid.TryParseExact(request.Target, "D", out var id))
        {
            await ApiAsync(HttpMethod.Delete, "/connections/" + id, ct).ConfigureAwait(false);
        }
        else if (request.Action == "test" && Guid.TryParseExact(request.Target, "N", out var node))
        {
            var result = await ApiAsync(HttpMethod.Get, "/proxies/" + node.ToString("N") +
                "/delay?timeout=" + LadderNodeHealth.TimeoutMs + "&url=" + Uri.EscapeDataString(LadderNodeHealth.TestUrl) +
                "&expected=204", ct).ConfigureAwait(false);
            delay = result?["delay"]?.GetValue<int>() ?? 0;
        }
        else if (request.Action is not ("state" or "connections" or "sample"))
        {
            throw new LadderException(400, "ladder_action", "未知分流操作或无效标识");
        }

        var message = installed ? "" : "请先安装 MistyBerry Ladder 内核和控制服务";
        var connections = new List<LadderConnection>();
        JsonNode? snapshot = null;
        var delays = new Dictionary<string, int>();
        if (installed && File.Exists(ControlSocket))
        {
            try
            {
                snapshot = await ApiAsync(HttpMethod.Get, "/connections", ct).ConfigureAwait(false);
                if (snapshot?["connections"] is JsonArray active)
                {
                    foreach (var item in active.Take(1024))
                    {
                        var meta = item?["metadata"];
                        var path = meta?["processPath"]?.ToString();
                        if (string.IsNullOrEmpty(path))
                        {
                            path = meta?["process"]?.ToString() ?? "";
                        }

                        var host = meta?["host"]?.ToString();
                        var target = string.IsNullOrEmpty(host) ? meta?["destinationIP"]?.ToString() : host;
                        connections.Add(new LadderConnection(item?["id"]?.ToString() ?? "", path,
                            request.Action == "connections" ? target + ":" + meta?["destinationPort"] : "",
                            meta?["network"]?.ToString() ?? "",
                            (item?["chains"] as JsonArray)?.FirstOrDefault()?.ToString() ?? "",
                            item?["rule"]?.ToString() ?? "", item?["upload"]?.GetValue<long>() ?? 0,
                            item?["download"]?.GetValue<long>() ?? 0, item?["start"]?.ToString() ?? ""));
                    }

                    if (active.Count > connections.Count)
                    {
                        message = "仅显示前 1024 条活动连接";
                    }
                }

                if (request.Action == "sample" && _health is { } cached && Environment.TickCount64 - cached.ReadAt < 5000)
                {
                    delays = cached.Delays;
                }
                else if (request.Action is "state" or "sample" &&
                    (await ApiAsync(HttpMethod.Get, "/proxies", ct).ConfigureAwait(false))?["proxies"] is JsonObject proxies)
                {
                    delays = LadderNodeHealth.Delays(proxies);
                    _health = new HealthSample(Environment.TickCount64, delays);
                }
            }
            catch (LadderException)
            {
                message = "内核控制通道暂不可用";
            }
        }

        var pending = File.Exists(Root + "pending") ? File.ReadAllText(Root + "pending").Trim() : "";
        var version = File.Exists(Root + "version") && int.TryParse(File.ReadAllText(Root + "version"), out var v)
            ? v
            : 0;
        var running = snapshot != null;
        if (!running && installed && File.Exists(ControlSocket) && LadderEngine.Current() != "mihomo")
        {
            try
            {
                running = await ApiAsync(HttpMethod.Get, "/version", ct).ConfigureAwait(false) != null;
                message = "当前内核不提供完整的连接诊断";
            }
            catch (LadderException)
            {
                running = false;
            }
        }

        var state = new LadderRuntime(installed, running, Directory.Exists("/sys/class/net/ladder0"),
            conflict, pending, running ? version : 0, snapshot?["uploadTotal"]?.GetValue<long>() ?? 0,
            snapshot?["downloadTotal"]?.GetValue<long>() ?? 0, connections.ToArray(),
            request.Action == "state" ? LadderApplications.Discover() : [], delays, message);
        return new LadderResult(state, lines, delay);
    }

    /// <summary>
    /// 对固定 Unix 套接字发出受限请求, 禁止重定向和系统代理
    /// </summary>
    /// <param name="method">读取或断开指定连接</param>
    /// <param name="path">本地固定路径</param>
    /// <param name="ct">取消信号</param>
    /// <returns>有界的内核响应</returns>
    private static async Task<JsonNode?> ApiAsync(HttpMethod method, string path, CancellationToken ct)
    {
        try
        {
            using var call = new HttpRequestMessage(method, "http://localhost" + path);
            using var response = await ControlClient.SendAsync(call, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            return method == HttpMethod.Delete ? null : JsonNode.Parse(await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or SocketException)
        {
            throw new LadderException(502, "ladder_control", "内核不可用或请求超时", ex);
        }
    }

    /// <summary>
    /// 通过通用内核 SDK 宿主机执行能力调用管理员预装的控制工具
    /// </summary>
    /// <param name="request">已校验操作</param>
    /// <param name="config">内核 JSON (非空时通过标准输入传递)</param>
    /// <param name="sdk">通用内核 SDK 客户端</param>
    /// <param name="ct">调用取消信号</param>
    /// <returns>控制工具完成任务</returns>
    private static async Task RunAsync(LadderRequest request, string config, IMistyBerryKernelSdkClient sdk, CancellationToken ct)
    {
        if (!File.Exists(Helper))
        {
            throw new LadderException(503, "ladder_install", "尚未安装 Ladder 服务");
        }

        string[] args = ["-n", "--", Helper, request.Action, request.Version.ToString(CultureInfo.InvariantCulture), request.Target];
        var (exitCode, _, _) = await LadderProcessBridge.RunWithStdinAsync(
            sdk, "/usr/bin/sudo", args, config, timeoutSeconds: 30, ct).ConfigureAwait(false);

        if (exitCode != 0)
        {
            throw new LadderException(409, "ladder_control_failed",
                exitCode == 10 ? "存在未确认网络变更或确认已过期" : "内核检查或网络变更失败, 请查看运行日志");
        }
    }
}
