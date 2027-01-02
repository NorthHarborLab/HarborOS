using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.AiRuntime;

/// <summary>
/// 编解码兼容对话协议, 密钥和目标地址始终留在内核
/// </summary>
internal sealed partial class RuntimeSession
{
    /// <summary>
    /// 生成上游消息与工具定义
    /// </summary>
    /// <param name="input">原有应用请求</param>
    /// <returns>待内核附加路由和限额的请求体</returns>
    internal static JsonObject ChatMessages(MistyBerrySdkAiChatRequest input)
    {
        var messages = new JsonArray();
        if (!string.IsNullOrWhiteSpace(input.SystemPrompt))
        {
            messages.Add((JsonNode)new JsonObject { ["role"] = "system", ["content"] = input.SystemPrompt });
        }
        foreach (var message in input.Messages ?? [])
        {
            var item = new JsonObject { ["role"] = message.Role, ["content"] = message.Content };
            if (message.Images is { Count: > 0 } images)
            {
                if (message.Role != "user" || !MistyBerrySdkAiImage.Valid(images))
                {
                    throw new InvalidDataException();
                }
                var parts = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = message.Content });
                foreach (var image in images)
                {
                    parts.Add((JsonNode)new JsonObject
                    {
                        ["type"] = "image_url",
                        ["image_url"] = new JsonObject { ["url"] = $"data:{image.MimeType};base64,{image.Data}" }
                    });
                }
                item["content"] = parts;
            }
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
        var body = new JsonObject { ["messages"] = messages };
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
    /// 合并普通或事件流响应中的增量, 工具参数及用量
    /// </summary>
    /// <param name="command">仅包含消息和可选工具的请求</param>
    /// <param name="ct">连接断开信号</param>
    /// <returns>回复与结构化用量</returns>
    private async Task<JsonObject> ChatAsync(JsonObject command, CancellationToken ct)
    {
        var input = command["request"].Deserialize(MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiChatRequest) ?? throw new ArgumentException();
        await SendAsync(new JsonObject { ["post"] = ChatMessages(input) }, ct);
        var calls = new SortedDictionary<int, MistyBerrySdkAiToolCall>();
        var reply = new StringBuilder();
        JsonObject? usage = null;
        string? reason = null;
        string? delta = null;
        var more = false;
        var finished = false;
        do
        {
            if (more)
            {
                await SendAsync(new JsonObject { ["next"] = true, ["delta"] = delta }, ct);
                delta = null;
            }
            var packet = await ReadAsync(ct);
            more = packet["events"]!.GetValue<bool>();
            var raw = packet["data"]?.ToString();
            if (raw is null || (more && raw.Trim() == "data: [DONE]"))
            {
                finished = raw is not null;
                break;
            }
            if (more && (!raw.StartsWith("data:", StringComparison.Ordinal) || raw[5..].Trim().Length == 0))
            {
                continue;
            }
            var data = JsonNode.Parse(more ? raw[5..] : raw);
            if (data?["error"] != null)
            {
                throw new InvalidDataException("upstream_error");
            }
            if (data?["usage"] is JsonObject stats)
            {
                usage = stats;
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
                delta = text;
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
        } while (more);

        if (more && !finished && reason is null || reason is "error" or "length" or "content_filter" ||
            reply.Length == 0 && calls.Count == 0 && reason == null)
        {
            throw new InvalidDataException();
        }
        var toolsResult = new JsonArray();
        foreach (var tool in calls.Values)
        {
            toolsResult.Add((JsonNode)new JsonObject { ["id"] = tool.Id, ["name"] = tool.Name, ["arguments"] = tool.ArgumentsJson });
        }
        return new JsonObject
        {
            ["text"] = reply.ToString(), ["calls"] = toolsResult, ["reason"] = reason,
            ["promptTokens"] = usage?["prompt_tokens"]?.GetValue<int>(),
            ["completionTokens"] = usage?["completion_tokens"]?.GetValue<int>()
        };
    }
}
