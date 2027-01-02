using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.AiRuntime;

/// <summary>
/// 使用本机工作区身份发现原生历史及 MCP 工具, 仅透传界面需要的字段
/// </summary>
internal sealed partial class RuntimeSession
{
    /// <summary>
    /// 生成工具及对话预览的乐观并发版本
    /// </summary>
    /// <param name="value">已过滤的稳定文本</param>
    /// <returns>十六进制版本标识</returns>
    private static string CatalogRevision(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    /// <summary>
    /// 提取同目录线程的基本信息, 隐藏会话文件路径和模型配置
    /// </summary>
    /// <param name="thread">原生线程对象</param>
    /// <param name="root">已授权目录</param>
    /// <returns>标题, 时间和线程编号</returns>
    private static JsonObject HistoryEntry(JsonElement thread, string root)
    {
        if (thread.GetString("cwd") != root || string.IsNullOrWhiteSpace(thread.GetString("id")))
        {
            throw new UnauthorizedAccessException();
        }
        var title = thread.GetString("name") ?? thread.GetString("preview") ?? "";
        return new JsonObject
        {
            ["externalId"] = thread.GetString("id"),
            ["title"] = string.IsNullOrWhiteSpace(title) ? "Codex" : title[..Math.Min(title.Length, 120)],
            ["updatedAt"] = thread.GetField("updatedAt") is { ValueKind: JsonValueKind.Number } stamp &&
                stamp.TryGetInt64(out var seconds) ? DateTimeOffset.FromUnixTimeSeconds(seconds).ToString("O") : null
        };
    }

    /// <summary>
    /// 提取有限对话文本, 不向应用返回命令, 推理和工具参数
    /// </summary>
    /// <param name="thread">含轮次的原生线程</param>
    /// <param name="root">已授权目录</param>
    /// <returns>可检查版本的预览</returns>
    internal static JsonObject HistoryPreview(JsonElement thread, string root)
    {
        var entry = HistoryEntry(thread, root);
        var rows = new JsonArray();
        var remaining = 128000;
        var truncated = false;
        var turns = thread.GetField("turns");
        if (turns.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException();
        }
        foreach (var turn in turns.EnumerateArray())
        {
            if (turn.GetString("status") == "inProgress")
            {
                throw new InvalidOperationException();
            }
            var items = turn.GetField("items");
            if (items.ValueKind != JsonValueKind.Array)
            {
                continue;
            }
            foreach (var item in items.EnumerateArray())
            {
                var type = item.GetString("type");
                var text = type switch
                {
                    "agentMessage" => item.GetString("text"),
                    "userMessage" when item.GetField("content") is { ValueKind: JsonValueKind.Array } parts =>
                        string.Join("\n", parts.EnumerateArray().Where(x => x.GetString("type") == "text").Select(x => x.GetString("text"))),
                    _ => null
                };
                if (string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }
                if (rows.Count >= 500 || remaining <= 0)
                {
                    truncated = true;
                    continue;
                }
                truncated |= text.Length > remaining;
                var fragment = text[..Math.Min(text.Length, remaining)];
                remaining -= fragment.Length;
                rows.Add((JsonNode)new JsonObject { ["role"] = type == "userMessage" ? "user" : "assistant", ["text"] = fragment, ["turnId"] = turn.GetString("id") });
            }
        }
        return new JsonObject
        {
            ["entry"] = entry, ["messages"] = rows, ["truncated"] = truncated,
            ["revision"] = CatalogRevision(entry.ToJsonString() + turns.GetRawText()),
            ["canLoad"] = true, ["canFork"] = true
        };
    }

    /// <summary>
    /// 分页查询 MCP 工具, 不传输环境变量, URL 或服务认证配置
    /// </summary>
    /// <param name="rpc">已握手的工作区客户端</param>
    /// <param name="ct">查询超时或取消</param>
    /// <returns>带服务前缀和版本的工具目录</returns>
    private static async Task<JsonObject> McpToolsAsync(AiCliRpcClient rpc, CancellationToken ct)
    {
        var tools = new JsonArray();
        string? cursor = null;
        for (var page = 0; page < 10; page++)
        {
            var response = await rpc.RequestAsync("mcpServerStatus/list", w =>
            {
                w.WriteStartObject();
                w.WriteNumber("limit", 50);
                w.WriteString("detail", "toolsAndAuthOnly");
                w.WriteString("cursor", cursor);
                w.WriteEndObject();
            }, ct);
            foreach (var server in response.GetField("data").EnumerateArray())
            {
                if (server.GetField("tools") is not { ValueKind: JsonValueKind.Object } definitions)
                {
                    continue;
                }
                foreach (var tool in definitions.EnumerateObject())
                {
                    var name = server.GetString("name") + "/" + tool.Name;
                    var description = tool.Value.GetString("description") ?? "";
                    if (name.Length <= 256 && !name.Any(char.IsControl))
                    {
                        tools.Add((JsonNode)new JsonObject { ["name"] = name, ["description"] = description[..Math.Min(description.Length, 512)],
                            ["revision"] = CatalogRevision(name + tool.Value.GetRawText()) });
                    }
                    if (tools.Count >= 500)
                    {
                        break;
                    }
                }
                if (tools.Count >= 500)
                {
                    break;
                }
            }
            cursor = response.GetString("nextCursor");
            if (string.IsNullOrEmpty(cursor) || tools.Count >= 500)
            {
                break;
            }
        }
        return new JsonObject { ["items"] = tools };
    }

    /// <summary>
    /// 只执行目录白名单方法, 校验线程所属目录后才允许分叉或归档
    /// </summary>
    /// <param name="command">已核验的工作区与操作参数</param>
    /// <param name="ct">前台请求超时或取消</param>
    /// <returns>受限的历史或工具结果</returns>
    private async Task<JsonObject> CodexCatalogAsync(JsonObject command, CancellationToken ct)
    {
        var root = command["cwd"]!.ToString();
        var input = command["request"].Deserialize(MistyBerryAppSdkJsonContext.Default.MistyBerrySdkCodexRequest) ?? throw new ArgumentException();
        using (var rpc = new AiCliRpcClient(this, null, ct))
        {
            await InitializeCodexAsync(rpc, ct);
            if (input.Action == "tools")
            {
                return await McpToolsAsync(rpc, ct);
            }
            if (input.Action is "list" or "archived")
            {
                var page = await rpc.RequestAsync("thread/list", w =>
                {
                    w.WriteStartObject();
                    w.WriteString("cwd", root);
                    w.WriteString("cursor", input.Text);
                    w.WriteNumber("limit", 30);
                    w.WriteBoolean("archived", input.Action == "archived");
                    w.WriteBoolean("currentAccountOnly", true);
                    w.WriteEndObject();
                }, ct);
                var items = new JsonArray();
                foreach (var thread in page.GetField("data").EnumerateArray())
                {
                    if (thread.GetString("cwd") == root)
                    {
                        items.Add((JsonNode)HistoryEntry(thread, root));
                    }
                }
                return new JsonObject { ["items"] = items, ["nextCursor"] = page.GetString("nextCursor"), ["canFork"] = true, ["canLoad"] = true };
            }
            ArgumentException.ThrowIfNullOrWhiteSpace(input.ThreadId);
            var result = await rpc.RequestAsync("thread/read", w =>
            {
                w.WriteStartObject();
                w.WriteString("threadId", input.ThreadId);
                w.WriteBoolean("includeTurns", true);
                w.WriteEndObject();
            }, ct);
            var original = result.GetField("thread");
            var preview = HistoryPreview(original, root);
            if (original.GetString("id") != input.ThreadId)
            {
                throw new UnauthorizedAccessException();
            }
            if (input.Action == "read")
            {
                return preview;
            }
            if (input.Revision != preview["revision"]!.ToString() || input.Action is not ("fork" or "archive" or "unarchive"))
            {
                throw new InvalidOperationException();
            }
            if (input.ThroughTurnId is { } point && !original.GetField("turns").EnumerateArray().Any(t => t.GetString("id") == point))
            {
                throw new ArgumentException();
            }
            var changed = await rpc.RequestAsync("thread/" + input.Action, w =>
            {
                w.WriteStartObject();
                w.WriteString("threadId", input.ThreadId);
                if (input.Action == "fork")
                {
                    w.WriteString("cwd", root);
                    w.WriteString("sandbox", "read-only");
                    w.WriteString("approvalPolicy", "never");
                    if (input.ThroughTurnId is not null)
                    {
                        w.WriteString("lastTurnId", input.ThroughTurnId);
                    }
                }
                w.WriteEndObject();
            }, ct);
            return input.Action == "fork" ? HistoryPreview(changed.GetField("thread"), root) : new JsonObject();
        }
    }
}
