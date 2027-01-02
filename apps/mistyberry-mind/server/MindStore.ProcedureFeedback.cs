using System.Text.Json.Nodes;
using MistyBerry.Sqlite;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 在原计划事务内登记回执和复核结果, 使重复投递无法提高流程得分
/// </summary>
internal sealed partial class MindStore
{
    /// <summary>
    /// 登记首次收到的可信任务号, 一个任务不可跨步骤或跨流程重复使用
    /// </summary>
    /// <param name="tx">计划写事务</param>
    /// <param name="account">授权账号</param>
    /// <param name="plan">当前计划</param>
    /// <param name="task">回执中的任务标识</param>
    /// <param name="ct">操作取消令牌</param>
    /// <returns>是否首次登记</returns>
    private static async Task<bool> RecordStepAsync(SqliteWriteSession tx, long account, JsonObject plan, string task, CancellationToken ct) =>
        await tx.ExecuteAsync("""
            INSERT INTO mind_procedure_steps(account_id,task,operation,plan_id,step)
            VALUES($a,$task,$op,$id,$step) ON CONFLICT DO NOTHING;
            """, p =>
        {
            p.AddWithValue("$a", account);
            p.AddWithValue("$task", task);
            p.AddWithValue("$op", plan["operation"]!.ToString());
            p.AddWithValue("$id", plan["id"]!.ToString());
            p.AddWithValue("$step", plan["step"]!.GetValue<int>());
        }, ct) == 1;

    /// <summary>
    /// 最后一步通过才计入一次成功, 返工或无法校验立即终止该版本, 不影响其他工作区
    /// </summary>
    /// <param name="tx">已有回执和复核决定的计划事务</param>
    /// <param name="account">授权账号</param>
    /// <param name="plan">原计划与版本</param>
    /// <param name="stage">新状态</param>
    /// <param name="reason">状态变更原因</param>
    /// <param name="ct">操作取消令牌</param>
    /// <returns>流程反馈更新任务</returns>
    private async Task RecordFeedbackAsync(SqliteWriteSession tx, long account, JsonObject plan, string stage, string reason,
        CancellationToken ct)
    {
        var result = stage switch
        {
            "completed" => "approved",
            "failed" or "unknown" or "blocked" => reason == "duplicate" ? "duplicate" : "failed",
            "ready" when reason == "redo" => "redo",
            "closed" when plan["stage"]!.ToString() == "review" => "redo",
            _ => null
        };
        if (result is null)
        {
            return;
        }
        var id = plan["procedureId"]!.ToString();
        var version = plan["version"]!.GetValue<long>();
        var now = NowMs();
        var success = result == "approved";
        var recorded = await tx.ExecuteAsync("""
            UPDATE mind_plans SET procedure_result=$result,feedback_path=$path,feedback_elapsed=(
                SELECT SUM(elapsed) FROM mind_reviews WHERE account_id=$a AND plan_id=$plan)
            WHERE account_id=$a AND plan_id=$plan AND procedure_id=$id AND procedure_version=$v AND procedure_result IS NULL;
            """, p =>
        {
            p.AddWithValue("$a", account);
            p.AddWithValue("$plan", plan["id"]!.ToString());
            p.AddWithValue("$id", id);
            p.AddWithValue("$v", version);
            p.AddWithValue("$result", result);
            p.AddWithValue("$path", plan["path"]!.ToString());
        }, ct);
        if (recorded != 1)
        {
            throw StaleProcedure();
        }
        if (!success)
        {
            await tx.ExecuteAsync("""
                UPDATE mind_procedures SET stage='paused',reason=$why,updated_ms=$now
                WHERE account_id=$a AND procedure_id=$id AND version=$v AND stage!='paused';
                """, p =>
            {
                p.AddWithValue("$a", account);
                p.AddWithValue("$id", id);
                p.AddWithValue("$v", version);
                p.AddWithValue("$why", result);
                p.AddWithValue("$now", now);
            }, ct);
            await AdvanceMemoryFenceAsync(tx, account, ct);
            return;
        }

        var samples = await tx.QuerySingleOrDefaultAsync("""
            SELECT COUNT(*),COUNT(*) FILTER(WHERE path='compare'),
                COUNT(*) FILTER(WHERE plan_id=$plan)
            FROM mind_procedure_evidence
            WHERE account_id=$a AND procedure_id=$id AND procedure_version=$v AND procedure_result='approved';
            """, r => (Total: r.GetInt32(0), Comparisons: r.GetInt32(1), ThisPlan: r.GetInt32(2)), p =>
        {
            p.AddWithValue("$a", account);
            p.AddWithValue("$plan", plan["id"]!.ToString());
            p.AddWithValue("$id", id);
            p.AddWithValue("$v", version);
        }, ct);
        if (samples.ThisPlan != 1)
        {
            throw StaleProcedure();
        }
        var eligible = samples.Total >= 3 && samples.Comparisons > 0;
        var changed = await tx.ExecuteAsync("""
            UPDATE mind_procedures SET updated_ms=$now,
                stage=CASE WHEN stage='enabled' THEN stage ELSE $next END,
                reason=CASE WHEN stage='enabled' THEN reason ELSE $why END
            WHERE account_id=$a AND procedure_id=$id AND version=$v AND stage!='paused' AND expires_ms>$now;
            """, p =>
        {
            p.AddWithValue("$a", account);
            p.AddWithValue("$id", id);
            p.AddWithValue("$v", version);
            p.AddWithValue("$now", now);
            p.AddWithValue("$next", eligible ? "eligible" : "observing");
            p.AddWithValue("$why", eligible ? "verified" : samples.Total >= 2 ? "shadow" : "collecting");
        }, ct);
        if (changed != 1)
        {
            throw StaleProcedure();
        }
        await AdvanceMemoryFenceAsync(tx, account, ct);
    }

    /// <summary>
    /// 按任务, 执行环境, 流程版本和实际路径汇总独立回执, 不为未上报费用和令牌伪造零值
    /// </summary>
    /// <param name="tx">已核验水位的读取事务</param>
    /// <param name="account">在途账号</param>
    /// <param name="ct">请求取消令牌</param>
    /// <returns>最近的分组对照样本</returns>
    private static async Task<JsonArray> ProcedureMetricsAsync(SqliteWriteSession tx, long account, CancellationToken ct)
    {
        var rows = await tx.QueryListAsync("""
            SELECT m.procedure_id,m.version,m.template,m.engine,m.dependency,e.path,
                COUNT(*),COUNT(*) FILTER(WHERE e.procedure_result='approved'),
                COUNT(*) FILTER(WHERE e.procedure_result='redo'),SUM(e.elapsed),
                COUNT(*) FILTER(WHERE e.procedure_result IN ('failed','duplicate')),
                CASE WHEN COUNT(*)=COUNT(u.tokens) THEN SUM(u.tokens) END,
                CASE WHEN COUNT(*)=COUNT(u.cost) THEN SUM(u.cost) END
            FROM mind_procedures m JOIN mind_procedure_evidence e
                ON e.account_id=m.account_id AND e.procedure_id=m.procedure_id AND e.procedure_version=m.version
            LEFT JOIN (
                SELECT account_id, plan_id,
                    CASE WHEN COUNT(*)=COUNT(tokens) THEN SUM(tokens) END tokens,
                    CASE WHEN COUNT(*)=COUNT(cost_decimal) THEN SUM(CAST(cost_decimal AS REAL)) END cost
                FROM mind_reviews WHERE account_id=$a GROUP BY account_id, plan_id
            ) u ON u.account_id=e.account_id AND u.plan_id=e.plan_id
            WHERE m.account_id=$a AND m.generation=(SELECT auth_generation FROM mind_accounts WHERE account_id=$a)
            GROUP BY m.procedure_id,m.version,e.path
            ORDER BY MAX(e.updated_ms) DESC,m.procedure_id,m.version DESC,e.path LIMIT 100;
            """, r => new JsonObject
        {
            ["procedureId"] = r.GetString(0), ["version"] = r.GetInt32(1), ["taskType"] = r.GetString(2),
            ["engine"] = r.GetString(3), ["dependency"] = r.GetString(4), ["path"] = r.GetString(5),
            ["samples"] = r.GetInt32(6), ["approved"] = r.GetInt32(7), ["rework"] = r.GetInt32(8),
            ["elapsedMs"] = r.GetNullableInt64(9), ["failed"] = r.GetInt32(10),
            ["tokens"] = r.GetNullableInt64(11), ["costUsd"] = r.GetNullableDouble(12)
        }, p => p.AddWithValue("$a", account), ct);
        return new JsonArray(rows.ToArray());
    }
}
