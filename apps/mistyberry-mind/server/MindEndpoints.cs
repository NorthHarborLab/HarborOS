using System.Text.Json;
using MistyBerry.AppSdk;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 注册面向主脑星冕工作台, 桌面空间伴生舱与小组件的账号隔离 REST 与 SSE 流式对话路由
/// </summary>
internal static class MindEndpoints
{
 /// <summary>
 /// 拦截并核验所有请求的调用方账号身份, 拒绝无身份或后台委托令牌越权访问并统一输出双语错误信封
 /// </summary>
 /// <param name="ctx">当前 HTTP 请求上下文</param>
 /// <param name="next">后续路由中间件</param>
 /// <returns>请求处理完成任务</returns>
    internal static async Task HandleRequestAsync(HttpContext ctx, RequestDelegate next)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        try
        {
            var path = ctx.Request.Path.Value ?? string.Empty;
            var isShutdownHook = string.Equals(path, "/_mistyberry/hooks/shutdown", StringComparison.Ordinal);
            if (isShutdownHook)
            {
                if (ctx.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderAccountId))
                {
                    throw new MindApiException(
                        StatusCodes.Status403Forbidden,
                        "access_denied",
                        "停机生命周期钩子仅允许内核直接调用",
                        "Lifecycle hooks may only be invoked directly by the kernel");
                }
            }
            else
            {
                var caller = ctx.GetMistyBerryCaller();
                if (caller.AccountId <= 0)
                {
                    throw new MindApiException(
                        StatusCodes.Status403Forbidden,
                        "access_denied",
                        "缺少已验证的前台在途账号身份",
                        "Missing verified in-flight caller account identity");
                }

                if (ctx.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken))
                {
                    throw new MindApiException(
                        StatusCodes.Status403Forbidden,
                        "access_denied",
                        "后台委托令牌禁止访问主脑前台交互接口",
                        "Background delegated tokens cannot access foreground Mind endpoints");
                }
            }

            await next(ctx).ConfigureAwait(false);
        }
        catch (MindApiException ex) when (!ctx.Response.HasStarted)
        {
            await MindLocalizer.WriteErrorAsync(ctx, ex.StatusCode, ex.ErrorCode, ex.ZhMessage, ex.EnMessage)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is BadHttpRequestException or JsonException && !ctx.Response.HasStarted)
        {
            await MindLocalizer.WriteErrorAsync(
                    ctx,
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "请求参数格式无效",
                    "Invalid request payload format")
                .ConfigureAwait(false);
        }
    }

 /// <summary>
 /// 绑定主脑工作台总览, 文字与语音多模态对话, Soma 调质去皮, 透明记忆墙, 性格底色与语音桥接端点
 /// </summary>
 /// <param name="app">已启用 MistyBerry 网关的 WebApplication</param>
 /// <param name="store">私有 mind.db 存储门控</param>
 /// <param name="cortex">主脑统帅与脑核调度服务</param>
 /// <param name="speech">受控语音桥接服务</param>
    internal static void Map(
        WebApplication app,
        MindStore store,
        MindCortexService cortex,
        IMindSpeechBridge speech)
    {
        MindTurnStream.Map(app, cortex);
        MindCompanionEndpoints.Map(app, store, cortex);
        MindWorkshopEndpoints.Map(app, store, cortex);
        MindGrowth.Map(app, store, cortex);
        app.MapGet("/browser/targets", (HttpContext ctx, CancellationToken ct) =>
            cortex.BrowserTargetsAsync(ctx.GetMistyBerryCaller().TraceId, ct));
        app.MapPost("/browser/action", (HttpContext ctx, MindBrowserAction body, CancellationToken ct) =>
            cortex.BrowserActionAsync(ctx.GetMistyBerryCaller().TraceId, body, ct));
        app.MapGet("/operations", async (HttpContext ctx, CancellationToken ct) =>
        {
            var account = ctx.GetMistyBerryCaller().AccountId;
            await store.EnsureAccountInitializedAsync(account, MindLocalizer.PrefersEnglish(ctx), ct);
            return Results.Json(await cortex.OperationsAsync(account, ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId].ToString(), ct), MindJsonContext.Default.JsonObject);
        });
        app.MapPost("/plans", async (HttpContext ctx, MindPlanAction action, CancellationToken ct) =>
        {
            await cortex.PlanAsync(ctx.GetMistyBerryCaller().AccountId, ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId].ToString(), action, ct);
            return Results.NoContent();
        });
        app.MapGet("/overview", async (HttpContext ctx, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var traceId = ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId].ToString();
            int? localHour = null;
            if (int.TryParse(ctx.Request.Query["localHour"], out var parsedHour) && parsedHour is >= 0 and <= 23)
            {
                localHour = parsedHour;
            }

            var forceRefresh = string.Equals(ctx.Request.Query["refresh"], "true", StringComparison.OrdinalIgnoreCase);
            var overview = await cortex.BuildOverviewAsync(
                caller,
                traceId,
                MindLocalizer.PrefersEnglish(ctx),
                localHour,
                ct,
                forceRefresh).ConfigureAwait(false);
            return Results.Json(overview, MindJsonContext.Default.MindOverviewResponse);
        });

        app.MapGet("/conversations", async (HttpContext ctx, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var list = await store.ListConversationsAsync(caller.AccountId, MindLocalizer.PrefersEnglish(ctx), ct)
                .ConfigureAwait(false);
            return Results.Json(list, MindJsonContext.Default.MindConversationDtoArray);
        });

        app.MapPost("/conversations", async (HttpContext ctx, MindCreateConversationRequest body, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var created = await store.CreateConversationAsync(
                caller.AccountId,
                body.Title,
                MindLocalizer.PrefersEnglish(ctx),
                ct).ConfigureAwait(false);
            return Results.Json(created, MindJsonContext.Default.MindConversationDto, statusCode: StatusCodes.Status201Created);
        });

        app.MapGet("/conversations/{conversationId}/turns", async (HttpContext ctx, string conversationId, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var (_, turns) = await store.GetConversationWithTurnsAsync(
                caller.AccountId,
                conversationId,
                MindLocalizer.PrefersEnglish(ctx),
                ct).ConfigureAwait(false);
            return Results.Json(turns, MindJsonContext.Default.MindTurnDtoArray);
        });

        // 同步 JSON 对话端点 (同时适用文字交流、语音转写后交流与桌面云母伴随栏极速发送)
        app.MapPost("/turns", async (HttpContext ctx, MindSendTurnRequest body, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var traceId = ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId].ToString();
            var result = await cortex.ExecuteTurnAsync(
                caller,
                traceId,
                body,
                MindLocalizer.PrefersEnglish(ctx),
                onFrame: null,
                ct).ConfigureAwait(false);
            return Results.Json(result, MindJsonContext.Default.MindTurnResultResponse);
        });

        // 交互式一次性 SSE 流式文字 + 语音对话端点 (遵循前端规范: 任务结束立即关闭释放)
        app.MapPost("/turns/stream", async (HttpContext ctx, MindSendTurnRequest body, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var traceId = ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId].ToString();
            var prefersEn = MindLocalizer.PrefersEnglish(ctx);

            ctx.Response.StatusCode = StatusCodes.Status200OK;
            ctx.Response.ContentType = "text/event-stream; charset=utf-8";
            ctx.Response.Headers.CacheControl = "no-cache";
            ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpResponseBodyFeature>()?.DisableBuffering();
            await ctx.Response.StartAsync(ct).ConfigureAwait(false);

            async Task WriteFrameAsync(MindStreamFrameDto frame)
            {
                var payload = JsonSerializer.Serialize(frame, MindJsonContext.Default.MindStreamFrameDto);
                await ctx.Response.WriteAsync($"event: {frame.Type}\ndata: {payload}\n\n", ct).ConfigureAwait(false);
                await ctx.Response.Body.FlushAsync(ct).ConfigureAwait(false);
            }

            try
            {
                await cortex.ExecuteTurnAsync(caller, traceId, body, prefersEn, WriteFrameAsync, ct).ConfigureAwait(false);
            }
            catch (MindApiException ex)
            {
                var msg = prefersEn ? ex.EnMessage : ex.ZhMessage;
                await WriteFrameAsync(new MindStreamFrameDto(Type: "error", ErrorCode: ex.ErrorCode, ErrorMessage: msg))
                    .ConfigureAwait(false);
            }
        });

        app.MapPut("/persona", async (HttpContext ctx, MindPersonaUpdateRequest body, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var updated = await store.UpdatePersonaAsync(
                caller.AccountId,
                body,
                MindLocalizer.PrefersEnglish(ctx),
                ct).ConfigureAwait(false);
            return Results.Json(updated, MindJsonContext.Default.MindPersonaProfileDto);
        });

        app.MapPost("/soma/ground", async (HttpContext ctx, MindGroundRequest body, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var (modulators, gate) = await store.GroundModulatorAsync(
                caller.AccountId,
                body,
                baselineMetric: 1.0,
                MindLocalizer.PrefersEnglish(ctx),
                ct).ConfigureAwait(false);
            return Results.Json(
                new MindSomaEvaluationResponse("grounded", null, null, body.DedupeKey ?? body.ModulatorKey, modulators, gate),
                MindJsonContext.Default.MindSomaEvaluationResponse);
        });

        // 演练只计算快照, 不使用调用方提供的事件编号或写入真实积分
        app.MapPost("/soma/events", async (HttpContext ctx, MindSomaEventInput body, CancellationToken ct) =>
        {
            var (mods, gate) = await store.GetSomaSnapshotAsync(ctx.GetMistyBerryCaller().AccountId,
                MindLocalizer.PrefersEnglish(ctx), ct: ct);
            var preview = MindStore.PreviewPulse(mods, gate, body);
            return Results.Json(preview, MindJsonContext.Default.MindSomaEvaluationResponse);
        });

        app.MapGet("/memories", async (HttpContext ctx, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var items = await store.ListMemoriesAsync(caller.AccountId, MindLocalizer.PrefersEnglish(ctx), ct)
                .ConfigureAwait(false);
            return Results.Json(items, MindJsonContext.Default.MindMemoryItemDtoArray);
        });

        app.MapPost("/memories", async (HttpContext ctx, MindUpsertMemoryRequest body, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            if (body.Action is not (null or "upsert" or "correct" or "confirm"))
            {
                throw new MindApiException(400, "invalid_request", "无效的记忆操作", "Invalid memory action");
            }
            var item = await store.UpsertMemoryAsync(
                caller.AccountId,
                body,
                sourceRef: "manual-crystal",
                MindLocalizer.PrefersEnglish(ctx),
                ct).ConfigureAwait(false);
            return Results.Json(item, MindJsonContext.Default.MindMemoryItemDto, statusCode: StatusCodes.Status201Created);
        });

        app.MapDelete("/memories/{memoryId}", async (HttpContext ctx, string memoryId, int? version, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var removed = await store.ForgetMemoryAsync(caller.AccountId, memoryId, ct, version).ConfigureAwait(false);
            if (!removed && version.HasValue)
            {
                throw new MindApiException(409, "memory_conflict", "记忆已变化，请刷新后重试", "Memory changed. Refresh and retry.");
            }
            if (!removed)
            {
                throw new MindApiException(404, "not_found", "未找到该记忆条目", "Memory entry not found");
            }

            return Results.NoContent();
        });

        app.MapGet("/sanctuary", async (HttpContext ctx, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var notes = await store.ListSanctuaryNotesAsync(caller.AccountId, MindLocalizer.PrefersEnglish(ctx), ct)
                .ConfigureAwait(false);
            return Results.Json(notes, MindJsonContext.Default.MindSanctuaryNoteDtoArray);
        });

        app.MapGet("/speech/models", async (HttpContext ctx, CancellationToken ct) =>
        {
            var traceId = ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId].ToString();
            var catalog = await speech.GetSpeechCatalogAsync(traceId, ct).ConfigureAwait(false);
            return Results.Json(catalog, MindJsonContext.Default.MindSpeechCatalogDto);
        });

        app.MapPost("/speech/synthesize", async (HttpContext ctx, MindSpeechSynthesizeInput body, CancellationToken ct) =>
        {
            var traceId = ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId].ToString();
            var output = await speech.TrySynthesizeAsync(body, traceId, ct).ConfigureAwait(false);
            if (output is null)
            {
                throw new MindApiException(
                    503,
                    "speech_model_not_configured",
                    "未配置系统语音合成模型，已自动启用浏览器本地语音播报",
                    "No system speech synthesis model is configured; falling back to browser speech synthesis");
            }

            return Results.Json(output, MindJsonContext.Default.MindSpeechSynthesizeOutput);
        });

        app.MapPost("/speech/transcribe", async (HttpContext ctx, MindAudioTranscribeInput body, CancellationToken ct) =>
        {
            var traceId = ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId].ToString();
            var output = await speech.TranscribeAsync(body, traceId, ct).ConfigureAwait(false);
            return Results.Json(output, MindJsonContext.Default.MindAudioTranscribeOutput);
        });
    }
}
