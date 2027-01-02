using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 只导出用户整理的数据, 不包含目录明文, 授权代次, 缓存, 向量, 链接或原件
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 根据当前账号和目录生成非授权型备份索引, 接受同一目录现行许可下的精确文件版本
    /// </summary>
    /// <param name="account">已认证账号</param>
    /// <param name="grants">内核本次返回的有效授权</param>
    /// <returns>目录摘要到当前代次的临时映射</returns>
    internal static JsonObject BackupScopes(long account, JsonArray grants)
    {
        var result = new JsonObject();
        foreach (var grant in grants)
        {
            if (grant!["account"]!.GetValue<long>() == account && grant["expires"]!.GetValue<long>() > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
            {
                var digest = SHA256.HashData(Encoding.UTF8.GetBytes($"{account}/{grant["root"]!.GetValue<string>()}"));
                result.Add(Convert.ToHexStringLower(digest), grant["id"]!.DeepClone());
            }
        }
        return result;
    }

    /// <summary>
    /// 使用同一事务导出相册, 人物整理和人工标注, 每项必须绑定当前有效来源
    /// </summary>
    /// <param name="account">导出账号</param>
    /// <param name="scopes">本次核验的目录映射</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>仍须对文件管理逐项核验的备份数据</returns>
    internal async Task<JsonObject> ExportBackupAsync(long account, JsonObject scopes, CancellationToken ct)
    {
        return await db.QuerySingleOrDefaultAsync("""
            WITH profiles AS MATERIALIZED (
              SELECT p.* FROM people p WHERE p.account=$account AND (
                p.name IS NOT NULL OR p.alias IS NOT NULL OR p.hidden OR p.cover IS NOT NULL OR
                EXISTS (SELECT 1 FROM face_matches f WHERE f.person=p.id AND (f.confirmed OR f.ignored)) OR
                EXISTS (SELECT 1 FROM face_exclusions e WHERE e.first=p.id OR e.second=p.id))
            ), chosen AS MATERIALIZED (
              SELECT a.asset_id AS asset, r.key AS scope,a.fingerprint AS fingerprint,
                coalesce(n.favorite,0) AS favorite,coalesce(n.tags,'[]') AS tags,
                coalesce(d.rating,0) AS rating,d.picked,d.caption,d.corrected,d.utc_offset,z.name AS place
              FROM json_each($scopes) r JOIN sources s ON r.value=s.id JOIN visible_assets a ON a.source=s.id
              LEFT JOIN annotations n ON n.source=a.source AND n.path=a.path
              LEFT JOIN photo_details d ON d.asset=a.asset_id LEFT JOIN place_names z ON z.asset=a.asset_id
              WHERE s.account=$account AND s.expires>unixepoch('subsec')*1000 AND a.fingerprint IS NOT NULL
              AND (n.favorite OR json_array_length(n.tags)>0 OR d.rating>0 OR d.picked IS NOT NULL OR length(d.caption)>0 OR d.corrected IS NOT NULL
                OR z.name IS NOT NULL OR EXISTS (SELECT 1 FROM album_items i WHERE i.asset=a.asset_id)
                OR EXISTS (SELECT 1 FROM face_matches f JOIN profiles p ON f.person=p.id WHERE f.asset=a.asset_id))
            ), members AS MATERIALIZED (
              SELECT f.* FROM face_matches f JOIN profiles p ON f.person=p.id JOIN chosen c ON c.asset=f.asset
            )
            SELECT json_object('schema','mistyberry-photos/1','account',CAST($account AS TEXT),
              'albums',(SELECT json_group_array(json_object('id',id,'name',name,'rule',rule,'order',ordering))
                        FROM albums WHERE account=$account),
              'people',(SELECT json_group_array(json_object('id',id,'name',name,'alias',alias,'hidden',hidden))
                        FROM profiles WHERE id IN (SELECT person FROM members)),
              'exclude',(SELECT json_group_array(json_array(first,second)) FROM face_exclusions
                        WHERE first IN (SELECT person FROM members) AND second IN (SELECT person FROM members)),
              'items',(SELECT json_group_array(json_object(
                'scope',c.scope,'key',c.fingerprint,'favorite',c.favorite,'tags',json(c.tags),
                'rating',c.rating,'picked',c.picked,'caption',c.caption,'corrected',c.corrected,'offset',c.utc_offset,'place',c.place,
                'albums',(SELECT json_group_array(i.album) FROM album_items i JOIN albums a ON a.id=i.album
                          WHERE i.asset=c.asset AND a.account=$account),
                'covers',(SELECT json_group_array(id) FROM albums WHERE account=$account AND cover=c.asset),
                'faces',(SELECT json_group_array(json_object('person',f.person,'crop',json(f.crop),
                          'cover',coalesce(f.face=p.cover,0),'ignored',f.ignored,'confirmed',f.confirmed))
                         FROM members f JOIN profiles p ON p.id=f.person WHERE f.asset=c.asset)
              )) FROM chosen c))
            -- 在同一个快照检查两侧授权清单, 续签尚未对账时不得把暂时隔离的成员遗漏在备份之外
            WHERE NOT EXISTS (
              SELECT 1 FROM json_each($scopes) g LEFT JOIN sources s ON s.id=g.value AND s.account=$account
              WHERE s.id IS NULL OR s.completed=0 OR s.expires<=unixepoch('subsec')*1000 OR EXISTS (
                SELECT 1 FROM assets a WHERE a.source=s.id AND
                    (a.pending_key IS NOT NULL OR a.fingerprint IS NULL OR a.legacy_completed<>0)))
            AND NOT EXISTS (
              SELECT 1 FROM sources WHERE account=$account AND id NOT IN (SELECT value FROM json_each($scopes)))
            """, row => JsonNode.Parse(row.GetString(0))!.AsObject(), p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$scopes", scopes.ToJsonString());
        }, ct) ?? throw new InvalidDataException();
    }

    /// <summary>
    /// 验证备份图中的每条引用和用户可编辑字段, 不允许构造重复的版本或跨相册封面
    /// </summary>
    /// <param name="account">目标账号</param>
    /// <param name="data">外部备份文档</param>
    internal static void CheckBackup(long account, JsonObject data)
    {
        if (account <= 0 || data["account"]?.GetValue<string>() != account.ToString() ||
            data["schema"]?.GetValue<string>() != "mistyberry-photos/1" || data["albums"] is not JsonArray books ||
            data["people"] is not JsonArray people || data["exclude"] is not JsonArray excluded ||
            data["items"] is not JsonArray items)
        {
            throw new InvalidDataException();
        }
        var albumIds = new HashSet<string>();
        var names = new HashSet<string>();
        var persons = new HashSet<string>();
        var seen = new HashSet<string>();
        var used = new HashSet<string>();
        var covers = new HashSet<string>();
        var portraits = new HashSet<string>();
        foreach (var album in books)
        {
            if (album is not JsonObject book || !albumIds.Add(BackupText(book["id"], 64)) ||
                !names.Add(BackupText(book["name"], 80)) || book["order"]?.GetValue<string>() is not ("oldest" or "newest" or "name" or "rating"))
            {
                throw new InvalidDataException();
            }
            BackupText(book["rule"], 128, true);
        }
        foreach (var person in people)
        {
            if (person is not JsonObject profile || !persons.Add(BackupText(profile["id"], 64)) ||
                profile["hidden"]?.GetValue<int>() is not (0 or 1))
            {
                throw new InvalidDataException();
            }
            BackupText(profile["name"], 80, true);
            BackupText(profile["alias"], 80, true);
        }
        foreach (var pair in excluded)
        {
            if (pair is not JsonArray { Count: 2 } ids || !persons.Contains(BackupText(ids[0], 64)) ||
                !persons.Contains(BackupText(ids[1], 64)) || ids[0]!.ToString() == ids[1]!.ToString())
            {
                throw new InvalidDataException();
            }
        }
        foreach (var item in items)
        {
            if (item is not JsonObject row || row["scope"]?.GetValue<string>() is not { Length: 64 } scope ||
                row["key"]?.GetValue<string>() is not { Length: 64 } key || !scope.All(char.IsAsciiHexDigit) ||
                !key.All(char.IsAsciiHexDigit) || !seen.Add(scope + key) || row["favorite"]?.GetValue<int>() is not (0 or 1) ||
                row["picked"]?.GetValue<long>() is < 0 or > 253402300799999 || row["rating"]?.GetValue<int>() is not (>= 0 and <= 5) || row["tags"] is not JsonArray tags ||
                row["offset"]?.GetValue<int>() is < -720 or > 840 || row["corrected"]?.GetValue<long>() is < -62135596800000 or > 253402300799999 ||
                (row["offset"] is null) != (row["corrected"] is null) || row["albums"] is not JsonArray albums ||
                row["covers"] is not JsonArray fronts || row["faces"] is not JsonArray { Count: <= 128 } faces)
            {
                throw new InvalidDataException();
            }
            BackupText(row["caption"], 512, true);
            BackupText(row["place"], 100, true);
            var refs = new HashSet<string>();
            if (tags.Any(tag => !refs.Add(BackupText(tag, 80))))
            {
                throw new InvalidDataException();
            }
            refs.Clear();
            if (albums.Any(id => !refs.Add(BackupText(id, 64))) || !refs.IsSubsetOf(albumIds) ||
                fronts.Any(id => !refs.Contains(BackupText(id, 64)) || !covers.Add(id!.ToString())))
            {
                throw new InvalidDataException();
            }
            foreach (var face in faces)
            {
                if (face is not JsonObject mark || !persons.Contains(BackupText(mark["person"], 64)) ||
                    mark["confirmed"]?.GetValue<int>() is not (0 or 1) || mark["ignored"]?.GetValue<int>() is not (0 or 1) ||
                    mark["cover"]?.GetValue<int>() is not (0 or 1) ||
                    mark["cover"]!.GetValue<int>() == 1 && !portraits.Add(mark["person"]!.ToString()))
                {
                    throw new InvalidDataException();
                }
                FaceCrop(mark["crop"]);
                used.Add(mark["person"]!.ToString());
            }
        }
        if (!used.SetEquals(persons))
        {
            throw new InvalidDataException();
        }
    }

    /// <summary>
    /// 拒绝类型不符, 超长及含控制字符的文本
    /// </summary>
    /// <param name="value">待恢复的字段</param>
    /// <param name="max">长度上限</param>
    /// <param name="optional">是否允许留空</param>
    /// <returns>通过验证的文本</returns>
    private static string BackupText(JsonNode? value, int max, bool optional = false)
    {
        var text = value?.GetValue<string>() ?? "";
        return text.Length > max || text.Any(char.IsControl) || !optional && string.IsNullOrWhiteSpace(text)
            ? throw new InvalidDataException() : text;
    }
}
