using System.Buffers.Binary;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace MistyBerry.Browser.NetBridge;

/// <summary>
/// 将个人桌面的窗口操作限制为主窗几何查询及贴合, 不导出 X11 连接或网页调试接口
/// </summary>
internal sealed partial class DesktopWindow : IDisposable
{
    /// <summary>
    /// 仅由单个顺序请求循环持有的显示连接
    /// </summary>
    private readonly nint _display;

    /// <summary>
    /// Xvfb 的唯一根窗
    /// </summary>
    private readonly nuint _root;

    /// <summary>
    /// 当前绑定的普通窗口, 文件选择框等临时对话框不参与同步
    /// </summary>
    private nuint _window;

    /// <summary>
    /// 当前显示连接的有限协议原子缓存, 名称全部来自程序常量
    /// </summary>
    private readonly Dictionary<string, nuint> _atoms = [];

    /// <summary>
    /// 为容器的独立显示器建立连接, 不接受宿主端传入的显示地址
    /// </summary>
    private unsafe DesktopWindow()
    {
        _display = XOpenDisplay(0);
        if (_display == 0)
        {
            throw new IOException("x11_unavailable");
        }
        XSetErrorHandler((nint)(delegate* unmanaged<nint, nint, int>)&IgnoreWindowRace);
        _root = XDefaultRootWindow(_display);
    }

    /// <summary>
    /// 异步销毁窗口时允许下一次读取重新定位主窗
    /// </summary>
    /// <param name="display">当前显示连接</param>
    /// <param name="error">库持有的错误事件</param>
    /// <returns>继续处理事件</returns>
    [UnmanagedCallersOnly]
    private static int IgnoreWindowRace(nint display, nint error) => 0;

    /// <summary>
    /// 获取固定 EWMH 窗口属性标识
    /// </summary>
    /// <param name="name">内部定义的名称</param>
    /// <returns>仅在当前显示器有效的原子编号</returns>
    private nuint Atom(string name)
    {
        if (!_atoms.TryGetValue(name, out var id))
        {
            id = XInternAtom(_display, name, 0);
            _atoms.Add(name, id);
        }
        return id;
    }

    /// <summary>
    /// 读取最多 128 个窗口或原子标识, Xlib 在 LP64 上以本机长整型返回格式 32 的值
    /// </summary>
    /// <param name="window">内部定位的窗口</param>
    /// <param name="name">固定属性</param>
    /// <returns>无效或已销毁窗口返回空数组</returns>
    private unsafe nuint[] Property(nuint window, string name)
    {
        var result = XGetWindowProperty(_display, window, Atom(name), 0, 128, 0, 0,
            out _, out var format, out var count, out _, out var data);
        if (data == 0)
        {
            return [];
        }
        try
        {
            return result == 0 && format == 32 && count <= 128
                ? new ReadOnlySpan<nuint>((void*)data, (int)count).ToArray() : [];
        }
        finally
        {
            XFree(data);
        }
    }

    /// <summary>
    /// 请求窗口管理器增加或移除横向及纵向最大化状态
    /// </summary>
    /// <param name="enabled">是否最大化</param>
    private unsafe void Maximize(bool enabled)
    {
        // Linux x64 XClientMessageEvent 的 format 位于 48, data.l 位于 56
        Span<nint> message = stackalloc nint[24];
        message.Clear();
        message[0] = 33;
        message[4] = (nint)_window;
        message[5] = (nint)Atom("_NET_WM_STATE");
        message[6] = 32;
        message[7] = enabled ? 1 : 0;
        message[8] = (nint)Atom("_NET_WM_STATE_MAXIMIZED_HORZ");
        message[9] = (nint)Atom("_NET_WM_STATE_MAXIMIZED_VERT");
        message[10] = 2;
        fixed (nint* data = message)
        {
            XSendEvent(_display, _root, 0, (1 << 19) | (1 << 20), (nint)data);
        }
    }

    /// <summary>
    /// 仅绑定当前容器的普通窗口, 在主窗口关闭时选取仍存活的普通窗口
    /// </summary>
    /// <returns>窗口状态和相对根窗口的坐标, 状态零表示尚无窗口</returns>
    private (byte State, int X, int Y) Bounds()
    {
        var windows = Property(_root, "_NET_CLIENT_LIST");
        if (_window == 0 || !windows.Contains(_window))
        {
            _window = windows.FirstOrDefault(id =>
                Property(id, "_NET_WM_WINDOW_TYPE").Contains(Atom("_NET_WM_WINDOW_TYPE_NORMAL")));
        }
        if (_window == 0 || XTranslateCoordinates(_display, _window, _root, 0, 0, out var x, out var y, out _) == 0)
        {
            return default;
        }
        var states = Property(_window, "_NET_WM_STATE");
        var status = states.Contains(Atom("_NET_WM_STATE_HIDDEN")) ? 3 :
            states.Contains(Atom("_NET_WM_STATE_FULLSCREEN")) ? 4 :
            states.Contains(Atom("_NET_WM_STATE_MAXIMIZED_VERT")) && states.Contains(Atom("_NET_WM_STATE_MAXIMIZED_HORZ")) ? 2 : 1;
        return ((byte)status, x, y);
    }

    /// <summary>
    /// 同步外窗尺寸, 不干预网页全屏
    /// </summary>
    /// <param name="request">仅允许查询, 贴合或最大化的五字节请求</param>
    /// <param name="ct">进程终止令牌</param>
    /// <returns>窗口状态和两个有符号坐标</returns>
    private async Task<byte[]> ApplyAsync(byte[] request, CancellationToken ct)
    {
        var action = request[0];
        var width = BinaryPrimitives.ReadUInt16LittleEndian(request.AsSpan(1));
        var height = BinaryPrimitives.ReadUInt16LittleEndian(request.AsSpan(3));
        if (action > 2 || (action != 0 && (width is < 640 or > 2560 || height is < 480 or > 1440)))
        {
            throw new InvalidDataException("window_request");
        }
        var (state, x, y) = Bounds();
        if (action != 0 && state is 1 or 2 or 3)
        {
            if (state == 3)
            {
                XMapRaised(_display, _window);
                XFlush(_display);
                await Task.Delay(60, ct);
            }
            Maximize(action == 2);
            XFlush(_display);
            if (action == 1)
            {
                if (state != 1)
                {
                    await Task.Delay(90, ct);
                }
                XMoveResizeWindow(_display, _window, 0, 0, width, height);
                XFlush(_display);
            }
        }
        var reply = new byte[9];
        reply[0] = state;
        BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(1), x);
        BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(5), y);
        return reply;
    }

    /// <summary>
    /// 只接收一次桥接连接, 连接或浏览器结束即随会话退出
    /// </summary>
    /// <param name="path">当前会话挂载目录的窗口套接字</param>
    /// <param name="ct">进程退出信号</param>
    /// <returns>窗口服务生命周期任务</returns>
    internal static async Task ServeAsync(string path, CancellationToken ct)
    {
        using var window = new DesktopWindow();
        using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(path));
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite);
        }
        listener.Listen(1);
        using var peer = await listener.AcceptAsync(ct);
        listener.Close();
        using var stream = new NetworkStream(peer);
        var request = new byte[5];
        while (await stream.ReadAtLeastAsync(request, request.Length, throwOnEndOfStream: false, cancellationToken: ct) == request.Length)
        {
            await stream.WriteAsync(await window.ApplyAsync(request, ct), ct);
        }
    }

    /// <summary>
    /// 释放本会话的显示连接
    /// </summary>
    public void Dispose() => XCloseDisplay(_display);
}
