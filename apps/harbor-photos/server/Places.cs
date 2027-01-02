using System.Text.Json.Nodes;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 仅在拥有者的当前有效照片范围内保存离线地点别名
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 按粗粒度坐标批量更新地名, 空名称删除别名, 不接收原始定位库或精确经纬度
    /// </summary>
    /// <param name="account">操作账号</param>
    /// <param name="input">可见坐标与本地匹配的地名</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>全部坐标都有当前有效引用时提交, 否则整批拒绝</returns>
    internal Task<bool> NamePlacesAsync(long account, JsonObject input, CancellationToken ct) =>
        db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            if (input["places"] is not JsonArray { Count: > 0 and <= 256 } entries ||
                entries.Any(item => item?["place"]?.ToString() is not { Length: > 0 and <= 64 } ||
                    item["name"]?.ToString() is not { Length: <= 100 } name || name.Any(char.IsControl)))
            {
                throw new ArgumentException();
            }
            const string selection = """
                WITH selection AS (
                  SELECT m.asset,m.place,trim(i.value->>'name') AS name
                  FROM json_each($places) i JOIN media_labels m ON m.place=i.value->>'place'
                  JOIN assets a ON a.asset_id=m.asset JOIN sources s ON s.id=a.source
                  WHERE s.account=$account AND s.expires>unixepoch('subsec')*1000 AND a.fingerprint IS NOT NULL
                )

                """;
            var payload = entries.ToJsonString();
            if (await tx.QueryScalarInt64Async(selection + "SELECT count(DISTINCT place) FROM selection", p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$places", payload);
            }, token) != entries.Count)
            {
                return false;
            }
            await tx.ExecuteAsync(selection + "DELETE FROM place_names WHERE asset IN (SELECT asset FROM selection);" +
                selection + "INSERT INTO place_names(asset,name) SELECT asset,name FROM selection WHERE name<>''", p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$places", payload);
            }, token);
            return true;
        }, ct);
}
