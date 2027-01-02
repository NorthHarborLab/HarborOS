using System.Net;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.AppSdk.Testing;
using MistyBerry.Board.Server;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace MistyBerry.Board.Tests;

/// <summary>
/// 验证桌面小组件汇总, 实时 SSE 事件流, 受控静态 MCP 服务端点幂等性与常驻提醒轮询
/// </summary>
public sealed partial class BoardServerTests
{
    /// <summary>
    /// 验证小组件汇总端点精确统计各状态与逾期任务数量并按逾期和优先级排序焦点任务
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task WidgetSummaryAggregatesCountsOverdueAndPrioritizedFocusTasks()
    {
        var wsId = (await SendJsonAsync(HttpMethod.Get, "/workspaces"))["defaultWorkspaceId"]!.ToString();
        var pastMs = _now.AddHours(-2).ToUnixTimeMilliseconds();
        var futureMs = _now.AddHours(6).ToUnixTimeMilliseconds();

        await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/tasks",
            new JsonObject
            {
                ["title"] = "Low Future Todo",
                ["status"] = "todo",
                ["priority"] = "low",
                ["dueAtMs"] = futureMs,
            },
            expectedStatus: 201);
        await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/tasks",
            new JsonObject
            {
                ["title"] = "Urgent Overdue InProgress",
                ["status"] = "in_progress",
                ["priority"] = "urgent",
                ["dueAtMs"] = pastMs,
            },
            expectedStatus: 201);
        await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/tasks",
            new JsonObject
            {
                ["title"] = "Completed Past Task",
                ["status"] = "done",
                ["dueAtMs"] = pastMs,
            },
            expectedStatus: 201);

        var widget = await SendJsonAsync(HttpMethod.Get, "/widget/summary");
        Assert.Equal(1, widget["activeWorkspaceCount"]!.GetValue<int>());
        Assert.Equal(1, widget["todoCount"]!.GetValue<int>());
        Assert.Equal(1, widget["inProgressCount"]!.GetValue<int>());
        Assert.Equal(1, widget["doneCount"]!.GetValue<int>());
        Assert.Equal(1, widget["overdueCount"]!.GetValue<int>());

        var focus = widget["focusTasks"]!.AsArray();
        Assert.Equal(2, focus.Count);
        Assert.Equal("Urgent Overdue InProgress", focus[0]!["title"]!.ToString());
    }

    /// <summary>
    /// 验证 SSE 事件流实时推送同账号白板变更, 隔离其他账号事件并在收到关机钩子时平滑关闭
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task SseEventStreamPushesLiveBoardUpdatedFramesIsolatedByAccountAndShutdownHookStopsStream()
    {
        var aliceWsId = (await SendJsonAsync(HttpMethod.Get, "/workspaces", caller: Alice))["defaultWorkspaceId"]!.ToString();
        var bobWsId = (await SendJsonAsync(HttpMethod.Get, "/workspaces", caller: Bob))["defaultWorkspaceId"]!.ToString();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var sseReq = MistyBerryTestCallerHeaders.ApplyCallerHeaders(
            new HttpRequestMessage(HttpMethod.Get, $"/events/stream?workspaceId={aliceWsId}"),
            Alice);
        using var sseResp = await _http.SendAsync(sseReq, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        Assert.Equal(HttpStatusCode.OK, sseResp.StatusCode);
        Assert.Equal("text/event-stream", sseResp.Content.Headers.ContentType?.MediaType);

        await using var stream = await sseResp.Content.ReadAsStreamAsync(cts.Token);
        using var reader = new StreamReader(stream);

        var connectedLine = await reader.ReadLineAsync(cts.Token);
        Assert.Equal(": connected", connectedLine);
        _ = await reader.ReadLineAsync(cts.Token);

        await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{bobWsId}/tasks",
            new JsonObject { ["title"] = "Bob Task Must Not Leak" },
            expectedStatus: 201,
            caller: Bob);

        var aliceCreated = await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{aliceWsId}/tasks",
            new JsonObject { ["title"] = "Alice Live SSE Task" },
            expectedStatus: 201,
            caller: Alice);
        var aliceTaskId = aliceCreated["task"]!["id"]!.ToString();

        var eventLine = await reader.ReadLineAsync(cts.Token);
        var dataLine = await reader.ReadLineAsync(cts.Token);
        Assert.Equal("event: board-updated", eventLine);
        Assert.NotNull(dataLine);
        Assert.StartsWith("data: ", dataLine, StringComparison.Ordinal);

        var evtPayload = JsonNode.Parse(dataLine!["data: ".Length..])!.AsObject();
        Assert.Equal(aliceWsId, evtPayload["workspaceId"]!.ToString());
        Assert.Equal("task", evtPayload["entityKind"]!.ToString());
        Assert.Equal(aliceTaskId, evtPayload["entityId"]!.ToString());

        using var shutdownResp = await _http.PostAsync("/_mistyberry/hooks/shutdown", content: null, cts.Token);
        Assert.Equal(HttpStatusCode.NoContent, shutdownResp.StatusCode);
    }

    /// <summary>
    /// 验证 MCP 工作空间匹配支持空账号自动种子收件箱, 多维度关键词评分以及整数 0 与 1 归档开关
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task McpWorkspacesMatchAutoSeedsScoresKeywordsAndSupportsIntegerIncludeArchivedFlag()
    {
        var initialMatch = await SendJsonAsync(
            HttpMethod.Post,
            "/mcp-service/workspaces/match",
            new JsonObject(),
            delegatedToken: "bg-read-lease-1");
        var defaultWsId = initialMatch["defaultWorkspaceId"]!.ToString();
        Assert.Single(initialMatch["matches"]!.AsArray());

        var rustWs = await SendJsonAsync(
            HttpMethod.Post,
            "/workspaces",
            new JsonObject
            {
                ["name"] = "Rust WebGPU Engine",
                ["description"] = "Shader compiler and render graph tasks",
                ["tags"] = new JsonArray("rust", "graphics", "wgpu"),
                ["linkedPath"] = "/home/alice/projects/wgpu-engine",
            },
            expectedStatus: 201);
        var rustWsId = rustWs["workspace"]!["id"]!.ToString();

        var matched = await SendJsonAsync(
            HttpMethod.Post,
            "/mcp-service/workspaces/match",
            new JsonObject
            {
                ["query"] = "rust shader",
                ["includeArchived"] = 0,
                ["limit"] = 5,
            });
        var top = matched["matches"]![0]!.AsObject();
        Assert.Equal(rustWsId, top["workspaceId"]!.ToString());
        Assert.True(top["score"]!.GetValue<int>() >= 15);
        Assert.Equal(4, top["sections"]!.AsArray().Count);

        await SendJsonAsync(
            HttpMethod.Put,
            $"/workspaces/{rustWsId}",
            new JsonObject { ["expectedRevision"] = 1, ["status"] = "archived" });

        var excludedArchived = await SendJsonAsync(
            HttpMethod.Post,
            "/mcp-service/workspaces/match",
            new JsonObject { ["query"] = "rust", ["includeArchived"] = 0 });
        Assert.DoesNotContain(excludedArchived["matches"]!.AsArray(), m => m!["workspaceId"]!.ToString() == rustWsId);
        Assert.Equal(defaultWsId, excludedArchived["matches"]![0]!["workspaceId"]!.ToString());

        var includedArchived = await SendJsonAsync(
            HttpMethod.Post,
            "/mcp-service/workspaces/match",
            new JsonObject { ["query"] = "rust", ["includeArchived"] = 1 });
        Assert.Equal(rustWsId, includedArchived["matches"]![0]!["workspaceId"]!.ToString());
    }

    /// <summary>
    /// 验证 MCP 工作空间检视与任务检索返回状态分布计数, 图片时间元数据摘要且拦截后台委托写操作
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task McpWorkspaceInspectAndTasksSearchReturnProjectedCountsImagesAndTimeMetadata()
    {
        var wsId = (await SendJsonAsync(HttpMethod.Get, "/workspaces"))["defaultWorkspaceId"]!.ToString();
        var startMs = _now.AddHours(1).ToUnixTimeMilliseconds();
        var dueMs = _now.AddHours(5).ToUnixTimeMilliseconds();

        var created = await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/tasks",
            new JsonObject
            {
                ["title"] = "Prepare Release Notes",
                ["description"] = "Include Native AOT benchmark numbers",
                ["status"] = "in_progress",
                ["priority"] = "high",
                ["tags"] = new JsonArray("release", "docs"),
                ["startAtMs"] = startMs,
                ["dueAtMs"] = dueMs,
                ["estimatedMinutes"] = 45,
            },
            expectedStatus: 201);
        var taskId = created["task"]!["id"]!.ToString();

        using var upReq = MistyBerryTestCallerHeaders.ApplyCallerHeaders(
            new HttpRequestMessage(HttpMethod.Post, $"/tasks/{taskId}/images?fileName=chart.png&caption=Perf"),
            Alice);
        upReq.Content = new ByteArrayContent(BuildMinimalPngBytes());
        using var upResp = await _http.SendAsync(upReq);
        Assert.Equal(HttpStatusCode.Created, upResp.StatusCode);

        var inspect = await SendJsonAsync(
            HttpMethod.Get,
            $"/mcp-service/workspaces/{wsId}",
            delegatedToken: "bg-read-lease-2");
        Assert.Equal(1, inspect["statusCounts"]!["in_progress"]!.GetValue<int>());
        Assert.Single(inspect["recentTasks"]!.AsArray());

        var search = await SendJsonAsync(
            HttpMethod.Post,
            "/mcp-service/tasks/search",
            new JsonObject
            {
                ["workspaceId"] = wsId,
                ["query"] = "benchmark",
                ["status"] = "in_progress",
                ["priority"] = "high",
            },
            delegatedToken: "bg-read-lease-2");
        Assert.Equal(1, search["total"]!.GetValue<int>());
        var found = search["tasks"]![0]!.AsObject();
        Assert.Equal(taskId, found["taskId"]!.ToString());
        Assert.Equal(1, found["imageCount"]!.GetValue<int>());
        Assert.Equal("image/png", found["images"]![0]!["mimeType"]!.ToString());
        Assert.Equal(45, found["estimatedMinutes"]!.GetValue<int>());

        var blockedDelegatedWrite = await SendJsonAsync(
            HttpMethod.Post,
            "/mcp-service/tasks",
            new JsonObject
            {
                ["operationId"] = "0123456789abcdef0123456789abcdef",
                ["callerAppId"] = "mistyberry-mind",
                ["workspaceId"] = wsId,
                ["title"] = "Forbidden Background Write",
            },
            expectedStatus: 403,
            delegatedToken: "bg-read-lease-2");
        Assert.Equal("access_denied", blockedDelegatedWrite["code"]!.ToString());
    }

    /// <summary>
    /// 验证 MCP 创建工作空间与任务支持 (accountId, operationId) 幂等重放, Markdown 检查项解析及参数冲突拦截
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task McpCreateWorkspaceAndCreateTaskAreIdempotentAndDetectConflictingOperationIdReuse()
    {
        const string wsOpId = "11111111111111111111111111111111";
        var wsBody = new JsonObject
        {
            ["operationId"] = wsOpId,
            ["callerAppId"] = "mistyberry-mind",
            ["batchId"] = "batch-1",
            ["name"] = "AI Research Board",
            ["description"] = "Papers and evaluations",
            ["tagsCsv"] = "ai, eval, benchmark",
        };

        var wsFirst = await SendJsonAsync(HttpMethod.Post, "/mcp-service/workspaces", wsBody, expectedStatus: 201);
        Assert.True(wsFirst["created"]!.GetValue<bool>());
        Assert.Equal("mcp:mistyberry-mind", wsFirst["workspace"]!["createdBy"]!.ToString());
        Assert.Equal(4, wsFirst["sections"]!.AsArray().Count);
        var wsId = wsFirst["workspace"]!["id"]!.ToString();

        var wsReplay = await SendJsonAsync(HttpMethod.Post, "/mcp-service/workspaces", wsBody, expectedStatus: 200);
        Assert.False(wsReplay["created"]!.GetValue<bool>());
        Assert.Equal(wsId, wsReplay["workspace"]!["id"]!.ToString());

        var prereq = await SendJsonAsync(
            HttpMethod.Post,
            "/mcp-service/tasks",
            new JsonObject
            {
                ["operationId"] = "22222222222222222222222222222222",
                ["callerAppId"] = "mistyberry-mind",
                ["workspaceId"] = wsId,
                ["title"] = "Collect Dataset",
                ["status"] = "done",
            },
            expectedStatus: 201);
        var prereqId = prereq["task"]!["taskId"]!.ToString();

        const string taskOpId = "33333333333333333333333333333333";
        var taskBody = new JsonObject
        {
            ["operationId"] = taskOpId,
            ["callerAppId"] = "mistyberry-mind",
            ["workspaceId"] = wsId,
            ["title"] = "Run Evaluation Suite",
            ["description"] = "Line 1\nLine 2",
            ["status"] = "in_progress",
            ["priority"] = "urgent",
            ["tagsCsv"] = "gpu,eval",
            ["checklistLines"] = "- [x] Download weights\n- [ ] Run harness",
            ["dependsOnTaskId"] = prereqId,
        };

        var taskFirst = await SendJsonAsync(HttpMethod.Post, "/mcp-service/tasks", taskBody, expectedStatus: 201);
        Assert.True(taskFirst["created"]!.GetValue<bool>());
        Assert.Equal("mcp:mistyberry-mind", taskFirst["task"]!["createdBy"]!.ToString());
        Assert.Equal(2, taskFirst["task"]!["checklistCount"]!.GetValue<int>());
        Assert.Equal(1, taskFirst["task"]!["checklistDoneCount"]!.GetValue<int>());

        var taskReplay = await SendJsonAsync(HttpMethod.Post, "/mcp-service/tasks", taskBody, expectedStatus: 200);
        Assert.False(taskReplay["created"]!.GetValue<bool>());
        Assert.Equal(taskFirst["task"]!["taskId"]!.ToString(), taskReplay["task"]!["taskId"]!.ToString());

        var conflictingBody = new JsonObject
        {
            ["operationId"] = taskOpId,
            ["callerAppId"] = "mistyberry-mind",
            ["workspaceId"] = wsId,
            ["title"] = "Mutated Title With Same OperationId",
        };
        var conflict = await SendJsonAsync(HttpMethod.Post, "/mcp-service/tasks", conflictingBody, expectedStatus: 409);
        Assert.Equal("operation_conflict", conflict["code"]!.ToString());

        var snap = await SendJsonAsync(HttpMethod.Get, $"/workspaces/{wsId}");
        Assert.Equal(2, snap["tasks"]!.AsArray().Count);
        Assert.Single(snap["edges"]!.AsArray());
    }

    /// <summary>
    /// 验证 MCP 更新任务自动同步状态泳道并允许同一 operationId 安全重放而拦截新 operationId 的过期版本号
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task McpUpdateTaskSyncsSwimlaneStatusAndReplaysIdempotentlyAcrossExpectedRevision()
    {
        var wsId = (await SendJsonAsync(HttpMethod.Get, "/workspaces"))["defaultWorkspaceId"]!.ToString();
        var snap = await SendJsonAsync(HttpMethod.Get, $"/workspaces/{wsId}");
        var doneSecId = snap["sections"]!.AsArray()
            .First(static s => s!["boundStatus"]?.ToString() == "done")!["id"]!.ToString();

        var created = await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/tasks",
            new JsonObject { ["title"] = "MCP Update Target" },
            expectedStatus: 201);
        var taskId = created["task"]!["id"]!.ToString();

        var updateBody = new JsonObject
        {
            ["operationId"] = "44444444444444444444444444444444",
            ["callerAppId"] = "mistyberry-mind",
            ["expectedRevision"] = 1,
            ["status"] = "done",
            ["title"] = "MCP Completed Task",
        };

        var first = await SendJsonAsync(HttpMethod.Post, $"/mcp-service/tasks/{taskId}/update", updateBody);
        Assert.True(first["updated"]!.GetValue<bool>());
        Assert.Equal("done", first["task"]!["status"]!.ToString());
        Assert.Equal(doneSecId, first["task"]!["sectionId"]!.ToString());
        Assert.Equal("mcp:mistyberry-mind", first["task"]!["updatedBy"]!.ToString());
        Assert.NotNull(first["task"]!["completedAtMs"]);
        Assert.Equal(2, first["task"]!["revision"]!.GetValue<long>());

        var replay = await SendJsonAsync(HttpMethod.Post, $"/mcp-service/tasks/{taskId}/update", updateBody);
        Assert.Equal(2, replay["task"]!["revision"]!.GetValue<long>());

        var staleNewOp = await SendJsonAsync(
            HttpMethod.Post,
            $"/mcp-service/tasks/{taskId}/update",
            new JsonObject
            {
                ["operationId"] = "55555555555555555555555555555555",
                ["callerAppId"] = "mistyberry-mind",
                ["expectedRevision"] = 1,
                ["title"] = "Stale MCP Update",
            },
            expectedStatus: 409);
        Assert.Equal("revision_conflict", staleNewOp["code"]!.ToString());
    }

    /// <summary>
    /// 验证 MCP 连线变更端点幂等添加与移除连线并阻断循环依赖
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task McpEdgesEndpointIdempotentlyAddsRemovesAndBlocksDependsOnCycles()
    {
        var wsId = (await SendJsonAsync(HttpMethod.Get, "/workspaces"))["defaultWorkspaceId"]!.ToString();
        var t1 = (await SendJsonAsync(HttpMethod.Post, $"/workspaces/{wsId}/tasks", new JsonObject { ["title"] = "Step 1" }, 201))["task"]!["id"]!.ToString();
        var t2 = (await SendJsonAsync(HttpMethod.Post, $"/workspaces/{wsId}/tasks", new JsonObject { ["title"] = "Step 2" }, 201))["task"]!["id"]!.ToString();

        var addBody = new JsonObject
        {
            ["operationId"] = "66666666666666666666666666666666",
            ["callerAppId"] = "mistyberry-mind",
            ["workspaceId"] = wsId,
            ["fromTaskId"] = t1,
            ["toTaskId"] = t2,
            ["kind"] = "depends_on",
        };
        var added = await SendJsonAsync(HttpMethod.Post, "/mcp-service/edges", addBody);
        Assert.Equal("add", added["action"]!.ToString());
        var edgeId = added["edgeId"]!.ToString();
        Assert.NotEmpty(edgeId);

        var replayAdd = await SendJsonAsync(HttpMethod.Post, "/mcp-service/edges", addBody);
        Assert.Equal(edgeId, replayAdd["edgeId"]!.ToString());

        var cycleAttempt = await SendJsonAsync(
            HttpMethod.Post,
            "/mcp-service/edges",
            new JsonObject
            {
                ["operationId"] = "77777777777777777777777777777777",
                ["callerAppId"] = "mistyberry-mind",
                ["workspaceId"] = wsId,
                ["fromTaskId"] = t2,
                ["toTaskId"] = t1,
                ["kind"] = "depends_on",
                ["action"] = "add",
            },
            expectedStatus: 400);
        Assert.Equal("edge_cycle_detected", cycleAttempt["code"]!.ToString());

        var removed = await SendJsonAsync(
            HttpMethod.Post,
            "/mcp-service/edges",
            new JsonObject
            {
                ["operationId"] = "88888888888888888888888888888888",
                ["callerAppId"] = "mistyberry-mind",
                ["workspaceId"] = wsId,
                ["fromTaskId"] = t1,
                ["toTaskId"] = t2,
                ["kind"] = "depends_on",
                ["action"] = "remove",
            });
        Assert.Equal("remove", removed["action"]!.ToString());
        Assert.Equal(edgeId, removed["edgeId"]!.ToString());
    }

    /// <summary>
    /// 验证常驻提醒派发器到期只触发一次桌面通知, 重设未来提醒时间可再次触发且容忍通知未授权异常
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task DaemonReminderSweepFiresDueRemindersOnceResetsOnFutureRescheduleAndSurvivesSdkFailure()
    {
        var wsId = (await SendJsonAsync(HttpMethod.Get, "/workspaces"))["defaultWorkspaceId"]!.ToString();
        var remindAt1 = _now.AddMinutes(10).ToUnixTimeMilliseconds();

        var created = await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/tasks",
            new JsonObject
            {
                ["title"] = "Standup Review",
                ["priority"] = "urgent",
                ["remindAtMs"] = remindAt1,
            },
            expectedStatus: 201);
        var taskId = created["task"]!["id"]!.ToString();

        var dispatcher = _app.Services.GetRequiredService<BoardReminderDispatcher>();
        Assert.Equal(0, await dispatcher.ExecuteSweepOnceAsync());
        Assert.Empty(_sdk.SentNotifications);

        _now = _now.AddMinutes(11);
        Assert.Equal(1, await dispatcher.ExecuteSweepOnceAsync());
        var sent = Assert.Single(_sdk.SentNotifications);
        Assert.Contains("Standup Review", sent.Title, StringComparison.Ordinal);
        Assert.Equal("warning", sent.Severity);

        // 重复扫描不会二次轰炸同一已触发提醒
        Assert.Equal(0, await dispatcher.ExecuteSweepOnceAsync());
        Assert.Single(_sdk.SentNotifications);

        var snapAfterFire = await SendJsonAsync(HttpMethod.Get, $"/workspaces/{wsId}");
        var firedTask = snapAfterFire["tasks"]![0]!.AsObject();
        Assert.NotNull(firedTask["reminderFiredAtMs"]);
        var currentRev = firedTask["revision"]!.GetValue<long>();

        // 更新提醒时间至未来应重置 reminderFiredAtMs 为空并在再次到期后重新通知
        var remindAt2 = _now.AddMinutes(30).ToUnixTimeMilliseconds();
        var rescheduled = await SendJsonAsync(
            HttpMethod.Put,
            $"/tasks/{taskId}",
            new JsonObject
            {
                ["expectedRevision"] = currentRev,
                ["updateRemindAt"] = true,
                ["remindAtMs"] = remindAt2,
            });
        Assert.Null(rescheduled["task"]!["reminderFiredAtMs"]);

        _now = _now.AddMinutes(31);
        Assert.Equal(1, await dispatcher.ExecuteSweepOnceAsync());
        Assert.Equal(2, _sdk.SentNotifications.Count);
    }

    /// <summary>
    /// 验证已完成或已取消的任务不会触发提醒且内核 SDK 抛出能力未授权异常时派发器保持容错不崩溃
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task DoneAndCancelledTasksNeverFireRemindersAndSdkErrorsAreAbsorbedGracefully()
    {
        var wsId = (await SendJsonAsync(HttpMethod.Get, "/workspaces"))["defaultWorkspaceId"]!.ToString();
        var dueRemind = _now.AddMinutes(5).ToUnixTimeMilliseconds();

        await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/tasks",
            new JsonObject { ["title"] = "Already Done", ["status"] = "done", ["remindAtMs"] = dueRemind },
            expectedStatus: 201);
        await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/tasks",
            new JsonObject { ["title"] = "Already Cancelled", ["status"] = "cancelled", ["remindAtMs"] = dueRemind },
            expectedStatus: 201);
        await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/tasks",
            new JsonObject { ["title"] = "Active Offline Reminder", ["status"] = "todo", ["remindAtMs"] = dueRemind },
            expectedStatus: 201);

        _now = _now.AddMinutes(6);
        var logger = _app.Services.GetRequiredService<ILogger<BoardReminderDispatcher>>();
        var store = _app.Services.GetRequiredService<BoardStore>();
        var failingDispatcher = new BoardReminderDispatcher(store, new ThrowingNotificationSdkClient(), logger);

        var count = await failingDispatcher.ExecuteSweepOnceAsync();
        Assert.Equal(1, count);
    }

    /// <summary>
    /// 验证结构化错误响应按 Accept-Language 请求头返回对应中英文提示并保持稳定错误码
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task BilingualErrorLocalizationFollowsAcceptLanguageHeader()
    {
        var zhNotFound = await SendJsonAsync(
            HttpMethod.Get,
            "/workspaces/ws_missing",
            expectedStatus: 404,
            acceptLanguage: "zh-CN");
        var enNotFound = await SendJsonAsync(
            HttpMethod.Get,
            "/workspaces/ws_missing",
            expectedStatus: 404,
            acceptLanguage: "en-US,zh-CN;q=0.3");

        Assert.Equal("workspace_not_found", zhNotFound["code"]!.ToString());
        Assert.Equal("workspace_not_found", enNotFound["code"]!.ToString());
        Assert.NotEqual(zhNotFound["message"]!.ToString(), enNotFound["message"]!.ToString());
        Assert.Contains("Workspace", enNotFound["message"]!.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// 验证画布泳道支持修改标题, 绑定或解绑任务状态, 颜色, 尺寸与排序顺序
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task SectionUpdateAndResizePersistsBoundStatusAndSortOrder()
    {
        var wsId = (await SendJsonAsync(HttpMethod.Get, "/workspaces"))["defaultWorkspaceId"]!.ToString();
        var created = await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/sections",
            new JsonObject { ["name"] = "Archive Lane", ["boundStatus"] = "cancelled", ["width"] = 340, ["height"] = 480 },
            expectedStatus: 201);
        var secId = created["section"]!["id"]!.ToString();
        Assert.Equal("cancelled", created["section"]!["boundStatus"]!.ToString());

        var unbound = await SendJsonAsync(
            HttpMethod.Put,
            $"/sections/{secId}",
            new JsonObject
            {
                ["name"] = "Freeform Frame",
                ["updateBoundStatus"] = true,
                ["boundStatus"] = null,
                ["width"] = 420,
                ["height"] = 600,
                ["sortOrder"] = 10,
            });
        Assert.Equal("Freeform Frame", unbound["section"]!["name"]!.ToString());
        Assert.Null(unbound["section"]!["boundStatus"]);
        Assert.Equal(420d, unbound["section"]!["width"]!.GetValue<double>());
        Assert.Equal(600d, unbound["section"]!["height"]!.GetValue<double>());
        Assert.Equal(10, unbound["section"]!["sortOrder"]!.GetValue<int>());
    }

    /// <summary>
    /// 验证在无状态泳道的自由工作空间中自动排布引擎为多张未指定坐标的任务分配互不重叠的网格坐标
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task OpenCanvasGridAutoLayoutPlacesTasksWithoutOverlapWhenNoMatchingSwimlaneExists()
    {
        var ws = await SendJsonAsync(
            HttpMethod.Post,
            "/workspaces",
            new JsonObject { ["name"] = "Freeform Canvas", ["createDefaultSwimlanes"] = false },
            expectedStatus: 201);
        var wsId = ws["workspace"]!["id"]!.ToString();

        var rects = new List<(double X, double Y, double W, double H)>();
        for (var i = 0; i < 5; i++)
        {
            var res = await SendJsonAsync(
                HttpMethod.Post,
                $"/workspaces/{wsId}/tasks",
                new JsonObject { ["title"] = $"Canvas Card {i}" },
                expectedStatus: 201);
            var task = res["task"]!.AsObject();
            rects.Add((
                task["x"]!.GetValue<double>(),
                task["y"]!.GetValue<double>(),
                task["width"]!.GetValue<double>(),
                task["height"]!.GetValue<double>()));
        }

        for (var i = 0; i < rects.Count; i++)
        {
            for (var j = i + 1; j < rects.Count; j++)
            {
                var a = rects[i];
                var b = rects[j];
                var overlaps = a.X < b.X + b.W && a.X + a.W > b.X && a.Y < b.Y + b.H && a.Y + a.H > b.Y;
                Assert.False(overlaps, $"Cards {i} and {j} overlapped on open canvas");
            }
        }
    }

    /// <summary>
    /// 验证任务时间元数据与关联上下文支持创建, 拦截非法非 HTTP 链接以及通过显式标志清空为 null
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task TaskTimeAndLinkedContextFieldsCanBeSetValidatedAndExplicitlyCleared()
    {
        var wsId = (await SendJsonAsync(HttpMethod.Get, "/workspaces"))["defaultWorkspaceId"]!.ToString();

        var badUrl = await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/tasks",
            new JsonObject { ["title"] = "Bad Link", ["linkedUrl"] = "javascript:alert(1)" },
            expectedStatus: 400);
        Assert.Equal("invalid_linked_url", badUrl["code"]!.ToString());

        var startMs = _now.AddHours(1).ToUnixTimeMilliseconds();
        var dueMs = _now.AddHours(3).ToUnixTimeMilliseconds();
        var remindMs = _now.AddHours(2).ToUnixTimeMilliseconds();

        var created = await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/tasks",
            new JsonObject
            {
                ["title"] = "Timed Task",
                ["startAtMs"] = startMs,
                ["dueAtMs"] = dueMs,
                ["remindAtMs"] = remindMs,
                ["estimatedMinutes"] = 90,
                ["linkedPath"] = "/home/alice/notes.md",
                ["linkedUrl"] = "https://mistyberry.local/tasks/1",
            },
            expectedStatus: 201);
        var taskId = created["task"]!["id"]!.ToString();
        Assert.Equal(90, created["task"]!["estimatedMinutes"]!.GetValue<int>());

        var cleared = await SendJsonAsync(
            HttpMethod.Put,
            $"/tasks/{taskId}",
            new JsonObject
            {
                ["expectedRevision"] = 1,
                ["updateStartAt"] = true,
                ["startAtMs"] = null,
                ["updateDueAt"] = true,
                ["dueAtMs"] = null,
                ["updateRemindAt"] = true,
                ["remindAtMs"] = null,
                ["updateEstimatedMinutes"] = true,
                ["estimatedMinutes"] = null,
                ["updateLinkedContext"] = true,
                ["linkedPath"] = null,
                ["linkedUrl"] = null,
            });
        var t = cleared["task"]!.AsObject();
        Assert.Null(t["startAtMs"]);
        Assert.Null(t["dueAtMs"]);
        Assert.Null(t["remindAtMs"]);
        Assert.Null(t["estimatedMinutes"]);
        Assert.Null(t["linkedPath"]);
        Assert.Null(t["linkedUrl"]);
    }

    /// <summary>
    /// 模拟通知能力未获批准时抛出 MistyBerrySdkException 的最小 SDK 客户端装饰器
    /// </summary>
    private sealed class ThrowingNotificationSdkClient : IMistyBerryKernelSdkClient
    {
        /// <summary>
        /// 内部委托的内存 SDK 桩实例
        /// </summary>
        private readonly FakeMistyBerryKernelSdkClient _inner = new();

        /// <summary>
        /// 绑定后台委托任务令牌
        /// </summary>
        /// <param name="delegatedTaskToken">委托任务令牌</param>
        /// <returns>客户端视图</returns>
        public IMistyBerryKernelSdkClient WithDelegatedTask(string delegatedTaskToken) => this;

        /// <summary>
        /// 绑定前台链路追踪标识
        /// </summary>
        /// <param name="traceId">链路标识</param>
        /// <returns>客户端视图</returns>
        public IMistyBerryKernelSdkClient WithCallerTrace(string traceId) => this;

        /// <summary>
        /// 查询模拟上下文
        /// </summary>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>上下文响应</returns>
        public Task<MistyBerrySdkContextResponse> GetContextAsync(CancellationToken cancellationToken = default) =>
            _inner.GetContextAsync(cancellationToken);

        /// <summary>
        /// 读取模拟密钥
        /// </summary>
        /// <param name="secretKey">密钥键</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>密钥响应</returns>
        public Task<MistyBerrySdkSecretResponse> GetSecretAsync(string secretKey, CancellationToken cancellationToken = default) =>
            _inner.GetSecretAsync(secretKey, cancellationToken);

        /// <summary>
        /// 列出模拟密钥元数据
        /// </summary>
        /// <param name="ct">取消令牌</param>
        /// <returns>密钥列表</returns>
        public Task<MistyBerrySdkSecretListResponse> ListSecretsAsync(CancellationToken ct = default) =>
            _inner.ListSecretsAsync(ct);

        /// <summary>
        /// 写入模拟密钥
        /// </summary>
        /// <param name="secretKey">密钥键</param>
        /// <param name="request">写入请求</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>密钥元数据</returns>
        public Task<MistyBerrySdkSecretMetadata> PutSecretAsync(string secretKey, MistyBerrySdkSecretPutRequest request, CancellationToken ct = default) =>
            _inner.PutSecretAsync(secretKey, request, ct);

        /// <summary>
        /// 执行不透明密钥代理调用
        /// </summary>
        /// <param name="request">代理请求</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>代理响应</returns>
        public Task<MistyBerrySdkSecretProxyResponse> ProxySecretRequestAsync(MistyBerrySdkSecretProxyRequest request, CancellationToken cancellationToken = default) =>
            _inner.ProxySecretRequestAsync(request, cancellationToken);

        /// <summary>
        /// 固定抛出 403 capability_denied 以验证提醒后台循环不会因未授权崩溃
        /// </summary>
        /// <param name="request">通知请求</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>始终抛出异常</returns>
        public Task<MistyBerrySdkNotificationResponse> SendNotificationAsync(MistyBerrySdkNotificationRequest request, CancellationToken cancellationToken = default) =>
            throw new MistyBerrySdkException(403, "capability_denied", "notifications.send capability not granted");

        /// <summary>
        /// 调用模拟对话模型
        /// </summary>
        /// <param name="request">对话请求</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>对话响应</returns>
        public Task<MistyBerrySdkAiChatResponse> ChatCompletionAsync(MistyBerrySdkAiChatRequest request, CancellationToken cancellationToken = default) =>
            _inner.ChatCompletionAsync(request, cancellationToken);

        /// <summary>
        /// 生成模拟文本向量
        /// </summary>
        /// <param name="request">向量请求</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>向量响应</returns>
        public Task<MistyBerrySdkAiEmbeddingResponse> CreateEmbeddingsAsync(MistyBerrySdkAiEmbeddingRequest request, CancellationToken cancellationToken = default) =>
            _inner.CreateEmbeddingsAsync(request, cancellationToken);

        /// <summary>
        /// 流式读取模拟对话增量
        /// </summary>
        /// <param name="request">对话请求</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>增量流</returns>
        public IAsyncEnumerable<MistyBerrySdkAiStreamChunk> StreamChatCompletionAsync(MistyBerrySdkAiChatRequest request, CancellationToken cancellationToken = default) =>
            _inner.StreamChatCompletionAsync(request, cancellationToken);

        /// <summary>
        /// 列出模拟模型清单
        /// </summary>
        /// <param name="ct">取消令牌</param>
        /// <returns>模型清单</returns>
        public Task<MistyBerrySdkAiModelListResponse> ListAiModelsAsync(CancellationToken ct = default) =>
            _inner.ListAiModelsAsync(ct);

        /// <summary>
        /// 列出 CLI 引擎目录
        /// </summary>
        /// <param name="ct">取消令牌</param>
        /// <returns>引擎目录</returns>
        public Task<MistyBerrySdkAiCliEngineListResponse> ListAiCliEnginesAsync(CancellationToken ct = default) =>
            _inner.ListAiCliEnginesAsync(ct);

        /// <summary>
        /// 按刷新标志列出 CLI 引擎目录
        /// </summary>
        /// <param name="refresh">是否强制刷新</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>引擎目录</returns>
        public Task<MistyBerrySdkAiCliEngineListResponse> ListAiCliEnginesAsync(bool refresh, CancellationToken ct = default) =>
            _inner.ListAiCliEnginesAsync(refresh, ct);

        /// <summary>
        /// 发现 CLI 引擎元数据
        /// </summary>
        /// <param name="request">发现请求</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>引擎目录响应</returns>
        public Task<MistyBerrySdkAiCliCatalogResponse> DiscoverAiCliEngineAsync(MistyBerrySdkAiCliDiscoverRequest request, CancellationToken ct = default) =>
            _inner.DiscoverAiCliEngineAsync(request, ct);

        /// <summary>
        /// 执行 CLI 文本生成
        /// </summary>
        /// <param name="request">生成请求</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>文本生成响应</returns>
        public Task<MistyBerrySdkAiCliCompleteResponse> CompleteAiCliTextAsync(MistyBerrySdkAiCliCompleteRequest request, CancellationToken ct = default) =>
            _inner.CompleteAiCliTextAsync(request, ct);

        /// <summary>
        /// 将 Codex 控制请求转发给内存 SDK 桩
        /// </summary>
        /// <param name="request">受限操作请求</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>模拟操作结果</returns>
        public Task<MistyBerrySdkCodexResponse> ControlCodexAsync(MistyBerrySdkCodexRequest request, CancellationToken ct = default) =>
            _inner.ControlCodexAsync(request, ct);

        /// <summary>
        /// 打开流式 CLI 会话句柄
        /// </summary>
        /// <param name="request">流式请求</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>流句柄</returns>
        public Task<MistyBerrySdkAiCliTurnStream> OpenAiCliTurnStreamAsync(MistyBerrySdkAiCliTurnRequest request, CancellationToken cancellationToken = default) =>
            _inner.OpenAiCliTurnStreamAsync(request, cancellationToken);

        /// <summary>
        /// 流式执行 CLI 会话轮次
        /// </summary>
        /// <param name="request">流式请求</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>事件序列</returns>
        public IAsyncEnumerable<MistyBerrySdkAiCliTurnEvent> StreamAiCliTurnAsync(MistyBerrySdkAiCliTurnRequest request, CancellationToken cancellationToken = default) =>
            _inner.StreamAiCliTurnAsync(request, cancellationToken);

        /// <summary>
        /// 查询 CLI 扩展列表
        /// </summary>
        /// <param name="request">查询请求</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>扩展列表响应</returns>
        public Task<MistyBerrySdkAiCliExtensionsResponse> ListAiCliExtensionsAsync(MistyBerrySdkAiCliExtensionsRequest request, CancellationToken ct = default) =>
            _inner.ListAiCliExtensionsAsync(request, ct);

        /// <summary>
        /// 切换 CLI 扩展状态
        /// </summary>
        /// <param name="request">变更请求</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>变更响应</returns>
        public Task<MistyBerrySdkAiCliExtensionChangeResponse> ChangeAiCliExtensionAsync(MistyBerrySdkAiCliExtensionChangeRequest request, CancellationToken ct = default) =>
            _inner.ChangeAiCliExtensionAsync(request, ct);

        /// <summary>
        /// 记录 CLI 调用账本
        /// </summary>
        /// <param name="request">记录请求</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>完成任务</returns>
        public Task RecordAiCliInvocationAsync(MistyBerrySdkAiCliInvocationRecordRequest request, CancellationToken ct = default) =>
            _inner.RecordAiCliInvocationAsync(request, ct);

        /// <summary>
        /// 查询 AI 预算汇总
        /// </summary>
        /// <param name="delegatedTaskToken">可选委托令牌</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>预算汇总</returns>
        public Task<MistyBerrySdkAiBudgetSummaryResponse> GetAiBudgetSummaryAsync(string? delegatedTaskToken = null, CancellationToken ct = default) =>
            _inner.GetAiBudgetSummaryAsync(delegatedTaskToken, ct);

        /// <summary>
        /// 列举工作区目录
        /// </summary>
        /// <param name="relativePath">相对路径</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>目录响应</returns>
        public Task<MistyBerrySdkWorkspaceListResponse> ListWorkspaceAsync(string relativePath = "", CancellationToken cancellationToken = default) =>
            _inner.ListWorkspaceAsync(relativePath, cancellationToken);

        /// <summary>
        /// 读取工作区文本
        /// </summary>
        /// <param name="relativePath">相对路径</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>文本载荷</returns>
        public Task<MistyBerrySdkWorkspaceTextPayload> ReadWorkspaceTextAsync(string relativePath, CancellationToken cancellationToken = default) =>
            _inner.ReadWorkspaceTextAsync(relativePath, cancellationToken);

        /// <summary>
        /// 写入工作区文本
        /// </summary>
        /// <param name="payload">文本载荷</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>已写载荷</returns>
        public Task<MistyBerrySdkWorkspaceTextPayload> WriteWorkspaceTextAsync(MistyBerrySdkWorkspaceTextPayload payload, CancellationToken cancellationToken = default) =>
            _inner.WriteWorkspaceTextAsync(payload, cancellationToken);

        /// <summary>
        /// 查询文件授权信息
        /// </summary>
        /// <param name="grantToken">授权令牌</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>授权信息</returns>
        public Task<MistyBerrySdkFileGrantInfo> GetFileGrantInfoAsync(string grantToken, CancellationToken cancellationToken = default) =>
            _inner.GetFileGrantInfoAsync(grantToken, cancellationToken);

        /// <summary>
        /// 列举授权目录
        /// </summary>
        /// <param name="grantToken">授权令牌</param>
        /// <param name="relativePath">相对路径</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>目录列表</returns>
        public Task<MistyBerrySdkFileGrantListResponse> ListFileGrantAsync(string grantToken, string? relativePath = null, CancellationToken cancellationToken = default) =>
            _inner.ListFileGrantAsync(grantToken, relativePath, cancellationToken);

        /// <summary>
        /// 读取授权文件字节
        /// </summary>
        /// <param name="grantToken">授权令牌</param>
        /// <param name="relativePath">相对路径</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>字节数组</returns>
        public Task<byte[]> ReadFileGrantBytesAsync(string grantToken, string? relativePath = null, CancellationToken cancellationToken = default) =>
            _inner.ReadFileGrantBytesAsync(grantToken, relativePath, cancellationToken);

        /// <summary>
        /// 读取授权文件文本
        /// </summary>
        /// <param name="grantToken">授权令牌</param>
        /// <param name="relativePath">相对路径</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>文本内容</returns>
        public Task<string> ReadFileGrantTextAsync(string grantToken, string? relativePath = null, CancellationToken cancellationToken = default) =>
            _inner.ReadFileGrantTextAsync(grantToken, relativePath, cancellationToken);

        /// <summary>
        /// 写入授权文件字节
        /// </summary>
        /// <param name="grantToken">授权令牌</param>
        /// <param name="content">内容字节</param>
        /// <param name="relativePath">相对路径</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>完成任务</returns>
        public Task WriteFileGrantBytesAsync(string grantToken, byte[] content, string? relativePath = null, CancellationToken cancellationToken = default) =>
            _inner.WriteFileGrantBytesAsync(grantToken, content, relativePath, cancellationToken);

        /// <summary>
        /// 创建授权子目录
        /// </summary>
        /// <param name="token">授权令牌</param>
        /// <param name="relativePath">相对路径</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>完成任务</returns>
        public Task FileGrantMkdirAsync(string token, string relativePath, CancellationToken ct = default) =>
            _inner.FileGrantMkdirAsync(token, relativePath, ct);

        /// <summary>
        /// 重命名授权条目
        /// </summary>
        /// <param name="token">授权令牌</param>
        /// <param name="relativePath">相对路径</param>
        /// <param name="newName">新名称</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>完成任务</returns>
        public Task FileGrantRenameAsync(string token, string relativePath, string newName, CancellationToken ct = default) =>
            _inner.FileGrantRenameAsync(token, relativePath, newName, ct);

        /// <summary>
        /// 删除授权条目
        /// </summary>
        /// <param name="token">授权令牌</param>
        /// <param name="relativePath">相对路径</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>完成任务</returns>
        public Task FileGrantDeleteAsync(string token, string relativePath, CancellationToken ct = default) =>
            _inner.FileGrantDeleteAsync(token, relativePath, ct);

        /// <summary>
        /// 解析授权文件真实路径
        /// </summary>
        /// <param name="token">授权令牌</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>真实路径</returns>
        public Task<MistyBerrySdkFileGrantResolvedPath> ResolveFileGrantPathAsync(string token, CancellationToken ct = default) =>
            _inner.ResolveFileGrantPathAsync(token, ct);

        /// <summary>
        /// 列举定时任务
        /// </summary>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>定时任务列表</returns>
        public Task<MistyBerrySdkCronListResponse> ListCronJobsAsync(CancellationToken cancellationToken = default) =>
            _inner.ListCronJobsAsync(cancellationToken);

        /// <summary>
        /// 创建或更新定时任务
        /// </summary>
        /// <param name="request">任务请求</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>定时任务</returns>
        public Task<MistyBerrySdkCronJob> UpsertCronJobAsync(MistyBerrySdkCronJobRequest request, CancellationToken cancellationToken = default) =>
            _inner.UpsertCronJobAsync(request, cancellationToken);

        /// <summary>
        /// 删除定时任务
        /// </summary>
        /// <param name="jobKey">任务键</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>完成任务</returns>
        public Task DeleteCronJobAsync(string jobKey, CancellationToken cancellationToken = default) =>
            _inner.DeleteCronJobAsync(jobKey, cancellationToken);

        /// <summary>
        /// 发布系统事件
        /// </summary>
        /// <param name="request">事件请求</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>发布回执</returns>
        public Task<MistyBerrySdkEventPublishResponse> PublishEventAsync(MistyBerrySdkEventPublishRequest request, CancellationToken cancellationToken = default) =>
            _inner.PublishEventAsync(request, cancellationToken);

        /// <summary>
        /// 轮询拉取事件
        /// </summary>
        /// <param name="topic">主题</param>
        /// <param name="afterId">游标</param>
        /// <param name="limit">条数</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>事件响应</returns>
        public Task<MistyBerrySdkEventPollResponse> PollEventsAsync(string topic, long afterId = 0, int limit = 100, CancellationToken cancellationToken = default) =>
            _inner.PollEventsAsync(topic, afterId, limit, cancellationToken);

        /// <summary>
        /// 流式订阅事件
        /// </summary>
        /// <param name="topic">主题</param>
        /// <param name="afterId">游标</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>事件流</returns>
        public IAsyncEnumerable<MistyBerrySdkEvent> StreamEventsAsync(string topic = "*", long afterId = 0, CancellationToken cancellationToken = default) =>
            _inner.StreamEventsAsync(topic, afterId, cancellationToken);

        /// <summary>
        /// 执行宿主机命令
        /// </summary>
        /// <param name="request">命令请求</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>命令结果</returns>
        public Task<MistyBerrySdkHostExecResponse> ExecHostCommandAsync(MistyBerrySdkHostExecRequest request, CancellationToken cancellationToken = default) =>
            _inner.ExecHostCommandAsync(request, cancellationToken);

        /// <summary>
        /// 打开伪终端
        /// </summary>
        /// <param name="request">配置请求</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>伪终端信息</returns>
        public Task<MistyBerrySdkHostPtyOpenResponse> OpenHostPtyAsync(MistyBerrySdkHostPtyOpenRequest request, CancellationToken cancellationToken = default) =>
            _inner.OpenHostPtyAsync(request, cancellationToken);

        /// <summary>
        /// 写入伪终端输入
        /// </summary>
        /// <param name="sessionId">会话号</param>
        /// <param name="data">文本</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>完成任务</returns>
        public Task WriteHostPtyInputAsync(string sessionId, string data, CancellationToken cancellationToken = default) =>
            _inner.WriteHostPtyInputAsync(sessionId, data, cancellationToken);

        /// <summary>
        /// 调整伪终端尺寸
        /// </summary>
        /// <param name="sessionId">会话号</param>
        /// <param name="cols">列数</param>
        /// <param name="rows">行数</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>完成任务</returns>
        public Task ResizeHostPtyAsync(string sessionId, int cols, int rows, CancellationToken cancellationToken = default) =>
            _inner.ResizeHostPtyAsync(sessionId, cols, rows, cancellationToken);

        /// <summary>
        /// 读取伪终端输出
        /// </summary>
        /// <param name="sessionId">会话号</param>
        /// <param name="afterOffset">偏移量</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>输出响应</returns>
        public Task<MistyBerrySdkHostPtyOutputResponse> ReadHostPtyOutputAsync(string sessionId, long? afterOffset = null, CancellationToken cancellationToken = default) =>
            _inner.ReadHostPtyOutputAsync(sessionId, afterOffset, cancellationToken);

        /// <summary>
        /// 关闭伪终端会话
        /// </summary>
        /// <param name="sessionId">会话号</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>完成任务</returns>
        public Task CloseHostPtyAsync(string sessionId, CancellationToken cancellationToken = default) =>
            _inner.CloseHostPtyAsync(sessionId, cancellationToken);

        /// <summary>
        /// 发送伪终端信号
        /// </summary>
        /// <param name="sessionId">会话号</param>
        /// <param name="signal">信号名</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>完成任务</returns>
        public Task SignalPtyAsync(string sessionId, string signal, CancellationToken ct = default) =>
            _inner.SignalPtyAsync(sessionId, signal, ct);

        /// <summary>
        /// 打开进程流 WebSocket
        /// </summary>
        /// <param name="startRequest">启动参数</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>WebSocket 实例</returns>
        public Task<System.Net.WebSockets.ClientWebSocket> OpenProcessStreamWebSocketAsync(MistyBerrySdkHostExecRequest startRequest, CancellationToken ct = default) =>
            _inner.OpenProcessStreamWebSocketAsync(startRequest, ct);

        /// <summary>
        /// 代理 Docker 请求
        /// </summary>
        /// <param name="request">请求参数</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>代理响应</returns>
        public Task<MistyBerrySdkDockerProxyResponse> ProxyDockerAsync(MistyBerrySdkDockerProxyRequest request, CancellationToken cancellationToken = default) =>
            _inner.ProxyDockerAsync(request, cancellationToken);

        /// <summary>
        /// 打开流式 Docker 请求
        /// </summary>
        /// <param name="request">流式参数</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>流式响应</returns>
        public Task<HttpResponseMessage> OpenDockerStreamAsync(MistyBerrySdkDockerStreamRequest request, CancellationToken ct = default) =>
            _inner.OpenDockerStreamAsync(request, ct);

        /// <summary>
        /// 查询宿主机网络快照
        /// </summary>
        /// <param name="ct">取消令牌</param>
        /// <returns>网络快照</returns>
        public Task<MistyBerrySdkNetworkSnapshotResponse> GetNetworkSnapshotAsync(CancellationToken ct = default) =>
            _inner.GetNetworkSnapshotAsync(ct);

        /// <summary>
        /// 执行低优先级微批处理
        /// </summary>
        /// <param name="batch">微批委托</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>是否完成</returns>
        public Task<bool> RunLowPriorityBatchAsync(Func<CancellationToken, Task> batch, CancellationToken ct = default) =>
            _inner.RunLowPriorityBatchAsync(batch, ct);

        /// <summary>
        /// 查询宿主机脉冲快照
        /// </summary>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>脉冲快照</returns>
        public Task<MistyBerrySdkHostPulseResponse> GetHostPulseAsync(CancellationToken cancellationToken = default) =>
            _inner.GetHostPulseAsync(cancellationToken);

        /// <summary>
        /// 申请托管数据库
        /// </summary>
        /// <param name="request">申请参数</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>配置响应</returns>
        public Task<MistyBerrySdkDatabaseProvisionResponse> ProvisionDatabaseAsync(MistyBerrySdkDatabaseProvisionRequest request, CancellationToken cancellationToken = default) =>
            _inner.ProvisionDatabaseAsync(request, cancellationToken);

        /// <summary>
        /// 申请托管缓存
        /// </summary>
        /// <param name="request">申请参数</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>配置响应</returns>
        public Task<MistyBerrySdkCacheProvisionResponse> ProvisionCacheAsync(MistyBerrySdkCacheProvisionRequest request, CancellationToken cancellationToken = default) =>
            _inner.ProvisionCacheAsync(request, cancellationToken);

        /// <summary>
        /// 写入安全审计记录
        /// </summary>
        /// <param name="request">审计请求</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>完成任务</returns>
        public Task WriteAuditAsync(MistyBerrySdkAuditWriteRequest request, CancellationToken ct = default) =>
            _inner.WriteAuditAsync(request, ct);

        /// <summary>
        /// 列举后台任务
        /// </summary>
        /// <param name="ct">取消令牌</param>
        /// <returns>任务列表</returns>
        public Task<MistyBerrySdkTaskListResponse> ListTasksAsync(CancellationToken ct = default) =>
            _inner.ListTasksAsync(ct);

        /// <summary>
        /// 创建或更新后台任务
        /// </summary>
        /// <param name="request">任务快照</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>任务条目</returns>
        public Task<MistyBerrySdkTaskItem> UpsertTaskAsync(MistyBerrySdkTaskUpsertRequest request, CancellationToken ct = default) =>
            _inner.UpsertTaskAsync(request, ct);

        /// <summary>
        /// 删除后台任务
        /// </summary>
        /// <param name="taskId">任务号</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>完成任务</returns>
        public Task DeleteTaskAsync(string taskId, CancellationToken ct = default) =>
            _inner.DeleteTaskAsync(taskId, ct);

        /// <summary>
        /// 签发本地预览票据
        /// </summary>
        /// <param name="request">票据请求</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>票据响应</returns>
        public Task<MistyBerrySdkPreviewTicketResponse> IssuePreviewTicketAsync(MistyBerrySdkPreviewTicketRequest request, CancellationToken ct = default) =>
            _inner.IssuePreviewTicketAsync(request, ct);

        /// <summary>
        /// 列出跨应用服务
        /// </summary>
        /// <param name="ct">取消令牌</param>
        /// <returns>服务列表</returns>
        public Task<MistyBerrySdkAppServiceListResponse> ListAppServicesAsync(CancellationToken ct = default) =>
            _inner.ListAppServicesAsync(ct);

        /// <summary>
        /// 调用跨应用服务返回原始响应
        /// </summary>
        /// <param name="targetAppId">目标应用</param>
        /// <param name="serviceId">目标服务</param>
        /// <param name="method">HTTP 方法</param>
        /// <param name="subPath">子路径</param>
        /// <param name="content">请求体</param>
        /// <param name="completionOption">缓冲选项</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>HTTP 响应</returns>
        public Task<HttpResponseMessage> InvokeAppServiceAsync(string targetAppId, string serviceId, HttpMethod method, string? subPath = null, HttpContent? content = null, HttpCompletionOption completionOption = HttpCompletionOption.ResponseContentRead, CancellationToken ct = default) =>
            _inner.InvokeAppServiceAsync(targetAppId, serviceId, method, subPath, content, completionOption, ct);

        /// <summary>
        /// 调用跨应用服务并源生成反序列化
        /// </summary>
        /// <typeparam name="TResponse">响应类型</typeparam>
        /// <param name="targetAppId">目标应用</param>
        /// <param name="serviceId">目标服务</param>
        /// <param name="method">HTTP 方法</param>
        /// <param name="subPath">子路径</param>
        /// <param name="content">请求体</param>
        /// <param name="responseTypeInfo">类型信息</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>强类型响应</returns>
        public Task<TResponse> InvokeAppServiceAsync<TResponse>(string targetAppId, string serviceId, HttpMethod method, string? subPath, HttpContent? content, System.Text.Json.Serialization.Metadata.JsonTypeInfo<TResponse> responseTypeInfo, CancellationToken ct = default) =>
            _inner.InvokeAppServiceAsync(targetAppId, serviceId, method, subPath, content, responseTypeInfo, ct);

        /// <summary>
        /// 列举共享工作区
        /// </summary>
        /// <param name="ct">取消令牌</param>
        /// <returns>共享工作区列表</returns>
        public Task<MistyBerrySdkSharedWorkspaceListResponse> ListSharedWorkspacesAsync(CancellationToken ct = default) =>
            _inner.ListSharedWorkspacesAsync(ct);

        /// <summary>
        /// 注册共享工作区
        /// </summary>
        /// <param name="request">注册请求</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>工作区信息</returns>
        public Task<MistyBerrySdkSharedWorkspace> RegisterSharedWorkspaceAsync(MistyBerrySdkSharedWorkspaceRegisterRequest request, CancellationToken ct = default) =>
            _inner.RegisterSharedWorkspaceAsync(request, ct);

        /// <summary>
        /// 删除共享工作区
        /// </summary>
        /// <param name="workspaceId">工作区标识</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>完成任务</returns>
        public Task DeleteSharedWorkspaceAsync(string workspaceId, CancellationToken ct = default) =>
            _inner.DeleteSharedWorkspaceAsync(workspaceId, ct);

        /// <summary>
        /// 读取共享工作区目录树
        /// </summary>
        /// <param name="workspaceId">工作区标识</param>
        /// <param name="relativePath">相对路径</param>
        /// <param name="showHidden">是否含隐藏项</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>目录树响应</returns>
        public Task<MistyBerrySdkSharedWorkspaceTreeResponse> GetSharedWorkspaceTreeAsync(string workspaceId, string relativePath = "", bool showHidden = false, CancellationToken ct = default) =>
            _inner.GetSharedWorkspaceTreeAsync(workspaceId, relativePath, showHidden, ct);

        /// <summary>
        /// 读取共享工作区文件
        /// </summary>
        /// <param name="workspaceId">工作区标识</param>
        /// <param name="relativePath">相对路径</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>文件响应</returns>
        public Task<MistyBerrySdkSharedWorkspaceFileResponse> ReadSharedWorkspaceFileAsync(string workspaceId, string relativePath, CancellationToken ct = default) =>
            _inner.ReadSharedWorkspaceFileAsync(workspaceId, relativePath, ct);

        /// <summary>
        /// 写入共享工作区文件
        /// </summary>
        /// <param name="workspaceId">工作区标识</param>
        /// <param name="request">写入请求</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>写入响应</returns>
        public Task<MistyBerrySdkSharedWorkspaceWriteResponse> WriteSharedWorkspaceFileAsync(string workspaceId, MistyBerrySdkSharedWorkspaceWriteRequest request, CancellationToken ct = default) =>
            _inner.WriteSharedWorkspaceFileAsync(workspaceId, request, ct);

        /// <summary>
        /// 变更共享工作区条目
        /// </summary>
        /// <param name="workspaceId">工作区标识</param>
        /// <param name="request">变更请求</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>完成任务</returns>
        public Task MutateSharedWorkspaceEntryAsync(string workspaceId, MistyBerrySdkSharedWorkspaceEntryRequest request, CancellationToken ct = default) =>
            _inner.MutateSharedWorkspaceEntryAsync(workspaceId, request, ct);

        /// <summary>
        /// 搜索共享工作区内容
        /// </summary>
        /// <param name="workspaceId">工作区标识</param>
        /// <param name="request">搜索请求</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>搜索响应</returns>
        public Task<MistyBerrySdkSharedWorkspaceSearchResponse> SearchSharedWorkspaceAsync(string workspaceId, MistyBerrySdkSharedWorkspaceSearchRequest request, CancellationToken ct = default) =>
            _inner.SearchSharedWorkspaceAsync(workspaceId, request, ct);

        /// <summary>
        /// 锁定共享工作区文件
        /// </summary>
        /// <param name="workspaceId">工作区标识</param>
        /// <param name="request">锁请求</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>锁信息</returns>
        public Task<MistyBerrySdkWorkspaceFileLockInfo> LockSharedWorkspaceFileAsync(string workspaceId, MistyBerrySdkWorkspaceLockRequest request, CancellationToken ct = default) =>
            _inner.LockSharedWorkspaceFileAsync(workspaceId, request, ct);

        /// <summary>
        /// 释放共享工作区文件锁
        /// </summary>
        /// <param name="workspaceId">工作区标识</param>
        /// <param name="relativePath">相对路径</param>
        /// <param name="lockToken">锁令牌</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>完成任务</returns>
        public Task ReleaseSharedWorkspaceFileLockAsync(string workspaceId, string relativePath, string? lockToken = null, CancellationToken ct = default) =>
            _inner.ReleaseSharedWorkspaceFileLockAsync(workspaceId, relativePath, lockToken, ct);

        /// <summary>
        /// 打开共享工作区监听流
        /// </summary>
        /// <param name="workspaceId">工作区标识</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>流响应</returns>
        public Task<HttpResponseMessage> OpenSharedWorkspaceWatchAsync(string workspaceId, CancellationToken ct = default) =>
            _inner.OpenSharedWorkspaceWatchAsync(workspaceId, ct);

        /// <summary>
        /// 签发 MCP 能力票据
        /// </summary>
        /// <param name="request">签发请求</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>票据响应</returns>
        public Task<MistyBerrySdkMcpTicketIssueResponse> IssueMcpTicketAsync(MistyBerrySdkMcpTicketIssueRequest request, CancellationToken cancellationToken = default) =>
            _inner.IssueMcpTicketAsync(request, cancellationToken);

        /// <summary>
        /// 批量吊销 MCP 票据
        /// </summary>
        /// <param name="batchId">批次号</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>吊销结果</returns>
        public Task<MistyBerrySdkMcpTicketRevokeBatchResponse> RevokeMcpTicketBatchAsync(string batchId, CancellationToken cancellationToken = default) =>
            _inner.RevokeMcpTicketBatchAsync(batchId, cancellationToken);

        /// <summary>
        /// 查询 MCP 票据状态
        /// </summary>
        /// <param name="ticketId">票据号</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>票据状态</returns>
        public Task<MistyBerrySdkMcpTicketStatusResponse> GetMcpTicketStatusAsync(string ticketId, CancellationToken cancellationToken = default) =>
            _inner.GetMcpTicketStatusAsync(ticketId, cancellationToken);

        /// <summary>
        /// 吊销单张 MCP 票据
        /// </summary>
        /// <param name="ticketId">票据号</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>完成任务</returns>
        public Task RevokeMcpTicketAsync(string ticketId, CancellationToken cancellationToken = default) =>
            _inner.RevokeMcpTicketAsync(ticketId, cancellationToken);

        /// <summary>
        /// 调用 MCP JSON-RPC 网关
        /// </summary>
        /// <param name="request">RPC 请求</param>
        /// <param name="ticketToken">票据令牌</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>RPC 响应</returns>
        public Task<MistyBerrySdkMcpRpcResponse> InvokeMcpRpcAsync(MistyBerrySdkMcpRpcRequest request, string? ticketToken = null, CancellationToken cancellationToken = default) =>
            _inner.InvokeMcpRpcAsync(request, ticketToken, cancellationToken);

        /// <summary>
        /// 列出已授权静态 MCP 工具清单
        /// </summary>
        /// <param name="ticketToken">票据令牌</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>工具列表</returns>
        public Task<MistyBerrySdkMcpToolsListResult> ListMcpToolsAsync(string ticketToken, CancellationToken cancellationToken = default) =>
            _inner.ListMcpToolsAsync(ticketToken, cancellationToken);

        /// <summary>
        /// 调用指定静态 MCP 工具
        /// </summary>
        /// <param name="ticketToken">票据令牌</param>
        /// <param name="toolName">工具名</param>
        /// <param name="arguments">调用参数</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>工具调用结果</returns>
        public Task<MistyBerrySdkMcpToolCallResult> CallMcpToolAsync(string ticketToken, string toolName, JsonObject? arguments = null, CancellationToken cancellationToken = default) =>
            _inner.CallMcpToolAsync(ticketToken, toolName, arguments, cancellationToken);

        /// <summary>
        /// 自动计算摘要并签发单次票据调用目标静态 MCP 工具
        /// </summary>
        /// <param name="batchId">批次号</param>
        /// <param name="toolName">工具名</param>
        /// <param name="arguments">工具参数</param>
        /// <param name="ttlSeconds">票据有效秒数</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>工具执行结果</returns>
        public Task<MistyBerrySdkMcpToolCallResult> CallSingleTicketMcpToolAsync(string batchId, string toolName, JsonObject? arguments = null, int ttlSeconds = 60, CancellationToken ct = default) =>
            _inner.CallSingleTicketMcpToolAsync(batchId, toolName, arguments, ttlSeconds, ct);

        /// <summary>
        /// 续租后台只读委托租约
        /// </summary>
        /// <param name="request">租约请求</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>租约响应</returns>
        public Task<MistyBerrySdkBackgroundDelegationLeaseResponse> LeaseBackgroundDelegationAsync(MistyBerrySdkBackgroundDelegationLeaseRequest request, CancellationToken ct = default) =>
            _inner.LeaseBackgroundDelegationAsync(request, ct);

        /// <summary>
        /// 签发单层受限子委托 MCP 票据
        /// </summary>
        /// <param name="request">子委托请求</param>
        /// <param name="delegatedTaskToken">可选委托令牌</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>子票据响应</returns>
        public Task<MistyBerrySdkMcpTicketIssueResponse> SubdelegateMcpTicketAsync(MistyBerrySdkMcpSubdelegateRequest request, string? delegatedTaskToken = null, CancellationToken ct = default) =>
            _inner.SubdelegateMcpTicketAsync(request, delegatedTaskToken, ct);

        /// <summary>
        /// 更新桌面伴生状态胶囊
        /// </summary>
        /// <param name="request">状态请求</param>
        /// <param name="delegatedTaskToken">可选委托令牌</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>状态响应</returns>
        public Task<MistyBerrySdkCompanionStateResponse> SetCompanionStateAsync(MistyBerrySdkCompanionStateRequest request, string? delegatedTaskToken = null, CancellationToken ct = default) =>
            _inner.SetCompanionStateAsync(request, delegatedTaskToken, ct);

        /// <summary>
        /// 提交桌面伴生提议卡片
        /// </summary>
        /// <param name="request">提议请求</param>
        /// <param name="delegatedTaskToken">可选委托令牌</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>提议卡片</returns>
        public Task<MistyBerrySdkCompanionProposalDto> SubmitCompanionProposalAsync(MistyBerrySdkCompanionProposalRequest request, string? delegatedTaskToken = null, CancellationToken ct = default) =>
            _inner.SubmitCompanionProposalAsync(request, delegatedTaskToken, ct);

        /// <summary>
        /// 列出桌面伴生提议卡片
        /// </summary>
        /// <param name="delegatedTaskToken">可选委托令牌</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>提议列表</returns>
        public Task<MistyBerrySdkCompanionProposalListResponse> ListCompanionProposalsAsync(string? delegatedTaskToken = null, CancellationToken ct = default) =>
            _inner.ListCompanionProposalsAsync(delegatedTaskToken, ct);

        /// <summary>
        /// 查询桌面活跃度快照
        /// </summary>
        /// <param name="delegatedTaskToken">可选委托令牌</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>活跃度快照</returns>
        public Task<MistyBerrySdkPresenceSnapshot> GetDesktopPresenceAsync(string? delegatedTaskToken = null, CancellationToken ct = default) =>
            _inner.GetDesktopPresenceAsync(delegatedTaskToken, ct);
    }
}
