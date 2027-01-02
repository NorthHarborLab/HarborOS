using System.IO.Enumeration;
using System.Net;
using System.Text.RegularExpressions;

namespace MistyBerry.Ladder.Server;

/// <summary>
/// 在宿主服务内试算草稿, 不访问网络和系统进程
/// </summary>
public static class LadderPolicyEvaluator
{
    /// <summary>
    /// 判断完整域名及其子域名
    /// </summary>
    /// <param name="host">已规范化的主机名</param>
    /// <param name="suffix">域名后缀</param>
    /// <returns>是否落在指定域名下</returns>
    private static bool Suffix(string host, string suffix)
    {
        return host == suffix || host.EndsWith("." + suffix, StringComparison.Ordinal);
    }

    /// <summary>
    /// 未提供上下文或本机未加载地理数据时保留未知
    /// </summary>
    /// <param name="term">单个匹配条件</param>
    /// <param name="input">用户提供的有限上下文</param>
    /// <param name="sets">同版本的集合</param>
    /// <param name="geo">本机已加载数据的可选匹配函数</param>
    /// <returns>命中, 未命中或无法判断</returns>
    private static bool? Matches(LadderCondition term, LadderProbe input, Dictionary<string, LadderRuleSet> sets,
        Func<LadderCondition, LadderProbe, bool?>? geo = null)
    {
        var value = term.Value;
        var host = input.Host;
        var path = input.Path;
        bool? matched = term.Kind switch
        {
            "GEOIP" or "GEOSITE" => geo?.Invoke(term, input),
            "DOMAIN" when host.Length > 0 => host.Equals(value, StringComparison.OrdinalIgnoreCase),
            "DOMAIN-SUFFIX" when host.Length > 0 => Suffix(host, value.ToLowerInvariant()),
            "DOMAIN-KEYWORD" when host.Length > 0 => host.Contains(value, StringComparison.OrdinalIgnoreCase),
            "DOMAIN-REGEX" when host.Length > 0 => Regex.IsMatch(host, value, RegexOptions.NonBacktracking |
                                                                              RegexOptions.CultureInvariant,
                TimeSpan.FromMilliseconds(50)),
            "PROCESS-PATH" when path.StartsWith('/') => path == value,
            "PROCESS-NAME" when path.Length > 0 => Path.GetFileName(path) == value,
            "PROCESS-PATH-WILDCARD" when path.StartsWith('/') => FileSystemName.MatchesSimpleExpression(value, path,
                false),
            "PROCESS-NAME-WILDCARD" when path.Length > 0 => FileSystemName.MatchesSimpleExpression(value,
                Path.GetFileName(path), false),
            "NETWORK" when input.Network.Length > 0 => input.Network.Equals(value, StringComparison.OrdinalIgnoreCase),
            "UID" when input.Uid.Length > 0 => input.Uid == value,
            "DST-PORT" when input.Port > 0 => LadderPolicyPlan.Ports(value, input.Port),
            "IP-CIDR" when IPAddress.TryParse(input.Ip, out var ip) => IPNetwork.Parse(value).Contains(ip),
            "SRC-IP-CIDR" when IPAddress.TryParse(input.Source, out var source) => IPNetwork.Parse(value)
                .Contains(source),
            "RULE-SET" when sets[value].Kind == "domain" && host.Length > 0 =>
                sets[value].Entries.Any(x =>
                    x.StartsWith("+.", StringComparison.Ordinal) ? Suffix(host, x[2..]) : host == x),
            "RULE-SET" when sets[value].Kind == "ipcidr" && IPAddress.TryParse(input.Ip, out var destination) =>
                sets[value].Entries.Any(x => IPNetwork.Parse(x).Contains(destination)),
            _ => null
        };
        return term.Negate ? !matched : matched;
    }

    /// <summary>
    /// 模拟域名选择器, 不假定发起查询的应用身份
    /// </summary>
    /// <param name="policy">解析设置所属草稿</param>
    /// <param name="probe">包含目标域名的请求</param>
    /// <param name="geo">本次草稿的地理分类查询</param>
    /// <returns>预期上游与配置的出口</returns>
    public static string DnsPreview(LadderPolicy policy, LadderProbe probe,
        Func<LadderCondition, LadderProbe, bool?>? geo = null)
    {
        if (!policy.Settings.Dns)
        {
            return "系统解析";
        }

        if (string.IsNullOrWhiteSpace(probe.Host))
        {
            return "未提供域名";
        }

        var rule = ResolveDns(policy, probe, geo);
        return rule == null
            ? "默认 · " + string.Join(" / ", policy.DnsPolicy?.Servers ?? [policy.Settings.Resolver])
            : $"{rule.Kind} · {string.Join(" / ", rule.Servers)} -> {rule.Outbound}";
    }

    /// <summary>
    /// 离线匹配和单次探测共用同一域名选择器
    /// </summary>
    /// <param name="policy">解析策略所属草稿</param>
    /// <param name="probe">测试目标</param>
    /// <param name="geo">草稿对应的地理分类查询</param>
    /// <returns>生效的域名规则或空值</returns>
    internal static LadderDnsRule? ResolveDns(LadderPolicy policy, LadderProbe probe,
        Func<LadderCondition, LadderProbe, bool?>? geo)
    {
        var sets = (policy.Sets ?? []).ToDictionary(x => x.Id);
        var input = probe with { Host = probe.Host.ToLowerInvariant().TrimEnd('.') };
        return policy.DnsPolicy?.Rules
            .OrderBy(x => x.Kind switch { "DOMAIN" => 0, "DOMAIN-SUFFIX" => 1, _ => 2 })
            .ThenByDescending(x => x.Kind == "DOMAIN-SUFFIX" ? x.Value.Length : 0)
            .FirstOrDefault(x => Matches(new LadderCondition(x.Kind, x.Value, false), input, sets, geo) == true);
    }

    /// <summary>
    /// 按执行顺序计算三值逻辑, 并解释重复与覆盖的条件
    /// </summary>
    /// <param name="policy">已通过编译检查的策略</param>
    /// <param name="nodes">用于识别不可用出口的节点</param>
    /// <param name="probe">用户输入, 不进行补充解析</param>
    /// <param name="geo">本次草稿对应的地理类别匹配器</param>
    /// <returns>出口与决策证据</returns>
    public static LadderEvaluation Evaluate(LadderPolicy policy, LadderNode[] nodes, LadderProbe probe,
        Func<LadderCondition, LadderProbe, bool?>? geo = null)
    {
        var input = probe with { Host = probe.Host.ToLowerInvariant().TrimEnd('.') };
        var sets = (policy.Sets ?? []).ToDictionary(x => x.Id);
        var available = nodes.Where(x => x.Available).Select(x => x.Id).ToHashSet();
        var targets = policy.Groups.Where(g => g.Members.Any(available.Contains)).Select(g => g.Name)
            .Concat(available).Append("DIRECT").Append("REJECT").ToHashSet();
        var backup = targets.FirstOrDefault(t => t.Equals("Auto", StringComparison.OrdinalIgnoreCase)) ?? "Auto";
        var traces = new List<LadderTrace>();
        var warnings = new List<string>();
        var seen = new Dictionary<string, string>();
        var suffixes = new HashSet<string>();
        var networks = new List<IPNetwork>();
        var uncertain = false;
        var stopped = false;
        var result = "";
        foreach (var step in LadderPolicyPlan.Build(policy))
        {
            var rule = step.Rule;
            var terms = rule.Conditions;
            var locked = step.Binding?.Fallback == "locked";
            var usable = locked ? available.Contains(rule.Outbound) : targets.Contains(rule.Outbound);
            var removed = !usable && (nodes.Any(n => n.Id == rule.Outbound) ||
                policy.Groups.Any(g => g.Name == rule.Outbound) || Guid.TryParseExact(rule.Outbound, "N", out _));
            var retry = removed && step.Binding?.Fallback is null or "auto" && available.Count > 0;
            var target = usable ? rule.Outbound : retry ? backup : "REJECT";
            var detail = string.Join(rule.MatchAll ? " 且 " : " 或 ", terms.Select(x =>
                (x.Negate ? "非 " : "") + x.Kind + " " + (x.Kind == "RULE-SET" ? sets[x.Value].Name : x.Value)));
            if (target is not ("DIRECT" or "REJECT"))
            {
                var scope = step.Binding?.Fallback switch
                {
                    "locked" => "锁定节点",
                    "group" => "仅组内切换",
                    _ => "允许代理回退"
                };
                var action = LadderNodeHealth.AllowsDirect(policy.Settings, step.Binding) ? "直连" : "拒绝连接";
                detail += (detail.Length == 0 ? "" : " · ") + scope + " · 全部失效时" + action;
            }
            if (rule.Enabled && terms.Length > 0)
            {
                var keys = terms.Select(x => $"{x.Negate}:{x.Kind}:{x.Value}").Distinct().Order().ToArray();
                var key = string.Join("\n", keys);
                if (keys.Length > 1)
                {
                    key = rule.MatchAll + ":" + key;
                }

                if (seen.TryGetValue(key, out var previous))
                {
                    warnings.Add($"{rule.Name} 与 {previous} 重复, 已被覆盖");
                }
                else if (rule.MatchAll && keys.Any(seen.ContainsKey))
                {
                    warnings.Add($"{rule.Name} 已被前面的单条件规则覆盖");
                }
                else if (terms.Length == 1 && !terms[0].Negate)
                {
                    var term = terms[0];
                    if (term.Kind is "DOMAIN" or "DOMAIN-SUFFIX")
                    {
                        var host = term.Value.ToLowerInvariant();
                        while (host.Length > 0)
                        {
                            if (suffixes.Contains(host))
                            {
                                warnings.Add($"{rule.Name} 已被域名后缀 {host} 覆盖");
                                break;
                            }

                            var dot = host.IndexOf('.');
                            if (dot < 0)
                            {
                                break;
                            }

                            host = host[(dot + 1)..];
                        }

                        if (term.Kind == "DOMAIN-SUFFIX")
                        {
                            suffixes.Add(term.Value.ToLowerInvariant());
                        }
                    }
                    else if (term.Kind == "IP-CIDR")
                    {
                        var range = IPNetwork.Parse(term.Value);
                        if (networks.Any(x => x.PrefixLength <= range.PrefixLength && x.Contains(range.BaseAddress)))
                        {
                            warnings.Add($"{rule.Name} 已被更大的网段覆盖");
                        }

                        networks.Add(range);
                    }
                }

                seen.TryAdd(key, rule.Name);
                if (!rule.MatchAll)
                {
                    foreach (var single in keys)
                    {
                        seen.TryAdd(single, rule.Name);
                    }
                }
            }

            if (retry)
            {
                warnings.Add($"{rule.Name} 的出口不可用, 将自动切换到其他代理");
            }
            else if (target != rule.Outbound)
            {
                warnings.Add($"{rule.Name} 的出口不可用, 将拒绝连接");
            }

            var status = rule.Enabled ? "已跳过" : "已停用";
            if (rule.Enabled && !stopped)
            {
                var values = terms.Select(x => Matches(x, input, sets, geo)).ToArray();
                if (values.Contains(!rule.MatchAll))
                {
                    status = "未命中";
                }
                else if (values.Contains(null))
                {
                    var missing = terms.Where((_, i) => values[i] == null).Select(x => x.Kind);
                    detail += " · 缺少数据 " + string.Join(", ", missing);
                    status = "信息不足";
                    uncertain = true;
                }
                else
                {
                    stopped = true;
                    status = uncertain ? "候选" : "命中";
                    result = uncertain ? "" : target;
                }
            }

            traces.Add(new LadderTrace(rule.Id, rule.Name, step.Layer, status, detail, target));
        }

        return new LadderEvaluation(result, DnsPreview(policy, input, geo), traces.ToArray(), warnings.ToArray());
    }
}
