using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;

namespace MistyBerry.Ladder.Server;

/// <summary>
/// 将分流策略编译为固定结构的内核配置, 绝不执行订阅提供的路由或控制指令
/// </summary>
public static class LadderPolicyCompiler
{
    /// <summary>
    /// 网卡策略预览和实际接管共用的内建排除范围
    /// </summary>
    internal static readonly string[] ProtectedRanges =
        ["127.0.0.0/8", "::1/128", "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "169.254.0.0/16", "fe80::/10", "fc00::/7"];

    /// <summary>
    /// 禁止把用户输入解释为多段内核规则
    /// </summary>
    /// <param name="text">单个条件或名称</param>
    /// <returns>通过语法边界检查的原值</returns>
    internal static string Atom(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 512 || text.Trim() != text ||
            text.Any(c => char.IsControl(c) || c is ',' or '(' or ')'))
        {
            throw new ArgumentException("规则值不能留空或包含逗号, 括号与控制符");
        }

        return text;
    }

    /// <summary>
    /// 构造允许的协议字段, 不接受文件引用或任意插件配置
    /// </summary>
    /// <param name="node">经导入器归一化的节点</param>
    /// <returns>单节点内核参数</returns>
    public static JsonObject CompileNode(LadderNode node)
    {
        if (node.Protocol is not ("ss" or "vmess" or "vless" or "trojan" or "hysteria2" or "tuic" or "http" or "socks5")
            || node.Port is < 1 or > 65535 || Uri.CheckHostName(node.Server) == UriHostNameType.Unknown)
        {
            throw new ArgumentException("不支持的节点类型或地址");
        }

        var proxy = new JsonObject
        {
            ["name"] = Atom(node.Id), ["server"] = node.Server, ["port"] = node.Port, ["type"] = node.Protocol
        };
        var reality = node.Reality || node.Options.ContainsKey("reality-public-key");
        if (reality)
        {
            LadderReality.Configure(node, proxy);
        }

        foreach (var (key, value) in node.Options)
        {
            switch (key)
            {
                case "reality-public-key" or "reality-short-id" or "reality-support-x25519mlkem768"
                    or "client-fingerprint" or "alpn" when reality:
                    break;
                case "uuid" or "password" or "username" or "cipher" or "sni" or "servername" or "flow" or "obfs"
                    or "obfs-password":
                    proxy[key] = value;
                    break;
                case "packet-encoding" when node.Protocol == "vless" && value is "xudp" or "packetaddr" or "":
                case "network" when value is "tcp" or "ws" or "grpc":
                    proxy[key] = value;
                    break;
                case "tls" or "udp":
                    proxy[key] = bool.Parse(value);
                    break;
                case "alterId":
                    proxy[key] = int.Parse(value, CultureInfo.InvariantCulture);
                    break;
                case "path" or "host":
                    proxy["ws-opts"] = new JsonObject
                    {
                        ["path"] = node.Options.GetValueOrDefault("path", "/"),
                        ["headers"] = new JsonObject { ["Host"] = node.Options.GetValueOrDefault("host", node.Server) }
                    };
                    break;
                case "serviceName":
                    proxy["grpc-opts"] = new JsonObject { ["grpc-service-name"] = value };
                    break;
                default:
                    throw new ArgumentException("此节点的传输选项尚未支持");
            }
        }

        return proxy;
    }

    /// <summary>
    /// 由可信管理来源和用户策略构造可预检的运行配置, 为代理出口添加周期探测和故障切换
    /// </summary>
    /// <param name="input">当前发布版本与目标节点</param>
    /// <returns>仅在受保护运行目录落盘的配置</returns>
    public static JsonObject Compile(LadderRequest input)
    {
        var policy = input.Policy ?? throw new ArgumentException("缺少策略");
        var settings = policy.Settings;
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(settings.Exclusions);
        ArgumentNullException.ThrowIfNull(policy.Bindings);
        ArgumentNullException.ThrowIfNull(policy.Rules);
        ArgumentNullException.ThrowIfNull(policy.Groups);
        if (settings.MixedPort is < 1024 or > 65535 ||
            !IPAddress.TryParse(settings.Resolver, out _) ||
            settings.Exclusions.Any(x => !IPNetwork.TryParse(x, out _)) ||
            policy.Bindings.Length + policy.Rules.Length + policy.Groups.Length > 4096)
        {
            throw new ArgumentException("请检查代理端口, DNS 地址, 排除网段和规则数量");
        }

        var share = !string.IsNullOrEmpty(settings.LanCidr);
        if (share && (!IPNetwork.TryParse(settings.LanCidr, out var local) ||
                      local.PrefixLength < 24 || !new[] { "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16" }
                          .Any(range => IPNetwork.Parse(range).Contains(local.BaseAddress))))
        {
            throw new ArgumentException("仅允许共享给可信私有 IPv4 网段, 最多 256 个地址");
        }

        var nodes = input.Nodes.ToDictionary(x => x.Id);
        var proxies = new JsonArray();
        var groups = new JsonArray();
        var targets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["DIRECT"] = "DIRECT", ["REJECT"] = "REJECT"
        };
        foreach (var node in input.Nodes)
        {
            targets.Add(Atom(node.Id), node.Available ? node.Id : "REJECT");
            if (node.Available)
            {
                proxies.Add((JsonNode)CompileNode(node));
            }
        }

        foreach (var group in policy.Groups)
        {
            ArgumentNullException.ThrowIfNull(group);
            if (group.Mode is not ("select" or "url-test" or "fallback" or "load-balance") ||
                group.Members is not { Length: > 0 } ||
                group.Members.Any(x => string.IsNullOrEmpty(x) || (!nodes.ContainsKey(x) && !Guid.TryParseExact(x, "N", out _))) ||
                Atom(group.Name).ToUpperInvariant() is "GLOBAL" or "PASS" or "REJECT-DROP" or "COMPATIBLE")
            {
                throw new ArgumentException("请检查代理组类型及成员");
            }

            var members = group.Members.Where(x => nodes.GetValueOrDefault(x)?.Available == true).Distinct().ToArray();
            targets.Add(group.Name, members.Length == 0 ? "REJECT" : group.Name);
            if (members.Length == 0)
            {
                continue;
            }

            groups.Add((JsonNode)LadderNodeHealth.Pool(group.Name, group.Mode, members));
        }

        var rules = new JsonArray();
        var exclusions = new JsonArray();
        foreach (var range in ProtectedRanges)
        {
            exclusions.Add((JsonNode?)range);
        }

        if (IPAddress.TryParse(input.Client, out var client))
        {
            if (client.IsIPv4MappedToIPv6)
            {
                client = client.MapToIPv4();
            }

            exclusions.Add((JsonNode?)(client + (client.AddressFamily == AddressFamily.InterNetwork ? "/32" : "/128")));
        }

        foreach (var cidr in settings.Exclusions)
        {
            exclusions.Add((JsonNode?)cidr);
        }

        var providers = LadderDns.Providers(policy);
        var steps = LadderPolicyPlan.Build(policy);
        var terminals = new JsonObject();
        var bindings = LadderNodeHealth.AddFallbacks(policy, steps, nodes, groups, targets, terminals);
        foreach (var step in steps)
        {
            var rule = step.Rule;
            var terms = rule.Conditions.Select(Condition).ToArray();
            var match = terms.Length switch
            {
                0 => "MATCH",
                1 => terms[0],
                _ => (rule.MatchAll ? "AND" : "OR") + ",((" + string.Join("),(", terms) + "))"
            };
            var outbound = rule.Outbound;
            var enabled = rule.Enabled;
            var exits = step.Binding == null ? targets : bindings;
            if (!exits.TryGetValue(step.Binding?.Path ?? Atom(outbound), out var target))
            {
                throw new ArgumentException("出口不存在或已删除, 请先更改引用它的策略");
            }

            if (enabled)
            {
                rules.Add((JsonNode?)(match + "," + target));
                // 不支持 UDP 的节点会让内核继续匹配, 在同一作用域内阻断回退
                if (target is not ("DIRECT" or "REJECT"))
                {
                    rules.Add((JsonNode?)(match + ",REJECT"));
                }
            }
        }

        return new JsonObject
        {
            ["mode"] = "rule", ["mixed-port"] = settings.MixedPort, ["allow-lan"] = share,
            ["lan-allowed-ips"] = share
                ? new JsonArray("127.0.0.0/8", "::1/128", settings.LanCidr)
                : new JsonArray("127.0.0.0/8", "::1/128"),
            ["mistyberry-ladder-desktop"] = false,
            ["mistyberry-ladder-engine"] = LadderEngine.Identifier(policy.Engine),
            ["mistyberry-ladder-schema"] = 1,
            ["external-controller-unix"] = "/run/mistyberry-ladder/control.sock",
            ["find-process-mode"] = "always", ["ipv6"] = settings.Ipv6, ["log-level"] = "warning",
            ["tun"] = new JsonObject
            {
                ["enable"] = settings.Tun, ["device"] = "ladder0", ["stack"] = "gvisor",
                ["auto-route"] = true, ["auto-detect-interface"] = true,
                ["route-exclude-address"] = exclusions, ["iproute2-table-index"] = 20442,
                ["iproute2-rule-index"] = 10442,
                ["dns-hijack"] = settings.Dns ? new JsonArray("any:53", "tcp://any:53") : new JsonArray()
            },
            ["rule-providers"] = providers, ["dns"] = LadderDns.Compile(policy, targets),
            ["proxies"] = proxies, ["proxy-groups"] = groups, ["proxy-providers"] = terminals, ["rules"] = rules
        };
    }

    /// <summary>
    /// 将允许的条件转换为单个逻辑子表达式
    /// </summary>
    /// <param name="condition">用户编辑的结构化条件</param>
    /// <returns>可供内核匹配的规则片段</returns>
    private static string Condition(LadderCondition condition)
    {
        ArgumentNullException.ThrowIfNull(condition);
        if (condition.Kind is not ("PROCESS-PATH" or "PROCESS-NAME" or "UID" or "DOMAIN" or "DOMAIN-SUFFIX"
            or "DOMAIN-KEYWORD" or "DOMAIN-REGEX" or "IP-CIDR" or "SRC-IP-CIDR" or "NETWORK" or "DST-PORT"
            or "GEOIP" or "GEOSITE" or "RULE-SET" or "PROCESS-PATH-WILDCARD" or "PROCESS-NAME-WILDCARD"))
        {
            throw new ArgumentException("不支持的分流条件");
        }

        var value = Atom(condition.Value);
        if ((condition.Kind is "IP-CIDR" or "SRC-IP-CIDR" && !IPNetwork.TryParse(value, out _)) ||
            (condition.Kind == "NETWORK" && value.ToUpperInvariant() is not ("UDP" or "TCP")) ||
            (condition.Kind == "UID" && !uint.TryParse(value, out _)))
        {
            throw new ArgumentException("请检查网段, 网络类型或用户编号");
        }

        var clause = condition.Kind + "," + value;
        return condition.Negate ? "NOT,((" + clause + "))" : clause;
    }
}
