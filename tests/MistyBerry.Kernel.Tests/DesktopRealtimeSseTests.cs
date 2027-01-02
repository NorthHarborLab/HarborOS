using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.SystemTools;
using MistyBerry.Sqlite;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证桌面统一 SSE 多路复用, 内存宿主机监控广播, 原位订阅更新, 站内信即时推送与节流瞬态失效
/// </summary>
public sealed class DesktopRealtimeSseTests : IAsyncDisposable
{
    /// <summary>
    /// 隔离的临时数据目录
    /// </summary>
    private readonly string directory = Directory.CreateTempSubdirectory("mistyberry-realtime-sse-").FullName;

    /// <summary>
    /// 当前测试启动的隔离内核宿主实例
    /// </summary>
    private WebApplication app = null!;

    /// <summary>
    /// 管理员身份的测试客户端
    /// </summary>
    private HttpClient adminClient = null!;

    /// <summary>
    /// 管理员登录初始化请求体
    /// </summary>
    private const string AdminPayload = """{"username":"root","displayName":"管理员","password":"password1"}""";

    /// <summary>
    /// 无资源监控权限的普通账号创建请求体
    /// </summary>
    private const string MemberPayload = """
        {"username":"alex","password":"password2","displayName":"Alex","isAdmin":false,"allowSudo":false,
         "linuxUid":1001,"grantedAppIds":["local-files"]}
        """;

    /// <summary>
    /// 启动隔离内核并完成管理员初始化登录
    /// </summary>
    /// <returns>启动任务</returns>
    private async Task StartAsync()
    {
        app = await KernelApplication.BuildInitializedAsync([], o =>
        {
            o.DataDirectory = directory;
            o.WebRootDirectory = Path.Combine(directory, "shell");
        }, false, b =>
        {
            b.WebHost.UseTestServer();
            // 此组断言监控广播不写事件库, 固定宿主压力避免混入独立的持久告警
            b.Services.AddSingleton<MistyBerry.HostBridge.ITidalExecutionGate>(
                new MistyBerry.HostBridge.TidalExecutionGate(telemetryOverride: () => (10, 40)));
        });
        await app.StartAsync();
        adminClient = CreateClient();
        var boot = await SendJsonAsync(adminClient, HttpMethod.Post, "auth/bootstrap", AdminPayload);
        Assert.Equal(HttpStatusCode.OK, boot.StatusCode);
    }

    /// <summary>
    /// 创建绑定同源 Origin 头的独立测试客户端
    /// </summary>
    /// <returns>测试 HTTP 客户端</returns>
    private HttpClient CreateClient()
    {
        var http = app.GetTestClient();
        http.BaseAddress = new Uri("http://192.168.1.50:81/api/");
        http.DefaultRequestHeaders.Add("Origin", "http://192.168.1.50:81");
        return http;
    }

    /// <summary>
    /// 发送 JSON 请求并自动保存响应下发的会话 Cookie
    /// </summary>
    /// <param name="client">目标 HTTP 客户端</param>
    /// <param name="method">请求方法</param>
    /// <param name="path">相对接口路径</param>
    /// <param name="jsonBody">可选 JSON 请求体</param>
    /// <returns>HTTP 响应消息</returns>
    private static async Task<HttpResponseMessage> SendJsonAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        string? jsonBody = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (jsonBody is not null)
        {
            request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
        }

        var response = await client.SendAsync(request);
        if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            var pairs = new List<string>();
            foreach (var raw in cookies)
            {
                var semi = raw.IndexOf(';', StringComparison.Ordinal);
                pairs.Add(semi > 0 ? raw[..semi] : raw);
            }

            if (pairs.Count > 0)
            {
                client.DefaultRequestHeaders.Remove("Cookie");
                client.DefaultRequestHeaders.Add("Cookie", string.Join("; ", pairs));
            }
        }

        return response;
    }

    /// <summary>
    /// 从活跃 SSE 响应流读取下一条完整事件块直至超时或匹配条件
    /// </summary>
    /// <param name="reader">SSE 文本流读取器</param>
    /// <param name="predicate">帧匹配条件</param>
    /// <param name="timeout">最大等待时间</param>
    /// <returns>命中的命名事件类型与 JSON 数据体</returns>
    private static async Task<(string EventName, string Data)> WaitForSseFrameAsync(
        StreamReader reader,
        Func<string, string, bool> predicate,
        TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        var eventName = string.Empty;
        var dataLines = new List<string>();
        while (!cts.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(cts.Token);
            if (line is null)
            {
                break;
            }

            if (line.Length == 0)
            {
                if (dataLines.Count > 0)
                {
                    var joined = string.Join('\n', dataLines);
                    var currentEvent = eventName;
                    eventName = string.Empty;
                    dataLines.Clear();
                    if (predicate(currentEvent, joined))
                    {
                        return (currentEvent, joined);
                    }
                }
                else
                {
                    eventName = string.Empty;
                }

                continue;
            }

            if (line.StartsWith("event:", StringComparison.Ordinal))
            {
                eventName = line[6..].Trim();
            }
            else if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                dataLines.Add(line[5..].TrimStart());
            }
        }

        throw new TimeoutException("Timed out waiting for matching SSE frame");
    }

    /// <summary>
    /// 释放隔离内核实例与临时测试目录
    /// </summary>
    /// <returns>异步清理任务</returns>
    public async ValueTask DisposeAsync()
    {
        adminClient?.Dispose();
        if (app is not null)
        {
            await app.DisposeAsync();
        }

        Directory.Delete(directory, true);
    }

    /// <summary>
    /// 桌面未主动断开时停机通知应结束事件流, 给应用回收留出时间
    /// </summary>
    /// <param name="path">桌面或系统事件流路径</param>
    /// <returns>等待读取到服务端的流结束标记</returns>
    [Theory]
    [InlineData("system/events/stream")]
    [InlineData("desktop/events/stream")]
    public async Task ShutdownEndsOpenDesktopStream(string path)
    {
        await StartAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var response = await adminClient.GetAsync(path, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token);
        app.Lifetime.StopApplication();
        await stream.CopyToAsync(Stream.Null, deadline.Token);
    }

    /// <summary>
    /// 验证统一 SSE 流声明能力头, 推送标准化宿主机监控帧且不会向 os_event_log 产生任何 SQLite 写入
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task StreamAdvertisesCapabilitiesAndStreamsMonitorWithoutWritingEventLog()
    {
        await StartAsync();
        var opsDb = app.Services.GetRequiredKeyedService<SqliteDatabase>("Ops");
        var beforeCount = await opsDb.QueryScalarInt64Async("SELECT count(*) FROM os_event_log;");

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var req = new HttpRequestMessage(HttpMethod.Get, "system/events/stream");
        req.Headers.Add("X-Desktop-Monitor", Convert.ToBase64String(Encoding.UTF8.GetBytes("""{"interval":1000}""")));

        using var resp = await adminClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.True(resp.Headers.TryGetValues("X-MistyBerry-Stream-Id", out var streamIds));
        Assert.False(string.IsNullOrWhiteSpace(streamIds.FirstOrDefault()));
        Assert.True(resp.Headers.TryGetValues("X-MistyBerry-Stream-Capabilities", out var caps));
        var capHeader = caps.FirstOrDefault() ?? string.Empty;
        Assert.Contains("monitor", capHeader, StringComparison.Ordinal);
        Assert.Contains("notification", capHeader, StringComparison.Ordinal);
        Assert.Contains("invalidation", capHeader, StringComparison.Ordinal);

        await using var stream = await resp.Content.ReadAsStreamAsync(cts.Token);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        var (_, monitorData) = await WaitForSseFrameAsync(
            reader,
            (evt, _) => evt == "monitor",
            TimeSpan.FromSeconds(10));
        var frame = JsonNode.Parse(monitorData)!.AsObject();
        Assert.Equal("summary", frame["kind"]?.GetValue<string>());
        var cpu = frame["sample"]?["cpu"]?.AsObject();
        Assert.NotNull(cpu);
        Assert.NotNull(cpu!["loadAvg1m"]);
        Assert.NotNull(cpu["loadAvg5m"]);
        Assert.NotNull(cpu["loadAvg15m"]);

        var afterCount = await opsDb.QueryScalarInt64Async("SELECT count(*) FROM os_event_log;");
        Assert.Equal(beforeCount, afterCount);
    }

    /// <summary>
    /// 验证原位动态订阅接口无需重连即可开启或暂停监控流, 阻止跨账号越权更新并拦截无权限用户的监控订阅
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task DynamicSubscriptionUpdatesInPlaceAndEnforcesAccountAndPermissionBoundaries()
    {
        await StartAsync();
        var createMember = await SendJsonAsync(adminClient, HttpMethod.Post, "system/users", MemberPayload);
        Assert.Equal(HttpStatusCode.Created, createMember.StatusCode);

        using var memberClient = CreateClient();
        var memberLogin = await SendJsonAsync(
            memberClient,
            HttpMethod.Post,
            "auth/login",
            """{"username":"alex","password":"password2"}""");
        Assert.Equal(HttpStatusCode.OK, memberLogin.StatusCode);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var adminReq = new HttpRequestMessage(HttpMethod.Get, "desktop/events/stream");
        using var adminResp = await adminClient.SendAsync(adminReq, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        Assert.Equal(HttpStatusCode.OK, adminResp.StatusCode);
        var adminStreamId = adminResp.Headers.GetValues("X-MistyBerry-Stream-Id").Single();

        var hub = app.Services.GetRequiredService<DesktopRealtimeHub>();
        Assert.Equal(0, hub.ActiveMonitorSubscriberCount);

        await using var adminStream = await adminResp.Content.ReadAsStreamAsync(cts.Token);
        using var adminReader = new StreamReader(adminStream, Encoding.UTF8);
        _ = await WaitForSseFrameAsync(adminReader, (evt, _) => evt == "notification", TimeSpan.FromSeconds(5));

        // 跨账号尝试修改管理员的流订阅必须被拒绝
        var hijackPayload = JsonSerializer.Serialize(
            new DesktopStreamSubscriptionUpdateRequest(adminStreamId, new DesktopMonitorSubscriptionPayload(1000)),
            KernelJsonContext.Default.DesktopStreamSubscriptionUpdateRequest);
        var hijackResp = await SendJsonAsync(memberClient, HttpMethod.Post, "desktop/events/subscription", hijackPayload);
        Assert.Equal(HttpStatusCode.NotFound, hijackResp.StatusCode);

        // 管理员原位开启 1 秒监控推送, 无需重建连接即可收到 summary 帧
        var enableResp = await SendJsonAsync(adminClient, HttpMethod.Post, "desktop/events/subscription", hijackPayload);
        Assert.Equal(HttpStatusCode.NoContent, enableResp.StatusCode);
        var (_, summaryJson) = await WaitForSseFrameAsync(
            adminReader,
            (evt, data) => evt == "monitor" && data.Contains("\"summary\"", StringComparison.Ordinal),
            TimeSpan.FromSeconds(10));
        Assert.Contains("\"sampledAtUtc\"", summaryJson, StringComparison.Ordinal);

        // 原位切换为暂停 (interval = 0) 应立即下发 paused 状态帧
        var pausePayload = JsonSerializer.Serialize(
            new DesktopStreamSubscriptionUpdateRequest(adminStreamId, new DesktopMonitorSubscriptionPayload(0)),
            KernelJsonContext.Default.DesktopStreamSubscriptionUpdateRequest);
        var pauseResp = await SendJsonAsync(adminClient, HttpMethod.Post, "desktop/events/subscription", pausePayload);
        Assert.Equal(HttpStatusCode.NoContent, pauseResp.StatusCode);
        var (_, pausedJson) = await WaitForSseFrameAsync(
            adminReader,
            (evt, data) => evt == "monitor" && data.Contains("\"paused\"", StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
        Assert.Contains("\"status\"", pausedJson, StringComparison.Ordinal);

        // 无 mistyberry-resources 授权的普通账号订阅监控时必须收到 forbidden 帧
        using var memberReq = new HttpRequestMessage(HttpMethod.Get, "desktop/events/stream");
        memberReq.Headers.Add("X-Desktop-Monitor", Convert.ToBase64String(Encoding.UTF8.GetBytes("""{"interval":2000}""")));
        using var memberResp = await memberClient.SendAsync(memberReq, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        Assert.Equal(HttpStatusCode.OK, memberResp.StatusCode);
        await using var memberStream = await memberResp.Content.ReadAsStreamAsync(cts.Token);
        using var memberReader = new StreamReader(memberStream, Encoding.UTF8);
        var (_, forbiddenJson) = await WaitForSseFrameAsync(
            memberReader,
            (evt, _) => evt == "monitor",
            TimeSpan.FromSeconds(5));
        Assert.Contains("\"forbidden\"", forbiddenJson, StringComparison.Ordinal);
    }

    /// <summary>
    /// 验证站内信新增与全部已读经统一 SSE 实时推送, 且高频瞬态失效按合并窗口节流且不写库
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task InboxNotificationsAndThrottledTransientInvalidationsDeliverOverUnifiedSse()
    {
        await StartAsync();
        var opsDb = app.Services.GetRequiredKeyedService<SqliteDatabase>("Ops");
        var beforeCount = await opsDb.QueryScalarInt64Async("SELECT count(*) FROM os_event_log;");

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var req = new HttpRequestMessage(HttpMethod.Get, "system/events/stream");
        using var resp = await adminClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        await using var stream = await resp.Content.ReadAsStreamAsync(cts.Token);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        _ = await WaitForSseFrameAsync(reader, (evt, _) => evt == "notification", TimeSpan.FromSeconds(5));

        var notifyResp = await SendJsonAsync(
            adminClient,
            HttpMethod.Post,
            "system/notifications/test",
            """{"severity":"info","title":"实时推送测试","body":"验证统一 SSE 通知通道"}""");
        Assert.Equal(HttpStatusCode.OK, notifyResp.StatusCode);

        var (_, createdData) = await WaitForSseFrameAsync(
            reader,
            (evt, data) => evt == "notification" && data.Contains("\"notification.created\"", StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
        var createdNode = JsonNode.Parse(createdData)!.AsObject();
        Assert.True(createdNode["summary"]!["inboxUnreadCount"]!.GetValue<int>() >= 1);
        Assert.Equal("实时推送测试", createdNode["notification"]!["title"]!.GetValue<string>());

        var readAllResp = await SendJsonAsync(adminClient, HttpMethod.Post, "desktop/inbox/read-all");
        Assert.Equal(HttpStatusCode.NoContent, readAllResp.StatusCode);

        var (_, readData) = await WaitForSseFrameAsync(
            reader,
            (evt, data) => evt == "notification" && data.Contains("\"notifications.read\"", StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
        var readNode = JsonNode.Parse(readData)!.AsObject();
        Assert.Equal(0, readNode["summary"]!["inboxUnreadCount"]!.GetValue<int>());

        // 连续触发 3 次带 250ms 节流窗口的 ai.usage 瞬态失效, 首条立即可达且尾沿合并为 1 条
        var hub = app.Services.GetRequiredService<DesktopRealtimeHub>();
        hub.PublishTransientInvalidation("ai.usage", null, TimeSpan.FromMilliseconds(250));
        hub.PublishTransientInvalidation("ai.usage", null, TimeSpan.FromMilliseconds(250));
        hub.PublishTransientInvalidation("ai.usage", null, TimeSpan.FromMilliseconds(250));

        var (_, firstInv) = await WaitForSseFrameAsync(
            reader,
            (evt, data) => evt == "invalidate" && data.Contains("\"ai.usage\"", StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
        var (_, trailingInv) = await WaitForSseFrameAsync(
            reader,
            (evt, data) => evt == "invalidate" && data.Contains("\"ai.usage\"", StringComparison.Ordinal),
            TimeSpan.FromSeconds(5));
        Assert.NotEqual(firstInv, trailingInv);

        var afterCount = await opsDb.QueryScalarInt64Async("SELECT count(*) FROM os_event_log;");
        Assert.Equal(beforeCount, afterCount);
    }

    /// <summary>
    /// 验证纯内存宿主机硬件历史环形缓冲接口按权限放行, 返回有序采样点且不写入事件库
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task HostMonitorHistoryRingServesOrderedSamplesAndEnforcesAccessControl()
    {
        await StartAsync();
        var opsDb = app.Services.GetRequiredKeyedService<SqliteDatabase>("Ops");
        var beforeCount = await opsDb.QueryScalarInt64Async("SELECT count(*) FROM os_event_log;");

        var ring = app.Services.GetRequiredService<HostMonitorHistoryRing>();
        var sampled = await ring.SampleOnceAsync(CancellationToken.None);
        Assert.NotNull(sampled);

        var historyResp = await SendJsonAsync(adminClient, HttpMethod.Get, "system/host/monitor/history?seconds=70");
        Assert.Equal(HttpStatusCode.OK, historyResp.StatusCode);
        var body = await historyResp.Content.ReadAsStringAsync();
        var parsed = JsonSerializer.Deserialize(body, KernelJsonContext.Default.HostMonitorHistoryResponseDto);
        Assert.NotNull(parsed);
        Assert.Equal(HostMonitorHistoryRing.SampleIntervalMs, parsed!.IntervalMs);
        Assert.Equal(HostMonitorHistoryRing.MaxCapacityPoints, parsed.CapacitySeconds);
        Assert.NotEmpty(parsed.Points);
        for (var i = 1; i < parsed.Points.Length; i++)
        {
            Assert.True(parsed.Points[i].AtMs > parsed.Points[i - 1].AtMs);
        }

        // 未授权资源监控的普通账号必须被拒绝读取历史曲线
        var createMember = await SendJsonAsync(adminClient, HttpMethod.Post, "system/users", MemberPayload);
        Assert.Equal(HttpStatusCode.Created, createMember.StatusCode);
        using var memberClient = CreateClient();
        var loginResp = await SendJsonAsync(
            memberClient,
            HttpMethod.Post,
            "auth/login",
            """{"username":"alex","password":"password2"}""");
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);

        var deniedResp = await SendJsonAsync(memberClient, HttpMethod.Get, "system/host/monitor/history");
        Assert.Equal(HttpStatusCode.Forbidden, deniedResp.StatusCode);

        var afterCount = await opsDb.QueryScalarInt64Async("SELECT count(*) FROM os_event_log;");
        Assert.Equal(beforeCount, afterCount);
    }
}
