using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk.Testing;
using MistyBerry.Browser.Server;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Browser.Tests;

/// <summary>
/// 经回环网关和真实私库验证探索舱, 公网和图形单元全部使用离线替身
/// </summary>
public sealed partial class BrowserEndpointTests
{
    /// <summary>
    /// 验证合法分享在请求体边界可以写入, 多一个字节时拒绝解析
    /// </summary>
    /// <param name="path">桌面或移动分享接口</param>
    /// <returns>请求体限额验证任务</returns>
    [Theory]
    [InlineData("/scout")]
    [InlineData("/scout/share")]
    public async Task ScoutBodyLimitAppliesBeforeBinding(string path)
    {
        const string body = """{"action":"share","kind":"text","text":"boundary"}""";
        foreach (var length in new[] { 768 * 1024, 768 * 1024 + 1 })
        {
            using var request = MistyBerryTestCallerHeaders.ApplyCallerHeaders(new HttpRequestMessage(HttpMethod.Post, path), Caller);
            request.Content = new StringContent(body.PadRight(length), Encoding.UTF8, "application/json");
            using var response = await _http.SendAsync(request);
            Assert.Equal(length == 768 * 1024 ? 200 : 413, (int)response.StatusCode);
        }
        Assert.Single((await RequestAsync("/scout"))["journal"]!["inbox"]!.AsArray());
    }

    /// <summary>
    /// 记录被授权的读取次数
    /// </summary>
    private int _reads;

    /// <summary>
    /// 阻塞响应时向并发撤权用例通知已开始
    /// </summary>
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// 按路径返回确定的订阅与接口内容, 拒绝隐式凭据或写入
    /// </summary>
    /// <param name="test">当前隔离的测试宿主</param>
    private sealed class ScoutHandler(BrowserEndpointTests test) : HttpMessageHandler
    {
        /// <summary>
        /// 在接触真实网络前完成响应或等待请求中断
        /// </summary>
        /// <param name="request">生产读取器组装的请求</param>
        /// <param name="cancellationToken">中断或撤权信号</param>
        /// <returns>固定内容的本地响应</returns>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.False(request.Headers.Contains("Cookie"));
            Assert.Null(request.Headers.Authorization);
            var n = Interlocked.Increment(ref test._reads);
            var url = request.RequestUri!;
            Assert.Equal("public.test", url.Host);
            if (url.AbsolutePath == "/slow")
            {
                test._started.SetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            var (media, body) = url.AbsolutePath switch
            {
                "/rss" => ("application/rss+xml", "<rss><channel><item><title>标题</title></item></channel></rss>"),
                "/atom" => ("application/atom+xml", "<feed><entry><title>标题</title></entry></feed>"),
                "/dtd" => ("application/xml", "<!DOCTYPE rss [<!ENTITY x SYSTEM 'file:///missing'>]><rss><title>&x;</title></rss>"),
                "/large" => ("application/json", new string('x', 262145)),
                "/html" => ("text/html", "<script>window.close()</script>"),
                _ => ("application/json", n > 2 ? """{"count":2}""" : """{"count":1}"""),
            };
            var status = url.AbsolutePath == "/move" ? HttpStatusCode.Redirect : HttpStatusCode.OK;
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, media) };
        }
    }

    /// <summary>
    /// 为本用例建立一次有限的来源授权
    /// </summary>
    /// <param name="kind">授权种类</param>
    /// <param name="path">测试源路径</param>
    /// <param name="budget">允许尝试的总次数</param>
    /// <returns>服务端签发的授权编号</returns>
    private async Task<string> AllowScoutAsync(string kind, string path = "items", int budget = 3)
    {
        var result = await RequestAsync("/scout", new JsonObject
        {
            ["action"] = "allow", ["url"] = "https://public.test/" + path, ["kind"] = kind,
            ["intervalMinutes"] = 1, ["budget"] = budget,
        });
        return result["journal"]!["sources"]![0]!["id"]!.ToString();
    }

    /// <summary>
    /// 调用探索舱的单次动作端点
    /// </summary>
    /// <param name="action">明确授权的动作</param>
    /// <param name="id">授权编号</param>
    /// <param name="status">期望状态码</param>
    /// <param name="session">交还时的会话标识</param>
    /// <returns>返回的账号资料或拒绝原因</returns>
    private Task<JsonObject> ScoutActionAsync(string action, string id, int status = 200, string? session = null) =>
        RequestAsync("/scout", new JsonObject { ["action"] = action, ["id"] = id, ["sessionId"] = session }, status);

    /// <summary>
    /// 验证额度和频率在实际读取前持久化, 首次基准不被后续冲突覆盖
    /// </summary>
    /// <returns>验证完成任务</returns>
    [Fact]
    public async Task ScoutRequiresExplicitVerificationAndPreservesOriginal()
    {
        var id = await AllowScoutAsync("api");
        var read = new JsonObject { ["action"] = "read", ["id"] = id };
        await RequestAsync("/scout", read, 404, Other);
        await RequestAsync("/scout", read, 403, dispatch: true);
        await ScoutActionAsync("verify", id, 400);
        Assert.Equal(0, _reads);
        var result = await ScoutActionAsync("read", id);
        var first = result["journal"]!["sources"]![0]!["first"]!["digest"]!.ToString();
        await ScoutActionAsync("verify", id, 429);
        await ScoutActionAsync("read", id, 400);
        _now = _now.AddMinutes(1);
        var same = await ScoutActionAsync("verify", id);
        Assert.Equal(first, same["journal"]!["sources"]![0]!["latest"]!["digest"]!.ToString());
        _now = _now.AddMinutes(1);
        var changed = (await ScoutActionAsync("verify", id))["journal"]!["sources"]![0]!;
        Assert.Equal(first, changed["first"]!["digest"]!.ToString());
        Assert.NotEqual(first, changed["latest"]!["digest"]!.ToString());
        Assert.Equal(0, changed["remaining"]!.GetValue<int>());
        _now = _now.AddMinutes(1);
        await ScoutActionAsync("verify", id, 429);
        Assert.Equal(3, _reads);
        await ScoutActionAsync("revoke", id);
        await ScoutActionAsync("verify", id, 404);
    }

    /// <summary>
    /// 并发撤权时中止正在读取的来源并保留其他资料
    /// </summary>
    /// <returns>验证完成任务</returns>
    [Fact]
    public async Task ScoutRevokeCancelsPendingNetworkIo()
    {
        var id = await AllowScoutAsync("api", "slow");
        var task = ScoutActionAsync("read", id, 502);
        await _started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await ScoutActionAsync("read", id, 429);
        await ScoutActionAsync("revoke", id);
        await task;
        Assert.Empty((await RequestAsync("/scout"))["journal"]!["sources"]!.AsArray());
        Assert.Equal(1, _reads);
    }

    /// <summary>
    /// 有界读取成功与失败路径都记账, 不跟踪跳转或处理外部实体
    /// </summary>
    /// <param name="kind">响应种类</param>
    /// <param name="path">测试路径</param>
    /// <param name="status">预期的响应状态码</param>
    /// <returns>验证完成任务</returns>
    [Theory]
    [InlineData("feed", "rss", 200)]
    [InlineData("feed", "atom", 200)]
    [InlineData("feed", "dtd", 502)]
    [InlineData("api", "move", 502)]
    [InlineData("api", "large", 502)]
    [InlineData("api", "html", 502)]
    public async Task ScoutAcceptsOnlyBoundedPublicData(string kind, string path, int status)
    {
        var id = await AllowScoutAsync(kind, path, 1);
        var result = await ScoutActionAsync("read", id, status);
        if (status == 200)
        {
            Assert.Equal("标题", result["journal"]!["sources"]![0]!["first"]!["excerpt"]!.ToString());
        }
        _now = _now.AddMinutes(1);
        await ScoutActionAsync(status == 200 ? "verify" : "read", id, 429);
        Assert.Equal(1, _reads);
    }

    /// <summary>
    /// 检查无效授权, 私网混合解析和额外主机均无法出站
    /// </summary>
    /// <returns>验证完成任务</returns>
    [Fact]
    public async Task ScoutRejectsRedirectableSourcesAndMixedAddressSets()
    {
        foreach (var url in new[] { "http://public.test", "https://127.0.0.1", "https://user@public.test",
                     "https://public.test:8443", "https://public.test/path?key=x", "https://host.local" })
        {
            await RequestAsync("/scout", new JsonObject
            {
                ["action"] = "allow", ["kind"] = "api", ["url"] = url, ["intervalMinutes"] = 1, ["budget"] = 1,
            }, 400);
        }
        var connector = new RecordingConnector();
        await Assert.ThrowsAsync<IOException>(() => ScoutReader.ConnectAsync(connector, "mixed.test", default).AsTask());
        Assert.Null(connector.Destination);
        await ScoutReader.ConnectAsync(connector, "public.test", default);
        Assert.Equal(IPAddress.Parse("8.8.8.8"), connector.Destination);
        var store = _app.Services.GetRequiredService<BrowserStore>();
        var scope = new ScoutSource("s", "https://public.test/path", "page", 1, 1, store.NowMs() + 600_000);
        await using var proxy = new EgressProxyServer(Path.Combine(_root, "scope.sock"), Caller.AccountId, "s", null,
            store, _sdk, connector, scope);
        Assert.Null((await proxy.ResolveAndAuthorizeTargetAsync("proxy.test", 443, "", default)).ValidatedIp);
        Assert.Null((await proxy.ResolveAndAuthorizeTargetAsync("public.test", 80, "", default)).ValidatedIp);
        Assert.NotNull((await proxy.ResolveAndAuthorizeTargetAsync("public.test", 443, "", default)).ValidatedIp);
        _now = _now.AddMinutes(11);
        Assert.Null((await proxy.ResolveAndAuthorizeTargetAsync("public.test", 443, "", default)).ValidatedIp);
        Assert.Equal(["mixed.test", "public.test", "public.test"], connector.Queries);
    }

    /// <summary>
    /// 临时舱只允许人工浏览, 交还时重新核对地址并清除整个单元
    /// </summary>
    /// <param name="end">会话结束方式</param>
    /// <returns>验证完成任务</returns>
    [Theory]
    [InlineData("collect")]
    [InlineData("redirect")]
    [InlineData("cancel")]
    [InlineData("revoke")]
    [InlineData("expire")]
    public async Task ScoutHandoffLocksOutMindAndDestroysUnit(string end)
    {
        var id = await AllowScoutAsync("page");
        var current = (await ScoutActionAsync("open", id))["session"]!;
        var sid = current["id"]!.ToString();
        var unit = Assert.Single(Sandbox.RecordedStartRequests);
        Assert.True(unit.PrivateNetwork);
        Assert.True(current["takeoverActive"]!.GetValue<bool>());
        await RequestAsync("/mcp-service/observe", Observe(current["profileId"]!.ToString(), sid), 423, dispatch: true);
        await RequestAsync($"/sessions/{sid}/takeover", new JsonObject { ["active"] = false }, 409);
        await RequestAsync($"/sessions/{sid}/navigate", new JsonObject { ["url"] = "https://elsewhere.test" }, 400);
        await RequestAsync($"/sessions/{sid}", status: 404, caller: Other);
        await ScoutActionAsync("collect", id, 404, "stale");
        switch (end)
        {
            case "collect":
                var result = await ScoutActionAsync("collect", id, session: sid);
                var item = result["journal"]!["sources"]![0]!["first"]!;
                Assert.Equal("MistyBerry Isolated Workspace", item["excerpt"]!.ToString());
                break;
            case "redirect":
                await _cdp.NavigateAsync("https://public.test/private");
                await ScoutActionAsync("collect", id, 404, sid);
                break;
            case "cancel":
                await RequestAsync($"/sessions/{sid}", delete: true);
                break;
            case "revoke":
                await ScoutActionAsync("revoke", id);
                break;
            case "expire":
                _now = _now.AddMinutes(11);
                await _cdp.NavigateAsync("https://public.test/items");
                await _app.Services.GetRequiredService<BrowserSessionManager>().ReapIdleSessionsOnceAsync();
                break;
        }
        Assert.False(Sandbox.BridgeDirectoryExists(unit.UnitId));
        await RequestAsync($"/sessions/{sid}", status: 404);
        Assert.Null((await RequestAsync("/scout"))["session"]);
    }

    /// <summary>
    /// 手机入口只接受已认证且显式提交的分享, 不回传账号私库或触发其他指令
    /// </summary>
    /// <returns>验证完成任务</returns>
    [Fact]
    public async Task ScoutMobileDropOnlyAcknowledgesAuthenticatedShares()
    {
        var body = new JsonObject { ["action"] = "share", ["kind"] = "text", ["text"] = "chosen" };
        using var anonymous = await _http.PostAsync("/scout/share", new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        await RequestAsync("/scout/share", body, 403, dispatch: true);
        await RequestAsync("/scout/share", new JsonObject { ["action"] = "list" }, 400);
        var receipt = await RequestAsync("/scout/share", body);
        Assert.Single(receipt);
        Assert.True(receipt["saved"]!.GetValue<bool>());
        var item = Assert.Single((await RequestAsync("/scout"))["journal"]!["inbox"]!.AsArray());
        Assert.Equal("chosen", item!["text"]!.ToString());
        Assert.Empty((await RequestAsync("/scout", caller: Other))["journal"]!["inbox"]!.AsArray());
        Assert.Equal(0, _reads);
    }

    /// <summary>
    /// 手动分享按账号保存, 不请求链接, 不接收脚本格式图片并允许删除
    /// </summary>
    /// <returns>验证完成任务</returns>
    [Fact]
    public async Task ScoutSharesOnlyChosenContentWithoutEgress()
    {
        var link = "https://public.test/path";
        var result = await RequestAsync("/scout", new JsonObject { ["action"] = "share", ["kind"] = "link", ["text"] = link });
        var item = result["journal"]!["inbox"]![0]!;
        Assert.Equal(link, item["text"]!.ToString());
        var remove = new JsonObject { ["action"] = "forget", ["id"] = item["id"]!.ToString() };
        await RequestAsync("/scout", remove, 404, Other);
        Assert.Empty((await RequestAsync("/scout", caller: Other))["journal"]!["inbox"]!.AsArray());
        await RequestAsync("/scout", remove);
        await RequestAsync("/scout", new JsonObject
        {
            ["action"] = "share", ["kind"] = "image", ["image"] = Convert.ToBase64String("<svg/>"u8.ToArray()),
        }, 400);
        var text = await RequestAsync("/scout", new JsonObject
        {
            ["action"] = "share", ["kind"] = "text", ["text"] = "  <script>\r\nselected ",
        });
        Assert.Equal("<script>\nselected", text["journal"]!["inbox"]![0]!["text"]!.ToString());
        Assert.Equal(0, _reads);
        Assert.DoesNotContain(link, string.Join(" ", _sdk.AuditEntries));
    }
}
