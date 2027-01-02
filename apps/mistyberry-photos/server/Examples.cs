using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.Vector;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 显式请求时按当次授权核验样本与候选, 不向调用端回传私库向量
/// </summary>
internal static partial class GalleryApi
{
    /// <summary>
    /// 注册可停止的前台样本分析与分批近邻查询
    /// </summary>
    /// <param name="app">相册服务</param>
    /// <param name="store">相册私有库</param>
    /// <param name="sdk">文件核权端</param>
    private static void MapExamples(WebApplication app, PhotoStore store, MistyBerryKernelSdkClient sdk)
    {
        app.MapPost("/examples", async (HttpContext ctx, CancellationToken ct) =>
        {
            var account = Account(ctx);
            var input = await InputAsync(ctx);
            var action = input["action"]?.ToString();
            if (action is "start" or "clear")
            {
                var generation = await store.BeginExamplesAsync(account, action == "clear", ct);
                return Results.Json(new JsonObject { ["generation"] = generation }, PhotoJson.Default.JsonObject);
            }
            if (input["items"] is not JsonArray { Count: > 0 and <= 160 } items ||
                input["samples"] is JsonArray { Count: > 24 } || action is not ("put" or "query"))
            {
                return Results.BadRequest();
            }
            var samples = input["samples"] as JsonArray ?? [];
            var refs = new JsonArray();
            foreach (var row in items.Concat(samples).DistinctBy(x => (x?["source"]?.ToString(), x?["key"]?.ToString())))
            {
                _ = Media(row?["source"]?.ToString(), row?["key"]?.ToString());
                refs.Add((JsonNode)new JsonObject { ["source"] = row!["source"]!.DeepClone(), ["key"] = row["key"]!.DeepClone() });
            }
            if ((await AllowedAsync(sdk, refs, ct)).Count != refs.Count)
            {
                return Results.Conflict();
            }
            if (action == "put")
            {
                return await store.SaveExamplesAsync(account, input["generation"]?.ToString() ?? "", items, ct)
                    ? Results.NoContent() : Results.Conflict();
            }
            var hits = await store.RankExamplesAsync(account, items, samples, input["vector"] as JsonArray, ct);
            if ((await AllowedAsync(sdk, refs, ct)).Count != refs.Count)
            {
                return Results.Conflict();
            }
            return Results.Json(hits, PhotoJson.Default.JsonArray);
        });
    }
}

/// <summary>
/// 仅对用户主动选择的照片保存分区梯度与色彩特征, 按样本近邻提出建议
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 开启新一代前台索引或清除个人特征及旧批次写入许可
    /// </summary>
    /// <param name="account">照片拥有者</param>
    /// <param name="clear">清除时使在途请求失效</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>新代次标识, 清除时为空</returns>
    internal async Task<string> BeginExamplesAsync(long account, bool clear, CancellationToken ct)
    {
        var generation = clear ? "" : Guid.NewGuid().ToString("N");
        await db.ExecuteWriteAsync("""
            INSERT OR REPLACE INTO example_sessions VALUES($account,$generation);
            DELETE FROM example_vectors WHERE $generation='' AND asset IN (
              SELECT a.asset_id FROM assets a JOIN sources s ON s.id=a.source WHERE s.account=$account);
            """, p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$generation", generation);
        }, ct);
        return generation;
    }

    /// <summary>
    /// 解码四乘四分区及每区十六维特征, 无效维度或分量拒绝入库
    /// </summary>
    /// <param name="data">单个量化向量</param>
    /// <returns>待归一化的浮点数组</returns>
    private static float[] ExampleVector(JsonArray? data)
    {
        if (data is not { Count: 256 })
        {
            throw new ArgumentException();
        }
        var values = data.Select(v => (float)(v?.GetValue<int>() ?? -1)).ToArray();
        if (values.Any(x => x is < 0 or > 255))
        {
            throw new ArgumentException();
        }
        return values;
    }

    /// <summary>
    /// 单批内复核代次和每项原件版本, 同一照片重复写入保持唯一
    /// </summary>
    /// <param name="account">照片拥有者</param>
    /// <param name="generation">前台启动的计算代次</param>
    /// <param name="items">原件引用和图像特征</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>代次有效且全部写入时为真</returns>
    internal Task<bool> SaveExamplesAsync(long account, string generation, JsonArray items, CancellationToken ct) =>
        db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            if (generation.Length == 0 || await tx.QueryScalarInt64Async("""
                SELECT count(*) FROM example_sessions WHERE account=$account AND generation=$generation
                """, p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$generation", generation);
            }, token) != 1)
            {
                return false;
            }
            foreach (var item in items)
            {
                var feature = ExactSearch.Encode(ExampleVector(item?["vector"] as JsonArray));
                var count = await tx.ExecuteAsync("""
                    INSERT OR REPLACE INTO example_vectors(asset,feature)
                    SELECT a.asset_id,$feature FROM visible_assets a JOIN sources s ON a.source=s.id
                    WHERE s.account=$account AND s.media=1 AND s.preview=1 AND s.expires>unixepoch('subsec')*1000
                      AND a.source=$source AND a.fingerprint=$key
                    """, p =>
                {
                    p.AddWithValue("$account", account);
                    p.AddWithValue("$source", item!["source"]!.ToString());
                    p.AddWithValue("$key", item["key"]!.ToString());
                    p.AddWithValue("$feature", feature);
                }, token);
                if (count != 1)
                {
                    throw new ArgumentException();
                }
            }
            return true;
        }, ct);

    /// <summary>
    /// 选取与请求样本中最近一张的余弦相似度, 返回批内排序所需的有限结果
    /// </summary>
    /// <param name="account">当前账号</param>
    /// <param name="items">已由文件服务核验的候选</param>
    /// <param name="samples">账号当前有权查看的带标签示例或单项图片</param>
    /// <param name="vector">外部图片在内存提取的临时查询特征, 不写库</param>
    /// <param name="ct">取消信号</param>
    /// <returns>仅包含可见版本引用与相似度的列表</returns>
    internal async Task<JsonArray> RankExamplesAsync(long account, JsonArray items, JsonArray samples, JsonArray? vector, CancellationToken ct)
    {
        var itemsJson = items.ToJsonString();
        var samplesJson = samples.ToJsonString();
        var rows = await db.QueryListAsync("""
            WITH wanted AS (
              SELECT value,0 AS sample FROM json_each($items) UNION ALL SELECT value,1 FROM json_each($samples))
            SELECT a.source,a.fingerprint,x.feature,w.sample FROM wanted w
            JOIN visible_assets a ON a.source=w.value->>'source' AND a.fingerprint=w.value->>'key'
            JOIN sources s ON a.source=s.id JOIN example_vectors x ON x.asset=a.asset_id
            WHERE s.account=$account AND s.expires>unixepoch('subsec')*1000 AND s.media=1 AND s.preview=1
            """, r => (Source: r.GetString(0), Key: r.GetString(1), Data: r.GetBytes(2), Sample: r.GetBoolean(3)), p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$items", itemsJson);
            p.AddWithValue("$samples", samplesJson);
        }, ct);
        var probes = rows.Where(r => r.Sample).Select(x => MemoryMarshal.Cast<byte, float>(x.Data).ToArray()).ToList();
        if (vector is not null)
        {
            probes.Add(ExampleVector(vector));
        }
        if (probes.Count == 0 || probes.Count > 24)
        {
            return [];
        }
        var searches = probes.Select(probe => new ExactSearch(probe, 48)).ToArray();
        foreach (var row in rows.Where(r => !r.Sample))
        {
            foreach (var search in searches)
            {
                search.Add(row.Source + row.Key, row.Data);
            }
        }
        var result = new JsonArray();
        foreach (var match in searches.SelectMany(x => x.Results()).OrderByDescending(x => x.Score).DistinctBy(x => x.Id).Take(48))
        {
            result.Add((JsonNode)new JsonObject { ["id"] = match.Id, ["score"] = Math.Round(match.Score, 6) });
        }
        return result;
    }
}
