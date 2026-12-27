using System.Text.Json.Nodes;

namespace Harbor.Photos.Server;

/// <summary>
/// 对当前账号执行时间线分页及用户主动整理操作
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 按拍摄时间和行号稳定分页, 返回前仍须交给文件服务核验可见性
    /// </summary>
    /// <param name="account">当前账号</param>
    /// <param name="cursor">上一页末项时间和行号, 首次为空</param>
    /// <param name="grants">当前有效授权</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>最多二百项和后续游标</returns>
    internal async Task<(List<JsonObject> Rows, string? Next)> PageAsync(long account, string? cursor, JsonArray grants, CancellationToken ct)
    {
        var stamp = long.MaxValue;
        var row = long.MaxValue;
        if (!string.IsNullOrEmpty(cursor) && (cursor.Split('_') is not [var time, var id] ||
            !long.TryParse(time, out stamp) || !long.TryParse(id, out row)))
        {
            throw new ArgumentException();
        }
        var data = await db.QueryListAsync("""
            SELECT a.asset_id,a.stamp,a.source,a.path,a.fingerprint,CAST(substr(a.version,instr(a.version,'/')+1) AS INTEGER),
              (CAST(a.version AS INTEGER)-621355968000000000)/10000,m.taken,m.scene,m.place,coalesce(m.faces_scanned,0),
              coalesce(n.favorite,0),coalesce(n.tags,'[]'),
              (SELECT json_group_array(album) FROM album_items WHERE asset=a.asset_id),
              (SELECT json_group_array(json_object('id',p.id,'name',p.name,'crop',json(x.crop)))
               FROM face_matches x JOIN people p ON p.id=x.person WHERE x.asset=a.asset_id AND p.account=$account)
            FROM assets a JOIN sources s ON a.source=s.id
            LEFT JOIN media_labels m ON m.asset=a.asset_id LEFT JOIN annotations n ON n.source=a.source AND n.path=a.path
            WHERE s.account=$account AND s.expires>unixepoch('subsec')*1000 AND a.fingerprint IS NOT NULL
              AND s.id IN (SELECT value->>'id' FROM json_each($grants))
              AND (a.stamp,a.asset_id)<($stamp,$row)
            ORDER BY a.stamp DESC,a.asset_id DESC LIMIT 201
            """, r => (Cursor: $"{r.GetInt64(1)}_{r.GetInt64(0)}", Item: new JsonObject
        {
            ["source"] = r.GetString(2), ["path"] = r.GetString(3), ["key"] = r.GetString(4),
            ["size"] = r.GetInt64(5), ["modified"] = r.GetInt64(6), ["taken"] = r.IsNull(7) ? null : r.GetInt64(7),
            ["scene"] = r.IsNull(8) ? null : r.GetString(8), ["place"] = r.IsNull(9) ? null : r.GetString(9),
            ["scanned"] = r.GetBoolean(10), ["favorite"] = r.GetBoolean(11), ["tags"] = JsonNode.Parse(r.GetString(12)),
            ["albums"] = JsonNode.Parse(r.GetString(13)), ["people"] = JsonNode.Parse(r.GetString(14))
        }), p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$grants", grants.ToJsonString());
            p.AddWithValue("$stamp", stamp);
            p.AddWithValue("$row", row);
        }, ct);
        return (data.Take(200).Select(x => x.Item).ToList(), data.Count > 200 ? data[199].Cursor : null);
    }

    /// <summary>
    /// 批量更新收藏和标签, 合并人物或将所选照片中的人脸改分到指定人物
    /// </summary>
    /// <param name="account">操作账号</param>
    /// <param name="input">操作类型及文件版本集合</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>有变更时为真</returns>
    internal Task<bool> OrganizeAsync(long account, JsonObject input, CancellationToken ct) =>
        db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var action = input["action"]?.ToString();
            var from = input["id"]?.ToString() ?? "";
            var to = input["target"]?.ToString() ?? "";
            var items = (input["items"] as JsonArray ?? []).ToJsonString();
            var name = input["name"]?.ToString().Trim() ?? "";
            if (name.Length > 80 || name.Any(char.IsControl))
            {
                throw new ArgumentException();
            }
            const string chosen = """
                WITH chosen AS (
                  SELECT a.* FROM json_each($items) i JOIN assets a ON a.source=i.value->>'source' AND a.fingerprint=i.value->>'key'
                  JOIN sources s ON s.id=a.source AND s.account=$account AND s.expires>unixepoch('subsec')*1000
                )

                """;
            if (action is "favorite" or "tag" or "untag")
            {
                if (action != "favorite" && name.Length == 0)
                {
                    throw new ArgumentException();
                }
                var update = action switch
                {
                    "favorite" => "favorite=$fav",
                    "tag" => "tags=(SELECT json_group_array(value) FROM (SELECT value FROM json_each(annotations.tags) UNION SELECT $name))",
                    _ => "tags=(SELECT json_group_array(value) FROM json_each(annotations.tags) WHERE value!=$name)"
                };
                return await tx.ExecuteAsync(chosen + """
                    INSERT INTO annotations(source,path,favorite,tags) SELECT source,path,$fav,
                     CASE WHEN $tag THEN json_array($name) ELSE '[]' END FROM chosen WHERE 1
                    ON CONFLICT(source,path) DO UPDATE SET
                    """ + " " + update, p =>
                {
                    p.AddWithValue("$account", account);
                    p.AddWithValue("$items", items);
                    p.AddWithValue("$fav", action == "favorite" && input["value"]?.GetValue<bool>() == true);
                    p.AddWithValue("$tag", action == "tag");
                    p.AddWithValue("$name", name);
                }, token) > 0;
            }
            if (action is not ("merge" or "move" or "split" or "ignore") || from == to ||
                await tx.QueryScalarInt64Async("SELECT count(*) FROM people WHERE id=$id AND account=$account", p =>
                {
                    p.AddWithValue("$id", from);
                    p.AddWithValue("$account", account);
                }, token) == 0)
            {
                return false;
            }
            if (action == "split")
            {
                to = Guid.NewGuid().ToString("N");
                await tx.ExecuteAsync("INSERT INTO people VALUES($to,$account,nullif($name,''))", p =>
                {
                    p.AddWithValue("$account", account);
                    p.AddWithValue("$to", to);
                    p.AddWithValue("$name", name);
                }, token);
            }
            var condition = " WHERE person=$from AND ($all OR asset IN (SELECT asset_id FROM chosen))";
            if (action != "ignore")
            {
                if (await tx.QueryScalarInt64Async("SELECT count(*) FROM people WHERE id=$id AND account=$account", p =>
                {
                    p.AddWithValue("$id", to);
                    p.AddWithValue("$account", account);
                }, token) == 0)
                {
                    return false;
                }
                await tx.ExecuteAsync(chosen + "INSERT OR IGNORE INTO face_matches SELECT asset,$to,model,descriptor,crop FROM face_matches" + condition, p =>
                {
                    p.AddWithValue("$account", account);
                    p.AddWithValue("$items", items);
                    p.AddWithValue("$all", action == "merge");
                    p.AddWithValue("$from", from);
                    p.AddWithValue("$to", to);
                }, token);
            }
            if (await tx.ExecuteAsync(chosen + "DELETE FROM face_matches" + condition, p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$items", items);
                p.AddWithValue("$all", action == "merge");
                p.AddWithValue("$from", from);
            }, token) == 0)
            {
                throw new ArgumentException();
            }
            return true;
        }, ct);

    /// <summary>
    /// 获取本人手动相册的当前有效成员, 删除时以空名撤销所有动态发布
    /// </summary>
    /// <param name="account">发布者账号</param>
    /// <param name="id">手动相册标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>集合发布载荷</returns>
    internal async Task<JsonObject> CollectionAsync(long account, string id, CancellationToken ct)
    {
        var name = await db.QuerySingleOrDefaultAsync("SELECT name FROM albums WHERE id=$id AND account=$account AND rule IS NULL",
            r => r.GetString(0), p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$id", id);
            }, ct);
        var rows = await db.QueryListAsync("""
            SELECT a.source,a.fingerprint FROM album_items i JOIN assets a ON a.asset_id=i.asset
            JOIN sources s ON s.id=a.source AND s.account=$account WHERE i.album=$id AND s.expires>unixepoch('subsec')*1000
            """, r => new JsonObject { ["source"] = r.GetString(0), ["key"] = r.GetString(1) }, p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$id", id);
        }, ct);
        return new JsonObject { ["collection"] = id, ["name"] = name ?? "", ["items"] = new JsonArray([.. rows]) };
    }
}
