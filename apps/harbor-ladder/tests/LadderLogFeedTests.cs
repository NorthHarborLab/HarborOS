using System.Net;
using System.Text;
using Xunit;

namespace MistyBerry.Ladder.Server.Tests;

/// <summary>
/// 验证日志订阅在高并发短连接, 无效帧和多窗口级别变化下保持有界与脱敏
/// </summary>
public sealed class LadderLogFeedTests
{
    /// <summary>
    /// 提供空的本地响应, 防止测试读到宿主上的实际流量
    /// </summary>
    private sealed class EmptyLogSource : HttpMessageHandler
    {
        /// <summary>
        /// 确认订阅路径固定为完整调试流并模拟核心断线
        /// </summary>
        /// <param name="request">待发送的固定日志请求</param>
        /// <param name="cancellationToken">测试订阅取消信号</param>
        /// <returns>无额外事件的成功响应</returns>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("/logs?level=debug", request.RequestUri?.PathAndQuery);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    /// <summary>
    /// 验证重复请求逐条记录, 过滤级别不影响其他窗口, 损坏和超长行不泄露凭据
    /// </summary>
    /// <returns>日志解析和窗口读取完成的任务</returns>
    [Fact]
    public async Task KeepsShortConnectionsAndRedactsSecretsBeforeFiltering()
    {
        using var client = new HttpClient(new EmptyLogSource());
        using var feed = new LadderLogFeed(client);
        var lines = new[]
        {
            "not JSON", new string('?', 12000) + """{"type":"debug","payload":"overflow"}""",
            """{"type":"info","payload":"[TCP] source --> example.test:443 match Match using Auto"}""",
            """{"type":"info","payload":"[TCP] source --> example.test:443 match Match using Auto"}""",
            """{"type":"debug","payload":"[DNS] https://test.invalid/feed?key=hidden Authorization: Bearer hidden"}""",
            """{"type":"warning","payload":"[UDP] socks5://name:password@proxy.invalid token=hidden"}""",
            """{"type":"error","payload":"api_key=hidden"}"""
        };
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(string.Join('\n', lines) + "\n"));
        await feed.ConsumeAsync(input, CancellationToken.None);
        var debug = feed.Read("", 0, "debug");
        Assert.Equal(5, debug.Entries.Length);
        Assert.Equal(debug.Entries[0].Message, debug.Entries[1].Message);
        Assert.NotEqual(debug.Entries[0].Id, debug.Entries[1].Id);
        Assert.All(debug.Entries, item =>
        {
            Assert.DoesNotContain("hidden", item.Message);
            Assert.DoesNotContain("password", item.Message);
        });
        var warnings = feed.Read("", 0, "warning");
        Assert.Equal(["warning", "error"], warnings.Entries.Select(x => x.Level));
        Assert.Empty(feed.Read(debug.Stream, debug.Cursor, "debug").Entries);
        Assert.Throws<ArgumentException>(() => feed.Read("", 0, "verbose"));
    }

    /// <summary>
    /// 突发日志覆盖最旧记录时返回精确缺口, 分页后窗口游标不重复
    /// </summary>
    /// <returns>模拟突发流量并验证增量读取完成的任务</returns>
    [Fact]
    public async Task ReportsOverwrittenEntriesAndPaginatesInOrder()
    {
        using var client = new HttpClient(new EmptyLogSource());
        using var feed = new LadderLogFeed(client);
        var initial = feed.Read("", 0, "info");
        var frame = """{"type":"info","payload":"[TCP] connected"}""" + "\n";
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(frame, 1100))));
        await feed.ConsumeAsync(input, CancellationToken.None);
        var first = feed.Read(initial.Stream, initial.Cursor, "info");
        Assert.Equal(76, first.Missed);
        Assert.True(first.More);
        Assert.Equal(128, first.Entries.Length);
        var second = feed.Read(first.Stream, first.Cursor, "info");
        Assert.Equal(0, second.Missed);
        Assert.Equal(first.Entries[^1].Id + 1, second.Entries[0].Id);
        Assert.Empty(feed.Read("", 0, "error").Entries);
    }
}
