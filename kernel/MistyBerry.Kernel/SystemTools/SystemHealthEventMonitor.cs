using MistyBerry.HostBridge;
using MistyBerry.Kernel.Packages;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.SystemTools;

/// <summary>
/// 主动巡检宿主机压力, 存储容量/SMART 告警与未决治理状态并按滞回阶梯发布脱敏 os.* 事件
/// </summary>
public sealed class SystemHealthEventMonitor : BackgroundService
{
    /// <summary>
    /// 主动巡检周期 (避免高频写库)
    /// </summary>
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(15);

    /// <summary>
    /// 共享潮汐资源门控实例
    /// </summary>
    private readonly ITidalExecutionGate tidalGate;

    /// <summary>
    /// 核心数据库 (查询未决治理操作)
    /// </summary>
    private readonly SqliteDatabase coreDb;

    /// <summary>
    /// 运维数据库 (查询磁盘告警状态)
    /// </summary>
    private readonly SqliteDatabase opsDb;

    /// <summary>
    /// AI 数据库 (查询未核销预占调用)
    /// </summary>
    private readonly SqliteDatabase aiDb;

    /// <summary>
    /// 内核事件总线实例
    /// </summary>
    private readonly KernelEventBus eventBus;

    /// <summary>
    /// 监控服务日志记录器
    /// </summary>
    private readonly ILogger<SystemHealthEventMonitor> logger;

    /// <summary>
    /// 串行化主动巡检状态更新
    /// </summary>
    private readonly SemaphoreSlim gate = new(1, 1);

    /// <summary>
    /// 上一次发布的资源压力状态类别
    /// </summary>
    private string? lastPressureState;

    /// <summary>
    /// 上一次发布的活跃磁盘告警总数
    /// </summary>
    private long lastDiskAlertCount = -1;

    /// <summary>
    /// 上一次发布的根分区容量告警等级 (normal, warning, critical)
    /// </summary>
    private string lastDiskSpaceLevel = "normal";

    /// <summary>
    /// 上一次发布的滞留未决治理项与未核销账单总数
    /// </summary>
    private long lastGovernanceUnresolved = -1;

    /// <summary>
    /// 使用内核共享服务构造主动健康事件发射器
    /// </summary>
    /// <param name="tidalGate">资源调度门控</param>
    /// <param name="coreDb">核心数据库</param>
    /// <param name="opsDb">运维数据库</param>
    /// <param name="aiDb">AI 数据库</param>
    /// <param name="eventBus">持久化事件总线</param>
    /// <param name="logger">日志记录器</param>
    internal SystemHealthEventMonitor(
        ITidalExecutionGate tidalGate,
        SqliteDatabase coreDb,
        [FromKeyedServices("Ops")] SqliteDatabase opsDb,
        [FromKeyedServices("Ai")] SqliteDatabase aiDb,
        KernelEventBus eventBus,
        ILogger<SystemHealthEventMonitor> logger)
    {
        this.tidalGate = tidalGate;
        this.coreDb = coreDb;
        this.opsDb = opsDb;
        this.aiDb = aiDb;
        this.eventBus = eventBus;
        this.logger = logger;
    }

    /// <summary>
    /// 在宿主运行期间定期评估并按阶梯发布脱敏健康状态事件
    /// </summary>
    /// <param name="stoppingToken">宿主停机取消令牌</param>
    /// <returns>后台循环任务</returns>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(CheckInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    await EvaluateOnceAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogDebug(ex, "System health event monitor evaluation skipped");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 宿主停机正常退出
        }
    }

    /// <summary>
    /// 执行单次滞回评估, 状态发生有效阶梯切换时向总线发布对应 os.* 事件
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <param name="diskUsedPercentOverride">可选测试注入的分区使用率百分比</param>
    /// <returns>本次新发布的事件数量</returns>
    internal async Task<int> EvaluateOnceAsync(CancellationToken ct = default, double? diskUsedPercentOverride = null)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var emitted = 0;

            var sample = tidalGate.SampleNow();
            var pressureState = sample.Inhibited ? (sample.Reason ?? "preempted") : "running";
            if (!string.Equals(pressureState, lastPressureState, StringComparison.Ordinal))
            {
                if (lastPressureState is not null || sample.Inhibited)
                {
                    var paused = sample.Inhibited ? "true" : "false";
                    await eventBus.PublishInternalAsync(
                        "kernel",
                        "os.resources.pressure",
                        $$"""{"paused":{{paused}},"reason":"{{pressureState}}"}""",
                        accountId: 0,
                        ct: ct).ConfigureAwait(false);
                    emitted++;
                }

                lastPressureState = pressureState;
            }

            var diskAlerts = await opsDb.QueryScalarInt64Async(
                "SELECT count(*) FROM disk_alert_states WHERE is_active = 1;",
                cancellationToken: ct).ConfigureAwait(false);
            var usedPercent = diskUsedPercentOverride ?? ReadRootDiskUsedPercent();
            var spaceLevel = ComputeSpaceLevel(lastDiskSpaceLevel, usedPercent);
            if (diskAlerts != lastDiskAlertCount || !string.Equals(spaceLevel, lastDiskSpaceLevel, StringComparison.Ordinal))
            {
                var changed = lastDiskAlertCount >= 0 || diskAlerts > 0 || spaceLevel != "normal";
                if (changed)
                {
                    var level = diskAlerts > 0 || spaceLevel == "critical"
                        ? "critical"
                        : spaceLevel == "warning" ? "warning" : "normal";
                    await eventBus.PublishInternalAsync(
                        "kernel",
                        "os.health.storage",
                        $$"""{"level":"{{level}}","smartAlerts":{{diskAlerts}},"capacityBand":"{{spaceLevel}}"}""",
                        accountId: 0,
                        ct: ct).ConfigureAwait(false);
                    emitted++;
                }

                lastDiskAlertCount = diskAlerts;
                lastDiskSpaceLevel = spaceLevel;
            }

            var unresolvedOps = await coreDb.QueryScalarInt64Async(
                "SELECT count(*) FROM governance_consent_tickets WHERE status IN ('unknown', 'compensation_failed', 'manual');",
                cancellationToken: ct).ConfigureAwait(false);
            var unconfirmedAi = await aiDb.QueryScalarInt64Async(
                "SELECT count(*) FROM ai_invocations WHERE status = 'unconfirmed';",
                cancellationToken: ct).ConfigureAwait(false);
            var totalGov = unresolvedOps + unconfirmedAi;
            if (totalGov != lastGovernanceUnresolved)
            {
                if (lastGovernanceUnresolved >= 0 || totalGov > 0)
                {
                    await eventBus.PublishInternalAsync(
                        "kernel",
                        "os.health.governance",
                        $$"""{"unresolvedOperations":{{unresolvedOps}},"unconfirmedAi":{{unconfirmedAi}}}""",
                        accountId: 0,
                        ct: ct).ConfigureAwait(false);
                    emitted++;
                }

                lastGovernanceUnresolved = totalGov;
            }

            return emitted;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// 按迟滞边界判定磁盘容量阶梯 (进入 85%/95%, 降至 80% 以下恢复)
    /// </summary>
    /// <param name="previous">上一次状态等级</param>
    /// <param name="usedPercent">当前已用百分比</param>
    /// <returns>新的容量告警等级</returns>
    private static string ComputeSpaceLevel(string previous, double usedPercent)
    {
        if (usedPercent >= 95.0)
        {
            return "critical";
        }

        if (usedPercent >= 85.0)
        {
            return "warning";
        }

        if (previous != "normal" && usedPercent >= 80.0)
        {
            return previous == "critical" ? "warning" : previous;
        }

        return "normal";
    }

    /// <summary>
    /// 读取根挂载分区已用空间百分比, 失败时返回零以避免误报警
    /// </summary>
    /// <returns>0 到 100 之间的已用百分比</returns>
    private static double ReadRootDiskUsedPercent()
    {
        try
        {
            var root = new DriveInfo("/");
            if (!root.IsReady || root.TotalSize <= 0)
            {
                return 0.0;
            }

            var used = root.TotalSize - root.AvailableFreeSpace;
            return Math.Clamp((double)used / root.TotalSize * 100.0, 0.0, 100.0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0.0;
        }
    }
}
