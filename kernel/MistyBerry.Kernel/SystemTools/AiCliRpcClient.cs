using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using MistyBerry.HostBridge;

namespace MistyBerry.Kernel.SystemTools;

/// <summary>
/// 提供跨 UID 的 Native AOT CLI 子进程执行与双向 stdio JSON-RPC 2.0 通信封装
/// </summary>
internal sealed class AiCliRpcClient : IAsyncDisposable
{
    /// <summary>
    /// 保护底层写入流并发安全的信号量
    /// </summary>
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    /// <summary>
    /// 按出站请求序号登记的等待响应表
    /// </summary>
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement>> _pending = new();

    /// <summary>
    /// 取消后台读取循环的令牌源
    /// </summary>
    private readonly CancellationTokenSource _readerCts = new();

    /// <summary>
    /// 可选通知与服务端请求回调
    /// </summary>
    private readonly Func<JsonElement, CancellationToken, Task>? _onFrame;

    /// <summary>
    /// 直接启动模式下的本地子进程
    /// </summary>
    private readonly Process? _process;

    /// <summary>
    /// 经 HostAgent 流式桥接模式下的默认共享认证令牌
    /// </summary>
    internal static string? DefaultHostAgentAuthToken { get; set; }

    /// <summary>
    /// 经 HostAgent 流式桥接模式下的 Unix 域套接字流
    /// </summary>
    private readonly NetworkStream? _hostStream;

    /// <summary>
    /// 后台持续消费子进程输出帧的任务
    /// </summary>
    private readonly Task _readerTask;

    /// <summary>
    /// 当 CLI 退出或读流断开时完成, 防止在启动成功后无限等待终态
    /// </summary>
    internal Task Completion => _readerTask;

    /// <summary>
    /// 递增的 JSON-RPC 请求序号
    /// </summary>
    private long _nextId;

    /// <summary>
    /// 跨 UID 模式下用于拼接 stdout 分片字节的缓冲
    /// </summary>
    private readonly List<byte> _stdoutBuffer = [];

    /// <summary>
    /// 使用本地子进程实例初始化 RPC 客户端
    /// </summary>
    /// <param name="process">已启动的本地子进程</param>
    /// <param name="onFrame">可选通知回调</param>
    private AiCliRpcClient(Process process, Func<JsonElement, CancellationToken, Task>? onFrame)
    {
        _process = process;
        _onFrame = onFrame;
        _readerTask = Task.Run(() => ReadLocalProcessAsync(process, _readerCts.Token));
    }

    /// <summary>
    /// 使用 HostAgent 流式连接初始化跨 UID RPC 客户端
    /// </summary>
    /// <param name="hostStream">已完成握手的 HostAgent 流</param>
    /// <param name="onFrame">可选通知回调</param>
    private AiCliRpcClient(NetworkStream hostStream, Func<JsonElement, CancellationToken, Task>? onFrame)
    {
        _hostStream = hostStream;
        _onFrame = onFrame;
        _readerTask = Task.Run(() => ReadHostStreamAsync(hostStream, _readerCts.Token));
    }

    /// <summary>
    /// 启动受控 CLI JSON-RPC 会话 (同 UID 直接拉起, 跨 UID 自动经 HostAgent runuser 降权)
    /// </summary>
    /// <param name="hostAgentSocketPath">HostAgent Unix 域套接字路径</param>
    /// <param name="actor">目标 Linux 用户上下文</param>
    /// <param name="executable">CLI 可执行文件绝对路径</param>
    /// <param name="arguments">启动参数数组</param>
    /// <param name="workingDirectory">工作目录绝对路径</param>
    /// <param name="onFrame">可选通知回调</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>就绪的 RPC 客户端</returns>
    internal static async Task<AiCliRpcClient> StartAsync(
        string hostAgentSocketPath,
        AiCliActor actor,
        string executable,
        string[] arguments,
        string workingDirectory,
        Func<JsonElement, CancellationToken, Task>? onFrame,
        CancellationToken ct)
    {
        var currentUid = LinuxPeerCredentials.GetCurrentEffectiveUid();
        var pathVar = BuildPathVar(actor.HomeDirectory);
        if (!OperatingSystem.IsLinux() || currentUid == actor.LinuxUid)
        {
            var psi = new ProcessStartInfo(executable)
            {
                WorkingDirectory = workingDirectory,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var arg in arguments)
            {
                psi.ArgumentList.Add(arg);
            }

            HostEnvironmentSanitizer.Sanitize(psi);
            if (!string.IsNullOrWhiteSpace(actor.HomeDirectory))
            {
                psi.Environment["HOME"] = actor.HomeDirectory;
            }

            if (!string.IsNullOrWhiteSpace(actor.Username))
            {
                psi.Environment["USER"] = actor.Username;
                psi.Environment["LOGNAME"] = actor.Username;
            }

            psi.Environment["PATH"] = pathVar;
            var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start CLI process");
            _ = DrainIgnoredStreamAsync(process.StandardError.BaseStream);
            return new AiCliRpcClient(process, onFrame);
        }

        var env = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["PATH"] = pathVar,
        };
        if (!string.IsNullOrWhiteSpace(actor.HomeDirectory))
        {
            env["HOME"] = actor.HomeDirectory;
        }

        if (!string.IsNullOrWhiteSpace(actor.Username))
        {
            env["USER"] = actor.Username;
            env["LOGNAME"] = actor.Username;
        }

        var stream = await OpenHostProcessStreamAsync(
            hostAgentSocketPath,
            checked((int)actor.LinuxUid),
            actor.SudoActive,
            workingDirectory,
            executable,
            arguments,
            env,
            ct).ConfigureAwait(false);
        return new AiCliRpcClient(stream, onFrame);
    }

    /// <summary>
    /// 一次性执行 CLI 命令并返回标准输出与退出码
    /// </summary>
    /// <param name="hostAgentSocketPath">HostAgent Unix 域套接字路径</param>
    /// <param name="actor">目标 Linux 用户上下文</param>
    /// <param name="executable">可执行文件绝对路径</param>
    /// <param name="arguments">参数列表</param>
    /// <param name="workingDirectory">工作目录</param>
    /// <param name="timeout">超时时间</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>退出码, 标准输出与标准错误</returns>
    internal static async Task<(int ExitCode, string Stdout, string Stderr)> RunOnceAsync(
        string hostAgentSocketPath,
        AiCliActor actor,
        string executable,
        string[] arguments,
        string workingDirectory,
        TimeSpan timeout,
        CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(timeout);
        var currentUid = LinuxPeerCredentials.GetCurrentEffectiveUid();
        var pathVar = BuildPathVar(actor.HomeDirectory);

        if (!OperatingSystem.IsLinux() || currentUid == actor.LinuxUid)
        {
            var psi = new ProcessStartInfo(executable)
            {
                WorkingDirectory = workingDirectory,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var arg in arguments)
            {
                psi.ArgumentList.Add(arg);
            }

            HostEnvironmentSanitizer.Sanitize(psi);
            if (!string.IsNullOrWhiteSpace(actor.HomeDirectory))
            {
                psi.Environment["HOME"] = actor.HomeDirectory;
            }

            if (!string.IsNullOrWhiteSpace(actor.Username))
            {
                psi.Environment["USER"] = actor.Username;
                psi.Environment["LOGNAME"] = actor.Username;
            }

            psi.Environment["PATH"] = pathVar;
            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start CLI process");
            proc.StandardInput.Close();
            try
            {
                var stdoutTask = proc.StandardOutput.ReadToEndAsync(linked.Token);
                var stderrTask = proc.StandardError.ReadToEndAsync(linked.Token);
                await proc.WaitForExitAsync(linked.Token).ConfigureAwait(false);
                var stdout = await stdoutTask.ConfigureAwait(false);
                var stderr = await stderrTask.ConfigureAwait(false);
                return (proc.ExitCode, stdout, stderr);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    proc.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }

                throw;
            }
        }

        var env = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["PATH"] = pathVar,
        };
        if (!string.IsNullOrWhiteSpace(actor.HomeDirectory))
        {
            env["HOME"] = actor.HomeDirectory;
        }

        if (!string.IsNullOrWhiteSpace(actor.Username))
        {
            env["USER"] = actor.Username;
            env["LOGNAME"] = actor.Username;
        }

        await using var stream = await OpenHostProcessStreamAsync(
            hostAgentSocketPath,
            checked((int)actor.LinuxUid),
            actor.SudoActive,
            workingDirectory,
            executable,
            arguments,
            env,
            linked.Token).ConfigureAwait(false);
        await HostFrameCodec.WriteFrameAsync(
            stream,
            new HostProcessStreamFrame("eof"),
            HostBridgeJsonContext.Default.HostProcessStreamFrame,
            linked.Token).ConfigureAwait(false);

        using var stdoutMs = new MemoryStream();
        using var stderrMs = new MemoryStream();
        var exitCode = -1;
        while (true)
        {
            var frame = await HostFrameCodec.ReadFrameAsync(
                stream,
                HostBridgeJsonContext.Default.HostProcessStreamFrame,
                linked.Token).ConfigureAwait(false);
            if (frame is null)
            {
                break;
            }

            if (frame.Kind == "stdout" && frame.Data is not null)
            {
                var bytes = frame.IsBase64 ? Convert.FromBase64String(frame.Data) : Encoding.UTF8.GetBytes(frame.Data);
                if (stdoutMs.Length + bytes.Length <= 2 * 1024 * 1024)
                {
                    stdoutMs.Write(bytes);
                }
            }
            else if (frame.Kind == "stderr" && frame.Data is not null)
            {
                var bytes = frame.IsBase64 ? Convert.FromBase64String(frame.Data) : Encoding.UTF8.GetBytes(frame.Data);
                if (stderrMs.Length + bytes.Length <= 512 * 1024)
                {
                    stderrMs.Write(bytes);
                }
            }
            else if (frame.Kind == "exit")
            {
                exitCode = frame.ExitCode ?? -1;
                break;
            }
        }

        return (exitCode, Encoding.UTF8.GetString(stdoutMs.ToArray()), Encoding.UTF8.GetString(stderrMs.ToArray()));
    }

    /// <summary>
    /// 启动流式 CLI 命令并逐行回调标准输出, 取消或结束时主动终止子进程树
    /// </summary>
    /// <param name="hostAgentSocketPath">HostAgent Unix 域套接字路径</param>
    /// <param name="actor">目标 Linux 用户上下文</param>
    /// <param name="executable">可执行文件绝对路径</param>
    /// <param name="arguments">参数列表</param>
    /// <param name="workingDirectory">工作目录</param>
    /// <param name="onStdoutLine">每读取一行标准输出时触发的异步回调</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>退出码与截断后的标准错误文本</returns>
    internal static async Task<(int ExitCode, string Stderr)> StreamLinesAsync(
        string hostAgentSocketPath,
        AiCliActor actor,
        string executable,
        string[] arguments,
        string workingDirectory,
        Func<string, CancellationToken, Task> onStdoutLine,
        CancellationToken ct)
    {
        var currentUid = LinuxPeerCredentials.GetCurrentEffectiveUid();
        var pathVar = BuildPathVar(actor.HomeDirectory);
        var stderrBuf = new StringBuilder();

        if (!OperatingSystem.IsLinux() || currentUid == actor.LinuxUid)
        {
            var psi = new ProcessStartInfo(executable)
            {
                WorkingDirectory = workingDirectory,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var arg in arguments)
            {
                psi.ArgumentList.Add(arg);
            }

            HostEnvironmentSanitizer.Sanitize(psi);
            if (!string.IsNullOrWhiteSpace(actor.HomeDirectory))
            {
                psi.Environment["HOME"] = actor.HomeDirectory;
            }

            if (!string.IsNullOrWhiteSpace(actor.Username))
            {
                psi.Environment["USER"] = actor.Username;
                psi.Environment["LOGNAME"] = actor.Username;
            }

            psi.Environment["PATH"] = pathVar;
            using (var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start CLI process"))
            {
                proc.StandardInput.Close();
                using (ct.Register(() =>
                {
                    try
                    {
                        if (!proc.HasExited)
                        {
                            proc.Kill(entireProcessTree: true);
                        }
                    }
                    catch (InvalidOperationException)
                    {
                    }
                }))
                {
                    var stderrTask = Task.Run(async () =>
                    {
                        var buffer = new char[1024];
                        try
                        {
                            while (true)
                            {
                                var read = await proc.StandardError.ReadAsync(buffer.AsMemory(), CancellationToken.None).ConfigureAwait(false);
                                if (read <= 0)
                                {
                                    break;
                                }

                                lock (stderrBuf)
                                {
                                    if (stderrBuf.Length < 4096)
                                    {
                                        var take = Math.Min(read, 4096 - stderrBuf.Length);
                                        stderrBuf.Append(buffer, 0, take);
                                    }
                                }
                            }
                        }
                        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
                        {
                        }
                    });

                    try
                    {
                        while (await proc.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
                        {
                            await onStdoutLine(line, ct).ConfigureAwait(false);
                        }

                        ct.ThrowIfCancellationRequested();
                        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
                        await stderrTask.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                        return (proc.ExitCode, stderrBuf.ToString().Trim());
                    }
                    catch
                    {
                        try
                        {
                            if (!proc.HasExited)
                            {
                                proc.Kill(entireProcessTree: true);
                            }

                            proc.WaitForExit(1000);
                        }
                        catch (InvalidOperationException)
                        {
                        }

                        await stderrTask.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                        throw;
                    }
                }
            }
        }

        var env = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["PATH"] = pathVar,
        };
        if (!string.IsNullOrWhiteSpace(actor.HomeDirectory))
        {
            env["HOME"] = actor.HomeDirectory;
        }

        if (!string.IsNullOrWhiteSpace(actor.Username))
        {
            env["USER"] = actor.Username;
            env["LOGNAME"] = actor.Username;
        }

        await using (var stream = await OpenHostProcessStreamAsync(
            hostAgentSocketPath,
            checked((int)actor.LinuxUid),
            actor.SudoActive,
            workingDirectory,
            executable,
            arguments,
            env,
            ct).ConfigureAwait(false))
        {
            var exitCode = 0;
            var stdoutBytes = new List<byte>();
            try
            {
                await HostFrameCodec.WriteFrameAsync(
                    stream,
                    new HostProcessStreamFrame("eof"),
                    HostBridgeJsonContext.Default.HostProcessStreamFrame,
                    ct).ConfigureAwait(false);

                while (true)
                {
                    var frame = await HostFrameCodec.ReadFrameAsync(
                        stream,
                        HostBridgeJsonContext.Default.HostProcessStreamFrame,
                        ct).ConfigureAwait(false);
                    if (frame is null)
                    {
                        break;
                    }

                    if (frame.Kind == "stdout" && frame.Data is not null)
                    {
                        var bytes = frame.IsBase64 ? Convert.FromBase64String(frame.Data) : Encoding.UTF8.GetBytes(frame.Data);
                        foreach (var b in bytes)
                        {
                            if (b == (byte)'\n')
                            {
                                var line = Encoding.UTF8.GetString(stdoutBytes.ToArray());
                                stdoutBytes.Clear();
                                await onStdoutLine(line, ct).ConfigureAwait(false);
                            }
                            else if (stdoutBytes.Count < 4 * 1024 * 1024)
                            {
                                stdoutBytes.Add(b);
                            }
                        }
                    }
                    else if (frame.Kind == "stderr" && frame.Data is not null)
                    {
                        var bytes = frame.IsBase64 ? Convert.FromBase64String(frame.Data) : Encoding.UTF8.GetBytes(frame.Data);
                        if (stderrBuf.Length < 4096)
                        {
                            stderrBuf.Append(Encoding.UTF8.GetString(bytes));
                        }
                    }
                    else if (frame.Kind == "exit")
                    {
                        exitCode = frame.ExitCode ?? -1;
                        break;
                    }
                }

                if (stdoutBytes.Count > 0)
                {
                    await onStdoutLine(Encoding.UTF8.GetString(stdoutBytes.ToArray()), ct).ConfigureAwait(false);
                }

                return (exitCode, stderrBuf.ToString().Trim());
            }
            catch
            {
                try
                {
                    await HostFrameCodec.WriteFrameAsync(
                        stream,
                        new HostProcessStreamFrame("signal", Signal: 15),
                        HostBridgeJsonContext.Default.HostProcessStreamFrame,
                        CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException)
                {
                }

                throw;
            }
        }
    }

    /// <summary>
    /// 构造包含目标用户个人工具目录的有效 PATH 字符串
    /// </summary>
    /// <param name="homeDirectory">Linux 用户主目录</param>
    /// <returns>去重拼接后的 PATH</returns>
    internal static string BuildPathVar(string? homeDirectory)
    {
        var dirs = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(string? dir)
        {
            if (!string.IsNullOrWhiteSpace(dir) && seen.Add(dir))
            {
                dirs.Add(dir);
            }
        }

        if (!string.IsNullOrWhiteSpace(homeDirectory))
        {
            Add(Path.Combine(homeDirectory, ".local", "bin"));
            Add(Path.Combine(homeDirectory, "bin"));
        }

        var current = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in current.Split(':', StringSplitOptions.RemoveEmptyEntries))
        {
            Add(dir);
        }

        foreach (var dir in new[]
                 {
                     "/usr/local/sbin",
                     "/usr/local/bin",
                     "/usr/sbin",
                     "/usr/bin",
                     "/sbin",
                     "/bin",
                     "/home/hope/.local/bin",
                     "/home/hope/infrastructure/toolchains/node-v24.22.2-linux-x64/bin",
                     "/home/hope/infrastructure/toolchains/dotnet",
                 })
        {
            Add(dir);
        }

        return string.Join(':', dirs);
    }

    /// <summary>
    /// 发送 JSON-RPC 请求并等待匹配序号的响应对象
    /// </summary>
    /// <param name="method">JSON-RPC 方法名</param>
    /// <param name="writeParams">写入 params 对象的委托</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>克隆后的 result JSON 元素</returns>
    internal async Task<JsonElement> RequestAsync(
        string method,
        Action<Utf8JsonWriter> writeParams,
        CancellationToken ct)
    {
        var id = Interlocked.Increment(ref _nextId);
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;

        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", "2.0");
            writer.WriteNumber("id", id);
            writer.WriteString("method", method);
            writer.WritePropertyName("params");
            writeParams(writer);
            writer.WriteEndObject();
        }

        try
        {
            await SendRawLineAsync(ms.ToArray(), ct).ConfigureAwait(false);
            using var reg = ct.Register(() => tcs.TrySetCanceled(ct));
            return await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    /// <summary>
    /// 发送无返回值的 JSON-RPC 通知或回复帧
    /// </summary>
    /// <param name="writeFrame">写入完整 JSON 对象的委托</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>写入任务</returns>
    internal async Task SendFrameAsync(Action<Utf8JsonWriter> writeFrame, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms))
        {
            writeFrame(writer);
        }

        await SendRawLineAsync(ms.ToArray(), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 释放子进程树或宿主机流连接
    /// </summary>
    /// <returns>异步释放值任务</returns>
    public async ValueTask DisposeAsync()
    {
        await _readerCts.CancelAsync().ConfigureAwait(false);
        if (_process is not null)
        {
            try
            {
                if (!_process.HasExited)
                {
                    _process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
            }

            _process.Dispose();
        }

        if (_hostStream is not null)
        {
            try
            {
                await HostFrameCodec.WriteFrameAsync(
                    _hostStream,
                    new HostProcessStreamFrame("signal", Signal: 15),
                    HostBridgeJsonContext.Default.HostProcessStreamFrame,
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
            }

            await _hostStream.DisposeAsync().ConfigureAwait(false);
        }

        await _readerTask.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        foreach (var pair in _pending)
        {
            if (_pending.TryRemove(pair.Key, out var tcs))
            {
                tcs.TrySetCanceled();
            }
        }

        _writeLock.Dispose();
        _readerCts.Dispose();
    }

    /// <summary>
    /// 向子进程标准输入写入单行 JSON 并附带换行符
    /// </summary>
    /// <param name="jsonBytes">UTF-8 JSON 字节</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>写入任务</returns>
    private async Task SendRawLineAsync(byte[] jsonBytes, CancellationToken ct)
    {
        var line = new byte[jsonBytes.Length + 1];
        Buffer.BlockCopy(jsonBytes, 0, line, 0, jsonBytes.Length);
        line[^1] = (byte)'\n';

        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_process is not null)
            {
                await _process.StandardInput.BaseStream.WriteAsync(line, ct).ConfigureAwait(false);
                await _process.StandardInput.BaseStream.FlushAsync(ct).ConfigureAwait(false);
            }
            else if (_hostStream is not null)
            {
                await HostFrameCodec.WriteFrameAsync(
                    _hostStream,
                    new HostProcessStreamFrame("stdin", Convert.ToBase64String(line), IsBase64: true),
                    HostBridgeJsonContext.Default.HostProcessStreamFrame,
                    ct).ConfigureAwait(false);
            }
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>
    /// 循环读取本地子进程标准输出 JSON 行
    /// </summary>
    /// <param name="process">本地子进程</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>读取任务</returns>
    private async Task ReadLocalProcessAsync(Process process, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var line = await process.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null)
                {
                    break;
                }

                await HandleLineAsync(line, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
        }
        finally
        {
            FailAllPending("CLI process closed");
        }
    }

    /// <summary>
    /// 循环读取 HostAgent 流式帧并按换行切分处理 JSON 行
    /// </summary>
    /// <param name="stream">HostAgent 流</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>读取任务</returns>
    private async Task ReadHostStreamAsync(NetworkStream stream, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var frame = await HostFrameCodec.ReadFrameAsync(
                    stream,
                    HostBridgeJsonContext.Default.HostProcessStreamFrame,
                    ct).ConfigureAwait(false);
                if (frame is null || frame.Kind == "exit")
                {
                    break;
                }

                if (frame.Kind != "stdout" || frame.Data is null)
                {
                    continue;
                }

                var bytes = frame.IsBase64 ? Convert.FromBase64String(frame.Data) : Encoding.UTF8.GetBytes(frame.Data);
                foreach (var b in bytes)
                {
                    if (b == (byte)'\n')
                    {
                        var line = Encoding.UTF8.GetString(_stdoutBuffer.ToArray());
                        _stdoutBuffer.Clear();
                        await HandleLineAsync(line, ct).ConfigureAwait(false);
                    }
                    else if (_stdoutBuffer.Count < 4 * 1024 * 1024)
                    {
                        _stdoutBuffer.Add(b);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or FormatException)
        {
        }
        finally
        {
            FailAllPending("CLI host stream closed");
        }
    }

    /// <summary>
    /// 解析并分发单行 JSON-RPC 帧
    /// </summary>
    /// <param name="rawLine">原始行文本</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>分发任务</returns>
    private async Task HandleLineAsync(string rawLine, CancellationToken ct)
    {
        var trimmed = rawLine.Trim();
        if (!trimmed.StartsWith('{'))
        {
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            var root = doc.RootElement.Clone();
            var hasMethod = root.TryGetProperty("method", out var methodEl) && methodEl.ValueKind == JsonValueKind.String;
            var hasId = root.TryGetProperty("id", out var idEl);

            if (!hasMethod && hasId && idEl.ValueKind == JsonValueKind.Number && idEl.TryGetInt64(out var responseId) &&
                _pending.TryRemove(responseId, out var tcs))
            {
                if (root.TryGetProperty("error", out var errorEl) && errorEl.ValueKind == JsonValueKind.Object)
                {
                    var message = errorEl.GetString("message") ?? "CLI RPC error";
                    tcs.TrySetException(new InvalidOperationException(message));
                }
                else if (root.TryGetProperty("result", out var resultEl))
                {
                    tcs.TrySetResult(resultEl.Clone());
                }
                else
                {
                    tcs.TrySetResult(default);
                }

                return;
            }

            if (_onFrame is not null)
            {
                await _onFrame(root, ct).ConfigureAwait(false);
            }
        }
        catch (JsonException)
        {
        }
    }

    /// <summary>
    /// 断开时将全部等待中的 RPC 请求标记为失败
    /// </summary>
    /// <param name="message">错误说明</param>
    private void FailAllPending(string message)
    {
        foreach (var pair in _pending)
        {
            if (_pending.TryRemove(pair.Key, out var tcs))
            {
                tcs.TrySetException(new IOException(message));
            }
        }
    }

    /// <summary>
    /// 排空并丢弃本地子进程标准错误防止管道写满阻塞
    /// </summary>
    /// <param name="stream">标准错误流</param>
    /// <returns>后台排空任务</returns>
    private static async Task DrainIgnoredStreamAsync(Stream stream)
    {
        var buffer = new byte[4096];
        try
        {
            while (await stream.ReadAsync(buffer.AsMemory()).ConfigureAwait(false) > 0)
            {
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
        }
    }

    /// <summary>
    /// 连接 HostAgent Unix 域套接字并完成 host.process.stream 握手
    /// </summary>
    /// <param name="socketPath">HostAgent 套接字路径</param>
    /// <param name="uid">目标 Linux UID</param>
    /// <param name="sudo">是否处于 sudo 提权状态</param>
    /// <param name="cwd">工作目录</param>
    /// <param name="executable">可执行文件路径</param>
    /// <param name="arguments">参数列表</param>
    /// <param name="env">受控环境变量</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完成握手的网络流</returns>
    private static async Task<NetworkStream> OpenHostProcessStreamAsync(
        string socketPath,
        int uid,
        bool sudo,
        string cwd,
        string executable,
        string[] arguments,
        Dictionary<string, string> env,
        CancellationToken ct)
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        NetworkStream? stream = null;
        try
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), ct).ConfigureAwait(false);
            stream = new NetworkStream(socket, ownsSocket: true);
            var json = HostBridgeJsonContext.Default;
            var payload = new HostProcessStreamStartPayload(uid, sudo, cwd, executable, arguments, env);
            var request = new HostRpcRequest(
                Guid.NewGuid().ToString("N"),
                "host.process.stream",
                JsonSerializer.Serialize(payload, json.HostProcessStreamStartPayload),
                DefaultHostAgentAuthToken);
            await HostFrameCodec.WriteFrameAsync(stream, request, json.HostRpcRequest, ct).ConfigureAwait(false);
            var response = await HostFrameCodec.ReadFrameAsync(stream, json.HostRpcResponse, ct).ConfigureAwait(false);
            if (response is null || !response.Ok)
            {
                throw new HostBridgeException(
                    response?.StatusCode ?? 503,
                    response?.ErrorCode ?? "host_stream_failed",
                    response?.ErrorMessage ?? "HostAgent process stream failed");
            }

            return stream;
        }
        catch
        {
            stream?.Dispose();
            socket.Dispose();
            throw;
        }
    }
}

/// <summary>
/// 描述执行本机 CLI 操作的目标 Linux 用户身份快照
/// </summary>
/// <param name="AccountId">MistyBerry 账号雪花标识</param>
/// <param name="LinuxUid">目标 Linux 数字 UID</param>
/// <param name="Username">目标 Linux 用户名</param>
/// <param name="HomeDirectory">目标 Linux 用户主目录</param>
/// <param name="SudoActive">是否处于短时 sudo 提权状态</param>
internal sealed record AiCliActor(
    long AccountId,
    uint LinuxUid,
    string Username,
    string HomeDirectory,
    bool SudoActive);
