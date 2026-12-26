using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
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
    internal sealed record AiBudgetGateResult(
        bool Allowed,
        string? ErrorCode,
        int? MaxOutputTokens,
        IReadOnlyList<string> AcquiredScopes);

    /// <summary>
    /// 构造上游消息数组, 保留工具调用标识并按策略夹紧 max_tokens
    /// </summary>
    /// <param name="model">调用模型</param>
    /// <param name="input">请求内容</param>
    /// <param name="streaming">是否启用流式输出</param>
    /// <param name="policyMaxOutputTokens">可选预算策略允许的最大输出 Token 上限</param>
    /// <returns>上游模型请求 JSON 对象</returns>
    internal static JsonObject ChatBody(string model, HarborSdkAiChatRequest input, bool streaming, int? policyMaxOutputTokens = null)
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
            body["max_tokens"] = clampedMaxTokens.Value;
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
    /// 在调用上游模型前核验每日消费预算, 最大并发度并汇总输出 Token 上限策略
    /// </summary>
    /// <param name="appId">调用软件标识</param>
    /// <param name="accountId">归属账号标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>预算评估与并发槽位占用结果</returns>
    internal async Task<AiBudgetGateResult> EvaluateAndEnterAiBudgetAsync(string appId, long accountId, CancellationToken ct)
    {
        var candidateScopes = new List<string> { "global", $"app:{appId}" };
        if (accountId > 0)
        {
            candidateScopes.Add($"account:{accountId.ToString(CultureInfo.InvariantCulture)}");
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

        if (policies.Count == 0)
        {
            return new AiBudgetGateResult(true, null, null, []);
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
            foreach (var policy in policies)
            {
                if (decimal.TryParse(policy.DailyLimitUsd, NumberStyles.Number, CultureInfo.InvariantCulture, out var dailyLimit) &&
                    dailyLimit > 0m)
                {
                    var spentToday = await QueryDailySpendUsdAsync(policy.ScopeKey, appId, accountId, utcDayStartMs, ct).ConfigureAwait(false);
                    if (spentToday >= dailyLimit)
                    {
                        ReleaseAiConcurrency(acquired);
                        return new AiBudgetGateResult(false, "ai_budget_exceeded", maxOutputTokens, []);
                    }
                }
            }

            return new AiBudgetGateResult(true, null, maxOutputTokens, acquired);
        }
        catch
        {
            ReleaseAiConcurrency(acquired);
            throw;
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
    /// 按策略作用范围汇总当日 UTC 窗口内成功调用的精确美元成本
    /// </summary>
    /// <param name="scopeKey">策略作用范围键</param>
    /// <param name="appId">调用软件标识</param>
    /// <param name="accountId">归属账号标识</param>
    /// <param name="dayStartMs">UTC 当日起始毫秒时间戳</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>累计美元消费额</returns>
    private async Task<decimal> QueryDailySpendUsdAsync(string scopeKey, string appId, long accountId, long dayStartMs, CancellationToken ct)
    {
        List<string> costs;
        if (scopeKey == "global")
        {
            costs = await aiDb.QueryListAsync("""
                SELECT cost_decimal FROM ai_invocations
                WHERE created_at_ms >= $start AND status = 'success';
                """, r => r.GetString(0), p => p.AddWithValue("$start", dayStartMs), ct).ConfigureAwait(false);
        }
        else if (scopeKey.StartsWith("app:", StringComparison.Ordinal))
        {
            costs = await aiDb.QueryListAsync("""
                SELECT cost_decimal FROM ai_invocations
                WHERE created_at_ms >= $start AND status = 'success' AND caller_source = $source;
                """, r => r.GetString(0), p =>
            {
                p.AddWithValue("$start", dayStartMs);
                p.AddWithValue("$source", $"app:{appId}");
            }, ct).ConfigureAwait(false);
        }
        else
        {
            costs = await aiDb.QueryListAsync("""
                SELECT cost_decimal FROM ai_invocations
                WHERE created_at_ms >= $start AND status = 'success' AND account_id = $account;
                """, r => r.GetString(0), p =>
            {
                p.AddWithValue("$start", dayStartMs);
                p.AddWithValue("$account", accountId);
            }, ct).ConfigureAwait(false);
        }

        var sum = 0m;
        foreach (var costText in costs)
        {
            if (decimal.TryParse(costText, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) && parsed > 0m)
            {
                sum += parsed;
            }
        }

        return sum;
    }

    /// <summary>
    /// 仅向已配置的上游附加密钥
    /// </summary>
    /// <param name="url">模型服务地址</param>
    /// <param name="keyRef">模型服务密钥引用</param>
    /// <param name="body">正文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>处理结果</returns>
    private async Task<HttpResponseMessage> ModelRequest(string url, string? keyRef, JsonObject body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        if (!string.IsNullOrWhiteSpace(keyRef))
        {
            var rawToken = await secretVault.TryResolveReferenceAsync(keyRef, null, ct);
            var token = Harbor.Kernel.SystemTools.SecretVaultService.ExtractCredentialField(rawToken, "apiKey", "api_key", "token", "value") ?? throw new InvalidDataException();
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        request.Content = JsonContent.Create(body, KernelJsonContext.Default.JsonObject);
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
    /// <param name="policyMaxOutputTokens">可选预算策略最大输出 Token 上限</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>处理结果</returns>
    private async Task<(string, UpstreamUsage, IReadOnlyList<HarborSdkAiToolCall>?, string?, bool)> CompleteAsync(
        HttpContext ctx,
        string url,
        string? keyRef,
        string model,
        HarborSdkAiChatRequest input,
        bool streaming,
        int? policyMaxOutputTokens,
        CancellationToken ct)
    {
        using var response = await ModelRequest(url.TrimEnd('/') + "/chat/completions", keyRef, ChatBody(model, input, streaming, policyMaxOutputTokens), ct);
        response.EnsureSuccessStatusCode();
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
    private async Task<IResult> Embeddings(HttpContext ctx, HarborSdkContextResponse identity)
    {
        var input = await Input(ctx, Sdk.HarborSdkAiEmbeddingRequest);
        var ct = ctx.RequestAborted;
        if (input.Input is not { Count: > 0 })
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
        var gate = await EvaluateAndEnterAiBudgetAsync(identity.AppId, accountId, ct).ConfigureAwait(false);
        if (!gate.Allowed)
        {
            return Error(ctx, 429, gate.ErrorCode ?? "ai_budget_exceeded");
        }

        try
        {
            float[][] vectors;
            int tokens;
            if (route.Protocol == "mock" || route.Url.StartsWith("mock://", StringComparison.OrdinalIgnoreCase))
            {
                vectors = input.Input.Select(text => SHA256.HashData(Encoding.UTF8.GetBytes(text)).Select(b => (b - 127.5f) / 127.5f).ToArray()).ToArray();
                tokens = input.Input.Sum(text => (text.Length + 3) / 4);
            }
            else
            {
                using var response = await ModelRequest(route.Url.TrimEnd('/') + "/embeddings", route.Key, new()
                {
                    ["model"] = route.Model,
                    ["input"] = new JsonArray(input.Input.Select(text => (JsonNode)text).ToArray()),
                }, ct);
                if (!response.IsSuccessStatusCode)
                {
                    return Error(ctx, 502, "ai_upstream_failed");
                }
                var body = await response.Content.ReadFromJsonAsync(KernelJsonContext.Default.JsonObject, ct);
                vectors = body!["data"]!.AsArray().OrderBy(row => row!["index"]?.GetValue<int>())
                    .Select(row => row!["embedding"]!.Deserialize(KernelJsonContext.Default.SingleArray)!).ToArray();
                tokens = body["usage"]?["prompt_tokens"]?.GetValue<int>() ?? 0;
            }

            var unitPrice = decimal.TryParse(route.InputPrice, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedPrice) && parsedPrice > 0m
                ? parsedPrice
                : 0m;
            var costDecimal = (tokens * unitPrice / 1_000_000m).ToString("0.000000", CultureInfo.InvariantCulture);
            await aiDb.ExecuteWriteAsync("""
                INSERT INTO ai_invocations(id,account_id,caller_source,model_logical_name,upstream_model,prompt_tokens,
                    completion_tokens,cost_decimal,duration_ms,status,error_message,created_at_ms)
                VALUES($id,$account,$source,$logical,$upstream,$prompt,0,$cost,0,'success',NULL,$now);
                """, p =>
            {
                p.AddWithValue("$id", Harbor.Sqlite.SnowflakeId.NewId());
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$source", $"app:{identity.AppId}");
                p.AddWithValue("$logical", route.Name);
                p.AddWithValue("$upstream", route.Model);
                p.AddWithValue("$prompt", tokens);
                p.AddWithValue("$cost", costDecimal);
                p.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            }, ct).ConfigureAwait(false);

            return Results.Json(new HarborSdkAiEmbeddingResponse(route.Name, vectors, tokens),
                Sdk.HarborSdkAiEmbeddingResponse);
        }
        finally
        {
            ReleaseAiConcurrency(gate.AcquiredScopes);
        }
    }
}
