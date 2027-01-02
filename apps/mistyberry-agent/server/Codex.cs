using System.Collections.Concurrent;

namespace MistyBerry.Agent.Server;

/// <summary>
/// 连接前台会话交互与内核受限的 Codex 协议
/// </summary>
internal sealed partial class Agent
{
    /// <summary>
    /// 只在执行期间持有控制标识, 不下发给窗口或写入会话
    /// </summary>
    private static readonly ConcurrentDictionary<(string Owner, string Session), string> Controls = new();

    /// <summary>
    /// 对同一次导入和追加请求排重, 防止多窗口并发重放
    /// </summary>
    private static readonly ConcurrentDictionary<(string Owner, string Key), byte> InFlight = new();

    /// <summary>
    /// 记录增量工具活动及等待中的交互, 多个审批按到达顺序展示
    /// </summary>
    /// <param name="id">应用会话编号</param>
    /// <param name="evt">内核已过滤的事件</param>
    private void RecordInteraction(string id, MistyBerrySdkAiCliTurnEvent evt)
    {
        var data = Decode(evt.Content ?? throw new ArgumentException());
        db.Atomic(() =>
        {
            var current = Get("session", id);
            if (evt.Kind == "approval")
            {
                var pending = current["approvals"]!.AsArray();
                pending.Add(data.DeepClone());
                current["status"] = "waiting-approval";
                current["pendingApproval"] = pending[0]!.DeepClone();
                return db.Append(current, "approval", data.Str("command"), payload: data);
            }
            if (evt.Kind == "question")
            {
                return db.Append(current, "status", "dev.input.requested", payload: data);
            }
            var detail = data.Str("detail");
            data.Remove("detail");
            if (data.Str("type") is "dev.history.compacting" or "dev.history.compacted")
            {
                return db.Append(current, "status", detail, payload: data);
            }
            if (data.Str("method") == "turn/diff/updated")
            {
                data["type"] = "turnDiff";
                data["diff"] = detail;
            }
            else if (data.Str("method") == "turn/plan/updated")
            {
                data["type"] = "plan";
            }
            return db.Append(current, "tool", detail, evt.ToolName, data);
        });
    }

    /// <summary>
    /// 对同一轮次的一次请求串行执行, 用户答案只转发不落盘
    /// </summary>
    /// <param name="operation">追加, 审批或回答</param>
    /// <param name="args">工作台参数</param>
    /// <returns>最新会话快照</returns>
    private async Task<JsonObject> ControlTurn(string operation, JsonArray args)
    {
        if (args.Count < 3 || args[0] is null || args[1] is null)
        {
            throw new ArgumentException();
        }
        var id = args[0]!.GetValue<string>();
        var key = args[1]!.GetValue<string>();
        var session = Get("session", id);
        var steer = operation == "steerTurn";
        var answer = operation == "answerInput";
        var action = steer ? "steer" : answer ? "answer" : args[2]?.GetValue<bool>() == true ? "approve" : "decline";
        var receipt = id + "/" + action + "/" + key + (steer ? "/" + args[2]?.ToString() : "");
        if (db.Find(owner, "control", receipt) is not null)
        {
            return session;
        }
        Check(Controls.TryGetValue((owner, id), out var control) && InFlight.TryAdd((owner, receipt), 0));
        try
        {
            string[][]? rows = null;
            string? text = null;
            if (steer)
            {
                Check(args.Count == 4 && session.Str("turnKey") == key && session.Str("status") == "running" && !string.IsNullOrWhiteSpace(args[2]?.ToString()));
                text = args[3]?.GetValue<string>()?.Trim();
                ArgumentException.ThrowIfNullOrWhiteSpace(text);
            }
            else if (answer)
            {
                rows = args[2]?.AsArray().Select(row => row!.AsArray().Select(s => s!.GetValue<string>()).ToArray()).ToArray();
            }
            else
            {
                Check(session["pendingApproval"]?.Str("approvalId") == key);
            }
            await sdk.ControlCodexAsync(new(session.Need("workspaceId"), action, control, key, text, rows, Engine: session.Need("engine")), ct);
            return db.Atomic(() =>
            {
                var current = Get("session", id);
                db.Save(owner, "control", receipt, new JsonObject { ["accepted"] = true });
                if (current.Str("turnKey") != session.Str("turnKey") || current.Str("status") is not ("running" or "waiting-approval"))
                {
                    return current;
                }
                if (steer)
                {
                    return db.Append(current, "status", text!, payload: new JsonObject { ["turnId"] = key, ["type"] = "dev.steer.requested" });
                }
                if (answer)
                {
                    return db.Append(current, "status", "dev.input.closed", payload: new JsonObject { ["type"] = "dev.input.closed", ["inputId"] = key });
                }
                var pending = current["approvals"]!.AsArray();
                Check(pending.Count > 0 && pending[0]!.Str("approvalId") == key);
                pending.RemoveAt(0);
                current["pendingApproval"] = pending.FirstOrDefault()?.DeepClone();
                current["status"] = pending.Count > 0 ? "waiting-approval" : "running";
                return db.Append(current, "status", action, payload: new JsonObject { ["approvalId"] = key });
            });
        }
        finally
        {
            InFlight.TryRemove((owner, receipt), out _);
        }
    }

    /// <summary>
    /// 在同一工作区预览或接续本机 Codex 历史, 按版本拒绝过时的导入或分叉请求
    /// </summary>
    /// <param name="operation">历史目录, 预览或接续</param>
    /// <param name="args">工作区, 引擎和用户选择</param>
    /// <returns>历史页, 预览或已持久化的本地会话</returns>
    private async Task<JsonObject> History(string operation, JsonArray args)
    {
        if (args.Count < 2 || !MistyBerry.AiRuntime.LocalProfile.IsWorkspaceEngine(args[1]?.ToString()))
        {
            throw new NotSupportedException();
        }
        var workspace = await Resolve(args[0]!.GetValue<string>());
        var engine = args[1]!.ToString();
        if (operation == "nativeHistory")
        {
            return (await sdk.ControlCodexAsync(new(workspace.Id, "list", Engine: engine, Text: args.Count > 2 ? args[2]?.ToString() : null), ct)).Data;
        }
        var selection = args[2]?.AsObject() ?? throw new ArgumentException();
        var externalId = selection.Need("externalId");
        if (operation == "previewHistory")
        {
            return (await sdk.ControlCodexAsync(new(workspace.Id, "read", Engine: engine, ThreadId: externalId), ct)).Data;
        }
        var action = selection.Need("action");
        if (action is not ("import" or "fork"))
        {
            throw new ArgumentException();
        }
        var receipt = workspace.Id + "/history/" + engine + "/" + selection.Need("clientRequestId");
        Check(InFlight.TryAdd((owner, receipt), 0));
        try
        {
            if (db.Find(owner, "receipt", receipt) is { } saved)
            {
                return Get("session", saved.Need("id"));
            }
            var revision = selection.Need("revision");
            var preview = (await sdk.ControlCodexAsync(new(workspace.Id, action == "fork" ? "fork" : "read",
                ThreadId: externalId, Engine: engine, Revision: revision, ThroughTurnId: selection["throughTurnId"]?.ToString()), ct)).Data;
            Check(action == "fork" || revision == preview.Need("revision"));
            var entry = preview["entry"]!;
            return db.Atomic(() =>
            {
                var thread = entry.Need("externalId");
                var existing = db.List(owner, "session").FirstOrDefault(row => row.Str("workspaceId") == workspace.Id &&
                    row.Str("engine") == engine && row.Str("externalSessionId") == thread);
                var id = existing?.Need("id") ?? NewId;
                db.Save(owner, "receipt", receipt, new JsonObject { ["id"] = id });
                if (existing is not null)
                {
                    return existing;
                }
                var session = new JsonObject
                {
                    ["id"] = id, ["ownerAccountId"] = owner, ["workspaceId"] = workspace.Id,
                    ["projectId"] = Workspace(workspace).Need("projectId"), ["engine"] = engine,
                    ["title"] = entry.Need("title"), ["createdAt"] = Now, ["updatedAt"] = Now,
                    ["status"] = "idle", ["mode"] = engine == "deepseek-harness" ? "default" : "plan", ["model"] = null, ["effort"] = null,
                    ["latestSequence"] = 0, ["lastSequence"] = 0, ["externalSessionId"] = thread, ["pendingApproval"] = null,
                    ["organizationRevision"] = 0, ["organizationEdits"] = Strings("title", "favorite", "archived")
                };
                foreach (var row in preview["messages"]!.AsArray())
                {
                    db.Append(session, row!.Need("role"), row!.Need("text"));
                }
                return db.Save(owner, "session", id, session);
            });
        }
        finally
        {
            InFlight.TryRemove((owner, receipt), out _);
        }
    }
}
