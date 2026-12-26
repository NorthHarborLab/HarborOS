using Harbor.AppSdk;
using Harbor.Kernel.Contracts;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Harbor.Kernel.Packages;

/// <summary>
/// 将应用多轮对话契约转换为模型服务协议
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 构造上游消息数组并保留工具调用标识
    /// </summary>
    /// <param name="model">调用模型</param>
    /// <param name="input">请求内容</param>
    /// <param name="streaming">是否启用流式输出</param>
    /// <returns>处理结果</returns>
    private static JsonObject ChatBody(string model, HarborSdkAiChatRequest input, bool streaming)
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
        if (input.Temperature.HasValue)
        {
            body["temperature"] = input.Temperature;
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
    /// <param name="ct">取消令牌</param>
    /// <returns>处理结果</returns>
    private async Task<(string, UpstreamUsage, IReadOnlyList<HarborSdkAiToolCall>?, string?, bool)> CompleteAsync(
        HttpContext ctx, string url, string? keyRef, string model, HarborSdkAiChatRequest input, bool streaming, CancellationToken ct)
    {
        using var response = await ModelRequest(url.TrimEnd('/') + "/chat/completions", keyRef, ChatBody(model, input, streaming), ct);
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
    /// 使用向量接口或可重复的本地模拟向量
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
            SELECT m.logical_name,m.upstream_model,p.protocol,p.base_url,p.secret_key_ref
            FROM ai_models m JOIN ai_providers p ON p.id=m.provider_id WHERE m.enabled=1 AND p.enabled=1
            AND (($name IS NULL AND m.is_default=1) OR m.logical_name=$name) ORDER BY m.id DESC LIMIT 1
            """, r => new { Name = r.GetString(0), Model = r.GetString(1), Protocol = r.GetString(2),
                Url = r.GetString(3), Key = r.GetNullableString(4) },
            p => p.AddWithValue("$name", (object?)input.ModelLogicalName ?? DBNull.Value), ct);
        float[][] vectors;
        int tokens;
        if (route == null || route.Protocol == "mock" || route.Url.StartsWith("mock://", StringComparison.OrdinalIgnoreCase))
        {
            vectors = input.Input.Select(text => SHA256.HashData(Encoding.UTF8.GetBytes(text)).Select(b => (b - 127.5f) / 127.5f).ToArray()).ToArray();
            tokens = input.Input.Sum(text => (text.Length + 3) / 4);
        }
        else
        {
            using var response = await ModelRequest(route.Url.TrimEnd('/') + "/embeddings", route.Key, new()
            {
                ["model"] = route.Model, ["input"] = new JsonArray(input.Input.Select(text => (JsonNode)text).ToArray())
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
        return Results.Json(new HarborSdkAiEmbeddingResponse(route?.Name ?? input.ModelLogicalName ?? "mock", vectors, tokens),
            Sdk.HarborSdkAiEmbeddingResponse);
    }
}
