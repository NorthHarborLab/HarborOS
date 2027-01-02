using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;

namespace MistyBerry.Ladder.Server.Tests;

/// <summary>
/// 通过内存控制通道及本地规则夹具验证节点入口归属查询, 全程不访问真实网络
/// </summary>
public sealed class LadderNodeLocationTests
{
    /// <summary>
    /// 提供可验证的最小站点文件, 保证归属查询仍需完整的版本对
    /// </summary>
    private static readonly byte[] Site = [10, 9, 10, 2, 67, 78, 18, 3, 18, 1, 97];

    /// <summary>
    /// 生成带一个网段的短消息, 只供夹具中的小于 128 位的前缀使用
    /// </summary>
    /// <param name="code">测试分类名称</param>
    /// <param name="network">网络地址</param>
    /// <param name="prefix">有效前缀位数</param>
    /// <returns>一段可直接拼接的原生分类消息</returns>
    private static byte[] Block(string code, string network, byte prefix)
    {
        var ip = IPAddress.Parse(network).GetAddressBytes();
        return [10, (byte)(8 + code.Length + ip.Length), 10, (byte)code.Length, .. Encoding.ASCII.GetBytes(code),
            18, (byte)(4 + ip.Length), 10, (byte)ip.Length, .. ip, 16, prefix];
    }

    /// <summary>
    /// 真实分类按最长前缀判定, 私用和运营商标签不参与判定且同层冲突保留未知
    /// </summary>
    [Fact]
    public void CountryUsesOnlyIsoGroupsAndLongestUnambiguousPrefix()
    {
        var index = new LadderGeoIndex([
            .. Block("US", "8.0.0.0", 8),
            .. Block("HK", "8.8.8.128", 25),
            .. Block("PRIVATE", "8.8.8.128", 26),
            .. Block("ZZ", "8.8.8.128", 26),
            .. Block("CA", "8.8.8.192", 26),
            .. Block("FR", "8.8.8.192", 26),
            .. Block("JP", "2400:3200:abcd:8000::", 49),
            .. Block("CN", "2400::", 12)
        ], Site);
        Assert.Equal("US", index.Country(IPAddress.Parse("8.8.8.127")));
        Assert.Equal("HK", index.Country(IPAddress.Parse("::ffff:8.8.8.129")));
        Assert.Empty(index.Country(IPAddress.Parse("8.8.8.192")));
        Assert.Equal("JP", index.Country(IPAddress.Parse("2400:3200:abcd:8000::1")));
        Assert.Equal("CN", index.Country(IPAddress.Parse("2400:3200:abcd:7fff::1")));
        Assert.Empty(index.Country(IPAddress.Parse("2600::1")));
    }

    /// <summary>
    /// 为指定本地版本写入夹具, 便于核实优先使用所选规则库且不修改草稿
    /// </summary>
    /// <param name="root">隔离的应用测试目录</param>
    /// <param name="tag">虚构的发布标签</param>
    /// <param name="code">对应测试网段的国家二字码</param>
    /// <returns>测试文件的配对摘要</returns>
    private static LadderGeoRelease Pair(string root, string tag, string code)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, "geodata", tag)).FullName;
        var ip = Block(code, "8.8.8.0", 24);
        var release = new LadderGeoRelease(tag, Convert.ToHexStringLower(SHA256.HashData(ip)),
            Convert.ToHexStringLower(SHA256.HashData(Site)));
        File.WriteAllBytes(Path.Combine(folder, "geoip.dat"), ip);
        File.WriteAllBytes(Path.Combine(folder, "geosite.dat"), Site);
        File.WriteAllBytes(Path.Combine(folder, "release.json"),
            JsonSerializer.SerializeToUtf8Bytes(release, LadderJsonContext.Default.LadderGeoRelease));
        return release;
    }

    /// <summary>
    /// 构造带有私有字段的虚构节点, 输出不能出现原始凭据
    /// </summary>
    /// <param name="host">示例域名或地址</param>
    /// <returns>仅包含最小展示和服务器字段的节点</returns>
    private static LadderNodeDto Node(string host) =>
        new(Guid.NewGuid().ToString("N"), "demo", "vless", host, 443, "", true, RawUri: "secret");

    /// <summary>
    /// 缺失或校验失败时仅展示真实地址, 已选版本优先于最新下载的完整版本
    /// </summary>
    /// <returns>在临时目录验证版本切换与无外部依赖的读取任务</returns>
    [Fact]
    public async Task PrefersSelectedVerifiedPairAndKeepsIpWithoutData()
    {
        var root = Directory.CreateTempSubdirectory("ladder-node-geo-");
        try
        {
            using var catalog = new LadderGeoCatalog(root.FullName, default);
            using var client = new HttpClient(new LocalDns());
            using var locations = new LadderNodeLocations(catalog, client);
            var profile = LadderStore.DefaultProfile() with { Nodes = [Node("8.8.8.8")] };
            var empty = await locations.ReadAsync(profile, default);
            Assert.Equal("", empty.Tag);
            Assert.Equal(new LadderNodeLocation(profile.Nodes[0].Id, "8.8.8.8", ""), Assert.Single(empty.Items));
            var selected = Pair(root.FullName, "202612280100", "US");
            var latest = Pair(root.FullName, "202612290100", "JP");
            var local = await locations.ReadAsync(profile, default);
            Assert.Equal(latest.Tag, local.Tag);
            Assert.Equal("JP", Assert.Single(local.Items).Country);
            var pinned = await locations.ReadAsync(profile with { Geo = selected }, default);
            Assert.Equal(selected.Tag, pinned.Tag);
            Assert.Equal("US", Assert.Single(pinned.Items).Country);
            var wire = JsonSerializer.Serialize(pinned, LadderLocationJson.Default.LadderLocationReply);
            Assert.DoesNotContain("secret", wire);
            Assert.Contains("\"country\":\"US\"", wire);
            var bad = await locations.ReadAsync(profile with { Geo = selected with { Ip = "" } }, default);
            Assert.Empty(bad.Tag);
            Assert.Equal(empty.Items, bad.Items);
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 核对只向内核固定查询路径发送合法域名, 模拟虚拟地址和不可用核心
    /// </summary>
    private sealed class LocalDns : HttpMessageHandler
    {
        /// <summary>
        /// 当前处理器记录的请求数, 用于验证相同节点和多窗口查询的合并
        /// </summary>
        private int _calls;

        /// <summary>
        /// 全部测试请求完成后的真实调用次数
        /// </summary>
        public int Calls => _calls;

        /// <summary>
        /// 按域名返回预设的双栈答复, 拒绝固定路由以外的所有访问
        /// </summary>
        /// <param name="request">指向测试内核的查询</param>
        /// <param name="cancellationToken">请求的超时与取消令牌</param>
        /// <returns>不建立网络连接的模拟响应</returns>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("http://localhost/dns/query", request.RequestUri!.GetLeftPart(UriPartial.Path));
            Interlocked.Increment(ref _calls);
            var body = request.RequestUri.Query switch
            {
                "?name=dual.test&type=A" => """{"Status":0,"Answer":[{"type":1,"data":"198.18.0.5"}]}""",
                "?name=dual.test&type=AAAA" => """{"Status":0,"Answer":[{"type":28,"data":"2400:3200::1"}]}""",
                "?name=bad.test&type=A" => """{"Status":0,"Answer":"bad"}""",
                "?name=down.test&type=A" => throw new HttpRequestException(),
                _ => throw new ArgumentException("出现未经允许的查询目标")
            };
            return Task.FromResult(new HttpResponseMessage { Content = new StringContent(body) });
        }
    }

    /// <summary>
    /// 双栈域名不展示虚拟地址, 未发布的停用节点和本机地址不触发解析, 单个错误保留其他结果
    /// </summary>
    /// <returns>通过内存替身核实实际发送目标和快照缓存的任务</returns>
    [Fact]
    public async Task ResolvesOnlyEligibleNamesWithBoundedLocalCoreQueries()
    {
        var root = Directory.CreateTempSubdirectory("ladder-node-dns-");
        try
        {
            using var catalog = new LadderGeoCatalog(root.FullName, default);
            var handler = new LocalDns();
            using var client = new HttpClient(handler);
            using var locations = new LadderNodeLocations(catalog, client);
            var profile = LadderStore.DefaultProfile() with
            {
                Nodes = [Node("dual.test"), Node("Dual.test"), Node("bad.test"), Node("down.test"),
                    Node("old.test") with { Available = false }, Node("127.0.0.1"), Node("198.19.1.2"),
                    Node("::ffff:100.64.0.1"), Node("nas.local"), Node("a.test&x"), Node("fc00::1")]
            };
            var result = await locations.ReadAsync(profile, default);
            Assert.Equal(profile.Nodes.Select(x => x.Id), result.Items.Select(x => x.Id));
            Assert.All(result.Items.Take(2), item => Assert.Equal("2400:3200::1", item.Ip));
            Assert.All(result.Items.Skip(2), item => Assert.Empty(item.Ip));
            Assert.Same(result, await locations.ReadAsync(profile, default));
            var settings = profile.Policy.Settings with { Dns = false };
            var disabled = await locations.ReadAsync(profile with
            {
                Version = 1, Policy = profile.Policy with { Settings = settings }
            }, default);
            Assert.All(disabled.Items, item => Assert.Empty(item.Ip));
            Assert.Equal(4, handler.Calls);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                locations.ReadAsync(profile, new CancellationToken(true)));
        }
        finally
        {
            root.Delete(true);
        }
    }
}
