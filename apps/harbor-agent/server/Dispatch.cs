namespace Harbor.Agent.Server;

/// <summary>
/// 提供跨应用受控派工任务的幂等创建, 状态查询与取消接口
/// </summary>
internal sealed partial class Agent
{
    /// <summary>
    /// 按操作号幂等创建受控分析或独立工作树派工任务, 绝不直接写入主工作分支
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
            prompt.Length > 32768)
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
            var replay = (JsonObject)existing.DeepClone();
            replay["replayed"] = true;
            return replay;
        }

        var taskId = "dsp_" + NewId;
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var worktreePath = mode == "isolated-worktree"
            ? $".harbor-worktrees/{taskId}"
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
            ["mode"] = mode,
            ["engine"] = engine,
            ["prompt"] = prompt,
            ["status"] = "queued",
            ["worktreePath"] = worktreePath,
            ["sessionId"] = taskId,
            ["summary"] = summary,
            ["createdAtMs"] = nowMs,
            ["updatedAtMs"] = nowMs
        };

        db.Atomic(() =>
        {
            db.Save(owner, "dispatch-task", taskId, record);
            db.Save(owner, "dispatch-op", operationId, new JsonObject { ["taskId"] = taskId });
            return true;
        });

        try
        {
            await sdk.UpsertTaskAsync(new HarborSdkTaskUpsertRequest(
                taskId,
                $"Dispatch: {mode}",
                "running",
                Progress: 0.1,
                Message: summary,
                Cancellable: true), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HarborSdkException or HttpRequestException or IOException)
        {
            // 隔离单测环境未挂载任务中心时保留本地持久化回执
        }

        return ProjectDispatchTask(record, replayed: false);
    }

    /// <summary>
    /// 查询当前账号下指定受控派工任务的实时脱敏状态
    /// </summary>
    /// <param name="taskId">派工任务编号</param>
    /// <returns>任务状态快照</returns>
    internal JsonObject GetDispatchTask(string taskId)
    {
        var record = db.Find(owner, "dispatch-task", taskId) ?? throw new KeyNotFoundException();
        return ProjectDispatchTask(record, replayed: false);
    }

    /// <summary>
    /// 幂等取消当前账号下尚未终态化的受控派工任务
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

        var updated = db.Atomic(() =>
        {
            var record = db.Find(owner, "dispatch-task", taskId) ?? throw new KeyNotFoundException();
            var status = record.Str("status");
            if (status is "completed" or "failed" or "cancelled")
            {
                return record;
            }

            record["status"] = "cancelled";
            record["summary"] = "Cancelled by caller";
            record["updatedAtMs"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            db.Save(owner, "dispatch-task", taskId, record);
            return record;
        });

        try
        {
            await sdk.UpsertTaskAsync(new HarborSdkTaskUpsertRequest(
                taskId,
                $"Dispatch: {updated.Str("mode")}",
                "cancelled",
                Progress: 1.0,
                Message: "Cancelled by caller",
                Cancellable: false), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HarborSdkException or HttpRequestException or IOException)
        {
            // 忽略未挂载任务中心场景
        }

        return ProjectDispatchTask(updated, replayed: false);
    }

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
        ["status"] = record["status"]?.DeepClone(),
        ["worktreePath"] = record["worktreePath"]?.DeepClone(),
        ["sessionId"] = record["sessionId"]?.DeepClone(),
        ["summary"] = record["summary"]?.DeepClone(),
        ["updatedAtMs"] = record["updatedAtMs"]?.DeepClone(),
        ["replayed"] = replayed
    };
}
