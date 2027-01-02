using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.Kernel.SystemTools;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 标记经静态工具网关鉴权并重建请求体的浏览器调用, 普通服务代理不能设置该特征
/// </summary>
internal sealed class BrowserMcpDispatch;

/// <summary>
/// 执行 MistyBerry Browser 静态 MCP 工具的会话仓副作用隔离, 票据域名漂移拦截, 敏感审批核销与受控跨应用转发
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 提供受控浏览器 MCP 服务的固定系统软件包标识
    /// </summary>
    private const string BrowserProviderAppId = "mistyberry-browser";

    /// <summary>
    /// 清单声明的受控浏览器跨应用服务标识
    /// </summary>
    private const string BrowserMcpServiceId = "browser-mcp";

    /// <summary>
    /// 调用 MistyBerry Browser 受控自动化服务所需的显式能力名称
    /// </summary>
    private const string BrowserMcpCapability = "service.mistyberry-browser.browser-mcp";

    /// <summary>
    /// 浏览器敏感写操作在治理中心审批票据中绑定的固定操作类别标识
    /// </summary>
    private const string BrowserSensitiveOperationKind = "browser.sensitive";

    /// <summary>
    /// 校验并分发 browser.observe, browser.interact 与 browser.takeover 静态 MCP 工具调用
    /// </summary>
    /// <param name="ctx">当前 SDK 请求上下文</param>
    /// <param name="identity">经实例令牌认证的调用应用身份</param>
    /// <param name="call">已完成单次票据签名与参数摘要核验的调用对象</param>
    /// <param name="ct">异步取消令牌</param>
    /// <returns>经白名单字段投影后的 JSON 响应文本</returns>
    private async Task<string> McpBrowserAsync(
        HttpContext ctx,
        MistyBerrySdkContextResponse identity,
        McpToolCall call,
        CancellationToken ct)
    {
        var caller = supervisor.ResolveCaller(identity.AppId, ctx.Request.Headers);
        var isDelegated = ctx.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken);
        if (call.Account <= 0 ||
            caller is null ||
            caller.AccountId != call.Account ||
            supervisor.DevSessions.ContainsKey(identity.AppId) ||
            supervisor.DevSessions.ContainsKey(BrowserProviderAppId) ||
            !await CanDispatchBrowserMcpAsync(call.Account, identity.AppId, ct).ConfigureAwait(false))
        {
            throw new UnauthorizedAccessException();
        }

        string subPath;
        JsonObject forwardBody;
        long? claimedConsentTicketId = null;
        var hasGovernedOperationRow = false;

        switch (call.Name)
        {
            case "browser.observe":
            {
                var profileKind = call.Arguments["profileKind"]?.GetValue<string>()?.Trim() ?? string.Empty;
                if (profileKind is not ("anonymous" or "authenticated"))
                {
                    throw new ArgumentException("Invalid browser profileKind.");
                }

                // 后台受托任务严禁触碰已登录个人会话仓, 仅允许在有效委托存续期间访问无状态公开匿名仓
                if (isDelegated)
                {
                    if (!string.Equals(profileKind, "anonymous", StringComparison.Ordinal) ||
                        await FindActiveBackgroundDelegationAsync(identity.AppId, call.Account, ct).ConfigureAwait(false) is null)
                    {
                        throw new UnauthorizedAccessException();
                    }
                }

                var action = call.Arguments["action"]?.GetValue<string>()?.Trim() ?? string.Empty;
                if (action is not ("navigate" or "snapshot" or "screenshot"))
                {
                    throw new ArgumentException("Invalid browser.observe action.");
                }

                var profileId = ValidateBrowserSafeToken(call.Arguments["profileId"]?.GetValue<string>(), 64, "profileId");
                var sessionIdNode = call.Arguments["sessionId"];
                string? sessionId = null;
                if (sessionIdNode is not null)
                {
                    sessionId = ValidateBrowserSafeToken(sessionIdNode.GetValue<string>(), 64, "sessionId");
                }

                var urlNode = call.Arguments["url"];
                string? normalizedUrl = null;
                if (urlNode is not null)
                {
                    var rawUrl = urlNode.GetValue<string>().Trim();
                    if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var parsedUri) ||
                        parsedUri.Scheme is not ("http" or "https") ||
                        parsedUri.UserInfo.Length > 0 ||
                        string.IsNullOrWhiteSpace(parsedUri.Host))
                    {
                        throw new ArgumentException("Browser observe url must be an absolute HTTP or HTTPS URI without userinfo.");
                    }

                    if (call.Scope.AllowedHosts is { Count: > 0 } allowedHosts &&
                        !IsBrowserHostAllowedByScope(parsedUri, allowedHosts))
                    {
                        throw new SentinelProxyException(
                            403,
                            "ticket_scope_denied",
                            "Target URL host is outside capability ticket AllowedHosts scope.");
                    }

                    normalizedUrl = rawUrl;
                }
                else if (string.Equals(action, "navigate", StringComparison.Ordinal))
                {
                    throw new ArgumentException("Browser navigate action requires a target url.");
                }

                forwardBody = new JsonObject
                {
                    ["profileKind"] = profileKind,
                    ["profileId"] = profileId,
                    ["action"] = action,
                };
                if (normalizedUrl is not null)
                {
                    forwardBody["url"] = normalizedUrl;
                }

                if (sessionId is not null)
                {
                    forwardBody["sessionId"] = sessionId;
                }

                subPath = "observe";
                break;
            }
            case "browser.interact":
            {
                if (isDelegated)
                {
                    throw new UnauthorizedAccessException();
                }

                var operationId = call.Arguments["operationId"]?.GetValue<string>() ?? string.Empty;
                if (operationId.Length != 32 || !operationId.All(char.IsAsciiHexDigitLower))
                {
                    throw new ArgumentException("Invalid operationId.");
                }

                var sessionId = ValidateBrowserSafeToken(call.Arguments["sessionId"]?.GetValue<string>(), 64, "sessionId");
                var action = call.Arguments["action"]?.GetValue<string>()?.Trim() ?? string.Empty;
                if (action is not ("click" or "type" or "scroll" or "submit_sensitive"))
                {
                    throw new ArgumentException("Invalid browser.interact action.");
                }

                string? sensitivity = null;
                if (call.Arguments["sensitivity"] is JsonNode sensNode)
                {
                    sensitivity = sensNode.GetValue<string>().Trim();
                    if (sensitivity is not ("normal" or "sensitive"))
                    {
                        throw new ArgumentException("Invalid browser.interact sensitivity.");
                    }
                }

                var requiresSensitiveConsent =
                    string.Equals(action, "submit_sensitive", StringComparison.Ordinal) ||
                    string.Equals(sensitivity, "sensitive", StringComparison.Ordinal);

                string? consentId = null;
                if (call.Arguments["consentId"] is JsonNode consentNode)
                {
                    consentId = ValidateBrowserSafeToken(consentNode.GetValue<string>(), 64, "consentId");
                }

                if (requiresSensitiveConsent)
                {
                    var claimed = await ClaimApprovedBrowserSensitiveConsentAsync(
                        call.Account,
                        identity.AppId,
                        operationId,
                        consentId,
                        ct).ConfigureAwait(false);
                    if (claimed is null)
                    {
                        throw new SentinelProxyException(
                            403,
                            "sensitive_approval_required",
                            "Approved browser.sensitive governance consent record is required.");
                    }

                    claimedConsentTicketId = claimed.Value.TicketId;
                    hasGovernedOperationRow = claimed.Value.HasGovernedOperation;
                }

                forwardBody = new JsonObject
                {
                    ["operationId"] = operationId,
                    ["sessionId"] = sessionId,
                    ["action"] = action,
                    ["consentVerified"] = requiresSensitiveConsent,
                };
                if (call.Arguments["refId"] is JsonNode refNode)
                {
                    forwardBody["refId"] = ValidateBrowserSafeToken(refNode.GetValue<string>(), 32, "refId");
                }

                if (call.Arguments["expectedNodeDigest"] is JsonNode digestNode)
                {
                    forwardBody["expectedNodeDigest"] = digestNode.GetValue<string>();
                }

                if (call.Arguments["text"] is JsonNode textNode)
                {
                    forwardBody["text"] = textNode.GetValue<string>();
                }

                if (sensitivity is not null)
                {
                    forwardBody["sensitivity"] = sensitivity;
                }

                if (consentId is not null)
                {
                    forwardBody["consentId"] = consentId;
                }

                subPath = "interact";
                break;
            }
            case "browser.takeover":
            {
                if (isDelegated)
                {
                    throw new UnauthorizedAccessException();
                }

                var sessionId = ValidateBrowserSafeToken(call.Arguments["sessionId"]?.GetValue<string>(), 64, "sessionId");
                var reason = call.Arguments["reason"]?.GetValue<string>()?.Trim() ?? string.Empty;
                if (reason.Length is 0 or > 240 || reason.Any(char.IsControl))
                {
                    throw new ArgumentException("Invalid takeover reason.");
                }

                forwardBody = new JsonObject
                {
                    ["sessionId"] = sessionId,
                    ["reason"] = reason,
                };
                subPath = "takeover";
                break;
            }
            default:
                throw new UnauthorizedAccessException();
        }

        try
        {
            var responseObj = await ForwardToBrowserMcpServiceAsync(
                ctx,
                identity,
                caller,
                call.Account,
                subPath,
                forwardBody,
                ct).ConfigureAwait(false);

            if (claimedConsentTicketId.HasValue)
            {
                await FinalizeBrowserSensitiveConsentAsync(
                    claimedConsentTicketId.Value,
                    hasGovernedOperationRow,
                    succeeded: true,
                    CancellationToken.None).ConfigureAwait(false);
            }

            return ProjectBrowserMcpResponse(call.Name, responseObj).ToJsonString();
        }
        catch
        {
            if (claimedConsentTicketId.HasValue)
            {
                await FinalizeBrowserSensitiveConsentAsync(
                    claimedConsentTicketId.Value,
                    hasGovernedOperationRow,
                    succeeded: false,
                    CancellationToken.None).ConfigureAwait(false);
            }

            throw;
        }
    }

    /// <summary>
    /// 校验目标 URL 主机是否命中 MCP 能力票据的 AllowedHosts 范围白名单 (支持精确域名, 子域通配与源前缀)
    /// </summary>
    /// <param name="targetUri">已验证的绝对 HTTP 或 HTTPS 目标地址</param>
    /// <param name="allowedHosts">票据绑定的非空主机或源白名单列表</param>
    /// <returns>命中任一白名单条目时返回 true</returns>
    internal static bool IsBrowserHostAllowedByScope(Uri targetUri, IReadOnlyList<string> allowedHosts)
    {
        ArgumentNullException.ThrowIfNull(targetUri);
        ArgumentNullException.ThrowIfNull(allowedHosts);

        var candidateHost = targetUri.IdnHost;
        if (string.IsNullOrWhiteSpace(candidateHost))
        {
            candidateHost = targetUri.Host;
        }

        foreach (var rawEntry in allowedHosts)
        {
            if (string.IsNullOrWhiteSpace(rawEntry))
            {
                continue;
            }

            var entry = rawEntry.Trim();
            if (entry.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                entry.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                if (Uri.TryCreate(entry, UriKind.Absolute, out var allowedOrigin) &&
                    string.Equals(allowedOrigin.Scheme, targetUri.Scheme, StringComparison.OrdinalIgnoreCase) &&
                    allowedOrigin.Port == targetUri.Port &&
                    string.Equals(allowedOrigin.IdnHost, candidateHost, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                continue;
            }

            if (entry.StartsWith("*.", StringComparison.Ordinal))
            {
                var suffix = entry[1..];
                if (suffix.Length > 1 &&
                    candidateHost.Length > suffix.Length &&
                    candidateHost.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                continue;
            }

            var colonIndex = entry.LastIndexOf(':');
            if (colonIndex > 0 && !entry.Contains(']') &&
                int.TryParse(entry[(colonIndex + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var requiredPort))
            {
                var hostOnly = entry[..colonIndex];
                if (targetUri.Port == requiredPort &&
                    (string.Equals(hostOnly, candidateHost, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(hostOnly, targetUri.Host, StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }

                continue;
            }

            if (string.Equals(entry, candidateHost, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(entry, targetUri.Host, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 在核心数据库中原子核验并认领当前账号针对指定 operationId 已批准且未过期的 browser.sensitive 审批记录
    /// </summary>
    /// <param name="accountId">当前在途账号编号</param>
    /// <param name="callerAppId">发起调用的应用标识</param>
    /// <param name="operationId">32 位小写十六进制持久操作编号</param>
    /// <param name="consentId">调用参数携带的审批票据编号文本</param>
    /// <param name="ct">异步取消令牌</param>
    /// <returns>成功认领时返回内部审批编号与是否关联 governed_operations 行, 否则返回空值</returns>
    private async Task<(long TicketId, bool HasGovernedOperation)?> ClaimApprovedBrowserSensitiveConsentAsync(
        long accountId,
        string callerAppId,
        string operationId,
        string? consentId,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(consentId) ||
            !long.TryParse(consentId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedTicketId) ||
            parsedTicketId <= 0)
        {
            return null;
        }

        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return await coreDb.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var matched = await tx.QuerySingleOrDefaultAsync("""
                SELECT t.id, CASE WHEN o.ticket IS NOT NULL THEN 1 ELSE 0 END
                FROM governance_consent_tickets t
                LEFT JOIN governed_operations o ON o.ticket = t.id
                WHERE t.id = $ticket
                  AND t.requested_by_account_id = $account
                  AND t.operation_kind = $kind
                  AND t.status = 'approved'
                  AND t.expires_at_ms > $now
                  AND (
                      (o.ticket IS NOT NULL AND o.actor = $account AND o.app = $app AND o.operation_id = $opId AND o.dispatched_at IS NULL)
                      OR (o.ticket IS NULL AND (
                          t.operation_digest = $opId
                          OR t.operation_digest = ('operation:' || $opId)
                          OR t.operation_digest = ('sha256:' || $opId)
                      ))
                  );
                """,
                r => ((long Id, bool HasOp)?)(r.GetInt64(0), r.GetInt64(1) == 1),
                p =>
                {
                    p.AddWithValue("$ticket", parsedTicketId);
                    p.AddWithValue("$account", accountId);
                    p.AddWithValue("$kind", BrowserSensitiveOperationKind);
                    p.AddWithValue("$now", nowMs);
                    p.AddWithValue("$app", callerAppId);
                    p.AddWithValue("$opId", operationId);
                },
                token).ConfigureAwait(false);

            if (matched is null)
            {
                return ((long TicketId, bool HasGovernedOperation)?)null;
            }

            var updated = await tx.ExecuteAsync(
                "UPDATE governance_consent_tickets SET status = 'executing' WHERE id = $ticket AND status = 'approved';",
                p => p.AddWithValue("$ticket", parsedTicketId),
                token).ConfigureAwait(false);
            if (updated != 1)
            {
                return null;
            }

            if (matched.Value.HasOp)
            {
                await tx.ExecuteAsync(
                    "UPDATE governed_operations SET dispatched_at = $now WHERE ticket = $ticket AND dispatched_at IS NULL;",
                    p =>
                    {
                        p.AddWithValue("$now", nowMs);
                        p.AddWithValue("$ticket", parsedTicketId);
                    },
                    token).ConfigureAwait(false);
            }

            return (matched.Value.Id, matched.Value.HasOp);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 在敏感浏览器交互转发结束后推进审批票据终态并同步治理状态日志至滚动审计库
    /// </summary>
    /// <param name="ticketId">已认领的审批票据内部编号</param>
    /// <param name="hasGovernedOperation">该票据是否关联 governed_operations 记录</param>
    /// <param name="succeeded">下游浏览器交互是否成功完成</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>状态推进完成任务</returns>
    private async Task FinalizeBrowserSensitiveConsentAsync(
        long ticketId,
        bool hasGovernedOperation,
        bool succeeded,
        CancellationToken ct)
    {
        var finalState = succeeded ? "executed" : "failed";
        if (hasGovernedOperation)
        {
            var governance = new GovernanceService(coreDb, auditStore);
            _ = await governance.AdvanceOperationAsync(ticketId, "executing", finalState, settled: null, ct).ConfigureAwait(false);
            return;
        }

        await coreDb.ExecuteWriteAsync(
            "UPDATE governance_consent_tickets SET status = $state WHERE id = $ticket AND status = 'executing';",
            p =>
            {
                p.AddWithValue("$state", finalState);
                p.AddWithValue("$ticket", ticketId);
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 复核 mistyberry-browser 服务清单与双方账号/能力授权后将请求经内核监督器转发至 browser-mcp 服务
    /// </summary>
    /// <param name="ctx">当前 SDK 请求上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <param name="caller">经内核核实的调用者或后台委托身份</param>
    /// <param name="accountId">经票据绑定的正整数归属账号</param>
    /// <param name="subPath">固定服务子路径 (observe, interact 或 takeover)</param>
    /// <param name="forwardBody">重构后的白名单 JSON 请求载荷</param>
    /// <param name="ct">异步取消令牌</param>
    /// <returns>mistyberry-browser 返回的 JSON 响应对象</returns>
    private async Task<JsonObject> ForwardToBrowserMcpServiceAsync(
        HttpContext ctx,
        MistyBerrySdkContextResponse identity,
        MistyBerryCallerIdentity caller,
        long accountId,
        string subPath,
        JsonObject forwardBody,
        CancellationToken ct)
    {
        var row = await coreDb.QuerySingleOrDefaultAsync("""
            SELECT has_backend, manifest_json
            FROM installed_apps
            WHERE app_id = $id AND enabled = 1;
            """,
            r => (HasBackend: r.GetBoolean(0), ManifestJson: r.GetString(1)),
            p => p.AddWithValue("$id", BrowserProviderAppId),
            ct).ConfigureAwait(false);

        if (!row.HasBackend || string.IsNullOrWhiteSpace(row.ManifestJson))
        {
            throw new FileNotFoundException("MistyBerry Browser package is not installed or has no backend.");
        }

        MistyBerryPackageManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize(row.ManifestJson, Sdk.MistyBerryPackageManifest);
        }
        catch (JsonException)
        {
            manifest = null;
        }

        var service = manifest?.Services?.FirstOrDefault(
            static s => s is not null && string.Equals(s.Id, BrowserMcpServiceId, StringComparison.Ordinal));
        if (service is null ||
            !string.Equals(ResolveServiceCapability(BrowserProviderAppId, service), BrowserMcpCapability, StringComparison.Ordinal) ||
            !TryRewriteServicePath(service.PathPrefix, subPath, out var rewrittenPath))
        {
            throw new FileNotFoundException("MistyBerry Browser browser-mcp service declaration is missing or invalid.");
        }

        var payloadBytes = Encoding.UTF8.GetBytes(forwardBody.ToJsonString());
        using var reqStream = new MemoryStream(payloadBytes, writable: false);
        using var replyStream = new MemoryStream(capacity: 16384);

        var proxyCtx = new DefaultHttpContext
        {
            RequestServices = ctx.RequestServices,
            RequestAborted = ct,
        };
        proxyCtx.Request.Method = "POST";
        proxyCtx.Request.ContentType = "application/json";
        proxyCtx.Request.ContentLength = payloadBytes.Length;
        proxyCtx.Request.Body = reqStream;
        proxyCtx.Response.Body = replyStream;
        proxyCtx.Features.Set(new BrowserMcpDispatch());

        if (!ctx.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken))
        {
            tidalGate.PrioritizeForeground();
            await ReportPressureAsync(true, "foreground", ct).ConfigureAwait(false);
        }

        // 显式保留正整数 AccountId 并强制剥离 IsAdmin 与 SudoActive 防止特权横向扩散
        var upstreamCaller = caller with
        {
            AccountId = accountId,
            IsAdmin = false,
            SudoActive = false,
            TraceId = proxyCtx.TraceIdentifier,
        };

        await supervisor.ProxyHttpAsync(proxyCtx, BrowserProviderAppId, rewrittenPath, upstreamCaller).ConfigureAwait(false);

        if (!await CanDispatchBrowserMcpAsync(accountId, identity.AppId, ct).ConfigureAwait(false))
        {
            throw new UnauthorizedAccessException();
        }

        if (proxyCtx.Response.StatusCode is not (200 or 201))
        {
            var upstreamCode = TryExtractSafeBrowserErrorCode(replyStream.ToArray(), proxyCtx.Response.StatusCode);
            throw new SentinelProxyException(
                proxyCtx.Response.StatusCode,
                upstreamCode,
                "MistyBerry Browser MCP service rejected the request.");
        }

        if (replyStream.Length == 0 || replyStream.Length > 245760)
        {
            throw new InvalidDataException("MistyBerry Browser MCP response size is invalid.");
        }

        return JsonNode.Parse(replyStream.ToArray()) as JsonObject
            ?? throw new InvalidDataException("MistyBerry Browser MCP response must be a JSON object.");
    }

    /// <summary>
    /// 按工具类别对 mistyberry-browser 返回的响应执行严格字段白名单投影
    /// </summary>
    /// <param name="toolName">静态目录中的浏览器工具名</param>
    /// <param name="response">上游返回的原始 JSON 对象</param>
    /// <returns>仅含受控公开字段的 JSON 对象</returns>
    private static JsonObject ProjectBrowserMcpResponse(string toolName, JsonObject response)
    {
        var projected = new JsonObject();
        string[] scalarFields = toolName switch
        {
            "browser.observe" => ["sessionId", "profileId", "profileKind", "url", "title", "snapshot", "screenshotBase64", "mimeType", "nonce"],
            "browser.interact" => ["sessionId", "operationId", "action", "status", "url", "title", "snapshot"],
            "browser.takeover" => ["sessionId", "takeoverActive", "takeoverReason"],
            _ => [],
        };

        foreach (var field in scalarFields)
        {
            if (response[field] is JsonValue scalar)
            {
                projected[field] = scalar.DeepClone();
            }
        }

        if (string.Equals(toolName, "browser.observe", StringComparison.Ordinal) &&
            response["refs"] is JsonArray refsArray &&
            refsArray.Count <= 512)
        {
            projected["refs"] = refsArray.DeepClone();
        }

        return projected;
    }

    /// <summary>
    /// 从非 2xx 上游响应中提取安全的机器错误码令牌 (如 privacy_curtain_active 或 clickjacking_detected)
    /// </summary>
    /// <param name="rawBody">上游原始响应字节</param>
    /// <param name="statusCode">上游 HTTP 状态码</param>
    /// <returns>校验安全后的稳定机器错误码</returns>
    private static string TryExtractSafeBrowserErrorCode(byte[] rawBody, int statusCode)
    {
        if (rawBody.Length is > 0 and <= 16384)
        {
            try
            {
                if (JsonNode.Parse(rawBody) is JsonObject obj &&
                    obj["code"] is JsonValue codeVal &&
                    codeVal.TryGetValue<string>(out var code) &&
                    !string.IsNullOrWhiteSpace(code) &&
                    code.Length <= 64 &&
                    code.All(static c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '_' or '-'))
                {
                    return code;
                }
            }
            catch (JsonException)
            {
            }
        }

        return statusCode switch
        {
            423 => "privacy_curtain_active",
            409 => "clickjacking_detected",
            403 => "access_denied",
            404 => "not_found",
            400 => "invalid_request",
            _ => "tool_execution_failed",
        };
    }

    /// <summary>
    /// 校验会话或配置仓标识符不含路径分隔符或控制字符
    /// </summary>
    /// <param name="raw">原始参数文本</param>
    /// <param name="maxLength">最大字符长度</param>
    /// <param name="fieldName">字段名</param>
    /// <returns>去除首尾空白后的安全标识符</returns>
    private static string ValidateBrowserSafeToken(string? raw, int maxLength, string fieldName)
    {
        var trimmed = raw?.Trim() ?? string.Empty;
        if (trimmed.Length == 0 ||
            trimmed.Length > maxLength ||
            trimmed.IndexOfAny(['/', '\\', '\0']) >= 0 ||
            trimmed.Any(char.IsControl))
        {
            throw new ArgumentException($"Invalid {fieldName}.");
        }

        return trimmed;
    }

    /// <summary>
    /// 实时复核当前账号活跃状态, 调用方与 mistyberry-browser 双端启用及用户访问权与能力授权
    /// </summary>
    /// <param name="accountId">调用归属账号编号</param>
    /// <param name="callerAppId">调用应用标识</param>
    /// <param name="ct">异步取消令牌</param>
    /// <returns>全部授权均有效时返回 true</returns>
    private async Task<bool> CanDispatchBrowserMcpAsync(long accountId, string callerAppId, CancellationToken ct) =>
        await coreDb.QueryScalarInt64Async("""
            SELECT count(*)
            FROM installed_apps i
            JOIN accounts a ON a.id = $account AND a.status = 'active'
            JOIN app_capability_grants g ON g.app_id = $app AND g.capability = $cap
            WHERE i.app_id IN ($app, $provider)
              AND i.enabled = 1
              AND EXISTS(SELECT 1 FROM app_capability_grants WHERE app_id = $app AND capability = 'mcp.invoke')
              AND EXISTS(SELECT 1 FROM app_capability_grants WHERE app_id = $app AND capability = 'mcp.tickets')
              AND (a.is_admin = 1 OR EXISTS(
                  SELECT 1 FROM user_app_grants u WHERE u.account_id = a.id AND u.app_id = i.app_id));
            """,
            p =>
            {
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$app", callerAppId);
                p.AddWithValue("$provider", BrowserProviderAppId);
                p.AddWithValue("$cap", BrowserMcpCapability);
            },
            ct).ConfigureAwait(false) == 2;
}
