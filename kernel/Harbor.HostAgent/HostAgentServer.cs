using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using Harbor.HostBridge;

namespace Harbor.HostAgent;

/// <summary>
/// 承载宿主机特权 Unix 域套接字监听, SO_PEERCRED 对端 UID 校验与请求分发循环
/// </summary>
public sealed class HostAgentServer : IAsyncDisposable
{
    /// <summary>
    /// 守护进程版本号常量
    /// </summary>
    public const string AgentVersion = "0.1.0";

    /// <summary>
    /// 监听的 Unix 域套接字文件绝对路径
    /// </summary>
    private readonly string _socketPath;

    /// <summary>
    /// 允许连接的对端 Linux UID 白名单集合
    /// </summary>
    private readonly HashSet<uint> _allowedUids;

    /// <summary>
    /// 守护进程启动高精度计时起点
    /// </summary>
    private readonly long _startTimestamp;

    /// <summary>
    /// 底层监听套接字实例
    /// </summary>
    private Socket? _listener;

    /// <summary>
    /// 后台接收连接循环取消源
    /// </summary>
    private CancellationTokenSource? _loopCts;

    /// <summary>
    /// 后台接收连接主循环任务
    /// </summary>
    private Task? _acceptTask;

    /// <summary>
    /// 初始化宿主机特权守护服务器
    /// </summary>
    /// <param name="socketPath">监听的 Unix 域套接字路径</param>
    /// <param name="allowedUids">允许发起特权调用的对端 UID 列表 (始终自动允许当前守护自身 UID 与 root UID 0)</param>
    public HostAgentServer(string socketPath, IEnumerable<uint>? allowedUids = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(socketPath);
        _socketPath = Path.GetFullPath(socketPath);
        _startTimestamp = Stopwatch.GetTimestamp();
        _allowedUids = [0u, LinuxPeerCredentials.GetCurrentEffectiveUid()];
        if (allowedUids is not null)
        {
            foreach (var uid in allowedUids)
            {
                _allowedUids.Add(uid);
            }
        }
    }

    /// <summary>
    /// 获取当前监听的 Unix 域套接字完整路径
    /// </summary>
    public string SocketPath => _socketPath;

    /// <summary>
    /// 绑定 Unix 域套接字文件并启动后台并发连接受理循环
    /// </summary>
    /// <param name="cancellationToken">启动阶段取消令牌</param>
    /// <returns>表示启动完成的任务</returns>
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var parentDir = Path.GetDirectoryName(_socketPath);
        if (!string.IsNullOrEmpty(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        if (File.Exists(_socketPath))
        {
            File.Delete(_socketPath);
        }

        var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(_socketPath));
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(
                _socketPath,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite);
        }

        listener.Listen(64);
        _listener = listener;
        _loopCts = new CancellationTokenSource();
        _acceptTask = AcceptLoopAsync(listener, _loopCts.Token);
        return Task.CompletedTask;
    }

    /// <summary>
    /// 停止接收新连接并清理监听套接字文件
    /// </summary>
    /// <returns>表示异步清理完成的任务</returns>
    public async ValueTask DisposeAsync()
    {
        if (_loopCts is not null)
        {
            await _loopCts.CancelAsync().ConfigureAwait(false);
        }

        _listener?.Dispose();
        _listener = null;

        if (_acceptTask is not null)
        {
            try
            {
                await _acceptTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }

        _loopCts?.Dispose();
        _loopCts = null;

        if (File.Exists(_socketPath))
        {
            try
            {
                File.Delete(_socketPath);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>
    /// 持续受理客户端 Unix 域套接字连接并派发独立会话处理
    /// </summary>
    /// <param name="listener">监听套接字</param>
    /// <param name="cancellationToken">循环停止令牌</param>
    /// <returns>后台循环任务</returns>
    private async Task AcceptLoopAsync(Socket listener, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            Socket client;
            try
            {
                client = await listener.AcceptAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            _ = HandleClientAsync(client, cancellationToken);
        }
    }

    /// <summary>
    /// 校验单条客户端连接的对端 UID 凭据并处理帧请求
    /// </summary>
    /// <param name="client">已接受的客户端套接字</param>
    /// <param name="cancellationToken">服务器关闭取消令牌</param>
    /// <returns>连接处理任务</returns>
    private async Task HandleClientAsync(Socket client, CancellationToken cancellationToken)
    {
        using (client)
        {
            await using var stream = new NetworkStream(client, ownsSocket: false);
            try
            {
                if (OperatingSystem.IsLinux())
                {
                    var peer = LinuxPeerCredentials.ReadFromSocket(client);
                    if (!_allowedUids.Contains(peer.Uid))
                    {
                        var denied = new HostRpcResponse(
                            string.Empty,
                            Ok: false,
                            StatusCode: 403,
                            ErrorCode: "host_peer_uid_forbidden",
                            ErrorMessage: $"拒绝未授权对端 UID {peer.Uid} 访问 HostAgent");
                        await HostFrameCodec.WriteFrameAsync(
                            stream,
                            denied,
                            HostBridgeJsonContext.Default.HostRpcResponse,
                            cancellationToken).ConfigureAwait(false);
                        return;
                    }
                }

                while (!cancellationToken.IsCancellationRequested)
                {
                    var request = await HostFrameCodec.ReadFrameAsync(
                        stream,
                        HostBridgeJsonContext.Default.HostRpcRequest,
                        cancellationToken).ConfigureAwait(false);
                    if (request is null)
                    {
                        break;
                    }

                    if (request.Operation == "host.pty.stream")
                    {
                        await StreamTerminalAsync(stream, request, cancellationToken);
                        return;
                    }

                    if (request.Operation == "host.process.stream")
                    {
                        await HostProcessStreamRunner.RunAsync(stream, request, cancellationToken).ConfigureAwait(false);
                        return;
                    }

                    if (request.Operation == "host.docker.raw")
                    {
                        await StreamDockerRawAsync(stream, request, cancellationToken).ConfigureAwait(false);
                        return;
                    }

                    var response = await DispatchRequestAsync(request, cancellationToken).ConfigureAwait(false);
                    await HostFrameCodec.WriteFrameAsync(
                        stream,
                        response,
                        HostBridgeJsonContext.Default.HostRpcResponse,
                        cancellationToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (IOException)
            {
            }
            catch (HostBridgeException ex)
            {
                try
                {
                    var errFrame = new HostRpcResponse(
                        string.Empty,
                        Ok: false,
                        StatusCode: ex.StatusCode,
                        ErrorCode: ex.ErrorCode,
                        ErrorMessage: ex.Message);
                    await HostFrameCodec.WriteFrameAsync(
                        stream,
                        errFrame,
                        HostBridgeJsonContext.Default.HostRpcResponse,
                        CancellationToken.None).ConfigureAwait(false);
                }
                catch
                {
                }
            }
        }
    }

    /// <summary>
    /// 完成一次终端握手并将连接交给二进制流转发器
    /// </summary>
    /// <param name="stream">已验证对端的连接</param>
    /// <param name="request">启动请求</param>
    /// <param name="ct">停止信号</param>
    /// <returns>流会话任务</returns>
    private static async Task StreamTerminalAsync(Stream stream, HostRpcRequest request, CancellationToken ct)
    {
        var json = HostBridgeJsonContext.Default;
        HostPtySession session;
        try
        {
            var start = JsonSerializer.Deserialize(request.PayloadJson ?? "{}", json.HostPtyStartPayload)
                ?? throw new JsonException();
            if (start.Uid == 0 && !start.Sudo)
            {
                throw new HostBridgeException(403, "sudo_elevation_required", "管理员终端需要提权");
            }
            session = await HostPtySession.StartLocalAsync(start, ct);
        }
        catch (Exception error) when (error is JsonException or HostBridgeException or IOException
            or System.ComponentModel.Win32Exception or OperationCanceledException)
        {
            var failure = error as HostBridgeException;
            await HostFrameCodec.WriteFrameAsync(stream, new HostRpcResponse(request.RequestId, false,
                failure?.StatusCode ?? (error is JsonException ? 400 : 502),
                failure?.ErrorCode ?? "pty_start_failed", error.Message), json.HostRpcResponse, ct);
            return;
        }

        await using (session)
        {
            var handshake = JsonSerializer.Serialize(session.Handshake, json.HostPtyHandshakeResponse);
            await HostFrameCodec.WriteFrameAsync(stream, new HostRpcResponse(request.RequestId, true, 200,
                ResultJson: handshake), json.HostRpcResponse, ct);
            await session.RelayAsync(stream, ct);
        }
    }

    /// <summary>
    /// 建立宿主机 Docker 套接字原始双向字节转发隧道 (供实时日志, 事件与 exec attach 使用)
    /// </summary>
    /// <param name="stream">已完成对端 UID 鉴权的连接流</param>
    /// <param name="request">启动请求信封</param>
    /// <param name="ct">守护进程停止信号</param>
    /// <returns>双向隧道任务</returns>
    private static async Task StreamDockerRawAsync(Stream stream, HostRpcRequest request, CancellationToken ct)
    {
        var json = HostBridgeJsonContext.Default;
        NetworkStream dockerStream;
        try
        {
            dockerStream = await HostDockerProxy.ConnectRawAsync(ct).ConfigureAwait(false);
        }
        catch (HostBridgeException ex)
        {
            await HostFrameCodec.WriteFrameAsync(
                stream,
                new HostRpcResponse(request.RequestId, false, ex.StatusCode, ex.ErrorCode, ex.Message),
                json.HostRpcResponse,
                ct).ConfigureAwait(false);
            return;
        }

        await using (dockerStream)
        {
            await HostFrameCodec.WriteFrameAsync(
                stream,
                new HostRpcResponse(request.RequestId, true, 200, ResultJson: "{}"),
                json.HostRpcResponse,
                ct).ConfigureAwait(false);

            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var up = stream.CopyToAsync(dockerStream, 32768, stop.Token);
            var down = dockerStream.CopyToAsync(stream, 32768, stop.Token);
            _ = await Task.WhenAny(up, down).ConfigureAwait(false);
            await stop.CancelAsync().ConfigureAwait(false);
            await Task.WhenAll(up, down).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>
    /// 分发并执行单条已通过 UID 鉴权的宿主机特权操作
    /// </summary>
    /// <param name="request">客户端请求信封</param>
    /// <param name="cancellationToken">服务器关闭取消令牌</param>
    /// <returns>对应的 RPC 响应信封</returns>
    private async Task<HostRpcResponse> DispatchRequestAsync(HostRpcRequest request, CancellationToken cancellationToken)
    {
        if (string.Equals(request.Operation, "host.status", StringComparison.Ordinal))
        {
            var uptime = (long)Stopwatch.GetElapsedTime(_startTimestamp).TotalMilliseconds;
            var status = new HostAgentStatus(
                Version: AgentVersion,
                Pid: Environment.ProcessId,
                EffectiveUid: LinuxPeerCredentials.GetCurrentEffectiveUid(),
                OsDescription: RuntimeInformation.OSDescription,
                UptimeMs: uptime);
            var json = JsonSerializer.Serialize(status, HostBridgeJsonContext.Default.HostAgentStatus);
            return new HostRpcResponse(request.RequestId, Ok: true, StatusCode: 200, ResultJson: json);
        }

        return await HostOpsDispatcher.DispatchAsync(request, cancellationToken).ConfigureAwait(false);
    }
}
