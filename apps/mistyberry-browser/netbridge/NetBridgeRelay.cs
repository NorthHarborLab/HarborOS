using System.Buffers;
using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace MistyBerry.Browser.NetBridge;

/// <summary>
/// 描述沙箱网络微桥接器的监听端口, 出站代理套接字与可选 CDP 管道转发参数
/// </summary>
/// <param name="ListenPort">沙箱私有回环网卡监听端口, 传入 0 时由内核分配临时端口</param>
/// <param name="UpstreamUnixSocketPath">绑定挂载至沙箱内的宿主机出站代理 Unix 域套接字路径</param>
/// <param name="PortFilePath">可选的已绑定端口号落盘文件路径</param>
/// <param name="CdpUnixSocketPath">可选的沙箱内 CDP 控制 Unix 域套接字监听路径</param>
/// <param name="CdpInputPipePath">可选的写入浏览器 FD 3 的命名管道路径</param>
/// <param name="CdpOutputPipePath">可选的读取浏览器 FD 4 的命名管道路径</param>
/// <param name="WindowSocketPath">仅限个人模式的窗口管理套接字路径, 与调试管道互斥</param>
public sealed record NetBridgeOptions(
    int ListenPort = NetBridgeRelay.DefaultListenPort,
    string UpstreamUnixSocketPath = NetBridgeRelay.DefaultUpstreamUnixSocketPath,
    string? PortFilePath = null,
    string? CdpUnixSocketPath = null,
    string? CdpInputPipePath = null,
    string? CdpOutputPipePath = null,
    string? WindowSocketPath = null);

/// <summary>
/// 在断网沙箱私有回环端口与宿主机受控 Unix 域套接字之间执行零依赖全双工字节转发
/// </summary>
public sealed class NetBridgeRelay : IAsyncDisposable
{
    /// <summary>
    /// 沙箱内浏览器默认连接的本地 HTTP 与 CONNECT 代理回环端口
    /// </summary>
    public const int DefaultListenPort = 18080;

    /// <summary>
    /// 沙箱内默认挂载的宿主机出站代理 Unix 域套接字路径
    /// </summary>
    public const string DefaultUpstreamUnixSocketPath = "/sandbox/egress-proxy.sock";

    /// <summary>
    /// 单次流转发租用的共享字节缓冲区大小 (32 KiB)
    /// </summary>
    private const int RelayBufferBytes = 32 * 1024;

    /// <summary>
    /// 当前微桥接实例持有的不可变运行配置
    /// </summary>
    private readonly NetBridgeOptions _options;

    /// <summary>
    /// 绑定在沙箱私有 127.0.0.1 上的 TCP 监听器
    /// </summary>
    private readonly TcpListener _tcpListener;

    /// <summary>
    /// 控制桥接循环生命周期的内部取消源
    /// </summary>
    private readonly CancellationTokenSource _shutdown = new();

    /// <summary>
    /// 跟踪后台接受循环与活跃连接转发任务
    /// </summary>
    private Task? _acceptLoopTask;

    /// <summary>
    /// 跟踪可选的 CDP Unix 域套接字至命名管道桥接任务
    /// </summary>
    private Task? _cdpLoopTask;

    /// <summary>
    /// 可选的 CDP Unix 域监听套接字句柄
    /// </summary>
    private Socket? _cdpListenerSocket;

    /// <summary>
    /// 获取当前 TCP 监听器实际绑定的本地回环端口号
    /// </summary>
    public int BoundPort { get; private set; }

    /// <summary>
    /// 使用验证后的桥接参数初始化微桥接实例并绑定仅限回环的监听器
    /// </summary>
    /// <param name="options">桥接运行配置</param>
    public NetBridgeRelay(NetBridgeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.ListenPort is < 0 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "监听端口必须位于 0 到 65535 之间");
        }

        if (string.IsNullOrWhiteSpace(options.UpstreamUnixSocketPath))
        {
            throw new ArgumentException("出站 Unix 域套接字路径不能为空", nameof(options));
        }

        _options = options;
        _tcpListener = new TcpListener(IPAddress.Loopback, options.ListenPort);
    }

    /// <summary>
    /// 解析命令行参数并构造桥接运行选项
    /// </summary>
    /// <param name="args">进程命令行参数数组</param>
    /// <returns>校验通过的微桥接配置</returns>
    public static NetBridgeOptions ParseArguments(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var listenPort = DefaultListenPort;
        var upstreamUds = DefaultUpstreamUnixSocketPath;
        string? portFile = null;
        string? cdpSock = null;
        string? cdpIn = null;
        string? cdpOut = null;
        string? window = null;

        for (var i = 0; i < args.Length; i++)
        {
            var current = args[i];
            if (current == "--listen-port" && i + 1 < args.Length)
            {
                if (!int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out listenPort) ||
                    listenPort is < 0 or > 65535)
                {
                    throw new ArgumentException("无效的 --listen-port 参数值");
                }
            }
            else if (current == "--uds" && i + 1 < args.Length)
            {
                upstreamUds = args[++i];
            }
            else if (current == "--port-file" && i + 1 < args.Length)
            {
                portFile = args[++i];
            }
            else if (current == "--window-sock" && i + 1 < args.Length)
            {
                window = args[++i];
            }
            else if (current == "--cdp-sock" && i + 1 < args.Length)
            {
                cdpSock = args[++i];
            }
            else if (current == "--cdp-in" && i + 1 < args.Length)
            {
                cdpIn = args[++i];
            }
            else if (current == "--cdp-out" && i + 1 < args.Length)
            {
                cdpOut = args[++i];
            }
            else
            {
                throw new ArgumentException($"不支持的参数: {current}");
            }
        }

        if (window is not null && (string.IsNullOrWhiteSpace(window) || cdpSock is not null || cdpIn is not null || cdpOut is not null))
        {
            throw new ArgumentException("个人桌面与调试管道不可同时启用");
        }
        return new NetBridgeOptions(listenPort, upstreamUds, portFile, cdpSock, cdpIn, cdpOut, window);
    }

    /// <summary>
    /// 启动本地回环监听与可选的 CDP 套接字监听, 并在后台开始接受连接
    /// </summary>
    /// <param name="cancellationToken">外部取消信号</param>
    public void Start(CancellationToken cancellationToken = default)
    {
        _tcpListener.Start();
        BoundPort = ((IPEndPoint)_tcpListener.LocalEndpoint).Port;

        if (!string.IsNullOrWhiteSpace(_options.PortFilePath))
        {
            var fullPortFile = Path.GetFullPath(_options.PortFilePath);
            var parentDir = Path.GetDirectoryName(fullPortFile);
            if (!string.IsNullOrEmpty(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }

            File.WriteAllText(fullPortFile, BoundPort.ToString(CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrWhiteSpace(_options.CdpUnixSocketPath) &&
            !string.IsNullOrWhiteSpace(_options.CdpInputPipePath) &&
            !string.IsNullOrWhiteSpace(_options.CdpOutputPipePath))
        {
            var cdpPath = Path.GetFullPath(_options.CdpUnixSocketPath);
            var cdpDir = Path.GetDirectoryName(cdpPath);
            if (!string.IsNullOrEmpty(cdpDir))
            {
                Directory.CreateDirectory(cdpDir);
            }

            if (File.Exists(cdpPath))
            {
                File.Delete(cdpPath);
            }

            var cdpSocket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            cdpSocket.Bind(new UnixDomainSocketEndPoint(cdpPath));
            cdpSocket.Listen(4);
            if (OperatingSystem.IsLinux())
            {
                File.SetUnixFileMode(
                    cdpPath,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite |
                    UnixFileMode.GroupRead | UnixFileMode.GroupWrite |
                    UnixFileMode.OtherRead | UnixFileMode.OtherWrite);
            }

            _cdpListenerSocket = cdpSocket;
            _cdpLoopTask = RunCdpPipeBridgeLoopAsync(
                cdpSocket,
                _options.CdpInputPipePath,
                _options.CdpOutputPipePath,
                cancellationToken);
        }

        _acceptLoopTask = RunAcceptLoopAsync(cancellationToken);
    }

    /// <summary>
    /// 启动桥接器并持续阻塞运行直到取消信号触发
    /// </summary>
    /// <param name="cancellationToken">停止运行信号</param>
    /// <returns>桥接器完整生命周期任务</returns>
    public async Task RunUntilCancelledAsync(CancellationToken cancellationToken)
    {
        Start(cancellationToken);
        try
        {
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // 收到正常停机取消信号后退出等待并进入统一清理
        }

        await DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// 持续接受沙箱内 127.0.0.1 TCP 连接并为每条连接派生独立的双向 UDS 转发任务
    /// </summary>
    /// <param name="externalToken">外部停止令牌</param>
    /// <returns>接受循环完成任务</returns>
    private async Task RunAcceptLoopAsync(CancellationToken externalToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token, externalToken);
        var activeTasks = new List<Task>();
        try
        {
            while (!linked.IsCancellationRequested)
            {
                var client = await _tcpListener.AcceptTcpClientAsync(linked.Token).ConfigureAwait(false);
                client.NoDelay = true;
                activeTasks.RemoveAll(static t => t.IsCompleted);
                activeTasks.Add(HandleTcpClientAsync(client, _options.UpstreamUnixSocketPath, linked.Token));
            }
        }
        catch (OperationCanceledException)
        {
            // 监听器关闭或取消时正常退出循环
        }
        catch (SocketException) when (linked.IsCancellationRequested)
        {
            // 主动停止监听触发的套接字中断无需上报错误
        }
        catch (ObjectDisposedException)
        {
            // 监听器已释放时结束循环
        }

        if (activeTasks.Count > 0)
        {
            try
            {
                await Task.WhenAll(activeTasks).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // 单条连接异常已在内部隔离处理
            }
        }
    }

    /// <summary>
    /// 将单条已接受的本地回环 TCP 连接桥接至宿主机出站代理 Unix 域套接字
    /// </summary>
    /// <param name="tcpClient">沙箱内客户端 TCP 连接</param>
    /// <param name="unixSocketPath">上游 Unix 域套接字路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>双向流排空并关闭后的异步任务</returns>
    private static async Task HandleTcpClientAsync(
        TcpClient tcpClient,
        string unixSocketPath,
        CancellationToken cancellationToken)
    {
        using (tcpClient)
        {
            using var upstreamSocket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try
            {
                await upstreamSocket.ConnectAsync(new UnixDomainSocketEndPoint(unixSocketPath), cancellationToken)
                    .ConfigureAwait(false);

                var tcpSocket = tcpClient.Client;
                var clientToUpstream = PumpSocketAsync(tcpSocket, upstreamSocket, cancellationToken);
                var upstreamToClient = PumpSocketAsync(upstreamSocket, tcpSocket, cancellationToken);
                await Task.WhenAll(clientToUpstream, upstreamToClient).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is SocketException or IOException or OperationCanceledException or ObjectDisposedException)
            {
                // 任一端断开或连接拒绝时直接回收双端套接字
            }
        }
    }

    /// <summary>
    /// 在沙箱内 CDP Unix 域套接字与浏览器 FD 3/4 命名管道之间建立一对一双向流桥接
    /// </summary>
    /// <param name="listenerSocket">已绑定的 CDP Unix 域监听套接字</param>
    /// <param name="inputPipePath">通往浏览器 FD 3 的写入管道路径</param>
    /// <param name="outputPipePath">来自浏览器 FD 4 的读取管道路径</param>
    /// <param name="externalToken">外部取消令牌</param>
    /// <returns>CDP 桥接循环任务</returns>
    private async Task RunCdpPipeBridgeLoopAsync(
        Socket listenerSocket,
        string inputPipePath,
        string outputPipePath,
        CancellationToken externalToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token, externalToken);
        try
        {
            var openWriteTask = Task.Run(
                () => new FileStream(inputPipePath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite, 4096, useAsync: true),
                linked.Token);
            var openReadTask = Task.Run(
                () => new FileStream(outputPipePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, useAsync: true),
                linked.Token);

            await using var pipeWriter = await openWriteTask.ConfigureAwait(false);
            await using var pipeReader = await openReadTask.ConfigureAwait(false);

            using var controllerSocket = await listenerSocket.AcceptAsync(linked.Token).ConfigureAwait(false);
            await using var socketStream = new NetworkStream(controllerSocket, ownsSocket: false);

            var toBrowser = PumpStreamAsync(socketStream, pipeWriter, linked.Token);
            var fromBrowser = PumpStreamAsync(pipeReader, socketStream, linked.Token);
            await Task.WhenAny(toBrowser, fromBrowser).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // 浏览器退出或控制器关闭连接时安静回收管道句柄
        }
    }

    /// <summary>
    /// 从源套接字读取数据块并完整写入目标套接字, 读到 EOF 时传播发送半关闭
    /// </summary>
    /// <param name="source">源套接字</param>
    /// <param name="destination">目标套接字</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>单向转发完成任务</returns>
    private static async Task PumpSocketAsync(
        Socket source,
        Socket destination,
        CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(RelayBufferBytes);
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var read = await source.ReceiveAsync(buffer.AsMemory(0, RelayBufferBytes), SocketFlags.None, cancellationToken)
                    .ConfigureAwait(false);
                if (read <= 0)
                {
                    TryShutdownSend(destination);
                    break;
                }

                var offset = 0;
                while (offset < read)
                {
                    var written = await destination.SendAsync(
                            buffer.AsMemory(offset, read - offset),
                            SocketFlags.None,
                            cancellationToken)
                        .ConfigureAwait(false);
                    if (written <= 0)
                    {
                        return;
                    }

                    offset += written;
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// 从源字节流持续读取并立即刷新写入目标字节流
    /// </summary>
    /// <param name="source">输入流</param>
    /// <param name="destination">输出流</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>单向流复制完成任务</returns>
    private static async Task PumpStreamAsync(
        Stream source,
        Stream destination,
        CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(RelayBufferBytes);
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var read = await source.ReadAsync(buffer.AsMemory(0, RelayBufferBytes), cancellationToken)
                    .ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// 尽力对目标套接字执行发送方向半关闭并忽略已断开异常
    /// </summary>
    /// <param name="socket">待半关闭套接字</param>
    private static void TryShutdownSend(Socket socket)
    {
        try
        {
            socket.Shutdown(SocketShutdown.Send);
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            // 对端已提前复位连接时忽略
        }
    }

    /// <summary>
    /// 停止监听套接字, 取消在途桥接循环并清理临时套接字文件
    /// </summary>
    /// <returns>异步释放完成任务</returns>
    public async ValueTask DisposeAsync()
    {
        await _shutdown.CancelAsync().ConfigureAwait(false);
        try
        {
            _tcpListener.Stop();
        }
        catch (SocketException)
        {
            // 忽略停止监听器时的底层套接字异常
        }

        if (_cdpListenerSocket is not null)
        {
            try
            {
                _cdpListenerSocket.Dispose();
            }
            catch (ObjectDisposedException)
            {
                // 已释放时忽略
            }

            _cdpListenerSocket = null;
        }

        if (_acceptLoopTask is not null)
        {
            try
            {
                await _acceptLoopTask.ConfigureAwait(false);
            }
            catch (Exception)
            {
                // 清理阶段吞掉退出取消异常
            }
        }

        if (_cdpLoopTask is not null)
        {
            try
            {
                await _cdpLoopTask.ConfigureAwait(false);
            }
            catch (Exception)
            {
                // 清理阶段吞掉退出取消异常
            }
        }

        if (!string.IsNullOrWhiteSpace(_options.CdpUnixSocketPath))
        {
            try
            {
                if (File.Exists(_options.CdpUnixSocketPath))
                {
                    File.Delete(_options.CdpUnixSocketPath);
                }
            }
            catch (IOException)
            {
                // 沙箱销毁时忽略残留删除失败
            }
        }

        _shutdown.Dispose();
    }
}
