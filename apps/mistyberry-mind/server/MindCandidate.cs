using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using static MistyBerry.Mind.Server.MindWorkshopEndpoints;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 按结构化需求生成没有网络, 后台及持久化权限的桌面微应用, 发布密钥不进入主脑
/// </summary>
internal static class MindCandidate
{
    /// <summary>
    /// 从只读内嵌资源取得固定前端模板
    /// </summary>
    /// <param name="name">服务端固定文件名</param>
    /// <returns>内嵌模板原文</returns>
    private static string Template(string name)
    {
        using var file = typeof(MindCandidate).Assembly.GetManifestResourceStream("MistyBerry.Mind.Micro." + name)!;
        using var reader = new StreamReader(file);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// 将标题和字段作为纯数据注入, 给出逐文件可复核且与发布前检查一致的版本摘要
    /// </summary>
    /// <param name="input">内置模板, 版本号与逐行需求</param>
    /// <param name="english">候选语言</param>
    /// <returns>无签名候选源码及审阅摘要</returns>
    internal static JsonObject Generate(JsonObject input, bool english)
    {
        var kind = Text(input["kind"]);
        var request = Text(input["request"]).Replace("\r\n", "\n");
        var lines = request.Split('\n');
        if (kind is not ("checklist" or "sum") || lines.Length is < 2 or > 21 ||
            lines.Any(line => string.IsNullOrWhiteSpace(line) || line.Length > 72 || line.Any(char.IsControl)) ||
            input["patch"] is not JsonValue v || !v.TryGetValue<int>(out var patch) || patch is < 0 or > 9999)
        {
            throw Invalid();
        }
        var lang = english ? "en" : "zh-CN";
        var name = kind == "sum" ? (english ? "Quick sum" : "快速合计") : (english ? "Checklist" : "核对清单");
        var seed = Convert.ToBase64String(Encoding.UTF8.GetBytes(request));
        var files = new JsonObject
        {
            ["manifest.json"] = Template("manifest.template").Replace("@kind@", kind).Replace("@name@", name)
                .Replace("@patch@", patch.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ["web/app.css"] = Template("app.css"),
            ["web/app.js"] = Template("app.js"),
            ["web/index.html"] = Template("index.html").Replace("@lang@", lang).Replace("@name@", name)
                .Replace("@kind@", kind).Replace("@seed@", seed)
        };
        var canonical = string.Concat(files.Select(f => f.Key + "\0" + f.Value!.GetValue<string>() + "\0"));
        return new JsonObject
        {
            ["format"] = "mind-candidate-v1", ["kind"] = kind, ["lang"] = lang, ["patch"] = patch, ["request"] = request,
            ["sha256"] = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))), ["files"] = files
        };
    }
}
