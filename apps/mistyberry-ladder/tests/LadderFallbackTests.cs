using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace MistyBerry.Ladder.Server.Tests;

/// <summary>
/// 验证锁定应用不会继承普通规则的候选与全局直连许可
/// </summary>
public sealed class LadderFallbackTests
{
    /// <summary>
    /// 旧版缺少策略字段的草稿必须保留代理回退, 默认禁止直连
    /// </summary>
    [Fact]
    public void MissingFieldsDefaultToProxyOnly()
    {
        const string draft = """
            {"settings":{"tun":true,"mixedPort":17890,"resolver":"1.1.1.1","outbound":"Auto","exclusions":[]},
             "bindings":[{"name":"editor","path":"editor","outbound":"A"}],"rules":[],"groups":[]}
            """;
        var dto = JsonSerializer.Deserialize(draft, LadderJsonContext.Default.LadderPolicyDto)!;
        var policy = LadderMappers.ToEnginePolicy(dto);
        Assert.Equal("reject", policy.Settings.AllFailed);
        Assert.Equal("auto", policy.Bindings[0].Fallback);
        Assert.False(LadderNodeHealth.AllowsDirect(policy.Settings, policy.Bindings[0]));
    }

    /// <summary>
    /// 同一节点的不同绑定分别锁定和回退, 验证强制优先级, 组内约束及独立终止出口
    /// </summary>
    [Fact]
    public void LocksOverrideBroadRoutesEvenWhenDirectIsExplicitlyEnabled()
    {
        var nodes = new[] { "A", "B", "C" }.Select(id =>
            new LadderNode(id, id, "http", "proxy.example", 443, "", true, [])).ToArray();
        var policy = new LadderPolicy(new LadderSettings(true, false, true, true, 20171, "A", "1.1.1.1", [], AllFailed: "direct"),
            [new("wildcard", "safe*", "DIRECT", true), new("locked", "safe", "A", false, "locked", "direct"),
             new("local", "local", "region", false, "group", "reject")],
            [new("Auto", "url-test", ["A", "B", "C"]), new("region", "select", ["A", "B"])],
            [new("direct", true, true, [new LadderCondition("DOMAIN", "example.org", false)], "DIRECT")]);
        var request = new LadderRequest("preview", 1, "", "", policy, nodes);
        var config = LadderPolicyCompiler.Compile(request);
        var groups = config["proxy-groups"]!.AsArray().ToDictionary(g => g!["name"]!.ToString());
        var rules = config["rules"]!.AsArray().Select(x => x!.ToString()).ToArray();
        var locked = groups[rules.First(r => r.StartsWith("PROCESS-NAME,safe,", StringComparison.Ordinal)).Split(',')[2]]!;
        var local = groups[rules.First(r => r.StartsWith("PROCESS-NAME,local,", StringComparison.Ordinal)).Split(',')[2]]!;
        var global = groups[rules.First(r => r.StartsWith("MATCH,", StringComparison.Ordinal)).Split(',')[1]]!;
        Assert.Equal(new[] { "A" }, locked["proxies"]!.AsArray().Select(p => p!.ToString()));
        Assert.Equal(new[] { "region", "A", "B" }, local["proxies"]!.AsArray().Select(p => p!.ToString()));
        Assert.Equal("reject", Terminal(config, locked));
        Assert.Equal("reject", Terminal(config, local));
        Assert.Equal("direct", Terminal(config, global));
        Assert.True(Array.IndexOf(rules, "PROCESS-NAME,safe,REJECT") < Array.IndexOf(rules, "PROCESS-NAME-WILDCARD,safe*,DIRECT"));
        var probe = new LadderProbe("safe", "example.org", "", "", 443, "TCP", "");
        Assert.Equal("A", LadderPolicyEvaluator.Evaluate(policy, nodes, probe).Outbound);
    }

    /// <summary>
    /// 验证锁定节点在订阅更新后消失时仍能安全发布, 不转到同名组或默认直连
    /// </summary>
    [Fact]
    public void ExpiredLockFailsClosed()
    {
        var policy = new LadderPolicy(new LadderSettings(true, true, true, true, 17890, "DIRECT", "1.1.1.1", [], AllFailed: "direct"),
            [new("locked", "safe", "gone", false, "locked")], [new("gone", "fallback", ["B"])], []);
        var request = new LadderRequest("preview", 1, "", "", policy,
            [new LadderNode("B", "B", "http", "proxy.example", 443, "", true, [])]);
        var compiled = LadderPolicyCompiler.Compile(request);
        Assert.Contains(compiled["rules"]!.AsArray(), rule => rule!.ToString() == "PROCESS-NAME,safe,REJECT");
        var probe = new LadderProbe("safe", "example.org", "", "", 443, "TCP", "");
        Assert.Equal("REJECT", LadderPolicyEvaluator.Evaluate(policy, request.Nodes, probe).Outbound);
        Assert.Throws<ArgumentException>(() => LadderPolicyCompiler.Compile(request with
        {
            Policy = policy with { Settings = policy.Settings with { AllFailed = "bypass" } }
        }));
    }

    /// <summary>
    /// 订阅失效或删除后自动策略继续使用其余代理, 组内和锁定策略仍拒绝, 全删不能触发直连
    /// </summary>
    [Fact]
    public void MissingStaticMembersOnlyUseEligibleProxies()
    {
        var gone = Guid.NewGuid().ToString("N");
        var other = Guid.NewGuid().ToString("N");
        var policy = new LadderPolicy(new LadderSettings(false, false, false, false, 17890, gone, "1.1.1.1", [], AllFailed: "direct"),
            [new("locked", "pinned", gone, false, "locked"), new("local", "local", "jp", false, "group"),
             new("auto", "client", "jp")], [new("jp", "fallback", [gone]), new("Auto", "url-test", [other])],
            [new("block", true, true, [new LadderCondition("DOMAIN", "blocked.test", false)], "REJECT")]);
        var live = new LadderNode(other, "B", "http", "backup.test", 443, "", true, []);
        var probe = new LadderProbe("client", "example.org", "", "", 443, "TCP", "");
        foreach (var nodes in new LadderNode[][] { [live], [live, live with { Id = gone, Available = false }], [] })
        {
            var compiled = LadderPolicyCompiler.Compile(new LadderRequest("preview", 1, "", "", policy, nodes));
            var rules = compiled["rules"]!.AsArray().Select(r => r!.ToString()).ToArray();
            Assert.Contains("PROCESS-NAME,pinned,REJECT", rules);
            Assert.Contains("PROCESS-NAME,local,REJECT", rules);
            Assert.Contains("DOMAIN,blocked.test,REJECT", rules);
            var actual = LadderPolicyEvaluator.Evaluate(policy, nodes, probe);
            if (nodes.Length == 0)
            {
                Assert.Contains("PROCESS-NAME,client,REJECT", rules);
                Assert.Equal("MATCH,REJECT", rules[^1]);
                Assert.Empty(compiled["proxy-groups"]!.AsArray());
                Assert.Equal("REJECT", actual.Outbound);
            }
            else
            {
                var wrapper = Assert.Single(compiled["proxy-groups"]!.AsArray(), g => g!["type"]!.ToString() == "fallback");
                Assert.Equal("Auto", wrapper!["proxies"]![0]!.ToString());
                Assert.Contains("PROCESS-NAME,client," + wrapper["name"], rules);
                Assert.Contains("MATCH," + wrapper["name"], rules);
                Assert.Equal("Auto", actual.Outbound);
            }
        }
    }

    /// <summary>
    /// 从代理组引用中解析最后一项实际终止动作, 同时确保该动作不被测速剔除
    /// </summary>
    /// <param name="config">已编译的内核配置</param>
    /// <param name="group">应用或全局代理组</param>
    /// <returns>仅在候选全部故障后才会使用的内联终止类型</returns>
    private static string Terminal(JsonObject config, JsonNode group)
    {
        var provider = config["proxy-providers"]![group["use"]![0]!.ToString()]!;
        Assert.False(provider["health-check"]!["enable"]!.GetValue<bool>());
        Assert.Null(group["url"]);
        return provider["payload"]![0]!["type"]!.ToString();
    }
}
