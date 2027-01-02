using Xunit;

namespace MistyBerry.Ladder.Server.Tests;

/// <summary>
/// 验证内核标识和解析策略的发布边界
/// </summary>
public sealed class LadderNetworkTests
{
    /// <summary>
    /// 验证旧版分享链接和显式 UDP 开关从导入到运行配置的完整转换, 保留手动指定的封包格式
    /// </summary>
    /// <param name="query">不带问号的分享链接查询参数</param>
    /// <param name="udp">预期的 UDP 开关</param>
    /// <param name="encoding">预期的封包格式, 空引用表示不应写入该字段</param>
    [Theory]
    [InlineData("flow=xtls-rprx-vision&type=tcp", true, "xudp")]
    [InlineData("type=ws", true, null)]
    [InlineData("flow=xtls-rprx-vision&udp=false", false, null)]
    [InlineData("udp=0&flow=xtls-rprx-vision", false, null)]
    [InlineData("udp=1&packetEncoding=packetaddr", true, "packetaddr")]
    [InlineData("UDP=True&packet-encoding=xudp", true, "xudp")]
    [InlineData("flow=xtls-rprx-vision&packetEncoding=", true, "")]
    public void VlessUdpOptionsSurviveImport(string query, bool udp, string? encoding)
    {
        var link = $"vless://00000000-0000-4000-8000-000000000001@proxy.example:443?{query}#test";
        var (nodes, skipped) = LadderLogic.ParseNodes(link, "test");
        Assert.Empty(skipped);
        var node = LadderMappers.ToEngineNode(Assert.Single(nodes));
        var compiled = LadderPolicyCompiler.Compile(new LadderRequest("preview", 1, "", "", Policy(), [node]));
        var proxy = Assert.Single(compiled["proxies"]!.AsArray())!;
        Assert.Equal(udp, proxy["udp"]!.GetValue<bool>());
        Assert.Equal(encoding, proxy["packet-encoding"]?.GetValue<string>());
    }

    /// <summary>
    /// 无法识别或重复的开关不得回退到启用 UDP, 错误信息不得回显链接凭据
    /// </summary>
    /// <param name="query">包含非法或冲突开关的查询参数</param>
    [Theory]
    [InlineData("udp=invalid")]
    [InlineData("udp=false&UDP=true")]
    public void InvalidVlessUdpFailsClosed(string query)
    {
        var (nodes, _) = LadderLogic.ParseNodes($"vless://example-secret@proxy.example:443?{query}", "test");
        var error = Assert.Throws<ArgumentException>(() => LadderMappers.ToEngineNode(Assert.Single(nodes)));
        Assert.DoesNotContain("example-secret", error.Message);
    }

    /// <summary>
    /// 确保 VLESS 的隐式 UDP 默认值不会扩展至其他协议
    /// </summary>
    [Fact]
    public void TrojanKeepsExistingTransportDefaults()
    {
        var (nodes, _) = LadderLogic.ParseNodes("trojan://example@proxy.example:443", "test");
        var proxy = LadderPolicyCompiler.CompileNode(LadderMappers.ToEngineNode(Assert.Single(nodes)));
        Assert.False(proxy.ContainsKey("udp"));
        Assert.False(proxy.ContainsKey("packet-encoding"));
    }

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
        Assert.False(compiled["mistyberry-ladder-desktop"]!.GetValue<bool>());
        Assert.Equal("mihomo", compiled["mistyberry-ladder-engine"]!.ToString());
        Assert.Equal(1, compiled["mistyberry-ladder-schema"]!.GetValue<int>());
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
