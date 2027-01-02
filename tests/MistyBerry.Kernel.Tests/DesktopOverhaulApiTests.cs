using System.Net;
using System.Text;
using System.Text.Json;
using MistyBerry.Crypto;
using MistyBerry.Kernel.Packages;
using MistyBerry.Packager;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证桌面重构阶段的个人资料, 会话管理, 系统参数, 小组件/文件关联清单与软件源卸载清理闭环
/// </summary>
public sealed partial class DesktopOverhaulApiTests : IAsyncDisposable
{
    /// <summary>
    /// 隔离测试数据目录
    /// </summary>
    private readonly string _directory = Directory.CreateTempSubdirectory("mistyberry-overhaul-").FullName;

    /// <summary>
    /// 测试微内核宿主
    /// </summary>
    private WebApplication? _app;

    /// <summary>
    /// 测试 HTTP 客户端
    /// </summary>
    private HttpClient? _client;

    /// <summary>
    /// 释放测试宿主与临时目录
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

        if (Directory.Exists(_directory))
        {
            try
            {
                Directory.Delete(_directory, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>
    /// 验证系统状态, Sudo 保护的系统参数读写, 个人资料, 会话列表与撤销 Sudo 接口
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task SystemSettingsProfileSessionsAndSudoRevokeWorkEndToEnd()
    {
        await StartAsync();
        var status = await SendJsonAsync("system/status");
        Assert.True(status.GetProperty("coreDb").GetBoolean());
        Assert.True(status.GetProperty("secretsDb").GetBoolean());
        Assert.True(status.GetProperty("opsDb").GetBoolean());
        Assert.True(status.GetProperty("aiDb").GetBoolean());

        var payload = """
            {"sessionDurationHours":72,"sudoElevationTtlMinutes":20,"requireMfaForSudo":false,"loginFailureLimit":6,"loginLockMinutes":10,"passwordMinLength":10,"auditRetentionDays":120,"defaultLocale":"zh-CN","defaultTimeZoneId":"Asia/Shanghai","packageIdleTimeoutSeconds":180}
            """;
        var denied = await SendJsonAsync("system/settings", payload, 403, "PUT");
        Assert.Equal("sudo_elevation_required", denied.GetProperty("code").GetString());

        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");
        var saved = await SendJsonAsync("system/settings", payload, 200, "PUT");
        Assert.Equal(72, saved.GetProperty("sessionDurationHours").GetInt32());
        Assert.Equal(180, saved.GetProperty("packageIdleTimeoutSeconds").GetInt32());

        await SendRawAsync(
            "auth/profile",
            """{"displayName":"MistyBerry Admin","email":"admin@mistyberry.local","phone":"13800000000","birthday":"1995-05-01","notificationPolicyJson":"{\"info\":true}"}""",
            204,
            "PUT");
        var updatedProfile = await SendJsonAsync("auth/profile");
        Assert.Equal("admin@mistyberry.local", updatedProfile.GetProperty("email").GetString());

        var sessions = await SendJsonAsync("auth/sessions");
        Assert.True(sessions.GetArrayLength() >= 1);
        Assert.True(sessions[0].GetProperty("isCurrent").GetBoolean());

        await SendRawAsync("auth/sudo", null, 204, "DELETE");
        var me = await SendJsonAsync("auth/me");
        Assert.False(me.GetProperty("sudoActive").GetBoolean());
    }

    /// <summary>
    /// 验证 .mbpkg 小组件与文件关联进入桌面目录, 本地仓库索引自动生成以及卸载清理个人缓存
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task LocalRepoWidgetsFileHandlersAndUninstallStoragePurgeWork()
    {
        await StartAsync();
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");

        var (pubPem, privPem) = PackageSigner.GenerateKeyPair();
        await SendJsonAsync(
            "system/apps/publishers",
            JsonSerializer.Serialize(
                new MistyBerry.Kernel.Contracts.TrustPublisherInput("Widget Lab", pubPem),
                MistyBerry.Kernel.Contracts.KernelJsonContext.Default.TrustPublisherInput),
            201);

        var repoDir = Path.Combine(_directory, "package-repo");
        Directory.CreateDirectory(repoDir);
        var stageDir = Path.Combine(_directory, "stage-widget-app");
        Directory.CreateDirectory(Path.Combine(stageDir, "web"));
        await File.WriteAllTextAsync(Path.Combine(stageDir, "web", "index.html"), "<!doctype html><title>WidgetDemo</title>");
        await File.WriteAllTextAsync(
            Path.Combine(stageDir, "manifest.json"),
            """
            {
              "schemaVersion": 1,
              "id": "widget-demo",
              "name": "小组件演示",
              "description": "测试小组件与文件关联",
              "version": "1.0.0",
              "icon": "lucide:blocks",
              "webEntry": "index.html",
              "defaultSize": { "width": 800, "height": 560 },
              "minSize": { "width": 480, "height": 360 },
              "capabilities": [],
              "widgets": [
                { "id": "demo-card", "name": "演示卡片", "icon": "lucide:layout-grid", "defaultSize": { "columns": 2, "rows": 2 } }
              ],
              "fileHandlers": [
                { "id": "open-md", "name": "用演示打开", "extensions": [".md"], "supportsDirectories": false }
              ]
            }
            """);

        var mbpkgPath = Path.Combine(repoDir, "widget-demo-1.0.0.mbpkg");
        using (var fs = File.Create(mbpkgPath))
        {
            MbpkgArchiveBuilder.PackDirectory(stageDir, fs, privPem, pubPem);
        }

        var icons = Directory.CreateDirectory(Path.Combine(_directory, "shell", "store-icons"));
        await File.WriteAllTextAsync(Path.Combine(icons.FullName, "widget-demo.svg"), DemoSvg);
        var localIndex = await SendJsonAsync("system/apps/local-repo/index.json");
        var item = localIndex.GetProperty("packages").EnumerateArray().Single(p => p.GetProperty("appId").GetString() == "widget-demo");
        Assert.Equal("widget-demo-1.0.0.mbpkg", item.GetProperty("downloadUrl").GetString());
        Assert.Equal("/store-icons/widget-demo.svg", item.GetProperty("iconUrl").GetString());
        var overview = await SendJsonAsync("system/apps/overview");
        Assert.True(overview.GetProperty("catalog")[0].GetProperty("signatureVerified").GetBoolean());
        var again = await SendJsonAsync("system/apps/local-repo/index.json");
        Assert.Equal(localIndex.GetRawText(), again.GetRawText());
        using var chunk = new HttpRequestMessage(HttpMethod.Get, "system/apps/local-repo/widget-demo-1.0.0.mbpkg");
        chunk.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(4, 17);
        using var partial = await _client!.SendAsync(chunk);
        Assert.Equal(System.Net.HttpStatusCode.PartialContent, partial.StatusCode);
        Assert.Equal((await File.ReadAllBytesAsync(mbpkgPath))[4..18], await partial.Content.ReadAsByteArrayAsync());

        await SendJsonAsync(
            "system/apps/install-source",
            """{"sourceId":"local-default","appId":"widget-demo","version":"1.0.0","grantedCapabilities":[],"autoInstallAptDependencies":false}""",
            201);

        var catalog = await SendJsonAsync("desktop/catalog");
        var demo = catalog.GetProperty("items").EnumerateArray()
            .First(i => i.GetProperty("id").GetString() == "widget-demo");
        Assert.Single(demo.GetProperty("widgets").EnumerateArray());
        Assert.Single(demo.GetProperty("fileHandlers").EnumerateArray());

        await SendJsonAsync(
            "desktop/storage/mutate",
            """{"mutations":[{"appId":"widget-demo","key":"state","valueJson":"{\"x\":1}"}]}""");
        await SendRawAsync("system/apps/widget-demo", null, 204, "DELETE");

        var storageAfter = await SendJsonAsync("desktop/storage");
        Assert.DoesNotContain(
            storageAfter.GetProperty("entries").EnumerateArray(),
            e => e.GetProperty("appId").GetString() == "widget-demo");
    }

    /// <summary>
    /// 验证全部 23 项 T0 基础软件纳入软件中心管理, 禁止卸载与降级, 支持 .mbpkg 升级及回退至出厂基线
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task SystemBasePackagesAreManagedUpdatableProtectedAndRollbackable()
    {
        await StartAsync();
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");

        var overview = await SendJsonAsync("system/apps/overview");
        var installed = overview.GetProperty("installed").EnumerateArray().ToArray();
        Assert.Equal(22, installed.Length);
        Assert.All(installed, item =>
        {
            Assert.True(item.GetProperty("isSystemPackage").GetBoolean());
            Assert.False(item.GetProperty("canUninstall").GetBoolean());
        });

        var uninstallBlocked = await SendJsonAsync("system/apps/notification-center", null, 409, "DELETE");
        Assert.Equal("system_package_uninstall_forbidden", uninstallBlocked.GetProperty("code").GetString());

        var coreDisableBlocked = await SendJsonAsync(
            "system/apps/notification-center",
            """{"enabled":false,"grantedCapabilities":[]}""",
            409,
            "PUT");
        Assert.Equal("system_package_core_required", coreDisableBlocked.GetProperty("code").GetString());

        var localPub = _app!.Services.GetRequiredService<LocalPublisherKeyStore>();
        var privPem = await File.ReadAllTextAsync(localPub.PrivateKeyPath);
        var pubPem = localPub.PublicKeyPem;

        string PackInfoVersion(string version, string html)
        {
            var stage = Path.Combine(_directory, $"stage-notification-center-{version}");
            Directory.CreateDirectory(Path.Combine(stage, "web"));
            File.WriteAllText(Path.Combine(stage, "web", "index.html"), html);
            File.WriteAllText(
                Path.Combine(stage, "manifest.json"),
                $$"""
                {
                  "schemaVersion": 1,
                  "id": "notification-center",
                  "name": "Notifications",
                  "description": "Updated base package",
                  "version": "{{version}}",
                  "icon": "Mail",
                  "webEntry": "index.html",
                  "defaultSize": { "width": 960, "height": 640 },
                  "minSize": { "width": 640, "height": 440 },
                  "capabilities": []
                }
                """);
            using var ms = new MemoryStream();
            MbpkgArchiveBuilder.PackDirectory(stage, ms, privPem, pubPem);
            return Convert.ToBase64String(ms.ToArray());
        }

        var oldB64 = PackInfoVersion("1.0.0", "<!doctype html><title>Old</title>");
        var downgradeBlocked = await SendJsonAsync(
            "system/apps/install",
            $$"""{"fileName":"notification-center-1.0.0.mbpkg","contentBase64":"{{oldB64}}","grantedCapabilities":[]}""",
            409);
        Assert.Equal("system_package_downgrade_forbidden", downgradeBlocked.GetProperty("code").GetString());

        var newB64 = PackInfoVersion("1.0.29", "<!doctype html><title>NotificationsUpdated</title>");
        var preflight = await SendJsonAsync("system/apps/preflight", $$"""{"contentBase64":"{{newB64}}"}""");
        Assert.True(preflight.GetProperty("isSystemPackage").GetBoolean());
        Assert.Equal("1.0.28", preflight.GetProperty("installedVersion").GetString());

        var updated = await SendJsonAsync(
            "system/apps/install",
            $$"""{"fileName":"notification-center-1.0.29.mbpkg","contentBase64":"{{newB64}}","grantedCapabilities":[]}""",
            201);
        Assert.Equal("1.0.29", updated.GetProperty("activeVersion").GetString());
        Assert.Equal("1.0.28", updated.GetProperty("factoryVersion").GetString());
        Assert.True(updated.GetProperty("isSystemPackage").GetBoolean());
        Assert.False(updated.GetProperty("canUninstall").GetBoolean());

        var catalogAfter = await SendJsonAsync("desktop/catalog");
        var infoItem = catalogAfter.GetProperty("items").EnumerateArray()
            .First(i => i.GetProperty("id").GetString() == "notification-center");
        Assert.Equal("1.0.29", infoItem.GetProperty("version").GetString());
        Assert.Equal("http://192.168.1.50:82/packages/notification-center/1.0.29/index.html", infoItem.GetProperty("entryUrl").GetString());
        Assert.Equal("inbox", infoItem.GetProperty("notificationScope").GetString());

        using var rawClient = _app.GetTestClient();
        var updatedHtml = await rawClient.GetStringAsync("http://192.168.1.50:82/packages/notification-center/1.0.29/index.html");
        Assert.Contains("NotificationsUpdated", updatedHtml, StringComparison.Ordinal);

        var rolledBack = await SendJsonAsync("system/apps/notification-center/rollback-factory", "{}");
        Assert.Equal("1.0.28", rolledBack.GetProperty("activeVersion").GetString());
        var catalogRestored = await SendJsonAsync("desktop/catalog");
        var infoRestored = catalogRestored.GetProperty("items").EnumerateArray()
            .First(i => i.GetProperty("id").GetString() == "notification-center");
        Assert.Equal("1.0.28", infoRestored.GetProperty("version").GetString());
        Assert.Equal("http://192.168.1.50:82/system-packages/notification-center/1.0.28/index.html", infoRestored.GetProperty("entryUrl").GetString());
    }

    /// <summary>
    /// 启动测试微内核并初始化管理员会话
    /// </summary>
    /// <param name="upstream">可选的离线仓库响应处理器</param>
    /// <returns>启动任务</returns>
    private async Task StartAsync(HttpMessageHandler? upstream = null)
    {
        _app = await KernelApplication.BuildInitializedAsync([], o =>
        {
            o.DataDirectory = _directory;
            o.WebRootDirectory = Path.Combine(_directory, "shell");
        }, false, b =>
        {
            b.WebHost.UseTestServer();
            if (upstream != null)
            {
                b.Services.AddSingleton(_ => new HttpClient(upstream, disposeHandler: false));
            }
        });
        await _app.StartAsync();
        _client = _app.GetTestClient();
        _client.BaseAddress = new Uri("http://192.168.1.50:81/api/");
        _client.DefaultRequestHeaders.Add("Origin", "http://192.168.1.50:81");
        await SendJsonAsync("auth/bootstrap", """{"username":"admin","displayName":"Admin","password":"password123"}""");
    }

    /// <summary>
    /// 发送请求并解析 JSON 响应
    /// </summary>
    /// <param name="relativePath">相对 API 路径</param>
    /// <param name="jsonBody">可选 JSON 请求体</param>
    /// <param name="expectedStatus">期望状态码</param>
    /// <param name="method">HTTP 方法</param>
    /// <returns>响应 JSON 根元素</returns>
    private async Task<JsonElement> SendJsonAsync(
        string relativePath,
        string? jsonBody = null,
        int expectedStatus = 200,
        string? method = null)
    {
        var text = await SendRawAsync(relativePath, jsonBody, expectedStatus, method);
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.Clone();
    }

    /// <summary>
    /// 发送 HTTP 请求并校验状态码
    /// </summary>
    /// <param name="relativePath">相对 API 路径</param>
    /// <param name="jsonBody">可选 JSON 请求体</param>
    /// <param name="expectedStatus">期望状态码</param>
    /// <param name="method">HTTP 方法</param>
    /// <returns>响应正文字符串</returns>
    private async Task<string> SendRawAsync(
        string relativePath,
        string? jsonBody,
        int expectedStatus,
        string? method)
    {
        var httpMethod = method is not null
            ? new HttpMethod(method)
            : jsonBody is null
                ? HttpMethod.Get
                : HttpMethod.Post;
        using var req = new HttpRequestMessage(httpMethod, relativePath);
        if (jsonBody is not null)
        {
            req.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
        }

        using var resp = await _client!.SendAsync(req);
        if (resp.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            var token = cookies.Select(c => c.Split(';', 2)[0]).FirstOrDefault(c => c.StartsWith("mistyberry_session=", StringComparison.Ordinal));
            if (token is not null)
            {
                _client.DefaultRequestHeaders.Remove("Cookie");
                _client.DefaultRequestHeaders.Add("Cookie", token);
            }
        }

        var body = await resp.Content.ReadAsStringAsync();
        Assert.Equal((HttpStatusCode)expectedStatus, resp.StatusCode);
        return body;
    }
}
