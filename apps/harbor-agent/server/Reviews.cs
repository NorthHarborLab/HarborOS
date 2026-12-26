namespace Harbor.Agent.Server;

/// <summary>
/// 管理私有审阅和限时受邀讨论
/// </summary>
internal sealed partial class Agent
{
    /// <summary>
    /// 判断受邀访问是否仍有效
    /// </summary>
    /// <param name="row">审阅记录</param>
    /// <returns>是否有权查看</returns>
    private bool Invited(JsonObject row) => row.Str("recipientAccountId") == owner && !row.Flag("revoked")
        && DateTimeOffset.TryParse(row.Str("expiresAt"), out var until) && until > DateTimeOffset.UtcNow;

    /// <summary>
    /// 生成不带原文和讨论记录的索引
    /// </summary>
    /// <param name="row">完整审阅</param>
    /// <returns>审阅摘要</returns>
    private static JsonObject Metadata(JsonObject row)
    {
        row.Remove("source");
        row.Remove("comments");
        row.Remove("excerpt");
        return row;
    }

    /// <summary>
    /// 校验会话来源和接收者并处理审阅命令
    /// </summary>
    /// <param name="operation">审阅操作</param>
    /// <param name="input">选区或讨论命令</param>
    /// <returns>摘要列表或讨论内容</returns>
    public JsonObject Reviews(string operation, JsonObject input) => db.Atomic(() =>
    {
        var sent = input.Str("direction", "sent") == "sent";
        var source = input["source"] as JsonObject;
        JsonObject Comment() => new() { ["authorId"] = owner, ["text"] = input.Need("comment"), ["createdAt"] = Now };
        if (operation == "create")
        {
            ArgumentNullException.ThrowIfNull(source);
            var session = Get("session", source.Need("sessionId"));
            var start = source.Num("startSequence");
            var end = source.Num("endSequence");
            var excerpt = input.Need("excerpt");
            Check(start > 0 && end >= start && end <= session.Num("latestSequence") && excerpt.Length <= 16000);
            var text = string.Concat(db.Events(owner, session.Need("id"), start - 1)
                .TakeWhile(e => e.Num("sequence") <= end).Select(e => e.Str("content")));
            Check(text.ReplaceLineEndings("\n").Contains(excerpt.ReplaceLineEndings("\n"), StringComparison.Ordinal));
            var recipient = input["recipientAccountId"]?.ToString();
            var minutes = input.Num("minutes");
            Check(recipient is null || (recipient != owner && minutes is 15 or 60 or 1440));
            var requestId = input.Need("requestId");
            if (db.Find(owner, "reviewRequest", requestId) is { } receipt)
            {
                var existing = db.Find("shared", "review", receipt.Need("id"))!;
                Check(existing.Str("excerpt") == excerpt && existing["recipientAccountId"]?.ToString() == recipient);
                return Metadata(existing);
            }
            var key = NewId;
            var review = new JsonObject
            {
                ["reviewId"] = key, ["source"] = source.DeepClone(), ["ownerAccountId"] = owner,
                ["recipientAccountId"] = recipient, ["expiresAt"] = recipient is null ? null : DateTimeOffset.UtcNow.AddMinutes(minutes).ToString("O"),
                ["first"] = input.Num("first"), ["last"] = input.Num("last"), ["kind"] = text.Contains("```diff") ? "差异" : "代码",
                ["resolved"] = false, ["revoked"] = false, ["revision"] = 1, ["excerpt"] = excerpt,
                ["comments"] = new JsonArray(Comment())
            };
            db.Save("shared", "review", key, review);
            db.Save(owner, "reviewRequest", requestId, new JsonObject { ["id"] = key });
            return Metadata(review);
        }
        if (operation == "list")
        {
            var items = db.List("shared", "review")
                .Where(r => (sent ? r.Str("ownerAccountId") == owner : Invited(r)) && (source is null || JsonNode.DeepEquals(source, r["source"])))
                .Select(Metadata).ToArray();
            return new JsonObject { ["items"] = new JsonArray(items), ["beforeReviewId"] = null };
        }
        if (operation != "thread")
        {
            throw new NotSupportedException();
        }
        var id = input.Need("reviewId");
        var row = db.Find("shared", "review", id) ?? throw new KeyNotFoundException();
        if (sent ? row.Str("ownerAccountId") != owner : !Invited(row))
        {
            throw new KeyNotFoundException();
        }
        var action = input.Need("action");
        Check(input.Num("revision") == row.Num("revision"));
        switch (action)
        {
            case "open":
                return row;
            case "reply":
                Check(!row.Flag("resolved"));
                row["comments"]!.AsArray().Add((JsonNode)Comment());
                break;
            case "resolve" or "reopen" when sent:
                row["resolved"] = action == "resolve";
                break;
            case "revoke" when sent:
                row["revoked"] = true;
                break;
            default:
                throw new ArgumentException();
        }
        row["revision"] = row.Num("revision") + 1;
        return db.Save("shared", "review", id, row);
    });

    /// <summary>
    /// 读取任务中心和工作台辅助信息
    /// </summary>
    /// <param name="operation">工作台方法名</param>
    /// <param name="input">查询参数</param>
    /// <returns>工作台视图</returns>
    public async Task<JsonNode> WorkbenchAsync(string operation, JsonObject input)
    {
        var args = input["args"]?.AsArray() ?? throw new ArgumentException();
        switch (operation)
        {
            case "extensions":
            {
                var wsId = args[0]?.ToString() ?? string.Empty;
                var engine = args[1]?.ToString() ?? string.Empty;
                var kind = args[2]?.ToString() ?? string.Empty;
                string? rootPath = null;
                if (!string.IsNullOrWhiteSpace(wsId))
                {
                    try
                    {
                        rootPath = (await Resolve(wsId)).RootPath;
                    }
                    catch (KeyNotFoundException)
                    {
                    }
                }

                var result = await sdk.ListAiCliExtensionsAsync(new(engine, kind, rootPath), ct);
                return new JsonObject
                {
                    ["engine"] = result.Engine,
                    ["kind"] = result.Kind,
                    ["items"] = new JsonArray(result.Items.Select(item => (JsonNode)new JsonObject
                    {
                        ["name"] = item.Name,
                        ["transport"] = item.Transport,
                        ["enabled"] = item.Enabled,
                        ["manageable"] = item.Manageable,
                        ["lifecycle"] = item.Lifecycle,
                    }).ToArray()),
                };
            }
            case "changeExtension":
            {
                var engine = args[1]?.ToString() ?? string.Empty;
                var kind = args[2]?.ToString() ?? string.Empty;
                var name = args[3]?.ToString() ?? string.Empty;
                var enabled = args[4]?.GetValue<bool>() ?? false;
                var reviewId = args.Count > 5 ? args[5]?.ToString() : null;
                var result = await sdk.ChangeAiCliExtensionAsync(new(engine, kind, name, enabled, reviewId), ct);
                return new JsonObject
                {
                    ["engine"] = result.Engine,
                    ["kind"] = result.Kind,
                    ["name"] = result.Name,
                    ["enabled"] = result.Enabled,
                    ["reviewId"] = result.ReviewId,
                };
            }
            case "draftGitCommitMessage":
            {
                var payload = args.Count > 1 ? args[1]?.AsObject() : input;
                var engine = payload?.Str("engine", "codex") ?? "codex";
                var model = payload?.Str("model", "default") ?? "default";
                var prompt = payload?.Str("prompt") ?? throw new ArgumentException();
                if (engine == "custom")
                {
                    var reply = await sdk.ChatCompletionAsync(
                        new HarborSdkAiChatRequest(Prompt: prompt, ModelLogicalName: model == "default" ? null : model),
                        ct);
                    return new JsonObject { ["engine"] = engine, ["model"] = reply.ModelLogicalName, ["message"] = reply.Reply.Trim() };
                }

                var completed = await sdk.CompleteAiCliTextAsync(
                    new HarborSdkAiCliCompleteRequest(engine, model, prompt, "harbor-agent.commit-draft"),
                    ct);
                return new JsonObject { ["engine"] = completed.Engine, ["model"] = completed.Model, ["message"] = completed.Text };
            }
            case "taskCenter":
                var query = args[0]!;
                var tasks = db.List(owner, "session").Select(s =>
                {
                    var queue = Pending(s.Need("id"));
                    s["queued"] = queue["items"]!.AsArray().Count;
                    s["paused"] = queue.Flag("paused");
                    s["sessionId"] = s.Str("id");
                    s["projectName"] = db.Find(owner, "project", s.Str("projectId"))?.Str("name") ?? s.Str("projectId");
                    s["workspaceName"] = s.Str("workspaceId");
                    s["goal"] = null;
                    return s;
                }).Where(s => query.Str("scope") switch
                {
                    "active" => s.Str("status") == "running" || s.Num("queued") > 0,
                    "running" => s.Str("status") == "running",
                    "queue" => s.Num("queued") > 0,
                    "complete" => s.Str("status") is "completed" or "failed" or "interrupted",
                    _ => false
                }).ToList();
                var size = Math.Clamp(query.Num("pageSize", 20), 1, 100);
                return new JsonObject { ["total"] = tasks.Count, ["items"] = new JsonArray(tasks.Skip((query.Num("page", 1) - 1) * size).Take(size).ToArray()) };
            case "searchMessages":
                var matches = new List<JsonObject>();
                foreach (var session in db.List(owner, "session").Where(s => s.Str("workspaceId") == args[0]!.ToString()))
                {
                    foreach (var e in db.Events(owner, session.Need("id"), 0).Where(e => e.Str("content").Contains(args[1]!.ToString(), StringComparison.OrdinalIgnoreCase)))
                    {
                        matches.Add(new JsonObject { ["sessionId"] = session.Str("id"), ["sequence"] = e.Num("sequence"), ["excerpt"] = e.Str("content") });
                    }
                }
                return new JsonObject { ["items"] = new JsonArray(matches.ToArray()), ["beforeSessionId"] = null };
            case "sessionGoal" when args[1]!.Str("action") == "snapshot":
                var id = args[0]!.ToString();
                return new JsonObject { ["sessionId"] = id, ["status"] = "empty", ["revision"] = 0, ["latestSequence"] = Get("session", id).Num("latestSequence") };
            case "projectTeam" when args[1]!.Str("action") == "snapshot":
                return new JsonObject { ["projectId"] = args[0]!.ToString(), ["revision"] = 0, ["members"] = new JsonArray(), ["unavailable"] = true };
            case "listSshKeys":
                return new JsonObject { ["sshDirectory"] = "", ["items"] = new JsonArray(), ["total"] = 0 };
            default:
                throw new NotSupportedException();
        }
    }
}
