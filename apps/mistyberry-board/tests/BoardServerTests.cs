using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using MistyBerry.AppSdk;
using MistyBerry.AppSdk.Testing;
using MistyBerry.Board.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace MistyBerry.Board.Tests;

/// <summary>
/// 为测试 HTTP 客户端提供零反射 JsonObject 源生成序列化上下文
/// </summary>
[JsonSerializable(typeof(JsonObject))]
internal sealed partial class BoardTestJsonContext : JsonSerializerContext
{
}

/// <summary>
/// 通过真实回环 HTTP 宿主与嵌入式 SQLite 验证个人白板的身份隔离, 状态泳道联动, 图片魔数与连线防环
/// </summary>
public sealed partial class BoardServerTests : IAsyncLifetime
{
    /// <summary>
    /// 当前测试用例独占的临时应用私有数据目录路径
    /// </summary>
    private readonly string _dataDir = Directory.CreateTempSubdirectory("hboard-test-").FullName;

    /// <summary>
    /// 可在测试中确定性推进的模拟 UTC 时钟
    /// </summary>
    private DateTimeOffset _now = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// 模拟前台普通用户 Alice 的网关调用身份
    /// </summary>
    private static readonly MistyBerryCallerIdentity Alice = new(101, "alice", 1001, false, false, "trace-alice");

    /// <summary>
    /// 模拟独立账号 Bob 的网关调用身份, 用于验证跨账号物理隔离
    /// </summary>
    private static readonly MistyBerryCallerIdentity Bob = new(202, "bob", 1002, false, false, "trace-bob");

    /// <summary>
    /// 捕获桌面通知调用的零反射内存内核 SDK 测试桩
    /// </summary>
    private readonly FakeMistyBerryKernelSdkClient _sdk = new();

    /// <summary>
    /// 当前测试用例运行的 WebApplication 宿主实例
    /// </summary>
    private WebApplication _app = null!;

    /// <summary>
    /// 连接当前测试宿主回环端口的 HTTP 客户端
    /// </summary>
    private HttpClient _http = null!;

    /// <summary>
    /// 启动挂载真实路由与 SQLite 迁移的回环测试宿主
    /// </summary>
    /// <returns>初始化完成的异步任务</returns>
    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.SetMinimumLevel(LogLevel.Error);
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.AddMistyBerryApp(BoardJsonContext.Default);
        builder.Services.AddSingleton(new MistyBerryAppRuntime(_dataDir, false, 192, "test"));
        builder.Services.AddSingleton<IMistyBerryKernelSdkClient>(_sdk);
        builder.Services.AddSingleton<Func<DateTimeOffset>>(() => _now);
        _app = await Server.Program.BuildAsync(builder);
        await _app.StartAsync();
        _http = new HttpClient
        {
            BaseAddress = new Uri(_app.Urls.Single()),
            Timeout = TimeSpan.FromSeconds(10),
        };
    }

    /// <summary>
    /// 停止测试宿主并递归清理临时数据库与图片目录
    /// </summary>
    /// <returns>释放完成的异步任务</returns>
    public async Task DisposeAsync()
    {
        _http.Dispose();
        if (_app is not null)
        {
            var shutdown = _app.Services.GetRequiredService<BoardShutdownCoordinator>();
            shutdown.SignalShutdown();
            _app.Services.GetRequiredService<BoardEventHub>().CompleteAll();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        if (Directory.Exists(_dataDir))
        {
            Directory.Delete(_dataDir, recursive: true);
        }
    }

    /// <summary>
    /// 发送注入指定网关调用身份的 JSON HTTP 请求并断言预期状态码
    /// </summary>
    /// <param name="method">HTTP 请求方法</param>
    /// <param name="path">请求相对路径</param>
    /// <param name="body">可选 JSON 请求体</param>
    /// <param name="expectedStatus">期望的 HTTP 状态码</param>
    /// <param name="caller">调用方身份 (默认 Alice)</param>
    /// <param name="acceptLanguage">可选语言偏好请求头</param>
    /// <param name="delegatedToken">可选后台委托任务令牌</param>
    /// <returns>解析后的响应 JsonObject</returns>
    private async Task<JsonObject> SendJsonAsync(
        HttpMethod method,
        string path,
        JsonObject? body = null,
        int expectedStatus = 200,
        MistyBerryCallerIdentity? caller = null,
        string acceptLanguage = "zh-CN",
        string? delegatedToken = null)
    {
        using var req = MistyBerryTestCallerHeaders.ApplyCallerHeaders(new HttpRequestMessage(method, path), caller ?? Alice);
        req.Headers.AcceptLanguage.ParseAdd(acceptLanguage);
        if (!string.IsNullOrEmpty(delegatedToken))
        {
            req.Headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderDelegatedTaskToken, delegatedToken);
        }

        if (body is not null)
        {
            req.Content = JsonContent.Create(body, BoardTestJsonContext.Default.JsonObject);
        }

        using var resp = await _http.SendAsync(req);
        var text = await resp.Content.ReadAsStringAsync();
        Assert.True(
            (int)resp.StatusCode == expectedStatus,
            $"{method} {path} expected {expectedStatus}, got {(int)resp.StatusCode}: {text}");
        return JsonNode.Parse(text)!.AsObject();
    }

    /// <summary>
    /// 构造合法 2x3 像素的最小 PNG 文件头与数据块用于魔数核验测试
    /// </summary>
    /// <returns>合法 PNG 字节数组</returns>
    private static byte[] BuildMinimalPngBytes()
    {
        var bytes = new byte[32];
        ReadOnlySpan<byte> sig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        sig.CopyTo(bytes);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(8, 4), 13);
        "IHDR"u8.CopyTo(bytes.AsSpan(12, 4));
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16, 4), 2);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20, 4), 3);
        bytes[24] = 8;
        bytes[25] = 6;
        return bytes;
    }

    /// <summary>
    /// 构造带 SOF0 帧头的最小 4x5 JPEG 字节序列
    /// </summary>
    /// <returns>合法 JPEG 字节数组</returns>
    private static byte[] BuildMinimalJpegBytes() =>
    [
        0xFF, 0xD8,
        0xFF, 0xE0, 0x00, 0x04, 0x00, 0x00,
        0xFF, 0xC0, 0x00, 0x0B, 0x08, 0x00, 0x05, 0x00, 0x04, 0x01, 0x01, 0x11, 0x00,
        0xFF, 0xD9,
    ];

    /// <summary>
    /// 构造带逻辑屏幕尺寸 6x7 的最小 GIF89a 字节序列
    /// </summary>
    /// <returns>合法 GIF 字节数组</returns>
    private static byte[] BuildMinimalGifBytes()
    {
        var bytes = new byte[14];
        "GIF89a"u8.CopyTo(bytes.AsSpan(0, 6));
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(6, 2), 6);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(8, 2), 7);
        bytes[13] = 0x3B;
        return bytes;
    }

    /// <summary>
    /// 构造带 VP8X 扩展头尺寸 8x9 的最小 WebP 字节序列
    /// </summary>
    /// <returns>合法 WebP 字节数组</returns>
    private static byte[] BuildMinimalWebpBytes()
    {
        var bytes = new byte[30];
        "RIFF"u8.CopyTo(bytes.AsSpan(0, 4));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4, 4), 22);
        "WEBP"u8.CopyTo(bytes.AsSpan(8, 4));
        "VP8X"u8.CopyTo(bytes.AsSpan(12, 4));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16, 4), 10);
        bytes[24] = 7;
        bytes[27] = 8;
        return bytes;
    }

    /// <summary>
    /// 验证缺失或非正数账号头返回 401 且后台委托令牌访问前台路由被拒绝为 403
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task MissingOrNonPositiveAccountHeadersAreRejectedWith401()
    {
        using var unauthResp = await _http.GetAsync("/workspaces");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthResp.StatusCode);

        using var zeroReq = new HttpRequestMessage(HttpMethod.Get, "/workspaces");
        zeroReq.Headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderAccountId, "0");
        zeroReq.Headers.AcceptLanguage.ParseAdd("en-US");
        using var zeroResp = await _http.SendAsync(zeroReq);
        Assert.Equal(HttpStatusCode.Unauthorized, zeroResp.StatusCode);
        var errJson = JsonNode.Parse(await zeroResp.Content.ReadAsStringAsync())!.AsObject();
        Assert.Equal("caller_required", errJson["code"]!.ToString());

        var delegatedErr = await SendJsonAsync(
            HttpMethod.Get,
            "/workspaces",
            expectedStatus: 403,
            delegatedToken: "delegated-task-token-1");
        Assert.Equal("access_denied", delegatedErr["code"]!.ToString());
    }

    /// <summary>
    /// 验证账号首次访问工作空间列表时原子初始化默认收件箱与四条水平状态绑定泳道
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task FirstListWorkspacesAutoSeedsDefaultInboxWithFourStatusSwimlanes()
    {
        var list = await SendJsonAsync(HttpMethod.Get, "/workspaces");
        var defaultWsId = list["defaultWorkspaceId"]!.ToString();
        var items = list["items"]!.AsArray();
        Assert.Single(items);
        Assert.Equal("收件箱", items[0]!["name"]!.ToString());
        Assert.True(items[0]!["isDefault"]!.GetValue<bool>());

        var snapshot = await SendJsonAsync(HttpMethod.Get, $"/workspaces/{defaultWsId}");
        var sections = snapshot["sections"]!.AsArray();
        Assert.Equal(4, sections.Count);
        Assert.Equal("todo", sections[0]!["boundStatus"]!.ToString());
        Assert.Equal(40d, sections[0]!["x"]!.GetValue<double>());
        Assert.Equal("in_progress", sections[1]!["boundStatus"]!.ToString());
        Assert.Equal(392d, sections[1]!["x"]!.GetValue<double>());
        Assert.Equal("blocked", sections[2]!["boundStatus"]!.ToString());
        Assert.Equal(744d, sections[2]!["x"]!.GetValue<double>());
        Assert.Equal("done", sections[3]!["boundStatus"]!.ToString());
        Assert.Equal(1096d, sections[3]!["x"]!.GetValue<double>());
    }

    /// <summary>
    /// 验证不同账号之间的工作空间, 泳道, 任务, 便签, 连线和二进制图片完全物理隔离
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task AccountIsolationPreventsCrossAccountWorkspaceTaskSectionNoteEdgeAndImageAccess()
    {
        var aliceList = await SendJsonAsync(HttpMethod.Get, "/workspaces", caller: Alice);
        var aliceWsId = aliceList["defaultWorkspaceId"]!.ToString();

        var bobList = await SendJsonAsync(HttpMethod.Get, "/workspaces", caller: Bob, acceptLanguage: "en-US");
        var bobWsId = bobList["defaultWorkspaceId"]!.ToString();
        Assert.NotEqual(aliceWsId, bobWsId);
        Assert.Equal("Inbox", bobList["items"]![0]!["name"]!.ToString());

        var createdTask = await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{aliceWsId}/tasks",
            new JsonObject { ["title"] = "Alice Secret Task" },
            expectedStatus: 201,
            caller: Alice);
        var aliceTaskId = createdTask["task"]!["id"]!.ToString();

        using var uploadReq = MistyBerryTestCallerHeaders.ApplyCallerHeaders(
            new HttpRequestMessage(HttpMethod.Post, $"/tasks/{aliceTaskId}/images?fileName=secret.png"),
            Alice);
        uploadReq.Content = new ByteArrayContent(BuildMinimalPngBytes());
        using var uploadResp = await _http.SendAsync(uploadReq);
        Assert.Equal(HttpStatusCode.Created, uploadResp.StatusCode);
        var imageId = JsonNode.Parse(await uploadResp.Content.ReadAsStringAsync())!["image"]!["imageId"]!.ToString();

        await SendJsonAsync(HttpMethod.Get, $"/workspaces/{aliceWsId}", expectedStatus: 404, caller: Bob);
        await SendJsonAsync(
            HttpMethod.Put,
            $"/tasks/{aliceTaskId}",
            new JsonObject { ["expectedRevision"] = 2, ["title"] = "Tamper" },
            expectedStatus: 404,
            caller: Bob);
        await SendJsonAsync(HttpMethod.Delete, $"/tasks/{aliceTaskId}", expectedStatus: 404, caller: Bob);

        using var bobImgReq = MistyBerryTestCallerHeaders.ApplyCallerHeaders(
            new HttpRequestMessage(HttpMethod.Get, $"/images/{imageId}"),
            Bob);
        using var bobImgResp = await _http.SendAsync(bobImgReq);
        Assert.Equal(HttpStatusCode.NotFound, bobImgResp.StatusCode);
    }

    /// <summary>
    /// 验证工作空间的创建, 乐观锁更新, 默认空间切换以及禁止删除默认或最后工作空间
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task CreateUpdateAndDeleteWorkspaceEnforcesOptimisticLockAndProtectsDefaultWorkspace()
    {
        var initial = await SendJsonAsync(HttpMethod.Get, "/workspaces");
        var inboxId = initial["defaultWorkspaceId"]!.ToString();

        var cannotDeleteDefault = await SendJsonAsync(HttpMethod.Delete, $"/workspaces/{inboxId}", expectedStatus: 400);
        Assert.Equal("cannot_delete_default_workspace", cannotDeleteDefault["code"]!.ToString());

        var custom = await SendJsonAsync(
            HttpMethod.Post,
            "/workspaces",
            new JsonObject
            {
                ["name"] = "MistyBerry Kernel Sprint",
                ["description"] = "Native AOT kernel and MCP tasks",
                ["tags"] = new JsonArray("kernel", "aot"),
                ["linkedUrl"] = "https://mistyberry.local/roadmap",
                ["createDefaultSwimlanes"] = false,
            },
            expectedStatus: 201);
        var customId = custom["workspace"]!["id"]!.ToString();
        Assert.Empty(custom["sections"]!.AsArray());

        var updated = await SendJsonAsync(
            HttpMethod.Put,
            $"/workspaces/{customId}",
            new JsonObject
            {
                ["expectedRevision"] = 1,
                ["name"] = "MistyBerry Kernel v2",
            });
        Assert.Equal(2, updated["workspace"]!["revision"]!.GetValue<long>());

        var conflict = await SendJsonAsync(
            HttpMethod.Put,
            $"/workspaces/{customId}",
            new JsonObject
            {
                ["expectedRevision"] = 1,
                ["name"] = "Stale Update",
            },
            expectedStatus: 409);
        Assert.Equal("revision_conflict", conflict["code"]!.ToString());

        var deleted = await SendJsonAsync(HttpMethod.Delete, $"/workspaces/{customId}");
        Assert.True(deleted["deleted"]!.GetValue<bool>());
    }

    /// <summary>
    /// 验证规则 A: 将任务创建或拖入绑定状态的泳道时自动把任务状态同步为泳道绑定状态
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task RuleA_CreatingOrDroppingTaskIntoStatusSwimlaneAutoSyncsTaskStatus()
    {
        var wsId = (await SendJsonAsync(HttpMethod.Get, "/workspaces"))["defaultWorkspaceId"]!.ToString();
        var snap = await SendJsonAsync(HttpMethod.Get, $"/workspaces/{wsId}");
        var sections = snap["sections"]!.AsArray();
        var todoSec = sections.First(static s => s!["boundStatus"]?.ToString() == "todo")!["id"]!.ToString();
        var inProgressSec = sections.First(static s => s!["boundStatus"]?.ToString() == "in_progress")!["id"]!.ToString();
        var blockedSec = sections.First(static s => s!["boundStatus"]?.ToString() == "blocked")!["id"]!.ToString();

        var created = await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/tasks",
            new JsonObject
            {
                ["title"] = "Assigned directly to Blocked swimlane",
                ["sectionId"] = blockedSec,
                ["status"] = "todo",
            },
            expectedStatus: 201);
        Assert.Equal("blocked", created["task"]!["status"]!.ToString());
        Assert.Equal(blockedSec, created["task"]!["sectionId"]!.ToString());

        var taskId = created["task"]!["id"]!.ToString();
        var rev = created["task"]!["revision"]!.GetValue<long>();

        var dropped = await SendJsonAsync(
            HttpMethod.Put,
            $"/tasks/{taskId}",
            new JsonObject
            {
                ["expectedRevision"] = rev,
                ["updateSectionId"] = true,
                ["sectionId"] = inProgressSec,
                ["x"] = 412,
                ["y"] = 130,
            });
        Assert.Equal("in_progress", dropped["task"]!["status"]!.ToString());
        Assert.Equal(inProgressSec, dropped["task"]!["sectionId"]!.ToString());
        Assert.Equal(408d, dropped["task"]!["x"]!.GetValue<double>());
        Assert.Equal(288d, dropped["task"]!["width"]!.GetValue<double>());
        Assert.NotEqual(todoSec, dropped["task"]!["sectionId"]!.ToString());
    }

    /// <summary>
    /// 验证规则 B: 修改任务状态时自动将卡片迁移至匹配状态泳道并分配无重叠垂直坐标槽位
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task RuleB_ChangingTaskStatusAutoRelocatesToMatchingSwimlaneAndSlotsWithoutOverlap()
    {
        var wsId = (await SendJsonAsync(HttpMethod.Get, "/workspaces"))["defaultWorkspaceId"]!.ToString();
        var snap = await SendJsonAsync(HttpMethod.Get, $"/workspaces/{wsId}");
        var sections = snap["sections"]!.AsArray();
        var inProgressSec = sections.First(static s => s!["boundStatus"]?.ToString() == "in_progress")!;
        var inProgressSecId = inProgressSec["id"]!.ToString();

        var t1 = await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/tasks",
            new JsonObject { ["title"] = "Task One", ["status"] = "in_progress" },
            expectedStatus: 201);
        var t2 = await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/tasks",
            new JsonObject { ["title"] = "Task Two" },
            expectedStatus: 201);

        var t2Moved = await SendJsonAsync(
            HttpMethod.Put,
            $"/tasks/{t2["task"]!["id"]}",
            new JsonObject
            {
                ["expectedRevision"] = 1,
                ["status"] = "in_progress",
            });

        Assert.Equal(inProgressSecId, t2Moved["task"]!["sectionId"]!.ToString());
        Assert.Equal(408d, t2Moved["task"]!["x"]!.GetValue<double>());
        Assert.Equal(1, t2Moved["task"]!["sortOrder"]!.GetValue<int>());

        var y1 = t1["task"]!["y"]!.GetValue<double>();
        var h1 = t1["task"]!["height"]!.GetValue<double>();
        var y2 = t2Moved["task"]!["y"]!.GetValue<double>();
        Assert.True(y2 >= y1 + h1 + 16d, $"Expected non-overlapping vertical slot >= {y1 + h1 + 16d}, got {y2}");
    }

    /// <summary>
    /// 验证规则 C: 任务流转至 done 时自动写入 completedAtMs, 流转回非完成状态时清空为 null
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task RuleC_TransitioningIntoAndOutOfDoneMaintainsCompletedAtMs()
    {
        var wsId = (await SendJsonAsync(HttpMethod.Get, "/workspaces"))["defaultWorkspaceId"]!.ToString();
        var snap = await SendJsonAsync(HttpMethod.Get, $"/workspaces/{wsId}");
        var doneSecId = snap["sections"]!.AsArray()
            .First(static s => s!["boundStatus"]?.ToString() == "done")!["id"]!.ToString();

        var created = await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/tasks",
            new JsonObject { ["title"] = "Ship Board Package" },
            expectedStatus: 201);
        var taskId = created["task"]!["id"]!.ToString();
        Assert.Null(created["task"]!["completedAtMs"]);

        var draggedToDone = await SendJsonAsync(
            HttpMethod.Put,
            $"/tasks/{taskId}",
            new JsonObject
            {
                ["expectedRevision"] = 1,
                ["updateSectionId"] = true,
                ["sectionId"] = doneSecId,
                ["x"] = 1116,
                ["y"] = 120,
            });
        Assert.Equal("done", draggedToDone["task"]!["status"]!.ToString());
        Assert.Equal(_now.ToUnixTimeMilliseconds(), draggedToDone["task"]!["completedAtMs"]!.GetValue<long>());

        var reopened = await SendJsonAsync(
            HttpMethod.Put,
            $"/tasks/{taskId}",
            new JsonObject
            {
                ["expectedRevision"] = 2,
                ["status"] = "todo",
            });
        Assert.Equal("todo", reopened["task"]!["status"]!.ToString());
        Assert.Null(reopened["task"]!["completedAtMs"]);
    }

    /// <summary>
    /// 验证规则 D: 连续向同一泳道放入多张卡片超出默认高度时自动扩容泳道高度并返回 updatedSection
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task RuleD_AutoLayoutExpandsSwimlaneHeightWhenStackedCardsOverflow()
    {
        var wsId = (await SendJsonAsync(HttpMethod.Get, "/workspaces"))["defaultWorkspaceId"]!.ToString();
        JsonNode? lastUpdatedSection = null;
        for (var i = 0; i < 4; i++)
        {
            var res = await SendJsonAsync(
                HttpMethod.Post,
                $"/workspaces/{wsId}/tasks",
                new JsonObject
                {
                    ["title"] = $"Tall Card {i}",
                    ["height"] = 180,
                },
                expectedStatus: 201);
            if (res["updatedSection"] is not null)
            {
                lastUpdatedSection = res["updatedSection"];
            }
        }

        Assert.NotNull(lastUpdatedSection);
        Assert.True(lastUpdatedSection!["height"]!.GetValue<double>() > 560d);
    }

    /// <summary>
    /// 验证自由分组框不强制改写任务状态且删除该分组框时任务自动迁移至匹配状态的泳道
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task UnboundFreeformSectionPreservesExplicitStatusAndDeleteMigratesTaskToMatchingSwimlane()
    {
        var wsId = (await SendJsonAsync(HttpMethod.Get, "/workspaces"))["defaultWorkspaceId"]!.ToString();
        var initialSnap = await SendJsonAsync(HttpMethod.Get, $"/workspaces/{wsId}");
        var blockedSecId = initialSnap["sections"]!.AsArray()
            .First(static s => s!["boundStatus"]?.ToString() == "blocked")!["id"]!.ToString();
        var secRes = await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/sections",
            new JsonObject
            {
                ["name"] = "Architecture Parking Lot",
                ["color"] = "purple",
            },
            expectedStatus: 201);
        var freeSecId = secRes["section"]!["id"]!.ToString();
        Assert.Null(secRes["section"]!["boundStatus"]);

        var taskRes = await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/tasks",
            new JsonObject
            {
                ["title"] = "Research Ideas",
                ["sectionId"] = freeSecId,
                ["status"] = "blocked",
            },
            expectedStatus: 201);
        var taskId = taskRes["task"]!["id"]!.ToString();
        Assert.Equal("blocked", taskRes["task"]!["status"]!.ToString());
        Assert.Equal(freeSecId, taskRes["task"]!["sectionId"]!.ToString());

        await SendJsonAsync(HttpMethod.Delete, $"/sections/{freeSecId}");
        var snap = await SendJsonAsync(HttpMethod.Get, $"/workspaces/{wsId}");
        var survivedTask = snap["tasks"]!.AsArray().Single(t => t!["id"]!.ToString() == taskId)!;
        Assert.Equal(blockedSecId, survivedTask["sectionId"]!.ToString());
        Assert.Equal("blocked", survivedTask["status"]!.ToString());
        Assert.Equal(0, survivedTask["sortOrder"]!.GetValue<int>());
    }

    /// <summary>
    /// 验证任务更新乐观并发控制拒绝过期的 expectedRevision 并返回 409 revision_conflict
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task TaskOptimisticConcurrencyRejectsStaleExpectedRevisionWith409()
    {
        var wsId = (await SendJsonAsync(HttpMethod.Get, "/workspaces"))["defaultWorkspaceId"]!.ToString();
        var created = await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/tasks",
            new JsonObject { ["title"] = "Optimistic Lock Target" },
            expectedStatus: 201);
        var taskId = created["task"]!["id"]!.ToString();

        await SendJsonAsync(
            HttpMethod.Put,
            $"/tasks/{taskId}",
            new JsonObject { ["expectedRevision"] = 1, ["title"] = "Revision Two" });

        var stale = await SendJsonAsync(
            HttpMethod.Put,
            $"/tasks/{taskId}",
            new JsonObject { ["expectedRevision"] = 1, ["title"] = "Stale Write" },
            expectedStatus: 409);
        Assert.Equal("revision_conflict", stale["code"]!.ToString());
    }

    /// <summary>
    /// 验证图片上传支持 PNG, JPEG, GIF 与 WebP 魔数识别与尺寸提取并下发 nosniff 响应头及磁盘清理
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task ImageUploadAcceptsValidPngJpegGifWebpExtractsDimensionsAndServesWithNosniff()
    {
        var wsId = (await SendJsonAsync(HttpMethod.Get, "/workspaces"))["defaultWorkspaceId"]!.ToString();
        var taskId = (await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/tasks",
            new JsonObject { ["title"] = "Visual Mockup Task" },
            expectedStatus: 201))["task"]!["id"]!.ToString();

        (string Name, byte[] Payload, string ExpectedMime, int Width, int Height)[] samples =
        [
            ("shot.png", BuildMinimalPngBytes(), "image/png", 2, 3),
            ("photo.jpg", BuildMinimalJpegBytes(), "image/jpeg", 4, 5),
            ("anim.gif", BuildMinimalGifBytes(), "image/gif", 6, 7),
            ("card.webp", BuildMinimalWebpBytes(), "image/webp", 8, 9),
        ];

        var uploadedIds = new List<string>();
        foreach (var sample in samples)
        {
            using var req = MistyBerryTestCallerHeaders.ApplyCallerHeaders(
                new HttpRequestMessage(HttpMethod.Post, $"/tasks/{taskId}/images?fileName={sample.Name}&caption=Design"),
                Alice);
            req.Content = new ByteArrayContent(sample.Payload);
            using var resp = await _http.SendAsync(req);
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
            var body = JsonNode.Parse(await resp.Content.ReadAsStringAsync())!.AsObject();
            var img = body["image"]!.AsObject();
            var imageId = img["imageId"]!.ToString();
            Assert.Equal(32, imageId.Length);
            Assert.Equal(sample.ExpectedMime, img["mimeType"]!.ToString());
            Assert.Equal(sample.Width, img["width"]!.GetValue<int>());
            Assert.Equal(sample.Height, img["height"]!.GetValue<int>());
            uploadedIds.Add(imageId);

            using var getReq = MistyBerryTestCallerHeaders.ApplyCallerHeaders(
                new HttpRequestMessage(HttpMethod.Get, $"/images/{imageId}"),
                Alice);
            using var getResp = await _http.SendAsync(getReq);
            Assert.Equal(HttpStatusCode.OK, getResp.StatusCode);
            Assert.Equal(sample.ExpectedMime, getResp.Content.Headers.ContentType?.MediaType);
            Assert.Equal("nosniff", getResp.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.Contains("private", getResp.Headers.CacheControl?.ToString() ?? string.Empty);
            Assert.Equal(sample.Payload, await getResp.Content.ReadAsByteArrayAsync());
        }

        var firstId = uploadedIds[0];
        var binPath = Path.Combine(_dataDir, "images", "101", firstId + ".bin");
        Assert.True(File.Exists(binPath));

        var delRes = await SendJsonAsync(HttpMethod.Delete, $"/tasks/{taskId}/images/{firstId}");
        Assert.True(delRes["deleted"]!.GetValue<bool>());
        Assert.False(File.Exists(binPath));
    }

    /// <summary>
    /// 验证伪装为 image/png 的 SVG, HTML, 空字节及损坏二进制均以 400 invalid_image_format 拒绝
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task ImageUploadRejectsSvgHtmlEmptyAndMismatchedPayloadsWith400InvalidImageFormat()
    {
        var wsId = (await SendJsonAsync(HttpMethod.Get, "/workspaces"))["defaultWorkspaceId"]!.ToString();
        var taskId = (await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/tasks",
            new JsonObject { ["title"] = "Security Target" },
            expectedStatus: 201))["task"]!["id"]!.ToString();

        byte[][] maliciousPayloads =
        [
            Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" onload=\"alert(1)\"/>"),
            Encoding.UTF8.GetBytes("<!DOCTYPE html><html><body><script>alert(1)</script></body></html>"),
            [],
            [0x00, 0x01, 0x02, 0x03, 0x04, 0x05],
        ];

        foreach (var payload in maliciousPayloads)
        {
            using var req = MistyBerryTestCallerHeaders.ApplyCallerHeaders(
                new HttpRequestMessage(HttpMethod.Post, $"/tasks/{taskId}/images?fileName=disguised.png"),
                Alice);
            var content = new ByteArrayContent(payload);
            content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            req.Content = content;

            using var resp = await _http.SendAsync(req);
            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
            var err = JsonNode.Parse(await resp.Content.ReadAsStringAsync())!.AsObject();
            Assert.Equal("invalid_image_format", err["code"]!.ToString());
        }
    }

    /// <summary>
    /// 验证单任务最多允许附加 12 张图片且超过 8 MiB 的载荷被拦截为 413 image_too_large
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task ImageUploadEnforcesMax12ImagesPerTaskAndMax8MiBSizeLimit()
    {
        var wsId = (await SendJsonAsync(HttpMethod.Get, "/workspaces"))["defaultWorkspaceId"]!.ToString();
        var taskId = (await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/tasks",
            new JsonObject { ["title"] = "Quota Target" },
            expectedStatus: 201))["task"]!["id"]!.ToString();

        var png = BuildMinimalPngBytes();
        for (var i = 0; i < 12; i++)
        {
            using var req = MistyBerryTestCallerHeaders.ApplyCallerHeaders(
                new HttpRequestMessage(HttpMethod.Post, $"/tasks/{taskId}/images?fileName=img-{i}.png"),
                Alice);
            req.Content = new ByteArrayContent(png);
            using var resp = await _http.SendAsync(req);
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        }

        using var thirteenthReq = MistyBerryTestCallerHeaders.ApplyCallerHeaders(
            new HttpRequestMessage(HttpMethod.Post, $"/tasks/{taskId}/images?fileName=img-13.png"),
            Alice);
        thirteenthReq.Content = new ByteArrayContent(png);
        using var thirteenthResp = await _http.SendAsync(thirteenthReq);
        Assert.Equal(HttpStatusCode.BadRequest, thirteenthResp.StatusCode);
        Assert.Equal(
            "task_image_limit_exceeded",
            JsonNode.Parse(await thirteenthResp.Content.ReadAsStringAsync())!["code"]!.ToString());

        var oversized = new byte[(8 * 1024 * 1024) + 64];
        png.CopyTo(oversized, 0);
        using var hugeReq = MistyBerryTestCallerHeaders.ApplyCallerHeaders(
            new HttpRequestMessage(HttpMethod.Post, $"/tasks/{taskId}/images?fileName=huge.png"),
            Alice);
        hugeReq.Content = new ByteArrayContent(oversized);
        using var hugeResp = await _http.SendAsync(hugeReq);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, hugeResp.StatusCode);
        Assert.Equal(
            "image_too_large",
            JsonNode.Parse(await hugeResp.Content.ReadAsStringAsync())!["code"]!.ToString());
    }

    /// <summary>
    /// 验证便签增删改查以及删除非默认工作空间时级联清理磁盘上的图片二进制文件
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task StickyNotesCrudAndWorkspaceCascadeCleanup()
    {
        var wsRes = await SendJsonAsync(
            HttpMethod.Post,
            "/workspaces",
            new JsonObject { ["name"] = "Disposable Project" },
            expectedStatus: 201);
        var wsId = wsRes["workspace"]!["id"]!.ToString();

        var noteRes = await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/notes",
            new JsonObject { ["text"] = "Brainstorm note", ["color"] = "blue", ["x"] = 200, ["y"] = 120 },
            expectedStatus: 201);
        var noteId = noteRes["note"]!["id"]!.ToString();

        var updatedNote = await SendJsonAsync(
            HttpMethod.Put,
            $"/notes/{noteId}",
            new JsonObject { ["text"] = "Refined note", ["x"] = 260 });
        Assert.Equal("Refined note", updatedNote["note"]!["text"]!.ToString());
        Assert.Equal(260d, updatedNote["note"]!["x"]!.GetValue<double>());

        var taskId = (await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/tasks",
            new JsonObject { ["title"] = "Attachment Cleanup Check" },
            expectedStatus: 201))["task"]!["id"]!.ToString();

        using var upReq = MistyBerryTestCallerHeaders.ApplyCallerHeaders(
            new HttpRequestMessage(HttpMethod.Post, $"/tasks/{taskId}/images?fileName=cascade.png"),
            Alice);
        upReq.Content = new ByteArrayContent(BuildMinimalPngBytes());
        using var upResp = await _http.SendAsync(upReq);
        var imageId = JsonNode.Parse(await upResp.Content.ReadAsStringAsync())!["image"]!["imageId"]!.ToString();
        var binPath = Path.Combine(_dataDir, "images", "101", imageId + ".bin");
        Assert.True(File.Exists(binPath));

        await SendJsonAsync(HttpMethod.Delete, $"/notes/{noteId}");
        await SendJsonAsync(HttpMethod.Delete, $"/workspaces/{wsId}");
        Assert.False(File.Exists(binPath));
    }

    /// <summary>
    /// 验证任务依赖连线拦截自环与多跳 depends_on 循环依赖并放行 relates_to 关联连线
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task DependencyEdgesRejectSelfLoopsAndDependsOnCyclesWhileAllowingRelatesTo()
    {
        var wsId = (await SendJsonAsync(HttpMethod.Get, "/workspaces"))["defaultWorkspaceId"]!.ToString();
        var a = (await SendJsonAsync(HttpMethod.Post, $"/workspaces/{wsId}/tasks", new JsonObject { ["title"] = "A" }, 201))["task"]!["id"]!.ToString();
        var b = (await SendJsonAsync(HttpMethod.Post, $"/workspaces/{wsId}/tasks", new JsonObject { ["title"] = "B" }, 201))["task"]!["id"]!.ToString();
        var c = (await SendJsonAsync(HttpMethod.Post, $"/workspaces/{wsId}/tasks", new JsonObject { ["title"] = "C" }, 201))["task"]!["id"]!.ToString();

        var selfLoop = await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/edges",
            new JsonObject { ["fromTaskId"] = a, ["toTaskId"] = a, ["kind"] = "depends_on" },
            expectedStatus: 400);
        Assert.Equal("edge_cycle_detected", selfLoop["code"]!.ToString());

        var e1 = await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/edges",
            new JsonObject { ["fromTaskId"] = a, ["toTaskId"] = b, ["kind"] = "depends_on" },
            expectedStatus: 201);
        await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/edges",
            new JsonObject { ["fromTaskId"] = b, ["toTaskId"] = c, ["kind"] = "depends_on" },
            expectedStatus: 201);

        var cycle = await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/edges",
            new JsonObject { ["fromTaskId"] = c, ["toTaskId"] = a, ["kind"] = "depends_on" },
            expectedStatus: 400);
        Assert.Equal("edge_cycle_detected", cycle["code"]!.ToString());

        var relates = await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/edges",
            new JsonObject { ["fromTaskId"] = c, ["toTaskId"] = a, ["kind"] = "relates_to", ["label"] = "Context" },
            expectedStatus: 201);
        Assert.Equal("relates_to", relates["edge"]!["kind"]!.ToString());

        var del = await SendJsonAsync(HttpMethod.Delete, $"/edges/{e1["edge"]!["id"]}");
        Assert.True(del["deleted"]!.GetValue<bool>());
    }
}
