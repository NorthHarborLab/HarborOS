using MistyBerry.AppSdk;

namespace MistyBerry.Browser.Server;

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
            var shutdown = ctx.Request.Path == "/_mistyberry/hooks/shutdown";
            if (shutdown ? ctx.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderAccountId) :
                ctx.GetMistyBerryCaller().AccountId <= 0 || ctx.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken))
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
        return Results.Json(new MistyBerrySdkErrorResponse(code, English(ctx) ? en : zh),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkErrorResponse, statusCode: status).ExecuteAsync(ctx);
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
    /// 长时间构建前先发送响应头, 已开始的响应通过结构化错误报告失败
    /// </summary>
    /// <param name="ctx">前台构建请求</param>
    /// <param name="sessions">本机镜像准备与授权服务</param>
    /// <param name="preference">前台可选桌面配置, 引擎固定为容器</param>
    /// <param name="ct">客户端断开信号</param>
    /// <returns>构建和响应写入任务</returns>
    private static async Task BuildAsync(HttpContext ctx, BrowserSessionManager sessions, EnginePreference? preference, CancellationToken ct)
    {
        ctx.Response.ContentType = "application/json; charset=utf-8";
        try
        {
            var result = await sessions.BuildImageAsync(ctx.GetMistyBerryCaller(), async () =>
            {
                // 先发送合法的 JSON 前导空白, 避免代理在首次下载期间等待响应头超时
                await ctx.Response.WriteAsync(" ", ct);
                await ctx.Response.Body.FlushAsync(ct);
            }, preference?.Desktop, ct);
            await System.Text.Json.JsonSerializer.SerializeAsync(ctx.Response.Body, result, BrowserJsonContext.Default.EnginePreference, ct);
        }
        catch (BrowserApiException ex) when (ctx.Response.HasStarted)
        {
            var error = new MistyBerrySdkErrorResponse(ex.ErrorCode, English(ctx) ? ex.EnMessage : ex.ZhMessage);
            await System.Text.Json.JsonSerializer.SerializeAsync(ctx.Response.Body, error,
                MistyBerryAppSdkJsonContext.Default.MistyBerrySdkErrorResponse, ct);
        }
    }

    /// <summary>
    /// 设备文件分块的请求体上限
    /// </summary>
    private sealed class DeviceBodyLimit : Microsoft.AspNetCore.Http.Metadata.IRequestSizeLimitMetadata
    {
        /// <summary>
        /// 传输较大的文件时限制各分块的大小
        /// </summary>
        public long? MaxRequestBodySize => 8L * 1024 * 1024;
    }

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
            if (context.HttpContext.Request.Headers.ContainsKey("X-MistyBerry-Browser-Mcp"))
            {
                throw new BrowserApiException(403, "scout_frontend_only", "仅允许前台用户操作", "Foreground users only");
            }
            return next(context);
        });
        scout.MapGet("", (HttpContext ctx, CancellationToken ct) =>
            sessions.ScoutAsync(ctx.GetMistyBerryCaller(), new ScoutCommand("list"), ct));
        scout.MapPost("/share", async (HttpContext ctx, ScoutCommand body, CancellationToken ct) =>
        {
            if (body.Action != "share")
            {
                throw ScoutReader.Invalid();
            }
            await sessions.ScoutAsync(ctx.GetMistyBerryCaller(), body, ct);
            return new ScoutShareReceipt(true);
        }).WithMetadata(new ScoutBodyLimit());
        scout.MapPost("", (HttpContext ctx, ScoutCommand body, CancellationToken ct) =>
            sessions.ScoutAsync(ctx.GetMistyBerryCaller(), body, ct))
            .WithMetadata(new ScoutBodyLimit());

        app.MapGet("/mcp-service/targets", (HttpContext ctx) => sessions.ListTargets(ctx));
        app.MapGet("/_stream/connect", (HttpContext ctx) => sessions.ConnectAsync(ctx));
        app.MapGet("/state", (HttpContext ctx, CancellationToken ct) =>
            sessions.GetStateAsync(ctx.GetMistyBerryCaller(), English(ctx), ct));
        var engine = app.MapGroup("/engine");
        engine.AddEndpointFilter((context, next) =>
        {
            if (context.HttpContext.Request.Headers.ContainsKey("X-MistyBerry-Browser-Mcp"))
            {
                throw new BrowserApiException(403, "access_denied", "仅允许前台用户操作", "Foreground users only");
            }
            return next(context);
        });
        engine.MapPost("", (HttpContext ctx, EnginePreference body, CancellationToken ct) =>
            sessions.ConfigureEngineAsync(ctx.GetMistyBerryCaller(), body, ct));
        engine.MapGet("/image", (HttpContext ctx, CancellationToken ct) =>
            sessions.ImageStateAsync(ctx.GetMistyBerryCaller(), ct));
        engine.MapPost("/check", (HttpContext ctx, CancellationToken ct) =>
            sessions.ProbeImageAsync(ctx.GetMistyBerryCaller(), ct));
        engine.MapPost("/build", (HttpContext ctx, EnginePreference? body, CancellationToken ct) => BuildAsync(ctx, sessions, body, ct));
        app.MapPost("/profiles/personal", (HttpContext ctx, CancellationToken ct) =>
        {
            if (ctx.Request.Headers.ContainsKey("X-MistyBerry-Browser-Mcp"))
            {
                throw new BrowserApiException(403, "access_denied", "仅允许前台用户操作", "Foreground users only");
            }
            return store.PersonalProfileAsync(ctx.GetMistyBerryCaller().AccountId, English(ctx), ct);
        });
        app.MapPost("/profiles", (HttpContext ctx, BrowserCreateProfileRequest body, CancellationToken ct) =>
            store.CreateProfileAsync(ctx.GetMistyBerryCaller().AccountId, body, ct));
        app.MapDelete("/profiles/{id}", (HttpContext ctx, string id, CancellationToken ct) =>
            sessions.DeleteProfileAsync(ctx.GetMistyBerryCaller(), id, ct));

        app.MapPost("/sessions", (HttpContext ctx, BrowserCreateSessionRequest body, CancellationToken ct) =>
            sessions.StartSessionAsync(ctx.GetMistyBerryCaller(), body, ct));
        app.MapGet("/sessions/{id}", (HttpContext ctx, string id) => sessions.GetSession(ctx.GetMistyBerryCaller(), id));
        app.MapDelete("/sessions/{id}", async (HttpContext ctx, string id, CancellationToken ct) =>
        {
            await sessions.CloseSessionAsync(ctx.GetMistyBerryCaller(), id, ct);
            return new BrowserDeleteResultDto(true, id);
        });
        app.MapPost("/sessions/{id}/navigate", (HttpContext ctx, string id, BrowserNavigateRequest body, CancellationToken ct) =>
            sessions.NavigateAsync(ctx.GetMistyBerryCaller(), id, body, ct));
        app.MapPost("/sessions/{id}/action", (HttpContext ctx, string id, BrowserSessionActionRequest body, CancellationToken ct) =>
            sessions.ExecuteActionAsync(ctx.GetMistyBerryCaller(), id, body, ct));
        app.MapPost("/sessions/{id}/takeover", (HttpContext ctx, string id, BrowserTakeoverRequest body, CancellationToken ct) =>
            sessions.SetTakeoverAsync(ctx.GetMistyBerryCaller(), id, body, ct));
        app.MapGet("/_stream/sessions/{id}", (HttpContext ctx, string id) => sessions.HandleSessionWebSocketAsync(ctx, id));

        app.MapPost("/sessions/{id}/upload", (HttpContext ctx, string id, BrowserUploadRequest body, CancellationToken ct) =>
            sessions.UploadAsync(ctx.GetMistyBerryCaller(), id, body, ct));
        app.MapGet("/sessions/{id}/downloads", (HttpContext ctx, string id, CancellationToken ct) =>
            sessions.ListDownloadsAsync(ctx.GetMistyBerryCaller(), id, ct));
        app.MapPost("/sessions/{id}/downloads/{downloadId}/export",
            (HttpContext ctx, string id, string downloadId, BrowserDownloadExportRequest body, CancellationToken ct) =>
                sessions.ExportDownloadAsync(ctx.GetMistyBerryCaller(), id, downloadId, body, ct));

        app.MapPost("/bookmarks", (HttpContext ctx, BrowserCreateBookmarkRequest body, CancellationToken ct) =>
            store.CreateBookmarkAsync(ctx.GetMistyBerryCaller().AccountId, body, ct));
        app.MapDelete("/bookmarks/{id}", async (HttpContext ctx, string id, CancellationToken ct) =>
        {
            if (!await store.DeleteBookmarkAsync(ctx.GetMistyBerryCaller().AccountId, id, ct))
            {
                throw new BrowserApiException(404, "bookmark_not_found", "未找到书签", "Bookmark was not found");
            }
            return new BrowserDeleteResultDto(true, id);
        });
        app.MapGet("/bookmarks", (HttpContext ctx, CancellationToken ct) =>
            store.ListBookmarksAsync(ctx.GetMistyBerryCaller().AccountId, ct));
        var interactive = app.MapGroup("/sessions/{id}");
        interactive.AddEndpointFilter((context, next) =>
        {
            if (context.HttpContext.Request.Headers.ContainsKey("X-MistyBerry-Browser-Mcp"))
            {
                throw new BrowserApiException(403, "access_denied", "仅允许前台用户操作", "Foreground users only");
            }
            return next(context);
        });
        interactive.MapGet("/diagnostics", (HttpContext ctx, string id, CancellationToken ct) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            return sessions.DiagnosticsAsync(ctx.GetMistyBerryCaller(), id, ct);
        });
        interactive.MapPost("/picker/{request}/grant", (HttpContext ctx, string id, string request, BrowserUploadRequest body, CancellationToken ct) =>
            sessions.StagePickedAsync(ctx.GetMistyBerryCaller(), id, request, body, null, ct));
        interactive.MapPost("/picker/{request}/device", (HttpContext ctx, string id, string request, CancellationToken ct) =>
            sessions.StagePickedAsync(ctx.GetMistyBerryCaller(), id, request, null, ctx.Request, ct)).WithMetadata(new DeviceBodyLimit());
        interactive.MapPost("/picker/{request}/finish", (HttpContext ctx, string id, string request, PortalSelection body, CancellationToken ct) =>
            sessions.FinishPickerAsync(ctx.GetMistyBerryCaller(), id, request, body, ct));
        interactive.MapPost("/intranet", (HttpContext ctx, string id, CancellationToken ct) =>
            sessions.SetIntranetAsync(ctx.GetMistyBerryCaller(), id, true, ct)).RequireMistyBerrySudo();
        interactive.MapDelete("/intranet", (HttpContext ctx, string id, CancellationToken ct) =>
            sessions.SetIntranetAsync(ctx.GetMistyBerryCaller(), id, false, ct));
    }
}
