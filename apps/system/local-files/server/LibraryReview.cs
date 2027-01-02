namespace MistyBerry.Files.Server;

/// <summary>
/// 文件管理窗口受理其他应用选中的文件版本, 仅普通账号在文件管理中确认后执行
/// </summary>
internal sealed partial class FileApi
{
    /// <summary>
    /// 只接受库来源和指纹, 不使用发起应用提供的文件路径或提权参数
    /// </summary>
    /// <param name="executor">限制在当前账号主目录的执行器</param>
    /// <param name="roots">重新读取的库来源</param>
    /// <param name="files">用户选中的版本引用</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>无重复且可变更的绝对原件路径列表</returns>
    internal static JsonArray ReviewPaths(HostLocalFileExecutor executor, LibraryRoot[] roots, JsonArray files,
        CancellationToken ct)
    {
        if (files.Count is 0 or > 100)
        {
            throw new JsonException();
        }
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var paths = new JsonArray();
        foreach (var file in files)
        {
            if (file is not JsonObject row || row["source"]?.GetValue<string>() is not { } source ||
                row["key"]?.GetValue<string>() is not { Length: 64 } key || !key.All(char.IsAsciiHexDigit) ||
                roots.FirstOrDefault(r => r.Id == source && r.Expires > now) is not { } root ||
                executor.ResolveVersion(root.Root, key, ct) is not { } version)
            {
                throw new FileFault(409, "library_changed", "文件版本或目录授权已改变, 请重新选择");
            }
            var path = executor.Check(Path.Combine(root.Root, version["path"]!.GetValue<string>()), true);
            if (!seen.Add(path))
            {
                throw new JsonException();
            }
            paths.Add((JsonNode)path);
        }
        return paths;
    }

    /// <summary>
    /// 当文件管理重新打开时找出最近一份中断清单, 来源和当前账号仍有效才可交给本人决定是否恢复
    /// </summary>
    /// <param name="sdk">库提供方核权客户端</param>
    /// <param name="ct">窗口关闭信号</param>
    /// <returns>一份已授权的中断清单, 无待恢复项时返回空对象</returns>
    internal async Task<IResult> PendingReviewAsync(IMistyBerryKernelSdkClient sdk, CancellationToken ct)
    {
        if (sudo || caller.LinuxUid == null || query.Count != 0)
        {
            throw new UnauthorizedAccessException();
        }
        JsonObject? pending;
        lock (TrashGate)
        {
            pending = Directory.EnumerateFiles(StateDirectory, "review-*.json").OrderDescending(StringComparer.Ordinal)
                .Select(Load).FirstOrDefault(row => row["status"]?.ToString() is "running" or "undoing" or "needs_undo" or "undo_failed");
        }
        if (pending == null)
        {
            return Json(new JsonObject());
        }
        var data = pending["binding"]!.AsObject();
        if (data["account"]!.GetValue<long>() != caller.AccountId || data["uid"]!.GetValue<uint>() != caller.LinuxUid)
        {
            throw new UnauthorizedAccessException();
        }
        var provider = GroupLibraries((await sdk.ListAppServicesAsync(ct)).Items)[data["library"]!.ToString()]
            .FirstOrDefault(service => service.AppId == data["provider"]!.ToString()) ?? throw Missing();
        var roots = await ReadRootsAsync(sdk, provider, ct) ?? throw Missing();
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var files = data["files"]!.AsArray();
        var fs = Executor(elevated: false);
        for (var i = 0; i < files.Count; i++)
        {
            if (!roots.Any(root => root.Id == files[i]!["source"]!.ToString() && root.Root == data["roots"]![i]!.ToString() &&
                root.Expires > now))
            {
                throw new UnauthorizedAccessException();
            }
            fs.Check(data["confirmedPaths"]![i]!.ToString(), true);
        }
        var result = new JsonObject { ["operationId"] = pending["operationId"]!.ToString() };
        foreach (var name in new[] { "library", "provider", "action", "files", "destination", "confirmedPaths" })
        {
            result[name] = data[name]?.DeepClone();
        }
        return Json(result);
    }

    /// <summary>
    /// 首次只供文件管理核对清单, 确认请求再解析版本并验证与所见一致后执行, 不提供永久删除或覆盖
    /// </summary>
    /// <param name="sdk">当前文件管理的内核服务客户端</param>
    /// <param name="ct">取消信号</param>
    /// <returns>已核对的清单与操作号, 或去重后的当前操作回执</returns>
    internal async Task<IResult> ReviewLibraryAsync(IMistyBerryKernelSdkClient sdk, CancellationToken ct)
    {
        if (sudo || query.Count != 0 || body["files"] is not JsonArray files || Value("action") is not ("move" or "trash"))
        {
            throw new JsonException();
        }
        var provider = GroupLibraries((await sdk.ListAppServicesAsync(ct)).Items)[id]
            .FirstOrDefault(service => service.AppId == Value("provider")) ?? throw Missing();
        var roots = await ReadRootsAsync(sdk, provider, ct) ?? throw Missing();
        var fs = Executor(elevated: false);
        var step = Value("step") ?? "prepare";
        var moving = Value("action") == "move";
        var destination = moving && !string.IsNullOrWhiteSpace(Value("destination"))
            ? fs.Check(Require("destination"), false) : null;
        if (caller.LinuxUid == null || files.Count is 0 or > 100)
        {
            throw new UnauthorizedAccessException();
        }
        var approvedRoots = new JsonArray();
        foreach (var item in files)
        {
            var source = item?["source"]?.GetValue<string>() ?? throw new JsonException();
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var root = roots.FirstOrDefault(r => r.Id == source && r.Expires > now) ?? throw Missing();
            approvedRoots.Add((JsonNode)root.Root);
        }
        var binding = new JsonObject
        {
            ["account"] = caller.AccountId, ["uid"] = caller.LinuxUid.Value, ["library"] = id,
            ["provider"] = provider.AppId, ["action"] = Value("action"), ["files"] = files.DeepClone(),
            ["roots"] = approvedRoots, ["destination"] = destination
        };
        if (step == "prepare")
        {
            var paths = ReviewPaths(fs, roots, files, ct);
            binding["confirmedPaths"] = paths.DeepClone();
            var operation = moving && destination == null ? null : PrepareReview(fs, StateDirectory, TrashRoot, paths, binding);
            return Json(new JsonObject { ["paths"] = paths, ["provider"] = provider.Name, ["operationId"] = operation });
        }
        if (body["confirmedPaths"] is not JsonArray confirmed || !Guid.TryParseExact(Value("operationId"), "N", out var operationId))
        {
            throw new JsonException();
        }
        binding["confirmedPaths"] = confirmed.DeepClone();
        var key = operationId.ToString("N");
        var receipt = RunReview(fs, StateDirectory, key, binding, step, ct, reauthorize: () =>
        {
            if (!JsonNode.DeepEquals(confirmed, ReviewPaths(fs, roots, files, ct)))
            {
                throw new FileFault(409, "library_changed", "文件已变化, 请重新核对");
            }
        });
        if (step != "status")
        {
            var status = receipt["status"]!.ToString();
            var outcome = status is "completed" or "rolled_back" ? "success" :
                status is "expired" or "rejected" ? "denied" : "failed";
            await sdk.WriteAuditAsync(new MistyBerrySdkAuditWriteRequest("files", "library." + step, key, outcome,
                $"{status}/{files.Count}"), ct);
        }
        return Json(receipt);
    }
}
