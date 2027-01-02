using System.Text.Json.Nodes;
using MistyBerry.Sqlite;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 使历史关联, 隔离重演和事前预测共用记忆撤权与回滚水位
/// </summary>
internal sealed partial class MindStore
{
    /// <summary>
    /// 每次操作复核真实项目来源, 对并发修改只接受当前版本
    /// </summary>
    /// <param name="account">在途账号</param>
    /// <param name="project">规范化项目</param>
    /// <param name="en">初次初始化的语言偏好</param>
    /// <param name="body">为空时只读取</param>
    /// <param name="ct">请求取消令牌</param>
    /// <returns>提交后可以向当前用户展示的重演和复盘</returns>
    internal async Task<JsonObject> CompanionAsync(long account, string project, bool en, JsonObject? body, CancellationToken ct)
    {
        var (generation, _) = await EnsureAccountInitializedAsync(account, en, ct);
        return await CommitWithFenceAsync(async (tx, token) =>
        {
            if (!await CheckMemoryFenceAsync(tx, account, token))
            {
                throw RestoreMismatch();
            }
            var version = await tx.QueryScalarInt64Async("""
                SELECT companion_version FROM mind_accounts WHERE account_id=$a AND auth_generation=$g;
                """, p =>
            {
                p.AddWithValue("$a", account);
                p.AddWithValue("$g", generation);
            }, token);
            if (version < 1)
            {
                throw StaleCompanion();
            }
            var now = NowMs();
            var scope = FormattableString.Invariant($"replay-v1/{account}/{generation}/{project}");
            var key = FormattableString.Invariant($"{_db.FilePath}.{account}.shadow-key");
            if (body is not null)
            {
                if (body["version"] is not JsonValue value || !value.TryGetValue<long>(out var requested) || requested != version)
                {
                    throw StaleCompanion();
                }
                // 过期来源立即退出查询, 在下次显式写入时一并清理历史及关联预测, 释放项目容量
                await tx.ExecuteAsync("""
                    DELETE FROM mind_replays WHERE account_id=$a AND project_id=$p AND memory_id IN (
                        SELECT memory_id FROM mind_memories WHERE account_id=$a AND expires_at_ms<=$now);
                    """, p =>
                {
                    p.AddWithValue("$a", account);
                    p.AddWithValue("$p", project);
                    p.AddWithValue("$now", now);
                }, token);
                await ChangeReplayAsync(tx, account, project, generation, now, key, scope, body, token);
                await tx.ExecuteAsync("UPDATE mind_accounts SET companion_version=companion_version+1 WHERE account_id=$a;",
                    p => p.AddWithValue("$a", account), token);
                version++;
            }
            var sources = await tx.QueryListAsync("""
                SELECT memory_id,version,title,updated_at_ms FROM mind_replay_sources
                WHERE account_id=$a AND project_id=$p AND (expires_at_ms IS NULL OR expires_at_ms>$now)
                ORDER BY updated_at_ms DESC,memory_id;
                """, r => new JsonObject
            {
                ["id"] = r.GetString(0), ["version"] = r.GetInt32(1), ["title"] = r.GetString(2), ["updated"] = r.GetInt64(3)
            }, p =>
            {
                p.AddWithValue("$a", account);
                p.AddWithValue("$p", project);
                p.AddWithValue("$now", now);
            }, token);
            var rows = await ReplayRowsAsync(tx, account, project, now, token);
            var enabled = await ShadowEnabledAsync(tx, account, project, token);
            var state = new JsonObject
            {
                ["enabled"] = enabled, ["version"] = version, ["projectId"] = project, ["sources"] = new JsonArray(sources.ToArray())
            };
            try
            {
                using var journal = enabled || rows.Exists(x => x.Prediction is not null) ? new MindCompanionShadow(key, false) : null;
                state["rows"] = new JsonArray(rows.Select(x => x.Snapshot(scope, journal)).ToArray());
            }
            catch (MindApiException ex) when (ex.ErrorCode == "shadow_unavailable")
            {
                state["locked"] = true;
                state["rows"] = new JsonArray(rows.Select(x => x.Snapshot(scope, null)).ToArray());
            }
            if (body is not null)
            {
                await AdvanceMemoryFenceAsync(tx, account, token);
            }
            return state;
        }, ct);
    }

    /// <summary>
    /// 仅在当前项目和来源版本存续期间加载历史, 不可用记录不参与误差学习
    /// </summary>
    /// <param name="tx">已核验的私库事务</param>
    /// <param name="account">在途账号</param>
    /// <param name="project">项目键</param>
    /// <param name="now">当前时间戳</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>按最近记录优先排列的历史关联</returns>
    private static Task<List<MindCompanionEntry>> ReplayRowsAsync(SqliteWriteSession tx, long account,
        string project, long now, CancellationToken ct) => tx.QueryListAsync("""
            SELECT r.replay_id,r.created_ms,m.title,m.updated_at_ms,r.memory_id,r.memory_version,r.commit_hash,
                r.commit_date,r.incident,r.incident_date,r.samples,r.original,r.alternative,r.deadline_ms,
                j.prediction,j.decision,j.decided_ms
            FROM mind_replays r JOIN mind_replay_sources m USING(account_id,project_id,memory_id)
                LEFT JOIN mind_shadow_journal j USING(account_id,replay_id)
            WHERE r.account_id=$a AND r.project_id=$p AND r.generation=m.auth_generation AND m.version=r.memory_version
                AND (m.expires_at_ms IS NULL OR m.expires_at_ms>$now)
            ORDER BY r.created_ms DESC,r.rowid DESC;
            """, r => new MindCompanionEntry(r.GetString(0), r.GetInt64(1), r.GetString(2), r.GetInt64(3),
                new MindCompanionReplay(r.GetString(4), r.GetInt32(5), r.GetString(6), r.GetString(7), r.GetString(8),
                    r.GetString(9), MindCompanionReplay.ParseSamples(r.GetString(10)), r.GetInt32(11), r.GetInt32(12), r.GetInt32(13)),
                r.GetNullableString(14), r.GetNullableString(15), r.GetNullableInt64(16)), p =>
        {
            p.AddWithValue("$a", account);
            p.AddWithValue("$p", project);
            p.AddWithValue("$now", now);
        }, ct);

    /// <summary>
    /// 按账号和项目判断预测授权, 默认不采集
    /// </summary>
    /// <param name="tx">当前写事务</param>
    /// <param name="account">在途账号</param>
    /// <param name="project">项目键</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>是否主动启用</returns>
    private static async Task<bool> ShadowEnabledAsync(SqliteWriteSession tx, long account, string project, CancellationToken ct) =>
        await tx.QueryScalarInt64Async("SELECT count(*) FROM mind_shadow_scopes WHERE account_id=$a AND project_id=$p;", p =>
        {
            p.AddWithValue("$a", account);
            p.AddWithValue("$p", project);
        }, ct) == 1;

    /// <summary>
    /// 限定当前项目的退出, 纠错, 删除与实际选择, 未产生事前预测的记录不允许事后补记
    /// </summary>
    /// <param name="tx">已核对的私库事务</param>
    /// <param name="account">在途账号</param>
    /// <param name="project">项目键</param>
    /// <param name="generation">授权代次</param>
    /// <param name="now">当前时间戳</param>
    /// <param name="key">账号私钥路径</param>
    /// <param name="scope">加密绑定前缀</param>
    /// <param name="body">前台明确操作</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完成写入的任务</returns>
    private static async Task ChangeReplayAsync(SqliteWriteSession tx, long account, string project, int generation,
        long now, string key, string scope, JsonObject body, CancellationToken ct)
    {
        var action = body["action"]?.ToString();
        var id = body["id"]?.ToString() ?? "";
        switch (action)
        {
            case "enable":
                var create = await tx.QueryScalarInt64Async("SELECT count(*) FROM mind_shadow_journal WHERE account_id=$a;",
                    p => p.AddWithValue("$a", account), ct) == 0;
                using (new MindCompanionShadow(key, create))
                {
                    await tx.ExecuteAsync("INSERT OR IGNORE INTO mind_shadow_scopes VALUES($a,$p,$now);", p =>
                    {
                        p.AddWithValue("$a", account);
                        p.AddWithValue("$p", project);
                        p.AddWithValue("$now", now);
                    }, ct);
                }
                return;
            case "disable" or "clearPredictions" or "clear":
                await tx.ExecuteAsync("""
                    DELETE FROM mind_shadow_scopes WHERE account_id=$a AND project_id=$p;
                    DELETE FROM mind_shadow_journal WHERE account_id=$a AND ($erase=1 OR decision IS NULL)
                        AND replay_id IN (SELECT replay_id FROM mind_replays WHERE account_id=$a AND project_id=$p);
                    DELETE FROM mind_replays WHERE account_id=$a AND project_id=$p AND $all=1;
                    """, p =>
                {
                    p.AddWithValue("$a", account);
                    p.AddWithValue("$p", project);
                    p.AddWithValue("$erase", action == "disable" ? 0 : 1);
                    p.AddWithValue("$all", action == "clear" ? 1 : 0);
                }, ct);
                return;
            case "remove" or "correct":
                var removed = await tx.ExecuteAsync("""
                    DELETE FROM mind_replays WHERE account_id=$a AND project_id=$p AND replay_id=$id AND generation=$g;
                    """, p =>
                {
                    p.AddWithValue("$a", account);
                    p.AddWithValue("$p", project);
                    p.AddWithValue("$id", id);
                    p.AddWithValue("$g", generation);
                }, ct);
                if (removed != 1)
                {
                    throw StaleCompanion();
                }
                if (action == "remove")
                {
                    return;
                }
                break;
            case "replay" or "choose":
                break;
            default:
                throw MindCompanionReplay.Invalid();
        }
        var enabled = await ShadowEnabledAsync(tx, account, project, ct);
        var rows = await ReplayRowsAsync(tx, account, project, now, ct);
        if (action == "choose")
        {
            var row = rows.Find(x => x.Id == id);
            if (!enabled || row?.Prediction is null || row.Decision is not null || row.Created > now ||
                body["chosen"] is not JsonValue value || !value.TryGetValue<bool>(out var chosen))
            {
                throw StaleCompanion();
            }
            using var journal = new MindCompanionShadow(key, false);
            journal.Open(row.Context(scope) + "prior", row.Prediction);
            var updated = await tx.ExecuteAsync("""
                UPDATE mind_shadow_journal SET decision=$d,decided_ms=$now
                WHERE account_id=$a AND replay_id=$id AND decision IS NULL AND predicted_ms<=$now;
                """, p =>
            {
                p.AddWithValue("$a", account);
                p.AddWithValue("$id", id);
                p.AddWithValue("$d", journal.Seal(row.Context(scope) + "choice", chosen));
                p.AddWithValue("$now", now);
            }, ct);
            if (updated != 1)
            {
                throw StaleCompanion();
            }
            return;
        }
        var input = MindCompanionReplay.Parse(body, now);
        var entry = new MindCompanionEntry(NewId("replay"), now, "", 0, input, null, null, null);
        await InsertReplayAsync(tx, account, project, generation, entry, ct);
        if (enabled && action == "replay")
        {
            using var journal = new MindCompanionShadow(key, false);
            var prediction = journal.Seal(entry.Context(scope) + "prior", entry.Predict(scope, rows, journal));
            await tx.ExecuteAsync("""
                INSERT INTO mind_shadow_journal(account_id,replay_id,prediction,predicted_ms)
                VALUES($a,$id,$prediction,$now);
                """, p =>
            {
                p.AddWithValue("$a", account);
                p.AddWithValue("$id", entry.Id);
                p.AddWithValue("$prediction", prediction);
                p.AddWithValue("$now", now);
            }, ct);
        }
    }

    /// <summary>
    /// 仅从已授权且未过期的笔记建立关系边, 同一故障不得重复计入
    /// </summary>
    /// <param name="tx">写事务</param>
    /// <param name="account">在途账号</param>
    /// <param name="project">项目键</param>
    /// <param name="generation">授权代次</param>
    /// <param name="entry">待关联历史</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>写入任务</returns>
    private static async Task InsertReplayAsync(SqliteWriteSession tx, long account, string project, int generation,
        MindCompanionEntry entry, CancellationToken ct)
    {
        var input = entry.Replay;
        var inserted = await tx.ExecuteAsync("""
            INSERT OR IGNORE INTO mind_replays(account_id,project_id,generation,replay_id,created_ms,memory_id,memory_version,
                commit_hash,commit_date,incident,incident_date,samples,original,alternative,deadline_ms)
            SELECT account_id,project_id,auth_generation,$id,$now,memory_id,version,
                $commit,$committed,$issue,$occurred,$samples,$aLanes,$bLanes,$deadline
            FROM mind_replay_sources WHERE account_id=$a AND project_id=$p AND auth_generation=$g
                AND memory_id=$m AND version=$v AND (expires_at_ms IS NULL OR expires_at_ms>$now)
                AND (SELECT count(*) FROM mind_replays WHERE account_id=$a AND project_id=$p)<100;
            """, p =>
        {
            p.AddWithValue("$a", account);
            p.AddWithValue("$p", project);
            p.AddWithValue("$g", generation);
            p.AddWithValue("$id", entry.Id);
            p.AddWithValue("$now", entry.Created);
            p.AddWithValue("$m", input.Memory);
            p.AddWithValue("$v", input.Version);
            p.AddWithValue("$commit", input.Commit);
            p.AddWithValue("$committed", input.Committed);
            p.AddWithValue("$issue", input.Incident);
            p.AddWithValue("$occurred", input.Occurred);
            p.AddWithValue("$samples", string.Join(',', input.Samples));
            p.AddWithValue("$aLanes", input.Original);
            p.AddWithValue("$bLanes", input.Alternative);
            p.AddWithValue("$deadline", input.Deadline);
        }, ct);
        if (inserted != 1)
        {
            throw StaleCompanion();
        }
    }

    /// <summary>
    /// 为重复, 越权和过时请求统一返回不泄露记录存在性的冲突
    /// </summary>
    /// <returns>可本地化的冲突响应</returns>
    private static MindApiException StaleCompanion() => new(409, "replay_changed",
        "记录重复、已失效或达到项目上限，请刷新核对", "Duplicate, stale or unavailable record, or project limit reached.");
}
