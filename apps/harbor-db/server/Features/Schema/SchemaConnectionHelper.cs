using System.Data.Common;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Harbor.AppSdk;
using Harbor.DataStudio.Drivers;
using Microsoft.Data.Sqlite;
using MySqlConnector;
using Npgsql;

namespace Harbor.DataStudio;

/// <summary>
/// 提供目录内省与结构设计器共用的跨库连接解析, 写门控审计, 标识符方言转义与安全脚本执行原语
/// </summary>
internal static class SchemaConnectionHelper
{
    /// <summary>
    /// 校验合法 SQL 数据类型与精度表达式的白名单模式, 阻断分号与注释注入
    /// </summary>
    private static readonly Regex SafeTypePattern = new(
        @"^[A-Za-z_][A-Za-z0-9_\s,\(\)\[\]]*$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// 解析目标关系型连接参数并在需要时覆盖当前操作的上下文数据库名
    /// </summary>
    /// <param name="studio">工作台协调服务</param>
    /// <param name="owner">当前桌面账号标识</param>
    /// <param name="connectionId">已保存连接标识</param>
    /// <param name="sqliteFilePath">临时或已授权的 SQLite 文件令牌</param>
    /// <param name="databaseOverride">可选覆盖的目标数据库名</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>确保属于关系型引擎的连接参数快照</returns>
    public static async Task<DataStudioConnectionSettings> ResolveRelationalAsync(
        Studio studio,
        long owner,
        string? connectionId,
        string? sqliteFilePath,
        string? databaseOverride,
        CancellationToken ct)
    {
        var settings = await studio.ResolveAsync(owner, connectionId, sqliteFilePath, ct);
        if (settings.Engine is not (DataStudioEngines.Postgres or DataStudioEngines.MySql or DataStudioEngines.Sqlite))
        {
            throw new DataStudioException(400, "db_not_relational", "该设计器功能仅支持 PostgreSQL, MySQL 或 SQLite 关系型连接");
        }

        if (databaseOverride is not null && settings.Engine is DataStudioEngines.Postgres or DataStudioEngines.MySql)
        {
            var trimmed = databaseOverride.Trim();
            if (trimmed.Contains('\0', StringComparison.Ordinal))
            {
                throw new DataStudioException(400, "db_identifier_invalid", "数据库名称不能包含空字节");
            }

            if (trimmed.Length > 0 || settings.Engine == DataStudioEngines.MySql)
            {
                settings = settings with { Database = trimmed };
            }
        }

        return settings;
    }

    /// <summary>
    /// 执行所有结构变更与运维写操作的只读锁检查, 428 二次确认门控与执行前防篡改审计记录
    /// </summary>
    /// <param name="sdk">内核 SDK 客户端</param>
    /// <param name="owner">当前桌面账号标识</param>
    /// <param name="connectionId">连接标识, 临时文件时为空</param>
    /// <param name="settings">已解析连接参数</param>
    /// <param name="confirmWrite">用户确认写入标志</param>
    /// <param name="previewOnly">是否为纯预览模式</param>
    /// <param name="action">审计动作稳定分类名</param>
    /// <param name="detail">不含密码与敏感明文的附加审计摘要</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>授权校验与审计落盘任务</returns>
    public static async Task EnsureWriteAuthorizedAsync(
        IHarborKernelSdkClient sdk,
        long owner,
        string? connectionId,
        DataStudioConnectionSettings settings,
        bool confirmWrite,
        bool previewOnly,
        string action,
        string? detail,
        CancellationToken ct)
    {
        if (previewOnly)
        {
            return;
        }

        if (settings.ReadOnly)
        {
            throw new DataStudioException(403, "db_connection_readonly", "当前连接为只读模式, 禁止执行写入或 DDL 变更");
        }

        if (settings.Engine == DataStudioEngines.Sqlite)
        {
            var fileInfo = SqliteFileProbe.Inspect(settings.SqliteFilePath);
            if (!fileInfo.WritableByProcess)
            {
                throw new DataStudioException(403, "sqlite_file_readonly", "系统未授权写入该 SQLite 文件");
            }
        }

        if (!confirmWrite)
        {
            throw new DataStudioException(428, "db_write_confirmation_required", "该操作将更改数据或结构, 请确认后继续");
        }

        var targetId = string.IsNullOrWhiteSpace(connectionId) ? "sqlite" : connectionId.Trim();
        var summary = string.IsNullOrWhiteSpace(detail)
            ? $"account={owner} engine={settings.Engine}"
            : $"account={owner} engine={settings.Engine} {detail}";
        await sdk.WriteAuditAsync(new("harbor-db", action, targetId, "success", summary), ct);
    }

    /// <summary>
    /// 返回指定关系型引擎支持的特性能力矩阵
    /// </summary>
    /// <param name="engine">规范化引擎标识</param>
    /// <returns>对应引擎特性布尔矩阵</returns>
    public static EngineFeatureCapabilities GetCapabilities(string engine) => engine switch
    {
        DataStudioEngines.Postgres => new EngineFeatureCapabilities(
            Schemas: true,
            Databases: true,
            MaterializedViews: true,
            Sequences: true,
            Types: true,
            Excludes: true,
            Rules: true,
            Roles: true,
            Users: true,
            Routines: true,
            Procedures: true,
            Events: false,
            Triggers: true,
            Partitions: true,
            PhysicalColumnReorder: false,
            TableRebuild: false,
            Pragma: false,
            Engines: false,
            Charsets: false,
            Collations: true,
            SessionMonitor: true,
            SessionsMonitor: true,
            Comments: true),
        DataStudioEngines.MySql => new EngineFeatureCapabilities(
            Schemas: false,
            Databases: true,
            MaterializedViews: false,
            Sequences: false,
            Types: false,
            Excludes: false,
            Rules: false,
            Roles: false,
            Users: true,
            Routines: true,
            Procedures: true,
            Events: true,
            Triggers: true,
            Partitions: true,
            PhysicalColumnReorder: true,
            TableRebuild: false,
            Pragma: false,
            Engines: true,
            Charsets: true,
            Collations: true,
            SessionMonitor: true,
            SessionsMonitor: true,
            Comments: true),
        _ => new EngineFeatureCapabilities(
            Schemas: false,
            Databases: false,
            MaterializedViews: false,
            Sequences: false,
            Types: false,
            Excludes: false,
            Rules: false,
            Roles: false,
            Users: false,
            Routines: false,
            Procedures: false,
            Events: false,
            Triggers: true,
            Partitions: false,
            PhysicalColumnReorder: false,
            TableRebuild: true,
            Pragma: true,
            Engines: false,
            Charsets: false,
            Collations: true,
            SessionMonitor: false,
            SessionsMonitor: false,
            Comments: true),
    };

    /// <summary>
    /// 按引擎方言转义单个数据库标识符
    /// </summary>
    /// <param name="engine">引擎标识</param>
    /// <param name="identifier">待转义表名, 列名或约束名</param>
    /// <returns>安全转义后的标识符文本</returns>
    public static string QuoteIdentifier(string engine, string? identifier) =>
        engine == DataStudioEngines.MySql
            ? DataStudioDriverHelpers.QuoteBacktick(identifier)
            : DataStudioDriverHelpers.QuoteDoubleQuote(identifier);

    /// <summary>
    /// 按引擎方言拼接带模式或数据库前缀的限定对象名称
    /// </summary>
    /// <param name="engine">引擎标识</param>
    /// <param name="database">可选数据库名, MySQL 用作库前缀</param>
    /// <param name="schema">可选模式名, PostgreSQL 默认 public</param>
    /// <param name="objectName">目标对象名</param>
    /// <returns>安全转义后的完整限定对象名</returns>
    public static string QuoteQualifiedObject(string engine, string? database, string? schema, string objectName)
    {
        if (engine == DataStudioEngines.Postgres)
        {
            var pgSchema = string.IsNullOrWhiteSpace(schema) ? "public" : schema.Trim();
            return $"{DataStudioDriverHelpers.QuoteDoubleQuote(pgSchema)}.{DataStudioDriverHelpers.QuoteDoubleQuote(objectName)}";
        }

        if (engine == DataStudioEngines.MySql)
        {
            var myDb = !string.IsNullOrWhiteSpace(database)
                ? database.Trim()
                : !string.IsNullOrWhiteSpace(schema)
                    ? schema.Trim()
                    : null;
            return string.IsNullOrWhiteSpace(myDb)
                ? DataStudioDriverHelpers.QuoteBacktick(objectName)
                : $"{DataStudioDriverHelpers.QuoteBacktick(myDb)}.{DataStudioDriverHelpers.QuoteBacktick(objectName)}";
        }

        return DataStudioDriverHelpers.QuoteDoubleQuote(objectName);
    }

    /// <summary>
    /// 按引擎方言安全转义单引号包裹的 SQL 字符串字面量
    /// </summary>
    /// <param name="engine">引擎标识</param>
    /// <param name="literal">原始字符串</param>
    /// <returns>带单引号的安全 SQL 字面量</returns>
    public static string QuoteLiteral(string engine, string? literal)
    {
        var value = literal ?? string.Empty;
        if (value.Contains('\0', StringComparison.Ordinal))
        {
            throw new DataStudioException(400, "db_literal_invalid", "SQL 字面量不能包含空字节");
        }

        if (engine == DataStudioEngines.MySql)
        {
            var escaped = value
                .Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("'", "''", StringComparison.Ordinal)
                .Replace("\r", "\\r", StringComparison.Ordinal)
                .Replace("\n", "\\n", StringComparison.Ordinal);
            return $"'{escaped}'";
        }

        return $"'{value.Replace("'", "''", StringComparison.Ordinal)}'";
    }

    /// <summary>
    /// 校验字段数据类型声明文本合法且未夹带分号或注释注入片段
    /// </summary>
    /// <param name="dataType">字段类型声明</param>
    /// <returns>去除首尾空白后的安全类型文本</returns>
    public static string SanitizeDataType(string? dataType)
    {
        if (string.IsNullOrWhiteSpace(dataType))
        {
            throw new DataStudioException(400, "db_datatype_invalid", "字段数据类型不能为空");
        }

        var trimmed = dataType.Trim();
        if (trimmed.Length > 128 ||
            !SafeTypePattern.IsMatch(trimmed) ||
            trimmed.Contains("--", StringComparison.Ordinal) ||
            trimmed.Contains("/*", StringComparison.Ordinal))
        {
            throw new DataStudioException(400, "db_datatype_invalid", $"非法的字段数据类型声明: {trimmed}");
        }

        return trimmed;
    }

    /// <summary>
    /// 校验 DDL 嵌入的布尔或计算表达式非空且不包含顶层语句分号结束符
    /// </summary>
    /// <param name="expression">待嵌入表达式文本</param>
    /// <param name="label">错误提示对应的字段名称</param>
    /// <returns>清理首尾空白后的表达式</returns>
    public static string ValidateInlineExpression(string? expression, string label)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            throw new DataStudioException(400, "db_expression_invalid", $"{label}不能为空");
        }

        var trimmed = expression.Trim();
        if (trimmed.Contains('\0', StringComparison.Ordinal) || ContainsUnquotedSemicolon(trimmed))
        {
            throw new DataStudioException(400, "db_expression_invalid", $"{label}不能包含未加引号的分号或空字节");
        }

        return trimmed;
    }

    /// <summary>
    /// 检测 SQL 表达式在单引号, 双引号与反引号之外是否含有分号以防止多语句拼接注入
    /// </summary>
    /// <param name="text">待扫描表达式</param>
    /// <returns>存在顶层分号时返回 true</returns>
    public static bool ContainsUnquotedSemicolon(string text)
    {
        var i = 0;
        while (i < text.Length)
        {
            var ch = text[i];
            if (ch is '\'' or '"' or '`')
            {
                var quote = ch;
                i++;
                while (i < text.Length)
                {
                    if (text[i] == '\\' && quote == '\'')
                    {
                        i += 2;
                        continue;
                    }

                    if (text[i] == quote)
                    {
                        if (i + 1 < text.Length && text[i + 1] == quote)
                        {
                            i += 2;
                            continue;
                        }

                        i++;
                        break;
                    }

                    i++;
                }

                continue;
            }

            if (ch == ';')
            {
                return true;
            }

            i++;
        }

        return false;
    }

    /// <summary>
    /// 解析有效的 PostgreSQL 模式名或 SQLite main 模式名, MySQL 下返回有效数据库名
    /// </summary>
    /// <param name="settings">连接参数</param>
    /// <param name="database">请求传入的数据库名</param>
    /// <param name="schema">请求传入的模式名</param>
    /// <returns>有效数据库与模式二元组</returns>
    public static (string? EffectiveDatabase, string EffectiveSchema) ResolveNamespace(
        DataStudioConnectionSettings settings,
        string? database,
        string? schema)
    {
        if (settings.Engine == DataStudioEngines.Postgres)
        {
            var db = !string.IsNullOrWhiteSpace(database)
                ? database.Trim()
                : !string.IsNullOrWhiteSpace(settings.Database)
                    ? settings.Database.Trim()
                    : "postgres";
            var sc = string.IsNullOrWhiteSpace(schema) ? "public" : schema.Trim();
            return (db, sc);
        }

        if (settings.Engine == DataStudioEngines.MySql)
        {
            var db = !string.IsNullOrWhiteSpace(database)
                ? database.Trim()
                : !string.IsNullOrWhiteSpace(schema)
                    ? schema.Trim()
                    : !string.IsNullOrWhiteSpace(settings.Database)
                        ? settings.Database.Trim()
                        : null;
            if (string.IsNullOrWhiteSpace(db))
            {
                throw new DataStudioException(400, "db_schema_required", "MySQL 操作必须指定目标数据库名称");
            }

            return (db, db);
        }

        return ("main", "main");
    }

    /// <summary>
    /// 按连接参数构造禁用长驻连接池的 PostgreSQL 精简数据源
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <param name="timeoutSeconds">命令超时秒数</param>
    /// <returns>支持 TLS 与数组类型的 NpgsqlDataSource</returns>
    public static NpgsqlDataSource CreatePostgresSource(DataStudioConnectionSettings settings, int timeoutSeconds = 30)
    {
        if (string.IsNullOrWhiteSpace(settings.Host))
        {
            throw new DataStudioException(400, "db_host_required", "PostgreSQL 连接必须指定主机地址");
        }

        var sslMode = settings.SslMode?.Trim().ToLowerInvariant() switch
        {
            "disable" or "none" => SslMode.Disable,
            "require" => SslMode.Require,
            "verify-ca" => SslMode.VerifyCA,
            "verify-full" => SslMode.VerifyFull,
            _ => SslMode.Prefer,
        };

        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = settings.Host.Trim(),
            Port = settings.Port is > 0 ? settings.Port.Value : 5432,
            Database = string.IsNullOrWhiteSpace(settings.Database) ? "postgres" : settings.Database.Trim(),
            Username = string.IsNullOrWhiteSpace(settings.Username) ? "postgres" : settings.Username.Trim(),
            Password = settings.Password,
            SslMode = sslMode,
            Pooling = false,
            Timeout = Math.Min(15, timeoutSeconds),
            CommandTimeout = timeoutSeconds,
            ApplicationName = "Harbor.DataStudio",
        };

        return new NpgsqlSlimDataSourceBuilder(builder.ConnectionString)
            .EnableTransportSecurity()
            .EnableArrays()
            .Build();
    }

    /// <summary>
    /// 按连接参数构造禁用连接池与本地文件读取的 MySqlConnection
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <param name="timeoutSeconds">命令超时秒数</param>
    /// <returns>未打开的 MySqlConnection 实例</returns>
    public static MySqlConnection CreateMySqlConnection(DataStudioConnectionSettings settings, int timeoutSeconds = 30)
    {
        if (string.IsNullOrWhiteSpace(settings.Host))
        {
            throw new DataStudioException(400, "db_host_required", "MySQL 连接必须指定主机地址");
        }

        var sslMode = settings.SslMode?.Trim().ToLowerInvariant() switch
        {
            "disable" or "none" => MySqlSslMode.None,
            "require" => MySqlSslMode.Required,
            "verify-ca" => MySqlSslMode.VerifyCA,
            "verify-full" => MySqlSslMode.VerifyFull,
            _ => MySqlSslMode.Preferred,
        };

        var builder = new MySqlConnectionStringBuilder
        {
            Server = settings.Host.Trim(),
            Port = settings.Port is > 0 ? (uint)settings.Port.Value : 3306u,
            Database = string.IsNullOrWhiteSpace(settings.Database) ? string.Empty : settings.Database.Trim(),
            UserID = string.IsNullOrWhiteSpace(settings.Username) ? "root" : settings.Username.Trim(),
            Password = settings.Password ?? string.Empty,
            SslMode = sslMode,
            Pooling = false,
            AllowLoadLocalInfile = false,
            AllowUserVariables = true,
            ConnectionTimeout = (uint)Math.Min(15, timeoutSeconds),
            DefaultCommandTimeout = (uint)timeoutSeconds,
            ApplicationName = "Harbor.DataStudio",
        };

        return new MySqlConnection(builder.ConnectionString);
    }

    /// <summary>
    /// 通过 ProfileStore.CreateConnection 门控创建已打开并挂载单文件授权回调的 SQLite 连接
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <param name="readOnly">是否以引擎只读模式打开</param>
    /// <param name="timeoutSeconds">默认命令超时秒数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>已打开并受保护的 SqliteConnection</returns>
    public static async Task<SqliteConnection> OpenSqliteConnectionAsync(
        DataStudioConnectionSettings settings,
        bool readOnly,
        int timeoutSeconds,
        CancellationToken ct)
    {
        var fileInfo = SqliteFileProbe.Inspect(settings.SqliteFilePath);
        if (!readOnly && (settings.ReadOnly || !fileInfo.WritableByProcess))
        {
            throw new DataStudioException(403, "sqlite_file_readonly", "当前 SQLite 文件未授权写入或连接为只读模式");
        }

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = fileInfo.FilePath,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite,
            Pooling = false,
            DefaultTimeout = timeoutSeconds,
        };

        var connection = ProfileStore.CreateConnection(builder);
        try
        {
            await connection.OpenAsync(ct);
            var rc = SQLitePCL.raw.sqlite3_set_authorizer(
                connection.Handle,
                static (_, action, arg, _, _, _) =>
                    action is SQLitePCL.raw.SQLITE_ATTACH or SQLitePCL.raw.SQLITE_DETACH ||
                    (action == SQLitePCL.raw.SQLITE_PRAGMA && arg?.ToLowerInvariant() is
                        "writable_schema" or "temp_store_directory" or "data_store_directory")
                        ? SQLitePCL.raw.SQLITE_DENY
                        : SQLitePCL.raw.SQLITE_OK,
                null);
            if (rc != SQLitePCL.raw.SQLITE_OK)
            {
                throw new DataStudioException(403, "sqlite_authorizer", "无法启用 SQLite 单文件隔离保护");
            }

            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// 在目标数据库按顺序执行一组 DDL 或维护语句, 支持原子事务或无事务执行模式
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <param name="statements">待执行语句列表</param>
    /// <param name="useTransaction">是否使用单个事务包裹全部语句</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>捕获到的可选结果集数组</returns>
    public static async Task<DataStudioResultSet[]> ExecuteStatementsAsync(
        DataStudioConnectionSettings settings,
        IReadOnlyList<string> statements,
        bool useTransaction,
        CancellationToken ct)
    {
        if (statements.Count == 0)
        {
            return [];
        }

        if (settings.Engine == DataStudioEngines.Postgres)
        {
            await using (var source = CreatePostgresSource(settings))
            {
                await using (var conn = source.CreateConnection())
                {
                    await conn.OpenAsync(ct);
                    return await RunDbStatementsAsync(conn, statements, useTransaction, "PostgreSQL", ct);
                }
            }
        }

        if (settings.Engine == DataStudioEngines.MySql)
        {
            await using (var conn = CreateMySqlConnection(settings))
            {
                await conn.OpenAsync(ct);
                // MySQL DDL 自带隐式提交, 关闭外层事务包裹以避免无意义空回滚报错
                return await RunDbStatementsAsync(conn, statements, false, "MySQL", ct);
            }
        }

        await using (var sqliteConn = await OpenSqliteConnectionAsync(settings, readOnly: false, 30, ct))
        {
            using (ct.Register(() => SQLitePCL.raw.sqlite3_interrupt(sqliteConn.Handle)))
            {
                // 若脚本自身已包含 BEGIN TRANSACTION 与 PRAGMA foreign_keys 控制, 直接逐句执行并在异常时安全回滚
                var selfManagedTx = statements.Any(static s =>
                    s.StartsWith("BEGIN ", StringComparison.OrdinalIgnoreCase) ||
                    s.StartsWith("PRAGMA foreign_keys", StringComparison.OrdinalIgnoreCase));
                return await RunDbStatementsAsync(sqliteConn, statements, useTransaction && !selfManagedTx, "SQLite", ct);
            }
        }
    }

    /// <summary>
    /// 在已打开的通用 DbConnection 上逐句执行语句并在失败时回滚未提交状态
    /// </summary>
    /// <param name="connection">已打开连接</param>
    /// <param name="statements">待执行语句列表</param>
    /// <param name="useTransaction">是否开启 ADO.NET 事务</param>
    /// <param name="engineLabel">用于异常映射的引擎显示名</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>收集到的结果集数组</returns>
    private static async Task<DataStudioResultSet[]> RunDbStatementsAsync(
        DbConnection connection,
        IReadOnlyList<string> statements,
        bool useTransaction,
        string engineLabel,
        CancellationToken ct)
    {
        var collected = new List<DataStudioResultSet>();
        DbTransaction? tx = null;
        var hasManualBegin = false;

        try
        {
            if (useTransaction)
            {
                tx = await connection.BeginTransactionAsync(ct);
            }

            for (var i = 0; i < statements.Count; i++)
            {
                var sql = statements[i].Trim();
                if (sql.Length == 0)
                {
                    continue;
                }

                if (sql.StartsWith("BEGIN", StringComparison.OrdinalIgnoreCase))
                {
                    hasManualBegin = true;
                }
                else if (sql.StartsWith("COMMIT", StringComparison.OrdinalIgnoreCase))
                {
                    hasManualBegin = false;
                }

                await using (var cmd = connection.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandTimeout = DataStudioLimits.DefaultTimeoutSeconds;
                    cmd.CommandText = sql;
                    await using (var reader = await cmd.ExecuteReaderAsync(ct))
                    {
                        var (sets, _) = await DataStudioDriverHelpers.ReadResultSetsAsync(
                            reader,
                            $"语句 {i + 1}",
                            DataStudioLimits.DefaultMaxRows,
                            ct);
                        collected.AddRange(sets);
                    }
                }
            }

            if (tx is not null)
            {
                await tx.CommitAsync(ct);
            }

            return collected.ToArray();
        }
        catch (Exception ex) when (ex is PostgresException or MySqlException or SqliteException)
        {
            if (tx is not null)
            {
                try
                {
                    await tx.RollbackAsync(CancellationToken.None);
                }
                catch
                {
                }
            }
            else if (hasManualBegin)
            {
                await TryRecoverManualSqliteTransactionAsync(connection);
            }

            var msg = ex switch
            {
                PostgresException pgEx => pgEx.MessageText,
                _ => ex.Message,
            };
            throw new DataStudioException(400, "db_query_failed", $"{engineLabel} 执行失败: {msg}", ex);
        }
        finally
        {
            if (tx is not null)
            {
                await tx.DisposeAsync();
            }
        }
    }

    /// <summary>
    /// 当 SQLite 自管表重建脚本中途失败时回滚手动事务并恢复外键约束开关
    /// </summary>
    /// <param name="connection">当前 SQLite 连接</param>
    /// <returns>异步清理任务</returns>
    private static async Task TryRecoverManualSqliteTransactionAsync(DbConnection connection)
    {
        try
        {
            await using (var rollbackCmd = connection.CreateCommand())
            {
                rollbackCmd.CommandText = "ROLLBACK;";
                await rollbackCmd.ExecuteNonQueryAsync(CancellationToken.None);
            }
        }
        catch
        {
        }

        try
        {
            await using (var fkCmd = connection.CreateCommand())
            {
                fkCmd.CommandText = "PRAGMA foreign_keys=ON;";
                await fkCmd.ExecuteNonQueryAsync(CancellationToken.None);
            }
        }
        catch
        {
        }
    }

    /// <summary>
    /// 将语句序列规范化为末尾带分号的多行可读 SQL 脚本
    /// </summary>
    /// <param name="statements">单条 SQL 语句序列</param>
    /// <returns>换行拼接的完整 SQL 文本</returns>
    public static string JoinSqlStatements(IReadOnlyList<string> statements)
    {
        if (statements.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        for (var i = 0; i < statements.Count; i++)
        {
            var stmt = statements[i].Trim();
            if (stmt.Length == 0)
            {
                continue;
            }

            if (sb.Length > 0)
            {
                sb.AppendLine();
            }

            sb.Append(stmt);
            if (!stmt.EndsWith(';'))
            {
                sb.Append(';');
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// 将数据库原始类型声明拆解为基础类型名, 长度精度, 小数位数与数组维度
    /// </summary>
    /// <param name="rawType">数据库返回的声明类型如 varchar(255) 或 numeric(10,2)[]</param>
    /// <returns>基础类型, 长度, 小数位与数组维度四元组</returns>
    public static (string BaseType, int? Length, int? Scale, int ArrayDims) ParseDeclaredType(string? rawType)
    {
        if (string.IsNullOrWhiteSpace(rawType))
        {
            return ("TEXT", null, null, 0);
        }

        var text = rawType.Trim();
        var arrayDims = 0;
        while (text.EndsWith("[]", StringComparison.Ordinal))
        {
            arrayDims++;
            text = text[..^2].TrimEnd();
        }

        // 剥离 MySQL 类型尾部的 unsigned / zerofill 修饰词
        text = Regex.Replace(text, @"\b(unsigned|zerofill)\b", string.Empty, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Trim();

        var openParen = text.IndexOf('(');
        var closeParen = text.LastIndexOf(')');
        if (openParen > 0 && closeParen > openParen)
        {
            var prefix = text[..openParen].Trim();
            var suffix = text[(closeParen + 1)..].Trim();
            var inside = text[(openParen + 1)..closeParen].Trim();
            var parts = inside.Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length == 1 && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var len))
            {
                var baseName = string.IsNullOrEmpty(suffix) ? prefix : $"{prefix} {suffix}";
                return (baseName, len, null, arrayDims);
            }

            if (parts.Length == 2 &&
                int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var prec) &&
                int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var scale))
            {
                var baseName = string.IsNullOrEmpty(suffix) ? prefix : $"{prefix} {suffix}";
                return (baseName, prec, scale, arrayDims);
            }
        }

        return (text, null, null, arrayDims);
    }
}
