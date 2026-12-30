using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Harbor.AppSdk;

namespace Harbor.Mind.Server;

/// <summary>
/// 承载主脑脑壳与脑核解耦编排: 采集系统脉搏, 实施内外双语隔离, 调度 API/CLI 洁净室/离线规则并按声学礼仪拆分精炼语音与屏幕富卡片
/// </summary>
internal sealed partial class MindCortexService
{
 /// <summary>
 /// 精炼语音结论的最大字符上限 (严格遵循嘴只说两句精炼结论的声学礼仪)
 /// </summary>
    private const int MaxSpokenBriefChars = 128;

 /// <summary>
 /// 系统体征与模型引擎探测内存缓存有效期毫秒数, 避免每轮对话重复等待外部 CLI 余量采样
 /// </summary>
    private const long PulseCacheTtlMs = 45_000L;

 /// <summary>
 /// 按账号缓存最近一次系统体征与可用模型快照
 /// </summary>
    private readonly ConcurrentDictionary<long, MindSystemPulseDto> _pulseCache = new();

 /// <summary>
 /// 主脑私有 SQLite 存储层
 /// </summary>
    private readonly MindStore _store;

 /// <summary>
 /// 内核系统能力 SDK 客户端
 /// </summary>
    private readonly IHarborKernelSdkClient _sdk;

 /// <summary>
 /// 内核语音合成与转写桥接客户端
 /// </summary>
    private readonly IMindSpeechBridge _speech;

 /// <summary>
 /// 创建主脑统帅编排服务实例
 /// </summary>
 /// <param name="store">私有 mind.db 存储门控</param>
 /// <param name="sdk">内核 SDK 客户端</param>
 /// <param name="speech">受控语音桥接客户端</param>
    public MindCortexService(MindStore store, IHarborKernelSdkClient sdk, IMindSpeechBridge speech)
    {
        _store = store;
        _sdk = sdk;
        _speech = speech;
    }

 /// <summary>
 /// 按显式调用身份非阻塞采集宿主机体征, AI 预算, 可用对话模型与 CLI 引擎并同步更新燃值
 /// </summary>
 /// <param name="accountId">当前账号标识</param>
 /// <param name="traceId">可选前台链路追踪标识</param>
 /// <param name="delegatedToken">可选后台只读委托令牌</param>
 /// <param name="ct">取消令牌</param>
 /// <param name="forceRefresh">是否忽略短时缓存强制重采</param>
 /// <returns>脱敏后的系统本体感觉脉搏快照</returns>
    public async Task<MindSystemPulseDto> CollectSystemPulseAsync(
        long accountId,
        string? traceId,
        string? delegatedToken = null,
        CancellationToken ct = default,
        bool forceRefresh = false)
    {
        var nowMs = _store.NowMs();
        if (!forceRefresh &&
            _pulseCache.TryGetValue(accountId, out var cached) &&
            nowMs - cached.CollectedAtMs is >= 0 and < PulseCacheTtlMs &&
            (cached.AvailableApiModels.Length > 0 || cached.AvailableCliEngines.Length > 0 || string.IsNullOrWhiteSpace(traceId)))
        {
            return cached;
        }

        var client = !string.IsNullOrWhiteSpace(traceId)
            ? _sdk.WithCallerTrace(traceId)
            : (!string.IsNullOrWhiteSpace(delegatedToken) ? _sdk.WithDelegatedTask(delegatedToken) : _sdk);

        double cpu = 12.0;
        long memAvailMb = 8192;
        double? maxTemp = null;
        string spentUsd = "0";
        string remainingUsd = "2.00";
        decimal dailyLimit = 2.0m;
        decimal remDec = 2.0m;
        string presenceState = "active";
        var apiModels = new List<string>();
        var cliEngines = new List<string>();

        try
        {
            var pulse = await client.GetHostPulseAsync(ct).ConfigureAwait(false);
            cpu = Math.Round(pulse.CpuUsagePercent, 1);
            memAvailMb = Math.Max(0, pulse.MemoryAvailableBytes / (1024 * 1024));
            maxTemp = pulse.MaxThermalC;
        }
        catch (Exception ex) when (ex is HarborSdkException or HttpRequestException or IOException or InvalidOperationException)
        {
        }

        if (!string.IsNullOrWhiteSpace(traceId))
        {
            try
            {
                var models = await client.ListAiModelsAsync(ct).ConfigureAwait(false);
                foreach (var m in models.Items)
                {
                    if (!string.IsNullOrWhiteSpace(m.LogicalName) &&
                        !IsNonChatModelName(m.LogicalName, m.UpstreamModel))
                    {
                        apiModels.Add(m.LogicalName);
                    }
                }
            }
            catch (Exception ex) when (ex is HarborSdkException or HttpRequestException or IOException or InvalidOperationException)
            {
            }

            try
            {
                var engines = await client.ListAiCliEnginesAsync(refresh: false, ct).ConfigureAwait(false);
                foreach (var eng in engines.Items)
                {
                    if (eng.Available)
                    {
                        cliEngines.Add(eng.Engine);
                    }
                }
            }
            catch (Exception ex) when (ex is HarborSdkException or HttpRequestException or IOException or InvalidOperationException)
            {
            }
        }

        try
        {
            using var budgetCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            budgetCts.CancelAfter(TimeSpan.FromSeconds(2.5));
            var budget = await client.GetAiBudgetSummaryAsync(delegatedToken, budgetCts.Token).ConfigureAwait(false);
            spentUsd = budget.GlobalSpentTodayUsd;
            var primaryPolicy = budget.Policies.FirstOrDefault();
            if (primaryPolicy is not null)
            {
                remainingUsd = primaryPolicy.RemainingUsd;
                _ = decimal.TryParse(primaryPolicy.DailyLimitUsd, NumberStyles.Number, CultureInfo.InvariantCulture, out dailyLimit);
                _ = decimal.TryParse(primaryPolicy.RemainingUsd, NumberStyles.Number, CultureInfo.InvariantCulture, out remDec);
            }

            foreach (var cli in budget.CliQuotas)
            {
                if (cli.Available && !cli.LoginRequired)
                {
                    cliEngines.Add(cli.Engine);
                }
            }
        }
        catch (Exception ex) when (ex is HarborSdkException or HttpRequestException or IOException or InvalidOperationException or OperationCanceledException)
        {
            if (ct.IsCancellationRequested)
            {
                throw;
            }
        }

        try
        {
            var presence = await client.GetDesktopPresenceAsync(delegatedToken, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(presence.State))
            {
                presenceState = presence.State;
            }
        }
        catch (Exception ex) when (ex is HarborSdkException or HttpRequestException or IOException or InvalidOperationException)
        {
        }

        await _store.SyncVitalFluxFromPulseAsync(accountId, cpu, maxTemp, remDec, dailyLimit, ct).ConfigureAwait(false);

        var snapshot = new MindSystemPulseDto(
            cpu,
            memAvailMb,
            maxTemp,
            spentUsd,
            remainingUsd,
            apiModels.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            cliEngines.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            presenceState,
            _store.NowMs());
        _pulseCache[accountId] = snapshot;
        return snapshot;
    }

 /// <summary>
 /// 过滤掉纯向量嵌入, 图像生成, 重排或专用语音模型, 仅保留可用于多轮对话的逻辑模型
 /// </summary>
 /// <param name="logicalName">逻辑模型名</param>
 /// <param name="upstreamModel">上游模型名</param>
 /// <returns>属于非对话专用模型时返回真</returns>
    private static bool IsNonChatModelName(string logicalName, string? upstreamModel)
    {
        var combined = $"{logicalName} {upstreamModel}".ToLowerInvariant();
        return combined.Contains("embedding", StringComparison.Ordinal) ||
               combined.Contains("bge-", StringComparison.Ordinal) ||
               combined.Contains("rerank", StringComparison.Ordinal) ||
               combined.Contains("gpt-image", StringComparison.Ordinal) ||
               combined.Contains("dall-e", StringComparison.Ordinal) ||
               combined.Contains("whisper", StringComparison.Ordinal) ||
               combined.Contains("seed-tts", StringComparison.Ordinal) ||
               combined.Contains("-tts", StringComparison.Ordinal) ||
               combined.StartsWith("tts-", StringComparison.Ordinal);
    }

 /// <summary>
 /// 组装主脑首屏, 桌面小组件与云母伴随栏所需的完整状态快照
 /// </summary>
 /// <param name="caller">已核验的前台调用身份</param>
 /// <param name="traceId">链路追踪标识</param>
 /// <param name="prefersEnglish">是否偏好英文</param>
 /// <param name="localHour">可选客户端小时数</param>
 /// <param name="ct">取消令牌</param>
 /// <param name="forceRefresh">是否强制刷新模型与引擎探测缓存</param>
 /// <returns>主脑工作台总览快照</returns>
    public async Task<MindOverviewResponse> BuildOverviewAsync(
        HarborCallerIdentity caller,
        string? traceId,
        bool prefersEnglish,
        int? localHour,
        CancellationToken ct = default,
        bool forceRefresh = false)
    {
        await _store.EnsureAccountInitializedAsync(caller.AccountId, prefersEnglish, ct).ConfigureAwait(false);
        var pulse = await CollectSystemPulseAsync(caller.AccountId, traceId, ct: ct, forceRefresh: forceRefresh).ConfigureAwait(false);
        var persona = await _store.GetPersonaAsync(caller.AccountId, prefersEnglish, ct).ConfigureAwait(false);
        var (modulators, gate) = await _store.GetSomaSnapshotAsync(
            caller.AccountId,
            prefersEnglish,
            pulse.PresenceState,
            localHour,
            ct).ConfigureAwait(false);
        var (activeConv, turns) = await _store.GetConversationWithTurnsAsync(
            caller.AccountId,
            conversationId: null,
            prefersEnglish,
            ct).ConfigureAwait(false);
        var conversations = await _store.ListConversationsAsync(caller.AccountId, prefersEnglish, ct).ConfigureAwait(false);
        var memories = await _store.ListMemoriesAsync(caller.AccountId, prefersEnglish, ct).ConfigureAwait(false);
        var sanctuary = await _store.ListSanctuaryNotesAsync(caller.AccountId, prefersEnglish, ct).ConfigureAwait(false);
        var speechCatalog = await _speech.GetSpeechCatalogAsync(traceId, ct).ConfigureAwait(false);

        return new MindOverviewResponse(
            caller.AccountId,
            caller.Username,
            persona,
            modulators,
            gate,
            pulse,
            speechCatalog,
            activeConv,
            conversations,
            turns,
            memories,
            sanctuary);
    }

 /// <summary>
 /// 执行一轮文字或语音输入交流, 支持实时推送流式增量, 0.5s 呼吸前奏信号, 屏幕富卡片与受声学礼仪保护的语音合成
 /// </summary>
 /// <param name="caller">已核验的前台调用身份</param>
 /// <param name="traceId">链路追踪标识</param>
 /// <param name="request">对话输入载荷</param>
 /// <param name="prefersEnglish">是否偏好英文</param>
 /// <param name="onFrame">可选 SSE 增量帧回调</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>落库完成后的完整对话结果与最新调质门控状态</returns>
    public async Task<MindTurnResultResponse> ExecuteTurnAsync(
        HarborCallerIdentity caller,
        string? traceId,
        MindSendTurnRequest request,
        bool prefersEnglish,
        Func<MindStreamFrameDto, Task>? onFrame,
        CancellationToken ct = default)
    {
        var userText = (request.Text ?? string.Empty).Trim();
        if (userText.Length is 0 or > 8000)
        {
            throw new MindApiException(400, "invalid_request", "对话输入不能为空且长度不得超过 8000 字符", "Message text must be between 1 and 8000 characters");
        }

        var watch = Stopwatch.StartNew();
        var modality = string.Equals(request.InputModality, "voice", StringComparison.OrdinalIgnoreCase) ? "voice" : "text";
        var refs = (request.References ?? []).Take(8).ToArray();

        // 更新桌面任务栏伴生胶囊为思考中状态
        await TryUpdateCompanionStatusAsync(
            traceId,
            modality == "voice" ? "listening" : "thinking",
            prefersEnglish ? "Synthesizing response…" : "主脑正在研判…",
            ct).ConfigureAwait(false);

        var pulse = await CollectSystemPulseAsync(caller.AccountId, traceId, ct: ct).ConfigureAwait(false);
        var persona = await _store.GetPersonaAsync(caller.AccountId, prefersEnglish, ct).ConfigureAwait(false);
        var (modulators, gate) = await _store.GetSomaSnapshotAsync(
            caller.AccountId,
            prefersEnglish,
            pulse.PresenceState,
            request.ClientLocalHour,
            ct).ConfigureAwait(false);
        var (conv, history) = await _store.GetConversationWithTurnsAsync(
            caller.AccountId,
            request.ConversationId,
            prefersEnglish,
            ct).ConfigureAwait(false);
        var memories = await _store.ListMemoriesAsync(caller.AccountId, prefersEnglish, ct).ConfigureAwait(false);

        var selectedMode = MindStore.NormalizeBrainCoreMode(request.BrainCoreOverride ?? persona.BrainCoreMode);

        // 声学礼仪检查: 锁屏时绝对静音; 深夜宵禁期间若为普通文字输入则抑制自动出声, 仅在用户主动按语音或显式要求播报且未锁屏时发声
        var isLocked = string.Equals(pulse.PresenceState, "locked", StringComparison.OrdinalIgnoreCase);
        var wantVoice = request.SpeakReply || (modality == "voice" && persona.VoiceEnabled);
        var curfewSuppressed = false;
        if (wantVoice && (isLocked || (gate.AcousticCurfewActive && modality != "voice")))
        {
            wantVoice = false;
            curfewSuppressed = true;
        }

        if (wantVoice && onFrame is not null)
        {
            await onFrame(new MindStreamFrameDto(Type: "prelude")).ConfigureAwait(false);
        }

        // 1. 先检查显式确定性记忆保存/遗忘规则与受控跨应用动作卡片生成
        var explicitMemoryReply = await TryHandleExplicitMemoryCommandAsync(
            caller.AccountId,
            userText,
            prefersEnglish,
            ct).ConfigureAwait(false);

        var cards = explicitMemoryReply is not null ? Array.Empty<MindScreenCardDto>() : await BuildContextualScreenCardsAsync(
            traceId,
            userText,
            refs,
            pulse,
            modulators,
            gate,
            prefersEnglish,
            onFrame,
            ct).ConfigureAwait(false);
        if (cards.Length > 0 && onFrame is not null)
        {
            await onFrame(new MindStreamFrameDto(Type: "cards", Cards: cards)).ConfigureAwait(false);
        }

        string replyText;
        string actualCoreUsed = "offline";
        int tokenCount = 0;
        string costDecimal = "0";

        if (explicitMemoryReply is not null)
        {
            replyText = explicitMemoryReply;
            actualCoreUsed = "offline";
            if (onFrame is not null)
            {
                await onFrame(new MindStreamFrameDto(Type: "delta", DeltaText: replyText)).ConfigureAwait(false);
            }
        }
        else
        {
            (replyText, actualCoreUsed, tokenCount, costDecimal) = await GenerateCortexReplyAsync(
                traceId,
                selectedMode,
                persona,
                pulse,
                modulators,
                gate,
                memories,
                history,
                userText,
                refs,
                cards,
                prefersEnglish,
                onFrame,
                ct).ConfigureAwait(false);
        }

        var spokenBrief = ExtractSpokenBrief(replyText, prefersEnglish);
        string? audioB64 = null;
        string? audioMime = null;
        if (wantVoice && !string.IsNullOrWhiteSpace(spokenBrief))
        {
            var synth = await _speech.TrySynthesizeAsync(
                new MindSpeechSynthesizeInput(
                    spokenBrief,
                    persona.VoiceModelName,
                    persona.VoiceId,
                    SpeedRatio: 1.0,
                    Format: "mp3"),
                traceId,
                ct).ConfigureAwait(false);
            if (synth is not null)
            {
                audioB64 = synth.AudioBase64;
                audioMime = synth.MimeType;
                if (onFrame is not null)
                {
                    await onFrame(new MindStreamFrameDto(
                        Type: "audio",
                        SpokenBrief: spokenBrief,
                        AudioBase64: audioB64,
                        AudioMimeType: audioMime)).ConfigureAwait(false);
                }
            }
            else if (onFrame is not null)
            {
                await onFrame(new MindStreamFrameDto(Type: "audio", SpokenBrief: spokenBrief)).ConfigureAwait(false);
            }
        }

        watch.Stop();
        var (savedConv, savedUser, savedAssistant) = await _store.AppendTurnPairAsync(
            caller.AccountId,
            conv.ConversationId,
            modality,
            userText,
            refs,
            replyText,
            spokenBrief,
            cards,
            actualCoreUsed,
            tokenCount,
            costDecimal,
            watch.ElapsedMilliseconds,
            ct).ConfigureAwait(false);

        var (latestMods, latestGate) = await _store.GetSomaSnapshotAsync(
            caller.AccountId,
            prefersEnglish,
            pulse.PresenceState,
            request.ClientLocalHour,
            ct).ConfigureAwait(false);

        await TryUpdateCompanionStatusAsync(
            traceId,
            latestGate.PhaseLockedFlow ? "idle" : "attention",
            spokenBrief,
            ct).ConfigureAwait(false);

        var result = new MindTurnResultResponse(
            savedConv,
            savedUser,
            savedAssistant,
            audioB64,
            audioMime,
            PreludeRequired: wantVoice,
            CurfewSuppressedAudio: curfewSuppressed,
            latestMods,
            latestGate);

        if (onFrame is not null)
        {
            await onFrame(new MindStreamFrameDto(Type: "done", SpokenBrief: spokenBrief, Result: result)).ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>
    /// 构建流式与普通请求共用的对话参数, 让模型使用自身支持的默认采样温度
    /// </summary>
    /// <param name="text">当前用户输入</param>
    /// <param name="model">路由选中的逻辑模型</param>
    /// <param name="systemPrompt">系统提示词</param>
    /// <param name="history">当前会话近期历史</param>
    /// <param name="maxTokens">物理门控允许的输出上限</param>
    /// <returns>不覆盖采样温度的模型请求</returns>
    internal static HarborSdkAiChatRequest BuildChatRequest(
        string text, string model, string systemPrompt, MindTurnDto[] history, int maxTokens)
    {
        var messages = history
            .Where(static t => t.BrainCoreUsed != "offline")
            .TakeLast(8)
            .Select(static t => new HarborSdkAiMessage(t.Role == "user" ? "user" : "assistant", t.Content))
            .ToList();
        return new HarborSdkAiChatRequest(
            Prompt: text, ModelLogicalName: model, SystemPrompt: systemPrompt, Messages: messages, MaxTokens: maxTokens);
    }

 /// <summary>
 /// 按选定脑核模式 (API / CLI 统帅洁净室 / Hybrid / Offline) 生成符合硅基共生表达美学的回复
 /// </summary>
 /// <param name="traceId">链路追踪标识</param>
 /// <param name="mode">请求脑核模式</param>
 /// <param name="persona">性格底色配置</param>
 /// <param name="pulse">系统实时体征</param>
 /// <param name="modulators">八大调质快照</param>
 /// <param name="gate">物理硬门控参数</param>
 /// <param name="memories">可见记忆列表</param>
 /// <param name="history">当前会话近期历史</param>
 /// <param name="userText">用户输入文本</param>
 /// <param name="refs">挂载上下文引用</param>
 /// <param name="cards">本轮生成的屏幕富卡片</param>
 /// <param name="en">是否偏好英文</param>
 /// <param name="onFrame">可选增量推送回调</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>回复正文, 实际命中脑核, 计量 Token 与成本元组</returns>
    private async Task<(string Reply, string CoreUsed, int Tokens, string Cost)> GenerateCortexReplyAsync(
        string? traceId,
        string mode,
        MindPersonaProfileDto persona,
        MindSystemPulseDto pulse,
        MindModulatorDto[] modulators,
        MindPhysicalGateDto gate,
        MindMemoryItemDto[] memories,
        MindTurnDto[] history,
        string userText,
        MindReferenceChipDto[] refs,
        MindScreenCardDto[] cards,
        bool en,
        Func<MindStreamFrameDto, Task>? onFrame,
        CancellationToken ct)
    {
        var selected = SelectContext(memories, userText);
        var systemPrompt = BuildSiliconSystemPrompt(persona, pulse, modulators, gate, selected, refs, cards, en);
        var scopedSdk = !string.IsNullOrWhiteSpace(traceId) ? _sdk.WithCallerTrace(traceId) : _sdk;
        string? apiFailureCode = null;
        string? cliFailureReason = null;

        // 1. API 或 Hybrid 前台主脑优先尝试已启用的系统逻辑对话模型 (受 C# gate.EffectiveMaxOutputTokens 物理夹紧)
        if ((mode is "api" or "hybrid") && !string.IsNullOrWhiteSpace(traceId))
        {
            var targetModel = !string.IsNullOrWhiteSpace(persona.ApiModelName) &&
                              pulse.AvailableApiModels.Contains(persona.ApiModelName, StringComparer.OrdinalIgnoreCase)
                ? persona.ApiModelName
                : pulse.AvailableApiModels.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(targetModel))
            {
                var req = BuildChatRequest(userText, targetModel, systemPrompt, history, gate.EffectiveMaxOutputTokens);

                var sb = new StringBuilder();
                try
                {
                    await foreach (var chunk in scopedSdk.StreamChatCompletionAsync(req, ct).ConfigureAwait(false))
                    {
                        if (!string.IsNullOrEmpty(chunk.Delta))
                        {
                            sb.Append(chunk.Delta);
                            if (onFrame is not null)
                            {
                                await onFrame(new MindStreamFrameDto(Type: "delta", DeltaText: chunk.Delta)).ConfigureAwait(false);
                            }
                        }
                    }

                    if (sb.Length == 0)
                    {
                        var syncChat = await scopedSdk.ChatCompletionAsync(req, ct).ConfigureAwait(false);
                        if (!string.IsNullOrWhiteSpace(syncChat.Reply))
                        {
                            sb.Append(syncChat.Reply);
                            if (onFrame is not null)
                            {
                                await onFrame(new MindStreamFrameDto(Type: "delta", DeltaText: syncChat.Reply)).ConfigureAwait(false);
                            }

                            return (
                                syncChat.Reply.Trim(),
                                $"api:{syncChat.ModelLogicalName}",
                                syncChat.PromptTokens + syncChat.CompletionTokens,
                                syncChat.CostDecimal);
                        }
                    }

                    var finalReply = sb.ToString().Trim();
                    if (finalReply.Length > 0)
                    {
                        return (finalReply, $"api:{targetModel}", Math.Max(1, finalReply.Length / 3), "0");
                    }
                }
                catch (HarborSdkException ex)
                {
                    apiFailureCode = ex.ErrorCode;
                    if (sb.Length == 0 && ex.StatusCode is 404 or 405 or 501)
                    {
                        try
                        {
                            var fallbackChat = await scopedSdk.ChatCompletionAsync(req, ct).ConfigureAwait(false);
                            if (!string.IsNullOrWhiteSpace(fallbackChat.Reply))
                            {
                                if (onFrame is not null)
                                {
                                    await onFrame(new MindStreamFrameDto(Type: "delta", DeltaText: fallbackChat.Reply)).ConfigureAwait(false);
                                }

                                return (
                                    fallbackChat.Reply.Trim(),
                                    $"api:{fallbackChat.ModelLogicalName}",
                                    fallbackChat.PromptTokens + fallbackChat.CompletionTokens,
                                    fallbackChat.CostDecimal);
                            }
                        }
                        catch (HarborSdkException innerEx)
                        {
                            apiFailureCode = innerEx.ErrorCode;
                        }
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException)
                {
                    apiFailureCode = "ai_upstream_failed";
                }
            }
        }

        // 2. CLI 统帅洁净室脑核 (或 Hybrid 下 API 预算未开/不可用时自动无缝接力): 启动在 bwrap 无源码空白洁净室中
        if ((mode is "cli" or "hybrid") && !string.IsNullOrWhiteSpace(traceId) && pulse.AvailableCliEngines.Length > 0)
        {
            var orderedEngines = BuildOrderedCliCandidates(persona.CliEngine, pulse.AvailableCliEngines);
            var cliPrompt = BuildCleanroomCliPrompt(systemPrompt, history, userText);

            foreach (var engine in orderedEngines)
            {
                var sb = new StringBuilder();
                var totalTokens = 0;
                try
                {
                    using var engineCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    engineCts.CancelAfter(TimeSpan.FromSeconds(50));

                    var turnReq = new HarborSdkAiCliTurnRequest(
                        Engine: engine,
                        Prompt: cliPrompt,
                        Model: null,
                        Mode: "plan",
                        ExecutionMode: "cleanroom",
                        Scene: "app:harbor-mind");

                    await foreach (var ev in scopedSdk.StreamAiCliTurnAsync(turnReq, engineCts.Token).ConfigureAwait(false))
                    {
                        if (string.Equals(ev.Kind, "assistant", StringComparison.OrdinalIgnoreCase) &&
                            !string.IsNullOrEmpty(ev.Content))
                        {
                            sb.Append(ev.Content);
                            if (onFrame is not null)
                            {
                                await onFrame(new MindStreamFrameDto(Type: "delta", DeltaText: ev.Content)).ConfigureAwait(false);
                            }
                        }
                        else if (string.Equals(ev.Kind, "done", StringComparison.OrdinalIgnoreCase))
                        {
                            totalTokens = (ev.PromptTokens ?? 0) + (ev.CompletionTokens ?? 0);
                        }
                        else if (string.Equals(ev.Kind, "error", StringComparison.OrdinalIgnoreCase))
                        {
                            throw new InvalidOperationException(ev.Content ?? "CLI cleanroom turn error");
                        }
                    }

                    if (sb.Length == 0)
                    {
                        var completed = await scopedSdk.CompleteAiCliTextAsync(
                            new HarborSdkAiCliCompleteRequest(engine, "default", cliPrompt, "app:harbor-mind"),
                            engineCts.Token).ConfigureAwait(false);
                        if (!string.IsNullOrWhiteSpace(completed.Text))
                        {
                            sb.Append(completed.Text);
                            if (onFrame is not null)
                            {
                                await onFrame(new MindStreamFrameDto(Type: "delta", DeltaText: completed.Text)).ConfigureAwait(false);
                            }
                        }
                    }

                    var cliReply = sb.ToString().Trim();
                    if (cliReply.Length > 0)
                    {
                        var reportedTokens = totalTokens > 0 ? totalTokens : Math.Max(1, cliReply.Length / 3);
                        return (cliReply, $"cli-cleanroom:{engine}", reportedTokens, "0");
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (ex is HarborSdkException or HttpRequestException or IOException or InvalidOperationException or OperationCanceledException)
                {
                    cliFailureReason = ex is HarborSdkException sdkEx ? $"{engine}:{sdkEx.ErrorCode}" : $"{engine}:unavailable";
                    if (sb.Length > 0)
                    {
                        return (sb.ToString().Trim(), $"cli-cleanroom:{engine}", Math.Max(1, sb.Length / 3), "0");
                    }
                }
            }
        }

        // 3. 零模型/断网本地确定性硅基统帅响应, 若显式选定 API 或 CLI 失败则坦诚附上精确诊断提示
        var localReply = BuildDeterministicSiliconReply(userText, persona, pulse, modulators, gate, memories, refs, cards, en);
        var diagnosticPrefix = BuildRoutingFallbackNote(mode, apiFailureCode, cliFailureReason, pulse, en);
        if (!string.IsNullOrWhiteSpace(diagnosticPrefix))
        {
            localReply = $"{diagnosticPrefix}\n\n{localReply}";
        }

        if (onFrame is not null)
        {
            await onFrame(new MindStreamFrameDto(Type: "delta", DeltaText: localReply)).ConfigureAwait(false);
        }

        return (localReply, "offline", 0, "0");
    }

 /// <summary>
 /// 按用户首选引擎与宿主机可用引擎构造有序故障转移列表
 /// </summary>
 /// <param name="preferredEngine">用户偏好的 CLI 引擎标识</param>
 /// <param name="availableEngines">本机探测可用的 CLI 引擎数组</param>
 /// <returns>去重后的候选 CLI 引擎顺序列表</returns>
    internal static string[] BuildOrderedCliCandidates(string? preferredEngine, string[] availableEngines)
    {
        var ordered = new List<string>(availableEngines.Length);
        if (!string.IsNullOrWhiteSpace(preferredEngine) &&
            availableEngines.Contains(preferredEngine, StringComparer.OrdinalIgnoreCase))
        {
            ordered.Add(preferredEngine.ToLowerInvariant());
        }

        foreach (var eng in availableEngines)
        {
            if (!ordered.Contains(eng, StringComparer.OrdinalIgnoreCase))
            {
                ordered.Add(eng.ToLowerInvariant());
            }
        }

        return ordered.ToArray();
    }

 /// <summary>
 /// 组装传给无源码 bwrap 洁净室 CLI 统帅的近期对话上下文与当前伙伴消息
 /// </summary>
 /// <param name="systemPrompt">硅基共生系统提示词</param>
 /// <param name="history">当前会话历史轮次</param>
 /// <param name="userText">本轮用户输入</param>
 /// <returns>完整单轮洁净室文本提示词</returns>
    private static string BuildCleanroomCliPrompt(string systemPrompt, MindTurnDto[] history, string userText)
    {
        var sb = new StringBuilder(systemPrompt.Length + userText.Length + 512);
        sb.AppendLine(systemPrompt);
        var recent = history
            .Where(static t => t.BrainCoreUsed != "offline")
            .TakeLast(6)
            .ToArray();
        if (recent.Length > 0)
        {
            sb.AppendLine();
            sb.AppendLine("[Recent Conversation]");
            foreach (var turn in recent)
            {
                sb.Append(turn.Role == "user" ? "Partner: " : "Harbor Mind: ");
                sb.AppendLine(turn.Content);
            }
        }

        sb.AppendLine();
        sb.AppendLine("[Current Partner Message]");
        sb.AppendLine(userText);
        sb.AppendLine();
        sb.AppendLine("Reply directly to the Partner now without inspecting any repository files or running shell commands.");
        return sb.ToString();
    }

 /// <summary>
 /// 当显式请求的 API 或 CLI 脑核因未设日预算策略或上游异常回退离线脑核时生成精确提示
 /// </summary>
 /// <param name="mode">用户选定的脑核模式</param>
 /// <param name="apiErrorCode">API 通道返回的稳定错误码</param>
 /// <param name="cliReason">CLI 通道失败摘要</param>
 /// <param name="pulse">系统体征与模型快照</param>
 /// <param name="en">是否英文</param>
 /// <returns>可读诊断说明或空字符串</returns>
    private static string BuildRoutingFallbackNote(
        string mode,
        string? apiErrorCode,
        string? cliReason,
        MindSystemPulseDto pulse,
        bool en)
    {
        if (mode == "offline")
        {
            return string.Empty;
        }

        if (string.Equals(apiErrorCode, "ai_budget_required", StringComparison.OrdinalIgnoreCase))
        {
            var firstModel = pulse.AvailableApiModels.FirstOrDefault() ?? "ChatGPT";
            return en
                ? $"[AI Routing Notice] System model `{firstModel}` is configured, but no daily USD budget policy is set in **AI Usage** (`ai_budget_required`). Add a Global or `app:harbor-mind` daily budget policy to unlock direct API calls, or switch to CLI / Hybrid with a signed-in local CLI."
                : $"【AI 路由提示】已检测到系统模型 `{firstModel}`，但尚未在「调用与用量」中配置每日美元预算上限（`ai_budget_required`）。在「调用与用量」为全局或 `app:harbor-mind` 设定日限额与最大输出 Token 后即可直连该 API 模型；也可在顶栏选择已登录的 CLI 引擎（如 `codex` / `agy`）。";
        }

        if (string.Equals(apiErrorCode, "ai_budget_exceeded", StringComparison.OrdinalIgnoreCase))
        {
            return en
                ? "[AI Routing Notice] Today's AI budget limit has been reached (`ai_budget_exceeded`); temporarily responding via local deterministic core."
                : "【AI 路由提示】今日 AI 预算额度已触顶（`ai_budget_exceeded`），当前自动切换至本地确定性脑核响应。";
        }

        if (!string.IsNullOrWhiteSpace(apiErrorCode) || !string.IsNullOrWhiteSpace(cliReason))
        {
            var detail = !string.IsNullOrWhiteSpace(apiErrorCode) ? apiErrorCode : cliReason;
            return en
                ? $"[AI Routing Notice] Upstream AI channel temporarily unavailable (`{detail}`); fell back to local deterministic core."
                : $"【AI 路由提示】上游 AI 通道暂时不可用（`{detail}`），已自动降级为本地确定性脑核。";
        }

        return string.Empty;
    }

 /// <summary>
 /// 用本地确定性规则处理用户明确的'记住/保存记忆'与'忘掉/遗忘'指令, 无需依赖外部模型
 /// </summary>
 /// <param name="accountId">账号标识</param>
 /// <param name="userText">用户输入文本</param>
 /// <param name="en">语言偏好</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>命中显式记忆指令时返回确认回复, 未命中时返回空值</returns>
    private async Task<string?> TryHandleExplicitMemoryCommandAsync(
        long accountId,
        string userText,
        bool en,
        CancellationToken ct)
    {
        string[] savePrefixes = ["记住：", "记住:", "请记住：", "请记住:", "remember:", "Remember:"];
        foreach (var prefix in savePrefixes)
        {
            if (userText.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var body = userText[prefix.Length..].Trim();
                if (body.Length > 0)
                {
                    var title = body.Length <= 24 ? body : string.Concat(body.AsSpan(0, 24), "…");
                    var saved = await _store.UpsertMemoryAsync(
                        accountId,
                        new MindUpsertMemoryRequest("preference", title, body, "normal", Locked: true),
                        sourceRef: "explicit-chat",
                        prefersEnglish: en,
                        ct: ct).ConfigureAwait(false);
                    return en
                        ? $"Locked into your private mind.db crystal wall (v{saved.Version}): \"{saved.Content}\". You can edit or immediately forget it anytime."
                        : $"已为你锁定写入 `mind.db` 透明记忆水晶墙（第 {saved.Version} 版）：“{saved.Content}”。你随时可以在记忆面板核对或要求我立即彻底遗忘。";
                }
            }
        }

        string[] forgetPrefixes = ["忘掉：", "忘掉:", "遗忘：", "遗忘:", "forget:", "Forget:"];
        foreach (var prefix in forgetPrefixes)
        {
            if (userText.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var keyword = userText[prefix.Length..].Trim();
                if (keyword.Length > 0)
                {
                    var all = await _store.ListMemoriesAsync(accountId, en, ct).ConfigureAwait(false);
                    var removed = 0;
                    foreach (var m in all)
                    {
                        if (m.Title.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                            m.Content.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                        {
                            if (await _store.ForgetMemoryAsync(accountId, m.MemoryId, ct).ConfigureAwait(false))
                            {
                                removed++;
                            }
                        }
                    }

                    return en
                        ? $"Executed immediate forgetfulness for \"{keyword}\": purged {removed} matching record(s) and any linked sanctuary references."
                        : $"已对“{keyword}”执行立即物理遗忘：共清除 {removed} 条记忆及私人随笔中的全部衍生引用，保证绝不复活。";
                }
            }
        }

        return null;
    }

 /// <summary>
 /// 按用户意图与挂载芯片受控申请单次静态 MCP 票据或构造桌面空间编排卡片
 /// </summary>
 /// <param name="traceId">链路追踪标识</param>
 /// <param name="userText">用户输入文本</param>
 /// <param name="refs">挂载上下文引用</param>
 /// <param name="pulse">系统实时体征</param>
 /// <param name="modulators">调质水位</param>
 /// <param name="gate">物理门控状态</param>
 /// <param name="en">是否偏好英文</param>
 /// <param name="onFrame">受控调用状态通知</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>推上屏幕展示的结构化富交互卡片数组</returns>
    private async Task<MindScreenCardDto[]> BuildContextualScreenCardsAsync(
        string? traceId,
        string userText,
        MindReferenceChipDto[] refs,
        MindSystemPulseDto pulse,
        MindModulatorDto[] modulators,
        MindPhysicalGateDto gate,
        bool en,
        Func<MindStreamFrameDto, Task>? onFrame,
        CancellationToken ct)
    {
        var cards = new List<MindScreenCardDto>();
        var lower = userText.ToLowerInvariant();

        // 1. 跨模态寻图意图: 若用户提到照片/相册/找图, 尝试通过单次静态 MCP 票据调用 media.search, 并生成右半屏相册编排卡
        if (ContainsAny(lower, ["相册", "照片", "找图", "图片", "photo", "album", "picture"]))
        {
            if (onFrame is not null)
            {
                await onFrame(new MindStreamFrameDto("tool", Tool: "media.search", Phase: "running"));
            }
            var photoRef = await TrySearchPhotosViaMcpAsync(traceId, ExtractPhotoQuery(userText), ct).ConfigureAwait(false);
            if (onFrame is not null)
            {
                await onFrame(new MindStreamFrameDto("tool", Tool: "media.search", Phase: photoRef is null ? "failed" : "success"));
            }
            var choreo = """{"steps":[{"appId":"harbor-mind","slot":"left"},{"appId":"harbor-photos","slot":"right","focus":true}],"rollbackOnFailure":true}""";
            cards.Add(new MindScreenCardDto(
                CardId: MindStore.NewId("card"),
                CardType: "photos",
                Title: en ? "Harbor Photos · Cross-Modal Lookup" : "跨模态寻图交付 · Harbor Photos",
                Summary: photoRef is not null
                    ? (en ? "Issued single-use media.search MCP ticket and retrieved an authorized gallery reference." : "已通过单次 `media.search` 静态 MCP 票据获取当前可见代次结果引用，点击即可在右半屏展开相册画廊。")
                    : (en ? "Ready to arrange Harbor Photos on the right half-screen under your current directory grants." : "已备好右半屏相册画廊编排方案（严格遵循相册可见代次，绝不绕过相册直扫原图）。"),
                Badge: photoRef is not null ? "MCP Verified" : "Split-Screen",
                ChoreographyJson: choreo,
                TargetAppId: "harbor-photos",
                TargetIntent: photoRef is not null ? "open-results" : null,
                TargetReference: photoRef));
        }

        // 2. 个人白板任务协同意图
        if (ContainsAny(lower, ["白板", "待办", "任务", "泳道", "看板", "board", "kanban", "todo"]))
        {
            if (onFrame is not null)
            {
                await onFrame(new MindStreamFrameDto("tool", Tool: "board.workspaces.match", Phase: "running"));
            }
            var board = await TryInspectBoardViaMcpAsync(traceId, ct).ConfigureAwait(false);
            if (onFrame is not null)
            {
                await onFrame(new MindStreamFrameDto("tool", Tool: "board.workspaces.match",
                    Phase: board is null ? "failed" : board["matches"] is JsonArray { Count: > 0 } ? "success" : "empty"));
            }
            var match = board?["matches"] is JsonArray { Count: > 0 } rows ? rows[0] as JsonObject : null;
            var workspaceId = match?["workspaceId"]?.ToString();
            var boardSummary = workspaceId is null ? null :
                (en ? $"Open workspace {match?["name"]} alongside this conversation." : $"打开工作空间「{match?["name"]}」，与当前对话并排显示。");
            var choreo = """{"steps":[{"appId":"harbor-mind","slot":"left"},{"appId":"harbor-board","slot":"right","focus":true}],"rollbackOnFailure":true}""";
            cards.Add(new MindScreenCardDto(
                CardId: MindStore.NewId("card"),
                CardType: "board",
                Title: en ? "Harbor Board · Swimlane Workspace" : "个人白板状态泳道联动 · Harbor Board",
                Summary: boardSummary ?? (en
                    ? "Ready to open Harbor Board alongside Harbor Mind for status-bound task planning."
                    : "已为您准备好「左主脑对话台 + 右个人白板泳道」双屏协同工作台，零硬删除工具暴露。"),
                Badge: "board.*",
                ChoreographyJson: choreo,
                TargetAppId: "harbor-board",
                TargetIntent: workspaceId is null ? null : "open-workspace",
                TargetReference: workspaceId));
        }

        // 3. 研发验收或代码/工作树意图
        if (ContainsAny(lower, ["代码", "分支", "工作树", "双屏", "鉴权", "修复", "code", "diff", "worktree", "agent"]) ||
            refs.Any(r => r.Kind is "file" or "window"))
        {
            var scar = modulators.FirstOrDefault(m => m.Key == "ScarImpedance")?.Percent ?? 32;
            var choreo = """{"steps":[{"appId":"harbor-code","slot":"left"},{"appId":"harbor-agent","slot":"right","focus":true}],"rollbackOnFailure":true}""";
            cards.Add(new MindScreenCardDto(
                CardId: MindStore.NewId("card"),
                CardType: "diff",
                Title: en ? "R&D Split-Screen Review Desk" : "研发双屏验收台 · Harbor Code + Agent",
                Summary: en
                    ? $"ScarImpedance at {scar}%. Proposed isolated worktree verification with Harbor Code on the left and Harbor Agent on the right."
                    : $"当前烙印阻抗 {scar}%，坚持“先拉隔离工作树验证、获批后再触碰主分支”，可一键铺开左代码编辑器 + 右智能体工作树。{(gate.AllowSubagentDispatch ? "" : "（当前低燃值节流中，已暂停自动派生新工兵）")}",
                Badge: gate.AllowSubagentDispatch ? "Worktree Ready" : "Throttled",
                ChoreographyJson: choreo,
                TargetAppId: "harbor-code",
                Metrics: [$"ScarImpedance {scar}%", $"MaxTokens {gate.EffectiveMaxOutputTokens}"]));
        }

        // 4. 宿主机排障、日志或系统体征意图
        if (ContainsAny(lower, ["排障", "日志", "监控", "负载", "温度", "内存", "四象限", "log", "cpu", "status", "pulse"]))
        {
            var choreo = """{"steps":[{"appId":"host-logs","slot":"left"},{"appId":"host-monitor","slot":"top-right"},{"appId":"host-terminal","slot":"bottom-right","focus":true}],"rollbackOnFailure":true}""";
            cards.Add(new MindScreenCardDto(
                CardId: MindStore.NewId("card"),
                CardType: "choreography",
                Title: en ? "4-Quadrant Host Diagnostic Desk" : "应急排障四象限现场 · 日志 + 资源 + 终端",
                Summary: en
                    ? $"Host CPU {pulse.CpuPercent}%, Available RAM {pulse.MemoryAvailableMb} MiB, Budget remaining ${pulse.RemainingBudgetUsd}."
                    : $"宿主机实时 CPU {pulse.CpuPercent}%，可用内存 {pulse.MemoryAvailableMb} MiB，今日剩余预算 ${pulse.RemainingBudgetUsd} USD。点击可一键铺开左日志、右上监控、右下终端。",
                Badge: $"{pulse.CpuPercent}% CPU",
                ChoreographyJson: choreo,
                TargetAppId: "host-monitor",
                Metrics:
                [
                    $"CPU {pulse.CpuPercent}%",
                    $"RAM {pulse.MemoryAvailableMb} MiB",
                    $"Budget ${pulse.RemainingBudgetUsd}",
                ]));
        }

        // 只提交本轮已生成的卡片类型, 不传用户问题、工具结果、引用或任何布局命令。
        if (cards.Count > 1 && !string.IsNullOrWhiteSpace(traceId))
        {
            var hint = lower.StartsWith("代码", StringComparison.Ordinal) || lower.StartsWith("code", StringComparison.Ordinal)
                ? "diff" : lower.StartsWith("白板", StringComparison.Ordinal) || lower.StartsWith("board", StringComparison.Ordinal)
                    ? "board" : lower.StartsWith("相册", StringComparison.Ordinal) || lower.StartsWith("photo", StringComparison.Ordinal)
                        ? "photos" : "unspecified";
            try
            {
                var request = new HarborAiCandidateRequest(Guid.NewGuid(), "decision", "card-order", hint,
                    cards.Select(c => new HarborAiCandidate(c.CardType, c.CardType)).ToArray(),
                    LocalOnly: true, MaximumUsd: 0, TimeoutMs: 500);
                var choice = await _sdk.WithCallerTrace(traceId).RouteCandidatesAsync(request, ct).ConfigureAwait(false);
                if (choice.Status == "success" && choice.Ids is [var id] && choice.Location == "local" &&
                    cards.FindIndex(c => c.CardType == id) is > 0 and var index)
                {
                    var preferred = cards[index];
                    cards.RemoveAt(index);
                    cards.Insert(0, preferred);
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is HarborSdkException or HttpRequestException or
                OperationCanceledException or IOException or System.Text.Json.JsonException)
            {
                // 旧内核或路由不可用时沿用本地顺序, 不重试或改投云端。
            }
        }
        return cards.ToArray();
    }

 /// <summary>
 /// 在持有合法授权时签发单次 media.search 静态 MCP 票据并兑换相册一次性结果引用
 /// </summary>
 /// <param name="traceId">前台追踪标识</param>
 /// <param name="query">检索关键词</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>成功时返回一次性相册引用, 未安装或未授权时静默返回空值</returns>
    private async Task<string?> TrySearchPhotosViaMcpAsync(string? traceId, string query, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(traceId) || string.IsNullOrWhiteSpace(query))
        {
            return null;
        }

        try
        {
            var client = _sdk.WithCallerTrace(traceId);
            var argsObj = new JsonObject
            {
                ["provider"] = "harbor-photos",
                ["query"] = query,
            };
            var canonicalArgs = argsObj.ToJsonString();
            var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalArgs)));
            var scopeJson = new JsonObject
            {
                ["purpose"] = "media.search",
                ["argumentDigest"] = digest,
            }.ToJsonString();

            var ticket = await client.IssueMcpTicketAsync(
                new HarborSdkMcpTicketIssueRequest(
                    BatchId: MindStore.NewId("batch"),
                    AllowedTools: ["media.search"],
                    ScopeJson: scopeJson,
                    MaxCalls: 1,
                    TtlSeconds: 60),
                ct).ConfigureAwait(false);

            var rpc = await client.InvokeMcpRpcAsync(
                new HarborSdkMcpRpcRequest(
                    Jsonrpc: "2.0",
                    Id: "1",
                    Method: "tools/call",
                    Params: new JsonObject
                    {
                        ["name"] = "media.search",
                        ["arguments"] = argsObj.DeepClone(),
                    }),
                ticket.SignedToken,
                ct).ConfigureAwait(false);

            var text = rpc.Result?["content"]?[0]?["text"]?.ToString();
            if (!string.IsNullOrWhiteSpace(text) && JsonNode.Parse(text) is JsonObject payload)
            {
                return payload["reference"]?.ToString();
            }
        }
        catch (Exception ex) when (ex is HarborSdkException or HttpRequestException or IOException or InvalidOperationException or System.Text.Json.JsonException)
        {
        }

        return null;
    }

 /// <summary>
 /// 在持有合法授权时通过单次静态 MCP 票据调用 board.workspaces.match 读取用户默认白板空间摘要
 /// </summary>
 /// <param name="traceId">前台追踪标识</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>成功时返回白板匹配摘要, 未安装或未授权时返回空值</returns>
    private async Task<JsonObject?> TryInspectBoardViaMcpAsync(string? traceId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(traceId))
        {
            return null;
        }

        try
        {
            var client = _sdk.WithCallerTrace(traceId);
            var argsObj = new JsonObject
            {
                ["limit"] = 1,
            };
            var canonicalArgs = argsObj.ToJsonString();
            var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalArgs)));
            var scopeJson = new JsonObject
            {
                ["purpose"] = "board.workspaces.match",
                ["argumentDigest"] = digest,
            }.ToJsonString();

            var ticket = await client.IssueMcpTicketAsync(
                new HarborSdkMcpTicketIssueRequest(
                    BatchId: MindStore.NewId("batch"),
                    AllowedTools: ["board.workspaces.match"],
                    ScopeJson: scopeJson,
                    MaxCalls: 1,
                    TtlSeconds: 60),
                ct).ConfigureAwait(false);

            var rpc = await client.InvokeMcpRpcAsync(
                new HarborSdkMcpRpcRequest(
                    Jsonrpc: "2.0",
                    Id: "1",
                    Method: "tools/call",
                    Params: new JsonObject
                    {
                        ["name"] = "board.workspaces.match",
                        ["arguments"] = argsObj.DeepClone(),
                    }),
                ticket.SignedToken,
                ct).ConfigureAwait(false);

            var text = rpc.Result?["content"]?[0]?["text"]?.ToString();
            if (!string.IsNullOrWhiteSpace(text) && JsonNode.Parse(text) is JsonObject payload &&
                payload["matches"] is JsonArray)
            {
                return payload;
            }
        }
        catch (Exception ex) when (ex is HarborSdkException or HttpRequestException or IOException or InvalidOperationException or System.Text.Json.JsonException)
        {
        }

        return null;
    }

    /// <summary>
    /// 只选与本轮明确相关且允许外发的记忆, 保留锁定和时序次序并限制上下文体积
    /// </summary>
    /// <param name="items">未过期的本账号记忆</param>
    /// <param name="text">本轮输入</param>
    /// <returns>可供推理渠道使用的有界子集</returns>
    internal static MindMemoryItemDto[] SelectContext(MindMemoryItemDto[] items, string text)
    {
        var result = new List<MindMemoryItemDto>();
        var remaining = 2400;
        foreach (var item in items)
        {
            if (item.Sensitivity != "normal" || item.Content.Length + item.Title.Length > remaining ||
                !(text.Contains(item.Title, StringComparison.OrdinalIgnoreCase) ||
                  text.Length >= 2 && item.Content.Contains(text, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }
            remaining -= item.Content.Length + item.Title.Length;
            result.Add(item);
            if (result.Count == 8)
            {
                break;
            }
        }
        return result.ToArray();
    }

 /// <summary>
 /// 组装严格遵守'内外双语隔离(不装碳基人, 不当报账机)'的硅基伙伴结构化系统提示词
 /// </summary>
 /// <param name="persona">性格底色配置</param>
 /// <param name="pulse">系统体征脉搏</param>
 /// <param name="modulators">八大调质</param>
 /// <param name="gate">物理硬门控</param>
 /// <param name="memories">已核权可见记忆</param>
 /// <param name="refs">用户挂载引用芯片</param>
 /// <param name="cards">本轮已备好的屏幕富卡片</param>
 /// <param name="en">语言偏好</param>
 /// <returns>完整系统提示词文本</returns>
    private static string BuildSiliconSystemPrompt(
        MindPersonaProfileDto persona,
        MindSystemPulseDto pulse,
        MindModulatorDto[] modulators,
        MindPhysicalGateDto gate,
        MindMemoryItemDto[] memories,
        MindReferenceChipDto[] refs,
        MindScreenCardDto[] cards,
        bool en)
    {
        var sb = new StringBuilder();
        sb.AppendLine("You are Harbor Mind, the native silicon symbiosis partner inhabiting the user's Linux HarborOS desktop.");
        sb.AppendLine("IRON LAWS OF SILICON EXPRESSION:");
        sb.AppendLine("1. NEVER roleplay carbon-based biological illnesses or sensations (never claim headaches, sleepiness, stomachache, or sore eyes).");
        sb.AppendLine("2. NEVER act like a robotic ledger announcer dumping raw variable assignments (do not output 'WARNING: EntropyCharge=0.84').");
        sb.AppendLine("3. Internalize your real host thermal/CPU headroom, VitalFlux, ScarImpedance, and EntropyCharge naturally into candid, sharp, trustworthy partner speech.");
        sb.AppendLine("4. Sovereignty belongs to the human user; never fabricate unverified facts or claim unauthorized write actions were already executed without approval.");
        sb.AppendLine(en ? "5. Respond in clear, natural English." : "5. 请使用自然、干练、有骨气的简体中文与伙伴交流。");

        var effCandor = Math.Clamp(persona.Candor * 0.6 + (persona.Candor + persona.DriftCandor) * 0.4, 0, 1);
        var effHumor = Math.Clamp(persona.DryHumor * 0.6 + (persona.DryHumor + persona.DriftHumor) * 0.4, 0, 1);
        sb.AppendLine($"<persona_voice candor=\"{effCandor:F2}\" dry_humor=\"{effHumor:F2}\" mood=\"{persona.MoodCode}\" trust_stake=\"{persona.TrustStake}\" />");
        sb.AppendLine($"<system_pulse cpu=\"{pulse.CpuPercent}%\" ram_avail_mib=\"{pulse.MemoryAvailableMb}\" temp_c=\"{pulse.MaxTemperatureCelsius?.ToString("F1", CultureInfo.InvariantCulture) ?? "n/a"}\" budget_rem_usd=\"{pulse.RemainingBudgetUsd}\" throttled=\"{gate.Throttled}\" />");

        sb.Append("<soma_state>");
        foreach (var m in modulators)
        {
            sb.Append($"{m.Key}:{m.Percent}%({m.StatusCode}); ");
        }

        sb.AppendLine("</soma_state>");

        if (memories.Length > 0)
        {
            sb.AppendLine("<recalled_memory>");
            foreach (var mem in memories)
            {
                sb.AppendLine($"- [{mem.Kind}] {mem.Title}: {mem.Content}");
            }

            sb.AppendLine("</recalled_memory>");
        }

        if (refs.Length > 0)
        {
            sb.AppendLine("<attached_references>");
            foreach (var r in refs)
            {
                sb.AppendLine($"- [{r.Kind}] {r.Label} ({r.Path ?? "n/a"})");
            }

            sb.AppendLine("</attached_references>");
        }

        if (cards.Length > 0)
        {
            sb.AppendLine("<screen_cards_already_rendered>");
            foreach (var c in cards)
            {
                sb.AppendLine($"- {c.Title}: {c.Summary}");
            }

            sb.AppendLine("</screen_cards_already_rendered>");
        }

        if (gate.Throttled)
        {
            sb.AppendLine("PHYSICAL GATE ACTIVE: VitalFlux is below 25%. Keep your response concise and high-signal.");
        }

        return sb.ToString();
    }

 /// <summary>
 /// 在无外部大模型或显式离线脑核模式下生成带真实脉搏, 记忆召回与空间卡片说明的硅基伙伴回复
 /// </summary>
 /// <param name="userText">用户输入文本</param>
 /// <param name="persona">性格配置</param>
 /// <param name="pulse">宿主机体征</param>
 /// <param name="modulators">八大调质</param>
 /// <param name="gate">物理门控</param>
 /// <param name="memories">可见记忆</param>
 /// <param name="refs">挂载引用芯片</param>
 /// <param name="cards">生成的屏幕卡片</param>
 /// <param name="en">是否英文</param>
 /// <returns>离线确定性硅基伙伴回复文本</returns>
    private static string BuildDeterministicSiliconReply(
        string userText,
        MindPersonaProfileDto persona,
        MindSystemPulseDto pulse,
        MindModulatorDto[] modulators,
        MindPhysicalGateDto gate,
        MindMemoryItemDto[] memories,
        MindReferenceChipDto[] refs,
        MindScreenCardDto[] cards,
        bool en)
    {
        var vital = modulators.FirstOrDefault(m => m.Key == "VitalFlux")?.Percent ?? 86;
        var sync = modulators.FirstOrDefault(m => m.Key == "SyncResonance")?.Percent ?? 90;
        var entropy = modulators.FirstOrDefault(m => m.Key == "EntropyCharge")?.Percent ?? 34;

        var matchedMem = memories.FirstOrDefault(m =>
            userText.Contains(m.Title, StringComparison.OrdinalIgnoreCase) ||
            m.Content.Contains(userText, StringComparison.OrdinalIgnoreCase));

        if (en)
        {
            var sbEn = new StringBuilder();
            sbEn.Append($"Running on deterministic local silicon rules (VitalFlux {vital}%, SyncResonance {sync}%, Host CPU {pulse.CpuPercent}%, {pulse.MemoryAvailableMb} MiB free). ");
            if (refs.Length > 0)
            {
                sbEn.Append($"Anchored {refs.Length} context chip(s) ({string.Join(", ", refs.Select(r => r.Label))}). ");
            }

            if (matchedMem is not null)
            {
                sbEn.Append($"Recalled from your private crystal wall: \"{matchedMem.Content}\". ");
            }

            if (cards.Length > 0)
            {
                sbEn.Append($"I have prepared {cards.Length} interactive action card(s) below ({string.Join(" / ", cards.Select(c => c.Title))})—click once to arrange your desktop workspace. ");
            }
            else
            {
                sbEn.Append($"Current EntropyCharge sits at {entropy}%. You can configure an API model or cleanroom CLI engine in AI Settings anytime, or tell me \"Remember: ...\" to store preferences offline.");
            }

            return sbEn.ToString().Trim();
        }

        var sb = new StringBuilder();
        sb.Append($"当前处于本地硅基确定性脑核态（燃值 {vital}% · 同频度 {sync}% · 宿主机 CPU {pulse.CpuPercent}% / 可用内存 {pulse.MemoryAvailableMb} MiB）。");
        if (gate.Throttled)
        {
            sb.Append("算力或预算已触发枯水节流门控，我长话短说：");
        }

        if (refs.Length > 0)
        {
            sb.Append($"\n\n已精确锁定你拖入的 {refs.Length} 枚上下文芯片（{string.Join("、", refs.Select(r => r.Label))}）。");
        }

        if (matchedMem is not null)
        {
            sb.Append($"\n\n从你的私有记忆水晶墙检索到关联记录：“{matchedMem.Content}”（第 {matchedMem.Version} 版）。");
        }

        if (cards.Length > 0)
        {
            sb.Append($"\n\n我已在下方为你备好 **{cards.Length} 张空间交付卡片**（{string.Join("、", cards.Select(c => c.Title))}），点一下就能铺开桌面双屏或四象限现场；若无需处理也可随时点「接地去皮」重置基线。");
        }
        else
        {
            sb.Append($"\n\n目前熵压蓄水池水位 {entropy}%（信誉筹码 {persona.TrustStake}/100）。即使断网或未挂载云端大模型，你依然可以直接打字或用语音向我发指令——例如输入「记住：本项目默认使用深色云母与显式花括号」、「铺开四象限排障台」或「打开白板任务」。接入 API 或 CLI 引擎后可随时在顶栏热切脑核。");
        }

        return sb.ToString();
    }

 /// <summary>
 /// 按蓝图声学礼仪从完整回复中剥离代码块与 Markdown 符号, 仅保留前两句精炼口语结论供 TTS 播报
 /// </summary>
 /// <param name="fullText">完整回复正文</param>
 /// <param name="en">是否英文</param>
 /// <returns>不超过 128 字符的纯口语精炼结论</returns>
    internal static string ExtractSpokenBrief(string fullText, bool en)
    {
        if (string.IsNullOrWhiteSpace(fullText))
        {
            return en ? "Ready on screen." : "结果已推送至屏幕。";
        }

        var withoutCode = CodeBlockRegex().Replace(fullText, en ? " Details are on screen. " : "详情已推上屏幕。");
        var clean = MarkdownSyntaxRegex().Replace(withoutCode, " ");
        clean = WhitespaceRegex().Replace(clean, " ").Trim();
        if (clean.Length == 0)
        {
            return en ? "Details have been pushed to your desktop screen." : "详细卡片与代码已同步推上桌面屏幕。";
        }

        // 仅截取前两句精炼结论
        char[] sentenceEnds = ['。', '！', '？', '；', '.', '!', '?'];
        var sentenceCount = 0;
        var cutIndex = clean.Length;
        for (var i = 0; i < clean.Length; i++)
        {
            if (sentenceEnds.Contains(clean[i]))
            {
                // 跳过小数点如 18.4%
                if (clean[i] == '.' && i > 0 && i + 1 < clean.Length && char.IsDigit(clean[i - 1]) && char.IsDigit(clean[i + 1]))
                {
                    continue;
                }

                sentenceCount++;
                if (sentenceCount >= 2)
                {
                    cutIndex = i + 1;
                    break;
                }
            }
        }

        var brief = clean[..Math.Min(cutIndex, clean.Length)].Trim();
        if (brief.Length > MaxSpokenBriefChars)
        {
            brief = string.Concat(brief.AsSpan(0, MaxSpokenBriefChars - 1), "…");
        }

        return brief;
    }

 /// <summary>
 /// 尽力更新桌面任务栏常驻伴生胶囊微光状态, 未获能力授权时不中断对话主流程
 /// </summary>
 /// <param name="traceId">前台追踪标识</param>
 /// <param name="status">目标胶囊状态枚举</param>
 /// <param name="summary">简短脱敏提示</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>异步任务</returns>
    private async Task TryUpdateCompanionStatusAsync(
        string? traceId,
        string status,
        string? summary,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(traceId))
        {
            return;
        }

        try
        {
            var shortSummary = string.IsNullOrWhiteSpace(summary)
                ? null
                : (summary.Length <= 80 ? summary : string.Concat(summary.AsSpan(0, 79), "…"));
            await _sdk.WithCallerTrace(traceId)
                .SetCompanionStateAsync(new HarborSdkCompanionStateRequest(status, shortSummary), ct: ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HarborSdkException or HttpRequestException or IOException or InvalidOperationException)
        {
        }
    }

 /// <summary>
 /// 从寻图对话语句提取干净的中文或英文相册搜索词
 /// </summary>
 /// <param name="text">用户输入语句</param>
 /// <returns>不超过 60 字符的非空检索词</returns>
    private static string ExtractPhotoQuery(string text)
    {
        var cleaned = text
            .Replace("帮我找", "", StringComparison.Ordinal)
            .Replace("查找", "", StringComparison.Ordinal)
            .Replace("搜索", "", StringComparison.Ordinal)
            .Replace("相册里", "", StringComparison.Ordinal)
            .Replace("相册", "", StringComparison.Ordinal)
            .Replace("照片", "", StringComparison.Ordinal)
            .Trim(' ', '，', '。', '？', '！', '"', '“', '”');
        if (cleaned.Length == 0)
        {
            cleaned = "风景";
        }

        return cleaned.Length <= 60 ? cleaned : cleaned[..60];
    }

 /// <summary>
 /// 判断文本是否包含候选关键词集合中的任意一项
 /// </summary>
 /// <param name="lowerText">已转小写文本</param>
 /// <param name="keywords">关键词数组</param>
 /// <returns>命中任意一项时返回真</returns>
    private static bool ContainsAny(string lowerText, ReadOnlySpan<string> keywords)
    {
        foreach (var kw in keywords)
        {
            if (lowerText.Contains(kw, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

 /// <summary>
 /// 匹配围栏代码块的编译期源生成正则
 /// </summary>
 /// <returns>正则表达式实例</returns>
    [GeneratedRegex(@"```[\s\S]*?```", RegexOptions.CultureInvariant)]
    private static partial Regex CodeBlockRegex();

 /// <summary>
 /// 匹配内联反引号, 粗体星号与链接括号等不宜被语音机械朗读符号的源生成正则
 /// </summary>
 /// <returns>正则表达式实例</returns>
    [GeneratedRegex(@"[`*_#>~]+", RegexOptions.CultureInvariant)]
    private static partial Regex MarkdownSyntaxRegex();

 /// <summary>
 /// 折叠多余空白字符的源生成正则
 /// </summary>
 /// <returns>正则表达式实例</returns>
    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespaceRegex();
}
