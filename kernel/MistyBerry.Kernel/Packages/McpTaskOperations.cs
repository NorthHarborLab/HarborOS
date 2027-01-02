using System.Text.Json.Nodes;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 仅由内核任务重试路径附加的工作区检查任务, 不接受用户请求头
/// </summary>
/// <param name="Id">新任务的随机标识</param>
internal sealed record McpTaskDispatch(string Id);

/// <summary>
/// 在单个运维库事务内校验任务版本和幂等号, 只允许特定只读任务重新执行
/// </summary>
internal static class McpTaskOperations
{
    /// <summary>
    /// 具有安全重试处理器的固定任务前缀
    /// </summary>
    private const string Probe = "mistyberry-agent:workspace-check-";

    /// <summary>
    /// 仅返回状态和进度字段, 不把应用自定义标题和错误正文放入工具通道
    /// </summary>
    /// <param name="db">任务快照所属的运维库</param>
    /// <param name="app">当前应用</param>
    /// <param name="account">当前前台账号</param>
    /// <param name="id">带应用前缀的原任务号</param>
    /// <param name="ct">查询取消信号</param>
    /// <returns>本人当前任务快照</returns>
    internal static async Task<JsonObject> GetAsync(SqliteDatabase db, string app, long account, string id, CancellationToken ct) =>
        await db.QuerySingleOrDefaultAsync("""
            SELECT status,progress,cancellable,cancel_requested,updated_at_ms FROM sdk_app_tasks
            WHERE account_id=$account AND account_id>0 AND app_id=$app AND task_id=$id
            """, row => new JsonObject
        {
            ["taskId"] = id, ["status"] = row.GetString(0), ["progress"] = row.GetNullableDouble(1),
            ["cancellable"] = row.GetBoolean(2), ["cancelRequested"] = row.GetBoolean(3),
            ["updatedAtMs"] = row.GetInt64(4)
        }, p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$app", app);
            p.AddWithValue("$id", id);
        }, ct) ?? throw new UnauthorizedAccessException();

    /// <summary>
    /// 首次成功的取消只设置请求位, 重试创建独立任务, 相同参数的重复提交只取回目标号
    /// </summary>
    /// <param name="db">系统任务和操作回执所属的运维库</param>
    /// <param name="app">签过名的当前应用</param>
    /// <param name="call">绑定账号, 任务版本和操作号的变更请求</param>
    /// <param name="ct">提交之前的取消信号</param>
    /// <returns>可查询的结果任务号以及是否首次分派只读重试</returns>
    internal static Task<(string Result, bool Dispatch)> ClaimAsync(SqliteDatabase db, string app, McpToolCall call, CancellationToken ct)
    {
        var args = call.Arguments;
        var target = args["taskId"]!.GetValue<string>();
        var operation = args["operationId"]!.GetValue<string>();
        var expected = args["expectedUpdatedAtMs"]!.GetValue<long>();
        var retry = call.Name == "tasks.retry";
        if (call.Account <= 0 || call.Name is not ("tasks.cancel" or "tasks.retry") ||
            retry && (app != "mistyberry-agent" || !target.StartsWith(Probe, StringComparison.Ordinal) ||
                !Guid.TryParseExact(target[Probe.Length..], "N", out _)))
        {
            throw new UnauthorizedAccessException();
        }
        var digest = McpArgumentDigest.Compute(args);
        return db.ExecuteInWriteTransactionAsync(async (session, token) =>
        {
            var prior = await session.QuerySingleOrDefaultAsync("""
                SELECT action,digest,result_id FROM mcp_task_operations
                WHERE account_id=$account AND app_id=$app AND operation_id=$operation
                """, r => new { Action = r.GetString(0), Digest = r.GetString(1), Result = r.GetString(2) }, p =>
            {
                p.AddWithValue("$account", call.Account);
                p.AddWithValue("$app", app);
                p.AddWithValue("$operation", operation);
            }, token);
            if (prior != null)
            {
                return prior.Action == call.Name && prior.Digest == digest
                    ? (prior.Result, false) : throw new UnauthorizedAccessException();
            }
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var changed = await session.ExecuteAsync("""
                UPDATE sdk_app_tasks SET updated_at_ms=max(updated_at_ms+1,$now),
                    cancel_requested=CASE WHEN $retry=1 THEN cancel_requested ELSE 1 END
                WHERE account_id=$account AND app_id=$app AND task_id=$id AND updated_at_ms=$expected
                  AND (($retry=0 AND status='running' AND cancellable=1 AND cancel_requested=0)
                    OR ($retry=1 AND status='failed' AND NOT EXISTS(
                        SELECT 1 FROM mcp_task_operations WHERE account_id=$account AND app_id=$app
                          AND task_id=$id AND action='tasks.retry')))
                """, p =>
            {
                p.AddWithValue("$account", call.Account);
                p.AddWithValue("$app", app);
                p.AddWithValue("$id", target);
                p.AddWithValue("$expected", expected);
                p.AddWithValue("$now", now);
                p.AddWithValue("$retry", retry);
            }, token);
            if (changed != 1)
            {
                throw new UnauthorizedAccessException();
            }
            var result = retry ? Probe + Guid.NewGuid().ToString("N") : target;
            if (retry)
            {
                await session.ExecuteAsync("""
                    INSERT INTO sdk_app_tasks(account_id,app_id,task_id,title,status,cancellable,created_at_ms,updated_at_ms)
                    VALUES($account,$app,$result,'工作区可用性检查','running',1,$now,$now)
                    """, p =>
                {
                    p.AddWithValue("$account", call.Account);
                    p.AddWithValue("$app", app);
                    p.AddWithValue("$result", result);
                    p.AddWithValue("$now", now);
                }, token);
            }
            await session.ExecuteAsync("""
                INSERT INTO mcp_task_operations(account_id,app_id,operation_id,action,task_id,target_version,digest,result_id,created_at_ms)
                VALUES($account,$app,$operation,$action,$target,$expected,$digest,$result,$now)
                """, p =>
            {
                p.AddWithValue("$account", call.Account);
                p.AddWithValue("$app", app);
                p.AddWithValue("$operation", operation);
                p.AddWithValue("$action", call.Name);
                p.AddWithValue("$target", target);
                p.AddWithValue("$expected", expected);
                p.AddWithValue("$digest", digest);
                p.AddWithValue("$result", result);
                p.AddWithValue("$now", now);
            }, token);
            return (result, retry);
        }, ct);
    }
}

/// <summary>
/// 任务工具只接受已认证应用自己的账号级记录和只读重试处理器
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 在执行前和结果交付前核对任务能力, 新任务只向原实例发送一次检查请求
    /// </summary>
    /// <param name="ctx">调用上下文</param>
    /// <param name="app">已核验的实例标识</param>
    /// <param name="call">已限定参数的任务工具请求</param>
    /// <param name="ct">网关限时与断开信号</param>
    /// <returns>当前任务或新建任务的白名单快照</returns>
    private async Task<string> McpTaskAsync(HttpContext ctx, string app, McpToolCall call, CancellationToken ct)
    {
        async Task<bool> ValidAsync() =>
            await CanUseScopedSdkAsync(ctx, app, call.Account, "tasks.write") &&
            (call.Name == "tasks.get" || await CanUseScopedSdkAsync(ctx, app, call.Account, "mcp.write")) &&
            (call.Name != "tasks.retry" || await CanUseScopedSdkAsync(ctx, app, call.Account, "workspaces.read"));
        if (!await ValidAsync())
        {
            throw new UnauthorizedAccessException();
        }
        var id = call.Arguments["taskId"]!.GetValue<string>();
        if (call.Name != "tasks.get")
        {
            var claim = await McpTaskOperations.ClaimAsync(opsDb, app, call, ct);
            id = claim.Result;
            if (claim.Dispatch)
            {
                try
                {
                    if (!await ValidAsync() || supervisor.ResolveCaller(app, ctx.Request.Headers) is not { } caller ||
                        caller.AccountId != call.Account)
                    {
                        throw new UnauthorizedAccessException();
                    }
                    var proxy = new DefaultHttpContext { RequestServices = ctx.RequestServices, RequestAborted = ct };
                    proxy.Features.Set(new McpTaskDispatch(id));
                    proxy.Request.Method = "POST";
                    using var reply = new MemoryStream(new byte[2048], true);
                    reply.SetLength(0);
                    proxy.Response.Body = reply;
                    await supervisor.ProxyHttpAsync(proxy, app, "tasks/workspace-check",
                        caller with { TraceId = proxy.TraceIdentifier, SudoActive = false, IsAdmin = false });
                    if (proxy.Response.StatusCode != 200)
                    {
                        throw new InvalidDataException();
                    }
                }
                finally
                {
                    // 已结算的任务不能被迟到响应改写, 无应答时仅结束无副作用的只读检查。
                    await opsDb.ExecuteWriteAsync("""
                        UPDATE sdk_app_tasks SET status=CASE WHEN cancel_requested=1 THEN 'cancelled' ELSE 'failed' END,
                            cancellable=0,updated_at_ms=max(updated_at_ms+1,unixepoch('subsec')*1000)
                        WHERE account_id=$account AND app_id=$app AND task_id=$id AND status='running'
                        """, p =>
                    {
                        p.AddWithValue("$account", call.Account);
                        p.AddWithValue("$app", app);
                        p.AddWithValue("$id", id);
                    }, CancellationToken.None);
                }
            }
        }
        var result = await McpTaskOperations.GetAsync(opsDb, app, call.Account, id, ct);
        if (!await ValidAsync())
        {
            throw new UnauthorizedAccessException();
        }
        return result.ToJsonString();
    }
}
