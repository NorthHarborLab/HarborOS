using System.Diagnostics;
using System.Globalization;
using System.Text;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.SystemTools;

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
internal sealed class CronSchedulerService(SqliteDatabase core, SqliteDatabase ops, HttpClient client,
    RollingAuditStore audit, ILogger<CronSchedulerService> logger, Packages.AppProcessSupervisor? supervisor = null,
    TelegramNotificationService? telegram = null) : BackgroundService
{
    /// <summary>
    /// 可选桌面内存实时广播中心, 用于在巡检心跳写入站内信后实时唤醒在线桌面
    /// </summary>
    internal DesktopRealtimeHub? RealtimeHub { get; set; }

    /// <summary>
    /// 固定调度记录读取顺序以匹配行映射逻辑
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
            {
                var heartbeatId = SnowflakeId.NewId();
                var heartbeatAt = now.ToUnixTimeMilliseconds();
                await ops.ExecuteWriteAsync("""
                    INSERT INTO inbox_messages(id,severity,source,title,body,created_at_ms)
                    VALUES($id,'info','task-scheduler','系统巡检 / Heartbeat','系统运行正常 / System healthy',$now)
                    """, p =>
                {
                    p.AddWithValue("$id", heartbeatId);
                    p.AddWithValue("$now", heartbeatAt);
                }, ct);
                RealtimeHub?.NotifyInboxChanged(
                    null,
                    "notification.created",
                    new InboxMessageDto(
                        heartbeatId.ToString(CultureInfo.InvariantCulture),
                        "info",
                        "task-scheduler",
                        "系统巡检 / Heartbeat",
                        "系统运行正常 / System healthy",
                        false,
                        heartbeatAt));
                return "OK";
            }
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
}
