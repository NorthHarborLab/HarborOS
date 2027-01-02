using System.Net.ServerSentEvents;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MistyBerry.ApiMan.Server;

/// <summary>
/// 用一次性凭据衔接桌面流连接与预先提交的请求配置
/// </summary>
internal sealed class Streams
{
    /// <summary>
    /// 保存待领取的模板而不保存密钥明文
    /// </summary>
    private readonly Dictionary<string, (long Owner, RequestSpec Input, DateTimeOffset Expires)> pending = new();

    /// <summary>
    /// 缓存一分钟内有效的连接配置
    /// </summary>
    /// <param name="owner">调用账户</param>
    /// <param name="input">流式请求</param>
    /// <returns>仅供当前账户使用的凭据</returns>
    public Ticket Prepare(long owner, RequestSpec input)
    {
        Templates.Validate(input);
        if (input.Mode is not ("sse" or "websocket") || input.Headers.Length > 100 || input.BodyText != null)
        {
            throw ApiError.Invalid();
        }
        lock (pending)
        {
            var now = DateTimeOffset.UtcNow;
            foreach (var expired in pending.Where(p => p.Value.Expires <= now).ToArray())
            {
                pending.Remove(expired.Key);
            }
            if (pending.Count >= 128)
            {
                throw new ApiError(429, "stream_limit", "待连接请求过多", "Too many pending connections");
            }
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
            pending.Add(token, (owner, input, now.AddMinutes(1)));
            return new(token, input.Url);
        }
    }

    /// <summary>
    /// 校验账户与协议后立即使凭据失效
    /// </summary>
    /// <param name="owner">调用账户</param>
    /// <param name="token">连接凭据</param>
    /// <param name="mode">目标协议</param>
    /// <returns>已领取的配置</returns>
    public RequestSpec Take(long owner, string token, string mode)
    {
        lock (pending)
        {
            if (!pending.TryGetValue(token, out var entry) || entry.Owner != owner || entry.Input.Mode != mode ||
                entry.Expires <= DateTimeOffset.UtcNow)
            {
                throw ApiError.Missing();
            }
            pending.Remove(token);
            return entry.Input;
        }
    }

    /// <summary>
    /// 写入单个 SSE 数据帧并立即刷新
    /// </summary>
    /// <param name="ctx">客户端上下文</param>
    /// <param name="frame">已脱敏帧</param>
    /// <returns>写入任务</returns>
    private static async Task Event(HttpContext ctx, Frame frame)
    {
        var json = JsonSerializer.Serialize(frame, ApiJson.Default.Frame);
        await ctx.Response.WriteAsync($"data: {json}\n\n", ctx.RequestAborted);
        await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
    }

    /// <summary>
    /// 按 SSE 规范解析多行事件并向桌面推送
    /// </summary>
    /// <param name="ctx">客户端上下文</param>
    /// <param name="input">连接配置</param>
    /// <param name="templates">模板上下文</param>
    /// <returns>事件转发任务</returns>
    public static async Task Events(HttpContext ctx, RequestSpec input, Templates templates)
    {
        var ct = ctx.RequestAborted;
        var target = await templates.Resolve(input, ct);
        using (var client = new HttpClient(Transport.Handler(target)) { Timeout = Timeout.InfiniteTimeSpan })
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, Transport.Target(target)))
            {
                Transport.Configure(request, target, templates);
                request.Headers.Accept.ParseAdd("text/event-stream");
                using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct))
                {
                    response.EnsureSuccessStatusCode();
                    ctx.Response.ContentType = "text/event-stream";
                    ctx.Response.Headers.CacheControl = "no-store";
                    await Event(ctx, new("connected", DateTimeOffset.UtcNow, StatusCode: (int)response.StatusCode));
                    using (var stream = await response.Content.ReadAsStreamAsync(ct))
                    {
                        var parser = SseParser.Create(stream);
                        await foreach (var item in parser.EnumerateAsync(ct))
                        {
                            await Event(ctx, new("sse-event", DateTimeOffset.UtcNow, templates.Mask(item.Data),
                                templates.Mask(item.EventType), templates.Mask(item.EventId ?? "")));
                        }
                    }
                    await Event(ctx, new("closed", DateTimeOffset.UtcNow));
                }
            }
        }
    }

    /// <summary>
    /// 建立上游连接后并行中继上下行消息
    /// </summary>
    /// <param name="ctx">桌面连接上下文</param>
    /// <param name="input">目标配置</param>
    /// <param name="templates">模板上下文</param>
    /// <returns>连接生命周期任务</returns>
    public static async Task Relay(HttpContext ctx, RequestSpec input, Templates templates)
    {
        if (!ctx.WebSockets.IsWebSocketRequest)
        {
            throw ApiError.Invalid();
        }
        var target = await templates.Resolve(input, ctx.RequestAborted);
        using (var cancel = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted))
        {
            using (var invoker = new HttpMessageInvoker(Transport.Handler(target)))
            {
                using (var upstream = new ClientWebSocket())
                {
                    foreach (var protocol in target.Subprotocols)
                    {
                        upstream.Options.AddSubProtocol(protocol);
                    }
                    foreach (var header in target.Headers)
                    {
                        upstream.Options.SetRequestHeader(header.Key, header.Value);
                    }
                    cancel.CancelAfter(TimeSpan.FromSeconds(target.TimeoutSeconds));
                    await upstream.ConnectAsync(Transport.Target(target), invoker, cancel.Token);
                    cancel.CancelAfter(Timeout.InfiniteTimeSpan);
                    using (var desktop = await ctx.WebSockets.AcceptWebSocketAsync())
                    {
                        await WriteFrame(desktop, new("connected", DateTimeOffset.UtcNow, StatusCode: 101), cancel.Token);
                        var send = Pump(desktop, upstream, true, templates, cancel.Token);
                        var receive = Pump(upstream, desktop, false, templates, cancel.Token);
                        var finished = await Task.WhenAny(send, receive);
                        try
                        {
                            await finished;
                            if (finished == receive && desktop.State == WebSocketState.Open)
                            {
                                await WriteFrame(desktop, new("closed", DateTimeOffset.UtcNow), cancel.Token);
                                await desktop.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, cancel.Token);
                            }
                            else if (finished == send && upstream.State == WebSocketState.Open)
                            {
                                await upstream.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, cancel.Token);
                            }
                        }
                        finally
                        {
                            cancel.Cancel();
                            await Task.WhenAll(send, receive).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// 将中继帧转换为桌面协议
    /// </summary>
    /// <param name="socket">桌面套接字</param>
    /// <param name="frame">中继帧</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>发送任务</returns>
    private static Task WriteFrame(WebSocket socket, Frame frame, CancellationToken ct) =>
        socket.SendAsync(new ArraySegment<byte>(JsonSerializer.SerializeToUtf8Bytes(frame, ApiJson.Default.Frame)),
            WebSocketMessageType.Text, true, ct);

    /// <summary>
    /// 在完整消息边界上转换文本和二进制帧并限制单消息大小
    /// </summary>
    /// <param name="source">消息来源</param>
    /// <param name="destination">目标连接</param>
    /// <param name="outbound">是否发往上游</param>
    /// <param name="templates">脱敏上下文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>转发任务</returns>
    private static async Task Pump(WebSocket source, WebSocket destination, bool outbound, Templates templates, CancellationToken ct)
    {
        var buffer = new byte[1024 * 1024];
        while (!ct.IsCancellationRequested)
        {
            var count = 0;
            ValueWebSocketReceiveResult result;
            do
            {
                if (count == buffer.Length)
                {
                    throw ApiError.Invalid();
                }
                result = await source.ReceiveAsync(buffer.AsMemory(count), ct);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }
                count += result.Count;
            } while (!result.EndOfMessage);

            if (outbound)
            {
                var message = JsonSerializer.Deserialize(buffer.AsSpan(0, count), ApiJson.Default.ClientFrame);
                if (message?.Type != "send")
                {
                    return;
                }
                var data = message.IsBinary ? Convert.FromBase64String(message.Data ?? "") : Encoding.UTF8.GetBytes(message.Data ?? "");
                await destination.SendAsync(data.AsMemory(), message.IsBinary ? WebSocketMessageType.Binary : WebSocketMessageType.Text, true, ct);
            }
            else
            {
                var binary = result.MessageType == WebSocketMessageType.Binary;
                var data = binary ? templates.HasSecrets ? "••••" : Convert.ToBase64String(buffer, 0, count)
                    : templates.Mask(Encoding.UTF8.GetString(buffer, 0, count));
                await WriteFrame(destination, new("ws-message", DateTimeOffset.UtcNow, data, IsBinary: binary), ct);
            }
        }
    }
}
