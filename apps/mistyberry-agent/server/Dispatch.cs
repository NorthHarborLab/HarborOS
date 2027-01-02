using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace MistyBerry.Agent.Server;

/// <summary>
/// 提供跨应用受控派工任务的幂等创建, 真实后台执行, 独立工作树隔离, Diff 返工遥测与取消接口
/// </summary>
internal sealed partial class Agent
{
    /// <summary>
    /// 进程内活跃派工任务的取消信号映射
    /// </summary>
    private static readonly ConcurrentDictionary<string, CancellationTokenSource> DispatchRunning = new(StringComparer.Ordinal);

    /// <summary>
    /// 只读分析在当前请求内完成授权握手, 独立工作树继续异步启动, 相同操作号只创建一次
    /// </summary>
    /// <param name="input">派工创建请求体</param>
    /// <returns>任务快照 (含 replayed 标记)</returns>
    internal async Task<JsonObject> CreateDispatchTaskAsync(JsonObject input)
    {
        var workspaceId = input.Need("workspaceId").Trim();
        var mode = input.Need("mode").Trim().ToLowerInvariant();
        var prompt = input.Need("prompt").Trim();
        var operationId = input.Need("operationId").Trim().ToLowerInvariant();
        var callerAppId = input.Str("callerAppId", "unknown").Trim();
        var engine = input.Str("engine", "codex").Trim().ToLowerInvariant();
        if (mode is not ("read-only-analysis" or "isolated-worktree") ||
            operationId.Length != 32 || !operationId.All(char.IsAsciiHexDigitLower) ||
            prompt.Length > 32768 ||
            engine is not ("codex" or "agy") &&
                (mode != "read-only-analysis" || engine is not ("opencode" or "deepseek-harness" or "cursor")))
        {
            throw new ArgumentException("Invalid dispatch parameters");
        }

        var existingId = db.Atomic(() =>
        {
            var lookup = db.Find(owner, "dispatch-op", operationId);
            return lookup?.Str("taskId");
        });
        if (!string.IsNullOrWhiteSpace(existingId) && db.Find(owner, "dispatch-task", existingId) is { } existing)
        {
            return ProjectDispatchTask(existing, replayed: true);
        }

        var workspace = await Resolve(workspaceId).ConfigureAwait(false);
        var taskId = "dsp_" + NewId;
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var branchName = mode == "isolated-worktree" ? $"mistyberry-dispatch/{taskId}" : null;
        var worktreePath = mode == "isolated-worktree"
            ? workspace.RootPath.TrimEnd('/') + "-agent-dispatch-" + taskId[..12]
            : null;
        var summary = mode == "isolated-worktree"
            ? $"Queued isolated worktree task ({engine}) for workspace {workspaceId}"
            : $"Queued read-only analysis task ({engine}) for workspace {workspaceId}";

        var record = new JsonObject
        {
            ["taskId"] = taskId,
            ["operationId"] = operationId,
            ["callerAppId"] = callerAppId,
            ["workspaceId"] = workspaceId,
            ["projectRootPath"] = workspace.RootPath,
            ["mode"] = mode,
            ["engine"] = engine,
            ["prompt"] = prompt,
            ["status"] = "queued",
            ["worktreePath"] = worktreePath,
            ["worktreeBranch"] = branchName,
            ["worktreeWorkspaceId"] = null,
            ["baseCommit"] = null,
            ["changedFilesCount"] = 0,
            ["insertions"] = 0,
            ["deletions"] = 0,
            ["diffStat"] = string.Empty,
            ["diffSummary"] = string.Empty,
            ["sessionId"] = taskId,
            ["summary"] = summary,
            ["createdAtMs"] = nowMs,
            ["updatedAtMs"] = nowMs
        };

        var prior = db.Atomic(() =>
        {
            if (mode == "read-only-analysis" && db.Find(owner, "dispatch-op", operationId) is { } existingOp)
            {
                return db.Find(owner, "dispatch-task", existingOp.Need("taskId")) ?? throw new KeyNotFoundException();
            }
            db.Save(owner, "dispatch-task", taskId, record);
            db.Save(owner, "dispatch-op", operationId, new JsonObject { ["taskId"] = taskId });
            return null;
        });
        if (prior is not null)
        {
            return ProjectDispatchTask(prior, replayed: true);
        }
        if (mode == "read-only-analysis")
        {
            return await StartReadOnlyAsync(workspace, record).ConfigureAwait(false);
        }

        var cts = new CancellationTokenSource(TimeSpan.FromMinutes(15));
        DispatchRunning[taskId] = cts;
        _ = Task.Run(() => ExecuteDispatchTaskAsync(taskId, workspace, mode, engine, prompt, worktreePath, branchName, cts));

        return ProjectDispatchTask(record, replayed: false);
    }

    /// <summary>
    /// 在独立取消令牌下后台执行只读分析或独立工作树任务并持久化 Diff 遥测
    /// </summary>
    /// <param name="taskId">派工任务编号</param>
    /// <param name="projectWorkspace">源项目共享工作区</param>
    /// <param name="mode">派工模式</param>
    /// <param name="engine">目标 CLI 引擎</param>
    /// <param name="prompt">用户指令</param>
    /// <param name="worktreePath">独立工作树绝对路径</param>
    /// <param name="branchName">独立分支名</param>
    /// <param name="cts">任务专属取消令牌源</param>
    /// <returns>后台任务</returns>
    private async Task ExecuteDispatchTaskAsync(
        string taskId,
        MistyBerrySdkSharedWorkspace projectWorkspace,
        string mode,
        string engine,
        string prompt,
        string? worktreePath,
        string? branchName,
        CancellationTokenSource cts)
    {
        var runCt = cts.Token;
        string? registeredWorktreeId = null;
        var worktreeCreated = false;
        try
        {
            UpdateDispatchTask(taskId, rec =>
            {
                if (rec.Str("status") == "cancelled")
                {
                    return;
                }

                rec["status"] = "running";
                rec["summary"] = mode == "isolated-worktree"
                    ? $"Preparing isolated worktree ({branchName})"
                    : $"Running read-only analysis ({engine})";
            });
            await TryUpsertDispatchProgressAsync(taskId, mode, "running", 0.15, "Running dispatch task", true, runCt).ConfigureAwait(false);

            var baseCommit = await TryReadGitHeadAsync(projectWorkspace.RootPath, runCt).ConfigureAwait(false);
            if (baseCommit is not null)
            {
                UpdateDispatchTask(taskId, rec => rec["baseCommit"] = baseCommit);
            }

            var targetWorkspaceId = projectWorkspace.Id;
            var targetPath = projectWorkspace.RootPath;
            if (mode == "isolated-worktree" && worktreePath is not null && branchName is not null)
            {
                var startRef = string.IsNullOrWhiteSpace(baseCommit) ? "HEAD" : baseCommit;
                var addResult = await sdk.ExecHostCommandAsync(
                    new("git", ["--literal-pathspecs", "worktree", "add", "-b", branchName, worktreePath, startRef], projectWorkspace.RootPath, 120, true),
                    runCt).ConfigureAwait(false);
                if (addResult.TimedOut || addResult.ExitCode != 0)
                {
                    throw new InvalidOperationException($"git worktree add failed: {addResult.Stderr.Trim()}");
                }

                worktreeCreated = true;
                var registered = await sdk.RegisterSharedWorkspaceAsync(
                    new(worktreePath, $"dispatch-{taskId[..12]}"),
                    runCt).ConfigureAwait(false);
                registeredWorktreeId = registered.Id;
                targetWorkspaceId = registered.Id;
                targetPath = registered.RootPath;
                UpdateDispatchTask(taskId, rec => rec["worktreeWorkspaceId"] = registered.Id);
            }

            runCt.ThrowIfCancellationRequested();
            var cliMode = mode == "isolated-worktree" ? "agent" : "plan";
            var turnSummary = await RunDispatchCliTurnAsync(engine, prompt, cliMode, targetWorkspaceId, runCt).ConfigureAwait(false);

            var (changedFiles, insertions, deletions, diffStat, diffSummary) = mode == "isolated-worktree"
                ? await CollectGitDiffTelemetryAsync(targetPath, baseCommit, runCt).ConfigureAwait(false)
                : (0, 0, 0, string.Empty, string.Empty);

            UpdateDispatchTask(taskId, rec =>
            {
                if (rec.Str("status") == "cancelled")
                {
                    return;
                }

                rec["status"] = "completed";
                rec["changedFilesCount"] = changedFiles;
                rec["insertions"] = insertions;
                rec["deletions"] = deletions;
                rec["diffStat"] = diffStat;
                rec["diffSummary"] = diffSummary;
                rec["summary"] = string.IsNullOrWhiteSpace(turnSummary)
                    ? $"Completed {mode} ({changedFiles} files changed)"
                    : TruncateText(turnSummary, 1024);
            });
            await TryUpsertDispatchProgressAsync(taskId, mode, "completed", 1.0, "Dispatch completed", false, CancellationToken.None).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            if (worktreeCreated && worktreePath is not null)
            {
                await TryCleanupWorktreeAsync(projectWorkspace.RootPath, worktreePath, registeredWorktreeId).ConfigureAwait(false);
            }

            UpdateDispatchTask(taskId, rec =>
            {
                rec["status"] = "cancelled";
                rec["summary"] = "Cancelled by caller";
            });
            await TryUpsertDispatchProgressAsync(taskId, mode, "cancelled", 1.0, "Cancelled by caller", false, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            var safeMessage = TruncateText(ex.Message, 512);
            UpdateDispatchTask(taskId, rec =>
            {
                if (rec.Str("status") == "cancelled")
                {
                    return;
                }

                rec["status"] = "failed";
                rec["summary"] = $"Dispatch failed: {safeMessage}";
            });
            await TryUpsertDispatchProgressAsync(taskId, mode, "failed", 1.0, safeMessage, false, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            DispatchRunning.TryRemove(taskId, out _);
            cts.Dispose();
        }
    }

    /// <summary>
    /// 驱动本机受控 CLI 流式轮次并汇总最终助手回复摘要
    /// </summary>
    /// <param name="engine">CLI 引擎名称</param>
    /// <param name="prompt">指令文本</param>
    /// <param name="cliMode">CLI 模式 (plan 或 agent)</param>
    /// <param name="workspaceId">目标共享工作区标识</param>
    /// <param name="runCt">运行取消令牌</param>
    /// <returns>截断后的输出摘要</returns>
    private async Task<string> RunDispatchCliTurnAsync(
        string engine,
        string prompt,
        string cliMode,
        string workspaceId,
        CancellationToken runCt)
    {
        var req = new MistyBerrySdkAiCliTurnRequest(
            Engine: engine,
            Prompt: prompt,
            Model: null,
            Mode: cliMode,
            Effort: null,
            ExternalSessionId: null,
            ExecutionMode: "workspace",
            WorkspaceId: workspaceId,
            Scene: "mistyberry-agent-dispatch");
        await using var stream = await sdk.OpenAiCliTurnStreamAsync(req, runCt).ConfigureAwait(false);
        var builder = new StringBuilder();
        await foreach (var evt in stream.ReadEventsAsync(runCt).ConfigureAwait(false))
        {
            if (evt.Kind == "error")
            {
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(evt.Content) ? "CLI turn failed" : evt.Content);
            }

            if (evt.Kind == "assistant" && !string.IsNullOrEmpty(evt.Content) && builder.Length < 4096)
            {
                builder.Append(evt.Content);
            }
        }

        return builder.ToString().Trim();
    }

    /// <summary>
    /// 查询指定派工任务相对于 baseCommit 的返工与当前工作树差异对比报告
    /// </summary>
    /// <param name="taskId">派工任务编号</param>
    /// <returns>包含基准提交, Diff 统计与未提交状态的返工视图</returns>
    internal async Task<JsonObject> GetDispatchTaskReworkAsync(string taskId)
    {
        var record = db.Find(owner, "dispatch-task", taskId) ?? throw new KeyNotFoundException();
        var mode = record.Str("mode");
        var baseCommit = record.Str("baseCommit");
        var worktreePath = record.Str("worktreePath");
        var changedFiles = record.Num("changedFilesCount");
        var insertions = record.Num("insertions");
        var deletions = record.Num("deletions");
        var diffStat = record.Str("diffStat");
        var diffSummary = record.Str("diffSummary");
        var hasUncommitted = false;

        if (mode == "isolated-worktree" && !string.IsNullOrWhiteSpace(worktreePath) && Directory.Exists(worktreePath))
        {
            var statusRes = await sdk.ExecHostCommandAsync(
                new("git", ["--literal-pathspecs", "status", "--porcelain"], worktreePath, 30, true),
                ct).ConfigureAwait(false);
            if (!statusRes.TimedOut && statusRes.ExitCode == 0)
            {
                hasUncommitted = !string.IsNullOrWhiteSpace(statusRes.Stdout);
            }

            var live = await CollectGitDiffTelemetryAsync(worktreePath, string.IsNullOrWhiteSpace(baseCommit) ? null : baseCommit, ct).ConfigureAwait(false);
            changedFiles = live.ChangedFiles;
            insertions = live.Insertions;
            deletions = live.Deletions;
            diffStat = live.DiffStat;
            diffSummary = live.DiffSummary;
        }

        return new JsonObject
        {
            ["taskId"] = record["taskId"]?.DeepClone(),
            ["status"] = record["status"]?.DeepClone(),
            ["mode"] = mode,
            ["baseCommit"] = string.IsNullOrWhiteSpace(baseCommit) ? null : baseCommit,
            ["worktreeBranch"] = record["worktreeBranch"]?.DeepClone(),
            ["worktreePath"] = string.IsNullOrWhiteSpace(worktreePath) ? null : worktreePath,
            ["changedFilesCount"] = changedFiles,
            ["insertions"] = insertions,
            ["deletions"] = deletions,
            ["diffStat"] = diffStat,
            ["diffSummary"] = diffSummary,
            ["hasUncommittedChanges"] = hasUncommitted,
            ["reworkReady"] = mode == "isolated-worktree" && Directory.Exists(worktreePath ?? string.Empty)
        };
    }

    /// <summary>
    /// 查询当前账号派工状态, 领取只读结果时重新核权, 后续半小时内仅比较状态摘要
    /// </summary>
    /// <param name="taskId">派工任务编号</param>
    /// <returns>任务状态快照</returns>
    internal async Task<JsonObject> GetDispatchTaskAsync(string taskId)
    {
        var record = db.Find(owner, "dispatch-task", taskId) ?? throw new KeyNotFoundException();
        if (record.Str("mode") == "read-only-analysis" && record.Str("status") == "running" && record["pendingReply"] is not null)
        {
            await VerifyReadOnlyAsync(record).ConfigureAwait(false);
            record = db.Find(owner, "dispatch-task", taskId) ?? throw new KeyNotFoundException();
        }
        else if (record.Str("mode") == "read-only-analysis" && record.Str("status") == "completed")
        {
            var workspace = await Resolve(record.Need("workspaceId"));
            if (workspace.RootPath != record.Str("projectRootPath"))
            {
                throw new UnauthorizedAccessException();
            }
            var result = ProjectDispatchTask(record, replayed: false);
            if (record["deliveredAt"] is JsonValue delivered && delivered.TryGetValue<long>(out var time) &&
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - time is >= 0 and <= 1800000 &&
                record["baseline"] is not null)
            {
                result["comparison"] = await GitStateAsync(workspace, ct) == record.Need("baseline")
                    ? "unchanged" : "changed";
            }
            return result;
        }
        return ProjectDispatchTask(record, replayed: false);
    }

    /// <summary>
    /// 幂等取消当前账号下尚未终态化的受控派工任务并清理隔离工作树
    /// </summary>
    /// <param name="taskId">派工任务编号</param>
    /// <param name="input">取消请求体</param>
    /// <returns>更新后的任务状态快照</returns>
    internal async Task<JsonObject> CancelDispatchTaskAsync(string taskId, JsonObject input)
    {
        var operationId = input.Need("operationId").Trim().ToLowerInvariant();
        if (operationId.Length != 32 || !operationId.All(char.IsAsciiHexDigitLower))
        {
            throw new ArgumentException("Invalid operationId");
        }

        if (DispatchRunning.TryGetValue(taskId, out var activeCts))
        {
            try
            {
                activeCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        var updated = db.Atomic(() =>
        {
            var record = db.Find(owner, "dispatch-task", taskId) ?? throw new KeyNotFoundException();
            var status = record.Str("status");
            if (status is "completed" or "failed" or "cancelled")
            {
                return record;
            }

            record["status"] = "cancelled";
            record.Remove("pendingReply");
            record.Remove("baseline");
            record["summary"] = "Cancelled by caller";
            record["updatedAtMs"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            db.Save(owner, "dispatch-task", taskId, record);
            return record;
        });

        var projectRoot = updated.Str("projectRootPath");
        var worktreePath = updated.Str("worktreePath");
        var worktreeWorkspaceId = updated.Str("worktreeWorkspaceId");
        if (!string.IsNullOrWhiteSpace(projectRoot) && !string.IsNullOrWhiteSpace(worktreePath) && Directory.Exists(worktreePath))
        {
            await TryCleanupWorktreeAsync(projectRoot, worktreePath, string.IsNullOrWhiteSpace(worktreeWorkspaceId) ? null : worktreeWorkspaceId).ConfigureAwait(false);
        }

        await TryUpsertDispatchProgressAsync(taskId, updated.Str("mode"), "cancelled", 1.0, "Cancelled by caller", false, CancellationToken.None).ConfigureAwait(false);
        return ProjectDispatchTask(updated, replayed: false);
    }

    /// <summary>
    /// 读取指定仓库目录的当前 HEAD 提交哈希
    /// </summary>
    /// <param name="rootPath">仓库根目录</param>
    /// <param name="token">取消令牌</param>
    /// <returns>完整提交哈希或空值</returns>
    private async Task<string?> TryReadGitHeadAsync(string rootPath, CancellationToken token)
    {
        try
        {
            var result = await sdk.ExecHostCommandAsync(
                new("git", ["--literal-pathspecs", "rev-parse", "HEAD"], rootPath, 30, true),
                token).ConfigureAwait(false);
            if (!result.TimedOut && result.ExitCode == 0)
            {
                var commit = result.Stdout.Trim();
                return commit.Length >= 7 ? commit : null;
            }
        }
        catch (Exception ex) when (ex is MistyBerrySdkException or HttpRequestException or IOException)
        {
        }

        return null;
    }

    /// <summary>
    /// 采集隔离工作树相对于基准提交的文件改动数, 增删行数与截断 diffStat
    /// </summary>
    /// <param name="worktreePath">工作树目录</param>
    /// <param name="baseCommit">基准提交哈希</param>
    /// <param name="token">取消令牌</param>
    /// <returns>差异统计元组</returns>
    private async Task<(int ChangedFiles, int Insertions, int Deletions, string DiffStat, string DiffSummary)> CollectGitDiffTelemetryAsync(
        string worktreePath,
        string? baseCommit,
        CancellationToken token)
    {
        var diffTarget = string.IsNullOrWhiteSpace(baseCommit) ? "HEAD" : baseCommit;
        var statRes = await sdk.ExecHostCommandAsync(
            new("git", ["--literal-pathspecs", "diff", "--stat", diffTarget], worktreePath, 30, true),
            token).ConfigureAwait(false);
        var numstatRes = await sdk.ExecHostCommandAsync(
            new("git", ["--literal-pathspecs", "diff", "--numstat", diffTarget], worktreePath, 30, true),
            token).ConfigureAwait(false);
        var untrackedRes = await sdk.ExecHostCommandAsync(
            new("git", ["--literal-pathspecs", "ls-files", "--others", "--exclude-standard"], worktreePath, 30, true),
            token).ConfigureAwait(false);

        var insertions = 0;
        var deletions = 0;
        var trackedFiles = 0;
        if (!numstatRes.TimedOut && numstatRes.ExitCode == 0)
        {
            foreach (var rawLine in numstatRes.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = rawLine.Split('\t');
                if (parts.Length < 3)
                {
                    continue;
                }

                trackedFiles++;
                if (int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ins))
                {
                    insertions += ins;
                }

                if (int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var del))
                {
                    deletions += del;
                }
            }
        }

        var untrackedCount = 0;
        if (!untrackedRes.TimedOut && untrackedRes.ExitCode == 0)
        {
            untrackedCount = untrackedRes.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
        }

        var totalChanged = trackedFiles + untrackedCount;
        var diffStat = !statRes.TimedOut && statRes.ExitCode == 0
            ? TruncateText(statRes.Stdout.Trim(), 4096)
            : string.Empty;
        var diffSummary = $"{totalChanged} files changed (+{insertions}/-{deletions})";
        return (totalChanged, insertions, deletions, diffStat, diffSummary);
    }

    /// <summary>
    /// 尝试安全清理已取消任务的临时工作树及其共享工作区登记
    /// </summary>
    /// <param name="projectRoot">主仓库路径</param>
    /// <param name="worktreePath">待清理的工作树目录</param>
    /// <param name="registeredWorktreeId">可选共享工作区标识</param>
    /// <returns>清理任务</returns>
    private async Task TryCleanupWorktreeAsync(string projectRoot, string worktreePath, string? registeredWorktreeId)
    {
        try
        {
            await sdk.ExecHostCommandAsync(
                new("git", ["--literal-pathspecs", "worktree", "remove", "--force", worktreePath], projectRoot, 60, true),
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is MistyBerrySdkException or HttpRequestException or IOException)
        {
        }

        if (!string.IsNullOrWhiteSpace(registeredWorktreeId))
        {
            try
            {
                await sdk.DeleteSharedWorkspaceAsync(registeredWorktreeId, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is MistyBerrySdkException or HttpRequestException or IOException)
            {
            }
        }
    }

    /// <summary>
    /// 原子更新持久化派工记录并刷新时间戳
    /// </summary>
    /// <param name="taskId">任务编号</param>
    /// <param name="mutate">修改回调</param>
    private void UpdateDispatchTask(string taskId, Action<JsonObject> mutate)
    {
        db.Atomic(() =>
        {
            if (db.Find(owner, "dispatch-task", taskId) is not { } record)
            {
                return false;
            }

            mutate(record);
            record["updatedAtMs"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            db.Save(owner, "dispatch-task", taskId, record);
            return true;
        });
    }

    /// <summary>
    /// 尽力向内核任务中心同步派工进度, 在无任务中心测试环境中静默忽略
    /// </summary>
    /// <param name="taskId">任务编号</param>
    /// <param name="mode">派工模式</param>
    /// <param name="status">状态值</param>
    /// <param name="progress">进度比例</param>
    /// <param name="message">简短摘要</param>
    /// <param name="cancellable">是否可取消</param>
    /// <param name="token">取消令牌</param>
    /// <returns>异步上报任务</returns>
    private async Task TryUpsertDispatchProgressAsync(
        string taskId,
        string mode,
        string status,
        double progress,
        string message,
        bool cancellable,
        CancellationToken token)
    {
        try
        {
            await sdk.UpsertTaskAsync(new MistyBerrySdkTaskUpsertRequest(
                taskId,
                $"Dispatch: {mode}",
                status,
                Progress: progress,
                Message: message,
                Cancellable: cancellable), token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is MistyBerrySdkException or HttpRequestException or IOException or OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// 截断过长文本以控制持久化文档与 MCP 投影体积
    /// </summary>
    /// <param name="value">输入文本</param>
    /// <param name="maxChars">最大字符数</param>
    /// <returns>截断后的文本</returns>
    private static string TruncateText(string value, int maxChars) =>
        value.Length > maxChars ? value[..maxChars] : value;

    /// <summary>
    /// 投影受控派工响应的白名单字段, 不向外泄露原始提示词内容
    /// </summary>
    /// <param name="record">持久化任务文档</param>
    /// <param name="replayed">是否为幂等重放</param>
    /// <returns>脱敏后的响应对象</returns>
    private static JsonObject ProjectDispatchTask(JsonObject record, bool replayed) => new()
    {
        ["taskId"] = record["taskId"]?.DeepClone(),
        ["operationId"] = record["operationId"]?.DeepClone(),
        ["workspaceId"] = record["workspaceId"]?.DeepClone(),
        ["mode"] = record["mode"]?.DeepClone(),
        ["engine"] = record["engine"]?.DeepClone(),
        ["promptTokens"] = record["promptTokens"]?.DeepClone(),
        ["completionTokens"] = record["completionTokens"]?.DeepClone(),
        ["costDecimal"] = record["costDecimal"]?.DeepClone(),
        ["status"] = record["status"]?.DeepClone(),
        ["worktreePath"] = record["worktreePath"]?.DeepClone(),
        ["worktreeBranch"] = record["worktreeBranch"]?.DeepClone(),
        ["baseCommit"] = record["baseCommit"]?.DeepClone(),
        ["changedFilesCount"] = record["changedFilesCount"]?.DeepClone(),
        ["insertions"] = record["insertions"]?.DeepClone(),
        ["deletions"] = record["deletions"]?.DeepClone(),
        ["diffStat"] = record["diffStat"]?.DeepClone(),
        ["diffSummary"] = record["diffSummary"]?.DeepClone(),
        ["sessionId"] = record["sessionId"]?.DeepClone(),
        ["summary"] = record["summary"]?.DeepClone(),
        ["updatedAtMs"] = record["updatedAtMs"]?.DeepClone(),
        ["replayed"] = replayed
    };
}
