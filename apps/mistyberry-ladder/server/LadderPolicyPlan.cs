using System.Net;
using System.Text.RegularExpressions;

namespace MistyBerry.Ladder.Server;

/// <summary>
/// 生成编译和离线试算共用的稳定决策顺序
/// </summary>
public static class LadderPolicyPlan
{
    /// <summary>
    /// 统一单个地址与网段输入
    /// </summary>
    /// <param name="value">IPv4 或 IPv6 地址或网段</param>
    /// <returns>规范网段</returns>
    public static string Cidr(string value)
    {
        if (IPAddress.TryParse(value, out var ip))
        {
            return $"{ip}/{ip.GetAddressBytes().Length * 8}";
        }

        return IPNetwork.TryParse(value, out var network) ? network.ToString() : throw new ArgumentException("无效网段");
    }

    /// <summary>
    /// 规范化域名, 集合内用加号前缀标识后缀
    /// </summary>
    /// <param name="value">域名或后缀表达式</param>
    /// <returns>安全的内核域名</returns>
    public static string Domain(string value)
    {
        var suffix = value.StartsWith("+.", StringComparison.Ordinal);
        var host = (suffix ? value[2..] : value).TrimEnd('.').ToLowerInvariant();
        if (host.Length > 253 || Uri.CheckHostName(host) != UriHostNameType.Dns ||
            host.Any(x => !char.IsAsciiLetterOrDigit(x) && x is not ('.' or '-' or '_')))
        {
            throw new ArgumentException("请检查域名, 后缀使用 +.example.org");
        }

        return suffix ? "+." + host : host;
    }

    /// <summary>
    /// 解析端口列表和闭区间
    /// </summary>
    /// <param name="value">斜线分隔的端口集合</param>
    /// <param name="port">待判断端口</param>
    /// <returns>命中任一区间</returns>
    public static bool Ports(string value, int port)
    {
        var matched = false;
        foreach (var range in value.Split('/'))
        {
            var pair = range.Split('-');
            if (pair.Length > 2 || !ushort.TryParse(pair[0], out var low) || low == 0 ||
                !ushort.TryParse(pair[^1], out var high) || high < low)
            {
                throw new ArgumentException("无效端口或范围");
            }

            matched |= port >= low && port <= high;
        }

        return matched;
    }

    /// <summary>
    /// 归一化条件并检查集合引用
    /// </summary>
    /// <param name="condition">原始条件</param>
    /// <param name="sets">本版集合标识</param>
    /// <returns>内核和模拟共用的值</returns>
    private static LadderCondition Normalize(LadderCondition condition, HashSet<string> sets)
    {
        ArgumentNullException.ThrowIfNull(condition);
        var value = LadderPolicyCompiler.Atom(condition.Value);
        switch (condition.Kind)
        {
            case "IP-CIDR":
            case "SRC-IP-CIDR":
                value = Cidr(value);
                break;
            case "RULE-SET" when !sets.Contains(value):
                throw new ArgumentException("缺少引用的规则集");
            case "DST-PORT":
                Ports(value, 0);
                break;
            case "DOMAIN":
            case "DOMAIN-SUFFIX":
                if (value.StartsWith('+'))
                {
                    throw new ArgumentException("请选择域名后缀条件并移除加号");
                }

                value = Domain(value);
                break;
            case "DOMAIN-REGEX":
                _ = new Regex(value, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant,
                    TimeSpan.FromMilliseconds(50));
                break;
            case "NETWORK":
                value = value.ToUpperInvariant();
                break;
        }

        return condition with { Value = value };
    }

    /// <summary>
    /// 按分层优先级排列保护, 拒绝, 强制绑定, 进程规则, 普通规则, 应用绑定, 基础规则和缺省策略
    /// </summary>
    /// <param name="policy">完整草稿</param>
    /// <returns>强制绑定层内锁定节点优先, 其余同层保持输入顺序</returns>
    public static LadderStep[] Build(LadderPolicy policy)
    {
        if (policy.Settings.AllFailed is not ("reject" or "direct"))
        {
            throw new ArgumentException("未知的全局故障策略");
        }

        var sets = (policy.Sets ?? []).Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        var steps = new List<LadderStep>();
        foreach (var process in new[] { "sshd", "sshd-session", "mistyberry-host-agent" })
        {
            steps.Add(new LadderStep(1, new LadderRule(process, true, true,
                [new LadderCondition("PROCESS-NAME", process, false)], "DIRECT", "system:" + process)));
        }

        var ids = new HashSet<string>();
        foreach (var rule in policy.Rules)
        {
            if (rule?.Conditions is not { Length: > 0 and <= 32 } || string.IsNullOrWhiteSpace(rule.Name) ||
                (rule.Id == null || rule.Id.StartsWith("app:", StringComparison.Ordinal) || rule.Id.Length > 100 ||
                 (rule.Id.Length > 0 && !ids.Add(rule.Id))))
            {
                throw new ArgumentException("规则名称, 标识或条件无效");
            }

            var conditions = rule.Conditions.Select(x => Normalize(x, sets)).ToArray();
            var process = conditions.Any(x => x.Kind is "PROCESS-PATH" or "PROCESS-NAME" or "UID");
            var layer = rule.Outbound == "REJECT" ? 2 : process ? 4 : rule.General ? 7 : 5;
            steps.Add(new LadderStep(layer, rule with { Conditions = conditions }));
        }

        var paths = new HashSet<string>();
        foreach (var binding in policy.Bindings)
        {
            ArgumentNullException.ThrowIfNull(binding);
            var path = LadderPolicyCompiler.Atom(binding.Path);
            if (!paths.Add(path))
            {
                throw new ArgumentException("应用路径重复");
            }

            var kind = path.StartsWith('/') ? "PROCESS-PATH" : "PROCESS-NAME";
            if (path.Contains('*') || path.Contains('?'))
            {
                kind += "-WILDCARD";
            }

            if (binding.Fallback is not ("auto" or "group" or "locked") ||
                binding.AllFailed is not ("inherit" or "reject" or "direct"))
            {
                throw new ArgumentException("未知的应用故障策略");
            }

            var layer = binding.Outbound == "REJECT" ? 2 : binding.Forced || binding.Fallback == "locked" ? 3 : 6;
            steps.Add(new LadderStep(layer, new LadderRule(binding.Name, true, true,
                [new LadderCondition(kind, path, false)], binding.Outbound, "app:" + path), binding));
        }

        steps.Add(new LadderStep(8, new LadderRule("默认出口", true, true, [], policy.Settings.Outbound, "default")));
        return steps.OrderBy(x => x.Layer).ThenByDescending(x => x.Binding?.Fallback == "locked").ToArray();
    }
}
