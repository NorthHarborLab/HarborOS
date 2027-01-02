using System.Net;
using System.Text.Json.Nodes;

namespace MistyBerry.Ladder.Server;

/// <summary>
/// 生成白名单内的内联集合与 DNS 配置, 无远程规则执行入口
/// </summary>
public static class LadderDns
{
    /// <summary>
    /// 校验快照容量与来源无关的条目语义
    /// </summary>
    /// <param name="policy">发布或测试的策略</param>
    /// <returns>可供规则和域名策略引用的集合</returns>
    internal static JsonObject Providers(LadderPolicy policy)
    {
        var providers = new JsonObject();
        var size = 0;
        foreach (var set in policy.Sets ?? [])
        {
            if (providers.Count >= 4096 || set is null || !Guid.TryParseExact(set.Id, "N", out _) ||
                providers.ContainsKey(set.Id) ||
                set.Entries is not { Length: > 0 } || set.Kind is not ("domain" or "ipcidr") ||
                set.Interval is < 0 or > 720 || string.IsNullOrWhiteSpace(set.Name))
            {
                throw new ArgumentException("无效的规则集");
            }

            var entries = new JsonArray();
            foreach (var entry in set.Entries)
            {
                ArgumentNullException.ThrowIfNull(entry);
                if ((size += entry.Length + 4) > 4194304 ||
                    (set.Kind == "domain" ? LadderPolicyPlan.Domain(entry) : LadderPolicyPlan.Cidr(entry)) != entry)
                {
                    throw new ArgumentException("规则集未规范化或超过总容量");
                }

                entries.Add((JsonNode?)entry);
            }

            providers.Add(set.Id, new JsonObject
            {
                ["type"] = "inline", ["behavior"] = set.Kind, ["payload"] = entries
            });
        }

        return providers;
    }

    /// <summary>
    /// 过滤不属于上游地址的附加指令与递归出口
    /// </summary>
    /// <param name="servers">一组上游</param>
    /// <param name="outbound">已验证的出站标识</param>
    /// <param name="bootstrap">仅接受 IP 引导地址</param>
    /// <returns>内核服务器数组</returns>
    private static JsonArray Servers(string[] servers, string outbound, bool bootstrap = false)
    {
        if (servers is not { Length: > 0 and <= 16 })
        {
            throw new ArgumentException("请提供 1 至 16 个 DNS 地址");
        }

        var entries = new JsonArray();
        foreach (var server in servers)
        {
            var ip = IPAddress.TryParse(server, out var parsed);
            if (string.IsNullOrWhiteSpace(server) || server.Length > 512 ||
                (parsed != null && IPAddress.IsLoopback(parsed)) ||
                server.Any(c => char.IsWhiteSpace(c) || c is '#' or '&' or '?' or '@' or '\\' or '%') ||
                (!ip && (bootstrap || !Uri.TryCreate(server, UriKind.Absolute, out var url) ||
                         url.Scheme is not ("udp" or "tcp" or "https" or "tls") || string.IsNullOrEmpty(url.Host) ||
                         url.IsLoopback || url.Port == 0 ||
                         (url.Scheme != "https" && url.AbsolutePath is not ("" or "/")))))
            {
                throw new ArgumentException("请检查 DNS 上游地址");
            }

            var address = server.StartsWith("udp://", StringComparison.Ordinal) ? server[6..] : server;
            entries.Add((JsonNode?)(address + (outbound == "DIRECT" ? "" : "#" + outbound)));
        }

        return entries;
    }

    /// <summary>
    /// 限制备用上游和真实地址过滤器的匹配模式
    /// </summary>
    /// <param name="items">完整域名或带加号后缀</param>
    /// <returns>去重后的匹配模式</returns>
    private static JsonArray Patterns(string[] items)
    {
        if (items is not { Length: <= 256 })
        {
            throw new ArgumentException("域名过滤器数量无效");
        }

        var patterns = new JsonArray();
        foreach (var item in items.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            ArgumentNullException.ThrowIfNull(item);
            patterns.Add((JsonNode?)LadderPolicyPlan.Domain(item));
        }

        return patterns;
    }

    /// <summary>
    /// 仅编译明确指定的上游, 不打开系统监听
    /// </summary>
    /// <param name="policy">完整草稿</param>
    /// <param name="targets">有效出站映射</param>
    /// <returns>内核 DNS 节点</returns>
    internal static JsonObject Compile(LadderPolicy policy, Dictionary<string, string> targets)
    {
        var settings = policy.Settings;
        var dns = new JsonObject
        {
            ["enable"] = settings.Dns, ["ipv6"] = settings.Ipv6,
            ["nameserver"] = new JsonArray(settings.Resolver),
            ["enhanced-mode"] = settings.FakeIp ? "fake-ip" : "redir-host"
        };
        if (policy.DnsPolicy is not { } config)
        {
            return dns;
        }

        dns["nameserver"] = Servers(config.Servers, "DIRECT");
        dns["default-nameserver"] = Servers(config.Bootstrap, "DIRECT", true);
        dns["proxy-server-nameserver"] = Servers(config.Bootstrap, "DIRECT", true);
        if (config.Options is { } options)
        {
            if (options.Cache is not ("lru" or "arc") || options.Direct == null || options.Nodes == null ||
                options.Fallback == null || options.Domains == null || options.Bypass == null ||
                options.Domains.Length != 0 && options.Fallback.Length == 0)
            {
                throw new ArgumentException("请检查缓存算法和备用上游");
            }

            dns["cache-algorithm"] = options.Cache;
            if (options.Direct.Length != 0)
            {
                dns["direct-nameserver"] = Servers(options.Direct, "DIRECT");
            }

            if (options.Nodes.Length != 0)
            {
                dns["proxy-server-nameserver"] = Servers(options.Nodes, "DIRECT");
            }

            if (options.Fallback.Length != 0)
            {
                dns["fallback"] = Servers(options.Fallback, "DIRECT");
                dns["fallback-filter"] = new JsonObject
                {
                    ["geoip"] = false, ["domain"] = Patterns(options.Domains),
                    ["ipcidr"] = new JsonArray("240.0.0.0/4", "0.0.0.0/32")
                };
            }

            if (options.Bypass.Length != 0)
            {
                dns["fake-ip-filter-mode"] = "blacklist";
                dns["fake-ip-filter"] = Patterns(options.Bypass);
            }
        }

        var selectors = new JsonObject();
        if (config.Rules is not { Length: <= 256 })
        {
            throw new ArgumentException("DNS 规则数量无效");
        }

        foreach (var rule in config.Rules)
        {
            if (rule is null || !targets.TryGetValue(rule.Outbound, out var target) || target == "REJECT" ||
                target.Any(x => !char.IsLetterOrDigit(x) && x is not ('-' or '_' or '.')))
            {
                throw new ArgumentException("解析出口不可用或名称含特殊字符");
            }

            var value = LadderPolicyCompiler.Atom(rule.Value);
            var key = rule.Kind switch
            {
                "RULE-SET" when (policy.Sets ?? []).Any(x => x.Id == value && x.Kind == "domain") =>
                    "rule-set:" + value,
                "GEOSITE" when value.Length <= 128 && value.All(c => char.IsAsciiLetterOrDigit(c) ||
                    c is '-' or '_' or '@' or '.' or '!') => "geosite:" + value.ToLowerInvariant(),
                "DOMAIN" when !value.StartsWith('+') => LadderPolicyPlan.Domain(value),
                "DOMAIN-SUFFIX" => LadderPolicyPlan.Domain("+." + value),
                _ => throw new ArgumentException("无效的 DNS 选择器")
            };
            if (selectors.ContainsKey(key))
            {
                throw new ArgumentException("重复的 DNS 选择器");
            }

            selectors.Add(key, Servers(rule.Servers, target));
        }

        dns["nameserver-policy"] = selectors;
        return dns;
    }
}
