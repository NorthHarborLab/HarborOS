using System.Globalization;
using System.Text.Json.Nodes;
using static MistyBerry.Mind.Server.MindWorkshopEndpoints;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 在明确目标和版本上处理本地资料与用户反馈
/// </summary>
internal sealed partial class GrowthSession
{
    /// <summary>
    /// 读取有界整数参数
    /// </summary>
    /// <param name="value">输入节点</param>
    /// <returns>整数参数</returns>
    private static int Number(JsonNode? value) =>
        value is JsonValue node && node.TryGetValue<int>(out var n) ? n : throw Invalid();

    /// <summary>
    /// 执行本次决定, 对目标版本变化和未知操作一律拒绝
    /// </summary>
    /// <param name="action">动作枚举</param>
    /// <param name="body">已确认的决定</param>
    /// <returns>事务操作任务</returns>
    internal async Task DecideAsync(string action, JsonObject body)
    {
        var id = Text(body["id"]);
        var choice = Text(body["choice"]);
        switch (action)
        {
            case "focus":
                var hours = Number(body["hours"]);
                if (hours is not (0 or 24 or 72 or 168))
                {
                    throw Invalid();
                }
                await RunAsync("UPDATE mind_accounts SET focus_start=$now,focus_end=$end,rest_until=0 WHERE account_id=$a;",
                    ("$end", hours == 0 ? 0 : now + hours * 3600000L));
                break;
            case "allowance":
                var limit = Number(body["limit"]);
                if (limit is < 0 or > 8)
                {
                    throw Invalid();
                }
                await RunAsync("""
                    INSERT INTO mind_growth_scopes(account_id,project_id,allowance) VALUES($a,$p,$limit)
                    ON CONFLICT(account_id,project_id) DO UPDATE SET allowance=$limit;
                    """, ("$limit", limit));
                if (limit == 0)
                {
                    await RunAsync("DELETE FROM mind_gym WHERE account_id=$a AND project_id=$p AND state IN ('queued','running');");
                }
                break;
            case "gym":
                if (choice is not ("timeout" or "budget" or "lock"))
                {
                    throw Invalid();
                }
                Require(await RunAsync("""
                    INSERT INTO mind_gym(account_id,project_id,replay_id,scenario,state,updated_ms)
                    SELECT $a,$p,$id,$choice,'queued',$now FROM mind_replays r
                    JOIN mind_replay_sources s USING(account_id,project_id,memory_id)
                    JOIN mind_growth_scopes g USING(account_id,project_id)
                    WHERE r.account_id=$a AND r.project_id=$p AND replay_id=$id AND r.memory_version=s.version
                     AND s.auth_generation=r.generation AND (s.expires_at_ms IS NULL OR s.expires_at_ms>$now) AND allowance>0
                     AND r.memory_id IN (SELECT memory_id FROM mind_memories WHERE account_id=$a AND locked=0)
                    ON CONFLICT(account_id,replay_id) DO UPDATE SET scenario=$choice,state='queued',updated_ms=$now
                    WHERE state NOT IN ('queued','running') OR updated_ms<$now-60000;
                    """, ("$id", id), ("$choice", choice)));
                break;
            case "archive":
            case "restore":
            case "purge":
                await ArchiveAsync(action, id, Number(body["version"]));
                break;
            case "save":
                await SaveAsync(body, id, choice);
                break;
            case "delete":
                await RunAsync("""
                    UPDATE mind_memories SET dismissed_version=version WHERE account_id=$a AND project_id=$p
                    AND memory_id IN (SELECT source FROM mind_library WHERE account_id=$a AND id=$id AND kind='digest');
                    """, ("$id", id));
                Require(await RunAsync("DELETE FROM mind_library WHERE account_id=$a AND project_id=$p AND id=$id;", ("$id", id)));
                break;
            case "star":
                Require(await RunAsync("UPDATE mind_library SET starred=1-starred WHERE account_id=$a AND project_id=$p AND id=$id;", ("$id", id)));
                break;
            case "propose":
            case "approve":
            case "reject":
            case "undo":
            case "reflect":
                await QuietAsync(action, id, choice);
                break;
            case "rate":
                await FeedbackAsync(Text(body["target"]), id, choice);
                break;
            case "reset":
                await RunAsync("""
                    DELETE FROM mind_drift WHERE account_id=$a;
                    UPDATE mind_accounts SET mood_until=0,mood_delta=0 WHERE account_id=$a;
                    UPDATE mind_persona_profiles SET drift_candor=0,drift_humor=0,drift_entropy=0,drift_empathy=0,
                        drift_proactivity=0 WHERE account_id=$a;
                    """);
                break;
            default:
                throw Invalid();
        }
    }

    /// <summary>
    /// 归档时使关联和旧版本失效, 还原时拒绝同名冲突或已删除的来源
    /// </summary>
    /// <param name="action">归档, 还原或删除</param>
    /// <param name="id">记忆编号</param>
    /// <param name="version">本次审阅版本</param>
    /// <returns>变更任务</returns>
    private async Task ArchiveAsync(string action, string id, int version)
    {
        var sql = action switch
        {
            "archive" => """
                UPDATE mind_memories SET status='archived',archived_ms=$now,updated_at_ms=$now,version=version+1
                WHERE account_id=$a AND memory_id=$id AND version=$v AND project_id=$p AND status='active' AND locked=0
                 AND (expires_at_ms IS NULL OR expires_at_ms>$now) AND (source_ref='manual-crystal' OR source_ref='explicit-chat'
                    OR source_ref GLOB 'explicit-chat:*') AND NOT EXISTS(SELECT 1 FROM mind_memories WHERE conflict_with=$id);
                """,
            "restore" => """
                UPDATE mind_memories AS m SET status='active',archived_ms=NULL,updated_at_ms=$now,version=version+1
                WHERE account_id=$a AND memory_id=$id AND version=$v AND project_id=$p AND status='archived'
                AND archived_ms BETWEEN $now-604800000+1 AND $now AND (expires_at_ms IS NULL OR expires_at_ms>$now)
                AND NOT EXISTS(SELECT 1 FROM mind_memories x WHERE x.account_id=$a AND x.project_id=$p
                    AND x.status<>'archived' AND x.title=m.title COLLATE NOCASE AND m.purpose=x.purpose);
                """,
            _ => "DELETE FROM mind_memories WHERE account_id=$a AND memory_id=$id AND project_id=$p AND status='archived' AND version=$v;"
        };
        Require(await RunAsync(sql, ("$id", id), ("$v", version)));
        if (action == "restore")
        {
            await RunAsync("""
                INSERT INTO mind_memory_evidence(account_id,memory_id,version,source_ref,recorded_at_ms)
                SELECT $a,memory_id,version,source_ref,$now FROM mind_memories WHERE account_id=$a AND memory_id=$id;
                """, ("$id", id));
        }
    }

    /// <summary>
    /// 私人档案只存逐条确认的原文摘录和手工校正值, 收藏只存动态引用
    /// </summary>
    /// <param name="body">已确认标题和正文</param>
    /// <param name="id">更正目标或被收藏来源</param>
    /// <param name="kind">档案, 随笔或收藏</param>
    /// <returns>持久化任务</returns>
    private async Task SaveAsync(JsonObject body, string id, string kind)
    {
        if (kind == "clip")
        {
            Require(await RunAsync("""
                INSERT OR IGNORE INTO mind_library(id,account_id,project_id,kind,title,body,source,source_version,created_ms)
                SELECT $new,$a,$p,'clip','','',memory_id,version,$now FROM mind_memories
                WHERE account_id=$a AND project_id=$p AND memory_id=$id AND version=$v AND status='active'
                 AND sensitivity='normal' AND locked=0 AND (expires_at_ms IS NULL OR expires_at_ms>$now)
                 AND (SELECT count(*) FROM mind_library WHERE account_id=$a)<128;
                """, ("$new", MindStore.NewId("clip")), ("$id", id), ("$v", Number(body["version"]))));
            return;
        }
        var text = Text(body["text"]);
        var title = Text(body["title"]);
        var excerpt = Text(body["excerpt"]);
        var day = Text(body["day"]);
        if (kind is not ("file" or "note") || title.Length is 0 or > 120 || text.Length is 0 or > 2000 ||
            kind == "file" && id.Length == 0 && excerpt.Length == 0 || excerpt.Length > 2000 || kind == "note" && excerpt.Length > 0 ||
            !DateOnly.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            throw Invalid();
        }
        Require(await RunAsync(id.Length == 0 ? """
            INSERT INTO mind_library(id,account_id,project_id,kind,title,body,day,excerpt,created_ms)
            SELECT $new,$a,$p,$k,$t,$b,$d,$e,$now WHERE (SELECT count(*) FROM mind_library WHERE account_id=$a)<128;
            """ : """
            UPDATE mind_library SET title=$t,body=$b,day=$d WHERE id=$id AND account_id=$a AND project_id=$p AND kind=$k;
            """, ("$id", id), ("$new", MindStore.NewId("entry")), ("$k", kind), ("$t", title), ("$b", text), ("$e", excerpt), ("$d", day)));
    }

    /// <summary>
    /// 将异议, 用户决定, 等待期和实际执行绑定到一次暂停通知的提案
    /// </summary>
    /// <param name="action">本次决定</param>
    /// <param name="id">不可复用提案编号</param>
    /// <param name="choice">用户理由或复盘结论</param>
    /// <returns>写入回执任务</returns>
    private async Task QuietAsync(string action, string id, string choice)
    {
        if (action == "propose")
        {
            if (choice.Length is < 2 or > 240)
            {
                throw Invalid();
            }
            await RunAsync("UPDATE mind_quiet_actions SET stage='expired' WHERE account_id=$a AND stage='waiting' AND created_ms<=$now-86400000;");
            Require(await RunAsync("""
                INSERT INTO mind_quiet_actions(account_id,id,generation,stage,created_ms,updated_ms,evidence,reason)
                SELECT $a,$id,auth_generation,'waiting',$now,$now,(SELECT count(*) FROM mind_delivery WHERE account_id=$a
                    AND priority<5 AND status='queued'),$reason FROM mind_accounts WHERE account_id=$a AND quiet_until<=$now
                AND NOT EXISTS(SELECT 1 FROM mind_quiet_actions WHERE account_id=$a AND stage='waiting');
                """, ("$id", MindStore.NewId("pause")), ("$reason", choice)));
            await RunAsync("""
                DELETE FROM mind_quiet_actions WHERE account_id=$a AND id NOT IN
                (SELECT id FROM mind_quiet_actions WHERE account_id=$a ORDER BY rowid DESC LIMIT 20);
                """);
            return;
        }
        if (action == "reflect")
        {
            if (choice.Length is < 2 or > 240)
            {
                throw Invalid();
            }
            Require(await RunAsync("""
                UPDATE mind_quiet_actions SET verdict=$text WHERE account_id=$a AND id=$id AND verdict IS NULL AND stage<>'waiting';
                """, ("$id", id), ("$text", choice)));
            return;
        }
        var undo = action == "undo";
        Require(await RunAsync("""
            UPDATE mind_quiet_actions SET stage=$stage,updated_ms=$now WHERE account_id=$a AND id=$id
                AND generation=(SELECT auth_generation FROM mind_accounts WHERE account_id=$a)
                AND (($undo=0 AND stage='waiting' AND ($stage='rejected' OR ($now>=created_ms+180000 AND $now<created_ms+86400000)))
                OR ($undo=1 AND stage='applied' AND updated_ms+86400000=(SELECT quiet_until FROM mind_accounts WHERE account_id=$a)
                    AND updated_ms+86400000>$now));
            """, ("$id", id), ("$undo", undo ? 1 : 0), ("$stage", undo ? "undone" : action == "approve" ? "applied" : "rejected")));
        if (action != "reject")
        {
            Require(await RunAsync("UPDATE mind_accounts SET quiet_until=$until WHERE account_id=$a;", ("$until", undo ? 0 : now + 86400000)));
        }
    }

    /// <summary>
    /// 一条已交付回执只能产生一次学习信号, 反馈不修改付费上限
    /// </summary>
    /// <param name="target">任务, 回复或整理建议</param>
    /// <param name="id">可复核的标识</param>
    /// <param name="choice">采纳, 返工, 节约或打扰</param>
    /// <returns>调节和记录任务</returns>
    private async Task FeedbackAsync(string target, string id, string choice)
    {
        if (choice is not ("useful" or "redo" or "saved" or "interrupt"))
        {
            throw Invalid();
        }
        var sql = target switch
        {
            "reply" => """
                UPDATE mind_turns SET rating=$c WHERE account_id=$a AND project_id=$p AND turn_id=$id AND rating IS NULL
                 AND role='assistant' AND rating_generation=(SELECT auth_generation FROM mind_accounts WHERE account_id=$a);
                """,
            "task" => """
                UPDATE mind_reviews SET feedback=$c WHERE account_id=$a AND operation=$id AND feedback IS NULL
                AND outcome NOT IN ('review','unknown') AND plan_id IN (SELECT plan_id FROM mind_plans WHERE account_id=$a AND workspace=$p AND generation=(SELECT auth_generation FROM mind_accounts WHERE account_id=$a));
                """,
            "digest" => """
                UPDATE mind_library SET review=$c WHERE account_id=$a AND project_id=$p AND id=$id AND review IS NULL AND kind='digest'
                 AND source IN (SELECT memory_id FROM mind_memories WHERE account_id=$a AND status='active'
                    AND (expires_at_ms IS NULL OR expires_at_ms>$now));
                """,
            _ => throw Invalid()
        };
        Require(await RunAsync(sql, ("$c", choice), ("$id", id)));
        var gain = choice switch { "useful" => 1, "saved" => 2, "redo" => -1, _ => -2 };
        await RunAsync("""
            INSERT INTO mind_growth_scopes(account_id,project_id,credits) VALUES($a,$p,$g)
            ON CONFLICT(account_id,project_id) DO UPDATE SET credits=MAX(-7,MIN(7,credits+$g));
            UPDATE mind_accounts SET mood_delta=$g*0.025,mood_until=$now+10800000 WHERE account_id=$a;
            UPDATE mind_persona_profiles SET
             drift_candor=MAX(-0.35,MIN(0.35,drift_candor*0.94+CASE WHEN $g<0 THEN 0.02 ELSE -0.01 END)),
             drift_humor=MAX(-0.35,MIN(0.35,drift_humor*0.94+$g*0.015)),
             drift_entropy=MAX(-0.35,MIN(0.35,drift_entropy*0.94+CASE WHEN $g=-1 THEN 0.03 ELSE 0 END)),
             drift_empathy=MAX(-0.35,MIN(0.35,drift_empathy*0.94+CASE WHEN $g=-2 THEN 0.04 ELSE 0.005 END)),
             drift_proactivity=MAX(-0.35,MIN(0.35,drift_proactivity*0.94+$g*0.025)),updated_at_ms=$now WHERE account_id=$a;
            INSERT INTO mind_drift SELECT $a,$now,$c,drift_candor,drift_humor,drift_entropy,drift_empathy,drift_proactivity
             FROM mind_persona_profiles WHERE account_id=$a;
            DELETE FROM mind_drift WHERE account_id=$a AND rowid NOT IN
              (SELECT rowid FROM mind_drift WHERE account_id=$a ORDER BY rowid DESC LIMIT 30);
            """, ("$c", choice), ("$g", gain));
    }
}
