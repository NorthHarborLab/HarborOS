using System.Diagnostics;
using System.Globalization;

namespace Harbor.HostBridge;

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
/// <param name="Reason">抑制原因代码 (cpu_high, thermal_high 或 cooldown), 未抑制时为空</param>
/// <param name="SampledAtUtc">本次采样 UTC 时间戳</param>
public sealed record TidalGateSample(
    double CpuUtilizationPercent,
    double? MaxTemperatureCelsius,
    bool Inhibited,
    string? Reason,
    DateTimeOffset SampledAtUtc);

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
    /// 绕过常规摘要缓存直接实时采样宿主机负载与温度并刷新抑制状态机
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
    /// 在等待空闲窗口后执行可抢占任务, 运行期间若负载或温度超限则立即触发内部取消令牌抢占
    /// </summary>
    /// <param name="work">接受潮汐抢占取消令牌的工作委托</param>
    /// <param name="cancellationToken">外部取消令牌</param>
    /// <returns>正常完成时返回 true, 因宿主机负载或温度超限被潮汐抢占时返回 false</returns>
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
    /// 单调时钟读取委托 (返回当前时间点)
    /// </summary>
    private readonly Func<DateTimeOffset> _clock;

    /// <summary>
    /// 保护状态机与 /proc/stat 基线并发访问的互斥锁
    /// </summary>
    private readonly Lock _stateLock = new();

    /// <summary>
    /// 上一次直接读取 /proc/stat 得到的整机 jiffies 计数
    /// </summary>
    private (ulong Total, ulong Idle)? _previousCpuTicks;

    /// <summary>
    /// 当前是否处于抑制状态
    /// </summary>
    private bool _inhibited;

    /// <summary>
    /// 前台抢占持续到指定时刻, 进入统一冷却流程
    /// </summary>
    private DateTimeOffset _foregroundUntil;

    /// <summary>
    /// 前台操作到达时阻止新的后台微批
    /// </summary>
    public void PrioritizeForeground()
    {
        lock (_stateLock)
        {
            _foregroundUntil = _clock().AddMilliseconds(750);
        }
    }

    /// <summary>
    /// 最近一次超限或尚未回落到恢复阈值以下时的单调时间戳
    /// </summary>
    private DateTimeOffset? _lastHighLoadAt;

    /// <summary>
    /// 最近一次持续低于恢复阈值开始的冷却起点时间戳
    /// </summary>
    private DateTimeOffset? _cooldownStartedAt;

    /// <summary>
    /// 最近一次采样快照
    /// </summary>
    private TidalGateSample? _lastSample;

    /// <summary>
    /// 初始化面向宿主机真实 /proc/stat 与 /sys 传感器的潮汐执行门控
    /// </summary>
    /// <param name="options">可选门控配置</param>
    /// <param name="telemetryOverride">可选确定性遥测回调 (为空时直读 Linux 内核文件)</param>
    /// <param name="clock">可选单调时钟提供器</param>
    /// <param name="lowPower">节电状态采样回调</param>
    public TidalExecutionGate(
        TidalGateOptions? options = null,
        Func<(double CpuPercent, double? MaxTemperatureCelsius)>? telemetryOverride = null,
        Func<DateTimeOffset>? clock = null, Func<bool>? lowPower = null)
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
        _lowPower = lowPower ?? (() => telemetryOverride is null && PowerSaving());
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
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
                return _inhibited;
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
    /// 绕过常规摘要缓存直接实时采样宿主机负载与温度并刷新抑制状态机
    /// </summary>
    /// <returns>最新潮汐采样快照</returns>
    public TidalGateSample SampleNow()
    {
        var (cpuPercent, maxTemp) = _telemetryOverride is not null
            ? _telemetryOverride()
            : ReadDirectLinuxTelemetry();

        var lowPower = _lowPower();
        var sensorFault = !double.IsFinite(cpuPercent) || maxTemp.HasValue && !double.IsFinite(maxTemp.Value);
        var clampedCpu = sensorFault ? 100.0 : Math.Clamp(Math.Round(cpuPercent, 2), 0.0, 100.0);
        var now = _clock();

        lock (_stateLock)
        {
            var cpuHigh = clampedCpu > _options.CpuInhibitThresholdPercent;
            var tempHigh = maxTemp.HasValue && maxTemp.Value > _options.TemperatureInhibitCelsius;
            string? reason = null;

            if (cpuHigh || tempHigh || lowPower || now < _foregroundUntil)
            {
                _inhibited = true;
                _lastHighLoadAt = now;
                _cooldownStartedAt = null;
                reason = sensorFault ? "sensor_fault" : now < _foregroundUntil ? "foreground" :
                    lowPower ? "low_power" : cpuHigh ? "cpu_high" : "thermal_high";
            }
            else if (_inhibited)
            {
                var cpuRecovered = clampedCpu <= _options.CpuResumeThresholdPercent;
                var tempRecovered = !maxTemp.HasValue || maxTemp.Value <= _options.TemperatureResumeCelsius;

                if (cpuRecovered && tempRecovered)
                {
                    if (_cooldownStartedAt is null)
                    {
                        _cooldownStartedAt = now;
                    }

                    if (now - _cooldownStartedAt.Value >= _options.EffectiveCooldown)
                    {
                        _inhibited = false;
                        _cooldownStartedAt = null;
                        _lastHighLoadAt = null;
                        reason = null;
                    }
                    else
                    {
                        reason = "cooldown";
                    }
                }
                else
                {
                    _cooldownStartedAt = null;
                    _lastHighLoadAt = now;
                    reason = !cpuRecovered ? "cpu_high" : "thermal_high";
                }
            }

            var sample = new TidalGateSample(
                CpuUtilizationPercent: clampedCpu,
                MaxTemperatureCelsius: maxTemp.HasValue ? Math.Round(maxTemp.Value, 2) : null,
                Inhibited: _inhibited,
                Reason: reason,
                SampledAtUtc: now);
            _lastSample = sample;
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
    /// 在等待空闲窗口后执行可抢占任务, 运行期间若负载或温度超限则立即触发内部取消令牌抢占
    /// </summary>
    /// <param name="work">接受潮汐抢占取消令牌的工作委托</param>
    /// <param name="cancellationToken">外部取消令牌</param>
    /// <returns>正常完成时返回 true, 因宿主机负载或温度超限被潮汐抢占时返回 false</returns>
    public async Task<bool> RunPreemptibleAsync(
        Func<CancellationToken, Task> work,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        await WaitForIdleWindowAsync(cancellationToken).ConfigureAwait(false);

        using var preemptCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var stopMonitorCts = new CancellationTokenSource();
        var preempted = 0;

        var monitorTask = Task.Run(async () =>
        {
            var interval = _options.EffectivePollInterval > TimeSpan.Zero
                ? _options.EffectivePollInterval
                : TimeSpan.FromMilliseconds(20);
            try
            {
                while (!stopMonitorCts.Token.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                {
                    await Task.Delay(interval, stopMonitorCts.Token).ConfigureAwait(false);
                    var sample = SampleNow();
                    if (sample.Inhibited)
                    {
                        Interlocked.Exchange(ref preempted, 1);
                        await preemptCts.CancelAsync().ConfigureAwait(false);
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
            await work(preemptCts.Token).ConfigureAwait(false);
            return Volatile.Read(ref preempted) == 0;
        }
        catch (OperationCanceledException) when (Volatile.Read(ref preempted) == 1 && !cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        finally
        {
            await stopMonitorCts.CancelAsync().ConfigureAwait(false);
            await monitorTask.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>
    /// 直接从 /proc/stat 与 sysfs 传感器采集最新整机 CPU 使用率与最高摄氏温度
    /// </summary>
    /// <returns>CPU 百分比与可选最高温度元组</returns>
    private (double CpuPercent, double? MaxTemperatureCelsius) ReadDirectLinuxTelemetry()
    {
        var cpuPercent = ReadFastProcStatCpuPercent();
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

        return (cpuPercent, maxTemp);
    }

    /// <summary>
    /// 直接解析 /proc/stat 首行并计算与前次基线的即时 CPU 使用率差分
    /// </summary>
    /// <returns>整机 CPU 使用率百分比</returns>
    private double ReadFastProcStatCpuPercent()
    {
        if (!TryReadProcStatTotals(_options.ProcStatPath, out var current))
        {
            return double.NaN;
        }

        (ulong Total, ulong Idle)? previous;
        lock (_stateLock)
        {
            previous = _previousCpuTicks;
            _previousCpuTicks = current;
        }

        if (previous is null)
        {
            var waitMs = (int)Math.Clamp(_options.EffectiveColdStartSampleWindow.TotalMilliseconds, 5, 250);
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < waitMs)
            {
                Thread.Sleep(Math.Min(10, waitMs));
            }

            if (!TryReadProcStatTotals(_options.ProcStatPath, out var second))
            {
                return double.NaN;
            }

            lock (_stateLock)
            {
                _previousCpuTicks = second;
            }

            return ComputeUtilization(current, second);
        }

        return ComputeUtilization(previous.Value, current);
    }

    /// <summary>
    /// 计算两次 /proc/stat 总 jiffies 与空闲 jiffies 快照间的 CPU 使用率百分比
    /// </summary>
    /// <param name="prev">前一次快照</param>
    /// <param name="curr">当前快照</param>
    /// <returns>0 到 100 之间的 CPU 使用率百分比</returns>
    internal static double ComputeUtilization((ulong Total, ulong Idle) prev, (ulong Total, ulong Idle) curr)
    {
        if (curr.Total <= prev.Total)
        {
            return 0.0;
        }

        var deltaTotal = curr.Total - prev.Total;
        var deltaIdle = curr.Idle >= prev.Idle ? curr.Idle - prev.Idle : 0UL;
        if (deltaIdle >= deltaTotal)
        {
            return 0.0;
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
            for (var i = 1; i < parts.Length; i++)
            {
                if (!ulong.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out var val))
                {
                    break;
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
