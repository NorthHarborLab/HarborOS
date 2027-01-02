using static MistyBerry.Files.Server.HostLocalFileExecutor;

namespace MistyBerry.Files.Server;

/// <summary>
/// 持久化回收项和删除作业, 通过快照限制批量恢复或清空范围
/// </summary>
internal sealed partial class FileApi
{
    /// <summary>
    /// 串行修改回收记录和策略版本
    /// </summary>
    private static readonly Lock TrashGate = new();

    /// <summary>
    /// 当前用户的回收数据目录
    /// </summary>
    private string TrashRoot => Path.Combine(home, ".mistyberry", "trash", caller.AccountId.ToString());

    /// <summary>
    /// 生成按时间排序的快照标识
    /// </summary>
    /// <returns>回收项或任务编号</returns>
    private static string NewId() => Guid.CreateVersion7().ToString("N");

    /// <summary>
    /// 查找指定类型的状态记录
    /// </summary>
    /// <param name="kind">状态类别</param>
    /// <returns>按创建时间倒序的记录</returns>
    private JsonObject[] Records(string kind) => Directory.EnumerateFiles(StateDirectory, kind + "-*.json")
        .OrderDescending(StringComparer.Ordinal).Select(Load).ToArray();

    /// <summary>
    /// 处理回收站和删除任务路由
    /// </summary>
    /// <param name="action">路由操作</param>
    /// <param name="ct">取消信号</param>
    /// <returns>作业或回收站响应</returns>
    private IResult Trash(string action, CancellationToken ct)
    {
        lock (TrashGate)
        {
            if (action == "delete-jobs/{id}")
            {
                if (!Guid.TryParseExact(id, "N", out var key))
                {
                    throw Missing();
                }
                return Json(Load(Path.Combine(StateDirectory, $"job-{key:N}.json")));
            }
            var policyPath = Path.Combine(StateDirectory, "policy.json");
            var policy = File.Exists(policyPath) ? Load(policyPath) : new JsonObject
            {
                ["enabled"] = true, ["retentionDays"] = 30, ["scheduleKind"] = "cron", ["intervalSeconds"] = 86400,
                ["cronExpression"] = "0 30 3 * * ?", ["timeZoneId"] = "UTC", ["revision"] = "0",
                ["updatedAtUtc"] = DateTimeOffset.UtcNow, ["lastStatus"] = null, ["lastSucceededAt"] = null, ["synced"] = true
            };
            if (action == "trash/policy" && method == "PUT")
            {
                if (Value("revision") is { Length: > 0 } revision && revision != policy["revision"]!.ToString())
                {
                    throw new FileFault(409, "policy_revision_conflict", "清理策略已变更");
                }
                if (body["enabled"] is not JsonValue enabled || !enabled.TryGetValue<bool>(out var on)
                    || Number("retentionDays", 0) is < 1 or > 3650 || Number("intervalSeconds", 86400) is < 60 or > 31536000
                    || Value("scheduleKind") is not ("cron" or "interval"))
                {
                    throw new JsonException();
                }
                policy["enabled"] = on;
                policy["retentionDays"] = Number("retentionDays", 30);
                policy["scheduleKind"] = Require("scheduleKind");
                policy["intervalSeconds"] = Number("intervalSeconds", 86400);
                policy["cronExpression"] = Value("scheduleKind") == "cron" ? Require("cronExpression") : null;
                policy["timeZoneId"] = Require("timeZoneId");
                policy["revision"] = NewId();
                policy["updatedAtUtc"] = DateTimeOffset.UtcNow;
                Schedule(policy);
                Save(policyPath, policy);
            }
            if (!File.Exists(policyPath))
            {
                Schedule(policy);
                Save(policyPath, policy);
            }
            if (policy["nextRunAt"] is { } due && due.GetValue<DateTimeOffset>() <= DateTimeOffset.UtcNow)
            {
                var cutoff = DateTimeOffset.UtcNow.AddDays(-policy["retentionDays"]!.GetValue<int>());
                var expired = Records("item").Where(r => r["deletedAt"]!.GetValue<DateTimeOffset>() < cutoff).ToArray();
                var ok = expired.Length == 0 || DeleteJob("trash/purge", expired, ct)["status"]!.ToString() == "succeeded";
                policy["lastStatus"] = ok ? "succeeded" : "failed";
                if (ok)
                {
                    policy["lastSucceededAt"] = DateTimeOffset.UtcNow;
                }
                Schedule(policy);
                Save(policyPath, policy);
            }
            if (action == "trash/policy")
            {
                return Json(policy);
            }
            var fs = Executor();
            if (action == "delete")
            {
                var selected = Paths().Select(p => fs.Check(p, true)).Distinct().Select(path =>
                {
                    if (Within(path, TrashRoot) || Within(TrashRoot, path))
                    {
                        throw new UnauthorizedAccessException();
                    }
                    fs.ValidateMutation(path, ct);
                    return new JsonObject { ["id"] = NewId(), ["originalPath"] = path, ["deletedAt"] = DateTimeOffset.UtcNow,
                        ["isDirectory"] = fs.Entry(path).EntryKind == "directory" };
                }).ToArray();
                return Json(DeleteJob(action, selected, ct));
            }
            var rows = Records(action == "delete-jobs" ? "job" : "item");
            if (action is "trash" or "delete-jobs")
            {
                if (action == "delete-jobs" && Value("view") is "active" or "history")
                {
                    rows = rows.Where(r => (r["status"]!.ToString() is "queued" or "running") == (Value("view") == "active")).ToArray();
                }
                return Json(new() { ["items"] = new JsonArray(rows.Skip((Page - 1) * Limit).Take(Limit).ToArray()),
                    ["total"] = rows.Length, ["snapshot"] = rows.FirstOrDefault()?["id"]?.ToString() });
            }
            var ids = Strings("ids").ToHashSet(StringComparer.Ordinal);
            var snapshot = Value("snapshot");
            if (snapshot != null && !Guid.TryParseExact(snapshot, "N", out _))
            {
                throw new JsonException();
            }
            var chosen = rows.Where(row => snapshot != null ? string.CompareOrdinal(row["id"]!.ToString(), snapshot) <= 0
                : ids.Contains(row["id"]!.ToString())).ToArray();
            if (snapshot == null && chosen.Length != ids.Count)
            {
                throw Missing();
            }
            return Json(DeleteJob(action, chosen, ct));
        }
    }

    /// <summary>
    /// 计算下次清理时间, 在服务唤醒后补做过期清理
    /// </summary>
    /// <param name="policy">清理策略</param>
    private static void Schedule(JsonObject policy)
    {
        var now = DateTimeOffset.UtcNow;
        var next = now.AddSeconds(policy["intervalSeconds"]!.GetValue<int>());
        if (!CronScheduleParser.TryResolveTimeZone(policy["timeZoneId"]!.ToString(), out var zone)
            || policy["scheduleKind"]!.ToString() == "cron" && !CronScheduleParser.TryComputeNextZonedUtc(
                policy["cronExpression"]?.ToString(), zone, now, out next))
        {
            throw new JsonException();
        }
        policy["nextRunAt"] = policy["enabled"]!.GetValue<bool>() ? next : null;
    }

    /// <summary>
    /// 执行文件移动, 还原或永久清除并记录逐项结果
    /// </summary>
    /// <param name="action">操作类型</param>
    /// <param name="items">已选条目</param>
    /// <param name="ct">取消信号</param>
    /// <returns>持久化任务</returns>
    private JsonObject DeleteJob(string action, JsonObject[] items, CancellationToken ct)
    {
        if (items.Length == 0)
        {
            throw new JsonException();
        }
        var permanent = action == "trash/purge" || action == "delete" && Flag("permanent");
        var restore = action == "trash/restore";
        var key = NewId();
        var jobPath = Path.Combine(StateDirectory, "job-" + key + ".json");
        var job = new JsonObject { ["id"] = key, ["status"] = "running", ["permanent"] = permanent,
            ["total"] = items.Length, ["createdAt"] = DateTimeOffset.UtcNow, ["deletedCount"] = 0,
            ["failedCount"] = 0, ["error"] = null, ["completedAt"] = null };
        if (action == "trash/purge")
        {
            job["purgeMode"] = Value("snapshot") == null ? "selected" : "all";
        }
        Save(jobPath, job);
        var done = 0;
        var fs = Executor();
        try
        {
            foreach (var item in items)
            {
                var original = fs.Check(item["originalPath"]!.ToString(), true);
                var itemId = item["id"]!.ToString();
                var meta = Path.Combine(StateDirectory, "item-" + itemId + ".json");
                var slot = ChildPath(TrashRoot, itemId);
                var stored = ChildPath(slot, Path.GetFileName(original));
                try
                {
                    if (action != "delete" && item["reviewVersion"] is { } version &&
                        fs.ReviewedVersion(stored, true) != version.ToString())
                    {
                        throw new FileFault(409, "file_changed", "原件版本变化, 请人工核对");
                    }
                    if (action == "delete" && !permanent)
                    {
                        EnsureDirectory(fs, slot);
                        Save(meta, item);
                    }
                    var target = restore ? Path.GetDirectoryName(original)! : slot;
                    if (restore)
                    {
                        EnsureDirectory(fs, target);
                    }
                    new HostLocalFileExecutor(new()
                    {
                        Operation = permanent ? Delete : Move, HomeDirectory = home, Sudo = sudo,
                        Path = action == "delete" ? original : stored, TargetDirectory = target
                    }).Execute(ct);
                    if (action != "delete")
                    {
                        File.Delete(meta);
                        using var parent = PinDirectory(TrashRoot);
                        Directory.Delete(Path.Combine(parent.Reference, itemId), false);
                    }
                    done++;
                }
                catch (Exception ex) when (ex is FileFault or IOException or UnauthorizedAccessException)
                {
                    if (action == "delete" && !permanent)
                    {
                        File.Delete(meta);
                    }
                    job["error"] = ex is FileFault f ? f.ErrorCode : "file_failed";
                }
            }
        }
        finally
        {
            job["status"] = done == items.Length ? "succeeded" : "failed";
            job["failedCount"] = items.Length - done;
            job[restore ? "restoredCount" : "deletedCount"] = done;
            job["completedAt"] = DateTimeOffset.UtcNow;
            Save(jobPath, job);
        }
        return job;
    }
}
