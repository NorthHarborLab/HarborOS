using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 向经内核核验的工具提供短时前台定位或白名单模型状态, 拒绝后台任务代行
/// </summary>
internal static partial class GalleryApi
{
    /// <summary>
    /// 仅暴露本账号明确请求的模型状态, 不暴露模型来源, 本地路径, 权限或任何媒体信息
    /// </summary>
    /// <param name="catalog">本次请求读取的已核验模型目录</param>
    /// <param name="tool">受控只读工具名</param>
    /// <param name="model">仅状态查询允许一个模型编号</param>
    /// <returns>过滤后的能力, 清单或状态</returns>
    internal static JsonObject ModelSummary(JsonObject catalog, string tool, string? model)
    {
        string[] fields = tool switch
        {
            "models.list" when model == null => ["id"],
            "models.status" when model != null => ["id", "status", "installed", "enabled", "available"],
            "models.capabilities" when model == null => ["id", "available", "capabilities"],
            _ => throw new ArgumentException()
        };
        var rows = new JsonArray();
        foreach (var item in catalog["models"]!.AsArray())
        {
            if (model != null && item!["id"]!.ToString() != model)
            {
                continue;
            }
            var row = new JsonObject();
            foreach (var field in fields)
            {
                row[field] = item![field]!.DeepClone();
            }
            rows.Add((JsonNode)row);
        }
        if (rows.Count == 0)
        {
            throw new ArgumentException();
        }
        return new JsonObject { ["models"] = rows };
    }

    /// <summary>
    /// 根据调用账号动态解析时间范围和手工相册, 只把引用交给外部应用
    /// </summary>
    /// <param name="ctx">带在途身份的本机服务请求</param>
    /// <param name="store">相册私库</param>
    /// <param name="sdk">用于版本复核的文件服务</param>
    /// <param name="ct">调用取消信号</param>
    /// <returns>受限模型摘要或一次性引用</returns>
    private static async Task<IResult> QueryMediaToolAsync(HttpContext ctx, PhotoStore store, MistyBerryKernelSdkClient sdk, CancellationToken ct)
    {
        var account = Account(ctx);
        if (account <= 0 || ctx.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken) ||
            ctx.Request.QueryString.HasValue || ctx.Request.ContentLength is > 4096)
        {
            return Results.StatusCode(403);
        }
        var input = await InputAsync(ctx);
        if (input["caller"]?.GetValue<string>() is not { Length: > 0 and <= 80 } caller)
        {
            return Results.BadRequest();
        }
        var tool = input["tool"]?.GetValue<string>();
        string handle;
        switch (tool)
        {
            case "models.status" when input.Count == 3:
            case "models.list" or "models.capabilities" when input.Count == 2:
                var catalog = await ModelCatalog.ReadAsync(store, ctx.RequestServices.GetRequiredService<ClipModel>(), account, ct);
                return Results.Json(ModelSummary(catalog, tool, input["model"]?.GetValue<string>()), PhotoJson.Default.JsonObject);
            case "media.albums" when input.Count == 2:
                handle = Remember(account, caller, [], "");
                break;
            case "media.locate" when input.Count == 3:
                var album = input["album"]?.GetValue<string>();
                if (album == null || !await store.HasManualAlbumAsync(account, album, ct))
                {
                    return Results.NotFound();
                }
                handle = Remember(account, caller, [], album);
                break;
            case "media.timeline" when input.Count == 4 && input["from"]?.GetValue<long>() is { } from &&
                input["to"]?.GetValue<long>() is { } to:
                var candidates = await store.TimelineKeysAsync(account, from, to, ct);
                handle = Remember(account, caller, await AllowedAsync(sdk, candidates, ct), null, from, to);
                break;
            default:
                return Results.BadRequest();
        }
        return Results.Json(new JsonObject { ["reference"] = handle }, PhotoJson.Default.JsonObject);
    }
}

/// <summary>
/// 仅解析当前账号相册定位和时间线的实时可见结果, 不返回文件路径
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 定位和兑换时均要求本账号拥有实体手工相册
    /// </summary>
    /// <param name="account">在途账号</param>
    /// <param name="album">固定格式的手工相册编号</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>当前账号仍然拥有有效相册时为真</returns>
    internal async Task<bool> HasManualAlbumAsync(long account, string album, CancellationToken ct) =>
        account > 0 && album.Length == 32 && album.All(char.IsAsciiHexDigitLower) &&
        await db.QueryScalarInt64Async("SELECT count(*) FROM albums WHERE account=$account AND id=$album AND rule IS NULL", p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$album", album);
        }, ct) == 1;

    /// <summary>
    /// 仅返回可见且有有效授权的最近一百项, 后续还需在文件服务核对实际授权版本
    /// </summary>
    /// <param name="account">在途账号</param>
    /// <param name="from">含起点的时间戳毫秒</param>
    /// <param name="to">不含终点的时间戳毫秒, 跨度至多三百六十六天</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>不含媒体正文与路径的有界候选</returns>
    internal async Task<JsonArray> TimelineKeysAsync(long account, long from, long to, CancellationToken ct)
    {
        if (account <= 0 || from < 0 || to <= from || to - from > 366L * 86400000)
        {
            throw new ArgumentException();
        }
        var rows = await db.QueryListAsync("""
            SELECT a.source,a.fingerprint FROM visible_assets a JOIN sources s ON s.id=a.source
            WHERE s.account=$account AND s.expires>unixepoch('subsec')*1000 AND a.fingerprint IS NOT NULL
              AND a.stamp>=$from AND a.stamp<$to ORDER BY a.stamp DESC,a.asset_id DESC LIMIT 100
            """, r => new JsonObject { ["source"] = r.GetString(0), ["key"] = r.GetString(1) }, p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$from", from);
            p.AddWithValue("$to", to);
        }, ct);
        return new JsonArray([.. rows]);
    }
}
