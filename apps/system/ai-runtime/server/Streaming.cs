using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.AiRuntime;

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
    private Task EmitAsync(MistyBerrySdkAiCliTurnEvent item, CancellationToken ct) =>
        SendAsync(new JsonObject { ["event"] = JsonSerializer.SerializeToNode(item, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiCliTurnEvent) }, ct);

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
        var (used, generated, session, cost) = await StreamCodexTurnAsync(cwd, cleanroom, model, mode, effort, thread,
            prompt, instructions, EmitAsync, ct, mcp, input["key"]?.ToString(), input["images"] as JsonArray);
        return new JsonObject { ["promptTokens"] = used, ["completionTokens"] = generated, ["session"] = session, ["costDecimal"] = cost };
    }

    /// <summary>
    /// 工作区保留原生对话续接, 洁净室仅使用 ACP 和任务范围内的 MCP
    /// </summary>
    /// <param name="input">受信的轮次参数</param>
    /// <param name="ct">取消信号</param>
    /// <returns>模型用量和最新的会话标识</returns>
    private Task<JsonObject> AcpTurnAsync(JsonObject input, CancellationToken ct) =>
        RunAcpAsync(input, EmitAsync, ct);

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
    /// <param name="images">内联图片列表</param>
    /// <param name="control">已校验的前台轮次标识</param>
    /// <param name="mcpDescriptor">可选洁净室 MCP 桥接挂载描述符</param>
    /// <returns>输入输出令牌统计与最新线程标识</returns>
    private async Task<(int PromptTokens, int CompletionTokens, string? ExternalSessionId, string? Cost)> StreamCodexTurnAsync(
        string rpcCwd,
        bool cleanroom,
        string model,
        string mode,
        string? effort,
        string? externalSessionId,
        string prompt,
        string? systemInstructions,
        Func<MistyBerrySdkAiCliTurnEvent, CancellationToken, Task> emit,
        CancellationToken ct,
        string? mcpDescriptor,
        string? control,
        JsonArray? images)
    {
        var sandbox = cleanroom || mode == "plan" ? "read-only" : "workspace-write";

        var turnDone = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var streamedAssistant = false;
        var streamedThinking = false;
        var promptTokens = EstimateTokenCount(prompt);
        var completionTokens = 0;
        string? turnCost = null;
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
                        await emit(new MistyBerrySdkAiCliTurnEvent("assistant", Content: delta), token).ConfigureAwait(false);
                    }
                }
                else if (method is "item/reasoning/summaryTextDelta" or "item/reasoning/textDelta")
                {
                    var delta = parameters.GetString("delta");
                    if (!string.IsNullOrEmpty(delta))
                    {
                        streamedThinking = true;
                        await emit(new MistyBerrySdkAiCliTurnEvent("thinking", Content: delta), token).ConfigureAwait(false);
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
                            await emit(new MistyBerrySdkAiCliTurnEvent("assistant", Content: text), token).ConfigureAwait(false);
                        }
                    }
                    else if (itemType == "reasoning" && !streamedThinking)
                    {
                        var text = item.GetString("text");
                        if (!string.IsNullOrEmpty(text))
                        {
                            streamedThinking = true;
                            await emit(new MistyBerrySdkAiCliTurnEvent("thinking", Content: text), token).ConfigureAwait(false);
                        }
                    }
                    else if (control is null && itemType is "commandExecution" or "fileChange" or "mcpToolCall" or "webSearch")
                    {
                        var label = item.GetString("command")
                            ?? item.GetString("tool")
                            ?? item.GetString("name")
                            ?? itemType;
                        await emit(new MistyBerrySdkAiCliTurnEvent("tool", Content: label, ToolName: itemType), token).ConfigureAwait(false);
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
                        if (status == "completed")
                        {
                            turnCost = ReadTurnCost(turn.GetField("usage"));
                        }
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
                await emit(new MistyBerrySdkAiCliTurnEvent("session", ExternalSessionId: threadId), ct).ConfigureAwait(false);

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
                    foreach (var image in images ?? [])
                    {
                        w.WriteStartObject();
                        w.WriteString("type", "image");
                        w.WriteString("url", $"data:{image!["mimeType"]};base64,{image["data"]}");
                        w.WriteEndObject();
                    }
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
                        await emit(new MistyBerrySdkAiCliTurnEvent("interrupted"), ct);
                    }
                }

                return (promptTokens, completionTokens, threadId, turnCost);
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
