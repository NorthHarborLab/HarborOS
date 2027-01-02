using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Photos.Server;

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
    /// 按当前文件许可逐批补足每路有效候选, 已失效版本不占用融合排名
    /// </summary>
    /// <param name="store">相册私库</param>
    /// <param name="account">请求账号</param>
    /// <param name="generation">当前读取代次</param>
    /// <param name="vector">已归一化查询向量</param>
    /// <param name="query">前台中文检索词</param>
    /// <param name="blend">是否同时匹配文件名和文字</param>
    /// <param name="roots">当前有权读取的来源</param>
    /// <param name="check">按版本向文件服务核权的回调</param>
    /// <param name="ct">取消信号</param>
    /// <returns>原件核权后的可见排序结果</returns>
    internal static async Task<JsonArray> RankSemanticAsync(PhotoStore store, long account, long generation,
        float[] vector, string query, bool blend, HashSet<string> roots,
        Func<JsonArray, CancellationToken, Task<JsonArray>> check, CancellationToken ct)
    {
        var seen = new HashSet<string>();
        var permitted = new HashSet<string>();
        var ranked = new JsonArray();
        var matches = new JsonArray();
        var target = blend ? 100 : 48;
        while (ranked.Count < target && roots.Count != 0)
        {
            var page = await store.SemanticMatchesAsync(account, generation, vector, ct, seen, roots);
            var confirmed = page.Count == 0 ? [] : (await check(page, ct)).Select(SemanticKey).ToHashSet();
            foreach (var item in page)
            {
                var id = SemanticKey(item);
                if (seen.Add(id) && confirmed.Contains(id))
                {
                    permitted.Add(id);
                    if (ranked.Count < target)
                    {
                        ranked.Add(item!.DeepClone());
                    }
                }
            }
            if (page.Count < 100)
            {
                break;
            }
        }
        (long Stamp, long Id)? cursor = null;
        var names = 0;
        while (blend && names < 100 && roots.Count != 0)
        {
            var page = await store.DiscoverAsync(account, query, ct, generation, cursor);
            var candidates = page.Where(item => roots.Contains(item!["source"]!.ToString()) &&
                (matches.Count < 100 || item["name"]!.GetValue<bool>())).ToArray();
            var fresh = new JsonArray([.. candidates.Where(item => !seen.Contains(SemanticKey(item)))
                .Select(item => item!.DeepClone())]);
            if (fresh.Count > 0)
            {
                permitted.UnionWith((await check(fresh, ct)).Select(SemanticKey));
            }
            foreach (var item in candidates.Where(item => permitted.Contains(SemanticKey(item))))
            {
                if (item!["name"]!.GetValue<bool>())
                {
                    names++;
                }
                else if (matches.Count >= 100)
                {
                    continue;
                }
                matches.Add(item.DeepClone());
            }
            if (page.Count < 100)
            {
                break;
            }
            cursor = (page[^1]!["stamp"]!.GetValue<long>(), page[^1]!["asset"]!.GetValue<long>());
        }
        var items = new JsonArray();
        foreach (var hit in MergeSemantic(ranked, matches, permitted, blend))
        {
            var id = hit!["id"]!.ToString();
            if (await store.VisibleAsync(id[..^64], id[^64..], ct))
            {
                items.Add(hit.DeepClone());
            }
        }
        return items;
    }

    /// <summary>
    /// 为相册页面注册受限图文接口, 文件服务复核后再次核验用途和隐私状态
    /// </summary>
    /// <param name="app">相册应用</param>
    /// <param name="store">相册私库</param>
    /// <param name="sdk">文件服务客户端</param>
    /// <param name="sources">复核当前账号的目录授权和允许用途</param>
    /// <param name="model">离线模型会话</param>
    internal static void MapSemantic(WebApplication app, PhotoStore store, MistyBerryKernelSdkClient sdk, SourceClient sources, ClipModel model)
    {
        app.MapPost("/semantic", async (HttpContext ctx, CancellationToken ct) =>
        {
            var account = Account(ctx);
            if (account <= 0 || ctx.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken))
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
                var blend = input["blend"]?.GetValue<bool>() == true;
                var grants = await sources.ListAsync(ct);
                var roots = grants.Where(g => g!["account"]?.GetValue<long>() == account &&
                    g["derive"]?.GetValue<bool>() == true && g["preview"]?.GetValue<bool>() == true &&
                    g["media"]?.GetValue<bool>() == true && g["expires"]?.GetValue<long>() > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
                    .Select(g => g!["id"]!.ToString()).ToHashSet();
                var items = await RankSemanticAsync(store, account, generation, result.Vector, query, blend, roots,
                    (page, token) => AllowedAsync(sdk, page, token), ct);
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
            else if (action is "rebuild" or "activate" or "rollback" or "cancelRebuild" or "dropBackup")
            {
                if (input["ticket"]?.GetValue<string>() is not { Length: > 0 and <= 20 } ticket ||
                    !await model.ChangeGenerationAsync(account, store, action, ticket, ct))
                {
                    return Results.Conflict();
                }
            }
            else if (action != "status")
            {
                return Results.BadRequest();
            }
            var index = await store.SemanticStateAsync(account, ct);
            return Results.Json(new JsonObject
            {
                ["installed"] = model.Installed(account), ["offset"] = model.Offset(account),
                ["enabled"] = index is not null, ["index"] = index, ["error"] = error
            }, PhotoJson.Default.JsonObject);
        });
    }
}
