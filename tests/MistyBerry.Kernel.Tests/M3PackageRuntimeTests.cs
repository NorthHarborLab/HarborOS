using MistyBerry.Kernel.Contracts;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using MistyBerry.Crypto;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Packages;
using MistyBerry.Packager;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证 M3 .mbpkg 签名校验安装, :82 静态沙箱隔离, 双 UDS 按需冷启动唤醒, 系统能力网关动态授权与卸载闭环
/// </summary>
public sealed partial class M3PackageRuntimeTests : IAsyncLifetime
{
    /// <summary>
    /// 隔离测试数据根目录
    /// </summary>
    private readonly string _tempDir = Directory.CreateTempSubdirectory("harbor-m3-").FullName;

    /// <summary>
    /// 测试微内核宿主实例
    /// </summary>
    private WebApplication? _app;

    /// <summary>
    /// 管理员测试 HTTP 客户端
    /// </summary>
    private HttpClient? _client;

    /// <summary>
    /// 保持逐用例按需创建宿主
    /// </summary>
    /// <returns>已完成的初始化任务</returns>
    public Task InitializeAsync() => Task.CompletedTask;

    /// <summary>
    /// 停止测试宿主及全部按需唤醒的软件包进程并清理临时目录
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
    /// 本机发布者旧品牌默认名随启动迁移, 已自定义的名称保持不变
    /// </summary>
    /// <returns>版本化品牌迁移回归任务</returns>
    [Fact]
    public async Task BuiltinPublisherLegacyBrandMigratesWithoutOverwritingCustomName()
    {
        await StartKernelAsync();
        var publisher = _app!.Services.GetRequiredService<LocalPublisherKeyStore>();
        var db = _app.Services.GetRequiredService<MistyBerry.Sqlite.SqliteDatabase>();
        await db.ExecuteWriteAsync("UPDATE trusted_publishers SET name = 'HarborOS Local Publisher' WHERE key_id = $id",
            p => p.AddWithValue("$id", publisher.KeyId));
        await publisher.EnsureSeededAsync(db);
        var displayName = await db.QuerySingleOrDefaultAsync("SELECT name FROM trusted_publishers WHERE key_id = $id",
            r => r.GetString(0), p => p.AddWithValue("$id", publisher.KeyId));
        Assert.Equal(LocalPublisherKeyStore.BuiltinPublisherName, displayName);
        await db.ExecuteWriteAsync("UPDATE trusted_publishers SET name = 'Custom Publisher' WHERE key_id = $id",
            p => p.AddWithValue("$id", publisher.KeyId));
        await publisher.EnsureSeededAsync(db);
        displayName = await db.QuerySingleOrDefaultAsync("SELECT name FROM trusted_publishers WHERE key_id = $id",
            r => r.GetString(0), p => p.AddWithValue("$id", publisher.KeyId));
        Assert.Equal("Custom Publisher", displayName);
    }

    /// <summary>
    /// 桌面事件流仍在线时关闭内核, 核验真实的按需进程和套接字均被收回
    /// </summary>
    /// <returns>内核停机回归任务</returns>
    [Fact]
    public async Task ShutdownWithLiveStreamReapsBackend()
    {
        await StartKernelAsync();
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");
        var (pub, priv) = PackageSigner.GenerateKeyPair();
        var archive = Convert.ToBase64String(BuildPythonUdsFullStackMbpkg(priv, pub));
        await SendJsonAsync("system/apps/publishers", JsonSerializer.Serialize(
            new TrustPublisherInput("Shutdown Test", pub), KernelJsonContext.Default.TrustPublisherInput), 201);
        await SendJsonAsync("system/apps/install",
            $$"""{"fileName":"hello-uds-1.0.0.mbpkg","contentBase64":"{{archive}}","grantedCapabilities":["notifications.send"]}""", 201);
        var supervisor = _app!.Services.GetRequiredService<AppProcessSupervisor>();
        var session = await supervisor.EnsureRunningAsync("hello-uds");
        using var child = System.Diagnostics.Process.GetProcessById(session.Pid);
        using var response = await _client!.GetAsync("system/events/stream", HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(File.Exists(session.SocketPath));
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await _app.StopAsync(deadline.Token);
        await response.Content.CopyToAsync(Stream.Null, deadline.Token);
        Assert.True(child.HasExited);
        Assert.False(File.Exists(session.SocketPath));
        Assert.Null(supervisor.GetSessionSnapshot("hello-uds"));
    }

    /// <summary>
    /// 验证未信任签名拦截, 信任发布者后安装全栈 .mbpkg, 按需唤醒 UDS 后端, 借用 kernel-sdk.sock 能力与动态撤权/授权及干净卸载
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task FullStackMbpkgInstallOnDemandWakeDualUdsCapabilitiesAndUninstallWorkEndToEnd()
    {
        await StartKernelAsync();
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");

        await SendJsonAsync(
            "system/secrets",
            """{"secretKey":"demo_db_pwd","name":"Demo DB Password","category":"database","description":"Test","plaintext":"s3cr3t-pg-pass","allowedAppIds":["hello-uds"]}""",
            201);

        var (pubPem, privPem) = PackageSigner.GenerateKeyPair();
        var mbpkgBytes = BuildPythonUdsFullStackMbpkg(privPem, pubPem);
        var base64Mbpkg = Convert.ToBase64String(mbpkgBytes);
        await SendJsonAsync("system/apps/install",
            $$"""{"fileName":"hello-uds-1.0.0.hpkg","contentBase64":"{{base64Mbpkg}}","grantedCapabilities":["notifications.send"]}""", 400);


        var untrusted = await SendJsonAsync(
            "system/apps/install",
            $$"""{"fileName":"hello-uds-1.0.0.mbpkg","contentBase64":"{{base64Mbpkg}}","grantedCapabilities":["notifications.send"]}""",
            403);
        Assert.Equal("mbpkg_untrusted_publisher", untrusted.GetProperty("code").GetString());

        var trustedPub = await SendJsonAsync(
            "system/apps/publishers",
            JsonSerializer.Serialize(
                new MistyBerry.Kernel.Contracts.TrustPublisherInput("ThirdParty Lab", pubPem),
                MistyBerry.Kernel.Contracts.KernelJsonContext.Default.TrustPublisherInput),
            201);
        Assert.Equal(PackageSigner.ComputeKeyId(pubPem), trustedPub.GetProperty("keyId").GetString());

        var installed = await SendJsonAsync(
            "system/apps/install",
            $$"""{"fileName":"hello-uds-1.0.0.mbpkg","contentBase64":"{{base64Mbpkg}}","grantedCapabilities":["notifications.send"]}""",
            201);
        Assert.Equal("hello-uds", installed.GetProperty("appId").GetString());
        Assert.Equal("stopped", installed.GetProperty("runtimeState").GetString());

        var catalog = await SendJsonAsync("desktop/catalog");
        var appEntry = catalog.GetProperty("items").EnumerateArray()
            .First(i => i.GetProperty("id").GetString() == "hello-uds");
        Assert.Equal("http://192.168.1.232:82/packages/hello-uds/1.0.0/index.html", appEntry.GetProperty("entryUrl").GetString());

        using var rawClient = _app!.GetTestClient();
        using var webResp = await rawClient.GetAsync("http://192.168.1.232:82/packages/hello-uds/1.0.0/index.html");
        Assert.Equal(HttpStatusCode.OK, webResp.StatusCode);
        Assert.Contains("Hello UDS Sandbox", await webResp.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        using var serverBlocked = await rawClient.GetAsync("http://192.168.1.232:82/packages/hello-uds/1.0.0/linux-x64/hello-server");
        Assert.Equal(HttpStatusCode.NotFound, serverBlocked.StatusCode);

        var coldWake = await SendJsonAsync("apps/hello-uds/echo");
        Assert.Equal("admin", coldWake.GetProperty("caller").GetString());
        Assert.Equal("hello-uds", coldWake.GetProperty("sdkContext").GetProperty("appId").GetString());
        Assert.True(coldWake.GetProperty("noticeSent").GetBoolean());

        var inbox = await SendJsonAsync("desktop/inbox");
        Assert.Contains(
            inbox.GetProperty("items").EnumerateArray(),
            m => m.GetProperty("source").GetString() == "hello-uds");

        var overviewRunning = await SendJsonAsync("system/apps/overview");
        var runningDto = overviewRunning.GetProperty("installed").EnumerateArray()
            .First(a => a.GetProperty("appId").GetString() == "hello-uds");
        Assert.Equal("running", runningDto.GetProperty("runtimeState").GetString());
        Assert.True(runningDto.GetProperty("pid").GetInt32() > 0);

        var deniedSecret = await SendJsonAsync("apps/hello-uds/read-secret", status: 403);
        Assert.Equal("capability_denied", deniedSecret.GetProperty("code").GetString());

        await SendJsonAsync(
            "system/apps/hello-uds",
            """{"enabled":true,"grantedCapabilities":["notifications.send","secrets.read"]}""",
            200,
            "PUT");

        var allowedSecret = await SendJsonAsync("apps/hello-uds/read-secret");
        Assert.Equal("s3cr3t-pg-pass", allowedSecret.GetProperty("plaintext").GetString());

        var stopped = await SendJsonAsync("system/apps/hello-uds/runtime", """{"action":"stop"}""");
        Assert.Equal("stopped", stopped.GetProperty("runtimeState").GetString());

        await SendRawAsync("system/apps/hello-uds", null, 204, "DELETE");
        using var afterUninstall = await rawClient.GetAsync("http://192.168.1.232:82/packages/hello-uds/1.0.0/index.html");
        Assert.Equal(HttpStatusCode.NotFound, afterUninstall.StatusCode);
    }

    /// <summary>
    /// 验证管理员读取各范围限额, 提权写入, 旧版本冲突和删除后不会恢复旧策略
    /// </summary>
    /// <returns>隔离内核的限额管理往返验证任务</returns>
    [Fact]
    public async Task AiBudgetPoliciesRoundTripWithVersionChecks()
    {
        await StartKernelAsync();
        const string path = "system/ai/budgets";
        Assert.Empty((await SendJsonAsync(path)).EnumerateArray());
        await SendRawAsync(path + "?scopeKey=global&updatedAtMs=1", null, 403, "DELETE");
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");
        const string policy = """{"scopeKey":"global","dailyLimitUsd":"0.012345","maxOutputTokens":450,"maxConcurrency":1,"updatedAtMs":0}""";
        foreach (var scope in new[] { "app:", "account:0", "account:01", "task:writer:", "task:writer", "task:writer:a b" })
        {
            await SendRawAsync(path, policy.Replace("global", scope, StringComparison.Ordinal), 400, "PUT");
        }
        foreach (var scope in new[] { "global", "app:harbor-mind", "account:123", "task:writer:export-1" })
        {
            await SendRawAsync(path, policy.Replace("global", scope, StringComparison.Ordinal), 204, "PUT");
        }
        var list = await SendJsonAsync(path);
        Assert.Equal(4, list.GetArrayLength());
        var row = Assert.Single(list.EnumerateArray(), item => item.GetProperty("scopeKey").GetString() == "global");
        Assert.Equal("0.012345", row.GetProperty("dailyLimitUsd").GetString());
        Assert.Equal(450, row.GetProperty("maxOutputTokens").GetInt32());
        Assert.Equal(1, row.GetProperty("maxConcurrency").GetInt32());
        var stamp = row.GetProperty("updatedAtMs").GetInt64();
        Assert.True(stamp > 0);
        _client!.DefaultRequestHeaders.Add("If-None-Match", "*");
        await SendRawAsync(path, policy, 409, "PUT");
        _client.DefaultRequestHeaders.Remove("If-None-Match");
        var update = row.GetRawText().Replace("0.012345", "0", StringComparison.Ordinal);
        await SendRawAsync(path, update, 204, "PUT");
        await SendRawAsync(path, update, 409, "PUT");
        await SendRawAsync($"{path}?scopeKey=global&updatedAtMs={stamp}", null, 409, "DELETE");
        var fresh = Assert.Single((await SendJsonAsync(path)).EnumerateArray(),
            item => item.GetProperty("scopeKey").GetString() == "global");
        Assert.Equal("0", fresh.GetProperty("dailyLimitUsd").GetString());
        var next = fresh.GetProperty("updatedAtMs").GetInt64();
        await SendRawAsync($"{path}?scopeKey=global&updatedAtMs={next}", null, 204, "DELETE");
        await SendRawAsync(path, update, 409, "PUT");
        Assert.Equal(3, (await SendJsonAsync(path)).GetArrayLength());
    }

    /// <summary>
    /// 核验预算管理需要在场提权, 未知账单只能核销一次且取消的审批不能执行
    /// </summary>
    /// <returns>异步接口测试任务</returns>
    [Fact]
    public async Task BudgetReconciliationAndConsentCancellationAreSingleUse()
    {
        await StartKernelAsync();
        const string policy = """{"scopeKey":"global","dailyLimitUsd":"2.50","maxOutputTokens":200,"maxConcurrency":2,"updatedAtMs":0}""";
        await SendRawAsync("system/ai/budgets", policy, 403, "PUT");
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");
        await SendRawAsync("system/ai/budgets", policy, 204, "PUT");
        await SendRawAsync("system/ai/cli-reservations", """{"engine":"local","model":"test","ceilingUsd":"0.3"}""", 204, "PUT");
        var ai = _app!.Services.GetRequiredKeyedService<MistyBerry.Sqlite.SqliteDatabase>("Ai");
        var id = MistyBerry.Sqlite.SnowflakeId.NewId();
        await ai.ExecuteWriteAsync("""
            INSERT INTO ai_invocations(id,account_id,caller_source,model_logical_name,upstream_model,prompt_tokens,
              completion_tokens,cost_decimal,duration_ms,status,created_at_ms)
            VALUES($id,1,'app:writer','test','test',1,1,'2.50',1,'unconfirmed',1)
            """, p => p.AddWithValue("$id", id));
        var path = $"system/ai/budgets/{id}/settlement";
        await SendRawAsync(path, """{"cost":"0.25"}""", 204, "PUT");
        await SendRawAsync(path, """{"cost":"0.45"}""", 409, "PUT");
        Assert.Equal("0.25", await ai.QueryScalarStringAsync(
            "SELECT cost_decimal FROM ai_invocations WHERE id=$id", p => p.AddWithValue("$id", id)));
        const string export = """{"appId":"writer","version":"1","taskId":"export-1","name":"report","content":"test"}""";
        var proposal = await SendJsonAsync("governance/exports", export, 201);
        var route = $"governance/consents/{proposal.GetProperty("id").GetString()}";
        await SendRawAsync(route + "/cancel", "{}", 204);
        await SendRawAsync(route + "/export", export, 409);

        var core = _app.Services.GetRequiredService<MistyBerry.Sqlite.SqliteDatabase>();
        await core.ExecuteWriteAsync("""
            INSERT INTO installed_apps(app_id,name,active_version,enabled,has_backend,publisher_key_id,manifest_json,installed_at_ms,updated_at_ms)
            VALUES('writer','Writer','1',1,1,'test','{}',1,1);
            INSERT INTO app_capability_grants VALUES('writer','workspace.rw',1,1);
            """);
        var accepted = await SendJsonAsync("governance/exports", export, 201);
        route = $"governance/consents/{accepted.GetProperty("id").GetString()}";
        await SendRawAsync(route + "/approve", """{"reason":"test"}""");
        await SendRawAsync(route + "/export", export, 204);
        await SendRawAsync(route + "/export", export, 409);
        await SendRawAsync(route + "/export/rollback", export, 204);
        await SendRawAsync(route + "/export/rollback", export, 409);
        Assert.Equal(1, await core.QueryScalarInt64Async("SELECT count(*) FROM export_receipts WHERE rolled_back=1"));
    }

    /// <summary>
    /// 验证常驻包隐藏桌面入口且停用时拒绝并发唤醒, 同时拒绝缺少必要入口的包
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task SignedDaemonWithoutWebIsManagedButHidden()
    {
        var (pub, key) = PackageSigner.GenerateKeyPair();
        BuildPythonUdsFullStackMbpkg(key, pub);
        var root = Path.Combine(_tempDir, "pkg-src");
        Directory.Delete(Path.Combine(root, "web"), true);
        using var archive = new MemoryStream();
        Assert.Throws<InvalidOperationException>(() => MbpkgArchiveBuilder.PackDirectory(root, archive, key, pub));
        var manifest = Path.Combine(root, "manifest.json");
        var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(manifest))!.AsObject();
        node.Remove("webEntry");
        node.Remove("defaultSize");
        node.Remove("minSize");
        node["backend"] = new System.Text.Json.Nodes.JsonObject
        {
            ["entrypoint"] = "hello-server",
            ["lifecycle"] = "daemon",
            ["headless"] = true
        };
        File.WriteAllText(manifest, node.ToJsonString());
        archive.SetLength(0);
        MbpkgArchiveBuilder.PackDirectory(root, archive, key, pub);
        archive.Position = 0;
        Assert.Throws<InvalidOperationException>(() => MbpkgArchiveBuilder.VerifyAndExtractSplit(
            archive, PackageSigner.GenerateKeyPair().Item1, Path.Combine(root, "public"), Path.Combine(root, "private")));
        archive.Position = 0;
        MbpkgArchiveBuilder.VerifyAndExtractSplit(archive, pub, Path.Combine(_tempDir, "public"), Path.Combine(_tempDir, "private"));
        node["version"] = "1.1.0";
        File.WriteAllText(manifest, node.ToJsonString());
        using var update = new MemoryStream();
        MbpkgArchiveBuilder.PackDirectory(root, update, key, pub);
        File.Delete(Path.Combine(root, "server", "linux-x64", "hello-server"));
        Assert.Throws<InvalidOperationException>(() => MbpkgArchiveBuilder.PackDirectory(root, Stream.Null, key, pub));

        await StartKernelAsync();
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");
        await SendJsonAsync("system/apps/publishers", JsonSerializer.Serialize(
            new MistyBerry.Kernel.Contracts.TrustPublisherInput("Lab", pub),
            MistyBerry.Kernel.Contracts.KernelJsonContext.Default.TrustPublisherInput), 201);
        await SendJsonAsync("system/apps/install",
            $$"""{"fileName":"hello-uds-1.0.0.mbpkg","contentBase64":"{{Convert.ToBase64String(archive.ToArray())}}","grantedCapabilities":["notifications.send"]}""", 201);
        var catalog = await SendJsonAsync("desktop/catalog");
        Assert.DoesNotContain(catalog.GetProperty("items").EnumerateArray(), item => item.GetProperty("id").GetString() == "hello-uds");
        await StartKernelAsync(restart: true);
        var supervisor = _app!.Services.GetRequiredService<AppProcessSupervisor>();
        Assert.NotNull(supervisor.GetSessionSnapshot("hello-uds"));
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");
        Assert.Equal("admin", (await SendJsonAsync("apps/hello-uds/echo")).GetProperty("caller").GetString());
        foreach (var (version, source) in new[] { ("1.1.0", update), ("1.0.0", archive) })
        {
            var request = new InstallMbpkgUploadInput($"hello-uds-{version}.mbpkg",
                Convert.ToBase64String(source.ToArray()), ["notifications.send"]);
            if (version == "1.0.0")
            {
                await SendJsonAsync("system/apps/install", JsonSerializer.Serialize(
                    request, KernelJsonContext.Default.InstallMbpkgUploadInput), 409);
                request = request with { AllowDowngrade = true };
            }

            await SendJsonAsync("system/apps/install", JsonSerializer.Serialize(
                request, KernelJsonContext.Default.InstallMbpkgUploadInput), 201);
            var context = (await SendJsonAsync("apps/hello-uds/echo")).GetProperty("sdkContext");
            Assert.Equal(version, context.GetProperty("version").GetString());
        }
        var disable = SendJsonAsync("system/apps/hello-uds", """{"enabled":false,"grantedCapabilities":[]}""", 200, "PUT");
        // 模拟常驻调度器在旧实例注销时立即尝试拉起, 即使停用请求尚未返回也必须拒绝
        while (!disable.IsCompleted && supervisor.GetSessionSnapshot("hello-uds") is not null)
        {
            await Task.Delay(1);
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => supervisor.EnsureRunningAsync("hello-uds"));
        var disabled = await disable;
        Assert.Equal("stopped", disabled.GetProperty("runtimeState").GetString());
        Assert.Null(supervisor.GetSessionSnapshot("hello-uds"));
        var installed = (await SendJsonAsync("system/apps/overview")).GetProperty("installed").EnumerateArray()
            .Single(item => item.GetProperty("appId").GetString() == "hello-uds");
        Assert.Equal("stopped", installed.GetProperty("runtimeState").GetString());
        await SendRawAsync("system/apps/hello-uds", null, 204, "DELETE");
    }

    /// <summary>
    /// 验证 Debian 版本比较器与 .mbpkg 安装前的宿主机 APT 包及版本核验, 未满足拦截以及自动触发 APT 补齐并记录运维日志
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task MbpkgAptDependencyAndVersionCheckAutoInstallsMissingPackagesDuringSetup()
    {
        Assert.True(HostAptDependencyProbe.CompareDebianVersionPure("1:2.0.0-1", "9.9.9-1") > 0);
        Assert.True(HostAptDependencyProbe.CompareDebianVersionPure("2.40~rc1-1", "2.40-1") < 0);
        Assert.True(HostAptDependencyProbe.CompareDebianVersionPure("7.88.1-10+deb12u8", "7.80") > 0);

        var fakeHost = new FakeAptHostBridge();
        await StartKernelAsync(fakeHost);
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");

        var localPub = _app!.Services.GetRequiredService<LocalPublisherKeyStore>();
        var privPem = await File.ReadAllTextAsync(localPub.PrivateKeyPath);
        var pubPem = localPub.PublicKeyPem;

        var mbpkgBytes = BuildStaticMbpkgWithAptDeps(
            privPem,
            pubPem,
            """
            [
              { "package": "git", "minVersion": "2.39" },
              { "package": "ripgrep", "minVersion": "14.1" }
            ]
            """);
        var base64 = Convert.ToBase64String(mbpkgBytes);

        var preflight = await SendJsonAsync(
            "system/apps/preflight",
            $$"""{"contentBase64":"{{base64}}"}""");
        Assert.True(preflight.GetProperty("signatureTrusted").GetBoolean());
        Assert.False(preflight.GetProperty("allAptSatisfied").GetBoolean());
        Assert.Equal(2, preflight.GetProperty("aptDependencies").GetArrayLength());

        var rejectedNoAuto = await SendJsonAsync(
            "system/apps/install",
            $$"""{"fileName":"apt-demo.mbpkg","contentBase64":"{{base64}}","grantedCapabilities":[],"autoInstallAptDependencies":false}""",
            424);
        Assert.Equal("mbpkg_apt_dependency_unsatisfied", rejectedNoAuto.GetProperty("code").GetString());
        Assert.Equal(0, fakeHost.SatisfyCallCount);

        var autoInstalled = await SendJsonAsync(
            "system/apps/install",
            $$"""{"fileName":"apt-demo.mbpkg","contentBase64":"{{base64}}","grantedCapabilities":[],"autoInstallAptDependencies":true}""",
            201);
        Assert.Equal(1, fakeHost.SatisfyCallCount);
        Assert.Contains("Setting up ripgrep (14.1.0-1)", autoInstalled.GetProperty("aptInstallLog").GetString(), StringComparison.Ordinal);
        Assert.All(
            autoInstalled.GetProperty("aptDependencies").EnumerateArray(),
            d => Assert.True(d.GetProperty("satisfied").GetBoolean()));

        var aptHistory = await SendJsonAsync("system/host/apt/history");
        Assert.Contains(
            aptHistory.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("action").GetString() == "mbpkg-deps:apt-demo" &&
                    item.GetProperty("packageName").GetString() == "ripgrep");
    }

    /// <summary>
    /// 验证 host-terminal 系统应用通过内核 SDK 列表并按 URL 编码路径解析个人与服务分区密钥
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task HostTerminalSdkListsAndResolvesPersonalAndServiceSecretsWithSlashes()
    {
        await StartKernelAsync();
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");
        await SendJsonAsync(
            "system/secrets",
            """{"secretKey":"ssh/test_key","name":"test_key","category":"ssh","description":"personal ssh key","plaintext":"PERSONAL-SSH-PEM","scope":"personal","allowedAppIds":[]}""",
            201);
        await SendJsonAsync(
            "system/secrets",
            """{"secretKey":"ssh/svc_key","name":"svc_key","category":"ssh","description":"service ssh key","plaintext":"SERVICE-SSH-PEM","scope":"service","allowedAppIds":[]}""",
            201);

        var localPub = _app!.Services.GetRequiredService<LocalPublisherKeyStore>();
        var privPem = await File.ReadAllTextAsync(localPub.PrivateKeyPath);
        var pubPem = localPub.PublicKeyPem;

        var pkgSrc = Path.Combine(_tempDir, "host-terminal-sdk-src");
        Directory.CreateDirectory(Path.Combine(pkgSrc, "web"));
        Directory.CreateDirectory(Path.Combine(pkgSrc, "server", "linux-x64"));
        File.WriteAllText(
            Path.Combine(pkgSrc, "manifest.json"),
            """
            {
              "schemaVersion": 1,
              "id": "host-terminal",
              "name": "MistyBerry Terminal Test",
              "description": "Verifies host-terminal secret SDK listing and resolution",
              "version": "1.3.0",
              "icon": "harbor:host-terminal",
              "webEntry": "index.html",
              "defaultSize": { "width": 800, "height": 600 },
              "minSize": { "width": 480, "height": 360 },
              "backend": { "entrypoint": "terminal-probe", "idleTimeoutSeconds": 60 },
              "capabilities": ["secrets.read"]
            }
            """);
        File.WriteAllText(Path.Combine(pkgSrc, "web", "index.html"), "<!doctype html><title>Terminal</title>");

        var pyServer = """
            #!/usr/bin/env python3
            import http.client, http.server, json, os, socket, socketserver, urllib.parse

            APP_SOCK = os.environ["HARBOR_APP_SOCKET"]
            SDK_SOCK = os.environ["HARBOR_KERNEL_SDK_SOCKET"]
            TOKEN = os.environ["HARBOR_APP_INSTANCE_TOKEN"]

            class UdsConn(http.client.HTTPConnection):
                def __init__(self, path):
                    super().__init__("harbor-kernel-sdk.local")
                    self._path = path
                def connect(self):
                    self.sock = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
                    self.sock.connect(self._path)

            def call_sdk(path, trace):
                conn = UdsConn(SDK_SOCK)
                conn.request("GET", path, headers={"Authorization": f"Bearer {TOKEN}", "X-Harbor-Trace-Id": trace})
                resp = conn.getresponse()
                data = resp.read().decode("utf-8")
                conn.close()
                return resp.status, (json.loads(data) if data else {})

            class Handler(http.server.BaseHTTPRequestHandler):
                def log_message(self, fmt, *args):
                    pass
                def do_GET(self):
                    if self.path == "/list":
                        st, body = call_sdk("/sdk/v1/secrets", self.headers["X-Harbor-Trace-Id"])
                    elif self.path.startswith("/get?key="):
                        key = urllib.parse.unquote(self.path.split("key=", 1)[1])
                        st, body = call_sdk("/sdk/v1/secrets/" + urllib.parse.quote(key, safe=""), self.headers["X-Harbor-Trace-Id"])
                    else:
                        st, body = 404, {}
                    out = json.dumps(body).encode("utf-8")
                    self.send_response(st)
                    self.send_header("Content-Type", "application/json")
                    self.send_header("Content-Length", str(len(out)))
                    self.end_headers()
                    self.wfile.write(out)

            if os.path.exists(APP_SOCK):
                os.unlink(APP_SOCK)

            class UnixHttpServer(socketserver.UnixStreamServer):
                allow_reuse_address = True

            with UnixHttpServer(APP_SOCK, Handler) as srv:
                srv.serve_forever()
            """;
        File.WriteAllText(
            Path.Combine(pkgSrc, "server", "linux-x64", "terminal-probe"),
            pyServer.Replace("\r\n", "\n", StringComparison.Ordinal));
        using var ms = new MemoryStream();
        MbpkgArchiveBuilder.PackDirectory(pkgSrc, ms, privPem, pubPem);
        var base64 = Convert.ToBase64String(ms.ToArray());

        await SendJsonAsync(
            "system/apps/install",
            $$"""{"fileName":"host-terminal-1.3.0.mbpkg","contentBase64":"{{base64}}","grantedCapabilities":["secrets.read"]}""",
            201);

        var listed = await SendJsonAsync("apps/host-terminal/list");
        var items = listed.GetProperty("items").EnumerateArray().ToArray();
        Assert.Contains(items, x =>
            x.GetProperty("secretKey").GetString() == "personal:ssh/test_key" &&
            x.GetProperty("name").GetString() == "个人 · test_key");
        Assert.Contains(items, x =>
            x.GetProperty("secretKey").GetString() == "ssh/svc_key" &&
            x.GetProperty("name").GetString() == "服务 · svc_key");

        var personal = await SendJsonAsync("apps/host-terminal/get?key=" + Uri.EscapeDataString("personal:ssh/test_key"));
        Assert.Equal("PERSONAL-SSH-PEM", personal.GetProperty("plaintext").GetString());

        var service = await SendJsonAsync("apps/host-terminal/get?key=" + Uri.EscapeDataString("ssh/svc_key"));
        Assert.Equal("SERVICE-SSH-PEM", service.GetProperty("plaintext").GetString());
    }

    /// <summary>
    /// 构建包含前端静态页与真实 Unix 域套接字双端通信后端脚本的签名 .mbpkg 字节数组
    /// </summary>
    /// <param name="privateKeyPem">签名私钥</param>
    /// <param name="publicKeyPem">签名公钥</param>
    /// <returns>.mbpkg 归档字节</returns>
    private byte[] BuildPythonUdsFullStackMbpkg(string privateKeyPem, string publicKeyPem)
    {
        var pkgSrc = Path.Combine(_tempDir, "pkg-src");
        Directory.CreateDirectory(Path.Combine(pkgSrc, "web"));
        Directory.CreateDirectory(Path.Combine(pkgSrc, "server", "linux-x64"));

        File.WriteAllText(
            Path.Combine(pkgSrc, "manifest.json"),
            """
            {
              "schemaVersion": 1,
              "id": "hello-uds",
              "name": "Hello UDS",
              "description": "Dual-UDS integration test package",
              "version": "1.0.0",
              "icon": "lucide:blocks",
              "webEntry": "index.html",
              "defaultSize": { "width": 800, "height": 600 },
              "minSize": { "width": 480, "height": 360 },
              "capabilities": ["notifications.send", "secrets.read"],
              "backend": { "entrypoint": "hello-server", "idleTimeoutSeconds": 120 },
              "locales": {
                "zh-CN": { "name": "双套接字测试包", "description": "验证按需唤醒与能力借用" },
                "en-US": { "name": "Hello UDS", "description": "Verifies dual-UDS wake and SDK bridge" }
              }
            }
            """);

        File.WriteAllText(
            Path.Combine(pkgSrc, "web", "index.html"),
            "<!doctype html><html><body><h1>Hello UDS Sandbox</h1></body></html>");

        const string pyServer = """
            #!/usr/bin/env python3
            import http.client, json, os, socket, socketserver, http.server

            APP_SOCK = os.environ["HARBOR_APP_SOCKET"]
            SDK_SOCK = os.environ["HARBOR_KERNEL_SDK_SOCKET"]
            TOKEN = os.environ["HARBOR_APP_INSTANCE_TOKEN"]

            class UdsConn(http.client.HTTPConnection):
                def __init__(self, sock_path):
                    super().__init__("localhost")
                    self.sock_path = sock_path
                def connect(self):
                    self.sock = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
                    self.sock.connect(self.sock_path)

            def call_sdk(method, path, body=None):
                conn = UdsConn(SDK_SOCK)
                headers = {"Authorization": f"Bearer {TOKEN}"}
                payload = None
                if body is not None:
                    payload = json.dumps(body).encode("utf-8")
                    headers["Content-Type"] = "application/json"
                conn.request(method, path, body=payload, headers=headers)
                resp = conn.getresponse()
                data = resp.read().decode("utf-8")
                conn.close()
                return resp.status, (json.loads(data) if data else {})

            class Handler(http.server.BaseHTTPRequestHandler):
                def log_message(self, fmt, *args):
                    pass
                def do_GET(self):
                    caller = self.headers.get("X-Harbor-Username", "")
                    if self.path.startswith("/echo"):
                        _, ctx = call_sdk("GET", "/sdk/v1/context")
                        st, _ = call_sdk("POST", "/sdk/v1/notifications/send", {
                            "title": "Hello from .mbpkg",
                            "body": f"Woken by {caller}",
                            "severity": "info"
                        })
                        out = json.dumps({"caller": caller, "sdkContext": ctx, "noticeSent": st < 300}).encode("utf-8")
                        self.send_response(200)
                        self.send_header("Content-Type", "application/json")
                        self.send_header("Content-Length", str(len(out)))
                        self.end_headers()
                        self.wfile.write(out)
                    elif self.path.startswith("/read-secret"):
                        st, body = call_sdk("GET", "/sdk/v1/secrets/demo_db_pwd")
                        out = json.dumps(body).encode("utf-8")
                        self.send_response(st)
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
            Path.Combine(pkgSrc, "server", "linux-x64", "hello-server"),
            pyServer.Replace("\r\n", "\n", StringComparison.Ordinal));

        using var ms = new MemoryStream();
        MbpkgArchiveBuilder.PackDirectory(pkgSrc, ms, privateKeyPem, publicKeyPem);
        return ms.ToArray();
    }

    /// <summary>
    /// 构建带自定义 aptDependencies 清单的纯前端签名 .mbpkg 字节数组
    /// </summary>
    /// <param name="privateKeyPem">签名私钥</param>
    /// <param name="publicKeyPem">签名公钥</param>
    /// <param name="aptDepsJson">APT 依赖 JSON 数组文本</param>
    /// <returns>归档字节</returns>
    private byte[] BuildStaticMbpkgWithAptDeps(string privateKeyPem, string publicKeyPem, string aptDepsJson)
    {
        var src = Path.Combine(_tempDir, "apt-pkg-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(src, "web"));
        File.WriteAllText(
            Path.Combine(src, "manifest.json"),
            $$"""
            {
              "schemaVersion": 1,
              "id": "apt-demo",
              "name": "APT Demo",
              "description": "Verifies host APT package and version resolution",
              "version": "1.0.0",
              "icon": "lucide:package-check",
              "webEntry": "index.html",
              "defaultSize": { "width": 720, "height": 520 },
              "minSize": { "width": 480, "height": 360 },
              "capabilities": [],
              "aptDependencies": {{aptDepsJson}}
            }
            """);
        File.WriteAllText(Path.Combine(src, "web", "index.html"), "<!doctype html><title>APT Demo</title>");
        using var ms = new MemoryStream();
        MbpkgArchiveBuilder.PackDirectory(src, ms, privateKeyPem, publicKeyPem);
        return ms.ToArray();
    }

    /// <summary>
    /// 启动测试微内核并引导初始管理员会话
    /// </summary>
    /// <param name="customHostBridge">可选注入的模拟宿主机守护桥接</param>
    /// <param name="restart">是否关闭前一实例并复用原始数据目录</param>
    /// <param name="tidalGate">测试专用的可控资源状态采样</param>
    /// <param name="candidateAdapters">仅用于隔离用例的候选渠道替身</param>
    /// <param name="upstream">仅信任本轮回环测试服务的客户端</param>
    /// <returns>异步启动任务</returns>
    private async Task StartKernelAsync(IHarborHostBridge? customHostBridge = null, bool restart = false, ITidalExecutionGate? tidalGate = null, IAiCandidateAdapter[]? candidateAdapters = null,
        HttpClient? upstream = null)
    {
        if (restart)
        {
            _client!.Dispose();
            await _app!.StopAsync();
            await _app.DisposeAsync();
        }
        _app = await KernelApplication.BuildInitializedAsync(
            [],
            opts =>
            {
                opts.DataDirectory = _tempDir;
                opts.HostAgentSocketPath = Path.Combine(_tempDir, "test-agent.sock");
                opts.AutoSyncLinuxUsersOnStartup = false;
            },
            bindKestrelPorts: false,
            configureBuilder: b =>
            {
                b.WebHost.UseTestServer();
                if (upstream is not null)
                {
                    b.Services.AddSingleton(upstream);
                }
                foreach (var adapter in candidateAdapters ?? [])
                {
                    b.Services.AddSingleton(adapter);
                }
                if (tidalGate is not null)
                {
                    b.Services.AddSingleton(tidalGate);
                }
                if (customHostBridge is not null)
                {
                    b.Services.AddSingleton(customHostBridge);
                }
            });
        await _app.StartAsync();
        _client = _app.GetTestClient();
        _client.BaseAddress = new Uri("http://192.168.1.232:81/api/");
        _client.DefaultRequestHeaders.Add("Origin", "http://192.168.1.232:81");
        await SendJsonAsync(
            restart ? "auth/login" : "auth/bootstrap",
            restart ? """{"username":"admin","password":"password123"}""" :
                """{"username":"admin","displayName":"OS Admin","password":"password123"}""");
    }

    /// <summary>
    /// 模拟宿主机特权守护进程以验证 .mbpkg 安装前 APT 版本比对与缺失包自动安装事务
    /// </summary>
    private sealed class FakeAptHostBridge : IHarborHostBridge
    {
        /// <summary>
        /// 模拟宿主机当前已安装包及版本表
        /// </summary>
        private readonly Dictionary<string, string> _installed = new(StringComparer.Ordinal)
        {
            ["git"] = "1:2.43.0-1",
            ["ffmpeg"] = "6.1.1",
            ["bubblewrap"] = "0.10.0",
            ["python3"] = "3.12.3",
            ["nodejs"] = "22.0.0",
            ["tesseract-ocr"] = "5.3.4",
            ["tesseract-ocr-chi-sim"] = "4.1.0",
            ["tesseract-ocr-eng"] = "4.1.0",
        };

        /// <summary>
        /// 记录触发自动 APT 补齐调用次数
        /// </summary>
        public int SatisfyCallCount { get; private set; }

        /// <summary>
        /// 获取模拟套接字始终在线标记
        /// </summary>
        public bool IsSocketPresent => true;

        /// <summary>
        /// 返回模拟守护进程在线状态
        /// </summary>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>守护状态</returns>
        public Task<HostAgentStatus> GetStatusAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new HostAgentStatus("0.1.0", Environment.ProcessId, 0, "Linux", 1000));

        /// <summary>
        /// 处理宿主机 APT 依赖检查与自动补齐模拟 RPC
        /// </summary>
        /// <typeparam name="TResult">响应类型</typeparam>
        /// <param name="operation">操作标识</param>
        /// <param name="payloadJson">请求载荷</param>
        /// <param name="resultTypeInfo">响应源生成元数据</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>模拟执行结果</returns>
        public Task<TResult> InvokeAsync<TResult>(
            string operation,
            string? payloadJson,
            JsonTypeInfo<TResult> resultTypeInfo,
            CancellationToken cancellationToken = default)
        {
            if (operation == "host.sdk.exec")
            {
                var command = JsonSerializer.Deserialize(payloadJson!, HostBridgeJsonContext.Default.HostSdkExecPayload)!;
                Assert.Equal("git", Path.GetFileName(command.Executable));
                Assert.Contains("status", command.Arguments);
                Assert.Contains("--porcelain=v2", command.Arguments);
                Assert.Equal("repository", Path.GetFileName(command.WorkingDirectory));
                var output = "# branch.oid aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\n# branch.head main\n";
                if (File.Exists(Path.Combine(command.WorkingDirectory, "unexpected.txt")))
                {
                    output += "? unexpected.txt\n";
                }
                return Task.FromResult((TResult)(object)new HostSdkExecResult(0, output, "", false, false));
            }
            if (operation == "host.files.exec")
            {
                var file = JsonSerializer.Deserialize(payloadJson!, HostBridgeJsonContext.Default.HostFileOperationRequest)!;
                var reply = new HostLocalFileExecutor(file).Execute(cancellationToken);
                return Task.FromResult((TResult)(object)reply);
            }
            var specs = JsonSerializer.Deserialize(payloadJson ?? "[]", HostBridgeJsonContext.Default.HostAptDependencySpecArray) ?? [];
            if (operation == "host.apt.check-deps")
            {
                var checkedItems = HostAptDependencyProbe.CheckDependencies(
                    specs,
                    pkg => _installed.TryGetValue(pkg, out var ver) ? (true, ver) : (false, null));
                var raw = JsonSerializer.Serialize(checkedItems, HostBridgeJsonContext.Default.HostAptDependencyStatusArray);
                return Task.FromResult(JsonSerializer.Deserialize(raw, resultTypeInfo)!);
            }

            if (operation == "host.apt.satisfy-deps")
            {
                SatisfyCallCount++;
                _installed["ripgrep"] = "14.1.0-1";
                var after = HostAptDependencyProbe.CheckDependencies(
                    specs,
                    pkg => _installed.TryGetValue(pkg, out var ver) ? (true, ver) : (false, null));
                var result = new HostAptSatisfyPayload(
                    AllSatisfied: after.All(x => x.Satisfied),
                    InstalledOrUpgradedPackages: ["ripgrep"],
                    Statuses: after,
                    ExitCode: 0,
                    Output: "Get:1 deb.debian.org ripgrep 14.1.0-1\nSetting up ripgrep (14.1.0-1) ...",
                    DurationMs: 420);
                var raw = JsonSerializer.Serialize(result, HostBridgeJsonContext.Default.HostAptSatisfyPayload);
                return Task.FromResult(JsonSerializer.Deserialize(raw, resultTypeInfo)!);
            }

            throw new HostBridgeException(404, "host_operation_unknown", operation);
        }
    }

    /// <summary>
    /// 发送 JSON 请求并断言响应状态码及解析返回 JSON
    /// </summary>
    /// <param name="path">相对路径</param>
    /// <param name="body">JSON 请求体</param>
    /// <param name="status">期望状态码</param>
    /// <param name="method">HTTP 方法</param>
    /// <returns>解析后的 JsonElement 克隆</returns>
    private async Task<JsonElement> SendJsonAsync(string path, string? body = null, int status = 200, string? method = null)
    {
        using var resp = await SendRawAsync(path, body, status, method);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    /// <summary>
    /// 发送原始 HTTP 请求并自动维护会话 Cookie
    /// </summary>
    /// <param name="path">相对路径</param>
    /// <param name="body">请求体</param>
    /// <param name="status">期望状态码</param>
    /// <param name="method">HTTP 方法</param>
    /// <returns>HTTP 响应</returns>
    private async Task<HttpResponseMessage> SendRawAsync(string path, string? body = null, int status = 200, string? method = null)
    {
        var req = new HttpRequestMessage(new HttpMethod(method ?? (body is null ? "GET" : "POST")), path);
        req.Headers.Add("X-Harbor-Shell", "1");
        if (body is not null)
        {
            req.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        var resp = await _client!.SendAsync(req);
        Assert.Equal(status, (int)resp.StatusCode);
        if (resp.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            _client.DefaultRequestHeaders.Remove("Cookie");
            _client.DefaultRequestHeaders.Add("Cookie", Assert.Single(cookies).Split(';')[0]);
        }

        return resp;
    }
}
