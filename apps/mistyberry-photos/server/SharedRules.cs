using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 在服务端逐条重算条件相册成员, 规则语法与相册本地筛选保持一致
/// </summary>
internal sealed partial class SharedRule
{
    /// <summary>
    /// 发布时选定的日历时区
    /// </summary>
    private readonly TimeZoneInfo zone;

    /// <summary>
    /// 支持字段和带空格短语的所有交集条件
    /// </summary>
    private readonly string[] terms;

    /// <summary>
    /// 预编译已由相册保存接口限制长度的用户条件
    /// </summary>
    /// <param name="rule">相册当前筛选表达式</param>
    /// <param name="timeZone">发布时的日历时区</param>
    internal SharedRule(string rule, string timeZone)
    {
        zone = TimeZoneInfo.FindSystemTimeZoneById(timeZone);
        terms = Tokens().Matches(rule.ToLowerInvariant()).Select(m => m.Value).ToArray();
    }

    /// <summary>
    /// 拆分引号短语及否定条件
    /// </summary>
    /// <returns>固定语法的匹配器</returns>
    [GeneratedRegex("""-?(?:[a-z0-9_]+:)?"[^"]+"|\S+""", RegexOptions.CultureInvariant)]
    private static partial Regex Tokens();

    /// <summary>
    /// 按当前可见人物, 位置和用户整理信息逐项判断
    /// </summary>
    /// <param name="item">单个相册时间线项目</param>
    /// <returns>仅所有条件成立且至少存在一项条件时返回真</returns>
    internal bool Matches(JsonObject item)
    {
        var path = item["path"]!.ToString();
        var detail = item["detail"];
        var scene = item["scene"]?.ToString();
        var fields = new Dictionary<string, string?>
        {
            ["camera"] = detail?["camera"]?.ToString(), ["lens"] = detail?["lens"]?.ToString(),
            ["tag"] = string.Join(" ", item["tags"]?.AsArray().Select(t => t?.ToString()) ?? []),
            ["person"] = string.Join(" ", item["people"]!.AsArray()
                .Where(p => p!["publication"]?.ToString() == "person").Select(p => $"{p!["name"]} {p["alias"]}")),
            ["place"] = $"{item["place"]} {item["placeName"]}",
            ["scene"] = scene switch
            {
                "night" => "夜晚 夜景 暗光 low light night", "sky" => "天空 蓝天 blue skies",
                "green" => "绿色 绿植 植物 greenery", "warm" => "暖色 warm tones", "other" => "其他 other", _ => null
            },
            ["ocr"] = detail?["ocr"]?.ToString(), ["folder"] = path[..Math.Max(0, path.LastIndexOf('/'))]
        };
        var full = $"{string.Join(" ", fields.Values)} {path} {scene} {detail?["caption"]}".ToLowerInvariant();
        foreach (var token in terms)
        {
            var exclude = token[0] == '-' && token.Length > 1;
            var value = (exclude ? token[1..] : token).Replace("\"", "");
            var separator = value.IndexOf(':');
            var field = separator > 0 ? value[..separator] : "";
            var part = value[(separator + 1)..];
            bool ok;
            if (value == "★")
            {
                ok = item["favorite"]?.GetValue<bool>() == true;
            }
            else if (fields.TryGetValue(field, out var target))
            {
                ok = target?.ToLowerInvariant().Contains(part, StringComparison.Ordinal) == true;
            }
            else if (field == "rating")
            {
                ok = part.Length == 1 && part[0] is >= '0' and <= '5' &&
                    (detail?["rating"]?.GetValue<int>() ?? 0) >= part[0] - '0';
            }
            else if (field is "from" or "to")
            {
                var instant = DateTimeOffset.FromUnixTimeMilliseconds((item["taken"] ?? item["modified"])!.GetValue<long>());
                var day = TimeZoneInfo.ConvertTime(instant, zone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                ok = part.Length == 10 && part[4] == '-' && part[7] == '-' && part.Count(char.IsAsciiDigit) == 8 &&
                    (field == "from" ? string.CompareOrdinal(day, part) >= 0 : string.CompareOrdinal(day, part) <= 0);
            }
            else if (field == "type")
            {
                var movie = Path.GetExtension(path).ToLowerInvariant() is ".mp4" or ".m4v" or ".mov" or ".webm" or ".mkv" or ".avi";
                ok = (movie ? "video" : "photo") == part;
            }
            else
            {
                ok = value == "!failed" ? !string.IsNullOrEmpty(detail?["failure"]?.ToString()) : full.Contains(value, StringComparison.Ordinal);
            }
            if (exclude == ok)
            {
                return false;
            }
        }
        return terms.Length > 0;
    }
}

/// <summary>
/// 对动态共享的每次收件刷新和每个媒体交付复核当前成员
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 从内核限定的原目录代次读取规则成员, 仅单项校验时限定具体版本
    /// </summary>
    /// <param name="scope">内核返回的共享范围及可选精确版本</param>
    /// <param name="ct">取消信号</param>
    /// <returns>满足最新规则的媒体引用</returns>
    internal async Task<JsonArray> LiveMembersAsync(JsonObject scope, CancellationToken ct)
    {
        var owner = scope["owner"]!.GetValue<long>();
        var expression = await db.QuerySingleOrDefaultAsync(
            "SELECT rule FROM albums WHERE id=$id AND account=$owner AND rule IS NOT NULL", r => r.GetString(0), p =>
            {
                p.AddWithValue("$owner", owner);
                p.AddWithValue("$id", scope["collection"]!.ToString());
            }, ct);
        var members = new JsonArray();
        if (string.IsNullOrWhiteSpace(expression))
        {
            return members;
        }
        var matcher = new SharedRule(expression, scope["zone"]!.ToString());
        var source = scope["source"]?.ToString();
        var key = scope["key"]?.ToString();
        string? cursor = null;
        do
        {
            var page = await PageAsync(owner, cursor, scope["grants"]!.AsArray(), ct, fingerprint: key);
            foreach (var item in page.Rows)
            {
                if ((source is null || source == item["source"]!.ToString()) && matcher.Matches(item))
                {
                    members.Add((JsonNode)new JsonObject { ["source"] = item["source"]!.ToString(), ["key"] = item["key"]!.ToString() });
                    if (members.Count >= 25000)
                    {
                        return members;
                    }
                }
            }
            cursor = page.Next;
        }
        while (cursor is not null);
        return members;
    }
}
