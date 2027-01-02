using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.Json;
using MistyBerry.AppSdk;
using MistyBerry.Kernel.Configuration;
using MistyBerry.Kernel.Packages;
using MistyBerry.Kernel.SystemTools;
using MistyBerry.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证内核 SDK 个人密钥授权读取, 列表可见性, 服务优先回退, 零隐式身份与跨账号隔离边界
/// </summary>
public sealed class PersonalSecretSdkTests : IDisposable
{
    /// <summary>
    /// 当前测试实例独占的临时根目录路径, 用于隔离 SQLite 库与 Unix 域套接字
    /// </summary>
    private readonly string _tempDir;

    /// <summary>
    /// 初始化短路径临时工作目录以容纳 Unix 域套接字路径长度上限
    /// </summary>
    public PersonalSecretSdkTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"hps-{Guid.NewGuid().ToString("N")[..8]}");
        Directory.CreateDirectory(_tempDir);
    }

    /// <summary>
    /// 清理测试期间生成的临时数据库与套接字目录
    /// </summary>
    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
        }
    }

    /// <summary>
    /// 验证个人密钥未授权给应用时拒绝读取, 授权给 mistyberry-db 后当前账号可通过前缀与无前缀读取且列表可见, 跨账号与无在途身份严格拒绝
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task PersonalSecretRequiresAppGrantAndInFlightOwnerWhileRejectingCrossAccountAccess()
    {
        var dataDir = Path.Combine(_tempDir, "d");
        var webRoot = Path.Combine(_tempDir, "w");
        var sysPkgs = Path.Combine(_tempDir, "s");
        Directory.CreateDirectory(dataDir);
        Directory.CreateDirectory(webRoot);
        Directory.CreateDirectory(sysPkgs);

        await using (var app = await KernelApplication.BuildInitializedAsync([], opts =>
        {
            opts.DataDirectory = dataDir;
            opts.WebRootDirectory = webRoot;
            opts.SystemPackagesDirectory = sysPkgs;
            opts.HostAgentSocketPath = Path.Combine(_tempDir, "absent.sock");
            opts.AutoSyncLinuxUsersOnStartup = false;
        }, bindKestrelPorts: false))
        {
            var opts = app.Services.GetRequiredService<KernelOptions>();
            var coreDb = app.Services.GetRequiredService<SqliteDatabase>();
            var vault = app.Services.GetRequiredService<SecretVaultService>();
            var supervisor = app.Services.GetRequiredService<AppProcessSupervisor>();
            var sdkHost = app.Services.GetRequiredService<KernelSdkSocketHost>();
            await sdkHost.StartAsync(CancellationToken.None);

            try
            {
                var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                await coreDb.ExecuteWriteAsync("""
                    INSERT INTO accounts(id, username, display_name, password_hash, linux_uid, is_admin, status, created_at_ms, updated_at_ms)
                    VALUES(101, 'alice', 'Alice', 'hash-a', 1001, 1, 'active', $now, $now),
                          (202, 'bob', 'Bob', 'hash-b', 1002, 0, 'active', $now, $now);
                    INSERT INTO user_app_grants(account_id, app_id, granted_by, granted_at_ms)
                    VALUES(202, 'mistyberry-db', 101, $now);
                    """, p => p.AddWithValue("$now", now));

                var instanceToken = await StartStubAppAsync(opts, coreDb, supervisor, "mistyberry-db", ["secrets.read", "secrets.write"]);
                using (var sdkBase = new MistyBerryKernelSdkClient(opts.KernelSdkSocketPath, instanceToken))
                {
                    using (var rawUds = CreateUnixSocketHttpClient(opts.KernelSdkSocketPath, instanceToken))
                    {
                        // 写入 1 条已授权给 mistyberry-db 的服务密钥, 1 条未授权的 Alice 个人密钥, 1 条通配符授权的个人密钥及同名服务/个人密钥对
                        await InsertSecretRecordAsync(vault, 9001L, "service", "svc_pg_main", "Main Service PG", "svc-pass-01", "mistyberry-db", 101, now);
                        await InsertSecretRecordAsync(vault, 9002L, "account:101", "alice_pg", "Alice Prod PG", "alice-secret-pw", "", 101, now);
                        await InsertSecretRecordAsync(vault, 9003L, "account:101", "wildcard_pg", "Shared Wildcard PG", "wild-secret-pw", "*", 101, now);
                        await InsertSecretRecordAsync(vault, 9004L, "service", "shared_name", "Service Shared", "from-service-scope", "mistyberry-db", 101, now);
                        await InsertSecretRecordAsync(vault, 9005L, "account:101", "shared_name", "Personal Shared", "from-personal-scope", "mistyberry-db", 101, now);

                        var callerAlice = new MistyBerryCallerIdentity(101, "alice", 1001, IsAdmin: true, SudoActive: false, TraceId: "trace-init-a");
                        var callerBob = new MistyBerryCallerIdentity(202, "bob", 1002, IsAdmin: false, SudoActive: false, TraceId: "trace-init-b");

                        // 1. 个人密钥未授权给 mistyberry-db 时: 列表不可见, personal:<key> 与无前缀 <key> 均拒绝读取 (404)
                        await supervisor.WithCallerAsync("mistyberry-db", callerAlice, async activeAlice =>
                        {
                            var aliceSdk = sdkBase.WithCallerTrace(activeAlice.TraceId);
                            var beforeGrantList = await aliceSdk.ListSecretsAsync();
                            Assert.DoesNotContain(beforeGrantList.Items, x => x.SecretKey == "personal:alice_pg");
                            Assert.Contains(beforeGrantList.Items, x => x.SecretKey == "svc_pg_main");
                            Assert.Contains(beforeGrantList.Items, x => x.SecretKey == "personal:wildcard_pg");

                            var deniedPrefixed = await Assert.ThrowsAsync<MistyBerrySdkException>(
                                () => aliceSdk.GetSecretAsync("personal:alice_pg"));
                            Assert.Equal(404, deniedPrefixed.StatusCode);

                            var deniedBare = await Assert.ThrowsAsync<MistyBerrySdkException>(
                                () => aliceSdk.GetSecretAsync("alice_pg"));
                            Assert.Equal(404, deniedBare.StatusCode);

                            // 通配符 "*" 授权的个人密钥可正常解密
                            var wildcardResolved = await aliceSdk.GetSecretAsync("personal:wildcard_pg");
                            Assert.Equal("wild-secret-pw", wildcardResolved.Plaintext);
                        });

                        // 2. 将 Alice 的个人密钥授权给 mistyberry-db 后: 当前账号可通过 personal:<key> 与 <key> 读取且列表带前缀可见
                        await vault.Database.ExecuteWriteAsync(
                            "UPDATE secret_records SET allowed_apps_csv='mistyberry-db' WHERE id=9002");

                        await supervisor.WithCallerAsync("mistyberry-db", callerAlice, async activeAlice =>
                        {
                            var aliceSdk = sdkBase.WithCallerTrace(activeAlice.TraceId);
                            var afterGrantList = await aliceSdk.ListSecretsAsync();
                            var personalEntry = Assert.Single(afterGrantList.Items, x => x.SecretKey == "personal:alice_pg");
                            Assert.Equal("个人 · Alice Prod PG", personalEntry.Name);

                            // 校验英文 Accept-Language 下返回 Personal · 前缀
                            using (var enReq = new HttpRequestMessage(HttpMethod.Get, "http://localhost/sdk/v1/secrets"))
                            {
                                enReq.Headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderTraceId, activeAlice.TraceId);
                                enReq.Headers.TryAddWithoutValidation("Accept-Language", "en-US");
                                using (var enResp = await rawUds.SendAsync(enReq))
                                {
                                    Assert.Equal(HttpStatusCode.OK, enResp.StatusCode);
                                    var enList = JsonSerializer.Deserialize(
                                        await enResp.Content.ReadAsStringAsync(),
                                        MistyBerryAppSdkJsonContext.Default.MistyBerrySdkSecretListResponse);
                                    Assert.NotNull(enList);
                                    var enItem = Assert.Single(enList!.Items, x => x.SecretKey == "personal:alice_pg");
                                    Assert.Equal("Personal · Alice Prod PG", enItem.Name);
                                }
                            }

                            var byPersonalPrefix = await aliceSdk.GetSecretAsync("personal:alice_pg");
                            Assert.Equal("personal:alice_pg", byPersonalPrefix.SecretKey);
                            Assert.Equal("alice-secret-pw", byPersonalPrefix.Plaintext);

                            var byBareFallback = await aliceSdk.GetSecretAsync("alice_pg");
                            Assert.Equal("alice_pg", byBareFallback.SecretKey);
                            Assert.Equal("alice-secret-pw", byBareFallback.Plaintext);

                            // 同名密钥测试: 无前缀优先命中 service 分区, service:<key> 与 personal:<key> 分别精确命中对应分区
                            var dupDefault = await aliceSdk.GetSecretAsync("shared_name");
                            Assert.Equal("from-service-scope", dupDefault.Plaintext);

                            var dupService = await aliceSdk.GetSecretAsync("service:shared_name");
                            Assert.Equal("from-service-scope", dupService.Plaintext);

                            var dupPersonal = await aliceSdk.GetSecretAsync("personal:shared_name");
                            Assert.Equal("from-personal-scope", dupPersonal.Plaintext);
                        });

                        // 3. Zero Ambient Authority: 无在途注册 Trace (即使伪造 X-MistyBerry-Account-Id) 时严禁泄漏任何个人密钥
                        var ambientList = await sdkBase.ListSecretsAsync();
                        Assert.DoesNotContain(ambientList.Items, x => x.SecretKey.StartsWith("personal:", StringComparison.Ordinal));
                        var ambientDenied = await Assert.ThrowsAsync<MistyBerrySdkException>(
                            () => sdkBase.GetSecretAsync("personal:alice_pg"));
                        Assert.Equal(404, ambientDenied.StatusCode);

                        using (var forgedReq = new HttpRequestMessage(HttpMethod.Get, "http://localhost/sdk/v1/secrets/personal%3Aalice_pg"))
                        {
                            forgedReq.Headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderAccountId, "101");
                            using (var forgedResp = await rawUds.SendAsync(forgedReq))
                            {
                                Assert.Equal(HttpStatusCode.NotFound, forgedResp.StatusCode);
                            }
                        }

                        // 4. 跨账号严格隔离: 账号 B (Bob) 在途请求账号 A (Alice) 已授权给 mistyberry-db 的个人密钥时必须严格拒绝
                        await supervisor.WithCallerAsync("mistyberry-db", callerBob, async activeBob =>
                        {
                            var bobSdk = sdkBase.WithCallerTrace(activeBob.TraceId);
                            var bobList = await bobSdk.ListSecretsAsync();
                            Assert.DoesNotContain(bobList.Items, x => x.SecretKey == "personal:alice_pg");
                            Assert.DoesNotContain(bobList.Items, x => x.SecretKey == "personal:wildcard_pg");
                            Assert.Contains(bobList.Items, x => x.SecretKey == "svc_pg_main");

                            var bobDeniedPrefixed = await Assert.ThrowsAsync<MistyBerrySdkException>(
                                () => bobSdk.GetSecretAsync("personal:alice_pg"));
                            Assert.Equal(404, bobDeniedPrefixed.StatusCode);

                            var bobDeniedBare = await Assert.ThrowsAsync<MistyBerrySdkException>(
                                () => bobSdk.GetSecretAsync("alice_pg"));
                            Assert.Equal(404, bobDeniedBare.StatusCode);
                        });
                    }
                }
            }
            finally
            {
                await sdkHost.StopAsync(CancellationToken.None);
            }
        }
    }

    /// <summary>
    /// 向测试密钥库插入一条使用真实分区 AAD 加密的服务或个人密钥记录
    /// </summary>
    /// <param name="vault">密钥保管服务</param>
    /// <param name="id">记录主键标识</param>
    /// <param name="ownerScope">存储分区键如 service 或 account:101</param>
    /// <param name="secretKey">分区内密钥键名</param>
    /// <param name="name">密钥显示名称</param>
    /// <param name="plaintext">待加密明文</param>
    /// <param name="allowedAppsCsv">允许借用的应用标识逗号列表</param>
    /// <param name="createdBy">创建者账号标识</param>
    /// <param name="nowMs">当前毫秒时间戳</param>
    /// <returns>写入完成任务</returns>
    private static Task InsertSecretRecordAsync(
        SecretVaultService vault,
        long id,
        string ownerScope,
        string secretKey,
        string name,
        string plaintext,
        string allowedAppsCsv,
        long createdBy,
        long nowMs) =>
        vault.Database.ExecuteWriteAsync("""
            INSERT INTO secret_records(id, owner_scope, secret_key, name, category, description, ciphertext, allowed_apps_csv, version, created_by, created_at_ms, updated_at_ms)
            VALUES($id, $scope, $key, $name, 'database', 'test secret', $cipher, $apps, 1, $actor, $now, $now);
            """, p =>
        {
            p.AddWithValue("$id", id);
            p.AddWithValue("$scope", ownerScope);
            p.AddWithValue("$key", secretKey);
            p.AddWithValue("$name", name);
            p.AddWithValue("$cipher", vault.Encrypt(ownerScope, secretKey, plaintext));
            p.AddWithValue("$apps", allowedAppsCsv);
            p.AddWithValue("$actor", createdBy);
            p.AddWithValue("$now", nowMs);
        });

    /// <summary>
    /// 注册并唤醒一个用于签发真实受控实例令牌的轻量后台桩进程
    /// </summary>
    /// <param name="opts">内核运行目录配置</param>
    /// <param name="coreDb">核心数据库</param>
    /// <param name="supervisor">应用进程监管器</param>
    /// <param name="appId">测试应用标识</param>
    /// <param name="capabilities">授予该测试应用的系统能力集合</param>
    /// <returns>监管器注入该应用实例的 64 字符实例认证令牌</returns>
    private static async Task<string> StartStubAppAsync(
        KernelOptions opts,
        SqliteDatabase coreDb,
        AppProcessSupervisor supervisor,
        string appId,
        IReadOnlyList<string> capabilities)
    {
        var serverRoot = Path.Combine(opts.PrivateAppsDirectory, appId, "2.1.0", "server");
        var ridDir = Path.Combine(serverRoot, "linux-x64");
        var publicDir = Path.Combine(opts.PublicPackagesDirectory, appId, "2.1.0");
        Directory.CreateDirectory(ridDir);
        Directory.CreateDirectory(publicDir);

        var scriptPath = Path.Combine(ridDir, "db-stub.py");
        await File.WriteAllTextAsync(scriptPath, """
            #!/usr/bin/env python3
            import os, signal, socket
            sock_path = os.environ["MISTYBERRY_APP_SOCKET"]
            token_file = os.path.join(os.environ["MISTYBERRY_APP_DATA_DIR"], "token.txt")
            with open(token_file, "w", encoding="utf-8") as f:
                f.write(os.environ["MISTYBERRY_APP_INSTANCE_TOKEN"])
            if os.path.exists(sock_path):
                os.unlink(sock_path)
            srv = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
            srv.bind(sock_path)
            srv.listen(8)
            alive = True
            def handle_stop(_s, _f):
                global alive
                alive = False
            signal.signal(signal.SIGTERM, handle_stop)
            srv.settimeout(0.2)
            while alive:
                try:
                    c, _ = srv.accept()
                    c.close()
                except socket.timeout:
                    pass
            srv.close()
            """);
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(scriptPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var manifest = new MistyBerryPackageManifest(
            SchemaVersion: 1,
            Id: appId,
            Name: "MistyBerry DB",
            Description: "Personal secret SDK test caller",
            Version: "2.1.0",
            Icon: "lucide:Database",
            WebEntry: "index.html",
            DefaultSize: new MistyBerryWindowSize(1280, 820),
            MinSize: new MistyBerryWindowSize(720, 480),
            Capabilities: capabilities.ToArray(),
            Backend: new MistyBerryAppBackendSpec("db-stub.py", IdleTimeoutSeconds: 120, Headless: true),
            Headless: true);
        var manifestJson = JsonSerializer.Serialize(manifest, MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        await coreDb.ExecuteWriteAsync("""
            INSERT INTO installed_apps(app_id, name, active_version, enabled, has_backend, publisher_key_id, manifest_json, installed_at_ms, updated_at_ms)
            VALUES($id, 'MistyBerry DB', '2.1.0', 1, 1, 'test-pub', $manifest, $now, $now);
            INSERT INTO app_versions(app_id, version, public_web_dir, private_server_dir, manifest_json, installed_at_ms)
            VALUES($id, '2.1.0', $pub, $srv, $manifest, $now);
            """, p =>
        {
            p.AddWithValue("$id", appId);
            p.AddWithValue("$manifest", manifestJson);
            p.AddWithValue("$pub", publicDir);
            p.AddWithValue("$srv", serverRoot);
            p.AddWithValue("$now", now);
        });

        foreach (var cap in capabilities)
        {
            await coreDb.ExecuteWriteAsync(
                "INSERT INTO app_capability_grants(app_id, capability, approved_by, approved_at_ms) VALUES($id, $cap, 1, $now);",
                p =>
                {
                    p.AddWithValue("$id", appId);
                    p.AddWithValue("$cap", cap);
                    p.AddWithValue("$now", now);
                });
        }

        var session = await supervisor.EnsureRunningAsync(appId);
        return (await File.ReadAllTextAsync(Path.Combine(session.DataDirectory, "token.txt"))).Trim();
    }

    /// <summary>
    /// 创建绑定到指定内核 SDK Unix 域套接字的原始测试 HTTP 客户端以校验多语言与伪造头拦截
    /// </summary>
    /// <param name="socketPath">套接字绝对路径</param>
    /// <param name="bearerToken">软件实例认证令牌</param>
    /// <returns>携带实例令牌的 Unix 域套接字 HttpClient</returns>
    private static HttpClient CreateUnixSocketHttpClient(string socketPath, string bearerToken)
    {
        var handler = new SocketsHttpHandler
        {
            UseCookies = false,
            UseProxy = false,
            ConnectCallback = async (_, ct) =>
            {
                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try
                {
                    await socket.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), ct);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            },
        };
        var client = new HttpClient(handler);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        return client;
    }
}
