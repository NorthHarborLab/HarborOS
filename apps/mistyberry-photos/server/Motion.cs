using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 在原图和伴随视频分属不同时间线页时查找可播放的配对文件
/// </summary>
internal static partial class GalleryApi
{
    /// <summary>
    /// 只返回当前账号同一目录内已核权的唯一视频, 不扩展共享权限
    /// </summary>
    /// <param name="app">相册服务</param>
    /// <param name="store">本机相册库</param>
    /// <param name="sdk">文件授权客户端</param>
    private static void MapMotion(WebApplication app, PhotoStore store, MistyBerryKernelSdkClient sdk)
    {
        app.MapGet("/motion/{source}/{key}", async (HttpContext ctx, string source, string key, CancellationToken ct) =>
        {
            _ = Media(source, key);
            var companion = await store.MotionAsync(Account(ctx), source, key, ct);
            if (companion is not null)
            {
                var refs = new JsonArray((JsonNode)new JsonObject { ["source"] = source, ["key"] = key }, companion);
                if ((await AllowedAsync(sdk, refs, ct)).Count == 2)
                {
                    return Results.Json(companion, PhotoJson.Default.JsonObject);
                }
            }
            return Results.NoContent();
        });
    }
}

/// <summary>
/// 查找动态照片的伴随文件, 不修改两项原件的索引与整理结果
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 按当前照片的完整路径匹配伴随视频, 同名多文件时保留独立入口
    /// </summary>
    /// <param name="account">当前账号</param>
    /// <param name="source">当前授权代次</param>
    /// <param name="key">静态照片指纹</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>已配对的视频引用或空</returns>
    internal async Task<JsonObject?> MotionAsync(long account, string source, string key, CancellationToken ct)
    {
        var rows = await db.QueryListAsync("""
            WITH still AS (
              SELECT a.source, substr(a.path,1,length(a.path)-CASE WHEN lower(substr(a.path,-4))='.jpg' THEN 4 ELSE 5 END) AS stem,
                 s.large_video FROM visible_assets a JOIN sources s ON s.id=a.source
              WHERE s.account=$account AND s.expires>unixepoch('subsec')*1000 AND s.media=1 AND s.preview=1
                AND a.source=$source AND a.fingerprint=$key
                AND (lower(substr(a.path,-4))='.jpg' OR lower(substr(a.path,-5)) IN ('.jpeg','.heic','.heif','.avif')))
            SELECT b.fingerprint,b.path,CAST(substr(b.version,instr(b.version,'/')+1) AS INTEGER),still.large_video
            FROM still JOIN visible_assets b ON b.source=still.source AND b.path>=still.stem||'.' AND b.path<still.stem||'/'
            WHERE b.fingerprint IS NOT NULL AND lower(substr(b.path,length(still.stem)+1)) IN ('.mov','.mp4') LIMIT 2
            """, r => (Key: r.GetString(0), Path: r.GetString(1), Size: r.GetInt64(2), Large: r.GetBoolean(3)), p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$source", source);
            p.AddWithValue("$key", key);
        }, ct);
        if (rows.Count != 1 || (rows[0].Size > 128L * 1024 * 1024 && !rows[0].Large))
        {
            return null;
        }
        return new JsonObject { ["source"] = source, ["key"] = rows[0].Key, ["path"] = rows[0].Path, ["size"] = rows[0].Size };
    }
}
