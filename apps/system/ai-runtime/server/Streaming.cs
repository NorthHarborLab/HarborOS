using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Harbor.AppSdk;

namespace Harbor.AiRuntime;

/// <summary>
/// 执行编程引擎协议, 不接触宿主机凭据和进程
/// </summary>
internal sealed partial class RuntimeSession
{
    /// <summary>
    /// 将引擎事件转换为应用原有的流式响应
    /// </summary>
    /// <param name="item">归一化事件</param>
    /// <param name="ct">连接取消信号</param>
    /// <returns>写入任务</returns>
    private Task EmitAsync(HarborSdkAiCliTurnEvent item, CancellationToken ct) =>
        SendAsync(new JsonObject { ["event"] = JsonSerializer.SerializeToNode(item, HarborAppSdkJsonContext.Default.HarborSdkAiCliTurnEvent) }, ct);

    /// <summary>
    /// 在内核指定的隔离策略下处理 Codex 交互轮次
    /// </summary>
    /// <param name="input">经内核校验的输入</param>
    /// <param name="ct">连接取消信号</param>
    /// <returns>用量与会话标识</returns>
    private async Task<JsonObject> CodexTurnAsync(JsonObject input, CancellationToken ct)
    {
        var cwd = input["cwd"]!.ToString();
        var cleanroom = input["cleanroom"]!.GetValue<bool>();
        var model = input["model"]!.ToString();
        var mode = input["mode"]!.ToString();
        var effort = input["effort"]?.ToString();
        var thread = input["thread"]?.ToString();
        var prompt = input["prompt"]!.ToString();
        var instructions = input["instructions"]?.ToString();
        var mcp = input["mcp"]?.ToString();
        var (used, generated, session) = await StreamCodexTurnAsync(cwd, cleanroom, model, mode, effort, thread,
            prompt, instructions, EmitAsync, ct, mcp, input["key"]?.ToString());
        return new JsonObject { ["promptTokens"] = used, ["completionTokens"] = generated, ["session"] = session };
    }

    /// <summary>
    /// 工作区保留原生对话续接, 洁净室仅使用 ACP 和任务范围内的 MCP
    /// </summary>
    /// <param name="input">受信的轮次参数</param>
    /// <param name="ct">取消信号</param>
    /// <returns>模型用量和最新的会话标识</returns>
    private async Task<JsonObject> AgyTurnAsync(JsonObject input, CancellationToken ct)
    {
        var prompt = input["prompt"]!.ToString();
        var (used, generated, session) = input["cleanroom"]!.GetValue<bool>()
            ? await StreamAgyCleanroomTurnAsync(input["cwd"]!.ToString(), input["model"]!.ToString(), prompt,
                input["instructions"]?.ToString(), EmitAsync, ct, input["mcp"]?.ToString())
            : await StreamAgyWorkspaceTurnAsync(input["thread"]?.ToString(), prompt, EmitAsync, ct);
        return new JsonObject { ["promptTokens"] = used, ["completionTokens"] = generated, ["session"] = session };
    }

    /// <summary>
    /// 通过 agy stream-json 运行一轮工作区流式会话并持续推送归一化事件
    /// </summary>
    /// <param name="externalSessionId">可选已有 conversation_id</param>
    /// <param name="prompt">用户输入</param>
    /// <param name="emit">事件推送回调</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>输入输出令牌统计与最新会话标识</returns>
    private async Task<(int PromptTokens, int CompletionTokens, string? ExternalSessionId)> StreamAgyWorkspaceTurnAsync(
        string? externalSessionId,
        string prompt,
        Func<HarborSdkAiCliTurnEvent, CancellationToken, Task> emit,
        CancellationToken ct)
    {
        var streamedAssistant = false;
        var promptTokens = EstimateTokenCount(prompt);
        var completionTokens = 0;
        var latestSessionId = string.IsNullOrWhiteSpace(externalSessionId) ? null : externalSessionId.Trim();

        async Task RecordSessionAsync(string? convId, CancellationToken token)
        {
            if (string.IsNullOrWhiteSpace(convId))
            {
                return;
            }

            var trimmed = convId.Trim();
            if (string.Equals(latestSessionId, trimmed, StringComparison.Ordinal))
            {
                return;
            }

            latestSessionId = trimmed;
            await emit(new HarborSdkAiCliTurnEvent("session", ExternalSessionId: trimmed), token).ConfigureAwait(false);
        }

        async Task HandleLineAsync(string rawLine, CancellationToken token)
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                return;
            }

            if (!line.StartsWith('{'))
            {
                streamedAssistant = true;
                completionTokens += Math.Max(1, line.Length / 4);
                await emit(new HarborSdkAiCliTurnEvent("assistant", Content: line + "\n"), token).ConfigureAwait(false);
                return;
            }

            JsonNode? parsed;
            try
            {
                parsed = JsonNode.Parse(line);
            }
            catch (JsonException)
            {
                streamedAssistant = true;
                await emit(new HarborSdkAiCliTurnEvent("assistant", Content: rawLine + "\n"), token).ConfigureAwait(false);
                return;
            }

            if (parsed is not JsonObject data)
            {
                return;
            }

            await RecordSessionAsync(ReadJsonString(data, "conversation_id", ReadJsonString(data, "session_id")), token).ConfigureAwait(false);
            var kind = ReadJsonString(data, "event", ReadJsonString(data, "type")).ToLowerInvariant();
            if (kind is "init" or "system")
            {
                return;
            }

            if (kind == "step_update")
            {
                var step = data["step_update"] as JsonObject ?? data;
                await RecordSessionAsync(ReadJsonString(step, "conversation_id"), token).ConfigureAwait(false);
                UpdateTokenCounters(step["usage"] as JsonObject, ref promptTokens, ref completionTokens);

                var stepType = ReadJsonString(step, "step_type").ToLowerInvariant();
                var delta = ReadJsonString(step, "text_delta", ReadJsonString(step, "thinking_delta", ReadJsonString(step, "delta")));
                if (stepType is "thought" or "thinking" or "reasoning")
                {
                    if (delta.Length > 0)
                    {
                        await emit(new HarborSdkAiCliTurnEvent("thinking", Content: delta), token).ConfigureAwait(false);
                    }
                }
                else if (stepType is "agent_response" or "assistant" or "message" or "")
                {
                    if (delta.Length > 0)
                    {
                        streamedAssistant = true;
                        completionTokens += Math.Max(1, delta.Length / 4);
                        await emit(new HarborSdkAiCliTurnEvent("assistant", Content: delta), token).ConfigureAwait(false);
                    }
                }
                else if (ReadJsonString(step, "state").Equals("DONE", StringComparison.OrdinalIgnoreCase))
                {
                    var toolLabel = ReadJsonString(step, "tool_name", ReadJsonString(step, "summary", stepType));
                    await emit(new HarborSdkAiCliTurnEvent("tool", Content: toolLabel, ToolName: stepType), token).ConfigureAwait(false);
                }

                return;
            }

            if (kind is "thinking" or "thought" or "reasoning")
            {
                var text = ReadJsonString(data, "thinking", ReadJsonString(data, "text", ReadJsonString(data, "delta", ReadJsonString(data, "content"))));
                if (text.Length > 0)
                {
                    await emit(new HarborSdkAiCliTurnEvent("thinking", Content: text), token).ConfigureAwait(false);
                }

                return;
            }

            if (kind is "assistant" or "assistant_delta" or "message" or "text" or "content_block_delta")
            {
                var text = ReadJsonString(data, "text", ReadJsonString(data, "delta", ReadJsonString(data, "content", ReadJsonString(data, "response"))));
                if (text.Length > 0)
                {
                    streamedAssistant = true;
                    completionTokens += Math.Max(1, text.Length / 4);
                    await emit(new HarborSdkAiCliTurnEvent("assistant", Content: text), token).ConfigureAwait(false);
                }

                return;
            }

            if (kind is "tool" or "tool_call" or "tool_use" or "tool_result" or "step" or "command_result")
            {
                var toolName = ReadJsonString(data, "tool_name", ReadJsonString(data, "tool", ReadJsonString(data, "name", kind)));
                var summary = ReadJsonString(data, "summary", ReadJsonString(data, "output", ReadJsonString(data, "text", toolName)));
                await emit(new HarborSdkAiCliTurnEvent("tool", Content: summary, ToolName: toolName), token).ConfigureAwait(false);
                return;
            }

            if (kind == "error")
            {
                var err = ReadJsonString(data, "error", ReadJsonString(data, "message", line));
                throw new InvalidOperationException(err);
            }

            if (kind == "result")
            {
                var resObj = data["result"] as JsonObject ?? data;
                await RecordSessionAsync(ReadJsonString(resObj, "conversation_id"), token).ConfigureAwait(false);
                UpdateTokenCounters(resObj["usage"] as JsonObject, ref promptTokens, ref completionTokens);

                var status = ReadJsonString(resObj, "status", "SUCCESS");
                var err = ReadJsonString(resObj, "error");
                if (string.Equals(status, "ERROR", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrWhiteSpace(err))
                {
                    throw new InvalidOperationException(string.IsNullOrWhiteSpace(err) ? "agy returned ERROR" : err);
                }

                var finalReply = ReadJsonString(resObj, "response");
                if (!streamedAssistant && finalReply.Length > 0)
                {
                    streamedAssistant = true;
                    completionTokens += Math.Max(1, finalReply.Length / 4);
                    await emit(new HarborSdkAiCliTurnEvent("assistant", Content: finalReply), token).ConfigureAwait(false);
                }
            }
        }

        JsonObject frame;
        while ((frame = await ReadAsync(ct))["line"] is JsonValue line)
        {
            await HandleLineAsync(line.ToString(), ct);
            await SendAsync(new JsonObject { ["next"] = true }, ct);
        }
        var exitCode = frame["code"]!.GetValue<int>();
        var stderr = frame["stderr"]?.ToString();

        if (exitCode != 0 && !streamedAssistant)
        {
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(stderr) ? $"agy exited with code {exitCode}" : stderr);
        }

        return (promptTokens, completionTokens, latestSessionId);
    }

    /// <summary>
    /// 通过 agy acp 洁净室模式流式执行一轮只读推理并拒绝原生写或终端权限请求
    /// </summary>
    /// <param name="rpcCwd">执行器可见的洁净室目录</param>
    /// <param name="model">模型标识</param>
    /// <param name="prompt">用户输入</param>
    /// <param name="systemInstructions">可选统帅洁净室系统指令前缀</param>
    /// <param name="emit">事件推送回调</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="mcpDescriptor">可选洁净室 MCP 桥接挂载描述符</param>
    /// <returns>输入输出令牌统计与会话标识</returns>
    private async Task<(int PromptTokens, int CompletionTokens, string? ExternalSessionId)> StreamAgyCleanroomTurnAsync(
        string rpcCwd,
        string model,
        string prompt,
        string? systemInstructions,
        Func<HarborSdkAiCliTurnEvent, CancellationToken, Task> emit,
        CancellationToken ct,
        string? mcpDescriptor = null)
    {
        int? reportedPrompt = null;
        int? reportedCompletion = null;
        var completionTokens = 0;
        AiCliRpcClient? clientRef = null;
        var effectivePrompt = string.IsNullOrWhiteSpace(systemInstructions)
            ? prompt
            : $"<harbor_commander_instructions>\n{systemInstructions.Trim()}\n</harbor_commander_instructions>\n\n{prompt}";

        using (var rpc = new AiCliRpcClient(this,
            async (frame, token) =>
            {
                var method = frame.GetString("method");
                if (method == "session/request_permission" &&
                    frame.TryGetProperty("id", out var reqId) &&
                    clientRef is not null)
                {
                    await clientRef.SendFrameAsync(w =>
                    {
                        w.WriteStartObject();
                        w.WriteString("jsonrpc", "2.0");
                        w.WritePropertyName("id");
                        reqId.WriteTo(w);
                        w.WriteStartObject("result");
                        w.WriteStartObject("outcome");
                        w.WriteString("outcome", "cancelled");
                        w.WriteEndObject();
                        w.WriteEndObject();
                        w.WriteEndObject();
                    }, token).ConfigureAwait(false);
                    return;
                }

                if (method == "session/update")
                {
                    var update = frame.GetField("params").GetField("update");
                    ExtractReportedTokenUsage(update, ref reportedPrompt, ref reportedCompletion);
                    var kind = update.GetString("sessionUpdate");
                    var text = update.GetField("content").GetString("text") ?? update.GetString("text");
                    if (kind == "agent_thought_chunk" && !string.IsNullOrEmpty(text))
                    {
                        await emit(new HarborSdkAiCliTurnEvent("thinking", Content: text), token).ConfigureAwait(false);
                    }
                    else if (kind == "agent_message_chunk" && !string.IsNullOrEmpty(text))
                    {
                        completionTokens += Math.Max(1, text.Length / 4);
                        await emit(new HarborSdkAiCliTurnEvent("assistant", Content: text), token).ConfigureAwait(false);
                    }
                }
            },
            ct))
        {
            clientRef = rpc;
            _ = await rpc.RequestAsync("initialize", w =>
            {
                w.WriteStartObject();
                w.WriteNumber("protocolVersion", 1);
                w.WriteStartObject("clientCapabilities");
                w.WriteEndObject();
                w.WriteStartObject("clientInfo");
                w.WriteString("name", "harbor-ai");
                w.WriteString("version", "1.0.0");
                w.WriteEndObject();
                w.WriteEndObject();
            }, ct).ConfigureAwait(false);

            var session = await rpc.RequestAsync("session/new", w =>
            {
                w.WriteStartObject();
                w.WriteString("cwd", rpcCwd);
                w.WriteStartArray("mcpServers");
                if (mcpDescriptor is not null)
                {
                    w.WriteStartObject();
                    w.WriteString("name", mcpDescriptor);
                    w.WriteString("command", "/run/harbor-mcp/bin/harbor-mcp-bridge");
                    w.WriteStartArray("args");
                    w.WriteStringValue("--socket");
                    w.WriteStringValue("/run/harbor-mcp/sock/mcp.sock");
                    w.WriteEndArray();
                    w.WriteStartArray("env");
                    w.WriteEndArray();
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }, ct).ConfigureAwait(false);
            var sessionId = session.GetString("sessionId") ?? throw new InvalidOperationException("ACP session missing");
            await emit(new HarborSdkAiCliTurnEvent("session", ExternalSessionId: sessionId), ct).ConfigureAwait(false);

            foreach (var (configId, value) in new[] { ("model", model), ("mode", "plan") })
            {
                if (string.IsNullOrWhiteSpace(value) || string.Equals(value, "default", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var opt = session.GetItems("configOptions").FirstOrDefault(item => item.GetString("id") == configId);
                if (opt.ValueKind != JsonValueKind.Undefined &&
                    opt.GetString("currentValue") != value &&
                    opt.GetItems("options").Any(item => item.GetString("value") == value))
                {
                    session = await rpc.RequestAsync("session/set_config_option", w =>
                    {
                        w.WriteStartObject();
                        w.WriteString("sessionId", sessionId);
                        w.WriteString("configId", configId);
                        w.WriteString("value", value);
                        w.WriteEndObject();
                    }, ct).ConfigureAwait(false);
                }
            }

            var promptResult = await rpc.RequestAsync("session/prompt", w =>
            {
                w.WriteStartObject();
                w.WriteString("sessionId", sessionId);
                w.WriteStartArray("prompt");
                w.WriteStartObject();
                w.WriteString("type", "text");
                w.WriteString("text", effectivePrompt);
                w.WriteEndObject();
                w.WriteEndArray();
                w.WriteEndObject();
            }, ct).ConfigureAwait(false);
            ExtractReportedTokenUsage(promptResult, ref reportedPrompt, ref reportedCompletion);

            var finalPrompt = reportedPrompt is > 0 ? reportedPrompt.Value : EstimateTokenCount(effectivePrompt);
            var finalCompletion = reportedCompletion is > 0 ? reportedCompletion.Value : completionTokens;
            return (finalPrompt, finalCompletion, sessionId);
        }
    }

    /// <summary>
    /// 通过 Codex app-server 双向 JSON-RPC 流式执行工作区或洁净室轮次并支持 thread 续接
    /// </summary>
    /// <param name="rpcCwd">工作区或洁净室目录</param>
    /// <param name="cleanroom">是否处于洁净室隔离态</param>
    /// <param name="model">模型标识</param>
    /// <param name="mode">执行模式</param>
    /// <param name="effort">可选推理强度</param>
    /// <param name="externalSessionId">可选已有 threadId</param>
    /// <param name="prompt">用户输入</param>
    /// <param name="systemInstructions">可选洁净室系统指令覆写</param>
    /// <param name="emit">事件推送回调</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="control">已校验的前台轮次标识</param>
    /// <param name="mcpDescriptor">可选洁净室 MCP 桥接挂载描述符</param>
    /// <returns>输入输出令牌统计与最新线程标识</returns>
    private async Task<(int PromptTokens, int CompletionTokens, string? ExternalSessionId)> StreamCodexTurnAsync(
        string rpcCwd,
        bool cleanroom,
        string model,
        string mode,
        string? effort,
        string? externalSessionId,
        string prompt,
        string? systemInstructions,
        Func<HarborSdkAiCliTurnEvent, CancellationToken, Task> emit,
        CancellationToken ct,
        string? mcpDescriptor,
        string? control)
    {
        var sandbox = cleanroom || mode == "plan" ? "read-only" : "workspace-write";

        var turnDone = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var streamedAssistant = false;
        var streamedThinking = false;
        var promptTokens = EstimateTokenCount(prompt);
        var completionTokens = 0;
        AiCliRpcClient? clientRef = null;
        LiveTurn? live = null;
        var approval = control is not null && mode != "plan" ? "on-request" : "never";
        var outputLeft = 262144;
        var activeThread = "";
        var activeTurn = "";

        using (var rpc = new AiCliRpcClient(this,
            async (frame, token) =>
            {
                var method = frame.GetString("method");
                if (string.IsNullOrWhiteSpace(method))
                {
                    return;
                }

                if (frame.TryGetProperty("id", out var reqId) && clientRef is not null)
                {
                    if (live is null)
                    {
                        await LiveTurn.RejectAsync(clientRef, frame, token);
                    }
                    else if (await live.ReceiveAsync(frame, token) is { } interaction)
                    {
                        await emit(interaction, token);
                    }
                    return;
                }

                var parameters = frame.GetField("params");
                if (parameters.GetString("threadId") is { } tid && activeThread.Length > 0 && tid != activeThread)
                {
                    return;
                }
                if (method == "item/started")
                {
                    var kind = parameters.GetField("item").GetString("type");
                    if (kind == "agentMessage")
                    {
                        streamedAssistant = false;
                    }
                    else if (kind == "reasoning")
                    {
                        streamedThinking = false;
                    }
                }
                if (method == "turn/started")
                {
                    activeTurn = parameters.GetField("turn").GetString("id") ?? "";
                    if (live is not null && activeTurn.Length > 0)
                    {
                        live.Target = new(activeThread, activeTurn);
                    }
                }
                if (control is not null && Activity(method, parameters, ref outputLeft) is { } activity)
                {
                    await emit(activity, token);
                }
                if (method == "item/agentMessage/delta")
                {
                    var delta = parameters.GetString("delta");
                    if (!string.IsNullOrEmpty(delta))
                    {
                        streamedAssistant = true;
                        completionTokens += Math.Max(1, delta.Length / 4);
                        await emit(new HarborSdkAiCliTurnEvent("assistant", Content: delta), token).ConfigureAwait(false);
                    }
                }
                else if (method is "item/reasoning/summaryTextDelta" or "item/reasoning/textDelta")
                {
                    var delta = parameters.GetString("delta");
                    if (!string.IsNullOrEmpty(delta))
                    {
                        streamedThinking = true;
                        await emit(new HarborSdkAiCliTurnEvent("thinking", Content: delta), token).ConfigureAwait(false);
                    }
                }
                else if (method == "item/completed")
                {
                    var item = parameters.GetField("item");
                    var itemType = item.GetString("type");
                    if (itemType == "agentMessage" && !streamedAssistant)
                    {
                        var text = item.GetString("text");
                        if (!string.IsNullOrEmpty(text))
                        {
                            streamedAssistant = true;
                            completionTokens += Math.Max(1, text.Length / 4);
                            await emit(new HarborSdkAiCliTurnEvent("assistant", Content: text), token).ConfigureAwait(false);
                        }
                    }
                    else if (itemType == "reasoning" && !streamedThinking)
                    {
                        var text = item.GetString("text");
                        if (!string.IsNullOrEmpty(text))
                        {
                            streamedThinking = true;
                            await emit(new HarborSdkAiCliTurnEvent("thinking", Content: text), token).ConfigureAwait(false);
                        }
                    }
                    else if (control is null && itemType is "commandExecution" or "fileChange" or "mcpToolCall" or "webSearch")
                    {
                        var label = item.GetString("command")
                            ?? item.GetString("tool")
                            ?? item.GetString("name")
                            ?? itemType;
                        await emit(new HarborSdkAiCliTurnEvent("tool", Content: label, ToolName: itemType), token).ConfigureAwait(false);
                    }
                }
                else if (method == "thread/tokenUsage/updated")
                {
                    var total = parameters.GetField("tokenUsage").GetField("total");
                    if (total.ValueKind == JsonValueKind.Object)
                    {
                        if (total.TryGetProperty("inputTokens", out var inpEl) && inpEl.TryGetInt32(out var inp) && inp > 0)
                        {
                            promptTokens = inp;
                        }

                        if (total.TryGetProperty("outputTokens", out var outEl) && outEl.TryGetInt32(out var outp) && outp > 0)
                        {
                            completionTokens = outp;
                        }
                    }
                }
                else if (method == "turn/completed")
                {
                    var turn = parameters.GetField("turn");
                    if (activeTurn.Length > 0 && turn.GetString("id") is { } completed && completed != activeTurn)
                    {
                        return;
                    }
                    var status = turn.GetString("status") ?? "completed";
                    if (status is "failed" or "error")
                    {
                        var message = turn.GetField("error").GetString("message") ?? "Codex turn failed";
                        turnDone.TrySetException(new InvalidOperationException(message));
                    }
                    else
                    {
                        turnDone.TrySetResult(status);
                    }
                }
            },
            ct))
        {
            clientRef = rpc;
            await InitializeCodexAsync(rpc, ct).ConfigureAwait(false);

            if (control is not null)
            {
                live = new LiveTurn(rpc, mode != "plan");
                if (!_activeTurns.TryAdd(control, live))
                {
                    throw new InvalidOperationException("Repeated control id");
                }
            }
            try
            {
                void WriteThreadStartParams(Utf8JsonWriter w)
                {
                    w.WriteStartObject();
                    w.WriteString("cwd", rpcCwd);
                    w.WriteString("sandbox", sandbox);
                    w.WriteString("approvalPolicy", approval);
                    if (cleanroom)
                    {
                        w.WriteBoolean("ephemeral", true);
                    }

                    if (!string.IsNullOrWhiteSpace(model) && !string.Equals(model, "default", StringComparison.OrdinalIgnoreCase))
                    {
                        w.WriteString("model", model);
                    }

                    if (cleanroom && !string.IsNullOrWhiteSpace(systemInstructions))
                    {
                        w.WriteString("developerInstructions", systemInstructions.Trim());
                    }

                    w.WriteEndObject();
                }

                JsonElement threadResp;
                if (!cleanroom && !string.IsNullOrWhiteSpace(externalSessionId))
                {
                    try
                    {
                        var resumeId = externalSessionId.Trim();
                        if (control is not null)
                        {
                            var existing = await rpc.RequestAsync("thread/read", w =>
                            {
                                w.WriteStartObject();
                                w.WriteString("threadId", resumeId);
                                w.WriteBoolean("includeTurns", false);
                                w.WriteEndObject();
                            }, ct);
                            var original = existing.GetField("thread");
                            if (original.GetString("id") != resumeId || original.GetString("cwd") != rpcCwd)
                            {
                                throw new InvalidOperationException("Thread workspace changed");
                            }
                        }
                        threadResp = await rpc.RequestAsync("thread/resume", w =>
                        {
                            w.WriteStartObject();
                            w.WriteString("threadId", resumeId);
                            w.WriteString("cwd", rpcCwd);
                            w.WriteString("sandbox", sandbox);
                            w.WriteString("approvalPolicy", approval);
                            w.WriteEndObject();
                        }, ct).ConfigureAwait(false);
                    }
                    catch (InvalidOperationException) when (control is null)
                    {
                        threadResp = await rpc.RequestAsync("thread/start", WriteThreadStartParams, ct).ConfigureAwait(false);
                    }
                }
                else
                {
                    threadResp = await rpc.RequestAsync("thread/start", WriteThreadStartParams, ct).ConfigureAwait(false);
                }

                var threadId = threadResp.GetField("thread").GetString("id") ?? threadResp.GetString("threadId");
                if (string.IsNullOrWhiteSpace(threadId))
                {
                    throw new InvalidOperationException("Codex did not return threadId");
                }

                activeThread = threadId;
                await emit(new HarborSdkAiCliTurnEvent("session", ExternalSessionId: threadId), ct).ConfigureAwait(false);

                var normalizedEffort = (effort ?? "medium").Trim().ToLowerInvariant();
                if (normalizedEffort == "max")
                {
                    normalizedEffort = "xhigh";
                }

                var compact = control is not null && prompt == "/compact" && externalSessionId is not null;
                var start = await rpc.RequestAsync(compact ? "thread/compact/start" : "turn/start", w =>
                {
                    w.WriteStartObject();
                    w.WriteString("threadId", threadId);
                    if (compact)
                    {
                        w.WriteEndObject();
                        return;
                    }
                    w.WriteString("cwd", rpcCwd);
                    w.WriteString("approvalPolicy", approval);
                    if (normalizedEffort is "minimal" or "low" or "medium" or "high" or "xhigh")
                    {
                        w.WriteString("effort", normalizedEffort);
                    }

                    if (!string.IsNullOrWhiteSpace(model) && !string.Equals(model, "default", StringComparison.OrdinalIgnoreCase))
                    {
                        w.WriteString("model", model);
                    }

                    w.WriteStartArray("input");
                    w.WriteStartObject();
                    w.WriteString("type", "text");
                    w.WriteString("text", prompt);
                    w.WriteStartArray("text_elements");
                    w.WriteEndArray();
                    w.WriteEndObject();
                    w.WriteEndArray();
                    w.WriteEndObject();
                }, ct).ConfigureAwait(false);

                if (live is not null && (start.GetField("turn").GetString("id") ?? start.GetString("turnId")) is { } started)
                {
                    live.Target = new(threadId, started);
                }
                using (ct.Register(() => turnDone.TrySetCanceled(ct)))
                {
                    await Task.WhenAny(turnDone.Task, rpc.Completion);
                    if (!turnDone.Task.IsCompleted)
                    {
                        throw new InvalidOperationException("Codex stream ended before completion");
                    }
                    if (await turnDone.Task.ConfigureAwait(false) == "interrupted")
                    {
                        await emit(new HarborSdkAiCliTurnEvent("interrupted"), ct);
                    }
                }

                return (promptTokens, completionTokens, threadId);
            }
            finally
            {
                if (control is not null)
                {
                    _activeTurns.TryRemove(control, out _);
                }
            }
        }
    }

    /// <summary>
    /// 从 JsonObject 读取指定键的字符串值并在缺失时返回回退文本
    /// </summary>
    /// <param name="obj">源 JSON 对象</param>
    /// <param name="key">字段名</param>
    /// <param name="fallback">缺省回退值</param>
    /// <returns>字符串值</returns>
    private static string ReadJsonString(JsonObject obj, string key, string fallback = "")
    {
        if (obj[key] is JsonValue val && val.TryGetValue<string>(out var text) && text is not null)
        {
            return text;
        }

        return fallback;
    }

    /// <summary>
    /// 从用量对象中提取有效的输入输出令牌计数并覆盖估算值
    /// </summary>
    /// <param name="usage">可选用量 JSON 对象</param>
    /// <param name="promptTokens">输入令牌计数器</param>
    /// <param name="completionTokens">输出令牌计数器</param>
    private static void UpdateTokenCounters(JsonObject? usage, ref int promptTokens, ref int completionTokens)
    {
        if (usage is null)
        {
            return;
        }

        if (usage["input_tokens"] is JsonValue inpVal && inpVal.TryGetValue<int>(out var inp) && inp > 0)
        {
            promptTokens = inp;
        }

        if (usage["output_tokens"] is JsonValue outVal && outVal.TryGetValue<int>(out var outp) && outp > 0)
        {
            completionTokens = outp;
        }
    }
}
