using System.Text.Json.Nodes;

namespace MistyBerry.Ladder.Server;

/// <summary>
/// 将周期探测和故障切换交由独立运行的代理内核, 不需要桌面在线或反复发布配置
/// </summary>
internal static class LadderNodeHealth
{
    /// <summary>
    /// 手动测速和自动检查必须共用目标, 内核按测试地址隔离健康状态
    /// </summary>
    internal const string TestUrl = "https://www.gstatic.com/generate_204";

    /// <summary>
    /// 单次 HTTPS 探测上限, 单位为毫秒
    /// </summary>
    internal const int TimeoutMs = 3000;

    /// <summary>
    /// 只输出节点的当前健康信号, 无探测记录时不伪造失败, 零值表示内核已判定不可用
    /// </summary>
    /// <param name="proxies">内核返回的出站快照, 含内置节点和内部代理组</param>
    /// <returns>以节点标识为键的延迟毫秒表</returns>
    internal static Dictionary<string, int> Delays(JsonObject proxies)
    {
        var delays = new Dictionary<string, int>();
        foreach (var (id, proxy) in proxies)
        {
            if (!Guid.TryParseExact(id, "N", out _) || proxy?["all"] != null)
            {
                continue;
            }

            if (proxy?["alive"]?.GetValue<bool>() == false)
            {
                delays[id] = 0;
            }
            else if (proxy?["history"] is JsonArray { Count: > 0 } history)
            {
                delays[id] = history[^1]?["delay"]?.GetValue<int>() ?? 0;
            }
        }

        return delays;
    }

    /// <summary>
    /// 为已通过校验的成员构造探测组, 空组不可隐式转为直连
    /// </summary>
    /// <param name="name">组名或编译器生成的内部名称</param>
    /// <param name="mode">内核分配策略</param>
    /// <param name="members">保留优先级的非空出站集合</param>
    /// <param name="hidden">是否隐藏仅供回退使用的内部组</param>
    /// <returns>可直接加入内核配置的代理组</returns>
    internal static JsonObject Pool(string name, string mode, IEnumerable<string> members, bool hidden = false)
    {
        return new JsonObject
        {
            ["name"] = name, ["type"] = mode, ["hidden"] = hidden,
            ["proxies"] = new JsonArray(members.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray()),
            ["url"] = TestUrl, ["interval"] = 30, ["lazy"] = false, ["timeout"] = TimeoutMs,
            ["expected-status"] = "204", ["max-failed-times"] = 1, ["empty-fallback"] = "REJECT"
        };
    }

    /// <summary>
    /// 解析单个绑定的全失效策略, 锁定节点无条件禁止直连
    /// </summary>
    /// <param name="settings">全局设置</param>
    /// <param name="binding">应用绑定, 普通规则和域名解析传空</param>
    /// <returns>代理候选全部失效后是否能使用直连</returns>
    internal static bool AllowsDirect(LadderSettings settings, LadderAppBinding? binding)
    {
        return binding?.Fallback != "locked" && (binding?.AllFailed is null or "inherit"
            ? settings.AllFailed == "direct"
            : binding.AllFailed == "direct");
    }

    /// <summary>
    /// 为实际使用的出站按候选范围和终止策略分别创建回退组, 不改写用户草稿
    /// </summary>
    /// <param name="policy">完整分流策略</param>
    /// <param name="steps">包含系统保护和默认出口的决策清单</param>
    /// <param name="nodes">包含已失效订阅节点的索引</param>
    /// <param name="groups">追加周期测速及回退组的目标数组</param>
    /// <param name="targets">普通规则及域名解析的出站映射</param>
    /// <param name="providers">仅添加固定类型且不访问远端的终止出口</param>
    /// <returns>按应用路径索引的独立回退出口, 同一目标的普通规则不受影响</returns>
    internal static Dictionary<string, string> AddFallbacks(LadderPolicy policy, LadderStep[] steps,
        Dictionary<string, LadderNode> nodes, JsonArray groups, Dictionary<string, string> targets, JsonObject providers)
    {
        var available = nodes.Values.Where(x => x.Available).Select(x => x.Id).ToArray();
        var names = targets.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sequence = 0;
        string NextName()
        {
            string name;
            do
            {
                name = "__ladder_" + sequence++;
            }
            while (!names.Add(name));
            return name;
        }

        // Mihomo 的 fallback 在所有成员离线时返回首项, empty-fallback 只处理没有成员的情况
        // 把最后动作放进独立的内联集合, 不用被封锁的测速站点判断直连或拒绝是否可用
        var terminals = new Dictionary<bool, string>();
        string Terminal(bool direct)
        {
            if (terminals.TryGetValue(direct, out var existing))
            {
                return existing;
            }

            var name = NextName();
            providers[name] = new JsonObject
            {
                ["type"] = "inline",
                ["payload"] = new JsonArray(new JsonObject
                {
                    ["name"] = direct ? "DIRECT" : "REJECT", ["type"] = direct ? "direct" : "reject"
                }),
                ["health-check"] = new JsonObject { ["enable"] = false }
            };
            terminals.Add(direct, name);
            return name;
        }

        var plain = new Dictionary<string, string>(targets, StringComparer.OrdinalIgnoreCase);
        var pools = policy.Groups.ToDictionary(g => g.Name, StringComparer.OrdinalIgnoreCase);
        var auto = pools.GetValueOrDefault("Auto");
        var preferred = auto != null && plain[auto.Name] != "REJECT" ? auto.Name : null;
        string? backup = null;
        if (preferred != null && auto is { Mode: "url-test" } && auto.Members.ToHashSet().IsSupersetOf(available))
        {
            backup = auto.Name;
        }
        else if (available.Length > 0)
        {
            backup = NextName();
            groups.Add((JsonNode)Pool(backup, "url-test", available, true));
        }

        var compiled = new Dictionary<(string Primary, string Scope, bool Direct), string>();
        string Resolve(string output, LadderAppBinding? binding)
        {
            var scope = binding?.Fallback ?? "auto";
            // 订阅删除或更换了节点时, 严格锁定不能被同名组或其他默认出口接管
            if (scope == "locked" && nodes.GetValueOrDefault(output)?.Available != true)
            {
                return "REJECT";
            }

            if (!plain.TryGetValue(LadderPolicyCompiler.Atom(output), out var primary))
            {
                if (!Guid.TryParseExact(output, "N", out _))
                {
                    throw new ArgumentException("出口不存在或已删除, 请先更改引用它的策略");
                }

                primary = "REJECT";
            }

            // 已撤回节点和空组仍可使用其余代理, 删除全部静态候选不能触发直连
            if (primary == "REJECT" && !output.Equals("REJECT", StringComparison.OrdinalIgnoreCase)
                && scope == "auto" && backup != null)
            {
                primary = preferred ?? backup;
            }

            if (primary is "DIRECT" or "REJECT")
            {
                return primary;
            }

            var direct = AllowsDirect(policy.Settings, binding);
            var key = (primary, scope, direct);
            if (compiled.TryGetValue(key, out var existing))
            {
                return existing;
            }

            var candidates = new List<string> { primary };
            if (pools.TryGetValue(primary, out var group))
            {
                // 手动组不会跳过已选成员, 自动组首轮探测也可能早于成员测试结束
                candidates.AddRange(group.Members.Where(id => nodes.GetValueOrDefault(id)?.Available == true));
            }

            if (scope == "auto")
            {
                if (preferred != null)
                {
                    candidates.Add(preferred);
                }

                if (backup != null)
                {
                    candidates.Add(backup);
                }

                // 组探测可能暂时落后于成员探测, 执行终止动作前必须检查所有候选
                candidates.AddRange(available);
            }

            var name = NextName();
            var pool = Pool(name, "fallback", candidates.Distinct(), true);
            // 不向 use 集合注册探测任务, proxies 使用 Mihomo 默认的同一 204 检测地址
            pool.Remove("url");
            pool["use"] = new JsonArray(Terminal(direct));
            groups.Add((JsonNode)pool);
            compiled.Add(key, name);
            return name;
        }

        var routes = new Dictionary<string, string>();
        foreach (var step in steps.Where(s => s.Rule.Enabled))
        {
            var output = step.Rule.Outbound;
            var resolved = Resolve(output, step.Binding);
            if (step.Binding != null)
            {
                routes.Add(step.Binding.Path, resolved);
            }
            else
            {
                targets[output] = resolved;
            }
        }

        foreach (var rule in policy.DnsPolicy?.Rules ?? [])
        {
            ArgumentNullException.ThrowIfNull(rule);
            targets[rule.Outbound] = Resolve(rule.Outbound, null);
        }

        return routes;
    }
}
