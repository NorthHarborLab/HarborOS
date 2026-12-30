using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Harbor.Kernel.Contracts;

namespace Harbor.Kernel.SystemTools;

/// <summary>
/// 以零反射 Native AOT 方式解析 agy 与 codex CLI 的目录, 额度, 技能与扩展输出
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
    /// 解析 agy usage --json 输出为配额窗口列表
    /// </summary>
    /// <param name="rawOutput">命令标准输出文本</param>
    /// <returns>配额窗口数组</returns>
    internal static AiCliQuotaWindowDto[] ParseAgyUsage(string rawOutput)
    {
        var jsonText = ExtractLastJsonObject(rawOutput);
        if (jsonText is null)
        {
            return [];
        }

        var quotas = new List<AiCliQuotaWindowDto>();
        try
        {
            using var doc = JsonDocument.Parse(jsonText);
            var root = doc.RootElement;
            var groups = root.GetField("command").GetField("data").GetItems("groups");
            foreach (var group in groups)
            {
                var groupName = group.GetString("name") ?? "Quota";
                foreach (var bucket in group.GetItems("buckets"))
                {
                    var bucketName = bucket.GetString("name") ?? bucket.GetString("window") ?? "Limit";
                    var fractionEl = bucket.GetField("remaining_fraction");
                    if (fractionEl.ValueKind != JsonValueKind.Number || !fractionEl.TryGetDouble(out var fraction))
                    {
                        continue;
                    }

                    var remaining = (int)Math.Clamp(Math.Round(fraction * 100.0), 0.0, 100.0);
                    var resetRaw = bucket.GetString("reset_time");
                    string? resetIso = null;
                    if (!string.IsNullOrWhiteSpace(resetRaw) &&
                        DateTimeOffset.TryParse(resetRaw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var resetDto))
                    {
                        resetIso = resetDto.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
                    }

                    quotas.Add(new AiCliQuotaWindowDto($"{groupName} · {bucketName}", remaining, resetIso));
                }
            }
        }
        catch (JsonException)
        {
            return [];
        }

        return quotas.ToArray();
    }

    /// <summary>
    /// 解析 agy ACP session/new 返回的模型, 模式与思考强度
    /// </summary>
    /// <param name="session">session/new 响应结果对象</param>
    /// <returns>模型, 模式列表与默认强度</returns>
    internal static (AiCliModelOptionDto[] Models, string[] Modes) ParseAgySession(JsonElement session)
    {
        var efforts = new List<string>();
        string? defaultEffort = null;
        var modes = new List<string>();
        var models = new List<AiCliModelOptionDto>();
        var seenModels = new HashSet<string>(StringComparer.Ordinal);

        foreach (var opt in session.GetItems("configOptions"))
        {
            var id = opt.GetString("id");
            var current = opt.GetString("currentValue");
            if (id == "thought_level")
            {
                defaultEffort = current;
                foreach (var choice in opt.GetItems("options"))
                {
                    var val = choice.GetString("value");
                    if (!string.IsNullOrWhiteSpace(val) && !efforts.Contains(val, StringComparer.Ordinal))
                    {
                        efforts.Add(val);
                    }
                }
            }
            else if (id == "mode")
            {
                foreach (var choice in opt.GetItems("options"))
                {
                    var val = choice.GetString("value");
                    if (!string.IsNullOrWhiteSpace(val) && !modes.Contains(val, StringComparer.Ordinal))
                    {
                        modes.Add(val);
                    }
                }
            }
        }

        var finalEfforts = efforts.Count > 0 ? efforts.ToArray() : new[] { "low", "medium", "high" };
        var finalDefaultEffort = !string.IsNullOrWhiteSpace(defaultEffort) ? defaultEffort : "medium";

        foreach (var opt in session.GetItems("configOptions"))
        {
            if (opt.GetString("id") != "model")
            {
                continue;
            }

            var current = opt.GetString("currentValue");
            foreach (var choice in opt.GetItems("options"))
            {
                var modelId = choice.GetString("value");
                if (string.IsNullOrWhiteSpace(modelId) || !seenModels.Add(modelId))
                {
                    continue;
                }

                var displayName = choice.GetString("name") ?? modelId;
                var desc = choice.GetString("description");
                models.Add(new AiCliModelOptionDto(
                    modelId,
                    displayName,
                    desc,
                    modelId == current,
                    finalEfforts,
                    finalDefaultEffort,
                    ["text", "image"],
                    []));
            }
        }

        var modelsNode = session.GetField("models");
        var currentModelId = modelsNode.GetString("currentModelId");
        foreach (var avail in modelsNode.GetItems("availableModels"))
        {
            var modelId = avail.GetString("modelId") ?? avail.GetString("id");
            if (string.IsNullOrWhiteSpace(modelId) || !seenModels.Add(modelId))
            {
                continue;
            }

            var displayName = avail.GetString("name") ?? modelId;
            var desc = avail.GetString("description");
            models.Add(new AiCliModelOptionDto(
                modelId,
                displayName,
                desc,
                modelId == currentModelId,
                finalEfforts,
                finalDefaultEffort,
                ["text", "image"],
                []));
        }

        if (models.Count > 0 && !models.Any(m => m.IsDefault))
        {
            models[0] = models[0] with { IsDefault = true };
        }

        var modesNode = session.GetField("modes");
        foreach (var availMode in modesNode.GetItems("availableModes"))
        {
            var modeId = availMode.GetString("id") ?? availMode.GetString("value");
            if (!string.IsNullOrWhiteSpace(modeId) && !modes.Contains(modeId, StringComparer.Ordinal))
            {
                modes.Add(modeId);
            }
        }

        if (modes.Count == 0)
        {
            modes.AddRange(["plan", "accept-edits", "auto", "default"]);
        }

        return (models.ToArray(), modes.ToArray());
    }

    /// <summary>
    /// 解析 Codex model/list 单页响应
    /// </summary>
    /// <param name="page">model/list 响应结果对象</param>
    /// <returns>模型选项列表</returns>
    internal static List<AiCliModelOptionDto> ParseCodexModels(JsonElement page)
    {
        var list = new List<AiCliModelOptionDto>();
        foreach (var item in page.GetItems("data"))
        {
            var hidden = item.GetField("hidden");
            if (hidden.ValueKind == JsonValueKind.True)
            {
                continue;
            }

            var id = item.GetString("id") ?? item.GetString("model");
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            var displayName = item.GetString("displayName") ?? id;
            var desc = item.GetString("description");
            var isDefault = item.GetField("isDefault").ValueKind == JsonValueKind.True;
            var defaultEffort = item.GetString("defaultReasoningEffort");
            var efforts = new List<string>();
            foreach (var eff in item.GetItems("supportedReasoningEfforts"))
            {
                var effName = eff.GetString("reasoningEffort") ?? (eff.ValueKind == JsonValueKind.String ? eff.GetString() : null);
                if (!string.IsNullOrWhiteSpace(effName) && !efforts.Contains(effName, StringComparer.Ordinal))
                {
                    efforts.Add(effName);
                }
            }

            var modalities = new List<string>();
            foreach (var mod in item.GetItems("inputModalities"))
            {
                if (mod.ValueKind == JsonValueKind.String)
                {
                    var text = mod.GetString();
                    if (!string.IsNullOrWhiteSpace(text) && !modalities.Contains(text, StringComparer.Ordinal))
                    {
                        modalities.Add(text);
                    }
                }
            }

            if (modalities.Count == 0)
            {
                modalities.Add("text");
            }

            var tiers = new List<string>();
            foreach (var tier in item.GetItems("serviceTiers"))
            {
                var tierName = tier.ValueKind == JsonValueKind.String ? tier.GetString() : tier.GetString("id");
                if (!string.IsNullOrWhiteSpace(tierName) && !tiers.Contains(tierName, StringComparer.Ordinal))
                {
                    tiers.Add(tierName);
                }
            }

            list.Add(new AiCliModelOptionDto(
                id,
                displayName,
                desc,
                isDefault,
                efforts.ToArray(),
                defaultEffort ?? (efforts.Contains("medium", StringComparer.Ordinal) ? "medium" : efforts.FirstOrDefault()),
                modalities.ToArray(),
                tiers.ToArray()));
        }

        return list;
    }

    /// <summary>
    /// 解析 Codex account/rateLimits/read 响应为配额窗口数组
    /// </summary>
    /// <param name="result">rateLimits/read 响应结果</param>
    /// <returns>配额窗口数组</returns>
    internal static AiCliQuotaWindowDto[] ParseCodexRateLimits(JsonElement result)
    {
        var quotas = new List<AiCliQuotaWindowDto>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void CollectBucket(string limitLabel, JsonElement bucket)
        {
            foreach (var key in new[] { "primary", "secondary" })
            {
                var window = bucket.GetField(key);
                if (window.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var usedEl = window.GetField("usedPercent");
                if (usedEl.ValueKind != JsonValueKind.Number || !usedEl.TryGetDouble(out var usedPercent))
                {
                    continue;
                }

                var mins = 0;
                var minsEl = window.GetField("windowDurationMins");
                if (minsEl.ValueKind == JsonValueKind.Number)
                {
                    _ = minsEl.TryGetInt32(out mins);
                }

                var windowLabel = mins switch
                {
                    >= 1440 when mins % 1440 == 0 => $"{mins / 1440}d",
                    >= 60 when mins % 60 == 0 => $"{mins / 60}h",
                    > 0 => $"{mins}m",
                    _ => key,
                };

                var label = $"{limitLabel} · {windowLabel}";
                if (!seen.Add(label))
                {
                    continue;
                }

                string? resetsAt = null;
                var resetEl = window.GetField("resetsAt");
                if (resetEl.ValueKind == JsonValueKind.Number && resetEl.TryGetInt64(out var resetUnix) && resetUnix > 0)
                {
                    resetsAt = DateTimeOffset.FromUnixTimeSeconds(resetUnix).ToString("O", CultureInfo.InvariantCulture);
                }

                var remaining = (int)Math.Clamp(Math.Round(100.0 - usedPercent), 0.0, 100.0);
                quotas.Add(new AiCliQuotaWindowDto(label, remaining, resetsAt));
            }
        }

        var byId = result.GetField("rateLimitsByLimitId");
        if (byId.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in byId.EnumerateObject())
            {
                var name = prop.Value.GetString("limitName") ?? prop.Value.GetString("limitId") ?? prop.Name;
                CollectBucket(name, prop.Value);
            }
        }

        var primaryLimit = result.GetField("rateLimits");
        if (primaryLimit.ValueKind == JsonValueKind.Object)
        {
            var name = primaryLimit.GetString("limitName") ?? primaryLimit.GetString("limitId") ?? "codex";
            CollectBucket(name, primaryLimit);
        }

        return quotas.ToArray();
    }

    /// <summary>
    /// 解析 Codex account/read 返回的登录要求与账号订阅标签
    /// </summary>
    /// <param name="result">account/read 响应节点</param>
    /// <returns>是否需要登录及账号类型标签</returns>
    internal static (bool LoginRequired, string? AccountType) ParseCodexAccount(JsonElement result)
    {
        var account = result.GetField("account");
        var requiresAuth = result.GetField("requiresOpenaiAuth").ValueKind == JsonValueKind.True;
        if (account.ValueKind != JsonValueKind.Object)
        {
            return (requiresAuth, null);
        }

        var type = account.GetString("type");
        var plan = account.GetString("planType");
        if (!string.IsNullOrWhiteSpace(type) && !string.IsNullOrWhiteSpace(plan))
        {
            return (false, $"{type}:{plan}");
        }

        return (false, type ?? plan);
    }

    /// <summary>
    /// 解析 Codex skills/list 返回为命令列表
    /// </summary>
    /// <param name="result">skills/list 响应节点</param>
    /// <returns>命令数组</returns>
    internal static AiCliCommandDto[] ParseCodexSkills(JsonElement result)
    {
        var list = new List<AiCliCommandDto>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in result.GetItems("data"))
        {
            foreach (var skill in entry.GetItems("skills"))
            {
                var name = skill.GetString("name");
                if (string.IsNullOrWhiteSpace(name) || !seen.Add(name))
                {
                    continue;
                }

                var desc = skill.GetString("shortDescription") ?? skill.GetString("description") ?? name;
                var scope = skill.GetString("scope") ?? "user";
                list.Add(new AiCliCommandDto(name, desc, null, scope));
            }
        }

        return list.ToArray();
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
    /// 解析 Codex plugin/installed 或 plugin/list JSON-RPC 响应
    /// </summary>
    /// <param name="result">RPC 响应结果节点</param>
    /// <returns>插件扩展条目数组</returns>
    internal static AiCliExtensionItemDto[] ParseCodexPlugins(JsonElement result)
    {
        var items = new List<AiCliExtensionItemDto>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void AppendPlugin(JsonElement plugin)
        {
            var id = plugin.GetString("id") ?? plugin.GetString("name");
            if (string.IsNullOrWhiteSpace(id) || !seen.Add(id))
            {
                return;
            }

            var enabled = plugin.GetField("enabled").ValueKind != JsonValueKind.False;
            items.Add(new AiCliExtensionItemDto(id, "plugin", enabled, Manageable: true));
        }

        foreach (var plugin in result.GetItems("plugins"))
        {
            AppendPlugin(plugin);
        }

        foreach (var marketplace in result.GetItems("marketplaces"))
        {
            foreach (var plugin in marketplace.GetItems("plugins"))
            {
                AppendPlugin(plugin);
            }
        }

        foreach (var item in result.GetItems("data"))
        {
            AppendPlugin(item);
        }

        return items.ToArray();
    }

    /// <summary>
    /// 解析 Codex hooks/list JSON-RPC 响应
    /// </summary>
    /// <param name="result">RPC 响应结果节点</param>
    /// <returns>钩子条目数组</returns>
    internal static AiCliExtensionItemDto[] ParseCodexHooks(JsonElement result)
    {
        var items = new List<AiCliExtensionItemDto>();
        var order = 0;
        var entries = result.GetItems("hooks").Concat(result.GetItems("data"));
        foreach (var entry in entries)
        {
            var name = entry.GetString("name") ?? entry.GetString("key") ?? entry.GetString("eventName");
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var eventName = entry.GetString("eventName") ?? entry.GetString("event") ?? name;
            var enabled = entry.GetField("enabled").ValueKind != JsonValueKind.False;
            var trusted = entry.GetString("trustStatus") ?? "unknown";
            var source = entry.GetString("source") ?? "user";
            var hook = new AiCliHookInfoDto(eventName, "command", source, trusted, false, order++);
            items.Add(new AiCliExtensionItemDto(name, "hook", enabled, Manageable: false, Hook: hook));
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
    /// 从可能含有非 JSON 前缀日志的文本中截取最后一个完整 JSON 对象文本
    /// </summary>
    /// <param name="raw">原始输出文本</param>
    /// <returns>JSON 对象字符串或 null</returns>
    internal static string? ExtractLastJsonObject(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var end = raw.LastIndexOf('}');
        while (end >= 0)
        {
            var depth = 0;
            var inString = false;
            var start = -1;
            for (var i = end; i >= 0; i--)
            {
                var ch = raw[i];
                if (ch == '"')
                {
                    var backslashes = 0;
                    for (var j = i - 1; j >= 0 && raw[j] == '\\'; j--)
                    {
                        backslashes++;
                    }

                    if ((backslashes & 1) == 0)
                    {
                        inString = !inString;
                    }

                    continue;
                }

                if (inString)
                {
                    continue;
                }

                if (ch == '}')
                {
                    depth++;
                }
                else if (ch == '{')
                {
                    depth--;
                    if (depth == 0)
                    {
                        start = i;
                        break;
                    }
                }
            }

            if (start >= 0)
            {
                var candidate = raw[start..(end + 1)];
                try
                {
                    using var doc = JsonDocument.Parse(candidate);
                    if (doc.RootElement.ValueKind == JsonValueKind.Object)
                    {
                        return candidate;
                    }
                }
                catch (JsonException)
                {
                }
            }

            end = end > 0 ? raw.LastIndexOf('}', end - 1) : -1;
        }

        return null;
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
