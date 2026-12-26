using Harbor.AppSdk;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace Harbor.Ladder.Server;

/// <summary>
/// 通过通用 HarborKernelSdkClient 宿主机执行能力调用管理员预装程序
/// </summary>
internal static class LadderProcessBridge
{
    /// <summary>
    /// 单次 WebSocket 输入分片字节上限
    /// </summary>
    private const int StdinChunkSize = 32768;

    /// <summary>
    /// 单次标准输出与标准错误缓存上限
    /// </summary>
    private const int MaxOutputBytes = 262144;

    /// <summary>
    /// 调用无需标准输入的宿主机受控命令
    /// </summary>
    /// <param name="sdk">内核 SDK 客户端</param>
    /// <param name="executable">程序绝对路径</param>
    /// <param name="arguments">独立参数数组</param>
    /// <param name="timeoutSeconds">执行超时秒数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>退出码与合并输出文本</returns>
    public static async Task<(int ExitCode, string Stdout, string Stderr)> RunCommandAsync(
        HarborKernelSdkClient sdk,
        string executable,
        string[] arguments,
        int timeoutSeconds,
        CancellationToken ct)
    {
        try
        {
            var result = await sdk.ExecHostCommandAsync(
                new HarborSdkHostExecRequest(executable, arguments, "/", timeoutSeconds, RunAsCallerUid: false),
                ct).ConfigureAwait(false);
            return (result.ExitCode, result.Stdout, result.Stderr);
        }
        catch (HarborSdkException ex)
        {
            throw new LadderException(ex.StatusCode, ex.ErrorCode, ex.Message, ex);
        }
    }

    /// <summary>
    /// 通过通用流式进程 WebSocket 通道传递标准输入并等待进程退出
    /// </summary>
    /// <param name="sdk">内核 SDK 客户端</param>
    /// <param name="executable">程序绝对路径</param>
    /// <param name="arguments">独立参数数组</param>
    /// <param name="stdinText">需通过标准输入传入的文本</param>
    /// <param name="timeoutSeconds">执行超时秒数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>退出码, 标准输出与标准错误</returns>
    public static async Task<(int ExitCode, string Stdout, string Stderr)> RunWithStdinAsync(
        HarborKernelSdkClient sdk,
        string executable,
        string[] arguments,
        string stdinText,
        int timeoutSeconds,
        CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        var token = timeoutCts.Token;

        ClientWebSocket ws;
        try
        {
            ws = await sdk.OpenProcessStreamWebSocketAsync(
                new HarborSdkHostExecRequest(executable, arguments, "/", timeoutSeconds, RunAsCallerUid: false),
                token).ConfigureAwait(false);
        }
        catch (HarborSdkException ex)
        {
            throw new LadderException(ex.StatusCode, ex.ErrorCode, ex.Message, ex);
        }
        catch (Exception ex) when (ex is WebSocketException or IOException)
        {
            throw new LadderException(502, "ladder_launch", "无法通过内核 SDK 启动控制程序", ex);
        }

        using (ws)
        {
            var json = LadderJsonContext.Default.LadderProcessFrame;
            var inputBytes = Encoding.UTF8.GetBytes(stdinText);
            for (var offset = 0; offset < inputBytes.Length; offset += StdinChunkSize)
            {
                var length = Math.Min(StdinChunkSize, inputBytes.Length - offset);
                var frame = new LadderProcessFrame("stdin", Convert.ToBase64String(inputBytes, offset, length), IsBase64: true);
                var bytes = JsonSerializer.SerializeToUtf8Bytes(frame, json);
                await ws.SendAsync(bytes, WebSocketMessageType.Text, true, token).ConfigureAwait(false);
            }

            var eofBytes = JsonSerializer.SerializeToUtf8Bytes(new LadderProcessFrame("eof"), json);
            await ws.SendAsync(eofBytes, WebSocketMessageType.Text, true, token).ConfigureAwait(false);

            using var stdout = new MemoryStream();
            using var stderr = new MemoryStream();
            var exitCode = -1;
            var buffer = new byte[16384];
            using var message = new MemoryStream();

            while (ws.State == WebSocketState.Open)
            {
                message.SetLength(0);
                WebSocketReceiveResult received;
                do
                {
                    received = await ws.ReceiveAsync(buffer, token).ConfigureAwait(false);
                    if (received.MessageType == WebSocketMessageType.Close)
                    {
                        break;
                    }

                    if (received.Count > 0)
                    {
                        message.Write(buffer, 0, received.Count);
                    }
                }
                while (!received.EndOfMessage);

                if (received.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }

                var frame = JsonSerializer.Deserialize(message.ToArray(), json);
                if (frame is null)
                {
                    continue;
                }

                if (frame.Kind == "stdout" && frame.Data is not null)
                {
                    AppendBounded(stdout, frame.Data, frame.IsBase64);
                }
                else if (frame.Kind == "stderr" && frame.Data is not null)
                {
                    AppendBounded(stderr, frame.Data, frame.IsBase64);
                }
                else if (frame.Kind == "exit")
                {
                    exitCode = frame.ExitCode ?? -1;
                    break;
                }
            }

            if (ws.State == WebSocketState.Open)
            {
                await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None)
                    .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }

            return (exitCode, Encoding.UTF8.GetString(stdout.ToArray()), Encoding.UTF8.GetString(stderr.ToArray()));
        }
    }

    /// <summary>
    /// 在容量上限内追加文本或 Base64 编码的输出负载
    /// </summary>
    /// <param name="target">目标输出缓冲区</param>
    /// <param name="data">帧载荷文本</param>
    /// <param name="isBase64">是否采用 Base64 编码</param>
    private static void AppendBounded(MemoryStream target, string data, bool isBase64)
    {
        var remaining = MaxOutputBytes - (int)target.Length;
        if (remaining <= 0)
        {
            return;
        }

        byte[] bytes;
        if (isBase64)
        {
            try
            {
                bytes = Convert.FromBase64String(data);
            }
            catch (FormatException)
            {
                return;
            }
        }
        else
        {
            bytes = Encoding.UTF8.GetBytes(data);
        }

        target.Write(bytes, 0, Math.Min(remaining, bytes.Length));
    }
}
