using System.Buffers.Binary;
using System.Net.Sockets;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 绑定会话和容器生命周期, 与观看连接无关
/// </summary>
internal interface ISessionTransport : IAsyncDisposable
{
    /// <summary>
    /// 容器主进程退出或专属连接永久断开
    /// </summary>
    Task Disconnected { get; }
}

/// <summary>
/// 窗口管理能力与网页调试权限分离
/// </summary>
internal interface IDesktopWindow
{
    /// <summary>
    /// 读取主窗口相对于虚拟屏幕的实际位置
    /// </summary>
    /// <param name="ct">查询取消信号</param>
    /// <returns>状态与像素坐标, 窗口尚未创建时状态为空</returns>
    Task<(string? State, int X, int Y)> WindowBoundsAsync(CancellationToken ct);

    /// <summary>
    /// 按桌面外窗状态恢复并调整虚拟窗口
    /// </summary>
    /// <param name="maximized">是否最大化</param>
    /// <param name="width">屏幕像素宽度</param>
    /// <param name="height">屏幕像素高度</param>
    /// <param name="ct">调整取消信号</param>
    /// <returns>调整完成任务</returns>
    Task FitWindowAsync(bool maximized, int width, int height, CancellationToken ct);
}

/// <summary>
/// 个人桌面的固定长度窗口协议, 仅允许查询及贴合窗口, 不创建浏览器控制器
/// </summary>
internal sealed class PersonalDesktop : ISessionTransport, IDesktopWindow
{
    /// <summary>
    /// 唯一的窗口连接, 失效后不尝试重新连接或切换到协作
    /// </summary>
    private readonly NetworkStream _stream;

    /// <summary>
    /// 会话锁内至多存在一条在途请求
    /// </summary>
    private TaskCompletionSource<byte[]>? _pending;

    /// <summary>
    /// 持续读取断开信号, 包括没有观看者时用户关闭最后窗口的情况
    /// </summary>
    public Task Disconnected { get; }

    /// <summary>
    /// 接管已连接的私有套接字
    /// </summary>
    /// <param name="socket">当前容器内窗口桥</param>
    private PersonalDesktop(Socket socket)
    {
        _stream = new NetworkStream(socket, ownsSocket: true);
        Disconnected = ReceiveAsync();
    }

    /// <summary>
    /// 等待窗口桥可用并核对真实窗口已出现, 连接失败时释放半开通道
    /// </summary>
    /// <param name="bridge">当前单元的唯一桥接目录</param>
    /// <param name="ct">启动期限</param>
    /// <returns>已完成握手的窗口连接</returns>
    internal static async Task<PersonalDesktop> ConnectAsync(string bridge, CancellationToken ct)
    {
        var endpoint = new UnixDomainSocketEndPoint(Path.Combine(bridge, "window.sock"));
        while (true)
        {
            var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try
            {
                await socket.ConnectAsync(endpoint, ct);
            }
            catch (SocketException)
            {
                socket.Dispose();
                await Task.Delay(80, ct);
                continue;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
            var desktop = new PersonalDesktop(socket);
            try
            {
                while ((await desktop.WindowBoundsAsync(ct)).State is null)
                {
                    await Task.Delay(80, ct);
                }
                return desktop;
            }
            catch
            {
                await desktop.DisposeAsync();
                throw;
            }
        }
    }

    /// <summary>
    /// 只接受固定九字节响应, 关闭时唤醒在途调用方
    /// </summary>
    /// <returns>读取循环生命周期任务</returns>
    private async Task ReceiveAsync()
    {
        try
        {
            while (true)
            {
                var reply = new byte[9];
                await _stream.ReadExactlyAsync(reply);
                if (reply[0] > 4 || Interlocked.Exchange(ref _pending, null) is not { } pending)
                {
                    break;
                }
                pending.TrySetResult(reply);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // 用户关闭 Chrome 或宿主收回容器都会关闭本连接
        }
        finally
        {
            _stream.Dispose();
            Interlocked.Exchange(ref _pending, null)?.TrySetException(new IOException("window_closed"));
        }
    }

    /// <summary>
    /// 发送单条定长请求, 中途中断后仍由接收循环消耗该响应
    /// </summary>
    /// <param name="action">零查询, 一贴合, 二最大化</param>
    /// <param name="width">像素宽度</param>
    /// <param name="height">像素高度</param>
    /// <param name="ct">当前操作取消信号</param>
    /// <returns>对应请求的一条窗口响应</returns>
    private async Task<byte[]> RequestAsync(byte action, int width, int height, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var request = new byte[5];
        request[0] = action;
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(1), checked((ushort)width));
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(3), checked((ushort)height));
        var pending = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (Interlocked.CompareExchange(ref _pending, pending, null) is not null)
        {
            throw new IOException("window_busy");
        }
        try
        {
            await _stream.WriteAsync(request, ct);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
        {
            _stream.Dispose();
            throw new IOException("window_closed", ex);
        }
        return await pending.Task.WaitAsync(ct);
    }

    /// <summary>
    /// 读取窗口管理器返回的状态, 不读取 Chrome 标签或页面
    /// </summary>
    /// <param name="ct">查询取消信号</param>
    /// <returns>窗口状态和虚拟屏幕坐标</returns>
    public async Task<(string? State, int X, int Y)> WindowBoundsAsync(CancellationToken ct)
    {
        var reply = await RequestAsync(0, 0, 0, ct);
        var state = reply[0] switch
        {
            1 => "normal", 2 => "maximized", 3 => "minimized", 4 => "fullscreen", _ => null,
        };
        return (state, BinaryPrimitives.ReadInt32LittleEndian(reply.AsSpan(1)), BinaryPrimitives.ReadInt32LittleEndian(reply.AsSpan(5)));
    }

    /// <summary>
    /// 仅按容器支持的分辨率范围还原或最大化主窗口
    /// </summary>
    /// <param name="maximized">桌面窗口是否最大化</param>
    /// <param name="width">当前画面像素宽度</param>
    /// <param name="height">当前画面像素高度</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>窗口桥确认任务</returns>
    public Task FitWindowAsync(bool maximized, int width, int height, CancellationToken ct) =>
        RequestAsync(maximized ? (byte)2 : (byte)1, Math.Clamp(width, 640, 2560), Math.Clamp(height, 480, 1440), ct);

    /// <summary>
    /// 终止等待并回收窗口通道
    /// </summary>
    /// <returns>接收循环退出任务</returns>
    public async ValueTask DisposeAsync()
    {
        _stream.Dispose();
        await Disconnected;
    }
}
