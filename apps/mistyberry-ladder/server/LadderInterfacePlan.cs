using System.Net;
using System.Net.Sockets;

namespace MistyBerry.Ladder.Server;

/// <summary>
/// 描述一次网卡快捷配置预览
/// </summary>
/// <param name="Version">编辑起始草稿版本</param>
/// <param name="Name">网卡名</param>
/// <param name="Networks">用户勾选的保护网段</param>
/// <param name="Mode">网段保护, 对端分流或守护进程绑定</param>
/// <param name="Address">对端地址</param>
/// <param name="Port">对端端口</param>
/// <param name="Outbound">目标出口</param>
internal sealed record LadderInterfaceRequest(int Version, string Name, string[] Networks, string Mode, string Address, int Port, string Outbound);

/// <summary>
/// 在已读取的草稿副本上生成网卡策略, 不执行发布或主机路由操作
/// </summary>
internal static class LadderInterfacePlan
{
    /// <summary>
    /// 合并内核的固定保护网段和草稿追加的排除项
    /// </summary>
    /// <param name="settings">草稿设置</param>
    /// <returns>全部静态排除项</returns>
    internal static IPNetwork[] Exclusions(LadderSettingsDto settings) =>
        LadderPolicyCompiler.ProtectedRanges.Concat(settings.Exclusions).Select(IPNetwork.Parse).ToArray();

    /// <summary>
    /// 校验排除项是否完整覆盖目标网段
    /// </summary>
    /// <param name="ranges">排除网段</param>
    /// <param name="net">候选网段</param>
    /// <returns>是否已受保护</returns>
    internal static bool Covered(IEnumerable<IPNetwork> ranges, IPNetwork net) =>
        ranges.Any(x => x.PrefixLength <= net.PrefixLength && x.Contains(net.BaseAddress));

    /// <summary>
    /// 只复用单目标且严格限定端口和协议的已启用规则
    /// </summary>
    /// <param name="policy">草稿策略</param>
    /// <param name="cidr">单主机网段</param>
    /// <param name="port">目标端口</param>
    /// <returns>命中规则</returns>
    internal static IEnumerable<LadderRuleDto> Matches(LadderPolicyDto policy, string cidr, int port) =>
        policy.Rules.Where(r => r.Enabled && !r.General && r.MatchAll && r.Conditions.Length == 3 &&
            r.Conditions.All(c => !c.Negate) &&
            r.Conditions.Any(c => c.Kind == "IP-CIDR" && LadderPolicyPlan.Cidr(c.Value) == cidr) &&
            r.Conditions.Any(c => c.Kind == "NETWORK" && c.Value.Equals("udp", StringComparison.OrdinalIgnoreCase)) &&
            r.Conditions.Any(c => c.Kind == "DST-PORT" && c.Value == port.ToString()));

    /// <summary>
    /// 按所选网段和出站生成可由原有版本检查接口保存的策略
    /// </summary>
    /// <param name="profile">服务端当前草稿</param>
    /// <param name="input">本次选择</param>
    /// <returns>修改后的草稿策略</returns>
    internal static LadderPolicyDto Preview(LadderProfileDocument profile, LadderInterfaceRequest input)
    {
        if (profile.Version != input.Version)
        {
            throw new InvalidOperationException("ladder_conflict");
        }

        var policy = profile.Policy;
        ArgumentException.ThrowIfNullOrWhiteSpace(input.Name);
        ArgumentNullException.ThrowIfNull(input.Networks);
        if (input.Name.Length > 15 || input.Name.Any(char.IsControl) ||
            input.Mode is not ("protect" or "peer" or "tailscale") ||
            (input.Mode != "protect" && input.Outbound != "DIRECT" &&
             !policy.Groups.Any(g => g.Name == input.Outbound) && !profile.Nodes.Any(n => n.Available && n.Id == input.Outbound)))
        {
            throw new ArgumentException("网卡或出口无效");
        }

        var added = new List<IPNetwork>();
        var exclusions = Exclusions(policy.Settings);
        foreach (var text in input.Networks)
        {
            if (!IPNetwork.TryParse(text, out var range) || range.PrefixLength <= 1)
            {
                throw new ArgumentException("不能排除默认路由");
            }

            if (!Covered(exclusions, range) && !Covered(added, range))
            {
                added.Add(range);
            }
        }

        var settings = policy.Settings with { Exclusions = [.. policy.Settings.Exclusions, .. added.Select(x => x.ToString())] };
        policy = policy with { Settings = settings };
        if (input.Mode == "protect")
        {
            return policy;
        }

        if (input.Mode == "tailscale")
        {
            var bindings = policy.Bindings.ToList();
            var current = bindings.Where(x => x.Path == "tailscaled" || x.Path.EndsWith("/tailscaled", StringComparison.Ordinal)).ToArray();
            if (current.Length > 1 || current.Any(x => x.Outbound == "REJECT" || x.Fallback != "auto"))
            {
                throw new LadderException(409, "interface_binding", "请在应用分流中检查现有绑定");
            }

            if (current.Length == 0)
            {
                bindings.Add(new("Tailscale", "tailscaled", input.Outbound, true));
            }
            else
            {
                bindings[bindings.IndexOf(current[0])] = current[0] with { Forced = true, Outbound = input.Outbound };
            }

            return policy with { Bindings = bindings.ToArray() };
        }

        if (!IPAddress.TryParse(input.Address, out var ip) || ip.IsIPv4MappedToIPv6 || input.Address.Contains('%') ||
            (ip.AddressFamily == AddressFamily.InterNetwork && ip.ToString() != input.Address) || input.Port is < 1 or > 65535 ||
            ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) || ip.IsIPv6Multicast ||
            (ip.AddressFamily == AddressFamily.InterNetwork && ip.GetAddressBytes()[0] >= 224))
        {
            throw new LadderException(400, "interface_endpoint", "请填写完整的对端地址和端口");
        }

        var cidr = LadderPolicyPlan.Cidr(ip.ToString());
        var host = IPNetwork.Parse(cidr);
        var proxy = input.Outbound != "DIRECT";
        var exact = settings.Exclusions.Where(x => IPNetwork.Parse(x).Equals(host)).ToArray();
        if (proxy && (exclusions.Any(x => x.PrefixLength < host.PrefixLength && x.Contains(ip)) ||
            input.Networks.Any(x => IPNetwork.Parse(x).Contains(ip)) ||
            profile.Nodes.Any(n => IPAddress.TryParse(n.Server, out var server) && server.Equals(ip))))
        {
            throw new LadderException(409, "interface_overlap", "对端被更大的排除范围覆盖或与节点共用地址");
        }

        if (proxy && ip.AddressFamily == AddressFamily.InterNetworkV6 && !settings.Ipv6)
        {
            throw new LadderException(409, "interface_ipv6", "请先启用双栈接管");
        }

        var matches = Matches(policy, cidr, input.Port).ToArray();
        if (matches.Length > 1 || matches.Any(r => r.Outbound == "REJECT"))
        {
            throw new LadderException(409, "interface_rules", "存在重复或拒绝规则");
        }

        var rules = policy.Rules.ToList();
        var previous = matches.SingleOrDefault();
        var index = previous == null ? 0 : rules.IndexOf(previous);
        if (previous != null)
        {
            rules[index] = previous with { Outbound = input.Outbound };
        }
        else if (proxy || !Covered(exclusions, host))
        {
            var rule = new LadderRuleDto($"{input.Name} · WireGuard UDP", true, true,
                [new("NETWORK", "UDP", false), new("DST-PORT", input.Port.ToString(), false), new("IP-CIDR", cidr, false)],
                input.Outbound, Guid.NewGuid().ToString("N"));
            rules.Insert(0, rule);
        }

        if (proxy && exact.Length > 0)
        {
            settings = settings with { Exclusions = settings.Exclusions.Where(x => !exact.Contains(x)).ToArray() };
            // 同址的其他服务原先绕过 TUN, 移除主机排除时保留其直连出口
            if (!rules.Any(r => r.Enabled && !r.General && r.Outbound == "DIRECT" &&
                r.Conditions is [{ Kind: "IP-CIDR", Negate: false } c] && LadderPolicyPlan.Cidr(c.Value) == cidr))
            {
                rules.Insert(index + 1,
                    new($"{input.Name} · DIRECT", true, true, [new("IP-CIDR", cidr, false)], "DIRECT", Guid.NewGuid().ToString("N")));
            }
        }

        return policy with { Settings = settings, Rules = rules.ToArray() };
    }
}
