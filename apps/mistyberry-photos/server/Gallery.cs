using System.Text.Json.Nodes;
using MistyBerry.Sqlite;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 管理按账号隔离的相册成员与用户选择计算的媒体特征
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 将当前可见清单与已入库版本相交, 不从历史索引恢复隐藏项目
    /// </summary>
    /// <param name="account">当前用户</param>
    /// <param name="id">来源代次</param>
    /// <param name="files">文件服务实时清单</param>
    /// <param name="ct">取消信号</param>
    /// <returns>可见项目及其相册和分类引用</returns>
    internal Task<List<JsonObject>> GalleryAsync(long account, string id, JsonArray files, CancellationToken ct) =>
        db.QueryListAsync("""
            SELECT a.path,a.fingerprint,f.value->>'modified',f.value->>'size',m.scene,m.place,m.taken,
              coalesce(m.faces_scanned,0),
              (SELECT json_group_array(album) FROM album_items WHERE asset=a.asset_id),
              (SELECT json_group_array(json_object('id',p.id,'name',p.name,'crop',json(x.crop),
                    'face',x.face,'alias',p.alias,'cover',coalesce(x.face=p.cover,0),'confirmed',x.confirmed,'quality',x.quality,'publication',x.publication))
                 FROM face_publication x JOIN people p ON p.id=x.person WHERE x.asset=a.asset_id AND p.account=$account
                   AND x.publication='person')
            FROM json_each($files) f JOIN visible_assets a ON a.source=$id AND a.path=f.value->>'path'
              JOIN sources s ON s.id=a.source LEFT JOIN media_labels m ON m.asset=a.asset_id
            WHERE s.account=$account AND s.expires>unixepoch('subsec')*1000 AND a.fingerprint IS NOT NULL
              AND a.version=(f.value->>'modified') || '/' || (f.value->>'size')
            """, r => new JsonObject
        {
            ["source"] = id, ["path"] = r.GetString(0), ["key"] = r.GetString(1),
            ["modified"] = (r.GetInt64(2) - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerMillisecond,
            ["size"] = r.GetInt64(3), ["scene"] = r.IsNull(4) ? null : r.GetString(4),
            ["place"] = r.IsNull(5) ? null : r.GetString(5), ["taken"] = r.IsNull(6) ? null : r.GetInt64(6),
            ["scanned"] = r.GetBoolean(7), ["albums"] = JsonNode.Parse(r.GetString(8)),
            ["people"] = JsonNode.Parse(r.GetString(9))
        }, p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$id", id);
            p.AddWithValue("$files", files.ToJsonString());
        }, ct);

    /// <summary>
    /// 读取当前账号的手动相册, 数量由实时可见成员计算
    /// </summary>
    /// <param name="account">当前账号</param>
    /// <param name="ct">取消信号</param>
    /// <returns>包含空相册的清单</returns>
    internal Task<List<JsonObject>> AlbumsAsync(long account, CancellationToken ct) =>
        db.QueryListAsync("SELECT id,name,rule,ordering FROM albums WHERE account=$account ORDER BY rowid DESC",
            r => new JsonObject { ["id"] = r.GetString(0), ["name"] = r.GetString(1), ["order"] = r.GetString(3), ["rule"] = r.IsNull(2) ? null : r.GetString(2) },
            p => p.AddWithValue("$account", account), ct);

    /// <summary>
    /// 原子调整手动相册或人物名称, 始终按账号和来源版本约束成员
    /// </summary>
    /// <param name="account">操作账号</param>
    /// <param name="input">结构化操作与引用</param>
    /// <param name="ct">取消信号</param>
    /// <returns>是否完成操作</returns>
    internal Task<bool> EditAsync(long account, JsonObject input, CancellationToken ct) =>
        db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var action = input["action"]?.ToString();
            var id = action == "create" ? Guid.NewGuid().ToString("N") : input["id"]?.ToString() ?? "";
            var name = input["name"]?.ToString().Trim() ?? "";
            if (action is "create" or "rename" or "person" && (name.Length is < 1 or > 80 || name.Any(char.IsControl)))
            {
                return false;
            }
            var rule = input["rule"]?.ToString().Trim();
            if (rule is { Length: > 128 } || rule?.Any(char.IsControl) == true)
            {
                throw new ArgumentException();
            }
            var sql = action switch
            {
                "create" => "INSERT OR IGNORE INTO albums(id,account,name,rule) VALUES($id,$account,$name,$rule)",
                "rename" => "UPDATE OR IGNORE albums SET name=$name WHERE account=$account AND id=$id",
                "delete" => "DELETE FROM albums WHERE account=$account AND id=$id",
                "person" => """
                    DELETE FROM face_undo WHERE account=$account AND EXISTS(
                      SELECT 1 FROM people WHERE account=$account AND id=$id);
                    UPDATE people SET name=$name WHERE account=$account AND id=$id;
                    """,
                "clear" => """
                    INSERT INTO face_profiles VALUES($account,'tiny',1)
                      ON CONFLICT(account) DO UPDATE SET revision=revision+1;
                    UPDATE preferences SET flags=0 WHERE account=$account;
                    UPDATE renders SET done=done&1,retry=0,failures=0 WHERE account=$account;
                    UPDATE photo_details SET failure=NULL WHERE asset IN (SELECT asset FROM renders WHERE account=$account);
                    DELETE FROM media_labels WHERE asset IN (SELECT asset_id FROM assets JOIN sources ON id=source WHERE account=$account);
                    DELETE FROM people WHERE account=$account;
                    DELETE FROM semantic_settings WHERE account=$account;
                    DELETE FROM example_sessions WHERE account=$account;
                    DELETE FROM example_vectors WHERE asset IN (SELECT asset_id FROM assets JOIN sources ON id=source WHERE account=$account);
                    """,
                "add" or "remove" => null,
                _ => throw new ArgumentException()
            };
            if (sql is not null)
            {
                var changed = await tx.ExecuteAsync(sql, p =>
                {
                    p.AddWithValue("$account", account);
                    p.AddWithValue("$id", id);
                    p.AddWithValue("$name", name);
                    p.AddWithValue("$rule", string.IsNullOrEmpty(rule) ? DBNull.Value : rule);
                }, token);
                if (changed == 0 && action != "clear")
                {
                    return false;
                }
            }
            if (!(action == "create" && !string.IsNullOrEmpty(rule)) && action is "add" or "remove" or "create" && input["items"] is JsonArray { Count: > 0 } items)
            {
                var valid = await tx.QueryScalarInt64Async("""
                    SELECT count(*) FROM json_each($items) i JOIN visible_assets a
                      ON a.source=i.value->>'source' AND a.fingerprint=i.value->>'key'
                    JOIN sources s ON s.id=a.source AND s.account=$account AND s.expires>unixepoch('subsec')*1000
                    """, p =>
                {
                    p.AddWithValue("$account", account);
                    p.AddWithValue("$items", items.ToJsonString());
                }, token);
                if (valid != items.Count)
                {
                    throw new ArgumentException();
                }
                var query = """
                    WITH chosen AS (
                      SELECT a.asset_id FROM json_each($items) i JOIN visible_assets a
                        ON a.source=i.value->>'source' AND a.fingerprint=i.value->>'key'
                      JOIN sources s ON s.id=a.source AND s.account=$account AND s.expires>unixepoch('subsec')*1000
                      JOIN albums b ON b.id=$id AND b.account=s.account AND b.rule IS NULL
                    )
                    """ + (action == "remove"
                    ? " DELETE FROM album_items WHERE album=$id AND asset IN chosen"
                    : " INSERT OR IGNORE INTO album_items SELECT $id,asset_id FROM chosen");
                var count = await tx.ExecuteAsync(query, p =>
                {
                    p.AddWithValue("$account", account);
                    p.AddWithValue("$id", id);
                    p.AddWithValue("$items", items.ToJsonString());
                }, token);
                return count > 0;
            }
            return sql is not null;
        }, ct);

    /// <summary>
    /// 保存分类与同账号人脸聚类, 后台结果和完成位一并提交, 前台不更改队列
    /// </summary>
    /// <param name="account">当前账号</param>
    /// <param name="input">已验证媒体引用和分析结果</param>
    /// <param name="ct">取消信号</param>
    /// <param name="flags">后台处理位, 零表示前台主动提交</param>
    /// <returns>是否成功写入当前版本, 失效或重复的后台结果返回假</returns>
    internal Task<bool> AnalyzeAsync(long account, JsonObject input, CancellationToken ct, int flags = 0) =>
        db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            if ((flags & ~14) != 0)
            {
                return false;
            }
            var asset = await AnalysisAssetAsync(tx, account, input["source"]!.ToString(), input["key"]!.ToString(), flags, token);
            if (asset == 0)
            {
                return false;
            }
            var faces = flags == 0 || (flags & 8) != 0 ? input["faces"] as JsonArray : null;
            var detector = input["detector"]?.ToString() ?? "tiny";
            if ((flags & 8) != 0 && faces is null)
            {
                throw new ArgumentException();
            }
            if (faces is not null && await tx.QueryScalarInt64Async("""
                SELECT coalesce((SELECT detector FROM face_profiles WHERE account=$account),'tiny')=$detector
                   AND coalesce((SELECT revision FROM face_profiles WHERE account=$account),0)=$revision
                """, p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$detector", detector);
                p.AddWithValue("$revision", input["revision"]?.GetValue<long>() ?? 0);
            }, token) != 1)
            {
                return false;
            }
            if (faces is not null && !(flags == 0 && input["recheck"]?.GetValue<bool>() == true) &&
                await tx.QueryScalarInt64Async("""
                SELECT count(*) FROM media_labels WHERE asset=$asset AND faces_scanned=1
                """, p => p.AddWithValue("$asset", asset), token) != 0)
            {
                faces = null;
            }
            var scene = flags == 0 || (flags & 2) != 0 ? input["scene"]?.ToString() : null;
            var place = flags == 0 || (flags & 4) != 0 ? input["place"]?.ToString() : null;
            if (faces?.Count > 16 || scene is not (null or "sky" or "night" or "green" or "warm" or "other") ||
                place?.Length > 64 || input["taken"]?.GetValue<long>() is < -8640000000000000 or > 8640000000000000)
            {
                throw new ArgumentException();
            }
            await tx.ExecuteAsync("""
                INSERT INTO media_labels VALUES($asset,$scene,$place,$taken,$scanned)
                ON CONFLICT(asset) DO UPDATE SET scene=coalesce(excluded.scene,scene),
                place=coalesce(excluded.place,place),taken=coalesce(excluded.taken,taken),
                faces_scanned=max(faces_scanned,excluded.faces_scanned)
                """, p =>
            {
                p.AddWithValue("$asset", asset);
                p.AddWithValue("$scene", (object?)scene ?? DBNull.Value);
                p.AddWithValue("$place", (object?)place ?? DBNull.Value);
                p.AddWithValue("$taken", (object?)input["taken"]?.GetValue<long>() ?? DBNull.Value);
                p.AddWithValue("$scanned", faces is not null);
            }, token);
            if (faces is not null && input["recheck"]?.GetValue<bool>() != true)
            {
                await tx.ExecuteAsync("""
                    DELETE FROM face_matches WHERE asset=$asset AND face IN (
                      SELECT face FROM replaceable_faces WHERE asset=$asset AND account=$account)
                    """, p =>
                {
                    p.AddWithValue("$asset", asset);
                    p.AddWithValue("$account", account);
                }, token);
            }
            if (faces is { Count: > 0 })
            {
                await MatchFacesAsync(tx, account, asset, faces, detector, input["recheck"]?.GetValue<bool>() == true, token);
            }
            if (flags != 0)
            {
                await CompleteAnalysisAsync(tx, asset, flags, token);
            }
            return true;
        }, ct);
}
