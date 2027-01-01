using System.Text.Json;
using System.Text.Json.Nodes;
using Harbor.AppSdk;

namespace Harbor.AiRuntime;

/// <summary>
/// 处理 agy 的 ACP 会话协商和受控双向交互
/// </summary>
internal sealed partial class RuntimeSession
{
    /// <summary>
    /// 只声明客户端实际实现的能力, 文件和终端操作由沙箱约束
    /// </summary>
    /// <param name="rpc">双向协议客户端</param>
    /// <param name="ct">取消信号</param>
    /// <returns>通过版本校验的服务端能力</returns>
    private static async Task<JsonElement> InitializeAcpAsync(AiCliRpcClient rpc, CancellationToken ct)
    {
        var hello = await rpc.RequestAsync("initialize", w => new JsonObject
        {
            ["protocolVersion"] = 1, ["clientCapabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "harbor-ai", ["version"] = "1.3.0" }
        }.WriteTo(w), ct);
        if (hello.GetField("protocolVersion") is not { ValueKind: JsonValueKind.Number } version || version.GetInt32() != 1)
        {
            throw new InvalidDataException("acp_version_unsupported");
        }
        return hello.GetField("agentCapabilities");
    }

    /// <summary>
    /// 不为未声明图片输入的代理启用图片
    /// </summary>
    /// <param name="capabilities">握手中的代理能力</param>
    /// <returns>已支持的输入类型</returns>
    internal static string[] AcpInputs(JsonElement capabilities) =>
        capabilities.GetField("promptCapabilities").GetField("image").ValueKind == JsonValueKind.True ? ["text", "image"] : ["text"];

    /// <summary>
    /// 从握手中提取可执行的会话操作
    /// </summary>
    /// <param name="capabilities">握手中的代理能力</param>
    /// <returns>会话操作白名单</returns>
    internal static string[] AcpOperations(JsonElement capabilities) =>
        new[] { "list", "load", "resume", "fork" }.Where(name =>
            capabilities.GetField("sessionCapabilities").GetField(name).ValueKind == JsonValueKind.Object ||
            name == "load" && capabilities.GetField("loadSession").ValueKind == JsonValueKind.True).ToArray();

    /// <summary>
    /// 应用已声明的模型, 模式和推理档位, 不静默替换用户选择
    /// </summary>
    /// <param name="rpc">当前连接</param>
    /// <param name="id">原生会话编号</param>
    /// <param name="session">创建或恢复响应</param>
    /// <param name="input">已校验的轮次输入</param>
    /// <param name="ct">取消信号</param>
    /// <returns>配置确认任务</returns>
    private static async Task ConfigureAcpAsync(AiCliRpcClient rpc, string id, JsonElement session, JsonObject input, CancellationToken ct)
    {
        var current = session;
        foreach (var name in new[] { "model", "mode", "thought_level" })
        {
            var value = input[name == "thought_level" ? "effort" : name]?.ToString();
            if (string.IsNullOrWhiteSpace(value) || value == "default" && name != "mode")
            {
                continue;
            }
            var option = current.GetItems("configOptions").FirstOrDefault(o => o.GetString("id") == name || o.GetString("category") == name);
            var args = new JsonObject { ["sessionId"] = id };
            if (option.ValueKind == JsonValueKind.Object)
            {
                if (option.GetString("currentValue") == value)
                {
                    continue;
                }
                if (!option.GetItems("options").Any(o => o.GetString("value") == value))
                {
                    throw new InvalidOperationException("acp_unsupported_" + name);
                }
                args["configId"] = option.GetString("id");
                args["value"] = value;
                var changed = await rpc.RequestAsync("session/set_config_option", w => args.WriteTo(w), ct);
                if (changed.GetItems("configOptions").Any())
                {
                    current = changed;
                }
                continue;
            }
            var choices = session.GetField(name + "s");
            if (name == "thought_level" || !choices.GetItems(name == "model" ? "availableModels" : "availableModes")
                .Any(o => (o.GetString(name + "Id") ?? o.GetString("id")) == value))
            {
                throw new InvalidOperationException("acp_unsupported_" + name);
            }
            if (choices.GetString(name == "model" ? "currentModelId" : "currentModeId") != value)
            {
                args[name + "Id"] = value;
                await rpc.RequestAsync("session/set_" + name, w => args.WriteTo(w), ct);
            }
        }
    }

    /// <summary>
    /// 将工作区和洁净室统一为一个 ACP 轮次, 加载历史时不重复输出旧消息
    /// </summary>
    /// <param name="input">内核限定的请求</param>
    /// <param name="emit">应用事件接收器</param>
    /// <param name="ct">取消信号</param>
    /// <returns>原生会话编号及本次用量</returns>
    private async Task<JsonObject> RunAcpAsync(JsonObject input, Func<HarborSdkAiCliTurnEvent, CancellationToken, Task> emit, CancellationToken ct)
    {
        var cwd = input["cwd"]!.ToString();
        var isolated = input["cleanroom"]!.GetValue<bool>();
        var key = isolated ? null : input["key"]?.ToString();
        var thread = isolated ? null : input["thread"]?.ToString();
        var text = input["prompt"]!.ToString();
        if (isolated && input["instructions"]?.ToString() is { Length: > 0 } instructions)
        {
            text = $"<harbor_commander_instructions>\n{instructions.Trim()}\n</harbor_commander_instructions>\n\n{text}";
        }
        var active = false;
        var remaining = 262144;
        var estimated = 0;
        int? used = null;
        int? generated = null;
        LiveTurn? live = null;
        AiCliRpcClient? client = null;
        using var rpc = new AiCliRpcClient(this, async (frame, token) =>
        {
            var args = frame.GetField("params");
            if (frame.TryGetProperty("id", out _))
            {
                if (!active || live is null)
                {
                    await LiveTurn.RejectAsync(client!, frame, token);
                }
                else if (await live.ReceiveAsync(frame, token) is { } request)
                {
                    await emit(request, token);
                }
                return;
            }
            if (!active || frame.GetString("method") != "session/update" || args.GetString("sessionId") != thread)
            {
                return;
            }
            var update = args.GetField("update");
            ExtractReportedTokenUsage(update, ref used, ref generated);
            if (AcpEvent(update, ref remaining) is { } item)
            {
                if (item.Kind == "assistant")
                {
                    estimated += item.Content?.Length ?? 0;
                }
                await emit(item, token);
            }
        }, ct);
        client = rpc;
        var caps = await InitializeAcpAsync(rpc, ct);
        var operations = AcpOperations(caps);
        var servers = new JsonArray();
        if (isolated && input["mcp"]?.ToString() is { } bridge)
        {
            servers.Add((JsonNode)new JsonObject
            {
                ["name"] = bridge, ["command"] = "/run/harbor-mcp/bin/harbor-mcp-bridge",
                ["args"] = new JsonArray("--socket", "/run/harbor-mcp/sock/mcp.sock"), ["env"] = new JsonArray()
            });
        }
        var start = new JsonObject { ["cwd"] = cwd, ["mcpServers"] = servers };
        var method = "session/new";
        if (!string.IsNullOrWhiteSpace(thread))
        {
            await FindAcpSessionAsync(rpc, operations, cwd, thread, ct);
            method = operations.Contains("resume") ? "session/resume" : operations.Contains("load") ? "session/load"
                : throw new InvalidOperationException("acp_resume_unavailable");
            start["sessionId"] = thread;
        }
        var session = await rpc.RequestAsync(method, w => start.WriteTo(w), ct);
        var id = session.GetString("sessionId") ?? thread;
        if (string.IsNullOrWhiteSpace(id) || method != "session/new" && thread != id)
        {
            throw new InvalidDataException("acp_session_mismatch");
        }
        thread = id;
        await ConfigureAcpAsync(rpc, id, session, input, ct);
        var parts = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text });
        if (input["images"] is JsonArray { Count: > 0 } images)
        {
            if (!AcpInputs(caps).Contains("image"))
            {
                throw new InvalidOperationException("acp_image_unavailable");
            }
            foreach (var image in images)
            {
                var part = image!.DeepClone();
                part["type"] = "image";
                parts.Add(part);
            }
        }
        await emit(new("session", ExternalSessionId: id), ct);
        if (key is not null)
        {
            live = new LiveTurn(rpc, input["mode"]?.ToString() != "plan", true) { Target = new(id, "") };
            if (!_activeTurns.TryAdd(key, live))
            {
                throw new InvalidOperationException("duplicate_turn");
            }
        }
        try
        {
            active = true;
            var result = await rpc.RequestAsync("session/prompt", w =>
                new JsonObject { ["sessionId"] = id, ["prompt"] = parts }.WriteTo(w), ct);
            active = false;
            ExtractReportedTokenUsage(result, ref used, ref generated);
            ExtractReportedTokenUsage(result.GetField("_meta").GetField("antigravity").GetField("turnUsage"), ref used, ref generated);
            var reason = result.GetString("stopReason");
            if (reason == "cancelled")
            {
                await emit(new("interrupted"), ct);
            }
            else if (reason != "end_turn")
            {
                throw new InvalidDataException("acp_turn_incomplete");
            }
            return new JsonObject
            {
                ["session"] = id, ["promptTokens"] = used ?? EstimateTokenCount(text),
                ["completionTokens"] = generated ?? (estimated + 3) / 4
            };
        }
        finally
        {
            active = false;
            if (key is not null)
            {
                _activeTurns.TryRemove(key, out _);
            }
        }
    }

    /// <summary>
    /// 将公开的文本, 工具和计划增量映射到统一事件, 不转发协议原始参数
    /// </summary>
    /// <param name="update">会话更新体</param>
    /// <param name="remaining">可展示工具信息剩余字符数</param>
    /// <returns>允许显示的事件或空值</returns>
    internal static HarborSdkAiCliTurnEvent? AcpEvent(JsonElement update, ref int remaining)
    {
        var kind = update.GetString("sessionUpdate");
        if (kind is "agent_message_chunk" or "agent_thought_chunk")
        {
            var text = update.GetField("content").GetString("text");
            return string.IsNullOrEmpty(text) ? null : new(kind == "agent_message_chunk" ? "assistant" : "thinking", text);
        }
        if (remaining <= 0 || kind is not ("tool_call" or "tool_call_update" or "plan" or "usage_update"))
        {
            return null;
        }
        var plan = kind == "plan";
        var title = update.GetString("title") ?? update.GetString("kind") ?? kind;
        var detail = plan ? string.Join("\n", update.GetItems("entries").Take(100).Select(item =>
            $"{item.GetString("status")} · {item.GetString("content")}")) : title;
        var data = new JsonObject
        {
            ["type"] = kind, ["detail"] = detail[..Math.Min(detail.Length, 8192)],
            ["toolCallId"] = update.GetString("toolCallId"), ["status"] = update.GetString("status") ?? (kind == "tool_call" ? "pending" : null)
        };
        if (kind == "usage_update")
        {
            foreach (var field in new[] { "used", "size" })
            {
                if (update.GetField(field) is { ValueKind: JsonValueKind.Number } count && count.TryGetInt64(out var number))
                {
                    data[field] = number;
                }
            }
        }
        var body = data.ToJsonString();
        remaining -= body.Length;
        return remaining < 0 ? null : new("activity", body, kind == "usage_update" ? "context_usage" : title[..Math.Min(128, title.Length)]);
    }
}
