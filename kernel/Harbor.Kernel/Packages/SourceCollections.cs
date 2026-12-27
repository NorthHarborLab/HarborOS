using System.Text.Json;
using System.Text.Json.Nodes;
using Harbor.Kernel.Contracts;

namespace Harbor.Kernel.Packages;

/// <summary>
/// 维护应用内集合的逐账号授权及可独立撤回的文件版本引用
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 仅在途所有人可以按确切账号发布集合, 同步成员不增加接收人
    /// </summary>
    /// <param name="ctx">内核已认证的请求</param>
    /// <param name="app">调用应用</param>
    /// <param name="account">在途账号</param>
    /// <param name="parts">集合路径</param>
    /// <returns>调用者的策略或变更结果</returns>
    private async Task<IResult> CollectionsAsync(HttpContext ctx, string app, long account, string[] parts)
    {
        var ct = ctx.RequestAborted;
        var request = ctx.Request;
        if (account <= 0)
        {
            return Error(ctx, 403, "app_access_denied");
        }
        if (parts.Length == 1 && HttpMethods.IsGet(request.Method))
        {
            var rows = await coreDb.QueryListAsync("""
                SELECT c.id,c.collection,c.name,a.username FROM source_collections c JOIN accounts a ON a.id=c.recipient
                WHERE c.owner=$owner AND c.app_id=$app ORDER BY c.created DESC
                """, r => new JsonObject
            {
                ["id"] = r.GetString(0), ["collection"] = r.GetString(1),
                ["name"] = r.GetString(2), ["recipient"] = r.GetString(3)
            }, p =>
            {
                p.AddWithValue("$owner", account);
                p.AddWithValue("$app", app);
            }, ct);
            return Results.Json(new JsonArray([.. rows]), KernelJsonContext.Default.JsonArray);
        }
        if (parts.Length == 2 && HttpMethods.IsDelete(request.Method))
        {
            var changed = await coreDb.ExecuteWriteAsync("""
                DELETE FROM source_collections WHERE id=$id AND owner=$owner AND app_id=$app
                """, p =>
            {
                p.AddWithValue("$id", parts[1]);
                p.AddWithValue("$owner", account);
                p.AddWithValue("$app", app);
            }, ct);
            if (changed == 0)
            {
                return Error(ctx, 403, "app_access_denied");
            }
            await auditStore.RecordAsync("sources", "sources.unshare", $"app:{app}", account, parts[1],
                "success", ctx.TraceIdentifier, "unix", ct: ct);
            return Results.NoContent();
        }
        if (parts.Length != 1 || !HttpMethods.IsPost(request.Method) || request.ContentLength is null or > 4194304)
        {
            return Error(ctx, 400, "invalid_request");
        }
        var body = await JsonSerializer.DeserializeAsync(request.Body, KernelJsonContext.Default.JsonObject, ct);
        var group = body?["collection"]?.ToString();
        var name = body?["name"]?.ToString();
        var recipient = body?["recipient"]?.ToString().Trim();
        if (!Guid.TryParseExact(group, "N", out _) || name is not { Length: <= 80 } ||
            body?["items"] is not JsonArray { Count: <= 25000 } items ||
            items.Any(i => i is not JsonObject || i["key"]?.ToString() is not { Length: 64 } key || !key.All(char.IsAsciiHexDigit)))
        {
            return Error(ctx, 400, "invalid_request");
        }
        var ok = await coreDb.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            if (recipient is not null)
            {
                var created = await tx.ExecuteAsync("""
                    INSERT INTO source_collections(id,owner,app_id,collection,name,recipient,created)
                    SELECT $id,$owner,$app,$group,$name,id,unixepoch('subsec')*1000 FROM accounts a
                    WHERE a.username=$target AND a.status='active' AND a.id!=$owner
                      AND (a.is_admin=1 OR EXISTS(SELECT 1 FROM user_app_grants WHERE account_id=a.id AND app_id=$app))
                    ON CONFLICT(owner,app_id,collection,recipient) DO UPDATE SET name=excluded.name
                    """, p =>
                {
                    p.AddWithValue("$owner", account);
                    p.AddWithValue("$app", app);
                    p.AddWithValue("$id", Guid.NewGuid().ToString("N"));
                    p.AddWithValue("$group", group);
                    p.AddWithValue("$name", name);
                    p.AddWithValue("$target", recipient);
                }, token);
                if (created == 0)
                {
                    return false;
                }
            }
            await tx.ExecuteAsync("""
                UPDATE source_collections SET name=$name WHERE owner=$owner AND app_id=$app AND collection=$group;
                DELETE FROM source_collections WHERE owner=$owner AND app_id=$app AND collection=$group AND $name='';
                CREATE TEMP TABLE chosen_versions(source TEXT, fingerprint TEXT,PRIMARY KEY(source,fingerprint)) WITHOUT ROWID;
                INSERT OR IGNORE INTO chosen_versions SELECT g.id,i.value->>'key' FROM json_each($items) i
                  JOIN active_source_grants g ON g.id=i.value->>'source' AND g.account_id=$owner AND g.app_id=$app
                  WHERE g.allow_media=1 AND g.expires_at_ms>unixepoch('subsec')*1000;
                DELETE FROM source_members WHERE policy IN
                  (SELECT id FROM source_collections WHERE owner=$owner AND app_id=$app AND collection=$group)
                  AND (source_id,fingerprint) NOT IN chosen_versions;
                INSERT OR IGNORE INTO source_members
                  SELECT lower(hex(randomblob(16))),c.id,m.source,m.fingerprint
                  FROM source_collections c CROSS JOIN chosen_versions m
                  WHERE c.owner=$owner AND c.app_id=$app AND c.collection=$group;
                DROP TABLE chosen_versions;
                """, p =>
            {
                p.AddWithValue("$owner", account);
                p.AddWithValue("$app", app);
                p.AddWithValue("$group", group);
                p.AddWithValue("$name", name);
                p.AddWithValue("$items", items.ToJsonString());
            }, token);
            return true;
        }, ct);
        if (!ok)
        {
            return Error(ctx, 403, "app_access_denied");
        }
        await auditStore.RecordAsync("sources", "sources.collection", $"app:{app}", account, group!,
            "success", ctx.TraceIdentifier, "unix", ct: ct);
        return Results.NoContent();
    }
}
