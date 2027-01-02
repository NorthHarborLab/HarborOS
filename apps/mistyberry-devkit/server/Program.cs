using System.Diagnostics;
using MistyBerry.AppSdk;

namespace MistyBerry.DevKit.Server;

/// <summary>
/// 启动开发者工作箱零反射 Native AOT 后端并挂载网关路由
/// </summary>
internal static class Program
{
    /// <summary>
    /// 构建支持内核套接字托管与本地回环开发模式的应用宿主
    /// </summary>
    /// <param name="args">命令行启动参数</param>
    public static void Main(string[] args)
    {
        var uptime = Stopwatch.StartNew();
        var builder = MistyBerryAppHost.CreateAppBuilder(args);
        builder.AddMistyBerryApp(DevKitJson.Default);
        builder.Services.AddSingleton(sp => new SnippetStore(sp.GetRequiredService<MistyBerryAppRuntime>().DataDir));

        var app = builder.Build();
        app.UseMistyBerryGateway();
        app.MapMistyBerryLifecycleHooks(onShutdown: (_, _) => Task.CompletedTask);

        app.MapGet("/status", async (
            HttpContext ctx,
            MistyBerryAppRuntime runtime,
            IMistyBerryKernelSdkClient sdk,
            CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var context = await sdk.GetContextAsync(ct);
            var status = new RuntimeStatus(
                caller.Username,
                caller.IsAdmin,
                caller.SudoActive,
                Environment.ProcessId,
                (long)uptime.Elapsed.TotalSeconds,
                runtime.DataDir,
                runtime.IsKernelHosted,
                context.GrantedCapabilities);
            return Results.Json(status, DevKitJson.Default.RuntimeStatus);
        });

        app.MapGet("/snippets", (SnippetStore store) =>
        {
            var items = store.Access() ?? [];
            return Results.Json(items, DevKitJson.Default.ListSnippet);
        });

        app.MapPost("/snippets", (HttpContext ctx, SnippetStore store, Draft draft) =>
        {
            if (string.IsNullOrWhiteSpace(draft.Title) || draft.Title.Length > 120 ||
                string.IsNullOrWhiteSpace(draft.Content) || draft.Content.Length > 65536 ||
                draft.Kind is not ("code" or "api"))
            {
                return ErrorResult(ctx, StatusCodes.Status400BadRequest, "invalid_snippet", "片段格式无效", "Invalid snippet");
            }

            var snippet = new Snippet(
                Guid.NewGuid(),
                draft.Title.Trim(),
                draft.Kind,
                draft.Content,
                DateTimeOffset.UtcNow);
            store.Access(items =>
            {
                items.Insert(0, snippet);
                return true;
            });
            return Results.Json(snippet, DevKitJson.Default.Snippet);
        });

        app.MapDelete("/snippets/{id:guid}", (HttpContext ctx, SnippetStore store, Guid id) =>
        {
            var items = store.Access(list => list.RemoveAll(item => item.Id == id) > 0);
            if (items is null)
            {
                return ErrorResult(ctx, StatusCodes.Status404NotFound, "snippet_missing", "片段不存在", "Snippet not found");
            }

            return Results.Json(items, DevKitJson.Default.ListSnippet);
        });

        app.MapPost("/notify", async (
            IMistyBerryKernelSdkClient sdk,
            MistyBerrySdkNotificationRequest request,
            CancellationToken ct) =>
        {
            var response = await sdk.SendNotificationAsync(new MistyBerrySdkNotificationRequest(request.Title, request.Body), ct);
            return Results.Json(response, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkNotificationResponse);
        });

        app.MapGet("/workspace", async (IMistyBerryKernelSdkClient sdk, CancellationToken ct) =>
        {
            var response = await sdk.ListWorkspaceAsync("", ct);
            return Results.Json(response, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkWorkspaceListResponse);
        });

        app.MapPost("/ask-ai", async (
            HttpContext ctx,
            IMistyBerryKernelSdkClient sdk,
            MistyBerrySdkAiChatRequest request,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Prompt) || request.Prompt.Length > 4096)
            {
                return ErrorResult(ctx, StatusCodes.Status400BadRequest, "invalid_prompt", "请输入有效问题", "Enter a valid prompt");
            }

            var response = await sdk.ChatCompletionAsync(new MistyBerrySdkAiChatRequest(request.Prompt), ct);
            return Results.Json(response, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiChatResponse);
        });

        app.Run();
    }

    /// <summary>
    /// 按请求语言偏好构造零反射标准业务错误响应
    /// </summary>
    /// <param name="ctx">当前 HTTP 请求上下文</param>
    /// <param name="statusCode">HTTP 状态码</param>
    /// <param name="code">稳定机器错误码</param>
    /// <param name="zhMessage">简体中文默认错误说明</param>
    /// <param name="enMessage">英文错误说明</param>
    /// <returns>按源生成上下文序列化的 JSON 结果</returns>
    private static IResult ErrorResult(
        HttpContext ctx,
        int statusCode,
        string code,
        string zhMessage,
        string enMessage)
    {
        var prefersEnglish = ctx.Request.Headers.AcceptLanguage
            .ToString()
            .StartsWith("en", StringComparison.OrdinalIgnoreCase);
        var payload = new MistyBerrySdkErrorResponse(code, prefersEnglish ? enMessage : zhMessage);
        return Results.Json(payload, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkErrorResponse, statusCode: statusCode);
    }
}
