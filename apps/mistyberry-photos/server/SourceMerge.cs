using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 保存已完整接收的一个来源版本, 游标必须和对应变更一同提交
/// </summary>
/// <param name="Lease">当前授权代次及租约</param>
/// <param name="Files">新增或变化的媒体</param>
/// <param name="Cursor">下次索引起点</param>
/// <param name="Removed">被移除的指纹, 全量时为空引用</param>
/// <param name="Volume">文件服务核验的根节点标识</param>
internal sealed record ScanResult(ScanLease Lease, JsonArray Files, string? Cursor, JsonArray? Removed, string? Volume);

/// <summary>
/// 按授权账号和最新文件版本合并多个目录的对账结果
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 首轮只领取同账号的到期目录, 发现变动时再补齐其余在线目录核对跨根移动
    /// </summary>
    /// <param name="lease">已取得的租约</param>
    /// <param name="now">当前毫秒时钟</param>
    /// <param name="ct">取消信号</param>
    /// <param name="dueLimit">首轮可用的额外并发数, 空值表示核对所有未退避的其余目录</param>
    /// <returns>同账号的其他可用目录</returns>
    internal Task<List<ScanLease>> ClaimPeersAsync(ScanLease lease, long now, CancellationToken ct, int? dueLimit = null) =>
        db.ExecuteInWriteTransactionAsync((tx, token) => tx.QueryListAsync("""
            UPDATE sources SET epoch=epoch+1,lease=$now+30000
            WHERE id IN (
              SELECT id FROM sources WHERE id<>$id AND account=$account AND expires>$now AND lease<=$now
                AND CASE WHEN $limit IS NULL THEN failures=0 ELSE due<=$now END
              ORDER BY due,id LIMIT coalesce($limit,-1)
            )
            RETURNING id,epoch,account,cursor,volume
            """, r => new ScanLease(r.GetString(0), r.GetInt64(1), r.GetInt64(2), r.GetString(3), r.IsNull(4) ? null : r.GetString(4)), p =>
        {
            p.AddWithValue("$id", lease.Id);
            p.AddWithValue("$account", lease.Account);
            p.AddWithValue("$now", now);
            p.AddWithValue("$limit", (object?)dueLimit ?? DBNull.Value);
        }, token), ct);

    /// <summary>
    /// 按微批暂存目录记录, 只允许持有有效租约的工作器写入, 完整提交前不可见
    /// </summary>
    /// <param name="scan">本次目录对账</param>
    /// <param name="offset">当前分片偏移</param>
    /// <param name="now">当前毫秒时钟</param>
    /// <param name="ct">取消信号</param>
    /// <returns>当前分片是否仍然获准</returns>
    private Task<bool> StageAsync(ScanResult scan, int offset, long now, CancellationToken ct) =>
        db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var lease = scan.Lease;
            if (await tx.QueryScalarInt64Async("""
                SELECT count(*) FROM sources
                WHERE id=$id AND account=$account AND epoch=$epoch AND lease>$now AND expires>$now
                  AND ($volume IS NULL OR volume IS NULL OR volume=$volume)
                """, p =>
            {
                p.AddWithValue("$id", lease.Id);
                p.AddWithValue("$account", lease.Account);
                p.AddWithValue("$epoch", lease.Epoch);
                p.AddWithValue("$now", now);
                p.AddWithValue("$volume", (object?)scan.Volume ?? DBNull.Value);
            }, token) != 1)
            {
                return false;
            }
            if (offset == 0)
            {
                await tx.ExecuteAsync("""
                    DELETE FROM pending_entries WHERE source=$id;
                    DELETE FROM pending_removed WHERE source=$id;
                    """, p => p.AddWithValue("$id", lease.Id), token);
            }
            var entries = scan.Files.Skip(offset).Take(ChunkSize);
            var removed = scan.Removed?.Skip(offset).Take(ChunkSize) ?? [];
            await tx.ExecuteAsync("""
                INSERT INTO pending_entries
                  SELECT $id,value->>'path',(value->>'modified') || '/' || (value->>'size'),value->>'key',
                    value->>'identity',CAST(value->>'changed' AS INTEGER) FROM json_each($files);
                INSERT INTO pending_removed SELECT $id,value FROM json_each($removed);
                """, p =>
            {
                p.AddWithValue("$id", lease.Id);
                p.AddWithValue("$files", "[" + string.Join(',', entries.Select(r => r!.ToJsonString())) + "]");
                p.AddWithValue("$removed", "[" + string.Join(',', removed.Select(r => r!.ToJsonString())) + "]");
            }, token);
            return true;
        }, ct);

    /// <summary>
    /// 限制每次处理的条数, 留出低优先级调度让位时间
    /// </summary>
    private const int ChunkSize = 1024;

    /// <summary>
    /// 分批准备, 复核所有来源的有效期及租约后统一切换游标和资产
    /// </summary>
    /// <param name="scans">同账号的已完成目录快照</param>
    /// <param name="now">准备时的毫秒时间</param>
    /// <param name="ct">取消信号</param>
    /// <param name="sdk">后台运行时必须逐批获得调度许可, 测试可使用隔离时钟</param>
    /// <returns>全部变更是否已落盘</returns>
    internal async Task<bool> CommitScansAsync(IReadOnlyList<ScanResult> scans, long now, CancellationToken ct,
        IMistyBerryKernelSdkClient? sdk = null)
    {
        if (scans.Count == 0 || scans.Any(x => x.Lease.Account != scans[0].Lease.Account))
        {
            return false;
        }
        var cohort = new JsonArray();
        foreach (var scan in scans)
        {
            var count = Math.Max(1, Math.Max(scan.Files.Count, scan.Removed?.Count ?? 0));
            for (var start = 0; start < count; start += ChunkSize)
            {
                var ok = false;
                if (sdk is null)
                {
                    ok = await StageAsync(scan, start, now, ct);
                }
                else
                {
                    await sdk.RunLowPriorityBatchAsync(async token =>
                    {
                        ok = await StageAsync(scan, start, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), token);
                    }, ct);
                }
                if (!ok)
                {
                    return false;
                }
            }
            cohort.Add((JsonNode)new JsonObject
            {
                ["id"] = scan.Lease.Id, ["epoch"] = scan.Lease.Epoch, ["full"] = scan.Removed is null,
                ["volume"] = scan.Volume, ["cursor"] = scan.Cursor ?? "start"
            });
        }
        var account = scans[0].Lease.Account;
        var complete = false;
        if (sdk is null)
        {
            complete = await ApplyScansAsync(cohort, account, now, ct);
        }
        else
        {
            await sdk.RunLowPriorityBatchAsync(async token =>
            {
                complete = await ApplyScansAsync(cohort, account, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), token);
            }, ct);
        }
        if (complete)
        {
            Features.Clear();
        }
        return complete;
    }

    /// <summary>
    /// 完整批次只转移同设备中唯一匹配且授权未降级的原件, 同名替换一律清理旧版本
    /// </summary>
    /// <param name="cohort">本轮有效租约和检查点</param>
    /// <param name="account">共同拥有者</param>
    /// <param name="now">提交前的毫秒时钟</param>
    /// <param name="ct">取消信号</param>
    /// <returns>是否整体提交完成</returns>
    private Task<bool> ApplyScansAsync(JsonArray cohort, long account, long now, CancellationToken ct) =>
        WithVersionLockAsync(() => db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            await tx.ExecuteAsync("""
                CREATE TEMP TABLE batch(id TEXT PRIMARY KEY,full_scan INTEGER,cursor TEXT,volume TEXT);
                INSERT INTO batch
                  SELECT s.id,j.value->>'full',j.value->>'cursor',j.value->>'volume'
                  FROM json_each($cohort) j JOIN sources s ON s.id=j.value->>'id'
                  WHERE s.account=$account AND s.epoch=j.value->>'epoch' AND s.lease>$now AND s.expires>$now;
                """, p =>
            {
                p.AddWithValue("$cohort", cohort.ToJsonString());
                p.AddWithValue("$account", account);
                p.AddWithValue("$now", now);
            }, token);
            if (await tx.QueryScalarInt64Async("SELECT count(*) FROM batch", null, token) != cohort.Count)
            {
                return false;
            }
            await tx.ExecuteAsync("""
                -- 恢复续签后仍然一致的指纹, 旧版只在节点变更不晚于上次对账时保留
                UPDATE assets AS a SET physical=i.physical,fingerprint=i.fingerprint,pending_key=NULL,legacy_completed=0
                  FROM pending_entries i JOIN batch b ON b.id=i.source
                  WHERE a.source=i.source AND a.path=i.path AND a.version=i.version AND
                    (a.pending_key=i.fingerprint OR
                     (a.legacy_completed>0 AND i.changed IS NOT NULL AND i.changed<=a.legacy_completed));
                CREATE TEMP TABLE retired(asset INTEGER PRIMARY KEY,physical TEXT,version TEXT);
                INSERT INTO retired
                  SELECT a.asset_id,a.physical,a.version FROM batch b JOIN assets a ON a.source=b.id
                  LEFT JOIN pending_entries i ON i.source=b.id AND i.path=a.path
                  WHERE (b.full_scan OR i.path IS NOT NULL OR EXISTS(
                    SELECT 1 FROM pending_removed r WHERE r.source=b.id AND r.fingerprint=a.fingerprint))
                  AND (i.path IS NULL OR i.version<>a.version OR i.fingerprint IS NOT a.fingerprint);

                -- 唯一旧节点和唯一新路径配对, 同一路径的节点变化按覆盖处理
                CREATE TEMP TABLE moves(asset INTEGER PRIMARY KEY,src TEXT,path TEXT,dest TEXT,target TEXT,key TEXT);
                INSERT INTO moves
                  SELECT r.asset,a.source,a.path,i.source,i.path,i.fingerprint
                  FROM retired r JOIN assets a ON a.asset_id=r.asset
                  JOIN pending_entries i ON i.physical=r.physical AND i.version=r.version
                  JOIN batch b ON b.id=i.source
                  JOIN sources prior ON prior.id=a.source JOIN sources fresh ON fresh.id=i.source
                  WHERE r.physical IS NOT NULL AND (a.path<>i.path OR a.source<>i.source)
                    AND prior.derive<=fresh.derive AND prior.media<=fresh.media AND prior.preview<=fresh.preview
                    AND prior.large_video<=fresh.large_video
                    AND NOT EXISTS(SELECT 1 FROM assets x WHERE x.source=i.source AND x.path=i.path
                      AND x.asset_id NOT IN (SELECT asset FROM retired))
                  GROUP BY r.physical,r.version HAVING count(*)=1;
                DELETE FROM assets WHERE asset_id IN (SELECT asset FROM retired EXCEPT SELECT asset FROM moves);

                -- 以不可能出现的绝对路径作事务内占位, 支持调换两张照片的名称
                PRAGMA defer_foreign_keys=ON;
                DELETE FROM model_work WHERE (source,path) IN (SELECT src,path FROM moves);
                UPDATE annotations AS n SET path='/'||m.asset FROM moves m WHERE n.source=m.src AND n.path=m.path;
                UPDATE features AS f SET path='/'||m.asset FROM moves m WHERE f.source=m.src AND f.path=m.path;
                UPDATE assets SET path='/'||asset_id,fingerprint=NULL WHERE asset_id IN (SELECT asset FROM moves);
                UPDATE assets SET source=m.dest,path=m.target,fingerprint=m.key,pending_key=NULL
                  FROM moves m WHERE asset_id=m.asset;
                UPDATE annotations AS n SET source=m.dest,path=m.target FROM moves m WHERE n.source=m.src AND n.path='/'||m.asset;
                UPDATE features AS f SET source=m.dest,path=m.target FROM moves m WHERE f.source=m.src AND f.path='/'||m.asset;
                UPDATE sources SET revision=revision+1 WHERE id IN (SELECT src FROM moves UNION SELECT dest FROM moves);

                INSERT INTO assets(source,path,version,fingerprint,physical)
                  SELECT i.source,i.path,i.version,i.fingerprint,i.physical FROM pending_entries i JOIN batch b ON b.id=i.source
                  WHERE NOT EXISTS(SELECT 1 FROM assets a WHERE a.source=i.source AND a.path=i.path);
                UPDATE sources SET cursor=b.cursor,completed=$now,queued=$now+60000,due=$now+60000,
                  volume=coalesce(b.volume,sources.volume),lease=0,failures=0
                  FROM batch b WHERE sources.id=b.id;
                DELETE FROM pending_entries WHERE source IN (SELECT id FROM batch);
                DELETE FROM pending_removed WHERE source IN (SELECT id FROM batch);
                DROP TABLE moves;
                DROP TABLE retired;
                DROP TABLE batch;
                """, p => p.AddWithValue("$now", now), token);
            return true;
        }, ct), ct);
}
