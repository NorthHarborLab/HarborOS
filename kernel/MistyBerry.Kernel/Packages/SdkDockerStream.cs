using MistyBerry.AppSdk;
using MistyBerry.HostBridge;
using System.Globalization;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 承载 SDK v2 流式容器代理, 交互式 exec attach 与流式进程/PTY WebSocket 桥接端点
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 绑定全部 SDK v2 扩展能力端点
    /// </summary>
    /// <param name="routes">内核 SDK 路由组</param>
    private void MapV2Endpoints(RouteGroupBuilder routes)
    {
        routes.MapPost("/host/docker/stream", Handle("host.docker", DockerStreamAsync));
        routes.MapGet("/host/docker/attach", Handle("host.docker", DockerAttachWsAsync));
        routes.MapGet("/host/pty/{sessionId}/ws", Handle("host.pty", PtyWsAsync));
        routes.MapPost("/host/pty/{sessionId}/signal", Handle("host.pty", PtySignalAsync));
        routes.MapGet("/host/process/ws", Handle("host.exec", ProcessStreamWsAsync));
        routes.MapGet("/host/network/snapshot", Handle("host.network", NetworkSnapshotAsync));
        MapAppServices(routes);
        routes.MapGet("/secrets", Handle("secrets.read", ListSecretsAsync));
        routes.MapPut("/secrets/{secretKey}", Handle("secrets.write", PutSecretAsync));
        routes.MapPost("/audit", Handle("audit.write", WriteAuditAsync));
        routes.MapGet("/tasks", Handle("tasks.write", ListTasksAsync));
        routes.MapPost("/tasks", Handle("tasks.write", UpsertTaskAsync));
        routes.MapDelete("/tasks/{taskId}", Handle("tasks.write", DeleteTaskAsync));
        routes.MapPost("/preview/tickets", Handle("preview.ticket", IssuePreviewTicketAsync));
        routes.MapGet("/ai/models", Handle("ai.invoke", ListAiModelsAsync));
        routes.MapGet("/ai/cli-engines", Handle("ai.invoke", ListAiCliEnginesAsync));
        routes.MapPost("/ai/cli/discover", Handle("ai.invoke", DiscoverAiCliEngineAsync));
        routes.MapPost("/ai/cli/complete", Handle("ai.invoke", CompleteAiCliTextAsync));
        routes.MapPost("/ai/cli/codex", Handle("ai.invoke", CodexControlAsync));
        routes.MapPost("/ai/cli/turns/stream", Handle("ai.invoke", StreamAiCliTurnAsync));
        routes.MapPost("/ai/cli/extensions/list", Handle("ai.invoke", ListAiCliExtensionsAsync));
        routes.MapPost("/ai/cli/extensions/change", Handle("ai.invoke", ChangeAiCliExtensionAsync));
        routes.MapPost("/ai/cli/invocations", Handle("ai.invoke", RecordAiCliInvocationAsync));
        routes.MapGet("/workspaces", Handle("workspaces.read", ListWorkspacesAsync));
        routes.MapPost("/workspaces", Handle("workspaces.read", RegisterWorkspaceAsync));
        routes.MapDelete("/workspaces/{workspaceId}", Handle("workspaces.rw", DeleteWorkspaceAsync));
        routes.MapGet("/workspaces/{workspaceId}/tree", Handle("workspaces.read", WorkspaceTreeAsync));
        routes.MapGet("/workspaces/{workspaceId}/file", Handle("workspaces.read", WorkspaceReadFileAsync));
        routes.MapPut("/workspaces/{workspaceId}/file", Handle("workspaces.rw", WorkspaceWriteFileAsync));
        routes.MapPost("/workspaces/{workspaceId}/entries", Handle("workspaces.rw", WorkspaceEntryMutateAsync));
        routes.MapPost("/workspaces/{workspaceId}/search", Handle("workspaces.read", WorkspaceSearchAsync));
        routes.MapPost("/workspaces/{workspaceId}/locks", Handle("workspaces.rw", WorkspaceLockAsync));
        routes.MapGet("/workspaces/{workspaceId}/watch", Handle("workspaces.read", WorkspaceWatchAsync));
    }

    /// <summary>
    /// 连接 HostAgent 并完成一条流式操作握手
    /// </summary>
    /// <param name="operation">目标流式操作名</param>
    /// <param name="payloadJson">序列化后的启动载荷</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>已完成握手的 Unix 域套接字流</returns>
    private async Task<NetworkStream> OpenHostRawStreamAsync(string operation, string? payloadJson, CancellationToken ct)
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        NetworkStream? stream = null;
        try
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(options.HostAgentSocketPath), ct).ConfigureAwait(false);
            stream = new NetworkStream(socket, ownsSocket: true);
            var json = HostBridgeJsonContext.Default;
            var authToken = (agent as UnixSocketHostClient)?.AuthToken;
            var request = new HostRpcRequest(Guid.NewGuid().ToString("N"), operation, payloadJson, authToken);
            await HostFrameCodec.WriteFrameAsync(stream, request, json.HostRpcRequest, ct).ConfigureAwait(false);
            var response = await HostFrameCodec.ReadFrameAsync(stream, json.HostRpcResponse, ct).ConfigureAwait(false)
                ?? throw new HostBridgeException(502, "host_bridge_closed", "HostAgent 连接提前断开");
            if (!response.Ok)
            {
                throw new HostBridgeException(response.StatusCode, response.ErrorCode ?? "host_bridge_error", response.ErrorMessage ?? "HostAgent 拒绝了流式请求");
            }

            return stream;
        }
        catch
        {
            if (stream is not null)
            {
                await stream.DisposeAsync().ConfigureAwait(false);
            }
            else
            {
                socket.Dispose();
            }

            throw;
        }
    }

    /// <summary>
    /// 转发无限长度的 Docker 流式 HTTP 响应 (logs follow, events, image pull, build)
    /// </summary>
    /// <param name="ctx">HTTP 请求上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>流式响应结果</returns>
    private async Task<IResult> DockerStreamAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var input = await Input(ctx, Sdk.MistyBerrySdkDockerStreamRequest).ConfigureAwait(false);
        var ct = ctx.RequestAborted;
        if (!IsSafeDockerPath(input.Method, input.Path))
        {
            return Error(ctx, 400, "invalid_request");
        }

        await using var docker = await OpenHostRawStreamAsync("host.docker.raw", null, ct).ConfigureAwait(false);
        var bodyBytes = string.IsNullOrEmpty(input.BodyJson) ? [] : Encoding.UTF8.GetBytes(input.BodyJson);
        var header = new StringBuilder();
        header.Append(input.Method).Append(' ').Append(input.Path).Append(" HTTP/1.1\r\n");
        header.Append("Host: localhost\r\nConnection: close\r\n");
        if (bodyBytes.Length > 0)
        {
            header.Append("Content-Type: application/json\r\nContent-Length: ")
                .Append(bodyBytes.Length.ToString(CultureInfo.InvariantCulture))
                .Append("\r\n");
        }

        header.Append("\r\n");
        await docker.WriteAsync(Encoding.ASCII.GetBytes(header.ToString()), ct).ConfigureAwait(false);
        if (bodyBytes.Length > 0)
        {
            await docker.WriteAsync(bodyBytes, ct).ConfigureAwait(false);
        }

        await docker.FlushAsync(ct).ConfigureAwait(false);

        var (statusCode, contentType, isChunked, remainder) = await ReadHttpHeaderAsync(docker, ct).ConfigureAwait(false);
        ctx.Response.StatusCode = statusCode;
        ctx.Response.ContentType = contentType ?? "application/octet-stream";
        ctx.Response.Headers.CacheControl = "no-cache";
        ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpResponseBodyFeature>()?.DisableBuffering();
        await ctx.Response.StartAsync(ct).ConfigureAwait(false);

        if (isChunked)
        {
            await CopyChunkedBodyAsync(docker, remainder, ctx.Response.Body, ct).ConfigureAwait(false);
        }
        else
        {
            if (remainder.Length > 0)
            {
                await ctx.Response.Body.WriteAsync(remainder, ct).ConfigureAwait(false);
                await ctx.Response.Body.FlushAsync(ct).ConfigureAwait(false);
            }

            var buf = new byte[16384];
            while (true)
            {
                var read = await docker.ReadAsync(buf.AsMemory(), ct).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                await ctx.Response.Body.WriteAsync(buf.AsMemory(0, read), ct).ConfigureAwait(false);
                await ctx.Response.Body.FlushAsync(ct).ConfigureAwait(false);
            }
        }

        return Results.Empty;
    }

    /// <summary>
    /// 通过 WebSocket 双向桥接 Docker exec/attach 升级后的原始流
    /// </summary>
    /// <param name="ctx">HTTP WebSocket 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>连接结束结果</returns>
    private async Task<IResult> DockerAttachWsAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        if (!ctx.WebSockets.IsWebSocketRequest)
        {
            return Error(ctx, 400, "invalid_request");
        }

        var path = ctx.Request.Query["path"].ToString();
        var bodyJson = ctx.Request.Query["body"].ToString();
        if (string.IsNullOrWhiteSpace(path) || !IsSafeDockerPath("POST", path))
        {
            return Error(ctx, 400, "invalid_request");
        }

        var ct = ctx.RequestAborted;
        await using var docker = await OpenHostRawStreamAsync("host.docker.raw", null, ct).ConfigureAwait(false);
        var bodyBytes = string.IsNullOrEmpty(bodyJson) ? Encoding.UTF8.GetBytes("{\"Detach\":false,\"Tty\":true}") : Encoding.UTF8.GetBytes(bodyJson);
        var req = $"POST {path} HTTP/1.1\r\nHost: localhost\r\nConnection: Upgrade\r\nUpgrade: tcp\r\nContent-Type: application/json\r\nContent-Length: {bodyBytes.Length}\r\n\r\n";
        await docker.WriteAsync(Encoding.ASCII.GetBytes(req), ct).ConfigureAwait(false);
        await docker.WriteAsync(bodyBytes, ct).ConfigureAwait(false);
        await docker.FlushAsync(ct).ConfigureAwait(false);

        var (statusCode, _, _, remainder) = await ReadHttpHeaderAsync(docker, ct).ConfigureAwait(false);
        if (statusCode is not (101 or 200))
        {
            return Error(ctx, statusCode, "sdk_failed");
        }

        using var ws = await ctx.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
        if (remainder.Length > 0)
        {
            await ws.SendAsync(remainder, WebSocketMessageType.Binary, true, ct).ConfigureAwait(false);
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var fromDocker = Task.Run(async () =>
        {
            var buf = new byte[16384];
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    var read = await docker.ReadAsync(buf.AsMemory(), stop.Token).ConfigureAwait(false);
                    if (read <= 0)
                    {
                        break;
                    }

                    await ws.SendAsync(buf.AsMemory(0, read), WebSocketMessageType.Binary, true, stop.Token).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or WebSocketException)
            {
            }
        }, stop.Token);

        var fromWs = Task.Run(async () =>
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
                        await docker.WriteAsync(buf.AsMemory(0, frame.Count), stop.Token).ConfigureAwait(false);
                        await docker.FlushAsync(stop.Token).ConfigureAwait(false);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or WebSocketException)
            {
            }
        }, stop.Token);

        _ = await Task.WhenAny(fromDocker, fromWs).ConfigureAwait(false);
        await stop.CancelAsync().ConfigureAwait(false);
        await Task.WhenAll(fromDocker, fromWs).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (ws.State == WebSocketState.Open)
        {
            await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "closed", CancellationToken.None).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        return Results.Empty;
    }

    /// <summary>
    /// 校验 Docker API 相对路径白名单
    /// </summary>
    /// <param name="method">HTTP 方法</param>
    /// <param name="path">相对路径及查询串</param>
    /// <returns>是否安全</returns>
    private static bool IsSafeDockerPath(string method, string path)
    {
        if (method is not ("GET" or "HEAD" or "POST" or "PUT" or "DELETE")
            || string.IsNullOrEmpty(path) || path.Length > 8192 || !path.StartsWith('/')
            || path.StartsWith("//", StringComparison.Ordinal) || path.Contains('\\') || path.Contains('#')
            || path.Any(char.IsControl))
        {
            return false;
        }

        var segments = Uri.UnescapeDataString(path.Split('?', 2)[0]).Split('/');
        var index = segments.Length > 1 && segments[1].StartsWith('v') && Version.TryParse(segments[1].AsSpan(1), out _) ? 2 : 1;
        return index < segments.Length
            && !segments.Any(s => s is "." or ".." || s.Contains('\\') || s.Any(char.IsControl))
            && segments[index] is "_ping" or "version" or "info" or "containers" or "images" or "networks"
                or "volumes" or "system" or "events" or "exec" or "build" or "distribution";
    }

    /// <summary>
    /// 解析原始 Docker HTTP 响应头并返回状态码, 内容类型, 分块标志与首段余量字节
    /// </summary>
    /// <param name="stream">原始 Docker 套接字流</param>
    /// <param name="ct">取消信号</param>
    /// <returns>解析结果元组</returns>
    private static async Task<(int StatusCode, string? ContentType, bool IsChunked, byte[] Remainder)> ReadHttpHeaderAsync(Stream stream, CancellationToken ct)
    {
        using var headerBuf = new MemoryStream();
        var single = new byte[1];
        var matched = 0;
        while (headerBuf.Length < 65536)
        {
            var read = await stream.ReadAsync(single, ct).ConfigureAwait(false);
            if (read <= 0)
            {
                throw new IOException("Docker stream closed before HTTP header completed");
            }

            var b = single[0];
            headerBuf.WriteByte(b);
            matched = (matched, b) switch
            {
                (0, (byte)'\r') => 1,
                (1, (byte)'\n') => 2,
                (2, (byte)'\r') => 3,
                (3, (byte)'\n') => 4,
                (_, (byte)'\r') => 1,
                _ => 0,
            };
            if (matched == 4)
            {
                break;
            }
        }

        var text = Encoding.ASCII.GetString(headerBuf.GetBuffer(), 0, (int)headerBuf.Length);
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        var status = 502;
        if (lines.Length > 0)
        {
            var parts = lines[0].Split(' ');
            if (parts.Length >= 2 && int.TryParse(parts[1], out var parsed))
            {
                status = parsed;
            }
        }

        string? contentType = null;
        var chunked = false;
        for (var i = 1; i < lines.Length; i++)
        {
            var sep = lines[i].IndexOf(':');
            if (sep <= 0)
            {
                continue;
            }

            var name = lines[i][..sep].Trim();
            var value = lines[i][(sep + 1)..].Trim();
            if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                contentType = value;
            }
            else if (name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase) && value.Contains("chunked", StringComparison.OrdinalIgnoreCase))
            {
                chunked = true;
            }
        }

        return (status, contentType, chunked, []);
    }

    /// <summary>
    /// 解码 HTTP/1.1 chunked 传输正文并实时刷新到下游响应流
    /// </summary>
    /// <param name="source">原始套接字流</param>
    /// <param name="initial">已读余量字节</param>
    /// <param name="target">下游响应输出流</param>
    /// <param name="ct">取消信号</param>
    /// <returns>拷贝任务</returns>
    private static async Task CopyChunkedBodyAsync(Stream source, byte[] initial, Stream target, CancellationToken ct)
    {
        _ = initial;
        var lineBuf = new List<byte>(32);
        var one = new byte[1];
        var chunkBuf = new byte[16384];
        while (true)
        {
            lineBuf.Clear();
            while (true)
            {
                var n = await source.ReadAsync(one, ct).ConfigureAwait(false);
                if (n <= 0)
                {
                    return;
                }

                if (one[0] == (byte)'\n')
                {
                    break;
                }

                if (one[0] != (byte)'\r')
                {
                    lineBuf.Add(one[0]);
                }
            }

            var sizeText = Encoding.ASCII.GetString(lineBuf.ToArray()).Split(';', 2)[0].Trim();
            if (!int.TryParse(sizeText, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var remaining) || remaining <= 0)
            {
                return;
            }

            while (remaining > 0)
            {
                var toRead = Math.Min(remaining, chunkBuf.Length);
                var read = await source.ReadAsync(chunkBuf.AsMemory(0, toRead), ct).ConfigureAwait(false);
                if (read <= 0)
                {
                    return;
                }

                await target.WriteAsync(chunkBuf.AsMemory(0, read), ct).ConfigureAwait(false);
                await target.FlushAsync(ct).ConfigureAwait(false);
                remaining -= read;
            }

            // 消费每个 chunk 末尾的 CRLF
            for (var i = 0; i < 2; i++)
            {
                if (await source.ReadAsync(one, ct).ConfigureAwait(false) <= 0)
                {
                    return;
                }
            }
        }
    }
}
