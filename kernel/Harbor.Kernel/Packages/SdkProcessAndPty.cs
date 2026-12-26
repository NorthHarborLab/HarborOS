using Harbor.AppSdk;
using Harbor.HostBridge;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace Harbor.Kernel.Packages;

/// <summary>
/// 提供 WebSocket 双向伪终端, 信号投递与流式进程桥接端点
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 将已有 PTY 会话升级为 WebSocket 双向流
    /// </summary>
    /// <param name="ctx">HTTP WebSocket 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>连接结束响应</returns>
    private async Task<IResult> PtyWsAsync(HttpContext ctx, HarborSdkContextResponse identity)
    {
        if (!ctx.WebSockets.IsWebSocketRequest)
        {
            return Error(ctx, 400, "invalid_request");
        }

        var id = ctx.Request.RouteValues["sessionId"]?.ToString() ?? string.Empty;
        if (!terminals.TryGetValue((identity.AppId, id), out var terminal))
        {
            return Error(ctx, 404, "not_found");
        }

        long.TryParse(ctx.Request.Query["afterOffset"], out var offset);
        offset = Math.Max(0, offset);
        using var ws = await ctx.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);

        var pumpOut = Task.Run(async () =>
        {
            try
            {
                while (!stop.IsCancellationRequested && ws.State == WebSocketState.Open)
                {
                    var chunk = terminal.Read(offset);
                    if (chunk.Data.Length > 0)
                    {
                        offset = chunk.NextOffset;
                        var bytes = Encoding.UTF8.GetBytes(chunk.Data);
                        await ws.SendAsync(bytes, WebSocketMessageType.Text, true, stop.Token).ConfigureAwait(false);
                    }

                    if (chunk.Exited)
                    {
                        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, $"exit:{chunk.ExitCode ?? 0}", CancellationToken.None)
                            .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                        break;
                    }

                    if (chunk.Data.Length == 0)
                    {
                        await Task.Delay(35, stop.Token).ConfigureAwait(false);
                    }
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException or ObjectDisposedException)
            {
            }
        }, stop.Token);

        var pumpIn = Task.Run(async () =>
        {
            var buf = new byte[16384];
            try
            {
                while (!stop.IsCancellationRequested && ws.State == WebSocketState.Open)
                {
                    var frame = await ws.ReceiveAsync(buf.AsMemory(), stop.Token).ConfigureAwait(false);
                    if (frame.MessageType == WebSocketMessageType.Close)
                    {
                        break;
                    }

                    if (frame.Count > 0)
                    {
                        if (frame.MessageType == WebSocketMessageType.Text && buf[0] == (byte)'{')
                        {
                            var text = Encoding.UTF8.GetString(buf, 0, frame.Count);
                            if (TryHandlePtyControl(text, terminal, stop.Token, out var controlTask))
                            {
                                await controlTask.ConfigureAwait(false);
                                continue;
                            }
                        }

                        await terminal.Session.WriteInputAsync(buf.AsMemory(0, frame.Count).ToArray(), stop.Token).ConfigureAwait(false);
                    }
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException or ObjectDisposedException)
            {
            }
        }, stop.Token);

        _ = await Task.WhenAny(pumpOut, pumpIn).ConfigureAwait(false);
        await stop.CancelAsync().ConfigureAwait(false);
        await Task.WhenAll(pumpOut, pumpIn).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        return Results.Empty;
    }

    /// <summary>
    /// 识别并执行终端 resize JSON 控制消息
    /// </summary>
    /// <param name="text">文本帧内容</param>
    /// <param name="terminal">目标终端实例</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="task">异步控制任务</param>
    /// <returns>是否被识别为控制帧</returns>
    private static bool TryHandlePtyControl(string text, Terminal terminal, CancellationToken ct, out Task task)
    {
        task = Task.CompletedTask;
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.TryGetProperty("type", out var typeProp) && typeProp.GetString() == "resize"
                && root.TryGetProperty("cols", out var colsProp) && root.TryGetProperty("rows", out var rowsProp))
            {
                task = terminal.Session.ResizeAsync(
                    Math.Clamp(colsProp.GetInt32(), 10, 500),
                    Math.Clamp(rowsProp.GetInt32(), 4, 200),
                    ct).AsTask();
                return true;
            }
        }
        catch (JsonException)
        {
        }

        return false;
    }

    /// <summary>
    /// 向指定伪终端会话投递控制信号或终止会话
    /// </summary>
    /// <param name="ctx">HTTP 请求上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>响应结果</returns>
    private async Task<IResult> PtySignalAsync(HttpContext ctx, HarborSdkContextResponse identity)
    {
        var id = ctx.Request.RouteValues["sessionId"]?.ToString() ?? string.Empty;
        if (!terminals.TryGetValue((identity.AppId, id), out var terminal))
        {
            return Error(ctx, 404, "not_found");
        }

        var input = await Input(ctx, Sdk.HarborSdkHostPtySignalRequest).ConfigureAwait(false);
        switch (input.Signal.ToUpperInvariant())
        {
            case "SIGINT":
                await terminal.Session.WriteInputAsync(new byte[] { 3 }, ctx.RequestAborted).ConfigureAwait(false);
                break;
            case "SIGTERM":
            case "SIGKILL":
                if (terminals.TryRemove((identity.AppId, id), out var removed))
                {
                    await removed.Session.DisposeAsync().ConfigureAwait(false);
                }

                break;
            default:
                return Error(ctx, 400, "invalid_request");
        }

        return Results.NoContent();
    }

    /// <summary>
    /// 通过 WebSocket 启动并双向桥接宿主机流式进程 (供 git, dotnet, LSP/DAP, agy/codex CLI 使用)
    /// </summary>
    /// <param name="ctx">HTTP WebSocket 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>连接结束结果</returns>
    private async Task<IResult> ProcessStreamWsAsync(HttpContext ctx, HarborSdkContextResponse identity)
    {
        if (!ctx.WebSockets.IsWebSocketRequest)
        {
            return Error(ctx, 400, "invalid_request");
        }

        var ct = ctx.RequestAborted;
        using var ws = await ctx.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
        var startJson = await ReceiveTextMessageAsync(ws, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(startJson))
        {
            await ws.CloseAsync(WebSocketCloseStatus.InvalidPayloadData, "missing_start", CancellationToken.None)
                .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            return Results.Empty;
        }

        var hostJson = HostBridgeJsonContext.Default;
        Stream stream;
        try
        {
            var execReq = JsonSerializer.Deserialize(startJson, Sdk.HarborSdkHostExecRequest) ?? throw new JsonException("Invalid process start payload");
            var uid = ExecutionUid(ctx, identity.AppId, execReq.RunAsCallerUid, allowLastCaller: true);
            var caller = supervisor.CallerOrLast(identity.AppId, ctx.Request.Headers[HarborAppHost.HeaderTraceId]);
            var executable = ResolveExecutablePath(execReq.Executable, caller);
            var cwd = string.IsNullOrWhiteSpace(execReq.WorkingDirectory) ? identity.DataDirectory : execReq.WorkingDirectory;
            var env = new Dictionary<string, string>(StringComparer.Ordinal);
            if (Environment.GetEnvironmentVariable("SSH_AUTH_SOCK") is { Length: > 0 } sshSock)
            {
                env["SSH_AUTH_SOCK"] = sshSock;
            }

            var pathDirs = new List<string>();
            var targetUser = OperatingSystem.IsLinux() ? new LinuxPasswdReader(shadowPath: null).FindByUid(uid) : null;
            if (!string.IsNullOrWhiteSpace(targetUser?.HomeDirectory))
            {
                env["HOME"] = targetUser.HomeDirectory;
                pathDirs.Add(Path.Combine(targetUser.HomeDirectory, ".local", "bin"));
                pathDirs.Add(Path.Combine(targetUser.HomeDirectory, "bin"));
            }

            if (!string.IsNullOrWhiteSpace(targetUser?.Username))
            {
                env["USER"] = targetUser.Username;
                env["LOGNAME"] = targetUser.Username;
            }

            if (Environment.GetEnvironmentVariable("PATH") is { Length: > 0 } pathEnv)
            {
                pathDirs.AddRange(pathEnv.Split(':', StringSplitOptions.RemoveEmptyEntries));
            }

            if (pathDirs.Count > 0)
            {
                env["PATH"] = string.Join(':', pathDirs.Distinct(StringComparer.Ordinal));
            }

            var startPayload = new HostProcessStreamStartPayload(
                uid,
                caller?.SudoActive == true,
                cwd,
                executable,
                execReq.Arguments.ToArray(),
                env);

            stream = await OpenHostRawStreamAsync(
                "host.process.stream",
                JsonSerializer.Serialize(startPayload, hostJson.HostProcessStreamStartPayload),
                ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or UnauthorizedAccessException or IOException or InvalidOperationException)
        {
            if (ws.State == WebSocketState.Open)
            {
                var errFrame = new HostProcessStreamFrame("stderr", ex.Message, IsBase64: false);
                var errBytes = JsonSerializer.SerializeToUtf8Bytes(errFrame, hostJson.HostProcessStreamFrame);
                await ws.SendAsync(errBytes, WebSocketMessageType.Text, true, CancellationToken.None)
                    .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

                var exitFrame = new HostProcessStreamFrame("exit", ExitCode: 126);
                var exitBytes = JsonSerializer.SerializeToUtf8Bytes(exitFrame, hostJson.HostProcessStreamFrame);
                await ws.SendAsync(exitBytes, WebSocketMessageType.Text, true, CancellationToken.None)
                    .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

                await ws.CloseAsync(WebSocketCloseStatus.PolicyViolation, "startup_failed", CancellationToken.None)
                    .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }

            return Results.Empty;
        }

        await using var hostStream = stream;

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var fromHost = Task.Run(async () =>
        {
            try
            {
                while (!stop.IsCancellationRequested && ws.State == WebSocketState.Open)
                {
                    var frame = await HostFrameCodec.ReadFrameAsync(hostStream, hostJson.HostProcessStreamFrame, stop.Token).ConfigureAwait(false);
                    if (frame is null)
                    {
                        break;
                    }

                    var encoded = JsonSerializer.SerializeToUtf8Bytes(frame, hostJson.HostProcessStreamFrame);
                    await ws.SendAsync(encoded, WebSocketMessageType.Text, true, stop.Token).ConfigureAwait(false);
                    if (frame.Kind == "exit")
                    {
                        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, $"exit:{frame.ExitCode ?? 0}", CancellationToken.None)
                            .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                        break;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or WebSocketException or ObjectDisposedException)
            {
            }
        }, stop.Token);

        var fromWs = Task.Run(async () =>
        {
            try
            {
                while (!stop.IsCancellationRequested && ws.State == WebSocketState.Open)
                {
                    var text = await ReceiveTextMessageAsync(ws, stop.Token).ConfigureAwait(false);
                    if (text is null)
                    {
                        break;
                    }

                    var frame = JsonSerializer.Deserialize(text, hostJson.HostProcessStreamFrame);
                    if (frame is not null)
                    {
                        await HostFrameCodec.WriteFrameAsync(hostStream, frame, hostJson.HostProcessStreamFrame, stop.Token).ConfigureAwait(false);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or WebSocketException or JsonException or ObjectDisposedException)
            {
            }
        }, stop.Token);

        _ = await Task.WhenAny(fromHost, fromWs).ConfigureAwait(false);
        await stop.CancelAsync().ConfigureAwait(false);
        await Task.WhenAll(fromHost, fromWs).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        return Results.Empty;
    }

    /// <summary>
    /// 完整读取一条 WebSocket 文本消息 (支持多帧分片拼接)
    /// </summary>
    /// <param name="ws">WebSocket 连接</param>
    /// <param name="ct">取消信号</param>
    /// <returns>完整文本或连接关闭时的 null</returns>
    private static async Task<string?> ReceiveTextMessageAsync(WebSocket ws, CancellationToken ct)
    {
        var buf = new byte[16384];
        using var ms = new MemoryStream();
        while (true)
        {
            var result = await ws.ReceiveAsync(buf.AsMemory(), ct).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }

            ms.Write(buf, 0, result.Count);
            if (ms.Length > 4 * 1024 * 1024)
            {
                throw new InvalidDataException("WebSocket message too large");
            }

            if (result.EndOfMessage)
            {
                return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
            }
        }
    }
}
