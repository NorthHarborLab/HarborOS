namespace MistyBerry.Agent.Server;

/// <summary>
/// 在已登记的工作树内以调用者身份执行固定的 Git 操作
/// </summary>
internal sealed partial class Agent
{
    /// <summary>
    /// 防止引用名被解释为命令选项
    /// </summary>
    /// <param name="value">引用名称</param>
    /// <returns>校验后的引用名</returns>
    private static string RefName(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.StartsWith('-') || value.Any(char.IsControl) || value.Contains(':'))
        {
            throw new ArgumentException();
        }
        return value;
    }

    /// <summary>
    /// 校验工作区内的相对路径
    /// </summary>
    /// <param name="value">待操作路径</param>
    /// <returns>相对路径</returns>
    private static string Relative(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.StartsWith('/') || value.Split('/').Any(p => p is "" or "." or ".." or ".git"))
        {
            throw new ArgumentException();
        }
        return value;
    }

    /// <summary>
    /// 不经过命令解释器调用 Git
    /// </summary>
    /// <param name="w">目标工作树</param>
    /// <param name="args">独立的参数列表</param>
    /// <returns>标准输出</returns>
    private async Task<string> Git(MistyBerrySdkSharedWorkspace w, params string[] args)
    {
        var result = await sdk.ExecHostCommandAsync(new("git", ["--literal-pathspecs", .. args], w.RootPath, 120, true), ct);
        if (result.TimedOut || result.ExitCode != 0)
        {
            throw new MistyBerrySdkException(422, "git_failed", result.Stderr.Trim());
        }
        return result.Stdout;
    }

    /// <summary>
    /// 解析以空字符分隔的状态记录并保留重命名来源
    /// </summary>
    /// <param name="w">目标工作树</param>
    /// <returns>分支和变更状态</returns>
    private async Task<JsonObject> Status(MistyBerrySdkSharedWorkspace w)
    {
        var files = new List<JsonObject>();
        var status = new JsonObject
        {
            ["isGitRepository"] = true, ["workspaceId"] = w.Id, ["worktreePath"] = w.RootPath,
            ["branch"] = null, ["branchName"] = null, ["upstream"] = null, ["headOid"] = null,
            ["ahead"] = 0, ["behind"] = 0, ["stashCount"] = 0, ["isClean"] = true, ["files"] = new JsonArray()
        };
        string output;
        try
        {
            output = await Git(w, "status", "--porcelain=v2", "--branch", "--show-stash", "-z", "-uall");
        }
        catch (MistyBerrySdkException ex) when (ex.ErrorCode == "git_failed" && ex.Message.Contains("not a git repository"))
        {
            status["isGitRepository"] = false;
            return status;
        }
        var rows = output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            if (row.StartsWith("# "))
            {
                var fields = row.Split(' ');
                switch (fields[1])
                {
                    case "branch.head":
                        status["branchName"] = fields[2];
                        status["branch"] = fields[2];
                        break;
                    case "branch.oid":
                        status["headOid"] = fields[2];
                        break;
                    case "branch.upstream":
                        status["upstream"] = fields[2];
                        break;
                    case "branch.ab":
                        status["ahead"] = int.Parse(fields[2]);
                        status["behind"] = -int.Parse(fields[3]);
                        break;
                    case "stash":
                        status["stashCount"] = int.Parse(fields[2]);
                        break;
                }
                continue;
            }
            var parts = row.Split(' ', row[0] switch { '1' => 9, '2' => 10, 'u' => 11, _ => 2 });
            var untracked = row[0] == '?';
            var xy = untracked ? "??" : parts[1].Replace('.', ' ');
            files.Add(new JsonObject
            {
                ["path"] = parts[^1], ["originalPath"] = row[0] == '2' ? rows[++i] : null,
                ["indexStatus"] = xy[..1], ["worktreeStatus"] = xy[1..], ["staged"] = !untracked && xy[0] != ' ',
                ["unstaged"] = !untracked && xy[1] != ' ', ["untracked"] = untracked, ["conflicted"] = row[0] == 'u'
            });
        }
        status["files"] = new JsonArray(files.ToArray());
        status["isClean"] = files.Count == 0;
        return status;
    }

    /// <summary>
    /// 处理变更审阅和版本管理请求
    /// </summary>
    /// <param name="operation">受支持的操作名</param>
    /// <param name="input">工作区和参数</param>
    /// <returns>操作结果</returns>
    public async Task<JsonNode> GitAction(string operation, JsonObject input)
    {
        var w = await Resolve(input.Need("workspaceId"));
        var paths = input.Flag("all") ? ["."] : input["paths"]?.AsArray().Select(n => Relative(n!.ToString())).ToArray() ?? [];
        var items = new List<JsonObject>();
        switch (operation)
        {
            case "status":
                return await Status(w);
            case "diff":
                var staged = input.Flag("staged");
                var options = new List<string> { "diff", "--no-ext-diff", "--no-color" };
                if (staged)
                {
                    options.Add("--cached");
                }
                options.Add("--");
                if (input.Str("path") != "")
                {
                    options.Add(Relative(input.Need("path")));
                }
                var diff = await Git(w, options.ToArray());
                if (!staged && diff == "" && input.Str("path") != "")
                {
                    var path = Relative(input.Need("path"));
                    if ((await Git(w, "ls-files", "--others", "--exclude-standard", "-z", "--", path)).Split('\0').Contains(path))
                    {
                        var file = await sdk.ReadSharedWorkspaceFileAsync(w.Id, path, ct);
                        var lines = file.Content.TrimEnd('\n').Split('\n');
                        diff = $"diff --git a/{path} b/{path}\nnew file mode 100644\n";
                        if (!file.IsBinary && file.Content.Length != 0)
                        {
                            diff += $"--- /dev/null\n+++ b/{path}\n@@ -0,0 +1,{lines.Length} @@\n+" + string.Join("\n+", lines) + "\n";
                        }
                    }
                }
                return new JsonObject
                {
                    ["workspaceId"] = w.Id, ["path"] = input["path"]?.DeepClone(), ["staged"] = staged,
                    ["diff"] = diff, ["truncated"] = false
                };
            case "stage":
                if (paths.Length == 0)
                {
                    throw new ArgumentException();
                }
                await Git(w, input.Flag("unstage") ? ["reset", "-q", "--", .. paths] : ["add", "-A", "--", .. paths]);
                return await Status(w);
            case "commit":
                if (input.Flag("stageAll"))
                {
                    await Git(w, "add", "-A");
                }
                var summary = await Git(w, "commit", "-m", input.Need("message"));
                var current = await Status(w);
                return new JsonObject
                {
                    ["workspaceId"] = w.Id, ["summary"] = summary, ["commitSha"] = current.Str("headOid"),
                    ["branchName"] = current.Str("branch"), ["branch"] = current.Str("branch")
                };
            case "worktrees":
                foreach (var tree in (await Git(w, "worktree", "list", "--porcelain")).Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
                {
                    var lines = tree.Split('\n');
                    items.Add(new JsonObject
                    {
                        ["path"] = lines[0][9..], ["branch"] = lines.FirstOrDefault(l => l.StartsWith("branch "))?[7..],
                        ["head"] = lines.FirstOrDefault(l => l.StartsWith("HEAD "))?[5..]
                    });
                }
                break;
            case "branches":
                var branches = await Git(w, "for-each-ref", "--format=%(refname:short)%09%(HEAD)%09%(upstream:short)%09%(objectname:short)%09%(worktreepath)%09%(refname)", "refs/heads", "refs/remotes");
                foreach (var row in branches.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var f = row.Split('\t');
                    items.Add(new JsonObject
                    {
                        ["name"] = f[0], ["isCurrent"] = f[1] == "*", ["upstream"] = f[2] == "" ? null : f[2],
                        ["commitShortHash"] = f[3], ["checkedOutWorkspacePath"] = f[4] == "" ? null : f[4],
                        ["isRemote"] = f[5].StartsWith("refs/remotes/")
                    });
                }
                return new JsonObject { ["items"] = new JsonArray(items.ToArray()), ["current"] = items.FirstOrDefault(b => b.Flag("isCurrent"))?.Str("name") };
            case "checkout":
                var branch = RefName(input.Need("branch"));
                await Git(w, input.Flag("createNew") ? ["switch", "-c", branch, RefName(input.Str("startPoint", "HEAD"))] : ["switch", branch]);
                return await Status(w);
            case "log":
            case "commitDetail":
                var detail = operation == "commitDetail";
                var hash = detail ? RefName(input.Need("hash")) : "HEAD";
                var count = detail ? 1 : Math.Clamp(input.Num("limit", 80), 1, 200);
                var log = await Git(w, "log", "-n", count.ToString(), "--format=%H%x09%h%x09%P%x09%an%x09%ae%x09%cI%x09%D%x09%s", hash, "--");
                foreach (var row in log.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var f = row.Split('\t', 8);
                    items.Add(new JsonObject
                    {
                        ["hash"] = f[0], ["shortHash"] = f[1], ["parents"] = Strings(f[2].Split(' ', StringSplitOptions.RemoveEmptyEntries)),
                        ["authorName"] = f[3], ["authorEmail"] = f[4], ["committedAt"] = f[5],
                        ["refs"] = Strings(f[6].Split(", ", StringSplitOptions.RemoveEmptyEntries)), ["subject"] = f[7]
                    });
                }
                if (detail)
                {
                    var item = items.First();
                    item["body"] = await Git(w, "show", "-s", "--format=%b", hash, "--");
                    item["diff"] = await Git(w, "show", "--format=", "--no-ext-diff", hash, "--");
                    item["filesChanged"] = Strings((await Git(w, "show", "--format=", "--name-only", "-z", hash, "--")).Split('\0', StringSplitOptions.RemoveEmptyEntries));
                    item["truncated"] = false;
                    return item;
                }
                var state = await Status(w);
                state["items"] = new JsonArray(items.ToArray());
                return state;
            case "remotes":
                foreach (var name in (await Git(w, "remote")).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    items.Add(new JsonObject
                    {
                        ["name"] = name, ["fetchUrl"] = (await Git(w, "remote", "get-url", RefName(name))).Trim(),
                        ["pushUrl"] = (await Git(w, "remote", "get-url", "--push", RefName(name))).Trim()
                    });
                }
                break;
            case "stashes":
            case "stashPush":
            case "stashApply":
            case "stashDrop":
                if (operation == "stashPush")
                {
                    var push = new List<string> { "stash", "push" };
                    if (input.Flag("includeUntracked"))
                    {
                        push.Add("-u");
                    }
                    if (input.Str("message") != "")
                    {
                        push.AddRange(["-m", input.Str("message")]);
                    }
                    await Git(w, push.ToArray());
                }
                else if (operation != "stashes")
                {
                    await Git(w, "stash", operation == "stashDrop" ? "drop" : input.Flag("pop") ? "pop" : "apply", "stash@{" + input.Num("index", -1) + "}");
                }
                var stashes = await Git(w, "stash", "list", "--format=%gd%x09%cI%x09%s");
                foreach (var line in stashes.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var f = line.Split('\t', 3);
                    items.Add(new JsonObject { ["index"] = items.Count, ["stashRef"] = f[0], ["createdAt"] = f[1], ["message"] = f[2], ["branch"] = null });
                }
                break;
            default:
                throw new NotSupportedException();
        }
        return new JsonObject { ["items"] = new JsonArray(items.ToArray()) };
    }
}
