using System.Net;
using System.Text;
using System.Text.Json;
using MistyBerry.AppSdk;
using MistyBerry.Crypto;
using MistyBerry.Kernel.Configuration;
using MistyBerry.Kernel.Core;
using MistyBerry.Kernel.Packages;
using MistyBerry.Packager;
using MistyBerry.Sqlite;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证受保护系统 .mbpkg 启动自动播种, 白名单拦截与不可卸载保护, 以及跨应用服务注册发现与能力校验转发闭环
/// </summary>
public sealed class SystemPackageAndServiceIpcTests : IAsyncLifetime
{
    /// <summary>
    /// 隔离测试临时根目录
    /// </summary>
    private readonly string _tempDir = Directory.CreateTempSubdirectory("mistyberry-arch-").FullName;

    /// <summary>
    /// 测试微内核宿主实例
    /// </summary>
    private WebApplication? _app;

    /// <summary>
    /// 测试 HTTP 客户端
    /// </summary>
    private HttpClient? _client;

    /// <summary>
    /// 各测试自行准备待播种的包
    /// </summary>
    /// <returns>已完成任务</returns>
    public Task InitializeAsync() => Task.CompletedTask;

    /// <summary>
    /// 停止测试宿主并清理隔离临时目录
    /// </summary>
    /// <returns>异步清理任务</returns>
    public async Task DisposeAsync()
    {
        _client?.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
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
    /// 验证 SystemPackageSeeder 自动安装白名单内已签名系统包, 拒绝非白名单或未签名包, 禁止卸载并支持升级与回退至预置 .mbpkg
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task SystemPackageSeederAutoInstallsWhitelistedProtectsUninstallAndSupportsUpgradeRollback()
    {
        var dataDir = Path.Combine(_tempDir, "data");
        var sysPkgDir = Path.Combine(_tempDir, "sys-mbpkgs");
        Directory.CreateDirectory(sysPkgDir);

        var preOpts = new KernelOptions { DataDirectory = dataDir };
        var localPub = new LocalPublisherKeyStore(preOpts);
        var trustedPriv = await File.ReadAllTextAsync(localPub.PrivateKeyPath);
        var trustedPub = localPub.PublicKeyPem;
        var (untrustedPub, untrustedPriv) = PackageSigner.GenerateKeyPair();

        await File.WriteAllBytesAsync(
            Path.Combine(sysPkgDir, "notification-center-1.0.28.mbpkg"),
            BuildFrontendMbpkg("notification-center", "通知中心", "1.0.28", """["notification.inbox/read"]""", trustedPriv, trustedPub, "FactoryNotif"));
        await File.WriteAllBytesAsync(
            Path.Combine(sysPkgDir, "mistyberry-store-1.0.0.mbpkg"),
            BuildFrontendMbpkg("mistyberry-store", "软件中心", "1.0.0", """["system.apps.manage"]""", trustedPriv, trustedPub, "FactoryStore"));
        await File.WriteAllBytesAsync(
            Path.Combine(sysPkgDir, "local-files-1.2.0.mbpkg"),
            BuildFullStackSystemMbpkg("local-files", "1.2.0", "FactoryFiles", trustedPriv, trustedPub));
        await File.WriteAllBytesAsync(
            Path.Combine(sysPkgDir, "evil-app-1.0.0.mbpkg"),
            BuildFrontendMbpkg("evil-app", "恶意应用", "1.0.0", "[]", trustedPriv, trustedPub, "Evil"));
        await File.WriteAllBytesAsync(
            Path.Combine(sysPkgDir, "host-monitor-1.2.1.mbpkg"),
            BuildFrontendMbpkg("host-monitor", "资源监控", "1.2.1", """["host.monitor/read"]""", untrustedPriv, untrustedPub, "Untrusted"));

        Assert.Equal(24, SystemPackageWhitelist.AllowedIds.Count);
        Assert.True(SystemPackageWhitelist.IsSystemPackage("ai-runtime"));
        Assert.True(SystemPackageWhitelist.IsSystemPackage("mistyberry-store"));
        Assert.True(SystemPackageWhitelist.IsSystemPackage("host-network"));
        Assert.False(SystemPackageWhitelist.IsSystemPackage("evil-app"));

        await StartKernelAsync(dataDir, sysPkgDir);
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");

        var seeder = _app!.Services.GetRequiredService<SystemPackageSeeder>();
        var secondRun = await seeder.SeedAsync();
        Assert.Equal(0, secondRun.InstalledCount);
        Assert.Equal(0, secondRun.UpgradedCount);
        Assert.Equal(3, secondRun.SkippedCount);
        Assert.Contains("evil-app-1.0.0.mbpkg", secondRun.RejectedFiles);
        Assert.Contains("host-monitor-1.2.1.mbpkg", secondRun.RejectedFiles);

        var db = _app.Services.GetRequiredService<SqliteDatabase>();
        var localFilesCaps = await db.QueryListAsync(
            "SELECT capability FROM app_capability_grants WHERE app_id = 'local-files' ORDER BY capability",
            r => r.GetString(0));
        Assert.Equal(["audit.write", "secrets.read"], localFilesCaps);

        var overview = await SendJsonAsync("system/apps/overview");
        var installed = overview.GetProperty("installed").EnumerateArray().ToArray();
        Assert.Equal(3, installed.Length);
        Assert.DoesNotContain(installed, item => item.GetProperty("appId").GetString() == "evil-app");
        Assert.DoesNotContain(installed, item => item.GetProperty("appId").GetString() == "host-monitor");
        Assert.All(installed, item =>
        {
            Assert.True(item.GetProperty("isSystemPackage").GetBoolean());
            Assert.False(item.GetProperty("canUninstall").GetBoolean());
        });

        var localFilesOverview = installed.Single(i => i.GetProperty("appId").GetString() == "local-files");
        Assert.True(localFilesOverview.GetProperty("hasBackend").GetBoolean());
        Assert.Equal("1.2.0", localFilesOverview.GetProperty("factoryVersion").GetString());

        var catalog = await SendJsonAsync("desktop/catalog");
        var catalogItems = catalog.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(3, catalogItems.Length);
        var filesCatalog = catalogItems.Single(i => i.GetProperty("id").GetString() == "local-files");
        Assert.Equal("http://192.168.1.232:82/packages/local-files/1.2.0/index.html", filesCatalog.GetProperty("entryUrl").GetString());
        Assert.Single(filesCatalog.GetProperty("services").EnumerateArray());

        using var rawClient = _app.GetTestClient();
        var factoryHtml = await rawClient.GetStringAsync("http://192.168.1.232:82/packages/local-files/1.2.0/index.html");
        Assert.Contains("FactoryFiles", factoryHtml, StringComparison.Ordinal);

        var uninstallFiles = await SendJsonAsync("system/apps/local-files", null, 409, "DELETE");
        Assert.Equal("system_package_uninstall_forbidden", uninstallFiles.GetProperty("code").GetString());
        var uninstallStore = await SendJsonAsync("system/apps/mistyberry-store", null, 409, "DELETE");
        Assert.Equal("system_package_uninstall_forbidden", uninstallStore.GetProperty("code").GetString());

        var upgradeBytes = BuildFullStackSystemMbpkg("local-files", "1.3.0", "UpgradedFiles", trustedPriv, trustedPub);
        var upgraded = await SendJsonAsync(
            "system/apps/install",
            $$"""{"fileName":"local-files-1.3.0.mbpkg","contentBase64":"{{Convert.ToBase64String(upgradeBytes)}}","grantedCapabilities":["audit.write"]}""",
            201);
        Assert.Equal("1.3.0", upgraded.GetProperty("activeVersion").GetString());
        Assert.Equal("1.2.0", upgraded.GetProperty("factoryVersion").GetString());
        Assert.True(upgraded.GetProperty("isSystemPackage").GetBoolean());
        Assert.False(upgraded.GetProperty("canUninstall").GetBoolean());

        var upgradedHtml = await rawClient.GetStringAsync("http://192.168.1.232:82/packages/local-files/1.3.0/index.html");
        Assert.Contains("UpgradedFiles", upgradedHtml, StringComparison.Ordinal);

        var rolledBack = await SendJsonAsync("system/apps/local-files/rollback-factory", "{}");
        Assert.Equal("1.2.0", rolledBack.GetProperty("activeVersion").GetString());
        Assert.Equal("1.2.0", rolledBack.GetProperty("factoryVersion").GetString());
        var restoredHtml = await rawClient.GetStringAsync("http://192.168.1.232:82/packages/local-files/1.2.0/index.html");
        Assert.Contains("FactoryFiles", restoredHtml, StringComparison.Ordinal);

        await File.WriteAllBytesAsync(
            Path.Combine(sysPkgDir, "mistyberry-store-1.1.0.mbpkg"),
            BuildFrontendMbpkg("mistyberry-store", "软件中心", "1.1.0", """["system.apps.manage"]""", trustedPriv, trustedPub, "FactoryStore110"));
        var upgradeSeed = await seeder.SeedAsync();
        Assert.Equal(1, upgradeSeed.UpgradedCount);
        var storeHtml = await rawClient.GetStringAsync("http://192.168.1.232:82/packages/mistyberry-store/1.1.0/index.html");
        Assert.Contains("FactoryStore110", storeHtml, StringComparison.Ordinal);
    }

    /// <summary>
    /// 验证全部 24 项真实 apps/system 清单播种后 /api/desktop/catalog 返回项完全符合桌面目录校验契约
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task AllTwentyTwoRealSystemManifestsProduceValidDesktopCatalogEntries()
    {
        var repoRoot = LocateRepoRoot();
        var appsSystemDir = Path.Combine(repoRoot, "apps", "system");
        Assert.True(Directory.Exists(appsSystemDir), $"Expected apps/system directory at {appsSystemDir}");

        var dataDir = Path.Combine(_tempDir, "catalog-contract-data");
        var sysPkgDir = Path.Combine(_tempDir, "catalog-contract-mbpkgs");
        Directory.CreateDirectory(sysPkgDir);

        var preOpts = new KernelOptions { DataDirectory = dataDir };
        var localPub = new LocalPublisherKeyStore(preOpts);
        var trustedPriv = await File.ReadAllTextAsync(localPub.PrivateKeyPath);
        var trustedPub = localPub.PublicKeyPem;

        var fullStackIds = new HashSet<string>(StringComparer.Ordinal)
        {
            "local-files",
            "object-storage",
            "host-terminal",
            "host-network",
            "host-gateway",
            "host-backup",
        };

        var manifestDirs = Directory.GetDirectories(appsSystemDir)
            .Where(d => File.Exists(Path.Combine(d, "manifest.json")))
            .OrderBy(static d => d, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(24, manifestDirs.Length);

        foreach (var dir in manifestDirs)
        {
            var rawManifest = await File.ReadAllTextAsync(Path.Combine(dir, "manifest.json"));
            var parsed = JsonSerializer.Deserialize(rawManifest, MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest);
            Assert.NotNull(parsed);

            var stage = Path.Combine(_tempDir, "stage-real-" + parsed.Id);
            Directory.CreateDirectory(Path.Combine(stage, "web"));
            if (!parsed.Headless)
            {
                await File.WriteAllTextAsync(Path.Combine(stage, "web", parsed.WebEntry), $"<!doctype html><title>{parsed.Id}</title>");
            }
            if (parsed.Backend is not null)
            {
                Directory.CreateDirectory(Path.Combine(stage, "server", "linux-x64"));
                await File.WriteAllTextAsync(
                    Path.Combine(stage, "server", "linux-x64", parsed.Backend.Entrypoint),
                    "#!/bin/sh\nexit 0\n");
            }

            await File.WriteAllTextAsync(Path.Combine(stage, "manifest.json"), rawManifest);
            var mbpkgPath = Path.Combine(sysPkgDir, $"{parsed.Id}-{parsed.Version}.mbpkg");
            using (var fs = File.Create(mbpkgPath))
            {
                MbpkgArchiveBuilder.PackDirectory(stage, fs, trustedPriv, trustedPub);
            }
        }

        await StartKernelAsync(dataDir, sysPkgDir);
        var catalog = await SendJsonAsync("desktop/catalog?locale=zh-CN");
        var items = catalog.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(23, items.Length);
        Assert.DoesNotContain(items, x => x.GetProperty("id").GetString() == "ai-runtime");

        foreach (var item in items)
        {
            var id = item.GetProperty("id").GetString()!;
            var perms = item.GetProperty("permissions").EnumerateArray().Select(static p => p.GetString()!).ToArray();
            if (id == "ai-settings")
            {
                Assert.True(item.GetProperty("mbpkgBackend").GetBoolean());
                Assert.Equal("settings", item.GetProperty("aiManagement").GetString());
                Assert.Equal(["ai.settings/read"], perms);
                Assert.Equal(["ai.settings/edit", "ai.model/read"],
                    item.GetProperty("optionalPermissions").EnumerateArray().Select(static permission => permission.GetString()!).ToArray());
            }
            else if (fullStackIds.Contains(id))
            {
                Assert.True(item.GetProperty("mbpkgBackend").GetBoolean());
                Assert.Empty(perms);
                Assert.False(item.TryGetProperty("hostBackup", out _));
                Assert.False(item.TryGetProperty("hostGateway", out _));
                Assert.False(item.TryGetProperty("hostTerminal", out _));
                Assert.False(item.TryGetProperty("hostSftp", out _));
                Assert.False(item.TryGetProperty("storageManagement", out _));
                Assert.False(item.TryGetProperty("bucketStorage", out _));
                Assert.False(item.TryGetProperty("permissionMode", out _));
            }
            else if (id == "mistyberry-store")
            {
                Assert.Empty(perms);
                Assert.False(item.GetProperty("showOnDesktopByDefault").GetBoolean());
                Assert.False(item.GetProperty("navigation").GetProperty("visible").GetBoolean());
            }
            else
            {
                Assert.Single(perms);
                Assert.Contains('/', perms[0]);
            }
        }
    }

    /// <summary>
    /// 向上查找包含 MistyBerry.slnx 的仓库根目录
    /// </summary>
    /// <returns>仓库根目录绝对路径</returns>
    private static string LocateRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "MistyBerry.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Unable to locate MistyBerry.slnx from test output directory");
    }

    /// <summary>
    /// 验证跨应用服务发现 (GET /sdk/v1/services 与 /api/desktop/services), 能力校验转发, SSE 透传, SDK 客户端以及 :81 前端服务代理
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task CrossAppServiceIpcDiscoveryCapabilityCheckAndForwardingWorkEndToEnd()
    {
        var dataDir = Path.Combine(_tempDir, "ipc-data");
        await StartKernelAsync(dataDir, Path.Combine(_tempDir, "empty-sys"));
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");

        var localPub = _app!.Services.GetRequiredService<LocalPublisherKeyStore>();
        var privPem = await File.ReadAllTextAsync(localPub.PrivateKeyPath);
        var pubPem = localPub.PublicKeyPem;

        var providerMbpkg = BuildServiceProviderMbpkg(privPem, pubPem);
        var consumerMbpkg = BuildServiceConsumerMbpkg(privPem, pubPem);

        await SendJsonAsync(
            "system/apps/install",
            $$"""{"fileName":"provider-app-1.0.0.mbpkg","contentBase64":"{{Convert.ToBase64String(providerMbpkg)}}","grantedCapabilities":[]}""",
            201);
        await SendJsonAsync(
            "system/apps/install",
            $$"""{"fileName":"consumer-app-1.0.0.mbpkg","contentBase64":"{{Convert.ToBase64String(consumerMbpkg)}}","grantedCapabilities":[]}""",
            201);

        var desktopServicesZh = await SendJsonAsync("desktop/services?locale=zh-CN");
        var zhItems = desktopServicesZh.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(2, zhItems.Length);
        var searchZh = zhItems.Single(i => i.GetProperty("serviceId").GetString() == "search-index");
        Assert.Equal("provider-app", searchZh.GetProperty("appId").GetString());
        Assert.Equal("搜索索引", searchZh.GetProperty("name").GetString());
        Assert.Equal("service.provider-app.search", searchZh.GetProperty("requiredCapability").GetString());
        Assert.True(searchZh.GetProperty("hasBackend").GetBoolean());

        var defaultSvc = zhItems.Single(i => i.GetProperty("serviceId").GetString() == "default-cap");
        Assert.Equal("service.provider-app.default-cap", defaultSvc.GetProperty("requiredCapability").GetString());

        var discoveredByApp = await SendJsonAsync("apps/consumer-app/discover");
        var sdkItems = discoveredByApp.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(2, sdkItems.Length);
        Assert.Contains(sdkItems, i => i.GetProperty("appId").GetString() == "provider-app" && i.GetProperty("serviceId").GetString() == "search-index");

        var deniedCall = await SendJsonAsync("apps/consumer-app/call-search?q=mistyberry");
        Assert.Equal(403, deniedCall.GetProperty("status").GetInt32());
        Assert.Equal("capability_denied", deniedCall.GetProperty("body").GetProperty("code").GetString());

        var supervisor = _app.Services.GetRequiredService<AppProcessSupervisor>();
        Assert.Null(supervisor.GetSessionSnapshot("provider-app"));

        await SendJsonAsync(
            "system/apps/consumer-app",
            """{"enabled":true,"grantedCapabilities":["service.provider-app.search"]}""",
            200,
            "PUT");

        var allowedCall = await SendJsonAsync("apps/consumer-app/call-search?q=mistyberry");
        Assert.Equal(200, allowedCall.GetProperty("status").GetInt32());
        Assert.Equal("mistyberry", allowedCall.GetProperty("body").GetProperty("matched").GetString());
        Assert.Equal("/api/index/query?q=mistyberry", allowedCall.GetProperty("body").GetProperty("path").GetString());
        Assert.NotNull(supervisor.GetSessionSnapshot("provider-app"));

        var echoCall = await SendJsonAsync("apps/consumer-app/call-echo", """{"hello":"world"}""");
        Assert.Equal(200, echoCall.GetProperty("status").GetInt32());
        Assert.Equal("world", echoCall.GetProperty("body").GetProperty("echo").GetProperty("hello").GetString());

        var streamCall = await SendJsonAsync("apps/consumer-app/call-stream");
        Assert.Equal(200, streamCall.GetProperty("status").GetInt32());
        Assert.Contains("data: chunk-1", streamCall.GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.Contains("data: chunk-2", streamCall.GetProperty("text").GetString(), StringComparison.Ordinal);

        var defaultDenied = await SendJsonAsync("apps/consumer-app/call-default");
        Assert.Equal(403, defaultDenied.GetProperty("status").GetInt32());
        Assert.Equal("capability_denied", defaultDenied.GetProperty("body").GetProperty("code").GetString());

        var missingSvc = await SendJsonAsync("apps/consumer-app/call-missing");
        Assert.Equal(404, missingSvc.GetProperty("status").GetInt32());
        Assert.Equal("service_not_found", missingSvc.GetProperty("body").GetProperty("code").GetString());

        var directToken = (await SendJsonAsync("apps/consumer-app/token")).GetProperty("token").GetString()!;
        var kernelOpts = _app.Services.GetRequiredService<KernelOptions>();
        using (var sdkClient = new MistyBerryKernelSdkClient(kernelOpts.KernelSdkSocketPath, directToken))
        {
            var listed = await sdkClient.ListAppServicesAsync();
            Assert.Equal(2, listed.Items.Count);

            using var resp = await sdkClient.InvokeAppServiceAsync(
                "provider-app",
                "search-index",
                HttpMethod.Get,
                "query?q=sdkclient");
            var payload = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(payload);
            Assert.Equal("sdkclient", doc.RootElement.GetProperty("matched").GetString());
        }

        var desktopProxyAdmin = await SendJsonAsync("apps/provider-app/_service/search-index/query?q=desktop");
        Assert.Equal("desktop", desktopProxyAdmin.GetProperty("matched").GetString());

        await SendJsonAsync(
            "system/users",
            """{"username":"bob","password":"password2","displayName":"Bob","isAdmin":false,"allowSudo":false,"linuxUid":1002,"grantedAppIds":[]}""",
            201);
        var bobCreated = (await SendJsonAsync("system/users")).GetProperty("users").EnumerateArray()
            .Single(u => u.GetProperty("username").GetString() == "bob");
        var bobId = bobCreated.GetProperty("id").GetString()!;

        await SendJsonAsync("auth/login", """{"username":"bob","password":"password2"}""");
        var bobDenied = await SendJsonAsync("apps/provider-app/_service/search-index/query?q=bob", status: 403);
        Assert.Equal("app_access_denied", bobDenied.GetProperty("code").GetString());
        var bobServicesEmpty = await SendJsonAsync("desktop/services");
        Assert.Empty(bobServicesEmpty.GetProperty("items").EnumerateArray());

        await SendJsonAsync("auth/login", """{"username":"admin","password":"password123"}""");
        await SendJsonAsync(
            $"system/users/{bobId}",
            """{"displayName":"Bob","isAdmin":false,"allowSudo":false,"status":"active","grantedAppIds":["provider-app"]}""",
            200,
            "PUT");

        await SendJsonAsync("auth/login", """{"username":"bob","password":"password2"}""");
        var bobAllowed = await SendJsonAsync("apps/provider-app/_service/search-index/query?q=bob");
        Assert.Equal("bob", bobAllowed.GetProperty("matched").GetString());
        Assert.Equal("bob", bobAllowed.GetProperty("caller").GetString());
    }

    /// <summary>
    /// 构建纯前端签名 .mbpkg 字节数组
    /// </summary>
    /// <param name="appId">应用标识</param>
    /// <param name="name">应用名称</param>
    /// <param name="version">语义化版本</param>
    /// <param name="capabilitiesJson">能力数组 JSON</param>
    /// <param name="privateKeyPem">签名私钥</param>
    /// <param name="publicKeyPem">签名公钥</param>
    /// <param name="htmlMarker">页面识别标记</param>
    /// <returns>归档字节</returns>
    private byte[] BuildFrontendMbpkg(
        string appId,
        string name,
        string version,
        string capabilitiesJson,
        string privateKeyPem,
        string publicKeyPem,
        string htmlMarker)
    {
        var stage = Path.Combine(_tempDir, $"stage-{appId}-{version}-{Guid.NewGuid().ToString("N")[..6]}");
        Directory.CreateDirectory(Path.Combine(stage, "web"));
        File.WriteAllText(Path.Combine(stage, "web", "index.html"), $"<!doctype html><title>{htmlMarker}</title>");
        File.WriteAllText(
            Path.Combine(stage, "manifest.json"),
            $$"""
            {
              "schemaVersion": 1,
              "id": "{{appId}}",
              "name": "{{name}}",
              "description": "{{name}} package",
              "version": "{{version}}",
              "icon": "mistyberry:{{appId}}",
              "webEntry": "index.html",
              "defaultSize": { "width": 960, "height": 640 },
              "minSize": { "width": 640, "height": 440 },
              "capabilities": {{capabilitiesJson}},
              "backend": null,
              "locales": {
                "zh-CN": { "name": "{{name}}", "description": "{{name}} 中文" },
                "en-US": { "name": "{{appId}}", "description": "{{appId}} EN" }
              }
            }
            """);
        using var ms = new MemoryStream();
        MbpkgArchiveBuilder.PackDirectory(stage, ms, privateKeyPem, publicKeyPem);
        return ms.ToArray();
    }

    /// <summary>
    /// 构建带后端可执行入口与服务声明的系统全栈 .mbpkg 字节数组
    /// </summary>
    /// <param name="appId">系统应用标识</param>
    /// <param name="version">语义化版本</param>
    /// <param name="htmlMarker">前端页面标记</param>
    /// <param name="privateKeyPem">签名私钥</param>
    /// <param name="publicKeyPem">签名公钥</param>
    /// <returns>归档字节</returns>
    private byte[] BuildFullStackSystemMbpkg(
        string appId,
        string version,
        string htmlMarker,
        string privateKeyPem,
        string publicKeyPem)
    {
        var stage = Path.Combine(_tempDir, $"stage-fs-{appId}-{version}-{Guid.NewGuid().ToString("N")[..6]}");
        Directory.CreateDirectory(Path.Combine(stage, "web"));
        Directory.CreateDirectory(Path.Combine(stage, "server", "linux-x64"));
        File.WriteAllText(Path.Combine(stage, "web", "index.html"), $"<!doctype html><title>{htmlMarker}</title>");
        File.WriteAllText(Path.Combine(stage, "server", "linux-x64", "files-server"), "#!/bin/sh\nexit 0\n");
        File.WriteAllText(
            Path.Combine(stage, "manifest.json"),
            $$"""
            {
              "schemaVersion": 1,
              "id": "{{appId}}",
              "name": "文件管理",
              "description": "全栈系统文件管理器",
              "version": "{{version}}",
              "icon": "mistyberry:local-files",
              "webEntry": "index.html",
              "defaultSize": { "width": 1200, "height": 760 },
              "minSize": { "width": 840, "height": 540 },
              "capabilities": ["audit.write", "secrets.read"],
              "backend": { "entrypoint": "files-server", "idleTimeoutSeconds": 120 },
              "intents": [
                { "id": "reveal-path", "name": "打开目录", "description": "定位指定目录" }
              ],
              "services": [
                {
                  "id": "file-index",
                  "name": "本地文件索引",
                  "pathPrefix": "/index",
                  "requiredCapability": "service.local-files.index",
                  "description": "查询本地文件索引"
                }
              ]
            }
            """);
        using var ms = new MemoryStream();
        MbpkgArchiveBuilder.PackDirectory(stage, ms, privateKeyPem, publicKeyPem);
        return ms.ToArray();
    }

    /// <summary>
    /// 构建对外提供跨应用服务的 Python UDS 全栈测试包
    /// </summary>
    /// <param name="privateKeyPem">签名私钥</param>
    /// <param name="publicKeyPem">签名公钥</param>
    /// <returns>归档字节</returns>
    private byte[] BuildServiceProviderMbpkg(string privateKeyPem, string publicKeyPem)
    {
        var stage = Path.Combine(_tempDir, "stage-provider");
        Directory.CreateDirectory(Path.Combine(stage, "web"));
        Directory.CreateDirectory(Path.Combine(stage, "server", "linux-x64"));
        File.WriteAllText(Path.Combine(stage, "web", "index.html"), "<!doctype html><title>Provider</title>");
        File.WriteAllText(
            Path.Combine(stage, "manifest.json"),
            """
            {
              "schemaVersion": 1,
              "id": "provider-app",
              "name": "Provider App",
              "description": "Provides app services",
              "version": "1.0.0",
              "icon": "lucide:server",
              "webEntry": "index.html",
              "defaultSize": { "width": 800, "height": 600 },
              "minSize": { "width": 480, "height": 360 },
              "capabilities": [],
              "backend": { "entrypoint": "provider-server", "idleTimeoutSeconds": 120 },
              "services": [
                {
                  "id": "search-index",
                  "name": "Search Index",
                  "pathPrefix": "/api/index",
                  "requiredCapability": "service.provider-app.search",
                  "description": "Query indexed items",
                  "locales": {
                    "zh-CN": { "name": "搜索索引", "description": "查询索引条目" },
                    "en-US": { "name": "Search Index", "description": "Query indexed items" }
                  }
                },
                {
                  "id": "default-cap",
                  "name": "Default Cap",
                  "pathPrefix": "/default"
                }
              ]
            }
            """);

        const string pyServer = """
            #!/usr/bin/env python3
            import http.server, json, os, socketserver, urllib.parse

            APP_SOCK = os.environ["MISTYBERRY_APP_SOCKET"]

            class Handler(http.server.BaseHTTPRequestHandler):
                def log_message(self, fmt, *args):
                    pass
                def do_GET(self):
                    caller = self.headers.get("X-MistyBerry-Username", "")
                    parsed = urllib.parse.urlparse(self.path)
                    qs = urllib.parse.parse_qs(parsed.query)
                    if parsed.path == "/api/index/query":
                        out = json.dumps({
                            "matched": qs.get("q", [""])[0],
                            "path": self.path,
                            "caller": caller
                        }).encode("utf-8")
                        self.send_response(200)
                        self.send_header("Content-Type", "application/json")
                        self.send_header("Content-Length", str(len(out)))
                        self.end_headers()
                        self.wfile.write(out)
                    elif parsed.path == "/api/index/stream":
                        body = b"data: chunk-1\n\ndata: chunk-2\n\n"
                        self.send_response(200)
                        self.send_header("Content-Type", "text/event-stream")
                        self.send_header("Content-Length", str(len(body)))
                        self.end_headers()
                        self.wfile.write(body)
                    elif parsed.path == "/default/ping":
                        out = json.dumps({"pong": True}).encode("utf-8")
                        self.send_response(200)
                        self.send_header("Content-Type", "application/json")
                        self.send_header("Content-Length", str(len(out)))
                        self.end_headers()
                        self.wfile.write(out)
                    else:
                        self.send_response(404)
                        self.end_headers()
                def do_POST(self):
                    if self.path == "/api/index/echo":
                        length = int(self.headers.get("Content-Length", "0"))
                        raw = self.rfile.read(length) if length > 0 else b"{}"
                        out = json.dumps({"echo": json.loads(raw.decode("utf-8"))}).encode("utf-8")
                        self.send_response(200)
                        self.send_header("Content-Type", "application/json")
                        self.send_header("Content-Length", str(len(out)))
                        self.end_headers()
                        self.wfile.write(out)
                    else:
                        self.send_response(404)
                        self.end_headers()

            if os.path.exists(APP_SOCK):
                os.unlink(APP_SOCK)

            class UnixHttpServer(socketserver.UnixStreamServer):
                allow_reuse_address = True

            with UnixHttpServer(APP_SOCK, Handler) as srv:
                srv.serve_forever()
            """;

        File.WriteAllText(
            Path.Combine(stage, "server", "linux-x64", "provider-server"),
            pyServer.Replace("\r\n", "\n", StringComparison.Ordinal));
        using var ms = new MemoryStream();
        MbpkgArchiveBuilder.PackDirectory(stage, ms, privateKeyPem, publicKeyPem);
        return ms.ToArray();
    }

    /// <summary>
    /// 构建通过内核 SDK 套接字调用其他软件服务的 Python UDS 全栈测试包
    /// </summary>
    /// <param name="privateKeyPem">签名私钥</param>
    /// <param name="publicKeyPem">签名公钥</param>
    /// <returns>归档字节</returns>
    private byte[] BuildServiceConsumerMbpkg(string privateKeyPem, string publicKeyPem)
    {
        var stage = Path.Combine(_tempDir, "stage-consumer");
        Directory.CreateDirectory(Path.Combine(stage, "web"));
        Directory.CreateDirectory(Path.Combine(stage, "server", "linux-x64"));
        File.WriteAllText(Path.Combine(stage, "web", "index.html"), "<!doctype html><title>Consumer</title>");
        File.WriteAllText(
            Path.Combine(stage, "manifest.json"),
            """
            {
              "schemaVersion": 1,
              "id": "consumer-app",
              "name": "Consumer App",
              "description": "Consumes app services via Kernel SDK",
              "version": "1.0.0",
              "icon": "lucide:plug",
              "webEntry": "index.html",
              "defaultSize": { "width": 800, "height": 600 },
              "minSize": { "width": 480, "height": 360 },
              "capabilities": ["service.provider-app.search", "service.provider-app.default-cap"],
              "backend": { "entrypoint": "consumer-server", "idleTimeoutSeconds": 120 }
            }
            """);

        const string pyServer = """
            #!/usr/bin/env python3
            import http.client, http.server, json, os, socket, socketserver, urllib.parse

            APP_SOCK = os.environ["MISTYBERRY_APP_SOCKET"]
            SDK_SOCK = os.environ["MISTYBERRY_KERNEL_SDK_SOCKET"]
            TOKEN = os.environ["MISTYBERRY_APP_INSTANCE_TOKEN"]

            class UdsConn(http.client.HTTPConnection):
                def __init__(self, sock_path):
                    super().__init__("localhost")
                    self.sock_path = sock_path
                def connect(self):
                    self.sock = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
                    self.sock.connect(self.sock_path)

            def call_sdk_raw(method, path, body=None, trace_id=None):
                conn = UdsConn(SDK_SOCK)
                headers = {"Authorization": f"Bearer {TOKEN}"}
                if trace_id:
                    headers["X-MistyBerry-Trace-Id"] = trace_id
                if body is not None:
                    headers["Content-Type"] = "application/json"
                conn.request(method, path, body=body, headers=headers)
                resp = conn.getresponse()
                data = resp.read().decode("utf-8")
                conn.close()
                return resp.status, data

            class Handler(http.server.BaseHTTPRequestHandler):
                def log_message(self, fmt, *args):
                    pass
                def write_json(self, status, obj):
                    out = json.dumps(obj).encode("utf-8")
                    self.send_response(status)
                    self.send_header("Content-Type", "application/json")
                    self.send_header("Content-Length", str(len(out)))
                    self.end_headers()
                    self.wfile.write(out)
                def do_GET(self):
                    parsed = urllib.parse.urlparse(self.path)
                    trace = self.headers.get("X-MistyBerry-Trace-Id")
                    if parsed.path == "/discover":
                        st, data = call_sdk_raw("GET", "/sdk/v1/services", trace_id=trace)
                        self.write_json(st, json.loads(data))
                    elif parsed.path == "/call-search":
                        qs = ("?" + parsed.query) if parsed.query else ""
                        st, data = call_sdk_raw("GET", f"/sdk/v1/services/provider-app/search-index/query{qs}", trace_id=trace)
                        self.write_json(200, {"status": st, "body": json.loads(data) if data else {}})
                    elif parsed.path == "/call-stream":
                        st, data = call_sdk_raw("GET", "/sdk/v1/services/provider-app/search-index/stream", trace_id=trace)
                        self.write_json(200, {"status": st, "text": data})
                    elif parsed.path == "/call-default":
                        st, data = call_sdk_raw("GET", "/sdk/v1/services/provider-app/default-cap/ping", trace_id=trace)
                        self.write_json(200, {"status": st, "body": json.loads(data) if data else {}})
                    elif parsed.path == "/call-missing":
                        st, data = call_sdk_raw("GET", "/sdk/v1/services/provider-app/no-such-svc/ping", trace_id=trace)
                        self.write_json(200, {"status": st, "body": json.loads(data) if data else {}})
                    elif parsed.path == "/token":
                        self.write_json(200, {"token": TOKEN})
                    else:
                        self.send_response(404)
                        self.end_headers()
                def do_POST(self):
                    if self.path == "/call-echo":
                        length = int(self.headers.get("Content-Length", "0"))
                        raw = self.rfile.read(length) if length > 0 else b"{}"
                        st, data = call_sdk_raw("POST", "/sdk/v1/services/provider-app/search-index/echo", body=raw)
                        self.write_json(200, {"status": st, "body": json.loads(data) if data else {}})
                    else:
                        self.send_response(404)
                        self.end_headers()

            if os.path.exists(APP_SOCK):
                os.unlink(APP_SOCK)

            class UnixHttpServer(socketserver.UnixStreamServer):
                allow_reuse_address = True

            with UnixHttpServer(APP_SOCK, Handler) as srv:
                srv.serve_forever()
            """;

        File.WriteAllText(
            Path.Combine(stage, "server", "linux-x64", "consumer-server"),
            pyServer.Replace("\r\n", "\n", StringComparison.Ordinal));
        using var ms = new MemoryStream();
        MbpkgArchiveBuilder.PackDirectory(stage, ms, privateKeyPem, publicKeyPem);
        return ms.ToArray();
    }

    /// <summary>
    /// 启动指定数据目录与系统包目录的微内核测试宿主并初始化管理员账号
    /// </summary>
    /// <param name="dataDir">数据目录</param>
    /// <param name="systemPackagesDir">系统软件包目录</param>
    /// <returns>异步启动任务</returns>
    private async Task StartKernelAsync(string dataDir, string systemPackagesDir)
    {
        _app = await KernelApplication.BuildInitializedAsync(
            [],
            opts =>
            {
                opts.DataDirectory = dataDir;
                opts.SystemPackagesDirectory = systemPackagesDir;
                opts.HostAgentSocketPath = Path.Combine(_tempDir, "missing-agent.sock");
                opts.AutoSyncLinuxUsersOnStartup = false;
            },
            bindKestrelPorts: false,
            configureBuilder: b => b.WebHost.UseTestServer());
        await _app.StartAsync();
        _client = _app.GetTestClient();
        _client.BaseAddress = new Uri("http://192.168.1.232:81/api/");
        _client.DefaultRequestHeaders.Add("Origin", "http://192.168.1.232:81");
        await SendJsonAsync(
            "auth/bootstrap",
            """{"username":"admin","displayName":"OS Admin","password":"password123"}""");
    }

    /// <summary>
    /// 发送 JSON 请求并校验期望 HTTP 状态码
    /// </summary>
    /// <param name="path">相对 API 路径</param>
    /// <param name="body">可选 JSON 请求体</param>
    /// <param name="status">期望状态码</param>
    /// <param name="method">可选 HTTP 方法</param>
    /// <returns>响应 JSON 根元素克隆</returns>
    private async Task<JsonElement> SendJsonAsync(string path, string? body = null, int status = 200, string? method = null)
    {
        var req = new HttpRequestMessage(new HttpMethod(method ?? (body is null ? "GET" : "POST")), path);
        req.Headers.Add("X-MistyBerry-Shell", "1");
        if (body is not null)
        {
            req.Content = new StringContent(body, Encoding.UTF8, "application/json");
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

        var text = await resp.Content.ReadAsStringAsync();
        Assert.Equal((HttpStatusCode)status, resp.StatusCode);
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.Clone();
    }
}
