using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using MistyBerry.AppSdk;
using MistyBerry.AppSdk.Testing;
using MistyBerry.Browser.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace MistyBerry.Browser.Tests;

/// <summary>
/// 为测试客户端提供编译期 JSON 元数据, 原样保留桌面和内核的字段拼写
/// </summary>
[JsonSerializable(typeof(JsonObject))]
internal sealed partial class BrowserTestJson : JsonSerializerContext;

/// <summary>
/// 通过回环 HTTP 与真实 SDK 网关测试账号隔离和浏览器资源生命周期
/// </summary>
public sealed partial class BrowserEndpointTests : IAsyncLifetime
{
    /// <summary>
    /// 每个用例单独使用短路径私有目录, 避免超出 Unix 套接字路径上限
    /// </summary>
    private readonly string _root = Directory.CreateTempSubdirectory("hb-").FullName;

    /// <summary>
    /// 本用例内可推进的时钟, 避免通过等待真实时间验证过期规则
    /// </summary>
    private DateTimeOffset _now = DateTimeOffset.UtcNow;

    /// <summary>
    /// 代表前台普通用户的测试身份, 不包含短时提权
    /// </summary>
    private static readonly MistyBerryCallerIdentity Caller = new(17, "alice", 1001, false, false, "trace-17");

    /// <summary>
    /// 用于验证跨账号访问被拒绝的独立前台用户
    /// </summary>
    private static readonly MistyBerryCallerIdentity Other = new(28, "bob", 1002, false, false, "trace-28");

    /// <summary>
    /// 本用例独占的宿主, 由测试清理阶段停止和释放
    /// </summary>
    private WebApplication _app = null!;

    /// <summary>
    /// 连接随机回环端口的无默认身份客户端
    /// </summary>
    private HttpClient _http = null!;

    /// <summary>
    /// 记录本用例审计与文件授权的内存内核
    /// </summary>
    private readonly FakeMistyBerryKernelSdkClient _sdk = new();

    /// <summary>
    /// 最近创建会话的模拟控制管道, 用于改变顶层命中和验证实际输入
    /// </summary>
    private SimulatedCdpSessionController _cdp = null!;

    /// <summary>
    /// 获取当前测试宿主的隔离单元记录与临时目录
    /// </summary>
    private LocalSimulatedSandboxUnitClient Sandbox =>
        Assert.IsType<LocalSimulatedSandboxUnitClient>(_app.Services.GetRequiredService<ISandboxUnitClient>());

    /// <summary>
    /// 启动生产路由与 SQLite 迁移, 仅将外部内核和图形浏览器替换为测试实现
    /// </summary>
    /// <returns>回环端口已就绪的任务</returns>
    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.SetMinimumLevel(LogLevel.Error);
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.AddMistyBerryApp(BrowserJsonContext.Default);
        builder.Services.AddSingleton(new MistyBerryAppRuntime(_root, false, 384, "test"));
        builder.Services.AddSingleton<IMistyBerryKernelSdkClient>(_sdk);
        builder.Services.AddSingleton<ISelkiesRuntime>(_desktop);
        builder.Services.AddSingleton<Func<DateTimeOffset>>(() => _now);
        builder.Services.AddSingleton<Func<HttpMessageHandler>>(() => new ScoutHandler(this));
        builder.Services.AddSingleton<Func<string, ICdpSessionController>>(_ => _cdp = new SimulatedCdpSessionController());
        _app = await Server.Program.BuildAsync(builder);
        await _app.StartAsync();
        _http = new HttpClient { BaseAddress = new Uri(_app.Urls.Single()), Timeout = TimeSpan.FromSeconds(10) };
    }

    /// <summary>
    /// 停止监听并释放所有模拟单元与数据库后清理本用例目录
    /// </summary>
    /// <returns>测试资源释放任务</returns>
    public async Task DisposeAsync()
    {
        _http?.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
        Directory.Delete(_root, recursive: true);
    }

    /// <summary>
    /// 模拟网关按请求注入在途用户与可选的静态工具标记, 检查状态码后读取实际响应
    /// </summary>
    /// <param name="path">应用内部路径</param>
    /// <param name="body">存在时发送 POST, 否则默认读取</param>
    /// <param name="status">期望的 HTTP 状态码</param>
    /// <param name="caller">本次调用的身份, 缺省使用普通用户</param>
    /// <param name="delete">是否执行删除请求</param>
    /// <param name="dispatch">是否模拟内核静态工具转发</param>
    /// <returns>已解析的响应对象</returns>
    private async Task<JsonObject> RequestAsync(string path, JsonObject? body = null, int status = 200,
        MistyBerryCallerIdentity? caller = null, bool delete = false, bool dispatch = false)
    {
        var method = delete ? HttpMethod.Delete : body is null ? HttpMethod.Get : HttpMethod.Post;
        using var request = MistyBerryTestCallerHeaders.ApplyCallerHeaders(new HttpRequestMessage(method, path), caller ?? Caller);
        request.Headers.AcceptLanguage.ParseAdd("en-US,zh-CN;q=0.2");
        if (dispatch)
        {
            request.Headers.Add("X-MistyBerry-Browser-Mcp", "1");
        }
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, BrowserTestJson.Default.JsonObject);
        }
        using var response = await _http.SendAsync(request);
        var payload = await response.Content.ReadAsStringAsync();
        Assert.True((int)response.StatusCode == status, $"{method} {path} expected {status}, got {response.StatusCode}: {payload}");
        return JsonNode.Parse(payload)!.AsObject();
    }

    /// <summary>
    /// 经桌面接口取得或创建本账号的默认匿名会话仓
    /// </summary>
    /// <returns>可用于后续操作的会话仓编号</returns>
    private async Task<string> ProfileAsync() => (await RequestAsync("/state"))["profiles"]![0]!["id"]!.ToString();

    /// <summary>
    /// 经桌面端点启动会话, 确认初始页面由对应会话仓加载
    /// </summary>
    /// <param name="profile">指定仓编号, 缺省使用默认匿名仓</param>
    /// <param name="mode">测试目标模式, 默认个人浏览</param>
    /// <returns>新会话编号</returns>
    private async Task<string> StartAsync(string? profile = null, string mode = "personal")
    {
        var result = await RequestAsync("/sessions", new JsonObject
        {
            ["profileId"] = profile ?? await ProfileAsync(), ["mode"] = mode,
            ["initialUrl"] = "https://docs.mistyberry.test/start",
        });
        Assert.Equal("https://docs.mistyberry.test/start", result["currentUrl"]!.ToString());
        return result["id"]!.ToString();
    }

    /// <summary>
    /// 未认证请求被拒绝, 合法用户可以管理书签和标签页, 其他账号无法查看或关闭会话
    /// </summary>
    /// <returns>完成跨账号资源断言的任务</returns>
    [Fact]
    public async Task RestRoutesRequireIdentityAndEnforceOwnership()
    {
        using var missing = await _http.GetAsync("/state");
        Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);
        var profile = await ProfileAsync();
        var id = await StartAsync(profile);
        var unit = Assert.Single(Sandbox.RecordedStartRequests);
        Assert.True(unit.PrivateNetwork);
        Assert.True(unit.AllowInnerUserNamespaceSandbox);
        var path = "/sessions/" + id;
        Assert.Equal(profile, (await RequestAsync(path))["profileId"]!.ToString());
        Assert.Equal("session_not_found", (await RequestAsync(path, status: 404, caller: Other))["code"]!.ToString());
        await RequestAsync(path, status: 404, caller: Other, delete: true);
        await RequestAsync("/profiles/" + profile, status: 404, caller: Other, delete: true);
        var invalid = await RequestAsync(path + "/navigate", new JsonObject { ["url"] = "file:///etc/passwd" }, 400);
        Assert.Equal("invalid_url", invalid["code"]!.ToString());
        Assert.Contains("HTTP", invalid["message"]!.ToString());
        const string url = "https://docs.mistyberry.test/next";
        var navigated = await RequestAsync(path + "/navigate", new JsonObject { ["url"] = url });
        Assert.Equal(url, navigated["currentUrl"]!.ToString());
        var tabs = await RequestAsync(path + "/action", new JsonObject { ["action"] = "new-tab" });
        Assert.Equal(2, tabs["tabs"]!.AsArray().Count);
        await RequestAsync(path + "/action", new JsonObject
        {
            ["action"] = "close-tab", ["tabId"] = tabs["activeTabId"]!.ToString(),
        });
        var bookmark = await RequestAsync("/bookmarks", new JsonObject { ["title"] = "Docs", ["url"] = url });
        var bookmarkPath = "/bookmarks/" + bookmark["id"];
        Assert.Empty((await RequestAsync("/state", caller: Other))["bookmarks"]!.AsArray());
        await RequestAsync(bookmarkPath, status: 404, caller: Other, delete: true);
        await RequestAsync(bookmarkPath, delete: true);
        await RequestAsync(path, delete: true);
        Assert.False(Sandbox.BridgeDirectoryExists(unit.UnitId));
        Assert.False(Directory.Exists(Path.Combine(_root, "vaults")));
        await RequestAsync(path, status: 404);
        await RequestAsync("/profiles/" + profile, delete: true);
    }
}
