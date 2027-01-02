using System.Net;
using MistyBerry.Browser.Server;
using Xunit;

namespace MistyBerry.Browser.Tests;

/// <summary>
/// 验证出站目的地址归一化, 永久封禁优先级和授权匹配边界
/// </summary>
public sealed class IpSecurityGuardTests
{
    /// <summary>
    /// 即使授权回调无条件允许, 回环, 链路本地, 云元数据与嵌入地址也不得进入授权阶段
    /// </summary>
    /// <param name="ip">禁止出站的 IPv4 或 IPv6 地址</param>
    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("127.0.0.0")]
    [InlineData("127.0.0.1")]
    [InlineData("127.255.255.255")]
    [InlineData("::")]
    [InlineData("::1")]
    [InlineData("169.254.0.0")]
    [InlineData("169.254.169.254")]
    [InlineData("169.254.255.255")]
    [InlineData("100.100.100.200")]
    [InlineData("fe80::")]
    [InlineData("febf:ffff::1")]
    [InlineData("fd00:ec2::254")]
    [InlineData("::ffff:127.0.0.9")]
    [InlineData("::ffff:169.254.169.254")]
    [InlineData("::ffff:100.100.100.200")]
    [InlineData("64:ff9b::7f00:1")]
    [InlineData("64:ff9b::a9fe:a9fe")]
    [InlineData("64:ff9b::6464:64c8")]
    [InlineData("64:ff9b:1::7f00:1")]
    [InlineData("2002:7f00:1::")]
    [InlineData("2001:0::80ff:fffe")]
    [InlineData("ff02::1")]
    [InlineData("255.255.255.255")]
    public void AbsoluteDenyPrecedesGrants(string ip)
    {
        var decision = IpSecurityGuard.EvaluateEndpoint(IPAddress.Parse(ip), 443,
            (_, _) => throw new InvalidOperationException("Forbidden address reached grant lookup"));
        Assert.False(decision.Allowed);
        Assert.Equal(IpAccessClassification.UnconditionallyBlocked, decision.Classification);
        Assert.Equal("ssrf_blocked_address", decision.ReasonCode);
        Assert.False(IpSecurityGuard.TryValidateIntranetGrantTarget(ip, [443], out _, out _));
    }

    /// <summary>
    /// 默认拒绝私网与组网段, 仅以归一化地址和实际端口查验授权
    /// </summary>
    /// <param name="ip">受限的原始目标地址</param>
    /// <param name="normalized">授权匹配所使用的地址</param>
    [Theory]
    [InlineData("10.1.2.3", "10.1.2.3")]
    [InlineData("172.16.0.0", "172.16.0.0")]
    [InlineData("172.31.255.255", "172.31.255.255")]
    [InlineData("192.168.0.1", "192.168.0.1")]
    [InlineData("100.64.0.0", "100.64.0.0")]
    [InlineData("100.127.255.255", "100.127.255.255")]
    [InlineData("fc00::1", "fc00::1")]
    [InlineData("fd7a:115c:a1e0::1", "fd7a:115c:a1e0::1")]
    [InlineData("::ffff:192.168.42.1", "192.168.42.1")]
    [InlineData("64:ff9b::a00:1", "10.0.0.1")]
    [InlineData("64:ff9b::6440:1", "100.64.0.1")]
    public void IntranetRequiresExactAddressAndPort(string ip, string normalized)
    {
        var address = IPAddress.Parse(ip);
        Assert.Equal("intranet_grant_required", IpSecurityGuard.EvaluateEndpoint(address, 443).ReasonCode);
        var allowed = IpSecurityGuard.EvaluateEndpoint(address, 8443,
            (resolved, port) => resolved.Equals(IPAddress.Parse(normalized)) && port == 8443);
        Assert.True(allowed.Allowed);
        Assert.Equal(IpAccessClassification.IntranetRestricted, allowed.Classification);
        Assert.False(IpSecurityGuard.EvaluateEndpoint(address, 22, (_, _) => true).Allowed);
    }

    /// <summary>
    /// 验证组网段与私网边界之外的公网地址仅能使用允许的网页端口
    /// </summary>
    /// <param name="ip">未落入保留段的地址</param>
    [Theory]
    [InlineData("100.63.255.255")]
    [InlineData("100.128.0.0")]
    [InlineData("172.15.255.255")]
    [InlineData("172.32.0.0")]
    [InlineData("::ffff:8.8.8.8")]
    [InlineData("64:ff9b::808:808")]
    [InlineData("2606:4700:4700::1111")]
    public void PublicWebPortsOnly(string ip)
    {
        var address = IPAddress.Parse(ip);
        Assert.True(IpSecurityGuard.EvaluateEndpoint(address, 443).Allowed);
        Assert.False(IpSecurityGuard.EvaluateEndpoint(address, 0).Allowed);
        Assert.False(IpSecurityGuard.EvaluateEndpoint(address, 81, (_, _) => true).Allowed);
        Assert.False(IpSecurityGuard.EvaluateEndpoint(address, 65536).Allowed);
    }

    /// <summary>
    /// 验证非整字节前缀, 地址族隔离与大小写无关的精确域名匹配
    /// </summary>
    [Fact]
    public void MatchesOnlyTheGrantedHostOrNetwork()
    {
        Assert.True(IpSecurityGuard.MatchesHostOrCidr("100.64.0.0/10", "host", IPAddress.Parse("::ffff:100.127.3.2")));
        Assert.True(IpSecurityGuard.MatchesHostOrCidr("::ffff:192.168.1.0/120", "host", IPAddress.Parse("192.168.1.2")));
        Assert.True(IpSecurityGuard.MatchesHostOrCidr("64:ff9b::a00:0/104", "host", IPAddress.Parse("10.0.0.1")));
        Assert.False(IpSecurityGuard.MatchesHostOrCidr("100.64.0.0/10", "host", IPAddress.Parse("100.128.0.0")));
        Assert.True(IpSecurityGuard.MatchesHostOrCidr("fd01:2::/63", "host", IPAddress.Parse("fd01:2:0:1::1")));
        Assert.False(IpSecurityGuard.MatchesHostOrCidr("fd01:2::/63", "host", IPAddress.Parse("10.0.0.1")));
        Assert.True(IpSecurityGuard.MatchesHostOrCidr("intranet.test", "Intranet.TEST", IPAddress.Parse("10.0.0.1")));
        Assert.False(IpSecurityGuard.MatchesHostOrCidr("intranet.test", "notintranet.test", IPAddress.Parse("10.0.0.1")));
    }

    /// <summary>
    /// 拒绝过宽或越界的网段, 回环主机和不适合网页访问的高风险端口
    /// </summary>
    /// <param name="target">不可授权的目标或配合高危端口的私网目标</param>
    /// <param name="port">拟申请的 TCP 端口</param>
    [Theory]
    [InlineData("10.0.0.0/0", 443)]
    [InlineData("192.168.1.0/8", 443)]
    [InlineData("100.64.0.0/9", 443)]
    [InlineData("::ffff:192.168.1.0/24", 443)]
    [InlineData("192.168.0.0/33", 443)]
    [InlineData("127.0.0.0/8", 80)]
    [InlineData("x.localhost", 80)]
    [InlineData("localhost.", 80)]
    [InlineData("10.1.0.0/16", 22)]
    [InlineData("10.1.0.0/16", 65536)]
    [InlineData("8.8.8.8", 80)]
    [InlineData("fd00::/6", 80)]
    public void RejectsUnsafeGrants(string target, int port)
    {
        Assert.False(IpSecurityGuard.TryValidateIntranetGrantTarget(target, [port], out _, out _));
    }

    /// <summary>
    /// 仅纯虚拟地址域名允许补查, 不替换字面量或包含内网记录的混合结果
    /// </summary>
    [Fact]
    public void VirtualDnsOnlyReplacesSyntheticNames()
    {
        var fake = IPAddress.Parse("198.18.0.120");
        Assert.True(VirtualDns.RequiresLookup("example.com", [fake, IPAddress.Parse("198.19.1.2")]));
        Assert.False(VirtualDns.RequiresLookup("example.com", [fake, IPAddress.Loopback]));
        Assert.False(VirtualDns.RequiresLookup("example.com", [IPAddress.Parse("8.8.8.8")]));
        Assert.False(VirtualDns.RequiresLookup("198.18.0.120", [fake]));
        Assert.False(VirtualDns.RequiresLookup("printer.LOCAL.", [fake]));
        Assert.False(VirtualDns.RequiresLookup("router", [fake]));
        Assert.False(IpSecurityGuard.EvaluateEndpoint(fake, 443).Allowed);
    }
}
