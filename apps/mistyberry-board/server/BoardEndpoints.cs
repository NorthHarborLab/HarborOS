using System.Text;
using System.Text.Json;
using MistyBerry.AppSdk;

namespace MistyBerry.Board.Server;

/// <summary>
/// 注册面向个人白板前端与桌面小组件的账号隔离 REST, 二进制图片与 SSE 实时事件路由
/// </summary>
internal static class BoardEndpoints
{
    /// <summary>
    /// 拦截并校验网关调用身份, 禁止后台委托令牌越权访问前台接口或写操作并转换结构化双语异常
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
                    throw new BoardApiException(
                        StatusCodes.Status403Forbidden,
                        "access_denied",
                        "生命周期钩子仅允许内核直接调用",
                        "Lifecycle hooks may only be invoked directly by the kernel");
                }
            }
            else
            {
                var caller = ctx.GetMistyBerryCaller();
                if (caller.AccountId <= 0)
                {
                    throw new UnauthorizedAccessException("Missing positive MistyBerry caller account id");
                }

                var isDelegated = ctx.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken);
                if (isDelegated && !IsAllowedBackgroundMcpRead(ctx.Request.Method, path))
                {
                    throw new BoardApiException(
                        StatusCodes.Status403Forbidden,
                        "access_denied",
                        "后台委托身份仅允许访问只读受控 MCP 查询接口",
                        "Background delegated tasks may only access read-only MCP query endpoints");
                }
            }

            await next(ctx).ConfigureAwait(false);
        }
        catch (BoardApiException ex) when (!ctx.Response.HasStarted)
        {
            await BoardLocalizer.WriteErrorAsync(ctx, ex.StatusCode, ex.ErrorCode, ex.ZhMessage, ex.EnMessage)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is BadHttpRequestException or JsonException && !ctx.Response.HasStarted)
        {
            await BoardLocalizer.WriteErrorAsync(
                    ctx,
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "请求体格式无效或参数类型不匹配",
                    "Invalid request payload or parameter type")
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 绑定个人白板全部前台 REST, 附件二进制与 SSE 路由端点
    /// </summary>
    /// <param name="app">已挂载 MistyBerry 网关的 WebApplication</param>
    /// <param name="store">账号隔离数据存储层</param>
    /// <param name="events">实时 SSE 广播中心</param>
    /// <param name="shutdown">进程优雅停机协调器</param>
    internal static void Map(
        WebApplication app,
        BoardStore store,
        BoardEventHub events,
        BoardShutdownCoordinator shutdown)
    {
        app.MapGet("/workspaces", async (HttpContext ctx, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var result = await store.ListWorkspacesAsync(caller.AccountId, BoardLocalizer.PrefersEnglish(ctx), ct)
                .ConfigureAwait(false);
            return Results.Json(result, BoardJsonContext.Default.WorkspaceListResponse);
        });

        app.MapPost("/workspaces", async (HttpContext ctx, CreateWorkspaceRequest body, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var snapshot = await store.CreateWorkspaceAsync(
                    caller.AccountId,
                    FormatUserActor(caller),
                    BoardLocalizer.PrefersEnglish(ctx),
                    body,
                    ct)
                .ConfigureAwait(false);
            return Results.Json(snapshot, BoardJsonContext.Default.WorkspaceBoardSnapshot, statusCode: StatusCodes.Status201Created);
        });

        app.MapGet("/workspaces/{workspaceId}", async (HttpContext ctx, string workspaceId, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var snapshot = await store.GetWorkspaceSnapshotAsync(
                    caller.AccountId,
                    workspaceId,
                    BoardLocalizer.PrefersEnglish(ctx),
                    ct)
                .ConfigureAwait(false);
            return Results.Json(snapshot, BoardJsonContext.Default.WorkspaceBoardSnapshot);
        });

        app.MapPut("/workspaces/{workspaceId}", async (HttpContext ctx, string workspaceId, UpdateWorkspaceRequest body, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var updated = await store.UpdateWorkspaceAsync(
                    caller.AccountId,
                    workspaceId,
                    FormatUserActor(caller),
                    body,
                    ct)
                .ConfigureAwait(false);
            return Results.Json(new WorkspaceEnvelopeResponse(updated), BoardJsonContext.Default.WorkspaceEnvelopeResponse);
        });

        app.MapDelete("/workspaces/{workspaceId}", async (HttpContext ctx, string workspaceId, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            await store.DeleteWorkspaceAsync(caller.AccountId, workspaceId, ct).ConfigureAwait(false);
            return Results.Json(new DeleteEntityResponse(true), BoardJsonContext.Default.DeleteEntityResponse);
        });

        app.MapPost("/workspaces/{workspaceId}/sections", async (HttpContext ctx, string workspaceId, CreateSectionRequest body, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var section = await store.CreateSectionAsync(caller.AccountId, workspaceId, body, ct).ConfigureAwait(false);
            return Results.Json(
                new SectionEnvelopeResponse(section),
                BoardJsonContext.Default.SectionEnvelopeResponse,
                statusCode: StatusCodes.Status201Created);
        });

        app.MapPut("/sections/{sectionId}", async (HttpContext ctx, string sectionId, UpdateSectionRequest body, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var section = await store.UpdateSectionAsync(caller.AccountId, sectionId, body, ct).ConfigureAwait(false);
            return Results.Json(new SectionEnvelopeResponse(section), BoardJsonContext.Default.SectionEnvelopeResponse);
        });

        app.MapDelete("/sections/{sectionId}", async (HttpContext ctx, string sectionId, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            await store.DeleteSectionAsync(caller.AccountId, sectionId, ct).ConfigureAwait(false);
            return Results.Json(new DeleteEntityResponse(true), BoardJsonContext.Default.DeleteEntityResponse);
        });

        app.MapPost("/workspaces/{workspaceId}/tasks", async (HttpContext ctx, string workspaceId, CreateTaskRequest body, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var created = await store.CreateTaskAsync(caller.AccountId, workspaceId, FormatUserActor(caller), body, ct)
                .ConfigureAwait(false);
            return Results.Json(created, BoardJsonContext.Default.TaskMutationResponse, statusCode: StatusCodes.Status201Created);
        });

        app.MapPut("/tasks/{taskId}", async (HttpContext ctx, string taskId, UpdateTaskRequest body, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var updated = await store.UpdateTaskAsync(caller.AccountId, taskId, FormatUserActor(caller), body, ct)
                .ConfigureAwait(false);
            return Results.Json(updated, BoardJsonContext.Default.TaskMutationResponse);
        });

        app.MapDelete("/tasks/{taskId}", async (HttpContext ctx, string taskId, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            await store.DeleteTaskAsync(caller.AccountId, taskId, ct).ConfigureAwait(false);
            return Results.Json(new DeleteEntityResponse(true), BoardJsonContext.Default.DeleteEntityResponse);
        });

        app.MapPost("/tasks/{taskId}/images", async (HttpContext ctx, string taskId, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var fileName = ctx.Request.Query["fileName"].FirstOrDefault();
            var caption = ctx.Request.Query["caption"].FirstOrDefault();
            var rawBytes = await BoardImageInspector.ReadBoundedBytesAsync(ctx.Request.Body, ct).ConfigureAwait(false);
            var uploaded = await store.UploadTaskImageAsync(
                    caller.AccountId,
                    taskId,
                    fileName,
                    caption,
                    rawBytes,
                    FormatUserActor(caller),
                    ct)
                .ConfigureAwait(false);
            return Results.Json(uploaded, BoardJsonContext.Default.UploadTaskImageResponse, statusCode: StatusCodes.Status201Created);
        });

        app.MapGet("/images/{imageId}", async (HttpContext ctx, string imageId, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var (mimeType, bytes) = await store.GetTaskImageBytesAsync(caller.AccountId, imageId, ct)
                .ConfigureAwait(false);
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            ctx.Response.Headers.CacheControl = "private, max-age=3600";
            return Results.Bytes(bytes, contentType: mimeType);
        });

        app.MapDelete("/tasks/{taskId}/images/{imageId}", async (HttpContext ctx, string taskId, string imageId, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var deleted = await store.DeleteTaskImageAsync(caller.AccountId, taskId, imageId, FormatUserActor(caller), ct)
                .ConfigureAwait(false);
            return Results.Json(deleted, BoardJsonContext.Default.DeleteTaskImageResponse);
        });

        app.MapPost("/workspaces/{workspaceId}/notes", async (HttpContext ctx, string workspaceId, CreateNoteRequest body, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var note = await store.CreateNoteAsync(caller.AccountId, workspaceId, FormatUserActor(caller), body, ct)
                .ConfigureAwait(false);
            return Results.Json(new NoteEnvelopeResponse(note), BoardJsonContext.Default.NoteEnvelopeResponse, statusCode: StatusCodes.Status201Created);
        });

        app.MapPut("/notes/{noteId}", async (HttpContext ctx, string noteId, UpdateNoteRequest body, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var note = await store.UpdateNoteAsync(caller.AccountId, noteId, FormatUserActor(caller), body, ct)
                .ConfigureAwait(false);
            return Results.Json(new NoteEnvelopeResponse(note), BoardJsonContext.Default.NoteEnvelopeResponse);
        });

        app.MapDelete("/notes/{noteId}", async (HttpContext ctx, string noteId, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            await store.DeleteNoteAsync(caller.AccountId, noteId, ct).ConfigureAwait(false);
            return Results.Json(new DeleteEntityResponse(true), BoardJsonContext.Default.DeleteEntityResponse);
        });

        app.MapPost("/workspaces/{workspaceId}/edges", async (HttpContext ctx, string workspaceId, CreateEdgeRequest body, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var edge = await store.CreateEdgeAsync(caller.AccountId, workspaceId, FormatUserActor(caller), body, ct)
                .ConfigureAwait(false);
            return Results.Json(new EdgeEnvelopeResponse(edge), BoardJsonContext.Default.EdgeEnvelopeResponse, statusCode: StatusCodes.Status201Created);
        });

        app.MapDelete("/edges/{edgeId}", async (HttpContext ctx, string edgeId, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            await store.DeleteEdgeAsync(caller.AccountId, edgeId, ct).ConfigureAwait(false);
            return Results.Json(new DeleteEntityResponse(true), BoardJsonContext.Default.DeleteEntityResponse);
        });

        app.MapGet("/widget/summary", async (HttpContext ctx, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var summary = await store.GetWidgetSummaryAsync(caller.AccountId, BoardLocalizer.PrefersEnglish(ctx), ct)
                .ConfigureAwait(false);
            return Results.Json(summary, BoardJsonContext.Default.WidgetSummaryResponse);
        });

        app.MapGet("/events/stream", (HttpContext ctx, IHostApplicationLifetime lifetime) =>
            StreamEventsAsync(ctx, events, shutdown, lifetime));
    }

    /// <summary>
    /// 向当前认证账号持续输出白板实时变更 SSE 帧并在断连或关机时优雅释放
    /// </summary>
    /// <param name="ctx">HTTP 请求上下文</param>
    /// <param name="events">实时事件广播中心</param>
    /// <param name="shutdown">优雅停机协调器</param>
    /// <param name="lifetime">宿主应用生命周期</param>
    /// <returns>SSE 流持续任务</returns>
    private static async Task StreamEventsAsync(
        HttpContext ctx,
        BoardEventHub events,
        BoardShutdownCoordinator shutdown,
        IHostApplicationLifetime lifetime)
    {
        var caller = ctx.GetMistyBerryCaller();
        var workspaceId = ctx.Request.Query["workspaceId"].FirstOrDefault();

        ctx.Response.StatusCode = StatusCodes.Status200OK;
        ctx.Response.ContentType = "text/event-stream; charset=utf-8";
        ctx.Response.Headers.CacheControl = "no-store";
        ctx.Response.Headers["X-Accel-Buffering"] = "no";

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
            ctx.RequestAborted,
            lifetime.ApplicationStopping,
            shutdown.Token);
        var token = linkedCts.Token;

        var (reader, subscription) = events.Subscribe(caller.AccountId, workspaceId);
        using (subscription)
        {
            try
            {
                await ctx.Response.Body.WriteAsync(": connected\n\n"u8.ToArray(), token).ConfigureAwait(false);
                await ctx.Response.Body.FlushAsync(token).ConfigureAwait(false);

                while (!token.IsCancellationRequested)
                {
                    using var keepAliveCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                    keepAliveCts.CancelAfter(TimeSpan.FromSeconds(20));

                    try
                    {
                        if (!await reader.WaitToReadAsync(keepAliveCts.Token).ConfigureAwait(false))
                        {
                            break;
                        }

                        while (reader.TryRead(out var evt))
                        {
                            var json = JsonSerializer.Serialize(evt, BoardJsonContext.Default.BoardUpdatedEventDto);
                            var frame = Encoding.UTF8.GetBytes($"event: board-updated\ndata: {json}\n\n");
                            await ctx.Response.Body.WriteAsync(frame, token).ConfigureAwait(false);
                        }

                        await ctx.Response.Body.FlushAsync(token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!token.IsCancellationRequested)
                    {
                        await ctx.Response.Body.WriteAsync(": keepalive\n\n"u8.ToArray(), token).ConfigureAwait(false);
                        await ctx.Response.Body.FlushAsync(token).ConfigureAwait(false);
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    /// <summary>
    /// 判断带后台委托任务令牌的请求是否命中允许后台只读委托的静态 MCP 查询子路由
    /// </summary>
    /// <param name="method">HTTP 请求方法</param>
    /// <param name="path">请求路径</param>
    /// <returns>属于只读 MCP 查询时返回 true</returns>
    private static bool IsAllowedBackgroundMcpRead(string method, string path)
    {
        if (HttpMethods.IsPost(method) &&
            path is "/mcp-service/workspaces/match" or "/mcp-service/tasks/search")
        {
            return true;
        }

        if (HttpMethods.IsGet(method) &&
            path.StartsWith("/mcp-service/workspaces/", StringComparison.Ordinal))
        {
            var tail = path["/mcp-service/workspaces/".Length..];
            return tail.Length > 0 && !tail.Contains('/', StringComparison.Ordinal);
        }

        return false;
    }

    /// <summary>
    /// 格式化前台认证用户的审计与创建者来源标记
    /// </summary>
    /// <param name="caller">已验证的调用方身份</param>
    /// <returns>user:&lt;username&gt; 格式字符串</returns>
    private static string FormatUserActor(MistyBerryCallerIdentity caller) =>
        "user:" + (string.IsNullOrWhiteSpace(caller.Username) ? caller.AccountId.ToString() : caller.Username.Trim());
}
