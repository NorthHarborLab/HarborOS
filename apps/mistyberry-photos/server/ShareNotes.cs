using System.Text;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 将双人讨论存入相册私库, 权限与文件可见性每次在途复核
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 按共享引用写入或删除讨论, 只允许作者删除本人内容或发布者管理回复
    /// </summary>
    /// <param name="share">当前可访问的单项凭据</param>
    /// <param name="account">已验证在途账号</param>
    /// <param name="input">写入参数, 空值表示只读</param>
    /// <param name="ct">取消信号</param>
    /// <returns>该共享项最近一百条可见回复</returns>
    internal async Task<JsonArray> NotesAsync(JsonObject share, long account, JsonObject? input, CancellationToken ct)
    {
        var id = share["id"]!.ToString();
        var owner = share["sent"]!.GetValue<bool>();
        if (input is not null)
        {
            if (input["delete"]?.ToString() is { } removed)
            {
                if (!Guid.TryParseExact(removed, "N", out _) || await db.ExecuteWriteAsync("""
                    DELETE FROM share_notes WHERE share=$share AND id=$id AND ($owner=1 OR author=$account)
                    """, p =>
                {
                    p.AddWithValue("$share", id);
                    p.AddWithValue("$id", removed);
                    p.AddWithValue("$owner", owner);
                    p.AddWithValue("$account", account);
                }, ct) != 1)
                {
                    throw new UnauthorizedAccessException();
                }
            }
            else
            {
                if (!owner && share["role"]?.ToString() != "commenter")
                {
                    throw new UnauthorizedAccessException();
                }
                var body = input["text"]?.GetValue<string>().Trim();
                if (body is not { Length: >= 1 and <= 500 } || body.Any(char.IsControl))
                {
                    throw new ArgumentException();
                }
                await db.ExecuteWriteAsync("""
                    INSERT INTO share_notes VALUES($id,$share,$policy,$account,$owner,$body,unixepoch('subsec')*1000);
                    DELETE FROM share_notes WHERE share=$share AND id NOT IN
                      (SELECT id FROM share_notes WHERE share=$share ORDER BY created DESC,rowid DESC LIMIT 100);
                    """, p =>
                {
                    p.AddWithValue("$id", Guid.NewGuid().ToString("N"));
                    p.AddWithValue("$share", id);
                    p.AddWithValue("$policy", (object?)share["policy"]?.ToString() ?? DBNull.Value);
                    p.AddWithValue("$account", account);
                    p.AddWithValue("$owner", owner);
                    p.AddWithValue("$body", body);
                }, ct);
            }
        }
        var rows = await db.QueryListAsync("""
            SELECT id,body,owner,author=$account,created FROM share_notes WHERE share=$id ORDER BY created,rowid
            """, r => new JsonObject
        {
            ["id"] = r.GetString(0), ["text"] = r.GetString(1), ["owner"] = r.GetBoolean(2),
            ["mine"] = r.GetBoolean(3), ["created"] = r.GetInt64(4)
        }, p =>
        {
            p.AddWithValue("$id", id);
            p.AddWithValue("$account", account);
        }, ct);
        return new JsonArray([.. rows]);
    }

    /// <summary>
    /// 撤回时移除该单项或整组讨论, 不影响同一原件的其他发布
    /// </summary>
    /// <param name="id">已在内核撤销的引用</param>
    /// <param name="ct">取消信号</param>
    /// <returns>受影响行数</returns>
    internal Task<int> ForgetNotesAsync(string id, CancellationToken ct) =>
        db.ExecuteWriteAsync("DELETE FROM share_notes WHERE share=$id OR policy=$id", p => p.AddWithValue("$id", id), ct);
}

/// <summary>
/// 向已核验的在途账号提供单项与动态共享的角色, 期限及讨论管理
/// </summary>
internal static partial class GalleryApi
{
    /// <summary>
    /// 发布前核实内核支持权限策略, 旧内核忽略相关参数时禁止静默扩大原件访问
    /// </summary>
    /// <param name="sdk">内核服务客户端</param>
    /// <param name="ct">取消信号</param>
    /// <returns>权限版本确认任务</returns>
    private static async Task RequirePoliciesAsync(MistyBerryKernelSdkClient sdk, CancellationToken ct)
    {
        using var response = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, "shares/permissions", ct: ct);
        if (await response.Content.ReadAsStringAsync(ct) != "permissions-v1")
        {
            throw new UnauthorizedAccessException();
        }
    }

    /// <summary>
    /// 复核共享参与者, 期限及原件可见性, 已过期或添加隐私标记立即拒绝
    /// </summary>
    /// <param name="sdk">内核服务客户端</param>
    /// <param name="store">本地相册索引</param>
    /// <param name="id">单项引用</param>
    /// <param name="ct">取消信号</param>
    /// <param name="checkFile">未同时请求媒体时额外核权文件服务</param>
    /// <returns>来自内核的当前权限</returns>
    internal static async Task<JsonObject> ShareAccessAsync(MistyBerryKernelSdkClient sdk, PhotoStore store, string id, CancellationToken ct, bool checkFile = true)
    {
        using var response = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, "shares/" + id, ct: ct);
        var access = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!.AsArray();
        if (access.Count != 1 || access[0] is not JsonObject share || share["id"]?.ToString() != id)
        {
            throw new UnauthorizedAccessException();
        }
        if (share["guard"] is not JsonObject guard || !await store.VisibleAsync(guard["source"]!.ToString(), guard["key"]!.ToString(), ct))
        {
            throw new UnauthorizedAccessException();
        }
        share.Remove("guard");
        if (share["proof"] is JsonObject proof && (await store.LiveMembersAsync(proof, ct)).Count != 1)
        {
            throw new UnauthorizedAccessException();
        }
        if (checkFile)
        {
            using var check = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, $"shared/{id}/info", ct: ct);
        }
        return share;
    }

    /// <summary>
    /// 注册共享管理与讨论路由, 禁止用户指定所有者或操作他人的共享策略
    /// </summary>
    /// <param name="app">应用主机</param>
    /// <param name="store">相册私库</param>
    /// <param name="sdk">内核服务客户端</param>
    private static void MapShareAccess(WebApplication app, PhotoStore store, MistyBerryKernelSdkClient sdk)
    {
        app.MapPost("/{kind}/{id:guid}/policy", async (HttpContext ctx, string kind, string id, CancellationToken ct) =>
        {
            if (kind is not ("shares" or "collections"))
            {
                return Results.BadRequest();
            }
            var input = await InputAsync(ctx);
            using var body = new StringContent(input.ToJsonString(), Encoding.UTF8, "application/json");
            using var result = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Post, $"{kind}/{id}", body, ct: ct);
            return Results.NoContent();
        });
        app.MapMethods("/shares/{id:guid}/notes", ["GET", "POST"], async (HttpContext ctx, string id, CancellationToken ct) =>
        {
            var input = HttpMethods.IsPost(ctx.Request.Method) ? await InputAsync(ctx) : null;
            var access = await ShareAccessAsync(sdk, store, id, ct);
            var notes = await store.NotesAsync(access, Account(ctx), input, ct);
            if (!JsonNode.DeepEquals(access, await ShareAccessAsync(sdk, store, id, ct)))
            {
                return Results.Conflict();
            }
            return Results.Json(notes, PhotoJson.Default.JsonArray);
        });
    }
}
