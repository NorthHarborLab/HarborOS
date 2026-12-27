using System.Text.Json.Nodes;

namespace Harbor.Photos.Server;

/// <summary>
/// 一次可重试的媒体处理任务
/// </summary>
/// <param name="Account">来源拥有者</param>
/// <param name="Source">来源代次</param>
/// <param name="Key">文件版本指纹</param>
/// <param name="Flags">未完成的处理项</param>
internal sealed record RenderJob(long Account, string Source, string Key, int Flags);

/// <summary>
/// 将派生数据和处理进度按资产版本持久化, 源记录删除时级联清理
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 在当前授权范围查找下一项工作, 单实例串行执行, 完成位即重启检查点
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>待处理记录或空</returns>
    internal Task<RenderJob?> NextAsync(CancellationToken ct) => db.QuerySingleOrDefaultAsync("""
        SELECT s.account,s.id,a.fingerprint,((1|coalesce(p.flags,0)) & ~r.done) AS pending
        FROM renders r JOIN assets a ON a.asset_id=r.asset JOIN sources s ON s.id=a.source
        LEFT JOIN preferences p ON p.account=s.account
        WHERE pending!=0 AND s.derive=1 AND coalesce(p.paused,0)=0 AND r.failures<4
          AND a.fingerprint IS NOT NULL AND r.retry<=unixepoch() AND s.expires>unixepoch('subsec')*1000
        ORDER BY r.done,r.asset LIMIT 1
        """, r => new RenderJob(r.GetInt64(0), r.GetString(1), r.GetString(2), checked((int)r.GetInt64(3))), cancellationToken: ct);

    /// <summary>
    /// 记录损坏文件的指数退避, 不阻塞其它资产
    /// </summary>
    /// <param name="job">失败的版本</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>受影响记录数</returns>
    internal Task<int> DeferAsync(RenderJob job, CancellationToken ct) => db.ExecuteWriteAsync("""
        UPDATE renders SET retry=unixepoch()+(30<<failures),failures=failures+1 WHERE asset IN
        (SELECT asset_id FROM assets WHERE source=$source AND fingerprint=$key)
        """, p =>
    {
        p.AddWithValue("$source", job.Source);
        p.AddWithValue("$key", job.Key);
    }, ct);

    /// <summary>
    /// 读取已核权文件版本的缓存并按分钟更新访问时间
    /// </summary>
    /// <param name="job">账号及版本</param>
    /// <param name="hd">是否读取高清图</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>缓存内容或空</returns>
    internal async Task<byte[]?> CachedAsync(RenderJob job, bool hd, CancellationToken ct)
    {
        var hit = await db.QuerySingleOrDefaultAsync("""
            SELECT r.asset,r.accessed,CASE WHEN $hd THEN preview ELSE thumb END FROM renders r
              JOIN assets a ON r.asset=a.asset_id JOIN sources s ON s.id=a.source
              WHERE s.account=$account AND a.source=$source AND a.fingerprint=$key AND s.expires>unixepoch('subsec')*1000
            """, r => r.IsNull(2) ? null : new { Id = r.GetInt64(0), Time = r.GetInt64(1), Bytes = r.GetBytes(2) }, p =>
        {
            p.AddWithValue("$account", job.Account);
            p.AddWithValue("$source", job.Source);
            p.AddWithValue("$key", job.Key);
            p.AddWithValue("$hd", hd);
        }, ct);
        if (hit is not null && hit.Time + 60 < DateTimeOffset.UtcNow.ToUnixTimeSeconds())
        {
            await db.ExecuteWriteAsync("UPDATE renders SET accessed=unixepoch() WHERE asset=$id", p => p.AddWithValue("$id", hit.Id), ct);
        }
        return hit?.Bytes;
    }

    /// <summary>
    /// 写入当前版本并保留另一尺寸, 晚到的后台任务不能覆盖已经暂停的设置
    /// </summary>
    /// <param name="job">处理任务, 零标志表示用户即时浏览</param>
    /// <param name="bytes">生成的图片或仅提交分类进度时为空</param>
    /// <param name="hd">是否为高清图</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步保存任务</returns>
    internal async Task SaveRenderAsync(RenderJob job, byte[]? bytes, bool hd, CancellationToken ct)
    {
        await db.ExecuteWriteAsync("""
            UPDATE renders SET thumb=CASE WHEN $hd THEN thumb ELSE coalesce($bytes,thumb) END,
              preview=CASE WHEN $hd THEN $bytes ELSE preview END,accessed=unixepoch(),failures=0,retry=0,
              done=done|$flags|(CASE WHEN NOT $hd AND $bytes IS NOT NULL THEN 1 ELSE 0 END) WHERE asset IN (
                SELECT a.asset_id FROM assets a JOIN sources s ON s.id=a.source LEFT JOIN preferences p ON p.account=s.account
                WHERE s.account=$account AND s.expires>unixepoch('subsec')*1000 AND a.source=$source AND a.fingerprint=$key
                AND ($flags=0 OR (s.derive=1 AND coalesce(p.paused,0)=0 AND ($flags & ~(1|coalesce(p.flags,0)))=0)))
            """, p =>
        {
            p.AddWithValue("$flags", job.Flags);
            p.AddWithValue("$account", job.Account);
            p.AddWithValue("$source", job.Source);
            p.AddWithValue("$key", job.Key);
            p.AddWithValue("$bytes", (object?)bytes ?? DBNull.Value);
            p.AddWithValue("$hd", hd);
        }, ct);
        if (bytes is not null)
        {
            await TrimAsync(job.Account, ct);
        }
    }

    /// <summary>
    /// 按账号配额优先保留最近访问的条目, 驱逐后按需恢复以避免后台循环重建
    /// </summary>
    /// <param name="account">缓存拥有者</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>被清理的记录数</returns>
    private Task<int> TrimAsync(long account, CancellationToken ct) => db.ExecuteWriteAsync("""
        WITH sizes AS (SELECT r.asset,r.accessed,coalesce(length(r.thumb),0)+coalesce(length(r.preview),0) AS bytes
          FROM renders r JOIN assets a ON a.asset_id=r.asset JOIN sources s ON s.id=a.source
          WHERE s.account=$account AND (thumb IS NOT NULL OR preview IS NOT NULL)),
        budget AS (SELECT coalesce((SELECT quota FROM preferences WHERE account=$account),2048)*1048576 AS cap),
        ranked AS (SELECT asset,sum(bytes) OVER(ORDER BY accessed DESC,asset DESC) AS total FROM sizes)
        UPDATE renders SET preview=NULL,thumb=NULL WHERE (SELECT bytes FROM render_usage WHERE account=$account)>(SELECT cap FROM budget)
        AND asset IN (SELECT asset FROM ranked WHERE total>(SELECT cap*0.95 FROM budget))
        """, p => p.AddWithValue("$account", account), ct);

    /// <summary>
    /// 查询或调整个人后台处理项目, 重新生成不改变原件和相册关系
    /// </summary>
    /// <param name="account">登录账号</param>
    /// <param name="input">仅查询时为空</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>状态和个人占用量</returns>
    internal async Task<JsonObject> SettingsAsync(long account, JsonObject? input, CancellationToken ct)
    {
        if (input is not null)
        {
            var quota = input["quota"]?.GetValue<int>() ?? throw new ArgumentException();
            var flags = input["flags"]?.GetValue<int>() ?? throw new ArgumentException();
            if (quota is < 16 or > 65536 || (flags & ~14) != 0)
            {
                throw new ArgumentException();
            }
            await db.ExecuteWriteAsync("""
                CREATE TEMP TABLE disabled AS SELECT flags&~$flags AS bits FROM preferences WHERE account=$account;
                DELETE FROM people WHERE account=$account AND (SELECT bits&8 FROM disabled)>0;
                UPDATE media_labels SET
                  scene=CASE WHEN (SELECT bits&2 FROM disabled)>0 THEN NULL ELSE scene END,
                  place=CASE WHEN (SELECT bits&4 FROM disabled)>0 THEN NULL ELSE place END,
                  faces_scanned=CASE WHEN (SELECT bits&8 FROM disabled)>0 THEN 0 ELSE faces_scanned END
                  WHERE (SELECT bits FROM disabled)>0 AND asset IN (SELECT asset FROM renders WHERE account=$account);
                UPDATE renders SET done=done&~(SELECT bits FROM disabled)
                  WHERE account=$account AND (SELECT bits FROM disabled)>0;
                DROP TABLE disabled;
                INSERT INTO preferences VALUES($account,$paused,$flags,$quota)
                ON CONFLICT(account) DO UPDATE SET paused=$paused,flags=$flags,quota=$quota;
                UPDATE renders SET thumb=NULL,preview=NULL,done=done&~1,retry=0,failures=0
                 WHERE $reset AND asset IN (SELECT asset_id FROM assets JOIN sources ON id=source WHERE account=$account);
                """, p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$flags", flags);
                p.AddWithValue("$paused", input["paused"]?.GetValue<bool>() ?? false);
                p.AddWithValue("$reset", input["reset"]?.GetValue<bool>() ?? false);
                p.AddWithValue("$quota", quota);
            }, ct);
            await TrimAsync(account, ct);
        }
        return (await db.QuerySingleOrDefaultAsync("""
            SELECT coalesce(p.paused,0),coalesce(p.flags,0),coalesce(p.quota,2048),
            coalesce((SELECT bytes FROM render_usage WHERE account=$account),0),
            (SELECT count(*) FROM renders r JOIN assets a ON a.asset_id=r.asset JOIN sources s ON s.id=a.source
              WHERE s.account=$account AND s.derive=1 AND ((1|coalesce(p.flags,0))&~r.done)!=0 AND r.failures<4),
            (SELECT count(*) FROM renders r JOIN assets a ON a.asset_id=r.asset JOIN sources s ON s.id=a.source
              WHERE s.account=$account AND r.failures>=4)
            FROM (SELECT $account AS id) u LEFT JOIN preferences p ON p.account=u.id
            """, r => new JsonObject
        {
            ["paused"] = r.GetBoolean(0), ["flags"] = r.GetInt64(1), ["quota"] = r.GetInt64(2),
            ["bytes"] = r.GetInt64(3), ["pending"] = r.GetInt64(4), ["failed"] = r.GetInt64(5)
        }, p => p.AddWithValue("$account", account), ct))!;
    }
}
