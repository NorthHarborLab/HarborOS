using System.Text.Json.Nodes;

namespace MistyBerry.Photos.Server;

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
    /// <param name="review">仅在本人打开人物管理时包含隐藏和忽略的标记</param>
    /// <param name="fingerprint">可选的共享版本复核范围</param>
    /// <returns>最多二百项和后续游标</returns>
    internal async Task<(List<JsonObject> Rows, string? Next)> PageAsync(long account, string? cursor, JsonArray grants, CancellationToken ct, bool review = false, string? fingerprint = null)
    {
        var stamp = long.MaxValue;
        var row = long.MaxValue;
        if (!string.IsNullOrEmpty(cursor) && (cursor.Split('_') is not [var time, var id] ||
            !long.TryParse(time, out stamp) || !long.TryParse(id, out row)))
        {
            throw new ArgumentException();
        }
        var data = await db.QueryListAsync("""
            WITH page AS MATERIALIZED (
              SELECT a.asset_id,a.source,a.fingerprint,a.path,a.stamp,a.version
              FROM visible_assets a JOIN sources s ON a.source=s.id
              WHERE s.account=$account AND s.expires>unixepoch('subsec')*1000 AND a.fingerprint IS NOT NULL
                AND s.id IN (SELECT value->>'id' FROM json_each($grants))
                AND ($fingerprint IS NULL OR a.fingerprint=$fingerprint)
                AND (a.stamp,a.asset_id)<($stamp,$row)
              ORDER BY a.stamp DESC,a.asset_id DESC LIMIT 201
            )
            SELECT a.asset_id,a.stamp,a.source,a.path,a.fingerprint,CAST(substr(a.version,instr(a.version,'/')+1) AS INTEGER),
              (CAST(a.version AS INTEGER)-621355968000000000)/10000,coalesce(d.corrected,d.camera_time,m.taken),m.scene,m.place,coalesce(m.faces_scanned,0),
              coalesce(n.favorite,0),coalesce(n.tags,'[]'),
              (SELECT json_group_array(album) FROM album_items WHERE asset=a.asset_id),
              (SELECT json_group_array(json_object('id',p.id,'name',p.name,'crop',json(x.crop),
                  'face',x.face,'detector',CASE WHEN x.model='manual' THEN 'manual' ELSE x.detector END,
                  'alias',p.alias,'cover',coalesce(x.face=p.cover,0),'confirmed',x.confirmed,'quality',x.quality,'publication',x.publication,
                  'hidden',p.hidden,'ignored',x.ignored,'suggestion',CASE WHEN $review THEN x.suggestion END))
               FROM face_publication x JOIN people p ON p.id=x.person WHERE x.asset=a.asset_id AND p.account=$account
                 AND ($review OR x.publication='person'))
            ,json_object('rating',coalesce(d.rating,0),'picked',d.picked,'caption',d.caption,'corrected',d.corrected,'offset',d.utc_offset,
             'camera',d.camera,'lens',d.lens,'zone',d.camera_zone,'exif',coalesce(d.camera_time,m.taken),
             'visual',d.visual,'ocr',d.recognized,'failure',coalesce(d.failure,CASE WHEN q.asset IS NOT NULL THEN 'semantic' END)),
             (SELECT json_group_array(id) FROM albums WHERE cover=a.asset_id AND account=$account),
             (SELECT n.name FROM media_labels l JOIN place_names n ON l.asset=n.asset
                JOIN visible_assets b ON b.asset_id=l.asset JOIN sources grantor ON grantor.id=b.source
                WHERE l.place=m.place AND grantor.account=$account AND grantor.expires>unixepoch('subsec')*1000
                AND grantor.id IN (SELECT value->>'id' FROM json_each($grants)) LIMIT 1),
             EXISTS(SELECT 1 FROM example_vectors e WHERE e.asset=a.asset_id AND s.media=1 AND s.preview=1),
             x.asset IS NOT NULL,x.category,
             (SELECT pixels FROM renders WHERE asset=a.asset_id AND account=$account AND s.preview AND s.media
              AND $fingerprint IS NULL AND NOT $review AND s.id IN (
                SELECT value->>'id' FROM json_each($grants) WHERE value->>'account'=$account
                AND value->>'preview' AND value->>'media' AND value->>'expires'>unixepoch('subsec')*1000))
            ,CASE WHEN (pref.flags&2)<>0 THEN x.feature END,
             CASE WHEN x.asset IS NOT NULL AND (pref.flags&66)=66 THEN substr(d.recognized,1,1024) END,
             CASE WHEN x.asset IS NOT NULL AND (pref.flags&2)<>0 THEN (
               SELECT json_group_object(label,decision) FROM scene_feedback f WHERE f.asset=x.asset AND f.owner=x.owner) END
            FROM page a JOIN sources s ON a.source=s.id
            LEFT JOIN preferences pref ON pref.account=s.account
            LEFT JOIN semantic_settings o ON o.account=s.account AND o.model=$model
              AND $fingerprint IS NULL AND NOT $review AND s.id IN (
                SELECT value->>'id' FROM json_each($grants) WHERE value->>'account'=$account
                AND value->>'preview' AND value->>'media' AND value->>'derive' AND value->>'expires'>unixepoch('subsec')*1000)
            LEFT JOIN semantic_retries q ON q.asset=a.asset_id AND q.owner=o.account AND s.derive AND s.media AND s.preview
            LEFT JOIN semantic_images x ON x.asset=a.asset_id AND x.owner=o.account AND s.derive AND s.media AND s.preview
            LEFT JOIN photo_details d ON d.asset=a.asset_id
            LEFT JOIN media_labels m ON m.asset=a.asset_id LEFT JOIN annotations n ON n.source=a.source AND n.path=a.path
            ORDER BY a.stamp DESC,a.asset_id DESC
            """, r => (Cursor: $"{r.GetInt64(1)}_{r.GetInt64(0)}", Item: new JsonObject
        {
            ["source"] = r.GetString(2), ["path"] = r.GetString(3), ["key"] = r.GetString(4),
            ["size"] = r.GetInt64(5), ["modified"] = r.GetInt64(6), ["taken"] = r.IsNull(7) ? null : r.GetInt64(7),
            ["scene"] = r.IsNull(8) ? null : r.GetString(8), ["place"] = r.IsNull(9) ? null : r.GetString(9),
            ["scanned"] = r.GetBoolean(10), ["favorite"] = r.GetBoolean(11), ["tags"] = JsonNode.Parse(r.GetString(12)),
            ["albums"] = JsonNode.Parse(r.GetString(13)), ["people"] = JsonNode.Parse(r.GetString(14)),
            ["detail"] = JsonNode.Parse(r.GetString(15)), ["covers"] = JsonNode.Parse(r.GetString(16)),
            ["placeName"] = r.IsNull(17) ? null : r.GetString(17), ["example"] = r.GetBoolean(18),
            ["semantic"] = r.GetBoolean(19), ["category"] = r.IsNull(20) ? null : r.GetInt32(20),
            ["pixels"] = r.IsNull(21) ? null : r.GetInt64(21),
            ["scenes"] = r.IsNull(22) ? null : SceneLabels.Predict(r.GetBytes(22), r.IsNull(23) ? "" : r.GetString(23),
                JsonNode.Parse(r.GetString(24))!.AsObject()),
            ["sceneEdited"] = !r.IsNull(24) && r.GetString(24) != "{}"
        }), p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$review", review);
            p.AddWithValue("$model", ClipModel.Profile);
            p.AddWithValue("$fingerprint", (object?)fingerprint ?? DBNull.Value);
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
            var items = (input["items"] as JsonArray ?? []).ToJsonString();
            var name = input["name"]?.ToString().Trim() ?? "";
            if (name.Length > 80 || name.Any(char.IsControl))
            {
                throw new ArgumentException();
            }
            const string chosen = """
                WITH chosen AS (
                  SELECT a.* FROM json_each($items) i JOIN visible_assets a ON a.source=i.value->>'source' AND a.fingerprint=i.value->>'key'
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
            return await EditFacesAsync(tx, account, input, token);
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
        var album = await db.QuerySingleOrDefaultAsync("SELECT name,rule IS NOT NULL FROM albums WHERE id=$id AND account=$account",
            r => new { Name = r.GetString(0), Automatic = r.GetBoolean(1) }, p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$id", id);
            }, ct);
        var rows = await db.QueryListAsync("""
            SELECT a.source,a.fingerprint FROM album_items i JOIN visible_assets a ON a.asset_id=i.asset
            JOIN sources s ON s.id=a.source AND s.account=$account WHERE i.album=$id AND s.expires>unixepoch('subsec')*1000
            """, r => new JsonObject { ["source"] = r.GetString(0), ["key"] = r.GetString(1) }, p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$id", id);
        }, ct);
        return new JsonObject { ["collection"] = id, ["name"] = album?.Name ?? "", ["automatic"] = album?.Automatic == true, ["items"] = new JsonArray([.. rows]) };
    }
}
