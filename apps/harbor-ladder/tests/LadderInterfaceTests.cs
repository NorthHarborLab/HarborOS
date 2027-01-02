using System.Text.Json;
using Xunit;

namespace MistyBerry.Ladder.Server.Tests;

/// <summary>
/// 验证虚拟网卡识别与快捷分流的草稿边界
/// </summary>
public sealed class LadderInterfaceTests
{
    /// <summary>
    /// 创建包含两个独立公网对端的测试档案
    /// </summary>
    /// <returns>只用于测试的草稿</returns>
    private static LadderProfileDocument Draft() => new(37, [new("node", "node", "http", "proxy.example", 443, "", true)], [],
        new(new(true, true, false, false, 17890, "DIRECT", "1.1.1.1", ["203.0.113.8/32", "203.0.113.9/32"]),
            [], [new("Auto", "select", ["node"])], []), []);

    /// <summary>
    /// 创建单对端代理请求
    /// </summary>
    /// <returns>选中内网保护和外层 UDP 出口的请求</returns>
    private static LadderInterfaceRequest Request() => new(37, "wg1", ["11.0.0.0/24"], "peer", "203.0.113.8", 51820, "Auto");

    /// <summary>
    /// 识别改名网卡与旁路由, 过滤物理接口和容器端口
    /// </summary>
    [Fact]
    public void DetectLinksAndExitNodes()
    {
        using var snapshot = JsonDocument.Parse("""
            {"interfaces":[{"name":"office","isUp":true,"kind":"wireguard"},
            {"name":"tailscale0","isUp":true,"kind":"tun"},{"name":"eth0","kind":"physical"},
            {"name":"veth1","kind":"veth"},{"name":"ladder0","kind":"tun"},
            {"name":"tun0","isUp":false,"kind":"tun"},{"name":"docker0","isUp":true,"kind":"bridge"}],
            "routes":[{"interfaceName":"office","destination":"11.0.0.0/24"},
            {"interfaceName":"tailscale0","destination":"100.65.1.1"},{"interfaceName":"tailscale0","destination":"0.0.0.0/1"},
            {"interfaceName":"tailscale0","destination":"10.0.0.0/24"},{"interfaceName":"docker0","destination":"172.17.0.0/16"},
            {"interfaceName":"tailscale0","destination":"fd7a:115c:a1e0::1"},{"interfaceName":"tun0","destination":"default"},
            {"interfaceName":"office","destination":"2001:db8::/48"}]}
            """);
        var devices = LadderInterfaces.Parse(Draft().Policy, snapshot.RootElement);
        Assert.Equal(4, devices.Length);
        var wg = Assert.Single(devices, d => d.Kind == "wireguard");
        Assert.True(wg.Up);
        Assert.Equal(["11.0.0.0/24", "2001:db8::/48"], wg.Missing);
        var ts = Assert.Single(devices, d => d.Kind == "tailscale");
        Assert.True(ts.DefaultRoute);
        Assert.Equal(["100.64.0.0/10"], ts.Missing);
        Assert.Equal(3, ts.Networks.Length);
        Assert.True(Assert.Single(devices, d => d.Kind == "tun").DefaultRoute);
        Assert.Empty(Assert.Single(devices, d => d.Kind == "bridge").Missing);
    }

    /// <summary>
    /// 对端结果不得包含密钥或空端点, 仅精确规则可展示为现有出口
    /// </summary>
    [Fact]
    public void RedactPeerKeys()
    {
        using var raw = JsonDocument.Parse("""
            {"interfaces":[{"name":"wg1","kind":"wireguard","isUp":true,
              "wireGuard":{"peers":[{"publicKey":"private-marker","endpoint":"203.0.113.8:51820","latestHandshakeUnixSec":111},
              {"publicKey":"other"},{"endpoint":"[2001:db8::1]:12345"}]}}],"routes":[]}
            """);
        var devices = LadderInterfaces.Parse(Draft().Policy, raw.RootElement);
        var peers = Assert.Single(devices).Peers;
        Assert.Equal(111, peers[0].Handshake);
        Assert.Equal(2, peers.Length);
        Assert.Equal("excluded", peers[0].Outbound);
        Assert.Equal("2001:db8::1", peers[1].Address);
        Assert.DoesNotContain("private-marker", JsonSerializer.Serialize(devices, LadderJsonContext.Default.LadderInterfaceArray));
        var updated = LadderInterfacePlan.Preview(Draft(), Request());
        Assert.Equal("Auto", LadderInterfaces.Parse(updated, raw.RootElement)[0].Peers[0].Outbound);
    }

    /// <summary>
    /// 校验网卡快捷策略保持其他网段, 端口和已有规则标识不变并可重复保存
    /// </summary>
    [Fact]
    public void ProxyOnlyWireGuardDatagrams()
    {
        var draft = Draft();
        var policy = LadderInterfacePlan.Preview(draft, Request());
        Assert.Equal(["203.0.113.9/32", "11.0.0.0/24"], policy.Settings.Exclusions);
        Assert.Empty(draft.Policy.Rules);
        var engine = LadderMappers.ToEnginePolicy(policy);
        LadderNode[] nodes = [new("node", "node", "http", "proxy.example", 443, "", true, [])];
        var config = LadderPolicyCompiler.Compile(new("preview", 37, "", "", engine, nodes));
        var rules = config["rules"]!.AsArray().Select(r => r!.ToString()).ToArray();
        Assert.StartsWith("AND,((NETWORK,UDP),(DST-PORT,51820),(IP-CIDR,203.0.113.8/32)),", rules[3]);
        Assert.Equal("IP-CIDR,203.0.113.8/32,DIRECT", rules[5]);
        Assert.Contains("11.0.0.0/24", config["tun"]!["route-exclude-address"]!.ToString());
        var next = draft with { Policy = policy };
        var again = LadderInterfacePlan.Preview(next, Request());
        Assert.Equal(policy.Rules, again.Rules);
        Assert.Equal(policy.Settings.Exclusions, again.Settings.Exclusions);
        var direct = LadderInterfacePlan.Preview(next, Request() with { Outbound = "DIRECT" });
        Assert.Equal(policy.Rules[0].Id, direct.Rules[0].Id);
        Assert.Equal("DIRECT", direct.Rules[0].Outbound);
        Assert.Equal(policy.Rules[1], direct.Rules[1]);
    }

    /// <summary>
    /// 校验冲突排除, 错误地址, 版本过期或默认路由不会变成宽泛放行
    /// </summary>
    [Fact]
    public void RejectUnsafeChanges()
    {
        var draft = Draft();
        foreach (var request in new[]
        {
            Request() with { Address = "10.0.0.1" }, Request() with { Address = "203.1" },
            Request() with { Port = 0 }, Request() with { Networks = ["203.0.113.0/24"] }
        })
        {
            Assert.Throws<LadderException>(() => LadderInterfacePlan.Preview(draft, request));
        }

        Assert.Throws<InvalidOperationException>(() => LadderInterfacePlan.Preview(draft, Request() with { Version = 1 }));
        Assert.Throws<ArgumentException>(() => LadderInterfacePlan.Preview(draft, Request() with { Networks = ["::/1"] }));
        var policy = LadderInterfacePlan.Preview(draft, Request());
        var reject = policy.Rules[0] with { Outbound = "REJECT" };
        Assert.Throws<LadderException>(() => LadderInterfacePlan.Preview(draft with { Policy = policy with { Rules = [reject] } }, Request()));
    }

    /// <summary>
    /// 保护组网路由并复用已有进程路径, 不重复添加内建排除项
    /// </summary>
    [Fact]
    public void PreserveTailscaleBinding()
    {
        var draft = Draft();
        var policy = draft.Policy with { Bindings = [new("Tailscale", "/usr/sbin/tailscaled", "Auto")] };
        var updated = LadderInterfacePlan.Preview(draft with { Policy = policy },
            new(37, "tailscale0", ["100.64.0.0/10", "fd7a:115c:a1e0::/48"], "tailscale", "", 0, "DIRECT"));
        Assert.Equal(new LadderAppBindingDto("Tailscale", "/usr/sbin/tailscaled", "DIRECT", true), Assert.Single(updated.Bindings));
        Assert.Equal(["203.0.113.8/32", "203.0.113.9/32", "100.64.0.0/10"], updated.Settings.Exclusions);
    }
}
