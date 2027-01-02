using System.Text.Json;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using MistyBerry.AppSdk;
using MistyBerry.Sqlite;
using MistyBerry.AppSdk.Testing;
using MistyBerry.Mind.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace MistyBerry.Mind.Tests;

/// <summary>
/// 为主脑集成测试客户端提供零反射 JsonObject 源生成序列化上下文
/// </summary>
[JsonSerializable(typeof(JsonObject))]
internal sealed partial class MindTestJsonContext : JsonSerializerContext
{
}

/// <summary>
/// 模拟内核语音合成与音频转写网关的内存测试桩, 确保无网络零模型环境下确定性验证语音链路
/// </summary>
internal sealed class FakeMindSpeechBridge : IMindSpeechBridge
{
    /// <summary>
    /// 预设返回给客户端的语音转写文本
    /// </summary>
    public string NextTranscriptText { get; set; } = "查看当前系统脉搏与燃值";

    /// <summary>
    /// 是否模拟返回合成音频字节载荷
    /// </summary>
    public bool EmitMockAudio { get; set; } = true;

    /// <summary>
    /// 统计语音合成网关被调用的总次数
    /// </summary>
    public int SynthesizeCallCount { get; private set; }

    /// <summary>
    /// 返回模拟语音模型目录
    /// </summary>
    /// <param name="traceId">调用方链路标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>模拟语音目录快照</returns>
    public Task<MindSpeechCatalogDto> GetSpeechCatalogAsync(string? traceId, CancellationToken ct = default)
    {
        var catalog = new MindSpeechCatalogDto(
            [new MindSpeechModelInfoDto("mock-tts", "mock", "tts", [new MindVoiceOptionDto("alloy", "Alloy")])],
            [new MindSpeechModelInfoDto("mock-stt", "mock", "stt", [])]);
        return Task.FromResult(catalog);
    }

    /// <summary>
    /// 模拟受控语音合成并返回确定性音频 Base64
    /// </summary>
    /// <param name="input">合成请求参数</param>
    /// <param name="traceId">调用方链路标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>模拟音频输出或空值</returns>
    public Task<MindSpeechSynthesizeOutput?> TrySynthesizeAsync(
        MindSpeechSynthesizeInput input,
        string? traceId,
        CancellationToken ct = default)
    {
        SynthesizeCallCount++;
        if (!EmitMockAudio || string.IsNullOrWhiteSpace(input.Text))
        {
            return Task.FromResult<MindSpeechSynthesizeOutput?>(null);
        }

        var fakeWav = Convert.ToBase64String(Encoding.ASCII.GetBytes("RIFFmockWAVE"));
        var output = new MindSpeechSynthesizeOutput(
            "mock-tts",
            input.VoiceId ?? "alloy",
            "audio/wav",
            fakeWav,
            input.Text.Length,
            "0",
            12);
        return Task.FromResult<MindSpeechSynthesizeOutput?>(output);
    }

    /// <summary>
    /// 模拟受控语音转写并返回预设转写文本
    /// </summary>
    /// <param name="input">音频转写请求</param>
    /// <param name="traceId">调用方链路标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>确定性转写响应</returns>
    public Task<MindAudioTranscribeOutput> TranscribeAsync(
        MindAudioTranscribeInput input,
        string? traceId,
        CancellationToken ct = default)
    {
        return Task.FromResult(new MindAudioTranscribeOutput(
            "mock-stt",
            NextTranscriptText,
            input.Language ?? "zh",
            "0",
            25));
    }
}

/// <summary>
/// 通过真实回环宿主与嵌入式 SQLite 验证主脑一期离线零模型神经门控, 多模态文字语音对话, 立即遗忘与跨账号隔离
/// </summary>
public sealed partial class MindServerTests : IAsyncLifetime
{
    /// <summary>
    /// 当前测试用例独占的临时私有 mind.db 目录路径
    /// </summary>
    private readonly string _dataDir = Directory.CreateTempSubdirectory("hmind-test-").FullName;

    /// <summary>
    /// 可在单测中确定性推进的模拟 UTC 时钟
    /// </summary>
    private DateTimeOffset _now = new(2026, 12, 29, 14, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// 模拟前台用户 Alice 的网关身份
    /// </summary>
    private static readonly MistyBerryCallerIdentity Alice = new(101, "alice", 1001, false, false, "trace-alice");

    /// <summary>
    /// 模拟独立账号 Bob 的网关身份, 用于验证跨账号物理隔离
    /// </summary>
    private static readonly MistyBerryCallerIdentity Bob = new(202, "bob", 1002, false, false, "trace-bob");

    /// <summary>
    /// 内存内核 SDK 测试桩 (默认无网络且无任何外部大模型配置)
    /// </summary>
    private readonly FakeMistyBerryKernelSdkClient _sdk = new();

    /// <summary>
    /// 内存语音合成与转写测试桩
    /// </summary>
    private readonly FakeMindSpeechBridge _speech = new();

    /// <summary>
    /// 当前测试运行的 WebApplication 实例
    /// </summary>
    private WebApplication _app = null!;

    /// <summary>
    /// 连接回环端口的测试 HTTP 客户端
    /// </summary>
    private HttpClient _http = null!;

    /// <summary>
    /// 启动挂载真实 mind.db 迁移与网关鉴权的测试宿主
    /// </summary>
    /// <returns>初始化完成的异步任务</returns>
    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.SetMinimumLevel(LogLevel.Error);
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.AddMistyBerryApp(MindJsonContext.Default);
        builder.Services.AddSingleton(new MistyBerryAppRuntime(_dataDir, false, 256, "test"));
        builder.Services.AddSingleton<IMistyBerryKernelSdkClient>(_sdk);
        builder.Services.AddSingleton<IMindSpeechBridge>(_speech);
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
    /// 停止测试宿主并清理临时数据库目录
    /// </summary>
    /// <returns>释放完成的异步任务</returns>
    public async Task DisposeAsync()
    {
        _http.Dispose();
        if (_app is not null)
        {
            _app.Services.GetRequiredService<MindShutdownCoordinator>().SignalShutdown();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        if (Directory.Exists(_dataDir))
        {
            Directory.Delete(_dataDir, recursive: true);
        }
    }

    /// <summary>
    /// 发送带指定调用身份或后台委托令牌的 JSON 请求并校验 HTTP 状态码
    /// </summary>
    /// <param name="method">HTTP 方法</param>
    /// <param name="path">请求路径</param>
    /// <param name="body">可选 JSON 请求体</param>
    /// <param name="expectedStatus">期望状态码</param>
    /// <param name="caller">可选前台调用身份</param>
    /// <param name="includeCaller">是否注入前台身份头</param>
    /// <param name="delegatedToken">可选后台委托令牌头</param>
    /// <returns>解析后的响应 JsonObject</returns>
    private async Task<JsonObject> SendJsonAsync(
        HttpMethod method,
        string path,
        JsonObject? body = null,
        int expectedStatus = 200,
        MistyBerryCallerIdentity? caller = null,
        bool includeCaller = true,
        string? delegatedToken = null)
    {
        using var req = new HttpRequestMessage(method, path);
        req.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue("zh-CN"));
        if (includeCaller)
        {
            MistyBerryTestCallerHeaders.ApplyCallerHeaders(req, caller ?? Alice);
        }

        if (!string.IsNullOrWhiteSpace(delegatedToken))
        {
            req.Headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderDelegatedTaskToken, delegatedToken);
        }

        if (body is not null)
        {
            var json = body.ToJsonString();
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        using var resp = await _http.SendAsync(req);
        var raw = await resp.Content.ReadAsStringAsync();
        Assert.True(
            (int)resp.StatusCode == expectedStatus,
            $"Expected HTTP {expectedStatus} for {method} {path}, got {(int)resp.StatusCode}: {raw}");

        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        return JsonNode.Parse(raw)?.AsObject() ?? [];
    }

    /// <summary>
    /// 验证旧库备份恢复, 迁移中断回滚, 重启核验和历史演练游标修复
    /// </summary>
    /// <returns>私库升级与恢复任务</returns>
    [Fact]
    public async Task UpgradeFromFirstSchema_IsAtomicAndRestorable()
    {
        var path = Path.Combine(_dataDir, "upgrade.db");
        var backup = Path.Combine(_dataDir, "backup.db");
        var migrations = SqliteEmbeddedMigrations.LoadFromAssembly(typeof(MindStore).Assembly, "MistyBerry.Mind.Server.Migrations.");
        await using (var original = new SqliteDatabase(path))
        {
            await original.ApplyMigrationsAsync([migrations[0]]);
            await original.ExecuteWriteAsync("""
                INSERT INTO mind_accounts(account_id,auth_generation,created_at_ms,updated_at_ms) VALUES(101,9,1,1);
                INSERT INTO mind_memories(memory_id,account_id,kind,title,content,source_ref,created_at_ms,updated_at_ms)
                    VALUES('mine',101,'fact','manual','saved','manual-crystal',1,1);
                INSERT INTO mind_soma_cursors VALUES(101,'os.health.storage',1800000000000,1);
                """);
        }
        File.Copy(path, backup);
        await using (var upgrade = new SqliteDatabase(path))
        {
            var broken = migrations[1] with { Sql = migrations[1].Sql + " INSERT INTO absent_table VALUES (1);" };
            await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() => upgrade.ApplyMigrationsAsync([migrations[0], broken]));
            Assert.Equal(1, await upgrade.QueryScalarInt64Async("SELECT count(*) FROM mind_soma_cursors"));
            await upgrade.ApplyMigrationsAsync(migrations);
            await upgrade.ApplyMigrationsAsync(migrations);
            Assert.Equal(0, await upgrade.QueryScalarInt64Async("SELECT count(*) FROM mind_soma_cursors"));
            Assert.Equal("saved", Assert.Single(await new MindStore(upgrade).ListMemoriesAsync(101, false)).Content);
        }
        await using var restored = new SqliteDatabase(backup);
        await restored.ApplyMigrationsAsync([migrations[0]]);
        Assert.Equal(1, await restored.QueryScalarInt64Async("SELECT count(*) FROM mind_memories WHERE auth_generation=1"));
    }

    /// <summary>
    /// 核对断连前后投递键稳定, 快照和决定事件重复到达只影响一次主动度
    /// </summary>
    /// <returns>持久队列与游标恢复验证任务</returns>
    [Fact]
    public async Task LostProposalResponseAndExpiredCursor_ReconcileOnce()
    {
        var db = _app.Services.GetRequiredService<SqliteDatabase>();
        var store = _app.Services.GetRequiredService<MindStore>();
        var id = Alice.AccountId;
        var ct = CancellationToken.None;
        var alarm = new MindSomaEventInput(89, "os.health.storage", "os.health.storage", 3, 3);
        await store.EvaluateAndCommitEventAsync(id, alarm, false);
        var first = Assert.Single(await store.PendingAsync(id, ct));
        Assert.Equal("soma:89", first.Request.DedupeKey);
        var restarted = new MindStore(db, () => _now);
        Assert.Equal(first, Assert.Single(await restarted.PendingAsync(id, ct)));
        var proposal = new MistyBerrySdkCompanionProposalDto("cmp_a", "mistyberry-mind", first.Request.DedupeKey,
            "warning", "title", "summary", null, null, "pending", null, 0, 1234, null);
        await restarted.ConfirmAsync(id, 89, proposal, ct);
        Assert.Empty(await restarted.PendingAsync(id, ct));
        await restarted.RecoverAsync(id, [proposal with { Status = "rejected" }], ct);
        var replay = await restarted.EvaluateAndCommitEventAsync(id, alarm, false);
        Assert.Equal("duplicate_ignored", replay.Outcome);
        Assert.Equal(89, replay.PhysicalGate.LastEventCursor);
        var decided = await restarted.EvaluateAndCommitEventAsync(id,
            new MindSomaEventInput(90, "os.companion.decided", "decision", 0, 0), false, ct, ("cmp_a", "rejected"));
        Assert.Equal(90, decided.PhysicalGate.LastEventCursor);
        Assert.Equal(1, await db.QueryScalarInt64Async("SELECT count(*) FROM mind_persona_profiles WHERE abs(drift_proactivity+0.02)<0.001"));
        _now = _now.AddHours(2);
        var repeat = await restarted.EvaluateAndCommitEventAsync(id, alarm with { EventId = 91 }, false);
        Assert.Equal("grounded_suppressed", repeat.Outcome);
        Assert.Empty(await restarted.PendingAsync(id, ct));
    }

    /// <summary>
    /// 模拟事件不污染正式游标, 撤权只清派生数据且多次拒绝不反复递增代次
    /// </summary>
    /// <returns>授权和上下文筛选验证任务</returns>
    [Fact]
    public async Task Revocation_PreservesOriginalsAndExcludesPrivateContext()
    {
        var store = _app.Services.GetRequiredService<MindStore>();
        var id = Alice.AccountId;
        await SendJsonAsync(HttpMethod.Post, "/soma/events", new JsonObject
        {
            ["eventId"] = _now.ToUnixTimeMilliseconds(), ["topic"] = "os.health.storage",
            ["dedupeKey"] = "drill", ["severityStep"] = 3,
        });
        var ct = CancellationToken.None;
        Assert.Equal(0, (await store.GetSomaSnapshotAsync(id, false)).Gate.LastEventCursor);
        Assert.Empty(await store.PendingAsync(id, ct));
        await store.SyncLeaseAsync(id, 1, ct);
        await store.UpsertMemoryAsync(id, new("fact", "manual", "mine"), "manual-crystal", false);
        await store.UpsertMemoryAsync(id, new("fact", "private", "secret", "local_only"), "explicit-chat", false);
        await store.UpsertMemoryAsync(id, new("fact", "derived", "source"), "media:asset", false);
        await store.SyncLeaseAsync(id, -1, ct);
        await store.SyncLeaseAsync(id, -1, ct);
        Assert.Equal(2, (await store.EnsureAccountInitializedAsync(id, false)).Generation);
        var items = await store.ListMemoriesAsync(id, false);
        Assert.Equal(2, items.Length);
        var command = await SendJsonAsync(HttpMethod.Post, "/turns", new JsonObject
        {
            ["text"] = "记住：白板照片仅供本人使用", ["inputModality"] = "text",
        });
        Assert.Empty(command["assistantTurn"]!["screenCards"]!.AsArray());
        Assert.Empty(MindCortexService.SelectContext(items, "unrelated"));
        Assert.Equal("mine", Assert.Single(MindCortexService.SelectContext(items, "manual private")).Content);
    }

    /// <summary>
    /// 验证离线零模型条件下 Soma 事件游标去重, 击穿后 70% 报告释压, 受体不应期, 去皮归零与撤权代次清理
    /// </summary>
    /// <returns>验证完成的异步任务</returns>
    [Fact]
    public async Task OfflineZeroModelSomaSweep_DeduplicatesCursorRefractoryReliefTareAndRevocation()
    {
        var overview = await SendJsonAsync(HttpMethod.Get, "/overview?localHour=14");
        Assert.Equal(101L, overview["accountId"]!.GetValue<long>());

        var store = _app.Services.GetRequiredService<MindStore>();
        // 1. 首次注入高阶存储异常事件: 击穿 75% 动作电位并立刻执行 70% 报告释压
        var first = JsonSerializer.SerializeToNode(await store.EvaluateAndCommitEventAsync(
            Alice.AccountId, new MindSomaEventInput(501, "os.health.storage", "disk:nvme0n1", 3, 1.2, "SMART wear warning"), false),
            MindJsonContext.Default.MindSomaEvaluationResponse)!;
        Assert.Equal("breakdown_proposed", first["outcome"]!.GetValue<string>());
        Assert.Equal(501L, first["physicalGate"]!["lastEventCursor"]!.GetValue<long>());

        var faultAfterRelief = first["modulators"]!.AsArray()
            .Select(static n => n!.AsObject())
            .Single(static m => m["key"]!.GetValue<string>() == "FaultSpike");
        Assert.True(faultAfterRelief["value"]!.GetValue<double>() < 0.75);

        // 2. 相同或更旧 eventId 回放: 原子幂等丢弃, 绝不二次累加调质
        var replay = JsonSerializer.SerializeToNode(await store.EvaluateAndCommitEventAsync(
            Alice.AccountId, new MindSomaEventInput(501, "os.health.storage", "disk:nvme0n1", 3, 1.2), false),
            MindJsonContext.Default.MindSomaEvaluationResponse)!;
        Assert.Equal("duplicate_ignored", replay["outcome"]!.GetValue<string>());

        // 3. 20 分钟不应期内同阶梯新事件: 推进游标但受不应期静默抑制
        var refractory = JsonSerializer.SerializeToNode(await store.EvaluateAndCommitEventAsync(
            Alice.AccountId, new MindSomaEventInput(502, "os.health.storage", "disk:nvme0n1", 3, 1.25), false),
            MindJsonContext.Default.MindSomaEvaluationResponse)!;
        Assert.Equal("cooldown_suppressed", refractory["outcome"]!.GetValue<string>());
        Assert.Equal(502L, refractory["physicalGate"]!["lastEventCursor"]!.GetValue<long>());

        // 4. 用户点击拒绝或接地去皮 (Ground/Tare): 相同基线下推进时间后也不再重复打扰
        var grounded = await SendJsonAsync(HttpMethod.Post, "/soma/ground", new JsonObject
        {
            ["modulatorKey"] = "FaultSpike",
            ["dedupeKey"] = "disk:nvme0n1",
            ["note"] = "user_tare",
        });
        Assert.Equal("grounded", grounded["outcome"]!.GetValue<string>());

        _now = _now.AddMinutes(30);
        var taredSuppress = JsonSerializer.SerializeToNode(await store.EvaluateAndCommitEventAsync(
            Alice.AccountId, new MindSomaEventInput(503, "os.health.storage", "disk:nvme0n1", 3, 1.0), false),
            MindJsonContext.Default.MindSomaEvaluationResponse)!;
        Assert.Equal("grounded_suppressed", taredSuppress["outcome"]!.GetValue<string>());

        // 5. 撤销授权并递增代次: 立即剥离随笔引用标签且递增 auth_generation
        await store.SyncLeaseAsync(Alice.AccountId, -1, CancellationToken.None);
        var (nextGen, _) = await store.EnsureAccountInitializedAsync(Alice.AccountId, prefersEnglish: false);
        Assert.Equal(2, nextGen);
    }

    /// <summary>
    /// 验证第 0 层物理断路反射在燃值跌破 25% 枯水线时强制压降最大输出 Token 并禁止派生子代理
    /// </summary>
    /// <returns>验证完成的异步任务</returns>
    [Fact]
    public async Task VitalFluxBelow25Percent_EnforcesPhysicalTokenThrottleAndBlocksSubagentDispatch()
    {
        _ = await SendJsonAsync(HttpMethod.Get, "/overview?localHour=14");
        var store = _app.Services.GetRequiredService<MindStore>();

        // 模拟今日预算近乎耗尽: 总额度 2.00 USD, 仅剩 0.05 USD (2.5% < 25%) 且 CPU 高负载
        await store.SyncVitalFluxFromPulseAsync(
            Alice.AccountId,
            96.0,
            88.0,
            0.05m,
            2.00m);

        var (modulators, gate) = await store.GetSomaSnapshotAsync(Alice.AccountId, prefersEnglish: false, "active", 14);
        var vital = modulators.Single(static m => m.Key == "VitalFlux");
        Assert.True(vital.Value < 0.25);
        Assert.True(gate.Throttled);
        Assert.Equal(384, gate.EffectiveMaxOutputTokens);
        Assert.False(gate.AllowSubagentDispatch);
    }

    /// <summary>
    /// 验证文字与语音双模对话, 记忆写入与彻底遗忘, 两句精炼语音结论拆分, 深夜声学宵禁及跨账号零越权隔离
    /// </summary>
    /// <returns>验证完成的异步任务</returns>
    [Fact]
    public async Task MultimodalTextAndVoiceTurns_SupportMemoryCommandsSpokenBriefEtiquetteCurfewAndAccountIsolation()
    {
        // 1. 无调用方身份或携带后台只读委托令牌直连前台接口必须拒绝 (401/403)
        _ = await SendJsonAsync(HttpMethod.Get, "/overview", expectedStatus: 401, includeCaller: false);
        _ = await SendJsonAsync(
            HttpMethod.Post,
            "/turns",
            new JsonObject { ["text"] = "测试" },
            expectedStatus: 403,
            delegatedToken: "bg-task-token");

        // 2. 文字对话直接写入记忆指令 ("记住：...")
        var rememberTurn = await SendJsonAsync(HttpMethod.Post, "/turns", new JsonObject
        {
            ["text"] = "记住：合并主干前必须运行全量 AOT 与 Roslyn 门禁",
            ["inputModality"] = "text",
            ["speakReply"] = false,
            ["clientLocalHour"] = 15,
        });
        Assert.Contains("透明记忆水晶墙", rememberTurn["assistantTurn"]!["content"]!.GetValue<string>());

        var aliceOverview = await SendJsonAsync(HttpMethod.Get, "/overview?localHour=15", caller: Alice);
        Assert.Single(aliceOverview["memories"]!.AsArray());

        // 3. 跨账号物理隔离: Bob 看不到 Alice 的记忆与对话
        var bobOverview = await SendJsonAsync(HttpMethod.Get, "/overview?localHour=15", caller: Bob);
        Assert.Empty(bobOverview["memories"]!.AsArray());

        // 4. 深夜声学宵禁 (02:00): 普通文字对话即使请求语音也默认静默字幕, 不调用语音合成
        var synthBeforeCurfew = _speech.SynthesizeCallCount;
        var curfewTextTurn = await SendJsonAsync(HttpMethod.Post, "/turns", new JsonObject
        {
            ["text"] = "铺开研发双屏验收台",
            ["inputModality"] = "text",
            ["speakReply"] = true,
            ["clientLocalHour"] = 2,
        });
        Assert.True(curfewTextTurn["curfewSuppressedAudio"]!.GetValue<bool>());
        Assert.Equal(synthBeforeCurfew, _speech.SynthesizeCallCount);
        Assert.NotEmpty(curfewTextTurn["assistantTurn"]!["screenCards"]!.AsArray());

        // 5. 主动语音按键对话 (inputModality = "voice"): 即使深夜也正常返回 0.5s 前奏标记与精炼合成语音
        var activeVoiceTurn = await SendJsonAsync(HttpMethod.Post, "/turns", new JsonObject
        {
            ["text"] = "查看当前系统脉搏与燃值",
            ["inputModality"] = "voice",
            ["speakReply"] = true,
            ["clientLocalHour"] = 2,
        });
        Assert.False(activeVoiceTurn["curfewSuppressedAudio"]!.GetValue<bool>());
        Assert.True(activeVoiceTurn["preludeRequired"]!.GetValue<bool>());
        Assert.False(string.IsNullOrWhiteSpace(activeVoiceTurn["audioBase64"]?.GetValue<string>()));

        // 6. 语音转写网关与两句精炼语音结论剥离代码块校验
        var sttRes = await SendJsonAsync(HttpMethod.Post, "/speech/transcribe", new JsonObject
        {
            ["audioBase64"] = Convert.ToBase64String(Encoding.ASCII.GetBytes("RIFFtest")),
            ["mimeType"] = "audio/wav",
            ["language"] = "zh",
        });
        Assert.Equal("查看当前系统脉搏与燃值", sttRes["text"]!.GetValue<string>());

        var longReply = "鉴权补丁已在隔离工作树通过校验。建议立即铺开左右双屏审阅差异。\n```diff\n+ var ok = true;\n```\n第三句补充说明不应被嘴朗读出来。";
        var brief = MindCortexService.ExtractSpokenBrief(longReply, false);
        Assert.DoesNotContain("```", brief);
        Assert.DoesNotContain("第三句", brief);

        // 7. 文字指令立即遗忘 ("忘掉：..."): 永久物理清除记忆条目
        _ = await SendJsonAsync(HttpMethod.Post, "/turns", new JsonObject
        {
            ["text"] = "忘掉：AOT",
            ["inputModality"] = "text",
            ["speakReply"] = false,
            ["clientLocalHour"] = 15,
        });
        var afterForget = await SendJsonAsync(HttpMethod.Get, "/overview?localHour=15", caller: Alice);
        Assert.Empty(afterForget["memories"]!.AsArray());
    }

    /// <summary>
    /// 验证主脑不覆盖模型默认采样温度, 且继续保留模型, 对话上下文和单次输出上限
    /// </summary>
    [Fact]
    public void ChatRequestUsesModelDefaultTemperature()
    {
        var turn = new MindTurnDto("1", "chat", "user", "text", "previous", null, [], [], "api:test", 0, "0", 0, 1);
        var request = MindCortexService.BuildChatRequest("hello", "gpt-6.3-astra", "system",
            [turn, turn with { BrainCoreUsed = "offline", Content = "ignored" }], 256);
        Assert.Null(request.Temperature);
        Assert.Equal("gpt-6.3-astra", request.ModelLogicalName);
        Assert.Equal("hello", request.Prompt);
        Assert.Equal("system", request.SystemPrompt);
        Assert.Equal("previous", Assert.Single(request.Messages!).Content);
        Assert.Equal(256, request.MaxTokens);
    }

    /// <summary>
    /// 验证 CLI 候选引擎顺序列表优先尊重用户选定引擎并保留其余可用引擎作为自动故障转移备选
    /// </summary>
    /// <returns>验证完成的异步任务</returns>
    [Fact]
    public async Task CliEngineSelectionNeverSwitchesSubscription()
    {
        var updated = await SendJsonAsync(HttpMethod.Put, "/persona", new JsonObject
        {
            ["brainCoreMode"] = "hybrid",
            ["apiModelName"] = "gpt-6.3-astra",
            ["cliEngine"] = "codex",
        });
        Assert.Equal("hybrid", updated["brainCoreMode"]!.GetValue<string>());
        Assert.Equal("gpt-6.3-astra", updated["apiModelName"]!.GetValue<string>());
        Assert.Equal("codex", updated["cliEngine"]!.GetValue<string>());

        var ordered = MindCortexService.BuildOrderedCliCandidates("codex", ["agy", "codex"]);
        Assert.Equal(["codex"], ordered);
        Assert.Empty(MindCortexService.BuildOrderedCliCandidates("codex", ["agy"]));
    }
}
