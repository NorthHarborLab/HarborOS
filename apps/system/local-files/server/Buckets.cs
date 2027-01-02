using static MistyBerry.Files.Server.HostLocalFileExecutor;

namespace MistyBerry.Files.Server;

/// <summary>
/// 将应用私有桶目录映射为桌面对象存储接口
/// </summary>
internal sealed partial class FileApi
{
    /// <summary>
    /// 提供挂载桶的本地读写权限说明
    /// </summary>
    /// <returns>权限摘要</returns>
    private static JsonObject Access() => new()
    {
        ["accessLevel"] = "read-write", ["canRead"] = true, ["canWrite"] = true,
        ["canDelete"] = true, ["writeOnlyDropBox"] = false
    };

    /// <summary>
    /// 限制桶键为真实的单层目录
    /// </summary>
    /// <param name="key">桶键</param>
    /// <returns>规范桶路径</returns>
    private static string BucketRoot(string key)
    {
        if (key.Contains('/'))
        {
            throw new JsonException();
        }
        var path = ChildPath(Program.BucketDirectory, key);
        using var node = PinDirectory(path);
        return path;
    }

    /// <summary>
    /// 返回已挂载的真实目录, 跳过符号链接
    /// </summary>
    /// <returns>桶摘要列表</returns>
    private static IResult BucketList()
    {
        var result = new JsonArray();
        using var folder = Existing(Program.BucketDirectory);
        if (folder is { Directory: true })
        {
            foreach (var dir in Directory.EnumerateDirectories(folder.Reference).Order(StringComparer.Ordinal))
            {
                var key = Path.GetFileName(dir);
                using var node = Existing(Path.Combine(Program.BucketDirectory, key));
                if (node is not { Directory: true })
                {
                    continue;
                }
                var row = Access();
                row["key"] = key;
                row["id"] = key;
                row["name"] = key;
                row["description"] = null;
                row["providerKind"] = "local";
                row["kind"] = "local";
                row["maxFileBytes"] = "4194304000000";
                row["defaultGrantSeconds"] = 60;
                row["maximumGrantSeconds"] = 900;
                result.Add((JsonNode)row);
            }
        }
        return ArrayResult(result);
    }

    /// <summary>
    /// 以桶内相对路径标识对象, 不暴露宿主机路径
    /// </summary>
    /// <param name="root">桶根目录</param>
    /// <param name="entry">文件元数据</param>
    /// <returns>桌面对象</returns>
    private static JsonObject BucketEntry(string root, HostFileEntryItem entry)
    {
        var key = Path.GetFileName(root);
        var folder = entry.EntryKind == "directory";
        if (!Within(root, entry.Path) || entry.Path == root || entry.EntryKind is not ("file" or "directory"))
        {
            throw new UnauthorizedAccessException();
        }
        return new()
        {
            ["id"] = Path.GetRelativePath(root, entry.Path), ["bucketId"] = key, ["bucketKey"] = key,
            ["parentId"] = entry.ParentPath == root ? null : Path.GetRelativePath(root, entry.ParentPath),
            ["name"] = entry.Name, ["kind"] = folder ? "folder" : "file", ["contentType"] = entry.ContentType,
            ["size"] = folder ? null : entry.SizeBytes.ToString(), ["sha256"] = null, ["managedSource"] = null,
            ["createdByAccountId"] = null, ["status"] = "ready", ["createdAt"] = entry.ModifiedAt,
            ["updatedAt"] = entry.ModifiedAt, ["version"] = entry.ModifiedAt.UtcTicks.ToString()
        };
    }

    /// <summary>
    /// 获取桶内可选目录
    /// </summary>
    /// <param name="root">桶边界</param>
    /// <param name="relative">可空相对路径</param>
    /// <returns>实际路径</returns>
    private static string Folder(string root, string? relative) =>
        string.IsNullOrEmpty(relative) ? root : ChildPath(root, relative);

    /// <summary>
    /// 按桌面契约列出条目, 目录树和面包屑
    /// </summary>
    /// <param name="root">桶边界</param>
    /// <param name="path">目录路径</param>
    /// <param name="tree">是否仅返回目录</param>
    /// <returns>桶文件列表</returns>
    private IResult BucketPage(string root, string path, bool tree)
    {
        var fs = new HostLocalFileExecutor(new()
        {
            HomeDirectory = root, Operation = List, Path = path, ShowHidden = true, Search = Value("search"),
            SortBy = Value("sortBy") == "updatedAt" ? "modifiedAt" : Value("sortBy"), SortOrder = Value("sortOrder"),
            Page = Page, PageSize = Limit
        });
        var kind = tree ? "folder" : Value("kind");
        var entries = fs.SortedEntries(path).Where(e => e.EntryKind is "directory" or "file"
            && (kind == null || kind == (e.EntryKind == "directory" ? "folder" : "file"))).ToArray();
        var items = new JsonArray();
        foreach (var entry in tree ? entries : entries.Skip((Page - 1) * Limit).Take(Limit))
        {
            var row = BucketEntry(root, entry);
            if (tree)
            {
                row["hasChildren"] = fs.Children(entry.Path).Any(e => e.EntryKind == "directory");
            }
            items.Add((JsonNode)row);
        }
        if (tree)
        {
            return ArrayResult(items);
        }
        var crumbs = new JsonArray();
        for (var dir = path; dir != root; dir = Path.GetDirectoryName(dir)!)
        {
            crumbs.Insert(0, new JsonObject { ["id"] = Path.GetRelativePath(root, dir), ["name"] = Path.GetFileName(dir) });
        }
        return Json(new() { ["bucketKey"] = Path.GetFileName(root), ["bucketName"] = Path.GetFileName(root),
            ["access"] = Access(), ["items"] = items, ["total"] = entries.Length, ["page"] = Page,
            ["pageSize"] = Limit, ["breadcrumbs"] = crumbs });
    }

    /// <summary>
    /// 分派桶对象读写与票据调用
    /// </summary>
    /// <param name="action">路由名称</param>
    /// <param name="ct">取消信号</param>
    /// <returns>桶操作结果</returns>
    private async Task<IResult> Bucket(string action, CancellationToken ct)
    {
        if (action is "buckets" or "buckets/list")
        {
            return BucketList();
        }
        if (action.StartsWith("buckets/jobs/"))
        {
            return JobStatus(action, "buckets");
        }
        if (action is "buckets/from-local" or "buckets/to-local")
        {
            return CrossVolume(action == "buckets/from-local");
        }
        var root = BucketRoot(Require("bucketKey"));
        var parent = Folder(root, Value("parentId"));
        var fs = Executor(root);
        var many = Strings("entryIds").Select(x => ChildPath(root, x)).ToArray();
        switch (action)
        {
            case "buckets/entries" or "buckets/tree":
                return BucketPage(root, parent, action == "buckets/tree");
            case "buckets/uploads":
                return BeginUpload(parent, root);
            case "buckets/download-tickets":
                return Ticket(false, many, root);
            case "buckets/share-links" or "buckets/media-tickets":
                return Ticket(action == "buckets/media-tickets", [ChildPath(root, Require("entryId"))], root);
            case "buckets/directories":
                var created = new HostLocalFileExecutor(new() { HomeDirectory = root, Operation = CreateDirectory,
                    Path = parent, Name = Require("name") }).Execute(ct);
                return Json(BucketEntry(root, created.Entry!));
            case "buckets/move" or "buckets/delete":
                var remove = action == "buckets/delete";
                if (remove && !Flag("recursive") && many.Any(p => fs.Entry(p).EntryKind == "directory" && fs.Children(p).Any()))
                {
                    throw new FileFault(409, "directory_not_empty", "目录非空");
                }
                var result = new HostLocalFileExecutor(new() { HomeDirectory = root, Operation = remove ? Delete : Move,
                    Paths = many, TargetDirectory = Folder(root, Value("targetParentId")) }).Execute(ct);
                return remove ? Json(new() { ["deletedCount"] = result.Delete!.DeletedCount }) :
                    ArrayResult(new JsonArray(result.Transfer!.TargetPaths.Select(p => BucketEntry(root, fs.Entry(p))).ToArray()));
        }
        var path = ChildPath(root, Require("entryId"));
        var row = BucketEntry(root, fs.Entry(path));
        if (Value("version") is { } version && row["version"]!.ToString() != version)
        {
            throw new FileFault(409, "file_changed", "对象版本已变更");
        }
        if (action == "buckets/stat")
        {
            return Json(row);
        }
        if (action == "buckets/copy")
        {
            var targetRoot = Value("targetBucketKey") is { } key ? BucketRoot(key) : root;
            var name = Value("name") ?? Path.GetFileName(path);
            if (name.Contains('/'))
            {
                throw new JsonException();
            }
            var target = ChildPath(Folder(targetRoot, Value("targetParentId")), name);
            var dst = Executor(targetRoot);
            await CopyBetween(fs, dst, path, target, ct);
            return Json(BucketEntry(targetRoot, dst.Entry(target)));
        }
        var op = action == "buckets/rename" ? Rename : method == "PUT" ? WriteContent : ReadContent;
        var response = new HostLocalFileExecutor(new() { HomeDirectory = root, Operation = op, Path = path,
            Content = Value("content"), Name = Value("name"), MaxPreviewBytes = 1048576 }).Execute(ct);
        if (response.Content is { } text)
        {
            if (text.Truncated || text.IsBinary)
            {
                throw new FileFault(400, "invalid_text", "文件不是可编辑的短文本");
            }
            row["content"] = text.Content;
            row["cacheHit"] = false;
            return Json(row);
        }
        return Json(BucketEntry(root, response.Entry ?? response.WriteContent!.Entry));
    }

    /// <summary>
    /// 在两个独立边界间复制整棵目录, 不跟随链接
    /// </summary>
    /// <param name="src">源边界</param>
    /// <param name="dst">目标边界</param>
    /// <param name="path">源路径</param>
    /// <param name="target">目标路径</param>
    /// <param name="ct">取消信号</param>
    /// <returns>复制文件数和字节数</returns>
    private static async Task<(int Files, long Bytes)> CopyBetween(HostLocalFileExecutor src,
        HostLocalFileExecutor dst, string path, string target, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        target = dst.Check(target, true);
        var item = src.Entry(path);
        if (Within(path, target))
        {
            throw new JsonException();
        }
        if (item.EntryKind == "directory")
        {
            dst.MakeDirectory(target);
            var count = 0;
            long bytes = 0;
            foreach (var child in ChildPaths(path))
            {
                var copied = await CopyBetween(src, dst, child, ChildPath(target, Path.GetFileName(child)), ct);
                count += copied.Files;
                bytes += copied.Bytes;
            }
            return (count, bytes);
        }
        await using var input = src.OpenRead(path);
        await dst.Commit(target, input, false, ct);
        return (1, item.SizeBytes);
    }

    /// <summary>
    /// 发起本地目录与桶之间的复制或移动
    /// </summary>
    /// <param name="upload">是否从本机传向桶</param>
    /// <returns>传输作业</returns>
    private IResult CrossVolume(bool upload)
    {
        var key = Require(upload ? "targetBucketKey" : "sourceBucketKey");
        var root = BucketRoot(key);
        var src = Executor(upload ? null : root);
        var dst = Executor(upload ? root : null);
        var paths = upload ? Strings("localPaths").Select(p => src.Check(p, false)).ToArray()
            : Strings("entryIds").Select(x => ChildPath(root, x)).ToArray();
        var directory = upload ? Folder(root, Value("targetParentId")) : dst.Check(Require("targetLocalDirectory"), false);
        var move = Flag("moveSource");
        if (paths.Length == 0)
        {
            throw new JsonException();
        }
        return StartJob("buckets", new() { ["bucketKey"] = key, ["direction"] = upload ? "local-to-bucket" : "bucket-to-local",
            ["totalFiles"] = paths.Length, ["completedFiles"] = 0, ["totalBytes"] = 0, ["transferredBytes"] = 0,
            ["currentItem"] = null, ["errorMessage"] = null, ["createdAtUtc"] = DateTimeOffset.UtcNow, ["completedAtUtc"] = null },
            async (job, token) =>
            {
                long bytes = 0;
                var count = 0;
                foreach (var path in paths)
                {
                    var target = ChildPath(directory, Path.GetFileName(path));
                    if (move)
                    {
                        src.ValidateMutation(path, token);
                    }
                    var copied = await CopyBetween(src, dst, path, target, token);
                    if (move)
                    {
                        new HostLocalFileExecutor(new() { Operation = Delete, Path = path, HomeDirectory = upload ? home : root,
                            Sudo = upload && sudo }).Execute(token);
                    }
                    count += copied.Files;
                    bytes += copied.Bytes;
                }
                job["completedFiles"] = count;
                job["totalFiles"] = count;
                job["totalBytes"] = bytes;
                job["transferredBytes"] = bytes;
            });
    }
}
