using System.Text.Json.Nodes;
using Harbor.AppSdk;

namespace Harbor.Photos.Server;

/// <summary>
/// 仅向当前相册窗口开放模型下载, 导入, 控制和本地检索
/// </summary>
internal static partial class GalleryApi
{
    /// <summary>
    /// 仅下载固定模型, 不转发应用请求的追踪信息, 代理凭据或服务端设置的 Cookie
    /// </summary>
    private static readonly HttpClient ModelSource = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        ActivityHeadersPropagator = null,
        ConnectTimeout = TimeSpan.FromSeconds(10),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    });

    /// <summary>
    /// 拼接目录代次与定长版本, 同名文件和跨目录副本各自独立
    /// </summary>
    /// <param name="row">相册内部生成的候选</param>
    /// <returns>与浏览器资产标识一致的键</returns>
    private static string SemanticKey(JsonNode? row) => row!["source"]!.ToString() + row["key"]!.ToString();

    /// <summary>
    /// 在复核后的同一范围融合名称, 文字和视觉排名, 只返回命中依据与资产标识
    /// </summary>
    /// <param name="ranked">按图文相似度排序的候选</param>
    /// <param name="matches">文字匹配的候选</param>
    /// <param name="permitted">文件服务已确认的资产集合</param>
    /// <param name="blend">是否联合检索</param>
    /// <returns>联合排序时前二十项, 仅看画面时前四十八项</returns>
    internal static JsonArray MergeSemantic(JsonArray ranked, JsonArray matches, HashSet<string> permitted, bool blend)
    {
        var images = ranked.Select(SemanticKey).Where(permitted.Contains).ToArray();
        var text = matches.Select(SemanticKey).Where(permitted.Contains).ToArray();
        var names = matches.Where(r => r!["name"]?.GetValue<bool>() == true).Select(SemanticKey).Where(permitted.Contains).ToArray();
        var order = blend ? FeatureIndex.Fuse(20, names, text, images) : images.Take(48);
        return new JsonArray([.. order.Select(id => (JsonNode)new JsonObject
        {
            ["id"] = id, ["image"] = images.Contains(id), ["name"] = names.Contains(id), ["text"] = text.Contains(id)
        })]);
    }

    /// <summary>
    /// 为相册页面注册受限图文接口, 文件服务复核后再次核验用途和隐私状态
    /// </summary>
    /// <param name="app">相册应用</param>
    /// <param name="store">相册私库</param>
    /// <param name="sdk">文件服务客户端</param>
    /// <param name="sources">复核当前账号的目录授权和允许用途</param>
    /// <param name="model">离线模型会话</param>
    internal static void MapSemantic(WebApplication app, PhotoStore store, HarborKernelSdkClient sdk, SourceClient sources, ClipModel model)
    {
        app.MapPost("/semantic", async (HttpContext ctx, CancellationToken ct) =>
        {
            var account = Account(ctx);
            if (account <= 0 || ctx.Request.Headers.ContainsKey(HarborAppHost.HeaderDelegatedTaskToken))
            {
                return Results.StatusCode(403);
            }
            var input = await InputAsync(ctx);
            var action = input["action"]?.GetValue<string>();
            if (action == "part" && input["offset"]?.GetValue<long>() is long offset &&
                input["data"]?.GetValue<string>() is { Length: <= 174764 } text)
            {
                var next = await model.AppendAsync(account, offset, Convert.FromBase64String(text), ct);
                return Results.Json(new JsonObject { ["offset"] = next }, PhotoJson.Default.JsonObject);
            }
            if (action == "search" && input["query"]?.GetValue<string>().Trim() is { Length: > 0 and <= 120 } query)
            {
                var generation = await store.SemanticGenerationAsync(account, ct) ?? throw new UnauthorizedAccessException();
                var result = await model.RunAsync(store, account, generation, new JsonObject { ["query"] = query }, ct);
                var ranked = await store.SemanticMatchesAsync(account, generation, result.Vector, ct);
                var blend = input["blend"]?.GetValue<bool>() == true;
                var matches = blend ? await store.DiscoverAsync(account, query, ct, generation) : new JsonArray();
                var grants = await sources.ListAsync(ct);
                var roots = grants.Where(g => g!["account"]?.GetValue<long>() == account &&
                    g["derive"]?.GetValue<bool>() == true && g["preview"]?.GetValue<bool>() == true &&
                    g["media"]?.GetValue<bool>() == true && g["expires"]?.GetValue<long>() > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
                    .Select(g => g!["id"]!.ToString()).ToHashSet();
                var rows = ranked.Concat(matches).Where(r => roots.Contains(r!["source"]!.ToString())).DistinctBy(SemanticKey);
                var candidates = new JsonArray([.. rows.Select(r => r!.DeepClone())]);
                var permitted = (await AllowedAsync(sdk, candidates, ct)).Select(SemanticKey).ToHashSet();
                var items = new JsonArray();
                foreach (var hit in MergeSemantic(ranked, matches, permitted, blend))
                {
                    var id = hit!["id"]!.ToString();
                    if (await store.VisibleAsync(id[..^64], id[^64..], ct))
                    {
                        items.Add(hit.DeepClone());
                    }
                }
                if (generation != await store.SemanticGenerationAsync(account, ct) ||
                    !JsonNode.DeepEquals(grants, await sources.ListAsync(ct)))
                {
                    return Results.Conflict();
                }
                return Results.Json(items, PhotoJson.Default.JsonArray);
            }
            string? error = null;
            if (action == "download" && input.Count == 2 && input["offset"]?.GetValue<long>() is long position)
            {
                error = await model.DownloadAsync(account, position, ModelSource, ct);
            }
            else if (action is "enable" or "disable" or "remove" or "discard")
            {
                await model.ConfigureAsync(account, store, action, ct);
            }
            else if (action != "status")
            {
                return Results.BadRequest();
            }
            return Results.Json(new JsonObject
            {
                ["installed"] = model.Installed(account), ["offset"] = model.Offset(account),
                ["enabled"] = await store.SemanticGenerationAsync(account, ct) is not null, ["error"] = error
            }, PhotoJson.Default.JsonObject);
        });
    }
}
