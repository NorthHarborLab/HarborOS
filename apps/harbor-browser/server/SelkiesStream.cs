using System.Buffers.Binary;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;

namespace Harbor.Browser.Server;

/// <summary>
/// 连接单个观看者的私有 Selkies 2.3.2 通道, 仅允许桌面图像与显式键鼠输入
/// </summary>
internal sealed class SelkiesStream : IDisposable
{
    /// <summary>
    /// 仅在会话桥接目录上升级的 WebSocket
    /// </summary>
    private readonly ClientWebSocket _socket = new();

    /// <summary>
    /// 串行发送输入和流量确认, 避免并发写入破坏帧边界
    /// </summary>
    private readonly SemaphoreSlim _write = new(1, 1);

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
        await SendAsync($$"""SETTINGS,{"initialClientWidth":{{width}},"initialClientHeight":{{height}},"tabId":"harbor","encoder":"jpeg","framerate":30,"jpeg_quality":80}""", ct);
    }

    /// <summary>
    /// 校验二进制帧头并按到达顺序交付 JPEG 分条或 H.264 视频, 不向桌面透传控制台消息
    /// </summary>
    /// <param name="write">具有背压的已认证下游写入</param>
    /// <param name="ct">同屏连接结束信号</param>
    /// <returns>读取至上游关闭或下游取消的任务</returns>
    internal async Task PumpAsync(Func<byte[], CancellationToken, Task> write, CancellationToken ct)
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
    /// 在会话接管锁内把已验证的输入转换成 Selkies 文本协议
    /// </summary>
    /// <param name="msg">标准浏览器键鼠或输入法事件</param>
    /// <param name="ct">观看者断开信号</param>
    /// <returns>输入发送任务, 未识别的键不下发</returns>
    internal async Task InputAsync(BrowserWsClientMessageDto msg, CancellationToken ct)
    {
        if (msg.Type == "desktop-video" && msg.Text is "jpeg" or "h264")
        {
            var encoder = msg.Text == "h264" ? "h264enc" : "jpeg";
            await SendAsync($$"""SETTINGS,{"tabId":"harbor","encoder":"{{encoder}}","picked":["encoder"]}""", ct);
        }
        else if (msg.Type == "ime" && !string.IsNullOrEmpty(msg.Text))
        {
            await SendAsync("co,end," + msg.Text, ct);
        }
        else if (msg.Type == "key" && msg.EventType is "keyDown" or "keyUp" && KeySym(msg.Key) is int key)
        {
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
