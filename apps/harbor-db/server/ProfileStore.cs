using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace MistyBerry.DataStudio;

/// <summary>
/// 按桌面账号隔离连接档案, 表视图配置, 命名查询与执行历史
/// </summary>
internal sealed class ProfileStore
{
    /// <summary>
    /// 单账号保留的最大 SQL 执行历史条数
    /// </summary>
    private const int MaxHistoryPerOwner = 200;

    /// <summary>
    /// 独立软件包通过提供程序工厂创建无共享状态的 SQLite 连接
    /// </summary>
    /// <param name="options">由应用构造的打开参数</param>
    /// <returns>未打开的连接</returns>
    internal static SqliteConnection CreateConnection(SqliteConnectionStringBuilder options)
    {
        var connection = (SqliteConnection)SqliteFactory.Instance.CreateConnection();
        connection.ConnectionString = options.ConnectionString;
        return connection;
    }

    /// <summary>
    /// 构造稳定的表配置目标键, 区分已保存连接与临时授权 SQLite 文件令牌
    /// </summary>
    /// <param name="connectionId">连接标识</param>
    /// <param name="sqliteFilePath">临时文件授权令牌</param>
    /// <returns>稳定的目标隔离键</returns>
    internal static string BuildTargetKey(string? connectionId, string? sqliteFilePath)
    {
        if (!string.IsNullOrWhiteSpace(connectionId))
        {
            return "conn:" + connectionId.Trim();
        }
        if (!string.IsNullOrWhiteSpace(sqliteFilePath))
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(sqliteFilePath.Trim()));
            return "grant:" + Convert.ToHexStringLower(hash[..16]);
        }
        throw new DataStudioException(400, "db_target_required", "必须提供连接标识或 SQLite 文件授权令牌");
    }

    /// <summary>
    /// 私有数据库连接参数
    /// </summary>
    private readonly SqliteConnectionStringBuilder options;

    /// <summary>
    /// 在私有目录初始化档案库, 表配置库, 保存查询库与历史记录表
    /// </summary>
    /// <param name="directory">软件私有数据目录</param>
    internal ProfileStore(string directory)
    {
        Directory.CreateDirectory(directory);
        options = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory, "db-studio.db"),
            Pooling = false
        };
        using (var db = CreateConnection(options))
        {
            db.Open();
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = """
                    PRAGMA journal_mode=WAL;
                    CREATE TABLE IF NOT EXISTS profiles(
                        owner INTEGER NOT NULL, id TEXT NOT NULL, version INTEGER NOT NULL,
                        content TEXT NOT NULL, PRIMARY KEY(owner,id)
                    );
                    CREATE TABLE IF NOT EXISTS table_configs(
                        owner INTEGER NOT NULL,
                        target_key TEXT NOT NULL,
                        db_name TEXT NOT NULL,
                        schema_name TEXT NOT NULL,
                        table_name TEXT NOT NULL,
                        content TEXT NOT NULL,
                        updated_at TEXT NOT NULL,
                        PRIMARY KEY(owner, target_key, db_name, schema_name, table_name)
                    );
                    CREATE TABLE IF NOT EXISTS saved_queries(
                        owner INTEGER NOT NULL,
                        id TEXT NOT NULL,
                        connection_id TEXT NOT NULL,
                        db_name TEXT NOT NULL,
                        schema_name TEXT NOT NULL,
                        name TEXT NOT NULL,
                        folder TEXT NOT NULL,
                        sql_text TEXT NOT NULL,
                        created_at TEXT NOT NULL,
                        updated_at TEXT NOT NULL,
                        PRIMARY KEY(owner, id)
                    );
                    CREATE INDEX IF NOT EXISTS idx_saved_queries_owner_conn
                        ON saved_queries(owner, connection_id, updated_at DESC);
                    CREATE TABLE IF NOT EXISTS query_history(
                        owner INTEGER NOT NULL,
                        id TEXT NOT NULL,
                        connection_id TEXT NOT NULL,
                        db_name TEXT NOT NULL,
                        schema_name TEXT NOT NULL,
                        sql_text TEXT NOT NULL,
                        classification TEXT NOT NULL,
                        duration_ms INTEGER NOT NULL,
                        affected_rows INTEGER NOT NULL,
                        status TEXT NOT NULL,
                        executed_at TEXT NOT NULL,
                        PRIMARY KEY(owner, id)
                    );
                    CREATE INDEX IF NOT EXISTS idx_query_history_owner_time
                        ON query_history(owner, executed_at DESC);
                    """;
                cmd.ExecuteNonQuery();
            }
        }
    }

    /// <summary>
    /// 仅查询调用账号名下的档案
    /// </summary>
    /// <param name="owner">桌面账号标识</param>
    /// <param name="id">可选档案标识</param>
    /// <returns>按最近修改时间排序的档案</returns>
    internal Profile[] List(long owner, string? id = null)
    {
        using (var db = CreateConnection(options))
        {
            db.Open();
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = "SELECT content FROM profiles WHERE owner=$owner AND ($id IS NULL OR id=$id)";
                cmd.Parameters.AddWithValue("$owner", owner);
                cmd.Parameters.AddWithValue("$id", (object?)id ?? DBNull.Value);
                using (var reader = cmd.ExecuteReader())
                {
                    var items = new List<Profile>();
                    while (reader.Read())
                    {
                        items.Add(JsonSerializer.Deserialize(reader.GetString(0), DbJson.Default.Profile)!);
                    }
                    return items.OrderByDescending(p => p.UpdatedAt).ToArray();
                }
            }
        }
    }

    /// <summary>
    /// 查询单个连接并拒绝跨账号访问
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="id">档案标识</param>
    /// <returns>目标连接</returns>
    internal Profile Get(long owner, string id) =>
        List(owner, id).SingleOrDefault() ?? throw new DataStudioException(404, "db_missing", "连接不存在");

    /// <summary>
    /// 通过版本条件原子地新增, 替换或删除一份档案
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="id">档案标识</param>
    /// <param name="version">预期版本, 新增时为零</param>
    /// <param name="profile">剔除明文的档案, 删除时为空</param>
    internal void Change(long owner, string id, int version, Profile? profile)
    {
        using (var db = CreateConnection(options))
        {
            db.Open();
            using (var cmd = db.CreateCommand())
            {
                cmd.Parameters.AddWithValue("$owner", owner);
                cmd.Parameters.AddWithValue("$id", id);
                if (profile != null)
                {
                    cmd.Parameters.AddWithValue("$content", JsonSerializer.Serialize(profile, DbJson.Default.Profile));
                }
                cmd.Parameters.AddWithValue("$version", version);
                cmd.CommandText = profile == null
                    ? "DELETE FROM profiles WHERE owner=$owner AND id=$id AND version=$version"
                    : version == 0
                        ? "INSERT INTO profiles VALUES($owner,$id,1,$content)"
                        : "UPDATE profiles SET content=$content, version=version+1 WHERE owner=$owner AND id=$id AND version=$version";
                if (cmd.ExecuteNonQuery() != 1)
                {
                    throw new DataStudioException(409, "db_conflict", "档案已变更, 请刷新后重试");
                }
            }
        }
    }

    /// <summary>
    /// 读取指定账号与目标表的本地三行表头, 列顺序, 隐藏列及表配置文件设定
    /// </summary>
    /// <param name="owner">桌面账号标识</param>
    /// <param name="input">表配置定位请求</param>
    /// <returns>已保存或默认初始化的表视图配置</returns>
    internal TableViewConfig GetTableConfig(long owner, TableConfigQueryInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Table))
        {
            throw new DataStudioException(400, "db_table_required", "表名称不能为空");
        }

        var targetKey = BuildTargetKey(input.ConnectionId, input.SqliteFilePath);
        var dbName = input.Database?.Trim() ?? string.Empty;
        var schemaName = input.Schema?.Trim() ?? string.Empty;
        var tableName = input.Table.Trim();

        using (var db = CreateConnection(options))
        {
            db.Open();
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = """
                    SELECT content
                    FROM table_configs
                    WHERE owner = $owner
                      AND target_key = $target_key
                      AND db_name = $db_name
                      AND schema_name = $schema_name
                      AND table_name = $table_name;
                    """;
                cmd.Parameters.AddWithValue("$owner", owner);
                cmd.Parameters.AddWithValue("$target_key", targetKey);
                cmd.Parameters.AddWithValue("$db_name", dbName);
                cmd.Parameters.AddWithValue("$schema_name", schemaName);
                cmd.Parameters.AddWithValue("$table_name", tableName);
                var raw = cmd.ExecuteScalar() as string;
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    var loaded = JsonSerializer.Deserialize(raw, DbJson.Default.TableViewConfig);
                    if (loaded != null)
                    {
                        return loaded;
                    }
                }
            }
        }

        return new TableViewConfig(
            TargetKey: targetKey,
            DbName: dbName,
            SchemaName: schemaName,
            TableName: tableName,
            ShowDataType: true,
            ShowComment: true,
            ColumnOrder: [],
            HiddenColumns: [],
            LimitEnabled: true,
            RowLimit: 100,
            ActiveProfileId: null,
            Profiles: [],
            UpdatedAt: null,
            ShowFieldName: true,
            PageSize: 100,
            IncludeTotalCount: true);
    }

    /// <summary>
    /// 按账号隔离保存目标表的三行表头开关, 本地列排序, 隐藏列, 行数限制与表配置文件集合
    /// </summary>
    /// <param name="owner">桌面账号标识</param>
    /// <param name="input">表配置保存输入</param>
    /// <returns>持久化后的表视图配置</returns>
    internal TableViewConfig SaveTableConfig(long owner, TableConfigSaveInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Table))
        {
            throw new DataStudioException(400, "db_table_required", "表名称不能为空");
        }

        var targetKey = BuildTargetKey(input.ConnectionId, input.SqliteFilePath);
        var dbName = input.Database?.Trim() ?? string.Empty;
        var schemaName = input.Schema?.Trim() ?? string.Empty;
        var tableName = input.Table.Trim();
        var now = DateTimeOffset.UtcNow;
        var clampedLimit = DataStudioLimits.ClampBrowseRows(input.RowLimit, limitEnabled: true, defaultRows: 100);
        var clampedPageSize = DataStudioLimits.ClampBrowseRows(input.PageSize, limitEnabled: true, defaultRows: Math.Min(100, clampedLimit));

        var config = new TableViewConfig(
            TargetKey: targetKey,
            DbName: dbName,
            SchemaName: schemaName,
            TableName: tableName,
            ShowDataType: input.ShowDataType,
            ShowComment: input.ShowComment,
            ColumnOrder: input.ColumnOrder ?? [],
            HiddenColumns: input.HiddenColumns ?? [],
            LimitEnabled: input.LimitEnabled,
            RowLimit: clampedLimit,
            ActiveProfileId: string.IsNullOrWhiteSpace(input.ActiveProfileId) ? null : input.ActiveProfileId.Trim(),
            Profiles: input.Profiles ?? [],
            UpdatedAt: now,
            ShowFieldName: input.ShowFieldName,
            PageSize: clampedPageSize,
            IncludeTotalCount: input.IncludeTotalCount);

        var content = JsonSerializer.Serialize(config, DbJson.Default.TableViewConfig);
        var nowIso = now.ToString("O", CultureInfo.InvariantCulture);

        using (var db = CreateConnection(options))
        {
            db.Open();
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = """
                    INSERT INTO table_configs(owner, target_key, db_name, schema_name, table_name, content, updated_at)
                    VALUES ($owner, $target_key, $db_name, $schema_name, $table_name, $content, $updated_at)
                    ON CONFLICT(owner, target_key, db_name, schema_name, table_name)
                    DO UPDATE SET content = excluded.content, updated_at = excluded.updated_at;
                    """;
                cmd.Parameters.AddWithValue("$owner", owner);
                cmd.Parameters.AddWithValue("$target_key", targetKey);
                cmd.Parameters.AddWithValue("$db_name", dbName);
                cmd.Parameters.AddWithValue("$schema_name", schemaName);
                cmd.Parameters.AddWithValue("$table_name", tableName);
                cmd.Parameters.AddWithValue("$content", content);
                cmd.Parameters.AddWithValue("$updated_at", nowIso);
                cmd.ExecuteNonQuery();
            }
        }

        return config;
    }

    /// <summary>
    /// 按账号隔离列出已保存的命名 SQL 查询列表, 支持按连接, 库名与模式过滤
    /// </summary>
    /// <param name="owner">桌面账号标识</param>
    /// <param name="connectionId">可选连接标识过滤</param>
    /// <param name="database">可选数据库过滤</param>
    /// <param name="schema">可选模式过滤</param>
    /// <returns>按更新时间倒序排列的已保存查询数组</returns>
    internal SavedQueryItem[] ListSavedQueries(
        long owner,
        string? connectionId = null,
        string? database = null,
        string? schema = null)
    {
        var connFilter = string.IsNullOrWhiteSpace(connectionId) ? null : connectionId.Trim();
        var dbFilter = string.IsNullOrWhiteSpace(database) ? null : database.Trim();
        var schemaFilter = string.IsNullOrWhiteSpace(schema) ? null : schema.Trim();

        using (var db = CreateConnection(options))
        {
            db.Open();
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = """
                    SELECT id, connection_id, db_name, schema_name, name, folder, sql_text, created_at, updated_at
                    FROM saved_queries
                    WHERE owner = $owner
                      AND ($conn IS NULL OR connection_id = $conn)
                      AND ($db IS NULL OR db_name = $db)
                      AND ($schema IS NULL OR schema_name = $schema)
                    ORDER BY updated_at DESC, name ASC;
                    """;
                cmd.Parameters.AddWithValue("$owner", owner);
                cmd.Parameters.AddWithValue("$conn", (object?)connFilter ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$db", (object?)dbFilter ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$schema", (object?)schemaFilter ?? DBNull.Value);
                using (var reader = cmd.ExecuteReader())
                {
                    var items = new List<SavedQueryItem>();
                    while (reader.Read())
                    {
                        items.Add(new SavedQueryItem(
                            Id: reader.GetString(0),
                            ConnectionId: reader.GetString(1),
                            DbName: reader.GetString(2),
                            SchemaName: reader.GetString(3),
                            Name: reader.GetString(4),
                            Folder: reader.GetString(5),
                            SqlText: reader.GetString(6),
                            CreatedAt: DateTimeOffset.Parse(reader.GetString(7), CultureInfo.InvariantCulture),
                            UpdatedAt: DateTimeOffset.Parse(reader.GetString(8), CultureInfo.InvariantCulture)));
                    }
                    return items.ToArray();
                }
            }
        }
    }

    /// <summary>
    /// 在当前账号下新建或更新一条命名 SQL 查询语句
    /// </summary>
    /// <param name="owner">桌面账号标识</param>
    /// <param name="input">命名查询输入</param>
    /// <returns>持久化后的命名查询对象</returns>
    internal SavedQueryItem SaveQuery(long owner, SavedQueryInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length > 128)
        {
            throw new DataStudioException(400, "db_query_name_invalid", "查询名称不能为空且不能超过 128 个字符");
        }
        if (string.IsNullOrWhiteSpace(input.SqlText))
        {
            throw new DataStudioException(400, "db_sql_empty", "保存的 SQL 语句内容不能为空");
        }

        var id = string.IsNullOrWhiteSpace(input.Id) ? Guid.NewGuid().ToString("N") : input.Id.Trim();
        var connectionId = input.ConnectionId?.Trim() ?? string.Empty;
        var dbName = input.Database?.Trim() ?? string.Empty;
        var schemaName = input.Schema?.Trim() ?? string.Empty;
        var name = input.Name.Trim();
        var folder = input.Folder?.Trim() ?? string.Empty;
        var sqlText = input.SqlText;
        var now = DateTimeOffset.UtcNow;
        var createdAt = now;

        using (var db = CreateConnection(options))
        {
            db.Open();
            using (var checkCmd = db.CreateCommand())
            {
                checkCmd.CommandText = "SELECT created_at FROM saved_queries WHERE owner = $owner AND id = $id;";
                checkCmd.Parameters.AddWithValue("$owner", owner);
                checkCmd.Parameters.AddWithValue("$id", id);
                if (checkCmd.ExecuteScalar() is string existingCreated &&
                    DateTimeOffset.TryParse(existingCreated, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
                {
                    createdAt = parsed;
                }
            }

            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = """
                    INSERT INTO saved_queries(owner, id, connection_id, db_name, schema_name, name, folder, sql_text, created_at, updated_at)
                    VALUES ($owner, $id, $conn, $db, $schema, $name, $folder, $sql, $created, $updated)
                    ON CONFLICT(owner, id)
                    DO UPDATE SET
                        connection_id = excluded.connection_id,
                        db_name = excluded.db_name,
                        schema_name = excluded.schema_name,
                        name = excluded.name,
                        folder = excluded.folder,
                        sql_text = excluded.sql_text,
                        updated_at = excluded.updated_at;
                    """;
                cmd.Parameters.AddWithValue("$owner", owner);
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$conn", connectionId);
                cmd.Parameters.AddWithValue("$db", dbName);
                cmd.Parameters.AddWithValue("$schema", schemaName);
                cmd.Parameters.AddWithValue("$name", name);
                cmd.Parameters.AddWithValue("$folder", folder);
                cmd.Parameters.AddWithValue("$sql", sqlText);
                cmd.Parameters.AddWithValue("$created", createdAt.ToString("O", CultureInfo.InvariantCulture));
                cmd.Parameters.AddWithValue("$updated", now.ToString("O", CultureInfo.InvariantCulture));
                cmd.ExecuteNonQuery();
            }
        }

        return new SavedQueryItem(id, connectionId, dbName, schemaName, name, folder, sqlText, createdAt, now);
    }

    /// <summary>
    /// 删除当前账号名下指定标识的已保存 SQL 查询
    /// </summary>
    /// <param name="owner">桌面账号标识</param>
    /// <param name="id">查询标识</param>
    /// <returns>存在并成功删除时返回 true</returns>
    internal bool DeleteSavedQuery(long owner, string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        using (var db = CreateConnection(options))
        {
            db.Open();
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = "DELETE FROM saved_queries WHERE owner = $owner AND id = $id;";
                cmd.Parameters.AddWithValue("$owner", owner);
                cmd.Parameters.AddWithValue("$id", id.Trim());
                return cmd.ExecuteNonQuery() > 0;
            }
        }
    }

    /// <summary>
    /// 写入一条 SQL 执行历史并自动裁剪保留该账号最近 200 条记录
    /// </summary>
    /// <param name="owner">桌面账号标识</param>
    /// <param name="entry">执行历史条目</param>
    internal void AppendQueryHistory(long owner, QueryHistoryEntry entry)
    {
        using (var db = CreateConnection(options))
        {
            db.Open();
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = """
                    INSERT INTO query_history(
                        owner, id, connection_id, db_name, schema_name,
                        sql_text, classification, duration_ms, affected_rows, status, executed_at
                    )
                    VALUES (
                        $owner, $id, $conn, $db, $schema,
                        $sql, $cls, $duration, $affected, $status, $executed
                    );
                    DELETE FROM query_history
                    WHERE owner = $owner
                      AND id NOT IN (
                          SELECT id
                          FROM query_history
                          WHERE owner = $owner
                          ORDER BY executed_at DESC, id DESC
                          LIMIT $max_keep
                      );
                    """;
                cmd.Parameters.AddWithValue("$owner", owner);
                cmd.Parameters.AddWithValue("$id", entry.Id);
                cmd.Parameters.AddWithValue("$conn", entry.ConnectionId);
                cmd.Parameters.AddWithValue("$db", entry.DbName);
                cmd.Parameters.AddWithValue("$schema", entry.SchemaName);
                cmd.Parameters.AddWithValue("$sql", entry.SqlText.Length > 32768 ? entry.SqlText[..32768] : entry.SqlText);
                cmd.Parameters.AddWithValue("$cls", entry.Classification);
                cmd.Parameters.AddWithValue("$duration", entry.DurationMs);
                cmd.Parameters.AddWithValue("$affected", entry.AffectedRows);
                cmd.Parameters.AddWithValue("$status", entry.Status);
                cmd.Parameters.AddWithValue("$executed", entry.ExecutedAt.ToString("O", CultureInfo.InvariantCulture));
                cmd.Parameters.AddWithValue("$max_keep", MaxHistoryPerOwner);
                cmd.ExecuteNonQuery();
            }
        }
    }

    /// <summary>
    /// 查询当前账号最近的 SQL 执行历史记录, 最多返回 200 条
    /// </summary>
    /// <param name="owner">桌面账号标识</param>
    /// <param name="connectionId">可选连接标识过滤</param>
    /// <param name="limit">返回条数上限</param>
    /// <returns>按执行时间倒序排列的历史记录数组</returns>
    internal QueryHistoryEntry[] ListQueryHistory(long owner, string? connectionId = null, int limit = MaxHistoryPerOwner)
    {
        var connFilter = string.IsNullOrWhiteSpace(connectionId) ? null : connectionId.Trim();
        var effectiveLimit = limit <= 0 ? MaxHistoryPerOwner : Math.Min(limit, MaxHistoryPerOwner);

        using (var db = CreateConnection(options))
        {
            db.Open();
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = """
                    SELECT id, connection_id, db_name, schema_name, sql_text,
                           classification, duration_ms, affected_rows, status, executed_at
                    FROM query_history
                    WHERE owner = $owner
                      AND ($conn IS NULL OR connection_id = $conn)
                    ORDER BY executed_at DESC, id DESC
                    LIMIT $limit;
                    """;
                cmd.Parameters.AddWithValue("$owner", owner);
                cmd.Parameters.AddWithValue("$conn", (object?)connFilter ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$limit", effectiveLimit);
                using (var reader = cmd.ExecuteReader())
                {
                    var items = new List<QueryHistoryEntry>();
                    while (reader.Read())
                    {
                        items.Add(new QueryHistoryEntry(
                            Id: reader.GetString(0),
                            ConnectionId: reader.GetString(1),
                            DbName: reader.GetString(2),
                            SchemaName: reader.GetString(3),
                            SqlText: reader.GetString(4),
                            Classification: reader.GetString(5),
                            DurationMs: reader.GetInt64(6),
                            AffectedRows: reader.GetInt64(7),
                            Status: reader.GetString(8),
                            ExecutedAt: DateTimeOffset.Parse(reader.GetString(9), CultureInfo.InvariantCulture)));
                    }
                    return items.ToArray();
                }
            }
        }
    }

    /// <summary>
    /// 清空当前账号名下的 SQL 执行历史记录
    /// </summary>
    /// <param name="owner">桌面账号标识</param>
    /// <param name="connectionId">可选连接标识过滤</param>
    /// <returns>是否删除了至少一条历史记录</returns>
    internal bool ClearQueryHistory(long owner, string? connectionId = null)
    {
        var connFilter = string.IsNullOrWhiteSpace(connectionId) ? null : connectionId.Trim();
        using (var db = CreateConnection(options))
        {
            db.Open();
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = "DELETE FROM query_history WHERE owner = $owner AND ($conn IS NULL OR connection_id = $conn);";
                cmd.Parameters.AddWithValue("$owner", owner);
                cmd.Parameters.AddWithValue("$conn", (object?)connFilter ?? DBNull.Value);
                return cmd.ExecuteNonQuery() > 0;
            }
        }
    }
}
