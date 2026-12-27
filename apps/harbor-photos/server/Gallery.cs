using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Harbor.Sqlite;

namespace Harbor.Photos.Server;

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
              (SELECT json_group_array(json_object('id',p.id,'name',p.name,'crop',json(x.crop)))
                 FROM face_matches x JOIN people p ON p.id=x.person WHERE x.asset=a.asset_id AND p.account=$account)
            FROM json_each($files) f JOIN assets a ON a.source=$id AND a.path=f.value->>'path'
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
        db.QueryListAsync("SELECT id,name,rule FROM albums WHERE account=$account ORDER BY rowid DESC",
            r => new JsonObject { ["id"] = r.GetString(0), ["name"] = r.GetString(1), ["rule"] = r.IsNull(2) ? null : r.GetString(2) },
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
                "person" => "UPDATE people SET name=$name WHERE account=$account AND id=$id",
                "clear" => """
                    UPDATE preferences SET flags=0 WHERE account=$account;
                    UPDATE renders SET done=done&1 WHERE asset IN (SELECT asset_id FROM assets JOIN sources ON id=source WHERE account=$account);
                    DELETE FROM media_labels WHERE asset IN (SELECT asset_id FROM assets JOIN sources ON id=source WHERE account=$account);
                    DELETE FROM people WHERE account=$account;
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
                    SELECT count(*) FROM json_each($items) i JOIN assets a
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
                      SELECT a.asset_id FROM json_each($items) i JOIN assets a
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
    /// 保存本次勾选的分析项, 同一账号内按人脸描述向量的欧氏距离聚类
    /// </summary>
    /// <param name="account">当前账号</param>
    /// <param name="input">已验证媒体引用和分析结果</param>
    /// <param name="ct">取消信号</param>
    /// <param name="flags">后台处理位, 零表示前台主动提交</param>
    /// <returns>是否成功写入当前版本</returns>
    internal Task<bool> AnalyzeAsync(long account, JsonObject input, CancellationToken ct, int flags = 0) =>
        db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var asset = await tx.QueryScalarInt64Async("""
                SELECT coalesce(max(asset_id),0) FROM assets JOIN sources ON id=source WHERE account=$account
                AND source=$id AND fingerprint=$key AND expires>unixepoch('subsec')*1000
                AND ($flags=0 OR (derive=1 AND EXISTS(SELECT 1 FROM preferences WHERE account=$account
                 AND paused=0 AND ($flags&~(1|flags))=0)))
                """, p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$id", input["source"]!.ToString());
                p.AddWithValue("$key", input["key"]!.ToString());
                p.AddWithValue("$flags", flags);
            }, token);
            if (asset == 0)
            {
                return false;
            }
            const string model = "face-api-1.7.15/face_recognition_model";
            var faces = input["faces"] as JsonArray;
            if (faces is not null && await tx.QueryScalarInt64Async("""
                SELECT count(*) FROM media_labels WHERE asset=$asset AND faces_scanned=1
                """, p => p.AddWithValue("$asset", asset), token) != 0)
            {
                faces = null;
            }
            var scene = input["scene"]?.ToString();
            var place = input["place"]?.ToString();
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
            if (faces is null || faces.Count == 0)
            {
                return true;
            }
            var candidates = await tx.QueryListAsync("""
                SELECT p.id,x.descriptor FROM people p JOIN face_matches x ON p.id=x.person
                JOIN assets a ON a.asset_id=x.asset JOIN sources s ON s.id=a.source
                WHERE p.account=$account AND x.model=$model AND s.expires>unixepoch('subsec')*1000 GROUP BY p.id
                """, r => (Id: r.GetString(0), Vector: r.GetBytes(1)), p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$model", model);
            }, token);
            foreach (var face in faces)
            {
                if (face is not JsonObject data || data["descriptor"] is not JsonArray { Count: 128 } descriptor ||
                    data["crop"] is not JsonArray { Count: 4 } crop ||
                    crop.Any(v => v?.GetValue<double>() is not (>= 0 and <= 1)) ||
                    crop[2]!.GetValue<double>() <= 0 || crop[3]!.GetValue<double>() <= 0)
                {
                    throw new ArgumentException();
                }
                var vector = descriptor.Select(x => x?.GetValue<float>() ?? float.NaN).ToArray();
                if (vector.Any(x => !float.IsFinite(x) || Math.Abs(x) > 4))
                {
                    throw new ArgumentException();
                }
                string? person = null;
                var best = 0.48f * 0.48f;
                foreach (var candidate in candidates)
                {
                    var other = MemoryMarshal.Cast<byte, float>(candidate.Vector.AsSpan());
                    var distance = 0f;
                    for (var i = 0; i < vector.Length; i++)
                    {
                        var difference = vector[i] - other[i];
                        distance += difference * difference;
                    }
                    if (distance < best)
                    {
                        best = distance;
                        person = candidate.Id;
                    }
                }
                person ??= Guid.NewGuid().ToString("N");
                await tx.ExecuteAsync("""
                    INSERT OR IGNORE INTO people VALUES($person,$account,NULL);
                    INSERT OR IGNORE INTO face_matches VALUES($asset,$person,$model,$vector,$crop);
                    """, p =>
                {
                    p.AddWithValue("$person", person);
                    p.AddWithValue("$account", account);
                    p.AddWithValue("$asset", asset);
                    p.AddWithValue("$model", model);
                    p.AddWithValue("$crop", crop.ToJsonString());
                    p.AddWithValue("$vector", MemoryMarshal.AsBytes(vector.AsSpan()).ToArray());
                }, token);
            }
            return true;
        }, ct);
}
