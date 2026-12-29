using Xunit;

namespace Harbor.Ladder.Server.Tests;

/// <summary>
/// 验证内核标识和解析策略的发布边界
/// </summary>
public sealed class LadderNetworkTests
{
    /// <summary>
    /// 创建包含分类和精确域名的测试草稿
    /// </summary>
    /// <returns>只用文档域名且不发起请求的策略</returns>
    private static LadderPolicy Policy() =>
        new(new LadderSettings(false, false, true, true, 20171, "DIRECT", "223.5.5.5", [], DesktopProxy: true),
            [], [], [], [], new LadderDnsPolicy(["223.5.5.5"], ["1.1.1.1"],
                [new("GEOSITE", "cn", ["119.29.29.29"], "DIRECT"),
                 new("DOMAIN", "test.example", ["1.1.1.1"], "DIRECT")],
                new LadderDnsOptions(["tls://dns.example"], ["223.5.5.5"], ["https://dns.example/dns-query"],
                    ["+.example.org"], ["+.lan"], "arc")));

    /// <summary>
    /// 旧桌面开关即使已保存也不能重新发布端口, 默认内核稳定
    /// </summary>
    [Fact]
    public void LegacySettingsNeverAdvertiseDesktopProxy()
    {
        var compiled = LadderPolicyCompiler.Compile(new LadderRequest("preview", 1, "", "", Policy(), []));
        Assert.False(compiled["harbor-ladder-desktop"]!.GetValue<bool>());
        Assert.Equal("mihomo", compiled["harbor-ladder-engine"]!.ToString());
        Assert.Equal(1, compiled["harbor-ladder-schema"]!.GetValue<int>());
    }

    /// <summary>
    /// 扩展内核仅可通过受限名称选择
    /// </summary>
    /// <param name="name">不可作为内核标识的输入</param>
    [Theory]
    [InlineData("../bin")]
    [InlineData("/root")]
    [InlineData("xray --help")]
    [InlineData("")]
    public void EngineRejectsPaths(string name)
    {
        var policy = Policy() with { Engine = name };
        Assert.Throws<ArgumentException>(() => LadderPolicyCompiler.Compile(new LadderRequest("preview", 1, "", "", policy, [])));
    }

    /// <summary>
    /// 分类解析优先级和运行时配置与预览一致
    /// </summary>
    [Fact]
    public void AdvancedDnsAndGeoSelectors()
    {
        var policy = Policy();
        var compiled = LadderPolicyCompiler.Compile(new LadderRequest("preview", 1, "", "", policy, []));
        var dns = compiled["dns"]!;
        Assert.Equal("arc", dns["cache-algorithm"]!.ToString());
        Assert.Equal("tls://dns.example", dns["direct-nameserver"]![0]!.ToString());
        Assert.Equal("223.5.5.5", dns["proxy-server-nameserver"]![0]!.ToString());
        Assert.Equal("+.lan", dns["fake-ip-filter"]![0]!.ToString());
        Assert.Equal("+.example.org", dns["fallback-filter"]!["domain"]![0]!.ToString());
        Assert.Equal("119.29.29.29", dns["nameserver-policy"]!["geosite:cn"]![0]!.ToString());
        var probe = new LadderProbe("", "test.example", "", "", 443, "tcp", "");
        Assert.StartsWith("DOMAIN ·", LadderPolicyEvaluator.DnsPreview(policy, probe, (_, _) => true));
        Assert.StartsWith("GEOSITE ·", LadderPolicyEvaluator.DnsPreview(policy, probe with { Host = "test.cn" }, (_, _) => true));
    }

    /// <summary>
    /// 高级解析字段不能注入出口或隐式规则
    /// </summary>
    [Fact]
    public void RejectsInvalidDnsOptions()
    {
        var policy = Policy();
        var dns = policy.DnsPolicy!;
        var options = dns.Options!;
        foreach (var invalid in new[]
        {
            options with { Direct = ["https://example.org#Auto"] },
            options with { Fallback = [] },
            options with { Bypass = ["geosite:cn"] },
            options with { Cache = "custom" }
        })
        {
            var input = policy with { DnsPolicy = dns with { Options = invalid } };
            Assert.Throws<ArgumentException>(() => LadderPolicyCompiler.Compile(new LadderRequest("preview", 1, "", "", input, [])));
        }
    }
}
