using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MistyBerry.AiRuntime;

/// <summary>
/// 将一次调用绑定到内核创建的唯一进程, 处理并发通知和响应关联
/// </summary>
internal sealed class AiCliRpcClient : IDisposable
{
    /// <summary>
    /// 按出站请求序号登记的等待响应表
    /// </summary>
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement>> _pending = new();

    /// <summary>
    /// 可选通知与服务端请求回调
    /// </summary>
    private readonly Func<JsonElement, CancellationToken, Task>? _onFrame;

    /// <summary>
    /// 递增的 JSON-RPC 请求序号
    /// </summary>
    private long _nextId;


    /// <summary>
    /// 调用专用的双向通道
    /// </summary>
    private readonly RuntimeSession wire;

    /// <summary>
    /// 进程退出或通道中断时唤醒轮次
    /// </summary>
    internal Task Completion { get; }

    /// <summary>
    /// 停止接受新请求的标记
    /// </summary>
    private volatile bool stopped;

    /// <summary>
    /// 启动单一读取循环, 由请求连接关闭结束
    /// </summary>
    /// <param name="session">当前已认证的连接</param>
    /// <param name="onFrame">工具和通知回调</param>
    /// <param name="ct">取消令牌</param>
    internal AiCliRpcClient(RuntimeSession session, Func<JsonElement, CancellationToken, Task>? onFrame, CancellationToken ct)
    {
        wire = session;
        _onFrame = onFrame;
        Completion = PumpAsync(ct);
    }

    /// <summary>
    /// 读取执行器的协议帧, 确保退出时所有等待者被唤醒
    /// </summary>
    /// <param name="ct">断开信号</param>
    /// <returns>读取任务</returns>
    private async Task PumpAsync(CancellationToken ct)
    {
        try
        {
            while (!stopped)
            {
                var message = await wire.ReadAsync(ct);
                if (stopped || message["rpc"] is not JsonObject frame)
                {
                    break;
                }
                await HandleLineAsync(frame.ToJsonString(), ct);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or System.Net.WebSockets.WebSocketException or ObjectDisposedException)
        {
        }
        finally
        {
            Dispose();
        }
    }

    /// <summary>
    /// 标记当前通道不再接收请求, 套接字由调用方释放
    /// </summary>
    public void Dispose()
    {
        stopped = true;
        FailAllPending("CLI RPC disconnected");
    }

    /// <summary>
    /// 交由内核向当前进程写入请求
    /// </summary>
    /// <param name="jsonBytes">编码后的帧</param>
    /// <param name="ct">取消信号</param>
    /// <returns>发送任务</returns>
    private Task SendRawLineAsync(byte[] jsonBytes, CancellationToken ct)
    {
        if (stopped)
        {
            throw new IOException("CLI RPC disconnected");
        }
        return wire.SendAsync(new JsonObject { ["rpc"] = JsonNode.Parse(jsonBytes) }, ct);
    }

    /// <summary>
    /// 发送 JSON-RPC 请求并等待匹配序号的响应对象
    /// </summary>
    /// <param name="method">JSON-RPC 方法名</param>
    /// <param name="writeParams">写入 params 对象的委托</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>克隆后的 result JSON 元素</returns>
    internal async Task<JsonElement> RequestAsync(
        string method,
        Action<Utf8JsonWriter> writeParams,
        CancellationToken ct)
    {
        var id = Interlocked.Increment(ref _nextId);
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;

        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", "2.0");
            writer.WriteNumber("id", id);
            writer.WriteString("method", method);
            writer.WritePropertyName("params");
            writeParams(writer);
            writer.WriteEndObject();
        }

        try
        {
            await SendRawLineAsync(ms.ToArray(), ct).ConfigureAwait(false);
            using var reg = ct.Register(() => tcs.TrySetCanceled(ct));
            return await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    /// <summary>
    /// 发送无返回值的 JSON-RPC 通知或回复帧
    /// </summary>
    /// <param name="writeFrame">写入完整 JSON 对象的委托</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>写入任务</returns>
    internal async Task SendFrameAsync(Action<Utf8JsonWriter> writeFrame, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms))
        {
            writeFrame(writer);
        }

        await SendRawLineAsync(ms.ToArray(), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 解析并分发单行 JSON-RPC 帧
    /// </summary>
    /// <param name="rawLine">原始行文本</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>分发任务</returns>
    private async Task HandleLineAsync(string rawLine, CancellationToken ct)
    {
        var trimmed = rawLine.Trim();
        if (!trimmed.StartsWith('{'))
        {
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            var root = doc.RootElement.Clone();
            var hasMethod = root.TryGetProperty("method", out var methodEl) && methodEl.ValueKind == JsonValueKind.String;
            var hasId = root.TryGetProperty("id", out var idEl);

            if (!hasMethod && hasId && idEl.ValueKind == JsonValueKind.Number && idEl.TryGetInt64(out var responseId) &&
                _pending.TryRemove(responseId, out var tcs))
            {
                if (root.TryGetProperty("error", out var errorEl) && errorEl.ValueKind == JsonValueKind.Object)
                {
                    var message = errorEl.GetString("message") ?? "CLI RPC error";
                    tcs.TrySetException(new InvalidOperationException(message));
                }
                else if (root.TryGetProperty("result", out var resultEl))
                {
                    tcs.TrySetResult(resultEl.Clone());
                }
                else
                {
                    tcs.TrySetResult(default);
                }

                return;
            }

            if (_onFrame is not null)
            {
                await _onFrame(root, ct).ConfigureAwait(false);
            }
        }
        catch (JsonException)
        {
        }
    }

    /// <summary>
    /// 断开时将全部等待中的 RPC 请求标记为失败
    /// </summary>
    /// <param name="message">错误说明</param>
    private void FailAllPending(string message)
    {
        foreach (var pair in _pending)
        {
            if (_pending.TryRemove(pair.Key, out var tcs))
            {
                tcs.TrySetException(new IOException(message));
            }
        }
    }
}

/// <summary>
/// 安全读取厂商 JSON 元素的字段
/// </summary>
internal static class RpcFields
{
    /// <summary>
    /// 安全提取 JSON 对象的字符串属性
    /// </summary>
    /// <param name="element">源 JSON 元素</param>
    /// <param name="propertyName">属性名</param>
    /// <returns>字符串值或 null</returns>
    internal static string? GetString(this JsonElement element, string propertyName)
    {
        if (element.ValueKind == JsonValueKind.Object &&
            element.TryGetProperty(propertyName, out var prop) &&
            prop.ValueKind == JsonValueKind.String)
        {
            return prop.GetString();
        }

        return null;
    }

    /// <summary>
    /// 安全提取 JSON 对象的子属性元素
    /// </summary>
    /// <param name="element">源 JSON 元素</param>
    /// <param name="propertyName">属性名</param>
    /// <returns>子元素或 Undefined</returns>
    internal static JsonElement GetField(this JsonElement element, string propertyName)
    {
        if (element.ValueKind == JsonValueKind.Object &&
            element.TryGetProperty(propertyName, out var prop))
        {
            return prop;
        }

        return default;
    }

    /// <summary>
    /// 安全提取 JSON 对象的数组子元素枚举
    /// </summary>
    /// <param name="element">源 JSON 元素</param>
    /// <param name="propertyName">属性名</param>
    /// <returns>数组元素列表</returns>
    internal static IEnumerable<JsonElement> GetItems(this JsonElement element, string propertyName)
    {
        var field = element.GetField(propertyName);
        if (field.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in field.EnumerateArray())
            {
                yield return item;
            }
        }
    }
}
