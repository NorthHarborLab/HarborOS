using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.AiRuntime;

/// <summary>
/// 为工作台生成有界工具活动, 省略工具参数与认证信息
/// </summary>
internal sealed partial class RuntimeSession
{
    /// <summary>
    /// 过滤可展示的进度, 差异, 计划和用量事件, 按轮次限制累计输出
    /// </summary>
    /// <param name="method">App Server 通知方法</param>
    /// <param name="args">通知参数</param>
    /// <param name="remaining">剩余可输出文本字符数</param>
    /// <returns>归一化事件或不展示时的空值</returns>
    internal static MistyBerrySdkAiCliTurnEvent? Activity(string method, JsonElement args, ref int remaining)
    {
        var item = args.GetField("item");
        var type = item.GetString("type") ?? method;
        var data = new JsonObject { ["method"] = method, ["itemId"] = item.GetString("id") ?? args.GetString("itemId") };
        string? detail;
        switch (method)
        {
            case "thread/tokenUsage/updated":
                var usage = args.GetField("tokenUsage");
                if (usage.ValueKind != JsonValueKind.Object)
                {
                    return null;
                }
                type = "usage_update";
                foreach (var field in new[] { "total", "last", "modelContextWindow" })
                {
                    if (usage.GetField(field) is { ValueKind: JsonValueKind.Object or JsonValueKind.Number } value)
                    {
                        data[field == "modelContextWindow" ? "size" : field] = JsonNode.Parse(value.GetRawText());
                    }
                }
                detail = "Tokens";
                break;
            case "turn/plan/updated":
                var steps = new JsonArray();
                if (args.GetField("plan") is { ValueKind: JsonValueKind.Array } plan)
                {
                    foreach (var step in plan.EnumerateArray().Take(100))
                    {
                        var text = step.GetString("step") ?? "";
                        steps.Add((JsonNode)new JsonObject { ["content"] = text[..Math.Min(text.Length, 512)], ["status"] = step.GetString("status") });
                    }
                }
                data["entries"] = steps;
                detail = args.GetString("explanation") ?? "Plan";
                break;
            case "turn/diff/updated":
                detail = args.GetString("diff");
                break;
            case "item/commandExecution/outputDelta" or "item/fileChange/outputDelta" or "item/plan/delta":
                detail = args.GetString("delta");
                break;
            case "item/mcpToolCall/progress":
                detail = args.GetString("message");
                break;
            case "item/started" or "item/completed":
                if (type == "contextCompaction")
                {
                    type = method == "item/started" ? "dev.history.compacting" : "dev.history.compacted";
                    detail = type;
                    break;
                }
                if (type is not ("commandExecution" or "fileChange" or "mcpToolCall" or "webSearch" or "collabAgentToolCall" or "dynamicToolCall"))
                {
                    return null;
                }
                foreach (var key in new[] { "command", "status", "exitCode", "durationMs", "server", "tool", "query", "changes" })
                {
                    var value = item.GetField(key);
                    if (value.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.Array && value.GetRawText().Length <= 16384)
                    {
                        data[key] = JsonNode.Parse(value.GetRawText());
                    }
                }
                detail = item.GetString("aggregatedOutput");
                if (string.IsNullOrEmpty(detail))
                {
                    detail = item.GetString("command") ?? item.GetString("tool") ?? item.GetString("query") ?? type;
                }
                break;
            default:
                return null;
        }
        if (remaining <= 0 || string.IsNullOrEmpty(detail))
        {
            return null;
        }
        var limit = Math.Min(16384, remaining);
        if (detail.Length > limit)
        {
            detail = detail[..limit] + "…";
            data["truncated"] = true;
        }
        data["detail"] = detail;
        data["type"] = type;
        if (method == "turn/plan/updated")
        {
            data["explanation"] = detail;
        }
        var content = data.ToJsonString();
        remaining -= content.Length;
        return new MistyBerrySdkAiCliTurnEvent("activity", content, type);
    }
}
