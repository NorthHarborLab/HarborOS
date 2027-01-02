using System.Globalization;

namespace MistyBerry.HostBridge;

/// <summary>
/// 配置潮汐执行门控的 CPU 与温度抑制阈值, 迟滞恢复边界及冷却窗口参数
/// </summary>
/// <param name="CpuInhibitThresholdPercent">触发立即抑制的整机 CPU 使用率百分比阈值 (默认 85%)</param>
/// <param name="CpuResumeThresholdPercent">解除抑制所需的整机 CPU 使用率迟滞恢复上限 (默认 70%)</param>
/// <param name="TemperatureInhibitCelsius">触发立即抑制的最高传感器摄氏温度阈值 (默认 88C)</param>
/// <param name="TemperatureResumeCelsius">解除抑制所需的最高传感器摄氏温度迟滞恢复上限 (默认 78C)</param>
/// <param name="CooldownDuration">触发抑制后解除前必须维持低于恢复阈值的冷却时长</param>
/// <param name="PollInterval">等待空闲窗口或抢占监控期间的采样间隔</param>
/// <param name="ColdStartSampleWindow">首次冷启动采样 /proc/stat 时的微采样差分间隔</param>
/// <param name="ProcStatPath">宿主机 /proc/stat 路径</param>
/// <param name="SysRootPath">宿主机 /sys 根目录路径</param>
public sealed record TidalGateOptions(
    double CpuInhibitThresholdPercent = 85.0,
    double CpuResumeThresholdPercent = 70.0,
    double TemperatureInhibitCelsius = 88.0,
    double TemperatureResumeCelsius = 78.0,
    TimeSpan? CooldownDuration = null,
    TimeSpan? PollInterval = null,
    TimeSpan? ColdStartSampleWindow = null,
    string ProcStatPath = "/proc/stat",
    string SysRootPath = "/sys")
{
    /// <summary>
    /// 高频微批可共享刚完成的温度采样, 其他调用方默认逐次读取
    /// </summary>
    public bool ShareThermalSample { get; init; }

    /// <summary>
    /// 可选活跃期抢占监控采样间隔, 未指定且 PollInterval 为空时按采集模式自适应缩短
    /// </summary>
    public TimeSpan? ActiveMonitorInterval { get; init; }

    /// <summary>
    /// 是否在允许的后台执行线程上请求降低调度优先级以优先服务前台
    /// </summary>
    public bool LowerBackgroundThreadPriority { get; init; } = true;

    /// <summary>
    /// 获取生效的冷却持续时长 (默认 5 秒)
    /// </summary>
    public TimeSpan EffectiveCooldown => CooldownDuration ?? TimeSpan.FromSeconds(5);

    /// <summary>
    /// 获取生效的轮询采样间隔 (默认 250 毫秒)
    /// </summary>
    public TimeSpan EffectivePollInterval => PollInterval ?? TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// 获取生效的首次冷启动差分微采样窗口 (默认 40 毫秒)
    /// </summary>
    public TimeSpan EffectiveColdStartSampleWindow => ColdStartSampleWindow ?? TimeSpan.FromMilliseconds(40);
}

/// <summary>
/// 表示潮汐执行门控单次实时采样的负载, 温度与抑制决策快照
/// </summary>
/// <param name="CpuUtilizationPercent">实时 /proc/stat 差分计算得到的整机 CPU 使用率百分比</param>
/// <param name="MaxTemperatureCelsius">实时传感器最高摄氏温度, 无可用传感器时为空</param>
/// <param name="Inhibited">当前是否处于抑制状态</param>
/// <param name="Reason">抑制原因代码 (cpu_high, thermal_high, memory_high, io_high, sensor_fault, foreground, low_power 或 cooldown), 未抑制时为空</param>
/// <param name="SampledAtUtc">本次采样 UTC 时间戳</param>
public sealed record TidalGateSample(
    double CpuUtilizationPercent,
    double? MaxTemperatureCelsius,
    bool Inhibited,
    string? Reason,
    DateTimeOffset SampledAtUtc)
{
    /// <summary>
    /// Linux 最近十秒内存阻塞占比, 系统未提供时为空
    /// </summary>
    public double? MemoryPressurePercent { get; init; }

    /// <summary>
    /// Linux 最近十秒输入输出阻塞占比, 系统未提供时为空
    /// </summary>
    public double? IoPressurePercent { get; init; }
}

/// <summary>
/// 记录最近一次潮汐抢占从检测到信号停发及在途任务退出的分段耗时
/// </summary>
/// <param name="Reason">触发抢占的压力原因代码</param>
/// <param name="DetectedAtUtc">检测到抑制状态的 UTC 时间戳</param>
/// <param name="SignalLatencyMs">检测到抑制至取消信号发出的耗时毫秒数</param>
/// <param name="ExitLatencyMs">检测到抑制至在途工作完全退出的耗时毫秒数</param>
public sealed record TidalPreemptionTiming(
    string Reason,
    DateTimeOffset DetectedAtUtc,
    double SignalLatencyMs,
    double ExitLatencyMs);

/// <summary>
/// 定义用于后台重载任务让位与热负载抢占的潮汐执行门控抽象
/// </summary>
public interface ITidalExecutionGate
{
    /// <summary>
    /// 获取当前门控是否处于抑制状态
    /// </summary>
    bool IsInhibited { get; }

    /// <summary>
    /// 暂停低优先级微批并优先服务前台
    /// </summary>
    void PrioritizeForeground();

    /// <summary>
    /// 获取最近一次采样得到的潮汐状态快照
    /// </summary>
    TidalGateSample? LastSample { get; }

    /// <summary>
    /// 获取最近一次抢占的分段耗时快照
    /// </summary>
    TidalPreemptionTiming? LastPreemptionTiming => null;

    /// <summary>
    /// 按有效差分窗口采样整机负载, 每次均复核抢占信号并刷新抑制状态机
    /// </summary>
    /// <returns>最新潮汐采样快照</returns>
    TidalGateSample SampleNow();

    /// <summary>
    /// 异步等待直至宿主机负载与温度退出抑制态并完成冷却迟滞恢复窗口
    /// </summary>
    /// <param name="cancellationToken">外部取消令牌</param>
    /// <returns>进入允许执行窗口时的最新采样快照</returns>
    Task<TidalGateSample> WaitForIdleWindowAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 在等待空闲窗口后执行可抢占任务, 前台信号立即请求取消, 运行期间同时轮询硬件压力
    /// </summary>
    /// <param name="work">接受潮汐抢占取消令牌的工作委托</param>
    /// <param name="cancellationToken">外部取消令牌</param>
    /// <returns>正常完成时返回 true, 前台或资源压力抢占时返回 false</returns>
    Task<bool> RunPreemptibleAsync(
        Func<CancellationToken, Task> work,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// 基于直读 /proc/stat 与 sysfs 传感器的低开销潮汐执行门控实现
/// </summary>
public sealed class TidalExecutionGate : ITidalExecutionGate
{
    /// <summary>
    /// 限制连续 CPU 差分的最短窗口为 100 毫秒, 避免并发请求把单次忙滴答放大成满载
    /// </summary>
    private static readonly TimeSpan MinimumCpuWindow = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// 最近一次读完物理温度通道的时间与最高值, 只在采样锁内访问
    /// </summary>
    private (TimeSpan At, double? Maximum, double? Memory, double? Io)? _thermalSample;

    /// <summary>
    /// 用于隔离验证的内存和磁盘阻塞百分比
    /// </summary>
    private readonly Func<(double? Memory, double? Io)>? _pressureOverride;

    /// <summary>
    /// 门控阈值与采样配置
    /// </summary>
    private readonly TidalGateOptions _options;

    /// <summary>
    /// 可选自定义实时遥测采集委托 (供单元测试注入确定性负载曲线)
    /// </summary>
    private readonly Func<(double CpuPercent, double? MaxTemperatureCelsius)>? _telemetryOverride;

    /// <summary>
    /// 设备节电模式信号, 测试可与模拟负载独立切换
    /// </summary>
    private readonly Func<bool> _lowPower;

    /// <summary>
    /// 对外快照和短时许可证所需的 UTC 时钟
    /// </summary>
    private readonly Func<DateTimeOffset> _clock;

    /// <summary>
    /// 本实例用于差分窗口, 前台抢占和冷却期计时的单调时钟
    /// </summary>
    private readonly Func<TimeSpan> _elapsed;

    /// <summary>
    /// 串行完成采样与发布, 冷启动等待期间仍允许前台请求独立登记抢占
    /// </summary>
    private readonly Lock _sampleLock = new();

    /// <summary>
    /// 保护抑制状态, 前台时限和已发布快照, 持有期间不读取设备
    /// </summary>
    private readonly Lock _stateLock = new();

    /// <summary>
    /// 最近一次 CPU 差分终点的整机滴答计数, 仅在采样锁内访问
    /// </summary>
    private (ulong Total, ulong Idle)? _previousCpuTicks;

    /// <summary>
    /// 本实例 CPU 差分终点对应的单调时刻, 密集请求不得推进基线
    /// </summary>
    private TimeSpan _previousCpuAt;

    /// <summary>
    /// 当前差分窗口共用的 CPU 百分比, 非有限值表示本轮采样失败
    /// </summary>
    private double _cpuPercent;

    /// <summary>
    /// 硬件压力或节电引起的抑制, 不受短时前台窗口影响
    /// </summary>
    private bool _resourceInhibited;

    /// <summary>
    /// 前台抢占持续到指定时刻, 不单独触发硬件冷却
    /// </summary>
    private TimeSpan _foregroundUntil = TimeSpan.MinValue;

    /// <summary>
    /// 本门控放行且尚未退出的工作, 在状态锁内登记和移除
    /// </summary>
    private readonly HashSet<ActiveWork> _active = [];

    /// <summary>
    /// 区分硬件或前台抢占与调用方自身取消, 退出时等待已发出的取消回调
    /// </summary>
    /// <param name="source">本任务独立的可抢占执行令牌</param>
    private sealed class ActiveWork(CancellationTokenSource source)
    {
        /// <summary>
        /// 已请求抢占的标志, 先于取消令牌发布给工作线程
        /// </summary>
        internal volatile bool Preempted;

        /// <summary>
        /// 取消回调的完成信号, 避免在前台请求线程执行后台清理
        /// </summary>
        internal Task Callbacks { get; private set; } = Task.CompletedTask;

        /// <summary>
        /// 记录本次工作检测到抢占的单调时刻
        /// </summary>
        internal long DetectedAtTicks;

        /// <summary>
        /// 记录本次工作触发取消信号的耗时毫秒数
        /// </summary>
        internal double SignalLatencyMs;

        /// <summary>
        /// 记录触发抢占的原因代码
        /// </summary>
        internal string Reason = "preempted";

        /// <summary>
        /// 在状态锁内同步设置取消位, 让用户回调异步运行, 重复通知不覆盖清理任务
        /// </summary>
        /// <param name="reason">触发本次抢占的原因代码</param>
        internal void Preempt(string reason)
        {
            if (!Preempted)
            {
                var start = System.Diagnostics.Stopwatch.GetTimestamp();
                DetectedAtTicks = start;
                Reason = reason;
                Preempted = true;
                Callbacks = source.CancelAsync();
                SignalLatencyMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
        }
    }

    /// <summary>
    /// 前台操作到达时立即阻止新批次并通知在途任务, 不等待传感器轮询
    /// </summary>
    public void PrioritizeForeground()
    {
        lock (_stateLock)
        {
            _foregroundUntil = _elapsed() + TimeSpan.FromMilliseconds(750);
            if (!_resourceInhibited && _lastSample is { Inhibited: false } sample)
            {
                _lastSample = sample with { Inhibited = true, Reason = "foreground" };
            }
            foreach (var work in _active)
            {
                work.Preempt("foreground");
            }
        }
    }

    /// <summary>
    /// 最近一次持续低于恢复阈值开始的单调时刻
    /// </summary>
    private TimeSpan? _cooldownStartedAt;

    /// <summary>
    /// 最近一次采样快照
    /// </summary>
    private TidalGateSample? _lastSample;

    /// <summary>
    /// 最近一次抢占的分段耗时记录
    /// </summary>
    private TidalPreemptionTiming? _lastPreemptionTiming;

    /// <summary>
    /// 初始化面向宿主机真实 /proc/stat 与 /sys 传感器的潮汐执行门控
    /// </summary>
    /// <param name="options">可选门控配置</param>
    /// <param name="telemetryOverride">可选确定性遥测回调 (为空时直读 Linux 内核文件)</param>
    /// <param name="clock">测试可注入同时驱动快照与计时的单调 UTC 时钟, 默认分别读取系统时钟和运行时长</param>
    /// <param name="lowPower">节电状态采样回调</param>
    /// <param name="pressure">可选的内存和磁盘压力采样回调</param>
    public TidalExecutionGate(
        TidalGateOptions? options = null,
        Func<(double CpuPercent, double? MaxTemperatureCelsius)>? telemetryOverride = null,
        Func<DateTimeOffset>? clock = null, Func<bool>? lowPower = null,
        Func<(double? Memory, double? Io)>? pressure = null)
    {
        _options = options ?? new TidalGateOptions();
        if (_options.CpuResumeThresholdPercent > _options.CpuInhibitThresholdPercent)
        {
            throw new ArgumentException("CpuResumeThresholdPercent must be less than or equal to CpuInhibitThresholdPercent");
        }

        if (_options.TemperatureResumeCelsius > _options.TemperatureInhibitCelsius)
        {
            throw new ArgumentException("TemperatureResumeCelsius must be less than or equal to TemperatureInhibitCelsius");
        }

        _telemetryOverride = telemetryOverride;
        _pressureOverride = pressure;
        _lowPower = lowPower ?? (() => telemetryOverride is null && PowerSaving());
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _elapsed = clock is null ? static () => TimeSpan.FromMilliseconds(Environment.TickCount64)
            : () => clock() - DateTimeOffset.UnixEpoch;
    }

    /// <summary>
    /// 读取 Linux ACPI 已生效的节电档位, 无平台档位的设备沿用 CPU 和温度门控
    /// </summary>
    /// <returns>平台是否明确设置为节电</returns>
    private static bool PowerSaving()
    {
        const string profile = "/sys/firmware/acpi/platform_profile";
        try
        {
            return File.Exists(profile) && File.ReadAllText(profile).Trim() == "low-power";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// 获取当前门控是否处于抑制状态
    /// </summary>
    public bool IsInhibited
    {
        get
        {
            lock (_stateLock)
            {
                return _resourceInhibited || _elapsed() < _foregroundUntil;
            }
        }
    }

    /// <summary>
    /// 获取最近一次采样得到的潮汐状态快照
    /// </summary>
    public TidalGateSample? LastSample
    {
        get
        {
            lock (_stateLock)
            {
                return _lastSample;
            }
        }
    }

    /// <summary>
    /// 获取最近一次抢占的分段耗时快照
    /// </summary>
    public TidalPreemptionTiming? LastPreemptionTiming
    {
        get
        {
            lock (_stateLock)
            {
                return _lastPreemptionTiming;
            }
        }
    }

    /// <summary>
    /// 串行采样以免冷启动基线被覆盖, 每次重新检查温度, 节电和前台抢占
    /// </summary>
    /// <returns>最新潮汐采样快照</returns>
    public TidalGateSample SampleNow()
    {
        lock (_sampleLock)
        {
            if (_telemetryOverride is not null)
            {
                var (cpu, temperature) = _telemetryOverride();
                var stalls = _pressureOverride?.Invoke() ?? default;
                return RecordSample(cpu, temperature, _lowPower(), stalls);
            }

            var sample = ReadDirectLinuxTelemetry();
            return RecordSample(sample.CpuPercent, sample.MaxTemperatureCelsius, _lowPower(),
                _pressureOverride?.Invoke() ?? (sample.Memory, sample.Io));
        }
    }

    /// <summary>
    /// 按单调时钟更新抢占和冷却状态, 为外部使用者保留 UTC 采样时间
    /// </summary>
    /// <param name="cpuPercent">整机占用百分比, 无效读数触发抑制</param>
    /// <param name="maxTemp">传感器最高摄氏温度, 无可用设备时为空</param>
    /// <param name="lowPower">当前是否启用节电</param>
    /// <param name="stalls">可选的内存和磁盘阻塞占比</param>
    /// <returns>已发布的门控状态</returns>
    private TidalGateSample RecordSample(double cpuPercent, double? maxTemp, bool lowPower,
        (double? Memory, double? Io) stalls)
    {
        var invalidCpu = !double.IsFinite(cpuPercent);
        var sensorFault = invalidCpu || maxTemp is double temp && !double.IsFinite(temp) ||
            stalls.Memory is double memory && (!double.IsFinite(memory) || memory is < 0 or > 100) ||
            stalls.Io is double io && (!double.IsFinite(io) || io is < 0 or > 100);
        var clampedCpu = invalidCpu ? 100.0 : Math.Clamp(Math.Round(cpuPercent, 2), 0.0, 100.0);

        lock (_stateLock)
        {
            var now = _elapsed();
            var reason = sensorFault ? "sensor_fault" : lowPower ? "low_power" :
                maxTemp > _options.TemperatureInhibitCelsius ? "thermal_high" :
                clampedCpu > _options.CpuInhibitThresholdPercent ? "cpu_high" :
                stalls.Memory > 10 ? "memory_high" : stalls.Io > 25 ? "io_high" : null;
            if (reason != null)
            {
                _resourceInhibited = true;
                _cooldownStartedAt = null;
            }
            else if (_resourceInhibited)
            {
                reason = maxTemp > _options.TemperatureResumeCelsius ? "thermal_high" :
                    clampedCpu > _options.CpuResumeThresholdPercent ? "cpu_high" :
                    stalls.Memory > 5 ? "memory_high" : stalls.Io > 12.5 ? "io_high" : null;
                if (reason != null)
                {
                    _cooldownStartedAt = null;
                }
                else
                {
                    _cooldownStartedAt ??= now;
                    if (now - _cooldownStartedAt.Value >= _options.EffectiveCooldown)
                    {
                        _resourceInhibited = false;
                        _cooldownStartedAt = null;
                    }
                    else
                    {
                        reason = "cooldown";
                    }
                }
            }

            if (reason == null && now < _foregroundUntil)
            {
                reason = "foreground";
            }

            var sample = new TidalGateSample(
                CpuUtilizationPercent: clampedCpu,
                MaxTemperatureCelsius: maxTemp.HasValue ? Math.Round(maxTemp.Value, 2) : null,
                Inhibited: reason != null,
                Reason: reason,
                SampledAtUtc: _clock())
            {
                MemoryPressurePercent = stalls.Memory,
                IoPressurePercent = stalls.Io
            };
            _lastSample = sample;
            if (sample.Inhibited)
            {
                var preemptReason = sample.Reason ?? "preempted";
                foreach (var work in _active)
                {
                    work.Preempt(preemptReason);
                }
            }
            return sample;
        }
    }

    /// <summary>
    /// 异步等待直至宿主机负载与温度退出抑制态并完成冷却迟滞恢复窗口
    /// </summary>
    /// <param name="cancellationToken">外部取消令牌</param>
    /// <returns>进入允许执行窗口时的最新采样快照</returns>
    public async Task<TidalGateSample> WaitForIdleWindowAsync(CancellationToken cancellationToken = default)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sample = SampleNow();
            if (!sample.Inhibited)
            {
                return sample;
            }

            var delay = _options.EffectivePollInterval;
            if (delay <= TimeSpan.Zero)
            {
                await Task.Yield();
            }
            else
            {
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// 在等待空闲窗口后执行可抢占任务, 前台信号立即请求取消, 运行期间同时轮询硬件压力
    /// </summary>
    /// <param name="work">接受潮汐抢占取消令牌的工作委托</param>
    /// <param name="cancellationToken">外部取消令牌</param>
    /// <returns>正常完成时返回 true, 前台或资源压力抢占时返回 false</returns>
    public async Task<bool> RunPreemptibleAsync(
        Func<CancellationToken, Task> work,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        using var preemptCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var stopMonitorCts = new CancellationTokenSource();
        var active = new ActiveWork(preemptCts);
        await WaitForIdleWindowAsync(cancellationToken).ConfigureAwait(false);
        lock (_stateLock)
        {
            // 在采样返回后, 真正启动前再次复核前台请求和其他任务刚发现的硬件压力。
            cancellationToken.ThrowIfCancellationRequested();
            if (_resourceInhibited || _elapsed() < _foregroundUntil)
            {
                return false;
            }
            _active.Add(active);
        }

        var monitorTask = Task.Run(async () =>
        {
            var interval = ResolveActiveMonitorInterval();
            try
            {
                while (!stopMonitorCts.Token.IsCancellationRequested && !preemptCts.IsCancellationRequested)
                {
                    await Task.Delay(interval, stopMonitorCts.Token).ConfigureAwait(false);
                    if (!preemptCts.IsCancellationRequested && SampleNow().Inhibited)
                    {
                        break;
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, CancellationToken.None);

        try
        {
            preemptCts.Token.ThrowIfCancellationRequested();
            await work(preemptCts.Token).ConfigureAwait(false);
            return !active.Preempted;
        }
        catch (OperationCanceledException) when (active.Preempted && !cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        finally
        {
            lock (_stateLock)
            {
                _active.Remove(active);
                if (active.Preempted && active.DetectedAtTicks > 0)
                {
                    var exitMs = System.Diagnostics.Stopwatch.GetElapsedTime(active.DetectedAtTicks).TotalMilliseconds;
                    _lastPreemptionTiming = new TidalPreemptionTiming(active.Reason, _clock(), active.SignalLatencyMs, exitMs);
                }
            }
            await stopMonitorCts.CancelAsync().ConfigureAwait(false);
            await monitorTask.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            await active.Callbacks.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>
    /// 计算在途可抢占任务的活跃监控采样间隔, 显式指定轮询间隔时严格尊重调用方设置
    /// </summary>
    /// <returns>生效的活跃监控采样周期</returns>
    private TimeSpan ResolveActiveMonitorInterval()
    {
        if (_options.ActiveMonitorInterval is { } explicitActive)
        {
            return explicitActive > TimeSpan.Zero ? explicitActive : TimeSpan.FromMilliseconds(1);
        }

        if (_options.PollInterval.HasValue)
        {
            return _options.EffectivePollInterval > TimeSpan.Zero
                ? _options.EffectivePollInterval
                : TimeSpan.FromMilliseconds(20);
        }

        // 未显式覆盖轮询间隔时, 在途阶段提高检测频率以缩短前台争抢窗口
        return _telemetryOverride is not null || _pressureOverride is not null
            ? TimeSpan.FromMilliseconds(1)
            : TimeSpan.FromMilliseconds(20);
    }

    /// <summary>
    /// 从 /proc/stat 读整机占用, 微批并发续期可在一百毫秒内共享已读完的物理温度
    /// </summary>
    /// <returns>CPU 百分比, 可选最高温度和内存及磁盘压力</returns>
    private (double CpuPercent, double? MaxTemperatureCelsius, double? Memory, double? Io) ReadDirectLinuxTelemetry()
    {
        var cpuPercent = ReadFastProcStatCpuPercent();
        // 多个硬件通道的顺序读取可能耗时上百毫秒, 不能让同批每次续期都排队读取。
        if (_options.ShareThermalSample && _thermalSample is { } sample && _elapsed() - sample.At < MinimumCpuWindow)
        {
            return (cpuPercent, sample.Maximum, sample.Memory, sample.Io);
        }
        double? maxTemp = null;
        if (Directory.Exists(_options.SysRootPath))
        {
            var sensors = LinuxSensorReader.Read(_options.SysRootPath);
            foreach (var reading in sensors.Temperatures)
            {
                if (!maxTemp.HasValue || reading.Celsius > maxTemp.Value)
                {
                    maxTemp = reading.Celsius;
                }
            }
        }

        var root = Path.GetDirectoryName(_options.ProcStatPath) ?? "";
        var memory = ReadStallPercent(Path.Combine(root, "pressure", "memory"));
        var io = ReadStallPercent(Path.Combine(root, "pressure", "io"));
        _thermalSample = (_elapsed(), maxTemp, memory, io);
        return (cpuPercent, maxTemp, memory, io);
    }

    /// <summary>
    /// 读取 Linux PSI 中至少有一个任务被阻塞的十秒均值, 可选通道缺失时沿用原有保护
    /// </summary>
    /// <param name="path">内存或磁盘压力文件</param>
    /// <returns>压力百分比, 缺测为空, 已提供但格式异常返回非数</returns>
    private static double? ReadStallPercent(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            using var reader = File.OpenText(path);
            var line = reader.ReadLine();
            const string prefix = "some avg10=";
            if (line == null || !line.StartsWith(prefix, StringComparison.Ordinal))
            {
                return double.NaN;
            }

            var number = line.AsSpan(prefix.Length);
            var end = number.IndexOf(' ');
            return double.TryParse(end < 0 ? number : number[..end], NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var value) ? value : double.NaN;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// 在采样锁内按时间窗口更新 CPU 差分, 高频许可复核沿用上个窗口读数
    /// </summary>
    /// <returns>整机 CPU 使用率百分比, 读取失败或计数无效时返回非数值</returns>
    private double ReadFastProcStatCpuPercent()
    {
        if (!TryReadProcStatTotals(_options.ProcStatPath, out var current))
        {
            _previousCpuTicks = null;
            return double.NaN;
        }

        if (_previousCpuTicks is not { } previous)
        {
            previous = current;
            Thread.Sleep((int)Math.Clamp(_options.EffectiveColdStartSampleWindow.TotalMilliseconds, 5, 250));
            if (!TryReadProcStatTotals(_options.ProcStatPath, out current))
            {
                return double.NaN;
            }
        }
        else if (_elapsed() - _previousCpuAt < MinimumCpuWindow && current.Total >= previous.Total && current.Idle >= previous.Idle)
        {
            return _cpuPercent;
        }

        _previousCpuTicks = current;
        _previousCpuAt = _elapsed();
        _cpuPercent = ComputeUtilization(previous, current);
        return _cpuPercent;
    }

    /// <summary>
    /// 计算两次 /proc/stat 总 jiffies 与空闲 jiffies 快照间的 CPU 使用率百分比
    /// </summary>
    /// <param name="prev">前一次快照</param>
    /// <param name="curr">当前快照</param>
    /// <returns>0 到 100 之间的 CPU 使用率百分比, 计数停止或回退时返回非数值</returns>
    internal static double ComputeUtilization((ulong Total, ulong Idle) prev, (ulong Total, ulong Idle) curr)
    {
        if (curr.Total <= prev.Total || curr.Idle < prev.Idle)
        {
            return double.NaN;
        }

        var deltaTotal = curr.Total - prev.Total;
        var deltaIdle = curr.Idle - prev.Idle;
        if (deltaIdle > deltaTotal)
        {
            return double.NaN;
        }

        return Math.Clamp((double)(deltaTotal - deltaIdle) / deltaTotal * 100.0, 0.0, 100.0);
    }

    /// <summary>
    /// 解析 Linux /proc/stat 首行汇总的 CPU 时间滴答总数与空闲滴答数
    /// </summary>
    /// <param name="procStatPath">/proc/stat 文件路径</param>
    /// <param name="totals">输出总滴答与空闲滴答元组</param>
    /// <returns>成功读取并解析首行时返回 true</returns>
    internal static bool TryReadProcStatTotals(string procStatPath, out (ulong Total, ulong Idle) totals)
    {
        totals = default;
        try
        {
            if (!File.Exists(procStatPath))
            {
                return false;
            }

            using var reader = new StreamReader(procStatPath);
            var line = reader.ReadLine();
            if (string.IsNullOrWhiteSpace(line) || !line.StartsWith("cpu ", StringComparison.Ordinal))
            {
                return false;
            }

            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 5)
            {
                return false;
            }

            ulong total = 0;
            ulong idle = 0;
            // guest 与 guest_nice 已包含在 user 和 nice 中, 只汇总至 steal。
            for (var i = 1; i < parts.Length && i <= 8; i++)
            {
                if (!ulong.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out var val) ||
                    val > ulong.MaxValue - total)
                {
                    return false;
                }

                total += val;
                if (i is 4 or 5)
                {
                    idle += val;
                }
            }

            totals = (total, idle);
            return total > 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
