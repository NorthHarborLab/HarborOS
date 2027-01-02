using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 每条已鉴权的同屏连接独占一个只发送视频的协商状态, 画面输入从不等待编码
/// </summary>
/// <param name="post">原连接的有界发送队列</param>
/// <param name="desktop">可选的受控桌面连接, 直接发送已编码的视频而不经过二次压缩</param>
internal sealed class VideoRelay(Action<WebSocketMessageType, byte[]> post, SelkiesStream? desktop = null)
{
    /// <summary>
    /// 单个应用进程最多同时承载两路媒体, 超出容量保持图片通道
    /// </summary>
    private static readonly SemaphoreSlim Slots = new(2, 2);

    /// <summary>
    /// 串行化接收循环, 图片广播与媒体退出
    /// </summary>
    private readonly Lock _sync = new();

    /// <summary>
    /// 当前尝试的独立取消源, 退出时立即关闭子进程
    /// </summary>
    private CancellationTokenSource? _stop;

    /// <summary>
    /// 单次握手应答, 不包含远程候选地址或原始会话描述
    /// </summary>
    private TaskCompletionSource<string>? _answer;

    /// <summary>
    /// 只保留一张待编码图像
    /// </summary>
    private Channel<byte[]>? _frames;

    /// <summary>
    /// 浏览器已确认第一张视频画面可见时才暂停发送图片
    /// </summary>
    private volatile bool _playing;

    /// <summary>
    /// 只对已检测到持续运动的会话分配媒体资源
    /// </summary>
    private bool _motion;

    /// <summary>
    /// 恢复图片时立即重发的最新画面
    /// </summary>
    private byte[]? _last;

    /// <summary>
    /// 限制同一连接重复启动编码进程的频率
    /// </summary>
    private long _nextStart;

    /// <summary>
    /// 当前子进程及管道的退出任务
    /// </summary>
    private Task _worker = Task.CompletedTask;

    /// <summary>
    /// 连接结束后禁止再次协商
    /// </summary>
    private bool _closed;

    /// <summary>
    /// 尝试将最新 JPEG 交给媒体管道, 未成功切换时仍走原有连接
    /// </summary>
    /// <param name="frame">只读图像字节</param>
    /// <param name="motion">远程采集是否处于运动模式</param>
    /// <returns>已收到视频首帧确认且可以跳过图片发送时为真</returns>
    public bool Push(byte[] frame, bool motion)
    {
        lock (_sync)
        {
            _motion = motion;
            if (_frames is null)
            {
                return false;
            }
            _last = frame;
            if (!motion)
            {
                // 不让上一段视频遮住新页面, 包括恢复原始分辨率时的静帧。
                _ = _stop?.CancelAsync();
                return _playing;
            }
            _frames.Writer.TryWrite(frame);
            return _playing;
        }
    }

    /// <summary>
    /// 桌面直通时按顺序提交完整访问单元, 积压时终止尝试以免跳过参考帧
    /// </summary>
    /// <param name="frame">已校验的 Selkies 协议帧</param>
    /// <returns>此帧由媒体进程处理时为真</returns>
    public bool PushDesktop(byte[] frame)
    {
        if (desktop is null || frame.Length <= 12 || frame[0] != 4)
        {
            return false;
        }
        lock (_sync)
        {
            if (_frames is null)
            {
                return false;
            }
            if (!_frames.Writer.TryWrite(frame))
            {
                _ = _stop?.CancelAsync();
            }
            return true;
        }
    }

    /// <summary>
    /// 接受绑定本连接的媒体指令, 不将应答凭据传入网页或输入日志
    /// </summary>
    /// <param name="msg">经网关鉴权的同屏消息</param>
    public void Signal(BrowserWsClientMessageDto msg)
    {
        lock (_sync)
        {
            if (_closed)
            {
                return;
            }
            switch (msg.Type)
            {
                case "rtc-start" when _stop is null:
                    if ((desktop is null && !_motion) || Environment.TickCount64 < _nextStart || !Slots.Wait(0))
                    {
                        post(WebSocketMessageType.Text, "{\"type\":\"rtc-end\"}"u8.ToArray());
                        return;
                    }
                    _nextStart = Environment.TickCount64 + 5000;
                    _stop = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                    _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    _frames = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(desktop is null ? 1 : 4)
                    {
                        SingleReader = true,
                        FullMode = desktop is null ? BoundedChannelFullMode.DropOldest : BoundedChannelFullMode.Wait,
                    });
                    var local = IPAddress.TryParse(msg.Text, out var ip) ? ip.ToString() : "";
                    _worker = Task.Run(() => RunAsync(local, _answer.Task, _frames.Reader, _stop));
                    break;
                case "rtc-answer" when msg.Text is { Length: > 0 and <= 640 } line && !line.Any(char.IsControl):
                    _answer?.TrySetResult(line);
                    break;
                case "rtc-ready" when _answer?.Task.IsCompletedSuccessfully == true:
                    _playing = true;
                    break;
                case "rtc-stop" or "viewport":
                    _stop?.Cancel();
                    break;
            }
        }
    }

    /// <summary>
    /// 会话断开时终止媒体及其子进程, 多次调用等待同一清理任务
    /// </summary>
    /// <returns>所有编码任务结束的信号</returns>
    public Task CloseAsync()
    {
        lock (_sync)
        {
            _closed = true;
            _stop?.Cancel();
            return _worker;
        }
    }

    /// <summary>
    /// 使用包内固定程序和最小环境, 不向编码器继承应用令牌或代理配置
    /// </summary>
    /// <param name="local">仅供选择本机网卡的地址字面量</param>
    /// <param name="answer">桌面返回的握手参数</param>
    /// <param name="frames">独立截图或有序桌面视频的有界输入队列</param>
    /// <param name="stop">本次握手和编码的生命周期</param>
    /// <returns>断开或回退到图片的任务</returns>
    private async Task RunAsync(string local, Task<string> answer, ChannelReader<byte[]> frames, CancellationTokenSource stop)
    {
        try
        {
            var ct = stop.Token;
            var path = Path.Combine(AppContext.BaseDirectory, "mistyberry-browser-media");
            if (OperatingSystem.IsLinux() && File.Exists(path))
            {
                var mode = File.GetUnixFileMode(path);
                if (!mode.HasFlag(UnixFileMode.UserExecute))
                {
                    File.SetUnixFileMode(path, mode | UnixFileMode.UserExecute);
                }
            }
            var start = new ProcessStartInfo(path)
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                ArgumentList = { local },
            };
            if (desktop is not null)
            {
                start.ArgumentList.Add("desktop");
            }
            start.Environment.Clear();
            start.Environment["PATH"] = "/usr/bin:/bin";
            start.Environment["GOMAXPROCS"] = "2";
            using var process = Process.Start(start) ?? throw new IOException();
            using var registration = ct.Register(() =>
            {
                try
                {
                    process.Kill();
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // 子进程可能已随网络断开退出。
                }
            });
            try
            {
                var offer = await process.StandardOutput.ReadLineAsync(ct);
                if (offer is null || offer.Length > 16384)
                {
                    return;
                }
                post(WebSocketMessageType.Text, Encoding.UTF8.GetBytes(offer));
                var input = process.StandardInput.BaseStream;
                var line = await answer.WaitAsync(ct);
                await input.WriteAsync(Encoding.ASCII.GetBytes(line + "\n"), ct);
                if (desktop is not null)
                {
                    if (await process.StandardOutput.ReadLineAsync(ct) != "ready")
                    {
                        return;
                    }
                    try
                    {
                        await desktop.InputAsync(new("desktop-video", Text: "h264"), ct);
                        var feedback = RelayFeedbackAsync(process.StandardOutput, desktop, ct);
                        var video = RelayFramesAsync(input, frames, stop);
                        await Task.WhenAny(feedback, video);
                        await stop.CancelAsync();
                        await Task.WhenAll(feedback, video);
                    }
                    finally
                    {
                        using var reset = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                        await desktop.InputAsync(new("desktop-video", Text: "jpeg"), reset.Token);
                    }
                    return;
                }
                await foreach (var frame in frames.ReadAllAsync(ct))
                {
                    await input.WriteAsync(frame, ct);
                    if (_playing)
                    {
                        stop.CancelAfter(TimeSpan.FromMilliseconds(1200));
                    }
                }
            }
            finally
            {
                stop.Cancel();
                await process.WaitForExitAsync();
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or InvalidOperationException
            or WebSocketException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            // 可选媒体路径失败时保留同屏连接及所有输入通道。
        }
        finally
        {
            lock (_sync)
            {
                _playing = false;
                _answer = null;
                _frames = null;
                _stop = null;
                stop.Dispose();
                Slots.Release();
                if (!_closed)
                {
                    post(WebSocketMessageType.Text, "{\"type\":\"rtc-end\"}"u8.ToArray());
                    if (_last is not null)
                    {
                        post(WebSocketMessageType.Binary, _last);
                    }
                }
                _last = null;
            }
        }
    }

    /// <summary>
    /// 将媒体进程归并的丢包反馈映射到固定关键帧请求
    /// </summary>
    /// <param name="output">仅含本地媒体进程事件的管道</param>
    /// <param name="stream">当前观看者的私有桌面连接</param>
    /// <param name="ct">媒体连接终止信号</param>
    /// <returns>进程退出或连接关闭时结束的任务</returns>
    private static async Task RelayFeedbackAsync(StreamReader output, SelkiesStream stream, CancellationToken ct)
    {
        while (await output.ReadLineAsync(ct) == "key")
        {
            await stream.RefreshAsync(ct);
        }
    }

    /// <summary>
    /// 用帧头的末尾四字节记录负载长度, 不复制桌面画面, 空闲时释放视频名额
    /// </summary>
    /// <param name="input">媒体进程的标准输入</param>
    /// <param name="frames">当前连接独占的桌面帧</param>
    /// <param name="stop">握手与空闲期限</param>
    /// <returns>写入结束任务</returns>
    private async Task RelayFramesAsync(Stream input, ChannelReader<byte[]> frames, CancellationTokenSource stop)
    {
        await foreach (var frame in frames.ReadAllAsync(stop.Token))
        {
            BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(8), frame.Length - 12);
            await input.WriteAsync(frame.AsMemory(8), stop.Token);
            if (_playing)
            {
                stop.CancelAfter(TimeSpan.FromSeconds(6));
            }
        }
    }
}
