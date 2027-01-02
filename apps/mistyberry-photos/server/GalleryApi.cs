using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 绑定相册前台的组织, 分类和定向共享操作
/// </summary>
internal static partial class GalleryApi
{
    /// <summary>
    /// 获取由进程监管器绑定的当前账号
    /// </summary>
    /// <param name="ctx">应用请求</param>
    /// <returns>已验证的账号标识</returns>
    private static long Account(HttpContext ctx) => ctx.Features.Get<MistyBerryCallerIdentity>()!.AccountId;

    /// <summary>
    /// 读取有限体积的用户操作
    /// </summary>
    /// <param name="ctx">在途请求</param>
    /// <returns>用户操作参数</returns>
    private static async Task<JsonObject> InputAsync(HttpContext ctx)
    {
        if (ctx.Request.ContentLength is > 262144)
        {
            throw new ArgumentException();
        }
        return await JsonSerializer.DeserializeAsync(ctx.Request.Body, PhotoJson.Default.JsonObject, ctx.RequestAborted)
            ?? throw new ArgumentException();
    }

    /// <summary>
    /// 校验原件指纹格式, 避免用户输入改变服务路径
    /// </summary>
    /// <param name="source">目录代次</param>
    /// <param name="key">文件指纹</param>
    /// <returns>受限的服务路径前缀</returns>
    internal static string Media(string? source, string? key)
    {
        if (!Guid.TryParseExact(source, "N", out _) || key is not { Length: 64 } || !key.All(char.IsAsciiHexDigit))
        {
            throw new ArgumentException();
        }
        return $"media/{source}/{key}-";
    }

    /// <summary>
    /// 转发已核权的媒体信息或二进制分片, 不持久化原件
    /// </summary>
    /// <param name="sdk">内核服务客户端</param>
    /// <param name="path">经核验的来源路径前缀</param>
    /// <param name="part">请求片号或媒体描述</param>
    /// <param name="ct">取消信号</param>
    /// <returns>媒体描述或分片正文</returns>
    private static async Task<IResult> PartAsync(MistyBerryKernelSdkClient sdk, string path, string part, CancellationToken ct)
    {
        if (part != "info" && (!uint.TryParse(part, out var index) || index > int.MaxValue))
        {
            return Results.BadRequest();
        }
        using var response = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, path + part, ct: ct);
        return part == "info"
            ? Results.Text(await response.Content.ReadAsStringAsync(ct), "application/json")
            : Results.Text(Convert.ToBase64String(await response.Content.ReadAsByteArrayAsync(ct)));
    }

    /// <summary>
    /// 在同一页内有限重试临时过载, 任一目录仍不可核权时抛出错误并保留原游标
    /// </summary>
    /// <param name="rows">私库筛选后的候选版本</param>
    /// <param name="check">文件服务对单个来源的实时核权</param>
    /// <param name="ct">浏览请求中止信号</param>
    /// <returns>通过核权的媒体和整页核权重试次数</returns>
    internal static async Task<(JsonArray Items, int Retries)> CheckPageAsync(List<JsonObject> rows,
        Func<string, JsonArray, CancellationToken, Task<JsonArray>> check, CancellationToken ct)
    {
        var approved = new HashSet<(string Source, string Key)>();
        var retries = 0;
        foreach (var group in rows.GroupBy(row => row["source"]!.ToString()))
        {
            for (var attempt = 0; ; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var keys = new JsonArray([.. group.Select(row => row["key"]!.DeepClone())]);
                    var visible = await check(group.Key, keys, ct);
                    approved.UnionWith(visible.Select(key => (group.Key, key!.ToString())));
                    break;
                }
                catch (MistyBerrySdkException ex) when (attempt < 2 && ex.StatusCode is 408 or 429 or 500 or 502 or 503 or 504)
                {
                    retries++;
                    await Task.Delay(100 << attempt, ct);
                }
            }
        }
        var media = new JsonArray([.. rows.Where(row => approved.Contains((row["source"]!.ToString(), row["key"]!.ToString())))]);
        return (media, retries);
    }

    /// <summary>
    /// 注册仅限有效在途身份的浏览与管理接口
    /// </summary>
    /// <param name="app">应用主机</param>
    /// <param name="store">相册私库</param>
    /// <param name="sources">来源授权客户端</param>
    /// <param name="sdk">内核服务客户端</param>
    internal static void Map(WebApplication app, PhotoStore store, SourceClient sources, MistyBerryKernelSdkClient sdk)
    {
        MapDiscovery(app, store, sdk);
        MapPrivacy(app, store, sdk);
        MapVault(app, store, sources, sdk);
        MapExamples(app, store, sdk);
        MapMotion(app, store, sdk);
        MapFaceModel(app, store);
        MapBackup(app, store, sources, sdk);
        app.MapPost("/display-filter", async (HttpContext ctx, CancellationToken ct) =>
            Results.Json(await store.DisplayFilterAsync(Account(ctx), await InputAsync(ctx), ct), PhotoJson.Default.JsonObject));
        app.MapGet("/gallery", async (HttpContext ctx, CancellationToken ct) =>
        {
            var account = Account(ctx);
            var albums = await store.AlbumsAsync(account, ct);
            var grants = await sources.ListAsync(ct);
            var page = await store.PageAsync(account, ctx.Request.Query["cursor"], grants, ct,
                ctx.Request.Query["review"] == "1");
            var (media, retries) = await CheckPageAsync(page.Rows, async (source, keys, token) =>
            {
                using var input = new StringContent(new JsonObject { ["keys"] = keys }.ToJsonString(), Encoding.UTF8, "application/json");
                using var response = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Post,
                    $"check/{source}", input, ct: token);
                return JsonNode.Parse(await response.Content.ReadAsStringAsync(token))!["keys"]!.AsArray();
            }, ct);
            if (!JsonNode.DeepEquals(grants, await sources.ListAsync(ct)))
            {
                return Results.Conflict();
            }
            return Results.Json(new JsonObject { ["items"] = media, ["albums"] = new JsonArray([.. albums]), ["skipped"] = 0,
                ["candidates"] = page.Rows.Count, ["approved"] = media.Count, ["filtered"] = page.Rows.Count - media.Count,
                ["checkRetries"] = retries,
                ["displayFilter"] = ctx.Request.Query.ContainsKey("cursor") ? null : await store.DisplayFilterAsync(account, null, ct),
                ["next"] = page.Next }, PhotoJson.Default.JsonObject);
        });
        app.MapPost("/places", async (HttpContext ctx, CancellationToken ct) =>
            await store.NamePlacesAsync(Account(ctx), await InputAsync(ctx), ct)
                ? Results.NoContent() : Results.Conflict());
        app.MapPost("/details", async (HttpContext ctx, CancellationToken ct) =>
            await store.DescribeAsync(Account(ctx), await InputAsync(ctx), ct)
                ? Results.NoContent() : Results.Conflict());
        app.MapPost("/appearance", async (HttpContext ctx, CancellationToken ct) =>
            await store.AppearanceAsync(Account(ctx), await InputAsync(ctx), ct) == 1
                ? Results.NoContent() : Results.Conflict());
        app.MapGet("/scene-labels", () => Results.Json(SceneLabels.Options(), PhotoJson.Default.JsonArray));
        app.MapPost("/scene-feedback", async (HttpContext ctx, CancellationToken ct) =>
        {
            var input = await InputAsync(ctx);
            var source = input["source"]?.ToString() ?? "";
            var key = input["key"]?.ToString() ?? "";
            var path = Media(source, key);
            var account = Account(ctx);
            var grants = await sources.ListAsync(ct);
            if (!grants.Any(g => g!["id"]?.ToString() == source && g["account"]?.GetValue<long>() == account &&
                g["media"]?.GetValue<bool>() == true && g["derive"]?.GetValue<bool>() == true &&
                g["preview"]?.GetValue<bool>() == true && g["expires"]?.GetValue<long>() > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()))
            {
                throw new UnauthorizedAccessException();
            }
            using var verified = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, path + "info", ct: ct);
            var count = await store.CorrectSceneAsync(account, source, key, input["label"]?.ToString() ?? "",
                input["decision"]?.GetValue<int>() ?? throw new ArgumentException(), ct);
            return count > 0 ? Results.NoContent() : Results.Conflict();
        });
        app.MapPost("/organize", async (HttpContext ctx, CancellationToken ct) =>
        {
            var input = await InputAsync(ctx);
            if (input["action"]?.ToString() == "draw")
            {
                var path = Media(input["source"]?.ToString(), input["key"]?.ToString());
                if (!await store.VisibleAsync(input["source"]!.ToString(), input["key"]!.ToString(), ct))
                {
                    throw new UnauthorizedAccessException();
                }
                using var verified = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, path + "info", ct: ct);
            }
            return await store.OrganizeAsync(Account(ctx), input, ct) ? Results.NoContent() : Results.Conflict();
        });
        app.MapMethods("/settings", ["GET", "POST"], async (HttpContext ctx, CancellationToken ct) =>
            Results.Json(await store.SettingsAsync(Account(ctx), HttpMethods.IsPost(ctx.Request.Method) ? await InputAsync(ctx) : null, ct),
                PhotoJson.Default.JsonObject));
        app.MapPost("/albums", async (HttpContext ctx, CancellationToken ct) =>
        {
            var input = await InputAsync(ctx);
            var account = Account(ctx);
            var id = input["id"]?.ToString();
            var action = input["action"]?.ToString();
            var published = false;
            if (action is "remove" or "delete" or "add" or "rename" && Guid.TryParseExact(id, "N", out _))
            {
                using var current = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, "collections", ct: ct);
                published = JsonNode.Parse(await current.Content.ReadAsStringAsync(ct))!.AsArray()
                    .Any(c => c!["collection"]!.ToString() == id);
            }
            // 先缩小内核可读范围, 防止取消或跨库写入失败后继续交付已移除的成员
            if (published && action is "remove" or "delete")
            {
                var data = await store.CollectionAsync(account, id!, ct);
                if (action == "delete")
                {
                    data["name"] = "";
                    data["items"] = new JsonArray();
                }
                else if (input["items"] is JsonArray removed)
                {
                    var keys = removed.Select(i => (i?["source"]?.ToString(), i?["key"]?.ToString())).ToHashSet();
                    var members = data["items"]!.AsArray();
                    for (var i = members.Count - 1; i >= 0; i--)
                    {
                        if (keys.Contains((members[i]!["source"]!.ToString(), members[i]!["key"]!.ToString())))
                        {
                            members.RemoveAt(i);
                        }
                    }
                }
                using var body = new StringContent(data.ToJsonString(), Encoding.UTF8, "application/json");
                using var result = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Post, "collections", body, ct: ct);
            }
            if (!await store.EditAsync(account, input, ct))
            {
                return Results.Conflict();
            }
            if (published && action is "add" or "rename")
            {
                var data = await store.CollectionAsync(account, id!, ct);
                using var body = new StringContent(data.ToJsonString(), Encoding.UTF8, "application/json");
                using var result = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Post, "collections", body, ct: ct);
            }
            return Results.NoContent();
        });
        MapShareAccess(app, store, sdk);
        MapTransfers(app, store, sources, sdk);
        app.MapGet("/collections", async (CancellationToken ct) =>
        {
            using var response = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, "collections", ct: ct);
            return Results.Text(await response.Content.ReadAsStringAsync(ct), "application/json");
        });
        app.MapPost("/collections", async (HttpContext ctx, CancellationToken ct) =>
        {
            var input = await InputAsync(ctx);
            var data = await store.CollectionAsync(Account(ctx), input["id"]?.ToString() ?? "", ct);
            if (data["name"]!.ToString().Length == 0 || input["recipient"]?.ToString() is not { Length: > 0 } recipient)
            {
                return Results.BadRequest();
            }
            await RequirePoliciesAsync(sdk, ct);
            if (data["automatic"]?.GetValue<bool>() == true)
            {
                if (input["zone"]?.ToString() is not { Length: > 0 and <= 80 } zone || !TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _))
                {
                    return Results.BadRequest();
                }
                data["automaticZone"] = zone;
            }
            data["recipient"] = recipient;
            foreach (var field in new[] { "download", "role", "expires" })
            {
                if (input.ContainsKey(field))
                {
                    data[field] = input[field]?.DeepClone();
                }
            }
            using var body = new StringContent(data.ToJsonString(), Encoding.UTF8, "application/json");
            using var result = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Post, "collections", body, ct: ct);
            return Results.NoContent();
        });
        app.MapDelete("/collections/{id:guid}", async (string id, CancellationToken ct) =>
        {
            using var result = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Delete, "collections/" + id, ct: ct);
            await store.ForgetNotesAsync(id, ct);
            return Results.NoContent();
        });
        app.MapGet("/small/{source}/{key}", async (MediaEngine engine, string source, string key, CancellationToken ct) =>
        {
            _ = Media(source, key);
            return Results.Bytes(await engine.SmallAsync($"preview/{source}/{key}", ct), "image/jpeg");
        });
        app.MapGet("/render/{source}/{key}/{size}", async (HttpContext ctx, MediaEngine engine, string source, string key, string size, CancellationToken ct) =>
        {
            var path = Media(source, key);
            var bytes = await engine.RenderAsync(path, new RenderJob(Account(ctx), source, key, 0), size == "hd", ct);
            return Results.Bytes(bytes!, "image/jpeg");
        });
        app.MapGet("/render/shared/{id:guid}/{size}", async (MediaEngine engine, string id, string size, CancellationToken ct) =>
            Results.Bytes((await engine.RenderAsync($"shared/{id}/render/", null, size == "hd", ct))!, "image/jpeg"));
        app.MapGet("/_playback/{source}/{key}", (HttpContext ctx, MediaEngine engine, string source, string key) =>
            engine.PlayAsync(ctx, Media(source, key)));
        app.MapGet("/_playback/shared/{id:guid}", (HttpContext ctx, MediaEngine engine, string id) =>
            engine.PlayAsync(ctx, $"shared/{id}/"));
        app.MapGet("/media/{source}/{key}/{part}", async (string source, string key, string part, CancellationToken ct) =>
        {
            var result = await PartAsync(sdk, Media(source, key), part, ct);
            await store.RequireOriginalAsync(source, key, ct);
            return result;
        });
        app.MapPost("/analysis", async (HttpContext ctx, CancellationToken ct) =>
        {
            var input = await InputAsync(ctx);
            var path = Media(input["source"]?.ToString(), input["key"]?.ToString());
            if (!await store.VisibleAsync(input["source"]!.ToString(), input["key"]!.ToString(), ct))
            {
                throw new UnauthorizedAccessException();
            }
            using var verified = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, path + "info", ct: ct);
            return await store.AnalyzeAsync(Account(ctx), input, ct) ? Results.NoContent() : Results.Conflict();
        });
        app.MapPost("/shares", async (HttpContext ctx, CancellationToken ct) =>
        {
            await RequirePoliciesAsync(sdk, ct);
            var input = await InputAsync(ctx);
            var path = Media(input["source"]?.ToString(), input["key"]?.ToString());
            if (!await store.VisibleAsync(input["source"]!.ToString(), input["key"]!.ToString(), ct))
            {
                throw new UnauthorizedAccessException();
            }
            using var verified = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, path + "info", ct: ct);
            using var body = new StringContent(input.ToJsonString(), Encoding.UTF8, "application/json");
            using var response = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Post, "shares", body, ct: ct);
            return Results.NoContent();
        });
        app.MapGet("/shares", async (HttpContext ctx, LiveCollections live, CancellationToken ct) =>
        {
            var side = ctx.Request.Query["side"].ToString();
            var paged = side is "received" or "sent";
            var path = "shares";
            if (paged)
            {
                if (!int.TryParse(ctx.Request.Query["page"], out var page) || page < 0)
                {
                    return Results.BadRequest();
                }
                path = $"shares/{side}/{page}";
            }
            await live.RefreshAsync(Account(ctx), ct);
            using var response = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, path, ct: ct);
            var list = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!.AsArray();
            var result = new JsonArray();
            foreach (var entry in list.Take(paged ? 48 : list.Count))
            {
                var share = entry!.AsObject();
                share.Remove("proof");
                share.Remove("guard");
                try
                {
                    using var info = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get,
                        $"shared/{share["id"]}/info", ct: ct);
                    await ShareAccessAsync(sdk, store, share["id"]!.ToString(), ct, false);
                    share["info"] = JsonNode.Parse(await info.Content.ReadAsStringAsync(ct));
                    result.Add(share.DeepClone());
                }
                catch (UnauthorizedAccessException)
                {
                    continue;
                }
                catch (MistyBerrySdkException)
                {
                    // 原件已不可见, 对方不能据旧凭据确认曾存在的媒体
                    if (share["sent"]!.GetValue<bool>())
                    {
                        result.Add(share.DeepClone());
                    }
                }
            }
            if (paged)
            {
                return Results.Json(new JsonObject { ["items"] = result, ["more"] = list.Count > 48 }, PhotoJson.Default.JsonObject);
            }
            return Results.Json(result, PhotoJson.Default.JsonArray);
        });
        app.MapGet("/shares/{id}/{part}", async (string id, string part, CancellationToken ct) =>
        {
            if (!Guid.TryParseExact(id, "N", out _))
            {
                throw new ArgumentException();
            }
            var result = await PartAsync(sdk, $"shared/{id}/", part, ct);
            await ShareAccessAsync(sdk, store, id, ct, false);
            return result;
        });
        app.MapDelete("/shares/{id}", async (string id, CancellationToken ct) =>
        {
            if (!Guid.TryParseExact(id, "N", out _))
            {
                return Results.BadRequest();
            }
            using var response = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Delete, "shares/" + id, ct: ct);
            await store.ForgetNotesAsync(id, ct);
            return Results.NoContent();
        });
    }
}
