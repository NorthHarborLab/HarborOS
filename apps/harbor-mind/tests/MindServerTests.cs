using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Harbor.AppSdk;
using Harbor.AppSdk.Testing;
using Harbor.Mind.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Harbor.Mind.Tests;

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
public sealed class MindServerTests : IAsyncLifetime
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
    private static readonly HarborCallerIdentity Alice = new(101, "alice", 1001, false, false, "trace-alice");

    /// <summary>
    /// 模拟独立账号 Bob 的网关身份, 用于验证跨账号物理隔离
    /// </summary>
    private static readonly HarborCallerIdentity Bob = new(202, "bob", 1002, false, false, "trace-bob");

    /// <summary>
    /// 内存内核 SDK 测试桩 (默认无网络且无任何外部大模型配置)
    /// </summary>
    private readonly FakeHarborKernelSdkClient _sdk = new();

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
        builder.AddHarborApp(MindJsonContext.Default);
        builder.Services.AddSingleton(new HarborAppRuntime(_dataDir, false, 256, "test"));
        builder.Services.AddSingleton<IHarborKernelSdkClient>(_sdk);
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
        HarborCallerIdentity? caller = null,
        bool includeCaller = true,
        string? delegatedToken = null)
    {
        using var req = new HttpRequestMessage(method, path);
        req.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue("zh-CN"));
        if (includeCaller)
        {
            HarborTestCallerHeaders.ApplyCallerHeaders(req, caller ?? Alice);
        }

        if (!string.IsNullOrWhiteSpace(delegatedToken))
        {
            req.Headers.TryAddWithoutValidation(HarborAppHost.HeaderDelegatedTaskToken, delegatedToken);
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
    /// 验证离线零模型条件下 Soma 事件游标去重, 击穿后 70% 报告释压, 受体不应期, 去皮归零与撤权代次清理
    /// </summary>
    /// <returns>验证完成的异步任务</returns>
    [Fact]
    public async Task OfflineZeroModelSomaSweep_DeduplicatesCursorRefractoryReliefTareAndRevocation()
    {
        var overview = await SendJsonAsync(HttpMethod.Get, "/overview?localHour=14");
        Assert.Equal(101L, overview["accountId"]!.GetValue<long>());

        // 1. 首次注入高阶存储异常事件: 击穿 75% 动作电位并立刻执行 70% 报告释压
        var first = await SendJsonAsync(HttpMethod.Post, "/soma/events", new JsonObject
        {
            ["eventId"] = 501,
            ["topic"] = "os.health.storage",
            ["dedupeKey"] = "disk:nvme0n1",
            ["severityStep"] = 3,
            ["metricValue"] = 1.2,
            ["summary"] = "SMART wear warning",
        });
        Assert.Equal("breakdown_proposed", first["outcome"]!.GetValue<string>());
        Assert.Equal(501L, first["physicalGate"]!["lastEventCursor"]!.GetValue<long>());

        var faultAfterRelief = first["modulators"]!.AsArray()
            .Select(static n => n!.AsObject())
            .Single(static m => m["key"]!.GetValue<string>() == "FaultSpike");
        Assert.True(faultAfterRelief["value"]!.GetValue<double>() < 0.75);

        // 2. 相同或更旧 eventId 回放: 原子幂等丢弃, 绝不二次累加调质
        var replay = await SendJsonAsync(HttpMethod.Post, "/soma/events", new JsonObject
        {
            ["eventId"] = 501,
            ["topic"] = "os.health.storage",
            ["dedupeKey"] = "disk:nvme0n1",
            ["severityStep"] = 3,
            ["metricValue"] = 1.2,
        });
        Assert.Equal("duplicate_ignored", replay["outcome"]!.GetValue<string>());

        // 3. 20 分钟不应期内同阶梯新事件: 推进游标但受不应期静默抑制
        var refractory = await SendJsonAsync(HttpMethod.Post, "/soma/events", new JsonObject
        {
            ["eventId"] = 502,
            ["topic"] = "os.health.storage",
            ["dedupeKey"] = "disk:nvme0n1",
            ["severityStep"] = 3,
            ["metricValue"] = 1.25,
        });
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
        var taredSuppress = await SendJsonAsync(HttpMethod.Post, "/soma/events", new JsonObject
        {
            ["eventId"] = 503,
            ["topic"] = "os.health.storage",
            ["dedupeKey"] = "disk:nvme0n1",
            ["severityStep"] = 3,
            ["metricValue"] = 1.0,
        });
        Assert.Equal("grounded_suppressed", taredSuppress["outcome"]!.GetValue<string>());

        // 5. 撤销授权并递增代次: 立即剥离随笔引用标签且递增 auth_generation
        var store = _app.Services.GetRequiredService<MindStore>();
        await store.RevokeAndAdvanceGenerationAsync(Alice.AccountId, newGeneration: 0);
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
    /// 验证 CLI 候选引擎顺序列表优先尊重用户选定引擎并保留其余可用引擎作为自动故障转移备选
    /// </summary>
    /// <returns>验证完成的异步任务</returns>
    [Fact]
    public async Task CliEngineOrderingAndPersonaModelSelection_PersistAndOrderFailoverCleanly()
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
        Assert.Equal(["codex", "agy"], ordered);
    }
}
