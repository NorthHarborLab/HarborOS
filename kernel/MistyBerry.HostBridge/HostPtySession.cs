using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using static MistyBerry.HostBridge.HostPtyWireProtocol;

namespace MistyBerry.HostBridge;

/// <summary>
/// 统一管理本机工作进程和代理流式终端的帧传输及关闭
/// </summary>
public sealed class HostPtySession : IAsyncDisposable
{
    /// <summary>
    /// 控制帧写入流
    /// </summary>
    private readonly Stream _input;

    /// <summary>
    /// 输出帧读取流
    /// </summary>
    private readonly Stream _output;

    /// <summary>
    /// 本机终端工作进程
    /// </summary>
    private readonly Process? _worker;

    /// <summary>
    /// 防止输入与调整窗口时帧交错
    /// </summary>
    private readonly SemaphoreSlim _gate = new(1);

    /// <summary>
    /// 一次性释放标记
    /// </summary>
    private int _closed;

    /// <summary>
    /// 初始终端窗口与进程信息
    /// </summary>
    public HostPtyHandshakeResponse Handshake { get; }

    /// <summary>
    /// 接管已完成握手的双向流
    /// </summary>
    /// <param name="input">输入流</param>
    /// <param name="output">输出流</param>
    /// <param name="handshake">就绪数据</param>
    /// <param name="worker">本机工作进程</param>
    private HostPtySession(Stream input, Stream output, HostPtyHandshakeResponse handshake, Process? worker)
    {
        _input = input;
        _output = output;
        Handshake = handshake;
        _worker = worker;
    }

    /// <summary>
    /// 定位原生代理或由 dotnet 承载的代理程序
    /// </summary>
    /// <param name="command">可选安装位置</param>
    /// <returns>净化后的启动信息</returns>
    internal static ProcessStartInfo WorkerInfo(HostAgentWorkerCommand? command = null)
    {
        var executable = command?.ExecutablePath ?? Environment.ProcessPath!;
        var dotnet = Path.GetFileName(executable) == "dotnet";
        if (command == null && !dotnet && Path.GetFileName(executable) != "mistyberry-host-agent")
        {
            executable = Path.Combine(AppContext.BaseDirectory, "mistyberry-host-agent");
        }
        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            WorkingDirectory = "/"
        };
        HostEnvironmentSanitizer.Sanitize(info);
        if (Environment.GetEnvironmentVariable("DOTNET_ROOT") is { } runtime)
        {
            info.Environment["DOTNET_ROOT"] = runtime;
        }
        info.Environment["PATH"] = HostEnvironmentSanitizer.DefaultUnixPath;
        if (command == null && dotnet)
        {
            info.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "mistyberry-host-agent.dll"));
        }
        foreach (var arg in command?.LeadingArguments ?? [])
        {
            info.ArgumentList.Add(arg);
        }
        info.ArgumentList.Add("--pty-worker");
        return info;
    }

    /// <summary>
    /// 根据目标身份选择本机工作进程或代理套接字
    /// </summary>
    /// <param name="socketPath">代理套接字路径</param>
    /// <param name="start">终端参数</param>
    /// <param name="ct">取消信号</param>
    /// <param name="command">本机代理启动命令</param>
    /// <param name="authToken">可选 HostAgent 共享认证令牌</param>
    /// <returns>就绪的会话</returns>
    public static Task<HostPtySession> StartAsync(string socketPath, HostPtyStartPayload start,
        CancellationToken ct = default, HostAgentWorkerCommand? command = null, string? authToken = null) =>
        start.Uid == LinuxPeerCredentials.GetCurrentEffectiveUid()
            ? StartLocalAsync(start, ct, command)
            : StartViaHostAgentAsync(socketPath, start, ct, authToken);

    /// <summary>
    /// 本机同身份启动或由特权代理在独立工作进程中降权
    /// </summary>
    /// <param name="start">终端参数</param>
    /// <param name="ct">取消信号</param>
    /// <param name="command">可选代理启动命令</param>
    /// <returns>就绪的会话</returns>
    public static async Task<HostPtySession> StartLocalAsync(HostPtyStartPayload start,
        CancellationToken ct = default, HostAgentWorkerCommand? command = null)
    {
        var current = LinuxPeerCredentials.GetCurrentEffectiveUid();
        if (start.Uid < 0 || current != 0 && current != start.Uid)
        {
            throw new HostBridgeException(403, "pty_uid_denied", "终端目标用户无效");
        }
        ct.ThrowIfCancellationRequested();
        var worker = Process.Start(WorkerInfo(command)) ?? throw new IOException("无法启动终端工作进程");
        try
        {
            var input = worker.StandardInput.BaseStream;
            var output = worker.StandardOutput.BaseStream;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            await WriteFrameAsync(input, FrameBootstrap,
                JsonSerializer.SerializeToUtf8Bytes(start, HostBridgeJsonContext.Default.HostPtyStartPayload), timeout.Token);
            var ready = await ReadFrameAsync(output, timeout.Token);
            if (ready is not { FrameType: FrameReady })
            {
                throw new HostBridgeException(502, "pty_start_failed",
                    ready is { FrameType: FrameError } ? Encoding.UTF8.GetString(ready.Value.Payload) : "终端握手失败");
            }
            var (pid, cols, rows, path) = DecodeReadyPayload(ready.Value.Payload);
            return new(input, output, new(pid, cols, rows, path), worker);
        }
        catch
        {
            if (!worker.HasExited)
            {
                worker.Kill(true);
            }
            worker.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 通过宿主机代理套接字请求终端并升级为二进制流
    /// </summary>
    /// <param name="socketPath">代理套接字路径</param>
    /// <param name="start">终端参数</param>
    /// <param name="ct">取消信号</param>
    /// <param name="authToken">可选 HostAgent 共享认证令牌</param>
    /// <returns>已握手的代理会话</returns>
    public static async Task<HostPtySession> StartViaHostAgentAsync(string socketPath, HostPtyStartPayload start,
        CancellationToken ct = default, string? authToken = null)
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), ct);
            var stream = new NetworkStream(socket, ownsSocket: true);
            var json = HostBridgeJsonContext.Default;
            var request = new HostRpcRequest(Guid.NewGuid().ToString("N"), "host.pty.stream",
                JsonSerializer.Serialize(start, json.HostPtyStartPayload), authToken);
            await HostFrameCodec.WriteFrameAsync(stream, request, json.HostRpcRequest, ct);
            var reply = await HostFrameCodec.ReadFrameAsync(stream, json.HostRpcResponse, ct)
                ?? throw new EndOfStreamException();
            if (!reply.Ok || reply.RequestId != request.RequestId || reply.ResultJson == null)
            {
                throw new HostBridgeException(reply.StatusCode, reply.ErrorCode ?? "pty_start_failed",
                    reply.ErrorMessage ?? "终端握手失败");
            }
            var handshake = JsonSerializer.Deserialize(reply.ResultJson, json.HostPtyHandshakeResponse)
                ?? throw new InvalidDataException();
            return new(stream, stream, handshake, null);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 等待单个输出, 错误或退出帧, 每个会话仅允许一个读取者
    /// </summary>
    /// <param name="ct">取消信号</param>
    /// <returns>原始帧或结束标记</returns>
    public ValueTask<(byte FrameType, byte[] Payload)?> ReadOutputAsync(CancellationToken ct = default) =>
        ReadFrameAsync(_output, ct);

    /// <summary>
    /// 发送键盘输入
    /// </summary>
    /// <param name="data">原始字节</param>
    /// <param name="ct">取消信号</param>
    /// <returns>发送任务</returns>
    public ValueTask WriteInputAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default) =>
        SendAsync(FrameInputData, data, ct);

    /// <summary>
    /// 修改终端行列数
    /// </summary>
    /// <param name="cols">列数</param>
    /// <param name="rows">行数</param>
    /// <param name="ct">取消信号</param>
    /// <returns>发送任务</returns>
    public ValueTask ResizeAsync(int cols, int rows, CancellationToken ct = default) =>
        SendAsync(FrameResize, EncodeResizePayload(cols, rows), ct);

    /// <summary>
    /// 请求工作进程挂断终端, 调用方可继续读取退出帧
    /// </summary>
    /// <param name="ct">取消信号</param>
    /// <returns>发送任务</returns>
    public ValueTask TerminateAsync(CancellationToken ct = default) =>
        SendAsync(FrameTerminate, ReadOnlyMemory<byte>.Empty, ct);

    /// <summary>
    /// 串行写入一帧
    /// </summary>
    /// <param name="kind">帧类型</param>
    /// <param name="data">帧数据</param>
    /// <param name="ct">取消信号</param>
    /// <returns>写入任务</returns>
    private async ValueTask SendAsync(byte kind, ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await WriteFrameAsync(_input, kind, data, ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 在升级后的代理连接和工作进程间双向透传二进制流
    /// </summary>
    /// <param name="peer">对端流</param>
    /// <param name="ct">取消信号</param>
    /// <returns>任一端断开即结束的转发任务</returns>
    public async Task RelayAsync(Stream peer, CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var incoming = peer.CopyToAsync(_input, stop.Token);
        var outgoing = _output.CopyToAsync(peer, stop.Token);
        await Task.WhenAny(incoming, outgoing);
        await stop.CancelAsync();
        try
        {
            await Task.WhenAll(incoming, outgoing);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
        }
    }

    /// <summary>
    /// 关闭传输并回收本机进程
    /// </summary>
    /// <returns>关闭任务</returns>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0)
        {
            return;
        }
        _input.Dispose();
        _output.Dispose();
        if (_worker != null)
        {
            try
            {
                await _worker.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2));
            }
            catch (TimeoutException)
            {
                _worker.Kill(true);
                await _worker.WaitForExitAsync();
            }
            finally
            {
                _worker.Dispose();
            }
        }
    }
}
