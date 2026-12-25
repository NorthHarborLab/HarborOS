using Harbor.HostBridge;
using Harbor.Kernel.Contracts;
using Harbor.Kernel.SystemTools;
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Harbor.HostBridge.HostFileOperationKind;

namespace Harbor.Kernel.Core;

/// <summary>
/// 按账号保存文件任务和短期传输状态
/// </summary>
internal sealed class FileOperations
{
    /// <summary>
    /// 分类存放各账号的任务记录
    /// </summary>
    internal readonly ConcurrentDictionary<(string Account, string Kind, string Id), JsonObject> Records = new();

    /// <summary>
    /// 串行化同一分片会话的提交
    /// </summary>
    internal readonly ConcurrentDictionary<string, SemaphoreSlim> UploadLocks = new();
}

/// <summary>
/// 提供受限的宿主机文件操作
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 文件任务状态
    /// </summary>
    private FileOperations Files => context.RequestServices.GetRequiredService<FileOperations>();

    /// <summary>
    /// 注册桌面本机文件路由
    /// </summary>
    /// <param name="routes">接口组</param>
    /// <param name="invoke">请求处理器工厂</param>
    private static void MapHostLocalFiles(RouteGroupBuilder routes, Func<Func<CoreApi, Task<IResult>>, RequestDelegate> invoke)
    {
        var group = routes.MapGroup("/storage/local-files");
        foreach (var route in new[]
        {
            "GET places", "GET entries", "GET tree", "GET properties", "POST calculate-size", "GET content", "PUT content",
            "POST directories", "POST rename", "POST copy", "POST move", "POST permissions", "POST delete",
            "GET delete-jobs", "GET delete-jobs/{id}", "GET trash", "POST trash/restore", "POST trash/purge",
            "GET index/status", "POST index/scan", "GET search", "POST uploads", "GET uploads/{id}",
            "PUT uploads/{id}/parts/{partNumber}", "POST uploads/{id}/complete", "DELETE uploads/{id}",
            "POST download-tickets", "GET download/{ticket}", "POST media-tickets", "GET media/{ticket}",
            "GET archives/entries", "POST archives/compress", "POST archives/extract", "GET archives/jobs/{id}"
        })
        {
            var parts = route.Split(' ');
            group.MapMethods("/" + parts[1], [parts[0]], invoke(api => api.WithAccess("harbor-file",
                () => api.HostResult(() => api.LocalFiles(parts[1])), parts[0] == "GET" ? null : "files." + parts[1])));
        }
        foreach (var action in new[] { "list", "text", "upload", "download" })
        {
            routes.MapMethods("/system/files/buckets/{id}/" + action, [action == "upload" ? "POST" : "GET"],
                invoke(api => api.WithAccess("harbor-file", () => api.HostResult(() => api.LocalBucket(action)))));
        }
    }

    /// <summary>
    /// 校验路径边界并只在确实跨越主目录时启用提权
    /// </summary>
    /// <param name="requested">客户端是否显式申请提权</param>
    /// <param name="paths">目标路径列表</param>
    /// <returns>处理结果</returns>
    private bool FileSudo(bool requested, IEnumerable<string?> paths)
    {
        var outside = false;
        foreach (var path in paths.OfType<string>())
        {
            if (!Path.IsPathFullyQualified(path) || path.Contains('\0'))
            {
                throw new JsonException();
            }
            outside |= !Within(AccountHome, Path.GetFullPath(path));
        }
        if (outside && (!requested || !Elevated))
        {
            throw new HostBridgeException(403, requested ? "sudo_elevation_required" : "path_forbidden", "访问超出主目录");
        }
        return outside;
    }

    /// <summary>
    /// 禁止覆盖现有数据库及其预写日志
    /// </summary>
    /// <param name="path">目标路径</param>
    /// <returns>处理结果</returns>
    internal static bool ProtectedDatabase(string path)
    {
        var name = Path.GetFileName(path);
        if (name.EndsWith("-wal", StringComparison.Ordinal) || name.EndsWith("-shm", StringComparison.Ordinal))
        {
            path = path[..^4];
        }
        return Path.GetExtension(path).ToLowerInvariant() is ".db" or ".sqlite" or ".sqlite3" && File.Exists(path);
    }

    /// <summary>
    /// 统一主机代理和本地执行器的路径策略
    /// </summary>
    /// <param name="request">受控操作请求</param>
    /// <returns>处理结果</returns>
    private Task<HostFileOperationResponse> FileOp(HostFileOperationRequest request)
    {
        var paths = (request.Paths ?? []).Append(request.Path).Append(request.TargetDirectory);
        var sudo = FileSudo(request.Sudo, paths);
        var sourcePaths = (request.Paths ?? []).Append(request.Path).OfType<string>();
        var index = Path.Combine(AccountHome, ".harbor", "local-file-index.db");
        if ((request.Operation is WriteContent or WriteRange or Rename or Move or Delete or SetPermissions) &&
            sourcePaths.Any(path => ProtectedDatabase(path) ||
                (request.Operation is Rename or Delete or Move) && File.Exists(index) &&
                Within(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), index)))
        {
            throw new HostBridgeException(403, "path_forbidden", "数据库文件受保护");
        }
        if (request is { Operation: Copy or Move, ConflictPolicy: "overwrite", TargetDirectory: { } target } &&
            sourcePaths.Any(path => ProtectedDatabase(Path.Combine(target, Path.GetFileName(path)))))
        {
            throw new HostBridgeException(403, "path_forbidden", "数据库文件受保护");
        }
        request = request with { HomeDirectory = AccountHome, Sudo = sudo };
        var json = HostBridgeJsonContext.Default;
        return HostBridge.IsSocketPresent ? Bridge("host.files.exec", request, json.HostFileOperationRequest, json.HostFileOperationResponse)
            : Task.FromResult(new HostLocalFileExecutor(request).Execute(Ct));
    }

    /// <summary>
    /// 读取文件参数并分派到对应操作
    /// </summary>
    /// <param name="action">路由操作</param>
    /// <returns>接口响应</returns>
    private async Task<IResult> LocalFiles(string action)
    {
        var req = context.Request;
        var body = !HttpMethods.IsGet(req.Method) && !action.Contains("parts/", StringComparison.Ordinal) &&
            (req.ContentLength > 0 || req.Headers.ContainsKey("Transfer-Encoding")) ? await Read(KernelJsonContext.Default.JsonObject) : new();
        string? Value(string key) => body[key]?.ToString() ?? Query(key);
        long? Bytes(string key) => long.TryParse(Value(key), out var value) ? value : null;
        var path = Value("path") ?? Value("parentPath");
        var paths = (body["paths"] ?? body["sourcePaths"])?.Deserialize(KernelJsonContext.Default.StringArray);
        var sudo = Flag("sudo") || body["sudo"]?.ToString() == "true";
        var root = Value("rootPath") ?? (action == "index/scan" ? path : null);
        var index = context.RequestServices.GetRequiredService<LocalFileSqliteIndexService>();
        var page = Number("page");
        var size = Number("pageSize", 50, 1000);
        AuditTarget = path ?? root ?? TargetId;
        switch (action)
        {
            case "index/status":
                var summary = await index.GetStatus(AccountHome);
                if (!sudo || !Elevated)
                {
                    var roots = summary["roots"]!.AsArray();
                    foreach (var item in roots.Where(item => !Within(AccountHome, item!["rootPath"]!.ToString())).ToArray())
                    {
                        roots.Remove(item);
                    }
                }
                return Json(summary);
            case "index/scan":
                root ??= AccountHome;
                FileSudo(sudo, [root]);
                root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
                await index.TriggerScanAsync(AccountHome, root, Ct);
                var status = await index.GetStatus(AccountHome);
                return status["roots"]!.AsArray().FirstOrDefault(node => node!["rootPath"]!.ToString() == root) is JsonObject scanned
                    ? Json(scanned) : Error(409, "index_scan_busy");
            case "search":
                FileSudo(sudo, [root]);
                root = root == null ? null : Path.GetFullPath(root);
                return Json(await index.Search(AccountHome, Value("query") ?? "", root, Value("entryKind"),
                    Value("extension"), Bytes("minBytes"), Bytes("maxBytes"), Flag("showHidden"), page, size));
            case "delete-jobs" or "trash":
                return FilePage(action, page, size);
            case "delete-jobs/{id}" or "archives/jobs/{id}":
                return Files.Records.TryGetValue((User.Profile.Id, action.Split('/')[0], TargetId), out var job) ?
                    Json(job) : Error(404, "not_found");
            case "delete" or "trash/restore" or "trash/purge":
                return await TrashJob(action, body, paths ?? (path == null ? [] : [path]), sudo);
            case "download-tickets" or "media-tickets":
                return await FileTicket(action, paths ?? (path == null ? [] : [path]), sudo);
            case "download/{ticket}" or "media/{ticket}":
                return await TicketStream(action.StartsWith("media", StringComparison.Ordinal));
        }
        if (action.StartsWith("uploads", StringComparison.Ordinal))
        {
            return await UploadSession(action, body, sudo);
        }
        if (action.StartsWith("archives/", StringComparison.Ordinal))
        {
            return await ArchiveOperation(action, body, path, paths, sudo);
        }
        var op = action switch
        {
            "places" => Places, "entries" => List, "tree" => Tree, "properties" => Properties,
            "calculate-size" => CalculateSize, "content" => HttpMethods.IsPut(req.Method) ? WriteContent : ReadContent,
            "directories" => CreateDirectory, "rename" => Rename, "copy" => Copy, "move" => Move,
            "permissions" => SetPermissions, _ => throw new JsonException()
        };
        var request = new HostFileOperationRequest
        {
            Operation = op, Path = path, Paths = paths, Sudo = sudo, Page = page, PageSize = size,
            ShowHidden = Flag("showHidden"), Search = Query("search"), SortBy = Query("sortBy"), SortOrder = Query("sortOrder"),
            Name = Value("name") ?? Value("newName"), TargetDirectory = Value("targetDirectory") ?? Value("destinationDirectory"),
            ConflictPolicy = Value("conflictPolicy"), Content = Value("content"), ExpectedSha256 = Value("expectedSha256"),
            PreserveUtf8Bom = Value("preserveUtf8Bom") == "true", UnixMode = (int?)Bytes("unixMode"),
            Recursive = Value("recursive") == "true", MaxPreviewBytes = (int?)Bytes("maxPreviewBytes")
        };
        var result = await FileOp(request);
        var envelope = JsonSerializer.SerializeToNode(result, HostBridgeJsonContext.Default.HostFileOperationResponse)!.AsObject();
        var data = envelope.First(pair => pair.Key != "operation" && pair.Value != null).Value!;
        if (data is JsonArray array)
        {
            return Results.Json(array, KernelJsonContext.Default.JsonArray);
        }
        var node = data.AsObject();
        if (op == Places)
        {
            node["currentUser"] = User.Profile.Username;
            node["currentUid"] = ActorUid;
            node["allowSudo"] = User.Profile.AllowSudo;
            node["sudoElevated"] = Elevated;
            node["sudoElevatedUntil"] = User.Until.HasValue ? DateTimeOffset.FromUnixTimeMilliseconds(User.Until.Value).ToString("O") : null;
            node["hostAgentConnected"] = HostBridge.IsSocketPresent;
        }
        if (op == ReadContent)
        {
            node["content"] ??= "";
            node["sha256"] ??= null;
            node["canSudoWrite"] = User.Profile.AllowSudo;
        }
        if (result.List != null)
        {
            node["indexed"] = await index.Indexed(AccountHome, result.List.CurrentPath);
        }
        var entries = node["items"] is JsonArray items ? items.OfType<JsonObject>().ToArray() :
            node["entry"] is JsonObject entry ? [entry] : result.Entry != null ? [node] : Array.Empty<JsonObject>();
        var sizes = await index.LookupEntriesSizes(AccountHome, entries.Select(e => e["path"]!.ToString()).ToArray());
        foreach (var item in entries)
        {
            var found = sizes.TryGetValue(item["path"]!.ToString(), out var stats);
            item["sizeIndexed"] = found;
            item["recursiveFileCount"] = stats.Files;
            item["recursiveDirectoryCount"] = stats.Dirs;
            if (found && item["entryKind"]!.ToString() == "directory")
            {
                item["sizeBytes"] = stats.Size;
            }
        }
        return Json(node);
    }

    /// <summary>
    /// 分页列出当前账号的任务或回收站记录
    /// </summary>
    /// <param name="kind">类型</param>
    /// <param name="page">从一开始的页码</param>
    /// <param name="size">每页条目数</param>
    /// <returns>接口响应</returns>
    private IResult FilePage(string kind, int page, int size)
    {
        var records = Files.Records.Where(p => p.Key.Account == User.Profile.Id && p.Key.Kind == kind)
            .OrderByDescending(p => p.Key.Id, StringComparer.Ordinal).Select(p => p.Value)
            .Where(item => kind == "trash" || Query("view") switch
            {
                "active" => item["status"]?.ToString() is "queued" or "running",
                "history" => item["status"]?.ToString() is not ("queued" or "running"),
                _ => true
            }).ToArray();
        return Json(new() { ["total"] = records.Length,
            ["items"] = new JsonArray(records.Skip((page - 1) * size).Take(size).Select(r => r.DeepClone()).ToArray()),
            ["snapshot"] = records.FirstOrDefault()?["id"]?.ToString() });
    }

    /// <summary>
    /// 安全创建单级目录并检查已有条目的类型
    /// </summary>
    /// <param name="path">目标路径</param>
    /// <param name="sudo">是否申请提权</param>
    /// <returns>异步任务</returns>
    private async Task EnsureDirectory(string path, bool sudo)
    {
        if (Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)) == AccountHome)
        {
            return;
        }
        try
        {
            await FileOp(new() { Operation = CreateDirectory, Path = Path.GetDirectoryName(path), Name = Path.GetFileName(path), Sudo = sudo });
        }
        catch (HostBridgeException ex) when (ex.StatusCode == 409)
        {
            var existing = await FileOp(new() { Operation = Properties, Path = path, Sudo = sudo });
            if (existing.Properties!.Entry.EntryKind != "directory")
            {
                throw;
            }
        }
    }

    /// <summary>
    /// 将每个回收条目移动到独立目录并保存恢复元数据
    /// </summary>
    /// <param name="action">路由操作</param>
    /// <param name="body">正文</param>
    /// <param name="paths">目标路径列表</param>
    /// <param name="sudo">是否申请提权</param>
    /// <returns>接口响应</returns>
    private async Task<IResult> TrashJob(string action, JsonObject body, string[] paths, bool sudo)
    {
        var account = User.Profile.Id;
        var trash = Path.Combine(AccountHome, ".harbor", "trash");
        var permanent = body["permanent"]?.ToString() == "true" || action == "trash/purge";
        var ids = body["ids"]?.Deserialize(KernelJsonContext.Default.StringArray) ?? [];
        if (action != "delete")
        {
            if (body["snapshot"] is { } snapshot)
            {
                ids = Files.Records.Keys.Where(k => k.Account == account && k.Kind == "trash" &&
                    string.CompareOrdinal(k.Id, snapshot.ToString()) <= 0).Select(k => k.Id).ToArray();
            }
            paths = ids.Select(id => Files.Records.GetValueOrDefault((account, "trash", id))?["originalPath"]?.ToString()
                ?? throw new HostBridgeException(404, "not_found", "回收项不存在")).ToArray();
        }
        if (paths.Length == 0 || paths.Any(path => Within(Path.GetFullPath(path), trash)))
        {
            return Error();
        }
        FileSudo(sudo, paths);
        var jobId = NewId();
        var job = new JsonObject { ["id"] = jobId, ["status"] = "running", ["permanent"] = permanent,
            ["total"] = paths.Length, ["createdAt"] = DateTimeOffset.UtcNow, ["deletedCount"] = 0, ["failedCount"] = 0 };
        Files.Records[(account, "delete-jobs", jobId)] = job.DeepClone().AsObject();
        var done = 0;
        try
        {
            for (var i = 0; i < paths.Length; i++)
            {
                var original = Path.TrimEndingDirectorySeparator(Path.GetFullPath(paths[i]));
                var id = action == "delete" ? NewId() : ids[i];
                var slot = Path.Combine(trash, id);
                if (action == "delete" && !permanent)
                {
                    await EnsureDirectory(Path.GetDirectoryName(trash)!, false);
                    await EnsureDirectory(trash, false);
                    await EnsureDirectory(slot, false);
                    var item = (await FileOp(new() { Operation = Properties, Path = original, Sudo = sudo })).Properties!.Entry;
                    await FileOp(new() { Operation = Move, Path = original, TargetDirectory = slot, Sudo = sudo });
                    Files.Records[(account, "trash", id)] = new() { ["id"] = id, ["originalPath"] = original,
                        ["deletedAt"] = DateTimeOffset.UtcNow, ["isDirectory"] = item.EntryKind == "directory" };
                }
                else
                {
                    var stored = Path.Combine(slot, Path.GetFileName(original));
                    if (action == "trash/restore")
                    {
                        await FileOp(new() { Operation = Move, Path = stored, TargetDirectory = Path.GetDirectoryName(original), Sudo = sudo });
                    }
                    else
                    {
                        await FileOp(new() { Operation = Delete, Path = action == "delete" ? original : stored, Sudo = sudo });
                    }
                    Files.Records.TryRemove((account, "trash", id), out _);
                }
                done++;
            }
        }
        finally
        {
            job["status"] = done == paths.Length ? "succeeded" : "failed";
            job["failedCount"] = paths.Length - done;
            job[action == "trash/restore" ? "restoredCount" : "deletedCount"] = done;
            if (action == "trash/purge")
            {
                job["purgeMode"] = body.ContainsKey("snapshot") ? "all" : "selected";
            }
            job["completedAt"] = DateTimeOffset.UtcNow;
            Files.Records[(account, "delete-jobs", jobId)] = job;
        }
        return Json(job);
    }
}
