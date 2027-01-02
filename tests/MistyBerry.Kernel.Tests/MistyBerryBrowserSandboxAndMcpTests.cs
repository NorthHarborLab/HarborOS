using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.HostAgent;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Configuration;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Packages;
using MistyBerry.Kernel.SystemTools;
using MistyBerry.Sqlite;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证 MistyBerry Browser 通用 systemd 瞬态隔离单元原语, 只读绑定防越界, 能力门禁与静态 MCP 治理规则
/// </summary>
public sealed class MistyBerryBrowserSandboxAndMcpTests : IAsyncLifetime
{
    /// <summary>
    /// 当前测试类独占的临时根目录绝对路径
    /// </summary>
    private readonly string _tempRoot = Directory.CreateTempSubdirectory("mb-web-").FullName;

    /// <summary>
    /// 记录单次被测试拦截的外部命令文件名与参数快照
    /// </summary>
    /// <param name="FileName">外部命令可执行文件路径</param>
    /// <param name="Arguments">完整命令行参数列表</param>
    private sealed record RecordedCommandInvocation(
        string FileName,
        IReadOnlyList<string> Arguments);

    /// <summary>
    /// 在非 root 单测环境中拦截并记录 systemd-run 与 systemctl 调用的内存命令执行器
    /// </summary>
    private sealed class RecordingIsolatedUnitCommandExecutor : IHostIsolatedUnitCommandExecutor
    {
        /// <summary>
        /// 按调用先后顺序保存的全部命令记录队列
        /// </summary>
        private readonly ConcurrentQueue<RecordedCommandInvocation> _invocations = new();

        /// <summary>
        /// 模拟各瞬态服务单元当前在 systemd 中的 ActiveState 与 Result 状态
        /// </summary>
        private readonly ConcurrentDictionary<string, (string ActiveState, string Result)> _unitStates = new(StringComparer.Ordinal);

        /// <summary>
        /// 获取迄今捕获的全部命令调用快照列表
        /// </summary>
        public IReadOnlyList<RecordedCommandInvocation> Invocations => _invocations.ToArray();

        /// <summary>
        /// 为指定单元预设模拟的失败或停止状态以测试状态映射分支
        /// </summary>
        /// <param name="unitName">完整 systemd 单元名</param>
        /// <param name="activeState">模拟的 ActiveState 值</param>
        /// <param name="result">模拟的 Result 值</param>
        public void SetUnitState(string unitName, string activeState, string result)
        {
            _unitStates[unitName] = (activeState, result);
        }

        /// <summary>
        /// 拦截命令执行并根据命令类型更新模拟的瞬态服务单元状态表
        /// </summary>
        /// <param name="fileName">可执行文件绝对路径</param>
        /// <param name="arguments">传递的参数列表</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>模拟的命令退出码与输出</returns>
        public Task<HostIsolatedUnitCommandOutput> ExecuteAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _invocations.Enqueue(new RecordedCommandInvocation(fileName, arguments.ToArray()));

            if (string.Equals(fileName, HostIsolatedUnitRunner.SystemdRunBinaryPath, StringComparison.Ordinal))
            {
                var unitArg = arguments.FirstOrDefault(static a => a.StartsWith("--unit=", StringComparison.Ordinal));
                if (unitArg is not null)
                {
                    var unitName = unitArg["--unit=".Length..];
                    _unitStates[unitName] = ("active", "success");
                }

                return Task.FromResult(new HostIsolatedUnitCommandOutput(0, string.Empty, string.Empty));
            }

            if (string.Equals(fileName, HostIsolatedUnitRunner.SystemctlBinaryPath, StringComparison.Ordinal) &&
                arguments.Count >= 2)
            {
                var verb = arguments[0];
                var unitName = arguments[^1];
                if (string.Equals(verb, "stop", StringComparison.Ordinal))
                {
                    _unitStates[unitName] = ("inactive", "success");
                    return Task.FromResult(new HostIsolatedUnitCommandOutput(0, string.Empty, string.Empty));
                }

                if (string.Equals(verb, "reset-failed", StringComparison.Ordinal))
                {
                    return Task.FromResult(new HostIsolatedUnitCommandOutput(0, string.Empty, string.Empty));
                }

                if (string.Equals(verb, "show", StringComparison.Ordinal))
                {
                    if (_unitStates.TryGetValue(unitName, out var state))
                    {
                        var text = $"LoadState=loaded\nActiveState={state.ActiveState}\nSubState=running\nResult={state.Result}\n";
                        return Task.FromResult(new HostIsolatedUnitCommandOutput(0, text, string.Empty));
                    }

                    return Task.FromResult(new HostIsolatedUnitCommandOutput(
                        0,
                        "LoadState=not-found\nActiveState=inactive\nSubState=dead\nResult=success\n",
                        string.Empty));
                }
            }

            return Task.FromResult(new HostIsolatedUnitCommandOutput(0, string.Empty, string.Empty));
        }
    }

    /// <summary>
    /// 初始化测试套件生命周期
    /// </summary>
    /// <returns>已完成任务</returns>
    public Task InitializeAsync() => Task.CompletedTask;

    /// <summary>
    /// 递归清理本测试套件创建的临时目录树
    /// </summary>
    /// <returns>清理完成任务</returns>
    public Task DisposeAsync()
    {
        if (Directory.Exists(_tempRoot))
        {
            try
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
            catch (IOException)
            {
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// 验证瞬态隔离单元 systemd-run 参数严禁使用 bwrap, 开启内层 UserNS 时省略 NoNewPrivileges, 并强制施加断网与文件系统黑洞及无交换内存配额
    /// </summary>
    [Fact]
    public void BuildSystemdRunArgumentsAvoidsBwrapOmitsNoNewPrivilegesForInnerSandboxAndHardensNamespaces()
    {
        const string unitId = "0123456789abcdef01234567";
        var unitName = HostIsolatedUnitRunner.BuildSystemdUnitName("mistyberry-browser", unitId);
        Assert.Equal($"mistyberry-iso-mistyberry-browser-{unitId}.service", unitName);

        var payload = new HostIsolatedUnitStartPayload(
            AppId: "mistyberry-browser",
            UnitId: unitId,
            OwnerUid: 1000,
            Executable: "/sandbox-ro/bootstrap-unit",
            Arguments: ["--mode", "isolated"],
            ReadOnlyBindSource: "/tmp/mistyberry-ro-test",
            Environment: new Dictionary<string, string>
            {
                ["DISPLAY"] = ":99",
                ["HOME"] = "/sandbox/home",
            },
            PrivateNetwork: true,
            AllowInnerUserNamespaceSandbox: true,
            PrivateShmSizeMb: 256,
            MemoryHighMb: 640,
            MemoryMaxMb: 896,
            CpuQuotaPercent: 150,
            TasksMax: 256);

        var args = HostIsolatedUnitRunner.BuildSystemdRunArguments(
            payload,
            unitName,
            "/run/mistyberry-iso/mistyberry-browser/" + unitId,
            "nobody",
            "nogroup");

        var joined = string.Join(" ", args);
        Assert.DoesNotContain("bwrap", joined, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("--no-sandbox", joined, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("NoNewPrivileges", joined, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DynamicUser=yes", joined, StringComparison.OrdinalIgnoreCase);

        Assert.Contains($"--unit={unitName}", args);
        Assert.Contains("User=nobody", args);
        Assert.Contains("Group=nogroup", args);
        Assert.Contains("PrivateNetwork=yes", args);
        Assert.Contains("ProtectSystem=strict", args);
        Assert.Contains("ProtectHome=tmpfs", args);
        Assert.Contains("PrivateTmp=yes", args);
        Assert.Contains("PrivateDevices=yes", args);
        Assert.Contains("InaccessiblePaths=/var/lib/mistyberry-os /opt/mistyberry /run/mistyberry /etc/ssh", args);
        Assert.Contains("TemporaryFileSystem=/dev/shm:rw,nosuid,nodev,noexec,size=256m", args);
        Assert.Contains($"BindPaths=/run/mistyberry-iso/mistyberry-browser/{unitId}:/sandbox", args);
        Assert.Contains("BindReadOnlyPaths=/tmp/mistyberry-ro-test:/sandbox-ro", args);
        Assert.Contains("PassEnvironment=", args);
        Assert.Contains("--setenv=DISPLAY=:99", args);
        Assert.Contains("--setenv=HOME=/sandbox/home", args);
        Assert.Contains("MemoryHigh=640M", args);
        Assert.Contains("MemoryMax=896M", args);
        Assert.Contains("MemorySwapMax=0", args);
        Assert.Contains("CPUQuota=150%", args);
        Assert.Contains("TasksMax=256", args);
        Assert.Contains("KillMode=control-group", args);

        // 当关闭内层 UserNS 沙箱选项时必须显式附加 NoNewPrivileges=yes
        var strictNoNewPrivsArgs = HostIsolatedUnitRunner.BuildSystemdRunArguments(
            payload with { AllowInnerUserNamespaceSandbox = false },
            unitName,
            "/run/mistyberry-iso/mistyberry-browser/" + unitId,
            "nobody",
            "nogroup");
        Assert.Contains("NoNewPrivileges=yes", strictNoNewPrivsArgs);

        // 非白名单环境变量 (如实例令牌或 LD_PRELOAD) 必须被拒绝
        var badEnvPayload = payload with
        {
            Environment = new Dictionary<string, string>
            {
                ["LD_PRELOAD"] = "/tmp/evil.so",
            },
        };
        Assert.Throws<HostBridgeException>(() =>
            HostIsolatedUnitRunner.BuildSystemdRunArguments(
                badEnvPayload,
                unitName,
                "/run/mistyberry-iso/mistyberry-browser/" + unitId));

        // 桥接根目录不允许指向核心受保护路径内
        Assert.Throws<ArgumentException>(() => new HostIsolatedUnitRunner("/var/lib/mistyberry-os/iso"));
        Assert.Throws<ArgumentException>(() => new HostIsolatedUnitRunner("/run/mistyberry/iso"));
    }

    /// <summary>
    /// 验证 /sdk/v1/host/isolated-units/* 强制核验 host.sandbox.isolated 能力, 拦截 readOnlyBindSource 路径穿越并在应用停止时自动回收残留单元
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task SdkIsolatedUnitsEnforcesCapabilityBlocksReadOnlyPathTraversalAndCleansUpOnAppStop()
    {
        var caseDir = Path.Combine(_tempRoot, "sdk-iso");
        var bridgeRoot = Path.Combine(caseDir, "mistyberry-iso");
        var hostSock = Path.Combine(caseDir, "host-agent.sock");
        var hostTokenFile = Path.Combine(caseDir, "host-agent.token");
        var dataDir = Path.Combine(caseDir, "data");
        var webRoot = Path.Combine(caseDir, "www");
        var sysPkgs = Path.Combine(caseDir, "sys");
        Directory.CreateDirectory(caseDir);
        Directory.CreateDirectory(dataDir);
        Directory.CreateDirectory(webRoot);
        Directory.CreateDirectory(sysPkgs);

        var executor = new RecordingIsolatedUnitCommandExecutor();
        var runner = new HostIsolatedUnitRunner(bridgeRoot, executor, "nobody", "nogroup");
        await using var hostAgent = new HostAgentServer(hostSock, allowedUids: null, authTokenFile: hostTokenFile, isolatedUnitRunner: runner);
        await hostAgent.StartAsync();

        await using var app = await KernelApplication.BuildInitializedAsync([], opts =>
        {
            opts.DataDirectory = dataDir;
            opts.WebRootDirectory = webRoot;
            opts.SystemPackagesDirectory = sysPkgs;
            opts.HostAgentSocketPath = hostSock;
            opts.AutoSyncLinuxUsersOnStartup = false;
        }, bindKestrelPorts: false, configureBuilder: builder =>
        {
            builder.Configuration["MistyBerry:HostAgentAuthTokenFile"] = hostTokenFile;
        });

        var opts = app.Services.GetRequiredService<KernelOptions>();
        var coreDb = app.Services.GetRequiredService<SqliteDatabase>();
        var supervisor = app.Services.GetRequiredService<AppProcessSupervisor>();
        var sdkHost = app.Services.GetRequiredService<KernelSdkSocketHost>();
        await sdkHost.StartAsync(CancellationToken.None);
        try
        {
            var ungrantedToken = await RegisterAndStartDummyBackendAsync(
                opts,
                coreDb,
                supervisor,
                "ungranted-iso-app",
                capabilities: ["notifications.send"]);

            var grantedAppId = "granted-iso-app";
            var grantedToken = await RegisterAndStartDummyBackendAsync(
                opts,
                coreDb,
                supervisor,
                grantedAppId,
                capabilities: ["host.sandbox.isolated"]);

            const string unitId = "abcdef0123456789abcdef01";

            // 1. 未获 host.sandbox.isolated 授权的应用调用被 403 capability_denied 拒绝
            using (var ungrantedHttp = CreateSdkUnixHttpClient(opts.KernelSdkSocketPath, ungrantedToken))
            {
                using var deniedResp = await PostJsonAsync(
                    ungrantedHttp,
                    "/sdk/v1/host/isolated-units/prepare-bridge",
                    $$"""{"unitId":"{{unitId}}"}""");
                Assert.Equal(HttpStatusCode.Forbidden, deniedResp.StatusCode);
                var deniedBody = await deniedResp.Content.ReadAsStringAsync();
                Assert.Contains("capability_denied", deniedBody, StringComparison.Ordinal);
            }

            // 2. 获授权应用准备桥接目录并校验 readOnlyBindSource 严格限制在自身 private_server_dir 内
            var privateServerDir = Path.Combine(opts.PrivateAppsDirectory, grantedAppId, "1.0.0", "server");
            var validRoSubdir = Path.Combine(privateServerDir, "ro-assets");
            Directory.CreateDirectory(validRoSubdir);

            var outsideDir = Path.Combine(caseDir, "outside-secret");
            Directory.CreateDirectory(outsideDir);

            var symlinkEscape = Path.Combine(privateServerDir, "escape-link");
            if (OperatingSystem.IsLinux())
            {
                Directory.CreateSymbolicLink(symlinkEscape, outsideDir);
            }

            using (var grantedHttp = CreateSdkUnixHttpClient(opts.KernelSdkSocketPath, grantedToken))
            {
                using var prepResp = await PostJsonAsync(
                    grantedHttp,
                    "/sdk/v1/host/isolated-units/prepare-bridge",
                    $$"""{"unitId":"{{unitId}}"}""");
                Assert.Equal(HttpStatusCode.OK, prepResp.StatusCode);
                var prepJson = JsonNode.Parse(await prepResp.Content.ReadAsStringAsync())!.AsObject();
                var expectedBridgePath = Path.Combine(bridgeRoot, grantedAppId, unitId);
                Assert.Equal(expectedBridgePath, prepJson["bridgeHostPath"]!.GetValue<string>());
                Assert.Equal("/sandbox", prepJson["sandboxMountPath"]!.GetValue<string>());
                Assert.Equal("/sandbox-ro", prepJson["readOnlyMountPath"]!.GetValue<string>());
                Assert.True(Directory.Exists(expectedBridgePath));

                // 路径遍历 ../ 必须被 403 path_forbidden 拒绝
                var traversalSource = privateServerDir + "/../other-app";
                using var traversalResp = await PostJsonAsync(
                    grantedHttp,
                    "/sdk/v1/host/isolated-units/start",
                    (new JsonObject
                    {
                        ["unitId"] = unitId,
                        ["executable"] = "/usr/bin/true",
                        ["arguments"] = new JsonArray(),
                        ["readOnlyBindSource"] = traversalSource,
                    }).ToJsonString());
                Assert.Equal(HttpStatusCode.Forbidden, traversalResp.StatusCode);
                Assert.Contains("path_forbidden", await traversalResp.Content.ReadAsStringAsync(), StringComparison.Ordinal);

                // 指向应用 private_server_dir 之外的宿主机目录 (/etc 或外部目录) 必须被 403 拒绝
                using var outsideResp = await PostJsonAsync(
                    grantedHttp,
                    "/sdk/v1/host/isolated-units/start",
                    (new JsonObject
                    {
                        ["unitId"] = unitId,
                        ["executable"] = "/usr/bin/true",
                        ["arguments"] = new JsonArray(),
                        ["readOnlyBindSource"] = outsideDir,
                    }).ToJsonString());
                Assert.Equal(HttpStatusCode.Forbidden, outsideResp.StatusCode);

                // private_server_dir 内部的符号链接逃逸必须被 403 拒绝
                if (OperatingSystem.IsLinux())
                {
                    using var symlinkResp = await PostJsonAsync(
                        grantedHttp,
                        "/sdk/v1/host/isolated-units/start",
                        (new JsonObject
                        {
                            ["unitId"] = unitId,
                            ["executable"] = "/usr/bin/true",
                            ["arguments"] = new JsonArray(),
                            ["readOnlyBindSource"] = symlinkEscape,
                        }).ToJsonString());
                    Assert.Equal(HttpStatusCode.Forbidden, symlinkResp.StatusCode);
                }

                // 位于自身 private_server_dir 内部的合法目录成功启动瞬态单元
                using var startResp = await PostJsonAsync(
                    grantedHttp,
                    "/sdk/v1/host/isolated-units/start",
                    (new JsonObject
                    {
                        ["unitId"] = unitId,
                        ["executable"] = "/sandbox-ro/netbridge",
                        ["arguments"] = new JsonArray("--port", "18080"),
                        ["readOnlyBindSource"] = validRoSubdir,
                        ["environment"] = new JsonObject { ["DISPLAY"] = ":99" },
                        ["privateNetwork"] = true,
                        ["allowInnerUserNamespaceSandbox"] = true,
                        ["privateShmSizeMb"] = 256,
                        ["memoryHighMb"] = 640,
                        ["memoryMaxMb"] = 896,
                        ["cpuQuotaPercent"] = 150,
                        ["tasksMax"] = 256,
                    }).ToJsonString());
                Assert.Equal(HttpStatusCode.OK, startResp.StatusCode);
                var startJson = JsonNode.Parse(await startResp.Content.ReadAsStringAsync())!.AsObject();
                var expectedUnitName = $"mistyberry-iso-{grantedAppId}-{unitId}.service";
                Assert.Equal(expectedUnitName, startJson["systemdUnitName"]!.GetValue<string>());
                Assert.Equal("running", startJson["status"]!.GetValue<string>());

                var systemdInvocation = Assert.Single(
                    executor.Invocations,
                    static inv => inv.FileName == HostIsolatedUnitRunner.SystemdRunBinaryPath);
                Assert.Contains("PrivateNetwork=yes", systemdInvocation.Arguments);
                Assert.Contains($"BindReadOnlyPaths={validRoSubdir}:/sandbox-ro", systemdInvocation.Arguments);
                Assert.DoesNotContain(
                    systemdInvocation.Arguments,
                    static a => a.Contains("NoNewPrivileges", StringComparison.OrdinalIgnoreCase));

                // GET 状态查询
                using var getResp = await grantedHttp.GetAsync($"http://localhost/sdk/v1/host/isolated-units/{unitId}");
                Assert.Equal(HttpStatusCode.OK, getResp.StatusCode);
                var statusJson = JsonNode.Parse(await getResp.Content.ReadAsStringAsync())!.AsObject();
                Assert.True(statusJson["active"]!.GetValue<bool>());
                Assert.Equal("running", statusJson["status"]!.GetValue<string>());

                // 模拟崩溃 failed 状态查询
                executor.SetUnitState(expectedUnitName, "failed", "exit-code");
                using var failedResp = await grantedHttp.GetAsync($"http://localhost/sdk/v1/host/isolated-units/{unitId}");
                var failedJson = JsonNode.Parse(await failedResp.Content.ReadAsStringAsync())!.AsObject();
                Assert.False(failedJson["active"]!.GetValue<bool>());
                Assert.Equal("failed", failedJson["status"]!.GetValue<string>());

                // stop (cleanupBridge: false) 保留桥接目录供应用封存数据
                using var stopKeepResp = await PostJsonAsync(
                    grantedHttp,
                    $"/sdk/v1/host/isolated-units/{unitId}/stop",
                    """{"cleanupBridge":false}""");
                Assert.Equal(HttpStatusCode.OK, stopKeepResp.StatusCode);
                Assert.True(Directory.Exists(expectedBridgePath));

                // DELETE 彻底销毁桥接目录
                using var deleteResp = await grantedHttp.DeleteAsync($"http://localhost/sdk/v1/host/isolated-units/{unitId}");
                Assert.Equal(HttpStatusCode.OK, deleteResp.StatusCode);
                Assert.False(Directory.Exists(expectedBridgePath));

                // 3. 创建第二个单元后停止应用进程, 验证 AppProcessSupervisor 钩子自动停止并销毁残留单元与桥接目录
                const string lingeringUnitId = "fedcba9876543210fedcba98";
                using var lingeringStartResp = await PostJsonAsync(
                    grantedHttp,
                    "/sdk/v1/host/isolated-units/start",
                    (new JsonObject
                    {
                        ["unitId"] = lingeringUnitId,
                        ["executable"] = "/usr/bin/sleep",
                        ["arguments"] = new JsonArray("300"),
                    }).ToJsonString());
                Assert.Equal(HttpStatusCode.OK, lingeringStartResp.StatusCode);
                var lingeringBridgePath = Path.Combine(bridgeRoot, grantedAppId, lingeringUnitId);
                Assert.True(Directory.Exists(lingeringBridgePath));

                await supervisor.StopAppAsync(grantedAppId);
                Assert.False(Directory.Exists(lingeringBridgePath));
                Assert.Contains(
                    executor.Invocations,
                    inv => inv.FileName == HostIsolatedUnitRunner.SystemctlBinaryPath &&
                           inv.Arguments.Count >= 2 &&
                           inv.Arguments[0] == "stop" &&
                           inv.Arguments[^1] == $"mistyberry-iso-{grantedAppId}-{lingeringUnitId}.service");
            }
        }
        finally
        {
            await sdkHost.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>
    /// 验证浏览器工具的后台与域名限制, 隐私幕布错误透传, 一次性审批及代理标记防伪
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task BrowserMcpToolsEnforceBackgroundSplitAllowedHostsSensitiveConsentsAndPrivacyCurtain()
    {
        // 1. 静态目录元数据硬性断言: 三项工具全部 AllowBackgroundRead == false 且 Reusable == false
        foreach (var toolName in new[] { "browser.observe", "browser.interact", "browser.takeover" })
        {
            var entry = McpToolCatalog.Find(toolName);
            Assert.NotNull(entry);
            Assert.False(entry!.AllowBackgroundRead);
            Assert.False(entry.Reusable);
            Assert.Equal("mistyberry-browser", entry.Provider);
            Assert.Equal("service.mistyberry-browser.browser-mcp", entry.Capability);
        }

        var caseDir = Path.Combine(_tempRoot, "browser-mcp");
        var dataDir = Path.Combine(caseDir, "data");
        var webRoot = Path.Combine(caseDir, "www");
        var sysPkgs = Path.Combine(caseDir, "sys");
        Directory.CreateDirectory(dataDir);
        Directory.CreateDirectory(webRoot);
        Directory.CreateDirectory(sysPkgs);

        await using var app = await KernelApplication.BuildInitializedAsync([], opts =>
        {
            opts.DataDirectory = dataDir;
            opts.WebRootDirectory = webRoot;
            opts.SystemPackagesDirectory = sysPkgs;
            opts.HostAgentSocketPath = Path.Combine(caseDir, "absent.sock");
            opts.AutoSyncLinuxUsersOnStartup = false;
        }, bindKestrelPorts: false);

        var opts = app.Services.GetRequiredService<KernelOptions>();
        var coreDb = app.Services.GetRequiredService<SqliteDatabase>();
        var auditStore = app.Services.GetRequiredService<RollingAuditStore>();
        var supervisor = app.Services.GetRequiredService<AppProcessSupervisor>();
        var sdkHost = app.Services.GetRequiredService<KernelSdkSocketHost>();
        await sdkHost.StartAsync(CancellationToken.None);
        try
        {
            const long accountId = 501;
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await coreDb.ExecuteWriteAsync("""
                INSERT INTO accounts(id, username, display_name, password_hash, linux_uid, is_admin, status, created_at_ms, updated_at_ms)
                VALUES($id, 'alice', 'Alice', 'hash', 1001, 0, 'active', $now, $now);
                """, p =>
            {
                p.AddWithValue("$id", accountId);
                p.AddWithValue("$now", now);
            });

            // 注册模拟的 mistyberry-browser UDS 服务后端, 记录每次收到的请求头与 JSON 正文
            var browserLogPath = Path.Combine(caseDir, "browser-mcp-requests.jsonl");
            _ = await RegisterBrowserMcpStubBackendAsync(opts, coreDb, supervisor, browserLogPath);

            // 注册调用方主脑应用并授予用户访问权与 MCP/后台委托能力
            const string callerAppId = "mind-orchestrator";
            var callerToken = await RegisterAndStartDummyBackendAsync(
                opts,
                coreDb,
                supervisor,
                callerAppId,
                capabilities:
                [
                    "mcp.tickets",
                    "mcp.invoke",
                    "delegation.background",
                    "service.mistyberry-browser.browser-mcp",
                ]);

            await coreDb.ExecuteWriteAsync("""
                INSERT INTO user_app_grants(account_id, app_id, granted_by, granted_at_ms) VALUES($acc, 'mistyberry-browser', 1, $now);
                INSERT INTO user_app_grants(account_id, app_id, granted_by, granted_at_ms) VALUES($acc, $caller, 1, $now);
                INSERT INTO background_app_delegations(id, account_id, app_id, scope_csv, generation, paused, created_at_ms, updated_at_ms, expires_at_ms)
                VALUES('dlg_browser_1', $acc, $caller, 'browser.observe', 1, 0, $now, $now, $exp);
                """, p =>
            {
                p.AddWithValue("$acc", accountId);
                p.AddWithValue("$caller", callerAppId);
                p.AddWithValue("$now", now);
                p.AddWithValue("$exp", now + 3_600_000L);
            });

            using var client = new MistyBerryKernelSdkClient(opts.KernelSdkSocketPath, callerToken);

            // 2. 后台委托调用测试:
            //    - anonymous 公开仓: 允许并通过 X-MistyBerry-Account-Id 传递正整数账号 ID
            //    - authenticated 已登录个人仓: 严格拒绝且不得转发至 mistyberry-browser
            //    - browser.interact: 后台委托严格拒绝签发/执行
            var leaseRequest = new MistyBerrySdkBackgroundDelegationLeaseRequest(accountId, "bg-browse-1", "browser.observe", TtlSeconds: 120);
            var lease = await client.LeaseBackgroundDelegationAsync(leaseRequest);
            Assert.StartsWith("hbg_", lease.DelegatedTaskToken, StringComparison.Ordinal);
            var backgroundClient = client.WithDelegatedTask(lease.DelegatedTaskToken);
            // 租约登记的任务标识包含应用前缀, 票据批次必须与该标识完全一致
            var backgroundBatchId = $"task:{callerAppId}:{leaseRequest.TaskId}";

            var anonArgs = new JsonObject
            {
                ["profileKind"] = "anonymous",
                ["profileId"] = "anon-ephemeral",
                ["action"] = "navigate",
                ["url"] = "https://docs.mistyberry.test/intro",
            };
            var anonTicket = await backgroundClient.IssueMcpTicketAsync(
                BuildSingleBrowserTicketRequest(backgroundBatchId, "browser.observe", anonArgs, ["docs.mistyberry.test"]));
            var anonCall = await backgroundClient.CallMcpToolAsync(anonTicket.SignedToken, "browser.observe", anonArgs);
            Assert.False(anonCall.IsError, Assert.Single(anonCall.Content).Text);
            var anonPayload = JsonNode.Parse(Assert.Single(anonCall.Content).Text)!.AsObject();
            Assert.Equal("sess-stub-1", anonPayload["sessionId"]!.GetValue<string>());

            var recordedAfterAnon = ReadRecordedBrowserRequests(browserLogPath);
            var firstRecorded = Assert.Single(recordedAfterAnon);
            Assert.Equal("/mcp-service/observe", firstRecorded["path"]!.GetValue<string>());
            Assert.Equal(accountId.ToString(System.Globalization.CultureInfo.InvariantCulture), firstRecorded["accountId"]!.GetValue<string>());
            Assert.Equal("0", firstRecorded["sudo"]!.GetValue<string>());
            Assert.Equal("1", firstRecorded["browserMcp"]!.GetValue<string>());

            // 后台委托尝试读取 authenticated 已登录个人仓 -> 必须被拒绝且上游请求数不增加
            var authBgArgs = new JsonObject
            {
                ["profileKind"] = "authenticated",
                ["profileId"] = "vault-personal",
                ["action"] = "snapshot",
                ["sessionId"] = "sess-stub-1",
            };
            var authBgTicket = await backgroundClient.IssueMcpTicketAsync(
                BuildSingleBrowserTicketRequest(backgroundBatchId, "browser.observe", authBgArgs, null));
            var authBgCall = await backgroundClient.CallMcpToolAsync(authBgTicket.SignedToken, "browser.observe", authBgArgs);
            Assert.True(authBgCall.IsError);
            Assert.Equal("access_denied", Assert.Single(authBgCall.Content).Text);
            Assert.Single(ReadRecordedBrowserRequests(browserLogPath));

            // 后台委托尝试签发 browser.interact 票据 -> 必须直接 403 拒绝
            var bgInteractArgs = new JsonObject
            {
                ["operationId"] = "00112233445566778899aabbccddeeff",
                ["sessionId"] = "sess-stub-1",
                ["action"] = "click",
                ["refId"] = "e1",
            };
            var bgInteractEx = await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
                backgroundClient.IssueMcpTicketAsync(
                    BuildSingleBrowserTicketRequest(backgroundBatchId, "browser.interact", bgInteractArgs, null)));
            Assert.Equal(403, bgInteractEx.StatusCode);

            // 3. 前台调用测试: Scope.AllowedHosts 跨域任务漂移拦截, Privacy Curtain 423 透传与 browser.sensitive 治理审批闭环
            var fgCaller = new MistyBerryCallerIdentity(accountId, "alice", 1001, IsAdmin: false, SudoActive: false, "fg-trace");
            await supervisor.WithCallerAsync(callerAppId, fgCaller, async scoped =>
            {
                var sdkClient = client.WithCallerTrace(scoped.TraceId);

                // 3a. 票据绑定 AllowedHosts = ["docs.mistyberry.test", "*.trusted.test"] 时跨域跳往 evil.example.org 必须被 ticket_scope_denied 阻断
                var driftArgs = new JsonObject
                {
                    ["profileKind"] = "authenticated",
                    ["profileId"] = "vault-personal",
                    ["action"] = "navigate",
                    ["url"] = "https://evil.example.org/phish",
                };
                var driftTicket = await sdkClient.IssueMcpTicketAsync(
                    BuildSingleBrowserTicketRequest("fg-batch-1", "browser.observe", driftArgs, ["docs.mistyberry.test", "*.trusted.test"]));
                var driftResult = await sdkClient.CallMcpToolAsync(driftTicket.SignedToken, "browser.observe", driftArgs);
                Assert.True(driftResult.IsError);
                Assert.Equal("ticket_scope_denied", Assert.Single(driftResult.Content).Text);
                Assert.Single(ReadRecordedBrowserRequests(browserLogPath));

                // 伪造后缀域名 badtrusted.test 同样不得匹配 *.trusted.test
                var suffixSpoofArgs = new JsonObject
                {
                    ["profileKind"] = "authenticated",
                    ["profileId"] = "vault-personal",
                    ["action"] = "navigate",
                    ["url"] = "https://badtrusted.test/login",
                };
                var suffixSpoofTicket = await sdkClient.IssueMcpTicketAsync(
                    BuildSingleBrowserTicketRequest("fg-batch-1", "browser.observe", suffixSpoofArgs, ["*.trusted.test"]));
                var suffixSpoofResult = await sdkClient.CallMcpToolAsync(suffixSpoofTicket.SignedToken, "browser.observe", suffixSpoofArgs);
                Assert.True(suffixSpoofResult.IsError);
                Assert.Equal("ticket_scope_denied", Assert.Single(suffixSpoofResult.Content).Text);

                // 命中子域名 api.trusted.test 正常放行
                var allowedSubdomainArgs = new JsonObject
                {
                    ["profileKind"] = "authenticated",
                    ["profileId"] = "vault-personal",
                    ["action"] = "navigate",
                    ["url"] = "https://api.trusted.test/dashboard",
                };
                var allowedSubdomainTicket = await sdkClient.IssueMcpTicketAsync(
                    BuildSingleBrowserTicketRequest("fg-batch-1", "browser.observe", allowedSubdomainArgs, ["*.trusted.test"]));
                var allowedSubdomainResult = await sdkClient.CallMcpToolAsync(
                    allowedSubdomainTicket.SignedToken,
                    "browser.observe",
                    allowedSubdomainArgs);
                Assert.False(allowedSubdomainResult.IsError, Assert.Single(allowedSubdomainResult.Content).Text);
                Assert.Equal(2, ReadRecordedBrowserRequests(browserLogPath).Count);

                // 3b. 当会话处于人工同屏接管 (Privacy Curtain) 时, 上游 423 privacy_curtain_active 被精确透传为错误
                var curtainArgs = new JsonObject
                {
                    ["profileKind"] = "authenticated",
                    ["profileId"] = "vault-personal",
                    ["action"] = "screenshot",
                    ["sessionId"] = "curtain-locked-session",
                };
                var curtainTicket = await sdkClient.IssueMcpTicketAsync(
                    BuildSingleBrowserTicketRequest("fg-batch-1", "browser.observe", curtainArgs, null));
                var curtainResult = await sdkClient.CallMcpToolAsync(curtainTicket.SignedToken, "browser.observe", curtainArgs);
                Assert.True(curtainResult.IsError);
                Assert.Equal("privacy_curtain_active", Assert.Single(curtainResult.Content).Text);

                // 3c. 直接创建的同意票据通过操作摘要绑定敏感提交
                const string sensitiveOpId = "aabbccddeeff00112233445566778899";
                var governance = new GovernanceService(coreDb, auditStore);
                var pendingConsent = await governance.CreateConsentTicketAsync(
                    new CreateConsentTicketRequest(
                        OperationKind: "browser.sensitive",
                        OperationDigest: sensitiveOpId,
                        Title: "Submit OAuth Authorization",
                        Reason: "Authorize account link on api.trusted.test",
                        ExpiresInSeconds: 600),
                    actorAccountId: accountId,
                    actorUsername: "alice",
                    clientIp: "127.0.0.1");

                // 缺少 consentId 的敏感提交 -> 被拦截且不转发至 mistyberry-browser
                var beforeSensitiveCount = ReadRecordedBrowserRequests(browserLogPath).Count;
                var noConsentArgs = new JsonObject
                {
                    ["operationId"] = sensitiveOpId,
                    ["sessionId"] = "sess-stub-1",
                    ["action"] = "submit_sensitive",
                    ["refId"] = "e7",
                };
                var noConsentTicket = await sdkClient.IssueMcpTicketAsync(
                    BuildSingleBrowserTicketRequest("fg-batch-2", "browser.interact", noConsentArgs, null));
                var noConsentResult = await sdkClient.CallMcpToolAsync(noConsentTicket.SignedToken, "browser.interact", noConsentArgs);
                Assert.True(noConsentResult.IsError);
                Assert.Equal("sensitive_approval_required", Assert.Single(noConsentResult.Content).Text);
                Assert.Equal(beforeSensitiveCount, ReadRecordedBrowserRequests(browserLogPath).Count);

                // 传入仍处于 pending 未批准状态的 consentId -> 同样被拦截且不转发
                var pendingArgs = new JsonObject
                {
                    ["operationId"] = sensitiveOpId,
                    ["sessionId"] = "sess-stub-1",
                    ["action"] = "click",
                    ["refId"] = "e7",
                    ["sensitivity"] = "sensitive",
                    ["consentId"] = pendingConsent.Id,
                };
                var pendingTicket = await sdkClient.IssueMcpTicketAsync(
                    BuildSingleBrowserTicketRequest("fg-batch-2", "browser.interact", pendingArgs, null));
                var pendingResult = await sdkClient.CallMcpToolAsync(pendingTicket.SignedToken, "browser.interact", pendingArgs);
                Assert.True(pendingResult.IsError);
                Assert.Equal("sensitive_approval_required", Assert.Single(pendingResult.Content).Text);
                Assert.Equal(beforeSensitiveCount, ReadRecordedBrowserRequests(browserLogPath).Count);

                // 人类批准该笔 browser.sensitive 审批单, 但使用不匹配的 operationId 冒用 -> 必须被拒绝
                var (approvedConsent, decideErr) = await governance.DecideConsentTicketAsync(
                    pendingConsent.Id,
                    approve: true,
                    new DecideConsentTicketRequest("Verified target element screenshot"),
                    deciderAccountId: accountId,
                    deciderUsername: "alice",
                    clientIp: "127.0.0.1");
                Assert.Null(decideErr);
                Assert.Equal("approved", approvedConsent!.Status);

                var wrongOpArgs = new JsonObject
                {
                    ["operationId"] = "99887766554433221100ffeeddccbbaa",
                    ["sessionId"] = "sess-stub-1",
                    ["action"] = "submit_sensitive",
                    ["refId"] = "e7",
                    ["consentId"] = pendingConsent.Id,
                };
                var wrongOpTicket = await sdkClient.IssueMcpTicketAsync(
                    BuildSingleBrowserTicketRequest("fg-batch-2", "browser.interact", wrongOpArgs, null));
                var wrongOpResult = await sdkClient.CallMcpToolAsync(wrongOpTicket.SignedToken, "browser.interact", wrongOpArgs);
                Assert.True(wrongOpResult.IsError);
                Assert.Equal("sensitive_approval_required", Assert.Single(wrongOpResult.Content).Text);
                Assert.Equal(beforeSensitiveCount, ReadRecordedBrowserRequests(browserLogPath).Count);

                // 传入匹配 operationId 的已批准 consentId -> 核销放行并携带 consentVerified=true 转发至 POST /mcp-service/interact
                var validSensitiveArgs = new JsonObject
                {
                    ["operationId"] = sensitiveOpId,
                    ["sessionId"] = "sess-stub-1",
                    ["action"] = "submit_sensitive",
                    ["refId"] = "e7",
                    ["expectedNodeDigest"] = new string('a', 64),
                    ["sensitivity"] = "sensitive",
                    ["consentId"] = pendingConsent.Id,
                };
                var validSensitiveTicket = await sdkClient.IssueMcpTicketAsync(
                    BuildSingleBrowserTicketRequest("fg-batch-2", "browser.interact", validSensitiveArgs, null));
                var validSensitiveResult = await sdkClient.CallMcpToolAsync(
                    validSensitiveTicket.SignedToken,
                    "browser.interact",
                    validSensitiveArgs);
                Assert.False(validSensitiveResult.IsError, Assert.Single(validSensitiveResult.Content).Text);

                var afterApprovedLog = ReadRecordedBrowserRequests(browserLogPath);
                Assert.Equal(beforeSensitiveCount + 1, afterApprovedLog.Count);
                var forwardedInteract = afterApprovedLog[^1];
                Assert.Equal("/mcp-service/interact", forwardedInteract["path"]!.GetValue<string>());
                Assert.True(forwardedInteract["body"]!["consentVerified"]!.GetValue<bool>());
                Assert.Equal(pendingConsent.Id, forwardedInteract["body"]!["consentId"]!.GetValue<string>());

                // 同一 consentId 重放第二次必须因已进入 executed 终态而被拦截
                var replayTicket = await sdkClient.IssueMcpTicketAsync(
                    BuildSingleBrowserTicketRequest("fg-batch-2", "browser.interact", validSensitiveArgs, null));
                var replayResult = await sdkClient.CallMcpToolAsync(
                    replayTicket.SignedToken,
                    "browser.interact",
                    validSensitiveArgs);
                Assert.True(replayResult.IsError);
                Assert.Equal("sensitive_approval_required", Assert.Single(replayResult.Content).Text);
                Assert.Equal(afterApprovedLog.Count, ReadRecordedBrowserRequests(browserLogPath).Count);

                // 3d. 经 approvals.request 创建的受治理操作通过持久化记录绑定账号, 应用和操作编号
                await VerifyGovernedBrowserOperationAsync(sdkClient, governance, scoped, callerAppId, browserLogPath);

                // 3e. browser.takeover 正常转发至 POST /mcp-service/takeover
                var takeoverArgs = new JsonObject
                {
                    ["sessionId"] = "sess-stub-1",
                    ["reason"] = "需要人工输入两步验证口令",
                };
                var takeoverTicket = await sdkClient.IssueMcpTicketAsync(
                    BuildSingleBrowserTicketRequest("fg-batch-3", "browser.takeover", takeoverArgs, null));
                var takeoverResult = await sdkClient.CallMcpToolAsync(takeoverTicket.SignedToken, "browser.takeover", takeoverArgs);
                Assert.False(takeoverResult.IsError, Assert.Single(takeoverResult.Content).Text);
                var takeoverJson = JsonNode.Parse(Assert.Single(takeoverResult.Content).Text)!.AsObject();
                Assert.True(takeoverJson["takeoverActive"]!.GetValue<bool>());

                // 普通桌面代理不能通过提交同名请求头伪造静态工具鉴权
                var direct = new DefaultHttpContext();
                direct.Request.Method = "POST";
                direct.Request.Headers.AcceptLanguage = "en-US";
                direct.Request.Headers["X-MistyBerry-Browser-Mcp"] = "1";
                await supervisor.ProxyHttpAsync(direct, "mistyberry-browser", "mcp-service/observe", scoped);
                var untrusted = ReadRecordedBrowserRequests(browserLogPath)[^1];
                Assert.Equal("/mcp-service/observe", untrusted["path"]!.GetValue<string>());
                Assert.Equal("", untrusted["browserMcp"]!.GetValue<string>());
            });
        }
        finally
        {
            await sdkHost.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>
    /// 通过 MCP 申请敏感操作, 验证待审批和重放均不转发, 批准后仅执行一次并写入派发回执
    /// </summary>
    /// <param name="client">已绑定在途追踪标识的调用方 SDK 客户端</param>
    /// <param name="governance">与 MCP 网关共享核心数据库的审批服务</param>
    /// <param name="caller">申请并批准本次操作的前台用户</param>
    /// <param name="appId">申请操作的应用标识</param>
    /// <param name="browserLogPath">模拟浏览器服务的请求日志路径</param>
    /// <returns>完成审批, 转发和回执断言的异步任务</returns>
    private static async Task VerifyGovernedBrowserOperationAsync(
        IMistyBerryKernelSdkClient client,
        GovernanceService governance,
        MistyBerryCallerIdentity caller,
        string appId,
        string browserLogPath)
    {
        const string operationId = "11223344556677889900aabbccddeeff";
        var interaction = new JsonObject
        {
            ["operationId"] = operationId,
            ["sessionId"] = "sess-stub-1",
            ["action"] = "submit_sensitive",
            ["refId"] = "e8",
            ["expectedNodeDigest"] = new string('b', 64),
            ["sensitivity"] = "sensitive",
        };
        var intent = new OperationIntent(
            caller.AccountId, appId, "1.0.0", "fg-governed", operationId, "browser.sensitive",
            "https://api.trusted.test/authorize", MistyBerryMcpCanonicalizer.ComputeArgumentDigest(interaction), Cost: 0, Ttl: 600);
        var before = ReadRecordedBrowserRequests(browserLogPath).Count;
        var request = await client.CallSingleTicketMcpToolAsync(intent.Batch, "approvals.request", new JsonObject
        {
            ["operationId"] = intent.Id,
            ["operationKind"] = intent.Kind,
            ["targetVersion"] = intent.Target,
            ["inputDigest"] = intent.Input,
            ["costMicros"] = intent.Cost,
            ["ttlSeconds"] = intent.Ttl,
        });
        Assert.False(request.IsError, Assert.Single(request.Content).Text);
        var pending = JsonNode.Parse(Assert.Single(request.Content).Text)!.AsObject();
        Assert.Equal("pending", pending["status"]!.GetValue<string>());
        Assert.Equal(intent.Id, pending["operationId"]!.GetValue<string>());
        Assert.Equal(intent.Kind, pending["operationKind"]!.GetValue<string>());
        Assert.Null(pending["dispatchedAtMs"]);
        Assert.Equal(intent, await governance.FindOperationAsync(caller.AccountId, appId, operationId, CancellationToken.None));

        var consentId = pending["consentId"]!.GetValue<string>();
        interaction["consentId"] = consentId;
        var blocked = await client.CallSingleTicketMcpToolAsync(intent.Batch, "browser.interact", interaction);
        Assert.True(blocked.IsError);
        Assert.Equal("sensitive_approval_required", Assert.Single(blocked.Content).Text);
        Assert.Equal(before, ReadRecordedBrowserRequests(browserLogPath).Count);

        var (approved, error) = await governance.DecideConsentTicketAsync(
            consentId, approve: true, new DecideConsentTicketRequest("Verified governed submission"),
            caller.AccountId, caller.Username, "127.0.0.1");
        Assert.Null(error);
        Assert.Equal("approved", approved!.Status);
        Assert.Equal(intent.Digest(), approved.OperationDigest);

        var submitted = await client.CallSingleTicketMcpToolAsync(intent.Batch, "browser.interact", interaction);
        Assert.False(submitted.IsError, Assert.Single(submitted.Content).Text);
        var forwarded = Assert.Single(ReadRecordedBrowserRequests(browserLogPath).Skip(before));
        Assert.Equal("/mcp-service/interact", forwarded["path"]!.GetValue<string>());
        Assert.Equal(operationId, forwarded["body"]!["operationId"]!.GetValue<string>());
        Assert.Equal(consentId, forwarded["body"]!["consentId"]!.GetValue<string>());
        Assert.True(forwarded["body"]!["consentVerified"]!.GetValue<bool>());

        // 使用新签发的 MCP 票据重放相同操作, 验证拒绝来自审批核销而非票据次数限制
        var replay = await client.CallSingleTicketMcpToolAsync(intent.Batch, "browser.interact", interaction);
        Assert.True(replay.IsError);
        Assert.Equal("sensitive_approval_required", Assert.Single(replay.Content).Text);
        Assert.Equal(before + 1, ReadRecordedBrowserRequests(browserLogPath).Count);

        var result = await client.CallSingleTicketMcpToolAsync(
            intent.Batch, "operations.receipt", new JsonObject { ["operationId"] = operationId });
        Assert.False(result.IsError, Assert.Single(result.Content).Text);
        var receipt = JsonNode.Parse(Assert.Single(result.Content).Text)!.AsObject();
        Assert.Equal(consentId, receipt["consentId"]!.GetValue<string>());
        Assert.Equal("executed", receipt["status"]!.GetValue<string>());
        Assert.True(receipt["dispatchedAtMs"]!.GetValue<long>() > 0);
    }

    /// <summary>
    /// 构造绑定单个浏览器静态 MCP 工具参数摘要与可选 AllowedHosts 白名单的单次票据签发请求
    /// </summary>
    /// <param name="batchId">任务批次号</param>
    /// <param name="toolName">目标浏览器工具全名</param>
    /// <param name="arguments">精确绑定的工具调用参数</param>
    /// <param name="allowedHosts">可选允许访问的主机名或通配域名集合</param>
    /// <returns>单次 MCP 票据签发请求契约</returns>
    private static MistyBerrySdkMcpTicketIssueRequest BuildSingleBrowserTicketRequest(
        string batchId,
        string toolName,
        JsonObject arguments,
        IReadOnlyList<string>? allowedHosts)
    {
        var scope = new JsonObject
        {
            ["purpose"] = toolName,
            ["argumentDigest"] = McpArgumentDigest.Compute(arguments),
        };
        if (allowedHosts is { Count: > 0 })
        {
            scope["allowedHosts"] = new JsonArray([.. allowedHosts.Select(static h => JsonValue.Create(h))]);
        }

        return new MistyBerrySdkMcpTicketIssueRequest(batchId, [toolName], scope.ToJsonString(), MaxCalls: 1, TtlSeconds: 60);
    }

    /// <summary>
    /// 注册并启动一个记录实例令牌的极简 UDS 后端测试进程以供真实 SDK 套接字鉴权测试使用
    /// </summary>
    /// <param name="opts">内核运行目录配置</param>
    /// <param name="coreDb">核心数据库</param>
    /// <param name="supervisor">应用进程监管器</param>
    /// <param name="appId">测试应用标识</param>
    /// <param name="capabilities">授予该测试应用的能力列表</param>
    /// <returns>内核签发给该运行中应用实例的 64 位 Bearer 令牌</returns>
    private static async Task<string> RegisterAndStartDummyBackendAsync(
        KernelOptions opts,
        SqliteDatabase coreDb,
        AppProcessSupervisor supervisor,
        string appId,
        IReadOnlyList<string> capabilities)
    {
        var serverRoot = Path.Combine(opts.PrivateAppsDirectory, appId, "1.0.0", "server");
        var ridDir = Path.Combine(serverRoot, "linux-x64");
        var publicDir = Path.Combine(opts.PublicPackagesDirectory, appId, "1.0.0");
        Directory.CreateDirectory(ridDir);
        Directory.CreateDirectory(publicDir);

        var scriptPath = Path.Combine(ridDir, "run-app.py");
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
            Name: appId,
            Description: "Test dummy backend",
            Version: "1.0.0",
            Icon: "lucide:Box",
            WebEntry: "index.html",
            DefaultSize: new MistyBerryWindowSize(800, 600),
            MinSize: new MistyBerryWindowSize(400, 300),
            Capabilities: capabilities.ToArray(),
            Backend: new MistyBerryAppBackendSpec("run-app.py", IdleTimeoutSeconds: 120, Headless: true),
            Headless: true);
        var manifestJson = JsonSerializer.Serialize(manifest, MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        await coreDb.ExecuteWriteAsync("""
            INSERT INTO installed_apps(app_id, name, active_version, enabled, has_backend, publisher_key_id, manifest_json, installed_at_ms, updated_at_ms)
            VALUES($id, $id, '1.0.0', 1, 1, 'test-pub', $manifest, $now, $now);
            INSERT INTO app_versions(app_id, version, public_web_dir, private_server_dir, manifest_json, installed_at_ms)
            VALUES($id, '1.0.0', $pub, $srv, $manifest, $now);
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
    /// 注册并启动模拟 mistyberry-browser /mcp-service/* 端点的本地 UDS HTTP 服务进程以校验跨包转发契约
    /// </summary>
    /// <param name="opts">内核运行目录配置</param>
    /// <param name="coreDb">核心数据库</param>
    /// <param name="supervisor">应用进程监管器</param>
    /// <param name="requestLogPath">记录每次接收到的请求头与正文的 JSONL 文件路径</param>
    /// <returns>已唤醒的模拟 mistyberry-browser 运行会话</returns>
    private static async Task<RunningAppSession> RegisterBrowserMcpStubBackendAsync(
        KernelOptions opts,
        SqliteDatabase coreDb,
        AppProcessSupervisor supervisor,
        string requestLogPath)
    {
        const string appId = "mistyberry-browser";
        var serverRoot = Path.Combine(opts.PrivateAppsDirectory, appId, "0.1.0", "server");
        var ridDir = Path.Combine(serverRoot, "linux-x64");
        var publicDir = Path.Combine(opts.PublicPackagesDirectory, appId, "0.1.0");
        Directory.CreateDirectory(ridDir);
        Directory.CreateDirectory(publicDir);

        var scriptPath = Path.Combine(ridDir, "browser-stub.py");
        await File.WriteAllTextAsync(scriptPath, $$"""
            #!/usr/bin/env python3
            import http.server, json, os, signal, socketserver

            sock_path = os.environ["MISTYBERRY_APP_SOCKET"]
            log_path = {{JsonSerializer.Serialize(requestLogPath, KernelJsonContext.Default.String)}}
            if os.path.exists(sock_path):
                os.unlink(sock_path)

            class Handler(http.server.BaseHTTPRequestHandler):
                def log_message(self, format, *args):
                    return
                def do_POST(self):
                    length = int(self.headers.get("Content-Length", "0"))
                    raw = self.rfile.read(length).decode("utf-8") if length > 0 else "{}"
                    body = json.loads(raw)
                    rec = {
                        "path": self.path,
                        "accountId": self.headers.get("X-MistyBerry-Account-Id", ""),
                        "browserMcp": self.headers.get("X-MistyBerry-Browser-Mcp", ""),
                        "sudo": self.headers.get("X-MistyBerry-Sudo-Active", ""),
                        "admin": self.headers.get("X-MistyBerry-Is-Admin", ""),
                        "body": body,
                    }
                    with open(log_path, "a", encoding="utf-8") as lf:
                        lf.write(json.dumps(rec) + "\n")
                    if body.get("sessionId") == "curtain-locked-session":
                        resp = json.dumps({"code": "privacy_curtain_active", "message": "Human takeover active"}).encode("utf-8")
                        self.send_response(423)
                    elif self.path == "/mcp-service/observe":
                        resp = json.dumps({
                            "sessionId": body.get("sessionId") or "sess-stub-1",
                            "profileId": body.get("profileId"),
                            "profileKind": body.get("profileKind"),
                            "url": body.get("url") or "https://docs.mistyberry.test/",
                            "title": "MistyBerry Docs",
                            "snapshot": "<untrusted_web_data nonce=\"n1\">[ref=e1] button</untrusted_web_data>",
                            "nonce": "n1",
                            "privateInternalField": "must-be-stripped"
                        }).encode("utf-8")
                        self.send_response(200)
                    elif self.path == "/mcp-service/interact":
                        resp = json.dumps({
                            "sessionId": body.get("sessionId"),
                            "operationId": body.get("operationId"),
                            "action": body.get("action"),
                            "status": "ok",
                            "url": "https://api.trusted.test/done",
                            "title": "Done"
                        }).encode("utf-8")
                        self.send_response(200)
                    elif self.path == "/mcp-service/takeover":
                        resp = json.dumps({
                            "sessionId": body.get("sessionId"),
                            "takeoverActive": True,
                            "takeoverReason": body.get("reason")
                        }).encode("utf-8")
                        self.send_response(200)
                    else:
                        resp = b'{"code":"not_found"}'
                        self.send_response(404)
                    self.send_header("Content-Type", "application/json")
                    self.send_header("Content-Length", str(len(resp)))
                    self.end_headers()
                    self.wfile.write(resp)

            class UnixHttpServer(socketserver.UnixStreamServer):
                def get_request(self):
                    req, _ = super().get_request()
                    return (req, ("local", 0))

            httpd = UnixHttpServer(sock_path, Handler)
            httpd.timeout = 0.2
            alive = True
            def handle_stop(_s, _f):
                global alive
                alive = False
            signal.signal(signal.SIGTERM, handle_stop)
            while alive:
                httpd.handle_request()
            httpd.server_close()
            """);
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(scriptPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var manifest = new MistyBerryPackageManifest(
            SchemaVersion: 1,
            Id: appId,
            Name: "MistyBerry Browser",
            Description: "Controlled browser service stub",
            Version: "0.1.0",
            Icon: "lucide:Globe",
            WebEntry: "index.html",
            DefaultSize: new MistyBerryWindowSize(1240, 800),
            MinSize: new MistyBerryWindowSize(760, 520),
            Capabilities: ["host.sandbox.isolated"],
            Backend: new MistyBerryAppBackendSpec("browser-stub.py", IdleTimeoutSeconds: 300),
            Services:
            [
                new MistyBerryAppServiceDefinition(
                    Id: "browser-mcp",
                    Name: "Browser MCP",
                    PathPrefix: "/mcp-service",
                    RequiredCapability: "service.mistyberry-browser.browser-mcp"),
            ]);
        var manifestJson = JsonSerializer.Serialize(manifest, MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        await coreDb.ExecuteWriteAsync("""
            INSERT INTO installed_apps(app_id, name, active_version, enabled, has_backend, publisher_key_id, manifest_json, installed_at_ms, updated_at_ms)
            VALUES($id, 'MistyBerry Browser', '0.1.0', 1, 1, 'test-pub', $manifest, $now, $now);
            INSERT INTO app_versions(app_id, version, public_web_dir, private_server_dir, manifest_json, installed_at_ms)
            VALUES($id, '0.1.0', $pub, $srv, $manifest, $now);
            """, p =>
        {
            p.AddWithValue("$id", appId);
            p.AddWithValue("$manifest", manifestJson);
            p.AddWithValue("$pub", publicDir);
            p.AddWithValue("$srv", serverRoot);
            p.AddWithValue("$now", now);
        });

        return await supervisor.EnsureRunningAsync(appId);
    }

    /// <summary>
    /// 读取模拟 mistyberry-browser 服务记录到磁盘的全部已接收请求 JSON 对象列表
    /// </summary>
    /// <param name="requestLogPath">JSONL 请求日志文件路径</param>
    /// <returns>按接收顺序排列的请求记录列表</returns>
    private static List<JsonObject> ReadRecordedBrowserRequests(string requestLogPath)
    {
        var items = new List<JsonObject>();
        if (!File.Exists(requestLogPath))
        {
            return items;
        }

        foreach (var line in File.ReadAllLines(requestLogPath))
        {
            if (!string.IsNullOrWhiteSpace(line) && JsonNode.Parse(line) is JsonObject obj)
            {
                items.Add(obj);
            }
        }

        return items;
    }

    /// <summary>
    /// 构造直连指定内核 SDK Unix 域套接字并携带应用实例 Bearer 令牌的 HTTP 客户端
    /// </summary>
    /// <param name="socketPath">kernel-sdk.sock 绝对路径</param>
    /// <param name="instanceToken">64 位应用实例认证令牌</param>
    /// <returns>配置完成的 HttpClient 实例</returns>
    private static HttpClient CreateSdkUnixHttpClient(string socketPath, string instanceToken)
    {
        var handler = new SocketsHttpHandler
        {
            UseCookies = false,
            UseProxy = false,
            ConnectCallback = async (_, ct) =>
            {
                var sock = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try
                {
                    await sock.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), ct);
                    return new NetworkStream(sock, ownsSocket: true);
                }
                catch
                {
                    sock.Dispose();
                    throw;
                }
            },
        };
        var client = new HttpClient(handler);
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", instanceToken);
        return client;
    }

    /// <summary>
    /// 向内核 SDK 套接字发送 UTF-8 JSON POST 请求
    /// </summary>
    /// <param name="client">已绑定 SDK 套接字的 HTTP 客户端</param>
    /// <param name="relativePath">以 /sdk/v1 开头的接口路径</param>
    /// <param name="jsonBody">原始 JSON 请求体</param>
    /// <returns>HTTP 响应消息</returns>
    private static Task<HttpResponseMessage> PostJsonAsync(HttpClient client, string relativePath, string jsonBody) =>
        client.PostAsync(
            "http://localhost" + relativePath,
            new StringContent(jsonBody, Encoding.UTF8, "application/json"));
}
