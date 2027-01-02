using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 使用有界的一次性结果集在跨应用搜索与相册窗口之间传递可见版本
/// </summary>
internal static partial class GalleryApi
{
    /// <summary>
    /// 短期保存查询发起应用, 当前账号和通过授权的版本集合
    /// </summary>
    /// <param name="AccountId">账号</param>
    /// <param name="Requester">调用应用</param>
    /// <param name="Keys">按原授权代次分组的版本</param>
    /// <param name="Until">单调时钟的截止毫秒值</param>
    /// <param name="Album">空字符串为打开列表, 非空为本人手工相册, 空值为照片集合</param>
    /// <param name="From">时间线起点毫秒, 其他工具为负值</param>
    /// <param name="To">时间线终点毫秒, 其他工具为负值</param>
    internal sealed record SearchResult(long AccountId, string Requester, JsonArray Keys, long Until,
        string? Album, long From, long To);

    /// <summary>
    /// 相册进程私有引用表, 退出后全部失效
    /// </summary>
    private static readonly Dictionary<string, SearchResult> ResultsById = new();

    /// <summary>
    /// 生成两分钟引用, 满额时淘汰最早引用
    /// </summary>
    /// <param name="account">授权账号</param>
    /// <param name="requester">检索调用方</param>
    /// <param name="keys">不包含原始查询和媒体内容的版本列表</param>
    /// <param name="album">打开的手工相册, 空字符串表示列表, 空值表示照片集合</param>
    /// <param name="from">用于交付复核的起始时间戳毫秒, 默认负值表示不限定时间</param>
    /// <param name="to">用于交付复核的结束时间戳毫秒, 默认负值表示不限定时间</param>
    /// <returns>一次性随机引用</returns>
    internal static string Remember(long account, string requester, JsonArray keys, string? album = null, long from = -1, long to = -1)
    {
        var handle = Guid.NewGuid().ToString("N");
        lock (ResultsById)
        {
            if (ResultsById.Count >= 256)
            {
                ResultsById.Remove(ResultsById.MinBy(e => e.Value.Until).Key);
            }
            ResultsById.Add(handle, new SearchResult(account, requester, keys, Environment.TickCount64 + 120000, album, from, to));
        }
        return handle;
    }

    /// <summary>
    /// 原子消费匹配账号的引用, 不允许另一账号使其失效
    /// </summary>
    /// <param name="account">打开相册的账号</param>
    /// <param name="id">一次性引用</param>
    /// <returns>未过期的结果集或空</returns>
    internal static SearchResult? Redeem(long account, string id)
    {
        lock (ResultsById)
        {
            if (!ResultsById.TryGetValue(id, out var found) || found.AccountId != account)
            {
                return null;
            }
            ResultsById.Remove(id);
            return found.Until > Environment.TickCount64 ? found : null;
        }
    }

    /// <summary>
    /// 批量复查文件的当前授权和隐私排除, 拒绝已经失效的版本
    /// </summary>
    /// <param name="sdk">应用调用端</param>
    /// <param name="rows">候选记录</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>仍可见的来源和版本</returns>
    private static async Task<JsonArray> AllowedAsync(MistyBerryKernelSdkClient sdk, JsonArray rows, CancellationToken ct)
    {
        var allowed = new JsonArray();
        foreach (var group in rows.GroupBy(row => row!["source"]!.ToString()))
        {
            var keys = new JsonArray([.. group.Select(row => row!["key"]!.DeepClone())]);
            using var input = new StringContent(new JsonObject { ["keys"] = keys }.ToJsonString(), System.Text.Encoding.UTF8, "application/json");
            using var response = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Post,
                $"check/{group.Key}", input, ct: ct);
            response.EnsureSuccessStatusCode();
            var requested = keys.Select(k => k!.ToString()).ToHashSet(StringComparer.Ordinal);
            foreach (var key in JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!["keys"]!.AsArray())
            {
                if (key?.GetValue<string>() is not { } item || !requested.Remove(item))
                {
                    continue;
                }
                allowed.Add((JsonNode)new JsonObject { ["source"] = group.Key, ["key"] = key!.DeepClone() });
            }
        }
        return allowed;
    }

    /// <summary>
    /// 注册跨应用受控检索及仅供相册前台使用的结果兑换
    /// </summary>
    /// <param name="app">相册服务</param>
    /// <param name="store">账号隔离的媒体库</param>
    /// <param name="sdk">应用调用端</param>
    private static void MapDiscovery(WebApplication app, PhotoStore store, MistyBerryKernelSdkClient sdk)
    {
        app.MapPost("/discovery/query", (HttpContext ctx, CancellationToken ct) => QueryMediaToolAsync(ctx, store, sdk, ct));
        app.MapPost("/discovery/search", async (HttpContext ctx, CancellationToken ct) =>
        {
            var input = await InputAsync(ctx);
            var account = Account(ctx);
            if (account <= 0 || input["caller"]?.ToString() is not { Length: > 0 and <= 80 } caller ||
                input["query"]?.ToString().Trim() is not { Length: > 0 and <= 120 } term)
            {
                return Results.BadRequest();
            }
            var candidates = await store.DiscoverAsync(account, term, ct);
            var id = Remember(account, caller, await AllowedAsync(sdk, candidates, ct));
            return Results.Json(new JsonObject { ["reference"] = id }, PhotoJson.Default.JsonObject);
        });
        app.MapPost("/results/{id:guid}", async (HttpContext ctx, string id, CancellationToken ct) =>
        {
            var result = Redeem(Account(ctx), id);
            if (result is null)
            {
                return Results.NotFound();
            }
            if (result.Album is { Length: > 0 } album && !await store.HasManualAlbumAsync(result.AccountId, album, ct))
            {
                return Results.NotFound();
            }
            var approved = await AllowedAsync(sdk, result.Keys, ct);
            if (result.From >= 0)
            {
                var current = await store.TimelineKeysAsync(result.AccountId, result.From, result.To, ct);
                var visible = current.Select(row => (row!["source"]!.ToString(), row["key"]!.ToString())).ToHashSet();
                foreach (var row in approved.ToArray())
                {
                    if (!visible.Contains((row!["source"]!.ToString(), row["key"]!.ToString())))
                    {
                        approved.Remove(row);
                    }
                }
            }
            foreach (var row in approved.ToArray())
            {
                if (!await store.VisibleAsync(row!["source"]!.ToString(), row["key"]!.ToString(), ct))
                {
                    approved.Remove(row);
                }
            }
            using var confirmed = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Post, "media-result/" + id, ct: ct);
            confirmed.EnsureSuccessStatusCode();
            return Results.Json(new JsonObject { ["items"] = approved, ["caller"] = result.Requester, ["album"] = result.Album }, PhotoJson.Default.JsonObject);
        });
    }
}

/// <summary>
/// 从已授权的可见分类与用户整理文本中选出检索候选
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 多词交集命中最多一百项, 交付前仍需由文件服务核验
    /// </summary>
    /// <param name="account">在途账号</param>
    /// <param name="term">不持久化的查询</param>
    /// <param name="ct">取消信号</param>
    /// <param name="generation">相册前台联合检索时限定到相同的模型代次和可见照片</param>
    /// <param name="cursor">联合检索上批末尾的时间和内部行号</param>
    /// <returns>仅供后端核验的来源与版本</returns>
    internal async Task<JsonArray> DiscoverAsync(long account, string term, CancellationToken ct, long? generation = null,
        (long Stamp, long Id)? cursor = null)
    {
        var terms = new JsonArray();
        foreach (var part in term.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            terms.Add((JsonNode)JsonValue.Create(part));
        }
        var rows = await db.QueryListAsync("""
            SELECT a.source,a.fingerprint,a.path,a.stamp,a.asset_id FROM visible_assets a JOIN sources s ON s.id=a.source
            LEFT JOIN annotations n ON n.source=a.source AND n.path=a.path
            LEFT JOIN photo_details d ON d.asset=a.asset_id LEFT JOIN media_labels m ON m.asset=a.asset_id
            WHERE s.account=$account AND s.expires>unixepoch('subsec')*1000 AND a.fingerprint IS NOT NULL
            AND (a.stamp,a.asset_id)<($stamp,$row)
            AND ($generation IS NULL OR EXISTS(
              SELECT 1 FROM semantic_images i JOIN semantic_assets v ON v.asset=i.asset AND v.owner=i.owner
              WHERE i.asset=a.asset_id AND v.owner=$account AND v.generation=$generation AND v.model=$model))
            AND NOT EXISTS(SELECT 1 FROM json_each($terms) q WHERE instr(lower(concat_ws(' ',a.path,n.tags,
                d.caption,d.camera,d.lens,d.recognized,m.place,m.scene,
                (SELECT name FROM place_names WHERE asset=a.asset_id),
                CASE m.scene WHEN 'sky' THEN '蓝色调' WHEN 'green' THEN '绿色调' WHEN 'night' THEN '暗光' WHEN 'warm' THEN '暖色' END,
                (SELECT group_concat(concat_ws(' ',p.name,p.alias),' ') FROM face_publication x JOIN people p ON x.person=p.id
                WHERE x.asset=a.asset_id AND p.account=$account AND x.publication='person'))),lower(q.value))=0)
            ORDER BY a.stamp DESC,a.asset_id DESC LIMIT 100
            """, r =>
        {
            var item = new JsonObject { ["source"] = r.GetString(0), ["key"] = r.GetString(1) };
            if (generation is not null)
            {
                item["stamp"] = r.GetInt64(3);
                item["asset"] = r.GetInt64(4);
                item["name"] = Path.GetFileName(r.GetString(2)).Contains(term, StringComparison.OrdinalIgnoreCase);
            }
            return item;
        }, p =>
        {
            p.AddWithValue("$stamp", cursor?.Stamp ?? long.MaxValue);
            p.AddWithValue("$row", cursor?.Id ?? long.MaxValue);
            p.AddWithValue("$generation", (object?)generation ?? DBNull.Value);
            p.AddWithValue("$model", ClipModel.Profile);
            p.AddWithValue("$account", account);
            p.AddWithValue("$terms", terms.ToJsonString());
        }, ct);
        return new JsonArray([.. rows]);
    }
}
