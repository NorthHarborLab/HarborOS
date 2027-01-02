namespace MistyBerry.Agent.Server;

/// <summary>
/// 管理持久会话和带乐观版本控制的待发队列
/// </summary>
internal sealed partial class Agent
{
    /// <summary>
    /// 列出当前账号的会话
    /// </summary>
    /// <param name="workspace">可选工作区标识</param>
    /// <returns>按更新顺序排列的会话</returns>
    public JsonArray Sessions(string workspace) =>
        new(db.List(owner, "session").Where(s => workspace == "" || s.Str("workspaceId") == workspace).ToArray());

    /// <summary>
    /// 原子读取会话状态及其增量历史
    /// </summary>
    /// <param name="id">会话标识</param>
    /// <param name="after">已消费的序号</param>
    /// <returns>会话快照</returns>
    public JsonObject Snapshot(string id, int after) => db.Atomic(() =>
    {
        var session = Get("session", id);
        var events = new JsonArray(db.Events(owner, id, after).ToArray());
        return new JsonObject
        {
            ["sessionId"] = id, ["session"] = session, ["events"] = events, ["items"] = events.DeepClone(),
            ["status"] = session.Str("status"), ["latestSequence"] = session.Num("latestSequence"),
            ["nextSeq"] = session.Num("latestSequence") + 1, ["pendingApproval"] = session["pendingApproval"]?.DeepClone()
        };
    });

    /// <summary>
    /// 从持久游标追赶历史并推送运行中的事件
    /// </summary>
    /// <param name="ctx">请求上下文</param>
    /// <param name="id">会话标识</param>
    /// <param name="after">已发送的序号</param>
    /// <returns>流结束任务</returns>
    public async Task Stream(HttpContext ctx, string id, int after)
    {
        var response = ctx.Response;
        response.ContentType = "text/event-stream";
        response.Headers.CacheControl = "no-cache";
        var heartbeat = 0;
        while (!ct.IsCancellationRequested)
        {
            var session = Get("session", id);
            foreach (var entry in db.Events(owner, id, after))
            {
                after = entry.Num("sequence");
                await response.WriteAsync($"id: {after}\ndata: {Encode(entry)}\n\n", ct);
            }
            if (session.Str("status") is not ("running" or "waiting-approval"))
            {
                await response.WriteAsync("event: done\ndata: {}\n\n", ct);
                break;
            }
            if (heartbeat++ % 100 == 0)
            {
                await response.WriteAsync(": keepalive\n\n", ct);
            }
            await response.Body.FlushAsync(ct);
            await Task.Delay(120, ct);
        }
    }

    /// <summary>
    /// 保存会话标题和归档收藏信息
    /// </summary>
    /// <param name="id">会话标识</param>
    /// <param name="input">版本化变更</param>
    /// <returns>变更后的会话</returns>
    public JsonObject Organize(string id, JsonObject input) => db.Atomic(() =>
    {
        var session = Get("session", id);
        var field = input.Need("field");
        Check(input.Num("revision", -1) == session.Num("organizationRevision"));
        if (field is not ("title" or "archived" or "favorite"))
        {
            throw new ArgumentException();
        }
        if (field == "archived" && input.Flag("value"))
        {
            Check(session.Str("status") is not ("running" or "waiting-approval") && Pending(id)["items"] is JsonArray { Count: 0 });
        }
        if (field == "title" ? input["value"]?.GetValueKind() != JsonValueKind.String || input.Need("value").Trim().Length > 160
            : input["value"]?.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw new ArgumentException();
        }
        session[field] = field == "title" ? JsonValue.Create(input.Need("value").Trim()) : JsonValue.Create(input.Flag("value"));
        session["organizationRevision"] = input.Num("revision") + 1;
        session["updatedAt"] = Now;
        return db.Save(owner, "session", id, session);
    });

    /// <summary>
    /// 读取会话的待发队列
    /// </summary>
    /// <param name="id">会话标识</param>
    /// <returns>当前队列或初始值</returns>
    private JsonObject Pending(string id) => db.Find(owner, "queue", id) ??
        new JsonObject { ["revision"] = 0, ["paused"] = false, ["items"] = new JsonArray() };

    /// <summary>
    /// 在同一事务内检查队列版本并调整顺序
    /// </summary>
    /// <param name="id">会话标识</param>
    /// <param name="input">待发指令操作</param>
    /// <returns>队列及关联会话状态</returns>
    public JsonObject Queue(string id, JsonObject input) => db.Atomic(() =>
    {
        var session = Get("session", id);
        var queue = Pending(id);
        var items = queue["items"]!.AsArray();
        var action = input.Str("action", "snapshot");
        if (action != "snapshot")
        {
            Check(input.Num("revision", -1) == queue.Num("revision"));
            switch (action)
            {
                case "enqueue":
                    var turn = input["turn"]?.AsObject() ?? throw new ArgumentException();
                    var key = turn.Need("clientRequestId");
                    turn.Need("prompt");
                    Check(!session.Flag("archived"));
                    ValidateTurn(session, turn);
                    Check(turn["browserPreview"] is null);
                    Check(items.Count < 100 && !items.Any(i => i!.Str("clientRequestId") == key));
                    items.Add(turn.DeepClone());
                    break;
                case "pause":
                case "resume":
                    Check(action == "pause" || input.Num("expectedSequence") == session.Num("latestSequence"));
                    queue["paused"] = action == "pause";
                    break;
                case "up":
                case "down":
                case "cancel":
                    var item = items.FirstOrDefault(i => i!.Str("clientRequestId") == input.Str("clientRequestId")) ?? throw new KeyNotFoundException();
                    var dest = items.IndexOf(item) + (action == "up" ? -1 : 1);
                    items.Remove(item);
                    if (action != "cancel")
                    {
                        items.Insert(Math.Clamp(dest, 0, items.Count), item);
                    }
                    break;
                default:
                    throw new ArgumentException();
            }
            queue["revision"] = queue.Num("revision") + 1;
            db.Save(owner, "queue", id, queue);
        }
        queue["status"] = session.Str("status");
        queue["latestSequence"] = session.Num("latestSequence");
        return queue;
    });

    /// <summary>
    /// 原子接收新轮次, 原生会话先建立流, 模型轮次由窗口单独领取
    /// </summary>
    /// <param name="id">现有会话标识或空串</param>
    /// <param name="input">轮次参数</param>
    /// <param name="dispatch">是否从队首派发</param>
    /// <param name="claim">目标入口持有的派工凭证</param>
    /// <returns>已接受的会话快照</returns>
    public async Task<JsonObject> Submit(string id, JsonObject input, bool dispatch = false, GoalClaim? claim = null)
    {
        var isNew = id == "";
        var workspace = await Resolve(isNew ? input.Need("workspaceId") : Get("session", id).Need("workspaceId"));
        var request = (isNew ? workspace.Id + "/new" : id) + "/" + input.Str("clientRequestId", NewId);
        var launch = false;
        var prompt = "";
        if (isNew)
        {
            id = NewId;
        }
        var projectId = Workspace(workspace).Need("projectId");
        var project = db.Find(owner, "project", projectId);
        var engine = isNew ? input.Str("engine", project?.Str("defaultEngine", "codex") ?? "codex") : Get("session", id).Need("engine");
        string? selectedTool = null;
        if (input["mcpTool"] is JsonObject selection)
        {
            if (dispatch || engine != "codex" || input.Str("mode") == "auto")
            {
                throw new ArgumentException();
            }
            selectedTool = selection.Need("name");
            var revision = selection.Need("revision");
            var catalog = await sdk.ControlCodexAsync(new(workspace.Id, "tools"), ct);
            Check(catalog.Data["items"]!.AsArray().Any(x => x!.Str("name") == selectedTool && x!.Str("revision") == revision));
        }
        if (db.Find(owner, "receipt", request) is { } saved)
        {
            var existing = Get("session", saved.Need("id"));
            Check(existing.Str("engine") == engine && existing.Str("apiMode") == input.Str("apiMode", dispatch ? existing.Str("apiMode") : ""));
            return existing;
        }
        var queued = dispatch ? Pending(id)["items"]!.AsArray().FirstOrDefault()?.AsObject() : null;
        var selectionInput = queued ?? input;
        var recipient = selectionInput.Str("model", isNew ? project?.Str("defaultModel") ?? "" : Get("session", id).Str("model"));
        if (!isNew && Get("session", id).Str("apiMode") == "direct")
        {
            ValidateTurn(Get("session", id), selectionInput);
        }
        var context = await ContextFor(workspace.Id, selectionInput, engine, recipient);
        var accepted = db.Atomic(() =>
        {
            if (db.Find(owner, "receipt", request) is { } receipt)
            {
                var prior = Get("session", receipt.Need("id"));
                Check(prior.Str("engine") == engine && prior.Str("apiMode") == input.Str("apiMode", dispatch ? prior.Str("apiMode") : ""));
                return prior;
            }
            var session = isNew ? new JsonObject
            {
                ["id"] = id, ["ownerAccountId"] = owner, ["workspaceId"] = workspace.Id,
                ["projectId"] = projectId, ["engine"] = engine,
                ["title"] = input.Str("title", "MistyBerry Agent"), ["createdAt"] = Now, ["updatedAt"] = Now,
                ["status"] = "idle", ["mode"] = "plan",
                ["model"] = engine == project?.Str("defaultEngine") ? project?["defaultModel"]?.DeepClone() : null,
                ["apiMode"] = engine == "custom" ? input.Need("apiMode") : null,
                ["effort"] = engine == "codex" ? project?["defaultEffort"]?.DeepClone() : null,
                ["latestSequence"] = 0, ["lastSequence"] = 0, ["externalSessionId"] = null, ["pendingApproval"] = null,
                ["organizationRevision"] = 0, ["organizationEdits"] = Strings("title", "favorite", "archived")
            } : Get("session", id);
            Check(session.Str("status") is not ("running" or "waiting-approval") && input.Num("expectedSequence", session.Num("latestSequence")) == session.Num("latestSequence"));
            if (dispatch)
            {
                var queue = Pending(id);
                var items = queue["items"]!.AsArray();
                Check(!queue.Flag("paused") && input.Num("queueRevision") == queue.Num("revision") && items.Count > 0 &&
                    items[0]!.Str("clientRequestId") == input.Need("clientRequestId"));
                Check(JsonNode.DeepEquals(items[0], queued));
                input = items[0]!.AsObject();
                items.RemoveAt(0);
                queue["revision"] = queue.Num("revision") + 1;
                db.Save(owner, "queue", id, queue);
            }
            if ((input["mcpTool"] is not null && selectedTool is null) || input["knowledge"] is not null)
            {
                throw new NotSupportedException();
            }
            Check(!Merging.ContainsKey((owner, projectId)));
            Check(!session.Flag("archived"));
            ValidateTurn(session, input);
            if (engine == "custom")
            {
                session["model"] = input.Str("model", session.Str("model"));
                session["mode"] = input.Str("mode", "plan");
            }
            else
            {
                if (engine != "codex" && !input.ContainsKey("effort"))
                {
                    session["effort"] = null;
                }
                foreach (var key in new[] { "model", "mode", "effort" })
                {
                    if (input.ContainsKey(key))
                    {
                        session[key] = input[key]?.DeepClone();
                    }
                }
            }
            db.Save(owner, "receipt", request, new JsonObject { ["id"] = id });
            prompt = input.Str(isNew ? "initialPrompt" : "prompt");
            if (session.Str("apiMode") != "direct")
            {
                prompt = prompt.Trim();
            }
            if (input["browserPreview"] is not null &&
                (input["browserPreview"]!.GetValueKind() != JsonValueKind.True || dispatch || selectedTool is not null ||
                 session.Str("apiMode") == "direct" || session.Str("mode") != "plan" || input.Flag("workspaceTools") ||
                 prompt is "" or "/compact" || prompt.Length + context.Text.Length + PlanInstruction.Length > ContextChars))
            {
                throw new ArgumentException();
            }
            if (context.Text.Length != 0 && (prompt.Length == 0 || prompt == "/compact" || prompt.Length + context.Text.Length > ContextChars ||
                session.Str("model") != recipient))
            {
                throw new ArgumentException();
            }
            if (isNew && prompt.Length == 0)
            {
                return db.Save(owner, "session", id, session);
            }
            ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
            if (isNew && input["title"] is null)
            {
                session["title"] = string.Concat(prompt.EnumerateRunes().Take(64));
            }
            var nextTurn = (session.Num("latestSequence") + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            session["goalDeadline"] = null;
            if (claim is not null)
            {
                ChargeGoal(session, claim, nextTurn);
            }
            session["lastError"] = null;
            session["status"] = "running";
            launch = true;
            session["turnKey"] = nextTurn;
            session["approvals"] = new JsonArray();
            var payload = context.Sources;
            payload["turnId"] = session.Str("turnKey");
            payload["mcpTool"] = selectedTool;
            if (input.Flag("browserPreview"))
            {
                payload["browserPreview"] = true;
            }
            if (session.Str("apiMode") == "assistant")
            {
                session["skipHistory"] = input.Flag("skipHistory");
                payload["skipHistory"] = input.Flag("skipHistory");
                payload["policyVersion"] = PolicyVersion;
            }
            if (engine == "codex" && prompt == "/compact")
            {
                Check(!string.IsNullOrWhiteSpace(session.Str("externalSessionId")));
                payload["operation"] = "compact";
            }
            return db.Append(session, "user", prompt, payload: payload);
        });
        if (launch)
        {
            if (input.Flag("browserPreview"))
            {
                prompt += PlanInstruction;
            }
            prompt += context.Text;
            var cancellation = new CancellationTokenSource(TurnTimeout(accepted));
            Running[id] = cancellation;
            if (engine == "custom")
            {
                PrepareModel(new(accepted, workspace, prompt, input.Flag("workspaceTools"), cancellation, context.Images));
                return accepted;
            }

            MistyBerrySdkAiCliTurnStream cliStream;
            var controlId = NewId;
            Controls[(owner, id)] = controlId;
            var turnRequest = new MistyBerrySdkAiCliTurnRequest(
                Engine: accepted.Need("engine"),
                Prompt: (selectedTool is null ? "" : $"Use the configured MCP tool {selectedTool} for this request.\n") +
                    prompt,
                Model: accepted.Str("model") is { Length: > 0 } m ? m : null,
                Mode: accepted.Str("mode", "plan"),
                Effort: accepted.Str("effort") is { Length: > 0 } eff ? eff : null,
                ExternalSessionId: accepted.Str("externalSessionId") is { Length: > 0 } ext ? ext : null,
                ExecutionMode: "workspace",
                WorkspaceId: workspace.Id,
                Scene: "mistyberry-agent", ControlId: controlId, Images: context.Images.Count == 0 ? null : context.Images);
            try
            {
                cliStream = await sdk.OpenAiCliTurnStreamAsync(turnRequest, cancellation.Token);
            }
            catch (Exception ex)
            {
                Controls.TryRemove((owner, id), out _);
                Running.TryRemove(id, out _);
                cancellation.Dispose();
                return db.Atomic(() =>
                {
                    var current = Get("session", id);
                    current["status"] = "failed";
                    current["lastError"] = ex.Message;
                    return db.Append(current, "error", ex.Message);
                });
            }

            // 后台仅消费已建立的流, 不捕获即将释放的前台 HTTP 请求上下文
            using (ExecutionContext.SuppressFlow())
            {
                _ = Task.Run(() => ExecuteTurn(accepted, workspace, prompt, false, cancellation, cliStream));
            }
        }
        return accepted;
    }

    /// <summary>
    /// 取消当前运行并等待执行器收尾
    /// </summary>
    /// <param name="id">会话标识</param>
    /// <returns>当前会话状态</returns>
    public async Task<JsonObject> Interrupt(string id)
    {
        var session = Get("session", id);
        if (Running.TryGetValue(id, out var source))
        {
            if (Controls.TryGetValue((owner, id), out var control))
            {
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(3));
                    try
                    {
                        await sdk.ControlCodexAsync(new(session.Need("workspaceId"), "interrupt", control, Engine: session.Need("engine")), timeout.Token);
                        lock (source)
                        {
                            if (Running.TryGetValue(id, out var active) && active == source)
                            {
                                source.CancelAfter(TimeSpan.FromSeconds(5));
                            }
                        }
                        return Get("session", id);
                    }
                    catch (Exception ex) when (ex is MistyBerrySdkException or OperationCanceledException or HttpRequestException)
                    {
                        // 旧内核或 CLI 无确认时仍可关闭当前流, 不影响下一轮
                    }
                }
            }
            lock (source)
            {
                if (Running.TryGetValue(id, out var current) && current == source)
                {
                    source.Cancel();
                }
            }
        }
        return session;
    }
}
