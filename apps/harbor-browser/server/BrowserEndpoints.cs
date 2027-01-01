using Harbor.AppSdk;

namespace Harbor.Browser.Server;

/// <summary>
/// 为桌面客户端提供按在途账号隔离的浏览器资源与同屏路由
/// </summary>
internal static class BrowserEndpoints
{
    /// <summary>
    /// 在绑定请求体前限制探索舱与移动分享的报文长度
    /// </summary>
    private sealed class ScoutBodyLimit : Microsoft.AspNetCore.Http.Metadata.IRequestSizeLimitMetadata
    {
        /// <summary>
        /// 以字节为单位为截图编码和说明预留 768 KiB
        /// </summary>
        public long? MaxRequestBodySize => 768 * 1024;
    }

    /// <summary>
    /// 仅允许内核直接发送无账号的关机回调, 将业务拒绝转为双语错误且不暴露内部路径
    /// </summary>
    /// <param name="ctx">经过 SDK 网关解析的请求上下文</param>
    /// <param name="next">后续路由处理器</param>
    /// <returns>写完响应或完成同屏连接的任务</returns>
    internal static async Task HandleRequestAsync(HttpContext ctx, RequestDelegate next)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        try
        {
            var shutdown = ctx.Request.Path == "/_harbor/hooks/shutdown";
            if (shutdown ? ctx.Request.Headers.ContainsKey(HarborAppHost.HeaderAccountId) :
                ctx.GetHarborCaller().AccountId <= 0 || ctx.Request.Headers.ContainsKey(HarborAppHost.HeaderDelegatedTaskToken))
            {
                throw new BrowserApiException(403, "access_denied", "当前身份无法访问该接口", "Caller is not allowed on this route");
            }
            await next(ctx);
        }
        catch (BrowserApiException ex) when (!ctx.Response.HasStarted)
        {
            await ErrorAsync(ctx, ex.StatusCode, ex.ErrorCode, ex.ZhMessage, ex.EnMessage);
        }
        catch (BadHttpRequestException ex) when (!ctx.Response.HasStarted)
        {
            await ErrorAsync(ctx, ex.StatusCode, "invalid_request", "请求格式无效", "Invalid request payload");
        }
    }

    /// <summary>
    /// 用 SDK 的源生成契约发送错误码与本地化消息
    /// </summary>
    /// <param name="ctx">尚未开始发送响应的请求上下文</param>
    /// <param name="status">对应业务拒绝的 HTTP 状态码</param>
    /// <param name="code">供客户端判断的稳定错误标识</param>
    /// <param name="zh">默认中文消息</param>
    /// <param name="en">首选英文时的消息</param>
    /// <returns>可被请求断开取消的写入任务</returns>
    private static Task ErrorAsync(HttpContext ctx, int status, string code, string zh, string en)
    {
        return Results.Json(new HarborSdkErrorResponse(code, English(ctx) ? en : zh),
            HarborAppSdkJsonContext.Default.HarborSdkErrorResponse, statusCode: status).ExecuteAsync(ctx);
    }

    /// <summary>
    /// 按请求语言权重选择中英文, 未指定支持的语言时回退中文
    /// </summary>
    /// <param name="ctx">携带网关语言偏好的请求</param>
    /// <returns>首选英文时返回真</returns>
    private static bool English(HttpContext ctx) => ctx.Request.GetTypedHeaders().AcceptLanguage?
        .Where(item => item.Quality is null or > 0)
        .OrderByDescending(item => item.Quality ?? 1)
        .Select(item => item.Value.ToString().Split('-')[0].ToLowerInvariant())
        .FirstOrDefault(lang => lang is "zh" or "en") == "en";

    /// <summary>
    /// 绑定桌面客户端声明的 REST 与同屏端点, 签发内网授权与配置容器引擎需要短时提权
    /// </summary>
    /// <param name="app">启用 SDK 网关与源生成路由的宿主</param>
    /// <param name="sessions">按账号和会话编号查找活动单元的管理器</param>
    /// <param name="store">应用私有库的写门控访问层</param>
    internal static void Map(WebApplication app, BrowserSessionManager sessions, BrowserStore store)
    {
        var scout = app.MapGroup("/scout");
        scout.AddEndpointFilter((context, next) =>
        {
            if (context.HttpContext.Request.Headers.ContainsKey("X-Harbor-Browser-Mcp"))
            {
                throw new BrowserApiException(403, "scout_frontend_only", "仅允许前台用户操作", "Foreground users only");
            }
            return next(context);
        });
        scout.MapGet("", (HttpContext ctx, CancellationToken ct) =>
            sessions.ScoutAsync(ctx.GetHarborCaller(), new ScoutCommand("list"), ct));
        scout.MapPost("/share", async (HttpContext ctx, ScoutCommand body, CancellationToken ct) =>
        {
            if (body.Action != "share")
            {
                throw ScoutReader.Invalid();
            }
            await sessions.ScoutAsync(ctx.GetHarborCaller(), body, ct);
            return new ScoutShareReceipt(true);
        }).WithMetadata(new ScoutBodyLimit());
        scout.MapPost("", (HttpContext ctx, ScoutCommand body, CancellationToken ct) =>
            sessions.ScoutAsync(ctx.GetHarborCaller(), body, ct))
            .WithMetadata(new ScoutBodyLimit());

        app.MapGet("/state", (HttpContext ctx, CancellationToken ct) =>
            sessions.GetStateAsync(ctx.GetHarborCaller(), English(ctx), ct));
        app.MapPost("/engine", (HttpContext ctx, EnginePreference body, CancellationToken ct) =>
        {
            if (ctx.Request.Headers.ContainsKey("X-Harbor-Browser-Mcp"))
            {
                throw new BrowserApiException(403, "access_denied", "仅允许前台用户操作", "Foreground users only");
            }
            return sessions.ConfigureEngineAsync(ctx.GetHarborCaller(), body, ct);
        });
        app.MapPost("/profiles", (HttpContext ctx, BrowserCreateProfileRequest body, CancellationToken ct) =>
            store.CreateProfileAsync(ctx.GetHarborCaller().AccountId, body, ct));
        app.MapDelete("/profiles/{id}", (HttpContext ctx, string id, CancellationToken ct) =>
            sessions.DeleteProfileAsync(ctx.GetHarborCaller(), id, ct));

        app.MapPost("/sessions", (HttpContext ctx, BrowserCreateSessionRequest body, CancellationToken ct) =>
            sessions.StartSessionAsync(ctx.GetHarborCaller(), body, ct));
        app.MapGet("/sessions/{id}", (HttpContext ctx, string id) => sessions.GetSession(ctx.GetHarborCaller(), id));
        app.MapDelete("/sessions/{id}", async (HttpContext ctx, string id, CancellationToken ct) =>
        {
            await sessions.CloseSessionAsync(ctx.GetHarborCaller(), id, ct);
            return new BrowserDeleteResultDto(true, id);
        });
        app.MapPost("/sessions/{id}/navigate", (HttpContext ctx, string id, BrowserNavigateRequest body, CancellationToken ct) =>
            sessions.NavigateAsync(ctx.GetHarborCaller(), id, body, ct));
        app.MapPost("/sessions/{id}/action", (HttpContext ctx, string id, BrowserSessionActionRequest body, CancellationToken ct) =>
            sessions.ExecuteActionAsync(ctx.GetHarborCaller(), id, body, ct));
        app.MapPost("/sessions/{id}/takeover", (HttpContext ctx, string id, BrowserTakeoverRequest body, CancellationToken ct) =>
            sessions.SetTakeoverAsync(ctx.GetHarborCaller(), id, body, ct));
        app.MapGet("/_stream/sessions/{id}", (HttpContext ctx, string id) => sessions.HandleSessionWebSocketAsync(ctx, id));

        app.MapPost("/sessions/{id}/upload", (HttpContext ctx, string id, BrowserUploadRequest body, CancellationToken ct) =>
            sessions.UploadAsync(ctx.GetHarborCaller(), id, body, ct));
        app.MapGet("/sessions/{id}/downloads", (HttpContext ctx, string id, CancellationToken ct) =>
            sessions.ListDownloadsAsync(ctx.GetHarborCaller(), id, ct));
        app.MapPost("/sessions/{id}/downloads/{downloadId}/export",
            (HttpContext ctx, string id, string downloadId, BrowserDownloadExportRequest body, CancellationToken ct) =>
                sessions.ExportDownloadAsync(ctx.GetHarborCaller(), id, downloadId, body, ct));

        app.MapPost("/bookmarks", (HttpContext ctx, BrowserCreateBookmarkRequest body, CancellationToken ct) =>
            store.CreateBookmarkAsync(ctx.GetHarborCaller().AccountId, body, ct));
        app.MapDelete("/bookmarks/{id}", async (HttpContext ctx, string id, CancellationToken ct) =>
        {
            if (!await store.DeleteBookmarkAsync(ctx.GetHarborCaller().AccountId, id, ct))
            {
                throw new BrowserApiException(404, "bookmark_not_found", "未找到书签", "Bookmark was not found");
            }
            return new BrowserDeleteResultDto(true, id);
        });
        app.MapPost("/intranet-grants", async (HttpContext ctx, BrowserCreateIntranetGrantRequest body, CancellationToken ct) =>
        {
            var caller = ctx.GetHarborCaller();
            var grant = await store.CreateIntranetGrantAsync(caller.AccountId, body, ct);
            try
            {
                await AuditGrantAsync(ctx, caller, "create", grant.Id, ct);
                return grant;
            }
            catch
            {
                await store.DeleteIntranetGrantAsync(caller.AccountId, grant.Id, CancellationToken.None);
                throw;
            }
        }).RequireHarborSudo();
        app.MapDelete("/intranet-grants/{id}", async (HttpContext ctx, string id, CancellationToken ct) =>
        {
            var caller = ctx.GetHarborCaller();
            if (!await store.DeleteIntranetGrantAsync(caller.AccountId, id, ct))
            {
                throw new BrowserApiException(404, "grant_not_found", "未找到内网授权", "Intranet grant was not found");
            }
            await AuditGrantAsync(ctx, caller, "revoke", id, ct);
            return new BrowserDeleteResultDto(true, id);
        });
    }

    /// <summary>
    /// 仅将授权编号写入内核审计, 不记录内网地址和用户事由
    /// </summary>
    /// <param name="ctx">提供内核 SDK 客户端的请求</param>
    /// <param name="caller">经网关核验的在途用户</param>
    /// <param name="action">签发或撤销动作</param>
    /// <param name="id">账号名下的授权编号</param>
    /// <param name="ct">取消本次审计写入的信号</param>
    /// <returns>内核接受审计的任务</returns>
    private static Task AuditGrantAsync(HttpContext ctx, HarborCallerIdentity caller, string action, string id, CancellationToken ct) =>
        ctx.RequestServices.GetRequiredService<IHarborKernelSdkClient>().WithCallerTrace(caller.TraceId)
            .WriteAuditAsync(new HarborSdkAuditWriteRequest("browser.intranet", action, id), ct);
}
