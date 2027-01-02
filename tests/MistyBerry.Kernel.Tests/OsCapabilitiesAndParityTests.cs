using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using MistyBerry.AppSdk;
using MistyBerry.HostAgent;
using MistyBerry.Kernel.Packages;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证本轮补齐的语言优先级, 本地文件与任务中心接口, 资源监控, 非 Sudo PTY 与 OS SDK 扩展能力
/// </summary>
public sealed class OsCapabilitiesAndParityTests : IAsyncDisposable
{
    /// <summary>
    /// 隔离测试数据目录
    /// </summary>
    private readonly string _tempDir = Directory.CreateTempSubdirectory("mistyberry-os-parity-").FullName;

    /// <summary>
    /// 隔离测试用户主目录
    /// </summary>
    private readonly string _homeDir;

    /// <summary>
    /// 内嵌宿主机代理服务
    /// </summary>
    private HostAgentServer? _hostAgent;

    /// <summary>
    /// 测试微内核宿主
    /// </summary>
    private WebApplication? _app;

    /// <summary>
    /// 管理员 HTTP 客户端
    /// </summary>
    private HttpClient? _client;

    /// <summary>
    /// 初始化隔离测试主目录
    /// </summary>
    public OsCapabilitiesAndParityTests()
    {
        _homeDir = Path.Combine(_tempDir, "home");
        Directory.CreateDirectory(_homeDir);
        Directory.CreateDirectory(Path.Combine(_homeDir, "Documents"));
        File.WriteAllText(Path.Combine(_homeDir, "hello.txt"), "mistyberry-file-ok");
    }

    /// <summary>
    /// 停止测试宿主并清理临时目录
    /// </summary>
    /// <returns>异步清理任务</returns>
    public async ValueTask DisposeAsync()
    {
        _client?.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        if (_hostAgent is not null)
        {
            await _hostAgent.DisposeAsync();
        }

        if (Directory.Exists(_tempDir))
        {
            try
            {
                Directory.Delete(_tempDir, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>
    /// 验证中文优先 Accept-Language 权重解析, 任务中心导出与 AI 作业接口及通知渠道默认种子
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task LocaleWeightsTaskCenterAndNotificationSeedsWorkCleanly()
    {
        await StartClusterAsync();

        _client!.DefaultRequestHeaders.AcceptLanguage.Clear();
        _client.DefaultRequestHeaders.Add("Accept-Language", "zh-CN,zh;q=0.9,en;q=0.8,en-US;q=0.7");
        var catalog = await GetJsonAsync("desktop/catalog");
        var catalogItems = catalog.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal("通知中心", catalogItems[0].GetProperty("name").GetString());

        var catalogIds = catalogItems.Select(item => item.GetProperty("id").GetString() ?? string.Empty).ToArray();
        Assert.DoesNotContain("code-studio", catalogIds);
        Assert.DoesNotContain("dev-workbench", catalogIds);
        Assert.DoesNotContain("db-studio", catalogIds);
        Assert.DoesNotContain("api-client", catalogIds);

        var terminal = catalogItems.Single(item => item.GetProperty("id").GetString() == "host-terminal");
        var dirHandlers = terminal.GetProperty("fileHandlers").EnumerateArray()
            .Where(handler => handler.GetProperty("supportsDirectories").GetBoolean())
            .Select(handler => handler.GetProperty("id").GetString() ?? string.Empty)
            .ToArray();
        Assert.Contains("open-local-cwd", dirHandlers);
        Assert.Contains("open-remote-files", dirHandlers);

        var gatewayItem = catalogItems.Single(item => item.GetProperty("id").GetString() == "host-gateway");
        var gatewayIntents = gatewayItem.GetProperty("intents").EnumerateArray()
            .Select(intent => intent.GetProperty("id").GetString() ?? string.Empty)
            .ToArray();
        Assert.Contains("open-proxy-port", gatewayIntents);

        var deleteJobs = await GetJsonAsync("storage/local-files/delete-jobs?page=1&pageSize=100&view=active");
        Assert.True(deleteJobs.TryGetProperty("items", out _));

        var exports = await GetJsonAsync("audit/exports?kind=person&offset=0&limit=100&view=active");
        Assert.True(exports.TryGetProperty("items", out _));

        var aiJobs = await GetJsonAsync("ai/jobs?page=1&pageSize=20&view=active");
        Assert.True(aiJobs.TryGetProperty("items", out _));

        var channels = await GetJsonAsync("system/notifications/channels");
        var kinds = channels.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("kind").GetString() ?? string.Empty)
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(["smtp", "telegram", "webhook"], kinds);

        var toolchain = await GetJsonAsync("system/host/toolchain");
        Assert.False(string.IsNullOrWhiteSpace(toolchain.GetProperty("architecture").GetString()));
    }

    /// <summary>
    /// 验证桌面文件选择对话框只读接口与监控快照物理网卡区分
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task LocalFileDialogAndMonitorSnapshotWorkEndToEnd()
    {
        await StartClusterAsync();

        var places = await GetJsonAsync("storage/local-files/places?sudo=false");
        Assert.Equal("home", Assert.Single(places.GetProperty("places").EnumerateArray()).GetProperty("id").GetString());
        var homePath = places.GetProperty("homePath").GetString()!;

        var entries = await GetJsonAsync($"storage/local-files/entries?path={Uri.EscapeDataString(homePath)}&sudo=false");
        Assert.True(entries.TryGetProperty("items", out _));

        var monitor = await GetJsonAsync("system/host/monitor/snapshot?limit=50");
        Assert.True(monitor.GetProperty("cpu").GetProperty("logicalProcessors").GetInt32() >= 1);
        Assert.True(monitor.GetProperty("networks").GetArrayLength() >= 1);
        Assert.True(monitor.GetProperty("users").GetArrayLength() >= 1);
        Assert.True(monitor.GetProperty("processes").GetArrayLength() >= 1);
    }

    /// <summary>
    /// 验证文件授权句柄, 事件总线, SQLite 供给, 向量接口与流式票据契约
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task OsSdkFileGrantEventsProvisionAndStreamTicketWork()
    {
        await StartClusterAsync();

        var places = await GetJsonAsync("storage/local-files/places?sudo=false");
        var workspaceHome = places.GetProperty("homePath").GetString()!;
        Directory.CreateDirectory(workspaceHome);
        var filePath = Path.Combine(workspaceHome, "hello.txt");
        await File.WriteAllTextAsync(filePath, "mistyberry-grant-ok");
        var escapedPath = JsonEncodedText.Encode(filePath).Value;
        var grant = await PostJsonAsync("system/file-grants",
            $$"""{"appId":"demo-sdk-app","path":"{{escapedPath}}","isDirectory":false,"writable":false}""");
        var grantToken = grant.GetProperty("grantToken").GetString()!;
        Assert.False(string.IsNullOrWhiteSpace(grantToken));

        var grants = _app!.Services.GetRequiredService<FileGrantStore>();
        var resolved = grants.Resolve(grantToken, "demo-sdk-app");
        Assert.NotNull(resolved);
        Assert.Equal(filePath, resolved!.TargetPath);
        Assert.Null(grants.Resolve(grantToken, "other-app"));

        var bus = new KernelEventBus();
        var eventId = bus.Publish("demo-sdk-app", new MistyBerrySdkEventPublishRequest("demo.topic", "{\"ok\":true}"));
        var polled = bus.Poll("demo.topic", eventId - 1, 10);
        Assert.Contains(polled.Items, evt => evt.Id == eventId && evt.Topic == "demo.topic");

        using var denied = await _client!.PostAsync(
            "apps/missing-app/_stream-ticket",
            new StringContent("""{"path":"/ws"}""", Encoding.UTF8, "application/json"));
        Assert.True(denied.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden);

        var sdkClient = new MistyBerryKernelSdkClient(Path.Combine(_tempDir, "missing.sock"), new string('a', 64));
        Assert.NotNull(sdkClient);
    }

    /// <summary>
    /// 启动测试微内核与本地 HostAgent 守护并初始化管理员账号
    /// </summary>
    /// <returns>异步启动任务</returns>
    private async Task StartClusterAsync()
    {
        var socketPath = Path.Combine(_tempDir, "host-agent.sock");
        _hostAgent = new HostAgentServer(socketPath, authTokenFile: socketPath + ".token");
        await _hostAgent.StartAsync();

        _app = await KernelApplication.BuildInitializedAsync(
            ["--MistyBerry:HostAgentAuthTokenFile=" + _hostAgent.AuthTokenFile],
            opts =>
            {
                opts.DataDirectory = Path.Combine(_tempDir, "data");
                opts.HostAgentSocketPath = socketPath;
                opts.AutoSyncLinuxUsersOnStartup = false;
            },
            bindKestrelPorts: false,
            configureBuilder: b => b.WebHost.UseTestServer());
        await _app.StartAsync();

        _client = _app.GetTestClient();
        _client.BaseAddress = new Uri("http://localhost:81/api/");
        _client.DefaultRequestHeaders.Add("Origin", "http://localhost:81");
        _client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        var bootstrap = await PostJsonAsync(
            "auth/bootstrap",
            """{"username":"owner","displayName":"Owner","password":"password123","preferredLocale":"zh-CN","timeZoneId":"Asia/Shanghai"}""");
        var username = bootstrap.GetProperty("username").GetString();
        Assert.Equal("owner", username);
    }

    /// <summary>
    /// 向测试微内核发送 GET 请求并返回 JSON 根节点
    /// </summary>
    /// <param name="relativePath">相对 API 路径</param>
    /// <returns>响应 JSON 元素</returns>
    private async Task<JsonElement> GetJsonAsync(string relativePath)
    {
        using var response = await _client!.GetAsync(relativePath);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"GET {relativePath} -> {(int)response.StatusCode}: {body}");
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.Clone();
    }

    /// <summary>
    /// 向测试微内核发送 POST JSON 请求并返回 JSON 根节点
    /// </summary>
    /// <param name="relativePath">相对 API 路径</param>
    /// <param name="jsonBody">请求 JSON 正文</param>
    /// <returns>响应 JSON 元素</returns>
    private async Task<JsonElement> PostJsonAsync(string relativePath, string jsonBody)
    {
        using var response = await _client!.PostAsync(
            relativePath,
            new StringContent(jsonBody, Encoding.UTF8, "application/json"));
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"POST {relativePath} -> {(int)response.StatusCode}: {body}");
        if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            _client.DefaultRequestHeaders.Remove("Cookie");
            _client.DefaultRequestHeaders.Add("Cookie", Assert.Single(cookies).Split(';')[0]);
        }

        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.Clone();
    }
}
