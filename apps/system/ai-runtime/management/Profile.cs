using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MistyBerry.AiRuntime;

/// <summary>
/// 从单一声明构建目标清单, 不接受任意配置路径和隐式的全平台选择
/// </summary>
internal sealed class Profile
{
    /// <summary>
    /// 引擎和名称对应的 MCP 期望状态
    /// </summary>
    internal readonly Dictionary<string, SortedDictionary<string, JsonObject>> Servers = new(StringComparer.Ordinal);

    /// <summary>
    /// 已解析的相对目标和技能文件正文
    /// </summary>
    internal readonly SortedDictionary<string, string> Skills = new(StringComparer.Ordinal);

    /// <summary>
    /// 计算预览版本和文件所有权使用的内容摘要
    /// </summary>
    /// <param name="value">规范化文本</param>
    /// <returns>十六进制摘要</returns>
    internal static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    /// <summary>
    /// 严格读取 JSON 对象, 拒绝重复字段
    /// </summary>
    /// <param name="text">配置原文</param>
    /// <returns>配置对象</returns>
    internal static JsonObject Parse(string text) =>
        JsonNode.Parse(text, null, new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 32 })?.AsObject()
        ?? throw new InvalidDataException("missing_object");

    /// <summary>
    /// 避免拼写错误或未支持的密钥被同步过程静默忽略
    /// </summary>
    /// <param name="item">待验证的对象</param>
    /// <param name="keys">字段白名单</param>
    internal static void CheckKeys(JsonObject item, params string[] keys)
    {
        if (item.Any(p => !keys.Contains(p.Key, StringComparer.Ordinal)))
        {
            throw new ArgumentException("unexpected_field");
        }
    }

    /// <summary>
    /// 限制配置标量的类型, 大小和控制字符
    /// </summary>
    /// <param name="item">字段所在对象</param>
    /// <param name="key">必需的字段名</param>
    /// <returns>原始非空字符串</returns>
    internal static string Text(JsonObject item, string key)
    {
        if (item[key] is not JsonValue value || !value.TryGetValue<string>(out var text) ||
            string.IsNullOrWhiteSpace(text) || text.Length > 4096 || text.Any(char.IsControl))
        {
            throw new ArgumentException("invalid_text");
        }
        return text;
    }

    /// <summary>
    /// 检查文件或服务名仅包含可移植字符
    /// </summary>
    /// <param name="name">名称</param>
    /// <returns>允许用作路径分量时为真</returns>
    internal static bool ValidName(string name) => name.Length is > 0 and <= 80 && char.IsAsciiLetterOrDigit(name[0]) &&
        name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>
    /// 逐类加载声明, 要求完整配置避免因缺失字段而误删
    /// </summary>
    /// <param name="path">用户主动指定的本机清单</param>
    /// <returns>验证后的目标文件和服务集合</returns>
    internal static Profile Load(string path)
    {
        var file = Path.GetFullPath(path);
        var root = Parse(UserFiles.Read(file) ?? throw new FileNotFoundException());
        return Create(root, relative => UserFiles.Read(Path.Combine(Path.GetDirectoryName(file)!, relative))
            ?? throw new FileNotFoundException());
    }

    /// <summary>
    /// 从受控文件读取器或应用提供的内存文本构建统一配置
    /// </summary>
    /// <param name="root">完整声明</param>
    /// <param name="read">按受限相对路径读取内容的函数</param>
    /// <returns>校验后的配置</returns>
    internal static Profile Create(JsonObject root, Func<string, string> read)
    {
        var result = new Profile();
        CheckKeys(root, "schema", "skills", "mcp");
        if (root["schema"]?.GetValue<int>() != 1)
        {
            throw new ArgumentException("unknown_schema");
        }
        foreach (var kind in new[] { "mcp", "skills" })
        {
            if (root[kind] is not JsonArray { Count: <= 96 } rows)
            {
                throw new ArgumentException("missing_or_oversized_list");
            }
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows)
            {
                var item = row?.AsObject() ?? throw new ArgumentException();
                var name = Text(item, "name");
                if (!ValidName(name) || !names.Add(name) || item["targets"] is not JsonArray { Count: > 0 } targets)
                {
                    throw new ArgumentException("invalid_name_or_targets");
                }
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var target in targets)
                {
                    var engine = EngineDefinition.Resolve(target?.GetValue<string>() ?? "");
                    if (!seen.Add(engine.Id) || (kind == "mcp" ? engine.Mcp is null : engine.Skills is null))
                    {
                        throw new ArgumentException("unsupported_or_duplicate_target");
                    }
                    if (kind == "mcp")
                    {
                        engine.Mcp!.Validate(item);
                        if (!result.Servers.TryGetValue(engine.Id, out var services))
                        {
                            services = new(StringComparer.Ordinal);
                            result.Servers.Add(engine.Id, services);
                        }
                        services.Add(name, item);
                    }
                    else
                    {
                        result.AddSkill(item, engine, name, read);
                    }
                }
            }
        }
        return result;
    }

    /// <summary>
    /// 限定技能的相对文件为入口和显式声明的辅助文本, 拒绝越级路径
    /// </summary>
    /// <param name="path">相对技能根目录的文件名</param>
    /// <returns>可纳入托管的文件为真</returns>
    internal static bool AllowedAsset(string path)
    {
        var parts = path.Split('/');
        return parts.Length is >= 2 and <= 6 && parts[0] is "scripts" or "references" or "assets" &&
            parts.Skip(1).All(part => part.Length is > 0 and <= 100 && char.IsAsciiLetterOrDigit(part[0]) &&
                part.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')) &&
            Path.GetExtension(path) is ".md" or ".txt" or ".json" or ".yaml" or ".yml" or ".py" or ".sh" or ".js" or ".mjs" or ".ts";
    }

    /// <summary>
    /// 读取技能入口及可选的平台专属版本, 使用受限的相对源路径
    /// </summary>
    /// <param name="item">技能声明</param>
    /// <param name="engine">平台适配器</param>
    /// <param name="name">技能短名</param>
    /// <param name="read">限定来源的文本读取器</param>
    private void AddSkill(JsonObject item, EngineDefinition engine, string name, Func<string, string> read)
    {
        CheckKeys(item, "name", "source", "targets", "variants", "files");
        if (engine.Id == "opencode" && (name.Length > 64 || name.EndsWith('-') || name.Contains("--", StringComparison.Ordinal) ||
            name.Any(c => !char.IsAsciiLetterLower(c) && !char.IsAsciiDigit(c) && c != '-')))
        {
            throw new ArgumentException("invalid_opencode_skill_name");
        }
        var relative = Text(item, "source");
        if (item["variants"] is JsonObject variants)
        {
            CheckKeys(variants, item["targets"]!.AsArray().Select(t => t!.GetValue<string>()).ToArray());
            if (variants.ContainsKey(engine.Id))
            {
                relative = Text(variants, engine.Id);
            }
        }
        else if (item.ContainsKey("variants"))
        {
            throw new ArgumentException("invalid_variants");
        }
        if (relative.Split('/').Any(part => part is "" or "." or "..") || !relative.EndsWith(".md", StringComparison.Ordinal))
        {
            throw new ArgumentException("invalid_skill_source");
        }
        var body = read(relative);
        var lines = body.ReplaceLineEndings("\n").Split('\n');
        var end = Array.IndexOf(lines, "---", 1);
        if (body.Length > 65536 || lines[0] != "---" || end < 3 || string.IsNullOrWhiteSpace(string.Join("\n", lines.Skip(end + 1))))
        {
            throw new ArgumentException("invalid_skill_document");
        }
        var meta = lines[1..end];
        if (meta.SingleOrDefault(x => x.StartsWith("name:", StringComparison.Ordinal))?[5..].Trim().Trim('"', '\'') != name ||
            string.IsNullOrWhiteSpace(meta.SingleOrDefault(x => x.StartsWith("description:", StringComparison.Ordinal))?[12..].Trim()))
        {
            throw new ArgumentException("invalid_skill_metadata");
        }
        var prefix = $"{engine.Skills}/{name}/";
        Skills.Add(prefix + "SKILL.md", body);
        if (item.ContainsKey("files") && item["files"] is not JsonArray { Count: <= 32 })
        {
            throw new ArgumentException("invalid_skill_files");
        }
        foreach (var file in item["files"]?.AsArray() ?? [])
        {
            var asset = file?.GetValue<string>() ?? "";
            if (!AllowedAsset(asset))
            {
                throw new ArgumentException("invalid_skill_asset");
            }
            var text = read(Path.Combine(Path.GetDirectoryName(relative)!, asset));
            if (text.Length > 262144 || text.Contains('\0') || text.Contains("PRIVATE KEY-----", StringComparison.Ordinal) ||
                !Skills.TryAdd(prefix + asset, text))
            {
                throw new ArgumentException("invalid_skill_asset");
            }
            if (Skills.Count > 512 || Skills.Values.Sum(v => v.Length) > 8 * 1024 * 1024)
            {
                throw new ArgumentException("profile_too_large");
            }
        }
    }
}
