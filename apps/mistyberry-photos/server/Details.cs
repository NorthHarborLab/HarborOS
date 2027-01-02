using System.Text.Json.Nodes;
using MistyBerry.Sqlite;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 将用户修订与可重新计算的媒体属性分开保存
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 在同一写事务中核对所有版本, 批量修改评分或单张照片的标题与拍摄时间
    /// </summary>
    /// <param name="account">当前在途账号</param>
    /// <param name="input">包含原件版本引用和显式修改字段的请求</param>
    /// <param name="ct">取消整批写入</param>
    /// <returns>全部版本有效且写入成功时为真</returns>
    internal Task<bool> DescribeAsync(long account, JsonObject input, CancellationToken ct) =>
        db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var pick = input["pick"]?.GetValue<bool>() == true;
            var rating = input["rating"]?.GetValue<int>();
            var caption = input["caption"]?.GetValue<string>()?.Trim();
            var time = input["corrected"]?.GetValue<long>();
            var offset = input["offset"]?.GetValue<int>();
            if (input["items"] is not JsonArray { Count: > 0 and <= 500 } items ||
                rating is < 0 or > 5 || caption is { Length: > 512 } || caption?.Any(char.IsControl) == true ||
                time is < -62135596800000 or > 253402300799999 || offset is < -720 or > 840 ||
                time.HasValue != offset.HasValue || items.Count > 1 && (pick || caption != null || input.ContainsKey("corrected")))
            {
                throw new ArgumentException();
            }
            var rows = await tx.ExecuteAsync("""
                INSERT INTO photo_details(asset,rating,caption,corrected,utc_offset,picked)
                SELECT a.asset_id,coalesce($rating,0),$caption,$time,$offset,CASE WHEN $pick THEN CAST(unixepoch('subsec')*1000 AS INTEGER) END
                FROM json_each($items) j JOIN assets a ON a.source=j.value->>'source' AND a.fingerprint=j.value->>'key'
                JOIN sources s ON s.id=a.source WHERE s.account=$account AND s.expires>unixepoch('subsec')*1000
                ON CONFLICT(asset) DO UPDATE SET rating=coalesce($rating,rating),caption=coalesce($caption,caption),
                  picked=coalesce(excluded.picked,picked),corrected=CASE WHEN $date THEN $time ELSE corrected END,
                  utc_offset=CASE WHEN $date THEN $offset ELSE utc_offset END
                """, p =>
            {
                p.AddWithValue("$items", items.ToJsonString());
                p.AddWithValue("$account", account);
                p.AddWithValue("$pick", pick);
                p.AddWithValue("$rating", (object?)rating ?? DBNull.Value);
                p.AddWithValue("$caption", (object?)caption ?? DBNull.Value);
                p.AddWithValue("$date", input.ContainsKey("corrected"));
                p.AddWithValue("$time", (object?)time ?? DBNull.Value);
                p.AddWithValue("$offset", (object?)offset ?? DBNull.Value);
            }, token);
            if (rows != items.Count)
            {
                throw new ArgumentException();
            }
            return true;
        }, ct);

    /// <summary>
    /// 修改个人相册的显示偏好, 封面仅能引用当前合法成员
    /// </summary>
    /// <param name="account">当前在途账号</param>
    /// <param name="input">相册编号与排序或封面版本, 条件只能修改已有条件相册</param>
    /// <param name="ct">写入取消信号</param>
    /// <returns>变更的相册数量</returns>
    internal Task<int> AppearanceAsync(long account, JsonObject input, CancellationToken ct)
    {
        var order = input["order"]?.ToString();
        var rule = input["rule"]?.ToString().Trim();
        if (order is not (null or "newest" or "oldest" or "name" or "rating") ||
            rule is { Length: 0 or > 128 } || rule?.Any(char.IsControl) == true)
        {
            throw new ArgumentException();
        }
        return db.ExecuteWriteAsync("""
            WITH chosen AS (
              SELECT a.asset_id FROM assets a JOIN sources s ON a.source=s.id
              JOIN album_items i ON i.asset=a.asset_id AND i.album=$id
              WHERE s.account=$account AND s.expires>unixepoch('subsec')*1000 AND a.source=$source AND a.fingerprint=$key)
            UPDATE albums SET ordering=coalesce($order,ordering),rule=coalesce($rule,rule),
              cover=CASE WHEN $reset THEN NULL WHEN $key IS NULL THEN cover ELSE (SELECT asset_id FROM chosen) END
            WHERE account=$account AND id=$id AND ($rule IS NULL OR rule IS NOT NULL)
              AND ($key IS NULL OR EXISTS(SELECT 1 FROM chosen))
            """, p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$id", input["id"]?.ToString() ?? "");
            p.AddWithValue("$order", (object?)order ?? DBNull.Value);
            p.AddWithValue("$rule", (object?)rule ?? DBNull.Value);
            p.AddWithValue("$source", input["source"]?.ToString() ?? "");
            p.AddWithValue("$key", (object?)input["key"]?.ToString() ?? DBNull.Value);
            p.AddWithValue("$reset", input["reset"]?.GetValue<bool>() == true);
        }, ct);
    }

    /// <summary>
    /// 在同一事务中提交拍摄信息, 相似特征或文字识别结果及其完成位
    /// </summary>
    /// <param name="job">后台任务版本和用途</param>
    /// <param name="result">仅包含当前用途的受限数据</param>
    /// <param name="ct">任务取消信号</param>
    /// <returns>成功时为一, 失效或已提交时为零</returns>
    internal Task<int> SaveDetailsAsync(RenderJob job, JsonObject result, CancellationToken ct) =>
        db.ExecuteInWriteTransactionAsync((tx, token) => SaveDetailsAsync(tx, job, result, token), ct);

    /// <summary>
    /// 在现有写事务中复核当前版本与分析权限, 隐私检查放行后也须独立核验文字识别用途
    /// </summary>
    /// <param name="tx">本阶段或隐私检查的写事务</param>
    /// <param name="job">已产生结果的媒体版本及用途位</param>
    /// <param name="result">本阶段输出的受限字段</param>
    /// <param name="ct">取消本次事务的信号</param>
    /// <returns>成功时为一, 失效或已提交时为零</returns>
    private static async Task<int> SaveDetailsAsync(SqliteWriteSession tx, RenderJob job, JsonObject result, CancellationToken ct)
    {
        if (job.Flags is not (16 or 32 or 48 or 64))
        {
            return 0;
        }
        var asset = await AnalysisAssetAsync(tx, job.Account, job.Source, job.Key, job.Flags, ct);
        if (asset == 0)
        {
            return 0;
        }
        await tx.ExecuteAsync("""
            INSERT INTO photo_details(asset,camera,lens,camera_time,camera_zone,visual,recognized)
            VALUES($asset,CASE WHEN $flags&16 THEN json_extract($json,'$.camera') END,
              CASE WHEN $flags&16 THEN json_extract($json,'$.lens') END,
              CASE WHEN $flags&16 THEN json_extract($json,'$.taken') END,
              CASE WHEN $flags&16 THEN json_extract($json,'$.zone') END,
              CASE WHEN $flags&32 THEN json_extract($json,'$.visual') END,
              CASE WHEN $flags&64 THEN json_extract($json,'$.ocr') END)
            ON CONFLICT(asset) DO UPDATE SET
              camera=CASE WHEN $flags&16 THEN excluded.camera ELSE camera END,
              lens=CASE WHEN $flags&16 THEN excluded.lens ELSE lens END,
              camera_time=CASE WHEN $flags&16 THEN excluded.camera_time ELSE camera_time END,
              camera_zone=CASE WHEN $flags&16 THEN excluded.camera_zone ELSE camera_zone END,
              visual=CASE WHEN $flags&32 THEN excluded.visual ELSE visual END,
              recognized=CASE WHEN $flags&64 THEN excluded.recognized ELSE recognized END
            """, p =>
        {
            p.AddWithValue("$asset", asset);
            p.AddWithValue("$flags", job.Flags);
            p.AddWithValue("$json", result.ToJsonString());
        }, ct);
        await CompleteAnalysisAsync(tx, asset, job.Flags, ct);
        return 1;
    }
}
