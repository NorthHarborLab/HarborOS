using Cronos;
using MistyBerry.AppSdk;

namespace MistyBerry.Backup.Server;

/// <summary>
/// 管理方案修订, 手动执行与进程运行期间的定时触发
/// </summary>
/// <param name="store">私有仓库</param>
/// <param name="archives">归档服务</param>
/// <param name="sdk">系统能力客户端抽象</param>
/// <param name="gate">归档写入互斥量</param>
/// <param name="logger">诊断日志</param>
internal sealed class Plans(
    BackupStore store,
    Archives archives,
    IMistyBerryKernelSdkClient sdk,
    SemaphoreSlim gate,
    ILogger<Plans> logger) : BackgroundService
{
    /// <summary>
    /// 计算下次调度时刻, 支持五段和六段表达式
    /// </summary>
    /// <param name="plan">方案配置</param>
    /// <param name="now">调度基准时间</param>
    /// <returns>下次运行时间或空值</returns>
    private static DateTimeOffset? Next(Plan plan, DateTimeOffset now)
    {
        if (!plan.ScheduleEnabled)
        {
            return null;
        }
        var zone = TimeZoneInfo.FindSystemTimeZoneById(plan.TimeZoneId);
        DateTimeOffset? next;
        if (plan.ScheduleKind == "interval")
        {
            next = now.AddSeconds(plan.IntervalSeconds ?? plan.IntervalMinutes * 60);
        }
        else
        {
            var expression = plan.CronExpression ?? "";
            var format = expression.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length == 6
                ? CronFormat.IncludeSeconds : CronFormat.Standard;
            if (!CronExpression.TryParse(expression, format, out var cron))
            {
                throw new ArgumentException();
            }
            next = cron.GetNextOccurrence(now, zone);
        }
        return plan.Enabled ? next : null;
    }

    /// <summary>
    /// 只把数据源配置转换成备份参数
    /// </summary>
    /// <param name="plan">持久化的备份方案</param>
    /// <returns>不包含口令的归档请求</returns>
    private static BackupInput Input(Plan plan) => new(plan.Name, plan.IncludeDatabases, plan.SelectedDatabases,
        plan.CustomPaths, plan.ExcludePatterns, plan.SymlinkPolicy, plan.EncryptionMode,
        DestinationKind: plan.DestinationKind, RetentionKeepLatest: plan.RetentionKeepLatest);

    /// <summary>
    /// 校验新方案或基于当前版本更新配置, 保留服务端运行历史
    /// </summary>
    /// <param name="id">更新时提供的方案标识</param>
    /// <param name="input">用户提交的配置</param>
    /// <param name="actor">操作账号</param>
    /// <returns>最新方案</returns>
    internal Plan Save(string? id, Plan input, string actor)
    {
        var old = id == null ? null : store.GetPlan(id);
        if (old != null && input.Version.HasValue && input.Version != old.Version)
        {
            throw new BadHttpRequestException("plan_conflict", 409);
        }
        if (string.IsNullOrWhiteSpace(input.Name) || input.ScheduleKind is not ("interval" or "cron") ||
            input.IntervalMinutes is < 1 or > 525600 || input.IntervalSeconds is < 1 or > 31536000 ||
            input.CooldownSeconds is < 0 or > 604800 || input.GuardMinFreeSpaceMiB is < 1 ||
            input.GuardMaxCpuPercent != null || input.DeviceTriggerEnabled || input.GuardRequireDeviceOnline ||
            input.PathChangeTriggerEnabled || input.EncryptionMode is not ("host-key" or "password" or "none") ||
            (input.EncryptionMode == "password" && string.IsNullOrWhiteSpace(input.PasswordSecretReference)))
        {
            throw new ArgumentException();
        }
        var now = DateTimeOffset.UtcNow;
        var plan = input with
        {
            Id = id ?? Guid.NewGuid().ToString("N"), Name = input.Name.Trim(),
            Version = (old?.Version ?? 0) + 1, CreatedBy = old?.CreatedBy ?? actor,
            CreatedAt = old?.CreatedAt ?? now, UpdatedAt = now,
            SelectedDatabases = input.SelectedDatabases ?? [], CustomPaths = input.ExtraPaths ?? input.CustomPaths ?? [],
            ExcludePatterns = input.ExcludePatterns ?? [], ExtraPaths = null,
            RetentionKeepLatest = input.RetentionCount ?? input.RetentionKeepLatest, RetentionCount = null,
            IntervalMinutes = input.IntervalSeconds is int seconds ? (seconds + 59) / 60 : input.IntervalMinutes,
            EncryptionMode = input.EncryptionMode == "none" ? "host-key" : input.EncryptionMode,
            PasswordSecretReference = input.EncryptionMode == "password" ? input.PasswordSecretReference : null,
            LastTriggeredAt = old?.LastTriggeredAt, LastSucceededAt = old?.LastSucceededAt,
            LastStatus = old?.LastStatus ?? "idle", LastErrorMessage = old?.LastErrorMessage,
            RunCount = old?.RunCount ?? 0, LastPackageId = old?.LastPackageId
        };
        if (!plan.IncludeDatabases && plan.CustomPaths.Length == 0)
        {
            throw new ArgumentException();
        }
        archives.Validate(Input(plan));
        plan = plan with { NextRunAt = Next(plan, now) };
        store.Save(plan);
        return plan;
    }

    /// <summary>
    /// 执行方案并更新状态, 口令仅在执行时从密钥库读取
    /// </summary>
    /// <param name="plan">待执行方案</param>
    /// <param name="actor">执行账号</param>
    /// <param name="scheduled">是否定时触发</param>
    /// <param name="ct">取消信号</param>
    /// <returns>新备份记录</returns>
    internal async Task<BackupItem> RunAsync(Plan plan, string actor, bool scheduled, CancellationToken ct)
    {
        var started = DateTimeOffset.UtcNow;
        BackupItem? item = null;
        try
        {
            if (plan.GuardMinFreeSpaceMiB is long minimum &&
                new DriveInfo(archives.Root).AvailableFreeSpace / 1048576 < minimum)
            {
                throw new BadHttpRequestException("insufficient_space", 507);
            }
            var input = Input(plan);
            if (plan.EncryptionMode == "password")
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                var secret = await sdk.GetSecretAsync(plan.PasswordSecretReference!, timeout.Token);
                input = input with { Password = secret.Plaintext };
            }
            item = await archives.CreateAsync(input, actor, ct, plan.Id, scheduled ? "scheduled" : "manual");
            return item;
        }
        finally
        {
            var now = DateTimeOffset.UtcNow;
            var earliest = started.AddSeconds(plan.CooldownSeconds);
            var next = Next(plan, now);
            store.Save(plan with
            {
                UpdatedAt = now, LastTriggeredAt = started, RunCount = plan.RunCount + 1,
                LastStatus = item == null ? "failed" : "succeeded",
                LastErrorMessage = item == null ? "backup_failed" : null,
                LastSucceededAt = item == null ? plan.LastSucceededAt : now,
                LastPackageId = item?.Id ?? plan.LastPackageId, NextRunAt = next < earliest ? earliest : next
            });
        }
    }

    /// <summary>
    /// 唤醒后补跑过期计划并串行处理自动与手动请求
    /// </summary>
    /// <param name="stoppingToken">进程停止信号</param>
    /// <returns>后台任务</returns>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await gate.WaitAsync(stoppingToken);
            try
            {
                foreach (var plan in store.Plans())
                {
                    if (plan.Enabled && plan.ScheduleEnabled && plan.NextRunAt <= DateTimeOffset.UtcNow)
                    {
                        await RunAsync(plan, plan.CreatedBy, true, stoppingToken);
                    }
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("定时备份执行失败, 错误编号 {Code}", ex.HResult);
            }
            finally
            {
                gate.Release();
            }
        }
    }
}
