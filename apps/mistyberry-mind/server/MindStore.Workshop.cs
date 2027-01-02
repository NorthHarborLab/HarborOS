using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.Sqlite;
using static MistyBerry.Mind.Server.MindWorkshopEndpoints;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 在记忆写队列中按现行授权做一致性选择, 隔离备份中不包含身份和委托材料
/// </summary>
internal sealed partial class MindStore
{
    /// <summary>
    /// 仅选择已批准的长期普通资料, 归档, 传承和演练使用相同的最小范围
    /// </summary>
    /// <param name="account">调用账号</param>
    /// <param name="input">包含版本的明确清单</param>
    /// <param name="ct">请求取消</param>
    /// <returns>前台下载的资料或演练排队回执</returns>
    internal Task<JsonObject> SelectForWorkshopAsync(long account, JsonObject input, CancellationToken ct) =>
        CommitWithFenceAsync(async (tx, token) =>
        {
            var project = MindCortexService.NormalizeProject(Text(input["projectId"]));
            var mode = Text(input["action"]) == "drill" ? "drill" : Text(input["mode"]);
            var recipient = Text(input["recipient"]);
            var closing = Text(input["closing"]);
            if (mode is not ("archive" or "amber" or "heirloom" or "drill") ||
                (mode == "amber" ? closing.Length is 0 or > 512 : closing.Length != 0) ||
                closing.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')) ||
                (mode == "heirloom") != (recipient.Length > 0) || recipient.Length > 64 ||
                recipient.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-' or '.')) ||
                mode == "heirloom" && !Flag(input["allowInheritance"]) ||
                input["entries"] is not JsonArray { Count: > 0 and <= 32 } selection)
            {
                throw Invalid();
            }
            if (!await CheckMemoryFenceAsync(tx, account, token))
            {
                throw StaleMemory();
            }
            var now = _clock().ToUniversalTime();
            var visible = await ReadMemoriesAsync(tx, account, now.ToUnixTimeMilliseconds(), token);
            var entries = new JsonArray();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in selection)
            {
                if (row is not JsonObject item || item["version"] is not JsonValue v || !v.TryGetValue<int>(out var version))
                {
                    throw Invalid();
                }
                var id = Text(item["id"]);
                var current = visible.Find(x => x.MemoryId == id && x.Version == version && x.ProjectId == project &&
                    x.Status == "active" && x.Sensitivity == "normal" && x.Purpose == "chat" && !x.Locked &&
                    x.Kind != "ephemeral" && x.ExpiresAtMs is null && (x.SourceRef is "manual-crystal" or "explicit-chat" ||
                        x.SourceRef?.StartsWith("explicit-chat:", StringComparison.Ordinal) == true));
                if (current is null || !ids.Add(id))
                {
                    throw StaleMemory();
                }
                var text = current.Title + "\n" + current.Content;
                if (text.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')))
                {
                    throw Invalid();
                }
                entries.Add((JsonNode)new JsonObject
                {
                    ["id"] = id, ["version"] = version, ["text"] = text,
                    ["updatedAt"] = current.UpdatedAtMs / 1000
                });
            }
            if (mode == "drill")
            {
                var data = await BackupSubsetAsync(entries, token);
                var recorded = await tx.ExecuteAsync("""
                    INSERT INTO mind_drill VALUES($a,$ids,$data,$hash,$query,$count,'waiting',$now)
                    ON CONFLICT(account_id) DO UPDATE SET source_ids=$ids,backup=$data,checksum=$hash,
                        query_checksum=$query,entry_count=$count,state='waiting',updated_ms=$now
                    WHERE state<>'waiting';
                    """, p =>
                {
                    p.AddWithValue("$a", account);
                    p.AddWithValue("$ids", "|" + string.Join('|', ids) + "|");
                    p.AddWithValue("$data", data);
                    p.AddWithValue("$hash", Convert.ToHexStringLower(SHA256.HashData(data)));
                    p.AddWithValue("$query", ResultHash(entries.Select(e => e!.ToJsonString())));
                    p.AddWithValue("$count", entries.Count);
                    p.AddWithValue("$now", NowMs());
                }, token);
                if (recorded != 1)
                {
                    throw StaleMemory();
                }
                await AdvanceMemoryFenceAsync(tx, account, token);
                return new JsonObject { ["state"] = "waiting", ["count"] = entries.Count };
            }
            return new JsonObject
            {
                ["format"] = "mind-selection-v1", ["mode"] = mode, ["accountId"] = account, ["projectId"] = project,
                ["createdAt"] = now.ToUnixTimeSeconds(), ["year"] = now.Year, ["closing"] = closing,
                ["recipient"] = recipient, ["entries"] = entries
            };
        }, ct);

    /// <summary>
    /// 对有序单行记录集计算查询摘要
    /// </summary>
    /// <param name="rows">查询输出</param>
    /// <returns>摘要文本</returns>
    private static string ResultHash(IEnumerable<string> rows) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', rows))));

    /// <summary>
    /// 将获准子集写入一次性私有 SQLite 工作区后用一致性快照备份
    /// </summary>
    /// <param name="entries">已核对的条目</param>
    /// <param name="ct">请求取消</param>
    /// <returns>独立数据库文件的内容</returns>
    private static async Task<byte[]> BackupSubsetAsync(JsonArray entries, CancellationToken ct)
    {
        var dir = Directory.CreateTempSubdirectory("mind-selection-");
        try
        {
            await using var source = new SqliteDatabase(Path.Combine(dir.FullName, "subset.db"));
            await source.ExecuteInWriteTransactionAsync(async (tx, token) =>
            {
                await tx.ExecuteAsync("CREATE TABLE selection (row_json TEXT NOT NULL);", cancellationToken: token);
                foreach (var entry in entries)
                {
                    await tx.ExecuteAsync("INSERT INTO selection VALUES ($r);", p => p.AddWithValue("$r", entry!.ToJsonString()), token);
                }
            }, ct);
            var target = Path.Combine(dir.FullName, "verified.db");
            await source.VacuumIntoAsync(target, ct);
            return await File.ReadAllBytesAsync(target, ct);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    /// <summary>
    /// 从隔离副本实际执行一致性检测和有序查询, 不打开用户提供的文件
    /// </summary>
    /// <param name="backup">待演练快照</param>
    /// <param name="digest">原始文件摘要</param>
    /// <param name="query">预期查询摘要</param>
    /// <param name="count">预期条目数</param>
    /// <param name="ct">任务取消</param>
    /// <returns>通过或具体失败类别</returns>
    private static async Task<string> RestoreSubsetAsync(byte[] backup, string digest, string query, int count, CancellationToken ct)
    {
        if (Convert.ToHexStringLower(SHA256.HashData(backup)) != digest)
        {
            return "digest";
        }
        var dir = Directory.CreateTempSubdirectory("mind-drill-");
        try
        {
            var target = Path.Combine(dir.FullName, "recovered.db");
            await File.WriteAllBytesAsync(target, backup, ct);
            await using var copy = new SqliteDatabase(target, readOnly: true);
            if (await copy.QueryScalarStringAsync("PRAGMA quick_check;", cancellationToken: ct) != "ok")
            {
                return "integrity";
            }
            var actual = await copy.QueryListAsync("SELECT row_json FROM selection ORDER BY rowid;",
                r => r.GetString(0), cancellationToken: ct);
            return actual.Count == count && ResultHash(actual) == query ? "passed" : "query";
        }
        finally
        {
            dir.Delete(true);
        }
    }

    /// <summary>
    /// 清除超过一天的临时副本, 即使用户不再授权后台访问也不延长保留期
    /// </summary>
    /// <param name="ct">关停信号</param>
    /// <returns>过期清理任务</returns>
    internal Task ExpireDrillsAsync(CancellationToken ct) =>
        _db.ExecuteWriteAsync("""
            UPDATE mind_drill SET backup=NULL,state='expired',updated_ms=$now
            WHERE state='waiting' AND updated_ms<=$now-86400000;
            """, p => p.AddWithValue("$now", NowMs()), ct);

    /// <summary>
    /// 只对明确选择的快照执行一次, 低负载且桌面闲置时重新核验水位
    /// </summary>
    /// <param name="account">当前委托账号</param>
    /// <param name="client">刚完成租约同步的客户端</param>
    /// <param name="lease">委托票据</param>
    /// <param name="ct">关停令牌</param>
    /// <returns>本次巡检任务</returns>
    internal async Task DrillIfIdleAsync(long account, IMistyBerryKernelSdkClient client, string lease, CancellationToken ct)
    {
        if (await _db.QueryScalarInt64Async("SELECT count(*) FROM mind_drill WHERE account_id=$a AND state='waiting';",
            p => p.AddWithValue("$a", account), ct) == 0)
        {
            return;
        }
        var presence = await client.GetDesktopPresenceAsync(lease, ct);
        var pulse = await client.GetHostPulseAsync(ct);
        if (presence.State is not ("idle" or "locked") || presence.IdleSeconds < 120 ||
            NowMs() - presence.UpdatedAtMs is < 0 or > 90000 ||
            pulse.CpuUsagePercent is not (>= 0 and < 40) || pulse.MemoryAvailableBytes < 268435456 || pulse.MaxThermalC > 75)
        {
            return;
        }
        await CommitWithFenceAsync(async (tx, token) =>
        {
            var job = await tx.QuerySingleOrDefaultAsync("""
                SELECT backup,checksum,query_checksum,entry_count,updated_ms FROM mind_drill WHERE account_id=$a AND state='waiting';
                """, r => (Data: r.GetNullableBytes(0), Digest: r.GetString(1), Query: r.GetString(2), Count: r.GetInt32(3), Time: r.GetInt64(4)),
                p => p.AddWithValue("$a", account), token);
            if (job.Digest is null || presence.UpdatedAtMs < job.Time || !await CheckMemoryFenceAsync(tx, account, token))
            {
                return false;
            }
            string state;
            try
            {
                state = job.Time < NowMs() - 86400000 ? "expired" : job.Data is null ? "manual" :
                    await RestoreSubsetAsync(job.Data, job.Digest, job.Query, job.Count, token);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
            {
                state = "storage";
            }
            await tx.ExecuteAsync("UPDATE mind_drill SET state=$s,backup=NULL,updated_ms=$now WHERE account_id=$a;", p =>
            {
                p.AddWithValue("$s", state);
                p.AddWithValue("$a", account);
                p.AddWithValue("$now", NowMs());
            }, token);
            await AdvanceMemoryFenceAsync(tx, account, token);
            return true;
        }, ct);
    }

    /// <summary>
    /// 查询最近的一次演练, 不允许下载待验证的副本
    /// </summary>
    /// <param name="account">当前账号</param>
    /// <param name="ct">请求取消</param>
    /// <returns>结果及检查数量</returns>
    internal Task<JsonObject> DrillStatusAsync(long account, CancellationToken ct) =>
        _db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var report = await tx.QuerySingleOrDefaultAsync("SELECT state,entry_count,updated_ms FROM mind_drill WHERE account_id=$a;",
                r => new JsonObject { ["state"] = r.GetString(0), ["count"] = r.GetInt32(1), ["updatedAtMs"] = r.GetInt64(2) },
                p => p.AddWithValue("$a", account), token);
            if (report is null)
            {
                return new JsonObject { ["state"] = "none" };
            }
            return await CheckMemoryFenceAsync(tx, account, token) ? report : new JsonObject { ["state"] = "manual" };
        }, ct);

    /// <summary>
    /// 撤销尚未开始的演练或清理已结束的报告
    /// </summary>
    /// <param name="account">当前账号</param>
    /// <param name="ct">请求取消</param>
    /// <returns>清理后的状态</returns>
    internal Task<JsonObject> CancelDrillAsync(long account, CancellationToken ct) =>
        CommitWithFenceAsync(async (tx, token) =>
        {
            if (!await CheckMemoryFenceAsync(tx, account, token))
            {
                throw StaleMemory();
            }
            if (await tx.ExecuteAsync("DELETE FROM mind_drill WHERE account_id=$a;", p => p.AddWithValue("$a", account), token) > 0)
            {
                await AdvanceMemoryFenceAsync(tx, account, token);
            }
            return new JsonObject { ["state"] = "none" };
        }, ct);
}
