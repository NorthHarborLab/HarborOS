using System.Text.Json.Nodes;
using Xunit;

namespace MistyBerry.Ladder.Server.Tests;

/// <summary>
/// 验证测速隔离, 代理回退顺序和无出口时的拒绝语义
/// </summary>
public sealed class LadderHealthTests
{
    /// <summary>
    /// 构造不需要真实凭据且不会由测试发起连接的节点
    /// </summary>
    /// <param name="id">测试用节点名称</param>
    /// <param name="available">订阅是否仍包含该节点</param>
    /// <returns>本地未发布的虚拟节点</returns>
    private static LadderNode Node(string id, bool available = true) =>
        new(id, id, "http", "proxy.example", 443, "", available, []);

    /// <summary>
    /// 校验规则, 绑定和 DNS 引用同一节点时共用故障切换组, 子组全失效时使用自动组
    /// </summary>
    [Fact]
    public void RoutesReuseHealthCheckedBackupsWithoutDirectFallback()
    {
        var policy = new LadderPolicy(new LadderSettings(true, true, true, true, 17890, "Japan", "1.1.1.1", []),
            [new("Browser", "/bin/browser", "A")],
            [new("Auto", "url-test", ["A", "B", "C"]), new("Japan", "url-test", ["A", "B"]),
                new("__ladder_0", "select", ["A", "B", "gone"])],
            [new("pin", true, true, [new LadderCondition("DOMAIN", "test.example", false)], "A"),
                new("manual", true, true, [new LadderCondition("DOMAIN", "manual.example", false)], "__ladder_0")],
            [], new LadderDnsPolicy(["1.1.1.1"], ["1.1.1.1"],
                [new LadderDnsRule("DOMAIN", "dns.example", ["1.1.1.1"], "A")]));
        var compiled = LadderPolicyCompiler.Compile(new LadderRequest("preview", 1, "", "", policy,
            [Node("A"), Node("B"), Node("C"), Node("gone", false)]));
        var groups = compiled["proxy-groups"]!.AsArray().ToDictionary(g => g!["name"]!.ToString());
        foreach (var group in groups.Values)
        {
            Assert.False(group!["lazy"]!.GetValue<bool>());
            Assert.Equal(30, group["interval"]!.GetValue<int>());
            Assert.Equal(3000, group["timeout"]!.GetValue<int>());
            Assert.Equal(1, group["max-failed-times"]!.GetValue<int>());
            Assert.Equal("REJECT", group["empty-fallback"]!.ToString());
            Assert.DoesNotContain(group["proxies"]!.AsArray(), n => n!.ToString() is "DIRECT" or "gone");
        }

        var rules = compiled["rules"]!.AsArray().Select(r => r!.ToString()).ToArray();
        var pinned = rules.First(r => r.StartsWith("DOMAIN,test.example,", StringComparison.Ordinal)).Split(',')[2];
        Assert.Equal("fallback", groups[pinned]!["type"]!.ToString());
        Assert.Equal(new[] { "A", "Auto", "B", "C" }, groups[pinned]!["proxies"]!.AsArray().Select(n => n!.ToString()));
        Assert.Contains("PROCESS-PATH,/bin/browser," + pinned, rules);
        Assert.Contains("DOMAIN,test.example,REJECT", rules);
        Assert.Equal("1.1.1.1#" + pinned, compiled["dns"]!["nameserver-policy"]!["dns.example"]![0]!.ToString());
        var manual = rules.First(r => r.StartsWith("DOMAIN,manual.example,", StringComparison.Ordinal)).Split(',')[2];
        Assert.Equal(new[] { "__ladder_0", "A", "B", "Auto", "C" },
            groups[manual]!["proxies"]!.AsArray().Select(n => n!.ToString()));
        var japan = rules.First(r => r.StartsWith("MATCH,", StringComparison.Ordinal)).Split(',')[1];
        Assert.Equal(new[] { "Japan", "A", "B", "Auto", "C" }, groups[japan]!["proxies"]!.AsArray().Select(n => n!.ToString()));
        Assert.Equal("MATCH,REJECT", rules[^1]);
    }

    /// <summary>
    /// 未创建组时仍探测未使用节点, 订阅耗尽后不会生成空组或绕过拒绝
    /// </summary>
    [Fact]
    public void UngroupedNodesAreCheckedAndRemovedSubscriptionsStayBlocked()
    {
        var policy = new LadderPolicy(new LadderSettings(false, false, false, false, 20171, "A", "1.1.1.1", []),
            [], [], []);
        var request = new LadderRequest("preview", 1, "", "", policy, [Node("A"), Node("B")]);
        var groups = LadderPolicyCompiler.Compile(request)["proxy-groups"]!.AsArray();
        var backup = Assert.Single(groups, g => g!["type"]!.ToString() == "url-test");
        var pinned = Assert.Single(groups, g => g!["type"]!.ToString() == "fallback");
        Assert.Equal(new[] { "A", "B" }, backup!["proxies"]!.AsArray().Select(n => n!.ToString()));
        Assert.Equal(backup["name"]!.ToString(), pinned!["proxies"]![1]!.ToString());
        var unavailable = LadderPolicyCompiler.Compile(request with { Nodes = [Node("A", false)] });
        Assert.Empty(unavailable["proxy-groups"]!.AsArray());
        Assert.Equal("MATCH,REJECT", unavailable["rules"]!.AsArray()[^1]!.ToString());
    }

    /// <summary>
    /// 验证故障标记覆盖旧延迟, 同时区分未完成首次测速的节点和代理组
    /// </summary>
    [Fact]
    public void HealthSignalsExcludeInternalGroupsAndRespectFailedProbes()
    {
        var proxies = JsonNode.Parse("""
            {
              "11111111111111111111111111111111":{"alive":false,"history":[{"delay":88}]},
              "22222222222222222222222222222222":{"alive":true,"history":[{"delay":0},{"delay":28}]},
              "33333333333333333333333333333333":{"alive":true,"history":[]},
              "Auto":{"alive":false,"history":[{"delay":0}]}
            }
            """)!.AsObject();
        var delays = LadderNodeHealth.Delays(proxies);
        Assert.Equal(2, delays.Count);
        Assert.Equal(0, delays["11111111111111111111111111111111"]);
        Assert.Equal(28, delays["22222222222222222222222222222222"]);
    }
}
