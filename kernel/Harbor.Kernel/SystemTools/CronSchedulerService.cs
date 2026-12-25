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
internal sealed class CronSchedulerService(SqliteDatabase core, SqliteDatabase ops, HttpClient client,
    RollingAuditStore audit, ILogger<CronSchedulerService> logger) : BackgroundService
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
}
