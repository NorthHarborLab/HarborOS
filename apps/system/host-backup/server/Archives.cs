using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Harbor.AppSdk;
using Microsoft.Data.Sqlite;

namespace Harbor.Backup.Server;

/// <summary>
/// 描述单库恢复演练自检结果
/// </summary>
/// <param name="Name">归档内数据库名称</param>
/// <param name="Ok">检查是否通过</param>
/// <param name="Detail">检查说明或 PRAGMA 返回文本</param>
internal sealed record RestoreDbCheck(
    string Name,
    bool Ok,
    string Detail);

/// <summary>
/// 描述隔离临时目录中的完整恢复演练报告
/// </summary>
/// <param name="Id">备份标识</param>
/// <param name="Valid">整体验练是否通过</param>
/// <param name="ManifestValid">清单校验是否通过</param>
/// <param name="ExtractedFiles">已解包校验的文件数量</param>
/// <param name="SqliteChecks">SQLite 完整性检查列表</param>
/// <param name="PostgresChecks">PostgreSQL 自定义快照检查列表</param>
/// <param name="Message">结果说明</param>
internal sealed record RestoreDrillResult(
    string Id,
    bool Valid,
    bool ManifestValid,
    int ExtractedFiles,
    RestoreDbCheck[] SqliteChecks,
    RestoreDbCheck[] PostgresChecks,
    string Message);

/// <summary>
/// 采集在线流式快照并在完成落盘自检与恢复演练后登记归档
/// </summary>
/// <param name="directory">应用私有目录</param>
/// <param name="sources">备份数据源</param>
/// <param name="store">元数据仓库</param>
/// <param name="sdk">系统能力客户端</param>
internal sealed class Archives(string directory, Sources sources, BackupStore store, HarborKernelSdkClient sdk)
{
    /// <summary>
    /// 默认单次流式归档允许的源文件总大小 (64 GiB)
    /// </summary>
    internal const long DefaultMaxSourceBytes = 64L * 1024 * 1024 * 1024;

    /// <summary>
    /// 单次流式归档允许的源文件总大小上限 (可通过 HARBOR_BACKUP_MAX_BYTES 配置)
    /// </summary>
    internal static readonly long MaxSourceBytes = ResolveMaxSourceBytes();

    /// <summary>
    /// 解析环境变量中的最大归档字节上限
    /// </summary>
    /// <returns>合法的最大字节上限</returns>
    private static long ResolveMaxSourceBytes()
    {
        var raw = Environment.GetEnvironmentVariable("HARBOR_BACKUP_MAX_BYTES");
        if (long.TryParse(raw, out var configured) && configured >= 1024 * 1024)
        {
            return configured;
        }
        return DefaultMaxSourceBytes;
    }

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
    /// 将字节数组写入压缩包并擦除内存
    /// </summary>
    /// <param name="zip">目标压缩包</param>
    /// <param name="name">归档内路径</param>
    /// <param name="data">文件数据</param>
    private static void AddBytes(ZipArchive zip, string name, byte[] data)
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
    /// 将磁盘上的临时或源文件直接流式写入压缩包条目
    /// </summary>
    /// <param name="zip">目标压缩包</param>
    /// <param name="entryName">归档内路径</param>
    /// <param name="filePath">磁盘源文件路径</param>
    /// <param name="remaining">剩余字节上限</param>
    /// <param name="ct">取消信号</param>
    /// <returns>实际写入字节数, 跳过返回负一</returns>
    private static long AddFileStream(
        ZipArchive zip,
        string entryName,
        string filePath,
        long remaining,
        CancellationToken ct)
    {
        var probe = Sources.ProbeFileLength(filePath, remaining);
        if (probe is null)
        {
            return -1;
        }
        if (probe == -2)
        {
            throw new BadHttpRequestException("backup_too_large", 413);
        }

        var entry = zip.CreateEntry(entryName, CompressionLevel.Fastest);
        using var output = entry.Open();
        return Sources.CopyFileTo(filePath, output, remaining, ct);
    }

    /// <summary>
    /// 流式归档可读 SQLite/PostgreSQL 快照与匹配文件, 记录实际打包结果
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
            var pgTargets = Sources.PostgresTargets();
            if (input.SelectedDatabases?.Any(name => !available.ContainsKey(name) &&
                !pgTargets.Any(t => "postgres/" + t.Name + ".dump" == name || t.Name == name)) == true)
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
                var tempDb = Path.Combine(Root, $".snap-{Guid.NewGuid():N}.db.tmp");
                try
                {
                    if (!sources.SnapshotToFile(source, tempDb, remaining))
                    {
                        skipped++;
                        continue;
                    }
                    var written = AddFileStream(zip, "databases/" + name, tempDb, remaining, ct);
                    if (written < 0)
                    {
                        skipped++;
                        continue;
                    }
                    remaining -= written;
                    databases.Add(name);
                }
                finally
                {
                    File.Delete(tempDb);
                }
            }
            foreach (var pg in pgTargets)
            {
                ct.ThrowIfCancellationRequested();
                var entryRel = "postgres/" + pg.Name + ".dump";
                if (input.SelectedDatabases is { Length: > 0 } selected &&
                    !selected.Contains(entryRel) && !selected.Contains(pg.Name))
                {
                    continue;
                }
                var tempDump = Path.Combine(Root, $".pgdump-{Guid.NewGuid():N}.dump.tmp");
                try
                {
                    if (!Sources.SnapshotPostgresToFile(pg, tempDump, ct))
                    {
                        ct.ThrowIfCancellationRequested();
                        throw new BadHttpRequestException("postgres_snapshot_unavailable", 424);
                    }
                    var written = AddFileStream(zip, "databases/" + entryRel, tempDump, remaining, ct);
                    if (written < 0)
                    {
                        throw new BadHttpRequestException("backup_too_large", 413);
                    }
                    remaining -= written;
                    databases.Add(entryRel);
                }
                finally
                {
                    File.Delete(tempDump);
                }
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
                var entryName = path == "/" ? "workspace/" + Path.GetRelativePath(root, file) : "paths/" + file.TrimStart('/');
                long written;
                try
                {
                    written = AddFileStream(zip, entryName, file, remaining, ct);
                }
                catch (BadHttpRequestException)
                {
                    throw;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    written = -1;
                }
                if (written < 0)
                {
                    skipped++;
                    continue;
                }
                remaining -= written;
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
            IncludedDatabases = databases.ToArray(),
            IncludedPaths = paths.ToArray(),
            SkippedFiles = skipped
        };
        AddBytes(zip, "backup-meta.json", JsonSerializer.SerializeToUtf8Bytes(meta, BackupJson.Default.Metadata));
        return (meta, 1 + databases.Count + files.Count);
    }

    /// <summary>
    /// 通过磁盘临时 ZIP 与 HBK2 流式加密完成在线备份, 仅在自检成功后执行保留策略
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
        var tempZip = Path.Combine(Root, $".{id}.zip.tmp");
        BackupItem item;
        Metadata meta;
        try
        {
            int count;
            using (var zipFile = new FileStream(tempZip, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536))
            {
                using (var zip = new ZipArchive(zipFile, ZipArchiveMode.Create, false))
                {
                    (meta, count) = Collect(zip, input, initial, ct);
                }
            }
            ct.ThrowIfCancellationRequested();
            var (sizeBytes, hash) = envelope.SealFile(tempZip, path, id, mode == "password" ? password : null);
            item = new BackupItem(id, name, fileName, sizeBytes, hash, meta.IncludedDatabases, meta.IncludedPaths,
                count, true, now, actor, mode, "local", input.ExcludePatterns ?? [], planId, trigger);
        }
        catch
        {
            File.Delete(path);
            throw;
        }
        finally
        {
            File.Delete(tempZip);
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
    /// 在隔离临时目录中完整解压归档并执行清单与 SQLite/PostgreSQL 完整性演练
    /// </summary>
    /// <param name="id">备份标识</param>
    /// <param name="password">用户口令</param>
    /// <param name="english">是否返回英文说明</param>
    /// <returns>恢复演练报告</returns>
    internal RestoreDrillResult VerifyRestore(string id, string? password, bool english)
    {
        var item = store.Item(id);
        var drillRoot = Path.Combine(directory, "restore-drill-" + Guid.NewGuid().ToString("N"));
        var tempZip = Path.Combine(drillRoot, "archive.zip");
        var extractDir = Path.Combine(drillRoot, "extracted");
        Directory.CreateDirectory(extractDir);
        var sqliteChecks = new List<RestoreDbCheck>();
        var pgChecks = new List<RestoreDbCheck>();
        var manifestValid = false;
        var extracted = 0;

        try
        {
            envelope.DecryptToFile(ArchivePath(item), item, password, tempZip);
            var realExtract = Path.GetFullPath(extractDir) + Path.DirectorySeparatorChar;
            using (var stream = new FileStream(tempZip, FileMode.Open, FileAccess.Read, FileShare.Read, 65536))
            {
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    if (zip.Entries.Count != item.EntryCount || zip.Entries.Count > 20000)
                    {
                        throw new InvalidDataException();
                    }

                    long totalExtracted = 0;
                    foreach (var entry in zip.Entries)
                    {
                        var normalized = entry.FullName.Replace('\\', '/');
                        if (string.IsNullOrEmpty(normalized) || normalized.StartsWith('/') ||
                            normalized.Contains('\0') || normalized.Split('/').Contains(".."))
                        {
                            throw new InvalidDataException();
                        }

                        var target = Path.GetFullPath(Path.Combine(extractDir, normalized));
                        if (!target.StartsWith(realExtract, StringComparison.Ordinal))
                        {
                            throw new InvalidDataException();
                        }

                        if (normalized.EndsWith('/'))
                        {
                            Directory.CreateDirectory(target);
                            continue;
                        }

                        var parent = Path.GetDirectoryName(target);
                        if (!string.IsNullOrEmpty(parent))
                        {
                            Directory.CreateDirectory(parent);
                        }

                        using var source = entry.Open();
                        using var dest = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536);
                        var buffer = new byte[65536];
                        int read;
                        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            totalExtracted += read;
                            if (totalExtracted > MaxSourceBytes)
                            {
                                throw new InvalidDataException();
                            }
                            dest.Write(buffer, 0, read);
                        }
                        extracted++;
                    }
                }
            }

            var metaPath = Path.Combine(extractDir, "backup-meta.json");
            if (File.Exists(metaPath))
            {
                var meta = JsonSerializer.Deserialize(File.ReadAllBytes(metaPath), BackupJson.Default.Metadata);
                manifestValid = meta != null && meta.Id == item.Id;
            }

            var dbDir = Path.Combine(extractDir, "databases");
            if (Directory.Exists(dbDir))
            {
                foreach (var file in Directory.EnumerateFiles(dbDir, "*", SearchOption.AllDirectories))
                {
                    var rel = Path.GetRelativePath(dbDir, file).Replace('\\', '/');
                    var ext = Path.GetExtension(file).ToLowerInvariant();
                    if (ext is ".db" or ".sqlite" or ".sqlite3")
                    {
                        try
                        {
                            using var db = BackupStore.Open(file, true);
                            using var cmd = db.CreateCommand();
                            cmd.CommandText = "PRAGMA integrity_check";
                            var check = cmd.ExecuteScalar()?.ToString() ?? "";
                            var ok = string.Equals(check, "ok", StringComparison.OrdinalIgnoreCase);
                            sqliteChecks.Add(new RestoreDbCheck(rel, ok, check));
                        }
                        catch (Exception ex) when (ex is SqliteException or IOException)
                        {
                            sqliteChecks.Add(new RestoreDbCheck(rel, false, "integrity_check_failed"));
                        }
                    }
                    else if (ext == ".dump")
                    {
                        pgChecks.Add(VerifyPostgresDump(rel, file));
                    }
                }
            }

            var valid = manifestValid &&
                sqliteChecks.All(c => c.Ok) &&
                pgChecks.All(c => c.Ok);
            return new RestoreDrillResult(
                item.Id,
                valid,
                manifestValid,
                extracted,
                sqliteChecks.ToArray(),
                pgChecks.ToArray(),
                valid
                    ? (english ? "Restore drill passed" : "恢复演练校验通过")
                    : (english ? "Restore drill detected integrity issues" : "恢复演练发现完整性异常"));
        }
        catch (Exception ex) when (ex is CryptographicException or InvalidDataException or IOException or JsonException)
        {
            return new RestoreDrillResult(
                item.Id,
                false,
                manifestValid,
                extracted,
                sqliteChecks.ToArray(),
                pgChecks.ToArray(),
                english ? "Restore drill failed" : "恢复演练失败, 请检查归档与口令");
        }
        finally
        {
            try
            {
                if (Directory.Exists(drillRoot))
                {
                    Directory.Delete(drillRoot, true);
                }
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>
    /// 检查提取后的 PostgreSQL 自定义快照文件头及可选 pg_restore 目录表
    /// </summary>
    /// <param name="name">归档相对名</param>
    /// <param name="filePath">提取后的 dump 路径</param>
    /// <returns>检查结果</returns>
    private static RestoreDbCheck VerifyPostgresDump(string name, string filePath)
    {
        try
        {
            var header = new byte[5];
            using (var stream = File.OpenRead(filePath))
            {
                if (stream.Length < 5)
                {
                    return new RestoreDbCheck(name, false, "dump_too_small");
                }
                stream.ReadExactly(header);
            }
            if (!header.AsSpan().SequenceEqual("PGDMP"u8))
            {
                return new RestoreDbCheck(name, false, "invalid_pgdmp_header");
            }
            if (!File.Exists("/usr/bin/pg_restore"))
            {
                return new RestoreDbCheck(name, false, "pg_restore_unavailable");
            }
            var start = new ProcessStartInfo("/usr/bin/pg_restore")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                ArgumentList = { "--list", filePath }
            };
            using var proc = Process.Start(start);
            if (proc == null)
            {
                return new RestoreDbCheck(name, false, "pg_restore_unavailable");
            }
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try
            {
                var stdoutTask = proc.StandardOutput.ReadToEndAsync(timeout.Token);
                var stderrTask = proc.StandardError.ReadToEndAsync(timeout.Token);
                Task.WhenAll(proc.WaitForExitAsync(timeout.Token), stdoutTask, stderrTask).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                proc.Kill(true);
                return new RestoreDbCheck(name, false, "pg_restore_timeout");
            }
            return proc.ExitCode == 0
                ? new RestoreDbCheck(name, true, "pg_restore_list_ok")
                : new RestoreDbCheck(name, false, "pg_restore_list_failed");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return new RestoreDbCheck(name, false, "dump_check_failed");
        }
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
