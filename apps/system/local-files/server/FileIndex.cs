using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using System.Text;
using static Harbor.Files.Server.HostLocalFileExecutor;

namespace Harbor.Files.Server;

/// <summary>
/// 合并账号私有索引和只读历史索引, 所有变更仅提交到主库
/// </summary>
internal sealed partial class FileIndex : IDisposable
{
    /// <summary>
    /// 索引连接
    /// </summary>
    private readonly SqliteConnection db;

    /// <summary>
    /// 用户目录
    /// </summary>
    private readonly string home;

    /// <summary>
    /// 私有库文件
    /// </summary>
    private readonly string database;

    /// <summary>
    /// 当前文件访问边界
    /// </summary>
    private readonly HostLocalFileExecutor files;

    /// <summary>
    /// 可见路径前缀
    /// </summary>
    private readonly string prefix;

    /// <summary>
    /// 是否挂载了历史设置表
    /// </summary>
    private readonly bool legacySettings;

    /// <summary>
    /// 按用户和主目录隔离库文件, 建立只读合并视图
    /// </summary>
    /// <param name="account">账号标识</param>
    /// <param name="directory">主目录</param>
    /// <param name="executor">路径校验器</param>
    /// <param name="sudo">有效提权状态</param>
    internal FileIndex(long account, string directory, HostLocalFileExecutor executor, bool sudo)
    {
        files = executor;
        home = directory;
        prefix = sudo ? "/" : home + "/";
        var folder = Directory.CreateDirectory(Path.Combine(Program.DataDirectory, "indexes"));
        var key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(home)));
        database = Path.Combine(folder.FullName, $"{account}-{key}.db");
        db = (SqliteConnection)SqliteFactory.Instance.CreateConnection();
        try
        {
            db.ConnectionString = new SqliteConnectionStringBuilder { DataSource = new Uri(database).AbsoluteUri, Pooling = false }.ConnectionString;
            db.Open();
            Execute("PRAGMA trusted_schema=OFF; PRAGMA journal_mode=WAL;" + Schema);
            var attached = Attach();
            legacySettings = attached && Count("SELECT count(*) FROM original.sqlite_master WHERE type='table' AND name='local_file_index_settings'") > 0;
            var fallback = attached ? """
                UNION ALL SELECT o.* FROM original.local_file_index_entries o
                WHERE NOT EXISTS (SELECT 1 FROM main.local_file_index_roots r
                    WHERE substr(o.Path,1,length(rtrim(r.RootPath,'/'))+1)=rtrim(r.RootPath,'/')||'/')
                AND NOT EXISTS (SELECT 1 FROM main.local_file_index_removed_roots d
                    WHERE o.Path=d.RootPath OR substr(o.Path,1,length(rtrim(d.RootPath,'/'))+1)=rtrim(d.RootPath,'/')||'/')
                AND NOT EXISTS (SELECT 1 FROM main.local_file_index_entries e WHERE e.Path=o.Path)
                """ : "";
            var roots = attached ? """
                UNION ALL SELECT o.* FROM original.local_file_index_roots o
                WHERE NOT EXISTS (SELECT 1 FROM main.local_file_index_roots r WHERE r.RootPath=o.RootPath)
                AND NOT EXISTS (SELECT 1 FROM main.local_file_index_removed_roots d WHERE d.RootPath=o.RootPath)
                """ : "";
            Execute($"""
                CREATE TEMP VIEW entries AS SELECT * FROM main.local_file_index_entries {fallback};
                CREATE TEMP VIEW roots AS SELECT * FROM main.local_file_index_roots {roots};
                """);
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 仅以不可变只读方式附加原始文件, 禁止创建旁路日志
    /// </summary>
    /// <returns>历史表结构是否兼容</returns>
    private bool Attach()
    {
        try
        {
            using var node = Existing(Path.Combine(home, ".harbor", "local-file-index.db"));
            if (node is not { Regular: true, Stat.Links: 1 })
            {
                return false;
            }
            Execute("ATTACH DATABASE $p0 AS original", "file:" + node.Reference + "?mode=ro&immutable=1");
            return Count("SELECT count(*) FROM original.sqlite_master WHERE type='table' AND name IN ('local_file_index_roots','local_file_index_entries')") == 2
                && Count("SELECT count(*) FROM pragma_table_info('local_file_index_entries','original')") == 21
                && Count("SELECT count(*) FROM pragma_table_info('local_file_index_roots','original')") == 11;
        }
        catch (Exception ex) when (ex is FileFault or SqliteException or IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// 创建参数化查询
    /// </summary>
    /// <param name="sql">固定查询模板</param>
    /// <param name="values">绑定参数</param>
    /// <returns>数据库命令</returns>
    private SqliteCommand Command(string sql, params object[] values)
    {
        var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        for (var i = 0; i < values.Length; i++)
        {
            cmd.Parameters.AddWithValue("$p" + i, values[i]);
        }
        return cmd;
    }

    /// <summary>
    /// 执行非查询命令
    /// </summary>
    /// <param name="sql">语句模板</param>
    /// <param name="values">绑定参数</param>
    private void Execute(string sql, params object[] values)
    {
        using var cmd = Command(sql, values);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// 读取聚合数量
    /// </summary>
    /// <param name="sql">查询模板</param>
    /// <param name="values">绑定参数</param>
    /// <returns>结果数</returns>
    private long Count(string sql, params object[] values)
    {
        using var cmd = Command(sql, values);
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    /// <summary>
    /// 判断当前目录是否位于已扫描的根下
    /// </summary>
    /// <param name="path">目录路径</param>
    /// <returns>是否命中索引</returns>
    internal bool Indexed(string path) =>
        Count("SELECT count(*) FROM roots WHERE RootPath=$p0 OR instr($p0,rtrim(RootPath,'/')||'/')=1", path) > 0;

    /// <summary>
    /// 按批次补齐递归统计, 根统计优先
    /// </summary>
    /// <param name="items">已校验条目</param>
    internal void Enrich(HostFileEntryItem[] items)
    {
        var stats = Sizes(items.Select(i => i.Path));
        for (var i = 0; i < items.Length; i++)
        {
            var entry = items[i];
            if (stats.TryGetValue(entry.Path, out var s))
            {
                items[i] = entry with { SizeIndexed = true, SizeBytes = entry.EntryKind == "directory" ? s.Size : entry.SizeBytes,
                    RecursiveFileCount = s.Files, RecursiveDirectoryCount = s.Dirs };
            }
        }
    }

    /// <summary>
    /// 取条目大小和递归计数
    /// </summary>
    /// <param name="paths">规范路径集合</param>
    /// <returns>路径到统计量的映射</returns>
    private Dictionary<string, (long Size, long Files, long Dirs)> Sizes(IEnumerable<string> paths)
    {
        var result = new Dictionary<string, (long, long, long)>();
        foreach (var group in paths.Distinct().Chunk(400))
        {
            var keys = string.Join(",", group.Select((_, i) => "$p" + i));
            using var cmd = Command($"""
                SELECT Path,SizeBytes,ifnull(RecursiveFileCount,0),ifnull(RecursiveDirectoryCount,0) FROM entries WHERE Path IN ({keys})
                UNION ALL SELECT RootPath,TotalSizeBytes,TotalFiles,TotalDirectories FROM roots WHERE RootPath IN ({keys})
                """, group);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                result[reader.GetString(0)] = (reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3));
            }
        }
        return result;
    }

    /// <summary>
    /// 读取私有设置, 未配置时采用历史值或默认规则
    /// </summary>
    /// <returns>忽略文本及局部规则开关</returns>
    private (string Rules, bool Respect) Settings()
    {
        var sql = "SELECT IgnoreRulesText,RespectGitignore FROM local_file_index_settings WHERE SingletonId=1";
        using var cmd = Command(sql + (legacySettings ? " UNION ALL " + sql.Replace("FROM ", "FROM original.") : ""));
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? (reader.GetString(0), reader.GetBoolean(1)) : (GitIgnoreMatcher.DefaultIgnoreRulesText, true);
    }

    /// <summary>
    /// 仅返回当前边界可见的根和统计信息
    /// </summary>
    /// <returns>索引状态</returns>
    private JsonObject Status()
    {
        var settings = Settings();
        var roots = new JsonArray();
        using var cmd = Command("""
            SELECT r.RootPath,Status,WatchEnabled,TotalFiles,TotalDirectories,TotalSizeBytes,LastScanStartedAtUtc,
                LastScanCompletedAtUtc,LastError,ifnull(s.IgnoredEntries,0)
            FROM roots r LEFT JOIN main.local_file_index_root_stats s ON r.RootPath=s.RootPath
            WHERE r.RootPath=$p0 OR instr(r.RootPath,$p1)=1 ORDER BY r.RootPath
            """, home, prefix);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            roots.Add((JsonNode)new JsonObject
            {
                ["rootPath"] = reader.GetString(0), ["status"] = reader.GetString(1), ["watchEnabled"] = reader.GetBoolean(2),
                ["totalFiles"] = reader.GetInt64(3), ["totalDirectories"] = reader.GetInt64(4), ["totalSizeBytes"] = reader.GetInt64(5),
                ["lastScanStartedAt"] = reader.IsDBNull(6) ? null : reader.GetString(6),
                ["lastScanCompletedAt"] = reader.IsDBNull(7) ? null : reader.GetString(7),
                ["lastError"] = reader.IsDBNull(8) ? null : reader.GetString(8), ["ignoredEntries"] = reader.GetInt64(9)
            });
        }
        return new()
        {
            ["databasePath"] = database, ["databaseBytes"] = new FileInfo(database).Length,
            ["totalEntries"] = Count("SELECT count(*) FROM entries WHERE instr(Path,$p0)=1", prefix),
            ["scanningCount"] = 0, ["roots"] = roots, ["ignoreRules"] = settings.Rules,
            ["respectGitignore"] = settings.Respect, ["defaultIgnoreRules"] = GitIgnoreMatcher.DefaultIgnoreRulesText
        };
    }

    /// <summary>
    /// 处理索引管理及服务调用
    /// </summary>
    /// <param name="api">请求参数</param>
    /// <param name="action">路由操作</param>
    /// <param name="ct">取消信号</param>
    /// <returns>响应数据</returns>
    internal JsonObject Run(FileApi api, string action, CancellationToken ct)
    {
        var fallback = prefix == "/" && action is "search" or "index/search" ? "/" : home;
        var root = files.Check(api.Value("rootPath") ?? api.Value("path") ?? fallback, false);
        switch (action)
        {
            case "index/status":
                return Status();
            case "index/sizes":
                var stats = Sizes(api.Strings("paths").Select(p => files.Check(p, false)));
                var items = new JsonArray();
                var sizes = new JsonObject();
                foreach (var (path, stat) in stats)
                {
                    var item = new JsonObject { ["path"] = path, ["sizeBytes"] = stat.Size, ["sizeIndexed"] = true,
                        ["recursiveFileCount"] = stat.Files, ["recursiveDirectoryCount"] = stat.Dirs };
                    items.Add((JsonNode)item);
                    sizes[path] = item.DeepClone();
                }
                return new() { ["items"] = items, ["sizes"] = sizes };
            case "search" or "index/search":
                return Search(api, root);
            case "index/ignore-rules":
                var rules = api.Require("ignoreRules");
                if (rules.Length > 65536)
                {
                    throw new JsonException();
                }
                Execute("INSERT OR REPLACE INTO main.local_file_index_settings VALUES(1,$p0,$p1,$p2)",
                    rules, api.Value("respectGitignore") != "false", DateTimeOffset.UtcNow.ToString("O"));
                return Status();
            case "index/roots":
                api.Require("rootPath");
                Execute("BEGIN IMMEDIATE");
                Clear(root);
                Execute("INSERT OR REPLACE INTO main.local_file_index_removed_roots VALUES($p0,$p1)", root, DateTimeOffset.UtcNow.ToString("O"));
                Execute("COMMIT");
                MonitorRoot(root, false);
                return new() { ["removed"] = true };
            default:
                Scan(root, api.Flag("watchEnabled"), ct);
                return Status()["roots"]!.AsArray().First(r => r!["rootPath"]!.ToString() == root)!.AsObject();
        }
    }

    /// <summary>
    /// 清空当前根的旧数据
    /// </summary>
    /// <param name="root">规范根目录</param>
    private void Clear(string root)
    {
        Execute("""
            DELETE FROM main.local_file_index_entries WHERE instr(Path,$p1)=1;
            DELETE FROM main.local_file_index_root_stats WHERE RootPath=$p0;
            DELETE FROM main.local_file_index_roots WHERE RootPath=$p0;
            """, root, root.TrimEnd('/') + "/");
    }

    /// <summary>
    /// 事务内替换整棵子树, 失败时回滚到上一次成功的扫描
    /// </summary>
    /// <param name="root">扫描目录</param>
    /// <param name="watch">监控偏好</param>
    /// <param name="ct">取消信号</param>
    /// <param name="refresh">是否仅刷新仍在监听的目录</param>
    private void Scan(string root, bool watch, CancellationToken ct, bool refresh = false)
    {
        using var pinned = PinDirectory(root);
        Execute("BEGIN IMMEDIATE");
        try
        {
            if (refresh && Count("SELECT count(*) FROM main.local_file_index_roots WHERE RootPath=$p0 AND WatchEnabled=1", root) == 0)
            {
                Execute("ROLLBACK");
                MonitorRoot(root, false);
                return;
            }
            var monitor = MonitorRoot(root, watch);
            watch = monitor != null;
            if (monitor != null)
            {
                Interlocked.Exchange(ref monitor.Dirty, 0);
            }
            var start = DateTimeOffset.UtcNow;
            var settings = Settings();
            Clear(root);
            Execute("DELETE FROM main.local_file_index_removed_roots WHERE RootPath=$p0", root);
            var totals = ScanDirectory(root, root, GitIgnoreMatcher.Parse(settings.Rules), settings.Respect, start.Ticks, ct);
            Execute("""
                INSERT INTO main.local_file_index_roots VALUES(NULL,$p0,'ready',$p1,$p2,$p3,$p4,$p5,$p6,NULL,$p7);
                INSERT INTO main.local_file_index_root_stats VALUES($p0,$p8);
                """, root, watch, totals.Files, totals.Dirs, totals.Size, start.ToString("O"),
                DateTimeOffset.UtcNow.ToString("O"), start.Ticks, totals.Ignored);
            Execute("COMMIT");
        }
        catch
        {
            Execute("ROLLBACK");
            MonitorRoot(root, false);
            throw;
        }
    }

    /// <summary>
    /// 后序统计目录并写入路径记录
    /// </summary>
    /// <param name="root">扫描根</param>
    /// <param name="path">当前目录</param>
    /// <param name="parent">继承规则</param>
    /// <param name="respect">是否读取局部规则</param>
    /// <param name="generation">扫描代次</param>
    /// <param name="ct">取消信号</param>
    /// <returns>子树统计</returns>
    private (long Size, long Files, long Dirs, int Count, long Ignored) ScanDirectory(
        string root, string path, GitIgnoreMatcher parent, bool respect, long generation, CancellationToken ct)
    {
        var matcher = parent.ExtendForDirectory(path, path == root ? "" : Path.GetRelativePath(root, path), respect);
        long size = 0, fileCount = 0, dirs = 0, ignored = 0;
        var count = 0;
        foreach (var item in files.Children(path))
        {
            ct.ThrowIfCancellationRequested();
            var dir = item.EntryKind == "directory";
            if (item.Path is "/proc" or "/sys" or "/dev" || item.Path == Path.Combine(home, ".harbor", "local-file-index.db")
                || matcher.IsIgnored(Path.GetRelativePath(root, item.Path), dir))
            {
                ignored++;
                continue;
            }
            var child = dir ? ScanDirectory(root, item.Path, matcher, respect, generation, ct)
                : (Size: item.SizeBytes, Files: item.EntryKind == "file" ? 1L : 0, Dirs: 0L, Count: 0, Ignored: 0L);
            size += child.Size;
            fileCount += child.Files;
            dirs += child.Dirs + (dir ? 1 : 0);
            ignored += child.Ignored;
            count++;
            Execute("""
                INSERT OR REPLACE INTO main.local_file_index_entries VALUES(NULL,$p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7,$p8,$p9,
                    $p10,$p11,$p12,$p13,$p14,$p15,$p16,$p17,$p18,$p19)
                """, item.Path, path, item.Name, item.Name.ToLowerInvariant(), item.Extension, item.EntryKind,
                child.Size, child.Count, child.Files, child.Dirs, item.UnixMode ?? 0, item.ModeText, item.OwnerName,
                item.GroupName, item.IsHidden, item.IsReadOnly, (object?)item.SymlinkTarget ?? DBNull.Value,
                item.ModifiedAt.ToString("O"), DateTimeOffset.UtcNow.ToString("O"), generation);
        }
        return (size, fileCount, dirs, count, ignored);
    }

    /// <summary>
    /// 释放当前请求的数据库连接
    /// </summary>
    public void Dispose() => db.Dispose();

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
    /// 在目录边界内按名称和元数据分页搜索
    /// </summary>
    /// <param name="api">查询参数</param>
    /// <param name="root">已校验根目录</param>
    /// <returns>检索结果</returns>
    private JsonObject Search(FileApi api, string root)
    {
        var query = api.Value("query") ?? "";
        var sortBy = api.Value("sortBy");
        var sortOrder = api.Value("sortOrder");
        var effectiveRoot = root.TrimEnd('/');
        var filter = """
             FROM entries WHERE instr(NameLower,$query)>0 AND substr(Path,1,length($root))=$root
             AND ($hidden OR (IsHidden=0 AND instr(substr(Path,length($root)), '/.')=0))
             AND ($kind='' OR EntryKind=$kind) AND ($ext='' OR lower(ltrim(Extension,'.'))=$ext)
             AND SizeBytes BETWEEN $min AND $max
            """;
        var desc = string.Equals(sortOrder, "desc", StringComparison.OrdinalIgnoreCase);
        var orderClause = sortBy switch
        {
            "size" or "sizeBytes" => $"EntryKind = 'directory' DESC, SizeBytes {(desc ? "DESC" : "ASC")}, NameLower ASC, Path ASC",
            "kind" or "type" => $"EntryKind = 'directory' DESC, lower(ltrim(coalesce(Extension,''),'.')) {(desc ? "DESC" : "ASC")}, NameLower ASC, Path ASC",
            "modified" or "modifiedAt" => $"EntryKind = 'directory' DESC, ModifiedAtUtc {(desc ? "DESC" : "ASC")}, NameLower ASC, Path ASC",
            _ => $"EntryKind = 'directory' DESC, NameLower {(desc ? "DESC" : "ASC")}, Path ASC"
        };
        using var cmd = db.CreateCommand();
        var p = cmd.Parameters;
        p.AddWithValue("$query", query.ToLowerInvariant());
        p.AddWithValue("$root", effectiveRoot + "/");
        p.AddWithValue("$kind", api.Value("entryKind") ?? "");
        p.AddWithValue("$ext", api.Value("extension")?.TrimStart('.').ToLowerInvariant() ?? "");
        p.AddWithValue("$hidden", api.Flag("showHidden"));
        p.AddWithValue("$min", long.Parse(api.Value("minBytes") ?? "0"));
        p.AddWithValue("$max", long.Parse(api.Value("maxBytes") ?? long.MaxValue.ToString()));
        cmd.CommandText = "SELECT count(*) " + filter;
        var total = Convert.ToInt64(cmd.ExecuteScalar());
        cmd.CommandText = """
            SELECT Path,ParentPath,Name,Extension,EntryKind,SizeBytes,RecursiveFileCount,RecursiveDirectoryCount,
                   UnixMode,ModeText,OwnerName,GroupName,IsHidden,IsReadOnly,SymlinkTarget,ModifiedAtUtc
            """ + " " + filter + $" ORDER BY {orderClause} LIMIT $limit OFFSET $offset";
        p.AddWithValue("$limit", api.Limit);
        p.AddWithValue("$offset", (api.Page - 1L) * api.Limit);
        var items = new JsonArray();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var mode = r.IsDBNull(8) ? 0 : r.GetInt32(8);
            var ext = r.IsDBNull(3) ? "" : r.GetString(3);
            items.Add((JsonNode)new JsonObject
            {
                ["path"] = r.GetString(0), ["parentPath"] = r.GetString(1), ["name"] = r.GetString(2),
                ["extension"] = ext, ["entryKind"] = r.GetString(4), ["sizeBytes"] = r.GetInt64(5),
                ["recursiveFileCount"] = r.IsDBNull(6) ? 0 : r.GetInt64(6), ["recursiveDirectoryCount"] = r.IsDBNull(7) ? 0 : r.GetInt64(7),
                ["unixMode"] = mode, ["modeText"] = r.IsDBNull(9) ? "" : r.GetString(9),
                ["modeOctal"] = Convert.ToString(mode, 8).PadLeft(4, '0'),
                ["ownerName"] = r.IsDBNull(10) ? "" : r.GetString(10), ["groupName"] = r.IsDBNull(11) ? "" : r.GetString(11),
                ["isHidden"] = r.GetBoolean(12), ["isReadOnly"] = r.GetBoolean(13),
                ["writable"] = !r.GetBoolean(13) && !Database(r.GetString(0)),
                ["symlinkTarget"] = r.IsDBNull(14) ? null : r.GetString(14), ["modifiedAt"] = r.GetString(15), ["sizeIndexed"] = true,
                ["contentType"] = r.GetString(4) == "directory" ? "inode/directory" : HostFileLanguageDetector.ResolveMimeType(ext)
            });
        }
        return new() { ["query"] = query, ["rootPath"] = root, ["items"] = items,
            ["page"] = api.Page, ["pageSize"] = api.Limit, ["total"] = total };
    }
}
