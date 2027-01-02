using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.Kernel.Contracts;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 在单项与集合两个入口统一校验共享期限及接收方能力
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 新发布默认仅提供预览, 只有明确授权才允许原件读取
    /// </summary>
    /// <param name="input">已限制长度的共享参数</param>
    /// <param name="role">接收方协作权限</param>
    /// <param name="expires">失效时刻, 零表示随目录授权失效</param>
    /// <param name="download">是否可以读取原件</param>
    /// <returns>参数合法且期限仍在未来时为真</returns>
    private static bool ReadSharePolicy(JsonObject? input, out string role, out long expires, out bool download)
    {
        role = input?["role"]?.ToString() ?? "viewer";
        expires = 0;
        download = false;
        return input is not null && role is "viewer" or "commenter" &&
            (!input.ContainsKey("expires") || input["expires"] is JsonValue time && time.TryGetValue(out expires) &&
                (expires == 0 || expires > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() && expires <= DateTimeOffset.MaxValue.ToUnixTimeMilliseconds())) &&
            (!input.ContainsKey("download") || input["download"] is JsonValue flag && flag.TryGetValue(out download));
    }

    /// <summary>
    /// 只有发布者可修改尚未过期的单项或集合授权, 已撤销或过期的引用不能复活
    /// </summary>
    /// <param name="ctx">经认证的在途请求</param>
    /// <param name="app">受信任的调用应用</param>
    /// <param name="account">本次授权操作者</param>
    /// <param name="id">发布者持有的现存引用</param>
    /// <param name="collection">是否为整组授权</param>
    /// <returns>更新结果或拒绝</returns>
    private async Task<IResult> UpdateSharePolicyAsync(HttpContext ctx, string app, long account, string id, bool collection)
    {
        var ct = ctx.RequestAborted;
        if (ctx.Request.ContentLength is not (> 0 and <= 4096) || !Guid.TryParseExact(id, "N", out _))
        {
            return Error(ctx, 400, "invalid_request");
        }
        var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, KernelJsonContext.Default.JsonObject, ct);
        if (!ReadSharePolicy(input, out var role, out var expires, out var download) ||
            input!["role"] is null || input["download"] is null || input["expires"] is null)
        {
            return Error(ctx, 400, "invalid_request");
        }
        var changed = await coreDb.ExecuteWriteAsync(collection ? """
            UPDATE source_collections SET expires=$expires,role=$role,download=$download
            WHERE id=$id AND owner=$account AND app_id=$app AND (expires=0 OR expires>unixepoch('subsec')*1000)
            """ : """
            UPDATE source_shares SET expires=$expires,role=$role,download=$download
            WHERE id=$id AND EXISTS(SELECT 1 FROM active_source_shares
                WHERE id=$id AND account_id=$account AND app_id=$app AND policy IS NULL)
            """, p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$app", app);
            p.AddWithValue("$id", id);
            p.AddWithValue("$role", role);
            p.AddWithValue("$expires", expires);
            p.AddWithValue("$download", download);
        }, ct);
        if (changed == 0)
        {
            return Error(ctx, 403, "app_access_denied");
        }
        await auditStore.RecordAsync("sources", "sources.policy", $"app:{app}", account, id,
            "success", ctx.TraceIdentifier, "unix", ct: ct);
        return Results.NoContent();
    }
}
