using System.Net.Sockets;
using System.Text;

namespace MistyBerry.McpBridge;

/// <summary>
/// 在洁净室沙箱内将标准输入输出 JSON-RPC 2.0 行帧透明转发至单轮受限 Unix 套接字
/// </summary>
internal static class Program
{
    /// <summary>
    /// 限制单条 JSON-RPC 消息帧的 UTF-8 最大字节数 (256 KiB)
    /// </summary>
    private const int MaxFrameBytes = 262144;

    /// <summary>
    /// 解析 --socket 参数并建立双向无凭据 JSON-RPC 行帧转发循环
    /// </summary>
    /// <param name="args">命令行参数</param>
    /// <returns>正常 EOF 返回 0, 参数或连接错误返回非零状态码</returns>
    public static async Task<int> Main(string[] args)
    {
        var socketPath = ParseSocketPath(args);
        if (string.IsNullOrWhiteSpace(socketPath))
        {
            await Console.Error.WriteLineAsync("Usage: mistyberry-mcp-bridge --socket <unix-socket-path>").ConfigureAwait(false);
            return 2;
        }

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cts.Cancel();
        };

        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is SocketException or IOException or OperationCanceledException)
        {
            await Console.Error.WriteLineAsync("Unable to connect to MCP bridge socket").ConfigureAwait(false);
            return 1;
        }

        await using var socketStream = new NetworkStream(socket, ownsSocket: false);
        using var stdin = Console.OpenStandardInput();
        using var stdout = Console.OpenStandardOutput();

        var stdinToSocket = PumpLinesAsync(stdin, socketStream, cts.Token);
        var socketToStdout = PumpLinesAsync(socketStream, stdout, cts.Token);

        var finished = await Task.WhenAny(stdinToSocket, socketToStdout).ConfigureAwait(false);
        try
        {
            socket.Shutdown(SocketShutdown.Both);
        }
        catch (SocketException)
        {
            // 对端已关闭套接字时忽略 shutdown 异常
        }

        await cts.CancelAsync().ConfigureAwait(false);
        await Task.WhenAll(
            stdinToSocket.ContinueWith(_ => { }, TaskScheduler.Default),
            socketToStdout.ContinueWith(_ => { }, TaskScheduler.Default)).ConfigureAwait(false);

        if (finished.IsFaulted && finished.Exception?.InnerException is InvalidDataException)
        {
            await Console.Error.WriteLineAsync("MCP bridge frame exceeded maximum size").ConfigureAwait(false);
            return 3;
        }

        return 0;
    }

    /// <summary>
    /// 从命令行参数中提取 --socket 指定的 Unix 套接字路径
    /// </summary>
    /// <param name="args">命令行参数集合</param>
    /// <returns>套接字路径或空值</returns>
    private static string? ParseSocketPath(string[] args)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--socket", StringComparison.Ordinal))
            {
                return args[i + 1];
            }
        }

        return null;
    }

    /// <summary>
    /// 逐行转发有长度上限的 UTF-8 帧, 遇到超长帧立即中止防止内存膨胀
    /// </summary>
    /// <param name="source">输入流</param>
    /// <param name="destination">输出流</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>转发完成任务</returns>
    private static async Task PumpLinesAsync(Stream source, Stream destination, CancellationToken ct)
    {
        using var reader = new StreamReader(source, new UTF8Encoding(false, false), detectEncodingFromByteOrderMarks: false, bufferSize: 16384, leaveOpen: true);
        var buffer = new char[4096];
        var line = new StringBuilder(512);
        while (!ct.IsCancellationRequested)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false);
            if (read == 0)
            {
                if (line.Length > 0)
                {
                    await WriteFrameAsync(destination, line.ToString(), ct).ConfigureAwait(false);
                    line.Clear();
                }

                break;
            }

            for (var i = 0; i < read; i++)
            {
                var ch = buffer[i];
                if (ch == '\n')
                {
                    if (line.Length > 0)
                    {
                        if (line[^1] == '\r')
                        {
                            line.Length -= 1;
                        }

                        if (line.Length > 0)
                        {
                            await WriteFrameAsync(destination, line.ToString(), ct).ConfigureAwait(false);
                        }

                        line.Clear();
                    }
                }
                else
                {
                    line.Append(ch);
                    if (line.Length > MaxFrameBytes)
                    {
                        throw new InvalidDataException("Frame exceeds maximum size");
                    }
                }
            }
        }
    }

    /// <summary>
    /// 校验 UTF-8 字节上限并将单行 JSON-RPC 帧刷入目标流
    /// </summary>
    /// <param name="destination">目标输出流</param>
    /// <param name="text">不含换行符的单帧文本</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>写入与刷盘任务</returns>
    private static async Task WriteFrameAsync(Stream destination, string text, CancellationToken ct)
    {
        var byteCount = Encoding.UTF8.GetByteCount(text);
        if (byteCount > MaxFrameBytes)
        {
            throw new InvalidDataException("Frame exceeds maximum size");
        }

        var payload = new byte[byteCount + 1];
        Encoding.UTF8.GetBytes(text, payload);
        payload[^1] = (byte)'\n';
        await destination.WriteAsync(payload, ct).ConfigureAwait(false);
        await destination.FlushAsync(ct).ConfigureAwait(false);
    }
}
