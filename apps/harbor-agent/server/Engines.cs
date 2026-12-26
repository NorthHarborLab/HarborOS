using System.Text;

namespace Harbor.Agent.Server;

/// <summary>
/// 编排模型工具调用和宿主机流式执行
/// </summary>
internal sealed partial class Agent
{
    /// <summary>
    /// 为非关键系统上报设置单独的超时和故障边界
    /// </summary>
    /// <param name="send">上报动作</param>
    /// <returns>上报完成任务</returns>
    private static async Task Report(Func<CancellationToken, Task> send)
    {
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
        {
            try
            {
                await send(timeout.Token);
            }
            catch (Exception error)
            {
                Console.Error.WriteLine($"Agent reporting failed: {error.Message}");
            }
        }
    }

    /// <summary>
    /// 运行一次轮次并持久化终态
    /// </summary>
    /// <param name="session">请求接收时的会话</param>
    /// <param name="workspace">内核确认的工作区</param>
    /// <param name="tools">本轮是否授权工作区工具</param>
    /// <param name="source">独立于浏览器请求的取消源</param>
    /// <returns>轮次结束任务</returns>
    private async Task ExecuteTurn(JsonObject session, HarborSdkSharedWorkspace workspace, bool tools, CancellationTokenSource source)
    {
        var id = session.Need("id");
        var engine = session.Need("engine");
        var title = session.Need("title");
        var taskId = id + "-" + session.Num("latestSequence");
        var status = "completed";
        string? error = null;
        void Emit(string kind, string content, string? tool = null)
        {
            source.Token.ThrowIfCancellationRequested();
            db.Atomic(() => db.Append(Get("session", id), kind, content, tool));
        }

        var started = Report(t => sdk.UpsertTaskAsync(new(taskId, title, "running", 0), t));
        try
        {
            var history = db.Events(owner, id, Math.Max(0, session.Num("latestSequence") - 500))
                .Where(e => e.Str("kind") is "assistant" or "user").ToList();
            var messages = new List<HarborSdkAiMessage>();
            foreach (var entry in history)
            {
                var role = entry.Str("kind");
                if (messages.Count > 0 && role == "assistant" && messages[^1].Role == role)
                {
                    messages[^1] = new(role, messages[^1].Content + entry.Str("content"));
                }
                else
                {
                    messages.Add(new(role, entry.Str("content")));
                }
            }
            if (engine == "custom")
            {
                await Chat(session, messages, tools, Emit, source.Token);
            }
            else
            {
                var currentTurnPrompt = messages.LastOrDefault(m => m.Role == "user")?.Content ?? string.Empty;
                await Cli(session, workspace, currentTurnPrompt, Emit, source.Token);
            }
            source.Token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested)
        {
            status = "interrupted";
        }
        catch (Exception ex)
        {
            status = "failed";
            error = ex.Message;
        }
        finally
        {
            Running.TryRemove(id, out _);
            lock (source)
            {
                source.Dispose();
            }
        }
        db.Atomic(() =>
        {
            var current = Get("session", id);
            current["status"] = status;
            current["lastError"] = error;
            return db.Append(current, error is null ? "status" : "error", error ?? status);
        });
        await started;
        await Task.WhenAll(
            Report(t => sdk.UpsertTaskAsync(new(taskId, title, status == "interrupted" ? "cancelled" : status, 100, error), t)),
            Report(t => sdk.SendNotificationAsync(new("Harbor Agent", title + " · " + status, error is null ? "info" : "error"), t)),
            Report(t => sdk.WriteAuditAsync(new("agent", engine, id, status == "completed" ? "success" : "failed", workspace.Id), t)));
    }

    /// <summary>
    /// 流式调用系统逻辑模型并限制工具授权范围
    /// </summary>
    /// <param name="session">模型和模式设置</param>
    /// <param name="messages">历史对话</param>
    /// <param name="tools">本轮工作区授权</param>
    /// <param name="emit">事件提交回调</param>
    /// <param name="token">轮次取消信号</param>
    /// <returns>模型执行任务</returns>
    private async Task Chat(JsonObject session, List<HarborSdkAiMessage> messages, bool tools, Action<string, string, string?> emit, CancellationToken token)
    {
        var workspace = session.Need("workspaceId");
        var edit = tools && session.Str("mode") == "accept-edits";
        var definitions = new List<HarborSdkAiToolDefinition>();
        var versions = new Dictionary<string, string>();
        if (tools)
        {
            definitions.Add(new("read_file", "Read a UTF-8 workspace file before editing",
                """{"type":"object","properties":{"path":{"type":"string"}},"required":["path"]}"""));
            definitions.Add(new("list_files", "List a relative workspace directory",
                """{"type":"object","properties":{"path":{"type":"string"}}}"""));
        }
        if (edit)
        {
            definitions.Add(new("write_file", "Write complete UTF-8 content after reading the file",
                """{"type":"object","properties":{"path":{"type":"string"},"content":{"type":"string"}},"required":["path","content"]}"""));
        }
        for (var round = 0; round < 12; round++)
        {
            var request = new HarborSdkAiChatRequest(ModelLogicalName: session["model"]?.ToString(),
                SystemPrompt: "You are Harbor Agent. Use relative paths. Only report edits confirmed by tools.",
                Messages: messages, Tools: tools ? definitions : null);
            var answer = new StringBuilder();
            var calls = new List<HarborSdkAiToolCall>();
            try
            {
                await foreach (var chunk in sdk.StreamChatCompletionAsync(request, token))
                {
                    if (!string.IsNullOrEmpty(chunk.Delta))
                    {
                        answer.Append(chunk.Delta);
                        emit("assistant", chunk.Delta, null);
                    }
                    if (chunk.ToolCalls is { } batch)
                    {
                        calls.AddRange(batch);
                    }
                }
            }
            catch (HarborSdkException ex) when (ex.StatusCode is 404 or 405 or 501 && answer.Length == 0 && calls.Count == 0)
            {
                var result = await sdk.ChatCompletionAsync(request, token);
                answer.Append(result.Reply);
                emit("assistant", result.Reply, null);
                calls.AddRange(result.ToolCalls ?? []);
            }
            if (calls.Count == 0)
            {
                return;
            }
            messages.Add(new("assistant", answer.ToString(), ToolCalls: calls));
            foreach (var call in calls)
            {
                var args = Decode(call.ArgumentsJson);
                var path = args.Str("path");
                if (path.Length > 0 || call.Name != "list_files")
                {
                    Relative(path);
                }
                string output;
                switch (call.Name)
                {
                    case "list_files" when tools:
                        var tree = await sdk.GetSharedWorkspaceTreeAsync(workspace, path, false, token);
                        output = string.Join("\n", tree.Items.Select(f => f.RelativePath + (f.IsDirectory ? "/" : "")));
                        break;
                    case "read_file" when tools:
                        var read = await sdk.ReadSharedWorkspaceFileAsync(workspace, path, token);
                        Check(!read.IsBinary);
                        versions[path] = read.Etag;
                        output = read.Content;
                        break;
                    case "write_file" when edit:
                        if (!versions.ContainsKey(path))
                        {
                            try
                            {
                                await sdk.ReadSharedWorkspaceFileAsync(workspace, path, token);
                                output = "Read the existing file before editing";
                                break;
                            }
                            catch (HarborSdkException ex) when (ex.StatusCode == 404)
                            {
                                // 新文件没有旧版本
                            }
                        }
                        var saved = await Write(workspace, path, args["content"]?.GetValue<string>() ?? throw new ArgumentException(), versions.GetValueOrDefault(path), token, createOnly: !versions.ContainsKey(path));
                        versions[path] = saved.Etag;
                        output = "Saved " + saved.RelativePath;
                        await Report(t => sdk.WriteAuditAsync(new("agent", "write_file", workspace + "/" + path), t));
                        break;
                    default:
                        throw new UnauthorizedAccessException("Tool not authorized");
                }
                emit("tool", path, call.Name);
                messages.Add(new("tool", output, call.Id));
            }
        }
        throw new InvalidOperationException("tool_round_limit");
    }

    /// <summary>
    /// 通过内核无 PTY 双向流式桥接运行 agy stream-json 或 codex app-server 会话并上报调用账本
    /// </summary>
    /// <param name="session">引擎会话</param>
    /// <param name="workspace">已授权工作区</param>
    /// <param name="prompt">当前轮次用户输入</param>
    /// <param name="emit">事件提交回调</param>
    /// <param name="token">轮次取消信号</param>
    /// <returns>宿主机执行任务</returns>
    private async Task Cli(JsonObject session, HarborSdkSharedWorkspace workspace, string prompt, Action<string, string, string?> emit, CancellationToken token)
    {
        var id = session.Need("id");
        var engine = session.Need("engine");
        var model = session.Str("model");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var promptTokens = Math.Max(1, prompt.Length / 4);
        var completionTokens = 0;
        var cliStatus = "success";
        string? cliError = null;

        try
        {
            if (engine == "codex")
            {
                (promptTokens, completionTokens) = await RunCodexAppServerTurnAsync(id, session, workspace, prompt, emit, token);
            }
            else
            {
                (promptTokens, completionTokens) = await RunAgyStreamJsonTurnAsync(id, session, workspace, prompt, emit, token);
            }
        }
        catch (Exception ex)
        {
            cliStatus = "failed";
            cliError = ex.Message.Length > 240 ? ex.Message[..240] : ex.Message;
            throw;
        }
        finally
        {
            await Report(t => sdk.RecordAiCliInvocationAsync(
                new HarborSdkAiCliInvocationRecordRequest(
                    engine,
                    string.IsNullOrWhiteSpace(model) ? "default" : model,
                    promptTokens,
                    completionTokens,
                    sw.ElapsedMilliseconds,
                    cliStatus,
                    "harbor-agent",
                    cliError),
                t));
        }
    }

    /// <summary>
    /// 运行单轮 Antigravity stream-json 并支持 conversation_id 续接
    /// </summary>
    /// <param name="sessionId">会话标识</param>
    /// <param name="session">会话状态对象</param>
    /// <param name="workspace">目标工作区</param>
    /// <param name="prompt">用户输入</param>
    /// <param name="emit">事件回调</param>
    /// <param name="token">取消信号</param>
    /// <returns>输入输出令牌统计</returns>
    private async Task<(int PromptTokens, int CompletionTokens)> RunAgyStreamJsonTurnAsync(
        string sessionId,
        JsonObject session,
        HarborSdkSharedWorkspace workspace,
        string prompt,
        Action<string, string, string?> emit,
        CancellationToken token)
    {
        var args = new List<string> { "-p", prompt, "--output-format", "stream-json" };
        var resumeId = session.Str("externalSessionId");
        if (!string.IsNullOrWhiteSpace(resumeId))
        {
            args.AddRange(["--conversation", resumeId]);
        }

        var mode = session.Str("mode", "plan");
        if (!string.IsNullOrWhiteSpace(mode))
        {
            args.AddRange(["--mode", mode]);
        }

        var model = session.Str("model");
        if (!string.IsNullOrWhiteSpace(model) && model != "default")
        {
            args.AddRange(["--model", model]);
        }

        var effort = session.Str("effort");
        if (effort is "low" or "medium" or "high" or "max")
        {
            args.AddRange(["--effort", effort]);
        }

        var streamedAssistant = false;
        var promptTokens = Math.Max(1, prompt.Length / 4);
        var completionTokens = 0;
        var stderrBuf = new StringBuilder();

        void SaveExternalId(string? convId)
        {
            if (string.IsNullOrWhiteSpace(convId))
            {
                return;
            }

            db.Atomic(() =>
            {
                var current = Get("session", sessionId);
                current["externalSessionId"] = convId;
                return db.Save(owner, "session", sessionId, current);
            });
            session["externalSessionId"] = convId;
        }

        void HandleAgyLine(string rawLine)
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
                emit("assistant", line + "\n", null);
                return;
            }

            try
            {
                var data = Decode(line);
                var convId = data.Str("conversation_id", data.Str("session_id"));
                if (!string.IsNullOrWhiteSpace(convId))
                {
                    SaveExternalId(convId);
                }

                var kind = data.Str("event", data.Str("type")).ToLowerInvariant();
                if (kind is "init" or "system")
                {
                    return;
                }

                if (kind == "step_update")
                {
                    var step = data["step_update"] as JsonObject ?? data;
                    var stepConv = step.Str("conversation_id");
                    if (!string.IsNullOrWhiteSpace(stepConv))
                    {
                        SaveExternalId(stepConv);
                    }

                    if (step["usage"] is JsonObject stepUsage)
                    {
                        var inp = stepUsage.Num("input_tokens");
                        var outp = stepUsage.Num("output_tokens");
                        if (inp > 0)
                        {
                            promptTokens = inp;
                        }

                        if (outp > 0)
                        {
                            completionTokens = outp;
                        }
                    }

                    var stepType = step.Str("step_type").ToLowerInvariant();
                    var delta = step.Str("text_delta", step.Str("thinking_delta", step.Str("delta")));
                    if (stepType is "thought" or "thinking" or "reasoning")
                    {
                        if (delta.Length > 0)
                        {
                            emit("thinking", delta, null);
                        }
                    }
                    else if (stepType is "agent_response" or "assistant" or "message" or "")
                    {
                        if (delta.Length > 0)
                        {
                            streamedAssistant = true;
                            completionTokens += Math.Max(1, delta.Length / 4);
                            emit("assistant", delta, null);
                        }
                    }
                    else if (step.Str("state").Equals("DONE", StringComparison.OrdinalIgnoreCase))
                    {
                        var toolLabel = step.Str("tool_name", step.Str("summary", stepType));
                        emit("tool", toolLabel, stepType);
                    }

                    return;
                }

                if (kind is "thinking" or "thought" or "reasoning")
                {
                    var text = data.Str("thinking", data.Str("text", data.Str("delta", data.Str("content"))));
                    if (text.Length > 0)
                    {
                        emit("thinking", text, null);
                    }

                    return;
                }

                if (kind is "assistant" or "assistant_delta" or "message" or "text" or "content_block_delta")
                {
                    var text = data.Str("text", data.Str("delta", data.Str("content", data.Str("response"))));
                    if (text.Length > 0)
                    {
                        streamedAssistant = true;
                        completionTokens += Math.Max(1, text.Length / 4);
                        emit("assistant", text, null);
                    }

                    return;
                }

                if (kind is "tool" or "tool_call" or "tool_use" or "tool_result" or "step" or "command_result")
                {
                    var toolName = data.Str("tool_name", data.Str("tool", data.Str("name", kind)));
                    var summary = data.Str("summary", data.Str("output", data.Str("text", toolName)));
                    emit("tool", summary, toolName);
                    return;
                }

                if (kind == "error")
                {
                    var err = data.Str("error", data.Str("message", line));
                    throw new InvalidOperationException(err);
                }

                if (kind == "result")
                {
                    var resObj = data["result"] as JsonObject ?? data;
                    var resConv = resObj.Str("conversation_id");
                    if (!string.IsNullOrWhiteSpace(resConv))
                    {
                        SaveExternalId(resConv);
                    }

                    if (resObj["usage"] is JsonObject usage)
                    {
                        var inp = usage.Num("input_tokens");
                        var outp = usage.Num("output_tokens");
                        if (inp > 0)
                        {
                            promptTokens = inp;
                        }

                        if (outp > 0)
                        {
                            completionTokens = outp;
                        }
                    }

                    var status = resObj.Str("status", "SUCCESS");
                    var err = resObj.Str("error");
                    if (string.Equals(status, "ERROR", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrWhiteSpace(err))
                    {
                        throw new InvalidOperationException(string.IsNullOrWhiteSpace(err) ? "agy returned ERROR" : err);
                    }

                    var finalReply = resObj.Str("response");
                    if (!streamedAssistant && finalReply.Length > 0)
                    {
                        streamedAssistant = true;
                        emit("assistant", finalReply, null);
                    }
                }
            }
            catch (JsonException)
            {
                streamedAssistant = true;
                emit("assistant", rawLine + "\n", null);
            }
        }

        using var ws = await sdk.OpenProcessStreamWebSocketAsync(
            new HarborSdkHostExecRequest("agy", args, workspace.RootPath, 900, true),
            token);
        var eofBytes = JsonSerializer.SerializeToUtf8Bytes(
            new HarborSdkProcessStreamFrame("eof"),
            HarborAppSdkJsonContext.Default.HarborSdkProcessStreamFrame);
        await ws.SendAsync(eofBytes, System.Net.WebSockets.WebSocketMessageType.Text, true, token);

        var stdoutBytes = new List<byte>();
        var exitCode = 0;
        var recvBuf = new byte[16384];
        using var frameMs = new MemoryStream();
        while (ws.State == System.Net.WebSockets.WebSocketState.Open)
        {
            frameMs.SetLength(0);
            System.Net.WebSockets.WebSocketReceiveResult received;
            do
            {
                received = await ws.ReceiveAsync(recvBuf, token);
                if (received.MessageType == System.Net.WebSockets.WebSocketMessageType.Close)
                {
                    goto doneAgy;
                }

                frameMs.Write(recvBuf, 0, received.Count);
            }
            while (!received.EndOfMessage);

            var frame = JsonSerializer.Deserialize(
                frameMs.ToArray(),
                HarborAppSdkJsonContext.Default.HarborSdkProcessStreamFrame);
            if (frame is null)
            {
                continue;
            }

            if (frame.Kind == "stdout" && frame.Data is not null)
            {
                var bytes = frame.IsBase64 ? Convert.FromBase64String(frame.Data) : Encoding.UTF8.GetBytes(frame.Data);
                foreach (var b in bytes)
                {
                    if (b == (byte)'\n')
                    {
                        HandleAgyLine(Encoding.UTF8.GetString(stdoutBytes.ToArray()));
                        stdoutBytes.Clear();
                    }
                    else if (stdoutBytes.Count < 4 * 1024 * 1024)
                    {
                        stdoutBytes.Add(b);
                    }
                }
            }
            else if (frame.Kind == "stderr" && frame.Data is not null)
            {
                var bytes = frame.IsBase64 ? Convert.FromBase64String(frame.Data) : Encoding.UTF8.GetBytes(frame.Data);
                if (stderrBuf.Length < 4096)
                {
                    stderrBuf.Append(Encoding.UTF8.GetString(bytes));
                }
            }
            else if (frame.Kind == "exit")
            {
                exitCode = frame.ExitCode ?? -1;
                break;
            }
        }

    doneAgy:
        if (stdoutBytes.Count > 0)
        {
            HandleAgyLine(Encoding.UTF8.GetString(stdoutBytes.ToArray()));
        }

        if (exitCode != 0 && !streamedAssistant)
        {
            var errMsg = stderrBuf.ToString().Trim();
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(errMsg) ? $"agy exited with code {exitCode}" : errMsg);
        }

        return (promptTokens, completionTokens);
    }

    /// <summary>
    /// 通过 Codex app-server 双向 JSON-RPC 运行单轮并支持 thread 续接
    /// </summary>
    /// <param name="sessionId">会话标识</param>
    /// <param name="session">会话状态对象</param>
    /// <param name="workspace">目标工作区</param>
    /// <param name="prompt">用户输入</param>
    /// <param name="emit">事件回调</param>
    /// <param name="token">取消信号</param>
    /// <returns>输入输出令牌统计</returns>
    private async Task<(int PromptTokens, int CompletionTokens)> RunCodexAppServerTurnAsync(
        string sessionId,
        JsonObject session,
        HarborSdkSharedWorkspace workspace,
        string prompt,
        Action<string, string, string?> emit,
        CancellationToken token)
    {
        var model = session.Str("model");
        var effort = session.Str("effort", "medium");
        var mode = session.Str("mode", "plan");
        var sandbox = mode == "plan" ? "read-only" : "workspace-write";
        var existingThreadId = session.Str("externalSessionId");

        using var ws = await sdk.OpenProcessStreamWebSocketAsync(
            new HarborSdkHostExecRequest("codex", ["app-server", "--stdio"], workspace.RootPath, 900, true),
            token);
        var sendLock = new SemaphoreSlim(1, 1);
        var pending = new System.Collections.Concurrent.ConcurrentDictionary<long, TaskCompletionSource<JsonObject>>();
        var turnDone = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        long nextId = 0;
        var streamedAssistant = false;
        var streamedThinking = false;
        var promptTokens = Math.Max(1, prompt.Length / 4);
        var completionTokens = 0;

        async Task SendJsonAsync(JsonObject payload)
        {
            var bytes = Encoding.UTF8.GetBytes(Encode(payload) + "\n");
            var frame = new HarborSdkProcessStreamFrame("stdin", Convert.ToBase64String(bytes), IsBase64: true);
            var encoded = JsonSerializer.SerializeToUtf8Bytes(frame, HarborAppSdkJsonContext.Default.HarborSdkProcessStreamFrame);
            await sendLock.WaitAsync(token);
            try
            {
                await ws.SendAsync(encoded, System.Net.WebSockets.WebSocketMessageType.Text, true, token);
            }
            finally
            {
                sendLock.Release();
            }
        }

        async Task<JsonObject> RpcAsync(string method, JsonObject parameters)
        {
            var reqId = Interlocked.Increment(ref nextId);
            var tcs = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
            pending[reqId] = tcs;
            await SendJsonAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = reqId,
                ["method"] = method,
                ["params"] = parameters,
            });
            using var reg = token.Register(() => tcs.TrySetCanceled(token));
            try
            {
                return await tcs.Task;
            }
            finally
            {
                pending.TryRemove(reqId, out _);
            }
        }

        using var stopReader = CancellationTokenSource.CreateLinkedTokenSource(token);
        var stderrBuf = new StringBuilder();
        Exception? disconnectError = null;
        var readerTask = Task.Run(async () =>
        {
            var stdoutBytes = new List<byte>();
            var recvBuf = new byte[16384];
            using var frameMs = new MemoryStream();
            try
            {
                while (ws.State == System.Net.WebSockets.WebSocketState.Open && !stopReader.IsCancellationRequested)
                {
                    frameMs.SetLength(0);
                    System.Net.WebSockets.WebSocketReceiveResult received;
                    do
                    {
                        received = await ws.ReceiveAsync(recvBuf, stopReader.Token);
                        if (received.MessageType == System.Net.WebSockets.WebSocketMessageType.Close)
                        {
                            return;
                        }

                        frameMs.Write(recvBuf, 0, received.Count);
                    }
                    while (!received.EndOfMessage);

                    var frame = JsonSerializer.Deserialize(
                        frameMs.ToArray(),
                        HarborAppSdkJsonContext.Default.HarborSdkProcessStreamFrame);
                    if (frame?.Kind == "stderr" && frame.Data is not null)
                    {
                        var errBytes = frame.IsBase64 ? Convert.FromBase64String(frame.Data) : Encoding.UTF8.GetBytes(frame.Data);
                        if (stderrBuf.Length < 4096)
                        {
                            stderrBuf.Append(Encoding.UTF8.GetString(errBytes));
                        }

                        continue;
                    }

                    if (frame?.Kind == "exit")
                    {
                        break;
                    }

                    if (frame?.Kind != "stdout" || frame.Data is null)
                    {
                        continue;
                    }

                    var bytes = frame.IsBase64 ? Convert.FromBase64String(frame.Data) : Encoding.UTF8.GetBytes(frame.Data);
                    foreach (var b in bytes)
                    {
                        if (b == (byte)'\n')
                        {
                            var line = Encoding.UTF8.GetString(stdoutBytes.ToArray()).Trim();
                            stdoutBytes.Clear();
                            if (!line.StartsWith('{'))
                            {
                                continue;
                            }

                            var msg = Decode(line);
                            var method = msg.Str("method");
                            var hasId = msg.ContainsKey("id");
                            if (method == "" && hasId && long.TryParse(msg["id"]?.ToString(), out var respId) && pending.TryRemove(respId, out var tcs))
                            {
                                if (msg["error"] is JsonObject errObj)
                                {
                                    tcs.TrySetException(new InvalidOperationException(errObj.Str("message", "codex rpc error")));
                                }
                                else
                                {
                                    tcs.TrySetResult((msg["result"] as JsonObject) ?? new JsonObject());
                                }

                                continue;
                            }

                            if (method != "" && hasId)
                            {
                                await SendJsonAsync(new JsonObject
                                {
                                    ["jsonrpc"] = "2.0",
                                    ["id"] = msg["id"]!.DeepClone(),
                                    ["result"] = new JsonObject { ["decision"] = mode == "plan" ? "decline" : "accept" },
                                });
                                continue;
                            }

                            var p = (msg["params"] as JsonObject) ?? new JsonObject();
                            if (method == "item/agentMessage/delta")
                            {
                                var delta = p.Str("delta");
                                if (delta.Length > 0)
                                {
                                    streamedAssistant = true;
                                    completionTokens += Math.Max(1, delta.Length / 4);
                                    emit("assistant", delta, null);
                                }
                            }
                            else if (method is "item/reasoning/summaryTextDelta" or "item/reasoning/textDelta")
                            {
                                var delta = p.Str("delta");
                                if (delta.Length > 0)
                                {
                                    streamedThinking = true;
                                    emit("thinking", delta, null);
                                }
                            }
                            else if (method == "item/completed" && p["item"] is JsonObject item)
                            {
                                var itemType = item.Str("type");
                                if (itemType == "agentMessage" && !streamedAssistant)
                                {
                                    var text = item.Str("text");
                                    if (text.Length > 0)
                                    {
                                        streamedAssistant = true;
                                        emit("assistant", text, null);
                                    }
                                }
                                else if (itemType == "reasoning" && !streamedThinking)
                                {
                                    var text = item.Str("text");
                                    if (text.Length > 0)
                                    {
                                        streamedThinking = true;
                                        emit("thinking", text, null);
                                    }
                                }
                                else if (itemType is "commandExecution" or "fileChange" or "mcpToolCall" or "webSearch")
                                {
                                    var label = item.Str("command", item.Str("tool", item.Str("name", itemType)));
                                    emit("tool", label, itemType);
                                }
                            }
                            else if (method == "thread/tokenUsage/updated" && p["tokenUsage"]?["total"] is JsonObject totalUsage)
                            {
                                var inp = totalUsage.Num("inputTokens");
                                var outp = totalUsage.Num("outputTokens");
                                if (inp > 0)
                                {
                                    promptTokens = inp;
                                }

                                if (outp > 0)
                                {
                                    completionTokens = outp;
                                }
                            }
                            else if (method == "turn/completed")
                            {
                                var turn = (p["turn"] as JsonObject) ?? new JsonObject();
                                var status = turn.Str("status", "completed");
                                if (status is "failed" or "error")
                                {
                                    turnDone.TrySetException(new InvalidOperationException(turn["error"]?.Str("message", "Codex turn failed") ?? "Codex turn failed"));
                                }
                                else
                                {
                                    turnDone.TrySetResult(status);
                                }
                            }
                        }
                        else if (stdoutBytes.Count < 4 * 1024 * 1024)
                        {
                            stdoutBytes.Add(b);
                        }
                    }
                }
            }
            catch (Exception ex) when (!turnDone.Task.IsCompleted)
            {
                disconnectError = ex;
                turnDone.TrySetException(ex);
            }
            finally
            {
                var errText = stderrBuf.ToString().Trim();
                var failure = disconnectError ?? new IOException(
                    string.IsNullOrWhiteSpace(errText) ? "Codex app-server disconnected" : errText);
                foreach (var pair in pending)
                {
                    if (pending.TryRemove(pair.Key, out var waiting))
                    {
                        waiting.TrySetException(failure);
                    }
                }

                if (!turnDone.Task.IsCompleted)
                {
                    turnDone.TrySetException(failure);
                }
            }
        });

        try
        {
            _ = await RpcAsync("initialize", new JsonObject
            {
                ["clientInfo"] = new JsonObject { ["name"] = "harbor-agent", ["version"] = "1.0.0" },
                ["capabilities"] = new JsonObject { ["experimentalApi"] = true },
            });
            await SendJsonAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["method"] = "initialized",
                ["params"] = new JsonObject(),
            });

            JsonObject threadResp;
            if (!string.IsNullOrWhiteSpace(existingThreadId))
            {
                try
                {
                    threadResp = await RpcAsync("thread/resume", new JsonObject
                    {
                        ["threadId"] = existingThreadId,
                        ["cwd"] = workspace.RootPath,
                        ["sandbox"] = sandbox,
                        ["approvalPolicy"] = "never",
                    });
                }
                catch (InvalidOperationException)
                {
                    existingThreadId = string.Empty;
                    threadResp = await RpcAsync("thread/start", new JsonObject
                    {
                        ["cwd"] = workspace.RootPath,
                        ["sandbox"] = sandbox,
                        ["approvalPolicy"] = "never",
                    });
                }
            }
            else
            {
                var startParams = new JsonObject
                {
                    ["cwd"] = workspace.RootPath,
                    ["sandbox"] = sandbox,
                    ["approvalPolicy"] = "never",
                };
                if (!string.IsNullOrWhiteSpace(model) && model != "default")
                {
                    startParams["model"] = model;
                }

                threadResp = await RpcAsync("thread/start", startParams);
            }

            var threadId = (threadResp["thread"] as JsonObject)?.Str("id") ?? threadResp.Str("threadId");
            if (string.IsNullOrWhiteSpace(threadId))
            {
                throw new InvalidOperationException("Codex did not return threadId");
            }

            db.Atomic(() =>
            {
                var current = Get("session", sessionId);
                current["externalSessionId"] = threadId;
                return db.Save(owner, "session", sessionId, current);
            });
            session["externalSessionId"] = threadId;

            var turnParams = new JsonObject
            {
                ["threadId"] = threadId,
                ["cwd"] = workspace.RootPath,
                ["approvalPolicy"] = "never",
                ["input"] = new JsonArray(new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = prompt,
                    ["text_elements"] = new JsonArray(),
                }),
            };
            var normalizedEffort = effort == "max" ? "xhigh" : effort;
            if (normalizedEffort is "low" or "medium" or "high" or "xhigh")
            {
                turnParams["effort"] = normalizedEffort;
            }
            if (!string.IsNullOrWhiteSpace(model) && model != "default")
            {
                turnParams["model"] = model;
            }

            _ = await RpcAsync("turn/start", turnParams);
            using var reg = token.Register(() => turnDone.TrySetCanceled(token));
            _ = await turnDone.Task;
            return (promptTokens, completionTokens);
        }
        finally
        {
            await stopReader.CancelAsync();
            try
            {
                var sig = JsonSerializer.SerializeToUtf8Bytes(
                    new HarborSdkProcessStreamFrame("signal", Signal: 15),
                    HarborAppSdkJsonContext.Default.HarborSdkProcessStreamFrame);
                await ws.SendAsync(sig, System.Net.WebSockets.WebSocketMessageType.Text, true, CancellationToken.None);
            }
            catch
            {
            }

            await readerTask.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            sendLock.Dispose();
        }
    }
}
