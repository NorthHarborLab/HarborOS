using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 限定用户主动发起的只读计划操作
/// </summary>
/// <param name="Action">操作</param>
/// <param name="PlanId">计划标识</param>
/// <param name="Operation">当前操作版本</param>
/// <param name="Workspace">已授权的工作区编号</param>
/// <param name="Goal">每行一个依次执行的目标</param>
/// <param name="Engine">用户确认的执行引擎</param>
/// <param name="TaskId">回执丢失后由用户从执行端核对的任务号</param>
/// <param name="ProcedureId">待处理的只读流程标识</param>
/// <param name="Version">客户端确认的流程版本</param>
/// <param name="Replan">本次跳过模板并完整规划</param>
/// <param name="Attribution">用户确认的交付后差异原因</param>
internal sealed record MindPlanAction(string Action, string? PlanId = null, string? Operation = null,
    string? Workspace = null, string? Goal = null, string? Engine = null, string? TaskId = null,
    string? ProcedureId = null, int? Version = null, bool Replan = false, string? Attribution = null);

/// <summary>
/// 保存可撤销的检查点和只读任务
/// </summary>
internal sealed partial class MindStore
{
    /// <summary>
    /// 原子领取当前会话最后一条未失效的问题
    /// </summary>
    /// <param name="account">账号</param>
    /// <param name="conversation">会话</param>
    /// <param name="turn">轮次</param>
    /// <param name="text">待发送的正文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>领取是否成功</returns>
    internal Task<bool> ClaimCheckpointAsync(long account, string conversation, string turn, string text, CancellationToken ct) =>
        _db.ExecuteInWriteTransactionAsync(async (tx, token) =>
            await CheckMemoryFenceAsync(tx, account, token) && await tx.ExecuteAsync("""
            UPDATE mind_turns SET resume_generation=NULL WHERE account_id=$a AND conversation_id=$c
            AND turn_id=$id AND role='user' AND content=$text
            AND resume_generation=(SELECT auth_generation FROM mind_accounts WHERE account_id=$a)
            AND rowid=(SELECT MAX(rowid) FROM mind_turns WHERE account_id=$a AND conversation_id=$c AND role='user');
            """, p =>
        {
            p.AddWithValue("$a", account);
            p.AddWithValue("$c", conversation);
            p.AddWithValue("$id", turn);
            p.AddWithValue("$text", text);
        }, token) == 1, ct);

    /// <summary>
    /// 读取有界的执行依据与状态曲线
    /// </summary>
    /// <param name="account">账号</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>当前账号运行记录</returns>
    internal Task<JsonObject> OperationsAsync(long account, CancellationToken ct) =>
        _db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            if (!await CheckMemoryFenceAsync(tx, account, token))
            {
                return new JsonObject
                {
                    ["procedureMetrics"] = new JsonArray(), ["procedures"] = new JsonArray(), ["resumable"] = new JsonArray(), ["wakeTask"] = null,
                    ["reviews"] = new JsonArray(), ["plans"] = new JsonArray(), ["turns"] = new JsonArray(),
                    ["samples"] = new JsonArray()
                };
            }
            var resumable = await tx.QueryListAsync("""
                SELECT t.turn_id FROM mind_turns t JOIN mind_accounts a USING(account_id)
                WHERE t.account_id=$a AND t.role='user' AND t.resume_generation=a.auth_generation
                  AND t.rowid=(SELECT MAX(rowid) FROM mind_turns WHERE account_id=$a
                    AND conversation_id=t.conversation_id AND role='user') ORDER BY t.rowid DESC LIMIT 100;
                """, r => JsonValue.Create(r.GetString(0)), p => p.AddWithValue("$a", account), token);
            var turns = await tx.QueryListAsync("""
                SELECT brain_core_used,route_reason,duration_ms,created_at_ms FROM mind_turns
                WHERE account_id=$a AND role='assistant' AND route_reason IS NOT NULL ORDER BY rowid DESC LIMIT 30;
                """, r => new JsonObject
            {
                ["core"] = r.GetString(0), ["route"] = r.GetString(1), ["duration"] = r.GetInt64(2), ["time"] = r.GetInt64(3)
            }, p => p.AddWithValue("$a", account), token);
            var samples = await tx.QueryListAsync("""
                SELECT bucket,modulator,value FROM mind_samples WHERE account_id=$a AND bucket>=$start ORDER BY bucket;
                """, r => new JsonObject
            {
                ["minute"] = r.GetInt64(0), ["key"] = r.GetString(1), ["value"] = r.GetNullableDouble(2)
            }, p =>
            {
                p.AddWithValue("$a", account);
                p.AddWithValue("$start", NowMs() / 60000 - 59);
            }, token);
            var plans = await tx.QueryListAsync("""
                SELECT plan_id,workspace,goal,operation,stage,attempt,reason,step,summary,engine,COALESCE(task,''),
                    path,procedure_id,procedure_version,procedure_result,
                    (SELECT comparison FROM mind_reviews r WHERE r.account_id=mind_plans.account_id AND r.operation=mind_plans.operation),
                    (SELECT attribution FROM mind_reviews r WHERE r.account_id=mind_plans.account_id AND r.operation=mind_plans.operation)
                FROM mind_plans
                WHERE account_id=$a AND generation=(SELECT auth_generation FROM mind_accounts WHERE account_id=$a)
                ORDER BY stage IN ('completed','blocked','closed') ASC, updated_ms DESC,rowid DESC LIMIT 50;
                """, r => new JsonObject
            {
                ["id"] = r.GetString(0), ["workspace"] = r.GetString(1), ["goal"] = r.GetString(2),
                ["operation"] = r.GetString(3), ["stage"] = r.GetString(4), ["attempt"] = r.GetInt32(5),
                ["reason"] = r.GetString(6), ["step"] = r.GetInt32(7), ["summary"] = r.GetString(8), ["engine"] = r.GetString(9), ["task"] = r.GetString(10),
                ["path"] = r.GetString(11), ["procedureId"] = r.GetNullableString(12),
                ["version"] = r.GetNullableInt64(13), ["result"] = r.GetNullableString(14),
                ["comparison"] = r.GetNullableString(15), ["attribution"] = r.GetNullableString(16)
            }, p => p.AddWithValue("$a", account), token);
            var reviews = await tx.QueryListAsync("""
                SELECT p.engine,r.step,r.attempt,r.outcome,r.elapsed,r.time_ms,r.tokens,r.cost_decimal FROM mind_reviews r
                JOIN mind_plans p USING(account_id,plan_id) WHERE r.account_id=$a AND p.generation=(SELECT auth_generation FROM mind_accounts WHERE account_id=$a) ORDER BY r.rowid DESC LIMIT 30;
                """, r => new JsonObject
            {
                ["engine"] = r.GetString(0), ["step"] = r.GetInt32(1), ["attempt"] = r.GetInt32(2),
                ["outcome"] = r.GetString(3), ["elapsed"] = r.GetInt64(4), ["time"] = r.GetInt64(5),
                ["tokens"] = r.GetNullableInt64(6), ["cost"] = r.GetNullableString(7)
            }, p => p.AddWithValue("$a", account), token);
            return new JsonObject
            {
                ["procedureMetrics"] = await ProcedureMetricsAsync(tx, account, token),
                ["procedures"] = await ProceduresAsync(tx, account, token),
                ["resumable"] = new JsonArray(resumable.ToArray()),
                ["wakeTask"] = await tx.QueryScalarStringAsync("SELECT wake_task FROM mind_accounts WHERE account_id=$a;",
                    p => p.AddWithValue("$a", account), token),
                ["reviews"] = new JsonArray(reviews.ToArray()),
                ["plans"] = new JsonArray(plans.ToArray()), ["turns"] = new JsonArray(turns.ToArray()),
                ["samples"] = new JsonArray(samples.ToArray())
            };
        }, ct);

    /// <summary>
    /// 仅在本地生成有依赖顺序的待确认计划
    /// </summary>
    /// <param name="account">账号</param>
    /// <param name="generation">创建时授权代次</param>
    /// <param name="action">用户输入</param>
    /// <param name="dependency">核验后的工具与引擎版本</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>保存任务</returns>
    internal async Task DraftAsync(long account, int generation, MindPlanAction action, string? dependency, CancellationToken ct)
    {
        var workspace = action.Workspace?.Trim() ?? "";
        var steps = (action.Goal ?? "").Split(['\n', '；', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (workspace.Length is 0 or > 128 || workspace.Any(char.IsControl) || action.Engine is null || !MindProcedures.IsPlanEngine(action.Engine) ||
            steps.Length is 0 or > 4 || steps.Any(s => s.Length > 1024))
        {
            throw new MindApiException(400, "invalid_plan", "请检查工作区与步骤", "Check workspace and steps");
        }
        await _db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            if (!await CheckMemoryFenceAsync(tx, account, token))
            {
                throw StaleProcedure();
            }
            var selected = await MatchProcedureAsync(tx, account, generation, workspace, action.Engine,
                string.Join('\n', steps), dependency, action.Replan, token);
            var inserted = await tx.ExecuteAsync("""
                INSERT INTO mind_plans(account_id,plan_id,generation,workspace,goal,engine,operation,stage,attempt,
                    reason,updated_ms,path,procedure_id,procedure_version)
                SELECT $a,$id,auth_generation,$w,$goal,$engine,$op,'ready',0,'manual',$now,$path,$pid,$v
                FROM mind_accounts WHERE account_id=$a AND auth_generation=$g;
                """, p =>
            {
                p.AddWithValue("$a", account);
                p.AddWithValue("$g", generation);
                p.AddWithValue("$id", NewId("plan"));
                p.AddWithValue("$op", Guid.NewGuid().ToString("N"));
                p.AddWithValue("$w", workspace);
                p.AddWithValue("$goal", selected.Steps);
                p.AddWithValue("$engine", action.Engine);
                p.AddWithValue("$now", NowMs());
                p.AddWithValue("$path", selected.Path);
                p.AddWithValue("$pid", (object?)selected.Id ?? DBNull.Value);
                p.AddWithValue("$v", selected.Version == 0 ? DBNull.Value : selected.Version);
            }, token);
            return inserted == 1 ? inserted : throw StaleProcedure();
        }, ct);
    }

    /// <summary>
    /// 只在当前授权代次的已交付步骤上保存差异标志与一次人工归因
    /// </summary>
    /// <param name="account">当前账号</param>
    /// <param name="plan">已核对的计划</param>
    /// <param name="value">执行端比较结果或用户选择的原因</param>
    /// <param name="ct">取消信号</param>
    /// <returns>拒绝过期, 重放和没有变化证据的归因</returns>
    internal Task CompareDeliveryAsync(long account, JsonObject plan, string value, CancellationToken ct) =>
        _db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var comparison = value is "changed" or "unchanged";
            if (!await CheckMemoryFenceAsync(tx, account, token) || await tx.ExecuteAsync("""
                UPDATE mind_reviews SET comparison=CASE WHEN $compare THEN $value ELSE comparison END,
                    attribution=CASE WHEN $compare THEN NULL ELSE $value END
                WHERE account_id=$a AND operation=$op AND outcome='approved' AND attribution IS NULL
                    AND ($compare OR comparison='changed') AND time_ms BETWEEN $now-1800000 AND $now
                    AND EXISTS(SELECT 1 FROM mind_plans p JOIN mind_accounts a USING(account_id)
                    WHERE p.account_id=$a AND p.operation=$op AND p.generation=a.auth_generation AND p.stage='completed');
                """, p =>
            {
                p.AddWithValue("$a", account);
                p.AddWithValue("$op", plan["operation"]!.ToString());
                p.AddWithValue("$value", value);
                p.AddWithValue("$compare", comparison);
                p.AddWithValue("$now", NowMs());
            }, token) != 1)
            {
                throw new MindApiException(409, "stale_plan", "请核对交付状态和复核时限", "Check delivery status and review window");
            }
            return true;
        }, ct);

    /// <summary>
    /// 依据旧阶段与操作号执行一次状态转换
    /// </summary>
    /// <param name="account">账号</param>
    /// <param name="plan">原始计划</param>
    /// <param name="stage">新阶段</param>
    /// <param name="reason">转换原因</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="task">任务号</param>
    /// <param name="executor">派发时的执行者版本</param>
    /// <param name="summary">回执摘要</param>
    /// <param name="receipt">已绑定当前操作与工作区的执行端回执, 只记录终态用量</param>
    /// <returns>状态转换任务</returns>
    internal async Task MoveAsync(long account, JsonObject plan, string stage, string reason, CancellationToken ct,
        string? task = null, string? summary = null, string? executor = null, JsonObject? receipt = null)
    {
        await CommitWithFenceAsync(async (tx, token) =>
        {
            var linked = plan["procedureId"] is not null && plan["result"] is null;
            if (!await CheckMemoryFenceAsync(tx, account, token))
            {
                throw StaleProcedure();
            }
            var discarded = await tx.QueryScalarInt64Async("""
                SELECT COALESCE((SELECT discarded FROM mind_plans WHERE account_id=$a AND plan_id=$id
                    AND operation=$op AND stage=$stage),-1);
                """, p =>
            {
                p.AddWithValue("$a", account);
                p.AddWithValue("$id", plan["id"]!.ToString());
                p.AddWithValue("$op", plan["operation"]!.ToString());
                p.AddWithValue("$stage", plan["stage"]!.ToString());
            }, token);
            if (discarded < 0)
            {
                throw new MindApiException(409, "stale_plan", "计划已更新", "Stale plan");
            }
            if (discarded == 1)
            {
                linked = false;
                if (stage == "review")
                {
                    stage = "blocked";
                    reason = "replan";
                    summary = null;
                }
            }
            if (linked && stage == "review" && !await RecordStepAsync(tx, account, plan, task!, token))
            {
                stage = "blocked";
                reason = "duplicate";
                summary = null;
            }
            var changed = await tx.ExecuteAsync("""
                UPDATE mind_plans SET stage=$next,reason=$why,updated_ms=$now,
                    executor=CASE WHEN $next='sending' THEN $executor ELSE executor END,
                    started_ms=CASE WHEN $next='sending' THEN $now ELSE started_ms END,
                    task=CASE WHEN $next='ready' THEN NULL ELSE COALESCE($task,task) END,
                    discarded=CASE WHEN $next='ready' THEN 0 ELSE discarded END,
                    path=CASE WHEN $why='redo' THEN 'replan' ELSE path END,
                    summary=CASE WHEN $next='ready' THEN '' ELSE COALESCE($summary,summary) END,
                    step=step+($why='next'),attempt=CASE WHEN $why='next' THEN 0 ELSE attempt+($why='redo') END,
                    operation=CASE WHEN $next='ready' THEN $new ELSE operation END
                WHERE account_id=$a AND plan_id=$id AND operation=$op AND stage=$old
                    AND generation=(SELECT auth_generation FROM mind_accounts WHERE account_id=$a)
                    AND ($next!='sending' OR NOT EXISTS(SELECT 1 FROM mind_plans b
                        WHERE b.account_id=$a AND b.workspace=$w AND b.stage IN ('sending','tracking','unknown')));
                """, p =>
            {
                p.AddWithValue("$a", account);
                p.AddWithValue("$id", plan["id"]!.ToString());
                p.AddWithValue("$op", plan["operation"]!.ToString());
                p.AddWithValue("$w", plan["workspace"]!.ToString());
                p.AddWithValue("$old", plan["stage"]!.ToString());
                p.AddWithValue("$new", Guid.NewGuid().ToString("N"));
                p.AddWithValue("$next", stage);
                p.AddWithValue("$why", reason);
                p.AddWithValue("$now", NowMs());
                p.AddWithValue("$task", (object?)task ?? DBNull.Value);
                p.AddWithValue("$executor", (object?)executor ?? DBNull.Value);
                p.AddWithValue("$summary", (object?)summary ?? DBNull.Value);
            }, token);
            if (changed != 1)
            {
                throw new MindApiException(409, "stale_plan", "计划已更新或工作区正忙", "Stale plan or busy workspace");
            }
            if (receipt is not null && stage is "review" or "failed" or "blocked")
            {
                var cost = MindCortexService.ValidCost(receipt["costDecimal"]?.ToString());
                var tokens = MindCortexService.ReportedTokens(receipt["promptTokens"]?.GetValue<int>(), receipt["completionTokens"]?.GetValue<int>());
                await tx.ExecuteAsync("""
                    UPDATE mind_reviews SET cost_decimal=$cost,tokens=$tokens WHERE account_id=$a AND operation=$op;
                    """, p =>
                {
                    p.AddWithValue("$a", account);
                    p.AddWithValue("$op", plan["operation"]!.ToString());
                    p.AddWithValue("$cost", (object?)cost ?? DBNull.Value);
                    p.AddWithValue("$tokens", (object?)tokens ?? DBNull.Value);
                }, token);
            }
            if (linked)
            {
                await RecordFeedbackAsync(tx, account, plan, stage, reason, token);
            }
            return changed;
        }, ct);
        plan["stage"] = stage;
    }
}

/// <summary>
/// 前台限定的只读计划与检查点处理
/// </summary>
internal sealed partial class MindCortexService
{
    /// <summary>
    /// 只保留相同渠道和模型的最近连续上下文
    /// </summary>
    /// <param name="history">历史消息</param>
    /// <param name="core">实际通道</param>
    /// <returns>筛选结果</returns>
    internal static MindTurnDto[] RecentForCore(MindTurnDto[] history, string core) =>
        history.Reverse().TakeWhile(t => t.BrainCoreUsed == core).Take(8).Reverse().ToArray();

    /// <summary>
    /// 一次用户操作只允许推进一个阶段
    /// </summary>
    /// <param name="account">当前账号</param>
    /// <param name="trace">在途标识</param>
    /// <param name="action">请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>操作任务</returns>
    internal async Task PlanAsync(long account, string trace, MindPlanAction action, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(trace))
        {
            throw new MindApiException(403, "trace_required", "需要前台操作", "Foreground request required");
        }
        var (generation, _) = await _store.EnsureAccountInitializedAsync(account, false, ct);
        if (action.Action is "enableWake" or "disableWake")
        {
            var current = await _store.WakeTaskAsync(account, ct);
            var start = action.Action == "enableWake";
            if (start != (current is null))
            {
                return;
            }
            var taskId = current ?? MindStore.NewId("soma");
            var client = _sdk.WithCallerTrace(trace);
            try
            {
                if (start)
                {
                    await client.UpsertTaskAsync(new(taskId, "MistyBerry Mind · Soma CPU", "running", Cancellable: true), ct);
                }
                var changed = await _store.SetWakeTaskAsync(account, generation, current, start ? taskId : null, ct);
                if (!start || !changed)
                {
                    await client.UpsertTaskAsync(new(taskId, "MistyBerry Mind · Soma CPU", "cancelled"), ct);
                }
                if (!changed)
                {
                    throw new MindApiException(409, "stale_task", "任务已变化", "Task changed");
                }
            }
            catch (MistyBerrySdkException)
            {
                throw new MindApiException(403, "task_denied", "请检查任务权限", "Check task permissions");
            }
            return;
        }
        if (action.Action is "enable" or "pause" or "correct" or "forget")
        {
            if (action.Action == "enable")
            {
                await _store.RefreshProceduresAsync(account, await ProcedureDependenciesAsync(trace, ct, refresh: true), ct);
            }
            await _store.ChangeProcedureAsync(account, action, ct);
            return;
        }
        if (action.Action == "draft")
        {
            string? dependency = null;
            var goal = string.Join('\n', (action.Goal ?? "").Split(['\n', '；', ';'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            if (!action.Replan && MindProcedures.Template(goal) is not null)
            {
                var available = await ProcedureDependenciesAsync(trace, ct);
                await _store.RefreshProceduresAsync(account, available, ct);
                dependency = available?.GetValueOrDefault(action.Engine ?? "");
            }
            await _store.DraftAsync(account, generation, action, dependency, ct);
            return;
        }
        var data = await OperationsAsync(account, trace, ct, refresh: action.Action == "send");
        var plan = data["plans"]!.AsArray().OfType<JsonObject>().FirstOrDefault(x =>
            x["id"]!.ToString() == action.PlanId && x["operation"]!.ToString() == action.Operation);
        var stale = new MindApiException(409, "stale_plan", "请刷新计划", "Refresh the plan");
        if (plan is null)
        {
            throw stale;
        }
        var stage = plan["stage"]!.ToString();
        var goals = plan["goal"]!.ToString().Split('\n');
        var index = plan["step"]!.GetValue<int>();
        if (action.Action == "approve" && stage == "review")
        {
            var last = index + 1 == goals.Length;
            await _store.MoveAsync(account, plan, last ? "completed" : "ready", last ? "approved" : "next", ct);
            return;
        }
        if (action.Action == "redo" && stage is "review" or "failed" && plan["attempt"]!.GetValue<int>() == 0)
        {
            await _store.MoveAsync(account, plan, "ready", "redo", ct);
            return;
        }
        if (action.Action == "close" && stage is "ready" or "review" or "failed")
        {
            await _store.MoveAsync(account, plan, "closed", "dismissed", ct);
            return;
        }
        var compare = action.Action == "compare" && stage == "completed" && plan["attribution"] is null;
        if (action.Action == "attribute" && stage == "completed" && action.Attribution is "format" or "scope" or "rework" or "rollback")
        {
            await _store.CompareDeliveryAsync(account, plan, action.Attribution, ct);
            return;
        }
        var send = action.Action == "send" && stage == "ready";
        var reconcile = action.Action == "reconcile" && stage is "unknown" or "sending" &&
            action.TaskId is { Length: > 4 and <= 128 } && action.TaskId.StartsWith("dsp_", StringComparison.Ordinal) &&
            action.TaskId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
        if (!compare && !send && !reconcile && !(action.Action == "check" && stage == "tracking"))
        {
            throw stale;
        }
        var workspace = plan["workspace"]!.ToString();
        var args = new JsonObject();
        if (send)
        {
            var pulse = await CollectSystemPulseAsync(account, trace, ct: ct, forceRefresh: true);
            var (_, gate) = await _store.GetSomaSnapshotAsync(account, false, pulse.PresenceState, ct: ct);
            if (pulse.DiskCount is null || !gate.AllowSubagentDispatch || pulse.PresenceState != "active" || pulse.CpuPercent >= 90 ||
                pulse.MaxTemperatureCelsius >= 82 || !pulse.AvailableCliEngines.Contains(plan["engine"]!.ToString()))
            {
                throw new MindApiException(409, "dispatch_paused", "派工已暂停", "Dispatch paused");
            }
            args["engine"] = plan["engine"]!.ToString();
            args["mode"] = "read-only-analysis";
            args["operationId"] = action.Operation;
            args["prompt"] = goals[index];
            args["workspaceId"] = workspace;
            await _store.MoveAsync(account, plan, "sending", "confirmed", ct,
                executor: pulse.CliVersions?.FirstOrDefault(v => v.StartsWith(args["engine"]!.ToString() + " ", StringComparison.Ordinal)));
        }
        else
        {
            args["taskId"] = reconcile ? action.TaskId : plan["task"]!.ToString();
        }
        var invoked = false;
        try
        {
            var tool = send ? "agent.tasks.create" : "agent.tasks.status";
            var client = _sdk.WithCallerTrace(trace);
            var scope = new JsonObject
            {
                ["purpose"] = tool,
                ["argumentDigest"] = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(args.ToJsonString())))
            };
            var ticket = await client.IssueMcpTicketAsync(new MistyBerrySdkMcpTicketIssueRequest(
                MindStore.NewId("batch"), [tool], scope.ToJsonString(), MaxCalls: 1, TtlSeconds: 60), ct);
            invoked = true;
            var rpc = await InvokeOnceAsync(client, ticket, new MistyBerrySdkMcpRpcRequest("2.0", "1", "tools/call",
                new JsonObject { ["name"] = tool, ["arguments"] = args.DeepClone() }), ct);
            var receipt = rpc.Result?["isError"]?.GetValue<bool>() != true &&
                JsonNode.Parse(rpc.Result?["content"]?[0]?["text"]?.GetValue<string>() ?? "{}") is JsonObject body
                ? body : throw new InvalidDataException();
            var task = receipt["taskId"]?.GetValue<string>();
            if (task is not { Length: > 4 and <= 128 } || !task.StartsWith("dsp_", StringComparison.Ordinal) ||
                task.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')) ||
                !send && task != args["taskId"]!.ToString() || receipt["operationId"]?.ToString() != action.Operation ||
                receipt["engine"] is { } engine && engine.ToString() != plan["engine"]!.ToString() ||
                receipt["workspaceId"]?.ToString() != workspace || receipt["mode"]?.ToString() != "read-only-analysis")
            {
                throw new InvalidDataException();
            }
            if (compare)
            {
                if (receipt["status"]?.ToString() != "completed" || receipt["comparison"]?.ToString() is not ("changed" or "unchanged"))
                {
                    throw stale;
                }
                await _store.CompareDeliveryAsync(account, plan, receipt["comparison"]!.ToString(), ct);
                return;
            }
            if (plan["procedureId"] is not null && plan["result"] is null)
            {
                await _store.RefreshProceduresAsync(account, await ProcedureDependenciesAsync(trace, ct), ct);
            }
            var status = receipt["status"]?.GetValue<string>();
            var summary = receipt["summary"]?.GetValue<string>();
            var next = status switch
            {
                "running" or "queued" => "tracking",
                "completed" when MindProcedures.Verify(plan, receipt) => "review",
                "completed" => "blocked",
                "failed" or "cancelled" => "failed",
                _ => throw new InvalidDataException()
            };
            await _store.MoveAsync(account, plan, next, next == "blocked" ? "invalid_receipt" : status!, ct, task,
                next == "review" ? summary : null, receipt: receipt);
        }
        catch (Exception ex) when (ex is MistyBerrySdkException or IOException or HttpRequestException or InvalidOperationException
            or JsonException or InvalidDataException or OperationCanceledException or FormatException or ArgumentException)
        {
            if (!compare && (send || plan["procedureId"] is not null && plan["result"] is null))
            {
                await _store.MoveAsync(account, plan, !send || invoked ? "unknown" : "failed",
                    invoked ? "unconfirmed" : "ticket_denied", CancellationToken.None);
            }
            throw new MindApiException(502, "unconfirmed", "未取得可信回执，请核对 Agent", "Unconfirmed receipt, check Agent");
        }
    }

    /// <summary>
    /// 核验单次调用, 只有有效的相册交付引用保留原票据供内核二次核权
    /// </summary>
    /// <param name="client">前台在途客户端</param>
    /// <param name="ticket">单次工具票据</param>
    /// <param name="request">绑定参数的调用</param>
    /// <param name="ct">调用取消</param>
    /// <returns>通过关联检查的工具回执</returns>
    private static async Task<MistyBerrySdkMcpRpcResponse> InvokeOnceAsync(IMistyBerryKernelSdkClient client,
        MistyBerrySdkMcpTicketIssueResponse ticket, MistyBerrySdkMcpRpcRequest request, CancellationToken ct)
    {
        var pendingRedemption = false;
        try
        {
            var rpc = await client.InvokeMcpRpcAsync(request, ticket.SignedToken, ct);
            if (rpc.Id != request.Id || rpc.Jsonrpc != "2.0" || rpc.Error is not null ||
                rpc.Result is not JsonObject body || body["isError"]?.GetValue<bool>() == true)
            {
                throw new InvalidOperationException();
            }
            if (ticket.AllowedTools is ["media.search"] && body["content"]?[0]?["text"] is JsonValue raw &&
                raw.TryGetValue<string>(out var text) && JsonNode.Parse(text) is JsonObject result)
            {
                // ConfirmMediaAsync 在用户打开画廊时再次核对已用过一次的原票据, 不增发或续期。
                pendingRedemption = Guid.TryParseExact(result["reference"]?.ToString(), "N", out _);
            }
            return rpc;
        }
        finally
        {
            if (!pendingRedemption)
            {
                await ReturnTicketAsync(client, ticket);
            }
        }
    }

    /// <summary>
    /// 用独立短时限归还票据, 断连时由内核按原期限失效
    /// </summary>
    /// <param name="client">持有原在途身份的客户端</param>
    /// <param name="ticket">当前操作单独申请的短票</param>
    /// <returns>回收尝试完成任务</returns>
    private static async Task ReturnTicketAsync(IMistyBerryKernelSdkClient client, MistyBerrySdkMcpTicketIssueResponse ticket)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            await client.RevokeMcpTicketAsync(ticket.TicketId, timeout.Token);
        }
        catch (Exception ex) when (ex is MistyBerrySdkException or HttpRequestException or IOException or OperationCanceledException)
        {
            // 由内核限制次数和期限, 清理失败不能重发已有副作用的任务。
        }
    }

    /// <summary>
    /// 校验单轮费用, 无法确认的金额保留为空
    /// </summary>
    /// <param name="raw">供应方报告的十进制美元文本</param>
    /// <returns>合法费用或空值</returns>
    internal static string? ValidCost(string? raw) =>
        raw is { Length: > 0 and <= 28 } && decimal.TryParse(raw, System.Globalization.NumberStyles.AllowDecimalPoint,
            System.Globalization.CultureInfo.InvariantCulture, out _) ? raw : null;

    /// <summary>
    /// 仅在输入输出均合法时汇总本轮用量
    /// </summary>
    /// <param name="input">输入令牌</param>
    /// <param name="output">输出令牌</param>
    /// <returns>可表示的总量或未知</returns>
    internal static int? ReportedTokens(int? input, int? output) =>
        input >= 0 && output >= 0 && input <= int.MaxValue - output ? input + output : null;
}
