using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Harbor.HostBridge;

namespace Harbor.HostAgent;

/// <summary>
/// 在 HostAgent 内执行支持双向 stdio, 无限输出与进程树中断的流式子进程会话
/// </summary>
internal static class HostProcessStreamRunner
{
    /// <summary>
    /// 允许透传给受控子进程的安全环境变量白名单
    /// </summary>
    private static readonly HashSet<string> AllowedEnvKeys = new(StringComparer.Ordinal)
    {
        "HOME",
        "USER",
        "LOGNAME",
        "LANG",
        "LC_ALL",
        "PATH",
        "TERM",
        "COLORTERM",
        "SSH_AUTH_SOCK",
        "XDG_CONFIG_HOME",
        "XDG_CACHE_HOME",
        "XDG_DATA_HOME",
        "GIT_TERMINAL_PROMPT",
        "DOTNET_CLI_TELEMETRY_OPTOUT",
        "DOTNET_NOLOGO",
        "NO_COLOR",
        "FORCE_COLOR",
        "CI",
        "CODEX_HOME",
        "GEMINI_CLI_HOME",
    };

    /// <summary>
    /// 握手启动流式子进程并在同一连接上双向转发帧直至退出或断开
    /// </summary>
    /// <param name="stream">已完成对端 UID 鉴权的 Unix 域套接字流</param>
    /// <param name="request">启动请求信封</param>
    /// <param name="ct">守护进程停止信号</param>
    /// <returns>流式会话任务</returns>
    internal static async Task RunAsync(Stream stream, HostRpcRequest request, CancellationToken ct)
    {
        var json = HostBridgeJsonContext.Default;
        HostProcessStreamStartPayload start;
        try
        {
            start = JsonSerializer.Deserialize(request.PayloadJson ?? "{}", json.HostProcessStreamStartPayload)
                ?? throw new JsonException();
            if (string.IsNullOrWhiteSpace(start.Executable) || start.Executable.Contains('\0'))
            {
                throw new HostBridgeException(400, "process_invalid_executable", "可执行程序名无效");
            }

            if (start.Uid == 0 && !start.Sudo)
            {
                throw new HostBridgeException(403, "sudo_elevation_required", "以管理员身份执行流式命令需要提权");
            }

            if (string.IsNullOrWhiteSpace(start.WorkingDirectory) || !Path.IsPathFullyQualified(start.WorkingDirectory) || !Directory.Exists(start.WorkingDirectory))
            {
                throw new HostBridgeException(400, "process_invalid_cwd", "工作目录不存在或不是绝对路径");
            }
        }
        catch (Exception ex) when (ex is JsonException or HostBridgeException)
        {
            var err = ex as HostBridgeException;
            await HostFrameCodec.WriteFrameAsync(
                stream,
                new HostRpcResponse(request.RequestId, false, err?.StatusCode ?? 400, err?.ErrorCode ?? "validation_failed", ex.Message),
                json.HostRpcResponse,
                ct).ConfigureAwait(false);
            return;
        }

        Process? process = null;
        try
        {
            var psi = BuildStartInfo(start);
            process = Process.Start(psi) ?? throw new HostBridgeException(502, "process_start_failed", "无法启动目标子进程");
        }
        catch (Exception ex) when (ex is HostBridgeException or System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            process?.Dispose();
            var err = ex as HostBridgeException;
            await HostFrameCodec.WriteFrameAsync(
                stream,
                new HostRpcResponse(request.RequestId, false, err?.StatusCode ?? 502, err?.ErrorCode ?? "process_start_failed", ex.Message),
                json.HostRpcResponse,
                ct).ConfigureAwait(false);
            return;
        }

        using (process)
        {
            await HostFrameCodec.WriteFrameAsync(
                stream,
                new HostRpcResponse(request.RequestId, true, 200, ResultJson: "{}"),
                json.HostRpcResponse,
                ct).ConfigureAwait(false);

            using var writeLock = new SemaphoreSlim(1, 1);
            using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);

            async Task SendFrameAsync(HostProcessStreamFrame frame)
            {
                await writeLock.WaitAsync(sessionCts.Token).ConfigureAwait(false);
                try
                {
                    await HostFrameCodec.WriteFrameAsync(stream, frame, json.HostProcessStreamFrame, sessionCts.Token).ConfigureAwait(false);
                }
                finally
                {
                    writeLock.Release();
                }
            }

            var stdoutTask = PumpOutputAsync(process.StandardOutput.BaseStream, "stdout", SendFrameAsync, sessionCts.Token);
            var stderrTask = PumpOutputAsync(process.StandardError.BaseStream, "stderr", SendFrameAsync, sessionCts.Token);
            var stdinTask = PumpInputAsync(stream, process, sessionCts.Token);

            try
            {
                var finished = await Task.WhenAny(stdinTask, process.WaitForExitAsync(sessionCts.Token)).ConfigureAwait(false);
                if (finished == stdinTask && !process.HasExited)
                {
                    KillProcessTree(process, 15);
                    await Task.WhenAny(process.WaitForExitAsync(CancellationToken.None), Task.Delay(1500, CancellationToken.None)).ConfigureAwait(false);
                    if (!process.HasExited)
                    {
                        KillProcessTree(process, 9);
                    }
                }

                await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                await SendFrameAsync(new HostProcessStreamFrame("exit", ExitCode: process.ExitCode)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
            {
                if (!process.HasExited)
                {
                    KillProcessTree(process, 9);
                }
            }
            finally
            {
                await sessionCts.CancelAsync().ConfigureAwait(false);
                await Task.WhenAll(stdoutTask, stderrTask, stdinTask).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    /// <summary>
    /// 构造受控子进程启动信息并在必要时降权至调用者 Linux 用户身份
    /// </summary>
    /// <param name="start">流式进程启动载荷</param>
    /// <returns>配置完成的 ProcessStartInfo</returns>
    private static ProcessStartInfo BuildStartInfo(HostProcessStreamStartPayload start)
    {
        var currentUid = LinuxPeerCredentials.GetCurrentEffectiveUid();
        var passwd = new LinuxPasswdReader(shadowPath: null);
        var lookupUid = start.Uid > 0 ? start.Uid : checked((int)currentUid);
        var targetUser = OperatingSystem.IsLinux() ? passwd.FindByUid(lookupUid) : null;
        string? runAsUser = null;
        if (OperatingSystem.IsLinux() && currentUid == 0 && start.Uid > 0)
        {
            if (targetUser is null || string.IsNullOrWhiteSpace(targetUser.Username))
            {
                throw new HostBridgeException(403, "process_uid_not_found", $"未找到目标 Linux UID {start.Uid}");
            }

            runAsUser = targetUser.Username;
        }

        var targetHome = !string.IsNullOrWhiteSpace(targetUser?.HomeDirectory) ? targetUser!.HomeDirectory : null;
        var resolvedPathVar = BuildEffectivePath(start.Environment, targetHome);
        var resolvedExecutable = ResolveExecutable(start.Executable, resolvedPathVar);

        ProcessStartInfo psi;
        if (runAsUser is not null && File.Exists("/usr/sbin/runuser"))
        {
            psi = new ProcessStartInfo("/usr/sbin/runuser")
            {
                WorkingDirectory = start.WorkingDirectory,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("-u");
            psi.ArgumentList.Add(runAsUser);
            psi.ArgumentList.Add("--");
            psi.ArgumentList.Add(resolvedExecutable);
        }
        else if (runAsUser is not null && File.Exists("/bin/su"))
        {
            psi = new ProcessStartInfo("/bin/su")
            {
                WorkingDirectory = start.WorkingDirectory,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("-s");
            psi.ArgumentList.Add(resolvedExecutable);
            psi.ArgumentList.Add(runAsUser);
        }
        else
        {
            psi = new ProcessStartInfo(resolvedExecutable)
            {
                WorkingDirectory = start.WorkingDirectory,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
        }

        foreach (var arg in start.Arguments ?? [])
        {
            psi.ArgumentList.Add(arg);
        }

        HostEnvironmentSanitizer.Sanitize(psi);
        if (targetHome is not null)
        {
            psi.Environment["HOME"] = targetHome;
        }

        if (!string.IsNullOrWhiteSpace(targetUser?.Username))
        {
            psi.Environment["USER"] = targetUser.Username;
            psi.Environment["LOGNAME"] = targetUser.Username;
        }

        if (start.Environment is not null)
        {
            foreach (var pair in start.Environment)
            {
                if (AllowedEnvKeys.Contains(pair.Key) && !pair.Value.Contains('\0'))
                {
                    psi.Environment[pair.Key] = pair.Value;
                }
            }
        }

        psi.Environment["PATH"] = resolvedPathVar;
        return psi;
    }

    /// <summary>
    /// 构建包含目标用户个人工具目录与系统工具链的受控 PATH 变量
    /// </summary>
    /// <param name="requestedEnv">请求附带的环境变量字典</param>
    /// <param name="targetHome">目标 Linux 用户主目录</param>
    /// <returns>合并去重后的 PATH 字符串</returns>
    private static string BuildEffectivePath(Dictionary<string, string>? requestedEnv, string? targetHome)
    {
        var entries = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(string? dir)
        {
            if (string.IsNullOrWhiteSpace(dir) || dir.Contains('\0'))
            {
                return;
            }

            if (seen.Add(dir))
            {
                entries.Add(dir);
            }
        }

        if (targetHome is not null)
        {
            Add(Path.Combine(targetHome, ".local", "bin"));
            Add(Path.Combine(targetHome, "bin"));
        }

        if (requestedEnv is not null && requestedEnv.TryGetValue("PATH", out var reqPath) && !string.IsNullOrWhiteSpace(reqPath))
        {
            foreach (var dir in reqPath.Split(':', StringSplitOptions.RemoveEmptyEntries))
            {
                Add(dir);
            }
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

        return string.Join(':', entries);
    }

    /// <summary>
    /// 将裸可执行程序名在有效 PATH 目录中解析为绝对路径
    /// </summary>
    /// <param name="executable">原始可执行程序名或绝对路径</param>
    /// <param name="pathVar">有效 PATH 搜索变量</param>
    /// <returns>解析后的绝对路径或原始名称</returns>
    private static string ResolveExecutable(string executable, string pathVar)
    {
        if (Path.IsPathFullyQualified(executable) || executable.Contains('/') || executable.Contains('\\'))
        {
            return executable;
        }

        foreach (var dir in pathVar.Split(':', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir, executable);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return executable;
    }

    /// <summary>
    /// 持续读取子进程输出管道并封装为协议帧发往对端
    /// </summary>
    /// <param name="source">标准输出或错误流</param>
    /// <param name="kind">帧类型标识</param>
    /// <param name="send">线程安全写帧回调</param>
    /// <param name="ct">取消信号</param>
    /// <returns>输出转发任务</returns>
    private static async Task PumpOutputAsync(Stream source, string kind, Func<HostProcessStreamFrame, Task> send, CancellationToken ct)
    {
        var buffer = new byte[16384];
        try
        {
            while (true)
            {
                var read = await source.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                await send(new HostProcessStreamFrame(kind, Convert.ToBase64String(buffer, 0, read), IsBase64: true)).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
        }
    }

    /// <summary>
    /// 持续读取来自内核的输入或信号帧并投递给目标子进程
    /// </summary>
    /// <param name="stream">套接字流</param>
    /// <param name="process">目标子进程</param>
    /// <param name="ct">取消信号</param>
    /// <returns>输入转发任务</returns>
    private static async Task PumpInputAsync(Stream stream, Process process, CancellationToken ct)
    {
        var json = HostBridgeJsonContext.Default;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var frame = await HostFrameCodec.ReadFrameAsync(stream, json.HostProcessStreamFrame, ct).ConfigureAwait(false);
                if (frame is null)
                {
                    break;
                }

                if (frame.Kind == "stdin" && frame.Data is not null)
                {
                    var bytes = frame.IsBase64 ? Convert.FromBase64String(frame.Data) : Encoding.UTF8.GetBytes(frame.Data);
                    await process.StandardInput.BaseStream.WriteAsync(bytes, ct).ConfigureAwait(false);
                    await process.StandardInput.BaseStream.FlushAsync(ct).ConfigureAwait(false);
                }
                else if (frame.Kind == "eof")
                {
                    try
                    {
                        process.StandardInput.Close();
                    }
                    catch (IOException)
                    {
                    }
                }
                else if (frame.Kind == "signal")
                {
                    var sig = frame.Signal is 2 or 9 or 15 ? frame.Signal.Value : 15;
                    KillProcessTree(process, sig);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or FormatException)
        {
        }
    }

    /// <summary>
    /// 向子进程及其全部后代进程投递指定 POSIX 信号
    /// </summary>
    /// <param name="process">目标进程</param>
    /// <param name="signal">信号编号 (2, 9 或 15)</param>
    private static void KillProcessTree(Process process, int signal)
    {
        try
        {
            if (process.HasExited)
            {
                return;
            }

            if (signal == 9)
            {
                process.Kill(entireProcessTree: true);
                return;
            }

            if (OperatingSystem.IsLinux() && File.Exists("/bin/kill"))
            {
                var flag = signal == 2 ? "-INT" : "-TERM";
                using var killer = Process.Start(new ProcessStartInfo("/bin/kill")
                {
                    UseShellExecute = false,
                    ArgumentList = { flag, process.Id.ToString(CultureInfo.InvariantCulture) },
                });
                killer?.WaitForExit(1000);
            }
            else
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
    }
}
