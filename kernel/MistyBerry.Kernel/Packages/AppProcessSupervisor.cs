using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MistyBerry.AppSdk;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Configuration;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 软件后端运行快照
/// </summary>
/// <param name="AppId">软件标识</param>
/// <param name="Version">运行版本</param>
/// <param name="Pid">进程号</param>
/// <param name="SocketPath">套接字路径</param>
/// <param name="DataDirectory">私有数据目录</param>
/// <param name="IdleTimeoutSeconds">空闲回收秒数</param>
/// <param name="ActiveRequests">活动请求数</param>
/// <param name="LastActiveAtMs">最后活动毫秒时间戳</param>
public sealed record RunningAppSession(string AppId, string Version, int Pid, string SocketPath,
    string DataDirectory, int IdleTimeoutSeconds, int ActiveRequests, long LastActiveAtMs);

/// <summary>
/// 按需启动软件后端并代理网关请求
/// </summary>
/// <param name="options">内核配置</param>
/// <param name="coreDb">核心数据库</param>
/// <param name="logger">监管日志</param>
/// <param name="hostBridge">可选宿主机特权守护桥接客户端</param>
public sealed partial class AppProcessSupervisor(KernelOptions options, SqliteDatabase coreDb,
    ILogger<AppProcessSupervisor> logger, IMistyBerryHostBridge? hostBridge = null) : IHostedService, IAsyncDisposable
{
    /// <summary>
    /// 单次启动拥有的进程与连接池
    /// </summary>
    /// <param name="process">后端进程</param>
    /// <param name="session">初始运行快照</param>
    /// <param name="token">实例令牌</param>
    /// <param name="client">私有连接池</param>
    private sealed class Instance(Process process, RunningAppSession session, string token, HttpClient client)
    {
        /// <summary>
        /// 由监督器持有的后端进程句柄, 停止实例时释放
        /// </summary>
        internal Process Child => process;

        /// <summary>
        /// 绑定当前应用进程实例的认证凭据, 不得跨实例复用
        /// </summary>
        internal string Token => token;

        /// <summary>
        /// 本地代理客户端
        /// </summary>
        internal HttpClient Client => client;

        /// <summary>
        /// 正在处理的请求数
        /// </summary>
        internal int Active;

        /// <summary>
        /// 后端运行期间固定的生命周期策略
        /// </summary>
        internal MistyBerryAppBackendSpec? Policy { get; init; }

        /// <summary>
        /// 最后活动时间
        /// </summary>
        internal long Last = session.LastActiveAtMs;

        /// <summary>
        /// 当前后端进程专用的 Unix 域套接字路径
        /// </summary>
        internal string SocketPath => session.SocketPath;

        /// <summary>
        /// 合并活动计数和时间戳
        /// </summary>
        /// <returns>当前快照</returns>
        internal RunningAppSession Snapshot() => session with
        {
            ActiveRequests = Volatile.Read(ref Active),
            LastActiveAtMs = Interlocked.Read(ref Last)
        };
    }

    /// <summary>
    /// 按软件串行化启动与停止
    /// </summary>
    private readonly ConcurrentDictionary<string, SemaphoreSlim> gates = new(StringComparer.Ordinal);

    /// <summary>
    /// 同步令牌查询与进程句柄摘除
    /// </summary>
    private readonly Lock registry = new();

    /// <summary>
    /// 包含正在启动和已经就绪的实例
    /// </summary>
    private readonly Dictionary<string, Instance> instances = new(StringComparer.Ordinal);

    /// <summary>
    /// 内核停止信号
    /// </summary>
    private readonly CancellationTokenSource shutdown = new();

    /// <summary>
    /// 应用实例停止后触发的外部资源级联回收钩子集合
    /// </summary>
    private readonly ConcurrentBag<Func<string, CancellationToken, Task>> stopHooks = [];

    /// <summary>
    /// 周期回收任务
    /// </summary>
    private Task reaper = Task.CompletedTask;

    /// <summary>
    /// 可选桌面内存实时广播中心, 用于在写代理成功后推送按应用隔离的瞬态失效事件
    /// </summary>
    internal SystemTools.DesktopRealtimeHub? RealtimeHub { get; set; }

    /// <summary>
    /// 注册在单个应用后端进程停止并摘除后执行的级联清理回调
    /// </summary>
    /// <param name="hook">接收应用标识与取消信号的异步清理委托</param>
    internal void RegisterAppStoppedHook(Func<string, CancellationToken, Task> hook)
    {
        ArgumentNullException.ThrowIfNull(hook);
        stopHooks.Add(hook);
    }

    /// <summary>
    /// 进程回收任务是否正常运行
    /// </summary>
    internal bool IsRunning => !shutdown.IsCancellationRequested && !reaper.IsCompleted;

    /// <summary>
    /// 当前毫秒时间戳
    /// </summary>
    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    /// <summary>
    /// 获取仍存活的后端快照
    /// </summary>
    /// <param name="appId">软件标识</param>
    /// <returns>运行快照或空值</returns>
    public RunningAppSession? GetSessionSnapshot(string appId)
    {
        lock (registry)
        {
            return instances.TryGetValue(appId, out var entry) && !entry.Child.HasExited ? entry.Snapshot() : null;
        }
    }

    /// <summary>
    /// 固定时间比较全部实例凭证并核实进程存活
    /// </summary>
    /// <param name="bearerToken">待查令牌</param>
    /// <param name="appId">软件标识</param>
    /// <param name="version">运行版本</param>
    /// <param name="dataDirectory">私有目录</param>
    /// <returns>凭证是否有效</returns>
    public bool TryResolveInstanceToken(string bearerToken, out string appId, out string version, out string dataDirectory)
    {
        appId = version = dataDirectory = "";
        if (bearerToken is not { Length: 64 })
        {
            return false;
        }

        lock (registry)
        {
            Instance? match = null;
            foreach (var entry in instances.Values)
            {
                if (CryptographicOperations.FixedTimeEquals(MemoryMarshal.AsBytes(bearerToken.AsSpan()),
                    MemoryMarshal.AsBytes(entry.Token.AsSpan())))
                {
                    match = entry;
                }
            }

            if (match == null || match.Child.HasExited)
            {
                return false;
            }

            var info = match.Snapshot();
            appId = info.AppId;
            version = info.Version;
            dataDirectory = info.DataDirectory;
            return true;
        }
    }

    /// <summary>
    /// 获取或唤醒指定软件
    /// </summary>
    /// <param name="appId">软件标识</param>
    /// <param name="ct">取消信号</param>
    /// <returns>就绪快照</returns>
    public async Task<RunningAppSession> EnsureRunningAsync(string appId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(appId) || appId is "." or ".." || appId.IndexOfAny(['/', '\\', '\0']) >= 0)
        {
            throw new InvalidOperationException("Invalid application id");
        }

        var gate = gates.GetOrAdd(appId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            shutdown.Token.ThrowIfCancellationRequested();
            if (appId == RuntimeId && paused.ContainsKey(appId))
            {
                throw new InvalidOperationException("ai_runtime_updating");
            }
            lock (registry)
            {
                if (instances.TryGetValue(appId, out var current) && !current.Child.HasExited && File.Exists(current.SocketPath))
                {
                    Interlocked.Exchange(ref current.Last, Now);
                    return current.Snapshot();
                }
            }

            await RemoveAsync(appId);
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, shutdown.Token))
            {
                return await LaunchAsync(appId, linked.Token);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// 根据生效版本启动子进程并在就绪前允许其调用内核, 若用户态作用域不可用则自动降级为 nice 软限额重试一次
    /// </summary>
    /// <param name="appId">软件标识</param>
    /// <param name="ct">取消信号</param>
    /// <returns>就绪快照</returns>
    private async Task<RunningAppSession> LaunchAsync(string appId, CancellationToken ct)
    {
        var row = await coreDb.QuerySingleOrDefaultAsync("""
            SELECT i.active_version, i.enabled, i.has_backend, v.private_server_dir, v.manifest_json, i.is_system
            FROM installed_apps i JOIN app_versions v ON v.app_id=i.app_id AND v.version=i.active_version
            WHERE i.app_id=$id
            """, r => new
            {
                Version = r.GetString(0), Enabled = r.GetBoolean(1), Backend = r.GetBoolean(2),
                Server = r.GetNullableString(3), Manifest = r.GetString(4), IsSystem = r.GetBoolean(5)
            }, p => p.AddWithValue("$id", appId), ct);
        if (row == null || (appId == RuntimeId && !row.IsSystem) || !row.Enabled || !row.Backend || string.IsNullOrWhiteSpace(row.Server) ||
            JsonSerializer.Deserialize(row.Manifest, MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest)?.Backend is not { } spec)
        {
            throw new InvalidOperationException("Application backend unavailable");
        }

        try
        {
            return await LaunchCoreAsync(appId, row.Version, row.Server, spec, forceSystemdScope: null, ct).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex) when (
            !ct.IsCancellationRequested &&
            OperatingSystem.IsLinux() &&
            ResolveQuotaEnforcementMode(spec) == "systemd-cgroup-v2")
        {
            logger.LogWarning(ex, "systemd-run scope launch failed for {AppId}; falling back to nice-soft-limit", appId);
            return await LaunchCoreAsync(appId, row.Version, row.Server, spec, forceSystemdScope: false, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 执行单个应用后端子进程的启动, 环境变量隔离与套接字就绪探测
    /// </summary>
    /// <param name="appId">软件标识</param>
    /// <param name="version">生效版本号</param>
    /// <param name="serverDir">私有服务端目录</param>
    /// <param name="spec">清单声明的后端运行规格</param>
    /// <param name="forceSystemdScope">可选测试或回退开关</param>
    /// <param name="ct">取消信号</param>
    /// <returns>就绪快照</returns>
    private async Task<RunningAppSession> LaunchCoreAsync(
        string appId,
        string version,
        string serverDir,
        MistyBerryAppBackendSpec spec,
        bool? forceSystemdScope,
        CancellationToken ct)
    {
        var exe = ResolveExecutable(serverDir, spec.Entrypoint);
        var sockets = Directory.CreateDirectory(Path.Combine(options.RuntimeSocketsDirectory, "apps"));
        var socket = Path.Combine(sockets.FullName, appId + ".sock");
        var data = Directory.CreateDirectory(Path.Combine(options.AppDataRootDirectory, appId));
        if (data.LinkTarget != null || sockets.LinkTarget != null)
        {
            throw new InvalidOperationException("Invalid runtime directory");
        }

        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(sockets.FullName, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        File.Delete(socket);
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var start = new ProcessStartInfo(exe)
        {
            WorkingDirectory = data.FullName, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        var quotaMode = ConfigureResourceQuotaStartInfo(start, exe, spec, forceSystemdScope);
        var injectedEnv = new Dictionary<string, string>
        {
            [MistyBerryAppHost.EnvAppSocket] = socket,
            [MistyBerryAppHost.EnvAppDataDir] = data.FullName,
            [MistyBerryAppHost.EnvKernelSdkSocket] = options.KernelSdkSocketPath,
            [MistyBerryAppHost.EnvInstanceToken] = token,
            ["MISTYBERRY_RESOURCE_QUOTA_MODE"] = quotaMode
        };
        if (spec.MaxMemoryMb is > 0)
        {
            injectedEnv["MISTYBERRY_MAX_MEMORY_MB"] = spec.MaxMemoryMb.Value.ToString(CultureInfo.InvariantCulture);
        }

        HostEnvironmentSanitizer.Sanitize(start, injectedEnv);
        StripSensitiveKernelEnvironment(start);
        AttachUserScopeBusWithChildIsolation(start, exe, quotaMode);

        var client = new HttpClient(new SocketsHttpHandler
        {
            UseCookies = false, AllowAutoRedirect = false, UseProxy = false,
            ConnectCallback = (_, cancel) => ConnectAsync(socket, cancel)
        });
        Instance entry;
        try
        {
            lock (registry)
            {
                ct.ThrowIfCancellationRequested();
                var child = Process.Start(start) ?? throw new InvalidOperationException("Backend start failed");
                entry = new Instance(child, new RunningAppSession(appId, version, child.Id, socket,
                    data.FullName, spec.IdleTimeoutSeconds, 0, Now), token, client) { Policy = spec };
                instances.Add(appId, entry);
            }
        }
        catch
        {
            client.Dispose();
            throw;
        }

        try
        {
            _ = DrainAsync(entry.Child.StandardOutput, null);
            var errors = new StringBuilder();
            var drained = DrainAsync(entry.Child.StandardError, errors);
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(8));
                while (!entry.Child.HasExited)
                {
                    if (File.Exists(socket))
                    {
                        try
                        {
                            using (await ConnectAsync(socket, timeout.Token))
                            {
                                Interlocked.Exchange(ref entry.Last, Now);
                                return entry.Snapshot();
                            }
                        }
                        catch (SocketException)
                        {
                            // 套接字已创建但尚未开始监听
                        }
                    }

                    await Task.Delay(40, timeout.Token);
                }

                await Task.WhenAny(drained, Task.Delay(200, ct));
                lock (errors)
                {
                    throw new InvalidOperationException($"Backend exited ({entry.Child.ExitCode}): {errors.ToString().Replace(token, "[redacted]")}");
                }
            }
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            await RemoveAsync(appId);
            throw new InvalidOperationException("Backend startup timed out", ex);
        }
        catch
        {
            await RemoveAsync(appId);
            throw;
        }
    }

    /// <summary>
    /// 为非 root 的 systemd-run --user --scope 注入用户总线变量并在进入子进程前立即剥离
    /// </summary>
    /// <param name="start">待启动的进程信息</param>
    /// <param name="exe">真实应用可执行文件绝对路径</param>
    /// <param name="quotaMode">当前资源限额模式标识</param>
    private static void AttachUserScopeBusWithChildIsolation(ProcessStartInfo start, string exe, string quotaMode)
    {
        if (!OperatingSystem.IsLinux() ||
            !string.Equals(quotaMode, "systemd-cgroup-v2", StringComparison.Ordinal) ||
            LinuxPeerCredentials.GetCurrentEffectiveUid() == 0)
        {
            return;
        }

        var runtimeDir = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        if (string.IsNullOrWhiteSpace(runtimeDir))
        {
            runtimeDir = $"/run/user/{LinuxPeerCredentials.GetCurrentEffectiveUid()}";
        }

        start.Environment["XDG_RUNTIME_DIR"] = runtimeDir;
        var busPath = Path.Combine(runtimeDir, "bus");
        if (File.Exists(busPath))
        {
            start.Environment["DBUS_SESSION_BUS_ADDRESS"] = $"unix:path={busPath}";
        }

        var argCount = start.ArgumentList.Count;
        if (File.Exists("/usr/bin/env") &&
            argCount >= 2 &&
            string.Equals(start.ArgumentList[argCount - 2], "--", StringComparison.Ordinal) &&
            string.Equals(start.ArgumentList[argCount - 1], exe, StringComparison.Ordinal))
        {
            start.ArgumentList.RemoveAt(argCount - 1);
            start.ArgumentList.Add("/usr/bin/env");
            start.ArgumentList.Add("-u");
            start.ArgumentList.Add("XDG_RUNTIME_DIR");
            start.ArgumentList.Add("-u");
            start.ArgumentList.Add("DBUS_SESSION_BUS_ADDRESS");
            start.ArgumentList.Add("--");
            start.ArgumentList.Add(exe);
        }
    }

    /// <summary>
    /// 检查相对入口及其逐级目录并设置执行权限
    /// </summary>
    /// <param name="directory">私有服务目录</param>
    /// <param name="entrypoint">入口文件</param>
    /// <returns>可执行文件路径</returns>
    private static string ResolveExecutable(string directory, string entrypoint)
    {
        var root = Path.GetFullPath(directory);
        if (string.IsNullOrWhiteSpace(entrypoint) || Path.IsPathRooted(entrypoint) ||
            entrypoint.Split('/').Contains("..") || new DirectoryInfo(root).LinkTarget != null)
        {
            throw new InvalidOperationException("Invalid backend path");
        }

        foreach (var rid in new[] { RuntimeInformation.RuntimeIdentifier, "linux-x64", "" })
        {
            var path = root;
            foreach (var part in Path.Combine(rid, entrypoint).Split('/'))
            {
                path = Path.Combine(path, part);
                if (new FileInfo(path).LinkTarget != null)
                {
                    throw new InvalidOperationException("Backend links are forbidden");
                }
            }

            if (File.Exists(path))
            {
                if (OperatingSystem.IsLinux())
                {
                    File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                }

                return path;
            }
        }

        throw new InvalidOperationException("Missing backend executable");
    }

    /// <summary>
    /// 持续排空进程输出并限制诊断缓存
    /// </summary>
    /// <param name="reader">输出流</param>
    /// <param name="errors">可选错误缓存</param>
    /// <returns>读取任务</returns>
    private static async Task DrainAsync(StreamReader reader, StringBuilder? errors)
    {
        await Task.Yield();
        var buffer = new char[4096];
        try
        {
            int count;
            while ((count = await reader.ReadAsync(buffer.AsMemory())) > 0)
            {
                if (errors != null)
                {
                    lock (errors)
                    {
                        errors.Append(buffer, 0, count);
                        if (errors.Length > 8192)
                        {
                            errors.Remove(0, errors.Length - 8192);
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // 停止实例时管道随进程关闭
        }
    }

    /// <summary>
    /// 建立私有套接字连接
    /// </summary>
    /// <param name="path">套接字路径</param>
    /// <param name="ct">取消信号</param>
    /// <returns>持有套接字的网络流</returns>
    private static async ValueTask<Stream> ConnectAsync(string path, CancellationToken ct)
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 停止指定后端
    /// </summary>
    /// <param name="appId">软件标识</param>
    /// <param name="ct">取消信号</param>
    /// <returns>停止任务</returns>
    public async Task StopAppAsync(string appId, CancellationToken ct = default)
    {
        await StopUnderGateAsync(appId, false, ct);
    }

    /// <summary>
    /// 使用 SIGSTOP 即时冻结指定正在运行的应用后端进程或进程组
    /// </summary>
    /// <param name="appId">软件标识</param>
    /// <param name="ct">取消信号</param>
    /// <returns>成功冻结运行中后端时返回 true</returns>
    public Task<bool> PauseAppAsync(string appId, CancellationToken ct = default) =>
        ControlRunningAppAsync(appId, "freeze", 19, ct);

    /// <summary>
    /// 使用 SIGCONT 恢复已被冻结的应用后端进程或进程组
    /// </summary>
    /// <param name="appId">软件标识</param>
    /// <param name="ct">取消信号</param>
    /// <returns>成功恢复运行中后端时返回 true</returns>
    public Task<bool> ResumeAppAsync(string appId, CancellationToken ct = default) =>
        ControlRunningAppAsync(appId, "resume", 18, ct);

    /// <summary>
    /// 使用 SIGKILL 对应用后端进程组执行即时急停并清理套接字注册表
    /// </summary>
    /// <param name="appId">软件标识</param>
    /// <param name="ct">取消信号</param>
    /// <returns>命中运行中实例并发送急停信号时返回 true</returns>
    public async Task<bool> KillAppGroupAsync(string appId, CancellationToken ct = default)
    {
        var signaled = await ControlRunningAppAsync(appId, "kill-group", 9, ct).ConfigureAwait(false);
        await RemoveAsync(appId).ConfigureAwait(false);
        return signaled;
    }

    /// <summary>
    /// 探测指定后端规格在当前宿主机下实际生效的资源限额模式
    /// </summary>
    /// <param name="spec">清单声明的后端运行规格</param>
    /// <param name="forceSystemdScope">可选测试覆写开关</param>
    /// <returns>生效模式标识 (systemd-cgroup-v2, nice-soft-limit 或 none)</returns>
    public static string ResolveQuotaEnforcementMode(
        MistyBerryAppBackendSpec spec,
        bool? forceSystemdScope = null)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var hasQuota = spec.CpuQuotaPercent is > 0 ||
                       spec.MaxMemoryMb is > 0 ||
                       spec.MaxTasks is > 0 ||
                       spec.LowPriorityCpuWeight is > 0;
        if (!hasQuota)
        {
            return "none";
        }

        var isRoot = OperatingSystem.IsLinux() && LinuxPeerCredentials.GetCurrentEffectiveUid() == 0;
        if (forceSystemdScope ?? CanUseSystemdScope(isRoot))
        {
            return "systemd-cgroup-v2";
        }

        if (OperatingSystem.IsLinux() && File.Exists("/usr/bin/nice") &&
            (spec.LowPriorityCpuWeight is > 0 and < 100 || spec.MaxMemoryMb is > 0))
        {
            return "nice-soft-limit";
        }

        return "none";
    }

    /// <summary>
    /// 配置进程树的 cgroup v2 配额或 nice 软降权, 用户作用域按本次内核启动标识命名以便异常停机时回收
    /// </summary>
    /// <param name="start">待配置的进程启动信息</param>
    /// <param name="executable">应用后端可执行文件绝对路径</param>
    /// <param name="spec">清单声明的后端运行规格</param>
    /// <param name="forceSystemdScope">可选测试覆写开关 (为空时自动探测宿主机 systemd 作用域可用性)</param>
    /// <returns>实际生效的资源限额模式标识</returns>
    public static string ConfigureResourceQuotaStartInfo(
        ProcessStartInfo start,
        string executable,
        MistyBerryAppBackendSpec spec,
        bool? forceSystemdScope = null)
    {
        ArgumentNullException.ThrowIfNull(start);
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);
        ArgumentNullException.ThrowIfNull(spec);

        var hasCpuQuota = spec.CpuQuotaPercent is > 0;
        var hasMemoryLimit = spec.MaxMemoryMb is > 0;
        var hasTasksLimit = spec.MaxTasks is > 0;
        var hasCpuWeight = spec.LowPriorityCpuWeight is > 0;
        if (!hasCpuQuota && !hasMemoryLimit && !hasTasksLimit && !hasCpuWeight)
        {
            return "none";
        }

        var isRoot = OperatingSystem.IsLinux() && LinuxPeerCredentials.GetCurrentEffectiveUid() == 0;
        var useSystemdScope = forceSystemdScope ?? CanUseSystemdScope(isRoot);
        if (useSystemdScope)
        {
            start.FileName = "/usr/bin/systemd-run";
            start.ArgumentList.Clear();
            if (!isRoot)
            {
                start.ArgumentList.Add("--user");
                // 用户管理器独立于内核服务, 由 ExecStopPost 按本次启动标识回收整组后端及其子进程
                if (start.Environment.TryGetValue("INVOCATION_ID", out var id) &&
                    id is { Length: 32 } && Guid.TryParseExact(id, "N", out var invocation))
                {
                    start.ArgumentList.Add($"--unit=mistyberry-app-{invocation:N}-{Guid.NewGuid():N}.scope");
                    start.ArgumentList.Add("--property=TimeoutStopSec=3s");
                }
            }

            start.ArgumentList.Add("--scope");
            start.ArgumentList.Add("--quiet");
            start.ArgumentList.Add("--collect");

            if (hasCpuQuota)
            {
                start.ArgumentList.Add("-p");
                start.ArgumentList.Add($"CPUQuota={spec.CpuQuotaPercent!.Value}%");
            }

            if (hasMemoryLimit)
            {
                var maxMb = spec.MaxMemoryMb!.Value;
                if (maxMb >= 32)
                {
                    var highMb = Math.Max(16, (int)Math.Round(maxMb * 0.85));
                    start.ArgumentList.Add("-p");
                    start.ArgumentList.Add($"MemoryHigh={highMb}M");
                }

                start.ArgumentList.Add("-p");
                start.ArgumentList.Add($"MemoryMax={maxMb}M");
                start.ArgumentList.Add("-p");
                start.ArgumentList.Add("MemorySwapMax=0");
            }

            if (hasTasksLimit || hasMemoryLimit || hasCpuQuota)
            {
                var tasksMax = Math.Clamp(spec.MaxTasks ?? 128, 16, 4096);
                start.ArgumentList.Add("-p");
                start.ArgumentList.Add($"TasksMax={tasksMax}");
            }

            if (hasCpuWeight)
            {
                var weight = Math.Clamp(spec.LowPriorityCpuWeight!.Value, 1, 10000);
                start.ArgumentList.Add("-p");
                start.ArgumentList.Add($"CPUWeight={weight}");
                start.ArgumentList.Add("-p");
                start.ArgumentList.Add($"IOWeight={weight}");
            }

            start.ArgumentList.Add("--");
            start.ArgumentList.Add(executable);
            return "systemd-cgroup-v2";
        }

        // 不再使用 prlimit --as, 避免误杀使用虚拟地址映射的 .NET/Node/ONNX 运行时
        if (OperatingSystem.IsLinux() && File.Exists("/usr/bin/nice") &&
            (spec.LowPriorityCpuWeight is > 0 and < 100 || hasMemoryLimit))
        {
            start.FileName = "/usr/bin/nice";
            start.ArgumentList.Clear();
            start.ArgumentList.Add("-n");
            start.ArgumentList.Add("10");
            start.ArgumentList.Add("--");
            start.ArgumentList.Add(executable);
            return "nice-soft-limit";
        }

        return "none";
    }

    /// <summary>
    /// 从子进程启动环境中彻底剥离内核 HostAgent 认证令牌与 systemd 凭据目录变量
    /// </summary>
    /// <param name="start">子进程启动信息</param>
    public static void StripSensitiveKernelEnvironment(ProcessStartInfo start)
    {
        ArgumentNullException.ThrowIfNull(start);
        var toRemove = new List<string>();
        foreach (var key in start.Environment.Keys)
        {
            if (string.Equals(key, "MISTYBERRY_HOST_AGENT_AUTH_TOKEN", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(key, "MISTYBERRY_HOST_AGENT_AUTH_TOKEN_FILE", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(key, "MistyBerry__HostAgentAuthTokenFile", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(key, "CREDENTIALS_DIRECTORY", StringComparison.OrdinalIgnoreCase) ||
                key.Contains("HOST_AGENT_AUTH", StringComparison.OrdinalIgnoreCase) ||
                key.Contains("HOSTAGENTAUTH", StringComparison.OrdinalIgnoreCase))
            {
                toRemove.Add(key);
            }
        }

        foreach (var key in toRemove)
        {
            start.Environment.Remove(key);
        }
    }

    /// <summary>
    /// 检测当前进程环境是否可通过 systemd-run 创建瞬态 cgroup v2 作用域
    /// </summary>
    /// <param name="isRoot">是否以 root 身份使用系统总线</param>
    /// <returns>可用时返回 true</returns>
    private static bool CanUseSystemdScope(bool isRoot)
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/usr/bin/systemd-run"))
        {
            return false;
        }

        if (isRoot)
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
    /// 向运行中的应用后端进程组发送冻结, 恢复或急停控制信号 (优先经 HostAgent, 不可用时直调 POSIX kill)
    /// </summary>
    /// <param name="appId">软件标识</param>
    /// <param name="action">控制动作名称</param>
    /// <param name="signalNumber">POSIX 信号编号</param>
    /// <param name="ct">取消信号</param>
    /// <returns>投递成功返回 true</returns>
    private async Task<bool> ControlRunningAppAsync(string appId, string action, int signalNumber, CancellationToken ct)
    {
        int pid;
        lock (registry)
        {
            if (!instances.TryGetValue(appId, out var entry) || entry.Child.HasExited)
            {
                return false;
            }

            pid = entry.Child.Id;
        }

        if (hostBridge is { IsSocketPresent: true })
        {
            try
            {
                var payload = JsonSerializer.Serialize(
                    new HostProcessControlPayload(pid, action, UseProcessGroup: true),
                    HostBridgeJsonContext.Default.HostProcessControlPayload);
                var result = await hostBridge.InvokeAsync(
                    "host.process.control",
                    payload,
                    HostBridgeJsonContext.Default.HostProcessControlResult,
                    ct).ConfigureAwait(false);
                if (result.Ok)
                {
                    return true;
                }
            }
            catch (HostBridgeException ex)
            {
                logger.LogDebug(ex, "HostAgent process control fallback for {AppId} ({Action})", appId, action);
            }
        }

        if (!OperatingSystem.IsLinux())
        {
            return false;
        }

        var pgid = LinuxProcessControl.GetProcessGroupId(pid);
        var selfPgid = LinuxProcessControl.GetProcessGroupId(Environment.ProcessId);
        var target = pgid > 1 && pgid != selfPgid ? -pgid : pid;
        return LinuxProcessControl.TrySendSignal(target, signalNumber, out _);
    }

    /// <summary>
    /// 串行停止实例并在持锁后复核空闲状态
    /// </summary>
    /// <param name="appId">软件标识</param>
    /// <param name="idleOnly">是否仅回收空闲实例</param>
    /// <param name="ct">取消信号</param>
    /// <returns>清理任务</returns>
    private async Task StopUnderGateAsync(string appId, bool idleOnly, CancellationToken ct)
    {
        if (!gates.TryGetValue(appId, out var gate))
        {
            return;
        }

        await gate.WaitAsync(ct);
        try
        {
            lock (registry)
            {
                if (idleOnly && instances.GetValueOrDefault(appId)?.Policy?.Lifecycle == "daemon")
                {
                    return;
                }
            }
            if (idleOnly && GetSessionSnapshot(appId) is { } info &&
                (info.ActiveRequests != 0 || Now - info.LastActiveAtMs < info.IdleTimeoutSeconds * 1000L))
            {
                return;
            }

            await RemoveAsync(appId);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// 撤销令牌并终止子进程
    /// </summary>
    /// <param name="appId">软件标识</param>
    /// <returns>清理任务</returns>
    private async Task RemoveAsync(string appId)
    {
        Instance? entry;
        lock (registry)
        {
            if (!instances.Remove(appId, out entry))
            {
                return;
            }
        }

        using (entry.Client)
        {
            using (var child = entry.Child)
            {
                try
                {
                    if (!child.HasExited && OperatingSystem.IsLinux() && File.Exists("/bin/kill"))
                    {
                        if (entry.Policy?.Hooks?.OnShutdownPath is { Length: > 0 } path)
                        {
                            await SendHookAsync(entry.Client, appId, path);
                        }
                        using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2)))
                        {
                            try
                            {
                                using (var signal = Process.Start("/bin/kill", $"-TERM {child.Id}"))
                                {
                                    await child.WaitForExitAsync(deadline.Token);
                                }
                            }
                            catch (Exception ex) when (ex is OperationCanceledException or System.ComponentModel.Win32Exception)
                            {
                                logger.LogDebug(ex, "Graceful stop failed for {AppId}", appId);
                            }
                        }
                    }

                    if (!child.HasExited)
                    {
                        child.Kill(entireProcessTree: true);
                        await child.WaitForExitAsync();
                    }
                }
                catch (InvalidOperationException) when (child.HasExited)
                {
                    // 进程已自行退出
                }
                finally
                {
                    File.Delete(entry.SocketPath);
                }
            }
        }

        foreach (var hook in stopHooks)
        {
            try
            {
                await hook(appId, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "App stopped cleanup hook failed for {AppId}", appId);
            }
        }
    }

    /// <summary>
    /// 转发已授权的应用请求并持有活动计数
    /// </summary>
    /// <param name="context">网关请求</param>
    /// <param name="appId">软件标识</param>
    /// <param name="subPath">后端相对路径</param>
    /// <param name="caller">可信调用身份</param>
    /// <returns>代理任务</returns>
    public async Task ProxyHttpAsync(HttpContext context, string appId, string subPath, MistyBerryCallerIdentity caller)
    {
        var ct = context.RequestAborted;
        if (appId == RuntimeId)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        if (DevSessions.TryGetValue(appId, out var dev))
        {
            using var devClient = new HttpClient(new SocketsHttpHandler
            {
                UseCookies = false, AllowAutoRedirect = false, UseProxy = false,
                ConnectCallback = (_, cancel) => ConnectAsync(dev.BackendSocket, cancel)
            });
            await WithCallerAsync(appId, caller, scoped => ForwardAsync(context, devClient, subPath, scoped));
            return;
        }
        Instance entry;
        while (true)
        {
            var session = await EnsureRunningAsync(appId, ct);
            var gate = gates[appId];
            await gate.WaitAsync(ct);
            try
            {
                lock (registry)
                {
                    if (instances.TryGetValue(appId, out var live) && live.Child.Id == session.Pid && !live.Child.HasExited)
                    {
                        entry = live;
                        Interlocked.Increment(ref entry.Active);
                        Interlocked.Exchange(ref entry.Last, Now);
                        break;
                    }
                }
            }
            finally
            {
                gate.Release();
            }
        }

        try
        {
            await WithCallerAsync(appId, caller, scoped => ForwardAsync(context, entry.Client, subPath, scoped));
            if (RealtimeHub is not null &&
                !context.WebSockets.IsWebSocketRequest &&
                context.Response.StatusCode is >= 200 and < 300 &&
                (HttpMethods.IsPost(context.Request.Method) ||
                 HttpMethods.IsPut(context.Request.Method) ||
                 HttpMethods.IsPatch(context.Request.Method) ||
                 HttpMethods.IsDelete(context.Request.Method)))
            {
                RealtimeHub.PublishTransientInvalidation(
                    $"app.{appId}.changed",
                    caller.AccountId > 0 ? caller.AccountId : null,
                    TimeSpan.FromMilliseconds(300));
            }
        }
        finally
        {
            Interlocked.Exchange(ref entry.Last, Now);
            Interlocked.Decrement(ref entry.Active);
        }
    }

    /// <summary>
    /// 剥离客户端身份头后从内部特征重建受控转发标记, 保留流式响应语义
    /// </summary>
    /// <param name="context">HTTP 上下文</param>
    /// <param name="client">套接字客户端</param>
    /// <param name="subPath">后端相对路径</param>
    /// <param name="caller">可信调用身份</param>
    /// <returns>异步任务</returns>
    private static async Task ForwardAsync(HttpContext context, HttpClient client, string subPath, MistyBerryCallerIdentity caller)
    {
        var ct = context.RequestAborted;
        var req = context.Request;
        var query = req.Query.ContainsKey("__mistyberry_ticket")
            ? QueryString.Create(req.Query.Where(q => !q.Key.Equals("__mistyberry_ticket", StringComparison.OrdinalIgnoreCase))).Value : req.QueryString.Value;
        if (context.WebSockets.IsWebSocketRequest)
        {
            await ProxyWebSocketAsync(context, client, subPath, query, caller);
            return;
        }
        using (var message = new HttpRequestMessage(new HttpMethod(req.Method),
            "http://mistyberry-app.local/" + subPath.TrimStart('/') + query))
        {
            if (req.ContentLength > 0 || req.Headers.ContainsKey("Transfer-Encoding") ||
                context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpRequestBodyDetectionFeature>()?.CanHaveBody == true)
            {
                message.Content = new StreamContent(req.Body);
            }

            var excluded = HopHeaders(req.Headers.Connection.ToString());
            excluded.UnionWith(["Cookie", "Authorization", "Host", "Accept-Language"]);
            foreach (var header in req.Headers)
            {
                if (excluded.Contains(header.Key) || header.Key.StartsWith("X-MistyBerry-", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!message.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray()))
                {
                    message.Content?.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray());
                }
            }

            if (context.Features.Get<BrowserMcpDispatch>() is not null)
            {
                message.Headers.Add("X-MistyBerry-Browser-Mcp", "1");
            }
            if (context.Features.Get<McpTaskDispatch>() is { } check)
            {
                message.Headers.Add("X-MistyBerry-Workspace-Check", check.Id);
            }
            if (context.Features.Get<SourceScope>() is { } scope)
            {
                message.Headers.Add("X-MistyBerry-Source-Root", Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(scope.Root)));
                message.Headers.Add("X-MistyBerry-Source-Generation", scope.Id);
                if (scope.Preview is not null)
                {
                    message.Headers.Add("X-MistyBerry-Source-Preview", scope.Preview);
                }
                if (scope.Cursor is not null)
                {
                    message.Headers.Add("X-MistyBerry-Source-Cursor", scope.Cursor);
                }
            }
            message.Headers.Add(MistyBerryAppHost.HeaderAccountId, caller.AccountId.ToString(CultureInfo.InvariantCulture));
            message.Headers.Add(MistyBerryAppHost.HeaderUsername, caller.Username);
            if (caller.LinuxUid is { } uid)
            {
                message.Headers.Add(MistyBerryAppHost.HeaderLinuxUid, uid.ToString(CultureInfo.InvariantCulture));
            }

            message.Headers.Add(MistyBerryAppHost.HeaderIsAdmin, caller.IsAdmin ? "1" : "0");
            message.Headers.Add(MistyBerryAppHost.HeaderSudoActive, caller.SudoActive ? "1" : "0");
            if (context.Features.Get<CronDelegation>() is { } task)
            {
                message.Headers.Add(MistyBerryAppHost.HeaderDelegatedTaskToken, task.Token);
            }
            else
            {
                message.Headers.Add(MistyBerryAppHost.HeaderTraceId, caller.TraceId);
            }
            message.Headers.TryAddWithoutValidation("Accept-Language", req.Headers.AcceptLanguage.Count > 0
                ? req.Headers.AcceptLanguage.ToString() : Core.KernelLocalizer.Locale(context));
            using (var response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                if (context.Features.Get<SourceScope>() is { } source)
                {
                    await response.Content.LoadIntoBufferAsync(8388608, ct);
                    if (!await source.Validate())
                    {
                        context.Response.StatusCode = StatusCodes.Status403Forbidden;
                        return;
                    }
                }
                context.Response.StatusCode = (int)response.StatusCode;
                var blocked = HopHeaders(response.Headers.Connection.ToString());
                blocked.Add("Set-Cookie");
                if (context.Response.Headers.ContainsKey("Access-Control-Allow-Origin"))
                {
                    blocked.Add("Access-Control-Allow-Origin");
                    blocked.Add("Access-Control-Allow-Credentials");
                }
                foreach (var header in response.Headers.Concat(response.Content.Headers))
                {
                    if (!blocked.Contains(header.Key))
                    {
                        context.Response.Headers[header.Key] = header.Value.ToArray();
                    }
                }

                if (response.Content.Headers.ContentType?.MediaType == "text/event-stream")
                {
                    context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpResponseBodyFeature>()?.DisableBuffering();
                    await context.Response.StartAsync(ct);
                    var stream = await response.Content.ReadAsStreamAsync(ct);
                    var bytes = new byte[16384];
                    while (await stream.ReadAsync(bytes, ct) is var read && read > 0)
                    {
                        await context.Response.Body.WriteAsync(bytes.AsMemory(0, read), ct);
                        await context.Response.Body.FlushAsync(ct);
                    }
                    return;
                }
                await response.Content.CopyToAsync(context.Response.Body, ct);
            }
        }
    }

    /// <summary>
    /// 汇总逐跳头与连接指定的扩展头
    /// </summary>
    /// <param name="connection">连接头值</param>
    /// <returns>禁止转发的头集合</returns>
    private static HashSet<string> HopHeaders(string connection)
    {
        var headers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Connection", "Transfer-Encoding", "Upgrade", "Keep-Alive", "TE", "Trailer",
            "Proxy-Authenticate", "Proxy-Authorization", "Proxy-Connection"
        };
        headers.UnionWith(connection.Split(',', StringSplitOptions.TrimEntries));
        return headers;
    }

    /// <summary>
    /// 启动空闲回收循环
    /// </summary>
    /// <param name="cancellationToken">启动取消信号</param>
    /// <returns>启动任务</returns>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await StartDaemonsAsync(cancellationToken);
        reaper = ReapAsync(shutdown.Token);
    }

    /// <summary>
    /// 定期回收空闲或异常退出的实例
    /// </summary>
    /// <param name="ct">停止信号</param>
    /// <returns>循环任务</returns>
    private async Task ReapAsync(CancellationToken ct)
    {
        using (var timer = new PeriodicTimer(TimeSpan.FromSeconds(5)))
        {
            try
            {
                while (await timer.WaitForNextTickAsync(ct))
                {
                    await StartDaemonsAsync(ct);
                    string[] ids;
                    lock (registry)
                    {
                        ids = instances.Keys.ToArray();
                    }

                    foreach (var id in ids)
                    {
                        try
                        {
                            await StopUnderGateAsync(id, true, ct);
                        }
                        catch (Exception ex) when (!ct.IsCancellationRequested)
                        {
                            logger.LogWarning(ex, "Cannot reap {AppId}", id);
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // 内核正在退出
            }
        }
    }

    /// <summary>
    /// 取消启动并等待全部后端退出
    /// </summary>
    /// <param name="cancellationToken">宿主停止信号</param>
    /// <returns>停机任务</returns>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await shutdown.CancelAsync();
        await reaper;
        await Task.WhenAll(gates.Keys.Select(id => StopAppAsync(id)));
    }

    /// <summary>
    /// 释放监管资源
    /// </summary>
    /// <returns>释放任务</returns>
    public async ValueTask DisposeAsync()
    {
        if (!shutdown.IsCancellationRequested)
        {
            await StopAsync(CancellationToken.None);
        }

        shutdown.Dispose();
    }
}
