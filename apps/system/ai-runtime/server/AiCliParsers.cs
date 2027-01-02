using System.Globalization;
using System.Text.Json;
using MistyBerry.AppSdk;

namespace MistyBerry.AiRuntime;

/// <summary>
/// 解析引擎模型, 命令, 配额与扩展的协议数据
/// </summary>
internal static class AiCliParsers
{
    /// <summary>
    /// 解析 agy usage --json 输出为配额窗口列表
    /// </summary>
    /// <param name="rawOutput">命令标准输出文本</param>
    /// <returns>配额窗口数组</returns>
    internal static MistyBerrySdkAiCliQuotaWindow[] ParseAgyUsage(string rawOutput)
    {
        var jsonText = ExtractLastJsonObject(rawOutput);
        if (jsonText is null)
        {
            return [];
        }

        var quotas = new List<MistyBerrySdkAiCliQuotaWindow>();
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

                    quotas.Add(new MistyBerrySdkAiCliQuotaWindow($"{groupName} · {bucketName}", remaining, resetIso));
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
    /// 同时支持标准选择项和平铺一级分组的选择项, 不改写值
    /// </summary>
    /// <param name="option">会话配置选项</param>
    /// <returns>当前代理声明的所有可选值</returns>
    internal static IEnumerable<JsonElement> AcpChoices(JsonElement option) =>
        option.GetItems("options").SelectMany(item =>
            item.GetField("options").ValueKind == JsonValueKind.Array ? item.GetItems("options") : [item]);

    /// <summary>
    /// 解析 ACP 会话的分组模型和原生模式, 保留厂商不透明标识及推理强度
    /// </summary>
    /// <param name="session">session/new 响应结果对象</param>
    /// <returns>模型, 模式列表与默认强度</returns>
    internal static (MistyBerrySdkAiCliModelOption[] Models, string[] Modes) ParseAcpSession(JsonElement session)
    {
        var efforts = new List<string>();
        string? defaultEffort = null;
        var modes = new List<string>();
        var models = new List<MistyBerrySdkAiCliModelOption>();
        var seenModels = new HashSet<string>(StringComparer.Ordinal);

        foreach (var opt in session.GetItems("configOptions"))
        {
            var id = opt.GetString("category") ?? opt.GetString("id");
            var current = opt.GetString("currentValue");
            if (id == "thought_level")
            {
                defaultEffort = current;
                foreach (var choice in AcpChoices(opt))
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
                foreach (var choice in AcpChoices(opt))
                {
                    var val = choice.GetString("value");
                    if (!string.IsNullOrWhiteSpace(val) && !modes.Contains(val, StringComparer.Ordinal))
                    {
                        modes.Add(val);
                    }
                }
            }
        }

        var finalEfforts = efforts.ToArray();
        var finalDefaultEffort = defaultEffort;

        foreach (var opt in session.GetItems("configOptions"))
        {
            if ((opt.GetString("category") ?? opt.GetString("id")) != "model")
            {
                continue;
            }

            var current = opt.GetString("currentValue");
            foreach (var choice in AcpChoices(opt))
            {
                var modelId = choice.GetString("value");
                if (string.IsNullOrWhiteSpace(modelId) || !seenModels.Add(modelId))
                {
                    continue;
                }

                var displayName = choice.GetString("name") ?? modelId;
                var desc = choice.GetString("description");
                models.Add(new MistyBerrySdkAiCliModelOption(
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
            models.Add(new MistyBerrySdkAiCliModelOption(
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

        return (models.ToArray(), modes.ToArray());
    }

    /// <summary>
    /// 解析 Codex model/list 单页响应
    /// </summary>
    /// <param name="page">model/list 响应结果对象</param>
    /// <returns>模型选项列表</returns>
    internal static List<MistyBerrySdkAiCliModelOption> ParseCodexModels(JsonElement page)
    {
        var list = new List<MistyBerrySdkAiCliModelOption>();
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

            list.Add(new MistyBerrySdkAiCliModelOption(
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
    internal static MistyBerrySdkAiCliQuotaWindow[] ParseCodexRateLimits(JsonElement result)
    {
        var quotas = new List<MistyBerrySdkAiCliQuotaWindow>();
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
                quotas.Add(new MistyBerrySdkAiCliQuotaWindow(label, remaining, resetsAt));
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
    internal static MistyBerrySdkAiCliCommand[] ParseCodexSkills(JsonElement result)
    {
        var list = new List<MistyBerrySdkAiCliCommand>();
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
                list.Add(new MistyBerrySdkAiCliCommand(name, desc, null, scope));
            }
        }

        return list.ToArray();
    }

    /// <summary>
    /// 解析 Codex plugin/installed 或 plugin/list JSON-RPC 响应
    /// </summary>
    /// <param name="result">RPC 响应结果节点</param>
    /// <returns>插件扩展条目数组</returns>
    internal static MistyBerrySdkAiCliExtensionItem[] ParseCodexPlugins(JsonElement result)
    {
        var items = new List<MistyBerrySdkAiCliExtensionItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void AppendPlugin(JsonElement plugin)
        {
            var id = plugin.GetString("id") ?? plugin.GetString("name");
            if (string.IsNullOrWhiteSpace(id) || !seen.Add(id))
            {
                return;
            }

            var enabled = plugin.GetField("enabled").ValueKind != JsonValueKind.False;
            items.Add(new MistyBerrySdkAiCliExtensionItem(id, "plugin", enabled, Manageable: true));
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
    internal static MistyBerrySdkAiCliExtensionItem[] ParseCodexHooks(JsonElement result)
    {
        var items = new List<MistyBerrySdkAiCliExtensionItem>();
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
            var hook = new MistyBerrySdkAiCliHookInfo(eventName, "command", source, trusted, false, order++);
            items.Add(new MistyBerrySdkAiCliExtensionItem(name, "hook", enabled, Manageable: false, Hook: hook));
        }

        return items.ToArray();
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
}
