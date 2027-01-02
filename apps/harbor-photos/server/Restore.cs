using System.Text.Json.Nodes;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 从用户显式选择的备份中恢复已重新授权并验证的整理信息
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 在同一事务执行预检或确认恢复, 有任何不一致时整批不写入
    /// </summary>
    /// <param name="account">目标账号</param>
    /// <param name="data">已经通过结构校验的备份数据</param>
    /// <param name="scopes">当前账号的目录摘要到授权编号的映射</param>
    /// <param name="unavailable">未通过文件服务验证的版本数量</param>
    /// <param name="apply">是否确认执行恢复</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>受影响的对象数量和冲突情况</returns>
    internal Task<JsonObject> RestoreBackupAsync(long account, JsonObject data, JsonObject scopes,
        int unavailable, bool apply, CancellationToken ct) => db.ExecuteInWriteTransactionAsync(async (tx, token) =>
    {
        var items = data["items"]!.AsArray();
        var books = data["albums"]!.AsArray();
        var profiles = data["people"]!.AsArray();
        await tx.ExecuteAsync("""
            CREATE TEMP TABLE recovering(asset INTEGER PRIMARY KEY,source TEXT,path TEXT,info TEXT);
            INSERT INTO recovering
              SELECT a.asset_id,a.source,a.path,j.value FROM json_each($items) j
              JOIN json_each($scopes) g ON g.key=j.value->>'scope'
              JOIN sources s ON s.id=g.value AND s.account=$account AND s.expires>unixepoch('subsec')*1000
              JOIN visible_assets a ON a.source=s.id AND a.fingerprint=j.value->>'key';
            CREATE TEMP TABLE books(ref TEXT PRIMARY KEY,id TEXT,name TEXT,rule TEXT,ordering TEXT);
            INSERT INTO books SELECT value->>'id',lower(hex(randomblob(16))),value->>'name',
                value->>'rule',value->>'order' FROM json_each($albums);
            """, p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$scopes", scopes.ToJsonString());
            p.AddWithValue("$items", items.ToJsonString());
            p.AddWithValue("$albums", books.ToJsonString());
        }, token);
        var missing = items.Count - await tx.QueryScalarInt64Async("SELECT count(*) FROM recovering", null, token);
        var conflicts = await tx.QueryScalarInt64Async("""
            SELECT (SELECT count(*) FROM books b JOIN albums a ON b.name=a.name WHERE a.account=$account)
            + (SELECT count(*) FROM recovering r
               LEFT JOIN annotations n ON n.source=r.source AND n.path=r.path
               LEFT JOIN photo_details d ON d.asset=r.asset LEFT JOIN place_names z ON z.asset=r.asset
               WHERE (n.favorite OR json_array_length(n.tags)>0) AND
                      (n.favorite!=r.info->>'favorite' OR (SELECT json_group_array(value) FROM json_each(n.tags))!=
                       (SELECT json_group_array(value) FROM json_each(r.info,'$.tags')))
                  OR (d.rating>0 OR length(d.caption)>0 OR d.picked IS NOT NULL OR d.corrected IS NOT NULL) AND
                      (d.rating!=r.info->>'rating' OR d.caption IS NOT r.info->>'caption' OR
                       d.picked IS NOT r.info->>'picked' OR d.corrected IS NOT r.info->>'corrected' OR d.utc_offset IS NOT r.info->>'offset')
                  OR r.info->>'place' IS NOT NULL AND (z.name IS NOT NULL AND z.name!=r.info->>'place' OR
                      NOT EXISTS(SELECT 1 FROM media_labels WHERE asset=r.asset AND place IS NOT NULL))
                  OR json_array_length(r.info,'$.faces')>0 AND EXISTS(SELECT 1 FROM face_matches WHERE asset=r.asset));
            """, p => p.AddWithValue("$account", account), token);
        var accepted = apply && missing == 0 && unavailable == 0 && conflicts == 0;
        if (accepted)
        {
            await tx.ExecuteAsync("""
                INSERT INTO albums(id,account,name,rule,ordering) SELECT id,$account,name,rule,ordering FROM books;
                INSERT INTO album_items(album,asset) SELECT b.id,r.asset FROM recovering r,
                    json_each(r.info,'$.albums') j JOIN books b ON b.ref=j.value;
                UPDATE albums SET cover=r.asset FROM recovering r,json_each(r.info,'$.covers') j
                    JOIN books b ON b.ref=j.value WHERE albums.id=b.id;
                INSERT INTO annotations(source,path,favorite,tags)
                  SELECT source,path,info->>'favorite',(SELECT json_group_array(value) FROM json_each(info,'$.tags'))
                  FROM recovering
                  WHERE info->>'favorite' OR json_array_length(info,'$.tags')>0
                  ON CONFLICT(source,path) DO UPDATE SET favorite=excluded.favorite,tags=excluded.tags;
                INSERT INTO photo_details(asset,rating,caption,corrected,utc_offset,picked)
                  SELECT asset,info->>'rating',info->>'caption',info->>'corrected',info->>'offset',info->>'picked'
                  FROM recovering WHERE info->>'picked' IS NOT NULL OR info->>'rating'>0 OR length(info->>'caption')>0 OR info->>'corrected' IS NOT NULL
                  ON CONFLICT(asset) DO UPDATE SET picked=excluded.picked,rating=excluded.rating,caption=excluded.caption,
                      corrected=excluded.corrected,utc_offset=excluded.utc_offset;
                INSERT OR IGNORE INTO place_names(asset,name)
                  SELECT asset,info->>'place' FROM recovering WHERE info->>'place' IS NOT NULL;

                -- 所有实体均分配新编号, 不绑定历史分享策略或生物特征索引
                CREATE TEMP TABLE subjects(ref TEXT PRIMARY KEY,id TEXT);
                INSERT INTO subjects SELECT value->>'id',lower(hex(randomblob(16))) FROM json_each($people);
                CREATE TEMP TABLE marks AS
                  SELECT lower(hex(randomblob(16))) face,r.asset,s.id,j.value AS info FROM recovering r,
                    json_each(r.info,'$.faces') j JOIN subjects s ON s.ref=j.value->>'person';
                INSERT INTO people(id,account,name,alias,hidden,cover)
                  SELECT s.id,$account,j.value->>'name',j.value->>'alias',j.value->>'hidden',m.face
                  FROM json_each($people) j JOIN subjects s ON s.ref=j.value->>'id'
                  LEFT JOIN marks m ON m.id=s.id AND m.info->>'cover'=1;
                INSERT INTO face_matches(face,asset,person,model,crop,confirmed,ignored)
                  SELECT face,asset,id,'manual',info->>'crop',info->>'confirmed',info->>'ignored' FROM marks;
                INSERT OR IGNORE INTO face_exclusions(first,second)
                  SELECT min(a.id,b.id),max(a.id,b.id) FROM json_each($exclude) j
                  JOIN subjects a ON a.ref=j.value->>0 JOIN subjects b ON b.ref=j.value->>1;
                DELETE FROM face_undo WHERE account=$account AND EXISTS(SELECT 1 FROM marks);
                DROP TABLE marks;
                DROP TABLE subjects;
                """, p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$people", profiles.ToJsonString());
                p.AddWithValue("$exclude", data["exclude"]!.ToJsonString());
            }, token);
        }
        await tx.ExecuteAsync("DROP TABLE books; DROP TABLE recovering;", null, token);
        return new JsonObject
        {
            ["items"] = items.Count, ["albums"] = books.Count, ["people"] = profiles.Count,
            ["missing"] = missing, ["unavailable"] = unavailable, ["conflicts"] = conflicts, ["restored"] = accepted
        };
    }, ct);
}
