using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using MistyBerry.AppSdk;
using MistyBerry.Kernel.Contracts;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 每次 SDK 请求的显式身份和受控分发入口, 不跨请求保留
/// </summary>
/// <param name="Binding">调用身份和应用版本摘要</param>
/// <param name="Authorize">在执行和交付时重新核对能力及身份</param>
/// <param name="Execute">固定业务提供方处理器</param>
/// <param name="ProxyWrite">人工审批并认领后的出站操作</param>
/// <param name="SubdelegatedBinding">可选单层子委托票据的稳定应用版本绑定摘要</param>
internal sealed record McpDispatch(
    string Binding,
    Func<McpTool, McpTicketScopeConfig?, CancellationToken, Task<bool>> Authorize,
    Func<McpToolCall, CancellationToken, Task<string>> Execute,
    Func<McpToolCall, Func<CancellationToken, Task<string>>, CancellationToken, Task<string>> ProxyWrite,
    string? SubdelegatedBinding = null);

/// <summary>
/// 限制工具参数, 明确区分应用级只读任务, 已登记的后台任务与真实前台请求
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 限制包括分块传输在内的请求体, 拒绝重复字段及过深对象
    /// </summary>
    /// <typeparam name="T">SDK 已登记的请求类型</typeparam>
    /// <param name="ctx">当前 SDK 请求</param>
    /// <param name="type">编译期生成的 JSON 类型</param>
    /// <returns>通过大小与结构检查的信封</returns>
    private static async Task<T> ReadMcpAsync<T>(HttpContext ctx, JsonTypeInfo<T> type) where T : class
    {
        var bytes = new byte[98305];
        var count = await ctx.Request.Body.ReadAtLeastAsync(bytes, bytes.Length, false, ctx.RequestAborted);
        if (count == bytes.Length)
        {
            throw new JsonException();
        }
        using var doc = JsonDocument.Parse(bytes.AsMemory(0, count),
            new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 10 });
        return doc.RootElement.Deserialize(type) ?? throw new JsonException();
    }

    /// <summary>
    /// 绑定版本和当前实际在途或委托身份, 仅持久化不可反向使用的摘要
    /// </summary>
    /// <param name="ctx">受控调用上下文</param>
    /// <param name="identity">经实例令牌认证的应用</param>
    /// <returns>不可作为 SDK 凭据使用的摘要</returns>
    private static string McpBinding(HttpContext ctx, MistyBerrySdkContextResponse identity) =>
        McpArgumentDigest.Compute(new JsonObject
        {
            ["version"] = identity.Version,
            ["trace"] = ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId].ToString(),
            ["task"] = ctx.Request.Headers[MistyBerryAppHost.HeaderDelegatedTaskToken].ToString()
        });

    /// <summary>
    /// 核查在途身份, 双方软件访问权, 当前版本和工具附加能力, 变更不能使用只读授权
    /// </summary>
    /// <param name="ctx">受控 SDK 请求</param>
    /// <param name="identity">经实例令牌认证的应用</param>
    /// <param name="account">本次调用绑定账号</param>
    /// <param name="tool">受限工具描述</param>
    /// <param name="scope">签名绑定的资源范围</param>
    /// <param name="ct">本次核验超时或取消信号</param>
    /// <returns>仍可使用当前工具时为真</returns>
    private async Task<bool> AuthorizeMcpAsync(HttpContext ctx, MistyBerrySdkContextResponse identity, long account,
        McpTool tool, McpTicketScopeConfig? scope, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var app = identity.AppId;
        var isDelegated = ctx.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken);
        // browser.observe 在目录中固定 AllowBackgroundRead=false 以防搭便车读取已登录仓, 仅允许有效委托在执行层核验 anonymous 公开仓
        var allowsDelegatedEntry = tool.AllowBackgroundRead || string.Equals(tool.Name, "browser.observe", StringComparison.Ordinal);
        if (supervisor.DevSessions.ContainsKey(app) || tool.Provider is { } provider && supervisor.DevSessions.ContainsKey(provider) ||
            !tool.Reusable && (account <= 0 || isDelegated && !allowsDelegatedEntry) ||
            !await CanUseScopedSdkAsync(ctx, app, account, "mcp.invoke"))
        {
            return false;
        }
        if (isDelegated && allowsDelegatedEntry && account > 0 &&
            await FindActiveBackgroundDelegationAsync(app, account, ct).ConfigureAwait(false) is null)
        {
            return false;
        }
        var write = tool.Name is "events.publish" or "tasks.cancel" or "tasks.retry" ||
            tool.Name == "secrets.proxy" && scope?.AllowedMethods?.Any(method => method is not ("GET" or "HEAD")) == true;
        return await coreDb.QuerySingleOrDefaultAsync("""
            SELECT 1 FROM installed_apps i
            WHERE i.app_id=$app AND i.enabled=1 AND i.active_version=$version
              AND EXISTS(SELECT 1 FROM app_capability_grants g WHERE g.app_id=$app AND g.capability='mcp.tickets')
              AND ($cap IS NULL OR EXISTS(SELECT 1 FROM app_capability_grants g WHERE g.app_id=$app
                   AND (g.capability=$cap OR ($cap='workspace.read' AND g.capability='workspace.rw'))))
              AND (NOT $write OR EXISTS(SELECT 1 FROM app_capability_grants g WHERE g.app_id=$app AND g.capability='mcp.write'))
              AND ($provider IS NULL OR EXISTS(
                  SELECT 1 FROM installed_apps t JOIN accounts a ON a.id=$account AND a.status='active'
                  WHERE t.app_id=$provider AND t.enabled=1 AND (a.is_admin=1 OR EXISTS(
                      SELECT 1 FROM user_app_grants u WHERE u.account_id=a.id AND u.app_id=t.app_id))))
            """, row => row.GetBoolean(0), p =>
        {
            p.AddWithValue("$app", app);
            p.AddWithValue("$version", identity.Version);
            p.AddWithValue("$cap", (object?)tool.Capability ?? DBNull.Value);
            p.AddWithValue("$write", write);
            p.AddWithValue("$account", account);
            p.AddWithValue("$provider", (object?)tool.Provider ?? DBNull.Value);
        }, ct);
    }

    /// <summary>
    /// 将通过静态目录核验的调用交给对应领域, 禁止任意代理与动态工具发现
    /// </summary>
    /// <param name="ctx">当前 SDK 上下文</param>
    /// <param name="identity">已认证应用</param>
    /// <param name="call">一次请求的授权和参数</param>
    /// <param name="ct">超时和取消令牌</param>
    /// <returns>业务处理器返回的白名单 JSON</returns>
    private Task<string> DispatchMcpAsync(HttpContext ctx, MistyBerrySdkContextResponse identity, McpToolCall call, CancellationToken ct) =>
        call.Name switch
        {
            "files.search" or "files.stat" or "files.locate" or "tasks.get" or "tasks.cancel" or "tasks.retry" =>
                McpFilesTasksAsync(ctx, identity, call, ct),
            "media.search" or "media.timeline" or "media.albums" or "media.locate" or "models.list" or "models.status" or "models.capabilities" =>
                McpMediaModelsAsync(ctx, identity, call, ct),
            "packages.list" or "packages.inspect" or "packages.checkUpdates" => McpPackagesAsync(call, ct),
            "host.storage" or "host.services" or "host.pressure" => McpHostAsync(call, ct),
            "approvals.request" or "approvals.status" or "operations.receipt" or "audit.query" =>
                McpGovernanceAsync(ctx, identity, call, ct),
            "agent.tasks.create" or "agent.tasks.status" or "agent.tasks.cancel" =>
                McpAgentDispatchAsync(ctx, identity, call, ct),
            "browser.observe" or "browser.interact" or "browser.takeover" =>
                McpBrowserAsync(ctx, identity, call, ct),
            "board.workspaces.match" or "board.workspaces.inspect" or "board.tasks.search" or
            "board.workspaces.create" or "board.tasks.create" or "board.tasks.update" or "board.tasks.link" =>
                McpBoardAsync(ctx, identity, call, ct),
            "ai.quota" => McpAiQuotaAsync(identity, call, ct),
            _ => throw new UnauthorizedAccessException()
        };

    /// <summary>
    /// 执行 ai.quota 只读 MCP 工具并返回脱敏后的 AI 预算与 CLI 配额摘要 JSON
    /// </summary>
    /// <param name="identity">已认证调用应用身份</param>
    /// <param name="call">已核验的只读工具调用上下文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>源生成序列化的预算摘要 JSON</returns>
    private async Task<string> McpAiQuotaAsync(MistyBerrySdkContextResponse identity, McpToolCall call, CancellationToken ct)
    {
        var summary = await BuildAiBudgetSummaryAsync(identity.AppId, call.Account, ct).ConfigureAwait(false);
        return JsonSerializer.Serialize(summary, Sdk.MistyBerrySdkAiBudgetSummaryResponse);
    }
}
