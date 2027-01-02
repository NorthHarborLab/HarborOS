namespace MistyBerry.Agent.Server;

/// <summary>
/// 校验项目团队的成员身份, 依赖拓扑和独立工作树
/// </summary>
internal sealed partial class Agent
{
    /// <summary>
    /// 按项目读取账号私有的派工清单
    /// </summary>
    /// <param name="project">项目标识</param>
    /// <returns>当前团队</returns>
    private JsonObject Team(string project) => db.Find(owner, "team", project) ?? new JsonObject
    {
        ["projectId"] = project, ["revision"] = 0, ["maxTurns"] = 0, ["usedTurns"] = 0,
        ["paused"] = false, ["unavailable"] = false, ["members"] = new JsonArray()
    };

    /// <summary>
    /// 查找参与团队受控派工的会话
    /// </summary>
    /// <param name="team">当前清单</param>
    /// <param name="id">会话标识</param>
    /// <returns>团队成员</returns>
    private static JsonNode? Member(JsonObject team, string id) =>
        team["members"]!.AsArray().FirstOrDefault(m => m!.Str("sessionId") == id);

    /// <summary>
    /// 递增派工版本并使旧合并预览失效
    /// </summary>
    /// <param name="team">待保存清单</param>
    /// <returns>更新后的团队</returns>
    private JsonObject SaveTeam(JsonObject team)
    {
        team["revision"] = team.Num("revision") + 1;
        return db.Save(owner, "team", team.Need("projectId"), team);
    }

    /// <summary>
    /// 验证成员属于本项目及独立会话, 前置依赖只能指向前面的成员
    /// </summary>
    /// <param name="team">团队清单</param>
    /// <param name="idle">是否要求没有待处理的任务</param>
    private void CheckMembers(JsonObject team, bool idle)
    {
        var seen = new HashSet<string>();
        var spaces = new HashSet<string>();
        foreach (var item in team["members"]!.AsArray())
        {
            var row = item ?? throw new ArgumentException();
            var id = row.Need("sessionId");
            var session = Get("session", id);
            Check((row.Str("after") == "" || seen.Contains(row.Str("after"))) && seen.Add(id) && spaces.Add(row.Need("workspaceId")) &&
                !session.Flag("archived") && session.Str("projectId") == team.Need("projectId") &&
                session.Str("workspaceId") == row.Str("workspaceId") && session.Str("engine") == row.Need("engine") &&
                session.Str("apiMode") != "direct" && session.Str("engine") != "deepseek-harness");
            var goal = GoalState(session);
            Check(goal.Str("status") is not ("empty" or "changed") && goal["scheduledFor"] is null);
            if (idle)
            {
                Check(session.Str("status") is not ("running" or "waiting-approval") && Pending(id)["items"]!.AsArray().Count == 0);
            }
        }
    }

    /// <summary>
    /// 复核工作树属于同一仓库并拒绝重复分支, 冲突和跨树修改同一路径
    /// </summary>
    /// <param name="team">团队清单</param>
    /// <returns>检查任务</returns>
    private async Task CheckWorktrees(JsonObject team)
    {
        var project = team.Need("projectId");
        var root = await Resolve(project);
        var common = await Git(root, "rev-parse", "--path-format=absolute", "--git-common-dir");
        var paths = new HashSet<string>();
        var branches = new HashSet<string>();
        var edits = new Dictionary<string, string>();
        foreach (var member in team["members"]!.AsArray())
        {
            var space = await Resolve(member!.Need("workspaceId"));
            Check(Workspace(space).Str("projectId") == project && paths.Add(space.RootPath) &&
                await Git(space, "rev-parse", "--path-format=absolute", "--git-common-dir") == common);
            var status = await Status(space);
            var branch = status.Need("branchName");
            Check(branch != "(detached)" && branches.Add(branch) && status.Str("headOid") != "(initial)");
            foreach (var item in status["files"]!.AsArray())
            {
                var file = item ?? throw new ArgumentException();
                Check(!file.Flag("conflicted"));
                foreach (var path in new[] { file.Need("path"), file.Str("originalPath") })
                {
                    if (path.Length > 0)
                    {
                        Check(edits.TryAdd(path, space.Id) || edits[path] == space.Id);
                    }
                }
            }
        }
    }

    /// <summary>
    /// 在保存成员时核实工作树及预算, 暂停和清空不依赖失效工作区
    /// </summary>
    /// <param name="project">项目标识</param>
    /// <param name="command">团队操作</param>
    /// <returns>新团队清单</returns>
    private async Task<JsonObject> ProjectTeam(string project, JsonObject command)
    {
        var team = Team(project);
        var action = command.Need("action");
        if (!command.Flag("custom") && team["members"]!.AsArray().Any(m => m!.Str("engine") == "custom"))
        {
            Check(action == "snapshot");
            team["members"] = new JsonArray();
            team["unavailable"] = true;
        }
        if (action == "snapshot")
        {
            return team;
        }
        var revision = command.Num("revision", -1);
        Check(revision == team.Num("revision"));
        switch (action)
        {
            case "save":
                if (command["members"] is not JsonArray { Count: >= 1 and <= 4 } members ||
                    command.Num("maxTurns") is < 1 or > 32 || command.Num("maxTurns") < team.Num("usedTurns"))
                {
                    throw new ArgumentException();
                }
                var slots = new JsonArray();
                foreach (var row in members)
                {
                    if (row is not JsonObject slot || slot.Any(e => e.Key is not ("sessionId" or "workspaceId" or "engine" or "after")))
                    {
                        throw new ArgumentException();
                    }
                    Check(command.Flag("custom") || slot.Str("engine") != "custom");
                    slots.Add(slot.DeepClone());
                }
                team["members"] = slots;
                team["maxTurns"] = command.Num("maxTurns");
                CheckMembers(team, false);
                await CheckWorktrees(team);
                break;
            case "clear":
                team["members"] = new JsonArray();
                team["maxTurns"] = 0;
                team["usedTurns"] = 0;
                team["paused"] = false;
                break;
            case "pause" or "resume":
                Check(team.Num("maxTurns") > 0);
                team["paused"] = action == "pause";
                break;
            default:
                throw new ArgumentException();
        }
        return db.Atomic(() =>
        {
            Check(Team(project).Num("revision") == revision && !Merging.ContainsKey((owner, project)));
            if (action == "save")
            {
                CheckMembers(team, false);
            }
            return SaveTeam(team);
        });
    }
}
