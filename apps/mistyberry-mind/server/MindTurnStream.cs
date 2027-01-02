using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;
using MistyBerry.AppSdk;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 将只读直连事件流与显式在途提交配对, 输入和付费调用仅经过授权写请求
/// </summary>
internal static class MindTurnStream
{
    /// <summary>
    /// 在本进程内按账号和随机编号关联一个有界流与一个写入者
    /// </summary>
    /// <param name="app">主脑网关宿主</param>
    /// <param name="cortex">在途执行服务</param>
    internal static void Map(WebApplication app, MindCortexService cortex)
    {
        var waiting = new ConcurrentDictionary<(long Account, string Id),
            (ChannelWriter<MindStreamFrameDto> Writer, CancellationToken Closed)>();
        app.MapGet("/turns/events", async (HttpContext ctx, CancellationToken ct) =>
        {
            var account = ctx.GetMistyBerryCaller().AccountId;
            if (waiting.Count >= 64 || waiting.Keys.Count(k => k.Account == account) >= 4)
            {
                ctx.Response.StatusCode = 429;
                return;
            }
            var id = MindStore.NewId("stream");
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
            lifetime.CancelAfter(TimeSpan.FromMinutes(3));
            var frames = Channel.CreateBounded<MindStreamFrameDto>(32);
            waiting[(account, id)] = (frames.Writer, lifetime.Token);
            try
            {
                ctx.Response.ContentType = "text/event-stream; charset=utf-8";
                ctx.Response.Headers.CacheControl = "no-store";
                ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpResponseBodyFeature>()?.DisableBuffering();
                await ctx.Response.WriteAsync($"event: ready\ndata: {{\"type\":\"ready\",\"streamId\":\"{id}\"}}\n\n", lifetime.Token);
                await ctx.Response.Body.FlushAsync(lifetime.Token);
                await foreach (var frame in frames.Reader.ReadAllAsync(lifetime.Token))
                {
                    var payload = JsonSerializer.Serialize(frame, MindJsonContext.Default.MindStreamFrameDto);
                    await ctx.Response.WriteAsync($"event: {frame.Type}\ndata: {payload}\n\n", lifetime.Token);
                    await ctx.Response.Body.FlushAsync(lifetime.Token);
                }
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
            {
                // 读端离开或到期, 统一在退出时取消写端
            }
            finally
            {
                waiting.TryRemove((account, id), out _);
                await lifetime.CancelAsync();
                frames.Writer.TryComplete();
            }
        });

        app.MapPost("/turns/run/{id}", async (HttpContext ctx, string id, MindSendTurnRequest body, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            if (!waiting.TryRemove((caller.AccountId, id), out var stream))
            {
                return Results.NotFound();
            }
            using var active = CancellationTokenSource.CreateLinkedTokenSource(ct, stream.Closed);
            var en = MindLocalizer.PrefersEnglish(ctx);
            try
            {
                await cortex.ExecuteTurnAsync(caller, ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId].ToString(),
                    body, en, frame => stream.Writer.WriteAsync(frame, active.Token).AsTask(), active.Token);
                return Results.NoContent();
            }
            catch (MindApiException ex)
            {
                await stream.Writer.WriteAsync(new MindStreamFrameDto("error",
                    ErrorCode: ex.ErrorCode, ErrorMessage: en ? ex.EnMessage : ex.ZhMessage), active.Token);
                return Results.NoContent();
            }
            finally
            {
                stream.Writer.TryComplete();
            }
        });
    }
}
