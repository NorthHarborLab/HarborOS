using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Harbor.AppSdk;

namespace Harbor.Backup.Server;

/// <summary>
/// 采集在线快照并在完成落盘自检后登记归档
/// </summary>
/// <param name="directory">应用私有目录</param>
/// <param name="sources">备份数据源</param>
/// <param name="store">元数据仓库</param>
/// <param name="sdk">系统能力客户端</param>
internal sealed class Archives(string directory, Sources sources, BackupStore store, HarborKernelSdkClient sdk)
{
    /// <summary>
    /// 单次认证加密所允许的源文件总大小
    /// </summary>
    internal const int MaxSourceBytes = 128 * 1024 * 1024;

    /// <summary>
    /// 认证加密服务
    /// </summary>
    private readonly Envelope envelope = new(directory);

    /// <summary>
    /// 本地加密包存放目录
    /// </summary>
    internal string Root { get; } = Path.Combine(directory, "archives");

    /// <summary>
    /// 由可信记录生成归档路径并拒绝链接
    /// </summary>
    /// <param name="item">归档记录</param>
    /// <returns>完整路径</returns>
    internal string ArchivePath(BackupItem item)
    {
        var path = Path.Combine(Root, Path.GetFileName(item.FileName));
        if (!Guid.TryParseExact(item.Id, "N", out _) || item.FileName != $"harbor-backup-{item.Id}.hbk" ||
            new FileInfo(path).LinkTarget != null)
        {
            throw new UnauthorizedAccessException();
        }
        return path;
    }

    /// <summary>
    /// 统一校验本地归档和计划数据源选项
    /// </summary>
    /// <param name="input">备份参数</param>
    internal void Validate(BackupInput input)
    {
        if (input.DestinationKind != "local" || input.SymlinkPolicy is not ("skip" or "reject") ||
            input.EncryptionMode is not (null or "host-key" or "password" or "none") ||
            input.RetentionKeepLatest < 1 || input.Name?.Length > 128 || input.ExtraPaths?.Length > 128 ||
            input.ExcludePatterns?.Length > 128 || input.ExcludePatterns?.Any(string.IsNullOrWhiteSpace) == true ||
            input.SelectedDatabases?.Any(string.IsNullOrWhiteSpace) == true)
        {
            throw new ArgumentException();
        }
        foreach (var path in input.ExtraPaths ?? [])
        {
            sources.Resolve(path);
        }
    }

    /// <summary>
    /// 将文件内容写入压缩包并擦除读取缓冲区
    /// </summary>
    /// <param name="zip">目标压缩包</param>
    /// <param name="name">归档内路径</param>
    /// <param name="data">文件数据</param>
    private static void Add(ZipArchive zip, string name, byte[] data)
    {
        try
        {
            using var output = zip.CreateEntry(name, CompressionLevel.Fastest).Open();
            output.Write(data);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(data);
        }
    }

    /// <summary>
    /// 归档可读快照与匹配文件, 记录实际打包结果
    /// </summary>
    /// <param name="zip">内部压缩包</param>
    /// <param name="input">用户配置</param>
    /// <param name="metadata">初始归档清单</param>
    /// <param name="ct">取消信号</param>
    /// <returns>实际收录的数据源及条目数</returns>
    private (Metadata Meta, int Count) Collect(ZipArchive zip, BackupInput input, Metadata metadata, CancellationToken ct)
    {
        var remaining = MaxSourceBytes;
        var skipped = 0;
        var databases = new List<string>();
        var paths = new List<string>();
        var files = new HashSet<string>(StringComparer.Ordinal);
        if (input.IncludeDatabases)
        {
            var available = sources.Databases();
            if (input.SelectedDatabases?.Any(name => !available.ContainsKey(name)) == true)
            {
                throw new InvalidDataException();
            }
            foreach (var (name, source) in available)
            {
                ct.ThrowIfCancellationRequested();
                if (input.SelectedDatabases is { Length: > 0 } selected && !selected.Contains(name))
                {
                    continue;
                }
                var snapshot = sources.Snapshot(source, MaxSourceBytes);
                if (snapshot == null)
                {
                    skipped++;
                    continue;
                }
                if (snapshot.Length > remaining)
                {
                    CryptographicOperations.ZeroMemory(snapshot);
                    throw new BadHttpRequestException("backup_too_large", 413);
                }
                Add(zip, "databases/" + name, snapshot);
                remaining -= snapshot.Length;
                databases.Add(name);
            }
        }
        var requested = new List<string>(input.ExtraPaths ?? []);
        if (input.IncludeWorkspace ?? (input.ExtraPaths == null && Directory.Exists(sources.Workspace)))
        {
            requested.Add("/");
        }
        foreach (var path in requested.Distinct())
        {
            var root = sources.Resolve(path == "/" ? sources.Workspace : path);
            var count = files.Count;
            foreach (var file in sources.Files(root, input.ExcludePatterns ?? [], input.SymlinkPolicy == "reject", ct))
            {
                if (files.Contains(file))
                {
                    continue;
                }
                if (files.Count >= 10000)
                {
                    throw new ArgumentException();
                }
                byte[]? data;
                try
                {
                    data = Sources.Read(file, MaxSourceBytes);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    data = null;
                }
                if (data == null)
                {
                    skipped++;
                    continue;
                }
                if (data.Length > remaining)
                {
                    CryptographicOperations.ZeroMemory(data);
                    throw new BadHttpRequestException("backup_too_large", 413);
                }
                var name = path == "/" ? "workspace/" + Path.GetRelativePath(root, file) : "paths/" + file.TrimStart('/');
                Add(zip, name, data);
                remaining -= data.Length;
                files.Add(file);
            }
            if (files.Count != count)
            {
                paths.Add(path);
            }
            else if (!Directory.Exists(root) && !files.Contains(root))
            {
                skipped++;
            }
        }
        if (files.Count + databases.Count == 0)
        {
            throw new InvalidDataException();
        }
        var meta = metadata with
        {
            IncludedDatabases = databases.ToArray(), IncludedPaths = paths.ToArray(), SkippedFiles = skipped
        };
        Add(zip, "backup-meta.json", JsonSerializer.SerializeToUtf8Bytes(meta, BackupJson.Default.Metadata));
        return (meta, 1 + databases.Count + files.Count);
    }

    /// <summary>
    /// 完成一次在线加密备份, 仅在自检成功后执行同组保留策略
    /// </summary>
    /// <param name="input">备份请求</param>
    /// <param name="actor">执行账号</param>
    /// <param name="ct">取消信号</param>
    /// <param name="planId">来源方案标识</param>
    /// <param name="trigger">触发方式</param>
    /// <returns>已持久化的备份记录</returns>
    internal async Task<BackupItem> CreateAsync(BackupInput input, string actor, CancellationToken ct,
        string? planId = null, string trigger = "manual")
    {
        Validate(input);
        var password = input.Password ?? input.Passphrase;
        var mode = input.EncryptionMode ?? (password == null ? "host-key" : "password");
        if (mode == "none")
        {
            mode = "host-key";
        }
        if (mode == "password" ? string.IsNullOrEmpty(password) : !string.IsNullOrEmpty(password))
        {
            throw new ArgumentException();
        }
        var id = Guid.NewGuid().ToString("N");
        var now = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        var name = string.IsNullOrWhiteSpace(input.Name) ? $"HarborOS {now:yyyy-MM-dd HH:mm:ss} UTC" : input.Name.Trim();
        var initial = new Metadata(id, name, now.ToUnixTimeMilliseconds(), mode, [], [], 0);
        var fileName = $"harbor-backup-{id}.hbk";
        var path = Path.Combine(Root, fileName);
        using var buffer = new MemoryStream();
        BackupItem item;
        Metadata meta;
        try
        {
            int count;
            using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
            {
                (meta, count) = Collect(zip, input, initial, ct);
            }
            ct.ThrowIfCancellationRequested();
            buffer.SetLength(buffer.Length + Envelope.HeaderSize);
            var bytes = buffer.GetBuffer().AsSpan(0, (int)buffer.Length);
            bytes[..^Envelope.HeaderSize].CopyTo(bytes[Envelope.HeaderSize..]);
            var hash = envelope.Seal(bytes, id, mode == "password" ? password : null);
            item = new BackupItem(id, name, fileName, bytes.Length, hash, meta.IncludedDatabases, meta.IncludedPaths,
                count, true, now, actor, mode, "local", input.ExcludePatterns ?? [], planId, trigger);
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            file.Write(bytes);
            file.Flush(true);
        }
        catch
        {
            File.Delete(path);
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
        }
        try
        {
            if (!envelope.Verify(path, item, password, false).Valid)
            {
                throw new CryptographicException();
            }
            store.Insert(item, input.IncludeDatabases);
        }
        catch
        {
            File.Delete(path);
            throw;
        }
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await sdk.WriteAuditAsync(new HarborSdkAuditWriteRequest("backup", "backup.created", id, Detail: actor), timeout.Token);
        }
        catch (Exception ex) when (ex is HarborSdkException or HttpRequestException or OperationCanceledException or IOException or JsonException)
        {
            // 审计网关不可用时保留已提交的备份
        }
        if (input.RetentionKeepLatest is int keep && meta.SkippedFiles == 0 && meta.IncludedPaths.Length >= (input.ExtraPaths?.Length ?? 0))
        {
            foreach (var old in store.Items().Where(i => i.PlanId == planId && (planId != null || i.CreatedBy == actor)).Skip(keep))
            {
                Delete(old.Id);
            }
        }
        return item;
    }

    /// <summary>
    /// 校验现有归档并刷新索引状态
    /// </summary>
    /// <param name="id">备份标识</param>
    /// <param name="password">用户口令</param>
    /// <param name="english">使用英文消息</param>
    /// <returns>验证结果</returns>
    internal Verification Verify(string id, string? password, bool english)
    {
        var item = store.Item(id);
        var result = envelope.Verify(ArchivePath(item), item, password, english);
        store.MarkVerified(result);
        return result;
    }

    /// <summary>
    /// 移除本地文件和记录
    /// </summary>
    /// <param name="id">归档标识</param>
    /// <returns>删除结果</returns>
    internal Deletion Delete(string id)
    {
        File.Delete(ArchivePath(store.Item(id)));
        return store.Delete(id, false);
    }
}
