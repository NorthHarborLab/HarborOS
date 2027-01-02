using Microsoft.Data.Sqlite;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using static MistyBerry.Files.Server.HostLocalFileExecutor;

namespace MistyBerry.Files.Server;

/// <summary>
/// 合并账号私有索引和只读历史索引, 所有变更仅提交到主库
/// </summary>
internal sealed partial class FileIndex : IDisposable
{
    /// <summary>
    /// 进程内按数据库路径缓存的隐私盲区路径列表
    /// </summary>
    private static readonly ConcurrentDictionary<string, string[]> PrivacyCache = new(StringComparer.Ordinal);

    /// <summary>
    /// 由文件索引实例持有并在释放时关闭的数据库连接
    /// </summary>
    private readonly SqliteConnection db;

    /// <summary>
    /// 限制文件索引遍历范围的用户根目录
    /// </summary>
    private readonly string home;

    /// <summary>
    /// 保存本地文件索引的应用私有数据库路径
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
    /// 当前索引库中生效的隐私盲区路径快照
    /// </summary>
    private string[] _privacyExclusions;

    /// <summary>
    /// 最近一次扫描中实际流式计算的 SHA-256 文件数
    /// </summary>
    internal int LastScanHashesComputed { get; private set; }

    /// <summary>
    /// 最近一次扫描中因大小与修改时间未变而跳过重算的文件数
    /// </summary>
    internal int LastScanHashesSkipped { get; private set; }

    /// <summary>
    /// 最近一次扫描中通过 content_sha256 识别并继承元数据的重命名文件数
    /// </summary>
    internal int LastScanRenamesMatched { get; private set; }

    /// <summary>
    /// 描述已有索引条目的摘要缓存信息
    /// </summary>
    /// <param name="Path">文件绝对路径</param>
    /// <param name="SizeBytes">文件字节大小</param>
    /// <param name="ModifiedAtMs">修改时间毫秒时间戳</param>
    /// <param name="ContentSha256">内容 SHA-256 摘要</param>
    /// <param name="MetadataJson">可扩展元数据 JSON</param>
    /// <param name="IndexedAtUtc">原索引时间</param>
    private sealed record CachedEntryMeta(
        string Path,
        long SizeBytes,
        long ModifiedAtMs,
        string? ContentSha256,
        string? MetadataJson,
        string IndexedAtUtc);

    /// <summary>
    /// 计算指定账号与主目录对应的索引数据库文件路径
    /// </summary>
    /// <param name="account">账号标识</param>
    /// <param name="directory">主目录</param>
    /// <returns>索引数据库绝对路径</returns>
    internal static string DatabasePathFor(long account, string directory)
    {
        var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        var folder = Path.Combine(Program.DataDirectory, "indexes");
        var key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
        return Path.Combine(folder, $"{account}-{key}.db");
    }

    /// <summary>
    /// 同时检查账号盲区和当前祖先标记, 避免在索引刷新前读取已排除内容
    /// </summary>
    /// <param name="path">待校验绝对路径</param>
    /// <param name="exclusions">生效的盲区路径集合</param>
    /// <returns>命中盲区时返回真</returns>
    internal static bool IsPathExcluded(string path, IReadOnlyList<string>? exclusions)
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        var clean = Path.TrimEndingDirectorySeparator(path);
        // 传输授权和旧索引可能早于标记创建, 每次使用时复核真实目录树
        for (var dir = Directory.Exists(clean) ? clean : Path.GetDirectoryName(clean);
             !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
        {
            if (GitIgnoreMatcher.HasUnconditionalSubtreeExclusion(dir))
            {
                return true;
            }
        }

        for (var i = 0; exclusions is not null && i < exclusions.Count; i++)
        {
            var zone = exclusions[i];
            if (zone == "/" || clean == zone ||
                clean.StartsWith(zone + "/", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 读取指定账号已持久化的隐私盲区列表 (不存在数据库时零开销返回空数组)
    /// </summary>
    /// <param name="account">账号标识</param>
    /// <param name="directory">主目录</param>
    /// <returns>盲区路径数组</returns>
    internal static string[] LoadPrivacyExclusions(long account, string directory)
    {
        var dbPath = DatabasePathFor(account, directory);
        if (!File.Exists(dbPath))
        {
            return [];
        }

        if (PrivacyCache.TryGetValue(dbPath, out var cached))
        {
            return cached;
        }

        try
        {
            using var conn = (SqliteConnection)SqliteFactory.Instance.CreateConnection();
            conn.ConnectionString = new SqliteConnectionStringBuilder
            {
                DataSource = new Uri(dbPath).AbsoluteUri,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            }.ConnectionString;
            conn.Open();
            using var existsCmd = conn.CreateCommand();
            existsCmd.CommandText = "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='local_file_privacy_exclusions'";
            if (Convert.ToInt64(existsCmd.ExecuteScalar()) == 0)
            {
                PrivacyCache[dbPath] = [];
                return [];
            }

            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT Path FROM local_file_privacy_exclusions ORDER BY Path";
            using var reader = cmd.ExecuteReader();
            var list = new List<string>();
            while (reader.Read())
            {
                list.Add(reader.GetString(0));
            }
            var result = list.ToArray();
            PrivacyCache[dbPath] = result;
            return result;
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            // 盲区表存在或不可读时必须 fail-closed, 严禁静默放行受保护文件
            throw new FileFault(503, "privacy_exclusions_unavailable", "无法读取隐私盲区规则");
        }
    }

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
        Directory.CreateDirectory(Path.Combine(Program.DataDirectory, "indexes"));
        database = DatabasePathFor(account, home);
        db = (SqliteConnection)SqliteFactory.Instance.CreateConnection();
        try
        {
            db.ConnectionString = new SqliteConnectionStringBuilder { DataSource = new Uri(database).AbsoluteUri, Pooling = false }.ConnectionString;
            db.Open();
            Execute("PRAGMA trusted_schema=OFF; PRAGMA journal_mode=WAL;" + Schema);
            EnsureEntryColumns();
            _privacyExclusions = ReloadPrivacyExclusions();
            // 搜索总数与分页使用同一实时检查, 监听事件到达前也不能返回已隐藏的行
            db.CreateFunction<string, bool>("mistyberry_visible", path => !IsPrivacyExcluded(path));
            var attached = Attach(out var hasExtendedOriginalCols);
            var originalExtraCols = hasExtendedOriginalCols
                ? "o.ContentSha256,o.ModifiedAtMs,o.MetadataJson"
                : "NULL,NULL,NULL";
            legacySettings = attached && Count("SELECT count(*) FROM original.sqlite_master WHERE type='table' AND name='local_file_index_settings'") > 0;
            var fallback = attached ? $"""
                UNION ALL SELECT o.Id,o.Path,o.ParentPath,o.Name,o.NameLower,o.Extension,o.EntryKind,o.SizeBytes,
                    o.DirectChildCount,o.RecursiveFileCount,o.RecursiveDirectoryCount,o.UnixMode,o.ModeText,
                    o.OwnerName,o.GroupName,o.IsHidden,o.IsReadOnly,o.SymlinkTarget,o.ModifiedAtUtc,o.IndexedAtUtc,
                    o.ScanGeneration,{originalExtraCols}
                FROM original.local_file_index_entries o
                WHERE NOT EXISTS (SELECT 1 FROM main.local_file_index_roots r
                    WHERE substr(o.Path,1,length(rtrim(r.RootPath,'/'))+1)=rtrim(r.RootPath,'/')||'/')
                AND NOT EXISTS (SELECT 1 FROM main.local_file_index_removed_roots d
                    WHERE o.Path=d.RootPath OR substr(o.Path,1,length(rtrim(d.RootPath,'/'))+1)=rtrim(d.RootPath,'/')||'/')
                AND NOT EXISTS (SELECT 1 FROM main.local_file_privacy_exclusions x
                    WHERE o.Path=x.Path OR substr(o.Path,1,length(rtrim(x.Path,'/'))+1)=rtrim(x.Path,'/')||'/')
                AND NOT EXISTS (SELECT 1 FROM main.local_file_index_entries e WHERE e.Path=o.Path)
                """ : "";
            var roots = attached ? """
                UNION ALL SELECT o.* FROM original.local_file_index_roots o
                WHERE NOT EXISTS (SELECT 1 FROM main.local_file_index_roots r WHERE r.RootPath=o.RootPath)
                AND NOT EXISTS (SELECT 1 FROM main.local_file_index_removed_roots d WHERE d.RootPath=o.RootPath)
                AND NOT EXISTS (SELECT 1 FROM main.local_file_privacy_exclusions x
                    WHERE o.RootPath=x.Path OR substr(o.RootPath,1,length(rtrim(x.Path,'/'))+1)=rtrim(x.Path,'/')||'/')
                """ : "";
            Execute($"""
                CREATE TEMP VIEW entries AS
                SELECT m.* FROM main.local_file_index_entries m
                WHERE NOT EXISTS (SELECT 1 FROM main.local_file_privacy_exclusions x
                    WHERE m.Path=x.Path OR substr(m.Path,1,length(rtrim(x.Path,'/'))+1)=rtrim(x.Path,'/')||'/')
                {fallback};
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
    /// 为旧版私有索引表幂等补齐 content_sha256, modified_at_ms 与 metadata_json 列
    /// </summary>
    private void EnsureEntryColumns()
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var cmd = Command("SELECT name FROM pragma_table_info('local_file_index_entries','main')"))
        {
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    existing.Add(reader.GetString(0));
                }
            }
        }

        if (!existing.Contains("ContentSha256"))
        {
            Execute("ALTER TABLE main.local_file_index_entries ADD COLUMN ContentSha256 TEXT");
        }
        if (!existing.Contains("ModifiedAtMs"))
        {
            Execute("ALTER TABLE main.local_file_index_entries ADD COLUMN ModifiedAtMs INTEGER");
        }
        if (!existing.Contains("MetadataJson"))
        {
            Execute("ALTER TABLE main.local_file_index_entries ADD COLUMN MetadataJson TEXT");
        }

        Execute("CREATE INDEX IF NOT EXISTS ix_entries_sha256 ON local_file_index_entries(ContentSha256)");
    }

    /// <summary>
    /// 仅以不可变只读方式附加原始文件, 禁止创建旁路日志
    /// </summary>
    /// <param name="hasExtendedEntryColumns">输出附加库是否已包含扩展摘要与元数据列</param>
    /// <returns>历史表结构是否兼容</returns>
    private bool Attach(out bool hasExtendedEntryColumns)
    {
        hasExtendedEntryColumns = false;
        try
        {
            using var node = Existing(Path.Combine(home, ".mistyberry", "local-file-index.db"));
            if (node is not { Regular: true, Stat.Links: 1 })
            {
                return false;
            }
            Execute("ATTACH DATABASE $p0 AS original", "file:" + node.Reference + "?mode=ro&immutable=1");
            var entryCols = Count("SELECT count(*) FROM pragma_table_info('local_file_index_entries','original')");
            var compatible = Count("SELECT count(*) FROM original.sqlite_master WHERE type='table' AND name IN ('local_file_index_roots','local_file_index_entries')") == 2
                && entryCols is 21 or 24
                && Count("SELECT count(*) FROM pragma_table_info('local_file_index_roots','original')") == 11;
            if (!compatible)
            {
                return false;
            }
            hasExtendedEntryColumns = entryCols == 24;
            return true;
        }
        catch (Exception ex) when (ex is FileFault or SqliteException or IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// 从当前连接刷新隐私盲区路径缓存
    /// </summary>
    /// <returns>最新盲区路径数组</returns>
    private string[] ReloadPrivacyExclusions()
    {
        var list = new List<string>();
        using var cmd = Command("SELECT Path FROM main.local_file_privacy_exclusions ORDER BY Path");
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(reader.GetString(0));
        }
        var result = list.ToArray();
        _privacyExclusions = result;
        PrivacyCache[database] = result;
        return result;
    }

    /// <summary>
    /// 判断路径是否位于当前索引库的物理隐私盲区内
    /// </summary>
    /// <param name="path">规范绝对路径</param>
    /// <returns>命中盲区时返回真</returns>
    internal bool IsPrivacyExcluded(string path) => IsPathExcluded(path, _privacyExclusions);

    /// <summary>
    /// 列出全部持久化的物理隐私盲区规则
    /// </summary>
    /// <returns>规则列表 JSON 对象</returns>
    internal JsonObject ListPrivacyExclusions()
    {
        var items = new JsonArray();
        using var cmd = Command("SELECT Id,Path,Reason,CreatedAtUtc FROM main.local_file_privacy_exclusions ORDER BY Path");
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            items.Add((JsonNode)new JsonObject
            {
                ["id"] = reader.GetString(0),
                ["path"] = reader.GetString(1),
                ["reason"] = reader.GetString(2),
                ["createdAt"] = reader.GetString(3)
            });
        }
        return new() { ["items"] = items, ["total"] = items.Count };
    }

    /// <summary>
    /// 新增物理隐私盲区并立即清除该子树下已索引的所有记录
    /// </summary>
    /// <param name="rawPath">目标绝对路径</param>
    /// <param name="reason">可选说明</param>
    /// <returns>新增规则及已清除条目数</returns>
    internal JsonObject AddPrivacyExclusion(string rawPath, string? reason)
    {
        if (string.IsNullOrWhiteSpace(rawPath) || rawPath.Contains('\0') || !Path.IsPathFullyQualified(rawPath))
        {
            throw new FileFault(400, "file_invalid", "盲区路径无效");
        }

        var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rawPath));
        if (string.IsNullOrEmpty(normalized))
        {
            normalized = "/";
        }
        if (!files.IsWithinBoundary(normalized))
        {
            throw new FileFault(403, "local-file-outside-home", "盲区路径超出当前主目录边界");
        }

        var id = Guid.NewGuid().ToString("N");
        var now = DateTimeOffset.UtcNow.ToString("O");
        var cleanReason = (reason ?? "").Trim();
        if (cleanReason.Length > 512)
        {
            cleanReason = cleanReason[..512];
        }

        var subPrefix = normalized == "/" ? "/" : normalized + "/";
        long purged;
        Execute("BEGIN IMMEDIATE");
        try
        {
            using (var existingCmd = Command("SELECT Id,Reason,CreatedAtUtc FROM main.local_file_privacy_exclusions WHERE Path=$p0", normalized))
            {
                using (var reader = existingCmd.ExecuteReader())
                {
                    if (reader.Read())
                    {
                        id = reader.GetString(0);
                        now = reader.GetString(2);
                    }
                }
            }

            Execute("""
                INSERT OR REPLACE INTO main.local_file_privacy_exclusions(Id,Path,Reason,CreatedAtUtc)
                VALUES($p0,$p1,$p2,$p3)
                """, id, normalized, cleanReason, now);
            using (var purgeEntries = Command(
                "DELETE FROM main.local_file_index_entries WHERE Path=$p0 OR instr(Path,$p1)=1",
                normalized, subPrefix))
            {
                purged = purgeEntries.ExecuteNonQuery();
            }
            Execute("""
                DELETE FROM main.local_file_index_root_stats WHERE RootPath=$p0 OR instr(RootPath,$p1)=1;
                DELETE FROM main.local_file_index_roots WHERE RootPath=$p0 OR instr(RootPath,$p1)=1;
                """, normalized, subPrefix);
            // 同步重算仍存活祖先目录与索引根的递归统计
            var affectedAncestors = new List<string>();
            for (var parent = Path.GetDirectoryName(normalized);
                 !string.IsNullOrEmpty(parent);
                 parent = Path.GetDirectoryName(parent))
            {
                affectedAncestors.Add(parent);
                if (parent == "/" || parent == Path.GetPathRoot(parent))
                {
                    break;
                }
            }
            foreach (var ancestor in affectedAncestors)
            {
                var ancPrefix = ancestor == "/" ? "/" : ancestor + "/";
                var directCount = Count("SELECT count(*) FROM main.local_file_index_entries WHERE ParentPath=$p0", ancestor);
                var recFiles = Count("SELECT count(*) FROM main.local_file_index_entries WHERE EntryKind='file' AND instr(Path,$p0)=1", ancPrefix);
                var recDirs = Count("SELECT count(*) FROM main.local_file_index_entries WHERE EntryKind='directory' AND instr(Path,$p0)=1", ancPrefix);
                var recSize = Count("SELECT ifnull(sum(SizeBytes),0) FROM main.local_file_index_entries WHERE EntryKind='file' AND instr(Path,$p0)=1", ancPrefix);
                Execute("""
                    UPDATE main.local_file_index_entries
                    SET DirectChildCount=$p1, RecursiveFileCount=$p2, RecursiveDirectoryCount=$p3, SizeBytes=$p4
                    WHERE Path=$p0 AND EntryKind='directory'
                    """, ancestor, directCount, recFiles, recDirs, recSize);
            }
            var survivingRoots = new List<string>();
            using (var rootsCmd = Command("SELECT RootPath FROM main.local_file_index_roots"))
            {
                using (var rootsReader = rootsCmd.ExecuteReader())
                {
                    while (rootsReader.Read())
                    {
                        survivingRoots.Add(rootsReader.GetString(0));
                    }
                }
            }
            foreach (var surviving in survivingRoots)
            {
                var rootPrefix = surviving.TrimEnd('/') + "/";
                if (normalized.StartsWith(rootPrefix, StringComparison.Ordinal))
                {
                    var totalFiles = Count("SELECT count(*) FROM main.local_file_index_entries WHERE EntryKind='file' AND instr(Path,$p0)=1", rootPrefix);
                    var totalDirs = Count("SELECT count(*) FROM main.local_file_index_entries WHERE EntryKind='directory' AND instr(Path,$p0)=1", rootPrefix);
                    var totalSize = Count("SELECT ifnull(sum(SizeBytes),0) FROM main.local_file_index_entries WHERE EntryKind='file' AND instr(Path,$p0)=1", rootPrefix);
                    Execute("""
                        UPDATE main.local_file_index_roots
                        SET TotalFiles=$p1, TotalDirectories=$p2, TotalSizeBytes=$p3
                        WHERE RootPath=$p0
                        """, surviving, totalFiles, totalDirs, totalSize);
                }
            }
            Execute("COMMIT");
        }
        catch
        {
            Execute("ROLLBACK");
            throw;
        }

        ReloadPrivacyExclusions();
        MonitorRoot(normalized, false);
        return new()
        {
            ["id"] = id,
            ["path"] = normalized,
            ["reason"] = cleanReason,
            ["createdAt"] = now,
            ["purgedEntries"] = purged
        };
    }

    /// <summary>
    /// 删除指定标识的物理隐私盲区规则
    /// </summary>
    /// <param name="exclusionId">规则标识</param>
    /// <returns>删除结果 JSON 对象</returns>
    internal JsonObject RemovePrivacyExclusion(string exclusionId)
    {
        if (string.IsNullOrWhiteSpace(exclusionId))
        {
            throw new FileFault(400, "file_invalid", "盲区规则标识无效");
        }

        int affected;
        using (var cmd = Command("DELETE FROM main.local_file_privacy_exclusions WHERE Id=$p0", exclusionId))
        {
            affected = cmd.ExecuteNonQuery();
        }
        if (affected == 0)
        {
            throw new FileFault(404, "not_found", "未找到指定的隐私盲区规则");
        }

        ReloadPrivacyExclusions();
        return new() { ["deleted"] = true, ["id"] = exclusionId };
    }

    /// <summary>
    /// 为指定已索引文件写入可扩展元数据 JSON (供测试及业务标注使用)
    /// </summary>
    /// <param name="path">文件绝对路径</param>
    /// <param name="metadataJson">元数据 JSON 文本</param>
    internal void SetEntryMetadata(string path, string metadataJson)
    {
        Execute("UPDATE main.local_file_index_entries SET MetadataJson=$p0 WHERE Path=$p1", metadataJson, path);
    }

    /// <summary>
    /// 读取指定已索引条目的大小, 修改时间, SHA-256 与元数据 JSON
    /// </summary>
    /// <param name="path">文件绝对路径</param>
    /// <returns>条目缓存元数据或空值</returns>
    internal (long SizeBytes, string? ContentSha256, long? ModifiedAtMs, string? MetadataJson, string IndexedAtUtc)? ReadEntryMeta(string path)
    {
        using var cmd = Command(
            "SELECT SizeBytes,ContentSha256,ModifiedAtMs,MetadataJson,IndexedAtUtc FROM main.local_file_index_entries WHERE Path=$p0",
            path);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }
        return (
            reader.GetInt64(0),
            reader.IsDBNull(1) ? null : reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetInt64(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.GetString(4));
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
        !IsPrivacyExcluded(path) &&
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
                items[i] = entry with
                {
                    SizeIndexed = true,
                    SizeBytes = entry.EntryKind == "directory" ? s.Size : entry.SizeBytes,
                    RecursiveFileCount = s.Files,
                    RecursiveDirectoryCount = s.Dirs
                };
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
        foreach (var group in paths.Distinct().Where(p => !IsPrivacyExcluded(p)).Chunk(400))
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
                ["rootPath"] = reader.GetString(0),
                ["status"] = reader.GetString(1),
                ["watchEnabled"] = reader.GetBoolean(2),
                ["totalFiles"] = reader.GetInt64(3),
                ["totalDirectories"] = reader.GetInt64(4),
                ["totalSizeBytes"] = reader.GetInt64(5),
                ["lastScanStartedAt"] = reader.IsDBNull(6) ? null : reader.GetString(6),
                ["lastScanCompletedAt"] = reader.IsDBNull(7) ? null : reader.GetString(7),
                ["lastError"] = reader.IsDBNull(8) ? null : reader.GetString(8),
                ["ignoredEntries"] = reader.GetInt64(9)
            });
        }
        return new()
        {
            ["databasePath"] = database,
            ["databaseBytes"] = new FileInfo(database).Length,
            ["totalEntries"] = Count("SELECT count(*) FROM entries WHERE instr(Path,$p0)=1", prefix),
            ["scanningCount"] = 0,
            ["roots"] = roots,
            ["ignoreRules"] = settings.Rules,
            ["respectGitignore"] = settings.Respect,
            ["defaultIgnoreRules"] = GitIgnoreMatcher.DefaultIgnoreRulesText,
            ["privacyExclusionsCount"] = _privacyExclusions.Length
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
                    var item = new JsonObject
                    {
                        ["path"] = path,
                        ["sizeBytes"] = stat.Size,
                        ["sizeIndexed"] = true,
                        ["recursiveFileCount"] = stat.Files,
                        ["recursiveDirectoryCount"] = stat.Dirs
                    };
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
    /// 加载指定根目录下的历史文件摘要与元数据缓存
    /// </summary>
    /// <param name="root">根目录</param>
    /// <returns>按路径索引的历史元数据字典</returns>
    private Dictionary<string, CachedEntryMeta> LoadPreviousFileMeta(string root)
    {
        var map = new Dictionary<string, CachedEntryMeta>(StringComparer.Ordinal);
        using var cmd = Command("""
            SELECT Path,SizeBytes,ModifiedAtMs,ContentSha256,MetadataJson,IndexedAtUtc
            FROM main.local_file_index_entries
            WHERE EntryKind='file' AND instr(Path,$p0)=1
            """, root.TrimEnd('/') + "/");
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var path = reader.GetString(0);
            map[path] = new CachedEntryMeta(
                path,
                reader.GetInt64(1),
                reader.IsDBNull(2) ? -1 : reader.GetInt64(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.GetString(5));
        }
        return map;
    }

    /// <summary>
    /// 通过固定描述符流式计算普通文件的 SHA-256 摘要
    /// </summary>
    /// <param name="path">目标文件绝对路径</param>
    /// <returns>小写十六进制 SHA-256 摘要或空值</returns>
    private static string? ComputeFileSha256(string path)
    {
        try
        {
            using var node = new LinuxFileNode(path);
            if (!node.Regular || node.Stat.Links != 1)
            {
                return null;
            }
            using var stream = File.OpenRead(node.Reference);
            return Convert.ToHexStringLower(SHA256.HashData(stream));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileFault)
        {
            return null;
        }
    }

    /// <summary>
    /// 解析单个文件条目的内容摘要并在大小和修改时间未变时跳过重算
    /// </summary>
    /// <param name="item">文件条目</param>
    /// <param name="previousByPath">旧路径元数据缓存</param>
    /// <param name="seenPaths">本轮已命中的旧路径集合</param>
    /// <param name="unmatchedByHash">待匹配重命名的旧哈希映射</param>
    /// <returns>最终摘要, 元数据 JSON 与索引时间</returns>
    private (string? Sha256, string? MetadataJson, string IndexedAtUtc) ResolveFileHashAndMetadata(
        HostFileEntryItem item,
        Dictionary<string, CachedEntryMeta> previousByPath,
        HashSet<string> seenPaths,
        Dictionary<string, Queue<CachedEntryMeta>> unmatchedByHash)
    {
        var modifiedMs = item.ModifiedAt.ToUnixTimeMilliseconds();
        var nowUtc = DateTimeOffset.UtcNow.ToString("O");
        if (item.EntryKind != "file")
        {
            return (null, null, nowUtc);
        }

        if (previousByPath.TryGetValue(item.Path, out var samePath))
        {
            seenPaths.Add(item.Path);
            if (samePath.SizeBytes == item.SizeBytes &&
                samePath.ModifiedAtMs == modifiedMs &&
                !string.IsNullOrEmpty(samePath.ContentSha256))
            {
                LastScanHashesSkipped++;
                return (samePath.ContentSha256, samePath.MetadataJson, samePath.IndexedAtUtc);
            }
        }

        var sha256 = ComputeFileSha256(item.Path);
        if (sha256 != null)
        {
            LastScanHashesComputed++;
        }

        string? metadataJson = samePath?.MetadataJson;
        var indexedAt = samePath?.IndexedAtUtc ?? nowUtc;
        if (metadataJson is null && sha256 != null &&
            unmatchedByHash.TryGetValue(sha256, out var candidates))
        {
            while (candidates.TryDequeue(out var moved))
            {
                if (!File.Exists(moved.Path))
                {
                    metadataJson = moved.MetadataJson;
                    indexedAt = moved.IndexedAtUtc;
                    LastScanRenamesMatched++;
                    break;
                }
            }
        }

        return (sha256, metadataJson, indexedAt);
    }

    /// <summary>
    /// 事务内替换整棵子树, 失败时回滚到上一次成功的扫描
    /// </summary>
    /// <param name="root">扫描目录</param>
    /// <param name="watch">监控偏好</param>
    /// <param name="ct">取消信号</param>
    /// <param name="refresh">是否仅刷新仍在监听的目录</param>
    internal void Scan(string root, bool watch, CancellationToken ct, bool refresh = false)
    {
        if (IsPrivacyExcluded(root))
        {
            throw new FileFault(403, "file_privacy_excluded", "路径已被隐私盲区排除");
        }

        using var pinned = PinDirectory(root);
        LastScanHashesComputed = 0;
        LastScanHashesSkipped = 0;
        LastScanRenamesMatched = 0;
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
            var previousByPath = LoadPreviousFileMeta(root);
            var seenPaths = new HashSet<string>(StringComparer.Ordinal);
            var unmatchedByHash = new Dictionary<string, Queue<CachedEntryMeta>>(StringComparer.Ordinal);
            foreach (var prev in previousByPath.Values)
            {
                if (!string.IsNullOrEmpty(prev.ContentSha256))
                {
                    if (!unmatchedByHash.TryGetValue(prev.ContentSha256, out var queue))
                    {
                        queue = new Queue<CachedEntryMeta>();
                        unmatchedByHash[prev.ContentSha256] = queue;
                    }
                    queue.Enqueue(prev);
                }
            }

            Clear(root);
            Execute("DELETE FROM main.local_file_index_removed_roots WHERE RootPath=$p0", root);
            var totals = ScanDirectory(
                root,
                root,
                GitIgnoreMatcher.Parse(settings.Rules),
                settings.Respect,
                start.Ticks,
                previousByPath,
                seenPaths,
                unmatchedByHash,
                ct);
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
    /// 后序统计目录并写入路径记录 (自动跳过 .nomedia / 任意内容的 .mistyberryignore 子树与隐私盲区)
    /// </summary>
    /// <param name="root">扫描根</param>
    /// <param name="path">当前目录</param>
    /// <param name="parent">继承规则</param>
    /// <param name="respect">是否读取局部规则</param>
    /// <param name="generation">扫描代次</param>
    /// <param name="previousByPath">旧路径元数据缓存</param>
    /// <param name="seenPaths">本轮已命中的旧路径集合</param>
    /// <param name="unmatchedByHash">重命名候选哈希映射</param>
    /// <param name="ct">取消信号</param>
    /// <returns>子树统计</returns>
    private (long Size, long Files, long Dirs, int Count, long Ignored) ScanDirectory(
        string root,
        string path,
        GitIgnoreMatcher parent,
        bool respect,
        long generation,
        Dictionary<string, CachedEntryMeta> previousByPath,
        HashSet<string> seenPaths,
        Dictionary<string, Queue<CachedEntryMeta>> unmatchedByHash,
        CancellationToken ct)
    {
        var matcher = parent.ExtendForDirectory(path, path == root ? "" : Path.GetRelativePath(root, path), respect);
        if (matcher.IsSubtreeExcluded)
        {
            return (0, 0, 0, 0, 1);
        }

        long size = 0, fileCount = 0, dirs = 0, ignored = 0;
        var count = 0;
        foreach (var item in files.Children(path))
        {
            ct.ThrowIfCancellationRequested();
            var dir = item.EntryKind == "directory";
            if (item.Path is "/proc" or "/sys" or "/dev" ||
                item.Path == Path.Combine(home, ".mistyberry", "local-file-index.db") ||
                IsPrivacyExcluded(item.Path) ||
                matcher.IsIgnored(Path.GetRelativePath(root, item.Path), dir))
            {
                ignored++;
                continue;
            }
            var childMatcher = dir
                ? matcher.ExtendForDirectory(item.Path, Path.GetRelativePath(root, item.Path), respect)
                : matcher;
            if (dir && childMatcher.IsSubtreeExcluded)
            {
                ignored++;
                continue;
            }
            var child = dir
                ? ScanDirectory(root, item.Path, childMatcher, respect, generation, previousByPath, seenPaths, unmatchedByHash, ct)
                : (Size: item.SizeBytes, Files: item.EntryKind == "file" ? 1L : 0, Dirs: 0L, Count: 0, Ignored: 0L);
            size += child.Size;
            fileCount += child.Files;
            dirs += child.Dirs + (dir ? 1 : 0);
            ignored += child.Ignored;
            count++;
            var (sha256, metadataJson, indexedAt) = ResolveFileHashAndMetadata(item, previousByPath, seenPaths, unmatchedByHash);
            Execute("""
                INSERT OR REPLACE INTO main.local_file_index_entries(
                    Id,Path,ParentPath,Name,NameLower,Extension,EntryKind,SizeBytes,DirectChildCount,
                    RecursiveFileCount,RecursiveDirectoryCount,UnixMode,ModeText,OwnerName,GroupName,
                    IsHidden,IsReadOnly,SymlinkTarget,ModifiedAtUtc,IndexedAtUtc,ScanGeneration,
                    ContentSha256,ModifiedAtMs,MetadataJson)
                VALUES(NULL,$p0,$p1,$p2,$p3,$p4,$p5,$p6,$p7,$p8,$p9,
                    $p10,$p11,$p12,$p13,$p14,$p15,$p16,$p17,$p18,$p19,$p20,$p21,$p22)
                """, item.Path, path, item.Name, item.Name.ToLowerInvariant(), item.Extension, item.EntryKind,
                child.Size, child.Count, child.Files, child.Dirs, item.UnixMode ?? 0, item.ModeText, item.OwnerName,
                item.GroupName, item.IsHidden, item.IsReadOnly, (object?)item.SymlinkTarget ?? DBNull.Value,
                item.ModifiedAt.ToString("O"), indexedAt, generation,
                (object?)sha256 ?? DBNull.Value, item.ModifiedAt.ToUnixTimeMilliseconds(),
                (object?)metadataJson ?? DBNull.Value);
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
          ModifiedAtUtc TEXT, IndexedAtUtc TEXT, ScanGeneration INTEGER,
          ContentSha256 TEXT, ModifiedAtMs INTEGER, MetadataJson TEXT);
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
        CREATE TABLE IF NOT EXISTS local_file_privacy_exclusions(
          Id TEXT PRIMARY KEY,
          Path TEXT UNIQUE NOT NULL,
          Reason TEXT NOT NULL DEFAULT '',
          CreatedAtUtc TEXT NOT NULL);
        CREATE INDEX IF NOT EXISTS ix_privacy_path ON local_file_privacy_exclusions(Path);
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
             AND SizeBytes BETWEEN $min AND $max AND mistyberry_visible(Path)
             AND NOT EXISTS (SELECT 1 FROM main.local_file_privacy_exclusions x
                WHERE entries.Path=x.Path OR instr(entries.Path,rtrim(x.Path,'/')||'/')=1)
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
                   UnixMode,ModeText,OwnerName,GroupName,IsHidden,IsReadOnly,SymlinkTarget,ModifiedAtUtc,
                   ContentSha256,MetadataJson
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
                ["path"] = r.GetString(0),
                ["parentPath"] = r.GetString(1),
                ["name"] = r.GetString(2),
                ["extension"] = ext,
                ["entryKind"] = r.GetString(4),
                ["sizeBytes"] = r.GetInt64(5),
                ["recursiveFileCount"] = r.IsDBNull(6) ? 0 : r.GetInt64(6),
                ["recursiveDirectoryCount"] = r.IsDBNull(7) ? 0 : r.GetInt64(7),
                ["unixMode"] = mode,
                ["modeText"] = r.IsDBNull(9) ? "" : r.GetString(9),
                ["modeOctal"] = Convert.ToString(mode, 8).PadLeft(4, '0'),
                ["ownerName"] = r.IsDBNull(10) ? "" : r.GetString(10),
                ["groupName"] = r.IsDBNull(11) ? "" : r.GetString(11),
                ["isHidden"] = r.GetBoolean(12),
                ["isReadOnly"] = r.GetBoolean(13),
                ["writable"] = !r.GetBoolean(13) && !Database(r.GetString(0)),
                ["symlinkTarget"] = r.IsDBNull(14) ? null : r.GetString(14),
                ["modifiedAt"] = r.GetString(15),
                ["contentSha256"] = r.IsDBNull(16) ? null : r.GetString(16),
                ["metadataJson"] = r.IsDBNull(17) ? null : r.GetString(17),
                ["sizeIndexed"] = true,
                ["contentType"] = r.GetString(4) == "directory" ? "inode/directory" : HostFileLanguageDetector.ResolveMimeType(ext)
            });
        }
        return new()
        {
            ["query"] = query,
            ["rootPath"] = root,
            ["items"] = items,
            ["page"] = api.Page,
            ["pageSize"] = api.Limit,
            ["total"] = total
        };
    }
}
