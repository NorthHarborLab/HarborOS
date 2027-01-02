using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.Kernel.Contracts;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 允许后台在发布者已经指定的动态集合内更新成员, 无权发布新目录或修改权限
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 后台按分享双方筛选需要刷新的规则, 新成员限制在已有同代次文件授权
    /// </summary>
    /// <param name="ctx">已认证后台请求</param>
    /// <param name="app">应用标识</param>
    /// <param name="target">查询涉及的账号或写入的既有策略编号</param>
    /// <returns>待同步范围或成员更新回执</returns>
    private async Task<IResult> SyncCollectionsAsync(HttpContext ctx, string app, string target)
    {
        var request = ctx.Request;
        var ct = ctx.RequestAborted;
        if (HttpMethods.IsGet(request.Method) && long.TryParse(target, out var account) && account > 0)
        {
            var rows = await coreDb.QueryListAsync("""
                SELECT id,owner,collection,automatic_zone,grants FROM active_automatic_collections
                WHERE app_id=$app AND (owner=$account OR recipient=$account)
                """, r => new JsonObject
            {
                ["id"] = r.GetString(0), ["owner"] = r.GetInt64(1), ["collection"] = r.GetString(2),
                ["zone"] = r.GetString(3), ["grants"] = JsonNode.Parse(r.GetString(4))
            }, p =>
            {
                p.AddWithValue("$app", app);
                p.AddWithValue("$account", account);
            }, ct);
            return Results.Json(new JsonArray([.. rows]), KernelJsonContext.Default.JsonArray);
        }
        if (!HttpMethods.IsPost(request.Method) || !Guid.TryParseExact(target, "N", out _) ||
            request.ContentLength is not (> 0 and <= 4194304))
        {
            return Error(ctx, 400, "invalid_request");
        }
        var items = await JsonSerializer.DeserializeAsync(request.Body, KernelJsonContext.Default.JsonArray, ct);
        if (items is not { Count: <= 25000 } || items.Any(i => i is not JsonObject ||
            i["key"]?.ToString() is not { Length: 64 } key || !key.All(char.IsAsciiHexDigit)))
        {
            return Error(ctx, 400, "invalid_request");
        }
        await coreDb.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            await tx.ExecuteAsync("""
                CREATE TEMP TABLE scoped_items(source TEXT,fingerprint TEXT,PRIMARY KEY(source,fingerprint)) WITHOUT ROWID;
                INSERT OR IGNORE INTO scoped_items
                  SELECT i.value->>'source',i.value->>'key' FROM json_each($items) i
                  WHERE i.value->>'source' IN (SELECT g.value->>'id' FROM active_automatic_collections c,
                      json_each(c.grants) g WHERE c.id=$id AND c.app_id=$app);
                DELETE FROM source_members WHERE policy=$id AND (source_id,fingerprint) NOT IN scoped_items
                  AND policy IN (SELECT id FROM source_collections WHERE id=$id AND app_id=$app AND automatic_zone IS NOT NULL);
                INSERT OR IGNORE INTO source_members SELECT lower(hex(randomblob(16))),$id,source,fingerprint FROM scoped_items;
                DROP TABLE scoped_items;
                """, p =>
            {
                p.AddWithValue("$app", app);
                p.AddWithValue("$id", target);
                p.AddWithValue("$items", items.ToJsonString());
            }, token);
            return true;
        }, ct);
        return Results.NoContent();
    }
}
