using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace MistyBerry.Ladder.Server.Tests;

/// <summary>
/// 使用本地 V2Ray 消息验证版本选择和离线试算, 不依赖真实订阅或网络
/// </summary>
public sealed class LadderGeoTests
{
    /// <summary>
    /// 同一版本的测试网段, 两个前缀均跨越字节边界
    /// </summary>
    private static readonly byte[] Ip = Field(10, [
        .. Field(10, "CN"u8),
        .. Field(18, [.. Field(10, [192, 0, 2, 128]), 16, 25]),
        .. Field(18, [.. Field(10, [0x20, 1, 0x0d, 0xb8, 0xab, 0xcd, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]), 16, 49])
    ]);

    /// <summary>
    /// 混合四种域名模式的单个分组, 仅根域条目带属性且关键词省略默认类型字段
    /// </summary>
    private static readonly byte[] Site = Field(10, [
        .. Field(10, "GFW"u8),
        .. Field(18, [8, 3, .. Field(18, "only.test"u8)]),
        .. Field(18, [8, 2, .. Field(18, "tree.test"u8), .. Field(26, Field(10, "ads"u8))]),
        .. Field(18, Field(18, "needle"u8)),
        .. Field(18, [8, 1, .. Field(18, "^r[0-9]+\\.test$"u8)])
    ]);

    /// <summary>
    /// 测试夹具精确对应的版本和摘要对
    /// </summary>
    private static readonly LadderGeoRelease Release = new("202612290100",
        Convert.ToHexStringLower(SHA256.HashData(Ip)), Convert.ToHexStringLower(SHA256.HashData(Site)));

    /// <summary>
    /// 包装单字节长度的 protobuf 消息字段, 防止夹具超出此编码范围
    /// </summary>
    /// <param name="key">字段编号和线类型编码后的字节</param>
    /// <param name="payload">内容不超过 127 字节的嵌套消息或字符串</param>
    /// <returns>带字段键和长度前缀的字节序列</returns>
    private static byte[] Field(byte key, ReadOnlySpan<byte> payload)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(payload.Length, 127);
        return [key, (byte)payload.Length, .. payload];
    }

    /// <summary>
    /// 只接受同一正式版本中的精确文件名及完整摘要, 不跨版本补齐缺少的资产
    /// </summary>
    [Fact]
    public void ParseRequiresBothAssetsFromOneStableRelease()
    {
        var ip = $$"""{"name":"geoip.dat","digest":"sha256:{{Release.Ip.ToUpperInvariant()}}"}""";
        var site = $$"""{"name":"geosite.dat","digest":"sha256:{{Release.Site}}"}""";
        var releases = $$"""
            [
              {"tag_name":"202612290102","draft":false,"prerelease":false,"assets":[{{ip}}]},
              {"tag_name":"202612290101","draft":false,"prerelease":false,"assets":[{{site}}]},
              {"tag_name":"202612290100","draft":false,"prerelease":false,"assets":[{{site}},{{ip}}]},
              {"tag_name":"202612290059","draft":true,"prerelease":false,"assets":[{{ip}},{{site}}]},
              {"tag_name":"202612290058","draft":false,"prerelease":true,"assets":[{{ip}},{{site}}]},
              {"tag_name":"../invalid","draft":false,"prerelease":false,"assets":[{{ip}},{{site}}]}
            ]
            """;
        var body = System.Text.Encoding.UTF8.GetBytes(releases);
        Assert.Equal(Release, Assert.Single(LadderGeoCatalog.Parse(body)));
        var invalid = releases.Replace("geosite.dat", "geosite.dat.sha256sum", StringComparison.Ordinal);
        Assert.Throws<InvalidDataException>(() => LadderGeoCatalog.Parse(System.Text.Encoding.UTF8.GetBytes(invalid)));
    }

    /// <summary>
    /// 单个资产来自另一份语法仍有效的数据时必须拒绝整对文件, 两份原件仍可加载
    /// </summary>
    [Fact]
    public void VerifyRejectsMismatchedAssets()
    {
        var otherIp = Ip.ToArray();
        var otherSite = Site.ToArray();
        otherIp[4] = (byte)'A';
        otherSite[4] = (byte)'A';
        Assert.Throws<InvalidDataException>(() => LadderGeoCatalog.Verify(Release, otherIp, Site));
        Assert.Throws<InvalidDataException>(() => LadderGeoCatalog.Verify(Release, Ip, otherSite));
        var index = LadderGeoCatalog.Verify(Release, Ip, Site);
        Assert.Equal(2, index.Counts["GEOIP,cn"]);
        Assert.Equal(4, index.Counts["GEOSITE,gfw"]);
        Assert.Equal(1, index.Counts["GEOSITE,gfw@ads"]);
    }

    /// <summary>
    /// 拒绝长度超过剩余字节或变长整数未结束的消息, 不保留半份分类
    /// </summary>
    [Fact]
    public void InvalidMessageCannotBeIndexed()
    {
        Assert.Throws<InvalidDataException>(() => new LadderGeoIndex(Ip, Site[..^1]));
        Assert.Throws<InvalidDataException>(() => new LadderGeoIndex([10, 128], Site));
    }

    /// <summary>
    /// 根据原始域名类型判断主机, 属性只筛选带标记的条目
    /// </summary>
    /// <param name="group">分类名称及可选属性</param>
    /// <param name="host">不触发真实解析的测试域名</param>
    /// <param name="expected">空值表示缺少上下文或分类</param>
    [Theory]
    [InlineData("gfw", "only.test", true)]
    [InlineData("gfw", "www.only.test", false)]
    [InlineData("gfw", "tree.test", true)]
    [InlineData("gfw", "a.b.tree.test", true)]
    [InlineData("gfw", "notree.test", false)]
    [InlineData("gfw", "a-needle-b.test", true)]
    [InlineData("gfw", "r42.test", true)]
    [InlineData("gfw", "xr42.test", false)]
    [InlineData("GFW@ADS", "a.tree.test", true)]
    [InlineData("gfw@ads", "only.test", false)]
    [InlineData("gfw@ads", "r42.test", false)]
    [InlineData("gfw", "", null)]
    [InlineData("missing", "tree.test", null)]
    public void DomainMatchesByTypeAndAttribute(string group, string host, bool? expected)
    {
        var index = new LadderGeoIndex(Ip, Site);
        var probe = new LadderProbe("", host, "", "", 443, "tcp", "");
        Assert.Equal(expected, index.Match(new LadderCondition("GEOSITE", group, false), probe));
    }

    /// <summary>
    /// 验证双栈非整字节网段的首尾地址和相邻网段, 缺少地址时不将域名当成地址
    /// </summary>
    /// <param name="address">待试算的 IPv4 或 IPv6 字符串</param>
    /// <param name="expected">可判定时的命中结果, 缺少地址时为空</param>
    [Theory]
    [InlineData("192.0.2.127", false)]
    [InlineData("192.0.2.128", true)]
    [InlineData("192.0.2.255", true)]
    [InlineData("2001:db8:abcd:7fff::1", true)]
    [InlineData("2001:db8:abcd:8000::1", false)]
    [InlineData("", null)]
    public void MatchUsesAddressPrefixes(string address, bool? expected)
    {
        var index = new LadderGeoIndex(Ip, Site);
        var probe = new LadderProbe("", "tree.test", address, "", 443, "tcp", "");
        Assert.Equal(expected, index.Match(new LadderCondition("GEOIP", "cn", false), probe));
    }

    /// <summary>
    /// 草稿必须引用本地已校验版本的真实分类和属性, 已停用的规则不阻止切换版本
    /// </summary>
    [Fact]
    public void DraftRejectsMissingCategoriesAndVersions()
    {
        var root = Directory.CreateTempSubdirectory("ladder-geo-");
        try
        {
            using var catalog = new LadderGeoCatalog(root.FullName, default);
            var dir = Directory.CreateDirectory(Path.Combine(root.FullName, "geodata", Release.Tag)).FullName;
            File.WriteAllBytes(Path.Combine(dir, "release.json"),
                JsonSerializer.SerializeToUtf8Bytes(Release, LadderJsonContext.Default.LadderGeoRelease));
            File.WriteAllBytes(Path.Combine(dir, "geoip.dat"), Ip);
            Assert.Empty(catalog.Status(null).Local);
            File.WriteAllBytes(Path.Combine(dir, "geosite.dat"), Site);
            Assert.Equal(Release, catalog.Resolve(Release.Tag));

            var rule = new LadderRuleDto("匹配域名", true, true, [new("GEOSITE", "gfw@ads", false)], "REJECT");
            var draft = LadderStore.DefaultProfile().Policy with { Rules = [rule] };
            catalog.Validate(draft, Release);
            Assert.Equal("geo_missing", Assert.Throws<LadderException>(() => catalog.Validate(draft, null)).ErrorCode);
            foreach (var condition in new LadderConditionDto[] { new("GEOIP", "us", false), new("GEOSITE", "gfw@other", false) })
            {
                var missing = rule with { Conditions = [condition] };
                var invalid = draft with { Rules = [rule, missing] };
                var error = Assert.Throws<LadderException>(() => catalog.Validate(invalid, Release));
                Assert.Equal(409, error.StatusCode);
                Assert.Equal("geo_missing", error.ErrorCode);
                catalog.Validate(draft with { Rules = [rule, missing with { Enabled = false }] }, Release);
            }
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 日更激活仅接受旧配置匹配的完整数据, 重放或并发编辑不会被覆盖
    /// </summary>
    /// <returns>隔离的数据库和离线地理库验证任务</returns>
    [Fact]
    public async Task ScheduledActivationRequiresConfirmedPairAndVersion()
    {
        var root = Directory.CreateTempSubdirectory("ladder-scheduled-");
        try
        {
            var path = root.FullName;
            using var store = new LadderStore(path);
            await store.InitializeAsync(default);
            var current = await store.ReadProfileAsync(default);
            var previous = Release with { Tag = "202612280100" };
            var original = await store.SaveProfileAsync(current.Version, current with { Geo = previous }, default);
            var tag = Directory.CreateDirectory(Path.Combine(path, "geodata", Release.Tag)).FullName;
            File.WriteAllBytes(Path.Combine(tag, "release.json"),
                JsonSerializer.SerializeToUtf8Bytes(Release, LadderJsonContext.Default.LadderGeoRelease));
            File.WriteAllBytes(Path.Combine(tag, "geoip.dat"), Ip);
            File.WriteAllBytes(Path.Combine(tag, "geosite.dat"), Site);
            string[] args = ["--geo-commit", original.Version.ToString(System.Globalization.CultureInfo.InvariantCulture),
                previous.Tag, previous.Ip, previous.Site, Release.Tag, Release.Ip, Release.Site];
            var stale = args.ToArray();
            stale[1] = "0";
            Assert.Equal("deferred", await LadderGeoUpdate.RunAsync(path, stale, default));
            var corrupt = args.ToArray();
            corrupt[6] = new string('f', 64);
            await Assert.ThrowsAsync<InvalidDataException>(() => LadderGeoUpdate.RunAsync(path, corrupt, default));
            Assert.Equal(previous, (await store.ReadProfileAsync(default)).Geo);
            Assert.Equal("updated", await LadderGeoUpdate.RunAsync(path, args, default));
            var updated = await store.ReadProfileAsync(default);
            Assert.Equal(original.Version + 1, updated.Version);
            Assert.Equal(Release, updated.Geo);
            Assert.Equal("deferred", await LadderGeoUpdate.RunAsync(path, args, default));
            LadderGeoUpdate.Set(path, false);
            Assert.Equal("disabled", await LadderGeoUpdate.RunAsync(path, args, default));
        }
        finally
        {
            root.Delete(true);
        }
    }
}
