using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.Kernel.Contracts;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 在有效目录委托上绑定单个文件版本和指定接收账号
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 在隐私限制或版本替换后撤回旧版本的分享成员和下载许可
    /// </summary>
    /// <param name="app">已核验应用</param>
    /// <param name="account">资源所属账号</param>
    /// <param name="root">目录授权代次</param>
    /// <param name="fingerprint">旧文件指纹</param>
    /// <param name="ct">取消信号</param>
    /// <returns>撤回任务</returns>
    private Task<int> RestrictVersionAsync(string app, long account, string root, string fingerprint, CancellationToken ct) =>
        coreDb.ExecuteWriteAsync("""
            DELETE FROM source_shares WHERE source_id=$root AND fingerprint=$key AND source_id IN
              (SELECT id FROM source_grants WHERE account_id=$account AND app_id=$app);
            DELETE FROM source_members WHERE source_id=$root AND fingerprint=$key AND source_id IN
              (SELECT id FROM source_grants WHERE account_id=$account AND app_id=$app);
            DELETE FROM external_transfers WHERE source_id=$root AND fingerprint=$key AND source_id IN
              (SELECT id FROM source_grants WHERE account_id=$account AND app_id=$app);
            """, p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$app", app);
            p.AddWithValue("$root", root);
            p.AddWithValue("$key", fingerprint);
        }, ct);

    /// <summary>
    /// 仅在用户在途时列举本人收发的凭据, 按确切用户名签发或由原发布者撤回
    /// </summary>
    /// <param name="ctx">当前请求</param>
    /// <param name="app">已核验的应用</param>
    /// <param name="account">当前账号</param>
    /// <param name="parts">共享操作路径</param>
    /// <returns>不包含原始目录的共享响应</returns>
    private async Task<IResult> SharesAsync(HttpContext ctx, string app, long account, string[] parts)
    {
        var request = ctx.Request;
        var ct = ctx.RequestAborted;
        ctx.Response.Headers.CacheControl = "no-store";
        if (account <= 0)
        {
            return Error(ctx, 403, "app_access_denied");
        }
        if (parts is ["shares", "permissions"] && HttpMethods.IsGet(request.Method))
        {
            return Results.Text("permissions-v1");
        }
        if (parts is ["shares", "restrict"] && HttpMethods.IsPost(request.Method) && request.ContentLength is > 0 and <= 4096)
        {
            var item = await JsonSerializer.DeserializeAsync(request.Body, KernelJsonContext.Default.JsonObject, ct);
            if (!Guid.TryParseExact(item?["source"]?.ToString(), "N", out var root) ||
                item?["key"]?.ToString() is not { Length: 64 } fingerprint || !fingerprint.All(char.IsAsciiHexDigit))
            {
                return Error(ctx, 400, "invalid_request");
            }
            await RestrictVersionAsync(app, account, root.ToString("N"), fingerprint, ct);
            await auditStore.RecordAsync("sources", "sources.restrict", $"app:{app}", account, root.ToString("N"),
                "success", ctx.TraceIdentifier, "unix", ct: ct);
            return Results.NoContent();
        }
        if (parts.Length == 2 && HttpMethods.IsPost(request.Method))
        {
            return await UpdateSharePolicyAsync(ctx, app, account, parts[1], false);
        }
        if (HttpMethods.IsGet(request.Method) && (parts.Length is 1 or 3 ||
            parts.Length == 2 && Guid.TryParseExact(parts[1], "N", out _)))
        {
            var page = 0;
            if (parts.Length == 3 && (parts[1] is not ("received" or "sent") || !int.TryParse(parts[2], out page) || page < 0))
            {
                return Error(ctx, 400, "invalid_request");
            }
            var list = await coreDb.QueryListAsync("""
                SELECT id,account_id=$account,sender,receiver,created,policy,name,role,expires,download,
                    (SELECT json_object('owner',c.owner,'collection',c.collection,'zone',c.automatic_zone,
                      'grants',json(c.grants),'source',s.source_id,'key',s.fingerprint)
                     FROM active_automatic_collections c WHERE c.id=s.policy AND $id IS NOT NULL),
                    CASE WHEN $id IS NOT NULL THEN json_object('source',s.source_id,'key',s.fingerprint) END
                FROM active_source_shares s
                WHERE app_id=$app AND ($id IS NULL OR id=$id) AND ((account_id=$account AND $role!='received') OR (recipient=$account AND $role!='sent'))
                ORDER BY created DESC,id LIMIT $limit OFFSET $offset
                """, r => new JsonObject
            {
                ["id"] = r.GetString(0), ["sent"] = r.GetBoolean(1), ["sender"] = r.GetString(2),
                ["recipient"] = r.GetString(3), ["created"] = r.GetInt64(4),
                ["policy"] = r.IsNull(5) ? null : r.GetString(5), ["album"] = r.IsNull(6) ? null : r.GetString(6),
                ["role"] = r.GetString(7), ["expires"] = r.GetInt64(8), ["download"] = r.GetBoolean(9),
                ["proof"] = r.IsNull(10) ? null : JsonNode.Parse(r.GetString(10)),
                ["guard"] = r.IsNull(11) ? null : JsonNode.Parse(r.GetString(11))
            }, p =>
            {
                p.AddWithValue("$app", app);
                p.AddWithValue("$account", account);
                p.AddWithValue("$id", parts.Length == 2 ? parts[1] : DBNull.Value);
                p.AddWithValue("$role", parts.Length == 3 ? parts[1] : "");
                p.AddWithValue("$limit", parts.Length == 3 ? 49 : -1);
                p.AddWithValue("$offset", page * 48L);
            }, ct);
            return Results.Json(new JsonArray([.. list]), KernelJsonContext.Default.JsonArray);
        }
        if (parts.Length == 2 && Guid.TryParseExact(parts[1], "N", out _) && HttpMethods.IsDelete(request.Method))
        {
            var deleted = await coreDb.ExecuteWriteAsync("""
                DELETE FROM source_shares WHERE id=$id AND source_id IN
                  (SELECT id FROM source_grants WHERE app_id=$app AND account_id=$account)
                """, p =>
            {
                p.AddWithValue("$id", parts[1]);
                p.AddWithValue("$app", app);
                p.AddWithValue("$account", account);
            }, ct);
            if (deleted == 0)
            {
                return Error(ctx, 403, "app_access_denied");
            }
            await auditStore.RecordAsync("sources", "sources.unshare", $"app:{app}", account, parts[1],
                "success", ctx.TraceIdentifier, "unix", ct: ct);
            return Results.NoContent();
        }
        if (parts.Length != 1 || !HttpMethods.IsPost(request.Method) || request.ContentLength is null or > 4096)
        {
            return Error(ctx, 400, "invalid_request");
        }
        var input = await JsonSerializer.DeserializeAsync(request.Body, KernelJsonContext.Default.JsonObject, ct);
        var target = input?["recipient"]?.ToString().Trim();
        var source = input?["source"]?.ToString();
        var key = input?["key"]?.ToString();
        if (!ReadSharePolicy(input, out var role, out var expires, out var download) ||
            !Guid.TryParseExact(source, "N", out _) || key is not { Length: 64 } ||
            !key.All(char.IsAsciiHexDigit) || target is not { Length: > 0 and <= 128 })
        {
            return Error(ctx, 400, "invalid_request");
        }
        var token = Guid.NewGuid().ToString("N");
        var changed = await coreDb.ExecuteWriteAsync("""
            INSERT INTO source_shares(id,source_id,fingerprint,recipient,created,role,expires,download)
            SELECT $token,g.id,$key,a.id,unixepoch('subsec')*1000,$role,$expires,$download FROM accounts a JOIN active_source_grants g ON g.id=$id
            WHERE g.app_id=$app AND g.account_id=$account AND g.allow_preview=1 AND g.allow_media=1
              AND g.expires_at_ms>unixepoch('subsec')*1000 AND a.status='active' AND a.id!=$account AND a.username=$target
              AND (a.is_admin=1 OR EXISTS(SELECT 1 FROM user_app_grants WHERE account_id=a.id AND app_id=$app))
            ON CONFLICT(source_id,fingerprint,recipient) DO UPDATE SET id=excluded.id,created=excluded.created,
              role=excluded.role,expires=excluded.expires,download=excluded.download
            """, p =>
        {
            p.AddWithValue("$role", role);
            p.AddWithValue("$expires", expires);
            p.AddWithValue("$download", download);
            p.AddWithValue("$token", token);
            p.AddWithValue("$id", source);
            p.AddWithValue("$app", app);
            p.AddWithValue("$account", account);
            p.AddWithValue("$target", target);
            p.AddWithValue("$key", key);
        }, ct);
        if (changed == 0)
        {
            return Error(ctx, 403, "app_access_denied");
        }
        await auditStore.RecordAsync("sources", "sources.share", $"app:{app}", account, token,
            "success", ctx.TraceIdentifier, "unix", ct: ct);
        return Results.NoContent();
    }
}
