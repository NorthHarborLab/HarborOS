using System.Diagnostics;
using System.Globalization;
using System.Text;
using Harbor.Kernel.Contracts;
using Harbor.Sqlite;

namespace Harbor.Kernel.SystemTools;

/// <summary>
/// 轮询到期任务并持久化执行历史
/// </summary>
/// <param name="core">核心库</param>
/// <param name="ops">运维库</param>
/// <param name="client">外部客户端</param>
/// <param name="audit">审计服务</param>
/// <param name="logger">日志服务</param>
/// <param name="supervisor">应用进程监管器</param>
/// <param name="telegram">可选外部通知与 Telegram 投递服务</param>
/// <param name="fileOperations">可选本机文件任务与回收站状态存储</param>
internal sealed class CronSchedulerService(SqliteDatabase core, SqliteDatabase ops, HttpClient client,
    RollingAuditStore audit, ILogger<CronSchedulerService> logger, Packages.AppProcessSupervisor? supervisor = null,
    TelegramNotificationService? telegram = null, Core.FileOperations? fileOperations = null) : BackgroundService
{
    /// <summary>
    /// 任务查询列
    /// </summary>
    internal const string SelectJobs = """
        SELECT id,owner_app_id,name,cron_expression,target_endpoint,payload_json,enabled,next_run_ms,last_status,updated_at_ms
        FROM cron_jobs
        """;

    /// <summary>
    /// 映射任务记录
    /// </summary>
    /// <param name="r">任务行</param>
    /// <returns>任务详情</returns>
    internal static CronJobDto MapJob(SqliteRow r) => new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
        r.GetString(4), r.GetNullableString(5), r.GetBoolean(6), r.GetNullableInt64(7), r.GetNullableString(8), r.GetInt64(9));

    /// <summary>
    /// 为空任务表配置每日清理
    /// </summary>
    /// <returns>初始化任务</returns>
    internal Task SeedAsync()
    {
        var now = DateTimeOffset.UtcNow;
        CronScheduleParser.TryComputeNextUtc("0 3 * * *", now, out var next);
        return core.ExecuteWriteAsync("""
            INSERT INTO cron_jobs(id,owner_app_id,name,cron_expression,target_endpoint,next_run_ms,created_at_ms,updated_at_ms)
            SELECT $id,'system','会话清理 / Session cleanup','0 3 * * *','system://sessions.cleanup',$next,$now,$now
            WHERE NOT EXISTS(SELECT 1 FROM cron_jobs)
            """, p =>
        {
            p.AddWithValue("$id", SnowflakeId.NewId());
            p.AddWithValue("$next", next.ToUnixTimeMilliseconds());
            p.AddWithValue("$now", now.ToUnixTimeMilliseconds());
        });
    }

    /// <summary>
    /// 轮询并依次调度任务
    /// </summary>
    /// <param name="stoppingToken">停机信号</param>
    /// <returns>后台任务</returns>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                if (supervisor != null)
                {
                    await RunAppJobs(stoppingToken);
                }
                await RunTrashPoliciesAsync(stoppingToken);
                var ids = await core.QueryListAsync("SELECT id FROM cron_jobs WHERE enabled=1 AND next_run_ms<=$now ORDER BY next_run_ms",
                    r => r.GetString(0), p => p.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()), stoppingToken);
                foreach (var id in ids)
                {
                    if (await RunAsync(id, true, stoppingToken) is { } run)
                    {
                        await audit.RecordAsync("task", "task.scheduled", "system", null, id, run.Status, run.Id, "", ct: stoppingToken);
                    }
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "定时轮询失败");
            }
        }
    }

    /// <summary>
    /// 执行单次调度且保留并发修改后的计划
    /// </summary>
    /// <param name="id">任务标识</param>
    /// <param name="scheduled">是否定时触发</param>
    /// <param name="ct">取消信号</param>
    /// <returns>本次运行记录</returns>
    internal async Task<CronRunDto?> RunAsync(string id, bool scheduled, CancellationToken ct)
    {
        var start = DateTimeOffset.UtcNow;
        var job = await core.QuerySingleOrDefaultAsync(SelectJobs + " WHERE id=$id", MapJob, p => p.AddWithValue("$id", id), ct);
        if (job == null || (scheduled && (!job.Enabled || job.NextRunMs == null || job.NextRunMs > start.ToUnixTimeMilliseconds())))
        {
            return null;
        }

        var watch = Stopwatch.StartNew();
        var status = "success";
        string output;
        try
        {
            output = await ExecuteTarget(job, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            status = "failed";
            output = ex is HttpRequestException { StatusCode: { } code } ? $"HTTP {(int)code}" : "执行失败 / Execution failed";
        }

        var run = new CronRunDto(SnowflakeId.NewId().ToString(CultureInfo.InvariantCulture), id,
            scheduled ? "scheduled" : "manual", status, output, start.ToUnixTimeMilliseconds(), watch.ElapsedMilliseconds);
        if (telegram is not null && status == "failed")
        {
            try
            {
                await telegram.DispatchExternalAsync(null, "warning", "task-scheduler", $"定时任务执行失败: {job.Name}", output, CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Cron failure alert delivery failed for job {JobId}", job.Id);
            }
        }
        var valid = CronScheduleParser.TryComputeNextUtc(job.CronExpression, DateTimeOffset.UtcNow, out var next);
        return await core.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var changed = await tx.ExecuteAsync("""
                UPDATE cron_jobs SET last_status=$status,
                    next_run_ms=CASE WHEN $advance AND updated_at_ms=$version THEN $next ELSE next_run_ms END
                WHERE id=$id
                """, p =>
            {
                p.AddWithValue("$status", status);
                p.AddWithValue("$advance", scheduled);
                p.AddWithValue("$version", job.UpdatedAtMs);
                p.AddWithValue("$next", valid ? next.ToUnixTimeMilliseconds() : DBNull.Value);
                p.AddWithValue("$id", id);
            }, token);
            if (changed == 0)
            {
                return null;
            }

            await tx.ExecuteAsync("INSERT INTO cron_runs VALUES($id,$job,$kind,$status,$output,$start,$duration)", p =>
            {
                p.AddWithValue("$id", run.Id);
                p.AddWithValue("$job", id);
                p.AddWithValue("$kind", run.TriggerKind);
                p.AddWithValue("$status", status);
                p.AddWithValue("$output", output);
                p.AddWithValue("$start", run.StartedAtMs);
                p.AddWithValue("$duration", run.DurationMs);
            }, token);
            return run;
        }, CancellationToken.None);
    }

    /// <summary>
    /// 执行维护操作或网络请求
    /// </summary>
    /// <param name="job">任务配置</param>
    /// <param name="ct">取消信号</param>
    /// <returns>执行摘要</returns>
    private async Task<string> ExecuteTarget(CronJobDto job, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        switch (job.TargetEndpoint)
        {
            case "system://sessions.cleanup":
                var count = await core.ExecuteWriteAsync("DELETE FROM sessions WHERE expires_at_ms<=$now OR revoked_at_ms<$cutoff", p =>
                {
                    p.AddWithValue("$now", now.ToUnixTimeMilliseconds());
                    p.AddWithValue("$cutoff", now.AddDays(-7).ToUnixTimeMilliseconds());
                }, ct);
                return $"清理会话 / Sessions removed: {count}";
            case "system://inbox.heartbeat":
                await ops.ExecuteWriteAsync("""
                    INSERT INTO inbox_messages(id,severity,source,title,body,created_at_ms)
                    VALUES($id,'info','task-scheduler','系统巡检 / Heartbeat','系统运行正常 / System healthy',$now)
                    """, p =>
                {
                    p.AddWithValue("$id", SnowflakeId.NewId());
                    p.AddWithValue("$now", now.ToUnixTimeMilliseconds());
                }, ct);
                return "OK";
            default:
            {
                using var request = new HttpRequestMessage(job.PayloadJson == null ? HttpMethod.Get : HttpMethod.Post, job.TargetEndpoint);
                if (job.PayloadJson != null)
                {
                    request.Content = new StringContent(job.PayloadJson, Encoding.UTF8, "application/json");
                }

                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
                response.EnsureSuccessStatusCode();
                return $"HTTP {(int)response.StatusCode}";
            }
        }
    }

    /// <summary>
    /// 领取当前到期的应用回调并重新核验能力
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步任务</returns>
    private async Task RunAppJobs(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var due = await ops.QueryListAsync("""
            SELECT app_id,job_key,cron_expression,target_url,payload_json,next_run_ms
            FROM cron_jobs WHERE enabled=1 AND next_run_ms<=$now ORDER BY next_run_ms
            """, r => (App: r.GetString(0), Key: r.GetString(1), Cron: r.GetString(2), Url: r.GetString(3),
                Payload: r.GetNullableString(4), Due: r.GetInt64(5)), p => p.AddWithValue("$now", now.ToUnixTimeMilliseconds()), ct);
        foreach (var job in due)
        {
            var prefix = $"app://{job.App}/";
            if (!job.Url.StartsWith(prefix, StringComparison.Ordinal) || !CronScheduleParser.TryComputeNextUtc(job.Cron, now, out var next))
            {
                continue;
            }
            var claimed = await ops.ExecuteWriteAsync("""
                UPDATE cron_jobs SET next_run_ms=$next,last_status='running'
                WHERE app_id=$app AND job_key=$key AND next_run_ms=$due AND enabled=1
                """, p =>
            {
                p.AddWithValue("$next", next.ToUnixTimeMilliseconds());
                p.AddWithValue("$app", job.App);
                p.AddWithValue("$key", job.Key);
                p.AddWithValue("$due", job.Due);
            }, ct);
            if (claimed == 0)
            {
                continue;
            }
            var status = "denied";
            try
            {
                if (await core.QueryScalarInt64Async("""
                    SELECT count(*) FROM installed_apps i JOIN app_capability_grants g ON i.app_id=g.app_id
                    WHERE i.enabled=1 AND g.app_id=$id AND g.capability='cron.schedule'
                    """, p => p.AddWithValue("$id", job.App), ct) != 0)
                {
                    await supervisor!.RunCronAsync(job.App, job.Url[prefix.Length..], job.Payload, ct);
                    status = "success";
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Cron failed for {AppId}", job.App);
                status = "failed";
            }
            await ops.ExecuteWriteAsync("""
                UPDATE cron_jobs SET last_status=$status WHERE app_id=$app AND job_key=$key AND next_run_ms=$next
                """, p =>
            {
                p.AddWithValue("$status", status);
                p.AddWithValue("$app", job.App);
                p.AddWithValue("$key", job.Key);
                p.AddWithValue("$next", next.ToUnixTimeMilliseconds());
            }, ct);
        }
    }

    /// <summary>
    /// 清理各账号到期的回收站条目并推进下一次调度时间
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步任务</returns>
    internal async Task RunTrashPoliciesAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var nowMs = now.ToUnixTimeMilliseconds();
        var due = await ops.QueryListAsync("""
            SELECT account_id,home_directory,retention_days,schedule_kind,interval_seconds,
                   cron_expression,time_zone_id,revision,next_run_ms
            FROM local_trash_policies
            WHERE enabled=1 AND next_run_ms IS NOT NULL AND next_run_ms<=$now
            ORDER BY next_run_ms
            """, r => (
            AccountId: r.GetString(0),
            HomeDirectory: r.GetString(1),
            RetentionDays: (int)r.GetInt64(2),
            ScheduleKind: r.GetString(3),
            IntervalSeconds: (int)r.GetInt64(4),
            CronExpression: r.GetNullableString(5),
            TimeZoneId: r.GetString(6),
            Revision: r.GetString(7),
            DueMs: r.GetInt64(8)), p => p.AddWithValue("$now", nowMs), ct);

        foreach (var policy in due)
        {
            long? nextRunMs = null;
            if (policy.ScheduleKind == "interval")
            {
                nextRunMs = now.AddSeconds(Math.Max(60, policy.IntervalSeconds)).ToUnixTimeMilliseconds();
            }
            else if (CronScheduleParser.TryResolveTimeZone(policy.TimeZoneId, out var tz) &&
                     CronScheduleParser.TryComputeNextZonedUtc(policy.CronExpression, tz, now, out var nextCron))
            {
                nextRunMs = nextCron.ToUnixTimeMilliseconds();
            }

            var claimed = await ops.ExecuteWriteAsync("""
                UPDATE local_trash_policies SET next_run_ms=$next,last_status='running'
                WHERE account_id=$id AND revision=$rev AND next_run_ms=$due AND enabled=1
                """, p =>
            {
                p.AddWithValue("$next", nextRunMs.HasValue ? nextRunMs.Value : DBNull.Value);
                p.AddWithValue("$id", policy.AccountId);
                p.AddWithValue("$rev", policy.Revision);
                p.AddWithValue("$due", policy.DueMs);
            }, ct);
            if (claimed == 0)
            {
                continue;
            }

            var status = "success";
            var succeeded = true;
            try
            {
                PurgeExpiredTrashForAccount(policy.AccountId, policy.HomeDirectory, now.AddDays(-Math.Clamp(policy.RetentionDays, 1, 3650)));
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                succeeded = false;
                status = "failed";
                logger.LogWarning(ex, "Trash cleanup failed for account {AccountId}", policy.AccountId);
            }

            var completedMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await ops.ExecuteWriteAsync("""
                UPDATE local_trash_policies
                SET last_status=$status,
                    last_succeeded_ms=CASE WHEN $ok=1 THEN $completed ELSE last_succeeded_ms END
                WHERE account_id=$id
                """, p =>
            {
                p.AddWithValue("$status", status);
                p.AddWithValue("$ok", succeeded ? 1 : 0);
                p.AddWithValue("$completed", completedMs);
                p.AddWithValue("$id", policy.AccountId);
            }, ct);
        }
    }

    /// <summary>
    /// 删除单个账号回收站中超过保留期限且非符号链接的条目目录
    /// </summary>
    /// <param name="accountId">账号标识</param>
    /// <param name="homeDirectory">账号主目录</param>
    /// <param name="cutoffUtc">过期时间阈值</param>
    private void PurgeExpiredTrashForAccount(string accountId, string homeDirectory, DateTimeOffset cutoffUtc)
    {
        if (string.IsNullOrWhiteSpace(homeDirectory) || !Path.IsPathFullyQualified(homeDirectory))
        {
            return;
        }

        var normalizedHome = Path.TrimEndingDirectorySeparator(Path.GetFullPath(homeDirectory));
        var trashRoot = Path.Combine(normalizedHome, ".harbor", "trash");
        var trashPrefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(trashRoot)) + Path.DirectorySeparatorChar;
        var activeSlotIds = new HashSet<string>(StringComparer.Ordinal);

        if (fileOperations is not null)
        {
            foreach (var entry in fileOperations.Records.ToArray())
            {
                if (entry.Key.Account != accountId || entry.Key.Kind != "trash")
                {
                    continue;
                }

                var rawDeletedAt = entry.Value["deletedAt"]?.ToString();
                if (DateTimeOffset.TryParse(rawDeletedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var deletedAt) &&
                    deletedAt <= cutoffUtc)
                {
                    TryDeleteTrashSlot(trashPrefix, Path.Combine(trashRoot, entry.Key.Id));
                    fileOperations.Records.TryRemove(entry.Key, out _);
                }
                else
                {
                    activeSlotIds.Add(entry.Key.Id);
                }
            }
        }

        if (!Directory.Exists(trashRoot))
        {
            return;
        }

        var rootInfo = new DirectoryInfo(trashRoot);
        if (rootInfo.LinkTarget is not null)
        {
            return;
        }

        foreach (var slotPath in Directory.EnumerateDirectories(trashRoot))
        {
            var slotId = Path.GetFileName(slotPath);
            if (activeSlotIds.Contains(slotId))
            {
                continue;
            }

            var slotInfo = new DirectoryInfo(slotPath);
            if (slotInfo.LinkTarget is not null)
            {
                continue;
            }

            if (slotInfo.LastWriteTimeUtc <= cutoffUtc.UtcDateTime)
            {
                TryDeleteTrashSlot(trashPrefix, slotPath);
                fileOperations?.Records.TryRemove((accountId, "trash", slotId), out _);
            }
        }
    }

    /// <summary>
    /// 在确认位于回收站根目录之内且非符号链接时删除单个槽位目录
    /// </summary>
    /// <param name="trashPrefix">带分隔符的回收站根目录前缀</param>
    /// <param name="slotPath">目标槽位路径</param>
    private static void TryDeleteTrashSlot(string trashPrefix, string slotPath)
    {
        var fullSlot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(slotPath));
        if (!fullSlot.StartsWith(trashPrefix, StringComparison.Ordinal) || !Directory.Exists(fullSlot))
        {
            return;
        }

        var info = new DirectoryInfo(fullSlot);
        if (info.LinkTarget is not null)
        {
            return;
        }

        Directory.Delete(fullSlot, recursive: true);
    }
}
