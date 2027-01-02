using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 为已授权的单次 AI 调用创建独立的受保护系统服务通道
/// </summary>
public sealed partial class AppProcessSupervisor
{
    /// <summary>
    /// 在安装锁内统计尚未连接和已连接的协议请求
    /// </summary>
    private int runtimeCalls;

    /// <summary>
    /// 固定受信的系统服务目标, 禁止开发实例替代
    /// </summary>
    internal const string RuntimeId = "ai-runtime";

    /// <summary>
    /// 仅允许内核经受监管的套接字连接运行时, 持有升级租约直到请求结束
    /// </summary>
    /// <param name="request">已裁剪的协议输入</param>
    /// <param name="exchange">当前授权范围内的双向流处理器</param>
    /// <param name="ct">调用方断开或取消信号</param>
    /// <returns>协议终态数据</returns>
    internal async Task<JsonObject> InvokeRuntimeAsync(JsonObject request, Func<AiRuntimeChannel, Task<JsonObject>>? exchange, CancellationToken ct)
    {
        lock (registry)
        {
            if (paused.ContainsKey(RuntimeId) || DevSessions.ContainsKey(RuntimeId))
            {
                throw new InvalidOperationException("ai_runtime_unavailable");
            }
            runtimeCalls++;
        }
        try
        {
            var running = await EnsureRunningAsync(RuntimeId, ct);
            string secret;
            lock (registry)
            {
                if (!instances.TryGetValue(RuntimeId, out var entry) || entry.Child.Id != running.Pid || entry.Child.HasExited)
                {
                    throw new InvalidOperationException("ai_runtime_unavailable");
                }
                secret = entry.Token;
            }

            using var handler = new SocketsHttpHandler
            {
                ConnectCallback = (_, token) => ConnectAsync(running.SocketPath, token),
                AllowAutoRedirect = false, UseProxy = false, UseCookies = false
            };
            using var invoker = new HttpMessageInvoker(handler, false);
            using (var socket = new ClientWebSocket())
            {
                var channel = new AiRuntimeChannel(socket);
                using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    deadline.CancelAfter(TimeSpan.FromSeconds(8));
                    await socket.ConnectAsync(new Uri("ws://mistyberry-internal/runtime/v1"), invoker, deadline.Token);
                    var challenge = RandomNumberGenerator.GetBytes(32);
                    await socket.SendAsync(challenge.AsMemory(), WebSocketMessageType.Binary, true, deadline.Token);
                    var proof = new byte[64];
                    var result = await socket.ReceiveAsync(proof.AsMemory(), deadline.Token);
                    var key = Convert.FromHexString(secret);
                    if (result.MessageType != WebSocketMessageType.Binary || result.Count != 64 || !result.EndOfMessage ||
                        !CryptographicOperations.FixedTimeEquals(proof.AsSpan(32), HMACSHA256.HashData(key.AsSpan(), [1, .. challenge, .. proof[..32]])))
                    {
                        throw new InvalidDataException("ai_runtime_auth_failed");
                    }
                    var response = HMACSHA256.HashData(key.AsSpan(), [2, .. challenge, .. proof[..32]]);
                    await socket.SendAsync(response.AsMemory(), WebSocketMessageType.Binary, true, deadline.Token);
                }
                await channel.SendAsync(request, ct);
                return exchange is null ? await channel.ResultAsync(ct) : await exchange(channel);
            }
        }
        catch (WebSocketException ex)
        {
            ct.ThrowIfCancellationRequested();
            throw new IOException("ai_runtime_disconnected", ex);
        }
        finally
        {
            lock (registry)
            {
                runtimeCalls--;
            }
        }
    }
}

/// <summary>
/// 以有界消息传输协议数据, 发送互斥且不缓存或重放请求
/// </summary>
/// <param name="socket">单次调用专用连接</param>
internal sealed class AiRuntimeChannel(WebSocket socket)
{
    /// <summary>
    /// 串行写入通知和终态
    /// </summary>
    private readonly SemaphoreSlim writer = new(1);

    /// <summary>
    /// 发送一帧 JSON
    /// </summary>
    /// <param name="value">协议帧</param>
    /// <param name="ct">取消信号</param>
    /// <returns>写入任务</returns>
    internal async Task SendAsync(JsonObject value, CancellationToken ct)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, MistyBerryAppSdkJsonContext.Default.JsonObject);
        if (bytes.Length > 32 * 1024 * 1024)
        {
            throw new InvalidDataException();
        }
        await writer.WaitAsync(ct);
        try
        {
            await socket.SendAsync(bytes.AsMemory(), WebSocketMessageType.Text, true, ct);
        }
        finally
        {
            writer.Release();
        }
    }

    /// <summary>
    /// 逐段读取完整消息并转换受限错误类型
    /// </summary>
    /// <param name="ct">取消信号</param>
    /// <returns>消息字段</returns>
    internal async Task<JsonObject> ReadAsync(CancellationToken ct)
    {
        using var data = new MemoryStream();
        var block = System.Buffers.ArrayPool<byte>.Shared.Rent(16384);
        try
        {
            while (true)
            {
                var next = await socket.ReceiveAsync(block.AsMemory(), ct);
                if (next.MessageType != WebSocketMessageType.Text || data.Length + next.Count > 32 * 1024 * 1024)
                {
                    throw new InvalidDataException("ai_runtime_frame_invalid");
                }
                data.Write(block, 0, next.Count);
                if (next.EndOfMessage)
                {
                    break;
                }
            }
            var frame = JsonNode.Parse(data.GetBuffer().AsSpan(0, (int)data.Length))?.AsObject() ?? throw new InvalidDataException();
            if (frame["error"] is JsonValue error)
            {
                throw error.ToString() switch
                {
                    "invalid" => new ArgumentException("invalid_request"),
                    "forbidden" => new UnauthorizedAccessException(),
                    "invalid_response" => new InvalidDataException(),
                    _ => new InvalidOperationException(frame["message"]?.ToString() ?? "ai_runtime_failed")
                };
            }
            return frame;
        }
        finally
        {
            System.Buffers.ArrayPool<byte>.Shared.Return(block, true);
        }
    }

    /// <summary>
    /// 读取一次性响应
    /// </summary>
    /// <param name="ct">取消信号</param>
    /// <returns>已验证的终态对象</returns>
    internal async Task<JsonObject> ResultAsync(CancellationToken ct) =>
        (await ReadAsync(ct))["result"]?.AsObject() ?? throw new InvalidDataException();
}
