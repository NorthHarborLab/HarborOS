using static MistyBerry.Files.Server.HostLocalFileExecutor;

namespace MistyBerry.Files.Server;

/// <summary>
/// 为文件管理本人确认的库操作执行禁止覆盖的同设备重命名
/// </summary>
internal sealed partial class HostLocalFileExecutor
{
    /// <summary>
    /// 以设备和物理节点识别目录, 避免用户确认后同名目录被替换
    /// </summary>
    /// <param name="path">待核验的目录</param>
    /// <returns>跨目录重命名保持不变的物理标识</returns>
    internal string ReviewedDirectory(string path)
    {
        using var node = PinDirectory(Check(path, false));
        var stat = node.Stat;
        return $"{stat.DeviceMajor}/{stat.DeviceMinor}/{stat.Inode}/{stat.Birth}/{stat.BirthNanos}";
    }

    /// <summary>
    /// 只接受唯一硬链接的普通文件, 已提交后还要比对纳秒级状态时间
    /// </summary>
    /// <param name="path">账号可变更的文件位置</param>
    /// <param name="strict">是否包含会因重命名而变化的状态时间</param>
    /// <returns>不含路径的版本标识, 文件缺失时为空</returns>
    internal string? ReviewedVersion(string path, bool strict)
    {
        using var node = Existing(Check(path, true));
        if (node == null)
        {
            return null;
        }
        if (!node.Regular || node.Stat.Links != 1)
        {
            throw Denied();
        }
        var s = node.Stat;
        var stable = $"{s.DeviceMajor}/{s.DeviceMinor}/{s.Inode}/{s.Birth}/{s.BirthNanos}/{s.Size}/{s.Modified}/{s.ModifiedNanos}/{s.Mode}/{s.Uid}/{s.Gid}";
        return strict ? $"{stable}/{s.Changed}/{s.ChangedNanos}" : stable;
    }

    /// <summary>
    /// 移动前后复查文件版本, 禁止覆盖或跨设备退化为复制后删除
    /// </summary>
    /// <param name="from">原件当前路径</param>
    /// <param name="to">当前为空的目标路径</param>
    /// <param name="expected">重命名前的精确版本</param>
    /// <param name="identity">本次移动前后必须一致的物理节点和修改时间</param>
    /// <param name="ct">核验期间的取消信号</param>
    /// <returns>移动后的精确版本</returns>
    internal string ReviewedMove(string from, string to, string expected, string identity, CancellationToken ct)
    {
        ValidateMutation(from, ct);
        Check(to, true);
        if (ReviewedVersion(from, true) != expected || ReviewedVersion(to, false) != null)
        {
            throw new FileFault(409, "file_changed", "文件版本或目标已经变化");
        }
        MoveEntry(from, to, false);
        var current = ReviewedVersion(to, true);
        if (current == null || !current.StartsWith(identity + "/", StringComparison.Ordinal))
        {
            throw new FileFault(409, "file_changed", "操作结果需要人工核对");
        }
        return current;
    }
}

/// <summary>
/// 在文件管理当前账号的私有目录中记录确认, 执行和反向恢复的逐项进度
/// </summary>
internal sealed partial class FileApi
{
    /// <summary>
    /// 创建禁止覆盖的固定清单, 在审批之前不创建任何目标文件
    /// </summary>
    /// <param name="fs">本人非提权执行器</param>
    /// <param name="directory">私有操作回执目录</param>
    /// <param name="trash">本人的回收根目录</param>
    /// <param name="paths">已按库授权复核的原件列表</param>
    /// <param name="binding">操作号之外的来源和目标参数</param>
    /// <returns>需要本人确认的持久化操作号</returns>
    internal static string PrepareReview(HostLocalFileExecutor fs, string directory, string trash, JsonArray paths, JsonObject binding)
    {
        var id = NewId();
        var destination = binding["destination"]?.GetValue<string>();
        var items = new JsonArray();
        var selected = new HashSet<string>(StringComparer.Ordinal);
        var target = destination == null ? null : fs.ReviewedDirectory(destination);
        if (destination != null && Within(trash, destination))
        {
            throw new UnauthorizedAccessException();
        }
        foreach (var value in paths)
        {
            var original = fs.Check(value!.GetValue<string>(), true);
            var item = NewId();
            var folder = destination ?? ChildPath(trash, item);
            var path = fs.Check(ChildPath(folder, Path.GetFileName(original)), true);
            if (Within(trash, original) || !selected.Add(path) || fs.ReviewedVersion(path, false) != null)
            {
                throw new FileFault(409, "file_exists", "目标文件重复或已存在");
            }
            var stable = fs.ReviewedVersion(original, false) ?? throw Missing();
            var exact = fs.ReviewedVersion(original, true) ?? throw Missing();
            if (!exact.StartsWith(stable + "/", StringComparison.Ordinal))
            {
                throw new FileFault(409, "file_changed", "文件版本已变化");
            }
            items.Add((JsonNode)new JsonObject
            {
                ["id"] = item, ["from"] = original, ["to"] = path, ["stable"] = stable, ["before"] = exact,
                ["parent"] = fs.ReviewedDirectory(Path.GetDirectoryName(original)!)
            });
        }
        var plan = new JsonObject
        {
            ["operationId"] = id, ["binding"] = binding.DeepClone(), ["target"] = target,
            ["expires"] = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeMilliseconds(),
            ["items"] = items, ["status"] = "pending"
        };
        Save(Path.Combine(directory, $"review-{id}.json"), plan);
        return id;
    }

    /// <summary>
    /// 核对确认参数, 重放返回原回执, 中断中的操作只允许查阅或撤销
    /// </summary>
    /// <param name="fs">当前账号普通执行器</param>
    /// <param name="directory">当前账号私有状态目录</param>
    /// <param name="id">待核对的操作号</param>
    /// <param name="binding">已复核的账号, 来源和目标参数</param>
    /// <param name="step">确认, 查询, 拒绝或撤销</param>
    /// <param name="ct">执行新变更前的取消令牌</param>
    /// <param name="checkpoint">仅隔离测试使用的进程中断注入点</param>
    /// <param name="reauthorize">确认尚未执行的操作之前重新检查当前目录代次和原件版本</param>
    /// <returns>不暴露路径或原始异常的回执</returns>
    internal static JsonObject RunReview(HostLocalFileExecutor fs, string directory, string id, JsonObject binding,
        string step, CancellationToken ct, Action<string>? checkpoint = null, Action? reauthorize = null)
    {
        if (!Guid.TryParseExact(id, "N", out var key) || step is not ("approve" or "status" or "reject" or "undo"))
        {
            throw new JsonException();
        }
        lock (TrashGate)
        {
            var file = Path.Combine(directory, $"review-{key:N}.json");
            var plan = Load(file);
            if (!JsonNode.DeepEquals(plan["binding"], binding))
            {
                throw new UnauthorizedAccessException();
            }
            var items = plan["items"]!.AsArray();
            var status = plan["status"]!.GetValue<string>();
            var destination = binding["destination"]?.GetValue<string>();
            void Transition(string next)
            {
                plan["status"] = status = next;
                plan["updatedAtMs"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                Save(file, plan);
            }
            if (status == "pending" && plan["expires"]!.GetValue<long>() <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
            {
                Transition("expired");
            }
            if (status == "pending" && step == "reject")
            {
                Transition("rejected");
            }
            if (status == "pending" && step == "approve")
            {
                reauthorize?.Invoke();
                if (destination != null && fs.ReviewedDirectory(destination) != plan["target"]!.ToString())
                {
                    throw new FileFault(409, "file_changed", "目标目录已变化");
                }
                foreach (var item in items)
                {
                    var source = item!["from"]!.ToString();
                    if (fs.ReviewedDirectory(Path.GetDirectoryName(source)!) != item["parent"]!.ToString() ||
                        fs.ReviewedVersion(source, true) != item["before"]!.ToString() ||
                        fs.ReviewedVersion(item["to"]!.ToString(), false) != null)
                    {
                        throw new FileFault(409, "file_changed", "原件或目标已改变");
                    }
                }
                Transition("running");
                try
                {
                    foreach (var entry in items)
                    {
                        ct.ThrowIfCancellationRequested();
                        var item = entry!.AsObject();
                        var from = item["from"]!.ToString();
                        var to = item["to"]!.ToString();
                        if (destination == null)
                        {
                            EnsureDirectory(fs, Path.GetDirectoryName(to)!);
                        }
                        else if (fs.ReviewedDirectory(destination) != plan["target"]!.ToString())
                        {
                            throw new FileFault(409, "file_changed", "目标目录已变化");
                        }
                        var version = fs.ReviewedMove(from, to, item["before"]!.ToString(), item["stable"]!.ToString(), ct);
                        checkpoint?.Invoke("moved");
                        item["after"] = version;
                        if (destination == null)
                        {
                            Save(Path.Combine(directory, $"item-{item["id"]}.json"), new JsonObject
                            {
                                ["id"] = item["id"]!.ToString(), ["originalPath"] = from, ["deletedAt"] = DateTimeOffset.UtcNow,
                                ["isDirectory"] = false, ["reviewVersion"] = version
                            });
                        }
                        Save(file, plan);
                        checkpoint?.Invoke("recorded");
                    }
                    Transition("completed");
                }
                catch (Exception ex) when (ex is OperationCanceledException or IOException or FileFault or UnauthorizedAccessException)
                {
                    Transition("needs_undo");
                    step = "undo";
                }
            }
            if (step == "undo" && status is "running" or "completed" or "needs_undo" or "undoing" or "undo_failed")
            {
                Transition("undoing");
                try
                {
                    UndoReview(fs, directory, file, plan, checkpoint);
                    Transition("rolled_back");
                }
                catch (Exception ex) when (ex is FileFault or UnauthorizedAccessException)
                {
                    Transition("manual_review");
                }
                catch (IOException)
                {
                    Transition("undo_failed");
                }
            }
            return new JsonObject { ["operationId"] = id, ["status"] = status, ["count"] = items.Count };
        }
    }

    /// <summary>
    /// 先核对整批两端位置再逆序恢复, 用户变更, 重名或权限变化时禁止覆盖
    /// </summary>
    /// <param name="fs">当前账号普通执行器</param>
    /// <param name="directory">本人回收站元数据目录</param>
    /// <param name="file">持久化操作回执路径</param>
    /// <param name="plan">已验证的批量操作清单</param>
    /// <param name="checkpoint">测试用中断注入点</param>
    private static void UndoReview(HostLocalFileExecutor fs, string directory, string file, JsonObject plan,
        Action<string>? checkpoint)
    {
        var undo = new List<(JsonObject Item, string Version)>();
        var trash = plan["target"] == null;
        foreach (var entry in plan["items"]!.AsArray().Reverse())
        {
            var item = entry!.AsObject();
            var from = item["from"]!.ToString();
            var to = item["to"]!.ToString();
            var source = fs.ReviewedVersion(from, false);
            var target = fs.ReviewedVersion(to, true);
            var stable = item["stable"]!.ToString();
            if (fs.ReviewedDirectory(Path.GetDirectoryName(from)!) != item["parent"]!.ToString())
            {
                throw new UnauthorizedAccessException();
            }
            if (source == stable && target == null)
            {
                if (trash)
                {
                    File.Delete(Path.Combine(directory, $"item-{item["id"]}.json"));
                }
                continue;
            }
            if (source != null || target == null || !target.StartsWith(stable + "/", StringComparison.Ordinal) ||
                item["after"] is { } after && after.ToString() != target ||
                !trash && fs.ReviewedDirectory(Path.GetDirectoryName(to)!) != plan["target"]!.ToString())
            {
                throw new UnauthorizedAccessException();
            }
            undo.Add((item, target));
        }
        foreach (var (item, version) in undo)
        {
            fs.ReviewedMove(item["to"]!.ToString(), item["from"]!.ToString(), version, item["stable"]!.ToString(),
                CancellationToken.None);
            checkpoint?.Invoke("restored");
            if (trash)
            {
                File.Delete(Path.Combine(directory, $"item-{item["id"]}.json"));
            }
            item["restored"] = true;
            Save(file, plan);
        }
    }
}
