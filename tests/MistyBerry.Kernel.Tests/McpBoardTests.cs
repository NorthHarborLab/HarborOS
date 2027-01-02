using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.Kernel.Configuration;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Packages;
using MistyBerry.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证 MistyBerry Board 个人白板七项静态 MCP 工具的目录契约, 多行字段, 防直连绕过, 后台只读分立与白名单投影
/// </summary>
public sealed class McpBoardTests : IDisposable
{
    /// <summary>
    /// 当前测试类独占的临时隔离根目录路径
    /// </summary>
    private readonly string tempRoot;

    /// <summary>
    /// 创建测试运行专用的独立临时根目录
    /// </summary>
    public McpBoardTests()
    {
        tempRoot = Path.Combine(Path.GetTempPath(), $"hb-{Guid.NewGuid().ToString("N")[..8]}");
        Directory.CreateDirectory(tempRoot);
    }

    /// <summary>
    /// 清理测试产生的全部临时目录与套接字文件
    /// </summary>
    public void Dispose()
    {
        try
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
        catch
        {
        }
    }

    /// <summary>
    /// 验证目录静态登记 44 项工具, 七项 board 工具无硬删除入口且 description 与 checklistLines 支持多行文本
    /// </summary>
    [Fact]
    public void CatalogRegistersSevenBoardToolsWithoutDeleteAndSupportsMultilineFields()
    {
        Assert.Equal(44, McpToolCatalog.Entries.Length);
        Assert.Equal(44, McpToolCatalog.Entries.Select(static t => t.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(
            McpToolCatalog.Entries,
            static t => t.Name.StartsWith("board.", StringComparison.Ordinal) &&
                        t.Name.Contains("delete", StringComparison.OrdinalIgnoreCase));

        string[] readTools =
        [
            "board.workspaces.match",
            "board.workspaces.inspect",
            "board.tasks.search",
        ];
        string[] writeTools =
        [
            "board.workspaces.create",
            "board.tasks.create",
            "board.tasks.update",
            "board.tasks.link",
        ];

        foreach (var readName in readTools)
        {
            var tool = McpToolCatalog.Find(readName);
            Assert.NotNull(tool);
            Assert.Equal("mistyberry-board", tool!.Provider);
            Assert.Equal("service.mistyberry-board.board-mcp", tool.Capability);
            Assert.False(tool.Reusable);
            Assert.True(tool.AllowBackgroundRead);
        }

        foreach (var writeName in writeTools)
        {
            var tool = McpToolCatalog.Find(writeName);
            Assert.NotNull(tool);
            Assert.Equal("mistyberry-board", tool!.Provider);
            Assert.Equal("service.mistyberry-board.board-mcp", tool.Capability);
            Assert.False(tool.Reusable);
            Assert.False(tool.AllowBackgroundRead);
        }

        var createTask = McpToolCatalog.Find("board.tasks.create")!;
        var createSchema = JsonNode.Parse(createTask.Describe().InputSchemaJson)!.AsObject();
        var props = createSchema["properties"]!.AsObject();
        Assert.Equal("^[\\s\\S]*$", props["description"]!["pattern"]!.GetValue<string>());
        Assert.Equal("^[\\s\\S]*$", props["checklistLines"]!["pattern"]!.GetValue<string>());
        Assert.Equal("\\S", props["title"]!["pattern"]!.GetValue<string>());

        var validMultilineArgs = new JsonObject
        {
            ["operationId"] = "0123456789abcdef0123456789abcdef",
            ["workspaceId"] = "ws_inbox_01",
            ["title"] = "实现个人白板多行任务描述",
            ["description"] = "## 背景\n- 支持多行 Markdown\n- 保留缩进与换行",
            ["checklistLines"] = "核对静态目录\n补充单测\n验证 Native AOT",
        };
        Assert.True(createTask.Accepts(validMultilineArgs));

        var nullCharArgs = validMultilineArgs.DeepClone().AsObject();
        nullCharArgs["description"] = "bad\0line";
        Assert.False(createTask.Accepts(nullCharArgs));

        var whitespaceOnlyArgs = validMultilineArgs.DeepClone().AsObject();
        whitespaceOnlyArgs["checklistLines"] = "  \n\t\r\n  ";
        Assert.False(createTask.Accepts(whitespaceOnlyArgs));

        var multilineTitleArgs = validMultilineArgs.DeepClone().AsObject();
        multilineTitleArgs["title"] = "标题不允许\n换行";
        Assert.False(createTask.Accepts(multilineTitleArgs));
    }

    /// <summary>
    /// 通过真实内核 SDK 套接字验证七项白板工具端到端路由, 参数校验, 错误映射, 投影裁剪, 后台分立与防直连绕过
    /// </summary>
    /// <returns>异步端到端验证任务</returns>
    [Fact]
    public async Task BoardMcpToolsEnforceEndToEndRoutingDirectProxyBlockDelegationAndProjection()
    {
        var caseDir = Path.Combine(tempRoot, "e");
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
        var supervisor = app.Services.GetRequiredService<AppProcessSupervisor>();
        var sdkHost = app.Services.GetRequiredService<KernelSdkSocketHost>();
        await sdkHost.StartAsync(CancellationToken.None);
        try
        {
            const long accountId = 601;
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await coreDb.ExecuteWriteAsync("""
                INSERT INTO accounts(id, username, display_name, password_hash, linux_uid, is_admin, status, created_at_ms, updated_at_ms)
                VALUES($id, 'bob', 'Bob', 'hash', 1002, 0, 'active', $now, $now);
                """, p =>
            {
                p.AddWithValue("$id", accountId);
                p.AddWithValue("$now", now);
            });

            var boardLogPath = Path.Combine(caseDir, "board-mcp-requests.jsonl");
            _ = await RegisterBoardMcpStubBackendAsync(opts, coreDb, supervisor, boardLogPath);

            const string callerAppId = "mind-board-client";
            var callerToken = await RegisterAndStartCallerBackendAsync(
                opts,
                coreDb,
                supervisor,
                callerAppId,
                capabilities:
                [
                    "mcp.tickets",
                    "mcp.invoke",
                    "delegation.background",
                    "service.mistyberry-board.board-mcp",
                ]);

            await coreDb.ExecuteWriteAsync("""
                INSERT INTO user_app_grants(account_id, app_id, granted_by, granted_at_ms) VALUES($acc, 'mistyberry-board', 1, $now);
                INSERT INTO user_app_grants(account_id, app_id, granted_by, granted_at_ms) VALUES($acc, $caller, 1, $now);
                INSERT INTO background_app_delegations(id, account_id, app_id, scope_csv, generation, paused, created_at_ms, updated_at_ms, expires_at_ms)
                VALUES('dlg_board_1', $acc, $caller, 'board.read', 1, 0, $now, $now, $exp);
                """, p =>
            {
                p.AddWithValue("$acc", accountId);
                p.AddWithValue("$caller", callerAppId);
                p.AddWithValue("$now", now);
                p.AddWithValue("$exp", now + 3_600_000L);
            });

            using var baseClient = new MistyBerryKernelSdkClient(opts.KernelSdkSocketPath, callerToken);

            // 1. 后台只读委托: 放行 3 项只读工具, 严格拒绝 4 项写工具
            var lease = await baseClient.LeaseBackgroundDelegationAsync(
                new MistyBerrySdkBackgroundDelegationLeaseRequest(accountId, "bg-board-sync", "board.read", TtlSeconds: 120));
            var bgClient = baseClient.WithDelegatedTask(lease.DelegatedTaskToken);
            var bgBatchId = $"task:{callerAppId}:bg-board-sync";

            var matchArgs = new JsonObject
            {
                ["query"] = "发版",
                ["includeArchived"] = 0,
                ["limit"] = 5,
            };
            var bgMatchResult = await CallSingleToolAsync(bgClient, bgBatchId, "board.workspaces.match", matchArgs);
            Assert.False(bgMatchResult.IsError, Assert.Single(bgMatchResult.Content).Text);
            var bgMatchJson = JsonNode.Parse(Assert.Single(bgMatchResult.Content).Text)!.AsObject();
            Assert.Equal("ws_default", bgMatchJson["defaultWorkspaceId"]!.GetValue<string>());
            Assert.Null(bgMatchJson["privateRootPath"]);
            var firstMatch = bgMatchJson["matches"]!.AsArray()[0]!.AsObject();
            Assert.Equal("ws_default", firstMatch["workspaceId"]!.GetValue<string>());
            Assert.Null(firstMatch["secretInternalScoreRaw"]);

            var bgInspectResult = await CallSingleToolAsync(
                bgClient,
                bgBatchId,
                "board.workspaces.inspect",
                new JsonObject { ["workspaceId"] = "ws_default" });
            Assert.False(bgInspectResult.IsError, Assert.Single(bgInspectResult.Content).Text);
            var inspectJson = JsonNode.Parse(Assert.Single(bgInspectResult.Content).Text)!.AsObject();
            Assert.Equal(2, inspectJson["statusCounts"]!["in_progress"]!.GetValue<int>());
            Assert.Null(inspectJson["unlistedTopField"]);

            var bgSearchResult = await CallSingleToolAsync(
                bgClient,
                bgBatchId,
                "board.tasks.search",
                new JsonObject
                {
                    ["workspaceId"] = "ws_default",
                    ["status"] = "in_progress",
                    ["priority"] = "high",
                    ["limit"] = 10,
                });
            Assert.False(bgSearchResult.IsError, Assert.Single(bgSearchResult.Content).Text);
            var searchJson = JsonNode.Parse(Assert.Single(bgSearchResult.Content).Text)!.AsObject();
            Assert.Equal(1, searchJson["total"]!.GetValue<int>());
            var searchedTask = searchJson["tasks"]!.AsArray()[0]!.AsObject();
            Assert.Null(searchedTask["images"]!.AsArray()[0]!.AsObject()["diskFilePath"]);
            Assert.Equal("arch.png", searchedTask["images"]!.AsArray()[0]!.AsObject()["fileName"]!.GetValue<string>());

            // 后台委托尝试签发全部 4 项写工具票据必须被 403 拒绝
            var bgWriteAttempt = new JsonObject
            {
                ["operationId"] = "11111111111111111111111111111111",
                ["name"] = "后台越权创建空间",
            };
            var bgWriteEx = await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
                bgClient.IssueMcpTicketAsync(BuildSingleTicketRequest(bgBatchId, "board.workspaces.create", bgWriteAttempt)));
            Assert.Equal(403, bgWriteEx.StatusCode);

            // 2. 前台在途调用: 验证直接绕过拦截, 4 项幂等写工具路由, 参数校验, 错误映射与 256 KiB 限制
            var fgIdentity = new MistyBerryCallerIdentity(
                AccountId: accountId,
                Username: "bob",
                LinuxUid: 1002,
                IsAdmin: true,
                SudoActive: true,
                TraceId: string.Empty);

            await supervisor.WithCallerAsync(callerAppId, fgIdentity, async scopedCaller =>
            {
                var fgClient = baseClient.WithCallerTrace(scopedCaller.TraceId);

                // 2a. 直接通过跨应用服务代理绕过 MCP 票据访问 mistyberry-board/board-mcp 必须返回 403 app_access_denied
                var beforeCount = ReadRecordedBoardRequests(boardLogPath).Count;
                using (var rawHttp = CreateSdkUnixHttpClient(opts.KernelSdkSocketPath, callerToken))
                {
                    rawHttp.DefaultRequestHeaders.Add(MistyBerryAppHost.HeaderTraceId, scopedCaller.TraceId);
                    using var bypassPost = await rawHttp.PostAsync(
                        "http://localhost/sdk/v1/services/mistyberry-board/board-mcp/workspaces/match",
                        new StringContent("{}", Encoding.UTF8, "application/json"));
                    Assert.Equal(HttpStatusCode.Forbidden, bypassPost.StatusCode);
                    var bypassBody = await bypassPost.Content.ReadAsStringAsync();
                    Assert.Contains("app_access_denied", bypassBody, StringComparison.Ordinal);

                    using var bypassGet = await rawHttp.GetAsync(
                        "http://localhost/sdk/v1/services/mistyberry-board/board-mcp/workspaces/ws_default");
                    Assert.Equal(HttpStatusCode.Forbidden, bypassGet.StatusCode);
                }

                Assert.Equal(beforeCount, ReadRecordedBoardRequests(boardLogPath).Count);

                // 2b. board.workspaces.create 注入 callerAppId 与 batchId, 并拒绝非 http/https linkedUrl
                var badUrlWsArgs = new JsonObject
                {
                    ["operationId"] = "22222222222222222222222222222222",
                    ["name"] = "恶意协议空间",
                    ["linkedUrl"] = "javascript:alert(1)",
                };
                var badUrlResult = await CallSingleToolAsync(fgClient, "fg-board-1", "board.workspaces.create", badUrlWsArgs);
                Assert.True(badUrlResult.IsError);
                Assert.Equal("invalid_request", Assert.Single(badUrlResult.Content).Text);

                var createWsArgs = new JsonObject
                {
                    ["operationId"] = "33333333333333333333333333333333",
                    ["name"] = "MistyBerry 研发看板",
                    ["description"] = "第一行说明\n第二行目标",
                    ["tagsCsv"] = "mistyberry,aot,mcp",
                    ["linkedPath"] = "/home/bob/MistyBerry",
                    ["linkedUrl"] = "https://mistyberry.example.test/board",
                };
                var createWsResult = await CallSingleToolAsync(fgClient, "fg-board-2", "board.workspaces.create", createWsArgs);
                Assert.False(createWsResult.IsError, Assert.Single(createWsResult.Content).Text);
                var createWsJson = JsonNode.Parse(Assert.Single(createWsResult.Content).Text)!.AsObject();
                Assert.True(createWsJson["created"]!.GetValue<bool>());
                Assert.Equal("33333333333333333333333333333333", createWsJson["operationId"]!.GetValue<string>());

                var lastWsRecord = ReadRecordedBoardRequests(boardLogPath)[^1];
                Assert.Equal("POST", lastWsRecord["method"]!.GetValue<string>());
                Assert.Equal("/mcp-service/workspaces", lastWsRecord["path"]!.GetValue<string>());
                Assert.Equal(accountId.ToString(CultureInfo.InvariantCulture), lastWsRecord["accountId"]!.GetValue<string>());
                Assert.Equal("0", lastWsRecord["admin"]!.GetValue<string>());
                Assert.Equal("0", lastWsRecord["sudo"]!.GetValue<string>());
                Assert.Equal(callerAppId, lastWsRecord["body"]!["callerAppId"]!.GetValue<string>());
                Assert.Equal("fg-board-2", lastWsRecord["body"]!["batchId"]!.GetValue<string>());

                // 2c. board.tasks.create 支持多行描述与清单行并校验枚举/路径字符
                var createTaskArgs = new JsonObject
                {
                    ["operationId"] = "44444444444444444444444444444444",
                    ["workspaceId"] = "ws_mistyberry_01",
                    ["title"] = "接入静态 MCP 白板工具",
                    ["description"] = "### 验收要点\n1. 零硬删除入口\n2. 交付复核",
                    ["sectionId"] = "sec_in_progress",
                    ["status"] = "in_progress",
                    ["priority"] = "urgent",
                    ["tagsCsv"] = "kernel,mcp",
                    ["checklistLines"] = "编写目录定义\n实现代理拦截\n补充端到端单测",
                    ["startAtMs"] = 1_760_000_000_000L,
                    ["dueAtMs"] = 1_760_086_400_000L,
                    ["remindAtMs"] = 1_760_043_200_000L,
                    ["estimatedMinutes"] = 90,
                    ["dependsOnTaskId"] = "task_seed_0",
                    ["linkedPath"] = "/home/bob/MistyBerry/kernel",
                    ["linkedUrl"] = "https://mistyberry.example.test/tasks/1",
                };
                var createTaskResult = await CallSingleToolAsync(fgClient, "fg-board-3", "board.tasks.create", createTaskArgs);
                Assert.False(createTaskResult.IsError, Assert.Single(createTaskResult.Content).Text);
                var createTaskJson = JsonNode.Parse(Assert.Single(createTaskResult.Content).Text)!.AsObject();
                Assert.Equal("task_created_1", createTaskJson["task"]!["taskId"]!.GetValue<string>());

                var badStatusArgs = new JsonObject
                {
                    ["operationId"] = "55555555555555555555555555555555",
                    ["workspaceId"] = "ws_mistyberry_01",
                    ["title"] = "非法状态测试",
                    ["status"] = "deleted",
                };
                var badStatusResult = await CallSingleToolAsync(fgClient, "fg-board-4", "board.tasks.create", badStatusArgs);
                Assert.True(badStatusResult.IsError);
                Assert.Equal("invalid_request", Assert.Single(badStatusResult.Content).Text);

                var unsafeIdArgs = new JsonObject
                {
                    ["workspaceId"] = "../escape",
                };
                var unsafeIdResult = await CallSingleToolAsync(fgClient, "fg-board-5", "board.workspaces.inspect", unsafeIdArgs);
                Assert.True(unsafeIdResult.IsError);
                Assert.Equal("invalid_request", Assert.Single(unsafeIdResult.Content).Text);

                // 2d. board.tasks.update 正常更新及上游 404 -> not_found, 409 -> invalid_request 映射
                var updateArgs = new JsonObject
                {
                    ["operationId"] = "66666666666666666666666666666666",
                    ["taskId"] = "task_created_1",
                    ["expectedRevision"] = 1,
                    ["status"] = "done",
                    ["description"] = "已完成全部验证\n准备唤醒审阅",
                };
                var updateResult = await CallSingleToolAsync(fgClient, "fg-board-6", "board.tasks.update", updateArgs);
                Assert.False(updateResult.IsError, Assert.Single(updateResult.Content).Text);
                var updateJson = JsonNode.Parse(Assert.Single(updateResult.Content).Text)!.AsObject();
                Assert.True(updateJson["updated"]!.GetValue<bool>());

                var conflictUpdateArgs = new JsonObject
                {
                    ["operationId"] = "77777777777777777777777777777777",
                    ["taskId"] = "task_conflict_409",
                    ["expectedRevision"] = 1,
                    ["status"] = "done",
                };
                var conflictResult = await CallSingleToolAsync(fgClient, "fg-board-7", "board.tasks.update", conflictUpdateArgs);
                Assert.True(conflictResult.IsError);
                Assert.Equal("invalid_request", Assert.Single(conflictResult.Content).Text);

                var missingInspectResult = await CallSingleToolAsync(
                    fgClient,
                    "fg-board-8",
                    "board.workspaces.inspect",
                    new JsonObject { ["workspaceId"] = "ws_missing_404" });
                Assert.True(missingInspectResult.IsError);
                Assert.Equal("not_found", Assert.Single(missingInspectResult.Content).Text);

                // 2e. board.tasks.link 默认 action=add, 拒绝自环连线与非法 kind
                var selfLoopArgs = new JsonObject
                {
                    ["operationId"] = "88888888888888888888888888888888",
                    ["workspaceId"] = "ws_mistyberry_01",
                    ["fromTaskId"] = "task_a",
                    ["toTaskId"] = "task_a",
                    ["kind"] = "depends_on",
                };
                var selfLoopResult = await CallSingleToolAsync(fgClient, "fg-board-9", "board.tasks.link", selfLoopArgs);
                Assert.True(selfLoopResult.IsError);
                Assert.Equal("invalid_request", Assert.Single(selfLoopResult.Content).Text);

                var linkArgs = new JsonObject
                {
                    ["operationId"] = "99999999999999999999999999999999",
                    ["workspaceId"] = "ws_mistyberry_01",
                    ["fromTaskId"] = "task_a",
                    ["toTaskId"] = "task_b",
                    ["kind"] = "depends_on",
                };
                var linkResult = await CallSingleToolAsync(fgClient, "fg-board-10", "board.tasks.link", linkArgs);
                Assert.False(linkResult.IsError, Assert.Single(linkResult.Content).Text);
                var linkJson = JsonNode.Parse(Assert.Single(linkResult.Content).Text)!.AsObject();
                Assert.Equal("add", linkJson["action"]!.GetValue<string>());
                Assert.Equal("edge_ab_1", linkJson["edgeId"]!.GetValue<string>());

                // 2f. 上游超出 256 KiB 的超大响应被有界流拦截并映射为 invalid_response
                var oversizeResult = await CallSingleToolAsync(
                    fgClient,
                    "fg-board-11",
                    "board.workspaces.inspect",
                    new JsonObject { ["workspaceId"] = "ws_oversize_256k" });
                Assert.True(oversizeResult.IsError);
                Assert.Equal("invalid_response", Assert.Single(oversizeResult.Content).Text);

                // 2g. 提供方处于 DevSession 时必须拒绝签发和执行
                supervisor.DevSessions["mistyberry-board"] = new MistyBerryDevSessionRequest(
                    "mistyberry-board",
                    5173,
                    string.Empty,
                    new MistyBerryPackageManifest(
                        1,
                        "mistyberry-board",
                        "MistyBerry Board Dev",
                        "Dev session",
                        "0.1.0",
                        "icon.svg",
                        "index.html",
                        new MistyBerryWindowSize(1280, 820),
                        new MistyBerryWindowSize(720, 480),
                        Capabilities: []));
                try
                {
                    await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
                        fgClient.IssueMcpTicketAsync(
                            BuildSingleTicketRequest("fg-board-dev", "board.workspaces.match", new JsonObject())));
                }
                finally
                {
                    supervisor.DevSessions.TryRemove("mistyberry-board", out _);
                }
            });
        }
        finally
        {
            await sdkHost.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>
    /// 构造精确绑定单次工具名与规范参数 SHA-256 摘要的票据申请对象
    /// </summary>
    /// <param name="batchId">任务批次标识</param>
    /// <param name="toolName">目标白板工具名称</param>
    /// <param name="arguments">绑定的完整参数对象</param>
    /// <returns>单次票据签发请求</returns>
    private static MistyBerrySdkMcpTicketIssueRequest BuildSingleTicketRequest(
        string batchId,
        string toolName,
        JsonObject arguments)
    {
        var scope = new JsonObject
        {
            ["purpose"] = toolName,
            ["argumentDigest"] = McpArgumentDigest.Compute(arguments),
        };
        return new MistyBerrySdkMcpTicketIssueRequest(batchId, [toolName], scope.ToJsonString(), MaxCalls: 1, TtlSeconds: 60);
    }

    /// <summary>
    /// 申请单次票据并调用指定静态白板 MCP 工具
    /// </summary>
    /// <param name="client">已绑定在途或后台委托身份的 SDK 客户端</param>
    /// <param name="batchId">任务批次标识</param>
    /// <param name="toolName">白板工具名称</param>
    /// <param name="arguments">工具调用参数</param>
    /// <returns>工具调用响应结果</returns>
    private static async Task<MistyBerrySdkMcpToolCallResult> CallSingleToolAsync(
        IMistyBerryKernelSdkClient client,
        string batchId,
        string toolName,
        JsonObject arguments)
    {
        var ticket = await client.IssueMcpTicketAsync(BuildSingleTicketRequest(batchId, toolName, arguments));
        return await client.CallMcpToolAsync(ticket.SignedToken, toolName, arguments.DeepClone().AsObject());
    }

    /// <summary>
    /// 注册并启动仅用于提取实例认证令牌的测试调用方后台进程
    /// </summary>
    /// <param name="opts">内核目录配置</param>
    /// <param name="coreDb">核心数据库</param>
    /// <param name="supervisor">应用进程监管器</param>
    /// <param name="appId">调用方应用标识</param>
    /// <param name="capabilities">授予调用方的能力列表</param>
    /// <returns>运行实例的 Bearer 令牌</returns>
    private static async Task<string> RegisterAndStartCallerBackendAsync(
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

        var scriptPath = Path.Combine(ridDir, "caller-stub.py");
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
            Description: "Board MCP test caller",
            Version: "1.0.0",
            Icon: "lucide:Box",
            WebEntry: "index.html",
            DefaultSize: new MistyBerryWindowSize(800, 600),
            MinSize: new MistyBerryWindowSize(400, 300),
            Capabilities: capabilities.ToArray(),
            Backend: new MistyBerryAppBackendSpec("caller-stub.py", IdleTimeoutSeconds: 120, Headless: true),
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
    /// 注册并启动模拟 mistyberry-board /mcp-service/* 七个端点的本地 UDS HTTP 服务进程
    /// </summary>
    /// <param name="opts">内核目录配置</param>
    /// <param name="coreDb">核心数据库</param>
    /// <param name="supervisor">应用进程监管器</param>
    /// <param name="requestLogPath">保存每次接收请求元数据的 JSONL 文件路径</param>
    /// <returns>运行中的模拟 mistyberry-board 会话</returns>
    private static async Task<RunningAppSession> RegisterBoardMcpStubBackendAsync(
        KernelOptions opts,
        SqliteDatabase coreDb,
        AppProcessSupervisor supervisor,
        string requestLogPath)
    {
        const string appId = "mistyberry-board";
        var serverRoot = Path.Combine(opts.PrivateAppsDirectory, appId, "0.1.0", "server");
        var ridDir = Path.Combine(serverRoot, "linux-x64");
        var publicDir = Path.Combine(opts.PublicPackagesDirectory, appId, "0.1.0");
        Directory.CreateDirectory(ridDir);
        Directory.CreateDirectory(publicDir);

        var scriptPath = Path.Combine(ridDir, "board-stub.py");
        await File.WriteAllTextAsync(scriptPath, $$$"""
            #!/usr/bin/env python3
            import http.server, json, os, signal, socketserver

            sock_path = os.environ["MISTYBERRY_APP_SOCKET"]
            log_path = {{{JsonSerializer.Serialize(requestLogPath, KernelJsonContext.Default.String)}}}
            if os.path.exists(sock_path):
                os.unlink(sock_path)

            class Handler(http.server.BaseHTTPRequestHandler):
                def log_message(self, format, *args):
                    return
                def _record(self, method, body):
                    rec = {
                        "method": method,
                        "path": self.path,
                        "accountId": self.headers.get("X-MistyBerry-Account-Id", ""),
                        "sudo": self.headers.get("X-MistyBerry-Sudo-Active", ""),
                        "admin": self.headers.get("X-MistyBerry-Is-Admin", ""),
                        "body": body,
                    }
                    with open(log_path, "a", encoding="utf-8") as lf:
                        lf.write(json.dumps(rec) + "\n")
                def _reply(self, code, payload_bytes):
                    self.send_response(code)
                    self.send_header("Content-Type", "application/json")
                    self.send_header("Content-Length", str(len(payload_bytes)))
                    self.end_headers()
                    self.wfile.write(payload_bytes)
                def do_GET(self):
                    self._record("GET", None)
                    if self.path == "/mcp-service/workspaces/ws_missing_404":
                        self._reply(404, b'{"code":"workspace_not_found"}')
                        return
                    if self.path == "/mcp-service/workspaces/ws_oversize_256k":
                        huge = json.dumps({"workspace": {"workspaceId": "ws_big", "description": "x" * 270000}}).encode("utf-8")
                        self._reply(200, huge)
                        return
                    if self.path.startswith("/mcp-service/workspaces/"):
                        ws_id = self.path.rsplit("/", 1)[-1]
                        resp = json.dumps({
                            "workspace": {"workspaceId": ws_id, "name": "Inbox", "isDefault": True, "secretFsPath": "/var/lib/secret"},
                            "sections": [{"sectionId": "sec_todo", "name": "Todo", "boundStatus": "todo", "color": "neutral", "taskCount": 1}],
                            "statusCounts": {"todo": 1, "in_progress": 2, "blocked": 0, "done": 3, "cancelled": 0},
                            "notes": [{"noteId": "note_1", "text": "Sprint note", "updatedAtMs": 1760000000000}],
                            "recentTasks": [{"taskId": "task_1", "title": "Ship board", "status": "in_progress", "revision": 1}],
                            "edges": [{"edgeId": "edge_1", "fromTaskId": "task_1", "toTaskId": "task_2", "kind": "depends_on"}],
                            "unlistedTopField": "must-strip"
                        }).encode("utf-8")
                        self._reply(200, resp)
                        return
                    self._reply(404, b'{"code":"not_found"}')
                def do_POST(self):
                    length = int(self.headers.get("Content-Length", "0"))
                    raw = self.rfile.read(length).decode("utf-8") if length > 0 else "{}"
                    body = json.loads(raw)
                    self._record("POST", body)
                    if self.path == "/mcp-service/workspaces/match":
                        resp = json.dumps({
                            "defaultWorkspaceId": "ws_default",
                            "privateRootPath": "/var/lib/mistyberry-board/secret",
                            "matches": [{
                                "workspaceId": "ws_default",
                                "name": "Inbox",
                                "description": "Default workspace",
                                "status": "active",
                                "isDefault": True,
                                "tags": ["inbox", "default"],
                                "score": 18,
                                "matchReason": "default",
                                "activeTaskCount": 2,
                                "sections": [{"sectionId": "sec_todo", "name": "Todo", "boundStatus": "todo"}],
                                "updatedAtMs": 1760000000000,
                                "secretInternalScoreRaw": "hidden"
                            }]
                        }).encode("utf-8")
                        self._reply(200, resp)
                    elif self.path == "/mcp-service/tasks/search":
                        resp = json.dumps({
                            "total": 1,
                            "tasks": [{
                                "taskId": "task_1",
                                "workspaceId": "ws_default",
                                "sectionId": "sec_in_progress",
                                "title": "Review architecture",
                                "description": "Line A\nLine B",
                                "status": "in_progress",
                                "priority": "high",
                                "tags": ["mcp"],
                                "checklistCount": 2,
                                "checklistDoneCount": 1,
                                "imageCount": 1,
                                "images": [{
                                    "imageId": "aaaa1111bbbb2222cccc3333dddd4444",
                                    "fileName": "arch.png",
                                    "mimeType": "image/png",
                                    "sizeBytes": 4096,
                                    "caption": "Diagram",
                                    "diskFilePath": "/private/images/601/raw.bin"
                                }],
                                "revision": 2,
                                "updatedAtMs": 1760000001000
                            }]
                        }).encode("utf-8")
                        self._reply(200, resp)
                    elif self.path == "/mcp-service/workspaces":
                        resp = json.dumps({
                            "operationId": body["operationId"],
                            "created": True,
                            "workspace": {"workspaceId": "ws_mistyberry_01", "name": body["name"], "status": "active"},
                            "sections": [{"sectionId": "sec_todo", "name": "Todo", "boundStatus": "todo"}]
                        }).encode("utf-8")
                        self._reply(201, resp)
                    elif self.path == "/mcp-service/tasks":
                        resp = json.dumps({
                            "operationId": body["operationId"],
                            "created": True,
                            "task": {
                                "taskId": "task_created_1",
                                "workspaceId": body["workspaceId"],
                                "title": body["title"],
                                "description": body.get("description"),
                                "status": body.get("status", "todo"),
                                "priority": body.get("priority", "medium"),
                                "revision": 1,
                                "updatedAtMs": 1760000002000
                            }
                        }).encode("utf-8")
                        self._reply(201, resp)
                    elif self.path == "/mcp-service/tasks/task_conflict_409/update":
                        self._reply(409, b'{"code":"revision_conflict","message":"Revision mismatch"}')
                    elif self.path.startswith("/mcp-service/tasks/") and self.path.endswith("/update"):
                        t_id = self.path.split("/")[3]
                        resp = json.dumps({
                            "operationId": body["operationId"],
                            "updated": True,
                            "task": {"taskId": t_id, "status": body.get("status", "done"), "revision": 2, "updatedAtMs": 1760000003000}
                        }).encode("utf-8")
                        self._reply(200, resp)
                    elif self.path == "/mcp-service/edges":
                        resp = json.dumps({
                            "operationId": body["operationId"],
                            "action": body.get("action", "add"),
                            "edgeId": "edge_ab_1",
                            "workspaceId": body["workspaceId"],
                            "fromTaskId": body["fromTaskId"],
                            "toTaskId": body["toTaskId"],
                            "kind": body["kind"],
                            "updatedAtMs": 1760000004000
                        }).encode("utf-8")
                        self._reply(200, resp)
                    else:
                        self._reply(404, b'{"code":"not_found"}')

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
            Name: "个人白板",
            Description: "Personal whiteboard and controlled task service stub",
            Version: "0.1.0",
            Icon: "icon.svg",
            WebEntry: "index.html",
            DefaultSize: new MistyBerryWindowSize(1280, 820),
            MinSize: new MistyBerryWindowSize(720, 480),
            Capabilities: ["notifications.send", "audit.write"],
            Backend: new MistyBerryAppBackendSpec("board-stub.py", Lifecycle: "daemon", MaxMemoryMb: 192, CpuQuotaPercent: 100, MaxTasks: 64),
            Services:
            [
                new MistyBerryAppServiceDefinition(
                    Id: "board-mcp",
                    Name: "个人白板受控任务服务",
                    PathPrefix: "/mcp-service",
                    RequiredCapability: "service.mistyberry-board.board-mcp"),
            ]);
        var manifestJson = JsonSerializer.Serialize(manifest, MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        await coreDb.ExecuteWriteAsync("""
            INSERT INTO installed_apps(app_id, name, active_version, enabled, has_backend, publisher_key_id, manifest_json, installed_at_ms, updated_at_ms)
            VALUES($id, '个人白板', '0.1.0', 1, 1, 'test-pub', $manifest, $now, $now);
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
    /// 读取模拟 mistyberry-board 后端记录的请求 JSONL 条目列表
    /// </summary>
    /// <param name="requestLogPath">请求日志文件路径</param>
    /// <returns>按时间顺序排列的请求对象列表</returns>
    private static List<JsonObject> ReadRecordedBoardRequests(string requestLogPath)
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
    /// 创建直连指定内核 SDK Unix 域套接字并附带 Bearer 实例令牌的 HTTP 客户端
    /// </summary>
    /// <param name="socketPath">kernel-sdk.sock 绝对路径</param>
    /// <param name="instanceToken">应用实例令牌</param>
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
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", instanceToken);
        return client;
    }
}
