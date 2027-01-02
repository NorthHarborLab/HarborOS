using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Net.WebSockets;
using System.Text;

namespace MistyBerry.Code.Server;

/// <summary>
/// 在文本 WebSocket 和标准流之间按字节转发协议消息
/// </summary>
internal static class StdioJsonRpcRelay
{
    /// <summary>
    /// 单条消息允许的最大字节数
    /// </summary>
    private const int MaxMessageBytes = 16 * 1024 * 1024;

    /// <summary>
    /// 单行协议头允许的最大字节数
    /// </summary>
    private const int MaxHeaderBytes = 8192;

    /// <summary>
    /// 启动语言服务或调试适配器并在任一方向断开时清理子进程
    /// </summary>
    /// <param name="webSocket">已接受的客户端连接</param>
    /// <param name="binaryPath">可执行文件路径</param>
    /// <param name="arguments">独立启动参数</param>
    /// <param name="workingDirectory">进程工作目录</param>
    /// <param name="extraEnv">附加环境变量</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步操作任务</returns>
    internal static async Task RunAsync(WebSocket webSocket, string binaryPath, IReadOnlyList<string> arguments,
        string workingDirectory, IReadOnlyDictionary<string, string>? extraEnv, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(binaryPath, arguments)
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        HostProcessRunner.ApplyToolchainEnvironment(start, extraEnv);
        using (var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            using (var process = Process.Start(start) ?? throw new InvalidOperationException("RELAY_START_FAILED"))
            {
                using (var input = new BufferedStream(process.StandardOutput.BaseStream))
                {
                    var receive = WriteFramesAsync(webSocket, process.StandardInput.BaseStream, lifetime.Token);
                    var send = ReadFramesAsync(input, webSocket, lifetime.Token);
                    var drain = process.StandardError.BaseStream.CopyToAsync(Stream.Null, lifetime.Token);
                    try
                    {
                        await await Task.WhenAny(receive, send);
                    }
                    finally
                    {
                        HostProcessRunner.TerminateProcessTree(process);
                        lifetime.Cancel();
                        await Task.WhenAll(receive, send, drain).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                    }
                }
            }
        }
    }

    /// <summary>
    /// 合并分片并限制累计消息长度
    /// </summary>
    /// <param name="socket">通信连接</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完整文本消息或表示关闭的空引用</returns>
    internal static async Task<ReadOnlyMemory<byte>?> ReceiveAsync(WebSocket socket, CancellationToken ct)
    {
        var buffer = new ArrayBufferWriter<byte>(4096);
        while (true)
        {
            var memory = buffer.GetMemory(1);
            var part = await socket.ReceiveAsync(memory, ct);
            if (part.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }
            if (part.MessageType != WebSocketMessageType.Text || buffer.WrittenCount + part.Count > MaxMessageBytes)
            {
                throw new InvalidDataException("INVALID_WEBSOCKET_MESSAGE");
            }
            buffer.Advance(part.Count);
            if (part.EndOfMessage)
            {
                return buffer.WrittenMemory;
            }
        }
    }

    /// <summary>
    /// 为客户端消息添加标准输入帧头
    /// </summary>
    /// <param name="webSocket">已接受的客户端连接</param>
    /// <param name="output">输出流</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步操作任务</returns>
    private static async Task WriteFramesAsync(WebSocket webSocket, Stream output, CancellationToken ct)
    {
        while (await ReceiveAsync(webSocket, ct) is { } message)
        {
            var header = Encoding.ASCII.GetBytes($"Content-Length: {message.Length}\r\n\r\n");
            await output.WriteAsync(header, ct);
            await output.WriteAsync(message, ct);
            await output.FlushAsync(ct);
        }
    }

    /// <summary>
    /// 读取有界协议头并精确转发指定字节数的消息体
    /// </summary>
    /// <param name="input">输入流</param>
    /// <param name="webSocket">已接受的客户端连接</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步操作任务</returns>
    private static async Task ReadFramesAsync(Stream input, WebSocket webSocket, CancellationToken ct)
    {
        var header = new byte[MaxHeaderBytes + 2];
        while (true)
        {
            var length = -1;
            var count = 0;
            while (true)
            {
                if (count == header.Length)
                {
                    throw new InvalidDataException("HEADER_TOO_LONG");
                }
                if (await input.ReadAsync(header.AsMemory(count, 1), ct) == 0)
                {
                    if (count == 0 && length < 0)
                    {
                        return;
                    }
                    throw new EndOfStreamException();
                }
                if (header[count++] != '\n')
                {
                    continue;
                }
                if (count < 2 || header[count - 2] != '\r')
                {
                    throw new InvalidDataException("INVALID_HEADER");
                }
                if (count == 2)
                {
                    break;
                }
                var line = Encoding.ASCII.GetString(header, 0, count - 2);
                count = 0;
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                {
                    if (length >= 0 || !int.TryParse(line.AsSpan(15).Trim(), NumberStyles.None,
                        CultureInfo.InvariantCulture, out length) || length > MaxMessageBytes)
                    {
                        throw new InvalidDataException("INVALID_CONTENT_LENGTH");
                    }
                }
            }
            if (length < 0)
            {
                throw new InvalidDataException("MISSING_CONTENT_LENGTH");
            }
            var message = new byte[length];
            await input.ReadExactlyAsync(message, ct);
            await webSocket.SendAsync(message.AsMemory(), WebSocketMessageType.Text, true, ct);
        }
    }
}
