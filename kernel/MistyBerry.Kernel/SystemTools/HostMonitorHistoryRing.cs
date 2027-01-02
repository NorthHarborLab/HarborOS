using MistyBerry.HostBridge;
using MistyBerry.Kernel.Contracts;

namespace MistyBerry.Kernel.SystemTools;

/// <summary>
/// 以固定 1 秒周期后台采集轻量宿主机硬件指标并在纯内存中维护有界环形历史缓冲区, 严禁写入 SQLite
/// </summary>
internal sealed class HostMonitorHistoryRing : IHostedService, IDisposable
{
    /// <summary>
    /// 后台轻量硬件采样固定周期毫秒数
    /// </summary>
    internal const int SampleIntervalMs = 1000;

    /// <summary>
    /// 内存环形缓冲区最大保留秒数, 足够覆盖 60 秒主窗口和长时间切页回填
    /// </summary>
    internal const int MaxCapacityPoints = 300;

    /// <summary>
    /// 单次后台轻量硬件采样请求模板, 跳过进程扫描并保留温度与显卡传感器读数
    /// </summary>
    private static readonly HostMonitorSnapshotQuery HardwareHistoryQuery = new(
        Limit: 1,
        SummaryOnly: true,
        Streaming: false,
        IncludeSensors: true);

    /// <summary>
    /// 专供后台 1Hz 环形历史采样的独立资源采样器, 避免干扰实时 SSE 推送的差分基线
    /// </summary>
    private readonly HostResourceMonitor hardwareMonitor;

    /// <summary>
    /// 日志记录器
    /// </summary>
    private readonly ILogger<HostMonitorHistoryRing> logger;

    /// <summary>
    /// 保护环形缓冲区读写的互斥锁
    /// </summary>
    private readonly Lock ringLock = new();

    /// <summary>
    /// 定长循环数组保存最近 300 秒硬件采样点
    /// </summary>
    private readonly HostMonitorHistoryPointDto?[] ring = new HostMonitorHistoryPointDto?[MaxCapacityPoints];

    /// <summary>
    /// 下一个写入槽位索引
    /// </summary>
    private int writeIndex;

    /// <summary>
    /// 当前已存储的有效采样点数量
    /// </summary>
    private int count;

    /// <summary>
    /// 最近写入采样点的 UTC Unix 毫秒时间戳, 用于拒绝时钟回拨乱序点
    /// </summary>
    private long lastTimestampMs;

    /// <summary>
    /// 控制后台采样循环退出的取消令牌源
    /// </summary>
    private CancellationTokenSource? loopCts;

    /// <summary>
    /// 当前运行中的后台 1Hz 采样任务
    /// </summary>
    private Task? loopTask;

    /// <summary>
    /// 防止重复释放的状态位
    /// </summary>
    private int disposed;

    /// <summary>
    /// 初始化纯内存宿主机硬件历史环形采样服务
    /// </summary>
    /// <param name="logger">日志记录器</param>
    /// <param name="hardwareMonitor">可选自定义硬件采样器实例, 测试可注入隔离目录</param>
    internal HostMonitorHistoryRing(
        ILogger<HostMonitorHistoryRing> logger,
        HostResourceMonitor? hardwareMonitor = null)
    {
        this.logger = logger;
        this.hardwareMonitor = hardwareMonitor ?? new HostResourceMonitor();
    }

    /// <summary>
    /// 启动固定 1 秒周期的后台轻量硬件历史采样循环
    /// </summary>
    /// <param name="cancellationToken">宿主启动取消令牌</param>
    /// <returns>已完成启动任务</returns>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref disposed) != 0)
        {
            return Task.CompletedTask;
        }

        loopCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = loopCts.Token;
        loopTask = Task.Run(() => RunSamplingLoopAsync(token), CancellationToken.None);
        return Task.CompletedTask;
    }

    /// <summary>
    /// 停止后台采样循环并等待在途采样退出
    /// </summary>
    /// <param name="cancellationToken">宿主停止取消令牌</param>
    /// <returns>异步停止任务</returns>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        var cts = loopCts;
        var task = loopTask;
        if (cts is not null)
        {
            try
            {
                await cts.CancelAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
            }
        }

        if (task is not null)
        {
            try
            {
                await task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    /// <summary>
    /// 按请求时间窗返回内存中升序排列的硬件历史采样序列
    /// </summary>
    /// <param name="seconds">请求回溯秒数, 裁剪至 10 至 300 秒范围, 默认 70 秒</param>
    /// <returns>包含服务端当前时钟与采样点列表的历史响应</returns>
    internal HostMonitorHistoryResponseDto GetHistory(int? seconds = null)
    {
        var clampedSeconds = Math.Clamp(seconds ?? 70, 10, MaxCapacityPoints);
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var cutoffMs = nowMs - (clampedSeconds * 1000L);
        var points = new List<HostMonitorHistoryPointDto>(Math.Min(clampedSeconds + 4, MaxCapacityPoints));

        lock (ringLock)
        {
            if (count > 0)
            {
                var startIndex = (writeIndex - count + MaxCapacityPoints) % MaxCapacityPoints;
                for (var i = 0; i < count; i++)
                {
                    var item = ring[(startIndex + i) % MaxCapacityPoints];
                    if (item is not null && item.AtMs >= cutoffMs && item.AtMs <= nowMs + 5000L)
                    {
                        points.Add(item);
                    }
                }
            }
        }

        return new HostMonitorHistoryResponseDto(
            NowMs: nowMs,
            IntervalMs: SampleIntervalMs,
            CapacitySeconds: MaxCapacityPoints,
            Points: points.ToArray());
    }

    /// <summary>
    /// 立即采集单帧轻量硬件指标并写入环形缓冲区, 供后台循环与单元测试调用
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>采集并记录完成的采样点, 取消或失败时返回空值</returns>
    internal async Task<HostMonitorHistoryPointDto?> SampleOnceAsync(CancellationToken ct)
    {
        var snapshot = await hardwareMonitor
            .GetSnapshotAsync(HardwareHistoryQuery, hostAgentConnected: false, ct)
            .ConfigureAwait(false);
        var point = ProjectPoint(snapshot);
        AppendPoint(point);
        return point;
    }

    /// <summary>
    /// 将单条历史采样点追加到环形数组并维持单调递增时间序
    /// </summary>
    /// <param name="point">已完成投影的硬件采样点</param>
    internal void AppendPoint(HostMonitorHistoryPointDto point)
    {
        lock (ringLock)
        {
            if (point.AtMs < lastTimestampMs)
            {
                // 系统校时大幅回拨时重置环形缓冲, 避免未来点冻结时间窗
                if (lastTimestampMs - point.AtMs > 5000L)
                {
                    Array.Clear(ring);
                    writeIndex = 0;
                    count = 0;
                    lastTimestampMs = 0;
                }
                else
                {
                    return;
                }
            }

            if (count > 0 && point.AtMs == lastTimestampMs)
            {
                var prevIndex = (writeIndex - 1 + MaxCapacityPoints) % MaxCapacityPoints;
                ring[prevIndex] = point;
                return;
            }

            ring[writeIndex] = point;
            writeIndex = (writeIndex + 1) % MaxCapacityPoints;
            if (count < MaxCapacityPoints)
            {
                count++;
            }

            lastTimestampMs = point.AtMs;
        }
    }

    /// <summary>
    /// 将宿主机完整快照精简投影为轻量历史点, 不携带进程与用户信息以控制内存占用
    /// </summary>
    /// <param name="snapshot">原始宿主机硬件快照</param>
    /// <returns>精简历史采样点</returns>
    private static HostMonitorHistoryPointDto ProjectPoint(HostResourceSnapshot snapshot)
    {
        var parsedAt = DateTimeOffset.TryParse(snapshot.SampledAtUtc, out var dto)
            ? dto.ToUnixTimeMilliseconds()
            : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        var cpuCores = new double[snapshot.Cpu.Cores.Count];
        for (var i = 0; i < snapshot.Cpu.Cores.Count; i++)
        {
            cpuCores[i] = snapshot.Cpu.Cores[i].UtilizationPercent;
        }

        var disks = new HostMonitorDiskHistoryPointDto[snapshot.Disks.Count];
        for (var i = 0; i < snapshot.Disks.Count; i++)
        {
            var disk = snapshot.Disks[i];
            disks[i] = new HostMonitorDiskHistoryPointDto(
                disk.Name,
                disk.ReadBytesPerSec,
                disk.WriteBytesPerSec,
                disk.ActivePercent);
        }

        var networks = new HostMonitorNetworkHistoryPointDto[snapshot.Networks.Count];
        for (var i = 0; i < snapshot.Networks.Count; i++)
        {
            var net = snapshot.Networks[i];
            networks[i] = new HostMonitorNetworkHistoryPointDto(
                net.Name,
                net.RxBytesPerSec,
                net.TxBytesPerSec);
        }

        var rawTemps = snapshot.Sensors?.Temperatures ?? [];
        var temperatures = new HostMonitorTemperatureHistoryPointDto[rawTemps.Length];
        for (var i = 0; i < rawTemps.Length; i++)
        {
            temperatures[i] = new HostMonitorTemperatureHistoryPointDto(
                rawTemps[i].Id,
                rawTemps[i].Celsius);
        }

        var rawGpus = snapshot.Sensors?.Gpus ?? [];
        var gpus = new HostMonitorGpuHistoryPointDto[rawGpus.Length];
        for (var i = 0; i < rawGpus.Length; i++)
        {
            gpus[i] = new HostMonitorGpuHistoryPointDto(
                rawGpus[i].Id,
                rawGpus[i].UtilizationPercent,
                rawGpus[i].TemperatureCelsius);
        }

        return new HostMonitorHistoryPointDto(
            AtMs: parsedAt,
            CpuPercent: snapshot.Cpu.UtilizationPercent,
            CpuCores: cpuCores,
            MemoryPercent: snapshot.Memory.UtilizationPercent,
            MemoryUsedBytes: snapshot.Memory.UsedBytes,
            Disks: disks,
            Networks: networks,
            Temperatures: temperatures,
            Gpus: gpus);
    }

    /// <summary>
    /// 后台按固定 1 秒周期持续采集硬件快照并写入内存环形缓冲区
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>后台循环任务</returns>
    private async Task RunSamplingLoopAsync(CancellationToken ct)
    {
        try
        {
            await SampleOnceAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Initial host monitor history sample skipped");
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(SampleIntervalMs));
        try
        {
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                try
                {
                    await SampleOnceAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogDebug(ex, "Host monitor history sample tick skipped");
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }

    /// <summary>
    /// 释放后台采样循环取消令牌资源
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        if (loopCts is not null)
        {
            try
            {
                loopCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            loopCts.Dispose();
            loopCts = null;
        }
    }
}
