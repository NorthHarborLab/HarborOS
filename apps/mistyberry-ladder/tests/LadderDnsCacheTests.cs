using System.Net;
using System.Text;
using Xunit;

namespace MistyBerry.Ladder.Server.Tests;

/// <summary>
/// 以可控时钟和本地替身验证缓存复用, 失效, 内核操作及被动观测的隔离
/// </summary>
public sealed class LadderDnsCacheTests
{
    /// <summary>
    /// 测试时间只按显式操作推进, 不依赖墙上时钟或主机时区
    /// </summary>
    private sealed class Clock : TimeProvider
    {
        /// <summary>
        /// 当前场景从固定起点流逝的秒数
        /// </summary>
        internal int Seconds { get; set; }

        /// <summary>
        /// 用固定的世界时解析示例日志
        /// </summary>
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

        /// <summary>
        /// 读取场景中的世界时
        /// </summary>
        /// <returns>测试起点加已推进秒数</returns>
        public override DateTimeOffset GetUtcNow() =>
            new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(Seconds);

        /// <summary>
        /// 为剩余寿命提供可复现的单调时钟读数
        /// </summary>
        /// <returns>从测试起点经过的时钟周期数</returns>
        public override long GetTimestamp() => Seconds * TimestampFrequency;
    }

    /// <summary>
    /// 内存模拟 Mihomo 控制通道, 一律禁止发出真实 DNS 或 HTTP 请求
    /// </summary>
    private sealed class Resolver : HttpMessageHandler
    {
        /// <summary>
        /// 本场景内所有实际询问内核的次数
        /// </summary>
        internal int Queries { get; private set; }

        /// <summary>
        /// 模拟只有收到 204 才清理成功
        /// </summary>
        internal bool AcceptFlush { get; set; }

        /// <summary>
        /// 在响应返回前插入一次并发操作
        /// </summary>
        internal Action? BeforeReply { get; set; }

        /// <summary>
        /// 只接受预期的本地操作, 返回包含别名和双栈地址的虚构回答
        /// </summary>
        /// <param name="request">待核实的固定本地路径</param>
        /// <param name="cancellationToken">本批查询的取消信号</param>
        /// <returns>不包含任何用户数据的控制通道应答</returns>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("localhost", request.RequestUri!.Host);
            if (request.Method == HttpMethod.Post)
            {
                Assert.Equal("/cache/dns/flush", request.RequestUri.PathAndQuery);
                return Task.FromResult(new HttpResponseMessage(AcceptFlush ? HttpStatusCode.NoContent : HttpStatusCode.NotFound));
            }

            Assert.Equal(HttpMethod.Get, request.Method);
            if (request.RequestUri.PathAndQuery == "/logs?level=debug")
            {
                return Task.FromResult(new HttpResponseMessage { Content = new StringContent("") });
            }

            Assert.Equal("/dns/query", request.RequestUri.AbsolutePath);
            Queries++;
            BeforeReply?.Invoke();
            var text = request.RequestUri.Query switch
            {
                "?name=alias.test&type=A" => """
                    {"Status":0,"Answer":[{"type":5,"TTL":5,"data":"dest.test."},
                     {"type":1,"TTL":300,"data":"8.8.4.4"},{"type":28,"TTL":30,"data":"2001:4860::1"}]}
                    """,
                "?name=alias.test&type=AAAA" => """{"Status":0,"Answer":[{"type":28,"TTL":90,"data":"2001:4860::1"}]}""",
                "?name=zero.test&type=A" => """{"Status":0,"Answer":[{"type":1,"TTL":0,"data":"8.8.4.4"}]}""",
                "?name=missing.test&type=A" => """{"Status":0,"Answer":[{"type":1,"data":"8.8.4.4"}]}""",
                "?name=negative.test&type=A" => """{"Status":3,"Answer":[{"type":1,"TTL":90,"data":"8.8.4.4"}]}""",
                "?name=partial.test&type=A" => """{"Status":0,"TC":true,"Answer":[{"type":1,"TTL":90,"data":"8.8.4.4"}]}""",
                _ => throw new ArgumentException("非预期查询")
            };
            return Task.FromResult(new HttpResponseMessage { Content = new StringContent(text) });
        }
    }

    /// <summary>
    /// 同名查询折叠大小写并复用最短别名有效期, 删除单条不会误删另一地址族
    /// </summary>
    /// <returns>在确定时钟上验证过期, 局部清理及应用清空的任务</returns>
    [Fact]
    public async Task ReusesAnswersUntilShortestTtlAndEvictsByTypeAsync()
    {
        var origin = new Resolver();
        using var client = new HttpClient(origin);
        var clock = new Clock();
        using var cache = new LadderDnsCache(client, time: clock);
        var answer = await cache.ResolveAsync("Alias.test", "A", default);
        Assert.False(answer.Cached);
        Assert.Equal("8.8.4.4", Assert.Single(answer.Addresses));
        Assert.Equal(5, answer.Ttl);
        clock.Seconds = 3;
        var again = await cache.ResolveAsync("alias.test", "A", default);
        Assert.True(again.Cached);
        Assert.Equal(2, again.Ttl);
        Assert.Equal(1, Assert.Single(cache.Read().Items).Hits);
        Assert.Equal(1, origin.Queries);
        await cache.ResolveAsync("alias.test", "AAAA", default);
        clock.Seconds = 5;
        Assert.Equal("AAAA", Assert.Single(cache.Read().Items).Type);
        Assert.False((await cache.ResolveAsync("alias.test", "A", default)).Cached);
        cache.Remove(new LadderDnsKey("alias.test", "A"));
        Assert.True((await cache.ResolveAsync("alias.test", "AAAA", default)).Cached);
        Assert.Equal(3, origin.Queries);
        cache.Remove(null);
        Assert.Empty(cache.Read().Items);
    }

    /// <summary>
    /// 禁止内部域名和 URL 拼接, 无有效期, 失败和截断记录均不能加入复用列表
    /// </summary>
    /// <returns>确认无上游替换或错误缓存的任务</returns>
    [Fact]
    public async Task RejectsUnsafeNamesAndAvoidsUnknownOrZeroLifetimeAsync()
    {
        var origin = new Resolver();
        using var client = new HttpClient(origin);
        using var cache = new LadderDnsCache(client);
        foreach (var name in new[] { "intranet", "nas.local", "home.lan", "10.0.0.1", "a.test&token=x", "https://a.test" })
        {
            await Assert.ThrowsAsync<ArgumentException>(() => cache.ResolveAsync(name, "A", default));
        }

        await Assert.ThrowsAsync<ArgumentException>(() => cache.ResolveAsync("alias.test", "TXT", default));
        Assert.Equal(0, origin.Queries);
        foreach (var name in new[] { "zero.test", "missing.test", "negative.test", "partial.test" })
        {
            Assert.False((await cache.ResolveAsync(name, "A", default)).Cached);
            Assert.Equal(0, (await cache.ResolveAsync(name, "A", default)).Ttl);
        }

        Assert.Equal(8, origin.Queries);
        Assert.Empty(cache.Read().Items);
    }

    /// <summary>
    /// 清空失败时保留本地结果, 成功或切换内核之后不接受旧请求重新填入
    /// </summary>
    /// <returns>检查清理协议, 会话隔离和并发失效的任务</returns>
    [Fact]
    public async Task RequiresEngineAcknowledgementAndInvalidatesLateRepliesAsync()
    {
        var origin = new Resolver();
        using var client = new HttpClient(origin);
        long session = 1;
        using var cache = new LadderDnsCache(client, () => session);
        await cache.ResolveAsync("alias.test", "A", default);
        await Assert.ThrowsAsync<HttpRequestException>(() => cache.FlushAsync(default));
        Assert.Single(cache.Read().Items);
        origin.AcceptFlush = true;
        await cache.FlushAsync(default);
        Assert.Empty(cache.Read().Items);
        origin.BeforeReply = () => cache.Remove(null);
        await cache.ResolveAsync("alias.test", "A", default);
        Assert.Empty(cache.Read().Items);
        origin.BeforeReply = null;
        await cache.ResolveAsync("alias.test", "A", default);
        session++;
        Assert.False((await cache.ResolveAsync("alias.test", "A", default)).Cached);
        session = 0;
        Assert.False(cache.Read().Available);
        Assert.Empty(cache.Read().Items);
        await Assert.ThrowsAsync<HttpRequestException>(() => cache.FlushAsync(default));
    }

    /// <summary>
    /// 核实原生命中仅来自被动观察, 不主动重查业务域名, 不把日志当成 DNS 回答
    /// </summary>
    /// <returns>解析模拟 Mihomo 事件并验证过期清理的任务</returns>
    [Fact]
    public async Task NativeHitsAreReadOnlyObservationsAsync()
    {
        var origin = new Resolver();
        using var client = new HttpClient(origin);
        var clock = new Clock();
        using var cache = new LadderDnsCache(client, time: clock);
        using var feed = new LadderLogFeed(client);
        const string events = """
            {"type":"debug","payload":"[DNS] cache hit alias.test --> [1.1.1.1] A, expire at 2025-01-01 00:00:20"}
            {"type":"debug","payload":"[DNS] cache hit alias.test --> [1.1.1.1] A, expire at 2025-01-01 00:00:20"}
            {"type":"debug","payload":"[DNS] cache hit wrong.test --> [invalid] A, expire at 2025-01-01 00:00:20"}
            {"type":"debug","payload":"[DNS] cache hit old.test --> [1.2.3.4] A, expire at 2024-12-31 23:59:59"}
            {"type":"debug","payload":"[DNS] alias.test --> [1.1.1.1] A from udp://localhost"}
            """;
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(events + "\n"));
        await feed.ConsumeAsync(input, default);
        var record = Assert.Single(cache.Read(feed).Items);
        Assert.Equal("alias.test", record.Host);
        Assert.Equal(2, record.Hits);
        Assert.Equal(20, record.Ttl);
        Assert.Empty(cache.Read().Items);
        Assert.Equal(0, origin.Queries);
        Assert.Equal("8.8.4.4", Assert.Single((await cache.ResolveAsync("alias.test", "A", default)).Addresses));
        clock.Seconds = 20;
        Assert.Empty(cache.Read(feed).Items);
        Assert.Equal(1, origin.Queries);
    }

    /// <summary>
    /// 真实节点归属读取复用管理页结果, 逐条删除应同步失效节点视图
    /// </summary>
    /// <returns>通过临时离线规则目录验证共享生命周期的任务</returns>
    [Fact]
    public async Task LocationsConsumeTheManagedCacheAndRespectDeletionAsync()
    {
        var root = Directory.CreateTempSubdirectory("ladder-dns-results-");
        try
        {
            var origin = new Resolver();
            using var client = new HttpClient(origin);
            using var cache = new LadderDnsCache(client);
            using var catalog = new LadderGeoCatalog(root.FullName, default);
            using var locations = new LadderNodeLocations(catalog, client, cache);
            var profile = LadderStore.DefaultProfile() with
            {
                Nodes = [new(Guid.NewGuid().ToString("N"), "node", "vless", "alias.test", 443, "", true)]
            };
            await cache.ResolveAsync("alias.test", "A", default);
            Assert.Equal("8.8.4.4", Assert.Single((await locations.ReadAsync(profile, default)).Items).Ip);
            Assert.Equal(1, origin.Queries);
            Assert.Equal(1, Assert.Single(cache.Read().Items).Hits);
            cache.Remove(new LadderDnsKey("alias.test", "A"));
            await locations.ReadAsync(profile, default);
            Assert.Equal(2, origin.Queries);
        }
        finally
        {
            root.Delete(true);
        }
    }
}
