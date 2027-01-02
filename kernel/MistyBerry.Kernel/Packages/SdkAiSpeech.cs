using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.Kernel.Contracts;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 提供受 ai.invoke 能力, 显式调用方身份与每日预算门控约束的语音合成和语音转写 SDK 端点
/// </summary>
public sealed partial class KernelSdkSocketHost
{
 /// <summary>
 /// 单次语音合成允许的最大字符数上限, 防止超大文本阻塞或耗尽配额
 /// </summary>
    private const int MaxSpeechSynthesisCharacters = 1000;

 /// <summary>
 /// 单次语音转写允许的最大音频字节上限 (4 MiB)
 /// </summary>
    private const int MaxTranscriptionAudioBytes = 4 * 1024 * 1024;

 /// <summary>
 /// 人民币报价折算至系统美元预算账本的保守固定汇率分母, 避免跨币种漏记预算
 /// </summary>
    private const decimal CnyPerUsdBudgetRate = 7.0m;

 /// <summary>
 /// 描述从 ai_models 与 ai_providers 联合查询出的语音路由内部快照
 /// </summary>
 /// <param name="LogicalName">逻辑模型标识</param>
 /// <param name="UpstreamModel">上游模型名称</param>
 /// <param name="Protocol">供应商协议</param>
 /// <param name="BaseUrl">供应商基础地址</param>
 /// <param name="SecretKeyRef">密钥引用键</param>
 /// <param name="InputPricePer1M">百万输入单价</param>
 /// <param name="MetadataJson">扩展元数据 JSON</param>
    private sealed record SpeechRouteRecord(
        string LogicalName,
        string UpstreamModel,
        string Protocol,
        string BaseUrl,
        string? SecretKeyRef,
        string InputPricePer1M,
        string? MetadataJson);

 /// <summary>
 /// 挂载内核 SDK 语音目录查询, 文本转语音合成与音频转文字端点
 /// </summary>
 /// <param name="routes">内核 SDK v1 路由组</param>
    private void MapAiSpeechEndpoints(RouteGroupBuilder routes)
    {
        routes.MapGet("/ai/speech/models", Handle("ai.invoke", ListAiSpeechModelsAsync));
        routes.MapPost("/ai/speech/synthesize", Handle("ai.invoke", SynthesizeSpeechAsync));
        routes.MapPost("/ai/audio/transcriptions", Handle("ai.invoke", TranscribeAudioAsync));
    }

 /// <summary>
 /// 列出当前系统中已启用的语音合成与语音识别模型及音色选项, 不暴露任何密钥引用
 /// </summary>
 /// <param name="ctx">HTTP 请求上下文</param>
 /// <param name="identity">调用应用身份</param>
 /// <returns>脱敏后的语音模型目录 JSON 响应</returns>
    private async Task<IResult> ListAiSpeechModelsAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var accountId = supervisor.ResolveAttributionAccountId(identity.AppId, ctx.Request.Headers);
        if (accountId <= 0 || !await CanUseScopedSdkAsync(ctx, identity.AppId, accountId, "ai.invoke").ConfigureAwait(false))
        {
            return Error(ctx, 403, "access_denied");
        }

        var rows = await aiDb.QueryListAsync("""
            SELECT m.logical_name, m.upstream_model, p.protocol, p.base_url, p.secret_key_ref, m.input_price_per_1m, m.metadata_json
            FROM ai_models m
            JOIN ai_providers p ON p.id = m.provider_id
            WHERE m.enabled = 1 AND p.enabled = 1
            ORDER BY m.is_default DESC, m.id DESC;
            """,
            r => new SpeechRouteRecord(
                r.GetString(0),
                r.GetString(1),
                r.GetString(2),
                r.GetString(3),
                r.GetNullableString(4),
                r.GetString(5),
                r.GetNullableString(6)),
            cancellationToken: ctx.RequestAborted).ConfigureAwait(false);

        var synthesis = new List<MistyBerryAiSpeechModelDto>();
        var transcription = new List<MistyBerryAiSpeechModelDto>();
        foreach (var row in rows)
        {
            var (caps, voices, _) = ParseSpeechMetadata(row.Protocol, row.MetadataJson);
            if (IsSpeechSynthesisRoute(row.Protocol, row.UpstreamModel, caps))
            {
                synthesis.Add(new MistyBerryAiSpeechModelDto(row.LogicalName, row.Protocol, caps, voices));
            }

            if (IsAudioTranscriptionRoute(row.Protocol, row.UpstreamModel, caps))
            {
                transcription.Add(new MistyBerryAiSpeechModelDto(row.LogicalName, row.Protocol, caps, []));
            }
        }

        return Results.Json(
            new MistyBerryAiSpeechCatalogResponse(synthesis.ToArray(), transcription.ToArray()),
            KernelJsonContext.Default.MistyBerryAiSpeechCatalogResponse);
    }

 /// <summary>
 /// 执行受预算门控与显式在途身份保护的文本转语音合成并写入 AI 调用账本
 /// </summary>
 /// <param name="ctx">HTTP 请求上下文</param>
 /// <param name="identity">调用应用身份</param>
 /// <returns>音频 Base64 响应或稳定错误码</returns>
    private async Task<IResult> SynthesizeSpeechAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var ct = ctx.RequestAborted;
        var accountId = supervisor.ResolveAttributionAccountId(identity.AppId, ctx.Request.Headers);
        if (accountId <= 0 || !await CanUseScopedSdkAsync(ctx, identity.AppId, accountId, "ai.invoke").ConfigureAwait(false))
        {
            return Error(ctx, 403, "access_denied");
        }

        var input = await Input(ctx, KernelJsonContext.Default.MistyBerryAiSpeechSynthesizeRequest).ConfigureAwait(false);
        var text = (input.Text ?? string.Empty).Trim();
        if (text.Length == 0 || text.Length > MaxSpeechSynthesisCharacters ||
            !double.IsFinite(input.SpeedRatio) || input.SpeedRatio is < 0.5 or > 2.0)
        {
            return Error(ctx, 400, "invalid_request");
        }

        var format = string.Equals(input.Format, "wav", StringComparison.OrdinalIgnoreCase) ? "wav" : "mp3";
        var route = await FindSpeechRouteAsync(input.ModelLogicalName, synthesis: true, ct).ConfigureAwait(false);
        if (route is null)
        {
            return Error(ctx, 503, "speech_model_not_configured");
        }

        var (_, voices, usdPerThousandChars) = ParseSpeechMetadata(route.Protocol, route.MetadataJson);
        var selectedVoice = ResolveVoiceId(input.VoiceId, voices);
        var charCount = CountUnicodeScalarCharacters(text);
        var isMock = IsMockSpeechProvider(route.Protocol, route.BaseUrl);
        var taskScope = supervisor.BillingTask(identity.AppId, ctx.Request.Headers);
        if (taskScope is null && ctx.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken))
        {
            return Error(ctx, 403, "ai_budget_required");
        }

        var estimatedUsd = isMock
            ? 0m
            : Math.Round(charCount * usdPerThousandChars / 1000m, 8, MidpointRounding.AwayFromZero);
        var charge = isMock
            ? null
            : new AiCharge(
                route.LogicalName,
                route.UpstreamModel,
                "speech_characters",
                Encoding.UTF8.GetByteCount(text),
                "0",
                "0",
                taskScope,
                FixedMaximum: estimatedUsd);

        var gate = await EvaluateAndEnterAiBudgetAsync(identity.AppId, accountId, ct, charge).ConfigureAwait(false);
        if (!gate.Allowed)
        {
            return Error(ctx, 429, gate.ErrorCode ?? "ai_budget_exceeded");
        }

        var watch = Stopwatch.StartNew();
        try
        {
            byte[] audioBytes;
            string mimeType;
            if (isMock)
            {
                audioBytes = BuildDeterministicSilenceWav(durationMs: 120);
                mimeType = "audio/wav";
            }
            else if (string.Equals(route.Protocol, "volcengine-speech", StringComparison.OrdinalIgnoreCase))
            {
                (audioBytes, mimeType) = await CallVolcengineSpeechAsync(
                    route,
                    text,
                    selectedVoice,
                    input.SpeedRatio,
                    format,
                    gate,
                    ct).ConfigureAwait(false);
            }
            else
            {
                (audioBytes, mimeType) = await CallOpenAiCompatibleSpeechAsync(
                    route,
                    text,
                    selectedVoice,
                    input.SpeedRatio,
                    format,
                    gate,
                    ct).ConfigureAwait(false);
            }

            watch.Stop();
            var costText = estimatedUsd.ToString("0.########", CultureInfo.InvariantCulture);
            if (gate.InvocationId is { } invocationId)
            {
                await aiDb.ExecuteWriteAsync("""
                    UPDATE ai_invocations
                    SET prompt_tokens = $chars,
                        completion_tokens = 0,
                        cost_decimal = $cost,
                        duration_ms = $duration,
                        status = 'success',
                        error_message = NULL
                    WHERE id = $id AND status = 'reserved';
                    """,
                    p =>
                    {
                        p.AddWithValue("$chars", charCount);
                        p.AddWithValue("$cost", costText);
                        p.AddWithValue("$duration", watch.ElapsedMilliseconds);
                        p.AddWithValue("$id", invocationId);
                    },
                    ct).ConfigureAwait(false);
            }
            else
            {
                await RecordMockSpeechInvocationAsync(
                    accountId,
                    identity.AppId,
                    route,
                    "speech_characters",
                    charCount,
                    watch.ElapsedMilliseconds,
                    ct).ConfigureAwait(false);
            }

            return Results.Json(
                new MistyBerryAiSpeechSynthesizeResponse(
                    route.LogicalName,
                    selectedVoice,
                    mimeType,
                    Convert.ToBase64String(audioBytes),
                    charCount,
                    costText,
                    watch.ElapsedMilliseconds),
                KernelJsonContext.Default.MistyBerryAiSpeechSynthesizeResponse);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or JsonException or InvalidOperationException)
        {
            if (gate.InvocationId is { } failedId)
            {
                await aiDb.ExecuteWriteAsync("""
                    UPDATE ai_invocations
                    SET duration_ms = $duration,
                        status = 'failed',
                        error_message = 'ai_upstream_failed',
                        cost_decimal = CASE WHEN dispatched = 1 THEN cost_decimal ELSE '0' END
                    WHERE id = $id AND status = 'reserved';
                    """,
                    p =>
                    {
                        p.AddWithValue("$duration", watch.ElapsedMilliseconds);
                        p.AddWithValue("$id", failedId);
                    },
                    CancellationToken.None).ConfigureAwait(false);
            }

            return Error(ctx, 502, "ai_upstream_failed");
        }
        finally
        {
            await FinishAiBudgetAsync(gate).ConfigureAwait(false);
        }
    }

 /// <summary>
 /// 执行受预算门控与显式在途身份保护的音频转文字识别并写入 AI 调用账本
 /// </summary>
 /// <param name="ctx">HTTP 请求上下文</param>
 /// <param name="identity">调用应用身份</param>
 /// <returns>转写文本响应或稳定错误码</returns>
    private async Task<IResult> TranscribeAudioAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var ct = ctx.RequestAborted;
        var accountId = supervisor.ResolveAttributionAccountId(identity.AppId, ctx.Request.Headers);
        if (accountId <= 0 || !await CanUseScopedSdkAsync(ctx, identity.AppId, accountId, "ai.invoke").ConfigureAwait(false))
        {
            return Error(ctx, 403, "access_denied");
        }

        var input = await Input(ctx, KernelJsonContext.Default.MistyBerryAiAudioTranscriptionRequest).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(input.AudioBase64))
        {
            return Error(ctx, 400, "invalid_request");
        }

        byte[] audioBytes;
        try
        {
            audioBytes = Convert.FromBase64String(input.AudioBase64.Trim());
        }
        catch (FormatException)
        {
            return Error(ctx, 400, "invalid_request");
        }

        if (audioBytes.Length == 0 || audioBytes.Length > MaxTranscriptionAudioBytes)
        {
            return Error(ctx, 400, "invalid_request");
        }

        var route = await FindSpeechRouteAsync(input.ModelLogicalName, synthesis: false, ct).ConfigureAwait(false);
        if (route is null)
        {
            return Error(ctx, 503, "speech_model_not_configured");
        }

        var isMock = IsMockSpeechProvider(route.Protocol, route.BaseUrl);
        var taskScope = supervisor.BillingTask(identity.AppId, ctx.Request.Headers);
        if (taskScope is null && ctx.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken))
        {
            return Error(ctx, 403, "ai_budget_required");
        }

        var unitPrice = decimal.TryParse(route.InputPricePer1M, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) && parsed > 0m
            ? parsed
            : 0m;
        var estimatedTokens = Math.Max(16, audioBytes.Length / 256);
        var estimatedUsd = isMock
            ? 0m
            : Math.Round(estimatedTokens * unitPrice / 1_000_000m, 8, MidpointRounding.AwayFromZero);

        var charge = isMock
            ? null
            : new AiCharge(
                route.LogicalName,
                route.UpstreamModel,
                "audio_transcription",
                audioBytes.Length,
                route.InputPricePer1M,
                "0",
                taskScope,
                FixedMaximum: estimatedUsd);

        var gate = await EvaluateAndEnterAiBudgetAsync(identity.AppId, accountId, ct, charge).ConfigureAwait(false);
        if (!gate.Allowed)
        {
            return Error(ctx, 429, gate.ErrorCode ?? "ai_budget_exceeded");
        }

        var watch = Stopwatch.StartNew();
        try
        {
            string transcript;
            if (isMock)
            {
                transcript = "Mock transcription ok";
            }
            else
            {
                transcript = await CallOpenAiCompatibleTranscriptionAsync(
                    route,
                    audioBytes,
                    input.MimeType,
                    input.Language,
                    gate,
                    ct).ConfigureAwait(false);
            }

            watch.Stop();
            var costText = estimatedUsd.ToString("0.########", CultureInfo.InvariantCulture);
            if (gate.InvocationId is { } invocationId)
            {
                await aiDb.ExecuteWriteAsync("""
                    UPDATE ai_invocations
                    SET prompt_tokens = $tokens,
                        completion_tokens = 0,
                        cost_decimal = $cost,
                        duration_ms = $duration,
                        status = 'success',
                        error_message = NULL
                    WHERE id = $id AND status = 'reserved';
                    """,
                    p =>
                    {
                        p.AddWithValue("$tokens", estimatedTokens);
                        p.AddWithValue("$cost", costText);
                        p.AddWithValue("$duration", watch.ElapsedMilliseconds);
                        p.AddWithValue("$id", invocationId);
                    },
                    ct).ConfigureAwait(false);
            }
            else
            {
                await RecordMockSpeechInvocationAsync(
                    accountId,
                    identity.AppId,
                    route,
                    "audio_transcription",
                    estimatedTokens,
                    watch.ElapsedMilliseconds,
                    ct).ConfigureAwait(false);
            }

            return Results.Json(
                new MistyBerryAiAudioTranscriptionResponse(
                    route.LogicalName,
                    transcript,
                    input.Language,
                    costText,
                    watch.ElapsedMilliseconds),
                KernelJsonContext.Default.MistyBerryAiAudioTranscriptionResponse);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or JsonException or InvalidOperationException)
        {
            if (gate.InvocationId is { } failedId)
            {
                await aiDb.ExecuteWriteAsync("""
                    UPDATE ai_invocations
                    SET duration_ms = $duration,
                        status = 'failed',
                        error_message = 'ai_upstream_failed',
                        cost_decimal = CASE WHEN dispatched = 1 THEN cost_decimal ELSE '0' END
                    WHERE id = $id AND status = 'reserved';
                    """,
                    p =>
                    {
                        p.AddWithValue("$duration", watch.ElapsedMilliseconds);
                        p.AddWithValue("$id", failedId);
                    },
                    CancellationToken.None).ConfigureAwait(false);
            }

            return Error(ctx, 502, "ai_upstream_failed");
        }
        finally
        {
            await FinishAiBudgetAsync(gate).ConfigureAwait(false);
        }
    }

 /// <summary>
 /// 按可选逻辑模型名称查找首个已启用的语音合成或语音转写模型路由
 /// </summary>
 /// <param name="logicalName">可选指定逻辑模型名</param>
 /// <param name="synthesis">为真时筛选语音合成模型, 为假时筛选语音转写模型</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>匹配的路由记录或空值</returns>
    private async Task<SpeechRouteRecord?> FindSpeechRouteAsync(string? logicalName, bool synthesis, CancellationToken ct)
    {
        var trimmed = string.IsNullOrWhiteSpace(logicalName) ? null : logicalName.Trim();
        var candidates = await aiDb.QueryListAsync("""
            SELECT m.logical_name, m.upstream_model, p.protocol, p.base_url, p.secret_key_ref, m.input_price_per_1m, m.metadata_json
            FROM ai_models m
            JOIN ai_providers p ON p.id = m.provider_id
            WHERE m.enabled = 1 AND p.enabled = 1
              AND ($name IS NULL OR m.logical_name = $name)
            ORDER BY m.is_default DESC, m.id DESC;
            """,
            r => new SpeechRouteRecord(
                r.GetString(0),
                r.GetString(1),
                r.GetString(2),
                r.GetString(3),
                r.GetNullableString(4),
                r.GetString(5),
                r.GetNullableString(6)),
            p => p.AddWithValue("$name", (object?)trimmed ?? DBNull.Value),
            ct).ConfigureAwait(false);

        foreach (var candidate in candidates)
        {
            var (caps, _, _) = ParseSpeechMetadata(candidate.Protocol, candidate.MetadataJson);
            if (synthesis && IsSpeechSynthesisRoute(candidate.Protocol, candidate.UpstreamModel, caps))
            {
                return candidate;
            }

            if (!synthesis && IsAudioTranscriptionRoute(candidate.Protocol, candidate.UpstreamModel, caps))
            {
                return candidate;
            }
        }

        return null;
    }

 /// <summary>
 /// 从模型 metadata_json 解析能力字符串, 音色选项列表与折合美元的千字符单价
 /// </summary>
 /// <param name="protocol">供应商协议标识</param>
 /// <param name="metadataJson">模型元数据 JSON 文本</param>
 /// <returns>能力字符串, 音色数组及每千字符美元单价</returns>
    private static (string Capabilities, MistyBerryAiSpeechVoiceOptionDto[] Voices, decimal UsdPerThousandChars) ParseSpeechMetadata(
        string protocol,
        string? metadataJson)
    {
        var capabilities = string.Equals(protocol, "volcengine-speech", StringComparison.OrdinalIgnoreCase)
            ? "SpeechSynthesis"
            : string.Empty;
        var voices = new List<MistyBerryAiSpeechVoiceOptionDto>();
        var usdPerThousand = 0.02m;

        if (!string.IsNullOrWhiteSpace(metadataJson))
        {
            try
            {
                var root = JsonNode.Parse(metadataJson) as JsonObject;
                if (root?["capabilities"]?.ToString() is { Length: > 0 } capText)
                {
                    capabilities = capText;
                }

                if (root?["speech"] is JsonObject speechObj)
                {
                    if (speechObj["voices"] is JsonArray voiceArr)
                    {
                        foreach (var item in voiceArr)
                        {
                            if (item is JsonObject vObj &&
                                vObj["id"]?.ToString() is { Length: > 0 } vid &&
                                vObj["name"]?.ToString() is { Length: > 0 } vname)
                            {
                                voices.Add(new MistyBerryAiSpeechVoiceOptionDto(vid.Trim(), vname.Trim()));
                            }
                        }
                    }

                    if (speechObj["pricing"] is JsonObject pricingObj &&
                        pricingObj["perThousandCharacters"]?.ToString() is { Length: > 0 } priceRaw &&
                        decimal.TryParse(priceRaw, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) &&
                        parsed >= 0m)
                    {
                        var currency = pricingObj["currency"]?.ToString();
                        usdPerThousand = string.Equals(currency, "CNY", StringComparison.OrdinalIgnoreCase)
                            ? Math.Round(parsed / CnyPerUsdBudgetRate, 8, MidpointRounding.AwayFromZero)
                            : parsed;
                    }
                }
            }
            catch (JsonException)
            {
            }
        }

        if (voices.Count == 0)
        {
            voices.Add(new MistyBerryAiSpeechVoiceOptionDto("alloy", "MistyBerry Silicon Default"));
        }

        return (capabilities, voices.ToArray(), usdPerThousand);
    }

 /// <summary>
 /// 判断指定路由是否具备文本转语音合成能力
 /// </summary>
 /// <param name="protocol">供应商协议</param>
 /// <param name="upstreamModel">上游模型名</param>
 /// <param name="capabilities">能力配置串</param>
 /// <returns>支持语音合成时返回真</returns>
    private static bool IsSpeechSynthesisRoute(string protocol, string upstreamModel, string capabilities)
    {
        if (string.Equals(protocol, "volcengine-speech", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (capabilities.Contains("SpeechSynthesis", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return upstreamModel.Contains("tts", StringComparison.OrdinalIgnoreCase);
    }

 /// <summary>
 /// 判断指定路由是否具备音频转文字识别能力
 /// </summary>
 /// <param name="protocol">供应商协议</param>
 /// <param name="upstreamModel">上游模型名</param>
 /// <param name="capabilities">能力配置串</param>
 /// <returns>支持语音转写时返回真</returns>
    private static bool IsAudioTranscriptionRoute(string protocol, string upstreamModel, string capabilities)
    {
        if (capabilities.Contains("SpeechRecognition", StringComparison.OrdinalIgnoreCase) ||
            capabilities.Contains("Transcription", StringComparison.OrdinalIgnoreCase) ||
            capabilities.Contains("AudioTranscription", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return upstreamModel.Contains("whisper", StringComparison.OrdinalIgnoreCase) ||
               upstreamModel.Contains("sensevoice", StringComparison.OrdinalIgnoreCase) ||
               upstreamModel.Contains("paraformer", StringComparison.OrdinalIgnoreCase) ||
               upstreamModel.Contains("transcribe", StringComparison.OrdinalIgnoreCase);
    }

 /// <summary>
 /// 判断是否为离线单测使用的模拟语音供应商
 /// </summary>
 /// <param name="protocol">供应商协议</param>
 /// <param name="baseUrl">供应商基础地址</param>
 /// <returns>模拟模式时返回真</returns>
    private static bool IsMockSpeechProvider(string protocol, string baseUrl)
    {
        return string.Equals(protocol, "mock", StringComparison.OrdinalIgnoreCase) ||
               baseUrl.StartsWith("mock://", StringComparison.OrdinalIgnoreCase);
    }

 /// <summary>
 /// 解析目标音色标识, 未指定或不在允许清单内时回退首个已登记音色
 /// </summary>
 /// <param name="requestedVoiceId">请求音色标识</param>
 /// <param name="voices">模型可用音色列表</param>
 /// <returns>有效音色标识</returns>
    private static string ResolveVoiceId(string? requestedVoiceId, MistyBerryAiSpeechVoiceOptionDto[] voices)
    {
        if (!string.IsNullOrWhiteSpace(requestedVoiceId))
        {
            var trimmed = requestedVoiceId.Trim();
            foreach (var item in voices)
            {
                if (string.Equals(item.Id, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    return item.Id;
                }
            }
        }

        return voices.Length > 0 ? voices[0].Id : "alloy";
    }

 /// <summary>
 /// 按 Unicode 标量值统计实际字符数, 避免代理对被重复双计
 /// </summary>
 /// <param name="text">输入文本</param>
 /// <returns>正整数字符计数</returns>
    private static int CountUnicodeScalarCharacters(string text)
    {
        var count = 0;
        foreach (var _ in text.EnumerateRunes())
        {
            count++;
        }

        return Math.Max(1, count);
    }

 /// <summary>
 /// 调用 OpenAI 兼容协议 /audio/speech 端点获取合成音频字节
 /// </summary>
 /// <param name="route">语音路由记录</param>
 /// <param name="text">待合成文本</param>
 /// <param name="voiceId">目标音色标识</param>
 /// <param name="speedRatio">语速倍率</param>
 /// <param name="format">目标编码格式</param>
 /// <param name="gate">预算门控凭证</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>音频字节数组与 MIME 类型</returns>
    private async Task<(byte[] Bytes, string MimeType)> CallOpenAiCompatibleSpeechAsync(
        SpeechRouteRecord route,
        string text,
        string voiceId,
        double speedRatio,
        string format,
        AiBudgetGateResult gate,
        CancellationToken ct)
    {
        var body = await supervisor.InvokeRuntimeAsync(new JsonObject
        {
            ["operation"] = "speech", ["provider"] = "openai-compatible", ["text"] = text,
            ["voice"] = voiceId, ["speed"] = speedRatio, ["format"] = format
        }, null, ct);
        body["model"] = route.UpstreamModel;
        using var response = await ModelRequest(
            route.BaseUrl.TrimEnd('/') + "/audio/speech",
            route.SecretKeyRef,
            body,
            gate,
            ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        if (bytes.Length == 0)
        {
            throw new InvalidDataException("Empty speech audio payload");
        }

        var mime = response.Content.Headers.ContentType?.MediaType;
        if (string.IsNullOrWhiteSpace(mime))
        {
            mime = format == "wav" ? "audio/wav" : "audio/mpeg";
        }

        return (bytes, mime);
    }

 /// <summary>
 /// 调用火山引擎语音合成 seed-tts-2.0 HTTPS 接口并解码返回的 Base64 音频
 /// </summary>
 /// <param name="route">语音路由记录</param>
 /// <param name="text">待合成文本</param>
 /// <param name="voiceId">音色标识</param>
 /// <param name="speedRatio">语速倍率</param>
 /// <param name="format">音频格式</param>
 /// <param name="gate">预算门控凭证</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>音频字节数组与 MIME 类型</returns>
    private async Task<(byte[] Bytes, string MimeType)> CallVolcengineSpeechAsync(
        SpeechRouteRecord route,
        string text,
        string voiceId,
        double speedRatio,
        string format,
        AiBudgetGateResult gate,
        CancellationToken ct)
    {
        string? rawSecret = null;
        if (!string.IsNullOrWhiteSpace(route.SecretKeyRef))
        {
            rawSecret = await secretVault.TryResolveReferenceAsync(route.SecretKeyRef, null, ct).ConfigureAwait(false);
        }

        var token = MistyBerry.Kernel.SystemTools.SecretVaultService.ExtractCredentialField(
            rawSecret,
            "accessToken",
            "token",
            "apiKey",
            "api_key",
            "value") ?? throw new InvalidDataException("Missing speech credential");
        var appId = MistyBerry.Kernel.SystemTools.SecretVaultService.ExtractCredentialField(rawSecret, "appId", "app_id") ?? "mistyberry";

        var endpoint = route.BaseUrl.TrimEnd('/') + "/api/v1/tts";
        var payload = await supervisor.InvokeRuntimeAsync(new JsonObject
        {
            ["operation"] = "speech", ["provider"] = "volcengine-speech", ["text"] = text,
            ["voice"] = voiceId, ["speed"] = speedRatio, ["format"] = format
        }, null, ct);
        payload["app"]!["appid"] = appId;

        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer;", token);
        req.Content = JsonContent.Create(payload, KernelJsonContext.Default.JsonObject);
        await MarkDispatchedAsync(gate, ct).ConfigureAwait(false);
        using var resp = await externalHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        var doc = await resp.Content.ReadFromJsonAsync(KernelJsonContext.Default.JsonObject, ct).ConfigureAwait(false);
        var dataB64 = doc?["data"]?.ToString();
        if (string.IsNullOrWhiteSpace(dataB64))
        {
            throw new InvalidDataException("Volcengine speech response missing data field");
        }

        var bytes = Convert.FromBase64String(dataB64);
        if (bytes.Length == 0)
        {
            throw new InvalidDataException("Decoded speech audio is empty");
        }

        return (bytes, format == "wav" ? "audio/wav" : "audio/mpeg");
    }

 /// <summary>
 /// 调用 OpenAI 兼容协议 /audio/transcriptions 端点执行多部分表单音频转写
 /// </summary>
 /// <param name="route">语音路由记录</param>
 /// <param name="audioBytes">原始音频字节</param>
 /// <param name="mimeType">音频 MIME 类型</param>
 /// <param name="language">可选语言提示码</param>
 /// <param name="gate">预算门控凭证</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>识别出的非空文本字符串</returns>
    private async Task<string> CallOpenAiCompatibleTranscriptionAsync(
        SpeechRouteRecord route,
        byte[] audioBytes,
        string mimeType,
        string? language,
        AiBudgetGateResult gate,
        CancellationToken ct)
    {
        var safeMime = string.IsNullOrWhiteSpace(mimeType) ? "audio/wav" : mimeType.Trim();
        var result = await supervisor.InvokeRuntimeAsync(new JsonObject
        {
            ["operation"] = "transcription", ["mime"] = safeMime, ["language"] = language
        }, async channel =>
        {
            var options = await channel.ReadAsync(ct);
            var ext = options["extension"]?.ToString();
            if (ext is not ("wav" or "webm" or "ogg"))
            {
                throw new InvalidDataException();
            }
            using var form = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(audioBytes);
            fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse(safeMime);
            form.Add(fileContent, "file", $"speech.{ext}");
            form.Add(new StringContent(route.UpstreamModel, Encoding.UTF8), "model");
            if (options["language"]?.ToString() is { Length: > 0 } locale)
            {
                form.Add(new StringContent(locale, Encoding.UTF8), "language");
            }

            using var req = new HttpRequestMessage(HttpMethod.Post, route.BaseUrl.TrimEnd('/') + "/audio/transcriptions")
            {
                Content = form,
            };
            if (!string.IsNullOrWhiteSpace(route.SecretKeyRef))
            {
                var rawToken = await secretVault.TryResolveReferenceAsync(route.SecretKeyRef, null, ct).ConfigureAwait(false);
                var token = MistyBerry.Kernel.SystemTools.SecretVaultService.ExtractCredentialField(
                    rawToken,
                    "apiKey",
                    "api_key",
                    "token",
                    "value") ?? throw new InvalidDataException("Missing transcription credential");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            await MarkDispatchedAsync(gate, ct).ConfigureAwait(false);
            using var resp = await externalHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            var json = await resp.Content.ReadFromJsonAsync(KernelJsonContext.Default.JsonObject, ct).ConfigureAwait(false);
            await channel.SendAsync(new JsonObject { ["body"] = json }, ct);
            return await channel.ResultAsync(ct);
        }, ct);
        return result["text"]!.ToString();
    }

 /// <summary>
 /// 记录模拟语音供应商的零成本账本条目, 便于测试与调用记录审阅
 /// </summary>
 /// <param name="accountId">归属账号标识</param>
 /// <param name="appId">调用应用标识</param>
 /// <param name="route">命中路由记录</param>
 /// <param name="meter">计量单位名称</param>
 /// <param name="units">计量数量</param>
 /// <param name="durationMs">耗时毫秒数</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>异步落库任务</returns>
    private Task RecordMockSpeechInvocationAsync(
        long accountId,
        string appId,
        SpeechRouteRecord route,
        string meter,
        int units,
        long durationMs,
        CancellationToken ct)
    {
        return aiDb.ExecuteWriteAsync("""
            INSERT INTO ai_invocations(
                id, account_id, caller_source, model_logical_name, upstream_model,
                prompt_tokens, completion_tokens, cost_decimal, duration_ms, status, meter, created_at_ms, dispatched)
            VALUES($id, $account, $source, $model, $upstream, $units, 0, '0', $duration, 'success', $meter, $now, 0);
            """,
            p =>
            {
                p.AddWithValue("$id", MistyBerry.Sqlite.SnowflakeId.NewId());
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$source", $"app:{appId}");
                p.AddWithValue("$model", route.LogicalName);
                p.AddWithValue("$upstream", route.UpstreamModel);
                p.AddWithValue("$units", units);
                p.AddWithValue("$duration", durationMs);
                p.AddWithValue("$meter", meter);
                p.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            },
            ct);
    }

 /// <summary>
 /// 生成确定性单声道 16kHz 16-bit PCM 静音 WAV 字节块, 供离线模拟与测试使用
 /// </summary>
 /// <param name="durationMs">音频时长毫秒数</param>
 /// <returns>标准 RIFF WAV 音频字节数组</returns>
    internal static byte[] BuildDeterministicSilenceWav(int durationMs)
    {
        var sampleRate = 16000;
        var sampleCount = Math.Max(160, sampleRate * Math.Clamp(durationMs, 20, 1000) / 1000);
        var dataSize = sampleCount * 2;
        var buffer = new byte[44 + dataSize];
        Encoding.ASCII.GetBytes("RIFF").CopyTo(buffer, 0);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(4, 4), 36 + dataSize);
        Encoding.ASCII.GetBytes("WAVEfmt ").CopyTo(buffer, 8);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(16, 4), 16);
        BinaryPrimitives.WriteInt16LittleEndian(buffer.AsSpan(20, 2), 1);
        BinaryPrimitives.WriteInt16LittleEndian(buffer.AsSpan(22, 2), 1);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(24, 4), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(28, 4), sampleRate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(buffer.AsSpan(32, 2), 2);
        BinaryPrimitives.WriteInt16LittleEndian(buffer.AsSpan(34, 2), 16);
        Encoding.ASCII.GetBytes("data").CopyTo(buffer, 36);
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(40, 4), dataSize);
        return buffer;
    }
}
