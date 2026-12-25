using Harbor.HostBridge;
using Harbor.Kernel.Configuration;
using Harbor.Kernel.Core;
using Harbor.Sqlite;
using Microsoft.Data.Sqlite;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Harbor.Kernel.SystemTools;

/// <summary>
/// 按主目录隔离只读宿主机索引和内核增量索引
/// </summary>
/// <param name="options">微内核配置</param>
internal sealed class LocalFileSqliteIndexService(KernelOptions options) : IDisposable
{
    /// <summary>
    /// 新索引使用的兼容表结构
    /// </summary>
    private const string Schema = """
        CREATE TABLE local_file_index_roots(Id INTEGER PRIMARY KEY, RootPath TEXT UNIQUE, Status TEXT,
          WatchEnabled INTEGER, TotalFiles INTEGER, TotalDirectories INTEGER, TotalSizeBytes INTEGER,
          LastScanStartedAtUtc TEXT, LastScanCompletedAtUtc TEXT, LastError TEXT, ScanGeneration INTEGER);
        CREATE TABLE local_file_index_entries(Id INTEGER PRIMARY KEY, Path TEXT UNIQUE, ParentPath TEXT, Name TEXT,
          NameLower TEXT, Extension TEXT, EntryKind TEXT, SizeBytes INTEGER, DirectChildCount INTEGER,
          RecursiveFileCount INTEGER, RecursiveDirectoryCount INTEGER, UnixMode INTEGER, ModeText TEXT,
          OwnerName TEXT, GroupName TEXT, IsHidden INTEGER, IsReadOnly INTEGER, SymlinkTarget TEXT,
          ModifiedAtUtc TEXT, IndexedAtUtc TEXT, ScanGeneration INTEGER);
        CREATE INDEX ix_parent ON local_file_index_entries(ParentPath);
        CREATE INDEX ix_name ON local_file_index_entries(NameLower);
        """;

    /// <summary>
    /// 每个主目录的写门控和增量数据库
    /// </summary>
    private readonly ConcurrentDictionary<string, Lazy<SqliteDatabase>> managed = new();

    /// <summary>
    /// 防止同一目录并发扫描
    /// </summary>
    private readonly ConcurrentDictionary<string, byte> scanning = new();

    /// <summary>
    /// 获取宿主机索引位置
    /// </summary>
    /// <param name="home">账号主目录</param>
    /// <returns>处理结果</returns>
    private static string Source(string home) => Path.Combine(home, ".harbor", "local-file-index.db");

    /// <summary>
    /// 缓存按主目录隔离的只读快照
    /// </summary>
    private readonly ConcurrentDictionary<string, SqliteDatabase> copies = new();

    /// <summary>
    /// 防止刷新快照时仍有同一主目录的查询使用旧文件
    /// </summary>
    private readonly ConcurrentDictionary<string, SemaphoreSlim> readers = new();

    /// <summary>
    /// 以严格只读模式原地打开现有宿主机索引数据库而不复制大文件或修改 WAL
    /// </summary>
    /// <param name="home">账号主目录</param>
    /// <returns>只读索引数据库实例</returns>
    private SqliteDatabase Snapshot(string home) =>
        copies.GetOrAdd(home, _ => new SqliteDatabase(Source(home), busyTimeoutMs: 5000, readOnly: true));

    /// <summary>
    /// 通过只读查询合并快照与本地增量数据
    /// </summary>
    /// <typeparam name="T">泛型数据类型</typeparam>
    /// <param name="homePath">账号主目录绝对路径</param>
    /// <param name="sql">参数化查询语句</param>
    /// <param name="map">数据行映射函数</param>
    /// <param name="bind">查询参数绑定器</param>
    /// <returns>处理结果</returns>
    private async Task<List<T>> QueryIndex<T>(string homePath, string sql, Func<SqliteRow, T> map,
        Action<SqliteParameterCollection>? bind = null)
    {
        var gate = readers.GetOrAdd(homePath, _ => new(1, 1));
        await gate.WaitAsync();
        try
        {
            Restore(homePath);
            var path = Source(homePath);
            var local = managed.GetValueOrDefault(homePath)?.Value;
            var source = File.Exists(path) && new FileInfo(path).LinkTarget == null &&
                new DirectoryInfo(Path.GetDirectoryName(path)!).LinkTarget == null;
            if (!source && local == null)
            {
                return [];
            }
            SqliteDatabase? snapshot = null;
            if (source)
            {
                try
                {
                    snapshot = Snapshot(homePath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (local == null)
                    {
                        return [];
                    }
                }
            }
            var attach = snapshot != null && local != null;
            var prefix = attach ? "ATTACH DATABASE $uri AS original; " : "";
            var entries = local == null ? "main.local_file_index_entries" :
                "(SELECT * FROM main.local_file_index_entries e WHERE NOT EXISTS (SELECT 1 FROM main.local_file_index_roots r WHERE r.ScanGeneration>e.ScanGeneration AND substr(e.Path,1,length(r.RootPath)+1)=r.RootPath||'/'))";
            var roots = "main.local_file_index_roots";
            if (attach)
            {
                entries = $"(SELECT * FROM {entries} UNION ALL SELECT * FROM original.local_file_index_entries o WHERE NOT EXISTS (SELECT 1 FROM main.local_file_index_roots r WHERE substr(o.Path,1,length(r.RootPath)+1)=r.RootPath||'/'))";
                roots = "(SELECT * FROM main.local_file_index_roots UNION ALL SELECT * FROM original.local_file_index_roots o WHERE NOT EXISTS (SELECT 1 FROM main.local_file_index_roots m WHERE m.RootPath=o.RootPath))";
            }
            try
            {
                return await (local ?? snapshot!).QueryListAsync(prefix + sql.Replace("{entries}", entries).Replace("{roots}", roots), map, p =>
                {
                    if (attach)
                    {
                        p.AddWithValue("$uri", snapshot!.FilePath);
                    }
                    bind?.Invoke(p);
                });
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode is 1 or 14 or 26 or 11)
            {
                return [];
            }
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// 返回可见根目录及扫描进度
    /// </summary>
    /// <param name="homePath">账号主目录绝对路径</param>
    /// <returns>处理结果</returns>
    internal async Task<JsonObject> GetStatus(string homePath)
    {
        var roots = await QueryIndex(homePath, """
            SELECT RootPath,Status,WatchEnabled,TotalFiles,TotalDirectories,TotalSizeBytes,
                   LastScanStartedAtUtc,LastScanCompletedAtUtc,LastError FROM {roots}
            """, r => new JsonObject
        {
            ["rootPath"] = r.GetString(0), ["status"] = r.GetString(1), ["watchEnabled"] = r.GetBoolean(2),
            ["totalFiles"] = r.GetInt64(3), ["totalDirectories"] = r.GetInt64(4), ["totalSizeBytes"] = r.GetInt64(5),
            ["lastScanStartedAt"] = r.GetNullableString(6), ["lastScanCompletedAt"] = r.GetNullableString(7),
            ["lastError"] = r.GetNullableString(8)
        });
        var file = new FileInfo(Source(homePath));
        return new()
        {
            ["databasePath"] = file.FullName, ["databaseBytes"] = file.Exists ? file.Length : 0,
            ["totalEntries"] = (await QueryIndex(homePath, "SELECT count(*) FROM {entries}", r => r.GetInt64(0))).FirstOrDefault(),
            ["scanningCount"] = scanning.ContainsKey(homePath) ? 1 : 0, ["roots"] = new JsonArray(roots.ToArray())
        };
    }

    /// <summary>
    /// 批量读取当前页条目的递归统计
    /// </summary>
    /// <param name="homePath">账号主目录绝对路径</param>
    /// <param name="paths">目标路径列表</param>
    /// <returns>处理结果</returns>
    internal async Task<Dictionary<string, (long Size, long Files, long Dirs)>> LookupEntriesSizes(string homePath, string[] paths)
    {
        if (paths.Length == 0)
        {
            return [];
        }
        var args = string.Join(',', paths.Select((_, i) => "$p" + i));
        var rows = await QueryIndex(homePath, "SELECT Path,SizeBytes,RecursiveFileCount,RecursiveDirectoryCount FROM {entries} WHERE Path IN (" + args + ")",
            r => (Path: r.GetString(0), Size: r.GetNullableInt64(1) ?? 0, Files: r.GetNullableInt64(2) ?? 0, Dirs: r.GetNullableInt64(3) ?? 0),
            p =>
            {
                for (var i = 0; i < paths.Length; i++)
                {
                    p.AddWithValue("$p" + i, paths[i]);
                }
            });
        var results = rows.ToDictionary(row => row.Path, row => (row.Size, row.Files, row.Dirs));
        var roots = await QueryIndex(homePath, "SELECT RootPath,TotalSizeBytes,TotalFiles,TotalDirectories FROM {roots}",
            row => (Root: row.GetString(0), Size: row.GetInt64(1), Files: row.GetInt64(2), Dirs: row.GetInt64(3)));
        foreach (var root in roots.Where(root => paths.Contains(root.Root)))
        {
            results[root.Root] = (root.Size, root.Files, root.Dirs);
        }
        return results;
    }

    /// <summary>
    /// 检查目录是否位于已建立索引的根下
    /// </summary>
    /// <param name="home">账号主目录</param>
    /// <param name="path">目标路径</param>
    /// <returns>处理结果</returns>
    internal async Task<bool> Indexed(string home, string path) =>
        (await QueryIndex(home, "SELECT RootPath FROM {roots}", row => row.GetString(0))).Any(root => CoreApi.Within(root, path));

    /// <summary>
    /// 根据名称和元数据筛选索引
    /// </summary>
    /// <param name="homePath">账号主目录绝对路径</param>
    /// <param name="query">查询条件</param>
    /// <param name="rootPath">扫描或检索的根目录</param>
    /// <param name="entryKind">文件条目类型</param>
    /// <param name="extension">小写文件扩展名</param>
    /// <param name="minBytes">最小文件字节数</param>
    /// <param name="maxBytes">最大字节数</param>
    /// <param name="showHidden">是否包含隐藏文件</param>
    /// <param name="page">从一开始的页码</param>
    /// <param name="pageSize">每页最大条目数</param>
    /// <returns>处理结果</returns>
    internal async Task<JsonObject> Search(string homePath, string query, string? rootPath, string? entryKind,
        string? extension, long? minBytes, long? maxBytes, bool showHidden, int page, int pageSize)
    {
        var filter = """
             FROM {entries} WHERE instr(NameLower,$query)>0 AND substr(Path,1,length($root))=$root
             AND ($hidden OR (IsHidden=0 AND instr(substr(Path,length($root)), '/.')=0))
             AND ($kind='' OR EntryKind=$kind) AND ($ext='' OR lower(ltrim(Extension,'.'))=$ext)
             AND SizeBytes BETWEEN $min AND $max
            """;
        Restore(homePath);
        if (query.Length >= 3 && !query.Contains('%') && !query.Contains('_') && !managed.ContainsKey(homePath))
        {
            var fts = await QueryIndex(homePath, """
                SELECT 1 FROM sqlite_master WHERE name='local_file_names_fts' AND sql LIKE '%fts5%' AND sql LIKE '%trigram%'
                """, row => row.GetInt32(0));
            if (fts.Count > 0)
            {
                filter += " AND Id IN (SELECT rowid FROM local_file_names_fts WHERE NameLower LIKE '%'||$query||'%')";
            }
        }
        void Bind(SqliteParameterCollection p)
        {
            p.AddWithValue("$query", query.ToLowerInvariant());
            p.AddWithValue("$root", (rootPath ?? homePath).TrimEnd('/') + "/");
            p.AddWithValue("$kind", entryKind ?? "");
            p.AddWithValue("$ext", extension?.TrimStart('.').ToLowerInvariant() ?? "");
            p.AddWithValue("$hidden", showHidden);
            p.AddWithValue("$min", minBytes ?? 0);
            p.AddWithValue("$max", maxBytes ?? long.MaxValue);
        }
        var total = await QueryIndex(homePath, "SELECT count(*) " + filter, r => r.GetInt64(0), Bind);
        var items = await QueryIndex(homePath, """
            SELECT Path,ParentPath,Name,Extension,EntryKind,SizeBytes,RecursiveFileCount,RecursiveDirectoryCount,
                   UnixMode,ModeText,OwnerName,GroupName,IsHidden,IsReadOnly,SymlinkTarget,ModifiedAtUtc
            """ + " " + filter + " ORDER BY NameLower,Path LIMIT $limit OFFSET $offset", r => new JsonObject
        {
            ["path"] = r.GetString(0), ["parentPath"] = r.GetNullableString(1) ?? "", ["name"] = r.GetString(2),
            ["extension"] = r.GetNullableString(3) ?? "", ["entryKind"] = r.GetString(4), ["sizeBytes"] = r.GetInt64(5),
            ["recursiveFileCount"] = r.GetNullableInt64(6) ?? 0, ["recursiveDirectoryCount"] = r.GetNullableInt64(7) ?? 0,
            ["unixMode"] = r.GetNullableInt32(8), ["modeText"] = r.GetNullableString(9) ?? "",
            ["modeOctal"] = Convert.ToString(r.GetNullableInt32(8) ?? 0, 8).PadLeft(4, '0'),
            ["ownerName"] = r.GetNullableString(10) ?? "", ["groupName"] = r.GetNullableString(11) ?? "",
            ["isHidden"] = r.GetBoolean(12), ["isReadOnly"] = r.GetBoolean(13), ["writable"] = !r.GetBoolean(13),
            ["symlinkTarget"] = r.GetNullableString(14), ["modifiedAt"] = r.GetString(15), ["sizeIndexed"] = true,
            ["contentType"] = r.GetString(4) == "directory" ? "inode/directory" : "application/octet-stream"
        }, p =>
        {
            Bind(p);
            p.AddWithValue("$limit", pageSize);
            p.AddWithValue("$offset", (page - 1L) * pageSize);
        });
        return new() { ["query"] = query, ["rootPath"] = rootPath, ["items"] = new JsonArray(items.ToArray()),
            ["total"] = total.FirstOrDefault(), ["page"] = page, ["pageSize"] = pageSize };
    }

    /// <summary>
    /// 获取内核专用的可写索引
    /// </summary>
    /// <param name="home">账号主目录</param>
    /// <returns>处理结果</returns>
    private SqliteDatabase Overlay(string home)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(home)));
        return managed.GetOrAdd(home, _ => new Lazy<SqliteDatabase>(() =>
            new SqliteDatabase(Path.Combine(options.DataDirectory, "indexes", hash + ".db")))).Value;
    }

    /// <summary>
    /// 恢复已存在的增量索引
    /// </summary>
    /// <param name="home">账号主目录</param>
    private void Restore(string home)
    {
        if (managed.ContainsKey(home))
        {
            return;
        }
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(home)));
        if (File.Exists(Path.Combine(options.DataDirectory, "indexes", hash + ".db")))
        {
            Overlay(home);
        }
    }

    /// <summary>
    /// 仅在显式请求时启动不跟随链接的递归扫描
    /// </summary>
    /// <param name="homePath">账号主目录绝对路径</param>
    /// <param name="rootPath">扫描或检索的根目录</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步任务</returns>
    internal async Task TriggerScanAsync(string homePath, string rootPath, CancellationToken ct = default)
    {
        if (!scanning.TryAdd(homePath, 1))
        {
            return;
        }
        try
        {
            var database = Overlay(homePath);
            var started = DateTimeOffset.UtcNow;
            var generation = started.ToUnixTimeMilliseconds();
            await database.ExecuteInWriteTransactionAsync(async (tx, token) =>
            {
                if (await tx.QueryScalarInt64Async("SELECT count(*) FROM sqlite_master WHERE type='table'", cancellationToken: token) == 0)
                {
                    await tx.ExecuteAsync(Schema, cancellationToken: token);
                }
                var totals = await ScanDirectory(tx, homePath, rootPath, generation, token);
                await tx.ExecuteAsync("""
                    INSERT INTO local_file_index_roots(RootPath,Status,WatchEnabled,TotalFiles,TotalDirectories,
                         TotalSizeBytes,LastScanStartedAtUtc,LastScanCompletedAtUtc,ScanGeneration)
                    VALUES($root,'ready',0,$files,$dirs,$bytes,$start,$end,$gen)
                    ON CONFLICT(RootPath) DO UPDATE SET Status='ready', TotalFiles=$files, TotalDirectories=$dirs,
                        TotalSizeBytes=$bytes,LastScanStartedAtUtc=$start,LastScanCompletedAtUtc=$end,ScanGeneration=$gen
                    """, p =>
                {
                    p.AddWithValue("$root", rootPath);
                    p.AddWithValue("$files", totals.Files);
                    p.AddWithValue("$dirs", totals.Dirs);
                    p.AddWithValue("$bytes", totals.Size);
                    p.AddWithValue("$start", started.ToString("O"));
                    p.AddWithValue("$end", DateTimeOffset.UtcNow.ToString("O"));
                    p.AddWithValue("$gen", generation);
                }, token);
            }, ct);
            var source = Source(homePath);
            if (CoreApi.Within(homePath, rootPath) && !File.Exists(source) && new DirectoryInfo(Path.GetDirectoryName(source)!).LinkTarget == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(source)!);
                File.Copy(database.FilePath, source, overwrite: false);
            }
        }
        finally
        {
            scanning.TryRemove(homePath, out _);
        }
    }

    /// <summary>
    /// 先统计子目录再写入父条目的累计大小
    /// </summary>
    /// <param name="tx">写事务</param>
    /// <param name="home">账号主目录</param>
    /// <param name="path">目标路径</param>
    /// <param name="generation">本轮扫描代次</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>处理结果</returns>
    private static async Task<(long Size, long Files, long Dirs, int Count)> ScanDirectory(SqliteWriteSession tx,
        string home, string path, long generation, CancellationToken ct)
    {
        long size = 0, files = 0, dirs = 0;
        var count = 0;
        var request = new HostFileOperationRequest { Operation = HostFileOperationKind.List, Path = path,
            HomeDirectory = home, Sudo = !CoreApi.Within(home, path), PageSize = 1000, ShowHidden = true };
        for (var page = 1; ; page++)
        {
            var list = new HostLocalFileExecutor(request with { Page = page }).Execute(ct).List!;
            foreach (var item in list.Items)
            {
                ct.ThrowIfCancellationRequested();
                var directory = item.EntryKind == "directory";
                var child = directory ? await ScanDirectory(tx, home, item.Path, generation, ct)
                    : (Size: item.SizeBytes, Files: item.EntryKind == "file" ? 1L : 0, Dirs: 0L, Count: 0);
                size += child.Size;
                files += child.Files;
                dirs += child.Dirs + (directory ? 1 : 0);
                count++;
                await tx.ExecuteAsync("""
                    INSERT INTO local_file_index_entries VALUES(NULL,$path,$parent,$name,$lower,$ext,$kind,$size,$count,
                        $files,$dirs,$mode,$text,$owner,$group,$hidden,$ro,$link,$modified,$now,$gen)
                    ON CONFLICT(Path) DO UPDATE SET SizeBytes=$size,DirectChildCount=$count,RecursiveFileCount=$files,
                        RecursiveDirectoryCount=$dirs,ModifiedAtUtc=$modified,IndexedAtUtc=$now,ScanGeneration=$gen,
                        EntryKind=$kind,UnixMode=$mode,ModeText=$text,OwnerName=$owner,GroupName=$group,
                        IsHidden=$hidden,IsReadOnly=$ro,SymlinkTarget=$link
                    """, p =>
                {
                    p.AddWithValue("$path", item.Path);
                    p.AddWithValue("$parent", path);
                    p.AddWithValue("$name", item.Name);
                    p.AddWithValue("$lower", item.Name.ToLowerInvariant());
                    p.AddWithValue("$ext", item.Extension);
                    p.AddWithValue("$kind", item.EntryKind);
                    p.AddWithValue("$size", child.Size);
                    p.AddWithValue("$count", child.Count);
                    p.AddWithValue("$files", child.Files);
                    p.AddWithValue("$dirs", child.Dirs);
                    p.AddWithValue("$mode", (object?)item.UnixMode ?? DBNull.Value);
                    p.AddWithValue("$text", item.ModeText);
                    p.AddWithValue("$owner", item.OwnerName);
                    p.AddWithValue("$group", item.GroupName);
                    p.AddWithValue("$hidden", item.IsHidden);
                    p.AddWithValue("$ro", item.IsReadOnly);
                    p.AddWithValue("$link", (object?)item.SymlinkTarget ?? DBNull.Value);
                    p.AddWithValue("$modified", item.ModifiedAt.ToString("O"));
                    p.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
                    p.AddWithValue("$gen", generation);
                }, ct);
            }
            if (page * 1000 >= list.Total)
            {
                return (size, files, dirs, count);
            }
        }
    }

    /// <summary>
    /// 释放各主目录的写门控
    /// </summary>
    public void Dispose()
    {
        foreach (var database in managed.Values.Where(value => value.IsValueCreated))
        {
            database.Value.Dispose();
        }
        foreach (var database in copies.Values)
        {
            database.Dispose();
        }
        foreach (var gate in readers.Values)
        {
            gate.Dispose();
        }
    }
}
