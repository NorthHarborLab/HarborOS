using System.Diagnostics;
using System.Globalization;

namespace MistyBerry.HostBridge;

/// <summary>
/// 维护宿主机 systemd 服务单元累计 CPU 纳秒与高精度单调时钟基线以差分计算实时 CPU 使用率百分比
/// </summary>
public sealed class SystemdCpuSampler
{
    /// <summary>
    /// 无需触发二次轻量采样的最小滑动窗口纳秒阈值常量 150 毫秒
    /// </summary>
    public const long MinimumSlidingWindowNanoseconds = 150_000_000L;

    /// <summary>
    /// 冷启动或高频连刷时执行二次轻量采样的等待毫秒数常量
    /// </summary>
    public const int WarmupSampleDelayMilliseconds = 120;

    /// <summary>
    /// 保护采样点字典并发读写的互斥锁对象
    /// </summary>
    private readonly object _sync = new();

    /// <summary>
    /// 按服务单元名称索引的最近一次 CPU 采样基线字典
    /// </summary>
    private readonly Dictionary<string, CpuSamplePoint> _samples = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 高精度时钟滴答读取委托
    /// </summary>
    private readonly Func<long> _timestampProvider;

    /// <summary>
    /// 每秒高精度时钟滴答频率
    /// </summary>
    private readonly long _tickFrequency;

    /// <summary>
    /// 使用系统 Stopwatch 高精度单调时钟初始化 systemd CPU 差分采样器实例
    /// </summary>
    public SystemdCpuSampler()
        : this(Stopwatch.GetTimestamp, Stopwatch.Frequency)
    {
    }

    /// <summary>
    /// 使用自定义单调时钟源与频率初始化 systemd CPU 差分采样器实例以便确定性单元测试
    /// </summary>
    /// <param name="timestampProvider">单调时钟滴答读取委托</param>
    /// <param name="tickFrequency">每秒时钟滴答频率</param>
    public SystemdCpuSampler(Func<long> timestampProvider, long tickFrequency)
    {
        ArgumentNullException.ThrowIfNull(timestampProvider);
        if (tickFrequency <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(tickFrequency), "Tick frequency must be positive");
        }

        _timestampProvider = timestampProvider;
        _tickFrequency = tickFrequency;
    }

    /// <summary>
    /// 获取当前高精度单调时钟滴答值
    /// </summary>
    /// <returns>当前时钟滴答计数</returns>
    public long GetTimestamp() => _timestampProvider();

    /// <summary>
    /// 识别首轮批量采样中因冷启动, 主进程重启或距上次采样不足 150 毫秒而需要二次采样的活动单元并预种基线
    /// </summary>
    /// <param name="candidates">首轮批量采集的服务单元快照集合</param>
    /// <param name="firstPassTimestamp">首轮采集完成时的单调时钟滴答值</param>
    /// <returns>需要执行二次轻量采样的活动服务单元名称列表</returns>
    public IReadOnlyList<string> PrepareFirstPassAndCollectWarmupUnits(
        IEnumerable<SystemdCpuSampleInput> candidates,
        long firstPassTimestamp)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        var warmupUnits = new List<string>();

        lock (_sync)
        {
            foreach (var item in candidates)
            {
                if (!item.IsActive || !item.CpuUsageNanoseconds.HasValue)
                {
                    continue;
                }

                var cpuNs = item.CpuUsageNanoseconds.Value;
                if (!_samples.TryGetValue(item.UnitName, out var previous)
                    || previous.MainPid != item.MainPid
                    || cpuNs < previous.CpuUsageNanoseconds)
                {
                    _samples[item.UnitName] = new CpuSamplePoint(cpuNs, firstPassTimestamp, item.MainPid, null);
                    warmupUnits.Add(item.UnitName);
                    continue;
                }

                var elapsedNs = ComputeElapsedNanoseconds(previous.StopwatchTimestamp, firstPassTimestamp);
                if (elapsedNs < MinimumSlidingWindowNanoseconds)
                {
                    warmupUnits.Add(item.UnitName);
                }
            }
        }

        return warmupUnits;
    }

    /// <summary>
    /// 记录指定服务单元的最新累计 CPU 纳秒数并按滑动时间窗差分计算保留两位小数的实时 CPU 百分比
    /// </summary>
    /// <param name="unitName">完整服务单元名称</param>
    /// <param name="cpuUsageNanoseconds">最新读取的累计 CPU 纳秒数</param>
    /// <param name="mainPid">当前主进程 PID</param>
    /// <param name="isActive">服务当前是否处于活动状态</param>
    /// <param name="sampleTimestamp">本次采样的单调时钟滴答值</param>
    /// <returns>计算得到的实时 CPU 百分比, 无可用计数器或尚无差分窗口时返回 null</returns>
    public double? RecordAndComputePercent(
        string unitName,
        long? cpuUsageNanoseconds,
        int mainPid,
        bool isActive,
        long sampleTimestamp)
    {
        if (string.IsNullOrWhiteSpace(unitName) || !cpuUsageNanoseconds.HasValue)
        {
            return null;
        }

        var cpuNs = cpuUsageNanoseconds.Value;
        lock (_sync)
        {
            if (!isActive)
            {
                _samples[unitName] = new CpuSamplePoint(cpuNs, sampleTimestamp, mainPid, 0.0);
                return 0.0;
            }

            if (_samples.TryGetValue(unitName, out var previous)
                && previous.MainPid == mainPid
                && cpuNs >= previous.CpuUsageNanoseconds)
            {
                var wallNs = ComputeElapsedNanoseconds(previous.StopwatchTimestamp, sampleTimestamp);
                if (wallNs > 0)
                {
                    var deltaCpuNs = cpuNs - previous.CpuUsageNanoseconds;
                    var rawPercent = (double)deltaCpuNs / wallNs * 100.0;
                    var rounded = Math.Round(Math.Max(0.0, rawPercent), 2, MidpointRounding.AwayFromZero);
                    _samples[unitName] = new CpuSamplePoint(cpuNs, sampleTimestamp, mainPid, rounded);
                    return rounded;
                }

                return previous.LastComputedPercent;
            }

            _samples[unitName] = new CpuSamplePoint(cpuNs, sampleTimestamp, mainPid, null);
            return null;
        }
    }

    /// <summary>
    /// 尝试直接从 Linux cgroup v2 文件系统快速读取系统切片服务单元的累计 CPU 纳秒数
    /// </summary>
    /// <param name="unitName">目标服务单元名称</param>
    /// <returns>读取成功时返回累计 CPU 纳秒数, 不可读或不存在时返回 null</returns>
    public static long? TryReadCgroupCpuUsageNanoseconds(string unitName)
    {
        if (!OperatingSystem.IsLinux() || !HostSystemdInspector.IsValidUnitName(unitName))
        {
            return null;
        }

        var cpuStatPath = Path.Combine("/sys/fs/cgroup/system.slice", unitName.Trim(), "cpu.stat");
        if (!File.Exists(cpuStatPath))
        {
            return null;
        }

        try
        {
            foreach (var line in File.ReadLines(cpuStatPath))
            {
                if (!line.StartsWith("usage_usec ", StringComparison.Ordinal))
                {
                    continue;
                }

                var rawValue = line["usage_usec ".Length..].Trim();
                if (ulong.TryParse(
                        rawValue,
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out var usageMicros)
                    && usageMicros <= (ulong)(long.MaxValue / 1000L))
                {
                    return (long)(usageMicros * 1000UL);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        return null;
    }

    /// <summary>
    /// 将两次单调时钟滴答差转换为纳秒数
    /// </summary>
    /// <param name="startTimestamp">起始时钟滴答值</param>
    /// <param name="endTimestamp">结束时钟滴答值</param>
    /// <returns>非负经过纳秒数</returns>
    private long ComputeElapsedNanoseconds(long startTimestamp, long endTimestamp)
    {
        var deltaTicks = endTimestamp - startTimestamp;
        if (deltaTicks <= 0)
        {
            return 0;
        }

        var nanoseconds = (double)deltaTicks * 1_000_000_000.0 / _tickFrequency;
        if (nanoseconds >= long.MaxValue)
        {
            return long.MaxValue;
        }

        return (long)nanoseconds;
    }

    /// <summary>
    /// 表示单个 systemd 服务单元最近一次采样的内存状态记录
    /// </summary>
    /// <param name="CpuUsageNanoseconds">上次采样的累计 CPU 纳秒数</param>
    /// <param name="StopwatchTimestamp">上次采样的单调时钟滴答值</param>
    /// <param name="MainPid">上次采样时的服务主进程 PID</param>
    /// <param name="LastComputedPercent">上次差分计算得到的 CPU 百分比</param>
    private readonly record struct CpuSamplePoint(
        long CpuUsageNanoseconds,
        long StopwatchTimestamp,
        int MainPid,
        double? LastComputedPercent);
}

/// <summary>
/// 表示提交给 SystemdCpuSampler 判定首轮差分窗口的服务单元轻量输入快照
/// </summary>
/// <param name="UnitName">完整服务单元名称</param>
/// <param name="IsActive">单元是否处于活动运行或重载态</param>
/// <param name="MainPid">当前主进程 PID</param>
/// <param name="CpuUsageNanoseconds">首轮读取的累计 CPU 纳秒数</param>
public readonly record struct SystemdCpuSampleInput(
    string UnitName,
    bool IsActive,
    int MainPid,
    long? CpuUsageNanoseconds);
