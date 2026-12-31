using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Harbor.AppSdk;
using Harbor.Kernel.Contracts;

namespace Harbor.Kernel.Packages;

/// <summary>
/// 将应用多轮对话契约转换为模型服务协议并执行预算与并发控制
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 按策略作用范围统计当前在途 AI 请求并发数
    /// </summary>
    private readonly ConcurrentDictionary<string, int> activeAiConcurrency = new(StringComparer.Ordinal);

    /// <summary>
    /// 表示一次 AI 请求前策略评估与并发占用的结果
    /// </summary>
    /// <param name="Allowed">是否允许发起上游模型调用</param>
    /// <param name="ErrorCode">被拦截时的稳定错误码</param>
    /// <param name="MaxOutputTokens">策略约束下的最大输出 Token 上限</param>
    /// <param name="AcquiredScopes">已成功递增并发计数的策略范围键列表</param>
    /// <param name="InvocationId">唯一消费预占编号</param>
    internal sealed record AiBudgetGateResult(
        bool Allowed,
        string? ErrorCode,
        int? MaxOutputTokens,
        IReadOnlyList<string> AcquiredScopes, long? InvocationId = null)
    {
        /// <summary>
        /// 候选派发前复查全部适用预算和委托状态
        /// </summary>
        internal Func<CancellationToken, Task<bool>>? Revalidate { get; init; }

        /// <summary>
        /// 进入可能产生费用的上游请求或命令执行阶段后不再自动退款
        /// </summary>
        internal bool Dispatched { get; private set; }

        /// <summary>
        /// 在真正交给外部执行器之前记录费用边界
        /// </summary>
        internal void MarkDispatched() => Dispatched = true;
    }

    /// <summary>
    /// 构造上游消息数组, 保留工具调用标识并按策略夹紧最大输出令牌字段
    /// </summary>
    /// <param name="model">调用模型</param>
    /// <param name="input">请求内容</param>
    /// <param name="streaming">是否启用流式输出</param>
    /// <param name="policyMaxOutputTokens">可选预算策略允许的最大输出 Token 上限</param>
    /// <param name="maxOutputTokenParam">上游模型接受的最大输出参数字段名 (默认 max_tokens, 兼容 max_completion_tokens)</param>
    /// <returns>上游模型请求 JSON 对象</returns>
    internal static JsonObject ChatBody(
        string model,
        HarborSdkAiChatRequest input,
        bool streaming,
        int? policyMaxOutputTokens = null,
        string maxOutputTokenParam = "max_tokens")
    {
        var messages = new JsonArray();
        if (!string.IsNullOrWhiteSpace(input.SystemPrompt))
        {
            messages.Add((JsonNode)new JsonObject { ["role"] = "system", ["content"] = input.SystemPrompt });
        }
        foreach (var message in input.Messages ?? [])
        {
            var item = new JsonObject { ["role"] = message.Role, ["content"] = message.Content };
            if (message.ToolCallId != null)
            {
                item["tool_call_id"] = message.ToolCallId;
            }
            if (message.ToolCalls != null)
            {
                item["tool_calls"] = new JsonArray(message.ToolCalls.Select(call => new JsonObject
                {
                    ["id"] = call.Id, ["type"] = "function",
                    ["function"] = new JsonObject { ["name"] = call.Name, ["arguments"] = call.ArgumentsJson }
                }).ToArray());
            }
            messages.Add((JsonNode)item);
        }
        if (!string.IsNullOrWhiteSpace(input.Prompt))
        {
            messages.Add((JsonNode)new JsonObject { ["role"] = "user", ["content"] = input.Prompt });
        }
        var body = new JsonObject { ["model"] = model, ["messages"] = messages, ["stream"] = streaming };
        if (streaming)
        {
            body["stream_options"] = new JsonObject { ["include_usage"] = true };
        }

        if (input.Temperature.HasValue)
        {
            body["temperature"] = input.Temperature;
        }
        var clampedMaxTokens = ClampMaxTokens(input.MaxTokens, policyMaxOutputTokens);
        if (clampedMaxTokens.HasValue)
        {
            var tokenKey = string.Equals(maxOutputTokenParam, "max_completion_tokens", StringComparison.Ordinal)
                ? "max_completion_tokens"
                : "max_tokens";
            body[tokenKey] = clampedMaxTokens.Value;
        }
        if (input.Tools is { Count: > 0 })
        {
            body["tools"] = new JsonArray(input.Tools.Select(tool => new JsonObject
            {
                ["type"] = "function", ["function"] = new JsonObject
                {
                    ["name"] = tool.Name, ["description"] = tool.Description, ["parameters"] = JsonNode.Parse(tool.ParametersJson)
                }
            }).ToArray());
        }
        return body;
    }

    /// <summary>
    /// 从模型元数据 JSON 中解析上游最大输出令牌参数名
    /// </summary>
    /// <param name="metadataJson">模型扩展元数据 JSON 文本</param>
    /// <returns>max_completion_tokens 或默认 max_tokens</returns>
    internal static string ResolveMaxOutputTokenParam(string? metadataJson)
    {
        if (string.IsNullOrWhiteSpace(metadataJson))
        {
            return "max_tokens";
        }

        try
        {
            using var doc = JsonDocument.Parse(metadataJson);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("maxOutputTokenParameter", out var prop) &&
                prop.ValueKind == JsonValueKind.String &&
                string.Equals(prop.GetString(), "max_completion_tokens", StringComparison.Ordinal))
            {
                return "max_completion_tokens";
            }
        }
        catch (JsonException)
        {
        }

        return "max_tokens";
    }

    /// <summary>
    /// 结合请求参数与预算策略计算最终允许的 max_tokens 上限
    /// </summary>
    /// <param name="requestedMaxTokens">调用方请求的输出 Token 上限</param>
    /// <param name="policyMaxOutputTokens">策略配置的输出 Token 上限</param>
    /// <returns>生效的正整数上限或空值</returns>
    internal static int? ClampMaxTokens(int? requestedMaxTokens, int? policyMaxOutputTokens)
    {
        var hasReq = requestedMaxTokens is > 0;
        var hasPolicy = policyMaxOutputTokens is > 0;
        if (hasReq && hasPolicy)
        {
            return Math.Min(requestedMaxTokens!.Value, policyMaxOutputTokens!.Value);
        }

        if (hasReq)
        {
            return requestedMaxTokens!.Value;
        }

        if (hasPolicy)
        {
            return policyMaxOutputTokens!.Value;
        }

        return null;
    }

    /// <summary>
    /// 获取当前全部适用预算并核验任务状态
    /// </summary>
    /// <param name="appId">调用应用</param>
    /// <param name="accountId">账号标识</param>
    /// <param name="taskScope">可选任务范围</param>
    /// <param name="ct">取消信号</param>
    /// <returns>当前预算或失效委托的空引用</returns>
    private async Task<List<AiBudgetPolicyRecord>?> ApplicablePoliciesAsync(string appId, long accountId, string? taskScope, CancellationToken ct)
    {
        var candidateScopes = new List<string> { "global", $"app:{appId}" };
        if (accountId > 0)
        {
            candidateScopes.Add($"account:{accountId.ToString(CultureInfo.InvariantCulture)}");
        }

        if (taskScope is { } task)
        {
            if (await opsDb.QueryScalarInt64Async("""
                SELECT count(*) FROM sdk_app_tasks WHERE task_id=$task AND account_id=$account AND app_id=$app
                AND status='running' AND cancel_requested=0
                """, p =>
            {
                p.AddWithValue("$task", task[5..]);
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$app", appId);
            }, ct) != 1)
            {
                return null;
            }
            candidateScopes.Add(task);
        }

        var policies = new List<AiBudgetPolicyRecord>();
        foreach (var scopeKey in candidateScopes)
        {
            var policy = await opsDb.QuerySingleOrDefaultAsync("""
                SELECT scope_key, daily_limit_usd, max_output_tokens, max_concurrency, updated_at_ms
                FROM ai_budget_policies
                WHERE scope_key = $scope;
                """, r => new AiBudgetPolicyRecord(
                    r.GetString(0),
                    r.GetString(1),
                    r.GetInt32(2),
                    r.GetInt32(3),
                    r.GetInt64(4)),
                p => p.AddWithValue("$scope", scopeKey),
                ct).ConfigureAwait(false);
            if (policy is not null)
            {
                policies.Add(policy);
            }
        }

        return policies;
    }

    /// <summary>
    /// 在调用上游模型前核验每日消费预算, 最大并发度并汇总输出 Token 上限策略
    /// </summary>
    /// <param name="appId">调用软件标识</param>
    /// <param name="accountId">归属账号标识</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="charge">非模拟调用的计价信息</param>
    /// <returns>预算评估与并发槽位占用结果</returns>
    internal async Task<AiBudgetGateResult> EvaluateAndEnterAiBudgetAsync(string appId, long accountId, CancellationToken ct, AiCharge? charge = null)
    {
        var policies = await ApplicablePoliciesAsync(appId, accountId, charge?.TaskScope, ct);
        if (policies is null)
        {
            return new(false, "ai_budget_required", null, []);
        }
        if (charge?.TaskScope is { } required && policies.All(policy => policy.ScopeKey != required))
        {
            return new(false, "ai_budget_required", null, []);
        }
        if (policies.Count == 0 && charge?.Routing?.FreeLocal != true)
        {
            return charge is null ? new(true, null, null, []) : new(false, "ai_budget_required", null, []);
        }

        int? maxOutputTokens = null;
        var utcDayStartMs = new DateTimeOffset(DateTimeOffset.UtcNow.UtcDateTime.Date, TimeSpan.Zero).ToUnixTimeMilliseconds();

        foreach (var policy in policies)
        {
            if (policy.MaxOutputTokens > 0)
            {
                maxOutputTokens = maxOutputTokens.HasValue
                    ? Math.Min(maxOutputTokens.Value, policy.MaxOutputTokens)
                    : policy.MaxOutputTokens;
            }
        }

        var acquired = new List<string>();
        foreach (var policy in policies)
        {
            if (policy.MaxConcurrency <= 0)
            {
                continue;
            }

            var current = activeAiConcurrency.AddOrUpdate(policy.ScopeKey, 1, (_, existing) => existing + 1);
            acquired.Add(policy.ScopeKey);
            if (current > policy.MaxConcurrency)
            {
                ReleaseAiConcurrency(acquired);
                return new AiBudgetGateResult(false, "ai_concurrency_exceeded", maxOutputTokens, []);
            }
        }

        try
        {
            if (charge is not null && (accountId <= 0 ||
                charge.Routing is null && maxOutputTokens is null ||
                charge.Routing?.Playground != true && !await HasCapabilityAsync(appId, "ai.invoke", ct)))
            {
                ReleaseAiConcurrency(acquired);
                return new(false, "ai_budget_required", null, []);
            }
            var id = Harbor.Sqlite.SnowflakeId.NewId();
            var duplicate = false;
            var reserved = await aiDb.ExecuteInWriteTransactionAsync(async (tx, token) =>
            {
                var amount = charge?.Maximum(maxOutputTokens ?? 0) ?? 0m;
                foreach (var policy in policies)
                {
                    if (!decimal.TryParse(policy.DailyLimitUsd, NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture, out var dailyLimit) || dailyLimit <= 0)
                    {
                        return false;
                    }
                    var costs = await tx.QueryListAsync("""
                        SELECT cost_decimal FROM ai_invocations WHERE created_at_ms >= $start
                          AND status IN ('success','reserved','unconfirmed')
                          AND ($scope='global' OR $scope=caller_source OR $scope='account:'||account_id OR $scope=task_scope)
                        """, row => row.GetString(0), p =>
                    {
                        p.AddWithValue("$start", utcDayStartMs);
                        p.AddWithValue("$scope", policy.ScopeKey);
                    }, token);
                    var spent = costs.Sum(value => decimal.Parse(value, CultureInfo.InvariantCulture));
                    if (spent >= dailyLimit || spent + amount > dailyLimit)
                    {
                        return false;
                    }
                }
                if (charge is not null)
                {
                    var route = charge.Routing;
                    var inserted = await tx.ExecuteAsync("""
                        INSERT INTO ai_invocations(id,account_id,caller_source,model_logical_name,upstream_model,
                            prompt_tokens,completion_tokens,cost_decimal,duration_ms,status,meter,created_at_ms,task_scope,dispatched,
                            route_request,route_revision,route_location,route_reason,route_purpose,route_attempt,route_unit,route_units)
                        VALUES($id,$account,$source,$model,$upstream,0,0,$cost,0,'reserved',$kind,$now,$task,0,
                            $request,$revision,$location,$reason,$purpose,$attempt,$unit,$units)
                        ON CONFLICT(account_id,caller_source,route_request) WHERE route_request IS NOT NULL DO NOTHING
                        """, p =>
                    {
                        p.AddWithValue("$id", id);
                        p.AddWithValue("$account", accountId);
                        p.AddWithValue("$source", $"app:{appId}");
                        p.AddWithValue("$model", charge.Model);
                        p.AddWithValue("$upstream", charge.Upstream);
                        p.AddWithValue("$cost", amount.ToString(CultureInfo.InvariantCulture));
                        p.AddWithValue("$kind", charge.Kind);
                        p.AddWithValue("$request", (object?)route?.Request ?? DBNull.Value);
                        p.AddWithValue("$revision", (object?)route?.Revision ?? DBNull.Value);
                        p.AddWithValue("$location", (object?)route?.Location ?? DBNull.Value);
                        p.AddWithValue("$reason", (object?)route?.Reason ?? DBNull.Value);
                        p.AddWithValue("$purpose", (object?)route?.Purpose ?? DBNull.Value);
                        p.AddWithValue("$attempt", (object?)route?.Attempt ?? DBNull.Value);
                        p.AddWithValue("$unit", (object?)route?.Unit ?? DBNull.Value);
                        p.AddWithValue("$units", (object?)route?.Units ?? DBNull.Value);
                        p.AddWithValue("$task", (object?)charge.TaskScope ?? DBNull.Value);
                        p.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                    }, token);
                    duplicate = inserted != 1;
                    return !duplicate;
                }
                return true;
            }, ct);
            if (!reserved)
            {
                ReleaseAiConcurrency(acquired);
                return new(false, duplicate ? "duplicate" : "ai_budget_exceeded", maxOutputTokens, []);
            }
            return new(true, null, maxOutputTokens, acquired, charge is null ? null : id)
            {
                Revalidate = charge?.Routing is null ? null : async token =>
                    await ApplicablePoliciesAsync(appId, accountId, charge.TaskScope, token) is { } latest &&
                    policies.SequenceEqual(latest)
            };
        }
        catch
        {
            ReleaseAiConcurrency(acquired);
            throw;
        }
    }

    /// <summary>
    /// 在任何远端计费或外部进程启动前先持久化一次性派发标志
    /// </summary>
    /// <param name="gate">本次预算预占凭证</param>
    /// <param name="ct">取消信号</param>
    /// <param name="scope">候选策略范围</param>
    /// <param name="revision">预占时的路由版本</param>
    /// <param name="target">线上决策目标, 在同一写事务内检查模型与供应商修订</param>
    /// <returns>已成功持久化的派发许可</returns>
    internal async Task MarkDispatchedAsync(AiBudgetGateResult gate, CancellationToken ct, string? scope = null, long revision = 0,
        OnlineTarget? target = null)
    {
        ct.ThrowIfCancellationRequested();
        if (!gate.Allowed || gate.Dispatched)
        {
            throw new InvalidOperationException();
        }
        if (gate.InvocationId is { } id && await aiDb.ExecuteWriteAsync("""
            UPDATE ai_invocations SET dispatched=1 WHERE id=$id AND status='reserved' AND dispatched=0
              AND ($scope IS NULL OR EXISTS(SELECT 1 FROM ai_candidate_policies WHERE scope=$scope AND revision=$revision))
              AND ($modelId IS NULL OR EXISTS(SELECT 1 FROM ai_models m JOIN ai_providers p ON m.provider_id=p.id
                WHERE m.enabled=1 AND p.enabled=1 AND m.id=$modelId AND p.id=$providerId
                AND m.updated_at_ms=$modelRevision AND p.updated_at_ms=$providerRevision))
            """, p =>
        {
            p.AddWithValue("$id", id);
            p.AddWithValue("$scope", (object?)scope ?? DBNull.Value);
            p.AddWithValue("$revision", revision);
            p.AddWithValue("$modelId", (object?)target?.ModelId ?? DBNull.Value);
            p.AddWithValue("$providerId", (object?)target?.ProviderId ?? DBNull.Value);
            p.AddWithValue("$modelRevision", (object?)target?.ModelRevision ?? DBNull.Value);
            p.AddWithValue("$providerRevision", (object?)target?.ProviderRevision ?? DBNull.Value);
        }, ct) != 1)
        {
            throw new InvalidOperationException();
        }
        if (scope is not null)
        {
            // 提交期间可能到期, 尚未交给候选适配器时由 finally 释放预占。
            ct.ThrowIfCancellationRequested();
        }
        gate.MarkDispatched();
    }

    /// <summary>
    /// 重启后释放从未派发的成本, 其余保留原预占以供对账
    /// </summary>
    /// <param name="ct">启动取消信号</param>
    /// <returns>恢复的预占数量</returns>
    internal Task<int> RecoverReservationsAsync(CancellationToken ct) => aiDb.ExecuteWriteAsync("""
        UPDATE ai_invocations SET status=CASE WHEN dispatched=0 THEN 'cancelled' ELSE 'unconfirmed' END,
          cost_decimal=CASE WHEN dispatched=0 THEN '0' ELSE cost_decimal END WHERE status='reserved'
        """, cancellationToken: ct);

    /// <summary>
    /// 从受限的上游错误信封提取已知分类, 永远不返回任意字段值或错误正文
    /// </summary>
    /// <param name="content">非成功响应的内容</param>
    /// <param name="ct">调用方取消信号</param>
    /// <returns>固定原因标签, 未识别或无法安全读取时返回 unknown</returns>
    internal static async Task<string> AiRejectionReasonAsync(HttpContent content, CancellationToken ct)
    {
        if (content.Headers.ContentLength is > 8192)
        {
            return "unknown";
        }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(1));
        try
        {
            await content.LoadIntoBufferAsync(8192, deadline.Token);
            using var doc = JsonDocument.Parse(await content.ReadAsByteArrayAsync(deadline.Token));
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("error", out var error) ||
                error.ValueKind != JsonValueKind.Object)
            {
                return "unknown";
            }
            if (error.TryGetProperty("param", out var param) && param.ValueKind == JsonValueKind.String &&
                param.GetString() is "temperature" or "max_tokens" or "max_completion_tokens" or "stream_options" or "messages" or "tools")
            {
                return "param_" + param.GetString();
            }
            if (error.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String &&
                code.GetString() is "invalid_api_key" or "insufficient_quota" or "model_not_found" or "unsupported_country_region_territory" or
                    "rate_limit_exceeded" or "unsupported_parameter" or "unsupported_value" or "context_length_exceeded" or "billing_not_active")
            {
                return code.GetString()!;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or JsonException or InvalidOperationException)
        {
            return "unknown";
        }
        return "unknown";
    }

    /// <summary>
    /// 只根据异常种类和 HTTP 状态生成诊断码, 不读取上游消息, 密钥, 命令行或正文
    /// </summary>
    /// <param name="failure">本次调用的异常</param>
    /// <param name="cancelled">发起方是否已取消请求</param>
    /// <returns>可写入账本和服务日志的固定分类</returns>
    internal static string AiFailureCode(Exception failure, bool cancelled) => failure switch
    {
        HttpRequestException { StatusCode: { } status } => "ai_http_" + ((int)status).ToString(CultureInfo.InvariantCulture),
        HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError } => "ai_dns_failed",
        HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } => "ai_tls_failed",
        HttpRequestException { HttpRequestError: HttpRequestError.ProxyTunnelError } => "ai_proxy_failed",
        HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError } => "ai_connection_failed",
        HttpRequestException => "ai_transport_failed",
        OperationCanceledException when cancelled => "ai_cancelled",
        TimeoutException or OperationCanceledException => "ai_timeout",
        JsonException => "ai_invalid_json",
        InvalidDataException => "ai_invalid_data",
        System.Security.Cryptography.CryptographicException => "ai_credential_failed",
        FormatException or OverflowException => "ai_invalid_format",
        UnauthorizedAccessException => "ai_access_denied",
        System.ComponentModel.Win32Exception => "ai_process_failed",
        EndOfStreamException => "ai_stream_closed",
        IOException => "ai_io_failed",
        InvalidOperationException => "ai_invalid_operation",
        _ => "ai_upstream_failed"
    };

    /// <summary>
    /// 未取得可信回执时保持预占并等待核对, 已结算的调用不再变更
    /// </summary>
    /// <param name="gate">预算凭据</param>
    /// <param name="failureCode">失败时保留的脱敏错误分类</param>
    /// <param name="durationMs">实测调用耗时, 未提供时沿用原值</param>
    /// <returns>状态更新任务</returns>
    internal async Task FinishAiBudgetAsync(AiBudgetGateResult gate, string? failureCode = null, long? durationMs = null)
    {
        try
        {
            if (gate.InvocationId is { } id)
            {
                await aiDb.ExecuteWriteAsync("""
                    UPDATE ai_invocations SET status=CASE WHEN $sent THEN 'unconfirmed' ELSE 'cancelled' END,
                      cost_decimal=CASE WHEN $sent THEN cost_decimal ELSE '0' END,
                      error_message=COALESCE($failure,error_message),duration_ms=COALESCE($duration,duration_ms)
                    WHERE id=$id AND status='reserved'
                    """, p =>
                {
                    p.AddWithValue("$id", id);
                    p.AddWithValue("$sent", gate.Dispatched);
                    p.AddWithValue("$failure", (object?)failureCode ?? DBNull.Value);
                    p.AddWithValue("$duration", (object?)durationMs ?? DBNull.Value);
                });
            }
        }
        finally
        {
            ReleaseAiConcurrency(gate.AcquiredScopes);
        }
    }

    /// <summary>
    /// 释放本次模型调用占用的并发计数槽位
    /// </summary>
    /// <param name="acquiredScopes">已占用的策略范围键集合</param>
    internal void ReleaseAiConcurrency(IReadOnlyList<string> acquiredScopes)
    {
        foreach (var scopeKey in acquiredScopes)
        {
            activeAiConcurrency.AddOrUpdate(scopeKey, 0, (_, existing) => Math.Max(0, existing - 1));
        }
    }

    /// <summary>
    /// 按请求字节上界和策略输出上限预占, 未知计费保留至人工核对
    /// </summary>
    /// <param name="Model">逻辑模型</param>
    /// <param name="Upstream">上游模型</param>
    /// <param name="Kind">计量类型</param>
    /// <param name="InputBytes">输入字节预算</param>
    /// <param name="InputPrice">百万输入单价</param>
    /// <param name="OutputPrice">百万输出单价</param>
    /// <param name="TaskScope">内核核准的任务维度</param>
    /// <param name="FixedMaximum">已配置的单次固定费用上界</param>
    /// <param name="Routing">仅限内核构造的候选路由计量信息</param>
    internal sealed record AiCharge(string Model, string Upstream, string Kind, int InputBytes, string InputPrice, string OutputPrice,
        string? TaskScope = null, decimal? FixedMaximum = null, CandidateReservation? Routing = null)
    {
        /// <summary>
        /// 结合模型价格计算预占金额, 非法报价拒绝调用
        /// </summary>
        /// <param name="limit">输出上限</param>
        /// <returns>本次预占美元金额</returns>
        internal decimal Maximum(int limit) => FixedMaximum ??
            (InputBytes * decimal.Parse(InputPrice, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture) +
            limit * decimal.Parse(OutputPrice, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture)) / 1000000m;
    }

    /// <summary>
    /// 仅向已配置的上游附加密钥
    /// </summary>
    /// <param name="url">模型服务地址</param>
    /// <param name="keyRef">模型服务密钥引用</param>
    /// <param name="body">正文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>处理结果</returns>
    /// <param name="gate">本次预占</param>
    private async Task<HttpResponseMessage> ModelRequest(string url, string? keyRef, JsonObject body, AiBudgetGateResult gate, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        if (!string.IsNullOrWhiteSpace(keyRef))
        {
            var rawToken = await secretVault.TryResolveReferenceAsync(keyRef, null, ct);
            var token = Harbor.Kernel.SystemTools.SecretVaultService.ExtractCredentialField(rawToken, "apiKey", "api_key", "token", "value") ?? throw new InvalidDataException();
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        request.Content = JsonContent.Create(body, KernelJsonContext.Default.JsonObject);
        ct.ThrowIfCancellationRequested();
        await MarkDispatchedAsync(gate, ct);
        return await externalHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
    }

    /// <summary>
    /// 按单行事件格式发送增量并立即刷新
    /// </summary>
    /// <param name="ctx">当前请求上下文</param>
    /// <param name="chunk">单个流式响应片段</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步任务</returns>
    private static async Task SendChunk(HttpContext ctx, HarborSdkAiStreamChunk chunk, CancellationToken ct)
    {
        if (!ctx.Response.HasStarted)
        {
            ctx.Response.ContentType = "text/event-stream";
            ctx.Response.Headers.CacheControl = "no-cache";
            ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpResponseBodyFeature>()?.DisableBuffering();
        }
        await ctx.Response.WriteAsync("data: " + JsonSerializer.Serialize(chunk, KernelJsonContext.Default.HarborSdkAiStreamChunk) + "\n\n", ct);
        await ctx.Response.Body.FlushAsync(ct);
    }

    /// <summary>
    /// 合并流式工具参数片段并保留上游用量
    /// </summary>
    /// <param name="ctx">当前请求上下文</param>
    /// <param name="url">模型服务地址</param>
    /// <param name="keyRef">模型服务密钥引用</param>
    /// <param name="model">调用模型</param>
    /// <param name="input">请求内容</param>
    /// <param name="streaming">是否启用流式输出</param>
    /// <param name="gate">本次预占</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="maxOutputTokenParam">上游输出令牌上限字段名</param>
    /// <returns>处理结果</returns>
    private async Task<(string, UpstreamUsage, IReadOnlyList<HarborSdkAiToolCall>?, string?, bool)> CompleteAsync(
        HttpContext ctx,
        string url,
        string? keyRef,
        string model,
        HarborSdkAiChatRequest input,
        bool streaming,
        AiBudgetGateResult gate,
        CancellationToken ct,
        string maxOutputTokenParam = "max_tokens")
    {
        using var response = await ModelRequest(
            url.TrimEnd('/') + "/chat/completions",
            keyRef,
            ChatBody(model, input, streaming, gate.MaxOutputTokens, maxOutputTokenParam),
            gate,
            ct);
        if (!response.IsSuccessStatusCode)
        {
            var reasonCode = await AiRejectionReasonAsync(response.Content, ct);
            logger.LogWarning("AI chat HTTP {StatusCode}, category {Category}", (int)response.StatusCode, reasonCode);
            response.EnsureSuccessStatusCode();
        }
        var events = response.Content.Headers.ContentType?.MediaType == "text/event-stream";
        var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream);
        var calls = new SortedDictionary<int, HarborSdkAiToolCall>();
        var reply = new StringBuilder();
        var usage = new UpstreamUsage(0, 0);
        string? reason = null;
        do
        {
            JsonNode? data;
            if (events)
            {
                var line = await reader.ReadLineAsync(ct);
                if (line == null || line.Trim() == "data: [DONE]")
                {
                    break;
                }
                if (!line.StartsWith("data:", StringComparison.Ordinal) || line[5..].Trim().Length == 0)
                {
                    continue;
                }
                data = JsonNode.Parse(line[5..]);
            }
            else
            {
                data = await JsonNode.ParseAsync(stream, cancellationToken: ct);
            }
            if (data?["usage"] is JsonObject stats)
            {
                usage = stats.Deserialize(KernelJsonContext.Default.UpstreamUsage) ?? usage;
            }
            if (data?["choices"] is not JsonArray { Count: > 0 } choices)
            {
                continue;
            }
            var choice = choices[0]!;
            var message = choice["message"] ?? choice["delta"];
            reason = choice["finish_reason"]?.ToString() ?? reason;
            if (message?["content"]?.ToString() is { Length: > 0 } text)
            {
                reply.Append(text);
                if (events && streaming)
                {
                    await SendChunk(ctx, new(text), ct);
                }
            }
            if (message?["tool_calls"] is JsonArray tools)
            {
                for (var i = 0; i < tools.Count; i++)
                {
                    var tool = tools[i]!;
                    var index = tool["index"]?.GetValue<int>() ?? i;
                    var current = calls.GetValueOrDefault(index);
                    calls[index] = new(tool["id"]?.ToString() ?? current?.Id ?? "",
                        current?.Name + tool["function"]?["name"]?.ToString(),
                        current?.ArgumentsJson + tool["function"]?["arguments"]?.ToString());
                }
            }
        } while (events);
        if (reply.Length == 0 && calls.Count == 0 && reason == null)
        {
            throw new InvalidDataException();
        }
        return (reply.ToString(), usage, calls.Count == 0 ? null : calls.Values.ToArray(), reason, events && streaming);
    }

    /// <summary>
    /// 调用已配置的向量模型生成嵌入, 未配置模型时显式返回 503 禁止静默伪造向量
    /// </summary>
    /// <param name="ctx">当前请求上下文</param>
    /// <param name="identity">实例身份</param>
    /// <returns>接口响应</returns>
    internal async Task<IResult> Embeddings(HttpContext ctx, HarborSdkContextResponse identity)
    {
        var input = await Input(ctx, Sdk.HarborSdkAiEmbeddingRequest);
        var ct = ctx.RequestAborted;
        if (input.Input is not { Count: > 0 } || input.Input.Any(string.IsNullOrWhiteSpace))
        {
            return Error(ctx, 400, "invalid_request");
        }

        var route = await aiDb.QuerySingleOrDefaultAsync("""
            SELECT m.logical_name,m.upstream_model,p.protocol,p.base_url,p.secret_key_ref,m.input_price_per_1m
            FROM ai_models m JOIN ai_providers p ON p.id=m.provider_id WHERE m.enabled=1 AND p.enabled=1
            AND (($name IS NULL AND m.is_default=1) OR m.logical_name=$name) ORDER BY m.id DESC LIMIT 1
            """, r => new
            {
                Name = r.GetString(0),
                Model = r.GetString(1),
                Protocol = r.GetString(2),
                Url = r.GetString(3),
                Key = r.GetNullableString(4),
                InputPrice = r.GetString(5),
            },
            p => p.AddWithValue("$name", string.IsNullOrWhiteSpace(input.ModelLogicalName) ? DBNull.Value : input.ModelLogicalName), ct);

        if (route is null)
        {
            return Error(ctx, 503, "embedding_model_not_configured");
        }

        var accountId = supervisor.ResolveAttributionAccountId(identity.AppId, ctx.Request.Headers);
        if (route.Protocol == "mock" || route.Url.StartsWith("mock://", StringComparison.OrdinalIgnoreCase))
        {
            return Error(ctx, 503, "embedding_model_not_configured");
        }
        var isLocalCpu = string.Equals(route.Protocol, "local-cpu", StringComparison.OrdinalIgnoreCase);
        string? localModelDir = null;
        if (isLocalCpu)
        {
            localModelDir = ResolveLocalEmbeddingDirectory(route.Url);
            if (localModelDir is null || !Directory.Exists(localModelDir) ||
                !File.Exists(Path.Combine(localModelDir, "manifest.json")))
            {
                return Error(ctx, 503, "local_embedding_model_missing");
            }
        }
        var task = supervisor.BillingTask(identity.AppId, ctx.Request.Headers);
        if (task is null && ctx.Request.Headers.ContainsKey(HarborAppHost.HeaderDelegatedTaskToken))
        {
            return Error(ctx, 403, "ai_budget_required");
        }
        var charge = new AiCharge(route.Name, route.Model, "embeddings",
            input.Input.Sum(text => Encoding.UTF8.GetByteCount(text) + 32), isLocalCpu ? "0" : route.InputPrice, "0", task);
        var gate = await EvaluateAndEnterAiBudgetAsync(identity.AppId, accountId, ct, charge);
        if (!gate.Allowed)
        {
            return Error(ctx, 429, gate.ErrorCode ?? "ai_budget_exceeded");
        }

        try
        {
            float[][] vectors;
            int tokens;
            if (isLocalCpu)
            {
                var engine = GetOrCreateLocalEmbeddingEngine();
                (vectors, tokens) = await engine.EmbedAsync(localModelDir!, input.Input, accountId, ct).ConfigureAwait(false);
            }
            else
            {
                using var response = await ModelRequest(route.Url.TrimEnd('/') + "/embeddings", route.Key, new()
                {
                    ["model"] = route.Model,
                    ["input"] = new JsonArray(input.Input.Select(text => (JsonNode)text).ToArray()),
                }, gate, ct);
                if (!response.IsSuccessStatusCode)
                {
                    return Error(ctx, 502, "ai_upstream_failed");
                }
                var body = await response.Content.ReadFromJsonAsync(KernelJsonContext.Default.JsonObject, ct);
                if (body?["data"] is not JsonArray data || data.Count != input.Input.Count)
                {
                    return Error(ctx, 502, "ai_upstream_failed");
                }
                vectors = new float[data.Count][];
                var dimension = 0;
                foreach (var row in data)
                {
                    if (row is not JsonObject item || item["index"] is not JsonValue number ||
                        !number.TryGetValue<int>(out var index) || index < 0 || index >= vectors.Length ||
                        vectors[index] is not null || item["embedding"] is not JsonArray values ||
                        values.Count is < 1 or > 16384 || dimension != 0 && values.Count != dimension)
                    {
                        return Error(ctx, 502, "ai_upstream_failed");
                    }
                    dimension = values.Count;
                    var vector = values.Deserialize(KernelJsonContext.Default.SingleArray)!;
                    if (!vector.All(float.IsFinite) || !vector.Any(value => value != 0))
                    {
                        return Error(ctx, 502, "ai_upstream_failed");
                    }
                    vectors[index] = vector;
                }
                tokens = body["usage"]?["prompt_tokens"]?.GetValue<int>() ?? 0;
            }

            if (tokens <= 0)
            {
                return Error(ctx, 502, isLocalCpu ? "local_embedding_verification_failed" : "ai_upstream_failed");
            }
            var unitPrice = !isLocalCpu && decimal.TryParse(route.InputPrice, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedPrice) && parsedPrice > 0m
                ? parsedPrice
                : 0m;
            var costDecimal = isLocalCpu ? "0" : (tokens * unitPrice / 1_000_000m).ToString(CultureInfo.InvariantCulture);
            await aiDb.ExecuteWriteAsync("""
                UPDATE ai_invocations SET prompt_tokens=$prompt,cost_decimal=$cost,status='success',error_message=NULL
                WHERE id=$id AND status='reserved'
                """, p =>
            {
                p.AddWithValue("$id", gate.InvocationId!.Value);
                p.AddWithValue("$prompt", tokens);
                p.AddWithValue("$cost", costDecimal);
            }, CancellationToken.None);

            return Results.Json(new HarborSdkAiEmbeddingResponse(route.Name, vectors, tokens),
                Sdk.HarborSdkAiEmbeddingResponse);
        }
        catch (Harbor.Inference.LocalEmbeddingException ex)
        {
            return Error(ctx, ex.ErrorCode == "local_embedding_model_missing" ? 503 : 502, ex.ErrorCode);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or HttpRequestException or IOException ||
            ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            return Error(ctx, 502, "ai_upstream_failed");
        }
        finally
        {
            await FinishAiBudgetAsync(gate);
        }
    }

    /// <summary>
    /// 懒加载端侧 CPU 文本嵌入共享推理池与引擎实例
    /// </summary>
    private Harbor.Inference.LocalTextEmbeddingEngine? localEmbeddingEngine;

    /// <summary>
    /// 保护端侧 CPU 文本嵌入引擎懒加载初始化的互斥锁
    /// </summary>
    private readonly Lock localEmbeddingLock = new();

    /// <summary>
    /// 获取或创建进程级共享的端侧 CPU 文本嵌入引擎
    /// </summary>
    /// <returns>线程安全的本地嵌入引擎实例</returns>
    private Harbor.Inference.LocalTextEmbeddingEngine GetOrCreateLocalEmbeddingEngine()
    {
        lock (localEmbeddingLock)
        {
            return localEmbeddingEngine ??= new Harbor.Inference.LocalTextEmbeddingEngine(
                new Harbor.Inference.CpuInferencePool(maxProcesses: 2, memoryMiB: 512, hardTreeMemoryLimitMiB: 1024));
        }
    }

    /// <summary>
    /// 将 local-cpu 路由地址解析为受控本地模型制品目录绝对路径
    /// </summary>
    /// <param name="rawUrl">路由配置中的模型地址 (file:// 或相对/绝对路径)</param>
    /// <returns>规范化目录路径, 无效时返回空值</returns>
    private string? ResolveLocalEmbeddingDirectory(string rawUrl)
    {
        var trimmed = (rawUrl ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return null;
        }

        string candidate;
        if (trimmed.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) || !uri.IsFile)
            {
                return null;
            }

            candidate = uri.LocalPath;
        }
        else if (Path.IsPathRooted(trimmed))
        {
            candidate = trimmed;
        }
        else
        {
            if (trimmed.Contains("..", StringComparison.Ordinal))
            {
                return null;
            }

            candidate = Path.Combine(options.DataDirectory, "models", trimmed);
        }

        return Path.GetFullPath(candidate);
    }

    /// <summary>
    /// 聚合指定应用与账号的当日 AI 预算使用量, 在途并发与非阻塞 CLI 配额缓存摘要
    /// </summary>
    /// <param name="appId">调用应用标识</param>
    /// <param name="accountId">归属账号标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>脱敏后的只读预算与配额摘要</returns>
    internal async Task<HarborSdkAiBudgetSummaryResponse> BuildAiBudgetSummaryAsync(
        string appId,
        long accountId,
        CancellationToken ct = default)
    {
        var nowUtc = DateTimeOffset.UtcNow;
        var utcDayStartMs = new DateTimeOffset(nowUtc.UtcDateTime.Date, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var candidateScopes = new List<string> { "global", $"app:{appId}" };
        if (accountId > 0)
        {
            candidateScopes.Add($"account:{accountId.ToString(CultureInfo.InvariantCulture)}");
        }

        var scopeSummaries = new List<HarborSdkAiBudgetScopeSummary>(candidateScopes.Count);
        foreach (var scopeKey in candidateScopes)
        {
            var policy = await opsDb.QuerySingleOrDefaultAsync("""
                SELECT scope_key, daily_limit_usd, max_output_tokens, max_concurrency, updated_at_ms
                FROM ai_budget_policies
                WHERE scope_key = $scope;
                """, r => new AiBudgetPolicyRecord(
                    r.GetString(0),
                    r.GetString(1),
                    r.GetInt32(2),
                    r.GetInt32(3),
                    r.GetInt64(4)),
                p => p.AddWithValue("$scope", scopeKey),
                ct).ConfigureAwait(false);
            if (policy is null)
            {
                continue;
            }

            var costs = await aiDb.QueryListAsync("""
                SELECT cost_decimal FROM ai_invocations
                WHERE created_at_ms >= $start
                  AND status IN ('success','reserved','unconfirmed')
                  AND ($scope='global' OR $scope=caller_source OR $scope='account:'||account_id)
                """, row => row.GetString(0), p =>
            {
                p.AddWithValue("$start", utcDayStartMs);
                p.AddWithValue("$scope", scopeKey);
            }, ct).ConfigureAwait(false);
            var spent = SumDecimalStrings(costs);
            var limit = ParseDecimalSafe(policy.DailyLimitUsd);
            var remaining = Math.Max(0m, limit - spent);
            var active = activeAiConcurrency.TryGetValue(scopeKey, out var count) ? Math.Max(0, count) : 0;
            scopeSummaries.Add(new HarborSdkAiBudgetScopeSummary(
                scopeKey,
                limit.ToString("0.######", CultureInfo.InvariantCulture),
                spent.ToString("0.######", CultureInfo.InvariantCulture),
                remaining.ToString("0.######", CultureInfo.InvariantCulture),
                policy.MaxOutputTokens,
                policy.MaxConcurrency,
                active));
        }

        var globalCosts = await aiDb.QueryListAsync("""
            SELECT cost_decimal FROM ai_invocations
            WHERE created_at_ms >= $start
              AND status IN ('success','reserved','unconfirmed')
            """, row => row.GetString(0), p => p.AddWithValue("$start", utcDayStartMs), ct).ConfigureAwait(false);
        var globalSpent = SumDecimalStrings(globalCosts);

        var unconfirmedCount = (int)await aiDb.QueryScalarInt64Async(
            "SELECT count(*) FROM ai_invocations WHERE status = 'unconfirmed';",
            cancellationToken: ct).ConfigureAwait(false);

        var cliQuotas = new List<HarborSdkAiCliQuotaEntry>();
        if (aiCli is not null)
        {
            foreach (var entry in await aiCli.GetCachedQuotasSnapshotAsync(accountId, ct).ConfigureAwait(false))
            {
                var windows = entry.Quotas
                    .Select(w => new HarborSdkAiCliQuotaWindow(w.Label, w.RemainingPercent, w.ResetsAt))
                    .ToArray();
                cliQuotas.Add(new HarborSdkAiCliQuotaEntry(
                    entry.Engine,
                    entry.Available,
                    entry.LoginRequired,
                    entry.AccountType,
                    windows));
            }
        }

        return new HarborSdkAiBudgetSummaryResponse(
            nowUtc.ToUnixTimeMilliseconds(),
            globalSpent.ToString("0.######", CultureInfo.InvariantCulture),
            unconfirmedCount,
            scopeSummaries,
            cliQuotas);
    }

    /// <summary>
    /// 响应 /sdk/v1/ai/budget-summary 请求并返回脱敏预算与配额摘要
    /// </summary>
    /// <param name="ctx">当前请求上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>JSON 汇总响应</returns>
    private async Task<IResult> GetAiBudgetSummaryAsync(HttpContext ctx, HarborSdkContextResponse identity)
    {
        var accountId = supervisor.ResolveAttributionAccountId(identity.AppId, ctx.Request.Headers);
        if (!await CanUseScopedSdkAsync(ctx, identity.AppId, accountId, "ai.invoke").ConfigureAwait(false))
        {
            return Error(ctx, 403, "access_denied");
        }

        var summary = await BuildAiBudgetSummaryAsync(identity.AppId, accountId, ctx.RequestAborted).ConfigureAwait(false);
        return Results.Json(summary, Sdk.HarborSdkAiBudgetSummaryResponse);
    }

    /// <summary>
    /// 安全累加一组十进制金额字符串
    /// </summary>
    /// <param name="values">十进制字符串列表</param>
    /// <returns>累加结果</returns>
    private static decimal SumDecimalStrings(IEnumerable<string> values)
    {
        var total = 0m;
        foreach (var raw in values)
        {
            total += ParseDecimalSafe(raw);
        }

        return total;
    }

    /// <summary>
    /// 按不变区域安全解析十进制金额文本
    /// </summary>
    /// <param name="raw">原始文本</param>
    /// <returns>解析值, 无效时返回零</returns>
    private static decimal ParseDecimalSafe(string? raw) =>
        decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0m;
}
