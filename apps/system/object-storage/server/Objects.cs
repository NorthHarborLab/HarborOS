using System.Text;
using MistyBerry.AppSdk;

namespace MistyBerry.Storage.Server;

/// <summary>
/// 按逻辑桶配置执行文件系统或远端对象操作
/// </summary>
/// <param name="store">请求数据库</param>
/// <param name="bucket">桶配置</param>
/// <param name="provider">供应商</param>
/// <param name="remote">远程客户端</param>
/// <param name="cache">只读缓存</param>
/// <param name="ct">请求取消信号</param>
internal sealed class Objects(StorageStore store, Bucket bucket, Provider provider, S3Client? remote, BlobCache cache, CancellationToken ct)
{
    /// <summary>
    /// 绑定调用者有权使用的桶
    /// </summary>
    /// <param name="store">请求数据库</param>
    /// <param name="key">桶代码</param>
    /// <param name="sdk">系统能力客户端</param>
    /// <param name="cache">读取缓存</param>
    /// <param name="ct">取消信号</param>
    /// <returns>桶操作实例</returns>
    internal static async Task<Objects> Open(StorageStore store, string key, IMistyBerryKernelSdkClient sdk, BlobCache cache, CancellationToken ct)
    {
        var bucket = store.Buckets(key: key).SingleOrDefault() ?? throw new StorageError(404, "bucket_missing");
        Require(bucket.CanRead || bucket.CanWrite);
        var provider = store.GetProvider(bucket.ProviderId);
        S3Client? remote = null;
        if (provider.Kind == "local")
        {
            Paths.DirectoryRoot(Paths.Resolve(store.Root, bucket.Key));
        }
        else
        {
            remote = await S3Client.Open(sdk, provider, key, ct);
        }
        return new Objects(store, bucket, provider, remote, cache, ct);
    }

    /// <summary>
    /// 强制执行有效权限
    /// </summary>
    /// <param name="allowed">是否允许</param>
    private static void Require(bool allowed)
    {
        if (!allowed)
        {
            throw new UnauthorizedAccessException();
        }
    }

    /// <summary>
    /// 计算安全的本地路径
    /// </summary>
    /// <param name="path">桶内路径</param>
    /// <returns>绝对路径</returns>
    private string Local(string path) => Paths.Resolve(Paths.Resolve(store.Root, bucket.Key), path);

    /// <summary>
    /// 读取本地文件元数据
    /// </summary>
    /// <param name="path">桶内路径</param>
    /// <returns>条目快照</returns>
    private Entry LocalEntry(string path)
    {
        var full = Local(path);
        var folder = Directory.Exists(full);
        FileSystemInfo info = folder ? new DirectoryInfo(full) : new FileInfo(full);
        if (!info.Exists)
        {
            throw new StorageError(404, "not_found");
        }
        var time = new DateTimeOffset(info.LastWriteTimeUtc);
        return new Entry(path, bucket.Id, bucket.Key, folder, info is FileInfo file ? file.Length : 0, time, time.UtcTicks.ToString());
    }

    /// <summary>
    /// 枚举目录直接子项
    /// </summary>
    /// <param name="parent">父路径</param>
    /// <returns>条目数组</returns>
    private async Task<Entry[]> List(string parent)
    {
        Paths.Check(parent, true);
        if (remote != null)
        {
            return await remote.List(bucket, parent, ct);
        }
        var entries = new List<Entry>();
        foreach (var item in new DirectoryInfo(Local(parent)).EnumerateFileSystemInfos())
        {
            ct.ThrowIfCancellationRequested();
            if (item.LinkTarget == null)
            {
                entries.Add(LocalEntry(Paths.Join(parent, item.Name)));
            }
        }
        return entries.ToArray();
    }

    /// <summary>
    /// 查询来源并校验可选版本
    /// </summary>
    /// <param name="path">对象路径</param>
    /// <param name="version">预期版本</param>
    /// <returns>当前对象</returns>
    private async Task<Entry> Stat(string path, string? version = null)
    {
        Paths.Check(path);
        var entry = remote == null ? LocalEntry(path) :
            (await List(Paths.Parent(path))).FirstOrDefault(e => e.Path == path) ?? throw new StorageError(404, "not_found");
        if (version != null && entry.Version != version)
        {
            throw new StorageError(409, "version_conflict");
        }
        return entry;
    }

    /// <summary>
    /// 拒绝覆盖已有条目
    /// </summary>
    /// <param name="path">目标路径</param>
    /// <returns>校验任务</returns>
    private async Task Vacant(string path)
    {
        var exists = remote == null ? File.Exists(Local(path)) || Directory.Exists(Local(path)) :
            (await List(Paths.Parent(path))).Any(e => e.Path == path);
        if (exists)
        {
            throw new StorageError(409, "duplicate_key");
        }
    }

    /// <summary>
    /// 分页列出桶内记录
    /// </summary>
    /// <param name="query">查询条件</param>
    /// <returns>当前页及导航</returns>
    internal async Task<EntryPage> Entries(IQueryCollection query)
    {
        Require(bucket.CanRead);
        var parent = query["parentId"].ToString();
        var search = query["search"].ToString();
        var kind = query["kind"].ToString();
        var entries = (await List(parent)).Where(e => e.Name.Contains(search, StringComparison.OrdinalIgnoreCase) &&
            (kind == "" || kind == e.Kind)).OrderByDescending(e => e.IsDirectory);
        var desc = query["sortOrder"] == "desc";
        var sorted = query["sortBy"].ToString() switch
        {
            "size" => entries.ThenBy(e => desc ? -e.SizeBytes : e.SizeBytes),
            "updatedAt" => entries.ThenBy(e => desc ? -e.UpdatedAt.UtcTicks : e.UpdatedAt.UtcTicks),
            "kind" => desc ? entries.ThenByDescending(e => Path.GetExtension(e.Name), StringComparer.OrdinalIgnoreCase)
                : entries.ThenBy(e => Path.GetExtension(e.Name), StringComparer.OrdinalIgnoreCase),
            _ => desc ? entries.ThenByDescending(e => e.Name, StringComparer.OrdinalIgnoreCase) : entries
        };
        var page = Program.Paginate(sorted.ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.Path, StringComparer.Ordinal), query);
        var crumbs = new Stack<Breadcrumb>();
        while (parent.Length > 0)
        {
            crumbs.Push(new Breadcrumb(parent, Path.GetFileName(parent)));
            parent = Paths.Parent(parent);
        }
        return new EntryPage(bucket.Key, bucket.Name, bucket.Rights!, page.Items, page.Total, page.Number, page.PageSize, crumbs.ToArray());
    }

    /// <summary>
    /// 供导航树按需展开目录
    /// </summary>
    /// <param name="parent">父目录</param>
    /// <returns>子目录节点</returns>
    internal async Task<TreeNode[]> Tree(string? parent)
    {
        Require(bucket.CanRead);
        return (await List(parent ?? "")).Where(e => e.IsDirectory).OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .Select(e => new TreeNode(e.Path, e.Name, e.ParentId, true)).ToArray();
    }

    /// <summary>
    /// 解析表单内的相对路径
    /// </summary>
    /// <param name="input">文件表单</param>
    /// <returns>桶内路径</returns>
    private static string Target(ObjectInput input) => Paths.Check(input.Path ?? Paths.Join(input.ParentId,
        input.RelativePath ?? Paths.Leaf(input.Name ?? input.FileName)));

    /// <summary>
    /// 创建空目录或远端目录标记
    /// </summary>
    /// <param name="input">目录参数</param>
    /// <returns>新目录</returns>
    internal async Task<Entry> Folder(ObjectInput input)
    {
        Require(bucket.CanWrite);
        var path = Target(input);
        await Vacant(path);
        if (remote == null)
        {
            Directory.CreateDirectory(Local(path));
        }
        else
        {
            await remote.Put(path + "/", Stream.Null, ct);
        }
        return await Stat(path);
    }

    /// <summary>
    /// 校验文件长度
    /// </summary>
    /// <param name="length">字节数</param>
    private void Limit(long length)
    {
        if (length > bucket.MaxFileBytes)
        {
            throw new StorageError(413, "file_too_large");
        }
    }

    /// <summary>
    /// 输出对象到流
    /// </summary>
    /// <param name="entry">源对象</param>
    /// <param name="destination">目标流</param>
    /// <returns>是否命中缓存</returns>
    private async Task<bool> Read(Entry entry, Stream destination)
    {
        Require(bucket.CanRead);
        if (entry.IsDirectory)
        {
            throw new StorageError(409, "is_directory");
        }
        if (remote != null)
        {
            return await cache.Read(remote, provider, entry, destination, ct);
        }
        using (var file = File.OpenRead(Local(entry.Path)))
        {
            await file.CopyToAsync(destination, ct);
        }
        return false;
    }

    /// <summary>
    /// 下载原始内容
    /// </summary>
    /// <param name="path">路径</param>
    /// <param name="response">当前响应</param>
    /// <returns>流传输任务</returns>
    internal async Task Download(string? path, HttpResponse response)
    {
        Require(bucket.CanRead);
        var entry = await Stat(Paths.Check(path));
        response.ContentType = "application/octet-stream";
        response.Headers.ContentDisposition = "attachment; filename*=UTF-8''" + Uri.EscapeDataString(entry.Name);
        await Read(entry, response.Body);
    }

    /// <summary>
    /// 读取小型文本对象
    /// </summary>
    /// <param name="path">路径</param>
    /// <returns>文本与版本</returns>
    internal async Task<TextFile> Text(string? path)
    {
        Require(bucket.CanRead);
        var entry = await Stat(Paths.Check(path));
        if (entry.SizeBytes > 4194304)
        {
            throw new StorageError(413, "file_too_large");
        }
        using (var buffer = new MemoryStream())
        {
            var hit = await Read(entry, buffer);
            var text = new UTF8Encoding(false, true).GetString(buffer.ToArray());
            return new TextFile(entry.Id, entry.Name, text, entry.Version, entry.Size!, hit);
        }
    }

    /// <summary>
    /// 在桶外创建仅用于当前请求的临时流
    /// </summary>
    /// <returns>关闭时自动删除的文件流</returns>
    private FileStream Temporary()
    {
        var root = Paths.DirectoryRoot(Path.Combine(Path.GetDirectoryName(store.Root)!, "uploads"));
        return new FileStream(Path.Combine(root, Path.GetRandomFileName()), FileMode.CreateNew, FileAccess.ReadWrite,
            FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
    }

    /// <summary>
    /// 以受限流上传二进制或解码后的文件
    /// </summary>
    /// <param name="request">当前请求</param>
    /// <returns>上传条目</returns>
    internal async Task<Entry> Upload(HttpRequest request)
    {
        Require(bucket.CanWrite);
        if (request.HasJsonContentType())
        {
            var input = await request.ReadFromJsonAsync(StorageJson.Default.ObjectInput, ct) ?? throw new ArgumentException();
            var data = Convert.FromBase64String(input.ContentBase64 ?? input.Base64 ?? input.DataBase64 ?? throw new ArgumentException());
            using (var stream = new MemoryStream(data))
            {
                return await Put(Target(input), stream, false);
            }
        }
        if (request.ContentType?.Split(';')[0].Trim() != "application/octet-stream")
        {
            throw new StorageError(415, "invalid_request");
        }
        var q = request.Query;
        var path = Target(new ObjectInput(q["path"], q["parentId"], q["name"], RelativePath: q["relativePath"], FileName: q["fileName"]));
        Limit(request.ContentLength ?? 0);
        using (var file = Temporary())
        {
            var buffer = new byte[81920];
            int count;
            while ((count = await request.Body.ReadAsync(buffer, ct)) != 0)
            {
                Limit(file.Length + count);
                await file.WriteAsync(buffer.AsMemory(0, count), ct);
            }
            file.Position = 0;
            return await Put(path, file, false);
        }
    }

    /// <summary>
    /// 按可选版本写入文本, 投递账号不能覆盖
    /// </summary>
    /// <param name="input">文本请求</param>
    /// <returns>最新快照</returns>
    internal async Task<Entry> SaveText(ObjectInput input)
    {
        Require(bucket.CanWrite);
        var path = Source(input);
        if (input.Version != null)
        {
            Require(bucket.CanRead);
            await Stat(path, input.Version);
        }
        var data = Encoding.UTF8.GetBytes(input.Content ?? throw new ArgumentException());
        if (data.Length > 4194304)
        {
            throw new StorageError(413, "file_too_large");
        }
        using (var stream = new MemoryStream(data))
        {
            return await Put(path, stream, bucket.CanRead);
        }
    }

    /// <summary>
    /// 写入文件并在本地原子替换目标
    /// </summary>
    /// <param name="path">目标路径</param>
    /// <param name="stream">输入流</param>
    /// <param name="overwrite">是否可覆盖</param>
    /// <returns>最新快照</returns>
    private async Task<Entry> Put(string path, Stream stream, bool overwrite)
    {
        Require(bucket.CanWrite);
        Limit(stream.Length);
        if (!overwrite)
        {
            await Vacant(path);
        }
        if (remote != null)
        {
            if (overwrite && (await List(Paths.Parent(path))).Any(e => e.Path == path && e.IsDirectory))
            {
                throw new StorageError(409, "is_directory");
            }
            await remote.Put(path, stream, ct);
        }
        else
        {
            var target = Local(path);
            if (Directory.Exists(target))
            {
                throw new StorageError(409, "is_directory");
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var temp = Path.Combine(Paths.DirectoryRoot(Path.Combine(Path.GetDirectoryName(store.Root)!, "uploads")), Path.GetRandomFileName());
            try
            {
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                {
                    await stream.CopyToAsync(output, ct);
                }
                File.Move(temp, target, overwrite);
            }
            finally
            {
                File.Delete(temp);
            }
        }
        return await Stat(path);
    }

    /// <summary>
    /// 提取源对象引用
    /// </summary>
    /// <param name="input">操作请求</param>
    /// <returns>已验证的路径</returns>
    private static string Source(ObjectInput input) => Paths.Check(input.Path ?? input.EntryId ?? input.SourcePath ?? input.Id ?? input.RelativePath);

    /// <summary>
    /// 复制或改名, 远端在完整复制后删除来源
    /// </summary>
    /// <param name="input">请求参数</param>
    /// <param name="rename">是否重命名</param>
    /// <param name="sdk">能力客户端</param>
    /// <returns>目标条目</returns>
    internal async Task<Entry> Transfer(ObjectInput input, bool rename, IMistyBerryKernelSdkClient sdk)
    {
        Require(bucket.CanRead && (!rename || bucket.CanDelete));
        var entry = await Stat(Source(input), input.Version);
        var other = !rename && input.TargetBucketKey != null && input.TargetBucketKey != bucket.Key;
        var target = other ? await Open(store, input.TargetBucketKey!, sdk, cache, ct) : this;
        var name = Paths.Leaf(input.NewName ?? input.TargetName ?? input.Name ?? entry.Name);
        var path = Paths.Check(input.TargetPath ?? Paths.Join(rename ? entry.ParentId : input.TargetParentId, name));
        if (!other && (path == entry.Path || path.StartsWith(entry.Path + "/", StringComparison.Ordinal)))
        {
            throw new StorageError(400, "invalid_path");
        }
        if (rename && remote == null)
        {
            Require(bucket.CanWrite);
            await Vacant(path);
            if (entry.IsDirectory)
            {
                Directory.Move(Local(entry.Path), Local(path));
            }
            else
            {
                File.Move(Local(entry.Path), Local(path));
            }
            return LocalEntry(path);
        }
        target.RequireWrite();
        var copied = rename ? new List<Entry>() : null;
        var result = await CopyTo(entry, target, path, copied);
        if (copied != null)
        {
            foreach (var source in copied)
            {
                if (!source.IsDirectory)
                {
                    await Stat(source.Path, source.Version);
                }
                await remote!.Delete(source.Path + (source.IsDirectory ? "/" : ""), ct);
            }
        }
        return result;
    }

    /// <summary>
    /// 在读取源内容前校验目标权限
    /// </summary>
    private void RequireWrite() => Require(bucket.CanWrite);

    /// <summary>
    /// 递归复制目录或传输单个文件
    /// </summary>
    /// <param name="entry">源条目</param>
    /// <param name="target">目标桶</param>
    /// <param name="path">目标路径</param>
    /// <param name="copied">改名时记录成功复制的来源</param>
    /// <returns>新条目</returns>
    private async Task<Entry> CopyTo(Entry entry, Objects target, string path, List<Entry>? copied)
    {
        if (entry.IsDirectory)
        {
            var folder = await target.Folder(new ObjectInput(Path: path));
            foreach (var child in await List(entry.Path))
            {
                await CopyTo(child, target, Paths.Join(path, child.Name), copied);
            }
            copied?.Add(entry);
            return folder;
        }
        target.Limit(entry.SizeBytes);
        using (var file = Temporary())
        {
            await Read(entry, file);
            file.Position = 0;
            var result = await target.Put(path, file, false);
            copied?.Add(entry);
            return result;
        }
    }

    /// <summary>
    /// 批量删除条目
    /// </summary>
    /// <param name="input">删除请求</param>
    /// <returns>成功数量</returns>
    internal async Task<Deleted> Delete(ObjectInput input)
    {
        Require(bucket.CanDelete);
        var paths = input.Paths ?? input.EntryIds ?? [Source(input)];
        foreach (var path in paths.Select(p => Paths.Check(p)).Distinct().OrderByDescending(p => p.Length))
        {
            await Remove(await Stat(path, input.Version), input.Recursive);
        }
        return new Deleted(paths.Distinct().Count());
    }

    /// <summary>
    /// 删除单个对象或目录
    /// </summary>
    /// <param name="entry">来源条目</param>
    /// <param name="recursive">是否递归</param>
    /// <returns>删除任务</returns>
    private async Task Remove(Entry entry, bool recursive)
    {
        if (entry.IsDirectory)
        {
            var children = await List(entry.Path);
            if (children.Length > 0 && !recursive)
            {
                throw new StorageError(409, "not_empty");
            }
            foreach (var child in children)
            {
                await Remove(child, true);
            }
        }
        if (remote != null)
        {
            await remote.Delete(entry.Path + (entry.IsDirectory ? "/" : ""), ct);
        }
        else if (entry.IsDirectory)
        {
            Directory.Delete(Local(entry.Path));
        }
        else
        {
            File.Delete(Local(entry.Path));
        }
    }
}
