using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.SystemTools;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 维护任务计划及执行记录
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 注册定时任务接口
    /// </summary>
    /// <param name="routes">路由组</param>
    /// <param name="invoke">请求处理器</param>
    private static void MapTasks(RouteGroupBuilder routes, Func<Func<CoreApi, Task<IResult>>, RequestDelegate> invoke)
    {
        routes.MapGet("/system/tasks", invoke(api =>
            api.WithAccess("task-scheduler", () => api.Jobs())));
        routes.MapPost("/system/tasks", invoke(api =>
            api.WithAccess("task-scheduler", async () => await api.SaveJob(await api.Read(KernelJsonContext.Default.JobInput)), "task.created")));
        routes.MapPut("/system/tasks/{id}", invoke(api =>
            api.WithAccess("task-scheduler", async () => await api.SaveJob(await api.Read(KernelJsonContext.Default.JobInput)), "task.updated")));
        routes.MapPost("/system/tasks/{id}/run", invoke(api =>
            api.WithAccess("task-scheduler", () => api.RunJob(), "task.run")));
        routes.MapGet("/system/tasks/{id}/runs", invoke(api =>
            api.WithAccess("task-scheduler", () => api.Runs())));
        routes.MapDelete("/system/tasks/{id}", invoke(api =>
            api.WithAccess("task-scheduler", () => api.DeleteJob(), "task.deleted")));
    }

    /// <summary>
    /// 查询已登记的内核定时任务
    /// </summary>
    /// <returns>任务响应</returns>
    private async Task<IResult> Jobs()
    {
        var jobs = await db.QueryListAsync(CronSchedulerService.SelectJobs + " ORDER BY id DESC",
            CronSchedulerService.MapJob, cancellationToken: Ct);
        return Results.Json(new JobList(jobs.ToArray()), KernelJsonContext.Default.JobList);
    }

    /// <summary>
    /// 持久化定时任务配置以供调度器读取
    /// </summary>
    /// <param name="input">任务配置</param>
    /// <returns>任务响应</returns>
    private async Task<IResult> SaveJob(JobInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Name) ||
            (input.TargetEndpoint is not ("system://sessions.cleanup" or "system://inbox.heartbeat") && !WebUrl(input.TargetEndpoint)) ||
            !CronScheduleParser.TryComputeNextUtc(input.CronExpression, DateTimeOffset.UtcNow, out var next))
        {
            return Error();
        }

        var payload = string.IsNullOrWhiteSpace(input.PayloadJson) ? null : input.PayloadJson;
        if (payload != null)
        {
            using var document = System.Text.Json.JsonDocument.Parse(payload);
        }

        var create = HttpMethods.IsPost(context.Request.Method);
        var id = AuditTarget = create ? NewId() : TargetId;
        return await db.ExecuteInWriteTransactionAsync<IResult>(async (tx, token) =>
        {
            await tx.ExecuteAsync(create ? """
                INSERT INTO cron_jobs(id,owner_app_id,name,cron_expression,target_endpoint,payload_json,enabled,next_run_ms,created_at_ms,updated_at_ms)
                VALUES($id,'system',$name,$cron,$target,$payload,$enabled,$next,$now,$now)
                """ : """
                UPDATE cron_jobs SET name=$name,cron_expression=$cron,target_endpoint=$target,payload_json=$payload,
                    enabled=$enabled,next_run_ms=$next,updated_at_ms=$now WHERE id=$id
                """, p =>
            {
                p.AddWithValue("$id", id);
                p.AddWithValue("$name", input.Name);
                p.AddWithValue("$cron", input.CronExpression);
                p.AddWithValue("$target", input.TargetEndpoint);
                p.AddWithValue("$payload", (object?)payload ?? DBNull.Value);
                p.AddWithValue("$enabled", input.Enabled);
                p.AddWithValue("$next", input.Enabled ? next.ToUnixTimeMilliseconds() : DBNull.Value);
                p.AddWithValue("$now", Now);
            }, token);
            var job = await tx.QuerySingleOrDefaultAsync(CronSchedulerService.SelectJobs + " WHERE id=$id",
                CronSchedulerService.MapJob, p => p.AddWithValue("$id", id), token);
            return job == null ? Error(404, "not_found") :
                Results.Json(job, KernelJsonContext.Default.CronJobDto, statusCode: create ? 201 : 200);
        }, Ct);
    }

    /// <summary>
    /// 手动执行一次任务
    /// </summary>
    /// <returns>执行结果</returns>
    private async Task<IResult> RunJob()
    {
        var scheduler = context.RequestServices.GetRequiredService<CronSchedulerService>();
        var run = await scheduler.RunAsync(TargetId, false, Ct);
        return run == null ? Error(404, "not_found") : Results.Json(run, KernelJsonContext.Default.CronRunDto);
    }

    /// <summary>
    /// 读取任务执行历史
    /// </summary>
    /// <returns>执行列表</returns>
    private async Task<IResult> Runs()
    {
        var runs = await db.QueryListAsync("""
            SELECT id,job_id,trigger_kind,status,output_summary,started_at_ms,duration_ms
            FROM cron_runs WHERE job_id=$job ORDER BY started_at_ms DESC,id DESC LIMIT 100
            """, r => new CronRunDto(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4),
                r.GetInt64(5), r.GetInt64(6)), p => p.AddWithValue("$job", TargetId), Ct);
        return Results.Json(new RunList(runs.ToArray()), KernelJsonContext.Default.RunList);
    }

    /// <summary>
    /// 移除任务及历史
    /// </summary>
    /// <returns>删除结果</returns>
    private Task<IResult> DeleteJob() => DeleteRecord(db, "DELETE FROM cron_jobs WHERE id=$id");
}
