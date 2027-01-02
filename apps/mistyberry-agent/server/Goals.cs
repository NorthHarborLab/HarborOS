namespace MistyBerry.Agent.Server;

/// <summary>
/// 用前台目标约束自动续发, 以数据库受理轮次为准结算额度
/// </summary>
internal sealed partial class Agent
{
    /// <summary>
    /// 仅由目标入口构造的派工凭证
    /// </summary>
    /// <param name="Revision">目标版本</param>
    /// <param name="Automatic">自动续发</param>
    /// <param name="TeamRevision">团队版本</param>
    internal sealed record GoalClaim(int Revision, bool Automatic, int? TeamRevision);

    /// <summary>
    /// 将时间限制同时应用于提交, 领取和模型调用
    /// </summary>
    /// <param name="session">会话快照</param>
    /// <param name="seconds">本次允许的最长秒数</param>
    /// <returns>剩余可运行时间</returns>
    private static TimeSpan TurnTimeout(JsonObject session, int seconds = 1800)
    {
        var limit = TimeSpan.FromSeconds(seconds);
        if (!DateTimeOffset.TryParse(session.Str("goalDeadline"), out var deadline))
        {
            return limit;
        }
        var left = deadline - DateTimeOffset.UtcNow;
        return left <= TimeSpan.Zero ? TimeSpan.Zero : left < limit ? left : limit;
    }

    /// <summary>
    /// 读取最新进度并根据用户插话, 预约窗口和预算派生状态
    /// </summary>
    /// <param name="session">当前会话</param>
    /// <returns>目标快照</returns>
    private JsonObject GoalState(JsonObject session)
    {
        var id = session.Need("id");
        var goal = db.Find(owner, "goal", id) ?? EmptyGoal(id, 0);
        var now = DateTimeOffset.UtcNow;
        var sequence = session.Num("latestSequence");
        goal["latestSequence"] = sequence;
        goal["status"] = goal switch
        {
            _ when goal["objective"] is null => "empty",
            _ when goal.Str("turnKey") != session.Str("turnKey") => "changed",
            _ when goal.Flag("complete") => "complete",
            _ when session.Str("status") == "waiting-approval" => "approval",
            _ when session.Str("status") == "running" => "running",
            _ when goal.Num("usedTurns") >= goal.Num("maxTurns") => "limit",
            _ when DateTimeOffset.TryParse(goal.Str("deadline"), out var end) && end <= now => "expired",
            _ when goal.Flag("paused") => "paused",
            _ when DateTimeOffset.TryParse(goal.Str("scheduledFor"), out var due) =>
                due > now ? "scheduled" : now > due.AddMinutes(15) ? "missed" : "due",
            _ when goal.Num("usedTurns") == 0 => "ready",
            _ when session.Str("status") != "completed" => "failed",
            _ => goal.Str("result", "review")
        };
        return goal;
    }

    /// <summary>
    /// 保留清空后的递增版本, 避免旧窗口复用凭证
    /// </summary>
    /// <param name="id">会话标识</param>
    /// <param name="revision">版本号</param>
    /// <returns>空目标</returns>
    private static JsonObject EmptyGoal(string id, int revision) => new()
    {
        ["sessionId"] = id, ["revision"] = revision, ["objective"] = null, ["criterion"] = null,
        ["usedTurns"] = 0, ["maxTurns"] = 0, ["minutes"] = 0, ["deadline"] = null, ["scheduledFor"] = null
    };

    /// <summary>
    /// 对目标保存, 预约, 暂停及用户验收执行乐观并发检查
    /// </summary>
    /// <param name="id">会话标识</param>
    /// <param name="input">目标命令</param>
    /// <returns>最新目标状态</returns>
    private JsonObject SessionGoal(string id, JsonObject input) => db.Atomic(() =>
    {
        var session = Get("session", id);
        var goal = GoalState(session);
        var action = input.Need("action");
        if (action == "snapshot")
        {
            return goal;
        }
        var revision = goal.Num("revision");
        Check(!Merging.ContainsKey((owner, session.Need("projectId"))) && revision == input.Num("revision", -1) && session.Str("apiMode") != "direct" &&
            session.Str("engine") != "deepseek-harness" && !session.Flag("archived"));
        var state = goal.Need("status");
        Check(action == "save" ? state == "empty" : state != "empty");
        Check(action == "pause" || session.Str("status") is not ("running" or "waiting-approval"));
        switch (action)
        {
            case "save":
                var objective = input.Need("objective").Trim();
                var criterion = input.Need("criterion").Trim();
                if (objective.Length > 2000 || criterion.Length > 1000 ||
                    input.Num("maxTurns") is < 1 or > 8 || input.Num("minutes") is < 1 or > 120)
                {
                    throw new ArgumentException();
                }
                goal["objective"] = objective;
                goal["criterion"] = criterion;
                goal["maxTurns"] = input.Num("maxTurns");
                goal["minutes"] = input.Num("minutes");
                goal["turnKey"] = session.Str("turnKey");
                break;
            case "schedule":
                var delay = input.Num("delaySeconds");
                if (input.Flag("offline") || delay is < 10 or > 604800)
                {
                    throw new ArgumentException();
                }
                var due = DateTimeOffset.UtcNow.AddSeconds(delay);
                Check(state is "ready" or "paused" or "next" && input.Num("expectedSequence", -1) == session.Num("latestSequence") &&
                    (!DateTimeOffset.TryParse(goal.Str("deadline"), out var end) || due < end) &&
                    Pending(id)["items"]!.AsArray().Count == 0 && Member(Team(session.Need("projectId")), id) is null);
                goal["paused"] = false;
                goal["scheduledFor"] = due.ToString("O");
                break;
            case "pause":
                Check(state != "complete");
                goal["paused"] = true;
                goal["scheduledFor"] = null;
                break;
            case "finish":
                Check(state is not ("changed" or "complete" or "scheduled" or "due" or "missed"));
                goal["complete"] = true;
                break;
            case "clear":
                goal = EmptyGoal(id, revision);
                break;
            default:
                throw new ArgumentException();
        }
        goal["revision"] = revision + 1;
        db.Save(owner, "goal", id, goal);
        return GoalState(session);
    });

    /// <summary>
    /// 从已保存的目标构造只读轮次, 不接收调用方拼装的提示或工具选项
    /// </summary>
    /// <param name="args">会话, 请求标识, 目标版本, 事件游标和团队版本</param>
    /// <returns>已受理会话</returns>
    private async Task<JsonObject> AdvanceGoal(JsonArray args)
    {
        if (args.Count is not (5 or 6))
        {
            throw new ArgumentException();
        }
        var id = args[0]!.GetValue<string>();
        var session = Get("session", id);
        var request = args[1]!.GetValue<string>();
        ArgumentException.ThrowIfNullOrWhiteSpace(request);
        var claim = new GoalClaim(args[2]!.GetValue<int>(), args[4]!.GetValue<bool>(), args.ElementAtOrDefault(5)?.GetValue<int>());
        var goal = GoalState(session);
        var input = new JsonObject
        {
            ["clientRequestId"] = request, ["expectedSequence"] = args[3]!.GetValue<int>(), ["mode"] = "plan",
            ["prompt"] = $"""
                Analyze in read-only mode. Report progress against the acceptance criterion, evidence and gaps.
                End with a separate line [MISTYBERRY_NEXT] only if another analysis turn can make progress without human input.
                End with [MISTYBERRY_BLOCKED] for missing input, otherwise [MISTYBERRY_REVIEW]. Never declare user acceptance.
                Objective: {goal.Str("objective")}
                Acceptance criterion: {goal.Str("criterion")}
                Turn: {goal.Num("usedTurns") + 1}/{goal.Num("maxTurns")}
                """
        };
        if (session.Str("engine") == "custom")
        {
            input["apiMode"] = "assistant";
        }
        if (claim.TeamRevision.HasValue)
        {
            var team = Team(session.Need("projectId"));
            Check(team.Num("revision") == claim.TeamRevision && Member(team, id) is not null);
            await CheckWorktrees(team);
        }
        return await Submit(id, input, claim: claim);
    }

    /// <summary>
    /// 与用户事件和去重回执一起原子核销目标及团队轮数
    /// </summary>
    /// <param name="session">待受理会话</param>
    /// <param name="claim">已校验的派工凭证</param>
    /// <param name="key">即将生成的轮次标识</param>
    private void ChargeGoal(JsonObject session, GoalClaim claim, string key)
    {
        var id = session.Need("id");
        var goal = GoalState(session);
        var status = goal.Str("status");
        Check(session.Str("apiMode") != "direct" && session.Str("engine") != "deepseek-harness" &&
            claim.Revision == goal.Num("revision") && Pending(id)["items"]!.AsArray().Count == 0 &&
            status is "ready" or "paused" or "review" or "blocked" or "failed" or "due" or "next");
        var team = Team(session.Need("projectId"));
        var member = Member(team, id);
        if (member is not null || claim.TeamRevision.HasValue)
        {
            Check(member is not null && team.Num("revision") == claim.TeamRevision && !team.Flag("paused") &&
                team["members"]!.AsArray().Count >= 2 && team.Num("usedTurns") < team.Num("maxTurns") &&
                status is "ready" or "next" or "paused");
            CheckMembers(team, true);
            if (member!.Str("after") is { Length: > 0 } prior)
            {
                Check(GoalState(Get("session", prior)).Str("status") == "complete");
            }
            team["usedTurns"] = team.Num("usedTurns") + 1;
            SaveTeam(team);
        }
        if (claim.Automatic)
        {
            Check(!string.IsNullOrWhiteSpace(session.Str("model")) &&
                (status is "next" or "due" || member is not null && status == "ready"));
        }
        goal["turnKey"] = key;
        goal["paused"] = false;
        goal["result"] = null;
        goal["scheduledFor"] = null;
        goal["deadline"] ??= DateTimeOffset.UtcNow.AddMinutes(goal.Num("minutes")).ToString("O");
        goal["revision"] = claim.Revision + 1;
        goal["usedTurns"] = goal.Num("usedTurns") + 1;
        session["goalDeadline"] = goal.Str("deadline");
        db.Save(owner, "goal", id, goal);
    }
}
