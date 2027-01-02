using MistyBerry.AppSdk;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 仅接受静态 MCP 网关重建的三种请求, 隔离普通应用代理与受控工具调用
/// </summary>
internal static class McpServiceEndpoints
{
    /// <summary>
    /// 限制调用来源并转交会话管理器复核账号, 会话仓和隐私幕布
    /// </summary>
    /// <param name="app">已启用 SDK 网关的应用</param>
    /// <param name="sessions">负责串行执行页面动作的会话管理器</param>
    internal static void Map(WebApplication app, BrowserSessionManager sessions)
    {
        var group = app.MapGroup("/mcp-service");
        group.AddEndpointFilter((context, next) =>
        {
            var ctx = context.HttpContext;
            var caller = ctx.GetMistyBerryCaller();
            // 内核先剥离外部 X-MistyBerry-* 头, 再为静态工具转发单独注入标记
            if (ctx.Request.Headers["X-MistyBerry-Browser-Mcp"] != "1" || caller.IsAdmin || caller.SudoActive)
            {
                throw new BrowserApiException(403, "mcp_dispatch_required", "仅允许内核受控工具调用",
                    "Kernel MCP dispatch is required");
            }
            return next(context);
        });
        group.MapPost("/observe", (HttpContext ctx, McpObserveRequestDto body, CancellationToken ct) =>
            sessions.McpObserveAsync(ctx.GetMistyBerryCaller(), body, ct));
        group.MapPost("/interact", (HttpContext ctx, McpInteractRequestDto body, CancellationToken ct) =>
            sessions.McpInteractAsync(ctx.GetMistyBerryCaller(), body, ct));
        group.MapPost("/takeover", (HttpContext ctx, McpTakeoverRequestDto body, CancellationToken ct) =>
            sessions.McpTakeoverAsync(ctx.GetMistyBerryCaller(), body, ct));
    }
}
