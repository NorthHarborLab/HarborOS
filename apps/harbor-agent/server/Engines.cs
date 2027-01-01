using System.Text;

namespace Harbor.Agent.Server;

/// <summary>
/// 编排模型工具调用与内核统一流式 CLI 执行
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
    /// <param name="cliStream">CLI 引擎在请求上下文内预先建立的内核流式会话句柄</param>
    /// <returns>轮次结束任务</returns>
    private async Task ExecuteTurn(
        JsonObject session,
        HarborSdkSharedWorkspace workspace,
        bool tools,
        CancellationTokenSource source,
        HarborSdkAiCliTurnStream? cliStream = null)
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
                if (cliStream is null)
                {
                    throw new InvalidOperationException("CLI turn stream was not initialized");
                }

                status = await Cli(session, cliStream, Emit, source.Token);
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
            if (cliStream is not null)
            {
                await cliStream.DisposeAsync();
            }

            Controls.TryRemove((owner, id), out _);
            Running.TryRemove(id, out _);
            lock (source)
            {
                source.Dispose();
            }
        }
        db.Atomic(() =>
        {
            var current = Get("session", id);
            current["pendingApproval"] = null;
            current["approvals"] = new JsonArray();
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
    /// 消费内核统一托管的流式 CLI SSE 事件流并同步外部会话续接标识
    /// </summary>
    /// <param name="session">引擎会话</param>
    /// <param name="cliStream">已建立的内核流式 CLI 句柄</param>
    /// <param name="emit">事件提交回调</param>
    /// <param name="token">轮次取消信号</param>
    /// <returns>成功或已中断的轮次状态, 流提前断开时抛出异常</returns>
    private async Task<string> Cli(
        JsonObject session,
        HarborSdkAiCliTurnStream cliStream,
        Action<string, string, string?> emit,
        CancellationToken token)
    {
        var sessionId = session.Need("id");
        var usageSeen = false;
        var status = "completed";
        void SaveExternalId(string? externalId)
        {
            if (string.IsNullOrWhiteSpace(externalId))
            {
                return;
            }

            var trimmed = externalId.Trim();
            if (string.Equals(session.Str("externalSessionId"), trimmed, StringComparison.Ordinal))
            {
                return;
            }

            db.Atomic(() =>
            {
                var current = Get("session", sessionId);
                current["externalSessionId"] = trimmed;
                return db.Save(owner, "session", sessionId, current);
            });
            session["externalSessionId"] = trimmed;
        }

        await foreach (var evt in cliStream.ReadEventsAsync(token))
        {
            if (!string.IsNullOrWhiteSpace(evt.ExternalSessionId))
            {
                SaveExternalId(evt.ExternalSessionId);
            }

            switch (evt.Kind)
            {
                case "interrupted":
                    status = "interrupted";
                    break;
                case "question":
                case "approval":
                case "activity":
                    usageSeen |= evt.ToolName == "usage_update";
                    RecordInteraction(sessionId, evt);
                    break;
                case "thinking":
                    if (!string.IsNullOrEmpty(evt.Content))
                    {
                        emit("thinking", evt.Content, null);
                    }

                    break;
                case "assistant":
                    if (!string.IsNullOrEmpty(evt.Content))
                    {
                        emit("assistant", evt.Content, null);
                    }

                    break;
                case "tool":
                    emit("tool", evt.Content ?? evt.ToolName ?? "tool", evt.ToolName);
                    break;
                case "error":
                    throw new InvalidOperationException(string.IsNullOrWhiteSpace(evt.Content) ? "CLI turn failed" : evt.Content);
                case "done" when evt.Done:
                    if (!usageSeen && (evt.PromptTokens is not null || evt.CompletionTokens is not null))
                    {
                        db.Atomic(() => db.Append(Get("session", sessionId), "tool", $"{evt.PromptTokens} → {evt.CompletionTokens}",
                            "Tokens", new JsonObject { ["type"] = "usage_update", ["total"] = new JsonObject { ["inputTokens"] = evt.PromptTokens, ["outputTokens"] = evt.CompletionTokens } }));
                    }
                    return status;
            }
        }
        throw new InvalidOperationException("CLI stream ended before completion");
    }
}
