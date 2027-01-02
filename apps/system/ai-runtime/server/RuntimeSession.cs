using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.AiRuntime;

/// <summary>
/// 单次授权调用对应一条内核连接, 多次调用仅共享当前待审批的轮次索引
/// </summary>
/// <param name="socket">已验证实例身份的私有通道</param>
internal sealed partial class RuntimeSession(WebSocket socket)
{
    /// <summary>
    /// 确保工具事件与控制回复不交错写入同一帧
    /// </summary>
    private readonly SemaphoreSlim writer = new(1);

    /// <summary>
    /// 分派已鉴权的协议操作, 出错时不发送调用正文或堆栈
    /// </summary>
    /// <param name="ct">内核断线信号</param>
    /// <returns>单次调用任务</returns>
    internal async Task RunAsync(CancellationToken ct)
    {
        JsonObject response;
        try
        {
            var input = await ReadAsync(ct);
            var result = await DispatchAsync(input, ct);
            response = new JsonObject { ["result"] = result };
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is not WebSocketException)
        {
            response = new JsonObject
            {
                ["error"] = ex switch
                {
                    ArgumentException => "invalid",
                    UnauthorizedAccessException => "forbidden",
                    InvalidDataException or JsonException => "invalid_response",
                    _ => "failed"
                },
                ["message"] = ex is InvalidOperationException ? ex.Message : "ai_runtime_failed"
            };
        }
        await SendAsync(response, ct);
        await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, ct);
    }

    /// <summary>
    /// 以源生成契约发送有界事件或协议帧
    /// </summary>
    /// <param name="frame">待发数据</param>
    /// <param name="ct">调用取消信号</param>
    /// <returns>发送完成任务</returns>
    internal async Task SendAsync(JsonObject frame, CancellationToken ct)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(frame, MistyBerryAppSdkJsonContext.Default.JsonObject);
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
    /// 从同一内核调用读取一帧, 不接受截断或超限的内容
    /// </summary>
    /// <param name="ct">断开信号</param>
    /// <returns>反序列化的消息对象</returns>
    internal async Task<JsonObject> ReadAsync(CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var block = System.Buffers.ArrayPool<byte>.Shared.Rent(16384);
        try
        {
            while (true)
            {
                var next = await socket.ReceiveAsync(block.AsMemory(), ct);
                if (next.MessageType != WebSocketMessageType.Text || buffer.Length + next.Count > 32 * 1024 * 1024)
                {
                    throw new InvalidDataException();
                }
                buffer.Write(block, 0, next.Count);
                if (next.EndOfMessage)
                {
                    return JsonNode.Parse(buffer.GetBuffer().AsSpan(0, (int)buffer.Length))?.AsObject() ?? throw new InvalidDataException();
                }
            }
        }
        finally
        {
            System.Buffers.ArrayPool<byte>.Shared.Return(block, true);
        }
    }
}
