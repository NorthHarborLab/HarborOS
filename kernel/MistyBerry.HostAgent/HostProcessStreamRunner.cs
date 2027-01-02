using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using MistyBerry.HostBridge;

namespace MistyBerry.HostAgent;

/// <summary>
/// 表示带自动临时目录清理能力的子进程隔离启动上下文
/// </summary>
/// <param name="StartInfo">配置完成的进程启动对象</param>
/// <param name="TempCleanroomRoot">需要在退出后递归清理的沙箱临时根目录</param>
public sealed class PreparedProcessLaunch(ProcessStartInfo StartInfo, string? TempCleanroomRoot) : IDisposable
{
    /// <summary>
    /// 获取已配置完成的进程启动对象
    /// </summary>
    public ProcessStartInfo StartInfo { get; } = StartInfo;

    /// <summary>
    /// 获取可选临时沙箱根目录路径
    /// </summary>
    public string? TempCleanroomRoot { get; } = TempCleanroomRoot;

    /// <summary>
    /// 递归清理隔离沙箱创建的临时目录树
    /// </summary>
    public void Dispose()
    {
        if (string.IsNullOrWhiteSpace(TempCleanroomRoot) || !Directory.Exists(TempCleanroomRoot))
        {
            return;
        }

        try
        {
            if (OperatingSystem.IsLinux())
            {
                foreach (var dir in Directory.EnumerateDirectories(TempCleanroomRoot, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                    }
                }

                try
                {
                    File.SetUnixFileMode(TempCleanroomRoot, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }

            Directory.Delete(TempCleanroomRoot, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>
/// 在 HostAgent 内执行支持双向 stdio, Bubblewrap 无污染沙箱, cgroup v2 配额与进程树中断的流式子进程会话
/// </summary>
public static class HostProcessStreamRunner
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
    /// Bubblewrap 沙箱内只读挂载的系统基础目录与只读配置文件列表
    /// </summary>
    private static readonly string[] BaseSystemReadOnlyBinds =
    [
        "/usr",
        "/lib",
        "/lib64",
        "/bin",
        "/sbin",
        "/etc/alternatives",
        "/etc/ld.so.cache",
        "/etc/ld.so.conf",
        "/etc/ld.so.conf.d",
        "/etc/ssl",
        "/etc/ca-certificates",
    ];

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

            if (start.Uid < 0)
            {
                throw new HostBridgeException(400, "process_invalid_uid", "目标 Linux UID 不能为负数");
            }

            if (start.Uid == 0 && !start.Sudo)
            {
                throw new HostBridgeException(403, "sudo_elevation_required", "以管理员身份执行流式命令需要提权");
            }

            if (start.Cleanroom is not { Enabled: true } &&
                (string.IsNullOrWhiteSpace(start.WorkingDirectory) ||
                 !Path.IsPathFullyQualified(start.WorkingDirectory) ||
                 !Directory.Exists(start.WorkingDirectory)))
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

        PreparedProcessLaunch? prepared = null;
        Process? process = null;
        try
        {
            prepared = BuildPreparedStartInfo(start);
            process = Process.Start(prepared.StartInfo) ?? throw new HostBridgeException(502, "process_start_failed", "无法启动目标子进程");
        }
        catch (Exception ex) when (ex is HostBridgeException or System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            process?.Dispose();
            prepared?.Dispose();
            var err = ex as HostBridgeException;
            await HostFrameCodec.WriteFrameAsync(
                stream,
                new HostRpcResponse(request.RequestId, false, err?.StatusCode ?? 502, err?.ErrorCode ?? "process_start_failed", ex.Message),
                json.HostRpcResponse,
                ct).ConfigureAwait(false);
            return;
        }

        using (prepared)
        {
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
    }

    /// <summary>
    /// 探测当前环境是否具备通过 systemd-run --scope 施加 cgroup v2 配额的条件
    /// </summary>
    /// <param name="asRoot">是否以 root 系统作用域运行</param>
    /// <returns>可执行 systemd-run --scope 时返回 true</returns>
    public static bool CanUseSystemdRunScope(bool asRoot)
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/usr/bin/systemd-run"))
        {
            return false;
        }

        if (asRoot)
        {
            return File.Exists("/run/systemd/private") || File.Exists("/run/dbus/system_bus_socket");
        }

        var runtimeDir = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        if (string.IsNullOrWhiteSpace(runtimeDir))
        {
            runtimeDir = $"/run/user/{LinuxPeerCredentials.GetCurrentEffectiveUid()}";
        }

        return File.Exists(Path.Combine(runtimeDir, "systemd", "private")) ||
               File.Exists(Path.Combine(runtimeDir, "bus"));
    }

    /// <summary>
    /// 构建 Bubblewrap 无污染沙箱完整参数列表 (空白只读工作区, 隔离临时 HOME, 可选断网与清空环境变量)
    /// </summary>
    /// <param name="spec">无污染沙箱规格</param>
    /// <param name="executable">沙箱内要执行的程序绝对路径</param>
    /// <param name="arguments">独立程序参数列表</param>
    /// <param name="emptyWorkdirHostPath">宿主机临时空白工作区路径</param>
    /// <param name="tempHomeHostPath">宿主机临时隔离 HOME 目录路径</param>
    /// <param name="effectivePath">沙箱内受控 PATH 环境变量</param>
    /// <returns>可直接传递给 /usr/bin/bwrap 的独立参数数组</returns>
    public static string[] BuildCleanroomArguments(
        HostCleanroomSpec spec,
        string executable,
        IReadOnlyList<string> arguments,
        string emptyWorkdirHostPath,
        string tempHomeHostPath,
        string effectivePath)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);

        var workdirMount = NormalizeSandboxMountPath(spec.WorkdirMountPath, "/workspace");
        var args = new List<string>
        {
            "--unshare-pid",
            "--die-with-parent",
            "--clearenv",
        };

        if (spec.DisableNetwork)
        {
            args.Add("--unshare-net");
        }

        var boundPaths = new HashSet<string>(StringComparer.Ordinal);
        void AddReadOnlyBind(string hostPath)
        {
            if (string.IsNullOrWhiteSpace(hostPath) ||
                !Path.IsPathFullyQualified(hostPath) ||
                hostPath.Contains('\0') ||
                hostPath.Split('/').Contains(".."))
            {
                return;
            }

            if ((Directory.Exists(hostPath) || File.Exists(hostPath)) && boundPaths.Add(hostPath))
            {
                args.Add("--ro-bind");
                args.Add(hostPath);
                args.Add(hostPath);
            }
        }

        foreach (var sysPath in BaseSystemReadOnlyBinds)
        {
            AddReadOnlyBind(sysPath);
        }

        if (!spec.DisableNetwork)
        {
            AddReadOnlyBind("/etc/resolv.conf");
            AddReadOnlyBind("/etc/hosts");
            AddReadOnlyBind("/etc/nsswitch.conf");
        }

        if (Path.IsPathFullyQualified(executable))
        {
            var exeDir = Path.GetDirectoryName(executable);
            if (!string.IsNullOrWhiteSpace(exeDir) &&
                !exeDir.StartsWith("/usr", StringComparison.Ordinal) &&
                !exeDir.StartsWith("/bin", StringComparison.Ordinal) &&
                !exeDir.StartsWith("/sbin", StringComparison.Ordinal))
            {
                AddReadOnlyBind(exeDir);
            }
        }

        if (spec.ReadOnlyBinds is not null)
        {
            foreach (var extra in spec.ReadOnlyBinds)
            {
                if (string.IsNullOrWhiteSpace(extra) ||
                    !Path.IsPathFullyQualified(extra) ||
                    extra.Contains('\0') ||
                    extra.Split('/').Contains(".."))
                {
                    throw new HostBridgeException(400, "cleanroom_invalid_bind", $"非法的只读挂载路径: {extra}");
                }

                AddReadOnlyBind(extra);
            }
        }

        args.Add("--proc");
        args.Add("/proc");
        args.Add("--dev");
        args.Add("/dev");
        args.Add("--tmpfs");
        args.Add("/tmp");

        if (spec.IsolateTempHome)
        {
            args.Add("--bind");
            args.Add(tempHomeHostPath);
            args.Add("/cleanroom/home");
        }

        if (spec.MountEmptyReadOnlyWorkdir)
        {
            args.Add("--ro-bind");
            args.Add(emptyWorkdirHostPath);
            args.Add(workdirMount);
            args.Add("--chdir");
            args.Add(workdirMount);
        }

        args.Add("--setenv");
        args.Add("HOME");
        args.Add("/cleanroom/home");
        args.Add("--setenv");
        args.Add("PATH");
        args.Add(string.IsNullOrWhiteSpace(effectivePath) ? HostEnvironmentSanitizer.DefaultUnixPath : effectivePath);
        args.Add("--setenv");
        args.Add("LANG");
        args.Add("C.UTF-8");
        args.Add("--setenv");
        args.Add("TMPDIR");
        args.Add("/tmp");
        args.Add("--setenv");
        args.Add("MISTYBERRY_CLEANROOM");
        args.Add("1");

        if (spec.AllowedNetworkEndpoints is { Length: > 0 } && !spec.DisableNetwork)
        {
            args.Add("--setenv");
            args.Add("MISTYBERRY_CLEANROOM_NET_ALLOWLIST");
            args.Add(string.Join(',', spec.AllowedNetworkEndpoints));
        }

        if (spec.ExplicitEnvironment is not null)
        {
            foreach (var pair in spec.ExplicitEnvironment)
            {
                if (string.IsNullOrWhiteSpace(pair.Key) ||
                    pair.Key.Contains('=') ||
                    pair.Key.Contains('\0') ||
                    pair.Value is null ||
                    pair.Value.Contains('\0'))
                {
                    throw new HostBridgeException(400, "cleanroom_invalid_env", $"非法的沙箱环境变量: {pair.Key}");
                }

                args.Add("--setenv");
                args.Add(pair.Key);
                args.Add(pair.Value);
            }
        }

        args.Add("--");
        args.Add(executable);
        foreach (var arg in arguments)
        {
            args.Add(arg);
        }

        return args.ToArray();
    }

    /// <summary>
    /// 构建 systemd-run --scope cgroup v2 资源硬配额包装参数列表
    /// </summary>
    /// <param name="quota">cgroup v2 配额规格</param>
    /// <param name="asRoot">是否使用系统级作用域 (false 时附加 --user)</param>
    /// <param name="innerExecutable">被包装的内层可执行程序</param>
    /// <param name="innerArguments">被包装的内层参数列表</param>
    /// <returns>可直接传递给 /usr/bin/systemd-run 的独立参数数组</returns>
    public static string[] BuildCgroupScopeArguments(
        HostCgroupQuotaSpec quota,
        bool asRoot,
        string innerExecutable,
        IReadOnlyList<string> innerArguments)
    {
        ArgumentNullException.ThrowIfNull(quota);
        ArgumentException.ThrowIfNullOrWhiteSpace(innerExecutable);

        var args = new List<string>();
        if (!asRoot)
        {
            args.Add("--user");
        }

        args.Add("--scope");
        args.Add("--quiet");
        args.Add("--collect");

        if (quota.MemoryHighMb is > 0)
        {
            args.Add("-p");
            args.Add($"MemoryHigh={quota.MemoryHighMb.Value}M");
        }

        if (quota.MemoryMaxMb is > 0)
        {
            args.Add("-p");
            args.Add($"MemoryMax={quota.MemoryMaxMb.Value}M");
        }

        if (quota.CpuQuotaPercent is > 0)
        {
            args.Add("-p");
            args.Add($"CPUQuota={quota.CpuQuotaPercent.Value}%");
        }

        if (quota.TasksMax is > 0)
        {
            args.Add("-p");
            args.Add($"TasksMax={quota.TasksMax.Value}");
        }

        if (quota.NiceLevel is >= -20 and <= 19)
        {
            args.Add("-p");
            args.Add($"Nice={quota.NiceLevel.Value}");
        }

        args.Add("--");
        args.Add(innerExecutable);
        foreach (var arg in innerArguments)
        {
            args.Add(arg);
        }

        return args.ToArray();
    }

    /// <summary>
    /// 判断 cgroup 配额规格是否包含至少一项有效资源限制
    /// </summary>
    /// <param name="quota">可选配额规格</param>
    /// <returns>存在任意有效配额字段时返回 true</returns>
    public static bool HasEffectiveQuota(HostCgroupQuotaSpec? quota) =>
        quota is not null &&
        (quota.MemoryHighMb is > 0 ||
         quota.MemoryMaxMb is > 0 ||
         quota.CpuQuotaPercent is > 0 ||
         quota.TasksMax is > 0 ||
         quota.NiceLevel is >= -20 and <= 19);

    /// <summary>
    /// 对给定命令应用可选 Bubblewrap 无污染沙箱与 cgroup v2 资源配额包装
    /// </summary>
    /// <param name="executable">内层目标可执行程序</param>
    /// <param name="arguments">内层目标参数</param>
    /// <param name="workingDirectory">默认工作目录</param>
    /// <param name="effectivePath">有效 PATH 环境变量</param>
    /// <param name="cleanroom">可选无污染沙箱规格</param>
    /// <param name="cgroupQuota">可选 cgroup v2 配额规格</param>
    /// <param name="asRoot">是否以 root 作用域调用 systemd-run</param>
    /// <returns>包含包装后启动信息与临时目录清理句柄的上下文</returns>
    internal static PreparedProcessLaunch WrapCommandWithIsolation(
        string executable,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        string effectivePath,
        HostCleanroomSpec? cleanroom,
        HostCgroupQuotaSpec? cgroupQuota,
        bool asRoot)
    {
        var currentExe = executable;
        var currentArgs = new List<string>(arguments);
        string? tempRoot = null;
        var effectiveCwd = workingDirectory;

        try
        {
            if (cleanroom is { Enabled: true })
            {
                var bwrapPath = ResolveBwrapPath();
                if (bwrapPath is null)
                {
                    throw new HostBridgeException(503, "cleanroom_bwrap_unavailable", "宿主机未安装 Bubblewrap (bwrap) 隔离工具");
                }

                tempRoot = Path.Combine(Path.GetTempPath(), $"mistyberry-cleanroom-{Guid.NewGuid():N}");
                var tempHome = Path.Combine(tempRoot, "home");
                var emptyWork = Path.Combine(tempRoot, "work");
                Directory.CreateDirectory(tempHome);
                Directory.CreateDirectory(emptyWork);
                if (OperatingSystem.IsLinux())
                {
                    File.SetUnixFileMode(tempRoot, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                    File.SetUnixFileMode(tempHome, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                    File.SetUnixFileMode(emptyWork, UnixFileMode.UserRead | UnixFileMode.UserExecute);
                }

                var bwrapArgs = BuildCleanroomArguments(cleanroom, currentExe, currentArgs, emptyWork, tempHome, effectivePath);
                currentExe = bwrapPath;
                currentArgs = [.. bwrapArgs];
                effectiveCwd = tempRoot;
            }

            if (HasEffectiveQuota(cgroupQuota))
            {
                if (CanUseSystemdRunScope(asRoot))
                {
                    var scopeArgs = BuildCgroupScopeArguments(cgroupQuota!, asRoot, currentExe, currentArgs);
                    currentExe = "/usr/bin/systemd-run";
                    currentArgs = [.. scopeArgs];
                }
                else if (cgroupQuota!.MemoryMaxMb is > 0 && File.Exists("/usr/bin/prlimit"))
                {
                    var prlimitArgs = new List<string>
                    {
                        $"--as={cgroupQuota.MemoryMaxMb.Value * 1048576L}",
                        "--",
                        currentExe,
                    };
                    prlimitArgs.AddRange(currentArgs);
                    currentExe = "/usr/bin/prlimit";
                    currentArgs = prlimitArgs;
                }
            }

            var psi = new ProcessStartInfo(currentExe)
            {
                WorkingDirectory = effectiveCwd,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var arg in currentArgs)
            {
                psi.ArgumentList.Add(arg);
            }

            return new PreparedProcessLaunch(psi, tempRoot);
        }
        catch
        {
            if (tempRoot is not null)
            {
                using var cleanup = new PreparedProcessLaunch(new ProcessStartInfo(), tempRoot);
            }

            throw;
        }
    }

    /// <summary>
    /// 构造受控子进程启动信息并在必要时叠加降权, Bubblewrap 洁净室与 cgroup v2 资源配额
    /// </summary>
    /// <param name="start">流式进程启动载荷</param>
    /// <returns>带清理句柄的启动上下文</returns>
    private static PreparedProcessLaunch BuildPreparedStartInfo(HostProcessStreamStartPayload start)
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

        string innerExe = resolvedExecutable;
        var innerArgs = new List<string>(start.Arguments ?? []);

        if (runAsUser is not null && start.Cleanroom is not { Enabled: true })
        {
            if (File.Exists("/usr/sbin/runuser"))
            {
                var runuserArgs = new List<string> { "-u", runAsUser, "--", resolvedExecutable };
                runuserArgs.AddRange(innerArgs);
                innerExe = "/usr/sbin/runuser";
                innerArgs = runuserArgs;
            }
            else if (File.Exists("/bin/su"))
            {
                var suArgs = new List<string> { "-s", resolvedExecutable, runAsUser };
                suArgs.AddRange(innerArgs);
                innerExe = "/bin/su";
                innerArgs = suArgs;
            }
            else
            {
                throw new HostBridgeException(503, "privilege_drop_unavailable", "宿主机缺少 runuser/su 降权工具, 拒绝以高权限身份执行");
            }
        }

        var workingDir = !string.IsNullOrWhiteSpace(start.WorkingDirectory) && Directory.Exists(start.WorkingDirectory)
            ? start.WorkingDirectory
            : Path.GetTempPath();

        var prepared = WrapCommandWithIsolation(
            innerExe,
            innerArgs,
            workingDir,
            resolvedPathVar,
            start.Cleanroom,
            start.CgroupQuota,
            asRoot: currentUid == 0);

        var psi = prepared.StartInfo;
        if (runAsUser is not null && start.Cleanroom is { Enabled: true })
        {
            if (!File.Exists("/usr/sbin/runuser"))
            {
                prepared.Dispose();
                throw new HostBridgeException(503, "privilege_drop_unavailable", "宿主机缺少 runuser 降权工具, 拒绝以高权限身份启动洁净室");
            }

            if (prepared.TempCleanroomRoot is not null && OperatingSystem.IsLinux())
            {
                // 严格将洁净室临时根目录, HOME 与空工作区 chown 给目标非 root 用户 (维持 0700/0555)
                var tempHome = Path.Combine(prepared.TempCleanroomRoot, "home");
                var emptyWork = Path.Combine(prepared.TempCleanroomRoot, "work");
                if (targetUser is null ||
                    LinuxProcessControl.Chown(prepared.TempCleanroomRoot, targetUser.Uid, targetUser.Gid) != 0 ||
                    (Directory.Exists(tempHome) && LinuxProcessControl.Chown(tempHome, targetUser.Uid, targetUser.Gid) != 0) ||
                    (Directory.Exists(emptyWork) && LinuxProcessControl.Chown(emptyWork, targetUser.Uid, targetUser.Gid) != 0))
                {
                    prepared.Dispose();
                    throw new HostBridgeException(500, "cleanroom_chown_failed", "无法将洁净室临时目录属主切换为目标用户");
                }
            }

            var wrappedExe = psi.FileName;
            var wrappedArgs = psi.ArgumentList.ToArray();
            psi.FileName = "/usr/sbin/runuser";
            psi.ArgumentList.Clear();
            psi.ArgumentList.Add("-u");
            psi.ArgumentList.Add(runAsUser);
            psi.ArgumentList.Add("--");
            psi.ArgumentList.Add(wrappedExe);
            foreach (var arg in wrappedArgs)
            {
                psi.ArgumentList.Add(arg);
            }
        }

        HostEnvironmentSanitizer.Sanitize(psi);
        if (targetHome is not null && start.Cleanroom is not { Enabled: true })
        {
            psi.Environment["HOME"] = targetHome;
        }

        if (!string.IsNullOrWhiteSpace(targetUser?.Username))
        {
            psi.Environment["USER"] = targetUser.Username;
            psi.Environment["LOGNAME"] = targetUser.Username;
        }

        if (start.Environment is not null && start.Cleanroom is not { Enabled: true })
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
        return prepared;
    }

    /// <summary>
    /// 规范化沙箱内挂载绝对路径
    /// </summary>
    /// <param name="candidate">候选挂载路径</param>
    /// <param name="fallback">默认挂载路径</param>
    /// <returns>合法的沙箱内绝对路径</returns>
    private static string NormalizeSandboxMountPath(string? candidate, string fallback)
    {
        if (string.IsNullOrWhiteSpace(candidate) ||
            !candidate.StartsWith('/') ||
            candidate.Contains('\0') ||
            candidate.Split('/').Contains(".."))
        {
            return fallback;
        }

        return candidate;
    }

    /// <summary>
    /// 解析宿主机 Bubblewrap 可执行文件绝对路径
    /// </summary>
    /// <returns>存在时返回 bwrap 路径, 否则返回 null</returns>
    public static string? ResolveBwrapPath()
    {
        foreach (var candidate in new[] { "/usr/bin/bwrap", "/bin/bwrap", "/usr/local/bin/bwrap" })
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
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
                    var sig = frame.Signal is 2 or 9 or 15 or 18 or 19 ? frame.Signal.Value : 15;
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
    /// <param name="signal">信号编号 (2, 9, 15, 18 或 19)</param>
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
                var flag = signal switch
                {
                    2 => "-INT",
                    18 => "-CONT",
                    19 => "-STOP",
                    _ => "-TERM",
                };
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
