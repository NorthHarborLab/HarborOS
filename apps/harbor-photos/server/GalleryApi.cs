using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Harbor.AppSdk;

namespace Harbor.Photos.Server;

/// <summary>
/// 绑定相册前台的组织, 分类和定向共享操作
/// </summary>
internal static class GalleryApi
{
    /// <summary>
    /// 获取由进程监管器绑定的当前账号
    /// </summary>
    /// <param name="ctx">应用请求</param>
    /// <returns>已验证的账号标识</returns>
    private static long Account(HttpContext ctx) => ctx.Features.Get<HarborCallerIdentity>()!.AccountId;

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
    private static string Media(string? source, string? key)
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
    private static async Task<IResult> PartAsync(HarborKernelSdkClient sdk, string path, string part, CancellationToken ct)
    {
        if (part != "info" && (!uint.TryParse(part, out var index) || index >= 128))
        {
            return Results.BadRequest();
        }
        using var response = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, path + part, ct: ct);
        return part == "info"
            ? Results.Text(await response.Content.ReadAsStringAsync(ct), "application/json")
            : Results.Text(Convert.ToBase64String(await response.Content.ReadAsByteArrayAsync(ct)));
    }

    /// <summary>
    /// 注册仅限有效在途身份的浏览与管理接口
    /// </summary>
    /// <param name="app">应用主机</param>
    /// <param name="store">相册私库</param>
    /// <param name="sources">来源授权客户端</param>
    /// <param name="sdk">内核服务客户端</param>
    internal static void Map(WebApplication app, PhotoStore store, SourceClient sources, HarborKernelSdkClient sdk)
    {
        app.MapGet("/gallery", async (HttpContext ctx, CancellationToken ct) =>
        {
            var account = Account(ctx);
            var albums = await store.AlbumsAsync(account, ct);
            var media = new JsonArray();
            var grants = await sources.ListAsync(ct);
            var skipped = 0;
            foreach (var grant in grants)
            {
                var source = grant!["id"]!.GetValue<string>();
                try
                {
                    var data = await sources.SnapshotAsync(source, ct);
                    foreach (var item in await store.GalleryAsync(account, source, data.Files, ct))
                    {
                        media.Add((JsonNode)item);
                    }
                }
                catch (HarborSdkException)
                {
                    skipped++;
                }
            }
            if (!JsonNode.DeepEquals(grants, await sources.ListAsync(ct)))
            {
                return Results.Conflict();
            }
            return Results.Json(new JsonObject { ["items"] = media, ["albums"] = new JsonArray([.. albums]), ["skipped"] = skipped },
                PhotoJson.Default.JsonObject);
        });
        app.MapPost("/albums", async (HttpContext ctx) =>
            await store.EditAsync(Account(ctx), await InputAsync(ctx), ctx.RequestAborted)
                ? Results.NoContent() : Results.Conflict());
        app.MapGet("/media/{source}/{key}/{part}", (string source, string key, string part, CancellationToken ct) =>
            PartAsync(sdk, Media(source, key), part, ct));
        app.MapPost("/analysis", async (HttpContext ctx, CancellationToken ct) =>
        {
            var input = await InputAsync(ctx);
            var path = Media(input["source"]?.ToString(), input["key"]?.ToString());
            using var verified = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, path + "info", ct: ct);
            return await store.AnalyzeAsync(Account(ctx), input, ct) ? Results.NoContent() : Results.Conflict();
        });
        app.MapPost("/shares", async (HttpContext ctx, CancellationToken ct) =>
        {
            var input = await InputAsync(ctx);
            var path = Media(input["source"]?.ToString(), input["key"]?.ToString());
            using var verified = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, path + "info", ct: ct);
            using var body = new StringContent(input.ToJsonString(), Encoding.UTF8, "application/json");
            using var response = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Post, "shares", body, ct: ct);
            return Results.NoContent();
        });
        app.MapGet("/shares", async (CancellationToken ct) =>
        {
            using var response = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, "shares", ct: ct);
            var list = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!.AsArray();
            var result = new JsonArray();
            foreach (var entry in list)
            {
                var share = entry!.AsObject();
                try
                {
                    using var info = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get,
                        $"shared/{share["id"]}/info", ct: ct);
                    share["info"] = JsonNode.Parse(await info.Content.ReadAsStringAsync(ct));
                    result.Add(share.DeepClone());
                }
                catch (HarborSdkException)
                {
                    // 原件已不可见, 对方不能据旧凭据确认曾存在的媒体
                    if (share["sent"]!.GetValue<bool>())
                    {
                        result.Add(share.DeepClone());
                    }
                }
            }
            return Results.Json(result, PhotoJson.Default.JsonArray);
        });
        app.MapGet("/shares/{id}/{part}", (string id, string part, CancellationToken ct) =>
            Guid.TryParseExact(id, "N", out _) ? PartAsync(sdk, $"shared/{id}/", part, ct) : throw new ArgumentException());
        app.MapDelete("/shares/{id}", async (string id, CancellationToken ct) =>
        {
            if (!Guid.TryParseExact(id, "N", out _))
            {
                return Results.BadRequest();
            }
            using var response = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Delete, "shares/" + id, ct: ct);
            return Results.NoContent();
        });
    }
}
