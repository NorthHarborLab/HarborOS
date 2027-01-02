using System.Text.Json;
using System.Text.RegularExpressions;
using MistyBerry.Kernel.Contracts;

namespace MistyBerry.Kernel.SystemTools;

/// <summary>
/// 在宿主侧过滤本地技能, 钩子和可能包含密钥的工具配置
/// </summary>
internal static class AiCliParsers
{
    /// <summary>
    /// 限制单个 hooks.json 文件的最大读取字节数
    /// </summary>
    private const int HookFileLimitBytes = 64 * 1024;

    /// <summary>
    /// 限制单个 SKILL.md 文件读取前部字节数
    /// </summary>
    private const int SkillHeaderLimitBytes = 8 * 1024;

    /// <summary>
    /// 安全提取 JSON 对象的字符串属性
    /// </summary>
    /// <param name="element">源 JSON 元素</param>
    /// <param name="propertyName">属性名</param>
    /// <returns>字符串值或 null</returns>
    internal static string? GetString(this JsonElement element, string propertyName)
    {
        if (element.ValueKind == JsonValueKind.Object &&
            element.TryGetProperty(propertyName, out var prop) &&
            prop.ValueKind == JsonValueKind.String)
        {
            return prop.GetString();
        }

        return null;
    }

    /// <summary>
    /// 安全提取 JSON 对象的子属性元素
    /// </summary>
    /// <param name="element">源 JSON 元素</param>
    /// <param name="propertyName">属性名</param>
    /// <returns>子元素或 Undefined</returns>
    internal static JsonElement GetField(this JsonElement element, string propertyName)
    {
        if (element.ValueKind == JsonValueKind.Object &&
            element.TryGetProperty(propertyName, out var prop))
        {
            return prop;
        }

        return default;
    }

    /// <summary>
    /// 安全提取 JSON 对象的数组子元素枚举
    /// </summary>
    /// <param name="element">源 JSON 元素</param>
    /// <param name="propertyName">属性名</param>
    /// <returns>数组元素列表</returns>
    internal static IEnumerable<JsonElement> GetItems(this JsonElement element, string propertyName)
    {
        var field = element.GetField(propertyName);
        if (field.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in field.EnumerateArray())
            {
                yield return item;
            }
        }
    }

    /// <summary>
    /// 扫描本地 Antigravity 技能目录并提取 SKILL.md 元数据
    /// </summary>
    /// <param name="homeDirectory">Linux 用户主目录</param>
    /// <param name="workingDirectory">可选工作区目录</param>
    /// <returns>技能命令列表</returns>
    internal static AiCliCommandDto[] ScanAgySkills(string? homeDirectory, string? workingDirectory)
    {
        var list = new List<AiCliCommandDto>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var roots = new List<(string Dir, string Scope)>();
        if (!string.IsNullOrWhiteSpace(homeDirectory))
        {
            roots.Add((Path.Combine(homeDirectory, ".gemini", "config", "skills"), "user"));
            roots.Add((Path.Combine(homeDirectory, ".agents", "skills"), "user"));
            roots.Add((Path.Combine(homeDirectory, ".gemini", "antigravity-cli", "skills"), "user"));
            roots.Add((Path.Combine(homeDirectory, ".gemini", "skills"), "user"));
            roots.Add((Path.Combine(homeDirectory, ".gemini", "antigravity", "skills"), "user"));
            var pluginsDir = Path.Combine(homeDirectory, ".gemini", "config", "plugins");
            if (Directory.Exists(pluginsDir))
            {
                try
                {
                    foreach (var pluginDir in Directory.EnumerateDirectories(pluginsDir))
                    {
                        roots.Add((Path.Combine(pluginDir, "skills"), "user"));
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(workingDirectory))
        {
            roots.Add((Path.Combine(workingDirectory, ".agents", "skills"), "workspace"));
        }

        foreach (var (dir, scope) in roots)
        {
            if (!Directory.Exists(dir))
            {
                continue;
            }

            try
            {
                foreach (var skillDir in Directory.EnumerateDirectories(dir))
                {
                    var skillFile = Path.Combine(skillDir, "SKILL.md");
                    if (!File.Exists(skillFile))
                    {
                        continue;
                    }

                    var (name, desc) = ReadSkillFrontmatter(skillFile, Path.GetFileName(skillDir));
                    if (!seen.Add(name))
                    {
                        continue;
                    }

                    list.Add(new AiCliCommandDto(name, desc, null, scope));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        return list.ToArray();
    }

    /// <summary>
    /// 解析 agy mcp list 文本输出
    /// </summary>
    /// <param name="rawOutput">命令输出文本</param>
    /// <returns>MCP 扩展条目数组</returns>
    internal static AiCliExtensionItemDto[] ParseAgyMcpList(string rawOutput)
    {
        if (string.IsNullOrWhiteSpace(rawOutput) ||
            rawOutput.Contains("No MCP servers", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        var items = new List<AiCliExtensionItemDto>();
        foreach (var rawLine in rawOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 ||
                line.StartsWith("NAME", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("---", StringComparison.Ordinal))
            {
                continue;
            }

            var cols = Regex.Split(line, @"\s{2,}");
            if (cols.Length < 2)
            {
                continue;
            }

            var name = cols[0].Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var transport = cols[1].Trim().ToLowerInvariant();
            if (transport is not ("stdio" or "http" or "sse" or "streamable_http"))
            {
                transport = "stdio";
            }

            var enabled = cols.Length < 3 ||
                !cols[2].Contains("disabled", StringComparison.OrdinalIgnoreCase);
            items.Add(new AiCliExtensionItemDto(name, transport, enabled, Manageable: true));
        }

        return items.ToArray();
    }

    /// <summary>
    /// 解析 agy plugin list --json 输出
    /// </summary>
    /// <param name="rawOutput">命令 JSON 输出</param>
    /// <returns>插件条目数组</returns>
    internal static AiCliExtensionItemDto[] ParseAgyPluginsJson(string rawOutput)
    {
        var jsonText = ExtractJsonArray(rawOutput);
        if (jsonText is null)
        {
            return [];
        }

        var items = new List<AiCliExtensionItemDto>();
        try
        {
            using var doc = JsonDocument.Parse(jsonText);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var name = item.GetString("name");
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                var enabled = item.GetField("enabled").ValueKind != JsonValueKind.False;
                items.Add(new AiCliExtensionItemDto(name, "plugin", enabled, Manageable: true));
            }
        }
        catch (JsonException)
        {
            return [];
        }

        return items.ToArray();
    }

    /// <summary>
    /// 扫描 Antigravity 本地与工作区 hooks.json 文件并返回脱敏钩子清单
    /// </summary>
    /// <param name="homeDirectory">Linux 用户主目录</param>
    /// <param name="workingDirectory">可选工作区目录</param>
    /// <returns>钩子条目数组</returns>
    internal static AiCliExtensionItemDto[] ScanAgyHooks(string? homeDirectory, string? workingDirectory)
    {
        var items = new List<AiCliExtensionItemDto>();
        var files = new List<(string FilePath, string Source)>();
        if (!string.IsNullOrWhiteSpace(homeDirectory))
        {
            files.Add((Path.Combine(homeDirectory, ".gemini", "antigravity", "hooks", "hooks.json"), "user"));
            files.Add((Path.Combine(homeDirectory, ".gemini", "config", "hooks.json"), "user"));
        }

        if (!string.IsNullOrWhiteSpace(workingDirectory))
        {
            files.Add((Path.Combine(workingDirectory, ".gemini", "hooks.json"), "workspace"));
        }

        var order = 0;
        foreach (var (filePath, source) in files)
        {
            if (!File.Exists(filePath))
            {
                continue;
            }

            try
            {
                var info = new FileInfo(filePath);
                if (info.Length <= 0 || info.Length > HookFileLimitBytes)
                {
                    continue;
                }

                using var doc = JsonDocument.Parse(File.ReadAllText(filePath));
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                foreach (var group in doc.RootElement.EnumerateObject())
                {
                    if (group.Value.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var enabled = group.Value.GetField("enabled").ValueKind != JsonValueKind.False;
                    foreach (var trigger in group.Value.EnumerateObject())
                    {
                        if (trigger.Name == "enabled" || trigger.Value.ValueKind != JsonValueKind.Array)
                        {
                            continue;
                        }

                        var hook = new AiCliHookInfoDto(trigger.Name, "command", source, "user", false, order++);
                        items.Add(new AiCliExtensionItemDto($"{group.Name}:{trigger.Name}", "hook", enabled, Manageable: false, Hook: hook));
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
            }
        }

        return items.ToArray();
    }

    /// <summary>
    /// 解析 codex mcp list --json 输出
    /// </summary>
    /// <param name="rawOutput">命令 JSON 输出</param>
    /// <returns>MCP 扩展条目数组</returns>
    internal static AiCliExtensionItemDto[] ParseCodexMcpJson(string rawOutput)
    {
        var jsonText = ExtractJsonArray(rawOutput);
        if (jsonText is null)
        {
            return [];
        }

        var items = new List<AiCliExtensionItemDto>();
        try
        {
            using var doc = JsonDocument.Parse(jsonText);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            foreach (var entry in doc.RootElement.EnumerateArray())
            {
                var name = entry.GetString("name");
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                var enabled = entry.GetField("enabled").ValueKind != JsonValueKind.False;
                var transportNode = entry.GetField("transport");
                var transport = transportNode.ValueKind == JsonValueKind.Object
                    ? transportNode.GetString("type") ?? "stdio"
                    : transportNode.ValueKind == JsonValueKind.String
                        ? transportNode.GetString() ?? "stdio"
                        : "stdio";
                items.Add(new AiCliExtensionItemDto(name, transport, enabled, Manageable: true));
            }
        }
        catch (JsonException)
        {
            return [];
        }

        return items.ToArray();
    }

    /// <summary>
    /// 读取 SKILL.md 头部 YAML frontmatter 中的 name 与 description
    /// </summary>
    /// <param name="filePath">SKILL.md 路径</param>
    /// <param name="fallbackName">默认名称</param>
    /// <returns>名称和描述元组</returns>
    private static (string Name, string Description) ReadSkillFrontmatter(string filePath, string fallbackName)
    {
        var name = fallbackName;
        var desc = fallbackName;
        using var fs = File.OpenRead(filePath);
        var buf = new byte[Math.Min(fs.Length, SkillHeaderLimitBytes)];
        var read = fs.Read(buf, 0, buf.Length);
        var text = System.Text.Encoding.UTF8.GetString(buf, 0, read);
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line == "---" && (name != fallbackName || desc != fallbackName))
            {
                break;
            }

            if (line.StartsWith("name:", StringComparison.OrdinalIgnoreCase))
            {
                var value = line[5..].Trim().Trim('"', '\'');
                if (!string.IsNullOrWhiteSpace(value))
                {
                    name = value;
                }
            }
            else if (line.StartsWith("description:", StringComparison.OrdinalIgnoreCase))
            {
                var value = line[12..].Trim().Trim('"', '\'');
                if (!string.IsNullOrWhiteSpace(value))
                {
                    desc = value.Length > 200 ? value[..200] : value;
                }
            }
        }

        return (name, desc);
    }

    /// <summary>
    /// 从可能含有非 JSON 前缀日志的文本中截取 JSON 数组文本
    /// </summary>
    /// <param name="raw">原始输出文本</param>
    /// <returns>JSON 数组字符串或 null</returns>
    private static string? ExtractJsonArray(string raw)
    {
        var start = raw.IndexOf('[');
        var end = raw.LastIndexOf(']');
        if (start < 0 || end <= start)
        {
            return null;
        }

        return raw[start..(end + 1)];
    }
}
