namespace Harbor.Files.Server;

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
    /// 首次只供文件管理核对清单, 确认请求再解析版本并验证与所见一致后执行, 不提供永久删除或覆盖
    /// </summary>
    /// <param name="sdk">当前文件管理的内核服务客户端</param>
    /// <param name="req">仅来自文件管理自身的已认证请求</param>
    /// <param name="ct">取消信号</param>
    /// <returns>当前清单, 移动结果或回收站任务</returns>
    internal async Task<IResult> ReviewLibraryAsync(HarborKernelSdkClient sdk, HttpRequest req, CancellationToken ct)
    {
        if (sudo || query.Count != 0 || body["files"] is not JsonArray files || Value("action") is not ("move" or "trash"))
        {
            throw new JsonException();
        }
        var provider = GroupLibraries((await sdk.ListAppServicesAsync(ct)).Items)[id]
            .FirstOrDefault(service => service.AppId == Value("provider")) ?? throw Missing();
        var roots = await ReadRootsAsync(sdk, provider, ct) ?? throw Missing();
        var paths = ReviewPaths(Executor(elevated: false), roots, files, ct);
        if (body["confirmedPaths"] is null)
        {
            return Json(new JsonObject { ["paths"] = paths, ["provider"] = provider.Name });
        }
        if (!JsonNode.DeepEquals(body["confirmedPaths"], paths))
        {
            throw new FileFault(409, "library_changed", "文件已变化, 请重新核对");
        }
        var moving = Value("action") == "move";
        var command = new JsonObject { ["paths"] = paths, ["sudo"] = false, ["permanent"] = false };
        if (moving)
        {
            var fs = Executor(elevated: false);
            var target = fs.Check(Require("destination"), false);
            using var directory = HostLocalFileExecutor.PinDirectory(target);
            var targets = new HashSet<string>(StringComparer.Ordinal);
            foreach (var path in paths)
            {
                var child = fs.Check(Path.Combine(target, Path.GetFileName(path!.ToString())), true);
                using var conflict = HostLocalFileExecutor.Existing(child);
                if (conflict is not null || !targets.Add(child))
                {
                    throw new FileFault(409, "file_exists", "目标文件重复或已存在");
                }
            }
            command["destinationDirectory"] = target;
        }
        return await new FileApi(caller, req, command, english).Dispatch(moving ? "move" : "delete", null, ct);
    }
}
