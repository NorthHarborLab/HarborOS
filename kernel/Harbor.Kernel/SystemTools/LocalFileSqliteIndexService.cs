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
    /// 增量索引核心表结构 (保持 local_file_index_roots 与宿主机索引同为 11 列)
    /// </summary>
    private const string Schema = """
        CREATE TABLE IF NOT EXISTS local_file_index_roots(Id INTEGER PRIMARY KEY, RootPath TEXT UNIQUE, Status TEXT,
          WatchEnabled INTEGER, TotalFiles INTEGER, TotalDirectories INTEGER, TotalSizeBytes INTEGER,
          LastScanStartedAtUtc TEXT, LastScanCompletedAtUtc TEXT, LastError TEXT, ScanGeneration INTEGER);
        CREATE TABLE IF NOT EXISTS local_file_index_entries(Id INTEGER PRIMARY KEY, Path TEXT UNIQUE, ParentPath TEXT, Name TEXT,
          NameLower TEXT, Extension TEXT, EntryKind TEXT, SizeBytes INTEGER, DirectChildCount INTEGER,
          RecursiveFileCount INTEGER, RecursiveDirectoryCount INTEGER, UnixMode INTEGER, ModeText TEXT,
          OwnerName TEXT, GroupName TEXT, IsHidden INTEGER, IsReadOnly INTEGER, SymlinkTarget TEXT,
          ModifiedAtUtc TEXT, IndexedAtUtc TEXT, ScanGeneration INTEGER);
        CREATE INDEX IF NOT EXISTS ix_parent ON local_file_index_entries(ParentPath);
        CREATE INDEX IF NOT EXISTS ix_name ON local_file_index_entries(NameLower);
        CREATE TABLE IF NOT EXISTS local_file_index_settings(
          SingletonId INTEGER PRIMARY KEY CHECK(SingletonId = 1),
          IgnoreRulesText TEXT NOT NULL,
          RespectGitignore INTEGER NOT NULL,
          UpdatedAtUtc TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS local_file_index_root_stats(
          RootPath TEXT PRIMARY KEY,
          IgnoredEntries INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE IF NOT EXISTS local_file_index_removed_roots(
          RootPath TEXT PRIMARY KEY,
          RemovedAtUtc TEXT NOT NULL);
        """;

    /// <summary>
    /// 忽略规则文本最大字符长度上限
    /// </summary>
    internal const int MaxIgnoreRulesLength = 65536;

    /// <summary>
    /// 每个主目录的写门控和增量数据库
    /// </summary>
    private readonly ConcurrentDictionary<string, Lazy<SqliteDatabase>> managed = new();

    /// <summary>
    /// 防止同一目录并发扫描
    /// </summary>
    private readonly ConcurrentDictionary<string, byte> scanning = new();

    /// <summary>
    /// 缓存按主目录隔离的只读快照
    /// </summary>
    private readonly ConcurrentDictionary<string, SqliteDatabase> copies = new();

    /// <summary>
    /// 防止刷新快照时仍有同一主目录的查询使用旧文件
    /// </summary>
    private readonly ConcurrentDictionary<string, SemaphoreSlim> readers = new();

    /// <summary>
    /// 获取宿主机索引位置
    /// </summary>
    /// <param name="home">账号主目录</param>
    /// <returns>宿主机只读索引数据库路径</returns>
    private static string Source(string home) => Path.Combine(home, ".harbor", "local-file-index.db");

    /// <summary>
    /// 以严格只读模式原地打开现有宿主机索引数据库而不复制大文件或修改 WAL
    /// </summary>
    /// <param name="home">账号主目录</param>
    /// <returns>只读索引数据库实例</returns>
    private SqliteDatabase Snapshot(string home) =>
        copies.GetOrAdd(home, _ => new SqliteDatabase(Source(home), busyTimeoutMs: 5000, readOnly: true));

    /// <summary>
    /// 计算主目录对应的内核增量索引数据库文件路径
    /// </summary>
    /// <param name="home">账号主目录</param>
    /// <returns>增量索引数据库绝对路径</returns>
    private string OverlayPath(string home)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(home)));
        return Path.Combine(options.DataDirectory, "indexes", hash + ".db");
    }

    /// <summary>
    /// 确保增量索引库具备全部表结构
    /// </summary>
    /// <param name="tx">写事务</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步任务</returns>
    private static Task EnsureOverlaySchemaAsync(SqliteWriteSession tx, CancellationToken ct) =>
        tx.ExecuteAsync(Schema, cancellationToken: ct);

    /// <summary>
    /// 通过只读查询合并快照与本地增量数据
    /// </summary>
    /// <typeparam name="T">泛型数据类型</typeparam>
    /// <param name="homePath">账号主目录绝对路径</param>
    /// <param name="sql">参数化查询语句</param>
    /// <param name="map">数据行映射函数</param>
    /// <param name="bind">查询参数绑定器</param>
    /// <returns>查询结果集合</returns>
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
            var hasRemovedTable = false;
            if (local != null)
            {
                hasRemovedTable = await local.QueryScalarInt64Async(
                    "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='local_file_index_removed_roots'") > 0;
            }
            var attach = snapshot != null && local != null;
            var prefix = attach ? "ATTACH DATABASE $uri AS original; " : "";
            var entries = local == null ? "main.local_file_index_entries" :
                "(SELECT * FROM main.local_file_index_entries e WHERE NOT EXISTS (SELECT 1 FROM main.local_file_index_roots r WHERE r.ScanGeneration>e.ScanGeneration AND substr(e.Path,1,length(r.RootPath)+1)=r.RootPath||'/'))";
            var roots = "main.local_file_index_roots";
            if (attach)
            {
                var removedEntryClause = hasRemovedTable
                    ? " AND NOT EXISTS (SELECT 1 FROM main.local_file_index_removed_roots d WHERE o.Path=d.RootPath OR substr(o.Path,1,length(d.RootPath)+1)=d.RootPath||'/')"
                    : "";
                var removedRootClause = hasRemovedTable
                    ? " AND NOT EXISTS (SELECT 1 FROM main.local_file_index_removed_roots d WHERE o.RootPath=d.RootPath)"
                    : "";
                entries = $"(SELECT * FROM {entries} UNION ALL SELECT * FROM original.local_file_index_entries o WHERE NOT EXISTS (SELECT 1 FROM main.local_file_index_roots r WHERE substr(o.Path,1,length(r.RootPath)+1)=r.RootPath||'/'){removedEntryClause})";
                roots = $"(SELECT * FROM main.local_file_index_roots UNION ALL SELECT * FROM original.local_file_index_roots o WHERE NOT EXISTS (SELECT 1 FROM main.local_file_index_roots m WHERE m.RootPath=o.RootPath){removedRootClause})";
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
    /// 读取指定主目录当前的索引忽略规则配置
    /// </summary>
    /// <param name="homePath">账号主目录绝对路径</param>
    /// <returns>规则文本与是否遵循目录内 .gitignore 的元组</returns>
    internal async Task<(string IgnoreRules, bool RespectGitignore)> GetIgnoreSettingsAsync(string homePath)
    {
        Restore(homePath);
        var local = managed.GetValueOrDefault(homePath)?.Value;
        if (local == null)
        {
            return (GitIgnoreMatcher.DefaultIgnoreRulesText, true);
        }

        try
        {
            var hasSettings = await local.QueryScalarInt64Async(
                "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='local_file_index_settings'") > 0;
            if (!hasSettings)
            {
                return (GitIgnoreMatcher.DefaultIgnoreRulesText, true);
            }

            var rows = await local.QueryListAsync(
                "SELECT IgnoreRulesText, RespectGitignore FROM local_file_index_settings WHERE SingletonId=1",
                r => (Rules: r.GetString(0), Respect: r.GetBoolean(1)));
            return rows.Count > 0 ? rows[0] : (GitIgnoreMatcher.DefaultIgnoreRulesText, true);
        }
        catch (SqliteException)
        {
            return (GitIgnoreMatcher.DefaultIgnoreRulesText, true);
        }
    }

    /// <summary>
    /// 持久化忽略规则配置并立即清理增量索引中已命中的忽略条目
    /// </summary>
    /// <param name="homePath">账号主目录绝对路径</param>
    /// <param name="ignoreRules">多行 .gitignore 风格规则</param>
    /// <param name="respectGitignore">是否同时读取目录内 .gitignore/.harborignore</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步任务</returns>
    internal async Task SaveIgnoreSettingsAsync(
        string homePath,
        string ignoreRules,
        bool respectGitignore,
        CancellationToken ct = default)
    {
        var normalized = (ignoreRules ?? "").Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        if (normalized.Length > MaxIgnoreRulesLength)
        {
            throw new HostBridgeException(400, "file_invalid", "忽略规则长度超出上限");
        }

        var matcher = GitIgnoreMatcher.Parse(normalized);
        var database = Overlay(homePath);
        var now = DateTimeOffset.UtcNow.ToString("O");
        await database.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            await EnsureOverlaySchemaAsync(tx, token);
            await tx.ExecuteAsync("""
                INSERT INTO local_file_index_settings(SingletonId, IgnoreRulesText, RespectGitignore, UpdatedAtUtc)
                VALUES(1, $rules, $respect, $now)
                ON CONFLICT(SingletonId) DO UPDATE SET
                    IgnoreRulesText=$rules, RespectGitignore=$respect, UpdatedAtUtc=$now
                """, p =>
            {
                p.AddWithValue("$rules", normalized);
                p.AddWithValue("$respect", respectGitignore);
                p.AddWithValue("$now", now);
            }, token);
        }, ct);

        var roots = await database.QueryListAsync(
            "SELECT RootPath FROM local_file_index_roots",
            r => r.GetString(0),
            cancellationToken: ct);
        var toDelete = new List<long>();
        foreach (var root in roots)
        {
            var prefix = root.TrimEnd('/') + "/";
            var rows = await database.QueryListAsync(
                "SELECT Id, Path, EntryKind FROM local_file_index_entries WHERE substr(Path,1,length($prefix))=$prefix",
                r => (Id: r.GetInt64(0), Path: r.GetString(1), Kind: r.GetString(2)),
                p => p.AddWithValue("$prefix", prefix),
                ct);
            foreach (var row in rows)
            {
                var rel = RelativeToRoot(root, row.Path);
                if (matcher.IsIgnored(rel, row.Kind == "directory"))
                {
                    toDelete.Add(row.Id);
                }
            }
        }

        if (toDelete.Count > 0)
        {
            await database.ExecuteInWriteTransactionAsync(async (tx, token) =>
            {
                foreach (var id in toDelete)
                {
                    await tx.ExecuteAsync(
                        "DELETE FROM local_file_index_entries WHERE Id=$id",
                        p => p.AddWithValue("$id", id),
                        token);
                }
            }, ct);
        }
    }

    /// <summary>
    /// 移除指定已登记索引根目录并屏蔽只读宿主机索引中的同路径条目
    /// </summary>
    /// <param name="homePath">账号主目录绝对路径</param>
    /// <param name="rootPath">待移除根目录绝对路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步任务</returns>
    internal async Task RemoveRootAsync(string homePath, string rootPath, CancellationToken ct = default)
    {
        var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath));
        var prefix = normalized.TrimEnd('/') + "/";
        var now = DateTimeOffset.UtcNow.ToString("O");
        var database = Overlay(homePath);
        await database.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            await EnsureOverlaySchemaAsync(tx, token);
            await tx.ExecuteAsync(
                "DELETE FROM local_file_index_roots WHERE RootPath=$root",
                p => p.AddWithValue("$root", normalized),
                token);
            await tx.ExecuteAsync(
                "DELETE FROM local_file_index_root_stats WHERE RootPath=$root",
                p => p.AddWithValue("$root", normalized),
                token);
            await tx.ExecuteAsync(
                "DELETE FROM local_file_index_entries WHERE Path=$root OR substr(Path,1,length($prefix))=$prefix",
                p =>
                {
                    p.AddWithValue("$root", normalized);
                    p.AddWithValue("$prefix", prefix);
                },
                token);
            await tx.ExecuteAsync("""
                INSERT INTO local_file_index_removed_roots(RootPath, RemovedAtUtc)
                VALUES($root, $now)
                ON CONFLICT(RootPath) DO UPDATE SET RemovedAtUtc=$now
                """, p =>
            {
                p.AddWithValue("$root", normalized);
                p.AddWithValue("$now", now);
            }, token);
        }, ct);
    }

    /// <summary>
    /// 返回可见根目录、扫描进度与忽略规则配置
    /// </summary>
    /// <param name="homePath">账号主目录绝对路径</param>
    /// <returns>索引状态 JSON 对象</returns>
    internal async Task<JsonObject> GetStatus(string homePath)
    {
        var (ignoreRules, respectGitignore) = await GetIgnoreSettingsAsync(homePath);
        var ignoredByRoot = await LoadIgnoredStatsAsync(homePath);
        var roots = await QueryIndex(homePath, """
            SELECT RootPath,Status,WatchEnabled,TotalFiles,TotalDirectories,TotalSizeBytes,
                   LastScanStartedAtUtc,LastScanCompletedAtUtc,LastError FROM {roots}
            """, r =>
        {
            var rootPath = r.GetString(0);
            ignoredByRoot.TryGetValue(rootPath, out var ignoredEntries);
            return new JsonObject
            {
                ["rootPath"] = rootPath, ["status"] = r.GetString(1), ["watchEnabled"] = r.GetBoolean(2),
                ["totalFiles"] = r.GetInt64(3), ["totalDirectories"] = r.GetInt64(4), ["totalSizeBytes"] = r.GetInt64(5),
                ["lastScanStartedAt"] = r.GetNullableString(6), ["lastScanCompletedAt"] = r.GetNullableString(7),
                ["lastError"] = r.GetNullableString(8), ["ignoredEntries"] = ignoredEntries
            };
        });
        var overlayFile = new FileInfo(OverlayPath(homePath));
        var sourceFile = new FileInfo(Source(homePath));
        var displayFile = overlayFile.Exists ? overlayFile : sourceFile;
        return new()
        {
            ["databasePath"] = sourceFile.Exists ? sourceFile.FullName : displayFile.FullName,
            ["databaseBytes"] = sourceFile.Exists ? sourceFile.Length : (displayFile.Exists ? displayFile.Length : 0),
            ["totalEntries"] = (await QueryIndex(homePath, "SELECT count(*) FROM {entries}", r => r.GetInt64(0))).FirstOrDefault(),
            ["scanningCount"] = scanning.ContainsKey(homePath) ? 1 : 0,
            ["ignoreRules"] = ignoreRules,
            ["defaultIgnoreRules"] = GitIgnoreMatcher.DefaultIgnoreRulesText,
            ["respectGitignore"] = respectGitignore,
            ["roots"] = new JsonArray(roots.ToArray())
        };
    }

    /// <summary>
    /// 从增量库独立统计表读取各根目录最近一次忽略条目数
    /// </summary>
    /// <param name="homePath">账号主目录</param>
    /// <returns>根目录与忽略条目数字典</returns>
    private async Task<Dictionary<string, long>> LoadIgnoredStatsAsync(string homePath)
    {
        var local = managed.GetValueOrDefault(homePath)?.Value;
        if (local == null)
        {
            return [];
        }

        try
        {
            var exists = await local.QueryScalarInt64Async(
                "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='local_file_index_root_stats'") > 0;
            if (!exists)
            {
                return [];
            }

            var rows = await local.QueryListAsync(
                "SELECT RootPath, IgnoredEntries FROM local_file_index_root_stats",
                r => (Root: r.GetString(0), Ignored: r.GetInt64(1)));
            return rows.ToDictionary(x => x.Root, x => x.Ignored, StringComparer.Ordinal);
        }
        catch (SqliteException)
        {
            return [];
        }
    }

    /// <summary>
    /// 批量读取当前页条目的递归统计
    /// </summary>
    /// <param name="homePath">账号主目录绝对路径</param>
    /// <param name="paths">目标路径列表</param>
    /// <returns>路径与递归统计映射</returns>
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
    /// <returns>是否已建立索引</returns>
    internal async Task<bool> Indexed(string home, string path) =>
        (await QueryIndex(home, "SELECT RootPath FROM {roots}", row => row.GetString(0))).Any(root => CoreApi.Within(root, path));

    /// <summary>
    /// 根据名称、元数据与排序参数筛选索引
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
    /// <param name="sortBy">排序字段</param>
    /// <param name="sortOrder">排序方向</param>
    /// <returns>检索结果 JSON 对象</returns>
    internal async Task<JsonObject> Search(string homePath, string query, string? rootPath, string? entryKind,
        string? extension, long? minBytes, long? maxBytes, bool showHidden, int page, int pageSize,
        string? sortBy = null, string? sortOrder = null)
    {
        var effectiveRoot = (rootPath ?? homePath).TrimEnd('/');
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
        var desc = string.Equals(sortOrder, "desc", StringComparison.OrdinalIgnoreCase);
        var orderClause = sortBy switch
        {
            "size" or "sizeBytes" => $"EntryKind = 'directory' DESC, SizeBytes {(desc ? "DESC" : "ASC")}, NameLower ASC, Path ASC",
            "kind" or "type" => $"EntryKind = 'directory' DESC, lower(ltrim(coalesce(Extension,''),'.')) {(desc ? "DESC" : "ASC")}, NameLower ASC, Path ASC",
            "modified" or "modifiedAt" => $"EntryKind = 'directory' DESC, ModifiedAtUtc {(desc ? "DESC" : "ASC")}, NameLower ASC, Path ASC",
            _ => $"EntryKind = 'directory' DESC, NameLower {(desc ? "DESC" : "ASC")}, Path ASC"
        };
        void Bind(SqliteParameterCollection p)
        {
            p.AddWithValue("$query", query.ToLowerInvariant());
            p.AddWithValue("$root", effectiveRoot + "/");
            p.AddWithValue("$kind", entryKind ?? "");
            p.AddWithValue("$ext", extension?.TrimStart('.').ToLowerInvariant() ?? "");
            p.AddWithValue("$hidden", showHidden);
            p.AddWithValue("$min", minBytes ?? 0);
            p.AddWithValue("$max", maxBytes ?? long.MaxValue);
        }
        var (ignoreRules, _) = await GetIgnoreSettingsAsync(homePath);
        var matcher = GitIgnoreMatcher.Parse(ignoreRules);
        var total = await QueryIndex(homePath, "SELECT count(*) " + filter, r => r.GetInt64(0), Bind);
        var items = await QueryIndex(homePath, """
            SELECT Path,ParentPath,Name,Extension,EntryKind,SizeBytes,RecursiveFileCount,RecursiveDirectoryCount,
                   UnixMode,ModeText,OwnerName,GroupName,IsHidden,IsReadOnly,SymlinkTarget,ModifiedAtUtc
            """ + " " + filter + $" ORDER BY {orderClause} LIMIT $limit OFFSET $offset", r => new JsonObject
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
        var visibleItems = items.Where(item =>
        {
            var rel = RelativeToRoot(effectiveRoot, item["path"]!.ToString());
            return !matcher.IsIgnored(rel, item["entryKind"]!.ToString() == "directory");
        }).ToArray();
        return new() { ["query"] = query, ["rootPath"] = rootPath, ["items"] = new JsonArray(visibleItems),
            ["total"] = total.FirstOrDefault(), ["page"] = page, ["pageSize"] = pageSize };
    }

    /// <summary>
    /// 获取内核专用的可写索引
    /// </summary>
    /// <param name="home">账号主目录</param>
    /// <returns>可写增量索引数据库</returns>
    private SqliteDatabase Overlay(string home) =>
        managed.GetOrAdd(home, _ => new Lazy<SqliteDatabase>(() => new SqliteDatabase(OverlayPath(home)))).Value;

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
        if (File.Exists(OverlayPath(home)))
        {
            Overlay(home);
        }
    }

    /// <summary>
    /// 计算条目相对于扫描根目录的正斜杠路径
    /// </summary>
    /// <param name="root">扫描根目录</param>
    /// <param name="fullPath">条目绝对路径</param>
    /// <returns>相对路径</returns>
    private static string RelativeToRoot(string root, string fullPath)
    {
        var prefix = root.TrimEnd('/') + "/";
        return fullPath.StartsWith(prefix, StringComparison.Ordinal)
            ? fullPath[prefix.Length..]
            : Path.GetFileName(fullPath);
    }

    /// <summary>
    /// 仅在显式请求时启动不跟随链接且遵循忽略规则的递归扫描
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
            var (ignoreRules, respectGitignore) = await GetIgnoreSettingsAsync(homePath);
            var rootMatcher = GitIgnoreMatcher.Parse(ignoreRules);
            var database = Overlay(homePath);
            var started = DateTimeOffset.UtcNow;
            var generation = started.ToUnixTimeMilliseconds();
            var normalizedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath));
            var prefix = normalizedRoot.TrimEnd('/') + "/";
            await database.ExecuteInWriteTransactionAsync(async (tx, token) =>
            {
                await EnsureOverlaySchemaAsync(tx, token);
                await tx.ExecuteAsync(
                    "DELETE FROM local_file_index_removed_roots WHERE RootPath=$root",
                    p => p.AddWithValue("$root", normalizedRoot),
                    token);
                var totals = await ScanDirectory(
                    tx,
                    homePath,
                    normalizedRoot,
                    normalizedRoot,
                    rootMatcher,
                    respectGitignore,
                    generation,
                    token);
                await tx.ExecuteAsync(
                    "DELETE FROM local_file_index_entries WHERE (Path=$root OR substr(Path,1,length($prefix))=$prefix) AND ScanGeneration<$gen",
                    p =>
                    {
                        p.AddWithValue("$root", normalizedRoot);
                        p.AddWithValue("$prefix", prefix);
                        p.AddWithValue("$gen", generation);
                    },
                    token);
                await tx.ExecuteAsync("""
                    INSERT INTO local_file_index_roots(RootPath,Status,WatchEnabled,TotalFiles,TotalDirectories,
                         TotalSizeBytes,LastScanStartedAtUtc,LastScanCompletedAtUtc,ScanGeneration)
                    VALUES($root,'ready',0,$files,$dirs,$bytes,$start,$end,$gen)
                    ON CONFLICT(RootPath) DO UPDATE SET Status='ready', TotalFiles=$files, TotalDirectories=$dirs,
                        TotalSizeBytes=$bytes,LastScanStartedAtUtc=$start,LastScanCompletedAtUtc=$end,ScanGeneration=$gen
                    """, p =>
                {
                    p.AddWithValue("$root", normalizedRoot);
                    p.AddWithValue("$files", totals.Files);
                    p.AddWithValue("$dirs", totals.Dirs);
                    p.AddWithValue("$bytes", totals.Size);
                    p.AddWithValue("$start", started.ToString("O"));
                    p.AddWithValue("$end", DateTimeOffset.UtcNow.ToString("O"));
                    p.AddWithValue("$gen", generation);
                }, token);
                await tx.ExecuteAsync("""
                    INSERT INTO local_file_index_root_stats(RootPath, IgnoredEntries)
                    VALUES($root, $ignored)
                    ON CONFLICT(RootPath) DO UPDATE SET IgnoredEntries=$ignored
                    """, p =>
                {
                    p.AddWithValue("$root", normalizedRoot);
                    p.AddWithValue("$ignored", totals.Ignored);
                }, token);
            }, ct);
            var source = Source(homePath);
            if (CoreApi.Within(homePath, normalizedRoot) && !File.Exists(source) && new DirectoryInfo(Path.GetDirectoryName(source)!).LinkTarget == null)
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
    /// 先统计未被忽略的子目录再写入父条目的累计大小
    /// </summary>
    /// <param name="tx">写事务</param>
    /// <param name="home">账号主目录</param>
    /// <param name="scanRoot">本轮扫描根目录</param>
    /// <param name="path">当前扫描目录</param>
    /// <param name="matcher">父级忽略规则匹配器</param>
    /// <param name="respectGitignore">是否读取目录内 .gitignore/.harborignore</param>
    /// <param name="generation">本轮扫描代次</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>目录大小、文件数、目录数、直属项数与忽略条目数</returns>
    private static async Task<(long Size, long Files, long Dirs, int Count, long Ignored)> ScanDirectory(
        SqliteWriteSession tx,
        string home,
        string scanRoot,
        string path,
        GitIgnoreMatcher matcher,
        bool respectGitignore,
        long generation,
        CancellationToken ct)
    {
        var activeMatcher = matcher.ExtendForDirectory(
            path,
            path == scanRoot ? "" : RelativeToRoot(scanRoot, path),
            respectGitignore);
        var sourceIndexPath = Source(home);
        long size = 0, files = 0, dirs = 0, ignored = 0;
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
                var rel = RelativeToRoot(scanRoot, item.Path);
                if (item.Path == sourceIndexPath || activeMatcher.IsIgnored(rel, directory))
                {
                    ignored++;
                    continue;
                }

                var child = directory
                    ? await ScanDirectory(tx, home, scanRoot, item.Path, activeMatcher, respectGitignore, generation, ct)
                    : (Size: item.SizeBytes, Files: item.EntryKind == "file" ? 1L : 0, Dirs: 0L, Count: 0, Ignored: 0L);
                size += child.Size;
                files += child.Files;
                dirs += child.Dirs + (directory ? 1 : 0);
                ignored += child.Ignored;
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
                return (size, files, dirs, count, ignored);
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
