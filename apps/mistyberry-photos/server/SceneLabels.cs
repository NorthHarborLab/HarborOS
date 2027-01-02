using System.Buffers.Binary;
using System.Text.Json.Nodes;
using MistyBerry.Vector;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 对本人已授权的图文向量进行有界多标签判定, 不触碰原件
/// </summary>
internal static class SceneLabels
{
    /// <summary>
    /// 固定模型下预计算的公共词表及归一化方向
    /// </summary>
    private static readonly (string Key, string Group, string Zh, string En, float[] Unit)[] Labels = Load();

    /// <summary>
    /// 加载签名包内的通用短语向量并拒绝不匹配的空间
    /// </summary>
    /// <returns>可见标签和用于拒判的背景词</returns>
    private static (string, string, string, string, float[])[] Load()
    {
        using var file = typeof(SceneLabels).Assembly.GetManifestResourceStream("Scenes.json") ?? throw new InvalidDataException();
        var data = JsonNode.Parse(file)!;
        if (data["profile"]!.ToString() != ClipModel.Profile || data["revision"]!.GetValue<int>() != 1)
        {
            throw new InvalidDataException();
        }
        return data["labels"]!.AsArray().Select(row =>
        {
            var values = Convert.FromBase64String(row!["code"]!.ToString()).Select(x => (float)unchecked((sbyte)x)).ToArray();
            var length = (float)Math.Sqrt(ExactSearch.Dot(values, values));
            if (values.Length != 512 || length <= 0)
            {
                throw new InvalidDataException();
            }
            return (row["key"]!.ToString(), row["group"]!.ToString(), row["zh"]!.ToString(), row["en"]!.ToString(),
                values.Select(x => x / length).ToArray());
        }).ToArray();
    }

    /// <summary>
    /// 给纠错工具返回不含内部向量的可选词表
    /// </summary>
    /// <returns>双语标签</returns>
    internal static JsonArray Options() => new([.. Labels.Where(x => x.Group != "").Select(x => new JsonObject
    {
        ["key"] = x.Key, ["zh"] = x.Zh, ["en"] = x.En, ["group"] = x.Group
    })]);

    /// <summary>
    /// 文字只可为画面已有证据的特定标签提供弱提示
    /// </summary>
    /// <param name="key">标签标识</param>
    /// <param name="text">已获许可的本机识别文字</param>
    /// <returns>是否匹配高特异性文字</returns>
    private static bool Hint(string key, string text) => key switch
    {
        "invoice" => text.Contains("发票") || text.Contains("纳税人识别号"),
        "ticket" => text.Contains("检票口") || text.Contains("候车"),
        "menu" => text.Contains("菜单") || text.Contains("招牌菜"),
        "sign" => text.Contains("营业时间") || text.Contains("招商热线"),
        "screen" => text.Contains("屏幕截图") || text.Contains("任务管理器"),
        "road" => text.Contains("高速公路") || text.Contains("出口方向"),
        _ => false
    };

    /// <summary>
    /// 计算独立分数, 拒判低置信度和背景领先项, 人工纠错优先
    /// </summary>
    /// <param name="bytes">当前生效的单位向量</param>
    /// <param name="text">已开启文字识别时的辅助输入</param>
    /// <param name="feedback">本人针对当前原件的纠错记录</param>
    /// <returns>最多三条推断及全部人工确认项</returns>
    internal static JsonArray Predict(byte[] bytes, string text, JsonObject feedback)
    {
        if (bytes.Length != 2048)
        {
            return [];
        }
        var unit = new float[512];
        for (var i = 0; i < unit.Length; i++)
        {
            unit[i] = BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(i * 4));
        }
        if (ExactSearch.Dot(unit, unit) is not (>= 0.98 and <= 1.02))
        {
            return [];
        }
        var scores = Labels.Select(label =>
        {
            var raw = ExactSearch.Dot(unit, label.Unit);
            var boost = raw >= 0.20 && Hint(label.Key, text) ? 0.028 : 0;
            return (Label: label, Score: raw + boost, Manual: feedback[label.Key]?.GetValue<int>() ?? 0);
        }).ToArray();
        var floor = Math.Max(0.235, scores.Where(x => x.Label.Group == "").Max(x => x.Score) + 0.012);
        var limit = Math.Max(floor, scores.Max(x => x.Score) - 0.024);
        var result = new JsonArray();
        var automatic = 0;
        foreach (var row in scores.OrderByDescending(x => x.Manual).ThenByDescending(x => x.Score))
        {
            if (row.Label.Group == "" || row.Manual < 0 || (row.Manual == 0 && (row.Score < limit || ++automatic > 3)))
            {
                continue;
            }
            result.Add((JsonNode)new JsonObject
            {
                ["key"] = row.Label.Key, ["zh"] = row.Label.Zh, ["en"] = row.Label.En, ["group"] = row.Label.Group,
                ["manual"] = row.Manual > 0
            });
        }
        return result;
    }
}

/// <summary>
/// 在当前账号授权内修正照片场景
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 基于已验证的原件标识确认或否定分类, 支持恢复全部推断
    /// </summary>
    /// <param name="account">调用账号</param>
    /// <param name="source">授权来源</param>
    /// <param name="key">原件指纹</param>
    /// <param name="label">公共标签标识</param>
    /// <param name="decision">确认用一, 排除用负一, 全部重置用零</param>
    /// <param name="ct">取消信号</param>
    /// <returns>操作影响的行数</returns>
    internal Task<int> CorrectSceneAsync(long account, string source, string key, string label, int decision, CancellationToken ct)
    {
        if (decision is not (-1 or 0 or 1) || (decision == 0 ? label != "" : !SceneLabels.Options().Any(x => x!["key"]!.ToString() == label)))
        {
            throw new ArgumentException();
        }
        const string current = """
            WITH current AS (SELECT a.asset FROM semantic_assets a JOIN semantic_images i ON a.asset=i.asset AND a.owner=i.owner
                JOIN preferences p ON p.account=a.owner AND (p.flags&2)<>0
                WHERE a.owner=$account AND a.model=$profile AND a.source=$source AND a.fingerprint=$key)

            """;
        return db.ExecuteWriteAsync(current + (decision == 0
            ? "DELETE FROM scene_feedback WHERE owner=$account AND asset IN (SELECT asset FROM current)"
            : """
              INSERT INTO scene_feedback(asset,owner,label,decision)
              SELECT asset,$account,$label,$decision FROM current WHERE 1
              ON CONFLICT(asset,label) DO UPDATE SET decision=excluded.decision
              """), p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$profile", ClipModel.Profile);
            p.AddWithValue("$source", source);
            p.AddWithValue("$key", key);
            if (decision != 0)
            {
                p.AddWithValue("$label", label);
                p.AddWithValue("$decision", decision);
            }
        }, ct);
    }
}
