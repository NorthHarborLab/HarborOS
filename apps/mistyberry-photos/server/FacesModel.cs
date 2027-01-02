using System.Text.Json.Nodes;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 配置仅本账号使用的内置检测器, 不接收模型路径或外来权重
/// </summary>
internal static partial class GalleryApi
{
    /// <summary>
    /// 查看当前推理配置或切回轻量检测器
    /// </summary>
    /// <param name="app">相册服务</param>
    /// <param name="store">本机相册数据库</param>
    private static void MapFaceModel(WebApplication app, PhotoStore store)
    {
        app.MapMethods("/face-model", ["GET", "POST"], async (HttpContext ctx, CancellationToken ct) =>
        {
            var account = Account(ctx);
            if (HttpMethods.IsPost(ctx.Request.Method))
            {
                var input = await InputAsync(ctx);
                var revision = input["revision"]?.GetValue<long>() ?? -1;
                var changed = input["rebuild"]?.GetValue<bool>() == true
                    ? await store.RebuildFacesAsync(account, revision, ct)
                    : await store.SelectDetectorAsync(account, input["detector"]?.ToString() ?? "", revision, ct);
                if (!changed)
                {
                    return Results.Conflict();
                }
            }
            return Results.Json(await store.FaceModelAsync(account, ct), PhotoJson.Default.JsonObject);
        });
    }
}

/// <summary>
/// 将人脸检测器与识别向量空间分开版本管理
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 返回本账号当前模型及用途状态, 首次使用默认保留轻量检测器
    /// </summary>
    /// <param name="account">相册所有者</param>
    /// <param name="ct">取消信号</param>
    /// <returns>检测器, 配置代次和后台用途开关</returns>
    internal async Task<JsonObject> FaceModelAsync(long account, CancellationToken ct) =>
        (await db.QuerySingleOrDefaultAsync("""
            SELECT coalesce(f.detector,'tiny'),coalesce(f.revision,0),coalesce(p.flags,0)&8,coalesce(p.paused,0)
            FROM (SELECT $account AS account) a LEFT JOIN face_profiles f USING(account) LEFT JOIN preferences p USING(account)
            """, r => new JsonObject
        {
            ["detector"] = r.GetString(0), ["revision"] = r.GetInt64(1), ["enabled"] = r.GetInt32(2) != 0,
            ["paused"] = r.GetBoolean(3)
        }, p => p.AddWithValue("$account", account), ct))!;

    /// <summary>
    /// 只影响后续的推理, 不删除旧框, 归类与纠错记录
    /// </summary>
    /// <param name="account">相册所有者</param>
    /// <param name="detector">允许使用的已打包检测器</param>
    /// <param name="revision">操作者看到的配置代次</param>
    /// <param name="ct">取消信号</param>
    /// <returns>成功变更且代次有效时为真</returns>
    internal async Task<bool> SelectDetectorAsync(long account, string detector, long revision, CancellationToken ct) =>
        detector is "tiny" or "ssd" && await db.ExecuteWriteAsync("""
            INSERT INTO face_profiles(account,detector,revision)
            SELECT $account,$detector,$revision+1 WHERE $revision=coalesce((SELECT revision FROM face_profiles WHERE account=$account),0)
            ON CONFLICT(account) DO UPDATE SET detector=excluded.detector,revision=excluded.revision;
            """, p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$detector", detector);
            p.AddWithValue("$revision", revision);
        }, ct) == 1;

    /// <summary>
    /// 按当前检测器重新派发已授权图像, 保留人工操作及其他处理位, 未完成项目沿用原有持久化队列续跑
    /// </summary>
    /// <param name="account">当前账号</param>
    /// <param name="revision">请求方上次读取的配置代次</param>
    /// <param name="ct">取消信号</param>
    /// <returns>仅在人物分析已启用且配置未改变时成功</returns>
    internal Task<bool> RebuildFacesAsync(long account, long revision, CancellationToken ct) =>
        db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            if (await tx.ExecuteAsync("""
                INSERT INTO face_profiles(account,detector,revision)
                SELECT p.account,coalesce(f.detector,'tiny'),$revision+1 FROM preferences p
                  LEFT JOIN face_profiles f ON f.account=p.account
                  WHERE p.account=$account AND (p.flags&8)!=0 AND coalesce(f.revision,0)=$revision
                ON CONFLICT(account) DO UPDATE SET revision=excluded.revision
                """, p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$revision", revision);
            }, token) != 1)
            {
                return false;
            }
            await tx.ExecuteAsync("""
                UPDATE renders SET done=done&~8 WHERE account=$account AND asset IN (
                  SELECT a.asset_id FROM assets a JOIN sources s ON s.id=a.source WHERE s.account=$account
                  AND s.derive AND NOT a.video AND s.expires>unixepoch('subsec')*1000);
                UPDATE media_labels SET faces_scanned=0 WHERE asset IN (
                  SELECT a.asset_id FROM assets a JOIN sources s ON s.id=a.source WHERE s.account=$account
                  AND s.derive AND NOT a.video AND s.expires>unixepoch('subsec')*1000);
                UPDATE face_matches SET review=1 WHERE face IN (
                  SELECT x.face FROM replaceable_faces x JOIN assets a ON a.asset_id=x.asset
                    JOIN sources s ON a.source=s.id WHERE x.account=$account AND s.account=$account
                    AND s.derive AND NOT a.video AND s.expires>unixepoch('subsec')*1000);
                """, p => p.AddWithValue("$account", account), token);
            return true;
        }, ct);
}
