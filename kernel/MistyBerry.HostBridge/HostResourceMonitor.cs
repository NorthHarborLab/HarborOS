using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace MistyBerry.HostBridge;

/// <summary>
/// 直接从 Linux /proc 与 /sys 内核虚拟文件系统采样整机 CPU, 内存, 磁盘, 网络与进程表并执行安全进程控制
/// </summary>
public sealed class HostResourceMonitor
{
    /// <summary>
    /// 仅合并同一台主机尚未返回的物理读数, 不复用上一次已完成的温度
    /// </summary>
    private static readonly SensorProbe HostSensors = new("/sys");

    /// <summary>
    /// 自定义挂载点使用独立采样器, 不共享其他主机的数据
    /// </summary>
    private readonly SensorProbe _sensors;

    /// <summary>
    /// 隔离不可取消的驱动属性读取, 单个订阅取消时仅终止自身等待
    /// </summary>
    /// <param name="root">传感器挂载目录</param>
    private sealed class SensorProbe(string root)
    {
        /// <summary>
        /// 保护共享任务的创建和替换, 不在锁内等待驱动
        /// </summary>
        private readonly object _gate = new();

        /// <summary>
        /// 当前仍在采集的温度与显卡数据
        /// </summary>
        private Task<HostSensorMetrics>? _pending;

        /// <summary>
        /// 合并历史记录与实时监控的并发请求, 允许停机时提前返回
        /// </summary>
        /// <param name="ct">单次订阅或后台服务的取消信号</param>
        /// <returns>本轮实际传感器读数</returns>
        internal Task<HostSensorMetrics> ReadAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            lock (_gate)
            {
                if (_pending is null || _pending.IsCompleted)
                {
                    _pending = Task.Run(() => LinuxSensorReader.Read(root), CancellationToken.None);
                }

                return _pending.WaitAsync(ct);
            }
        }
    }

    /// <summary>
    /// 定义首次冷启动采样时用于生成真实首屏 CPU 与吞吐差分的快速微采样等待毫秒数常量
    /// </summary>
    public const int ColdStartMicroSampleDelayMilliseconds = 80;

    /// <summary>
    /// 定义高并发突发请求共享最近一次完整采样计算结果的最小合并窗口毫秒数常量
    /// </summary>
    private const long BurstCoalesceWindowMilliseconds = 35;

    /// <summary>
    /// 定义单文件池化字节读取缓冲区大小常量, 严格小于 85000 字节以避免进入大对象堆 LOH
    /// </summary>
    private const int PooledReadBufferSize = 8192;

    /// <summary>
    /// 定义单个进程命令行最大读取字节数上限常量以防止超大参数进入 LOH
    /// </summary>
    private const int MaxCmdlineBytes = 4096;

    /// <summary>
    /// 定义标准 Linux 块设备扇区字节大小常量
    /// </summary>
    private const long DiskSectorBytes = 512L;

    /// <summary>
    /// 定义虚拟或伪文件系统集合以过滤物理磁盘挂载分区
    /// </summary>
    internal static readonly HashSet<string> VirtualMountFileSystems = new(StringComparer.OrdinalIgnoreCase)
    {
        "proc",
        "sysfs",
        "devtmpfs",
        "devpts",
        "tmpfs",
        "securityfs",
        "cgroup",
        "cgroup2",
        "pstore",
        "efivarfs",
        "bpf",
        "autofs",
        "mqueue",
        "hugetlbfs",
        "debugfs",
        "tracefs",
        "fusectl",
        "configfs",
        "ramfs",
        "squashfs",
        "overlay",
        "nsfs",
        "rpc_pipefs",
        "binfmt_misc",
    };

    /// <summary>
    /// 保存宿主机 /proc 根目录路径
    /// </summary>
    private readonly string _procRoot;

    /// <summary>
    /// 保存宿主机 /sys 根目录路径
    /// </summary>
    private readonly string _sysRoot;

    /// <summary>
    /// 保存宿主机 Linux 账户映射读取器
    /// </summary>
    private readonly LinuxPasswdReader _passwdReader;

    /// <summary>
    /// 保存内核每秒时钟滴答频率 USER_HZ
    /// </summary>
    private readonly long _clockTicksPerSecond;

    /// <summary>
    /// 保存系统内存页字节大小
    /// </summary>
    private readonly long _pageSizeBytes;

    /// <summary>
    /// 保存串行化底层 /proc 滑动窗口差分采样的异步信号量
    /// </summary>
    private readonly SemaphoreSlim _sampleGate = new(1, 1);

    /// <summary>
    /// 保存保护最近采样快照指针并发读写的轻量锁对象
    /// </summary>
    private readonly object _stateLock = new();

    /// <summary>
    /// 保存上一次采样的原始内核计数器基线
    /// </summary>
    private RawSystemSample? _previousRawSample;

    /// <summary>
    /// 保存最近一次已完成差分计算的整机监控快照缓存
    /// </summary>
    private ComputedSystemSample? _lastComputedSample;

    /// <summary>
    /// 硬件订阅独立的差分基线, 避免干扰进程速率
    /// </summary>
    private RawSystemSample? _previousHardware;

    /// <summary>
    /// 多个桌面共享的最近一次硬件采样
    /// </summary>
    private ComputedSystemSample? _lastHardware;

    /// <summary>
    /// 初始化面向宿主机真实 /proc 与 /sys 文件系统的原生资源监控采样器实例
    /// </summary>
    /// <param name="passwdReader">可选宿主机账户读取器</param>
    /// <param name="procRoot">可选自定义 proc 根目录路径, 默认 /proc</param>
    /// <param name="sysRoot">可选自定义 sys 根目录路径, 默认 /sys</param>
    public HostResourceMonitor(
        LinuxPasswdReader? passwdReader = null,
        string procRoot = "/proc",
        string sysRoot = "/sys")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(procRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(sysRoot);
        _passwdReader = passwdReader ?? new LinuxPasswdReader();
        _procRoot = procRoot;
        _sysRoot = sysRoot;
        _sensors = sysRoot == "/sys" ? HostSensors : new SensorProbe(sysRoot);
        _clockTicksPerSecond = Math.Max(1L, Sysconf(2));
        var sysPageSize = Environment.SystemPageSize;
        _pageSizeBytes = sysPageSize > 0 ? sysPageSize : 4096L;
    }

    /// <summary>
    /// 判定目标进程是否属于禁止终止的核心系统进程, 内核线程, 主监听 sshd 或 MistyBerry 自身守护进程
    /// </summary>
    /// <param name="pid">目标进程 PID</param>
    /// <param name="ppid">目标父进程 PPID</param>
    /// <param name="name">进程短名称 comm</param>
    /// <param name="hasCmdline">进程在 /proc/pid/cmdline 中是否包含非空用户态参数</param>
    /// <param name="commandLine">规范化后的进程命令行文本</param>
    /// <param name="unitName">关联的 systemd 服务单元名</param>
    /// <param name="callerPid">可选调用方内核进程 PID</param>
    /// <returns>命中防自杀或核心系统保护规则时返回 true, 否则返回 false</returns>
    public static bool IsProtectedProcess(
        int pid,
        int ppid,
        string name,
        bool hasCmdline,
        string commandLine,
        string? unitName = null,
        int? callerPid = null)
    {
        if (pid <= 2)
        {
            return true;
        }

        if (!hasCmdline && (ppid == 2 || pid == 2 || ppid == 0))
        {
            return true;
        }

        if (pid == Environment.ProcessId || (callerPid is > 0 && pid == callerPid.Value))
        {
            return true;
        }

        if (IsMistyBerryRuntimeProcess(name, commandLine, unitName))
        {
            return true;
        }

        if (IsMainSshdDaemon(ppid, name, commandLine))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// 采集宿主机 CPU, 内存, 物理磁盘, 网络接口, 用户聚合与过滤排序后的进程任务快照
    /// </summary>
    /// <param name="query">可选进程筛选, 排序, 截断与调用方 PID 参数</param>
    /// <param name="hostAgentConnected">当前是否通过特权守护进程采集</param>
    /// <param name="cancellationToken">用于取消异步操作的令牌</param>
    /// <returns>完整宿主机资源与进程快照</returns>
    public async Task<HostResourceSnapshot> GetSnapshotAsync(
        HostMonitorSnapshotQuery? query = null,
        bool hostAgentConnected = false,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var effectiveQuery = query ?? new HostMonitorSnapshotQuery();
        var (sortBy, descending) = NormalizeSortOptions(effectiveQuery.SortBy, effectiveQuery.SortOrder);
        var stateFilter = NormalizeStateFilter(effectiveQuery.State);
        var effectiveLimit = Math.Clamp(effectiveQuery.Limit <= 0 ? 300 : effectiveQuery.Limit, 1, 2000);

        ComputedSystemSample computed;
        await _sampleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var nowTicks = Stopwatch.GetTimestamp();
            var hardware = effectiveQuery.SummaryOnly;
            var includeSensors = !hardware || effectiveQuery.IncludeSensors;
            var previous = hardware ? _previousHardware : _previousRawSample;
            var cached = hardware ? _lastHardware : _lastComputedSample;
            var window = effectiveQuery.Streaming ? 750 : BurstCoalesceWindowMilliseconds;
            if (cached is not null
                && (!includeSensors || cached.Sensors is not null)
                && ElapsedMilliseconds(cached.StopwatchTimestamp, nowTicks) < window)
            {
                computed = cached;
            }
            else
            {
                var raw = CaptureRawSample(hardware);
                if (previous is null)
                {
                    previous = raw;
                    await Task.Delay(ColdStartMicroSampleDelayMilliseconds, cancellationToken).ConfigureAwait(false);
                    raw = CaptureRawSample(hardware);
                }

                var sensors = includeSensors ? await _sensors.ReadAsync(cancellationToken).ConfigureAwait(false) : null;
                computed = ComputeSample(previous, raw, hardware, sensors);
                if (hardware)
                {
                    _previousHardware = raw;
                    _lastHardware = computed;
                }
                else
                {
                    _previousRawSample = raw;
                    lock (_stateLock)
                    {
                        _lastComputedSample = computed;
                    }
                }
            }
        }
        finally
        {
            _sampleGate.Release();
        }

        return ProjectSnapshot(
            computed,
            effectiveQuery.Search,
            effectiveQuery.User,
            stateFilter,
            sortBy,
            descending,
            effectiveLimit,
            effectiveQuery.CallerPid,
            hostAgentConnected);
    }

    /// <summary>
    /// 读取单个宿主机进程的完整详情, 包含可执行路径, 工作目录, 打开句柄数与共享内存指标
    /// </summary>
    /// <param name="pid">目标进程 PID</param>
    /// <param name="callerPid">可选调用方内核进程 PID</param>
    /// <param name="cancellationToken">用于取消异步操作的令牌</param>
    /// <returns>进程完整详情对象, 进程不存在或已退出时返回 null</returns>
    public Task<HostProcessDetail?> GetProcessDetailAsync(
        int pid,
        int? callerPid = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (pid <= 0)
        {
            throw new HostBridgeException(400, "invalid_process_pid", "进程 PID 必须为正整数");
        }

        var (usersByUid, _) = _passwdReader.ReadIdentityMaps();
        var memInfo = ReadMemoryMetrics();
        var bootTimeSeconds = ReadBootTimeUnixSeconds();
        if (!TryReadRawProcess(pid, usersByUid, out var raw))
        {
            return Task.FromResult<HostProcessDetail?>(null);
        }

        ComputedProcessRate cachedRate = default;
        var hasCachedRate = false;
        lock (_stateLock)
        {
            if (_lastComputedSample is not null
                && _lastComputedSample.ProcessRates.TryGetValue(pid, out var foundRate)
                && foundRate.StartTimeTicks == raw.StartTimeTicks)
            {
                cachedRate = foundRate;
                hasCachedRate = true;
            }
        }

        var procDir = Path.Combine(_procRoot, pid.ToString(CultureInfo.InvariantCulture));
        var executablePath = TryResolveProcLink(Path.Combine(procDir, "exe"));
        var cwd = TryResolveProcLink(Path.Combine(procDir, "cwd"));
        var openFds = TryCountOpenFileDescriptors(Path.Combine(procDir, "fd"));
        var isProtected = IsProtectedProcess(
            raw.Pid,
            raw.Ppid,
            raw.Name,
            raw.HasCmdline,
            raw.CommandLine,
            raw.UnitName,
            callerPid);
        var memPercent = memInfo.TotalBytes > 0
            ? Math.Clamp(Math.Round((double)raw.MemoryRssBytes / memInfo.TotalBytes * 100.0, 2), 0.0, 100.0)
            : 0.0;
        var cpuTimeSeconds = Math.Round((double)raw.TotalCpuTicks / _clockTicksPerSecond, 2);
        var startTimeUtc = FormatProcessStartTimeUtc(bootTimeSeconds, raw.StartTimeTicks);
        var diskReadRate = hasCachedRate
            ? cachedRate.DiskReadBytesPerSec
            : (raw.IoReadBytes.HasValue ? 0.0 : (double?)null);
        var diskWriteRate = hasCachedRate
            ? cachedRate.DiskWriteBytesPerSec
            : (raw.IoWriteBytes.HasValue ? 0.0 : (double?)null);

        var detail = new HostProcessDetail(
            Pid: raw.Pid,
            Ppid: raw.Ppid,
            Name: raw.Name,
            State: MapProcessStateName(raw.StateChar),
            Username: raw.Username,
            Uid: raw.Uid,
            CpuPercent: hasCachedRate ? cachedRate.CpuPercent : 0.0,
            MemoryRssBytes: raw.MemoryRssBytes,
            MemoryPercent: memPercent,
            MemoryVmsBytes: raw.MemoryVmsBytes,
            MemorySharedBytes: raw.MemorySharedBytes,
            DiskReadBytesPerSec: diskReadRate,
            DiskWriteBytesPerSec: diskWriteRate,
            DiskReadTotalBytes: raw.IoReadBytes,
            DiskWriteTotalBytes: raw.IoWriteBytes,
            Threads: raw.Threads,
            Nice: raw.Nice,
            StartTimeUtc: startTimeUtc,
            CpuTimeSeconds: cpuTimeSeconds,
            UnitName: raw.UnitName,
            CommandLine: raw.CommandLine,
            ExecutablePath: executablePath,
            Cwd: cwd,
            OpenFileDescriptors: openFds,
            StartTimeTicks: raw.StartTimeTicks,
            IsProtected: isProtected);

        return Task.FromResult<HostProcessDetail?>(detail);
    }

    /// <summary>
    /// 在校验范围与跨用户或提优先级 Sudo 边界后通过 POSIX setpriority 调整目标进程的调度 nice 值
    /// </summary>
    /// <param name="pid">目标进程正整数 PID</param>
    /// <param name="nice">目标 nice 值, 范围 -20 至 19</param>
    /// <param name="actorUid">登录用户编号</param>
    /// <param name="sudo">已验证的提权状态</param>
    /// <param name="callerPid">调用端进程号</param>
    /// <param name="cancellationToken">用于取消异步操作的令牌</param>
    /// <returns>优先级调整结果</returns>
    public Task<HostProcessPriorityResult> SetProcessPriorityAsync(
        int pid,
        int nice,
        int actorUid,
        bool sudo = false,
        int? callerPid = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (pid <= 0)
        {
            throw new HostBridgeException(400, "invalid_process_pid", "进程 PID 必须为正整数");
        }

        if (nice is < -20 or > 19)
        {
            throw new HostBridgeException(400, "invalid_process_nice", "进程 nice 调度优先级必须位于 -20 至 19 范围内");
        }

        var (usersByUid, _) = _passwdReader.ReadIdentityMaps();
        if (!TryReadRawProcess(pid, usersByUid, out var target))
        {
            throw new HostBridgeException(404, "monitor_process_not_found", $"目标进程 {pid} 不存在或已退出");
        }

        if (IsProtectedProcess(pid, target.Ppid, target.Name, target.HasCmdline, target.CommandLine, target.UnitName, callerPid))
        {
            throw new HostBridgeException(403, "monitor_process_protected", "禁止调整核心进程");
        }

        var isRaisingPriority = nice < target.Nice;
        if (actorUid < 0 || target.Uid < 0 || (!sudo && (target.Uid != actorUid || isRaisingPriority)))
        {
            throw new HostBridgeException(
                403,
                "sudo_elevation_required",
                "调高进程调度优先级或调整非本人进程优先级需要先完成 Sudo 提权验证");
        }

        var effectiveUid = LinuxPeerCredentials.GetCurrentEffectiveUid();
        if (effectiveUid > 0
            && (target.Uid != effectiveUid
                || isRaisingPriority
                || actorUid != effectiveUid))
        {
            throw new HostBridgeException(
                503,
                "host_agent_required",
                "调高进程优先级或跨用户调整优先级需要连接 root 特权守护进程 MistyBerry.HostAgent");
        }

        if (SetPriority(0, pid, nice) != 0)
        {
            var errno = Marshal.GetLastPInvokeError();
            if (errno == 3)
            {
                throw new HostBridgeException(404, "monitor_process_not_found", $"目标进程 {pid} 已退出");
            }

            if (errno is 1 or 13)
            {
                if (effectiveUid != 0)
                {
                    throw new HostBridgeException(
                        503,
                        "host_agent_required",
                        "当前运行权限不足以设置该 nice 优先级, 请通过 MistyBerry.HostAgent 执行");
                }

                throw new HostBridgeException(403, "monitor_priority_denied", $"内核拒绝调整进程 {pid} 的调度优先级");
            }

            throw new HostBridgeException(
                400,
                "monitor_priority_failed",
                $"设置进程 {pid} nice 优先级为 {nice} 失败 (errno={errno})");
        }

        return Task.FromResult(new HostProcessPriorityResult(pid, nice, true));
    }

    /// <summary>
    /// 规范化并校验进程列表排序字段与排序方向
    /// </summary>
    /// <param name="sortBy">可选排序字段</param>
    /// <param name="sortOrder">可选排序方向</param>
    /// <returns>规范化排序字段与是否降序元组</returns>
    public static (string SortBy, bool Descending) NormalizeSortOptions(string? sortBy, string? sortOrder)
    {
        string normalizedBy;
        if (string.IsNullOrWhiteSpace(sortBy))
        {
            normalizedBy = "cpu";
        }
        else
        {
            normalizedBy = sortBy.Trim().ToLowerInvariant() switch
            {
                "cpu" => "cpu",
                "memory" => "memory",
                "disk" => "disk",
                "pid" => "pid",
                "name" => "name",
                "threads" => "threads",
                _ => throw new HostBridgeException(
                    400,
                    "invalid_monitor_sort",
                    "进程排序字段仅支持 cpu, memory, disk, pid, name 或 threads"),
            };
        }

        bool descending;
        if (string.IsNullOrWhiteSpace(sortOrder))
        {
            descending = normalizedBy is "cpu" or "memory" or "disk" or "threads";
        }
        else
        {
            descending = sortOrder.Trim().ToLowerInvariant() switch
            {
                "desc" => true,
                "asc" => false,
                _ => throw new HostBridgeException(
                    400,
                    "invalid_monitor_sort_order",
                    "排序方向仅支持 asc 或 desc"),
            };
        }

        return (normalizedBy, descending);
    }

    /// <summary>
    /// 规范化并校验进程状态过滤条件
    /// </summary>
    /// <param name="state">可选进程状态过滤词</param>
    /// <returns>规范化的小写状态筛选词</returns>
    public static string NormalizeStateFilter(string? state)
    {
        if (string.IsNullOrWhiteSpace(state))
        {
            return "all";
        }

        var normalized = state.Trim().ToLowerInvariant();
        return normalized switch
        {
            "all" => "all",
            "running" or "r" => "running",
            "sleeping" or "s" => "sleeping",
            "disk-sleep" or "d" => "disk-sleep",
            "stopped" or "t" => "stopped",
            "zombie" or "z" => "zombie",
            "idle" or "i" => "idle",
            _ => throw new HostBridgeException(
                400,
                "invalid_monitor_state",
                "进程状态筛选仅支持 all, running, sleeping, disk-sleep, stopped, zombie 或 idle"),
        };
    }

    /// <summary>
    /// 执行单次全量 /proc 与 /sys 内核虚拟文件读取并构建原始计数器快照
    /// </summary>
    /// <param name="hardware">只计算资源卡需要的硬件指标</param>
    /// <returns>单次采样的原始系统快照</returns>
    private RawSystemSample CaptureRawSample(bool hardware)
    {
        var timestamp = Stopwatch.GetTimestamp();
        var sampledAtUtc = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        var procStat = ReadProcStat();
        var cpuInfo = ReadCpuInfo(procStat.CoreCounters.Count);
        var (load1, load5, load15) = ReadLoadAverage();
        var uptimeSeconds = ReadUptimeSeconds();
        var bootTimeSeconds = procStat.BootTimeUnixSeconds > 0
            ? procStat.BootTimeUnixSeconds
            : Math.Max(0.0, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0 - uptimeSeconds);
        var memory = ReadMemoryMetrics();
        var diskCounters = ReadDiskCounters();
        var netCounters = ReadNetworkCounters();
        List<RawProcessSample> processes = [];
        if (!hardware)
        {
            var (usersByUid, _) = _passwdReader.ReadIdentityMaps();
            processes = ReadAllRawProcesses(usersByUid);
        }

        return new RawSystemSample(
            StopwatchTimestamp: timestamp,
            SampledAtUtc: sampledAtUtc,
            BootTimeUnixSeconds: bootTimeSeconds,
            UptimeSeconds: uptimeSeconds,
            LoadAvg1: load1,
            LoadAvg5: load5,
            LoadAvg15: load15,
            ProcStat: procStat,
            CpuTopology: cpuInfo,
            Memory: memory,
            DiskCounters: diskCounters,
            NetworkCounters: netCounters,
            Processes: processes);
    }

    /// <summary>
    /// 对前后两次原始内核快照执行滑动窗口差分以产出 CPU%, 磁盘吞吐, 网络速率, 用户汇总与全量进程列表
    /// </summary>
    /// <param name="previous">前一次原始快照</param>
    /// <param name="current">当前最新原始快照</param>
    /// <param name="summaryOnly">摘要模式跳过进程差分</param>
    /// <param name="sensors">当前温度与显卡传感器读数, 未订阅时为空</param>
    /// <returns>已完成差分计算的整机快照</returns>
    private ComputedSystemSample ComputeSample(
        RawSystemSample previous,
        RawSystemSample current,
        bool summaryOnly,
        HostSensorMetrics? sensors)
    {
        var elapsedSeconds = Math.Max(0.001, ElapsedSeconds(previous.StopwatchTimestamp, current.StopwatchTimestamp));
        var elapsedMs = elapsedSeconds * 1000.0;

        var totalCpuPercent = ComputeCpuUtilizationPercent(previous.ProcStat.TotalCpu, current.ProcStat.TotalCpu);
        var coreCount = Math.Max(current.ProcStat.CoreCounters.Count, current.CpuTopology.CoreMhz.Length);
        if (coreCount <= 0)
        {
            coreCount = Math.Max(1, Environment.ProcessorCount);
        }

        var cores = new HostCpuCoreMetrics[coreCount];
        var mhzSum = 0.0;
        var mhzCount = 0;
        for (var i = 0; i < coreCount; i++)
        {
            var coreUtil = i < current.ProcStat.CoreCounters.Count && i < previous.ProcStat.CoreCounters.Count
                ? ComputeCpuUtilizationPercent(previous.ProcStat.CoreCounters[i], current.ProcStat.CoreCounters[i])
                : totalCpuPercent;
            var coreMhz = i < current.CpuTopology.CoreMhz.Length ? current.CpuTopology.CoreMhz[i] : 0.0;
            if (coreMhz > 0)
            {
                mhzSum += coreMhz;
                mhzCount++;
            }

            cores[i] = new HostCpuCoreMetrics(i, coreUtil, Math.Round(coreMhz, 1));
        }

        var avgMhz = mhzCount > 0 ? Math.Round(mhzSum / mhzCount, 1) : 0.0;
        var ctxtPerSec = current.ProcStat.ContextSwitches >= previous.ProcStat.ContextSwitches
            ? Math.Round((current.ProcStat.ContextSwitches - previous.ProcStat.ContextSwitches) / elapsedSeconds, 2)
            : 0.0;
        var intrPerSec = current.ProcStat.Interrupts >= previous.ProcStat.Interrupts
            ? Math.Round((current.ProcStat.Interrupts - previous.ProcStat.Interrupts) / elapsedSeconds, 2)
            : 0.0;

        var prevSystemJiffies = previous.ProcStat.TotalCpu.TotalJiffies;
        var currSystemJiffies = current.ProcStat.TotalCpu.TotalJiffies;
        var deltaSystemJiffies = currSystemJiffies > prevSystemJiffies
            ? currSystemJiffies - prevSystemJiffies
            : 0UL;

        var prevProcsByPid = new Dictionary<int, RawProcessSample>(previous.Processes.Count);
        foreach (var prevProc in previous.Processes)
        {
            prevProcsByPid[prevProc.Pid] = prevProc;
        }

        var allProcesses = new List<HostProcessSummary>(current.Processes.Count);
        var processRates = new Dictionary<int, ComputedProcessRate>(current.Processes.Count);
        var userAggregates = new Dictionary<int, UserAggregateAccumulator>();
        var runningCount = 0;
        var totalThreadCount = 0;

        foreach (var raw in current.Processes)
        {
            if (raw.StateChar == 'R')
            {
                runningCount++;
            }

            totalThreadCount += raw.Threads;

            var cpuPercent = 0.0;
            double? diskReadPerSec = raw.IoReadBytes.HasValue ? 0.0 : null;
            double? diskWritePerSec = raw.IoWriteBytes.HasValue ? 0.0 : null;

            if (prevProcsByPid.TryGetValue(raw.Pid, out var prevRaw)
                && prevRaw.StartTimeTicks == raw.StartTimeTicks)
            {
                if (deltaSystemJiffies > 0 && raw.TotalCpuTicks >= prevRaw.TotalCpuTicks)
                {
                    var deltaProcTicks = raw.TotalCpuTicks - prevRaw.TotalCpuTicks;
                    cpuPercent = Math.Clamp(
                        Math.Round((double)deltaProcTicks / deltaSystemJiffies * 100.0, 2),
                        0.0,
                        100.0);
                }

                if (raw.IoReadBytes.HasValue && prevRaw.IoReadBytes.HasValue
                                             && raw.IoReadBytes.Value >= prevRaw.IoReadBytes.Value)
                {
                    diskReadPerSec = Math.Round((raw.IoReadBytes.Value - prevRaw.IoReadBytes.Value) / elapsedSeconds,
                        2);
                }

                if (raw.IoWriteBytes.HasValue && prevRaw.IoWriteBytes.HasValue
                                              && raw.IoWriteBytes.Value >= prevRaw.IoWriteBytes.Value)
                {
                    diskWritePerSec = Math.Round((raw.IoWriteBytes.Value - prevRaw.IoWriteBytes.Value) / elapsedSeconds,
                        2);
                }
            }

            var memPercent = current.Memory.TotalBytes > 0
                ? Math.Clamp(Math.Round((double)raw.MemoryRssBytes / current.Memory.TotalBytes * 100.0, 2), 0.0, 100.0)
                : 0.0;
            var cpuTimeSeconds = Math.Round((double)raw.TotalCpuTicks / _clockTicksPerSecond, 2);
            var startTimeUtc = FormatProcessStartTimeUtc(current.BootTimeUnixSeconds, raw.StartTimeTicks);
            var isProtected = IsProtectedProcess(
                raw.Pid,
                raw.Ppid,
                raw.Name,
                raw.HasCmdline,
                raw.CommandLine,
                raw.UnitName,
                callerPid: null);

            var summary = new HostProcessSummary(
                Pid: raw.Pid,
                Ppid: raw.Ppid,
                Name: raw.Name,
                State: MapProcessStateName(raw.StateChar),
                Username: raw.Username,
                Uid: raw.Uid,
                CpuPercent: cpuPercent,
                MemoryRssBytes: raw.MemoryRssBytes,
                MemoryPercent: memPercent,
                MemoryVmsBytes: raw.MemoryVmsBytes,
                MemorySharedBytes: raw.MemorySharedBytes,
                DiskReadBytesPerSec: diskReadPerSec,
                DiskWriteBytesPerSec: diskWritePerSec,
                Threads: raw.Threads,
                Nice: raw.Nice,
                StartTimeUtc: startTimeUtc,
                CpuTimeSeconds: cpuTimeSeconds,
                UnitName: raw.UnitName,
                CommandLine: raw.CommandLine,
                StartTimeTicks: raw.StartTimeTicks,
                IsProtected: isProtected);

            allProcesses.Add(summary);
            processRates[raw.Pid] =
                new ComputedProcessRate(raw.StartTimeTicks, cpuPercent, diskReadPerSec, diskWritePerSec);

            if (!userAggregates.TryGetValue(raw.Uid, out var userAcc))
            {
                userAcc = new UserAggregateAccumulator(raw.Uid, raw.Username);
            }

            userAcc.ProcessCount++;
            userAcc.ThreadCount += raw.Threads;
            userAcc.CpuPercent += cpuPercent;
            userAcc.MemoryRssBytes += raw.MemoryRssBytes;
            userAggregates[raw.Uid] = userAcc;
        }

        var users = userAggregates.Values
            .Select(acc => new HostUserResourceSummary(
                Username: acc.Username,
                Uid: acc.Uid,
                ProcessCount: acc.ProcessCount,
                ThreadCount: acc.ThreadCount,
                CpuPercent: Math.Clamp(Math.Round(acc.CpuPercent, 2), 0.0, 100.0),
                MemoryRssBytes: acc.MemoryRssBytes,
                MemoryPercent: current.Memory.TotalBytes > 0
                    ? Math.Clamp(Math.Round((double)acc.MemoryRssBytes / current.Memory.TotalBytes * 100.0, 2), 0.0, 100.0)
                    : 0.0))
            .OrderByDescending(static u => u.CpuPercent)
            .ThenByDescending(static u => u.MemoryRssBytes)
            .ThenBy(static u => u.Uid)
            .ToArray();

        var disks = BuildDiskMetrics(previous.DiskCounters, current.DiskCounters, elapsedSeconds, elapsedMs);
        var networks = BuildNetworkMetrics(previous.NetworkCounters, current.NetworkCounters, elapsedSeconds);

        var cpuMetrics = new HostCpuMetrics(
            ModelName: current.CpuTopology.ModelName,
            Architecture: FormatArchitectureName(),
            PhysicalCores: Math.Max(1, current.CpuTopology.PhysicalCores),
            LogicalProcessors: coreCount,
            UtilizationPercent: totalCpuPercent,
            CurrentMhz: avgMhz,
            LoadAvg1: current.LoadAvg1,
            LoadAvg5: current.LoadAvg5,
            LoadAvg15: current.LoadAvg15,
            UptimeSeconds: current.UptimeSeconds,
            ProcessCount: allProcesses.Count,
            RunningCount: runningCount,
            ThreadCount: totalThreadCount,
            ContextSwitchesPerSec: ctxtPerSec,
            InterruptsPerSec: intrPerSec,
            Cores: cores);

        return new ComputedSystemSample(
            StopwatchTimestamp: current.StopwatchTimestamp,
            SampledAtUtc: current.SampledAtUtc,
            Cpu: cpuMetrics,
            Memory: current.Memory,
            Disks: disks,
            Networks: networks,
            Sensors: sensors,
            Users: users,
            AllProcesses: allProcesses,
            ProcessRates: processRates);
    }

    /// <summary>
    /// 按调用方筛选条件, 排序字段, 返回条数上限与附加调用方保护 PID 投影最终快照对象
    /// </summary>
    /// <param name="sample">已完成差分的系统快照</param>
    /// <param name="search">可选搜索关键字</param>
    /// <param name="user">可选用户过滤条件</param>
    /// <param name="stateFilter">规范化状态筛选词</param>
    /// <param name="sortBy">规范化排序字段</param>
    /// <param name="descending">是否降序排列</param>
    /// <param name="limit">返回条数上限</param>
    /// <param name="callerPid">调用方内核进程 PID</param>
    /// <param name="hostAgentConnected">特权守护进程连接标记</param>
    /// <returns>面向调用方的资源与进程快照</returns>
    private static HostResourceSnapshot ProjectSnapshot(
        ComputedSystemSample sample,
        string? search,
        string? user,
        string stateFilter,
        string sortBy,
        bool descending,
        int limit,
        int? callerPid,
        bool hostAgentConnected)
    {
        var needle = string.IsNullOrWhiteSpace(search) ? string.Empty : search.Trim();
        var userFilter = string.IsNullOrWhiteSpace(user) ? string.Empty : user.Trim();
        var protectedSet = new SortedSet<int>();
        var filtered = new List<HostProcessSummary>(sample.AllProcesses.Count);

        foreach (var item in sample.AllProcesses)
        {
            var effectiveItem = callerPid is > 0 && item.Pid == callerPid.Value && !item.IsProtected
                ? item with { IsProtected = true }
                : item;

            if (effectiveItem.IsProtected)
            {
                protectedSet.Add(effectiveItem.Pid);
            }

            if (stateFilter != "all" && !MatchesStateFilter(effectiveItem.State, stateFilter))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(userFilter)
                && !string.Equals(effectiveItem.Username, userFilter, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(effectiveItem.Uid.ToString(CultureInfo.InvariantCulture), userFilter,
                    StringComparison.Ordinal))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(needle)
                && !effectiveItem.Name.Contains(needle, StringComparison.OrdinalIgnoreCase)
                && !effectiveItem.CommandLine.Contains(needle, StringComparison.OrdinalIgnoreCase)
                && !effectiveItem.Username.Contains(needle, StringComparison.OrdinalIgnoreCase)
                && !(effectiveItem.UnitName?.Contains(needle, StringComparison.OrdinalIgnoreCase) ?? false)
                && !effectiveItem.Pid.ToString(CultureInfo.InvariantCulture).Contains(needle, StringComparison.Ordinal))
            {
                continue;
            }

            filtered.Add(effectiveItem);
        }

        if (callerPid is > 0)
        {
            protectedSet.Add(callerPid.Value);
        }

        protectedSet.Add(Environment.ProcessId);

        var totalMatched = filtered.Count;
        var sorted = SortProcesses(filtered, sortBy, descending, limit);

        return new HostResourceSnapshot(
            SampledAtUtc: sample.SampledAtUtc,
            HostAgentConnected: hostAgentConnected,
            ProtectedPids: protectedSet.ToArray(),
            Cpu: sample.Cpu,
            Memory: sample.Memory,
            Disks: sample.Disks,
            Networks: sample.Networks,
            Sensors: sample.Sensors,
            Users: sample.Users,
            Processes: sorted,
            TotalProcesses: totalMatched);
    }

    /// <summary>
    /// 按指定字段与排序方向对过滤后的进程列表执行确定性排序并截取前 limit 项
    /// </summary>
    /// <param name="items">已过滤的进程集合</param>
    /// <param name="sortBy">规范化排序字段</param>
    /// <param name="descending">是否降序</param>
    /// <param name="limit">最大返回数量</param>
    /// <returns>排序截断后的进程数组</returns>
    private static HostProcessSummary[] SortProcesses(
        List<HostProcessSummary> items,
        string sortBy,
        bool descending,
        int limit)
    {
        IEnumerable<HostProcessSummary> ordered = sortBy switch
        {
            "memory" => descending
                ? items.OrderByDescending(static p => p.MemoryRssBytes).ThenBy(static p => p.Pid)
                : items.OrderBy(static p => p.MemoryRssBytes).ThenBy(static p => p.Pid),
            "disk" => descending
                ? items.OrderByDescending(static p => (p.DiskReadBytesPerSec ?? 0.0) + (p.DiskWriteBytesPerSec ?? 0.0))
                    .ThenBy(static p => p.Pid)
                : items.OrderBy(static p => (p.DiskReadBytesPerSec ?? 0.0) + (p.DiskWriteBytesPerSec ?? 0.0))
                    .ThenBy(static p => p.Pid),
            "pid" => descending
                ? items.OrderByDescending(static p => p.Pid)
                : items.OrderBy(static p => p.Pid),
            "name" => descending
                ? items.OrderByDescending(static p => p.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(static p => p.Pid)
                : items.OrderBy(static p => p.Name, StringComparer.OrdinalIgnoreCase).ThenBy(static p => p.Pid),
            "threads" => descending
                ? items.OrderByDescending(static p => p.Threads).ThenBy(static p => p.Pid)
                : items.OrderBy(static p => p.Threads).ThenBy(static p => p.Pid),
            _ => descending
                ? items.OrderByDescending(static p => p.CpuPercent).ThenByDescending(static p => p.MemoryRssBytes)
                    .ThenBy(static p => p.Pid)
                : items.OrderBy(static p => p.CpuPercent).ThenBy(static p => p.Pid),
        };

        return ordered.Take(limit).ToArray();
    }

    /// <summary>
    /// 判断进程语义状态名是否命中指定状态筛选条件
    /// </summary>
    /// <param name="processState">进程当前语义状态名</param>
    /// <param name="stateFilter">规范化筛选状态词</param>
    /// <returns>匹配时返回 true, 否则返回 false</returns>
    private static bool MatchesStateFilter(string processState, string stateFilter)
    {
        if (string.Equals(stateFilter, "sleeping", StringComparison.Ordinal))
        {
            return processState is "sleeping" or "disk-sleep" or "idle";
        }

        return string.Equals(processState, stateFilter, StringComparison.Ordinal);
    }

    /// <summary>
    /// 解析 /proc/stat 中的整机与各逻辑核 CPU 时间片计数器, 上下文切换, 硬件中断与启动时间
    /// </summary>
    /// <returns>解析后的 /proc/stat 快照</returns>
    private RawProcStat ReadProcStat()
    {
        var statPath = Path.Combine(_procRoot, "stat");
        var totalCpu = default(CpuJiffiesCounter);
        var cores = new List<CpuJiffiesCounter>(Environment.ProcessorCount);
        ulong ctxt = 0;
        ulong intr = 0;
        double btime = 0;

        if (!File.Exists(statPath))
        {
            return new RawProcStat(totalCpu, cores, ctxt, intr, btime);
        }

        try
        {
            using var stream = new FileStream(statPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false,
                bufferSize: 4096);
            while (reader.ReadLine() is { } line)
            {
                if (line.StartsWith("cpu ", StringComparison.Ordinal))
                {
                    totalCpu = ParseCpuJiffiesLine(line.AsSpan(4));
                }
                else if (line.StartsWith("cpu", StringComparison.Ordinal) && line.Length > 3 && char.IsDigit(line[3]))
                {
                    var spaceIdx = line.IndexOf(' ');
                    if (spaceIdx > 3)
                    {
                        cores.Add(ParseCpuJiffiesLine(line.AsSpan(spaceIdx + 1)));
                    }
                }
                else if (line.StartsWith("ctxt ", StringComparison.Ordinal))
                {
                    _ = ulong.TryParse(line.AsSpan(5).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture,
                        out ctxt);
                }
                else if (line.StartsWith("intr ", StringComparison.Ordinal))
                {
                    var rest = line.AsSpan(5).TrimStart();
                    var nextSpace = rest.IndexOf(' ');
                    var totalIntrSpan = nextSpace >= 0 ? rest[..nextSpace] : rest;
                    _ = ulong.TryParse(totalIntrSpan, NumberStyles.Integer, CultureInfo.InvariantCulture, out intr);
                }
                else if (line.StartsWith("btime ", StringComparison.Ordinal))
                {
                    _ = double.TryParse(line.AsSpan(6).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture,
                        out btime);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return new RawProcStat(totalCpu, cores, ctxt, intr, btime);
    }

    /// <summary>
    /// 解析单行 /proc/stat CPU 时间片字段为累计总滴答与空闲滴答结构
    /// </summary>
    /// <param name="fieldsSpan">去除 cpu 标签后的数值字段切片</param>
    /// <returns>解析后的 CPU jiffies 计数器</returns>
    private static CpuJiffiesCounter ParseCpuJiffiesLine(ReadOnlySpan<char> fieldsSpan)
    {
        Span<ulong> values = stackalloc ulong[8];
        var index = 0;
        var remaining = fieldsSpan.Trim();
        while (!remaining.IsEmpty && index < values.Length)
        {
            var space = remaining.IndexOf(' ');
            var token = space >= 0 ? remaining[..space] : remaining;
            if (!token.IsEmpty)
            {
                _ = ulong.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out values[index]);
                index++;
            }

            if (space < 0)
            {
                break;
            }

            remaining = remaining[(space + 1)..].TrimStart();
        }

        var user = values[0];
        var nice = values[1];
        var system = values[2];
        var idle = values[3];
        var iowait = values[4];
        var irq = values[5];
        var softirq = values[6];
        var steal = values[7];

        var idleTotal = idle + iowait;
        var activeTotal = user + nice + system + irq + softirq + steal;
        return new CpuJiffiesCounter(activeTotal + idleTotal, idleTotal);
    }

    /// <summary>
    /// 基于前后两次 CPU jiffies 计数器差分计算 0 至 100 的利用率百分比
    /// </summary>
    /// <param name="previous">上次计数器</param>
    /// <param name="current">本次计数器</param>
    /// <returns>保留两位小数的 CPU 利用率百分比</returns>
    private static double ComputeCpuUtilizationPercent(CpuJiffiesCounter previous, CpuJiffiesCounter current)
    {
        if (current.TotalJiffies <= previous.TotalJiffies)
        {
            return 0.0;
        }

        var deltaTotal = current.TotalJiffies - previous.TotalJiffies;
        var deltaIdle = current.IdleJiffies >= previous.IdleJiffies
            ? current.IdleJiffies - previous.IdleJiffies
            : 0UL;
        if (deltaIdle >= deltaTotal)
        {
            return 0.0;
        }

        var activeDelta = deltaTotal - deltaIdle;
        return Math.Clamp(Math.Round((double)activeDelta / deltaTotal * 100.0, 2), 0.0, 100.0);
    }

    /// <summary>
    /// 解析 /proc/cpuinfo 与可选 cpufreq sysfs 节点获取处理器型号, 物理核心数及每逻辑核实时频率
    /// </summary>
    /// <param name="expectedLogicalCores">预期逻辑处理器数量</param>
    /// <returns>CPU 拓扑与频率快照</returns>
    private CpuTopologyInfo ReadCpuInfo(int expectedLogicalCores)
    {
        var logicalCount = Math.Max(1, expectedLogicalCores > 0 ? expectedLogicalCores : Environment.ProcessorCount);
        var coreMhz = new double[logicalCount];
        var modelName = string.Empty;
        var physicalPairs = new HashSet<(int PhysicalId, int CoreId)>();
        var declaredCpuCores = 0;

        var cpuInfoPath = Path.Combine(_procRoot, "cpuinfo");
        if (File.Exists(cpuInfoPath))
        {
            try
            {
                using var stream =
                    new FileStream(cpuInfoPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096);
                using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false,
                    bufferSize: 4096);

                var currentProcessor = -1;
                int? currentPhysicalId = null;
                int? currentCoreId = null;

                while (reader.ReadLine() is { } rawLine)
                {
                    var line = rawLine.Trim();
                    if (line.Length == 0)
                    {
                        if (currentPhysicalId.HasValue && currentCoreId.HasValue)
                        {
                            physicalPairs.Add((currentPhysicalId.Value, currentCoreId.Value));
                        }

                        currentProcessor = -1;
                        currentPhysicalId = null;
                        currentCoreId = null;
                        continue;
                    }

                    var colonIdx = line.IndexOf(':');
                    if (colonIdx <= 0)
                    {
                        continue;
                    }

                    var key = line.AsSpan(0, colonIdx).Trim();
                    var val = line.AsSpan(colonIdx + 1).Trim();

                    if (key.Equals("processor", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture,
                                out currentProcessor))
                        {
                            currentProcessor = -1;
                        }
                    }
                    else if (modelName.Length == 0
                             && (key.Equals("model name", StringComparison.OrdinalIgnoreCase)
                                 || key.Equals("Model", StringComparison.OrdinalIgnoreCase)
                                 || key.Equals("Processor", StringComparison.OrdinalIgnoreCase)))
                    {
                        var candidate = val.ToString();
                        if (!int.TryParse(candidate, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                        {
                            modelName = candidate;
                        }
                    }
                    else if (key.Equals("cpu MHz", StringComparison.OrdinalIgnoreCase))
                    {
                        if (currentProcessor >= 0 && currentProcessor < coreMhz.Length
                                                  && double.TryParse(val, NumberStyles.Float,
                                                      CultureInfo.InvariantCulture, out var mhz))
                        {
                            coreMhz[currentProcessor] = mhz;
                        }
                    }
                    else if (key.Equals("physical id", StringComparison.OrdinalIgnoreCase))
                    {
                        if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var physId))
                        {
                            currentPhysicalId = physId;
                        }
                    }
                    else if (key.Equals("core id", StringComparison.OrdinalIgnoreCase))
                    {
                        if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var cId))
                        {
                            currentCoreId = cId;
                        }
                    }
                    else if (declaredCpuCores == 0 && key.Equals("cpu cores", StringComparison.OrdinalIgnoreCase))
                    {
                        _ = int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out declaredCpuCores);
                    }
                }

                if (currentPhysicalId.HasValue && currentCoreId.HasValue)
                {
                    physicalPairs.Add((currentPhysicalId.Value, currentCoreId.Value));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        for (var i = 0; i < coreMhz.Length; i++)
        {
            if (coreMhz[i] <= 0)
            {
                var freqPath = Path.Combine(
                    _sysRoot,
                    "devices",
                    "system",
                    "cpu",
                    $"cpu{i.ToString(CultureInfo.InvariantCulture)}",
                    "cpufreq",
                    "scaling_cur_freq");
                if (TryReadSingleLineText(freqPath, out var khzText)
                    && long.TryParse(khzText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var khz)
                    && khz > 0)
                {
                    coreMhz[i] = khz / 1000.0;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(modelName))
        {
            modelName = $"Linux {FormatArchitectureName()} Processor";
        }

        var physicalCores = physicalPairs.Count > 0
            ? physicalPairs.Count
            : (declaredCpuCores > 0 ? declaredCpuCores : logicalCount);

        return new CpuTopologyInfo(modelName, physicalCores, coreMhz);
    }

    /// <summary>
    /// 解析 /proc/loadavg 读取 1 分钟, 5 分钟与 15 分钟平均负载
    /// </summary>
    /// <returns>三段平均负载元组</returns>
    private (double Load1m, double Load5m, double Load15m) ReadLoadAverage()
    {
        var path = Path.Combine(_procRoot, "loadavg");
        if (!TryReadSingleLineText(path, out var text))
        {
            return (0.0, 0.0, 0.0);
        }

        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        double load1 = 0;
        double load5 = 0;
        double load15 = 0;
        if (parts.Length >= 1)
        {
            _ = double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out load1);
        }

        if (parts.Length >= 2)
        {
            _ = double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out load5);
        }

        if (parts.Length >= 3)
        {
            _ = double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out load15);
        }

        return (Math.Round(load1, 2), Math.Round(load5, 2), Math.Round(load15, 2));
    }

    /// <summary>
    /// 解析 /proc/uptime 读取宿主机连续运行总秒数
    /// </summary>
    /// <returns>非负连续运行秒数</returns>
    private double ReadUptimeSeconds()
    {
        var path = Path.Combine(_procRoot, "uptime");
        if (!TryReadSingleLineText(path, out var text))
        {
            return Math.Max(0.0, Environment.TickCount64 / 1000.0);
        }

        var spaceIdx = text.IndexOf(' ');
        var firstToken = spaceIdx >= 0 ? text.AsSpan(0, spaceIdx) : text.AsSpan();
        if (double.TryParse(firstToken.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            && seconds >= 0)
        {
            return Math.Round(seconds, 2);
        }

        return 0.0;
    }

    /// <summary>
    /// 读取宿主机内核启动时刻的 UTC Unix 秒级时间戳以精确推算每个进程的启动时间
    /// </summary>
    /// <returns>宿主机启动时刻 Unix 秒数</returns>
    private double ReadBootTimeUnixSeconds()
    {
        var stat = ReadProcStat();
        if (stat.BootTimeUnixSeconds > 0)
        {
            return stat.BootTimeUnixSeconds;
        }

        var uptime = ReadUptimeSeconds();
        return Math.Max(0.0, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0 - uptime);
    }

    /// <summary>
    /// 解析 /proc/meminfo 构建宿主机物理内存组成与 Swap 使用指标
    /// </summary>
    /// <returns>内存与 Swap 指标对象</returns>
    private HostMemoryMetrics ReadMemoryMetrics()
    {
        var path = Path.Combine(_procRoot, "meminfo");
        long memTotal = 0;
        long memFree = 0;
        long? memAvailable = null;
        long buffers = 0;
        long cached = 0;
        long sReclaimable = 0;
        long shmem = 0;
        long swapTotal = 0;
        long swapFree = 0;

        if (File.Exists(path))
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096);
                using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false,
                    bufferSize: 4096);
                while (reader.ReadLine() is { } line)
                {
                    var colonIdx = line.IndexOf(':');
                    if (colonIdx <= 0)
                    {
                        continue;
                    }

                    var key = line.AsSpan(0, colonIdx).Trim();
                    var rest = line.AsSpan(colonIdx + 1).Trim();
                    var spaceIdx = rest.IndexOf(' ');
                    var numSpan = spaceIdx >= 0 ? rest[..spaceIdx] : rest;
                    if (!long.TryParse(numSpan, NumberStyles.Integer, CultureInfo.InvariantCulture, out var valueKb))
                    {
                        continue;
                    }

                    var bytes = Math.Max(0L, valueKb) * 1024L;
                    if (key.Equals("MemTotal", StringComparison.Ordinal))
                    {
                        memTotal = bytes;
                    }
                    else if (key.Equals("MemFree", StringComparison.Ordinal))
                    {
                        memFree = bytes;
                    }
                    else if (key.Equals("MemAvailable", StringComparison.Ordinal))
                    {
                        memAvailable = bytes;
                    }
                    else if (key.Equals("Buffers", StringComparison.Ordinal))
                    {
                        buffers = bytes;
                    }
                    else if (key.Equals("Cached", StringComparison.Ordinal))
                    {
                        cached = bytes;
                    }
                    else if (key.Equals("SReclaimable", StringComparison.Ordinal))
                    {
                        sReclaimable = bytes;
                    }
                    else if (key.Equals("Shmem", StringComparison.Ordinal))
                    {
                        shmem = bytes;
                    }
                    else if (key.Equals("SwapTotal", StringComparison.Ordinal))
                    {
                        swapTotal = bytes;
                    }
                    else if (key.Equals("SwapFree", StringComparison.Ordinal))
                    {
                        swapFree = bytes;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        var totalCached = cached + sReclaimable;
        var effectiveAvailable = Math.Clamp(memAvailable ?? (memFree + buffers + totalCached), 0L, memTotal);
        var usedBytes = Math.Max(0L, memTotal - effectiveAvailable);
        var utilPercent = memTotal > 0
            ? Math.Clamp(Math.Round((double)usedBytes / memTotal * 100.0, 2), 0.0, 100.0)
            : 0.0;
        var swapUsed = Math.Max(0L, swapTotal - swapFree);

        return new HostMemoryMetrics(
            TotalBytes: memTotal,
            UsedBytes: usedBytes,
            AvailableBytes: effectiveAvailable,
            FreeBytes: memFree,
            BuffersBytes: buffers,
            CachedBytes: totalCached,
            SharedBytes: shmem,
            UtilizationPercent: utilPercent,
            SwapTotalBytes: swapTotal,
            SwapUsedBytes: swapUsed,
            SwapFreeBytes: Math.Max(0L, swapFree));
    }

    /// <summary>
    /// 结合 /sys/block 与 /proc/diskstats 采集全部非虚拟物理块设备的原始 I/O 计数器
    /// </summary>
    /// <returns>按块设备名索引的原始磁盘计数器字典</returns>
    private Dictionary<string, RawDiskCounter> ReadDiskCounters()
    {
        var physicalNames = DiscoverPhysicalBlockDevices();
        var result = new Dictionary<string, RawDiskCounter>(StringComparer.Ordinal);
        var diskStatsPath = Path.Combine(_procRoot, "diskstats");
        if (!File.Exists(diskStatsPath))
        {
            return result;
        }

        try
        {
            using var stream = new FileStream(diskStatsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false,
                bufferSize: 4096);
            while (reader.ReadLine() is { } line)
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 13)
                {
                    continue;
                }

                var devName = parts[2];
                if (!physicalNames.Contains(devName))
                {
                    continue;
                }

                _ = ulong.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture,
                    out var readsCompleted);
                _ = ulong.TryParse(parts[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out var sectorsRead);
                _ = ulong.TryParse(parts[7], NumberStyles.Integer, CultureInfo.InvariantCulture,
                    out var writesCompleted);
                _ = ulong.TryParse(parts[9], NumberStyles.Integer, CultureInfo.InvariantCulture,
                    out var sectorsWritten);
                _ = ulong.TryParse(parts[12], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ioTicksMs);

                result[devName] = new RawDiskCounter(
                    devName,
                    readsCompleted,
                    sectorsRead,
                    writesCompleted,
                    sectorsWritten,
                    ioTicksMs);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return result;
    }

    /// <summary>
    /// 扫描 /sys/block 识别真实的物理磁盘顶层块设备名称集合并过滤 loop, ram, zram, dm 等虚拟设备
    /// </summary>
    /// <returns>物理磁盘短名称集合</returns>
    private HashSet<string> DiscoverPhysicalBlockDevices()
    {
        var devices = new HashSet<string>(StringComparer.Ordinal);
        var sysBlockDir = Path.Combine(_sysRoot, "block");
        if (!Directory.Exists(sysBlockDir))
        {
            return devices;
        }

        try
        {
            foreach (var entryPath in Directory.EnumerateFileSystemEntries(sysBlockDir))
            {
                var name = Path.GetFileName(entryPath);
                if (string.IsNullOrEmpty(name) || IsExcludedVirtualBlockDeviceName(name))
                {
                    continue;
                }

                try
                {
                    var linkTarget = File.ResolveLinkTarget(entryPath, returnFinalTarget: false);
                    if (linkTarget is not null
                        && linkTarget.ToString().Contains("/devices/virtual/", StringComparison.Ordinal))
                    {
                        continue;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }

                devices.Add(name);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return devices;
    }

    /// <summary>
    /// 判断块设备短名称是否属于 loop, ram, zram, dm, sr 或 fd 等应排除的虚拟或光驱软驱设备
    /// </summary>
    /// <param name="deviceName">块设备名称</param>
    /// <returns>属于应过滤虚拟设备时返回 true</returns>
    private static bool IsExcludedVirtualBlockDeviceName(string deviceName) =>
        deviceName.StartsWith("loop", StringComparison.Ordinal)
        || deviceName.StartsWith("ram", StringComparison.Ordinal)
        || deviceName.StartsWith("zram", StringComparison.Ordinal)
        || deviceName.StartsWith("dm-", StringComparison.Ordinal)
        || deviceName.StartsWith("sr", StringComparison.Ordinal)
        || deviceName.StartsWith("fd", StringComparison.Ordinal);

    /// <summary>
    /// 结合前后两次 diskstats 计数器, /sys/block 硬件属性以及 /proc/mounts 挂载空间构建物理磁盘指标列表
    /// </summary>
    /// <param name="previous">前一次磁盘计数器字典</param>
    /// <param name="current">当前磁盘计数器字典</param>
    /// <param name="elapsedSeconds">采样间隔秒数</param>
    /// <param name="elapsedMs">采样间隔毫秒数</param>
    /// <returns>按设备名排序的物理磁盘指标数组</returns>
    private HostDiskMetrics[] BuildDiskMetrics(
        Dictionary<string, RawDiskCounter> previous,
        Dictionary<string, RawDiskCounter> current,
        double elapsedSeconds,
        double elapsedMs)
    {
        if (current.Count == 0)
        {
            return [];
        }

        var physicalNames = current.Keys.OrderBy(static n => n, StringComparer.Ordinal).ToArray();
        var mountsByDisk = ReadMountsGroupedByPhysicalDisk(physicalNames);
        var disks = new List<HostDiskMetrics>(physicalNames.Length);

        foreach (var diskName in physicalNames)
        {
            var curr = current[diskName];
            var sysDiskDir = Path.Combine(_sysRoot, "block", diskName);
            var model = TryReadSingleLineText(Path.Combine(sysDiskDir, "device", "model"), out var rawModel)
                ? rawModel.Trim()
                : string.Empty;
            var isRotational = TryReadSingleLineText(Path.Combine(sysDiskDir, "queue", "rotational"), out var rawRot)
                               && string.Equals(rawRot.Trim(), "1", StringComparison.Ordinal);
            long sizeBytes = 0;
            if (TryReadSingleLineText(Path.Combine(sysDiskDir, "size"), out var rawSectors)
                && long.TryParse(rawSectors.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sectors)
                && sectors > 0)
            {
                sizeBytes = sectors * DiskSectorBytes;
            }

            if (sizeBytes <= 0 && !mountsByDisk.ContainsKey(diskName))
            {
                continue;
            }

            double readBps = 0;
            double writeBps = 0;
            double readsPerSec = 0;
            double writesPerSec = 0;
            double activePercent = 0;

            if (previous.TryGetValue(diskName, out var prev))
            {
                if (curr.SectorsRead >= prev.SectorsRead)
                {
                    readBps = Math.Round((curr.SectorsRead - prev.SectorsRead) * DiskSectorBytes / elapsedSeconds, 2);
                }

                if (curr.SectorsWritten >= prev.SectorsWritten)
                {
                    writeBps = Math.Round(
                        (curr.SectorsWritten - prev.SectorsWritten) * DiskSectorBytes / elapsedSeconds, 2);
                }

                if (curr.ReadsCompleted >= prev.ReadsCompleted)
                {
                    readsPerSec = Math.Round((curr.ReadsCompleted - prev.ReadsCompleted) / elapsedSeconds, 2);
                }

                if (curr.WritesCompleted >= prev.WritesCompleted)
                {
                    writesPerSec = Math.Round((curr.WritesCompleted - prev.WritesCompleted) / elapsedSeconds, 2);
                }

                if (elapsedMs > 0 && curr.IoTicksMs >= prev.IoTicksMs)
                {
                    activePercent = Math.Clamp(
                        Math.Round((curr.IoTicksMs - prev.IoTicksMs) / elapsedMs * 100.0, 2),
                        0.0,
                        100.0);
                }
            }

            var diskMounts = mountsByDisk.TryGetValue(diskName, out var list)
                ? list.OrderBy(static m => m.MountPoint, StringComparer.Ordinal).ToArray()
                : [];

            disks.Add(new HostDiskMetrics(
                Name: diskName,
                Model: model,
                IsRotational: isRotational,
                SizeBytes: sizeBytes,
                ReadBytesPerSec: readBps,
                WriteBytesPerSec: writeBps,
                ReadsPerSec: readsPerSec,
                WritesPerSec: writesPerSec,
                ActivePercent: activePercent,
                Mounts: diskMounts));
        }

        return disks.ToArray();
    }

    /// <summary>
    /// 解析 /proc/mounts 并结合 DriveInfo 容量及 /sys/block/*/slaves 映射将实际挂载分区归组到所属物理磁盘
    /// </summary>
    /// <param name="physicalDiskNames">已发现的物理磁盘名数组</param>
    /// <returns>物理磁盘名到挂载分区容量列表的字典</returns>
    private Dictionary<string, List<HostDiskMountMetrics>> ReadMountsGroupedByPhysicalDisk(string[] physicalDiskNames)
    {
        var grouped = new Dictionary<string, List<HostDiskMountMetrics>>(StringComparer.Ordinal);
        if (physicalDiskNames.Length == 0)
        {
            return grouped;
        }

        var mountsPath = Path.Combine(_procRoot, "mounts");
        if (!File.Exists(mountsPath))
        {
            return grouped;
        }

        var seenMountPoints = new HashSet<string>(StringComparer.Ordinal);
        var sortedCandidates = physicalDiskNames.OrderByDescending(static n => n.Length).ToArray();

        try
        {
            using var stream = new FileStream(mountsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false,
                bufferSize: 4096);
            while (reader.ReadLine() is { } line)
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 3)
                {
                    continue;
                }

                var device = UnescapeOctalMountToken(parts[0]);
                var mountPoint = UnescapeOctalMountToken(parts[1]);
                var fsType = parts[2];

                if (!device.StartsWith("/dev/", StringComparison.Ordinal)
                    || VirtualMountFileSystems.Contains(fsType)
                    || mountPoint.StartsWith("/snap/", StringComparison.Ordinal)
                    || !seenMountPoints.Add(mountPoint))
                {
                    continue;
                }

                var ownerDisk = ResolveOwningPhysicalDisk(device, sortedCandidates);
                if (ownerDisk is null)
                {
                    continue;
                }

                long totalBytes = 0;
                long availableBytes = 0;
                try
                {
                    var driveInfo = new DriveInfo(mountPoint);
                    if (driveInfo.IsReady)
                    {
                        totalBytes = driveInfo.TotalSize;
                        availableBytes = driveInfo.AvailableFreeSpace;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                }

                var usedBytes = Math.Max(0L, totalBytes - availableBytes);
                var utilPercent = totalBytes > 0
                    ? Math.Clamp(Math.Round((double)usedBytes / totalBytes * 100.0, 2), 0.0, 100.0)
                    : 0.0;

                if (!grouped.TryGetValue(ownerDisk, out var list))
                {
                    list = [];
                    grouped[ownerDisk] = list;
                }

                list.Add(new HostDiskMountMetrics(
                    Device: device,
                    MountPoint: mountPoint,
                    FileSystem: fsType,
                    TotalBytes: totalBytes,
                    UsedBytes: usedBytes,
                    AvailableBytes: Math.Max(0L, availableBytes),
                    UtilizationPercent: utilPercent));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return grouped;
    }

    /// <summary>
    /// 将 /dev 分区设备或 /dev/mapper LVM/LUKS 逻辑卷沿 /sys/block/*/slaves 递归追溯至底层物理磁盘短名称
    /// </summary>
    /// <param name="devicePath">挂载源设备路径</param>
    /// <param name="physicalCandidatesDesc">按长度降序排列的物理磁盘名数组</param>
    /// <returns>匹配的物理磁盘名称, 无法关联时返回 null</returns>
    private string? ResolveOwningPhysicalDisk(string devicePath, string[] physicalCandidatesDesc)
    {
        var shortName = Path.GetFileName(devicePath);
        foreach (var disk in physicalCandidatesDesc)
        {
            if (BelongsToDisk(shortName, disk))
            {
                return disk;
            }
        }

        var resolvedBlockName = shortName;
        try
        {
            if (File.Exists(devicePath))
            {
                var target = File.ResolveLinkTarget(devicePath, returnFinalTarget: true);
                if (target is not null)
                {
                    resolvedBlockName = Path.GetFileName(target.FullName);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        foreach (var disk in physicalCandidatesDesc)
        {
            if (BelongsToDisk(resolvedBlockName, disk))
            {
                return disk;
            }
        }

        var visited = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        queue.Enqueue(resolvedBlockName);

        while (queue.Count > 0 && visited.Count < 16)
        {
            var current = queue.Dequeue();
            if (!visited.Add(current))
            {
                continue;
            }

            var slavesDir = Path.Combine(_sysRoot, "block", current, "slaves");
            if (!Directory.Exists(slavesDir))
            {
                continue;
            }

            try
            {
                foreach (var slaveEntry in Directory.EnumerateFileSystemEntries(slavesDir))
                {
                    var slaveName = Path.GetFileName(slaveEntry);
                    if (string.IsNullOrEmpty(slaveName))
                    {
                        continue;
                    }

                    foreach (var disk in physicalCandidatesDesc)
                    {
                        if (BelongsToDisk(slaveName, disk))
                        {
                            return disk;
                        }
                    }

                    queue.Enqueue(slaveName);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        return null;
    }

    /// <summary>
    /// 区分磁盘自身, 传统编号分区及带分隔符的分区
    /// </summary>
    /// <param name="device">内核设备名</param>
    /// <param name="disk">物理磁盘名</param>
    /// <returns>设备是否归属于该磁盘</returns>
    private static bool BelongsToDisk(string device, string disk)
    {
        if (device == disk)
        {
            return true;
        }
        var prefix = char.IsAsciiDigit(disk[^1]) ? disk + "p" : disk;
        return device.StartsWith(prefix, StringComparison.Ordinal) && device.Length > prefix.Length
            && device.AsSpan(prefix.Length).IndexOfAnyExceptInRange('0', '9') < 0;
    }

    /// <summary>
    /// 还原 /proc/mounts 中如 \040 空格等八进制转义序列
    /// </summary>
    /// <param name="token">原始挂载路径字段</param>
    /// <returns>反转义后的路径文本</returns>
    internal static string UnescapeOctalMountToken(string token) =>
        token.Contains('\\', StringComparison.Ordinal)
            ? token.Replace("\\040", " ", StringComparison.Ordinal)
                .Replace("\\011", "\t", StringComparison.Ordinal)
                .Replace("\\134", "\\", StringComparison.Ordinal)
            : token;

    /// <summary>
    /// 解析 /proc/net/dev 采集宿主机全部网络接口的累计收发字节与数据包计数器
    /// </summary>
    /// <returns>按网卡名称索引的原始网络计数器字典</returns>
    private Dictionary<string, RawNetworkCounter> ReadNetworkCounters()
    {
        var counters = new Dictionary<string, RawNetworkCounter>(StringComparer.Ordinal);
        var netDevPath = Path.Combine(_procRoot, "net", "dev");
        if (!File.Exists(netDevPath))
        {
            return counters;
        }

        try
        {
            using var stream = new FileStream(netDevPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false,
                bufferSize: 4096);
            var lineNumber = 0;
            while (reader.ReadLine() is { } line)
            {
                lineNumber++;
                if (lineNumber <= 2)
                {
                    continue;
                }

                var colonIdx = line.IndexOf(':');
                if (colonIdx <= 0)
                {
                    continue;
                }

                var ifaceName = line[..colonIdx].Trim();
                if (ifaceName.Length == 0)
                {
                    continue;
                }

                var parts = line[(colonIdx + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 10)
                {
                    continue;
                }

                _ = long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var rxBytes);
                _ = long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var rxPackets);
                _ = long.TryParse(parts[8], NumberStyles.Integer, CultureInfo.InvariantCulture, out var txBytes);
                _ = long.TryParse(parts[9], NumberStyles.Integer, CultureInfo.InvariantCulture, out var txPackets);

                counters[ifaceName] = new RawNetworkCounter(
                    ifaceName,
                    Math.Max(0L, rxBytes),
                    Math.Max(0L, rxPackets),
                    Math.Max(0L, txBytes),
                    Math.Max(0L, txPackets));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return counters;
    }

    /// <summary>
    /// 结合 /proc/net/dev 差分速率, /sys/class/net 属性与 NetworkInterface 地址列表构建网卡实时指标数组
    /// </summary>
    /// <param name="previous">前一次网卡计数器字典</param>
    /// <param name="current">当前网卡计数器字典</param>
    /// <param name="elapsedSeconds">采样间隔秒数</param>
    /// <returns>按活跃度与名称排序的网络适配器指标数组</returns>
    private HostNetworkMetrics[] BuildNetworkMetrics(
        Dictionary<string, RawNetworkCounter> previous,
        Dictionary<string, RawNetworkCounter> current,
        double elapsedSeconds)
    {
        if (current.Count == 0)
        {
            return [];
        }

        var nicByName = new Dictionary<string, NetworkInterface>(StringComparer.Ordinal);
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                nicByName.TryAdd(nic.Name, nic);
            }
        }
        catch (NetworkInformationException)
        {
        }

        var items = new List<HostNetworkMetrics>(current.Count);
        foreach (var (name, curr) in current)
        {
            double rxRate = 0;
            double txRate = 0;
            if (previous.TryGetValue(name, out var prev))
            {
                if (curr.RxBytes >= prev.RxBytes)
                {
                    rxRate = Math.Round((curr.RxBytes - prev.RxBytes) / elapsedSeconds, 2);
                }

                if (curr.TxBytes >= prev.TxBytes)
                {
                    txRate = Math.Round((curr.TxBytes - prev.TxBytes) / elapsedSeconds, 2);
                }
            }

            var isLoopback = string.Equals(name, "lo", StringComparison.Ordinal);
            var isUp = false;
            var macAddress = string.Empty;
            long speedMbps = 0;
            var mtu = 0;
            var ipv4 = new List<string>();
            var ipv6 = new List<string>();

            var sysNetDir = Path.Combine(_sysRoot, "class", "net", name);
            if (TryReadSingleLineText(Path.Combine(sysNetDir, "address"), out var address))
            {
                macAddress = address.Trim();
            }
            if (TryReadSingleLineText(Path.Combine(sysNetDir, "operstate"), out var state))
            {
                isUp = state.Trim() == "up";
            }
            if (TryReadSingleLineText(Path.Combine(sysNetDir, "mtu"), out var rawMtu))
            {
                _ = int.TryParse(rawMtu.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out mtu);
            }

            if (TryReadSingleLineText(Path.Combine(sysNetDir, "speed"), out var rawSpeed)
                && long.TryParse(rawSpeed.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture,
                    out var parsedSpeed)
                && parsedSpeed is > 0 and < 10_000_000)
            {
                speedMbps = parsedSpeed;
            }

            if (TryReadSingleLineText(Path.Combine(sysNetDir, "flags"), out var rawFlags))
            {
                var trimmedFlags = rawFlags.Trim();
                if (trimmedFlags.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(trimmedFlags.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture,
                        out var flagsValue))
                {
                    isUp = (flagsValue & 0x1) != 0;
                }
            }

            if (nicByName.TryGetValue(name, out var nic))
            {
                isLoopback = isLoopback || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback;
                if (nic.OperationalStatus == OperationalStatus.Up)
                {
                    isUp = true;
                }
                else if (nic.OperationalStatus == OperationalStatus.Down)
                {
                    isUp = false;
                }

                try
                {
                    var macBytes = nic.GetPhysicalAddress().GetAddressBytes();
                    if (macBytes.Length > 0 && macBytes.Any(static b => b != 0))
                    {
                        macAddress = string.Join(":",
                            macBytes.Select(static b => b.ToString("x2", CultureInfo.InvariantCulture)));
                    }
                }
                catch (NetworkInformationException)
                {
                }

                if (speedMbps <= 0)
                {
                    try
                    {
                        if (nic.Speed is > 0 and < 10_000_000_000_000L)
                        {
                            speedMbps = nic.Speed / 1_000_000L;
                        }
                    }
                    catch (Exception ex) when (ex is NetworkInformationException or NotSupportedException)
                    {
                    }
                }

                try
                {
                    var ipProps = nic.GetIPProperties();
                    if (mtu <= 0)
                    {
                        try
                        {
                            mtu = ipProps.GetIPv4Properties()?.Mtu ?? 0;
                        }
                        catch (NetworkInformationException)
                        {
                        }
                    }

                    foreach (var unicast in ipProps.UnicastAddresses)
                    {
                        if (unicast.Address.AddressFamily == AddressFamily.InterNetwork)
                        {
                            ipv4.Add(unicast.Address.ToString());
                        }
                        else if (unicast.Address.AddressFamily == AddressFamily.InterNetworkV6)
                        {
                            var addrText = unicast.Address.ToString();
                            var zoneIdx = addrText.IndexOf('%');
                            ipv6.Add(zoneIdx > 0 ? addrText[..zoneIdx] : addrText);
                        }
                    }
                }
                catch (NetworkInformationException)
                {
                }
            }

            items.Add(new HostNetworkMetrics(
                Name: name,
                IsUp: isUp,
                IsLoopback: isLoopback,
                MacAddress: macAddress,
                Ipv4Addresses: ipv4.ToArray(),
                Ipv6Addresses: ipv6.ToArray(),
                SpeedMbps: Math.Max(0L, speedMbps),
                Mtu: Math.Max(0, mtu),
                RxBytesPerSec: rxRate,
                TxBytesPerSec: txRate,
                RxTotalBytes: curr.RxBytes,
                TxTotalBytes: curr.TxBytes,
                RxPackets: curr.RxPackets,
                TxPackets: curr.TxPackets,
                IsPhysical: !isLoopback && HasHardwareDevice(sysNetDir)));
        }

        return items
            .OrderBy(static n => n.IsLoopback ? 1 : 0)
            .ThenByDescending(static n => n.IsUp)
            .ThenBy(static n => n.Name, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// 根据真实设备链接和内核虚拟网卡目录判断硬件归属
    /// </summary>
    /// <param name="path">网卡类目录</param>
    /// <returns>是否存在真实硬件</returns>
    private static bool HasHardwareDevice(string path)
    {
        try
        {
            var device = new DirectoryInfo(Path.Combine(path, "device"));
            var resolved = Directory.ResolveLinkTarget(path, true)?.FullName ?? path;
            return device.LinkTarget != null && device.Exists
                && !resolved.Contains("/devices/virtual/net/", StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// 遍历 /proc 下的全部数字 PID 目录并采集瞬态容错的原始进程样本列表
    /// </summary>
    /// <param name="usersByUid">UID 到用户名的映射字典</param>
    /// <returns>当前在线的全部原始进程样本集合</returns>
    private List<RawProcessSample> ReadAllRawProcesses(IReadOnlyDictionary<int, string> usersByUid)
    {
        var results = new List<RawProcessSample>(256);
        if (!Directory.Exists(_procRoot))
        {
            return results;
        }

        IEnumerable<string> directories;
        try
        {
            directories = Directory.EnumerateDirectories(_procRoot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return results;
        }

        foreach (var dirPath in directories)
        {
            var dirName = Path.GetFileName(dirPath.AsSpan());
            if (dirName.IsEmpty || !char.IsDigit(dirName[0]))
            {
                continue;
            }

            if (!int.TryParse(dirName, NumberStyles.None, CultureInfo.InvariantCulture, out var pid) || pid <= 0)
            {
                continue;
            }

            if (TryReadRawProcess(pid, usersByUid, out var sample))
            {
                results.Add(sample);
            }
        }

        return results;
    }

    /// <summary>
    /// 读取单个 PID 的 /proc/pid/stat, status, cmdline, io 与 cgroup 元数据, 若进程在读取中途退出则安全返回 false
    /// </summary>
    /// <param name="pid">目标进程 PID</param>
    /// <param name="usersByUid">UID 到用户名的映射表</param>
    /// <param name="sample">成功读取时输出的原始进程样本</param>
    /// <returns>进程存活且成功解析核心 stat 字段时返回 true</returns>
    private bool TryReadRawProcess(
        int pid,
        IReadOnlyDictionary<int, string> usersByUid,
        out RawProcessSample sample)
    {
        sample = default;
        var procDir = Path.Combine(_procRoot, pid.ToString(CultureInfo.InvariantCulture));
        var statPath = Path.Combine(procDir, "stat");
        if (!TryReadSingleLineText(statPath, out var statLine) || string.IsNullOrWhiteSpace(statLine))
        {
            return false;
        }

        var openParen = statLine.IndexOf('(');
        var closeParen = statLine.LastIndexOf(')');
        if (openParen < 0 || closeParen <= openParen || closeParen + 2 >= statLine.Length)
        {
            return false;
        }

        var name = statLine[(openParen + 1)..closeParen];
        var tail = statLine[(closeParen + 2)..];
        var fields = tail.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length < 22)
        {
            return false;
        }

        var stateChar = fields[0].Length > 0 ? fields[0][0] : 'S';
        _ = int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ppid);
        _ = ulong.TryParse(fields[11], NumberStyles.Integer, CultureInfo.InvariantCulture, out var utime);
        _ = ulong.TryParse(fields[12], NumberStyles.Integer, CultureInfo.InvariantCulture, out var stime);
        _ = int.TryParse(fields[16], NumberStyles.Integer, CultureInfo.InvariantCulture, out var nice);
        _ = int.TryParse(fields[17], NumberStyles.Integer, CultureInfo.InvariantCulture, out var threads);
        _ = ulong.TryParse(fields[19], NumberStyles.Integer, CultureInfo.InvariantCulture, out var startTimeTicks);
        _ = ulong.TryParse(fields[20], NumberStyles.Integer, CultureInfo.InvariantCulture, out var vsizeBytes);
        _ = long.TryParse(fields[21], NumberStyles.Integer, CultureInfo.InvariantCulture, out var rssPages);

        var rssBytes = Math.Max(0L, rssPages) * _pageSizeBytes;
        var vmsBytes = (long)Math.Min(vsizeBytes, long.MaxValue);
        var uid = ReadStatus(procDir, ref rssBytes, ref vmsBytes, ref threads, out var shared);
        var username = usersByUid.TryGetValue(uid, out var mappedName)
            ? mappedName
            : uid.ToString(CultureInfo.InvariantCulture);

        var (hasCmdline, cmdline) = ReadProcessCmdline(Path.Combine(procDir, "cmdline"), name);
        var (ioReadBytes, ioWriteBytes) = TryReadProcessIo(Path.Combine(procDir, "io"));
        var unitName = TryReadProcessServiceUnit(Path.Combine(procDir, "cgroup"));

        sample = new RawProcessSample(
            Pid: pid,
            Ppid: ppid,
            Uid: uid,
            Username: username,
            Name: name,
            StateChar: stateChar,
            TotalCpuTicks: utime + stime,
            StartTimeTicks: startTimeTicks,
            MemorySharedBytes: shared,
            MemoryRssBytes: rssBytes,
            MemoryVmsBytes: vmsBytes,
            Threads: Math.Max(1, threads),
            Nice: nice,
            HasCmdline: hasCmdline,
            CommandLine: cmdline,
            UnitName: unitName,
            IoReadBytes: ioReadBytes,
            IoWriteBytes: ioWriteBytes);
        return true;
    }

    /// <summary>
    /// 读取真实用户编号及状态文件中更精确的内存与线程计数
    /// </summary>
    /// <param name="procDir">目标进程目录</param>
    /// <param name="rss">常驻字节数</param>
    /// <param name="vms">虚拟内存字节数</param>
    /// <param name="threads">线程数量</param>
    /// <param name="shared">共享字节数</param>
    /// <returns>用户编号或未知标记</returns>
    private static int ReadStatus(string procDir, ref long rss, ref long vms, ref int threads, out long shared)
    {
        shared = 0;
        var uid = -1;
        try
        {
            foreach (var line in File.ReadLines(Path.Combine(procDir, "status")))
            {
                var split = line.IndexOf(':');
                if (split < 0)
                {
                    continue;
                }
                var key = line.AsSpan(0, split);
                if (key is not ("Uid" or "VmRSS" or "VmSize" or "Threads" or "RssShmem"))
                {
                    continue;
                }
                var token = line.AsSpan(split + 1).TrimStart();
                var end = token.IndexOfAny(' ', '\t');
                if (!long.TryParse(end < 0 ? token : token[..end], out var value))
                {
                    continue;
                }
                switch (key)
                {
                    case "Uid": uid = (int)value; break;
                    case "Threads": threads = (int)value; break;
                    case "VmRSS": rss = value * 1024; break;
                    case "VmSize": vms = value * 1024; break;
                    case "RssShmem": shared = value * 1024; break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return uid;
    }

    /// <summary>
    /// 使用池化缓冲区有界读取 /proc/pid/cmdline 并将 NUL 分隔参数转换为单行命令行文本
    /// </summary>
    /// <param name="cmdlinePath">cmdline 文件路径</param>
    /// <param name="fallbackName">空命令行时的回退进程名</param>
    /// <returns>是否存在用户态命令行参数及格式化后的命令行字符串</returns>
    private static (bool HasCmdline, string CommandLine) ReadProcessCmdline(string cmdlinePath, string fallbackName)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(MaxCmdlineBytes);
        try
        {
            using var stream = new FileStream(cmdlinePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1);
            var totalRead = 0;
            while (totalRead < MaxCmdlineBytes)
            {
                var read = stream.Read(buffer, totalRead, MaxCmdlineBytes - totalRead);
                if (read <= 0)
                {
                    break;
                }

                totalRead += read;
            }

            if (totalRead == 0)
            {
                return (false, string.IsNullOrEmpty(fallbackName) ? string.Empty : $"[{fallbackName}]");
            }

            while (totalRead > 0 && buffer[totalRead - 1] == 0)
            {
                totalRead--;
            }

            if (totalRead == 0)
            {
                return (false, string.IsNullOrEmpty(fallbackName) ? string.Empty : $"[{fallbackName}]");
            }

            for (var i = 0; i < totalRead; i++)
            {
                if (buffer[i] == 0)
                {
                    buffer[i] = (byte)' ';
                }
            }

            var decoded = Encoding.UTF8.GetString(buffer, 0, totalRead).Trim();
            return decoded.Length > 0
                ? (true, decoded)
                : (false, string.IsNullOrEmpty(fallbackName) ? string.Empty : $"[{fallbackName}]");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (false, fallbackName);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// 尝试读取 /proc/pid/io 中的 read_bytes 与 write_bytes, 无权限时优雅返回 null
    /// </summary>
    /// <param name="ioPath">/proc/pid/io 路径</param>
    /// <returns>累计读取字节与累计写入字节元组</returns>
    private static (long? ReadBytes, long? WriteBytes) TryReadProcessIo(string ioPath)
    {
        try
        {
            using var stream = new FileStream(ioPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1024);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false,
                bufferSize: 1024);
            long? readBytes = null;
            long? writeBytes = null;
            while (reader.ReadLine() is { } line)
            {
                if (line.StartsWith("read_bytes:", StringComparison.Ordinal))
                {
                    if (long.TryParse(line.AsSpan(11).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture,
                            out var rb))
                    {
                        readBytes = Math.Max(0L, rb);
                    }
                }
                else if (line.StartsWith("write_bytes:", StringComparison.Ordinal))
                {
                    if (long.TryParse(line.AsSpan(12).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture,
                            out var wb))
                    {
                        writeBytes = Math.Max(0L, wb);
                    }
                }
            }

            return (readBytes, writeBytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, null);
        }
    }

    /// <summary>
    /// 从 /proc/pid/cgroup 提取该进程归属的 systemd 服务或作用域单元名称
    /// </summary>
    /// <param name="cgroupPath">/proc/pid/cgroup 路径</param>
    /// <returns>匹配的服务或作用域单元名, 未匹配时返回 null</returns>
    private static string? TryReadProcessServiceUnit(string cgroupPath)
    {
        try
        {
            using var stream = new FileStream(cgroupPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1024);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false,
                bufferSize: 1024);
            while (reader.ReadLine() is { } line)
            {
                var lastColon = line.LastIndexOf(':');
                var pathPart = lastColon >= 0 ? line[(lastColon + 1)..] : line;
                var segments = pathPart.Split('/', StringSplitOptions.RemoveEmptyEntries);
                for (var i = segments.Length - 1; i >= 0; i--)
                {
                    if (segments[i].EndsWith(".service", StringComparison.Ordinal)
                        || segments[i].EndsWith(".scope", StringComparison.Ordinal))
                    {
                        return segments[i];
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return null;
    }

    /// <summary>
    /// 安全解析 /proc/pid/exe 或 /proc/pid/cwd 内核符号链接指向的真实路径
    /// </summary>
    /// <param name="linkPath">符号链接路径</param>
    /// <returns>目标绝对路径, 无权限或内核线程返回 null</returns>
    private static string? TryResolveProcLink(string linkPath)
    {
        try
        {
            var target = File.ResolveLinkTarget(linkPath, returnFinalTarget: false);
            return string.IsNullOrWhiteSpace(target?.FullName) ? null : target.FullName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// 统计 /proc/pid/fd 目录下的打开文件描述符数量, 无权限时优雅返回 null
    /// </summary>
    /// <param name="fdDirPath">/proc/pid/fd 目录路径</param>
    /// <returns>打开句柄数量或 null</returns>
    private static int? TryCountOpenFileDescriptors(string fdDirPath)
    {
        try
        {
            var count = 0;
            foreach (var _ in Directory.EnumerateFileSystemEntries(fdDirPath))
            {
                count++;
            }

            return count;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// 使用池化小缓冲区读取单行或短虚拟文件 UTF8 文本以避免大对象分配
    /// </summary>
    /// <param name="path">目标虚拟文件路径</param>
    /// <param name="content">成功读取时输出的文本</param>
    /// <returns>成功读取非空内容时返回 true</returns>
    private static bool TryReadSingleLineText(string path, out string content)
    {
        content = string.Empty;
        var buffer = ArrayPool<byte>.Shared.Rent(PooledReadBufferSize);
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1);
            var total = 0;
            while (total < PooledReadBufferSize)
            {
                var read = stream.Read(buffer, total, PooledReadBufferSize - total);
                if (read <= 0)
                {
                    break;
                }

                total += read;
            }

            if (total <= 0)
            {
                return false;
            }

            content = Encoding.UTF8.GetString(buffer, 0, total);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// 查询系统时钟配置
    /// </summary>
    /// <param name="name">配置编号</param>
    /// <returns>系统配置值</returns>
    [DllImport("libc", EntryPoint = "sysconf")]
    private static extern long Sysconf(int name);

    /// <summary>
    /// 设置指定进程的调度值
    /// </summary>
    /// <param name="which">目标类型</param>
    /// <param name="who">进程编号</param>
    /// <param name="priority">新调度值</param>
    /// <returns>成功时返回零</returns>
    [DllImport("libc", EntryPoint = "setpriority", SetLastError = true)]
    private static extern int SetPriority(int which, int who, int priority);

    /// <summary>
    /// 判断进程是否为 MistyBerry.Workbench 单体宿主或 mistyberry-host-agent 特权守护进程实例
    /// </summary>
    /// <param name="name">进程短名称 comm</param>
    /// <param name="commandLine">完整命令行</param>
    /// <param name="unitName">关联的 systemd 服务单元名</param>
    /// <returns>属于 MistyBerry 自身核心运行时进程时返回 true</returns>
    private static bool IsMistyBerryRuntimeProcess(string name, string commandLine, string? unitName)
    {
        if (name.Equals("mistyberry-kernel", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("mistyberry-host-ag", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("MistyBerry.Workbenc", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(unitName, "mistyberry-kernel.service", StringComparison.OrdinalIgnoreCase)
            || string.Equals(unitName, "mistyberry-host-agent.service", StringComparison.OrdinalIgnoreCase)
            || string.Equals(unitName, "mistyberry-workbench.service", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(commandLine))
        {
            return false;
        }

        var firstSpace = commandLine.IndexOf(' ');
        var argv0 = firstSpace > 0 ? commandLine.AsSpan(0, firstSpace) : commandLine.AsSpan();
        var exeName = Path.GetFileName(argv0);
        if (exeName.Equals("mistyberry-kernel", StringComparison.OrdinalIgnoreCase)
            || exeName.Equals("mistyberry-host-agent", StringComparison.OrdinalIgnoreCase)
            || exeName.Equals("MistyBerry.Workbench", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (exeName.Equals("dotnet", StringComparison.OrdinalIgnoreCase) && firstSpace > 0)
        {
            var argsPart = commandLine.AsSpan(firstSpace + 1).TrimStart();
            if (argsPart.Contains("mistyberry-kernel.dll", StringComparison.OrdinalIgnoreCase)
                || argsPart.Contains("MistyBerry.Workbench.dll", StringComparison.OrdinalIgnoreCase)
                || argsPart.Contains("mistyberry-host-agent.dll", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 判断进程是否为由 PID 1 直接托管的主监听 sshd 守护进程
    /// </summary>
    /// <param name="ppid">父进程 PID</param>
    /// <param name="name">进程短名称</param>
    /// <param name="commandLine">完整命令行</param>
    /// <returns>属于主监听 sshd 守护进程时返回 true</returns>
    private static bool IsMainSshdDaemon(int ppid, string name, string commandLine)
    {
        if (ppid != 1)
        {
            return false;
        }

        if (string.Equals(name, "sshd", StringComparison.Ordinal))
        {
            return true;
        }

        var firstSpace = commandLine.IndexOf(' ');
        var argv0 = firstSpace > 0 ? commandLine.AsSpan(0, firstSpace) : commandLine.AsSpan();
        return Path.GetFileName(argv0).Equals("sshd", StringComparison.Ordinal);
    }

    /// <summary>
    /// 将 Linux /proc/pid/stat 的单字符状态码映射为稳定的小写语义状态名
    /// </summary>
    /// <param name="stateChar">内核单字符进程状态码</param>
    /// <returns>小写语义状态文本</returns>
    private static string MapProcessStateName(char stateChar) =>
        stateChar switch
        {
            'R' => "running",
            'S' => "sleeping",
            'D' => "disk-sleep",
            'Z' => "zombie",
            'T' or 't' => "stopped",
            'I' => "idle",
            _ => "sleeping",
        };

    /// <summary>
    /// 根据宿主机启动 Unix 秒数与进程启动时钟滴答偏移格式化 UTC ISO 时间字符串
    /// </summary>
    /// <param name="bootTimeUnixSeconds">宿主机启动时刻 Unix 秒数</param>
    /// <param name="startTimeTicks">进程自开机以来的启动时钟滴答偏移</param>
    /// <returns>UTC ISO 8601 时间字符串, 异常范围时返回 null</returns>
    private string? FormatProcessStartTimeUtc(double bootTimeUnixSeconds, ulong startTimeTicks)
    {
        if (bootTimeUnixSeconds <= 0)
        {
            return null;
        }

        var startEpochMillis = (long)((bootTimeUnixSeconds + (double)startTimeTicks / _clockTicksPerSecond) * 1000.0);
        if (startEpochMillis <= 0)
        {
            return null;
        }

        try
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(startEpochMillis)
                .UtcDateTime
                .ToString("O", CultureInfo.InvariantCulture);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>
    /// 返回与 Linux uname 口径一致的处理器架构名称
    /// </summary>
    /// <returns>处理器架构字符串如 x86_64 或 aarch64</returns>
    private static string FormatArchitectureName() =>
        RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => "x86_64",
            Architecture.Arm64 => "aarch64",
            Architecture.X86 => "x86",
            Architecture.Arm => "armv7l",
            var other => other.ToString().ToLowerInvariant(),
        };

    /// <summary>
    /// 计算两次高精度单调时钟滴答之间的经过秒数
    /// </summary>
    /// <param name="startTicks">起始滴答</param>
    /// <param name="endTicks">结束滴答</param>
    /// <returns>经过秒数</returns>
    private static double ElapsedSeconds(long startTicks, long endTicks)
    {
        var delta = endTicks - startTicks;
        return delta <= 0 ? 0.0 : (double)delta / Stopwatch.Frequency;
    }

    /// <summary>
    /// 计算两次高精度单调时钟滴答之间的经过毫秒数
    /// </summary>
    /// <param name="startTicks">起始滴答</param>
    /// <param name="endTicks">结束滴答</param>
    /// <returns>经过毫秒数</returns>
    private static double ElapsedMilliseconds(long startTicks, long endTicks) =>
        ElapsedSeconds(startTicks, endTicks) * 1000.0;

    /// <summary>
    /// 表示从 /proc/stat 解析的累计总时间片与空闲时间片结构
    /// </summary>
    /// <param name="TotalJiffies">全部状态累计 jiffies</param>
    /// <param name="IdleJiffies">idle 加 iowait 空闲累计 jiffies</param>
    private readonly record struct CpuJiffiesCounter(ulong TotalJiffies, ulong IdleJiffies);

    /// <summary>
    /// 表示单次解析 /proc/stat 得到的整机与各核计数器及内核调度累计量
    /// </summary>
    /// <param name="TotalCpu">整机合计 CPU jiffies</param>
    /// <param name="CoreCounters">各逻辑核 CPU jiffies 列表</param>
    /// <param name="ContextSwitches">累计上下文切换数</param>
    /// <param name="Interrupts">累计硬件中断总数</param>
    /// <param name="BootTimeUnixSeconds">内核启动 Unix 秒数</param>
    private sealed record RawProcStat(
        CpuJiffiesCounter TotalCpu,
        List<CpuJiffiesCounter> CoreCounters,
        ulong ContextSwitches,
        ulong Interrupts,
        double BootTimeUnixSeconds);

    /// <summary>
    /// 表示从 /proc/cpuinfo 解析的处理器型号, 物理核心数与单核实时频率数组
    /// </summary>
    /// <param name="ModelName">处理器型号名称</param>
    /// <param name="PhysicalCores">物理核心数</param>
    /// <param name="CoreMhz">每逻辑核频率数组</param>
    private sealed record CpuTopologyInfo(
        string ModelName,
        int PhysicalCores,
        double[] CoreMhz);

    /// <summary>
    /// 表示单块物理磁盘在 /proc/diskstats 中的原始累计计数器
    /// </summary>
    /// <param name="Name">块设备名称</param>
    /// <param name="ReadsCompleted">累计完成读请求次数</param>
    /// <param name="SectorsRead">累计读取扇区数</param>
    /// <param name="WritesCompleted">累计完成写请求次数</param>
    /// <param name="SectorsWritten">累计写入扇区数</param>
    /// <param name="IoTicksMs">累计设备繁忙毫秒数 io_ticks</param>
    private readonly record struct RawDiskCounter(
        string Name,
        ulong ReadsCompleted,
        ulong SectorsRead,
        ulong WritesCompleted,
        ulong SectorsWritten,
        ulong IoTicksMs);

    /// <summary>
    /// 表示单张网卡在 /proc/net/dev 中的原始累计收发计数器
    /// </summary>
    /// <param name="Name">网卡名称</param>
    /// <param name="RxBytes">累计接收字节数</param>
    /// <param name="RxPackets">累计接收包数</param>
    /// <param name="TxBytes">累计发送字节数</param>
    /// <param name="TxPackets">累计发送包数</param>
    private readonly record struct RawNetworkCounter(
        string Name,
        long RxBytes,
        long RxPackets,
        long TxBytes,
        long TxPackets);

    /// <summary>
    /// 表示单个进程在一次 /proc 扫描中采集到的原始指标快照
    /// </summary>
    /// <param name="Pid">进程 PID</param>
    /// <param name="Ppid">父进程 PPID</param>
    /// <param name="Uid">所属用户数字 UID</param>
    /// <param name="Username">所属用户名</param>
    /// <param name="Name">短名称 comm</param>
    /// <param name="StateChar">原始单字符状态码</param>
    /// <param name="TotalCpuTicks">utime 加 stime 累计滴答数</param>
    /// <param name="StartTimeTicks">进程启动时刻滴答数</param>
    /// <param name="MemoryRssBytes">常驻内存字节数</param>
    /// <param name="MemorySharedBytes">共享常驻内存</param>
    /// <param name="MemoryVmsBytes">虚拟内存字节数</param>
    /// <param name="Threads">线程数</param>
    /// <param name="Nice">调度 nice 值</param>
    /// <param name="HasCmdline">是否存在非空用户态命令行</param>
    /// <param name="CommandLine">命令行文本</param>
    /// <param name="UnitName">关联 systemd 服务单元名</param>
    /// <param name="IoReadBytes">累计磁盘读取字节数</param>
    /// <param name="IoWriteBytes">累计磁盘写入字节数</param>
    private readonly record struct RawProcessSample(
        int Pid,
        int Ppid,
        int Uid,
        string Username,
        string Name,
        char StateChar,
        ulong TotalCpuTicks,
        ulong StartTimeTicks,
        long MemoryRssBytes,
        long MemoryVmsBytes,
        long MemorySharedBytes,
        int Threads,
        int Nice,
        bool HasCmdline,
        string CommandLine,
        string? UnitName,
        long? IoReadBytes,
        long? IoWriteBytes);

    /// <summary>
    /// 表示单次原始系统采样的全量计数器集合
    /// </summary>
    /// <param name="StopwatchTimestamp">单调时钟滴答值</param>
    /// <param name="SampledAtUtc">采样 UTC ISO 时间字符串</param>
    /// <param name="BootTimeUnixSeconds">内核启动 Unix 秒数</param>
    /// <param name="UptimeSeconds">连续运行秒数</param>
    /// <param name="LoadAvg1">1 分钟负载</param>
    /// <param name="LoadAvg5">5 分钟负载</param>
    /// <param name="LoadAvg15">15 分钟负载</param>
    /// <param name="ProcStat">CPU 时间片快照</param>
    /// <param name="CpuTopology">CPU 拓扑与频率快照</param>
    /// <param name="Memory">内存与 Swap 快照</param>
    /// <param name="DiskCounters">原始磁盘计数器字典</param>
    /// <param name="NetworkCounters">原始网卡计数器字典</param>
    /// <param name="Processes">原始进程样本集合</param>
    private sealed record RawSystemSample(
        long StopwatchTimestamp,
        string SampledAtUtc,
        double BootTimeUnixSeconds,
        double UptimeSeconds,
        double LoadAvg1,
        double LoadAvg5,
        double LoadAvg15,
        RawProcStat ProcStat,
        CpuTopologyInfo CpuTopology,
        HostMemoryMetrics Memory,
        Dictionary<string, RawDiskCounter> DiskCounters,
        Dictionary<string, RawNetworkCounter> NetworkCounters,
        List<RawProcessSample> Processes);

    /// <summary>
    /// 表示单个进程最近一次滑动窗口差分得到的实时 CPU% 与磁盘吞吐缓存项
    /// </summary>
    /// <param name="StartTimeTicks">用于防止 PID 复用误匹配的进程启动滴答数</param>
    /// <param name="CpuPercent">整机归一化 CPU 百分比</param>
    /// <param name="DiskReadBytesPerSec">每秒磁盘读取字节数</param>
    /// <param name="DiskWriteBytesPerSec">每秒磁盘写入字节数</param>
    private readonly record struct ComputedProcessRate(
        ulong StartTimeTicks,
        double CpuPercent,
        double? DiskReadBytesPerSec,
        double? DiskWriteBytesPerSec);

    /// <summary>
    /// 表示按 UID 累加用户活跃进程资源的中间聚合器结构
    /// </summary>
    private struct UserAggregateAccumulator
    {
        /// <summary>
        /// 保存用户数字 UID
        /// </summary>
        public int Uid;

        /// <summary>
        /// 保存用户名文本
        /// </summary>
        public string Username;

        /// <summary>
        /// 保存累加进程数量
        /// </summary>
        public int ProcessCount;

        /// <summary>
        /// 保存累加线程数量
        /// </summary>
        public int ThreadCount;

        /// <summary>
        /// 保存累加 CPU 占用百分比
        /// </summary>
        public double CpuPercent;

        /// <summary>
        /// 保存累加常驻内存字节数
        /// </summary>
        public long MemoryRssBytes;

        /// <summary>
        /// 初始化指定用户的资源累加器结构
        /// </summary>
        /// <param name="uid">Linux 数字 UID</param>
        /// <param name="username">Linux 用户名</param>
        public UserAggregateAccumulator(int uid, string username)
        {
            Uid = uid;
            Username = username;
            ProcessCount = 0;
            ThreadCount = 0;
            CpuPercent = 0.0;
            MemoryRssBytes = 0L;
        }
    }

    /// <summary>
    /// 表示已完成滑动窗口差分计算的整机监控缓存快照
    /// </summary>
    /// <param name="StopwatchTimestamp">本次计算对应的单调时钟滴答</param>
    /// <param name="SampledAtUtc">本次采样的 UTC ISO 时间字符串</param>
    /// <param name="Cpu">CPU 指标</param>
    /// <param name="Memory">内存与 Swap 指标</param>
    /// <param name="Disks">物理磁盘列表</param>
    /// <param name="Networks">网卡列表</param>
    /// <param name="Sensors">当前温度及显卡设备读数</param>
    /// <param name="Users">按用户聚合的资源列表</param>
    /// <param name="AllProcesses">未截断的全量进程摘要列表</param>
    /// <param name="ProcessRates">按 PID 索引的进程实时速率字典</param>
    private sealed record ComputedSystemSample(
        long StopwatchTimestamp,
        string SampledAtUtc,
        HostCpuMetrics Cpu,
        HostMemoryMetrics Memory,
        HostDiskMetrics[] Disks,
        HostNetworkMetrics[] Networks,
        HostSensorMetrics? Sensors,
        HostUserResourceSummary[] Users,
        List<HostProcessSummary> AllProcesses,
        Dictionary<int, ComputedProcessRate> ProcessRates);
}
