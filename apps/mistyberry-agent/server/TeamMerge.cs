using System.Collections.Concurrent;

namespace MistyBerry.Agent.Server;

/// <summary>
/// 将工作树合并限制在已预览的提交和本地分支
/// </summary>
internal sealed partial class Agent
{
    /// <summary>
    /// 串行保护同一项目的合并和派工
    /// </summary>
    private static readonly ConcurrentDictionary<(string, string), byte> Merging = new();

    /// <summary>
    /// 仅允许合并已验收的成员分支, 两端均须没有在途任务
    /// </summary>
    /// <param name="team">团队清单</param>
    /// <param name="source">来源工作区</param>
    /// <param name="target">目标工作区</param>
    private void CheckMerge(JsonObject team, string source, string target)
    {
        var members = team["members"]!.AsArray();
        var from = members.FirstOrDefault(m => m!.Str("workspaceId") == source);
        Check(source != target && from is not null && (target == team.Str("projectId") || members.Any(m => m!.Str("workspaceId") == target)));
        CheckMembers(team, true);
        Check(GoalState(Get("session", from!.Need("sessionId"))).Str("status") == "complete");
        foreach (var session in db.List(owner, "session").Where(s => s.Str("workspaceId") == source || s.Str("workspaceId") == target))
        {
            Check(session.Str("status") is not ("running" or "waiting-approval") && Pending(session.Need("id"))["items"]!.AsArray().Count == 0);
        }
    }

    /// <summary>
    /// 用固定参数预演三方合并, 在更新前锁定两个分支和路径列表
    /// </summary>
    /// <param name="team">已核对的团队</param>
    /// <param name="source">来源工作区</param>
    /// <param name="target">目标工作区</param>
    /// <returns>预览信息</returns>
    private async Task<JsonObject> MergePreview(JsonObject team, MistyBerrySdkSharedWorkspace source, MistyBerrySdkSharedWorkspace target)
    {
        var from = await Status(source);
        var to = await Status(target);
        Check(from.Flag("isClean") && to.Flag("isClean") && from.Str("branchName") != to.Str("branchName") &&
            to.Need("branchName") != "(detached)" && from.Need("branchName") != "(detached)");
        var left = from.Need("headOid");
        var right = to.Need("headOid");
        var basis = (await Git(target, "merge-base", right, left)).Trim();
        var outcome = basis == left ? "current" : basis == right ? "fast-forward" : "merge";
        var compared = left;
        if (outcome == "merge")
        {
            var test = await sdk.ExecHostCommandAsync(new("git", ["-c", "core.hooksPath=/dev/null",
                "merge-tree", "--write-tree", right, left], target.RootPath, 30, true), ct);
            Check(!test.TimedOut && test.ExitCode is 0 or 1);
            if (test.ExitCode == 1)
            {
                outcome = "conflict";
            }
            else
            {
                compared = test.Stdout.Split('\n')[0].Trim();
                Check(compared.Length is 40 or 64 && compared.All(Uri.IsHexDigit));
            }
        }
        var changed = await Git(target, "diff", "--no-ext-diff", "--no-renames", "--name-only", "-z",
            outcome is "conflict" or "current" ? basis : right, compared, "--");
        var paths = changed.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        Check(paths.Length <= 512 && (changed.Length == 0 || changed.EndsWith('\0')) && !paths.Any(p => p.Any(char.IsControl)));
        return new JsonObject
        {
            ["projectId"] = team.Need("projectId"), ["revision"] = team.Num("revision"),
            ["sourceWorkspaceId"] = source.Id, ["targetWorkspaceId"] = target.Id, ["sourceBranch"] = from.Str("branchName"),
            ["targetBranch"] = to.Str("branchName"), ["sourceHead"] = left, ["targetHead"] = right,
            ["paths"] = Strings(paths), ["outcome"] = outcome
        };
    }

    /// <summary>
    /// 将短期凭证绑定账号和完整预览, 重新检查后一次性消费
    /// </summary>
    /// <param name="project">项目标识</param>
    /// <param name="input">来源和目标及确认凭证</param>
    /// <returns>合并预览或实际提交</returns>
    private async Task<JsonObject> MergeTeam(string project, JsonObject input)
    {
        var team = Team(project);
        var command = input.Need("action");
        var from = input.Need("sourceWorkspaceId");
        var to = input.Need("targetWorkspaceId");
        Check(command is "preview" or "merge" && team.Num("revision") == input.Num("revision", -1) &&
            (input.Flag("custom") || !team["members"]!.AsArray().Any(m => m!.Str("engine") == "custom")));
        CheckMerge(team, from, to);
        var source = await Resolve(from);
        var target = await Resolve(to);
        Check(Merging.TryAdd((owner, project), 0));
        try
        {
            await CheckWorktrees(team);
            var view = await MergePreview(team, source, target);
            var preview = command == "preview";
            db.Atomic(() =>
            {
                Check(Team(project).Num("revision") == team.Num("revision"));
                CheckMerge(team, from, to);
                if (preview)
                {
                    if (view.Str("outcome") is "merge" or "fast-forward")
                    {
                        view["ticket"] = NewId;
                        view["expiresAt"] = DateTimeOffset.UtcNow.AddMinutes(3).ToString("O");
                    }
                    return db.Save(owner, "merge", project, view);
                }
                var saved = Get("merge", project);
                Check(saved.Str("ticket") == input.Need("ticket") && DateTimeOffset.Parse(saved.Need("expiresAt")) > DateTimeOffset.UtcNow);
                saved.Remove("ticket");
                saved.Remove("expiresAt");
                Check(JsonNode.DeepEquals(saved, view));
                return db.Save(owner, "merge", project, new JsonObject());
            });
            if (preview)
            {
                return view;
            }
            var fast = view.Str("outcome") == "fast-forward";
            await Git(target, "-c", "core.hooksPath=/dev/null", "-c", "merge.autoStash=false", "merge",
                fast ? "--ff-only" : "--no-ff", "--no-edit", "--no-gpg-sign", "--no-overwrite-ignore", view.Need("sourceHead"));
            view["commit"] = (await Git(target, "rev-parse", "HEAD")).Trim();
            view["outcome"] = "merged";
            view["revision"] = db.Atomic(() => SaveTeam(team).Num("revision"));
            await Report(t => sdk.WriteAuditAsync(new("agent", "merge", project, "success", view.Str("commit")), t));
            return view;
        }
        finally
        {
            Merging.TryRemove((owner, project), out _);
        }
    }
}
