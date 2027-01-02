using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MistyBerry.AppSdk;
using MistyBerry.Crypto;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.SystemTools;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 描述任务级 MCP 能力票据校验与扣减结果
/// </summary>
/// <param name="Allowed">是否放行本次工具调用</param>
/// <param name="ErrorCode">拒绝时的稳定机器错误码</param>
/// <param name="TicketId">解析出的票据标识</param>
/// <param name="BatchId">所属任务批次标识</param>
/// <param name="AccountId">归属账号标识</param>
/// <param name="AppId">归属软件标识</param>
/// <param name="RemainingCalls">扣减后的剩余调用次数</param>
/// <param name="AllowedTools">票据允许的工具列表</param>
/// <param name="Scope">解析后的资源范围约束</param>
internal sealed record McpTicketValidationResult(
    bool Allowed,
    string? ErrorCode,
    string? TicketId = null,
    string? BatchId = null,
    long AccountId = 0,
    string? AppId = null,
    int RemainingCalls = 0,
    IReadOnlyList<string>? AllowedTools = null,
    McpTicketScopeConfig? Scope = null);

/// <summary>
/// 管理任务级签名并持久化于 SQLite 的 MCP 能力票据签发, 核验扣减与即时批量吊销
/// </summary>
internal sealed class McpTicketManager
{
    /// <summary>
    /// 持久化票据记录行快照
    /// </summary>
    /// <param name="TicketId">票据标识</param>
    /// <param name="BatchId">批次标识</param>
    /// <param name="AccountId">账号标识</param>
    /// <param name="AppId">软件标识</param>
    /// <param name="AllowedToolsJson">允许工具列表 JSON</param>
    /// <param name="ScopeJson">范围约束 JSON</param>
    /// <param name="MaxCalls">最大调用次数</param>
    /// <param name="UsedCalls">已使用调用次数</param>
    /// <param name="ExpiresAtMs">过期毫秒时间戳</param>
    /// <param name="Revoked">是否已吊销</param>
    /// <param name="CreatedAtMs">创建毫秒时间戳</param>
    /// <param name="Binding">签发时的应用版本和身份凭据摘要</param>
    /// <param name="ParentTicketId">单层子委托的父票据标识, 根票据为空</param>
    /// <param name="IssuerAppId">子委托发起方应用标识, 根票据为空</param>
    private sealed record StoredTicketRow(
        string TicketId,
        string BatchId,
        long AccountId,
        string AppId,
        string AllowedToolsJson,
        string ScopeJson,
        int MaxCalls,
        int UsedCalls,
        long ExpiresAtMs,
        bool Revoked,
        long CreatedAtMs,
        string Binding,
        string? ParentTicketId = null,
        string? IssuerAppId = null);

    /// <summary>
    /// 运维数据库连接
    /// </summary>
    private readonly SqliteDatabase opsDb;

    /// <summary>
    /// 用于计算与核验票据 HMAC-SHA256 签名的密钥副本
    /// </summary>
    private readonly byte[] signingKey;

    /// <summary>
    /// 获取当前 UTC 毫秒时间戳的时钟委托
    /// </summary>
    private readonly Func<long> utcNowMs;

    /// <summary>
    /// 使用运维数据库与签名密钥初始化 MCP 能力票据管理器
    /// </summary>
    /// <param name="opsDb">运维数据库连接</param>
    /// <param name="signingKey">签名主密钥字节数组</param>
    /// <param name="utcNowMs">可选时钟委托 (默认取系统 UTC 时间)</param>
    internal McpTicketManager(SqliteDatabase opsDb, byte[] signingKey, Func<long>? utcNowMs = null)
    {
        ArgumentNullException.ThrowIfNull(opsDb);
        this.opsDb = opsDb;
        this.signingKey = signingKey is { Length: >= 16 }
            ? signingKey.ToArray()
            : RandomNumberGenerator.GetBytes(32);
        this.utcNowMs = utcNowMs ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    /// <summary>
    /// 签发并持久化一张绑定任务批次, 工具白名单, 范围约束与调用预算的签名票据
    /// </summary>
    /// <param name="appId">申请票据的软件标识</param>
    /// <param name="accountId">触发账号标识</param>
    /// <param name="request">票据签发参数</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="binding">由 SDK 确认的调用方上下文摘要</param>
    /// <returns>包含签名令牌的票据签发响应</returns>
    internal async Task<MistyBerrySdkMcpTicketIssueResponse> IssueTicketAsync(
        string appId,
        long accountId,
        MistyBerrySdkMcpTicketIssueRequest request,
        CancellationToken ct = default, string binding = "")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);
        ArgumentNullException.ThrowIfNull(request);

        var batchId = request.BatchId?.Trim() ?? string.Empty;
        if (batchId.Length is 0 or > 128 || batchId.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '-' or '_' or ':')))
        {
            throw new ArgumentException("BatchId is required and must be at most 128 characters", nameof(request));
        }

        var normalizedTools = request.AllowedTools?.ToArray() ?? [];
        var scopeText = string.IsNullOrWhiteSpace(request.ScopeJson) ? "{}" : request.ScopeJson.Trim();
        var scope = ParseScopeOrThrow(scopeText);
        var maxCalls = request.MaxCalls;
        var ttlSeconds = request.TtlSeconds;
        if (normalizedTools.Length is 0 or > 30 || normalizedTools.Distinct(StringComparer.Ordinal).Count() != normalizedTools.Length ||
            maxCalls is < 1 or > 10000 || ttlSeconds is < 5 or > 86400)
        {
            throw new ArgumentException("Invalid MCP limits or tool set");
        }
        foreach (var name in normalizedTools)
        {
            var tool = McpToolCatalog.Find(name) ?? throw new ArgumentException("Unknown tool");
            if (!tool.Reusable && (normalizedTools.Length != 1 || accountId <= 0 || maxCalls != 1 || ttlSeconds > 120 ||
                scope.Purpose != name || scope.ArgumentDigest is not { Length: 64 } digest || !digest.All(char.IsAsciiHexDigitLower)) ||
                tool.Reusable && (scope.Purpose != null || scope.ArgumentDigest != null) ||
                name is "events.publish" or "events.poll" && scope.AllowedTopics is not { Count: > 0 } ||
                name is "workspace.list" or "workspace.read" && scope.AllowedPaths is not { Count: > 0 } ||
                name == "secrets.proxy" && (scope.AllowedHosts is not { Count: 1 } || scope.AllowedSecrets is null ||
                    scope.AllowedMethods is not { Count: 1 } || scope.AllowedMethods[0] is not ("GET" or "HEAD" or "POST" or "PUT" or "PATCH" or "DELETE")))
            {
                throw new ArgumentException("Invalid MCP scope");
            }
        }
        var now = utcNowMs();
        var expiresAtMs = now + ttlSeconds * 1000L;
        var ticketId = "hmt_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        var allowedToolsJson = JsonSerializer.Serialize(normalizedTools, KernelJsonContext.Default.StringArray);

        await opsDb.ExecuteWriteAsync("""
            INSERT INTO mcp_capability_tickets(
                ticket_id, batch_id, account_id, app_id, allowed_tools_json, scope_json,
                max_calls, used_calls, expires_at_ms, revoked, created_at_ms, identity_binding)
            VALUES($id, $batch, $account, $app, $tools, $scope, $maxCalls, 0, $expires, 0, $now, $binding);
            """, p =>
        {
            p.AddWithValue("$id", ticketId);
            p.AddWithValue("$batch", batchId);
            p.AddWithValue("$account", accountId);
            p.AddWithValue("$app", appId);
            p.AddWithValue("$tools", allowedToolsJson);
            p.AddWithValue("$scope", scopeText);
            p.AddWithValue("$maxCalls", maxCalls);
            p.AddWithValue("$binding", binding);
            p.AddWithValue("$expires", expiresAtMs);
            p.AddWithValue("$now", now);
        }, ct).ConfigureAwait(false);

        var signature = ComputeSignature(new StoredTicketRow(ticketId, batchId, accountId, appId, allowedToolsJson,
            scopeText, maxCalls, 0, expiresAtMs, false, now, binding));
        var signedToken = $"hmt2.{ticketId}.{Base64UrlCodec.Encode(signature)}";
        return new MistyBerrySdkMcpTicketIssueResponse(
            ticketId,
            batchId,
            signedToken,
            normalizedTools,
            scopeText,
            maxCalls,
            expiresAtMs);
    }

    /// <summary>
    /// 计算跨应用单层子委托票据的稳定绑定摘要, 不依赖发起方瞬态请求追踪号
    /// </summary>
    /// <param name="targetAppId">接收子票据的目标应用标识</param>
    /// <param name="targetVersion">目标应用当前激活版本</param>
    /// <param name="accountId">归属账号标识</param>
    /// <returns>不可反向使用的绑定摘要</returns>
    internal static string ComputeSubdelegatedBinding(string targetAppId, string targetVersion, long accountId) =>
        McpArgumentDigest.Compute(new JsonObject
        {
            ["kind"] = "subdelegated",
            ["app"] = targetAppId,
            ["version"] = targetVersion,
            ["account"] = accountId
        });

    /// <summary>
    /// 将现有根票据单层受限子委托给目标工兵应用, 严禁递归再委托或越权扩容
    /// </summary>
    /// <param name="issuerAppId">持有父票据的发起应用标识</param>
    /// <param name="callerAccountId">经核验的调用账号标识</param>
    /// <param name="parentBinding">父票据调用时的绑定摘要</param>
    /// <param name="targetVersion">目标应用当前激活版本</param>
    /// <param name="request">子委托请求参数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>子票据签发响应与错误码元组</returns>
    internal async Task<(MistyBerrySdkMcpTicketIssueResponse? Response, string? ErrorCode)> SubdelegateTicketAsync(
        string issuerAppId,
        long callerAccountId,
        string parentBinding,
        string targetVersion,
        MistyBerrySdkMcpSubdelegateRequest request,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issuerAppId);
        ArgumentNullException.ThrowIfNull(request);

        var targetAppId = request.TargetAppId?.Trim() ?? string.Empty;
        if (callerAccountId <= 0 || string.IsNullOrWhiteSpace(targetAppId) ||
            string.Equals(targetAppId, issuerAppId, StringComparison.Ordinal))
        {
            return (null, "invalid_request");
        }

        var (ok, error, parentRow, parentTools, parentScope) =
            await LoadAndVerifyTicketAsync(request.ParentSignedToken, issuerAppId, ct).ConfigureAwait(false);
        if (!ok || parentRow is null || parentTools is null)
        {
            return (null, error ?? "ticket_invalid");
        }

        if (parentRow.AccountId != callerAccountId || parentRow.Binding != parentBinding)
        {
            return (null, "ticket_invalid");
        }

        if (!string.IsNullOrEmpty(parentRow.ParentTicketId))
        {
            return (null, "subdelegation_depth_exceeded");
        }

        var requestedTools = request.AllowedTools?.Distinct(StringComparer.Ordinal).ToArray() ?? [];
        if (requestedTools.Length is 0 or > 30 ||
            requestedTools.Any(t => t == "agent.tasks.create" || !parentTools.Contains(t, StringComparer.Ordinal)))
        {
            return (null, "tool_not_allowed");
        }

        McpTicketScopeConfig childScope;
        var scopeText = string.IsNullOrWhiteSpace(request.ScopeJson) ? "{}" : request.ScopeJson.Trim();
        try
        {
            childScope = ParseScopeOrThrow(scopeText);
        }
        catch (JsonException)
        {
            return (null, "invalid_request");
        }

        if (!IsScopeSubset(childScope, parentScope))
        {
            return (null, "ticket_scope_denied");
        }

        var remaining = Math.Max(0, parentRow.MaxCalls - parentRow.UsedCalls);
        if (remaining < 1 || request.MaxCalls < 1 || request.MaxCalls > remaining || request.TtlSeconds < 5)
        {
            return (null, "ticket_budget_exceeded");
        }

        var now = utcNowMs();
        var expiresAtMs = Math.Min(parentRow.ExpiresAtMs, now + request.TtlSeconds * 1000L);
        if (expiresAtMs <= now)
        {
            return (null, "ticket_expired");
        }

        var childTicketId = "hmt_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        var allowedToolsJson = JsonSerializer.Serialize(requestedTools, KernelJsonContext.Default.StringArray);
        var childBinding = ComputeSubdelegatedBinding(targetAppId, targetVersion, callerAccountId);

        await opsDb.ExecuteWriteAsync("""
            INSERT INTO mcp_capability_tickets(
                ticket_id, batch_id, account_id, app_id, allowed_tools_json, scope_json,
                max_calls, used_calls, expires_at_ms, revoked, created_at_ms, identity_binding,
                parent_ticket_id, issuer_app_id)
            VALUES($id, $batch, $account, $app, $tools, $scope, $maxCalls, 0, $expires, 0, $now, $binding,
                   $parent, $issuer);
            """, p =>
        {
            p.AddWithValue("$id", childTicketId);
            p.AddWithValue("$batch", parentRow.BatchId);
            p.AddWithValue("$account", callerAccountId);
            p.AddWithValue("$app", targetAppId);
            p.AddWithValue("$tools", allowedToolsJson);
            p.AddWithValue("$scope", scopeText);
            p.AddWithValue("$maxCalls", request.MaxCalls);
            p.AddWithValue("$expires", expiresAtMs);
            p.AddWithValue("$now", now);
            p.AddWithValue("$binding", childBinding);
            p.AddWithValue("$parent", parentRow.TicketId);
            p.AddWithValue("$issuer", issuerAppId);
        }, ct).ConfigureAwait(false);

        var signature = ComputeSignature(new StoredTicketRow(
            childTicketId,
            parentRow.BatchId,
            callerAccountId,
            targetAppId,
            allowedToolsJson,
            scopeText,
            request.MaxCalls,
            0,
            expiresAtMs,
            false,
            now,
            childBinding,
            parentRow.TicketId,
            issuerAppId));
        var signedToken = $"hmt2.{childTicketId}.{Base64UrlCodec.Encode(signature)}";
        return (new MistyBerrySdkMcpTicketIssueResponse(
            childTicketId,
            parentRow.BatchId,
            signedToken,
            requestedTools,
            scopeText,
            request.MaxCalls,
            expiresAtMs), null);
    }

    /// <summary>
    /// 校验子委托范围约束是否严格收敛于父票据范围之内
    /// </summary>
    /// <param name="child">子票据范围</param>
    /// <param name="parent">父票据范围</param>
    /// <returns>满足子集约束时返回真</returns>
    private static bool IsScopeSubset(McpTicketScopeConfig child, McpTicketScopeConfig? parent)
    {
        if (parent is null)
        {
            return true;
        }

        if (parent.AllowedTopics is not null &&
            (child.AllowedTopics is null || child.AllowedTopics.Any(t => !parent.AllowedTopics.Any(p => KernelEventBus.MatchesTopic(p, t)))))
        {
            return false;
        }

        if (parent.AllowedPaths is not null &&
            (child.AllowedPaths is null || child.AllowedPaths.Any(c =>
            {
                var normC = c.Replace('\\', '/').Trim('/');
                return !parent.AllowedPaths.Any(p =>
                {
                    var normP = p.Replace('\\', '/').Trim('/');
                    return normP.Length == 0 || normP == "*" ||
                           string.Equals(normC, normP, StringComparison.Ordinal) ||
                           normC.StartsWith(normP + "/", StringComparison.Ordinal);
                });
            })))
        {
            return false;
        }

        if (parent.AllowedHosts is not null &&
            (child.AllowedHosts is null || child.AllowedHosts.Any(h =>
                !parent.AllowedHosts.Any(p => string.Equals(p.Trim(), h.Trim(), StringComparison.OrdinalIgnoreCase)))))
        {
            return false;
        }

        if (parent.AllowedSecrets is not null &&
            (child.AllowedSecrets is null || child.AllowedSecrets.Any(s =>
                !parent.AllowedSecrets.Contains(s, StringComparer.Ordinal))))
        {
            return false;
        }

        if (parent.AllowedMethods is not null &&
            (child.AllowedMethods is null || child.AllowedMethods.Any(m =>
                !parent.AllowedMethods.Contains(m, StringComparer.Ordinal))))
        {
            return false;
        }

        if (parent.Purpose is not null && !string.Equals(parent.Purpose, child.Purpose, StringComparison.Ordinal))
        {
            return false;
        }

        if (parent.ArgumentDigest is not null && !string.Equals(parent.ArgumentDigest, child.ArgumentDigest, StringComparison.Ordinal))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// 在不扣减调用预算的前提下验证票据合法性并返回允许的工具清单 (供 tools/list 使用)
    /// </summary>
    /// <param name="signedToken">待验证签名票据令牌</param>
    /// <param name="callerAppId">调用软件标识</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="binding">SDK 执行时的身份与版本摘要</param>
    /// <param name="subdelegatedBinding">可选子委托票据的稳定应用版本绑定摘要</param>
    /// <returns>票据核验结果</returns>
    internal async Task<McpTicketValidationResult> InspectTicketAsync(
        string? signedToken,
        string callerAppId,
        CancellationToken ct = default, string binding = "", string? subdelegatedBinding = null)
    {
        var (ok, error, row, allowedTools, scope) = await LoadAndVerifyTicketAsync(signedToken, callerAppId, ct).ConfigureAwait(false);
        var bindingOk = row is not null && (row.Binding == binding ||
            (!string.IsNullOrEmpty(row.ParentTicketId) && subdelegatedBinding is not null && row.Binding == subdelegatedBinding));
        if (!ok || row is null || !bindingOk)
        {
            return new McpTicketValidationResult(false, error ?? "ticket_invalid", row?.TicketId, row?.BatchId, row?.AccountId ?? 0, row?.AppId);
        }

        return new McpTicketValidationResult(
            true,
            null,
            row.TicketId,
            row.BatchId,
            row.AccountId,
            row.AppId,
            Math.Max(0, row.MaxCalls - row.UsedCalls),
            allowedTools,
            scope);
    }

    /// <summary>
    /// 原子校验票据签名, 归属, 有效期, 吊销状态, 工具白名单与资源范围约束并扣减一次调用预算
    /// </summary>
    /// <param name="signedToken">待验证签名票据令牌</param>
    /// <param name="callerAppId">调用软件标识</param>
    /// <param name="toolName">目标工具名称</param>
    /// <param name="arguments">工具调用参数 JSON 对象</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="callerAccount">由 SDK 入口核实的账号, 仅内核内部调用可省略</param>
    /// <param name="binding">SDK 执行时的身份与版本摘要</param>
    /// <param name="subdelegatedBinding">可选子委托票据的稳定应用版本绑定摘要</param>
    /// <returns>核验与扣减结果 (任意异常或越权默认拒绝)</returns>
    internal async Task<McpTicketValidationResult> ValidateAndConsumeAsync(
        string? signedToken,
        string callerAppId,
        string toolName,
        JsonObject? arguments,
        CancellationToken ct = default, long? callerAccount = null, string binding = "", string? subdelegatedBinding = null)
    {
        if (string.IsNullOrWhiteSpace(toolName))
        {
            return new McpTicketValidationResult(false, "tool_not_allowed");
        }

        var (ok, error, row, allowedTools, scope) = await LoadAndVerifyTicketAsync(signedToken, callerAppId, ct).ConfigureAwait(false);
        if (!ok || row is null || allowedTools is null)
        {
            return new McpTicketValidationResult(false, error ?? "ticket_invalid", row?.TicketId, row?.BatchId, row?.AccountId ?? 0, row?.AppId);
        }

        var bindingOk = row.Binding == binding ||
            (!string.IsNullOrEmpty(row.ParentTicketId) && subdelegatedBinding is not null && row.Binding == subdelegatedBinding);
        if (callerAccount.HasValue && row.AccountId != callerAccount || !bindingOk)
        {
            return new McpTicketValidationResult(false, "ticket_invalid");
        }

        var toolPermitted = allowedTools.Contains(toolName, StringComparer.Ordinal);
        if (!toolPermitted)
        {
            return new McpTicketValidationResult(false, "tool_not_allowed", row.TicketId, row.BatchId, row.AccountId, row.AppId);
        }

        arguments ??= new JsonObject();
        if (McpToolCatalog.Find(toolName) is not { } tool || !tool.Accepts(arguments))
        {
            return new McpTicketValidationResult(false, "invalid_request", row.TicketId, row.BatchId, row.AccountId, row.AppId);
        }
        if (!tool.Reusable && (scope?.Purpose != toolName || scope.ArgumentDigest != McpArgumentDigest.Compute(arguments)) ||
            !IsWithinScope(toolName, arguments, scope))
        {
            return new McpTicketValidationResult(false, "ticket_scope_denied", row.TicketId, row.BatchId, row.AccountId, row.AppId);
        }

        var now = utcNowMs();
        var updated = await opsDb.ExecuteWriteAsync("""
            UPDATE mcp_capability_tickets
            SET used_calls = used_calls + 1
            WHERE ticket_id = $id AND revoked = 0 AND expires_at_ms > $now AND used_calls < max_calls;
            """, p =>
        {
            p.AddWithValue("$id", row.TicketId);
            p.AddWithValue("$now", now);
        }, ct).ConfigureAwait(false);

        if (updated != 1)
        {
            var latest = await LoadRowAsync(row.TicketId, ct).ConfigureAwait(false);
            var failCode = latest switch
            {
                null => "ticket_not_found",
                { Revoked: true } => "ticket_revoked",
                { ExpiresAtMs: var exp } when exp <= now => "ticket_expired",
                _ => "ticket_budget_exceeded",
            };
            return new McpTicketValidationResult(false, failCode, row.TicketId, row.BatchId, row.AccountId, row.AppId);
        }

        return new McpTicketValidationResult(
            true,
            null,
            row.TicketId,
            row.BatchId,
            row.AccountId,
            row.AppId,
            Math.Max(0, row.MaxCalls - (row.UsedCalls + 1)),
            allowedTools,
            scope);
    }

    /// <summary>
    /// 按任务批次即时吊销关联的全部能力票据
    /// </summary>
    /// <param name="batchId">任务批次标识</param>
    /// <param name="appId">可选限定归属软件标识</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="callerAccount">由 SDK 入口核实的账号, 仅内核内部调用可省略</param>
    /// <returns>本次新吊销的票据数量</returns>
    internal async Task<int> RevokeBatchAsync(string batchId, string? appId = null, CancellationToken ct = default, long? callerAccount = null)
    {
        if (string.IsNullOrWhiteSpace(batchId))
        {
            return 0;
        }

        if (string.IsNullOrWhiteSpace(appId))
        {
            return await opsDb.ExecuteWriteAsync(
                "UPDATE mcp_capability_tickets SET revoked = 1 WHERE batch_id = $batch AND revoked = 0;",
                p => p.AddWithValue("$batch", batchId.Trim()),
                ct).ConfigureAwait(false);
        }

        return await opsDb.ExecuteWriteAsync(
            "UPDATE mcp_capability_tickets SET revoked = 1 WHERE batch_id = $batch AND (app_id = $app OR issuer_app_id = $app) AND ($owner IS NULL OR account_id=$owner) AND revoked = 0;",
            p =>
            {
                p.AddWithValue("$batch", batchId.Trim());
                p.AddWithValue("$app", appId);
                p.AddWithValue("$owner", (object?)callerAccount ?? DBNull.Value);
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 即时吊销单张指定的能力票据及其派生的所有单层子委托票据
    /// </summary>
    /// <param name="ticketId">票据唯一标识</param>
    /// <param name="appId">可选限定归属或签发软件标识</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="callerAccount">由 SDK 入口核实的账号, 仅内核内部调用可省略</param>
    /// <returns>是否成功吊销</returns>
    internal async Task<bool> RevokeTicketAsync(string ticketId, string? appId = null, CancellationToken ct = default, long? callerAccount = null)
    {
        if (string.IsNullOrWhiteSpace(ticketId))
        {
            return false;
        }

        var affected = string.IsNullOrWhiteSpace(appId)
            ? await opsDb.ExecuteWriteAsync(
                "UPDATE mcp_capability_tickets SET revoked = 1 WHERE ticket_id = $id OR parent_ticket_id = $id;",
                p => p.AddWithValue("$id", ticketId.Trim()),
                ct).ConfigureAwait(false)
            : await opsDb.ExecuteWriteAsync(
                "UPDATE mcp_capability_tickets SET revoked = 1 WHERE (ticket_id = $id OR parent_ticket_id = $id) AND (app_id = $app OR issuer_app_id = $app) AND ($owner IS NULL OR account_id=$owner);",
                p =>
                {
                    p.AddWithValue("$id", ticketId.Trim());
                    p.AddWithValue("$app", appId);
                    p.AddWithValue("$owner", (object?)callerAccount ?? DBNull.Value);
                },
                ct).ConfigureAwait(false);
        return affected > 0;
    }

    /// <summary>
    /// 查询单张票据的实时脱敏状态快照
    /// </summary>
    /// <param name="ticketId">票据标识</param>
    /// <param name="appId">归属软件标识</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="callerAccount">由 SDK 入口核实的账号, 仅内核内部调用可省略</param>
    /// <returns>票据状态或空值</returns>
    internal async Task<MistyBerrySdkMcpTicketStatusResponse?> GetStatusAsync(string ticketId, string appId, CancellationToken ct = default, long? callerAccount = null)
    {
        var row = await LoadRowAsync(ticketId, ct).ConfigureAwait(false);
        if (row is null || !string.Equals(row.AppId, appId, StringComparison.Ordinal) ||
            callerAccount.HasValue && callerAccount != row.AccountId)
        {
            return null;
        }

        var tools = JsonSerializer.Deserialize(row.AllowedToolsJson, KernelJsonContext.Default.StringArray) ?? [];
        return new MistyBerrySdkMcpTicketStatusResponse(
            row.TicketId,
            row.BatchId,
            row.AppId,
            row.AccountId,
            tools,
            row.ScopeJson,
            row.MaxCalls,
            row.UsedCalls,
            row.ExpiresAtMs,
            row.Revoked,
            row.CreatedAtMs);
    }

    /// <summary>
    /// 校验令牌格式, 签名, 归属, 吊销与有效期并反序列化白名单与范围配置
    /// </summary>
    /// <param name="signedToken">签名票据令牌</param>
    /// <param name="callerAppId">调用软件标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>加载与基础校验结果元组</returns>
    private async Task<(bool Ok, string? Error, StoredTicketRow? Row, string[]? AllowedTools, McpTicketScopeConfig? Scope)> LoadAndVerifyTicketAsync(
        string? signedToken,
        string callerAppId,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(signedToken))
        {
            return (false, "ticket_missing", null, null, null);
        }

        var parts = signedToken.Trim().Split('.');
        if (parts.Length != 3 || !string.Equals(parts[0], "hmt2", StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(parts[1]) || string.IsNullOrWhiteSpace(parts[2]))
        {
            return (false, "ticket_invalid", null, null, null);
        }

        var row = await LoadRowAsync(parts[1], ct).ConfigureAwait(false);
        if (row is null)
        {
            return (false, "ticket_not_found", null, null, null);
        }

        byte[] providedSig;
        try
        {
            providedSig = Base64UrlCodec.Decode(parts[2]);
        }
        catch (FormatException)
        {
            return (false, "ticket_invalid_signature", row, null, null);
        }

        var expectedSig = ComputeSignature(row);
        if (providedSig.Length != expectedSig.Length || !CryptographicOperations.FixedTimeEquals(providedSig, expectedSig))
        {
            return (false, "ticket_invalid_signature", row, null, null);
        }

        if (!string.Equals(row.AppId, callerAppId, StringComparison.Ordinal))
        {
            return (false, "ticket_app_mismatch", row, null, null);
        }

        if (row.Revoked)
        {
            return (false, "ticket_revoked", row, null, null);
        }

        var now = utcNowMs();
        if (row.ExpiresAtMs <= now)
        {
            return (false, "ticket_expired", row, null, null);
        }

        if (!string.IsNullOrEmpty(row.ParentTicketId))
        {
            var parentRow = await LoadRowAsync(row.ParentTicketId, ct).ConfigureAwait(false);
            if (parentRow is null || parentRow.Revoked)
            {
                return (false, "ticket_revoked", row, null, null);
            }

            if (parentRow.ExpiresAtMs <= now)
            {
                return (false, "ticket_expired", row, null, null);
            }
        }

        string[]? allowedTools;
        McpTicketScopeConfig? scope;
        try
        {
            allowedTools = JsonSerializer.Deserialize(row.AllowedToolsJson, KernelJsonContext.Default.StringArray);
            scope = ParseScopeOrThrow(row.ScopeJson);
        }
        catch (JsonException)
        {
            return (false, "ticket_corrupted", row, null, null);
        }

        if (allowedTools is not { Length: > 0 })
        {
            return (false, "tool_not_allowed", row, null, null);
        }

        return (true, null, row, allowedTools, scope);
    }

    /// <summary>
    /// 按票据标识从 SQLite 读取持久化票据记录
    /// </summary>
    /// <param name="ticketId">票据标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>票据行或空值</returns>
    private Task<StoredTicketRow?> LoadRowAsync(string ticketId, CancellationToken ct) =>
        opsDb.QuerySingleOrDefaultAsync("""
            SELECT ticket_id, batch_id, account_id, app_id, allowed_tools_json, scope_json,
                   max_calls, used_calls, expires_at_ms, revoked, created_at_ms, identity_binding,
                   parent_ticket_id, issuer_app_id
            FROM mcp_capability_tickets
            WHERE ticket_id = $id;
            """, r => new StoredTicketRow(
                r.GetString(0),
                r.GetString(1),
                r.GetInt64(2),
                r.GetString(3),
                r.GetString(4),
                r.GetString(5),
                r.GetInt32(6),
                r.GetInt32(7),
                r.GetInt64(8),
                r.GetBoolean(9),
                r.GetInt64(10),
                r.GetString(11),
                r.GetNullableString(12),
                r.GetNullableString(13)),
            p => p.AddWithValue("$id", ticketId),
            ct);

    /// <summary>
    /// 解析并校验范围约束 JSON 文本
    /// </summary>
    /// <param name="scopeJson">范围 JSON 字符串</param>
    /// <returns>强类型范围约束对象</returns>
    internal static McpTicketScopeConfig ParseScopeOrThrow(string scopeJson)
    {
        if (scopeJson.Length > 8192)
        {
            throw new JsonException("Scope too large");
        }
        using var doc = JsonDocument.Parse(scopeJson, new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 4 });
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("ScopeJson must be a JSON object");
        }

        var scope = doc.RootElement.Deserialize(KernelJsonContext.Default.McpTicketScopeConfig)
            ?? throw new JsonException("Invalid scope");
        if (scope.AllowedTopics?.Any(string.IsNullOrWhiteSpace) == true ||
            scope.AllowedPaths?.Any(string.IsNullOrWhiteSpace) == true ||
            scope.AllowedHosts?.Any(string.IsNullOrWhiteSpace) == true ||
            scope.AllowedSecrets?.Any(string.IsNullOrWhiteSpace) == true ||
            scope.AllowedMethods?.Any(string.IsNullOrWhiteSpace) == true)
        {
            throw new JsonException("Empty scope entry");
        }

        return scope;
    }

    /// <summary>
    /// 核对目标工具调用参数是否满足票据声明的资源范围约束
    /// </summary>
    /// <param name="toolName">目标工具名</param>
    /// <param name="arguments">工具调用参数对象</param>
    /// <param name="scope">票据范围约束</param>
    /// <returns>在允许范围内返回 true, 否则默认拒绝</returns>
    internal static bool IsWithinScope(string toolName, JsonObject? arguments, McpTicketScopeConfig? scope)
    {
        if (scope is null)
        {
            return true;
        }

        if (toolName is "events.publish" or "events.poll" && scope.AllowedTopics is not null)
        {
            var topic = arguments?["topic"]?.GetValue<string>()?.Trim();
            if (string.IsNullOrWhiteSpace(topic))
            {
                return false;
            }

            if (!scope.AllowedTopics.Any(pattern => KernelEventBus.MatchesTopic(pattern, topic)))
            {
                return false;
            }
        }

        if (toolName is "workspace.list" or "workspace.read" && scope.AllowedPaths is not null)
        {
            var relPath = (arguments?["path"]?.GetValue<string>() ?? string.Empty).Replace('\\', '/').TrimStart('/');
            var parts = relPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Any(part => part is "." or ".."))
            {
                return false;
            }

            var normalized = string.Join('/', parts);
            var matched = scope.AllowedPaths.Any(allowed =>
            {
                var prefix = allowed.Replace('\\', '/').Trim('/');
                if (prefix.Length == 0 || prefix == "*")
                {
                    return true;
                }

                return string.Equals(normalized, prefix, StringComparison.Ordinal)
                    || normalized.StartsWith(prefix + "/", StringComparison.Ordinal);
            });
            if (!matched)
            {
                return false;
            }
        }

        if (toolName == "secrets.proxy")
        {
            if (arguments?["method"]?.GetValue<string>() is not { } method ||
                scope.AllowedMethods?.Contains(method, StringComparer.Ordinal) != true ||
                (method is not ("GET" or "HEAD")) != arguments.ContainsKey("operationId") ||
                arguments["url"] is not JsonValue url || !url.TryGetValue<string>(out var urlText) ||
                !Uri.TryCreate(urlText, UriKind.Absolute, out var uri) ||
                uri.Scheme is not ("http" or "https") || uri.UserInfo.Length != 0 ||
                (scope.AllowedHosts is not null &&
                 !scope.AllowedHosts.Any(host => string.Equals(host.Trim(), uri.Host, StringComparison.OrdinalIgnoreCase))))
            {
                return false;
            }

            if (scope.AllowedSecrets is { } allowed)
            {
                if (!SentinelSecretProxy.AreReferencesAllowed(urlText, allowed) ||
                    !SentinelSecretProxy.AreReferencesAllowed(arguments["body"]?.ToString(), allowed) ||
                    !SentinelSecretProxy.AreReferencesAllowed(arguments["contentType"]?.ToString(), allowed))
                {
                    return false;
                }

                if (arguments["headers"] is JsonObject headers &&
                    headers.Any(header => !SentinelSecretProxy.AreReferencesAllowed(header.Value?.ToString(), allowed)))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// 签名包括不可变的应用身份, 资源范围和额度, 不包含可变的消费次数
    /// </summary>
    /// <param name="row">已持久化票据的绑定字段</param>
    /// <returns>票据认证标签</returns>
    private byte[] ComputeSignature(StoredTicketRow row)
    {
        var payload = string.IsNullOrEmpty(row.ParentTicketId)
            ? new JsonArray("hmt2", row.TicketId, row.BatchId, row.AppId, row.AccountId, row.ExpiresAtMs,
                row.AllowedToolsJson, row.ScopeJson, row.MaxCalls, row.Binding)
            : new JsonArray("hmt2", row.TicketId, row.BatchId, row.AppId, row.AccountId, row.ExpiresAtMs,
                row.AllowedToolsJson, row.ScopeJson, row.MaxCalls, row.Binding, row.ParentTicketId, row.IssuerAppId ?? string.Empty);
        return HMACSHA256.HashData(signingKey, Encoding.UTF8.GetBytes(payload.ToJsonString()));
    }
}

/// <summary>
/// 表示不透明出站密钥代理失败且错误信息已完成脱敏处理的异常
/// </summary>
/// <param name="statusCode">HTTP 状态码</param>
/// <param name="errorCode">稳定错误码</param>
/// <param name="redactedMessage">已脱敏的错误消息</param>
internal sealed class SentinelProxyException(int statusCode, string errorCode, string redactedMessage)
    : Exception(redactedMessage)
{
    /// <summary>
    /// 获取建议返回的 HTTP 状态码
    /// </summary>
    internal int StatusCode { get; } = statusCode;

    /// <summary>
    /// 获取稳定机器错误码
    /// </summary>
    internal string ErrorCode { get; } = errorCode;
}

/// <summary>
/// 实现不透明出站密钥代理 (服务端注入 vault 引用并对响应体与异常执行强制脱敏)
/// </summary>
/// <param name="secretVault">密钥保管服务</param>
/// <param name="externalHttp">外部 HTTP 客户端</param>
/// <param name="hostResolver">可选 DNS 解析委托 (生产默认调用系统 DNS)</param>
internal sealed partial class SentinelSecretProxy(
    SecretVaultService secretVault,
    HttpClient externalHttp,
    Func<string, CancellationToken, Task<System.Net.IPAddress[]>>? hostResolver = null)
{
    /// <summary>
    /// 出站目标主机 DNS 解析函数
    /// </summary>
    private readonly Func<string, CancellationToken, Task<System.Net.IPAddress[]>> resolveHostAsync =
        hostResolver ?? System.Net.Dns.GetHostAddressesAsync;
    /// <summary>
    /// 密钥脱敏固定替换掩码
    /// </summary>
    internal const string RedactionMask = "••••";

    /// <summary>
    /// 上游响应体读取字节上限 (2 MB)
    /// </summary>
    private const int MaxResponseBytes = 2 * 1024 * 1024;

    /// <summary>
    /// 匹配请求头或正文中的 vault:record: 与 vault:kv: 密钥引用占位符
    /// </summary>
    /// <returns>源生成的密钥引用正则表达式</returns>
    [GeneratedRegex(@"(?:\{\{\s*)?(vault:(?:record|kv):[A-Za-z0-9_-]+)(?:\s*\}\})?", RegexOptions.CultureInvariant)]
    private static partial Regex VaultReferencePattern();

    /// <summary>
    /// 在扣减票据预算前按代理实际使用的匹配规则检查每个密钥引用
    /// </summary>
    /// <param name="text">可能包含引用的原始文本</param>
    /// <param name="allowed">票据允许的密钥列表</param>
    /// <returns>所有引用均在授权范围内时返回 true</returns>
    internal static bool AreReferencesAllowed(string? text, IReadOnlyList<string> allowed) =>
        string.IsNullOrEmpty(text) || VaultReferencePattern().Matches(text)
            .All(match => IsSecretAllowedByScope(match.Groups[1].Value, allowed));

    /// <summary>
    /// 解析出站请求中的密钥引用, 发起代理调用并彻底脱敏响应内容与错误消息
    /// </summary>
    /// <param name="callerAppId">调用软件标识</param>
    /// <param name="request">代理请求参数</param>
    /// <param name="scope">可选票据范围约束</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="beforeSend">解析目标和密钥后, 发出请求前复核调用权限</param>
    /// <returns>脱敏后的代理响应</returns>
    internal async Task<MistyBerrySdkSecretProxyResponse> ExecuteAsync(
        string callerAppId,
        MistyBerrySdkSecretProxyRequest request,
        McpTicketScopeConfig? scope = null,
        CancellationToken ct = default, Func<CancellationToken, Task>? beforeSend = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(callerAppId);
        ArgumentNullException.ThrowIfNull(request);

        var method = request.Method?.Trim().ToUpperInvariant() ?? string.Empty;
        if (method is not ("GET" or "POST" or "PUT" or "PATCH" or "DELETE" or "HEAD"))
        {
            throw new ArgumentException("Unsupported HTTP method", nameof(request));
        }

        if (!Uri.TryCreate(request.Url?.Trim(), UriKind.Absolute, out var targetUri) ||
            targetUri.Scheme is not ("http" or "https") || targetUri.UserInfo.Length != 0)
        {
            throw new ArgumentException("Target URL must be an absolute HTTP or HTTPS URI", nameof(request));
        }

        if (scope?.AllowedHosts is not null &&
            !scope.AllowedHosts.Any(host => string.Equals(host.Trim(), targetUri.Host, StringComparison.OrdinalIgnoreCase)))
        {
            throw new SentinelProxyException(403, "ticket_scope_denied", "Target host is not permitted by ticket scope");
        }

        var resolvedSecrets = new List<string>();
        var secretRefCount = 0;
        var bindings = new Dictionary<string, string>(StringComparer.Ordinal);

        // 解析已授权的引用并按目标位置编码密钥值
        async Task<string> ResolvePlaceholdersAsync(string rawText, bool encodeUrl = false)
        {
            var matches = VaultReferencePattern().Matches(rawText);
            if (matches.Count == 0)
            {
                return rawText;
            }

            var sb = new StringBuilder(rawText.Length);
            var lastIndex = 0;
            foreach (Match match in matches)
            {
                sb.Append(rawText, lastIndex, match.Index - lastIndex);
                var vaultRef = match.Groups[1].Value;
                if (scope?.AllowedSecrets is not null && !IsSecretAllowedByScope(vaultRef, scope.AllowedSecrets))
                {
                    throw new SentinelProxyException(403, "secret_access_denied", "Secret reference is outside ticket scope");
                }

                var plaintext = await secretVault.TryResolveReferenceAsync(vaultRef, callerAppId, ct).ConfigureAwait(false);
                if (string.IsNullOrEmpty(plaintext))
                {
                    throw new SentinelProxyException(403, "secret_access_denied", "Secret reference could not be resolved for caller");
                }

                if (bindings.TryGetValue(vaultRef, out var prior) && prior != plaintext)
                {
                    throw new SentinelProxyException(403, "secret_access_denied", "Secret changed");
                }
                bindings[vaultRef] = plaintext;
                secretRefCount++;
                RegisterRedactionVariants(resolvedSecrets, plaintext);
                sb.Append(encodeUrl ? Uri.EscapeDataString(plaintext) : plaintext);
                lastIndex = match.Index + match.Length;
            }

            sb.Append(rawText, lastIndex, rawText.Length - lastIndex);
            return sb.ToString();
        }

        var resolvedUrl = await ResolvePlaceholdersAsync(request.Url.Trim(), encodeUrl: true).ConfigureAwait(false);
        if (!Uri.TryCreate(resolvedUrl, UriKind.Absolute, out var finalUri) ||
            finalUri.Scheme != targetUri.Scheme || finalUri.Port != targetUri.Port ||
            !string.Equals(finalUri.Host, targetUri.Host, StringComparison.OrdinalIgnoreCase) || finalUri.UserInfo.Length != 0)
        {
            throw new SentinelProxyException(400, "invalid_request", RedactText("Resolved target URL is invalid", resolvedSecrets));
        }

        foreach (var pair in Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(finalUri.Query))
        {
            if (pair.Key.ToLowerInvariant() is "key" or "api_key" or "apikey" or "api-key" or "token" or
                "access_token" or "secret" or "client_secret" or "password" or "signature" or "sig")
            {
                foreach (var value in pair.Value)
                {
                    if (!string.IsNullOrEmpty(value))
                    {
                        RegisterRedactionVariants(resolvedSecrets, value);
                    }
                }
            }
        }

        using var httpReq = new HttpRequestMessage(new HttpMethod(method), finalUri);
        if (request.Body is not null)
        {
            var resolvedBody = await ResolvePlaceholdersAsync(request.Body).ConfigureAwait(false);
            httpReq.Content = new StringContent(resolvedBody, Encoding.UTF8, "application/json");
            if (!string.IsNullOrWhiteSpace(request.ContentType))
            {
                if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var mediaType))
                {
                    throw new ArgumentException("Invalid content type", nameof(request));
                }

                httpReq.Content.Headers.ContentType = mediaType;
            }
        }

        if (request.Headers is not null)
        {
            foreach (var header in request.Headers)
            {
                if (string.IsNullOrWhiteSpace(header.Key))
                {
                    continue;
                }

                var key = header.Key.Trim();
                if (key.Equals("Host", StringComparison.OrdinalIgnoreCase) ||
                    key.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase) ||
                    key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var resolvedVal = await ResolvePlaceholdersAsync(header.Value ?? string.Empty).ConfigureAwait(false);
                if (resolvedVal.IndexOfAny(['\r', '\n', '\0']) >= 0)
                {
                    throw new ArgumentException("Invalid header value", nameof(request));
                }

                if (key.StartsWith("Content-", StringComparison.OrdinalIgnoreCase) ||
                    !httpReq.Headers.TryAddWithoutValidation(key, resolvedVal))
                {
                    httpReq.Content ??= new ByteArrayContent([]);
                    httpReq.Content.Headers.Remove(key);
                    if (!httpReq.Content.Headers.TryAddWithoutValidation(key, resolvedVal))
                    {
                        throw new ArgumentException("Invalid content header", nameof(request));
                    }
                }
            }
        }

        var timeoutSeconds = Math.Clamp(request.TimeoutSeconds ?? 30, 1, 60);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

        // 拒绝云元数据与链路本地/未指定地址, 防止 SSRF 探测宿主机凭据
        if (System.Net.IPAddress.TryParse(finalUri.Host.Trim('[', ']'), out var directIp))
        {
            if (IsDisallowedProxyAddress(directIp))
            {
                throw new SentinelProxyException(403, "secret_proxy_destination_denied", "Destination IP is denied by egress policy");
            }
        }
        else
        {
            try
            {
                var resolved = await resolveHostAsync(finalUri.Host, timeoutCts.Token).ConfigureAwait(false);
                if (resolved.Length == 0 || resolved.Any(IsDisallowedProxyAddress))
                {
                    throw new SentinelProxyException(403, "secret_proxy_destination_denied", "Resolved destination IP is denied by egress policy");
                }
            }
            catch (SentinelProxyException)
            {
                throw;
            }
            catch (Exception)
            {
                throw new SentinelProxyException(502, "secret_proxy_upstream_failed", "Destination resolution failed " + RedactionMask);
            }
        }

        foreach (var pair in bindings)
        {
            if (await secretVault.TryResolveReferenceAsync(pair.Key, callerAppId, timeoutCts.Token) != pair.Value)
            {
                throw new SentinelProxyException(403, "secret_access_denied", "Secret changed");
            }
        }
        if (beforeSend != null)
        {
            await beforeSend(timeoutCts.Token);
        }

        try
        {
            using var response = await externalHttp.SendAsync(httpReq, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token).ConfigureAwait(false);
            var rawBody = await ReadBoundedTextAsync(response.Content, MaxResponseBytes, timeoutCts.Token).ConfigureAwait(false);
            var redactedBody = RedactText(rawBody, resolvedSecrets);

            var redactedHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var h in response.Headers.Concat(response.Content.Headers))
            {
                var joined = string.Join(", ", h.Value);
                redactedHeaders[RedactText(h.Key, resolvedSecrets)] = RedactText(joined, resolvedSecrets);
            }

            return new MistyBerrySdkSecretProxyResponse(
                (int)response.StatusCode,
                redactedHeaders,
                redactedBody,
                response.Content.Headers.ContentType?.MediaType is { } type ? RedactText(type, resolvedSecrets) : null,
                secretRefCount);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw new OperationCanceledException(ct);
        }
        catch (SentinelProxyException)
        {
            throw;
        }
        catch (Exception)
        {
            // 上游异常及内部异常可能含有完整请求地址或部分密钥, 不传递异常链
            throw new SentinelProxyException(502, "secret_proxy_upstream_failed", "Upstream request failed " + RedactionMask);
        }
    }

    /// <summary>
    /// 判断目标 IP 是否属于云元数据, 链路本地, 未指定或多播禁止出站地址
    /// </summary>
    /// <param name="address">待校验 IP 地址</param>
    /// <returns>命中禁连范围时返回 true</returns>
    private static bool IsDisallowedProxyAddress(System.Net.IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (System.Net.IPAddress.Any.Equals(address) || System.Net.IPAddress.IPv6Any.Equals(address))
        {
            return true;
        }

        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();
            // 禁止 0.0.0.0/8, 169.254.0.0/16 (链路本地/云元数据) 与 224.0.0.0/4 (多播)
            if (bytes[0] == 0 || (bytes[0] == 169 && bytes[1] == 254) || bytes[0] >= 224)
            {
                return true;
            }
        }
        else if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            if (address.IsIPv6LinkLocal || address.IsIPv6Multicast || address.IsIPv6SiteLocal)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 将输入文本中出现的全部密钥明文及常见编码变形替换为固定脱敏掩码
    /// </summary>
    /// <param name="input">待脱敏原始文本</param>
    /// <param name="secretValues">已解析的密钥明文及其变形集合</param>
    /// <returns>脱敏后的安全文本</returns>
    internal static string RedactText(string? input, IReadOnlyList<string> secretValues)
    {
        if (string.IsNullOrEmpty(input) || secretValues.Count == 0)
        {
            return input ?? string.Empty;
        }

        var output = input;
        foreach (var secret in secretValues
            .Where(s => !string.IsNullOrEmpty(s))
            .Distinct(StringComparer.Ordinal)
            .OrderByDescending(s => s.Length))
        {
            output = output.Replace(secret, RedactionMask, StringComparison.Ordinal);
        }

        return output;
    }

    /// <summary>
    /// 收集密钥明文及其 URL 编码与 Base64 变形以确保无旁路泄露
    /// </summary>
    /// <param name="target">脱敏目标集合</param>
    /// <param name="plaintext">原始密钥明文</param>
    private static void RegisterRedactionVariants(List<string> target, string plaintext)
    {
        target.Add(plaintext);
        target.Add(Uri.EscapeDataString(plaintext));
        target.Add(System.Net.WebUtility.UrlEncode(plaintext));
        target.Add(Convert.ToBase64String(Encoding.UTF8.GetBytes(plaintext)));
        target.Add(Base64UrlCodec.Encode(Encoding.UTF8.GetBytes(plaintext)));
        target.Add(JsonEncodedText.Encode(plaintext).ToString());
    }

    /// <summary>
    /// 校验密钥引用是否在票据允许的密钥白名单内
    /// </summary>
    /// <param name="vaultRef">规范化密钥引用文本</param>
    /// <param name="allowedSecrets">允许列表</param>
    /// <returns>在允许范围内返回 true</returns>
    private static bool IsSecretAllowedByScope(string vaultRef, IReadOnlyList<string> allowedSecrets)
    {
        string? secretKey = null;
        if (vaultRef.StartsWith("vault:record:", StringComparison.Ordinal))
        {
            try
            {
                secretKey = Encoding.UTF8.GetString(Base64UrlCodec.Decode(vaultRef["vault:record:".Length..]));
            }
            catch (FormatException)
            {
                return false;
            }
        }
        else if (vaultRef.StartsWith("vault:kv:", StringComparison.Ordinal))
        {
            try
            {
                var json = Encoding.UTF8.GetString(Base64UrlCodec.Decode(vaultRef["vault:kv:".Length..]));
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty("path", out var pathProp) &&
                    pathProp.ValueKind == JsonValueKind.String)
                {
                    secretKey = pathProp.GetString();
                }
            }
            catch (Exception ex) when (ex is FormatException or JsonException)
            {
                return false;
            }
        }

        if (string.IsNullOrWhiteSpace(secretKey))
        {
            return false;
        }

        return allowedSecrets.Any(pattern =>
            pattern == "*" ||
            string.Equals(pattern, vaultRef, StringComparison.Ordinal) ||
            string.Equals(pattern, secretKey, StringComparison.Ordinal) ||
            (pattern.EndsWith('*') && secretKey.StartsWith(pattern[..^1], StringComparison.Ordinal)));
    }

    /// <summary>
    /// 以字节上限安全读取上游响应正文文本
    /// </summary>
    /// <param name="content">HTTP 响应内容</param>
    /// <param name="maxBytes">最大读取字节数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>解码后的响应文本</returns>
    private static async Task<string> ReadBoundedTextAsync(HttpContent content, int maxBytes, CancellationToken ct)
    {
        await using var stream = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buffer = new byte[16384];
        var remaining = maxBytes;
        while (true)
        {
            var toRead = Math.Min(buffer.Length, remaining + 1);
            var read = await stream.ReadAsync(buffer.AsMemory(0, toRead), ct).ConfigureAwait(false);
            if (read <= 0)
            {
                break;
            }

            if (read > remaining)
            {
                // 超出响应上限时直接拒绝, 严禁截断导致密钥半段绕过精确脱敏
                throw new SentinelProxyException(502, "secret_proxy_response_too_large", "Upstream response exceeds maximum size " + RedactionMask);
            }

            ms.Write(buffer, 0, read);
            remaining -= read;
        }

        return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }
}

/// <summary>
/// 提供零反射静态多工具分发与强制票据鉴权审计的 MCP JSON-RPC 2.0 网关
/// </summary>
/// <param name="ticketManager">任务级能力票据管理器</param>
/// <param name="eventBus">持久化内核事件总线</param>
/// <param name="secretProxy">不透明出站密钥代理</param>
/// <param name="opsDb">运维数据库</param>
/// <param name="auditStore">滚动审计库</param>
internal sealed class McpStaticGateway(
    McpTicketManager ticketManager,
    KernelEventBus eventBus,
    SentinelSecretProxy secretProxy,
    SqliteDatabase opsDb,
    RollingAuditStore auditStore)
{
    /// <summary>
    /// 处理单次 MCP JSON-RPC 2.0 协议请求并执行票据验证与全量审计记账
    /// </summary>
    /// <param name="request">JSON-RPC 2.0 请求对象</param>
    /// <param name="headerTicket">请求头中携带的能力票据</param>
    /// <param name="callerAppId">调用软件标识</param>
    /// <param name="pulseProvider">宿主机脉冲采样委托</param>
    /// <param name="workspaceDirectory">受控工作区根目录</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="dispatch">SDK 入口提供的实时授权与受限分发委托</param>
    /// <param name="callerAccount">由 SDK 入口核实的账号, 仅内核内部调用可省略</param>
    /// <returns>JSON-RPC 2.0 响应对象</returns>
    internal async Task<MistyBerrySdkMcpRpcResponse> HandleRpcAsync(
        MistyBerrySdkMcpRpcRequest request,
        string? headerTicket,
        string callerAppId,
        Func<CancellationToken, Task<MistyBerrySdkHostPulseResponse>> pulseProvider,
        string workspaceDirectory,
        CancellationToken ct = default,
        McpDispatch? dispatch = null, long? callerAccount = null)
    {
        var id = string.IsNullOrEmpty(request.Id) ? "0" : request.Id;
        if (!string.Equals(request.Jsonrpc, "2.0", StringComparison.Ordinal))
        {
            return new MistyBerrySdkMcpRpcResponse("2.0", id, Error: new MistyBerrySdkMcpRpcError(-32600, "Invalid JSON-RPC version", "invalid_request"));
        }

        var parameterTicket = request.Params?["ticket"];
        if (parameterTicket != null && (!string.IsNullOrWhiteSpace(headerTicket) || parameterTicket.GetValueKind() != JsonValueKind.String))
        {
            return new MistyBerrySdkMcpRpcResponse("2.0", id, Error: new MistyBerrySdkMcpRpcError(-32600, "Invalid ticket source", "invalid_request"));
        }
        var ticketToken = !string.IsNullOrWhiteSpace(headerTicket) ? headerTicket.Trim() : parameterTicket?.GetValue<string>()?.Trim();

        switch (request.Method)
        {
            case "initialize":
            {
                var initNode = new JsonObject
                {
                    ["protocolVersion"] = "2024-11-05",
                    ["serverInfo"] = new JsonObject
                    {
                        ["name"] = "mistyberry-kernel-mcp",
                        ["version"] = KernelApplication.KernelVersion,
                    },
                    ["capabilities"] = new JsonObject
                    {
                        ["tools"] = new JsonObject(),
                    },
                };
                return new MistyBerrySdkMcpRpcResponse("2.0", id, Result: initNode);
            }
            case "tools/list":
            {
                var inspection = await ticketManager.InspectTicketAsync(ticketToken, callerAppId, ct, dispatch?.Binding ?? "", dispatch?.SubdelegatedBinding).ConfigureAwait(false);
                if (!inspection.Allowed || inspection.RemainingCalls == 0 || inspection.AllowedTools is null || callerAccount.HasValue && inspection.AccountId != callerAccount)
                {
                    await auditStore.RecordAsync(
                        "mcp",
                        "tools.list",
                        $"app:{callerAppId}",
                        (callerAccount ?? inspection.AccountId) > 0 ? callerAccount ?? inspection.AccountId : null,
                        inspection.TicketId ?? "unknown",
                        "denied",
                        inspection.ErrorCode ?? "ticket_invalid",
                        "unix",
                        ct: ct).ConfigureAwait(false);
                    return new MistyBerrySdkMcpRpcResponse(
                        "2.0",
                        id,
                        Error: new MistyBerrySdkMcpRpcError(-32001, "MCP ticket rejected", inspection.ErrorCode ?? "ticket_invalid"));
                }

                var visible = new List<MistyBerrySdkMcpToolDescriptor>();
                foreach (var tool in McpToolCatalog.Entries)
                {
                    if (inspection.AllowedTools.Contains(tool.Name, StringComparer.Ordinal) &&
                        (dispatch is null || await dispatch.Authorize(tool, inspection.Scope, ct)))
                    {
                        visible.Add(tool.Describe());
                    }
                }
                var listResult = new MistyBerrySdkMcpToolsListResult(visible);
                var node = JsonSerializer.SerializeToNode(listResult, KernelJsonContext.Default.MistyBerrySdkMcpToolsListResult);
                return new MistyBerrySdkMcpRpcResponse("2.0", id, Result: node);
            }
            case "tools/call":
            {
                var toolName = request.Params?["name"] is JsonValue requested && requested.TryGetValue<string>(out var name) ? name : "";
                var tool = McpToolCatalog.Find(toolName);
                var arguments = request.Params?["arguments"] as JsonObject;
                var malformed = request.Params is null ||
                    request.Params.Any(pair => pair.Key is not ("name" or "arguments" or "ticket")) ||
                    request.Params.ContainsKey("arguments") && arguments is null;
                arguments ??= new JsonObject();
                var validation = malformed || tool == null
                    ? new McpTicketValidationResult(false, malformed ? "invalid_request" : "tool_not_allowed")
                    : await ticketManager.ValidateAndConsumeAsync(ticketToken, callerAppId, toolName, arguments,
                        ct, callerAccount, dispatch?.Binding ?? "", dispatch?.SubdelegatedBinding);
                var account = callerAccount ?? validation.AccountId;
                var action = "tool." + (tool?.Name ?? "unknown");
                var ticket = validation.TicketId ?? "unknown";
                if (!validation.Allowed || tool == null || validation.Scope is null)
                {
                    await auditStore.RecordAsync("mcp", action, $"app:{callerAppId}", account > 0 ? account : null,
                        ticket, "denied", validation.ErrorCode ?? "ticket_denied", "unix");
                    return new MistyBerrySdkMcpRpcResponse("2.0", id,
                        Error: new MistyBerrySdkMcpRpcError(-32001, "MCP tool call denied", validation.ErrorCode ?? "ticket_denied"));
                }

                var call = new McpToolCall(toolName, account, ticket, validation.BatchId!, arguments, validation.Scope);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                deadline.CancelAfter(TimeSpan.FromSeconds(30));
                var token = deadline.Token;
                var correlation = $"batch={call.BatchId};remaining={validation.RemainingCalls}";
                if (arguments["operationId"] is JsonValue operation)
                {
                    correlation += $";operation={operation}";
                }
                try
                {
                    await ConfirmAsync(dispatch, tool, call.Scope, ticketToken, callerAppId, token);
                    await auditStore.RecordAsync("mcp", action, $"app:{callerAppId}", account > 0 ? account : null,
                        ticket, "started", correlation, "unix", ct: token);
                    var textResult = await ExecuteStaticToolAsync(call, callerAppId, dispatch, pulseProvider,
                        workspaceDirectory, confirmation => ConfirmAsync(dispatch, tool, call.Scope, ticketToken, callerAppId, confirmation), token);
                    if (Encoding.UTF8.GetByteCount(textResult) > 262144)
                    {
                        throw new InvalidDataException();
                    }
                    await ConfirmAsync(dispatch, tool, call.Scope, ticketToken, callerAppId, token);
                    await auditStore.RecordAsync("mcp", action, $"app:{callerAppId}", account > 0 ? account : null,
                        ticket, "success", correlation, "unix");
                    var callResult = new MistyBerrySdkMcpToolCallResult([new MistyBerrySdkMcpToolContent("text", textResult)], IsError: false);
                    var node = JsonSerializer.SerializeToNode(callResult, KernelJsonContext.Default.MistyBerrySdkMcpToolCallResult);
                    return new MistyBerrySdkMcpRpcResponse("2.0", id, Result: node);
                }
                catch (Exception ex)
                {
                    var errCode = ex switch
                    {
                        _ when ct.IsCancellationRequested => "cancelled",
                        OperationCanceledException or TimeoutException => "timeout",
                        SentinelProxyException spe => spe.ErrorCode,
                        UnauthorizedAccessException => "access_denied",
                        FileNotFoundException or DirectoryNotFoundException or KeyNotFoundException => "not_found",
                        ArgumentException or JsonException => "invalid_request",
                        InvalidDataException => "invalid_response",
                        HttpRequestException or IOException => "unavailable",
                        _ => "tool_execution_failed",
                    };
                    await auditStore.RecordAsync("mcp", action, $"app:{callerAppId}", account > 0 ? account : null,
                        ticket, errCode == "access_denied" ? "denied" : "failed", $"{correlation};reason={errCode}", "unix");
                    ct.ThrowIfCancellationRequested();
                    var errResult = new MistyBerrySdkMcpToolCallResult([new MistyBerrySdkMcpToolContent("text", errCode)], IsError: true);
                    var node = JsonSerializer.SerializeToNode(errResult, KernelJsonContext.Default.MistyBerrySdkMcpToolCallResult);
                    return new MistyBerrySdkMcpRpcResponse("2.0", id, Result: node);
                }
            }
            default:
                return new MistyBerrySdkMcpRpcResponse("2.0", id, Error: new MistyBerrySdkMcpRpcError(-32601, "Method not found", "method_not_found"));
        }
    }

    /// <summary>
    /// 执行与交付分别复核当前应用, 账号与原票据, 已消费的单次票仍须未撤销且未过期
    /// </summary>
    /// <param name="dispatch">SDK 的即时授权检查</param>
    /// <param name="tool">目录内的工具</param>
    /// <param name="scope">经过签名核对的工具范围</param>
    /// <param name="signedToken">当前任务提交的原始签名票</param>
    /// <param name="app">已认证调用方</param>
    /// <param name="ct">本次调用截止信号</param>
    /// <returns>核验完成任务, 失权时抛出拒绝访问异常</returns>
    private async Task ConfirmAsync(McpDispatch? dispatch, McpTool tool, McpTicketScopeConfig scope, string? signedToken, string app, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (dispatch != null && !await dispatch.Authorize(tool, scope, ct) ||
            !(await ticketManager.InspectTicketAsync(signedToken, app, ct, dispatch?.Binding ?? "", dispatch?.SubdelegatedBinding)).Allowed)
        {
            throw new UnauthorizedAccessException();
        }
    }

    /// <summary>
    /// 执行受票据和当前能力限定的静态工具, 跨包请求只能由 SDK 入口分发
    /// </summary>
    /// <param name="call">已绑定的工具调用</param>
    /// <param name="callerAppId">已认证的应用</param>
    /// <param name="dispatch">当前 SDK 请求的受限处理器</param>
    /// <param name="pulseProvider">实时宿主脉冲采样</param>
    /// <param name="workspaceDirectory">受控工作区根</param>
    /// <param name="beforeSend">出站前的即时授权核验</param>
    /// <param name="ct">本次调用截止信号</param>
    /// <returns>受限工具的 JSON 结果</returns>
    private async Task<string> ExecuteStaticToolAsync(McpToolCall call, string callerAppId, McpDispatch? dispatch,
        Func<CancellationToken, Task<MistyBerrySdkHostPulseResponse>> pulseProvider, string workspaceDirectory,
        Func<CancellationToken, Task> beforeSend, CancellationToken ct)
    {
        var toolName = call.Name;
        var arguments = call.Arguments;
        var accountId = call.Account;
        switch (toolName)
        {
            case "host.pulse":
            {
                var pulse = await pulseProvider(ct).ConfigureAwait(false);
                return JsonSerializer.Serialize(pulse, KernelJsonContext.Default.MistyBerrySdkHostPulseResponse);
            }
            case "events.publish":
            {
                var topic = arguments?["topic"]?.GetValue<string>() ?? throw new ArgumentException("Missing topic");
                var payloadJson = arguments?["payloadJson"]?.GetValue<string>() ?? "{}";
                using var doc = JsonDocument.Parse(payloadJson);
                var eventId = await eventBus.PublishAsync(
                    callerAppId,
                    new MistyBerrySdkEventPublishRequest(topic, payloadJson),
                    accountId,
                    isKernelInternal: false,
                    ct, call.Arguments["operationId"]!.GetValue<string>(), call.Scope.ArgumentDigest).ConfigureAwait(false);
                return JsonSerializer.Serialize(new MistyBerrySdkEventPublishResponse(eventId), MistyBerryAppSdkJsonContext.Default.MistyBerrySdkEventPublishResponse);
            }
            case "events.poll":
            {
                var topic = arguments?["topic"]?.GetValue<string>() ?? "*";
                var afterId = arguments?["afterId"]?.GetValue<long>() ?? 0L;
                var limit = arguments?["limit"]?.GetValue<int>() ?? 50;
                var polled = await eventBus.PollAsync(topic, afterId, limit, ct, accountId > 0 ? accountId : 0L).ConfigureAwait(false);
                return JsonSerializer.Serialize(polled, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkEventPollResponse);
            }
            case "tasks.list":
            {
                var items = await opsDb.QueryListAsync("""
                    SELECT task_id, app_id, title, status, progress, message, cancellable, cancel_requested, updated_at_ms
                    FROM sdk_app_tasks WHERE app_id = $app AND account_id=$owner ORDER BY updated_at_ms DESC LIMIT 100;
                    """, r => new MistyBerrySdkTaskItem(
                        r.GetString(0),
                        r.GetString(1),
                        r.GetString(2),
                        r.GetString(3),
                        r.GetNullableDouble(4),
                        r.GetNullableString(5),
                        r.GetBoolean(6),
                        r.GetBoolean(7),
                        r.GetInt64(8)),
                    p =>
                    {
                        p.AddWithValue("$app", callerAppId);
                        p.AddWithValue("$owner", accountId);
                    },
                    ct).ConfigureAwait(false);
                return JsonSerializer.Serialize(new MistyBerrySdkTaskListResponse(items), MistyBerryAppSdkJsonContext.Default.MistyBerrySdkTaskListResponse);
            }
            case "workspace.list":
            case "workspace.read":
            {
                var list = toolName == "workspace.list";
                var path = arguments?["path"]?.GetValue<string>() ?? string.Empty;
                var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (Path.IsPathRooted(path) || path.IndexOfAny(['\\', '\0']) >= 0 ||
                    parts.Any(part => part is "." or "..") || (!list && parts.Length == 0))
                {
                    throw new UnauthorizedAccessException();
                }

                using var parent = KernelSdkSocketHost.OpenWorkspaceDirectory(workspaceDirectory, parts, list, write: false);
                var current = $"/proc/self/fd/{parent.DangerousGetHandle()}";
                var relative = string.Join('/', parts);
                if (list)
                {
                    var entries = KernelSdkSocketHost.ListWorkspaceDirectory(current, relative);
                    return JsonSerializer.Serialize(entries, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkWorkspaceListResponse);
                }

                var text = await KernelSdkSocketHost.ReadWorkspaceTextAsync(Path.Combine(current, parts[^1]), ct)
                    ?? throw new InvalidDataException();
                return JsonSerializer.Serialize(new MistyBerrySdkWorkspaceTextPayload(relative, text), MistyBerryAppSdkJsonContext.Default.MistyBerrySdkWorkspaceTextPayload);
            }
            case "secrets.proxy":
            {
                var method = arguments?["method"]?.GetValue<string>() ?? throw new ArgumentException("Missing method");
                var url = arguments?["url"]?.GetValue<string>() ?? throw new ArgumentException("Missing url");
                Dictionary<string, string>? headers = null;
                if (arguments?["headers"] is JsonObject headerObj)
                {
                    headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var kv in headerObj)
                    {
                        if (kv.Value is not null)
                        {
                            headers[kv.Key] = kv.Value.GetValue<string>();
                        }
                    }
                }

                var body = arguments?["body"]?.GetValue<string>();
                var contentType = arguments?["contentType"]?.GetValue<string>();
                var proxyReq = new MistyBerrySdkSecretProxyRequest(method, url, headers, body, contentType);
                async Task<string> SendAsync(CancellationToken token)
                {
                    var response = await secretProxy.ExecuteAsync(callerAppId, proxyReq, call.Scope, token, beforeSend);
                    return JsonSerializer.Serialize(response, KernelJsonContext.Default.MistyBerrySdkSecretProxyResponse);
                }
                return method is "GET" or "HEAD"
                    ? await SendAsync(ct)
                    : await (dispatch ?? throw new UnauthorizedAccessException()).ProxyWrite(call, SendAsync, ct);
            }
            default:
                return await (dispatch ?? throw new UnauthorizedAccessException()).Execute(call, ct);
        }
    }
}
