using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Harbor.AppSdk;

namespace Harbor.Docker.Server;

/// <summary>
/// 通过内核专用套接字连接终端和宿主进程
/// </summary>
internal static class KernelSocket
{
    /// <summary>
    /// 使用实例令牌和原请求链路建立内核连接
    /// </summary>
    /// <param name="ws">套接字连接</param>
    /// <param name="path">受控相对路径</param>
    /// <param name="caller">网关注入的调用身份</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>连接任务</returns>
    private static async Task Connect(ClientWebSocket ws, string path, HarborCallerIdentity caller, CancellationToken ct)
    {
        var endpoint = new UnixDomainSocketEndPoint(Environment.GetEnvironmentVariable(HarborAppHost.EnvKernelSdkSocket)!);
        ws.Options.SetRequestHeader("Authorization", "Bearer " + Environment.GetEnvironmentVariable(HarborAppHost.EnvInstanceToken));
        ws.Options.SetRequestHeader(HarborAppHost.HeaderTraceId, caller.TraceId);
        using (var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            ConnectCallback = async (_, token) =>
            {
                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try
                {
                    await socket.ConnectAsync(endpoint, token);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }
        })
        {
            using (var invoker = new HttpMessageInvoker(handler))
            {
                await ws.ConnectAsync(new Uri("ws://harbor-kernel-sdk.local/sdk/v1/host/" + path), invoker, ct);
            }
        }
    }

    /// <summary>
    /// 拼合分片且限制控制消息的最大长度
    /// </summary>
    /// <param name="ws">套接字连接</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>单个控制消息或关闭标记</returns>
    private static async Task<JsonObject?> Receive(WebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[16384];
        using (var data = new MemoryStream())
        {
            while (true)
            {
                var frame = await ws.ReceiveAsync(buffer.AsMemory(), ct);
                if (frame.MessageType == WebSocketMessageType.Close)
                {
                    return null;
                }
                if (frame.MessageType != WebSocketMessageType.Text || data.Length + frame.Count > 1048576)
                {
                    throw new InvalidDataException();
                }
                data.Write(buffer, 0, frame.Count);
                if (frame.EndOfMessage)
                {
                    return JsonSerializer.Deserialize(data.GetBuffer().AsSpan(0, (int)data.Length), DockerJson.Default.JsonObject);
                }
            }
        }
    }

    /// <summary>
    /// 创建容器执行会话并桥接桌面终端
    /// </summary>
    /// <param name="ctx">请求上下文</param>
    /// <param name="engine">容器引擎代理</param>
    /// <param name="id">资源标识</param>
    /// <param name="caller">网关注入的调用身份</param>
    /// <returns>会话生命周期任务</returns>
    internal static async Task Terminal(HttpContext ctx, Engine engine, string id, HarborCallerIdentity caller)
    {
        var query = ctx.Request.Query;
        var shell = query["shell"].ToString() is { Length: > 0 } value ? value : "/bin/sh";
        var user = query["user"].ToString();
        var cwd = query["cwd"].ToString();
        if (!ctx.WebSockets.IsWebSocketRequest || shell is not ("/bin/bash" or "/bin/sh") ||
            user.Length > 128 || cwd.Length > 2048 || (cwd + user).Any(char.IsControl))
        {
            throw new ArgumentException(nameof(query));
        }
        var ct = ctx.RequestAborted;
        var config = new JsonObject
        {
            ["Cmd"] = new JsonArray((JsonNode?)shell), ["User"] = user, ["WorkingDir"] = cwd,
            ["AttachStdin"] = true, ["AttachStdout"] = true, ["AttachStderr"] = true, ["Tty"] = true
        };
        var exec = await engine.Proxy($"/containers/{id}/exec", ct, "POST",
            JsonSerializer.Serialize(config, DockerJson.Default.JsonObject));
        var execId = Engine.Id(exec.Text("Id"));
        using (var server = new ClientWebSocket())
        {
            using (var stop = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                await Connect(server, "docker/attach?path=" + Uri.EscapeDataString($"/exec/{execId}/start"), caller, ct);
                using (var client = await ctx.WebSockets.AcceptWebSocketAsync())
                {
                    var output = Output(server, client, stop.Token);
                    var input = Input(client, server, engine, execId, stop.Token);
                    var completed = await Task.WhenAny(input, output);
                    if (client.State is WebSocketState.Open or WebSocketState.CloseReceived && completed == output)
                    {
                        await client.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "closed", ct);
                    }
                    await stop.CancelAsync();
                    await Task.WhenAll(input, output).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                    await completed;
                }
            }
        }
    }

    /// <summary>
    /// 直接转发终端输出字节以保留跨帧字符和控制序列
    /// </summary>
    /// <param name="server">服务端连接</param>
    /// <param name="client">客户端连接</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>输出转发任务</returns>
    private static async Task Output(WebSocket server, WebSocket client, CancellationToken ct)
    {
        var buffer = new byte[16384];
        while (!ct.IsCancellationRequested)
        {
            var frame = await server.ReceiveAsync(buffer.AsMemory(), ct);
            if (frame.MessageType == WebSocketMessageType.Close)
            {
                break;
            }
            await client.SendAsync(buffer.AsMemory(0, frame.Count), WebSocketMessageType.Binary, true, ct);
        }
    }

    /// <summary>
    /// 仅将键盘数据发送至容器并将尺寸变更转发到执行接口
    /// </summary>
    /// <param name="client">客户端连接</param>
    /// <param name="server">服务端连接</param>
    /// <param name="engine">容器引擎代理</param>
    /// <param name="id">资源标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>终端输入任务</returns>
    private static async Task Input(WebSocket client, WebSocket server, Engine engine, string id, CancellationToken ct)
    {
        while (await Receive(client, ct) is { } frame)
        {
            switch (frame.Text("type"))
            {
                case "input":
                    await server.SendAsync(Encoding.UTF8.GetBytes(frame.Text("data")), WebSocketMessageType.Binary, true, ct);
                    break;
                case "resize":
                    var width = Math.Clamp(frame.Number("cols") ?? 120, 10, 1000);
                    var height = Math.Clamp(frame.Number("rows") ?? 32, 4, 500);
                    await engine.Proxy($"/exec/{id}/resize?w={width}&h={height}", ct, "POST");
                    break;
            }
        }
    }

    /// <summary>
    /// 在保留原调用链路的连接上执行固定的 Compose 命令
    /// </summary>
    /// <param name="caller">网关注入的调用身份</param>
    /// <param name="request">请求参数</param>
    /// <param name="job">后台作业</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>进程退出码</returns>
    internal static async Task<int> Compose(HarborCallerIdentity caller, HarborSdkHostExecRequest request,
        Job job, CancellationToken ct)
    {
        using (var ws = new ClientWebSocket())
        {
            await Connect(ws, "process/ws", caller, ct);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(request, HarborAppSdkJsonContext.Default.HarborSdkHostExecRequest);
            await ws.SendAsync(bytes, WebSocketMessageType.Text, true, ct);
            // 保留网关调用身份直到内核处理启动帧, 静默命令最多等待两秒
            var first = Receive(ws, ct);
            await Task.WhenAny(first, Task.Delay(TimeSpan.FromSeconds(2), ct));
            job.Started.TrySetResult();
            var stdout = Encoding.UTF8.GetDecoder();
            var stderr = Encoding.UTF8.GetDecoder();
            var frame = await first;
            while (frame != null)
            {
                var kind = frame.Text("kind");
                if (kind == "exit")
                {
                    return (int)(frame.Number("exitCode") ?? -1);
                }
                if (kind is "stdout" or "stderr")
                {
                    var data = frame.Text("data");
                    if (frame.Flag("isBase64"))
                    {
                        var raw = Convert.FromBase64String(data);
                        var decoder = kind == "stdout" ? stdout : stderr;
                        var chars = new char[raw.Length + 2];
                        data = new string(chars, 0, decoder.GetChars(raw, chars, false));
                    }
                    job.Append(data, kind);
                }
                frame = await Receive(ws, ct);
            }
            throw new IOException("Compose stream closed");
        }
    }
}
