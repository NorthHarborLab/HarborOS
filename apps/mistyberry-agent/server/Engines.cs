namespace MistyBerry.Agent.Server;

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
    /// <param name="prompt">接收事务确认的本轮原文</param>
    /// <param name="tools">本轮是否授权工作区工具</param>
    /// <param name="source">独立于浏览器请求的取消源</param>
    /// <param name="cliStream">CLI 引擎在请求上下文内预先建立的内核流式会话句柄</param>
    /// <param name="images">本轮用户确认的图片</param>
    /// <returns>轮次结束任务</returns>
    private async Task ExecuteTurn(
        JsonObject session,
        MistyBerrySdkSharedWorkspace workspace,
        string prompt,
        bool tools,
        CancellationTokenSource source,
        MistyBerrySdkAiCliTurnStream? cliStream = null, List<MistyBerrySdkAiImage>? images = null)
    {
        var id = session.Need("id");
        var engine = session.Need("engine");
        var title = session.Need("title");
        var taskId = id + "-" + session.Num("latestSequence");
        var status = "completed";
        string? error = null;
        var tail = "";
        void Emit(string kind, string content, string? tool = null)
        {
            source.Token.ThrowIfCancellationRequested();
            if (kind == "assistant" && session["goalDeadline"] is not null)
            {
                tail += content;
                tail = tail.Length <= 128 ? tail : tail[^128..];
            }
            db.Atomic(() => db.Append(Get("session", id), kind, content, tool));
        }

        var started = Report(t => sdk.UpsertTaskAsync(new(taskId, title, "running", 0), t));
        try
        {
            if (engine == "custom")
            {
                if (session.Need("apiMode") == "direct")
                {
                    await Direct(session, prompt, Emit, source.Token);
                }
                else
                {
                    Check(await Resolve(workspace.Id) == workspace);
                    await Chat(session, workspace, CodingMessages(session, prompt, images), tools, Emit, source.Token);
                }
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
                try
                {
                    await cliStream.DisposeAsync();
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"CLI stream cleanup failed: {ex.GetType().Name}");
                }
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
            if (current["goalDeadline"] is not null && db.Find(owner, "goal", id) is { } goal && goal.Str("turnKey") == current.Str("turnKey"))
            {
                goal["result"] = tail.TrimEnd().Split('\n')[^1].Trim() switch
                {
                    "[MISTYBERRY_NEXT]" => "next",
                    "[MISTYBERRY_BLOCKED]" => "blocked",
                    _ => "review"
                };
                db.Save(owner, "goal", id, goal);
            }
            return db.Append(current, error is null ? "status" : "error", error ?? status);
        });
        await started;
        await Task.WhenAll(
            Report(t => sdk.UpsertTaskAsync(new(taskId, title, status == "interrupted" ? "cancelled" : status, 100, error), t)),
            Report(t => sdk.SendNotificationAsync(new("MistyBerry Agent", title + " · " + status, error is null ? "info" : "error"), t)),
            Report(t => sdk.WriteAuditAsync(new("agent", engine, id, status == "completed" ? "success" : "failed", workspace.Id), t)));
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
        MistyBerrySdkAiCliTurnStream cliStream,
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
