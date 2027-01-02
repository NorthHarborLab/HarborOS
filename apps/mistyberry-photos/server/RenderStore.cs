using System.Text.Json.Nodes;
using MistyBerry.Sqlite;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 一次可重试的媒体处理任务
/// </summary>
/// <param name="Account">来源拥有者</param>
/// <param name="Source">来源代次</param>
/// <param name="Key">文件版本指纹</param>
/// <param name="Flags">未完成的处理项</param>
/// <param name="Revision">隐私或图文用途的代次</param>
internal sealed record RenderJob(long Account, string Source, string Key, int Flags, long Revision = 0);

/// <summary>
/// 将派生数据和处理进度按资产版本持久化, 源记录删除时级联清理
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 私库实例独享的后台处理计数器
    /// </summary>
    internal MediaMetrics Metrics { get; } = new();

    /// <summary>
    /// 分派和续期使用同一组权限, 退避, 隐私和分析阶段条件
    /// </summary>
    private const string PendingMedia = """
        SELECT s.account,s.id,a.fingerprint,v.revision,coalesce(o.building_generation,o.generation),
          CASE WHEN v.state='waiting' AND r.failures<4 AND r.retry<=unixepoch() THEN 128
            WHEN v.state IN ('safe','ordinary') THEN (
              CASE WHEN r.failures<4 AND r.retry<=unixepoch() THEN 1|CASE WHEN a.video THEN 0 ELSE coalesce(p.flags,0) END ELSE 0 END
              | CASE WHEN o.account IS NOT NULL AND s.media AND s.preview AND NOT a.video AND (r.done&1)!=0
                AND coalesce(q.failures,0)<4 AND coalesce(q.retry,0)<=unixepoch() THEN 256 ELSE 0 END) & ~r.done
            ELSE 0 END AS pending_flags
        FROM renders r JOIN assets a ON a.asset_id=r.asset JOIN sources s ON s.id=a.source
        JOIN privacy_scope v ON v.asset=a.asset_id LEFT JOIN semantic_settings o ON o.account=s.account AND o.model=$model LEFT JOIN preferences p ON p.account=s.account
        LEFT JOIN semantic_retries q ON q.asset=r.asset AND q.owner=o.account
        WHERE pending_flags!=0 AND s.derive=1 AND coalesce(p.paused,0)=0
          AND a.fingerprint IS NOT NULL AND s.expires>unixepoch('subsec')*1000
        """;

    /// <summary>
    /// 限定派发账号, 保留与单项续期相同的可执行条件
    /// </summary>
    private const string OwnerPending = PendingMedia + " AND r.account=$account AND s.account=$account";

    /// <summary>
    /// 同一快照内分别沿 render_dispatch 取待检, 待缩略及后续分析候选, 优先推进分析中的版本并按入库顺序接收新缩略图
    /// </summary>
    private const string DispatchCandidates =
        "SELECT * FROM (" + OwnerPending + " AND $privacy AND v.state='waiting' ORDER BY r.done,r.asset LIMIT $limit)" +
        " UNION ALL SELECT * FROM (" + OwnerPending + " AND (r.done&1)=0 AND v.state!='waiting' ORDER BY r.done,r.asset LIMIT $limit)" +
        " UNION ALL SELECT * FROM (" + OwnerPending + " AND $analysis!=0 AND r.done>1 AND (r.done&1)!=0 AND (r.done&$analysis)!=$analysis AND v.state!='waiting' ORDER BY r.done DESC,r.asset DESC LIMIT $limit)" +
        " UNION ALL SELECT * FROM (" + OwnerPending + " AND $analysis!=0 AND r.done=1 AND v.state!='waiting' ORDER BY r.asset LIMIT $limit)";

    /// <summary>
    /// 单一分派循环保存各账号下一次优先的任务组, 不持久化或改变媒体完成状态
    /// </summary>
    private readonly Dictionary<long, int> nextGroup = new();

    /// <summary>
    /// 将待检, 缩略图以及通过检查后的各分析阶段分为三个轮换组
    /// </summary>
    /// <param name="job">已按单版本规则选定阶段的任务</param>
    /// <returns>从零开始的轮换组编号</returns>
    private static int DispatchGroup(RenderJob job) => job.Flags switch { 128 => 0, 1 => 1, _ => 2 };

    /// <summary>
    /// 只携带当前阶段所需的规则或模型代次
    /// </summary>
    /// <param name="row">当前仍有未完成处理项的版本</param>
    /// <returns>该版本唯一可执行的阶段</returns>
    private static RenderJob ReadJob(SqliteRow row)
    {
        var stage = NextStage(row.GetInt32(5));
        return new RenderJob(row.GetInt64(0), row.GetString(1), row.GetString(2), stage,
            stage switch { 128 => row.GetInt64(3), 256 => row.GetInt64(4), _ => 0 });
    }

    /// <summary>
    /// 有在途任务时只复核其版本, 其他图片的完成或加入不会中止该任务
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <param name="current">需续期的任务, 为空时取队首</param>
    /// <returns>该版本当前应运行的阶段, 已失效或完成时为空</returns>
    internal async Task<RenderJob?> NextAsync(CancellationToken ct, RenderJob? current = null)
    {
        if (current is null)
        {
            return (await NextBatchAsync([], 0, ct)).FirstOrDefault();
        }
        return await db.QuerySingleOrDefaultAsync(PendingMedia +
            " AND s.account=$account AND a.source=$source AND a.fingerprint=$key", ReadJob, p =>
        {
            p.AddWithValue("$model", ClipModel.Profile);
            p.AddWithValue("$account", current.Account);
            p.AddWithValue("$source", current.Source);
            p.AddWithValue("$key", current.Key);
        }, ct);
    }

    /// <summary>
    /// 按账号和任务组轮转补位, 优先分给在途数少的组, 不重复领取同一版本
    /// </summary>
    /// <param name="running">尚未退出的后台任务, 含正在取消的版本</param>
    /// <param name="lastAccount">上次取得空位的账号, 首轮为零</param>
    /// <param name="ct">算力许可过期或服务关闭信号</param>
    /// <param name="limit">调度器本轮临时并发上限</param>
    /// <returns>不超过应用和账号剩余额度的工作项</returns>
    internal async Task<List<RenderJob>> NextBatchAsync(IReadOnlyCollection<RenderJob> running, long lastAccount, CancellationToken ct,
        int limit = MaxConcurrency)
    {
        limit = Math.Clamp(limit, 1, MaxConcurrency);
        var result = new List<RenderJob>();
        if (running.Count >= limit)
        {
            return result;
        }
        var owners = await db.QueryListAsync("""
            SELECT DISTINCT s.account,coalesce(l.media,2),coalesce(o.flags,0)&3,
              coalesce(p.flags,0)|CASE WHEN m.account IS NOT NULL THEN 256 ELSE 0 END
            FROM sources s LEFT JOIN privacy_options o ON o.account=s.account
            LEFT JOIN semantic_settings m ON m.account=s.account
            LEFT JOIN processing_limits l ON l.account=s.account LEFT JOIN preferences p ON p.account=s.account
            WHERE s.derive=1 AND s.expires>unixepoch('subsec')*1000 AND coalesce(p.paused,0)=0
            ORDER BY s.account<=$last,s.account
            """, r => (Account: r.GetInt64(0), Limit: r.GetInt32(1), Privacy: r.GetInt32(2), Analysis: r.GetInt32(3)), p => p.AddWithValue("$last", lastAccount), ct);
        foreach (var owner in owners)
        {
            var busy = running.Where(j => j.Account == owner.Account).ToArray();
            var free = Math.Min(MediaSchedule.Apply(owner.Limit, limit) - busy.Length, limit - running.Count - result.Count);
            if (free <= 0)
            {
                continue;
            }
            // 每组额外包含所有可能被在途版本占据的位置, 即使阶段已改变也要排除该版本。
            var candidates = await db.QueryListAsync(DispatchCandidates, ReadJob, p =>
            {
                p.AddWithValue("$model", ClipModel.Profile);
                p.AddWithValue("$account", owner.Account);
                // 这些提前过滤条件只跳过确定未启用或已完成的组, 实际派发仍以当前权限和用途为准。
                p.AddWithValue("$privacy", owner.Privacy);
                p.AddWithValue("$analysis", owner.Analysis);
                p.AddWithValue("$limit", busy.Length + free);
            }, ct);
            if (candidates.Count == 0)
            {
                nextGroup.Remove(owner.Account);
                continue;
            }
            var available = candidates.Where(j => !busy.Any(b => b.Source == j.Source && b.Key == j.Key)).ToList();
            var counts = new int[3];
            foreach (var job in busy)
            {
                counts[DispatchGroup(job)]++;
            }
            var turn = nextGroup.GetValueOrDefault(owner.Account);
            while (free > 0 && available.Count > 0)
            {
                var job = available.MinBy(candidate =>
                {
                    var group = DispatchGroup(candidate);
                    return (counts[group], (group + counts.Length - turn) % counts.Length);
                })!;
                result.Add(job);
                available.Remove(job);
                var selected = DispatchGroup(job);
                counts[selected]++;
                turn = (selected + 1) % counts.Length;
                nextGroup[owner.Account] = turn;
                free--;
            }
            if (running.Count + result.Count == limit)
            {
                break;
            }
        }
        return result;
    }

    /// <summary>
    /// 优先生成缩略图, 文字识别失败不影响其它派生数据
    /// </summary>
    /// <param name="pending">本版本未处理的用途</param>
    /// <returns>下一阶段应提交的任务位</returns>
    private static int NextStage(int pending) => pending == 128 ? 128 : (pending & 1) != 0 ? 1 :
        (pending & 14) != 0 ? pending & 14 : (pending & 48) != 0 ? pending & 48 : (pending & 256) != 0 ? 256 : pending & 64;

    /// <summary>
    /// 记录损坏文件的指数退避, 不阻塞其它资产
    /// </summary>
    /// <param name="job">失败的版本</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="reason">脱敏的失败类型</param>
    /// <returns>受影响记录数</returns>
    internal Task<int> DeferAsync(RenderJob job, CancellationToken ct, string reason = "decode") =>
        job.Flags == 256 ? DeferSemanticAsync(job, ct) : db.ExecuteWriteAsync("""
        INSERT INTO photo_details(asset,failure)
        SELECT asset_id,$reason FROM assets WHERE source=$source AND fingerprint=$key
        ON CONFLICT(asset) DO UPDATE SET failure=excluded.failure;
        UPDATE renders SET retry=unixepoch()+(30<<failures),failures=failures+1 WHERE asset IN
        (SELECT asset_id FROM assets WHERE source=$source AND fingerprint=$key)
        """, p =>
    {
        p.AddWithValue("$reason", reason);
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
            SELECT r.asset,r.accessed,CASE WHEN $hd THEN r.preview ELSE r.thumb END FROM renders r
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
    /// 在结果写事务内核对可见版本, 后台还需确认用途仍开启且没有重复提交
    /// </summary>
    /// <param name="tx">持有写锁的结果事务</param>
    /// <param name="account">媒体所属账号</param>
    /// <param name="source">来源代次</param>
    /// <param name="key">原件版本指纹</param>
    /// <param name="flags">本次分析位, 零仅用于前台主动提交</param>
    /// <param name="ct">取消事务的信号</param>
    /// <returns>当前资产编号, 不允许写入时为零</returns>
    private static Task<long> AnalysisAssetAsync(SqliteWriteSession tx, long account, string source, string key, int flags,
        CancellationToken ct) => tx.QuerySingleOrDefaultAsync("""
            SELECT a.asset_id FROM visible_assets a JOIN sources s ON s.id=a.source
            JOIN renders r ON r.asset=a.asset_id AND r.account=s.account LEFT JOIN preferences p ON p.account=s.account
            WHERE s.account=$account AND a.source=$source AND a.fingerprint=$key AND s.expires>unixepoch('subsec')*1000
              AND ($flags=0 OR (s.derive=1 AND NOT a.video AND p.paused=0 AND ($flags&~p.flags)=0 AND (r.done&$flags)=0))
            """, r => r.GetInt64(0), p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$source", source);
            p.AddWithValue("$key", key);
            p.AddWithValue("$flags", flags);
        }, ct);

    /// <summary>
    /// 在同一写事务内推进已核验版本的分析进度并清除退避, 取消或失败时与结果一起回滚
    /// </summary>
    /// <param name="tx">保存本次分析结果的事务</param>
    /// <param name="asset">本事务已核验的当前资产编号</param>
    /// <param name="flags">本次已写入的后台分析用途位</param>
    /// <param name="ct">取消事务的信号</param>
    /// <returns>完成标记与失败清理的异步任务</returns>
    private static Task CompleteAnalysisAsync(SqliteWriteSession tx, long asset, int flags, CancellationToken ct) =>
        tx.ExecuteAsync("""
            UPDATE renders SET done=done|$flags,failures=0,retry=0 WHERE asset=$asset;
            UPDATE photo_details SET failure=NULL WHERE asset=$asset AND failure IS NOT NULL;
            """, p =>
        {
            p.AddWithValue("$asset", asset);
            p.AddWithValue("$flags", flags);
        }, ct);

    /// <summary>
    /// 仅写入缩略图或前台预览, 不允许单独推进其他分析阶段的完成标记
    /// </summary>
    /// <param name="job">处理任务, 零标志表示用户即时浏览</param>
    /// <param name="bytes">当前版本已生成的图像</param>
    /// <param name="hd">是否为高清图</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="pixels">本次解码获知的原图或影片每帧像素数, 未取得时不覆盖已知值</param>
    /// <returns>本次写入是否在有效授权下提交成功</returns>
    internal async Task<bool> SaveRenderAsync(RenderJob job, byte[] bytes, bool hd, CancellationToken ct, long? pixels = null)
    {
        if (job.Flags is not (0 or 1) || job.Flags == 1 && hd || bytes.Length == 0)
        {
            throw new ArgumentException();
        }
        return await db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var asset = await tx.QuerySingleOrDefaultAsync("""
                UPDATE renders SET thumb=CASE WHEN $hd THEN thumb ELSE $bytes END,
                  pixels=coalesce($pixels,pixels),preview=CASE WHEN $hd THEN $bytes ELSE preview END,accessed=unixepoch(),
                  failures=CASE WHEN $background THEN 0 ELSE failures END,retry=CASE WHEN $background THEN 0 ELSE retry END,
                  done=done|CASE WHEN $hd THEN 0 ELSE 1 END WHERE account=$account
                  AND (NOT $background OR (done&1)=0) AND asset IN (
                    SELECT a.asset_id FROM visible_assets a JOIN sources s ON s.id=a.source LEFT JOIN preferences p ON p.account=s.account
                    WHERE s.account=$account AND s.expires>unixepoch('subsec')*1000 AND a.source=$source AND a.fingerprint=$key
                    AND (NOT $background OR (s.derive=1 AND coalesce(p.paused,0)=0)))
                RETURNING asset
                """, r => r.GetInt64(0), p =>
            {
                p.AddWithValue("$background", job.Flags == 1);
                p.AddWithValue("$account", job.Account);
                p.AddWithValue("$source", job.Source);
                p.AddWithValue("$key", job.Key);
                p.AddWithValue("$bytes", bytes);
                p.AddWithValue("$pixels", pixels is > 0 and <= 120000000 ? pixels.Value : DBNull.Value);
                p.AddWithValue("$hd", hd);
            }, token);
            if (asset != 0 && job.Flags == 1)
            {
                await tx.ExecuteAsync("UPDATE photo_details SET failure=NULL WHERE asset=$asset AND failure IS NOT NULL",
                    p => p.AddWithValue("$asset", asset), token);
            }
            if (asset != 0 && await tx.QueryScalarInt64Async("""
                SELECT EXISTS(SELECT 1 FROM render_usage u LEFT JOIN preferences p ON p.account=u.account
                  WHERE u.account=$account AND u.bytes>coalesce(p.quota,2048)*1048576)
                """, p => p.AddWithValue("$account", job.Account), token) != 0)
            {
                await tx.ExecuteAsync(TrimSql, p => p.AddWithValue("$account", job.Account), token);
            }
            return asset != 0;
        }, ct);
    }

    /// <summary>
    /// 按账号配额优先保留最近访问的条目, 驱逐后按需恢复以避免后台循环重建
    /// </summary>
    private const string TrimSql = """
        WITH sizes AS (SELECT r.asset,r.accessed,coalesce(length(r.thumb),0)+coalesce(length(r.preview),0) AS bytes
          FROM renders r JOIN assets a ON a.asset_id=r.asset JOIN sources s ON s.id=a.source
          WHERE s.account=$account AND (r.thumb IS NOT NULL OR r.preview IS NOT NULL)),
        budget AS (SELECT coalesce((SELECT quota FROM preferences WHERE account=$account),2048)*1048576 AS cap),
        ranked AS (SELECT asset,sum(bytes) OVER(ORDER BY accessed DESC,asset DESC) AS total FROM sizes)
        UPDATE renders SET preview=NULL,thumb=NULL WHERE (SELECT bytes FROM render_usage WHERE account=$account)>(SELECT cap FROM budget)
        AND asset IN (SELECT asset FROM ranked WHERE total>(SELECT cap*0.95 FROM budget))
        """;

    /// <summary>
    /// 查询分阶段进度或调整个人后台处理项目, 仅暂停或改变并发时保留其他选项与缓存
    /// </summary>
    /// <param name="account">登录账号</param>
    /// <param name="input">仅查询时为空</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>状态和个人占用量</returns>
    internal async Task<JsonObject> SettingsAsync(long account, JsonObject? input, CancellationToken ct)
    {
        var media = ReadLimit(input, "concurrency");
        var scan = ReadLimit(input, "scanConcurrency");
        if (input is { Count: 1 } && input["paused"]?.GetValue<bool>() is bool paused)
        {
            await db.ExecuteWriteAsync("""
                INSERT INTO preferences(account,paused) VALUES($account,$paused)
                ON CONFLICT(account) DO UPDATE SET paused=excluded.paused;
                """, p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$paused", paused);
            }, ct);
        }
        else if (input is { Count: > 0 } && input.All(pair => pair.Key is "concurrency" or "scanConcurrency"))
        {
            await db.ExecuteWriteAsync(SaveLimits, p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$media", (object?)media ?? DBNull.Value);
                p.AddWithValue("$scan", (object?)scan ?? DBNull.Value);
            }, ct);
        }
        else if (input is not null)
        {
            var quota = input["quota"]?.GetValue<int>() ?? throw new ArgumentException();
            var flags = input["flags"]?.GetValue<int>() ?? throw new ArgumentException();
            if (quota is < 16 or > 65536 || (flags & ~126) != 0)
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
                DELETE FROM semantic_retries WHERE owner=$account AND ($retry OR $reset);
                UPDATE renders SET retry=0,failures=0 WHERE account=$account AND ($retry OR ((1|$flags)&~done)=0);
                UPDATE photo_details SET failure=NULL WHERE failure IS NOT NULL AND asset IN
                  (SELECT asset FROM renders WHERE account=$account AND ($reset OR $retry OR failures=0));
                INSERT INTO preferences VALUES($account,coalesce($paused,0),$flags,$quota)
                ON CONFLICT(account) DO UPDATE SET paused=coalesce($paused,preferences.paused),flags=$flags,quota=$quota;
                UPDATE renders SET thumb=NULL,preview=NULL,done=done&~1,retry=0,failures=0
                 WHERE $reset AND asset IN (SELECT asset_id FROM assets JOIN sources ON id=source WHERE account=$account);
                """ + SaveLimits, p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$flags", flags);
                p.AddWithValue("$media", (object?)media ?? DBNull.Value);
                p.AddWithValue("$scan", (object?)scan ?? DBNull.Value);
                p.AddWithValue("$paused", (object?)input["paused"]?.GetValue<bool>() ?? DBNull.Value);
                p.AddWithValue("$retry", input["retry"]?.GetValue<bool>() ?? false);
                p.AddWithValue("$reset", input["reset"]?.GetValue<bool>() ?? false);
                p.AddWithValue("$quota", quota);
            }, ct);
            await db.ExecuteWriteAsync(TrimSql, p => p.AddWithValue("$account", account), ct);
        }
        var state = (await db.QuerySingleOrDefaultAsync("""
            SELECT coalesce(p.paused,0),coalesce(p.flags,0),coalesce(p.quota,2048),
            coalesce((SELECT bytes FROM render_usage WHERE account=$account),0),
            (SELECT json_object('total',count(*),
               'pending',count(*) FILTER(WHERE (v.state='waiting' AND r.failures<4) OR (v.state IN ('ordinary','safe') AND (
                 (r.failures<4 AND ((1|CASE WHEN a.video THEN 0 ELSE coalesce(p.flags,0) END)&~r.done)!=0)
                 OR (o.account IS NOT NULL AND s.media AND s.preview AND NOT a.video AND (r.done&257)=1 AND coalesce(q.failures,0)<4)))),
               'complete',count(*) FILTER(WHERE v.state IN ('ordinary','safe')
                 AND ((1|CASE WHEN a.video THEN 0 ELSE coalesce(p.flags,0) END)&~r.done)=0
                 AND (o.account IS NULL OR NOT s.media OR NOT s.preview OR a.video OR (r.done&256)!=0)),
               'failed',count(*) FILTER(WHERE r.failures>=4 OR q.failures>=4),
               'privacyTotal',count(*) FILTER(WHERE (po.flags&3)!=0 AND (NOT a.video OR (po.flags&4)!=0)),
               'privacyPending',count(*) FILTER(WHERE v.state='waiting'),
               'privacyReview',count(*) FILTER(WHERE v.state IN ('review','manual')),
               'thumbTotal',count(*) FILTER(WHERE v.state IN ('safe','ordinary')),
               'thumbs',count(*) FILTER(WHERE v.state IN ('safe','ordinary') AND (r.done&1)!=0),
               'cached',count(*) FILTER(WHERE r.thumb IS NOT NULL),
               'waiting',count(*) FILTER(WHERE r.failures BETWEEN 1 AND 3 OR q.failures BETWEEN 1 AND 3),
               'classified',count(*) FILTER(WHERE v.state IN ('safe','ordinary') AND NOT a.video
                 AND (p.flags&14)!=0 AND (p.flags&14&~r.done)=0),
               'details',count(*) FILTER(WHERE v.state IN ('safe','ordinary') AND NOT a.video
                 AND (p.flags&48)!=0 AND (p.flags&48&~r.done)=0),
               'semanticTotal',count(*) FILTER(WHERE v.state IN ('safe','ordinary') AND NOT a.video
                 AND o.account IS NOT NULL AND s.media AND s.preview
                 AND (r.failures<4 OR NOT EXISTS(SELECT 1 FROM semantic_unreadable u WHERE u.asset=r.asset))),
               'semantic',count(*) FILTER(WHERE v.state IN ('safe','ordinary') AND NOT a.video
                 AND o.account IS NOT NULL AND s.media AND s.preview AND (r.done&256)!=0),
               'ocrTotal',count(*) FILTER(WHERE v.state IN ('safe','ordinary') AND NOT a.video),
               'ocr',count(*) FILTER(WHERE v.state IN ('safe','ordinary') AND NOT a.video AND (r.done&64)!=0))
             FROM renders r JOIN assets a ON a.asset_id=r.asset JOIN sources s ON s.id=a.source
             JOIN privacy_scope v ON v.asset=r.asset LEFT JOIN privacy_options po ON po.account=s.account
             LEFT JOIN semantic_settings o ON o.account=s.account AND o.model=$model
             LEFT JOIN semantic_retries q ON q.asset=r.asset AND q.owner=o.account
             WHERE s.account=$account AND s.derive=1 AND s.expires>unixepoch('subsec')*1000 AND a.fingerprint IS NOT NULL),
            coalesce(l.media,2),coalesce(l.scan,2)
            FROM (SELECT $account AS id) u LEFT JOIN preferences p ON p.account=u.id
            LEFT JOIN processing_limits l ON l.account=u.id
            """, r =>
        {
            var result = new JsonObject
            {
                ["paused"] = r.GetBoolean(0), ["flags"] = r.GetInt64(1), ["quota"] = r.GetInt64(2), ["bytes"] = r.GetInt64(3),
                ["concurrency"] = r.GetInt64(5), ["scanConcurrency"] = r.GetInt64(6)
            };
            foreach (var entry in JsonNode.Parse(r.GetString(4))!.AsObject())
            {
                result[entry.Key] = entry.Value!.GetValue<long>();
            }
            return result;
        }, p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$model", ClipModel.Profile);
        }, ct))!;
        state["pipeline"] = Metrics.Snapshot(account, state["paused"]!.GetValue<bool>());
        return state;
    }

    /// <summary>
    /// 单项并发上限, 控制目录读取和媒体解码资源占用
    /// </summary>
    internal const int MaxConcurrency = 4;

    /// <summary>
    /// 仅更新明确提供的上限, 完整保存时与原有设置同事务提交
    /// </summary>
    private const string SaveLimits = """
        INSERT INTO processing_limits(account,media,scan)
          SELECT $account,coalesce($media,2),coalesce($scan,2) WHERE $media IS NOT NULL OR $scan IS NOT NULL
          ON CONFLICT(account) DO UPDATE SET media=coalesce($media,processing_limits.media),scan=coalesce($scan,processing_limits.scan);
        """;

    /// <summary>
    /// 仅接受整数上限, 未传入时保留现值
    /// </summary>
    /// <param name="input">设置请求, 仅查询时为空</param>
    /// <param name="key">要检查的并发字段</param>
    /// <returns>合法的并发数或空</returns>
    /// <exception cref="ArgumentException">显式传入空值, 非整数或超过范围时抛出</exception>
    private static int? ReadLimit(JsonObject? input, string key)
    {
        if (input is null || !input.TryGetPropertyValue(key, out var node))
        {
            return null;
        }
        if (node is not JsonValue value || !value.TryGetValue<int>(out var limit) || limit is < 1 or > MaxConcurrency)
        {
            throw new ArgumentException();
        }
        return limit;
    }

    /// <summary>
    /// 领取新批次时仅查询当前账号的并发上限, 不扫描媒体统计
    /// </summary>
    /// <param name="account">当前任务的拥有账号</param>
    /// <param name="ct">取消信号</param>
    /// <returns>媒体和目录并发数, 未设置的账号各为二</returns>
    internal Task<(int Media, int Scan)> ReadConcurrencyAsync(long account, CancellationToken ct) =>
        db.QuerySingleOrDefaultAsync("""
            SELECT coalesce(l.media,2),coalesce(l.scan,2) FROM (SELECT $account AS id) u
            LEFT JOIN processing_limits l ON l.account=u.id
            """, r => (r.GetInt32(0), r.GetInt32(1)), p => p.AddWithValue("$account", account), ct);
}
