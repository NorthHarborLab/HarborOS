using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.Sqlite;
using Microsoft.Data.Sqlite;
using static MistyBerry.Mind.Server.MindWorkshopEndpoints;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 应用前台成长面板的读取和决定入口
/// </summary>
internal static class MindGrowth
{
    /// <summary>
    /// 只从当前网关身份取得账号和实时能力
    /// </summary>
    /// <param name="app">应用宿主</param>
    /// <param name="store">主脑存储</param>
    /// <param name="cortex">运行能力采样</param>
    internal static void Map(WebApplication app, MindStore store, MindCortexService cortex)
    {
        app.MapPost("/growth/recognize", MindDocument.ReadAsync);
        app.MapGet("/growth", async (HttpContext ctx, CancellationToken ct) =>
        {
            var account = ctx.GetMistyBerryCaller().AccountId;
            var project = MindCortexService.NormalizeProject(ctx.Request.Query["projectId"]);
            await store.EnsureAccountInitializedAsync(account, MindLocalizer.PrefersEnglish(ctx), ct);
            var trace = ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId].ToString();
            var pulse = await cortex.CollectSystemPulseAsync(account, trace, ct: ct, forceRefresh: true);
            var report = await store.GrowthAsync(account, project, null, ct);
            report["pulse"] = System.Text.Json.JsonSerializer.SerializeToNode(pulse, MindJsonContext.Default.MindSystemPulseDto);
            return Results.Json(report, MindJsonContext.Default.JsonObject);
        });
        app.MapPost("/growth", async (HttpContext ctx, JsonObject body, CancellationToken ct) =>
        {
            var account = ctx.GetMistyBerryCaller().AccountId;
            if (!Flag(body["confirmed"]))
            {
                throw new MindApiException(403, "confirmation_required", "请确认本次决定", "Confirm this decision.");
            }
            var project = MindCortexService.NormalizeProject(Text(body["projectId"]));
            await store.GrowthAsync(account, project, body, ct);
            return Results.NoContent();
        });
    }
}

/// <summary>
/// 使资料选择, 明确反馈与可撤回的普通提醒暂停共用账号水位
/// </summary>
internal sealed partial class MindStore
{
    /// <summary>
    /// 核对版本和代次后在同一写事务内完成读取或一次决定
    /// </summary>
    /// <param name="account">在途账号</param>
    /// <param name="project">规范项目编号</param>
    /// <param name="body">为空表示查询</param>
    /// <param name="ct">请求取消</param>
    /// <returns>本次可见范围或空回执</returns>
    internal Task<JsonObject> GrowthAsync(long account, string project, JsonObject? body, CancellationToken ct) =>
        CommitWithFenceAsync(async (tx, token) =>
        {
            if (!await CheckMemoryFenceAsync(tx, account, token))
            {
                throw RestoreMismatch();
            }
            var session = new GrowthSession(tx, account, project, NowMs(), token);
            if (body is null)
            {
                return await session.ReportAsync();
            }
            if (body["revision"] is not JsonValue v || !v.TryGetValue<long>(out var revision) ||
                revision != await session.ScalarAsync("SELECT growth_rev FROM mind_accounts WHERE account_id=$a;"))
            {
                throw GrowthSession.Conflict();
            }
            var action = Text(body["action"]);
            await session.DecideAsync(action, body);
            await session.RunAsync("UPDATE mind_accounts SET growth_rev=growth_rev+1 WHERE account_id=$a;");
            if (action is "archive" or "restore" or "purge")
            {
                await ReviseMemoryAsync(tx, account, token);
            }
            else
            {
                await AdvanceMemoryFenceAsync(tx, account, token);
            }
            return new JsonObject();
        }, ct);
}

/// <summary>
/// 单一账号与项目的事务内视图, 仅使用代码定义的查询和绑定参数
/// </summary>
/// <param name="tx">当前写事务</param>
/// <param name="account">账号标识</param>
/// <param name="project">项目范围</param>
/// <param name="now">当前毫秒</param>
/// <param name="ct">请求取消</param>
internal sealed partial class GrowthSession(SqliteWriteSession tx, long account, string project, long now, CancellationToken ct)
{
    /// <summary>
    /// 统一绑定本轮身份和时间
    /// </summary>
    /// <param name="extra">附加参数</param>
    /// <returns>命令参数绑定器</returns>
    private Action<SqliteParameterCollection> Bind((string Key, object Value)[] extra) => p =>
    {
        p.AddWithValue("$a", account);
        p.AddWithValue("$p", project);
        p.AddWithValue("$now", now);
        foreach (var (key, value) in extra)
        {
            p.AddWithValue(key, value);
        }
    };

    /// <summary>
    /// 读取当前账号的单值指标
    /// </summary>
    /// <param name="sql">固定查询</param>
    /// <param name="args">查询参数</param>
    /// <returns>整数结果</returns>
    internal Task<long> ScalarAsync(string sql, params (string, object)[] args) =>
        tx.QueryScalarInt64Async(sql, Bind(args), ct);

    /// <summary>
    /// 在受保护的事务内执行静态命令
    /// </summary>
    /// <param name="sql">固定命令</param>
    /// <param name="args">命令参数</param>
    /// <returns>影响行数</returns>
    internal Task<int> RunAsync(string sql, params (string, object)[] args) =>
        tx.ExecuteAsync(sql, Bind(args), ct);

    /// <summary>
    /// 映射 SQLite 生成的有限字段, 禁止回传内部票据
    /// </summary>
    /// <param name="sql">固定查询</param>
    /// <returns>记录数组</returns>
    private async Task<JsonArray> RowsAsync(string sql) =>
        new((await tx.QueryListAsync(sql, r => JsonNode.Parse(r.GetString(0))!, Bind([]), ct)).ToArray());

    /// <summary>
    /// 读取会话设置, 成长轨迹, 受权来源与按项目划分的复核战绩
    /// </summary>
    /// <returns>面板快照</returns>
    internal async Task<JsonObject> ReportAsync()
    {
        var result = (await RowsAsync("""
            SELECT json_object('revision',growth_rev,'now',$now,'focus',focus_end,'quiet',quiet_until,
             'rest',rest_until,'moodUntil',mood_until,'mood',mood_delta,'delegated',lease_generation>0,
             'limit',coalesce(allowance,0),'reward',coalesce(credits,0),
             'used',CASE WHEN day=$now/86400000 THEN used ELSE 0 END,'lastRun',coalesce(last_run,0))
            FROM mind_accounts LEFT JOIN mind_growth_scopes ON mind_accounts.account_id=mind_growth_scopes.account_id
            AND project_id=$p WHERE mind_accounts.account_id=$a;
            """))[0]!.DeepClone().AsObject();
        result["items"] = await RowsAsync("""
            SELECT json_object('id',id,'kind',l.kind,'title',l.title,'body',l.body,'day',day,'excerpt',excerpt,
                'time',created_ms,'star',starred,'feedback',review,'sourceTitle',m.title,'sourceText',m.content)
            FROM mind_library l LEFT JOIN mind_memories m ON m.memory_id=l.source AND m.account_id=l.account_id
            WHERE l.account_id=$a AND l.project_id=$p AND (source IS NULL OR
               (m.version=source_version AND m.status='active' AND m.locked=0 AND m.sensitivity='normal'
                AND (m.expires_at_ms IS NULL OR m.expires_at_ms>$now)))
            ORDER BY starred DESC,day DESC,created_ms DESC;
            """);
        result["archives"] = await RowsAsync("""
            SELECT json_object('id',memory_id,'version',version,'title',title,'body',content,'until',archived_ms+604800000)
            FROM mind_memories WHERE account_id=$a AND project_id=$p AND status='archived'
            AND (expires_at_ms IS NULL OR expires_at_ms>$now) ORDER BY archived_ms DESC;
            """);
        result["actions"] = await RowsAsync("""
            SELECT json_object('id',id,'stage',stage,'time',created_ms,'reason',reason,'evidence',evidence,
                'verdict',verdict,'ready',created_ms+180000,'expires',created_ms+86400000)
            FROM mind_quiet_actions WHERE account_id=$a ORDER BY rowid DESC LIMIT 20;
            """);
        result["drift"] = await RowsAsync("""
            SELECT json_object('time',created_ms,'reason',reason,'values',json_array(candor,humor,entropy,empathy,proactivity))
            FROM mind_drift WHERE account_id=$a ORDER BY rowid DESC LIMIT 30;
            """);
        result["daily"] = await RowsAsync("""
            SELECT json_object('key',modulator,'time',day*86400000,'value',total/n,'count',n)
            FROM mind_daily WHERE account_id=$a AND day>=$now/86400000-6 ORDER BY day,modulator;
            """);
        result["cases"] = await RowsAsync("""
            SELECT json_object('id',r.replay_id,'incident',incident,'scenario',scenario,'state',state)
            FROM mind_replays r JOIN mind_replay_sources s USING(account_id,project_id,memory_id)
            LEFT JOIN mind_gym g USING(account_id,project_id,replay_id)
            WHERE r.account_id=$a AND r.project_id=$p AND s.memory_id IN (SELECT memory_id FROM mind_memories WHERE account_id=$a AND locked=0) AND r.generation=s.auth_generation AND r.memory_version=s.version
            AND (s.expires_at_ms IS NULL OR s.expires_at_ms>$now) ORDER BY r.created_ms DESC;
            """);
        result["receipts"] = await RowsAsync("""
            SELECT json_object('id',turn_id,'engine',brain_core_used,'executor',executor,'kind','chat','time',mind_turns.created_at_ms,
                'ms',duration_ms,'rating',rating,'route',route_reason,'cost',CASE WHEN brain_core_used='offline' THEN '0' WHEN billed=1 OR cost_decimal<>'0' THEN cost_decimal END)
            FROM mind_turns JOIN mind_accounts USING(account_id) WHERE account_id=$a AND project_id=$p
            AND role='assistant' AND rating_generation=auth_generation ORDER BY mind_turns.created_at_ms DESC LIMIT 40;
            """);
        result["tasks"] = await RowsAsync("""
            SELECT json_object('id',r.operation,'engine',p.engine,'kind',coalesce(d.template,'analysis'),
                'time',time_ms,'ms',elapsed,'cost',r.cost_decimal,'tokens',r.tokens,'attribution',r.attribution,'rating',feedback,'outcome',outcome,'executor',r.executor,'version',d.dependency,'procedure',p.procedure_version)
            FROM mind_reviews r JOIN mind_plans p USING(account_id,plan_id)
            LEFT JOIN mind_procedures d ON p.account_id=d.account_id AND d.procedure_id=p.procedure_id AND d.version=p.procedure_version
            WHERE r.account_id=$a AND p.workspace=$p AND p.generation=(SELECT auth_generation FROM mind_accounts WHERE account_id=$a) AND r.outcome NOT IN ('review','unknown')
            ORDER BY time_ms DESC LIMIT 50;
            """);
        return result;
    }

    /// <summary>
    /// 统一拒绝错代, 重放和越权访问
    /// </summary>
    /// <returns>双语冲突</returns>
    internal static MindApiException Conflict() => new(409, "growth_changed", "记录已变化或条件未满足, 请刷新核对", "Record changed or unavailable. Refresh to check.");

    /// <summary>
    /// 禁止写入不存在或不匹配的目标
    /// </summary>
    /// <param name="changed">影响行数</param>
    internal static void Require(int changed)
    {
        if (changed != 1)
        {
            throw Conflict();
        }
    }
}
