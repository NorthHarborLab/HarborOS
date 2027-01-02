using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace MistyBerry.Ladder.Server;

/// <summary>
/// 提供零反射的节点分享链接解析, 规则集文本校验与离线分流评估逻辑
/// </summary>
internal static class LadderLogic
{
    /// <summary>
    /// 从有界分享文本或 Base64 订阅中提取节点, 错误报告不回显可能包含凭据的原始行
    /// </summary>
    /// <param name="rawText">原始文本</param>
    /// <param name="subscriptionId">归属订阅标识</param>
    /// <returns>成功解析的节点集合与跳过条目</returns>
    public static (LadderNodeDto[] Imported, LadderSkippedNodeDto[] Skipped) ParseNodes(string rawText, string subscriptionId)
    {
        var text = rawText.Trim();
        if (!text.Contains("://", StringComparison.Ordinal))
        {
            try
            {
                var padded = text.Replace('-', '+').Replace('_', '/');
                while (padded.Length % 4 != 0)
                {
                    padded += "=";
                }

                text = Encoding.UTF8.GetString(Convert.FromBase64String(padded));
            }
            catch (FormatException)
            {
            }
        }

        var imported = new List<LadderNodeDto>();
        var skipped = new List<LadderSkippedNodeDto>();
        if (text.AsSpan().Count('\n') > 4096)
        {
            throw new ArgumentException("订阅行数超过限制");
        }

        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.StartsWith('#'))
            {
                continue;
            }

            if (imported.Count == 1024)
            {
                throw new ArgumentException("订阅节点数超过限制");
            }

            if (line.StartsWith("vless://", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("trojan://", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("ss://", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("hy2://", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("hysteria2://", StringComparison.OrdinalIgnoreCase))
            {
                if (Uri.TryCreate(line, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host) && uri.Port > 0)
                {
                    var name = string.IsNullOrEmpty(uri.Fragment) ? uri.Host : Uri.UnescapeDataString(uri.Fragment.TrimStart('#'));
                    var reality = line.Contains("security=reality", StringComparison.OrdinalIgnoreCase);
                    var proto = uri.Scheme.ToLowerInvariant() == "hysteria2" ? "hy2" : uri.Scheme.ToLowerInvariant();
                    imported.Add(new LadderNodeDto(Guid.NewGuid().ToString("N"), name, proto, uri.Host, uri.Port, subscriptionId, true, reality, line));
                }
                else
                {
                    skipped.Add(new LadderSkippedNodeDto($"L{i + 1}", "", "链接地址或端口无效"));
                }
            }
            else if (line.StartsWith("vmess://", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var payload = line[8..].Trim();
                    while (payload.Length % 4 != 0)
                    {
                        payload += "=";
                    }

                    using var doc = JsonDocument.Parse(Convert.FromBase64String(payload));
                    var root = doc.RootElement;
                    var host = root.TryGetProperty("add", out var addProp) ? addProp.GetString() ?? "" : "";
                    var name = root.TryGetProperty("ps", out var psProp) ? psProp.GetString() ?? host : host;
                    var port = 0;
                    if (root.TryGetProperty("port", out var portProp))
                    {
                        if (portProp.ValueKind == JsonValueKind.Number)
                        {
                            port = portProp.GetInt32();
                        }
                        else if (portProp.ValueKind == JsonValueKind.String)
                        {
                            int.TryParse(portProp.GetString(), out port);
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(host) && port is > 0 and <= 65535)
                    {
                        imported.Add(new LadderNodeDto(Guid.NewGuid().ToString("N"), name, "vmess", host, port, subscriptionId, true, false, line));
                    }
                    else
                    {
                        skipped.Add(new LadderSkippedNodeDto($"L{i + 1}", name, "VMess 地址或端口无效"));
                    }
                }
                catch (Exception ex) when (ex is FormatException or JsonException or InvalidOperationException)
                {
                    skipped.Add(new LadderSkippedNodeDto($"L{i + 1}", "vmess", "VMess 编码解析失败"));
                }
            }
            else
            {
                skipped.Add(new LadderSkippedNodeDto($"L{i + 1}", "", "不支持的协议前缀"));
            }
        }

        return (imported.ToArray(), skipped.ToArray());
    }

    /// <summary>
    /// 解析纯文本或 YAML payload 列表形式的规则集条目
    /// </summary>
    /// <param name="text">规则集原文</param>
    /// <param name="kind">类型 (domain 或 ipcidr)</param>
    /// <returns>去重后的规范条目列表</returns>
    public static string[] ParseRuleSet(string text, string kind)
    {
        if (string.IsNullOrWhiteSpace(text) || kind is not ("domain" or "ipcidr"))
        {
            throw new ArgumentException("规则集内容为空或类型无效");
        }

        var items = new List<string>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Split('#')[0].Trim();
            if (line.Length == 0 || line == "payload:")
            {
                continue;
            }

            if (line.StartsWith("- ", StringComparison.Ordinal))
            {
                line = line[2..].Trim().Trim('\'', '"');
            }

            if (kind == "ipcidr")
            {
                if (IPAddress.TryParse(line, out var ip))
                {
                    items.Add($"{ip}/{ip.GetAddressBytes().Length * 8}");
                }
                else if (IPNetwork.TryParse(line, out var net))
                {
                    items.Add(net.ToString());
                }
            }
            else
            {
                var cleaned = line.TrimEnd('.').ToLowerInvariant();
                if (cleaned.Length > 0 && cleaned.Length <= 253)
                {
                    items.Add(cleaned);
                }
            }
        }

        if (items.Count == 0)
        {
            throw new ArgumentException("规则集未包含任何有效条目");
        }

        return items.Distinct(StringComparer.Ordinal).ToArray();
    }

    /// <summary>
    /// 离线评估探针命中的规则路径与预期出站
    /// </summary>
    /// <param name="policy">当前策略</param>
    /// <param name="probe">输入探针</param>
    /// <returns>完整评估轨迹</returns>
    public static LadderEvaluationDto Evaluate(LadderPolicyDto policy, LadderProbeDto probe)
    {
        var steps = new List<LadderTraceDto>();
        var warnings = new List<string>();
        var selected = string.Empty;

        foreach (var binding in policy.Bindings)
        {
            if (binding.Forced && MatchesProcess(binding.Path, probe.Path))
            {
                steps.Add(new LadderTraceDto(binding.Path, binding.Name, 2, "matched", $"强制应用绑定 {binding.Path}", binding.Outbound));
                selected = binding.Outbound;
                break;
            }
        }

        if (string.IsNullOrEmpty(selected))
        {
            foreach (var rule in policy.Rules.Where(r => r.Enabled))
            {
                var matched = rule.MatchAll
                    ? rule.Conditions.All(c => MatchCondition(c, probe, policy.Sets))
                    : rule.Conditions.Any(c => MatchCondition(c, probe, policy.Sets));
                if (matched)
                {
                    steps.Add(new LadderTraceDto(rule.Id, rule.Name, 4, "matched", "满足条件规则", rule.Outbound));
                    selected = rule.Outbound;
                    break;
                }

                steps.Add(new LadderTraceDto(rule.Id, rule.Name, 4, "skipped", "条件未命中", rule.Outbound));
            }
        }

        if (string.IsNullOrEmpty(selected))
        {
            foreach (var binding in policy.Bindings.Where(b => !b.Forced))
            {
                if (MatchesProcess(binding.Path, probe.Path))
                {
                    steps.Add(new LadderTraceDto(binding.Path, binding.Name, 5, "matched", $"常规应用绑定 {binding.Path}", binding.Outbound));
                    selected = binding.Outbound;
                    break;
                }
            }
        }

        if (string.IsNullOrEmpty(selected))
        {
            selected = string.IsNullOrWhiteSpace(policy.Settings.Outbound) ? "DIRECT" : policy.Settings.Outbound;
            steps.Add(new LadderTraceDto("default", "默认出站", 7, "matched", "未命中特定规则, 使用默认出口", selected));
        }

        var dns = ResolveDnsDescription(policy, probe.Host);
        return new LadderEvaluationDto(selected, dns, steps.ToArray(), warnings.ToArray());
    }

    /// <summary>
    /// 计算域名将使用的上游 DNS 策略描述
    /// </summary>
    /// <param name="policy">分流策略</param>
    /// <param name="host">目标域名</param>
    /// <returns>可读策略说明</returns>
    public static string ResolveDnsDescription(LadderPolicyDto policy, string host)
    {
        var normalized = host.Trim().ToLowerInvariant();
        if (policy.DnsPolicy is not null && !string.IsNullOrEmpty(normalized))
        {
            foreach (var rule in policy.DnsPolicy.Rules)
            {
                if (rule.Kind == "DOMAIN" && normalized == rule.Value.ToLowerInvariant())
                {
                    return $"匹配 DNS 规则 ({rule.Value}) -> {string.Join(", ", rule.Servers)} ({rule.Outbound})";
                }

                if (rule.Kind == "DOMAIN-SUFFIX" && normalized.EndsWith(rule.Value.ToLowerInvariant(), StringComparison.Ordinal))
                {
                    return $"匹配 DNS 后缀 ({rule.Value}) -> {string.Join(", ", rule.Servers)} ({rule.Outbound})";
                }
            }

            if (policy.DnsPolicy.Servers.Length > 0)
            {
                return $"默认上游 DNS: {string.Join(", ", policy.DnsPolicy.Servers)}";
            }
        }

        return $"使用系统默认解析器: {policy.Settings.Resolver}";
    }

    /// <summary>
    /// 判断单条策略条件是否匹配输入探针
    /// </summary>
    /// <param name="condition">匹配条件</param>
    /// <param name="probe">输入探针</param>
    /// <param name="sets">规则集集合</param>
    /// <returns>匹配返回 true</returns>
    private static bool MatchCondition(LadderConditionDto condition, LadderProbeDto probe, LadderRuleSetDto[]? sets)
    {
        var hit = condition.Kind switch
        {
            "PROCESS-NAME" or "PROCESS-PATH" => MatchesProcess(condition.Value, probe.Path),
            "DOMAIN" => string.Equals(probe.Host, condition.Value, StringComparison.OrdinalIgnoreCase),
            "DOMAIN-SUFFIX" => probe.Host.EndsWith(condition.Value, StringComparison.OrdinalIgnoreCase),
            "DOMAIN-KEYWORD" => probe.Host.Contains(condition.Value, StringComparison.OrdinalIgnoreCase),
            "NETWORK" => string.Equals(probe.Network, condition.Value, StringComparison.OrdinalIgnoreCase),
            "DST-PORT" => probe.Port.ToString(CultureInfo.InvariantCulture) == condition.Value,
            "UID" => probe.Uid == condition.Value,
            "IP-CIDR" => MatchCidr(condition.Value, probe.Ip),
            "SRC-IP-CIDR" => MatchCidr(condition.Value, probe.Source),
            "RULE-SET" => MatchRuleSet(condition.Value, probe, sets),
            _ => false,
        };
        return condition.Negate ? !hit : hit;
    }

    /// <summary>
    /// 判断进程路径或进程名是否匹配绑定规则
    /// </summary>
    /// <param name="pattern">绑定路径或名称</param>
    /// <param name="actual">探针实际路径</param>
    /// <returns>是否匹配</returns>
    private static bool MatchesProcess(string pattern, string actual) =>
        !string.IsNullOrWhiteSpace(pattern) && !string.IsNullOrWhiteSpace(actual)
        && (string.Equals(pattern, actual, StringComparison.OrdinalIgnoreCase)
            || string.Equals(Path.GetFileName(actual), pattern, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// 判断目标 IP 是否落在指定 CIDR 网段内
    /// </summary>
    /// <param name="cidr">CIDR 网段</param>
    /// <param name="ipText">目标 IP</param>
    /// <returns>是否包含</returns>
    private static bool MatchCidr(string cidr, string ipText) =>
        IPNetwork.TryParse(cidr, out var net) && IPAddress.TryParse(ipText, out var ip) && net.Contains(ip);

    /// <summary>
    /// 判断探针是否命中指定规则集快照
    /// </summary>
    /// <param name="setId">规则集标识</param>
    /// <param name="probe">输入探针</param>
    /// <param name="sets">规则集数组</param>
    /// <returns>是否命中</returns>
    private static bool MatchRuleSet(string setId, LadderProbeDto probe, LadderRuleSetDto[]? sets)
    {
        var set = sets?.FirstOrDefault(s => s.Id == setId);
        if (set is null)
        {
            return false;
        }

        return set.Kind == "ipcidr"
            ? set.Entries.Any(e => MatchCidr(e, probe.Ip))
            : set.Entries.Any(e => e.StartsWith("+.", StringComparison.Ordinal)
                ? probe.Host.EndsWith(e[1..], StringComparison.OrdinalIgnoreCase) || string.Equals(probe.Host, e[2..], StringComparison.OrdinalIgnoreCase)
                : string.Equals(probe.Host, e, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 将内部档案转换为不含私密字段的脱敏视图
    /// </summary>
    /// <param name="doc">完整档案</param>
    /// <param name="runtime">当前运行快照</param>
    /// <returns>脱敏视图 DTO</returns>
    public static LadderStateDto ToView(LadderProfileDocument doc, LadderRuntimeDto runtime) =>
        new(
            doc.Version,
            doc.Nodes.Select(n => n with { Name = n.Alias ?? n.Name, OriginalName = n.Name, RawUri = null }).ToArray(),
            doc.Subscriptions.Select(s => s with { Url = null }).ToArray(),
            doc.Policy,
            runtime);

    /// <summary>
    /// 构造默认未安装分流核心时的只读运行快照
    /// </summary>
    /// <param name="activeVersion">当前活动版本</param>
    /// <param name="message">状态提示文本</param>
    /// <returns>运行快照 DTO</returns>
    public static LadderRuntimeDto UnavailableRuntime(int activeVersion, string message) =>
        new(
            Installed: false,
            Running: false,
            Tun: false,
            Conflict: string.Empty,
            Pending: string.Empty,
            ActiveVersion: activeVersion,
            Upload: 0,
            Download: 0,
            Connections: [],
            Apps: [],
            Delays: new Dictionary<string, int>(StringComparer.Ordinal),
            Message: message);
}
