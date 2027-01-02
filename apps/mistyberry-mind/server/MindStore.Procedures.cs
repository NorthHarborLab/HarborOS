using System.Text.Json.Nodes;
using MistyBerry.Sqlite;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 只读流程版本控制, 证据索引和按任务幂等反馈
/// </summary>
internal sealed partial class MindStore
{
    /// <summary>
    /// 仅已有流程的账号需要核对外部工具
    /// </summary>
    /// <param name="account">当前账号</param>
    /// <param name="ct">查询取消令牌</param>
    /// <returns>是否已有流程</returns>
    internal async Task<bool> HasProceduresAsync(long account, CancellationToken ct) =>
        await _db.QueryScalarInt64Async("SELECT EXISTS(SELECT 1 FROM mind_procedures WHERE account_id=$a);",
            p => p.AddWithValue("$a", account), ct) == 1;

    /// <summary>
    /// 确认撤权时移除所有流程, 工具变化或证据缺失时暂停并拒绝旧快照
    /// </summary>
    /// <param name="account">授权账号</param>
    /// <param name="available">本次实测的引擎依赖, 空引用表示撤权</param>
    /// <param name="ct">查询取消令牌</param>
    /// <returns>清理任务</returns>
    internal Task RefreshProceduresAsync(long account, Dictionary<string, string>? available, CancellationToken ct) =>
        CommitWithFenceAsync(async (tx, token) =>
        {
            if (!await CheckMemoryFenceAsync(tx, account, token))
            {
                return 0;
            }
            var now = NowMs();
            int changed;
            if (available is null)
            {
                changed = await tx.ExecuteAsync("""
                    UPDATE mind_plans SET summary='' WHERE account_id=$a AND procedure_id IS NOT NULL;
                    DELETE FROM mind_procedures WHERE account_id=$a;
                    """, p => p.AddWithValue("$a", account), token);
            }
            else
            {
                changed = await tx.ExecuteAsync("""
                    UPDATE mind_procedures AS m SET stage='paused',updated_ms=$now,
                       reason=CASE WHEN expires_ms<=$now OR updated_ms<=$idle THEN 'expired' ELSE 'changed' END
                    WHERE account_id=$a AND stage!='paused' AND (
                        expires_ms<=$now OR updated_ms<=$idle OR generation!=(SELECT auth_generation FROM mind_accounts WHERE account_id=$a)
                        OR dependency!=CASE engine WHEN 'agy' THEN $agy WHEN 'codex' THEN $codex
                            WHEN 'opencode' THEN $open WHEN 'deepseek-harness' THEN $deep WHEN 'cursor' THEN $cursor ELSE '' END
                        OR (stage IN ('eligible','enabled') AND (
                            SELECT COUNT(*) FROM mind_procedure_evidence e
                            WHERE e.account_id=m.account_id AND e.procedure_id=m.procedure_id
                              AND e.procedure_version=m.version AND e.procedure_result='approved')<3));
                    """, p =>
                {
                    p.AddWithValue("$a", account);
                    p.AddWithValue("$now", now);
                    p.AddWithValue("$idle", now - 14L * 86400000);
                    p.AddWithValue("$agy", available.GetValueOrDefault("agy", ""));
                    p.AddWithValue("$codex", available.GetValueOrDefault("codex", ""));
                    p.AddWithValue("$open", available.GetValueOrDefault("opencode", ""));
                    p.AddWithValue("$deep", available.GetValueOrDefault("deepseek-harness", ""));
                    p.AddWithValue("$cursor", available.GetValueOrDefault("cursor", ""));
                }, token);
            }
            if (changed > 0)
            {
                await AdvanceMemoryFenceAsync(tx, account, token);
            }
            return changed;
        }, ct);

    /// <summary>
    /// 返回本账号每个流程的最新版本, 使用仍能追溯到人工批准的独立任务统计证据
    /// </summary>
    /// <param name="tx">已核对账号水位的读取事务</param>
    /// <param name="account">授权账号</param>
    /// <param name="token">读取取消令牌</param>
    /// <returns>有界的流程卡片</returns>
    private static async Task<JsonArray> ProceduresAsync(SqliteWriteSession tx, long account, CancellationToken token)
    {
        var rows = await tx.QueryListAsync("""
            SELECT m.procedure_id,m.version,m.workspace,m.engine,m.template,m.stage,m.reason,
                m.expires_ms,m.dependency,
                COUNT(*) FILTER(WHERE e.procedure_result='approved'),
                COUNT(*) FILTER(WHERE e.path='compare' AND e.procedure_result='approved'),
                COUNT(*) FILTER(WHERE e.procedure_result IN ('failed','redo','duplicate')),
                COUNT(*) FILTER(WHERE e.path='reuse' AND e.procedure_result='approved'),
                COALESCE(SUM(e.elapsed) FILTER(WHERE e.path='reuse'),0),
                COALESCE(SUM(e.elapsed) FILTER(WHERE e.path IN ('compare','manual')),0)
            FROM mind_procedures m LEFT JOIN mind_procedure_evidence e
              ON e.account_id=m.account_id AND e.procedure_id=m.procedure_id AND e.procedure_version=m.version
            WHERE m.account_id=$a AND m.generation=(SELECT auth_generation FROM mind_accounts WHERE account_id=$a)
              AND NOT EXISTS(SELECT 1 FROM mind_procedures n WHERE n.account_id=m.account_id
                AND n.procedure_id=m.procedure_id AND n.version>m.version)
            GROUP BY m.account_id,m.procedure_id,m.version
            HAVING COUNT(e.plan_id)>0 OR m.stage='paused'
            ORDER BY m.updated_ms DESC,m.rowid DESC LIMIT 50;
            """, r => new JsonObject
        {
            ["id"] = r.GetString(0), ["version"] = r.GetInt32(1), ["workspace"] = r.GetString(2),
            ["engine"] = r.GetString(3), ["template"] = MindProcedures.Steps(r.GetString(4)),
            ["stage"] = r.GetString(5), ["reason"] = r.GetString(6), ["expiresAtMs"] = r.GetInt64(7),
            ["dependency"] = r.GetString(8), ["successes"] = r.GetInt32(9), ["comparisons"] = r.GetInt32(10),
            ["failures"] = r.GetInt32(11), ["uses"] = r.GetInt32(12),
            ["reuseMs"] = r.GetInt64(13), ["baselineMs"] = r.GetInt64(14)
        }, p => p.AddWithValue("$a", account), token);
        return new JsonArray(rows.ToArray());
    }

    /// <summary>
    /// 仅允许在当前版本执行人工启停, 纠错和删除, 删除同时清除历史版本引用
    /// </summary>
    /// <param name="account">授权账号</param>
    /// <param name="action">前台选择的流程和版本</param>
    /// <param name="ct">操作取消令牌</param>
    /// <returns>版本变更任务</returns>
    internal Task ChangeProcedureAsync(long account, MindPlanAction action, CancellationToken ct) =>
        CommitWithFenceAsync(async (tx, token) =>
        {
            var id = action.ProcedureId ?? "";
            var version = action.Version ?? 0;
            var enable = action.Action == "enable";
            var now = NowMs();
            if (!await CheckMemoryFenceAsync(tx, account, token) ||
                await tx.QueryScalarInt64Async("""
                    SELECT COALESCE(MAX(version),0) FROM mind_procedures WHERE account_id=$a AND procedure_id=$id
                      AND generation=(SELECT auth_generation FROM mind_accounts WHERE account_id=$a);
                    """, p =>
                {
                    p.AddWithValue("$a", account);
                    p.AddWithValue("$id", id);
                }, token) != version || version <= 0)
            {
                throw StaleProcedure();
            }
            var changed = action.Action == "forget"
                ? await tx.ExecuteAsync("DELETE FROM mind_procedures WHERE account_id=$a AND procedure_id=$id;", p =>
                {
                    p.AddWithValue("$a", account);
                    p.AddWithValue("$id", id);
                }, token)
                : await tx.ExecuteAsync("""
                    UPDATE mind_procedures SET stage=$stage,reason=$reason,updated_ms=$now
                    WHERE account_id=$a AND procedure_id=$id AND version=$v
                      AND (($stage='enabled' AND stage='eligible' AND expires_ms>$now)
                         OR ($stage='paused' AND stage!='paused'));
                    """, p =>
                {
                    p.AddWithValue("$a", account);
                    p.AddWithValue("$id", id);
                    p.AddWithValue("$v", version);
                    p.AddWithValue("$now", now);
                    p.AddWithValue("$stage", enable ? "enabled" : "paused");
                    p.AddWithValue("$reason", enable ? "enabled" : action.Action == "correct" ? "corrected" : "paused");
                }, token);
            if (changed == 0)
            {
                throw StaleProcedure();
            }
            await AdvanceMemoryFenceAsync(tx, account, token);
            return changed;
        }, ct);

    /// <summary>
    /// 统一拒绝过期流程操作, 不泄露其他账号的存在性
    /// </summary>
    /// <returns>提示客户端刷新的版本冲突</returns>
    private static MindApiException StaleProcedure() =>
        new(409, "stale_procedure", "流程已变化，请重新规划", "Procedure changed, replan this task");

    /// <summary>
    /// 为新草稿选取同范围流程, 首次和暂停后的新版本只能从完整规划开始
    /// </summary>
    /// <param name="tx">当前写事务</param>
    /// <param name="account">授权账号</param>
    /// <param name="generation">本次请求的授权代次</param>
    /// <param name="workspace">当前工作区</param>
    /// <param name="engine">用户指定的执行引擎</param>
    /// <param name="goal">完整的规范化任务目标</param>
    /// <param name="dependency">已核验依赖版本, 空表示无法验证</param>
    /// <param name="replan">用户要求本次重新规划</param>
    /// <param name="ct">操作取消令牌</param>
    /// <returns>本轮流程绑定, 对照策略与步骤</returns>
    private async Task<(string? Id, int Version, string Path, string Steps)> MatchProcedureAsync(
        SqliteWriteSession tx, long account, int generation, string workspace, string engine,
        string goal, string? dependency, bool replan, CancellationToken ct)
    {
        var template = MindProcedures.Template(goal);
        if (replan || dependency is null || template is null)
        {
            return (null, 0, replan ? "replan" : "manual", goal);
        }
        var now = NowMs();
        var current = await tx.QuerySingleOrDefaultAsync("""
            SELECT procedure_id,version,stage,reason,expires_ms,dependency FROM mind_procedures
            WHERE account_id=$a AND generation=$g AND workspace=$w AND engine=$e AND template=$t
            ORDER BY version DESC LIMIT 1;
            """, r => (Id: r.GetString(0), Version: r.GetInt32(1), Stage: r.GetString(2), Reason: r.GetString(3),
            Expires: r.GetInt64(4), Dependency: r.GetString(5)), p =>
        {
            p.AddWithValue("$a", account);
            p.AddWithValue("$g", generation);
            p.AddWithValue("$w", workspace);
            p.AddWithValue("$e", engine);
            p.AddWithValue("$t", template);
        }, ct);
        if (current.Id is null || current.Stage == "paused")
        {
            var id = current.Id ?? NewId("flow");
            var version = current.Version + 1;
            await tx.ExecuteAsync("""
                INSERT INTO mind_procedures(account_id,procedure_id,version,generation,workspace,engine,template,
                  dependency,stage,reason,expires_ms,updated_ms)
                VALUES($a,$id,$v,$g,$w,$e,$t,$d,'observing','collecting',$expires,$now);
                """, p =>
            {
                p.AddWithValue("$a", account);
                p.AddWithValue("$id", id);
                p.AddWithValue("$v", version);
                p.AddWithValue("$g", generation);
                p.AddWithValue("$w", workspace);
                p.AddWithValue("$e", engine);
                p.AddWithValue("$t", template);
                p.AddWithValue("$d", dependency);
                p.AddWithValue("$expires", now + 30L * 86400000);
                p.AddWithValue("$now", now);
            }, ct);
            return (id, version, "manual", goal);
        }
        if (current.Expires <= now || current.Dependency != dependency || !MindProcedures.Matches(template, goal))
        {
            return (null, 0, "replan", goal);
        }
        var path = current.Stage == "enabled" ? "reuse" :
            current.Reason == "shadow" || current.Stage == "eligible" ? "compare" : "manual";
        return (current.Id, current.Version, path, path == "reuse" ? MindProcedures.Steps(template) : goal);
    }
}
