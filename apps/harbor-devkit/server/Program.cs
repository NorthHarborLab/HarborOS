using System.Diagnostics;
using System.Text.Json;
using Harbor.AppSdk;

namespace Harbor.DevKit.Server;

/// <summary>
/// 启动工作箱并注册应用路由
/// </summary>
internal static class Program
{
    /// <summary>
    /// 在应用专属套接字上运行后端
    /// </summary>
    /// <param name="args">启动参数</param>
    public static void Main(string[] args)
    {
        var uptime = Stopwatch.StartNew();
        var builder = HarborAppHost.CreateSlimSocketBuilder(args);
        var dataDir = Environment.GetEnvironmentVariable(HarborAppHost.EnvAppDataDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDir);
        Directory.CreateDirectory(dataDir);
        var store = new SnippetStore(dataDir);
        using var sdk = HarborKernelSdkClient.CreateFromEnvironment();
        var json = DevKitJson.Default;
        var contracts = HarborAppSdkJsonContext.Default;
        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, json);
            options.SerializerOptions.TypeInfoResolverChain.Insert(1, contracts);
        });
        var app = builder.Build();

        app.Use(async (ctx, next) =>
        {
            try
            {
                ctx.Features.Set(HarborAppHost.RequireCaller(ctx));
            }
            catch (UnauthorizedAccessException)
            {
                await Failure(ctx, 401, "caller_required", "请从桌面打开应用", "Open the app from the desktop");
                return;
            }

            try
            {
                await next(ctx);
            }
            catch (HarborSdkException ex)
            {
                await Failure(ctx, ex.StatusCode, ex.ErrorCode, "系统能力调用失败", "OS capability request failed");
            }
            catch (HttpRequestException)
            {
                await Failure(ctx, 502, "sdk_unavailable", "系统服务不可用", "OS service unavailable");
            }
            catch (OperationCanceledException) when (!ctx.RequestAborted.IsCancellationRequested)
            {
                await Failure(ctx, 504, "sdk_timeout", "系统请求超时", "OS request timed out");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                await Failure(ctx, 500, "data_error", "数据读写失败", "Could not read or write data");
            }
        });

        app.MapGet("/status", async (HttpContext ctx) =>
        {
            var caller = ctx.Features.Get<HarborCallerIdentity>()!;
            var context = await sdk.GetContextAsync(ctx.RequestAborted);
            return new RuntimeStatus(caller.Username, caller.IsAdmin, caller.SudoActive, Environment.ProcessId,
                (long)uptime.Elapsed.TotalSeconds, dataDir, context.GrantedCapabilities);
        });

        app.MapGet("/snippets", () => store.Access());
        app.MapPost("/snippets", (HttpContext ctx, Draft draft) =>
        {
            if (string.IsNullOrWhiteSpace(draft.Title) || draft.Title.Length > 120 ||
                string.IsNullOrWhiteSpace(draft.Content) || draft.Content.Length > 65536 ||
                draft.Kind is not ("code" or "api"))
            {
                return Results.BadRequest(Error(ctx, "invalid_snippet", "片段格式无效", "Invalid snippet"));
            }

            var snippet = new Snippet(Guid.NewGuid(), draft.Title.Trim(), draft.Kind, draft.Content, DateTimeOffset.UtcNow);
            store.Access(items =>
            {
                items.Insert(0, snippet);
                return true;
            });
            return Results.Ok(snippet);
        });
        app.MapDelete("/snippets/{id:guid}", (HttpContext ctx, Guid id) =>
        {
            var items = store.Access(list => list.RemoveAll(item => item.Id == id) > 0);
            return items is null
                ? Results.NotFound(Error(ctx, "snippet_missing", "片段不存在", "Snippet not found"))
                : Results.Ok(items);
        });

        app.MapPost("/notify", (HarborSdkNotificationRequest request, CancellationToken ct) =>
            sdk.SendNotificationAsync(new(request.Title, request.Body), ct));
        app.MapGet("/workspace", (CancellationToken ct) => sdk.ListWorkspaceAsync("", ct));
        app.MapPost("/ask-ai", async (HttpContext ctx, HarborSdkAiChatRequest request) =>
        {
            if (string.IsNullOrWhiteSpace(request.Prompt) || request.Prompt.Length > 4096)
            {
                return Results.BadRequest(Error(ctx, "invalid_prompt", "请输入有效问题", "Enter a valid prompt"));
            }

            return Results.Ok(await sdk.ChatCompletionAsync(new(request.Prompt), ctx.RequestAborted));
        });

        app.Run();
    }

    /// <summary>
    /// 根据请求语言构造错误信息
    /// </summary>
    /// <param name="ctx">请求上下文</param>
    /// <param name="code">错误码</param>
    /// <param name="zh">中文说明</param>
    /// <param name="en">英文说明</param>
    /// <returns>本地化错误契约</returns>
    private static HarborSdkErrorResponse Error(HttpContext ctx, string code, string zh, string en) =>
        new(code, ctx.Request.Headers.AcceptLanguage.ToString().StartsWith("en", StringComparison.OrdinalIgnoreCase) ? en : zh);

    /// <summary>
    /// 写入带状态码的错误响应
    /// </summary>
    /// <param name="ctx">请求上下文</param>
    /// <param name="status">状态码</param>
    /// <param name="code">错误码</param>
    /// <param name="zh">中文说明</param>
    /// <param name="en">英文说明</param>
    /// <returns>异步写入任务</returns>
    private static Task Failure(HttpContext ctx, int status, string code, string zh, string en)
    {
        ctx.Response.StatusCode = status;
        return ctx.Response.WriteAsJsonAsync(Error(ctx, code, zh, en), HarborAppSdkJsonContext.Default.HarborSdkErrorResponse);
    }
}
