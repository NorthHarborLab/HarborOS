using System.Buffers;
using System.Buffers.Binary;
using System.Text;

namespace MistyBerry.HostBridge;

/// <summary>
/// 定义内核, 特权守护进程与 --pty-worker 之间复用的 5 字节定长头伪终端二进制控制与数据帧协议
/// </summary>
public static class HostPtyWireProtocol
{
    /// <summary>
    /// 定义客户端向伪终端主端写入键盘输入字节的帧类型常量
    /// </summary>
    public const byte FrameInputData = 0x01;

    /// <summary>
    /// 定义客户端动态调整伪终端列宽与行数的控制帧类型常量
    /// </summary>
    public const byte FrameResize = 0x02;

    /// <summary>
    /// 定义父进程向 --pty-worker 传入启动配置的引导帧类型常量
    /// </summary>
    public const byte FrameBootstrap = 0x03;

    /// <summary>
    /// 定义请求立即终止伪终端会话的控制帧类型常量
    /// </summary>
    public const byte FrameTerminate = 0x04;

    /// <summary>
    /// 定义 --pty-worker 回传子进程 PID 与从端设备路径的就绪帧类型常量
    /// </summary>
    public const byte FrameReady = 0x11;

    /// <summary>
    /// 定义伪终端主端读取到的屏幕输出字节帧类型常量
    /// </summary>
    public const byte FrameOutputData = 0x12;

    /// <summary>
    /// 定义伪终端目标进程已退出并携带退出状态码的结束帧类型常量
    /// </summary>
    public const byte FrameExited = 0x13;

    /// <summary>
    /// 定义伪终端工作进程启动失败时的错误消息帧类型常量
    /// </summary>
    public const byte FrameError = 0x14;

    /// <summary>
    /// 定义单帧允许传输的最大字节负载上限 256 KB
    /// </summary>
    public const int MaxFramePayloadBytes = 256 * 1024;

    /// <summary>
    /// 向异步流写入一条带 1 字节类型与 4 字节大端长度前缀的伪终端协议帧
    /// </summary>
    /// <param name="stream">目标双工或单向字节流</param>
    /// <param name="frameType">帧类型字节</param>
    /// <param name="payload">帧负载内存切片</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>表示异步写入与刷新完成的值任务</returns>
    public static async ValueTask WriteFrameAsync(
        Stream stream,
        byte frameType,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken = default)
    {
        if (payload.Length > MaxFramePayloadBytes)
        {
            throw new HostBridgeException(413, "pty_frame_too_large", $"PTY frame payload exceeds {MaxFramePayloadBytes} bytes");
        }

        var header = ArrayPool<byte>.Shared.Rent(5);
        try
        {
            header[0] = frameType;
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(1, 4), payload.Length);
            await stream.WriteAsync(header.AsMemory(0, 5), cancellationToken).ConfigureAwait(false);
            if (!payload.IsEmpty)
            {
                await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
            }

            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(header);
        }
    }

    /// <summary>
    /// 从异步流读取下一条完整伪终端协议帧, 流自然到达 EOF 时返回 null
    /// </summary>
    /// <param name="stream">源字节流</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>帧类型与负载字节数组元组, 流已关闭时返回 null</returns>
    public static async ValueTask<(byte FrameType, byte[] Payload)?> ReadFrameAsync(
        Stream stream,
        CancellationToken cancellationToken = default)
    {
        var header = ArrayPool<byte>.Shared.Rent(5);
        try
        {
            var headerRead = await ReadAtLeastOrEofAsync(stream, header.AsMemory(0, 5), cancellationToken)
                .ConfigureAwait(false);
            if (headerRead == 0)
            {
                return null;
            }

            if (headerRead < 5)
            {
                throw new EndOfStreamException("Truncated 5-byte PTY frame header");
            }

            var frameType = header[0];
            var length = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(1, 4));
            if (length < 0 || length > MaxFramePayloadBytes)
            {
                throw new HostBridgeException(502, "pty_invalid_frame_length", $"Invalid PTY frame length {length}");
            }

            if (length == 0)
            {
                return (frameType, []);
            }

            var payload = new byte[length];
            var bodyRead = await ReadAtLeastOrEofAsync(stream, payload, cancellationToken).ConfigureAwait(false);
            if (bodyRead < length)
            {
                throw new EndOfStreamException("Truncated PTY frame payload");
            }

            return (frameType, payload);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(header);
        }
    }

    /// <summary>
    /// 编码 4 字节大端窗口尺寸负载
    /// </summary>
    /// <param name="cols">列数</param>
    /// <param name="rows">行数</param>
    /// <returns>4 字节负载数组</returns>
    public static byte[] EncodeResizePayload(int cols, int rows)
    {
        var buf = new byte[4];
        var c = (ushort)Math.Clamp(cols <= 0 ? 120 : cols, 10, 1000);
        var r = (ushort)Math.Clamp(rows <= 0 ? 32 : rows, 2, 500);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(0, 2), c);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(2, 2), r);
        return buf;
    }

    /// <summary>
    /// 解码 4 字节大端窗口尺寸负载
    /// </summary>
    /// <param name="payload">帧负载</param>
    /// <returns>列宽与行数二元组</returns>
    public static (int Cols, int Rows) DecodeResizePayload(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 4)
        {
            return (120, 32);
        }

        var cols = BinaryPrimitives.ReadUInt16BigEndian(payload[..2]);
        var rows = BinaryPrimitives.ReadUInt16BigEndian(payload.Slice(2, 2));
        return (cols, rows);
    }

    /// <summary>
    /// 编码包含 PID, 窗口尺寸与从端路径的就绪帧负载
    /// </summary>
    /// <param name="pid">子进程 PID</param>
    /// <param name="cols">列宽</param>
    /// <param name="rows">行数</param>
    /// <param name="slavePath">从端设备路径</param>
    /// <returns>编码后的字节数组</returns>
    public static byte[] EncodeReadyPayload(int pid, int cols, int rows, string slavePath)
    {
        var pathBytes = Encoding.UTF8.GetBytes(slavePath);
        var buf = new byte[8 + pathBytes.Length];
        BinaryPrimitives.WriteInt32BigEndian(buf.AsSpan(0, 4), pid);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(4, 2), (ushort)Math.Clamp(cols, 10, 1000));
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(6, 2), (ushort)Math.Clamp(rows, 2, 500));
        pathBytes.CopyTo(buf.AsSpan(8));
        return buf;
    }

    /// <summary>
    /// 解码就绪帧负载
    /// </summary>
    /// <param name="payload">帧负载</param>
    /// <returns>PID, 列宽, 行数与从端路径四元组</returns>
    public static (int Pid, int Cols, int Rows, string SlavePath) DecodeReadyPayload(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 8)
        {
            throw new HostBridgeException(502, "pty_invalid_ready_frame", "Invalid PTY ready payload");
        }

        var pid = BinaryPrimitives.ReadInt32BigEndian(payload[..4]);
        var cols = BinaryPrimitives.ReadUInt16BigEndian(payload.Slice(4, 2));
        var rows = BinaryPrimitives.ReadUInt16BigEndian(payload.Slice(6, 2));
        var slavePath = payload.Length > 8 ? Encoding.UTF8.GetString(payload[8..]) : string.Empty;
        return (pid, cols, rows, slavePath);
    }

    /// <summary>
    /// 从流循环读取直至填满目标缓冲区或遇到流末尾 EOF
    /// </summary>
    /// <param name="stream">源流</param>
    /// <param name="buffer">目标内存</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>实际读取总字节数</returns>
    private static async ValueTask<int> ReadAtLeastOrEofAsync(
        Stream stream,
        Memory<byte> buffer,
        CancellationToken cancellationToken)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer[total..], cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }
}
