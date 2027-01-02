using System.Buffers.Binary;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 连接单个观看者的私有 Selkies 2.3.2 通道, 仅允许桌面图像, 按需输出的声音, 显式键鼠输入和单次文本传递
/// </summary>
/// <param name="resized">上游已应用的实际分辨率通知</param>
internal sealed class SelkiesStream(Action<int, int>? resized = null) : IDisposable
{
    /// <summary>
    /// 同一条设置消息中的宽高必须成对更新, 包括编码器切换时
    /// </summary>
    private volatile string _dimensions = "";

    /// <summary>
    /// 当前观看窗口最近一次同步的最大化状态
    /// </summary>
    internal bool? Maximized { get; set; }

    /// <summary>
    /// 每次更新设置均保留最新的目标尺寸
    /// </summary>
    /// <param name="width">目标屏幕宽度</param>
    /// <param name="height">目标屏幕高度</param>
    private void SetDimensions(int width, int height) =>
        _dimensions = $"\"initialClientWidth\":{width},\"initialClientHeight\":{height}";

    /// <summary>
    /// 仅在会话桥接目录上升级的 WebSocket
    /// </summary>
    private readonly ClientWebSocket _socket = new();

    /// <summary>
    /// 串行发送输入和流量确认, 避免并发写入破坏帧边界
    /// </summary>
    private readonly SemaphoreSlim _write = new(1, 1);

    /// <summary>
    /// 限制观看者切换码率的频率, 避免重复重置上游编码器
    /// </summary>
    private long _nextRate;

    /// <summary>
    /// 仅允许主动开启声音的当前观看者接收会话音频
    /// </summary>
    private volatile bool _audio;

    /// <summary>
    /// 本连接的文本传递状态, 不跨观看者共享请求或内容
    /// </summary>
    private readonly SelkiesClipboard _clipboard = new();

    /// <summary>
    /// 本连接已经发送给原生浏览器的控制键状态, 菜单粘贴时临时补齐
    /// </summary>
    private bool _control;

    /// <summary>
    /// 当前连接按下的鼠标按钮掩码, 拖动时保留
    /// </summary>
    private int _buttons;

    /// <summary>
    /// 仅连接会话专属套接字并请求桌面图像, 不转发外部 Cookie 或自定义帧
    /// </summary>
    /// <param name="bridge">内核准备的私有目录</param>
    /// <param name="width">启动屏幕宽度</param>
    /// <param name="height">启动屏幕高度</param>
    /// <param name="ct">断开或超时信号</param>
    /// <returns>完成协议握手和初始设置的任务</returns>
    internal async Task ConnectAsync(string bridge, int width, int height, CancellationToken ct)
    {
        using var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseCookies = false, UseProxy = false,
            ConnectCallback = async (_, token) =>
            {
                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try
                {
                    await socket.ConnectAsync(new UnixDomainSocketEndPoint(Path.Combine(bridge, "selkies.sock")), token);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            },
        };
        using var http = new HttpMessageInvoker(handler, disposeHandler: false);
        _socket.Options.AddSubProtocol("selkies");
        _socket.Options.SetRequestHeader("Origin", "http://localhost");
        await _socket.ConnectAsync(new Uri("ws://localhost/api/websockets"), http, ct);
        SetDimensions(width, height);
        await SendAsync($$"""SETTINGS,{"tabId":"mistyberry",{{_dimensions}},"encoder":"jpeg","framerate":30,"jpeg_quality":74,"rate_control_mode":"cbr","video_bitrate":4500}""", ct);
    }

    /// <summary>
    /// 校验二进制帧头并按到达顺序交付 JPEG 分条或 H.264 视频, 不向桌面透传控制台消息
    /// </summary>
    /// <param name="write">具有背压的已认证下游写入</param>
    /// <param name="ct">同屏连接结束信号</param>
    /// <param name="notify">仅向当前观看者投递显式文本结果, 缺省时不投递</param>
    /// <returns>读取至上游关闭或下游取消的任务</returns>
    internal async Task PumpAsync(Func<byte[], CancellationToken, Task> write, CancellationToken ct,
        Action<BrowserDesktopGestureDto>? notify = null)
    {
        var buffer = new byte[2 * 1024 * 1024];
        while (_socket.State == WebSocketState.Open)
        {
            var length = 0;
            ValueWebSocketReceiveResult result;
            do
            {
                if (length == buffer.Length)
                {
                    throw new InvalidDataException("selkies_frame_size");
                }
                result = await _socket.ReceiveAsync(buffer.AsMemory(length), ct);
                length += result.Count;
            }
            while (!result.EndOfMessage);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return;
            }
            if (result.MessageType == WebSocketMessageType.Text)
            {
                if (buffer.AsSpan(0, length).SequenceEqual("ping"u8))
                {
                    await SendAsync("pong", ct);
                }
                else if (length is > 0 and <= 1024 && buffer[0] == '{' && resized is not null)
                {
                    ReadResolution(buffer.AsMemory(0, length));
                }
                else if (notify is not null && buffer.AsSpan(0, length).StartsWith("clipboard"u8) &&
                    _clipboard.Receive(buffer.AsSpan(0, length)) is { } resultMessage)
                {
                    notify(resultMessage);
                }
                else if (_audio && buffer.AsSpan(0, length).SequenceEqual("AUDIO_STARTED"u8))
                {
                    await write([1, 0], ct);
                }
                continue;
            }
            // 未协商 RED, 仅接受单个 Opus 包, 最高位表示静音前的尾帧
            if (_audio && length is > 2 and <= 1277 && buffer[0] == 1 && (buffer[1] & 127) == 0)
            {
                await write(buffer[..length], ct);
                continue;
            }
            if ((length >= 8 && buffer[0] == 3 && buffer[6] == 0xff && buffer[7] == 0xd8) ||
                (length > 12 && buffer[0] == 4 && buffer[1] >> 4 == 1))
            {
                await write(buffer[..length], ct);
                var id = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(2));
                await SendAsync($"CLIENT_FRAME_ACK {id}", ct);
            }
        }
    }

    /// <summary>
    /// 仅为已建立的桌面视频流请求新的独立画面
    /// </summary>
    /// <param name="ct">视频通道终止信号</param>
    /// <returns>发送请求的任务</returns>
    internal Task RefreshAsync(CancellationToken ct) => SendAsync("REQUEST_KEYFRAME", ct);

    /// <summary>
    /// 在会话接管锁内把已验证的输入转换成 Selkies 文本协议
    /// </summary>
    /// <param name="msg">标准浏览器键鼠或输入法事件</param>
    /// <param name="ct">观看者断开信号</param>
    /// <returns>输入发送任务, 未识别的键不下发</returns>
    internal async Task InputAsync(BrowserWsClientMessageDto msg, CancellationToken ct)
    {
        if (msg.Type == "viewport")
        {
            var width = Math.Clamp(msg.Width & ~1, 640, 2560);
            var height = Math.Clamp(msg.Height & ~1, 480, 1440);
            SetDimensions(width, height);
            await SendAsync($"r,{width}x{height}", ct);
        }
        else if (msg.Type == "desktop-audio" && msg.Text is "on" or "off")
        {
            var enabled = msg.Text == "on";
            if (_audio != enabled)
            {
                _audio = enabled;
                await SendAsync(enabled ? "START_AUDIO" : "STOP_AUDIO", ct);
            }
        }
        else if (msg.Type == "desktop-video" && msg.Text is "jpeg" or "h264")
        {
            var encoder = msg.Text == "h264" ? "h264enc" : "jpeg";
            await SendAsync($$"""SETTINGS,{"tabId":"mistyberry",{{_dimensions}},"encoder":"{{encoder}}","video_bitrate":4500,"framerate":30,"picked":["encoder","video_bitrate","framerate"]}""", ct);
        }
        else if (msg.Type == "desktop-rate" && msg.Text is "low" or "normal" && Environment.TickCount64 >= _nextRate)
        {
            _nextRate = Environment.TickCount64 + 1000;
            var low = msg.Text == "low";
            await SendAsync($$"""SETTINGS,{"tabId":"mistyberry",{{_dimensions}},"video_bitrate":{{(low ? 2200 : 4500)}},"framerate":{{(low ? 20 : 30)}},"picked":["video_bitrate","framerate"]}""", ct);
        }
        else if (msg is { Type: "desktop-address", Gesture: > 0, Text: "copy" })
        {
            // 仅由用户触发地址栏复制, 只接收本次快捷键带来的单个纯文本变化
            await ChordAsync(108, ct);
            await Task.Delay(40, ct);
            _clipboard.Begin(msg.Gesture);
            await ChordAsync(99, ct);
            await TapAsync(65307, ct);
        }
        else if (msg is { Type: "desktop-history", Text: "back" or "forward" })
        {
            await SendAsync("kd,65513", ct);
            await TapAsync(msg.Text == "back" ? 0xff51 : 0xff53, ct);
            await SendAsync("ku,65513", ct);
        }
        else if (msg.Type == "desktop-open")
        {
            // 在独立新标签的地址栏打开用户选择的书签, 不覆盖当前页面输入
            if (msg.Text != "about:blank" && (!IpSecurityGuard.TryValidateHttpUrl(msg.Text, out _) ||
                msg.Text is null || msg.Text.Any(char.IsControl) || Encoding.UTF8.GetByteCount(msg.Text) > SelkiesClipboard.TextLimit))
            {
                throw new JsonException();
            }
            await ChordAsync(116, ct);
            if (msg.Text != "about:blank")
            {
                await Task.Delay(100, ct);
                await ChordAsync(108, ct);
                await InputAsync(new("desktop-paste", Text: msg.Text), ct);
                await TapAsync(65293, ct);
            }
        }
        else if (msg.Type == "desktop-paste")
        {
            _clipboard.Begin(0);
            if (string.IsNullOrEmpty(msg.Text) || msg.Text.Contains('\0') ||
                Encoding.UTF8.GetByteCount(msg.Text) > SelkiesClipboard.TextLimit)
            {
                throw new JsonException();
            }
            // 先写入本次明确粘贴的纯文本, 再让原生地址栏或网页处理唯一一次快捷键
            await SendAsync("cw," + Convert.ToBase64String(Encoding.UTF8.GetBytes(msg.Text)), ct);
            await ChordAsync(118, ct);
        }
        else if (msg.Type == "ime" && !string.IsNullOrEmpty(msg.Text))
        {
            await SendAsync("co,end," + msg.Text, ct);
        }
        else if (msg.Type == "key" && msg.EventType is "keyDown" or "keyUp" && KeySym(msg.Key) is int key)
        {
            if (key == 0xffe3)
            {
                _control = msg.EventType == "keyDown";
            }
            if (_control && msg is { EventType: "keyDown", Key: "c" or "x", Modifiers: 2, Gesture: > 0 })
            {
                _clipboard.Begin(msg.Gesture);
            }
            await SendAsync((msg.EventType == "keyDown" ? "kd," : "ku,") + key, ct);
        }
        else if (msg.Type == "mouse" && msg.EventType is "mousePressed" or "mouseReleased" or "mouseMoved" or "mouseWheel")
        {
            var button = msg.Button switch { "left" => 1, "middle" => 2, "right" => 4, _ => 0 };
            _buttons = msg.EventType switch
            {
                "mousePressed" => _buttons | button,
                "mouseReleased" => _buttons & ~button,
                _ => _buttons,
            };
            var point = $"m,{(int)msg.X},{(int)msg.Y},";
            if (msg.EventType == "mouseWheel")
            {
                var vertical = Math.Abs(msg.DeltaY) >= Math.Abs(msg.DeltaX);
                var delta = vertical ? msg.DeltaY : msg.DeltaX;
                var bit = vertical ? (delta > 0 ? 8 : 16) : (delta > 0 ? 128 : 64);
                var count = Math.Clamp((int)Math.Round(Math.Abs(delta) / 100), 1, 32);
                await SendAsync($"{point}{_buttons | bit},{count}", ct);
            }
            await SendAsync($"{point}{_buttons},0", ct);
        }
    }

    /// <summary>
    /// 只接受主显示器已确认的尺寸, 不转发上游任意文本或预测尚未完成的调整
    /// </summary>
    /// <param name="message">有长度限制的上游控制帧</param>
    private void ReadResolution(ReadOnlyMemory<byte> message)
    {
        try
        {
            using var document = JsonDocument.Parse(message);
            var frame = document.RootElement;
            if (frame.TryGetProperty("type", out var type) && type.ToString() == "stream_resolution" &&
                frame.TryGetProperty("displayId", out var display) && display.ToString() == "primary" &&
                frame.TryGetProperty("width", out var w) && w.ValueKind == JsonValueKind.Number && w.TryGetInt32(out var width) &&
                frame.TryGetProperty("height", out var h) && h.ValueKind == JsonValueKind.Number && h.TryGetInt32(out var height) &&
                width is >= 640 and <= 2560 && height is >= 480 and <= 1440)
            {
                resized?.Invoke(width, height);
            }
        }
        catch (JsonException)
        {
            // 非分辨率消息不参与会话更新
        }
    }

    /// <summary>
    /// 发送单个 X11 按键, 确保在同一输入队列中释放
    /// </summary>
    /// <param name="key">受信任的内部键值</param>
    /// <param name="ct">观看连接取消令牌</param>
    /// <returns>按下与释放任务</returns>
    private async Task TapAsync(int key, CancellationToken ct)
    {
        await SendAsync($"kd,{key}", ct);
        await SendAsync($"ku,{key}", ct);
    }

    /// <summary>
    /// 使用 Chrome 原生组合键, 保留用户已经按下的控制键
    /// </summary>
    /// <param name="key">组合键的字母键值</param>
    /// <param name="ct">观看连接取消令牌</param>
    /// <returns>完整组合键发送任务</returns>
    private async Task ChordAsync(int key, CancellationToken ct)
    {
        if (!_control)
        {
            await SendAsync("kd,65507", ct);
        }
        await TapAsync(key, ct);
        if (!_control)
        {
            await SendAsync("ku,65507", ct);
        }
    }

    /// <summary>
    /// 将浏览器键名映射到 X11 键值, 忽略无法识别的本地系统键
    /// </summary>
    /// <param name="key">浏览器 KeyboardEvent.key</param>
    /// <returns>可识别时为 X11 键值</returns>
    internal static int? KeySym(string? key) => key switch
    {
        "Backspace" => 0xff08, "Tab" => 0xff09, "Enter" => 0xff0d, "Escape" => 0xff1b,
        "Home" => 0xff50, "ArrowLeft" => 0xff51, "ArrowUp" => 0xff52, "ArrowRight" => 0xff53,
        "ArrowDown" => 0xff54, "PageUp" => 0xff55, "PageDown" => 0xff56, "End" => 0xff57,
        "Insert" => 0xff63, "Delete" => 0xffff, "Shift" => 0xffe1, "Control" => 0xffe3,
        "CapsLock" => 0xffe5, "Alt" => 0xffe9, "Meta" => 0xffeb,
        { Length: 1 } when key[0] >= 32 => key[0] < 256 ? key[0] : 0x1000000 | key[0],
        ['F', ..] when int.TryParse(key.AsSpan(1), out var n) && n is >= 1 and <= 12 => 0xffbd + n,
        _ => null,
    };

    /// <summary>
    /// 每条命令独立成帧, 不允许剪贴板或界面文本构造第二条命令
    /// </summary>
    /// <param name="text">服务端拼装的命令</param>
    /// <param name="ct">连接取消信号</param>
    /// <returns>单次写入完成任务</returns>
    private async Task SendAsync(string text, CancellationToken ct)
    {
        await _write.WaitAsync(ct);
        try
        {
            await _socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, ct);
        }
        finally
        {
            _write.Release();
        }
    }

    /// <summary>
    /// 关闭控制通道并释放连接独占的同步对象
    /// </summary>
    public void Dispose()
    {
        _socket.Dispose();
        _write.Dispose();
    }
}
