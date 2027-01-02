using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using MistyBerry.AppSdk;

namespace MistyBerry.Board.Server;

/// <summary>
/// 注册面向内核静态 MCP 网关转发的 /mcp-service/* 受控查询与幂等写操作路由
/// </summary>
internal static class McpServiceEndpoints
{
    /// <summary>
    /// 绑定全部 7 个个人白板内部受控 MCP 服务端点
    /// </summary>
    /// <param name="app">已启用 MistyBerry 网关的宿主应用</param>
    /// <param name="store">账号隔离数据存储层</param>
    internal static void Map(WebApplication app, BoardStore store)
    {
        var group = app.MapGroup("/mcp-service");

        group.MapPost("/workspaces/match", async (HttpContext ctx, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var request = await ReadOptionalJsonAsync(
                ctx,
                BoardJsonContext.Default.McpWorkspaceMatchRequest,
                static () => new McpWorkspaceMatchRequest(),
                ct).ConfigureAwait(false);
            var response = await store.MatchWorkspacesForMcpAsync(
                    caller.AccountId,
                    BoardLocalizer.PrefersEnglish(ctx),
                    request,
                    ct)
                .ConfigureAwait(false);
            return Results.Json(response, BoardJsonContext.Default.McpWorkspaceMatchResponse);
        });

        group.MapGet("/workspaces/{workspaceId}", async (HttpContext ctx, string workspaceId, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var response = await store.InspectWorkspaceForMcpAsync(
                    caller.AccountId,
                    workspaceId,
                    BoardLocalizer.PrefersEnglish(ctx),
                    ct)
                .ConfigureAwait(false);
            return Results.Json(response, BoardJsonContext.Default.McpWorkspaceInspectResponse);
        });

        group.MapPost("/tasks/search", async (HttpContext ctx, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var request = await ReadOptionalJsonAsync(
                ctx,
                BoardJsonContext.Default.McpTaskSearchRequest,
                static () => new McpTaskSearchRequest(),
                ct).ConfigureAwait(false);
            var response = await store.SearchTasksForMcpAsync(
                    caller.AccountId,
                    BoardLocalizer.PrefersEnglish(ctx),
                    request,
                    ct)
                .ConfigureAwait(false);
            return Results.Json(response, BoardJsonContext.Default.McpTaskSearchResponse);
        });

        group.MapPost("/workspaces", async (HttpContext ctx, McpCreateWorkspaceRequest body, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var response = await store.CreateWorkspaceForMcpAsync(
                    caller.AccountId,
                    BoardLocalizer.PrefersEnglish(ctx),
                    body,
                    ct)
                .ConfigureAwait(false);
            var statusCode = response.Created ? StatusCodes.Status201Created : StatusCodes.Status200OK;
            return Results.Json(response, BoardJsonContext.Default.McpCreateWorkspaceResponse, statusCode: statusCode);
        });

        group.MapPost("/tasks", async (HttpContext ctx, McpCreateTaskRequest body, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var response = await store.CreateTaskForMcpAsync(
                    caller.AccountId,
                    BoardLocalizer.PrefersEnglish(ctx),
                    body,
                    ct)
                .ConfigureAwait(false);
            var statusCode = response.Created ? StatusCodes.Status201Created : StatusCodes.Status200OK;
            return Results.Json(response, BoardJsonContext.Default.McpCreateTaskResponse, statusCode: statusCode);
        });

        group.MapPost("/tasks/{taskId}/update", async (HttpContext ctx, string taskId, McpUpdateTaskRequest body, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var response = await store.UpdateTaskForMcpAsync(caller.AccountId, taskId, body, ct)
                .ConfigureAwait(false);
            return Results.Json(response, BoardJsonContext.Default.McpUpdateTaskResponse);
        });

        group.MapPost("/edges", async (HttpContext ctx, McpEdgeMutationRequest body, CancellationToken ct) =>
        {
            var caller = ctx.GetMistyBerryCaller();
            var response = await store.MutateEdgeForMcpAsync(
                    caller.AccountId,
                    BoardLocalizer.PrefersEnglish(ctx),
                    body,
                    ct)
                .ConfigureAwait(false);
            return Results.Json(response, BoardJsonContext.Default.McpEdgeMutationResponse);
        });
    }

    /// <summary>
    /// 使用源生成类型读取可选 JSON 请求体, 请求体为空时回退至默认实例
    /// </summary>
    /// <typeparam name="T">请求契约类型</typeparam>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="typeInfo">源生成 JSON 类型信息</param>
    /// <param name="emptyFactory">空请求体时的默认构造工厂</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>反序列化后的请求对象</returns>
    private static async Task<T> ReadOptionalJsonAsync<T>(
        HttpContext ctx,
        JsonTypeInfo<T> typeInfo,
        Func<T> emptyFactory,
        CancellationToken cancellationToken)
        where T : class
    {
        if (ctx.Request.ContentLength == 0)
        {
            return emptyFactory();
        }

        using var ms = new MemoryStream();
        await ctx.Request.Body.CopyToAsync(ms, cancellationToken).ConfigureAwait(false);
        if (ms.Length == 0)
        {
            return emptyFactory();
        }

        ms.Position = 0;
        return await JsonSerializer.DeserializeAsync(ms, typeInfo, cancellationToken).ConfigureAwait(false)
               ?? emptyFactory();
    }
}
