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
    /// 执行一次只读推理
    /// </summary>
    /// <param name="input">已裁剪的输入</param>
    /// <param name="complete">引擎只读推理函数</param>
    /// <param name="ct">取消信号</param>
    /// <returns>纯文本及可选用量</returns>
    private static async Task<JsonObject> CompleteTextAsync(JsonObject input,
        Func<string, string, string, CancellationToken, Task<(string, int?, int?)>> complete, CancellationToken ct)
    {
        var cwd = input["cwd"]!.ToString();
        var model = input["model"]!.ToString();
        var prompt = input["prompt"]!.ToString();
        var (text, used, generated) = await complete(cwd, model, prompt, ct);
        return new JsonObject { ["text"] = text, ["promptTokens"] = used, ["completionTokens"] = generated };
    }

    /// <summary>
    /// 通过 Antigravity ACP 计划模式执行单轮只读纯文本推理并采集上报的令牌用量
    /// </summary>
    /// <param name="rpcCwd">临时只读目录</param>
    /// <param name="model">选定模型</param>
    /// <param name="prompt">文本提示词</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>回复文本与可选上报输入输出令牌数</returns>
    private async Task<(string Text, int? PromptTokens, int? CompletionTokens)> RunAgyTextAsync(
        string rpcCwd,
        string model,
        string prompt,
        CancellationToken ct)
    {
        var buffer = new StringBuilder();
        int? reportedPrompt = null;
        int? reportedCompletion = null;
        AiCliRpcClient? clientRef = null;

        using var rpc = new AiCliRpcClient(this,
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
                    if (update.GetString("sessionUpdate") == "agent_message_chunk")
                    {
                        var chunk = update.GetField("content").GetString("text") ?? update.GetString("text");
                        if (!string.IsNullOrEmpty(chunk))
                        {
                            lock (buffer)
                            {
                                buffer.Append(chunk);
                            }
                        }
                    }
                }
            },
            ct);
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
            w.WriteEndArray();
            w.WriteEndObject();
        }, ct).ConfigureAwait(false);
        var sessionId = session.GetString("sessionId") ?? throw new InvalidOperationException("ACP session missing");

        foreach (var (configId, value) in new[] { ("model", model), ("mode", "plan") })
        {
            if (string.IsNullOrWhiteSpace(value) || value == "default")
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
            w.WriteString("text", prompt);
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteEndObject();
        }, ct).ConfigureAwait(false);
        ExtractReportedTokenUsage(promptResult, ref reportedPrompt, ref reportedCompletion);

        lock (buffer)
        {
            return (buffer.ToString(), reportedPrompt, reportedCompletion);
        }
    }

    /// <summary>
    /// 通过 Codex app-server 只读临时线程执行单轮纯文本推理并采集上报的令牌用量
    /// </summary>
    /// <param name="rpcCwd">临时只读目录</param>
    /// <param name="model">选定模型</param>
    /// <param name="prompt">文本提示词</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>回复文本与可选上报输入输出令牌数</returns>
    private async Task<(string Text, int? PromptTokens, int? CompletionTokens)> RunCodexTextAsync(
        string rpcCwd,
        string model,
        string prompt,
        CancellationToken ct)
    {
        var deltaBuffer = new StringBuilder();
        string? completedText = null;
        int? reportedPrompt = null;
        int? reportedCompletion = null;
        var turnDone = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        AiCliRpcClient? clientRef = null;

        using var rpc = new AiCliRpcClient(this,
            async (frame, token) =>
            {
                var method = frame.GetString("method");
                if (method is null)
                {
                    return;
                }

                if (frame.TryGetProperty("id", out var reqId) && clientRef is not null)
                {
                    await clientRef.SendFrameAsync(w =>
                    {
                        w.WriteStartObject();
                        w.WriteString("jsonrpc", "2.0");
                        w.WritePropertyName("id");
                        reqId.WriteTo(w);
                        w.WriteStartObject("result");
                        w.WriteString("decision", "decline");
                        w.WriteEndObject();
                        w.WriteEndObject();
                    }, token).ConfigureAwait(false);
                    return;
                }

                var parameters = frame.GetField("params");
                ExtractReportedTokenUsage(parameters, ref reportedPrompt, ref reportedCompletion);
                if (method == "item/agentMessage/delta")
                {
                    var delta = parameters.GetString("delta");
                    if (!string.IsNullOrEmpty(delta))
                    {
                        lock (deltaBuffer)
                        {
                            deltaBuffer.Append(delta);
                        }
                    }
                }
                else if (method == "item/completed")
                {
                    var item = parameters.GetField("item");
                    if (item.GetString("type") == "agentMessage" && item.GetString("text") is { } fullText)
                    {
                        completedText = fullText;
                    }
                }
                else if (method == "turn/completed")
                {
                    var turn = parameters.GetField("turn");
                    ExtractReportedTokenUsage(turn, ref reportedPrompt, ref reportedCompletion);
                    var status = turn.GetString("status");
                    if (status is "failed" or "error")
                    {
                        turnDone.TrySetException(new InvalidOperationException(turn.GetField("error").GetString("message") ?? "Codex turn failed"));
                    }
                    else
                    {
                        turnDone.TrySetResult(status);
                    }
                }
            },
            ct);
        clientRef = rpc;

        using var reg = ct.Register(() => turnDone.TrySetCanceled(ct));
        await InitializeCodexAsync(rpc, ct).ConfigureAwait(false);
        var threadResp = await rpc.RequestAsync("thread/start", w =>
        {
            w.WriteStartObject();
            w.WriteString("cwd", rpcCwd);
            if (!string.IsNullOrWhiteSpace(model) && model != "default")
            {
                w.WriteString("model", model);
            }

            w.WriteString("sandbox", "read-only");
            w.WriteString("approvalPolicy", "never");
            w.WriteBoolean("ephemeral", true);
            w.WriteEndObject();
        }, ct).ConfigureAwait(false);
        var threadId = threadResp.GetField("thread").GetString("id") ?? threadResp.GetString("threadId") ?? throw new InvalidOperationException("Codex thread missing");

        _ = await rpc.RequestAsync("turn/start", w =>
        {
            w.WriteStartObject();
            w.WriteString("threadId", threadId);
            w.WriteString("cwd", rpcCwd);
            if (!string.IsNullOrWhiteSpace(model) && model != "default")
            {
                w.WriteString("model", model);
            }

            w.WriteString("approvalPolicy", "never");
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

        if (await Task.WhenAny(turnDone.Task, rpc.Completion) != turnDone.Task)
        {
            throw new InvalidOperationException("Codex stream ended before completion");
        }
        _ = await turnDone.Task.ConfigureAwait(false);
        lock (deltaBuffer)
        {
            var output = deltaBuffer.Length > 0 ? deltaBuffer.ToString() : completedText ?? string.Empty;
            return (output, reportedPrompt, reportedCompletion);
        }
    }

    /// <summary>
    /// 从 ACP 或 Codex JSON-RPC 负载节点中提取上报的输入与输出令牌计数
    /// </summary>
    /// <param name="element">JSON 对象元素</param>
    /// <param name="promptTokens">累计捕获的输入令牌数引用</param>
    /// <param name="completionTokens">累计捕获的输出令牌数引用</param>
    private static void ExtractReportedTokenUsage(JsonElement element, ref int? promptTokens, ref int? completionTokens)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        static void InspectUsageObject(JsonElement obj, ref int? prompt, ref int? completion)
        {
            if (obj.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            foreach (var key in new[] { "input_tokens", "inputTokens", "prompt_tokens", "promptTokens" })
            {
                if (obj.TryGetProperty(key, out var val) && val.ValueKind == JsonValueKind.Number && val.TryGetInt32(out var parsed) && parsed > 0)
                {
                    prompt = parsed;
                    break;
                }
            }

            foreach (var key in new[] { "output_tokens", "outputTokens", "completion_tokens", "completionTokens" })
            {
                if (obj.TryGetProperty(key, out var val) && val.ValueKind == JsonValueKind.Number && val.TryGetInt32(out var parsed) && parsed > 0)
                {
                    completion = parsed;
                    break;
                }
            }
        }

        InspectUsageObject(element, ref promptTokens, ref completionTokens);
        foreach (var childKey in new[] { "usage", "tokenUsage", "totalTokenUsage", "lastTokenUsage" })
        {
            if (element.TryGetProperty(childKey, out var child))
            {
                InspectUsageObject(child, ref promptTokens, ref completionTokens);
                if (child.ValueKind == JsonValueKind.Object && child.TryGetProperty("total", out var total))
                {
                    InspectUsageObject(total, ref promptTokens, ref completionTokens);
                }
            }
        }
    }

    /// <summary>
    /// 按 UTF-8 字节与标点密度估算中英文混合提示词或回复的非零令牌数量
    /// </summary>
    /// <param name="text">输入文本</param>
    /// <returns>非空文本保证至少返回 1 的估算令牌数</returns>
    public static int EstimateTokenCount(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        var cjkCount = 0;
        var asciiChars = 0;
        foreach (var ch in text)
        {
            if (ch > 0x7F)
            {
                cjkCount++;
            }
            else if (!char.IsWhiteSpace(ch))
            {
                asciiChars++;
            }
        }

        var estimated = cjkCount + (int)Math.Ceiling(asciiChars / 3.8);
        return Math.Max(1, estimated);
    }

    /// <summary>
    /// 执行 Codex app-server initialize 与 initialized 握手
    /// </summary>
    /// <param name="rpc">活动 RPC 客户端</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步完成任务</returns>
    private static async Task InitializeCodexAsync(AiCliRpcClient rpc, CancellationToken ct)
    {
        _ = await rpc.RequestAsync("initialize", w =>
        {
            w.WriteStartObject();
            w.WriteStartObject("clientInfo");
            w.WriteString("name", "harbor-os");
            w.WriteString("version", "1.0.0");
            w.WriteEndObject();
            w.WriteStartObject("capabilities");
            w.WriteBoolean("experimentalApi", true);
            w.WriteEndObject();
            w.WriteEndObject();
        }, ct).ConfigureAwait(false);
        await rpc.SendFrameAsync(w =>
        {
            w.WriteStartObject();
            w.WriteString("jsonrpc", "2.0");
            w.WriteString("method", "initialized");
            w.WriteStartObject("params");
            w.WriteEndObject();
            w.WriteEndObject();
        }, ct).ConfigureAwait(false);
    }
}
