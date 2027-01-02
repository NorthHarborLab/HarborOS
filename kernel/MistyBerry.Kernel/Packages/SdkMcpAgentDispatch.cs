using System.Text;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 绑定经核验的跨应用 MistyBerry Agent 受控派工请求元数据, 防止通用代理越权透传
/// </summary>
/// <param name="Account">归属账号标识</param>
/// <param name="Method">允许的 HTTP 方法</param>
/// <param name="SubPath">允许的服务相对子路径</param>
internal sealed record AgentTaskDispatchBinding(long Account, string Method, string SubPath);

/// <summary>
/// 经内核服务总线向 MistyBerry Agent 受控派工服务分发任务创建, 状态查询与取消请求
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 通过静态白名单路由调用 mistyberry-agent 的 /dispatch 服务并清洗返回字段
    /// </summary>
    /// <param name="ctx">当前 SDK 请求上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <param name="call">已核验票据和参数的工具调用</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>白名单重建后的 JSON 响应文本</returns>
    private async Task<string> McpAgentDispatchAsync(
        HttpContext ctx,
        MistyBerrySdkContextResponse identity,
        McpToolCall call,
        CancellationToken ct)
    {
        const string provider = "mistyberry-agent";
        var caller = supervisor.ResolveCaller(identity.AppId, ctx.Request.Headers);
        if (call.Account <= 0 || caller?.AccountId != call.Account ||
            supervisor.DevSessions.ContainsKey(provider) || supervisor.DevSessions.ContainsKey(identity.AppId) ||
            !await CanDispatchAgentAsync(call.Account, identity.AppId, provider, ct).ConfigureAwait(false))
        {
            throw new UnauthorizedAccessException();
        }

        string method;
        string subPath;
        byte[]? payloadBytes = null;
        switch (call.Name)
        {
            case "agent.tasks.create":
            {
                var mode = call.Arguments["mode"]?.GetValue<string>()?.Trim() ?? string.Empty;
                if (identity.AppId == provider || ctx.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken) ||
                    identity.AppId == "mistyberry-mind" && mode != "read-only-analysis")
                {
                    throw new UnauthorizedAccessException();
                }

                if (mode is not ("read-only-analysis" or "isolated-worktree"))
                {
                    throw new ArgumentException("Unsupported dispatch mode");
                }

                var bodyObj = new JsonObject
                {
                    ["workspaceId"] = call.Arguments["workspaceId"]!.DeepClone(),
                    ["mode"] = mode,
                    ["prompt"] = call.Arguments["prompt"]!.DeepClone(),
                    ["operationId"] = call.Arguments["operationId"]!.DeepClone(),
                    ["callerAppId"] = identity.AppId,
                    ["batchId"] = call.BatchId
                };
                if (call.Arguments["engine"] is JsonNode engineNode)
                {
                    bodyObj["engine"] = engineNode.DeepClone();
                }

                method = "POST";
                subPath = "tasks";
                payloadBytes = Encoding.UTF8.GetBytes(bodyObj.ToJsonString());
                break;
            }
            case "agent.tasks.status":
            {
                var taskId = NormalizeDispatchTaskId(call.Arguments["taskId"]?.GetValue<string>());
                method = "GET";
                subPath = $"tasks/{taskId}";
                break;
            }
            case "agent.tasks.cancel":
            {
                var taskId = NormalizeDispatchTaskId(call.Arguments["taskId"]?.GetValue<string>());
                var bodyObj = new JsonObject
                {
                    ["operationId"] = call.Arguments["operationId"]!.DeepClone(),
                    ["callerAppId"] = identity.AppId
                };
                method = "POST";
                subPath = $"tasks/{taskId}/cancel";
                payloadBytes = Encoding.UTF8.GetBytes(bodyObj.ToJsonString());
                break;
            }
            default:
                throw new UnauthorizedAccessException();
        }

        using var reqStream = payloadBytes is null ? Stream.Null : new MemoryStream(payloadBytes, writable: false);
        using var reply = new MemoryStream(new byte[8192], writable: true);
        reply.SetLength(0);
        var proxy = new DefaultHttpContext { RequestServices = ctx.RequestServices, RequestAborted = ct };
        proxy.Features.Set(new AgentTaskDispatchBinding(call.Account, method, subPath));
        proxy.Request.Method = method;
        proxy.Request.Body = reqStream;
        if (payloadBytes is not null)
        {
            proxy.Request.ContentType = "application/json";
            proxy.Request.ContentLength = payloadBytes.Length;
        }

        if (ctx.Request.Headers.TryGetValue(MistyBerryAppHost.HeaderTraceId, out var trace))
        {
            proxy.Request.Headers[MistyBerryAppHost.HeaderTraceId] = trace;
        }

        if (ctx.Request.Headers.TryGetValue(MistyBerryAppHost.HeaderDelegatedTaskToken, out var delegated))
        {
            proxy.Request.Headers[MistyBerryAppHost.HeaderDelegatedTaskToken] = delegated;
        }

        proxy.Request.RouteValues["targetAppId"] = provider;
        proxy.Request.RouteValues["serviceId"] = "tasks";
        proxy.Request.RouteValues["subPath"] = subPath;
        proxy.Response.Body = reply;
        await ProxyAppServiceAsync(proxy, identity).ConfigureAwait(false);
        if (proxy.Response.StatusCode is not (200 or 201) || reply.Length == 0 ||
            !await CanDispatchAgentAsync(call.Account, identity.AppId, provider, ct).ConfigureAwait(false))
        {
            throw new UnauthorizedAccessException();
        }

        var response = JsonNode.Parse(reply.ToArray()) as JsonObject ?? throw new InvalidDataException();
        var projected = new JsonObject();
        foreach (var field in new[] { "taskId", "status", "mode", "workspaceId", "worktreePath", "worktreeBranch", "baseCommit", "diffStat", "diffSummary", "sessionId", "summary", "operationId", "engine", "costDecimal", "comparison" })
        {
            if (response[field] is JsonValue val)
            {
                projected[field] = val.DeepClone();
            }
        }

        foreach (var numericField in new[] { "updatedAtMs", "promptTokens", "completionTokens", "changedFilesCount", "insertions", "deletions" })
        {
            if (response[numericField] is JsonValue num && num.TryGetValue<long>(out var val))
            {
                projected[numericField] = val;
            }
        }

        return projected.ToJsonString();
    }

    /// <summary>
    /// 限制跨应用派工任务编号为安全 ASCII 字符避免路径穿越
    /// </summary>
    /// <param name="raw">原始任务编号</param>
    /// <returns>校验通过的任务编号</returns>
    private static string NormalizeDispatchTaskId(string? raw)
    {
        var taskId = raw?.Trim() ?? string.Empty;
        if (taskId.Length is 0 or > 128 ||
            taskId.Any(ch => !char.IsAsciiLetterOrDigit(ch) && ch is not ('-' or '_')))
        {
            throw new ArgumentException("Invalid taskId");
        }

        return taskId;
    }

    /// <summary>
    /// 复核账号有效性, 调用方与提供方安装状态及 service.mistyberry-agent.tasks 授权
    /// </summary>
    /// <param name="account">账号编号</param>
    /// <param name="app">调用应用标识</param>
    /// <param name="provider">提供方应用标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>均合法时返回真</returns>
    private async Task<bool> CanDispatchAgentAsync(long account, string app, string provider, CancellationToken ct) =>
        await coreDb.QueryScalarInt64Async("""
            SELECT count(*) FROM installed_apps i JOIN accounts a ON a.id=$account AND a.status='active'
            JOIN app_capability_grants g ON g.app_id=$app AND g.capability='service.mistyberry-agent.tasks'
            WHERE i.app_id IN ($app,$provider) AND i.enabled=1
              AND EXISTS(SELECT 1 FROM app_capability_grants WHERE app_id=$app AND capability='mcp.invoke')
              AND EXISTS(SELECT 1 FROM app_capability_grants WHERE app_id=$app AND capability='mcp.tickets')
              AND (a.is_admin=1 OR EXISTS(SELECT 1 FROM user_app_grants u WHERE u.account_id=a.id AND u.app_id=i.app_id));
            """, p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$app", app);
            p.AddWithValue("$provider", provider);
        }, ct).ConfigureAwait(false) == 2;
}
