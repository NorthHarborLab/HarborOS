using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 将检测代次与人工选择绑定到媒体版本
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 已封存的版本不得用旧的分片地址和流票据再次打开
    /// </summary>
    /// <param name="source">授权代次</param>
    /// <param name="key">版本指纹</param>
    /// <param name="ct">取消信号</param>
    /// <returns>复核任务</returns>
    internal async Task RequireOriginalAsync(string source, string key, CancellationToken ct)
    {
        if (!await db.QuerySingleOrDefaultAsync("""
            SELECT 1 FROM assets a JOIN sources s ON a.source=s.id
            WHERE a.source=$source AND a.fingerprint=$key AND s.expires>unixepoch('subsec')*1000
            """, r => r.GetBoolean(0), p =>
        {
            p.AddWithValue("$source", source);
            p.AddWithValue("$key", key);
        }, ct))
        {
            throw new UnauthorizedAccessException();
        }
    }

    /// <summary>
    /// 校验共享及检索引用仍在普通图库
    /// </summary>
    /// <param name="source">授权代次</param>
    /// <param name="key">版本指纹</param>
    /// <param name="ct">取消信号</param>
    /// <returns>是否可见</returns>
    internal Task<bool> VisibleAsync(string source, string key, CancellationToken ct) =>
        db.QuerySingleOrDefaultAsync("SELECT 1 FROM visible_assets WHERE source=$source AND fingerprint=$key", r => r.GetBoolean(0), p =>
        {
            p.AddWithValue("$source", source);
            p.AddWithValue("$key", key);
        }, ct);

    /// <summary>
    /// 用户选择保存或重新检测后使旧结果失效, 人工选择单独保留
    /// </summary>
    /// <param name="account">账号</param>
    /// <param name="input">检测项目和关键字</param>
    /// <param name="ct">取消信号</param>
    /// <returns>写入任务</returns>
    internal async Task ConfigurePrivacyAsync(long account, JsonObject input, CancellationToken ct)
    {
        if (input["flags"]?.GetValue<int>() is not (>= 0 and <= 7 and var flags) ||
            input["threshold"]?.GetValue<int>() is not (>= 20 and <= 95 and var threshold) ||
            input["words"] is not JsonArray { Count: <= 32 } words ||
            words.Any(w => w?.GetValue<string>().Trim() is not { Length: > 0 and <= 64 }))
        {
            throw new ArgumentException();
        }
        await WithVersionLockAsync(() => db.ExecuteWriteAsync("""
            INSERT INTO privacy_options VALUES($account,$flags,$threshold,$words,1)
            ON CONFLICT(account) DO UPDATE SET revision=revision+1,flags=$flags,threshold=$threshold,words=$words;
            UPDATE renders SET failures=0,retry=0 WHERE account=$account AND failures>0;
            """, p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$flags", flags);
            p.AddWithValue("$threshold", threshold);
            p.AddWithValue("$words", words.ToJsonString());
        }, ct), ct);
    }

    /// <summary>
    /// 获取本账号检测参数
    /// </summary>
    /// <param name="account">账号</param>
    /// <param name="ct">取消信号</param>
    /// <returns>参数与代次</returns>
    internal async Task<JsonObject> PrivacyOptionsAsync(long account, CancellationToken ct) =>
        await db.QuerySingleOrDefaultAsync("SELECT flags,threshold,words,revision FROM privacy_options WHERE account=$account",
            r => new JsonObject
            {
                ["flags"] = r.GetInt32(0), ["threshold"] = r.GetInt32(1),
                ["words"] = JsonNode.Parse(r.GetString(2)), ["revision"] = r.GetInt64(3)
            }, p => p.AddWithValue("$account", account), ct) ??
        new JsonObject { ["flags"] = 0, ["threshold"] = 55, ["words"] = new JsonArray(), ["revision"] = 0L };

    /// <summary>
    /// 仅提交本次仍获授权的检查, 放行后在同一事务中按独立文字索引权限复用识别结果
    /// </summary>
    /// <param name="job">绑定规则代次的工作项</param>
    /// <param name="risk">分类位集</param>
    /// <param name="ct">取消信号</param>
    /// <param name="text">仅来自本次文字检测的普通照片文本, 视频和风险项不使用</param>
    /// <returns>当前检查提交时为一, 失效时为零</returns>
    internal Task<int> SavePrivacyAsync(RenderJob job, int risk, CancellationToken ct, string? text = null) =>
        db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var asset = await tx.QuerySingleOrDefaultAsync("""
                INSERT INTO privacy_checks
                  SELECT a.asset_id,v.revision,$risk,CASE WHEN $risk=0 THEN 'safe' ELSE 'review' END
                  FROM assets a JOIN sources s ON a.source=s.id JOIN privacy_scope v ON v.asset=a.asset_id
                  WHERE s.account=$account AND a.source=$source AND a.fingerprint=$key AND s.derive=1
                  AND v.revision=$revision AND v.state='waiting' AND s.expires>unixepoch('subsec')*1000
                  AND NOT EXISTS(SELECT 1 FROM preferences WHERE account=$account AND paused=1)
                ON CONFLICT(asset) DO UPDATE SET risk=excluded.risk,state=excluded.state,revision=excluded.revision
                RETURNING asset
                """, r => r.GetInt64(0), p =>
            {
                p.AddWithValue("$account", job.Account);
                p.AddWithValue("$source", job.Source);
                p.AddWithValue("$key", job.Key);
                p.AddWithValue("$revision", job.Revision);
                p.AddWithValue("$risk", risk);
            }, token);
            if (asset == 0)
            {
                return 0;
            }
            await tx.ExecuteAsync("UPDATE renders SET failures=0,retry=0 WHERE asset=$asset",
                p => p.AddWithValue("$asset", asset), token);
            if (risk == 0 && text is not null)
            {
                // 此处已按本次规则放行, 普通索引还须独立核验可见性, 媒体类型和用途开关。
                await SaveDetailsAsync(tx, job with { Flags = 64, Revision = 0 }, new JsonObject { ["ocr"] = text }, token);
            }
            return 1;
        }, ct);

    /// <summary>
    /// 人工隔离或纠正分类, 允许清除决定重新检测
    /// </summary>
    /// <param name="account">账号</param>
    /// <param name="items">目标版本</param>
    /// <param name="state">人工决定</param>
    /// <param name="ct">取消信号</param>
    /// <returns>受影响数量</returns>
    internal Task<int> DecideAsync(long account, JsonArray items, string state, CancellationToken ct)
    {
        if (state is not ("ordinary" or "ignore" or "manual" or "reset") || items.Count is < 1 or > 100)
        {
            throw new ArgumentException();
        }
        return WithVersionLockAsync(() => db.ExecuteWriteAsync("""
            INSERT INTO privacy_checks
            SELECT a.asset_id,0,0,$state FROM json_each($items) i JOIN assets a
             ON a.source=i.value->>'source' AND a.fingerprint=i.value->>'key'
             JOIN sources s ON a.source=s.id WHERE s.account=$account AND s.expires>unixepoch('subsec')*1000
            ON CONFLICT(asset) DO UPDATE SET state=$state,revision=0;
            """, p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$state", state);
            p.AddWithValue("$items", items.ToJsonString());
        }, ct), ct);
    }

    /// <summary>
    /// 汇总本人隐私工作进度和暂停状态, 可选读取一页待复核项目
    /// </summary>
    /// <param name="account">账号</param>
    /// <param name="tab">复核分组</param>
    /// <param name="offset">起始位置</param>
    /// <param name="ct">取消信号</param>
    /// <returns>统计和候选版本</returns>
    internal async Task<JsonObject> ReviewAsync(long account, string tab, int offset, CancellationToken ct)
    {
        var result = await db.QuerySingleOrDefaultAsync("""
            SELECT count(*) FILTER(WHERE state IN ('review','manual')),count(*) FILTER(WHERE state='waiting'),
             count(*) FILTER(WHERE state='waiting' AND (r.failures>=4 OR s.derive=0)),
             count(*) FILTER(WHERE state='ignore'),count(*) FILTER(WHERE state='ordinary'),
             coalesce((SELECT paused FROM preferences WHERE account=$account),0)
             FROM privacy_scope v JOIN renders r ON r.asset=v.asset JOIN assets a ON a.asset_id=v.asset JOIN sources s ON a.source=s.id
             WHERE v.owner=$account AND s.expires>unixepoch('subsec')*1000 AND a.fingerprint IS NOT NULL
            """, r => new JsonObject
        {
            ["review"] = r.GetInt32(0), ["waiting"] = r.GetInt32(1), ["blocked"] = r.GetInt32(2),
            ["ignore"] = r.GetInt32(3), ["ordinary"] = r.GetInt32(4), ["paused"] = r.GetBoolean(5)
        }, p => p.AddWithValue("$account", account), ct) ?? throw new InvalidDataException();
        if (tab.Length > 0)
        {
            var rows = await db.QueryListAsync("""
                SELECT a.source,a.fingerprint,a.path,v.risk,a.video FROM privacy_scope v JOIN assets a ON a.asset_id=v.asset
                JOIN sources s ON a.source=s.id WHERE v.owner=$account AND s.expires>unixepoch('subsec')*1000
                AND a.fingerprint IS NOT NULL AND (state=$tab OR ($tab='review' AND state='manual'))
                ORDER BY v.asset LIMIT 40 OFFSET $offset
                """, r => new JsonObject
            {
                ["source"] = r.GetString(0), ["key"] = r.GetString(1), ["path"] = r.GetString(2),
                ["risk"] = r.GetInt32(3), ["video"] = r.GetBoolean(4)
            }, p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$tab", tab);
                p.AddWithValue("$offset", offset);
            }, ct);
            result["items"] = new JsonArray([.. rows]);
            result["options"] = await PrivacyOptionsAsync(account, ct);
        }
        return result;
    }
}

/// <summary>
/// 仅向当前登录者提供复核入口
/// </summary>
internal static partial class GalleryApi
{
    /// <summary>
    /// 按版本复查可读范围
    /// </summary>
    /// <param name="app">服务主机</param>
    /// <param name="store">媒体库</param>
    /// <param name="sdk">内核客户端</param>
    private static void MapPrivacy(WebApplication app, PhotoStore store, MistyBerryKernelSdkClient sdk)
    {
        app.MapPost("/privacy", async (HttpContext ctx, CancellationToken ct) =>
        {
            var account = Account(ctx);
            var input = await InputAsync(ctx);
            if (account <= 0)
            {
                throw new UnauthorizedAccessException();
            }
            if (input["options"] is JsonObject options)
            {
                await store.ConfigurePrivacyAsync(account, options, ct);
            }
            if (input["items"] is JsonArray items)
            {
                if (items.Count is < 1 or > 100)
                {
                    return Results.BadRequest();
                }
                foreach (var row in items)
                {
                    Media(row?["source"]?.ToString(), row?["key"]?.ToString());
                }
                if ((await AllowedAsync(sdk, items, ct)).Count != items.Count ||
                    await store.DecideAsync(account, items, input["decision"]?.ToString() ?? "", ct) != items.Count)
                {
                    return Results.Conflict();
                }
            }
            var tab = input["tab"]?.ToString() ?? "";
            if (tab is not ("" or "review" or "ignore" or "ordinary" or "waiting"))
            {
                return Results.BadRequest();
            }
            var result = await store.ReviewAsync(account, tab, Math.Max(0, input["offset"]?.GetValue<int>() ?? 0), ct);
            if (result["items"] is JsonArray rows)
            {
                var allowed = await AllowedAsync(sdk, rows, ct);
                result["items"] = new JsonArray([.. rows.Where(r => allowed.Any(a =>
                    a!["source"]!.ToString() == r!["source"]!.ToString() && a["key"]!.ToString() == r["key"]!.ToString()))
                    .Select(r => r!.DeepClone())]);
            }
            return Results.Json(result, PhotoJson.Default.JsonObject);
        });
    }
}
