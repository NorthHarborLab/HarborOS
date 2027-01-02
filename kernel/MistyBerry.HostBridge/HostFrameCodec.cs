using System.Buffers;
using System.Buffers.Binary;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace MistyBerry.HostBridge;

/// <summary>
/// 提供基于 4 字节大端长度前缀与源生成 JSON 的零反射流式帧编解码器
/// </summary>
public static class HostFrameCodec
{
    /// <summary>
    /// 单帧允许的最大有效载荷字节上限 (16 MiB)
    /// </summary>
    public const int MaxFrameBytes = 16 * 1024 * 1024;

    /// <summary>
    /// 帧头部长度前缀固定字节数
    /// </summary>
    private const int HeaderBytes = sizeof(int);

    /// <summary>
    /// 套接字外层信封无需 HTML 转义, 防止内层 Base64 加号被扩展为六个字符
    /// </summary>
    private static readonly HostBridgeJsonContext EnvelopeJson = new(new JsonSerializerOptions(HostBridgeJsonContext.Default.Options)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    });

    /// <summary>
    /// 使用源生成类型信息将消息序列化为长度前缀帧并写入目标流
    /// </summary>
    /// <param name="stream">已打开的双向字节流</param>
    /// <param name="message">待发送强类型消息</param>
    /// <param name="typeInfo">编译期源生成的 JSON 类型元数据</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <typeparam name="TMessage">消息类型</typeparam>
    /// <returns>表示异步写入完成的任务</returns>
    public static async Task WriteFrameAsync<TMessage>(
        Stream stream,
        TMessage message,
        JsonTypeInfo<TMessage> typeInfo,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(typeInfo);

        var payload = message switch
        {
            HostRpcRequest request when ReferenceEquals(typeInfo, HostBridgeJsonContext.Default.HostRpcRequest) =>
                JsonSerializer.SerializeToUtf8Bytes(request, EnvelopeJson.HostRpcRequest),
            HostRpcResponse response when ReferenceEquals(typeInfo, HostBridgeJsonContext.Default.HostRpcResponse) =>
                JsonSerializer.SerializeToUtf8Bytes(response, EnvelopeJson.HostRpcResponse),
            _ => JsonSerializer.SerializeToUtf8Bytes(message, typeInfo)
        };
        if (payload.Length <= 0 || payload.Length > MaxFrameBytes)
        {
            throw new HostBridgeException(
                400,
                "host_frame_size_invalid",
                $"IPC 帧字节长度超出受控范围: {payload.Length}");
        }

        var header = ArrayPool<byte>.Shared.Rent(HeaderBytes);
        try
        {
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(0, HeaderBytes), payload.Length);
            await stream.WriteAsync(header.AsMemory(0, HeaderBytes), cancellationToken).ConfigureAwait(false);
            await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(header);
        }
    }

    /// <summary>
    /// 从字节流读取一条长度前缀帧并使用源生成类型信息反序列化
    /// </summary>
    /// <param name="stream">已打开的双向字节流</param>
    /// <param name="typeInfo">编译期源生成的 JSON 类型元数据</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <typeparam name="TMessage">目标消息类型</typeparam>
    /// <returns>解析后的消息对象, 若对端在帧边界正常关闭连接则返回默认值</returns>
    public static async Task<TMessage?> ReadFrameAsync<TMessage>(
        Stream stream,
        JsonTypeInfo<TMessage> typeInfo,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(typeInfo);

        var header = ArrayPool<byte>.Shared.Rent(HeaderBytes);
        int frameLength;
        try
        {
            var headerRead = await ReadAtLeastOrEofAsync(
                stream,
                header.AsMemory(0, HeaderBytes),
                cancellationToken).ConfigureAwait(false);
            if (headerRead == 0)
            {
                return default;
            }

            if (headerRead < HeaderBytes)
            {
                throw new HostBridgeException(
                    502,
                    "host_frame_truncated_header",
                    "IPC 帧长度前缀读取不完整");
            }

            frameLength = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(0, HeaderBytes));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(header);
        }

        if (frameLength <= 0 || frameLength > MaxFrameBytes)
        {
            throw new HostBridgeException(
                400,
                "host_frame_size_invalid",
                $"IPC 接收帧长度非法: {frameLength}");
        }

        var buffer = ArrayPool<byte>.Shared.Rent(frameLength);
        try
        {
            await stream.ReadExactlyAsync(buffer.AsMemory(0, frameLength), cancellationToken).ConfigureAwait(false);
            var parsed = JsonSerializer.Deserialize(buffer.AsSpan(0, frameLength), typeInfo);
            if (parsed is null)
            {
                throw new HostBridgeException(400, "host_frame_null_payload", "IPC 帧 JSON 反序列化结果为空");
            }

            return parsed;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// 读取指定字节数的帧头或在首字节前遇到对端正常 EOF 时返回零
    /// </summary>
    /// <param name="stream">输入流</param>
    /// <param name="destination">目标内存切片</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>实际读取的字节数</returns>
    private static async Task<int> ReadAtLeastOrEofAsync(
        Stream stream,
        Memory<byte> destination,
        CancellationToken cancellationToken)
    {
        var total = 0;
        while (total < destination.Length)
        {
            var count = await stream.ReadAsync(destination[total..], cancellationToken).ConfigureAwait(false);
            if (count == 0)
            {
                return total;
            }

            total += count;
        }

        return total;
    }
}
