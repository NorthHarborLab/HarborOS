using System.Diagnostics;
using System.Globalization;
using MySqlConnector;

namespace Harbor.DataStudio.Drivers;

/// <summary>
/// 提供 MySQL 与 MariaDB 网络数据库的数据工作台驱动实现, 只读连接统一运行于 START TRANSACTION READ ONLY 回滚事务内
/// </summary>
public sealed class MySqlDataStudioDriver : IDataStudioDriver
{
    /// <summary>
    /// 获取 MySQL 引擎标识
    /// </summary>
    public string Engine => DataStudioEngines.MySql;

    /// <summary>
    /// 测试目标 MySQL 或 MariaDB 实例连通性与服务端版本, 失败时返回不可达结果而不抛出
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>连通性测试结果</returns>
    public async Task<DataStudioTestResult> TestAsync(
        DataStudioConnectionSettings settings,
        CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            await using (var connection = CreateConnection(settings, DataStudioLimits.DefaultTimeoutSeconds))
            {
                await connection.OpenAsync(cancellationToken);
                await using (var cmd = connection.CreateCommand())
                {
                    cmd.CommandText = "SELECT VERSION();";
                    var version = Convert.ToString(await cmd.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
                    sw.Stop();
                    return new DataStudioTestResult(
                        Reachable: true,
                        Engine: Engine,
                        ServerVersion: string.IsNullOrWhiteSpace(version) ? connection.ServerVersion : version,
                        LatencyMs: Math.Max(1, sw.ElapsedMilliseconds),
                        ReadOnly: settings.ReadOnly,
                        Message: settings.ReadOnly ? "MySQL 只读连接测试成功" : "MySQL 读写连接测试成功");
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            return new DataStudioTestResult(
                Reachable: false,
                Engine: Engine,
                ServerVersion: null,
                LatencyMs: Math.Max(1, sw.ElapsedMilliseconds),
                ReadOnly: settings.ReadOnly,
                Message: "连接失败, 请检查地址, 凭据和 TLS 设置");
        }
    }

    /// <summary>
    /// 列出 MySQL 或 MariaDB 实例中的用户数据库 schema 及表, 视图, 函数与触发器对象
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <param name="schema">可选过滤数据库名</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>schema 列表与对象树</returns>
    public async Task<DataStudioObjectList> ListObjectsAsync(
        DataStudioConnectionSettings settings,
        string? schema,
        CancellationToken cancellationToken)
    {
        await using (var connection = CreateConnection(settings, DataStudioLimits.DefaultTimeoutSeconds))
        {
            await connection.OpenAsync(cancellationToken);
            await StartReadOnlyTransactionAsync(connection, cancellationToken);
            try
            {
                var schemas = new List<string>();
                await using (var schemaCmd = connection.CreateCommand())
                {
                    schemaCmd.CommandText = """
                                            SELECT SCHEMA_NAME
                                            FROM information_schema.SCHEMATA
                                            WHERE SCHEMA_NAME NOT IN ('information_schema', 'mysql', 'performance_schema', 'sys')
                                            ORDER BY SCHEMA_NAME;
                                            """;
                    await using (var reader = await schemaCmd.ExecuteReaderAsync(cancellationToken))
                    {
                        while (await reader.ReadAsync(cancellationToken))
                        {
                            schemas.Add(reader.GetString(0));
                        }
                    }
                }

                var filterSchema = !string.IsNullOrWhiteSpace(schema)
                    ? schema.Trim()
                    : string.IsNullOrWhiteSpace(settings.Database)
                        ? null
                        : settings.Database.Trim();

                var items = new List<DataStudioObjectItem>();
                await using (var objCmd = connection.CreateCommand())
                {
                    objCmd.CommandText = """
                                         SELECT TABLE_SCHEMA,
                                                TABLE_NAME,
                                                CASE WHEN TABLE_TYPE = 'VIEW' THEN 'view' ELSE 'table' END AS object_kind,
                                                TABLE_ROWS
                                         FROM information_schema.TABLES
                                         WHERE TABLE_SCHEMA NOT IN ('information_schema', 'mysql', 'performance_schema', 'sys')
                                           AND (@schema IS NULL OR TABLE_SCHEMA = @schema)
                                         UNION ALL
                                         SELECT ROUTINE_SCHEMA,
                                                ROUTINE_NAME,
                                                'function' AS object_kind,
                                                NULL AS TABLE_ROWS
                                         FROM information_schema.ROUTINES
                                         WHERE ROUTINE_SCHEMA NOT IN ('information_schema', 'mysql', 'performance_schema', 'sys')
                                           AND (@schema IS NULL OR ROUTINE_SCHEMA = @schema)
                                         UNION ALL
                                         SELECT TRIGGER_SCHEMA,
                                                TRIGGER_NAME,
                                                'trigger' AS object_kind,
                                                NULL AS TABLE_ROWS
                                         FROM information_schema.TRIGGERS
                                         WHERE TRIGGER_SCHEMA NOT IN ('information_schema', 'mysql', 'performance_schema', 'sys')
                                           AND (@schema IS NULL OR TRIGGER_SCHEMA = @schema)
                                         ORDER BY 1, 3, 2;
                                         """;
                    DataStudioDriverHelpers.AddParameter(objCmd, "@schema", filterSchema);
                    await using (var reader = await objCmd.ExecuteReaderAsync(cancellationToken))
                    {
                        while (await reader.ReadAsync(cancellationToken))
                        {
                            long? rows = reader.IsDBNull(3)
                                ? null
                                : Convert.ToInt64(reader.GetValue(3), CultureInfo.InvariantCulture);
                            items.Add(new DataStudioObjectItem(
                                Name: reader.GetString(1),
                                Schema: reader.GetString(0),
                                Kind: reader.GetString(2),
                                EstimatedRows: rows));
                        }
                    }
                }

                return new DataStudioObjectList(Engine, schemas.ToArray(), items.ToArray());
            }
            finally
            {
                await RollbackQuietlyAsync(connection);
            }
        }
    }

    /// <summary>
    /// 读取 MySQL 或 MariaDB 单表的列信息, 主键, 索引与 SHOW CREATE TABLE 建表 DDL
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <param name="schema">可选数据库 schema</param>
    /// <param name="table">表名或视图名</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>表结构描述</returns>
    public async Task<DataStudioTableDescription> DescribeTableAsync(
        DataStudioConnectionSettings settings,
        string? schema,
        string table,
        CancellationToken cancellationToken)
    {
        DataStudioDriverHelpers.ValidateIdentifier(table);
        var effectiveSchema = ResolveEffectiveSchema(settings, schema);
        var cleanTable = table.Trim();

        await using (var connection = CreateConnection(settings, DataStudioLimits.DefaultTimeoutSeconds))
        {
            await connection.OpenAsync(cancellationToken);
            await StartReadOnlyTransactionAsync(connection, cancellationToken);
            try
            {
                var columns = new List<DataStudioColumnInfo>();
                await using (var colCmd = connection.CreateCommand())
                {
                    colCmd.CommandText = """
                                         SELECT COLUMN_NAME,
                                                COLUMN_TYPE,
                                                IS_NULLABLE,
                                                COLUMN_KEY,
                                                COLUMN_DEFAULT
                                         FROM information_schema.COLUMNS
                                         WHERE TABLE_SCHEMA = @schema AND TABLE_NAME = @table
                                         ORDER BY ORDINAL_POSITION;
                                         """;
                    DataStudioDriverHelpers.AddParameter(colCmd, "@schema", effectiveSchema);
                    DataStudioDriverHelpers.AddParameter(colCmd, "@table", cleanTable);
                    await using (var reader = await colCmd.ExecuteReaderAsync(cancellationToken))
                    {
                        while (await reader.ReadAsync(cancellationToken))
                        {
                            columns.Add(new DataStudioColumnInfo(
                                Name: reader.GetString(0),
                                DataType: reader.GetString(1),
                                Nullable: string.Equals(reader.GetString(2), "YES", StringComparison.OrdinalIgnoreCase),
                                IsPrimaryKey: string.Equals(reader.GetString(3), "PRI", StringComparison.OrdinalIgnoreCase),
                                DefaultValue: reader.IsDBNull(4) ? null : Convert.ToString(reader.GetValue(4), CultureInfo.InvariantCulture)));
                        }
                    }
                }

                if (columns.Count == 0)
                {
                    throw new DataStudioException(404, "db_table_not_found", $"未找到目标表或视图: {effectiveSchema}.{cleanTable}");
                }

                var indexGroups = new Dictionary<string, (bool Unique, List<string> Columns)>(StringComparer.Ordinal);
                await using (var idxCmd = connection.CreateCommand())
                {
                    idxCmd.CommandText = """
                                         SELECT INDEX_NAME,
                                                NON_UNIQUE,
                                                COLUMN_NAME
                                         FROM information_schema.STATISTICS
                                         WHERE TABLE_SCHEMA = @schema AND TABLE_NAME = @table
                                         ORDER BY INDEX_NAME, SEQ_IN_INDEX;
                                         """;
                    DataStudioDriverHelpers.AddParameter(idxCmd, "@schema", effectiveSchema);
                    DataStudioDriverHelpers.AddParameter(idxCmd, "@table", cleanTable);
                    await using (var reader = await idxCmd.ExecuteReaderAsync(cancellationToken))
                    {
                        while (await reader.ReadAsync(cancellationToken))
                        {
                            var idxName = reader.GetString(0);
                            var nonUnique = Convert.ToInt32(reader.GetValue(1), CultureInfo.InvariantCulture) != 0;
                            var colName = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);
                            if (!indexGroups.TryGetValue(idxName, out var group))
                            {
                                group = (!nonUnique, new List<string>());
                                indexGroups[idxName] = group;
                            }

                            if (!string.IsNullOrEmpty(colName))
                            {
                                group.Columns.Add(colName);
                            }
                        }
                    }
                }

                string? ddl = null;
                try
                {
                    var qualified =
                        $"{DataStudioDriverHelpers.QuoteBacktick(effectiveSchema)}.{DataStudioDriverHelpers.QuoteBacktick(cleanTable)}";
                    await using (var ddlCmd = connection.CreateCommand())
                    {
                        ddlCmd.CommandText = $"SHOW CREATE TABLE {qualified};";
                        await using (var reader = await ddlCmd.ExecuteReaderAsync(cancellationToken))
                        {
                            if (await reader.ReadAsync(cancellationToken) && reader.FieldCount >= 2 && !reader.IsDBNull(1))
                            {
                                ddl = reader.GetString(1);
                            }
                        }
                    }
                }
                catch (MySqlException)
                {
                }

                var indexes = indexGroups
                    .Select(static pair => new DataStudioIndexInfo(pair.Key, pair.Value.Unique, pair.Value.Columns.ToArray()))
                    .ToArray();

                return new DataStudioTableDescription(
                    Schema: effectiveSchema,
                    Table: cleanTable,
                    Ddl: ddl,
                    Columns: columns.ToArray(),
                    Indexes: indexes);
            }
            finally
            {
                await RollbackQuietlyAsync(connection);
            }
        }
    }

    /// <summary>
    /// 按反引号转义标识符并在只读事务中参数化分页查询 MySQL 或 MariaDB 表数据
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <param name="request">分页, 排序与过滤请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>当前页行数据与总数</returns>
    public async Task<DataStudioTablePage> BrowseTableAsync(
        DataStudioConnectionSettings settings,
        DataStudioBrowseRequest request,
        CancellationToken cancellationToken)
    {
        var effectiveSchema = ResolveEffectiveSchema(settings, request.Schema);
        var page = Math.Max(1, request.Page);
        var pageSize = DataStudioLimits.ClampPageSize(request.PageSize);
        var offset = (long)(page - 1) * pageSize;
        var (timeoutSeconds, timeoutCts) = DataStudioDriverHelpers.CreateTimeoutScope(request.TimeoutSeconds, cancellationToken);
        using (timeoutCts)
        {
            var sw = Stopwatch.StartNew();
            await using (var connection = CreateConnection(settings, timeoutSeconds))
            {
                await connection.OpenAsync(timeoutCts.Token);
                await StartReadOnlyTransactionAsync(connection, timeoutCts.Token);
                try
                {
                    var qualifiedTable =
                        $"{DataStudioDriverHelpers.QuoteBacktick(effectiveSchema)}.{DataStudioDriverHelpers.QuoteBacktick(request.Table)}";
                    var (whereSql, hasParam, paramVal) = DataStudioDriverHelpers.BuildParameterizedFilter(
                        request.FilterColumn,
                        request.FilterOperator,
                        request.FilterValue,
                        DataStudioDriverHelpers.QuoteBacktick,
                        "@p_filter",
                        castColumnAsTextForLike: false);
                    var orderSql = DataStudioDriverHelpers.BuildOrderByClause(
                        request.SortColumn,
                        request.SortOrder,
                        DataStudioDriverHelpers.QuoteBacktick);

                    long total;
                    await using (var countCmd = connection.CreateCommand())
                    {
                        countCmd.CommandTimeout = timeoutSeconds;
                        countCmd.CommandText = $"SELECT COUNT(*) FROM {qualifiedTable}{whereSql};";
                        if (hasParam)
                        {
                            DataStudioDriverHelpers.AddParameter(countCmd, "@p_filter", paramVal);
                        }

                        total = Convert.ToInt64(await countCmd.ExecuteScalarAsync(timeoutCts.Token), CultureInfo.InvariantCulture);
                    }

                    await using (var dataCmd = connection.CreateCommand())
                    {
                        dataCmd.CommandTimeout = timeoutSeconds;
                        dataCmd.CommandText = $"SELECT * FROM {qualifiedTable}{whereSql}{orderSql} LIMIT @p_limit OFFSET @p_offset;";
                        if (hasParam)
                        {
                            DataStudioDriverHelpers.AddParameter(dataCmd, "@p_filter", paramVal);
                        }

                        DataStudioDriverHelpers.AddParameter(dataCmd, "@p_limit", pageSize);
                        DataStudioDriverHelpers.AddParameter(dataCmd, "@p_offset", offset);

                        await using (var reader = await dataCmd.ExecuteReaderAsync(timeoutCts.Token))
                        {
                            var (sets, _) = await DataStudioDriverHelpers.ReadResultSetsAsync(reader, request.Table, pageSize, timeoutCts.Token);
                            sw.Stop();
                            var first = sets.FirstOrDefault();
                            return new DataStudioTablePage(
                                Columns: first?.Columns ?? [],
                                Rows: first?.Rows ?? [],
                                Total: total,
                                Page: page,
                                PageSize: pageSize,
                                DurationMs: Math.Max(1, sw.ElapsedMilliseconds));
                        }
                    }
                }
                catch (MySqlException ex)
                {
                    throw new DataStudioException(400, "db_query_failed", ex.Message, ex);
                }
                finally
                {
                    await RollbackQuietlyAsync(connection);
                }
            }
        }
    }

    /// <summary>
    /// 执行 MySQL 或 MariaDB 用户 SQL 批次, 只读连接开启 START TRANSACTION READ ONLY 并在结束后回滚
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <param name="request">SQL 文本与行数超时限制</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>逐条语句结果集</returns>
    public async Task<DataStudioExecutionResult> ExecuteAsync(
        DataStudioConnectionSettings settings,
        DataStudioExecuteRequest request,
        CancellationToken cancellationToken)
    {
        var statements = SqlStatementClassifier.Split(request.Sql);
        var classification = SqlStatementClassifier.Classify(request.Sql);
        if (settings.ReadOnly && !string.Equals(classification, SqlStatementClassifier.Read, StringComparison.Ordinal))
        {
            throw new DataStudioException(403, "db_connection_readonly", "当前 MySQL 连接为只读模式, 禁止执行写入或 DDL 语句");
        }

        var maxRows = DataStudioLimits.ClampRows(request.MaxRows);
        var (timeoutSeconds, timeoutCts) = DataStudioDriverHelpers.CreateTimeoutScope(request.TimeoutSeconds, cancellationToken);
        using (timeoutCts)
        {
            var sw = Stopwatch.StartNew();
            await using (var connection = CreateConnection(settings, timeoutSeconds))
            {
                await connection.OpenAsync(timeoutCts.Token);

                var allSets = new List<DataStudioResultSet>(statements.Count);
                long totalAffected = 0;

                try
                {
                    if (settings.ReadOnly)
                    {
                        await StartReadOnlyTransactionAsync(connection, timeoutCts.Token);
                    }

                    for (var index = 0; index < statements.Count; index++)
                    {
                        var stmt = statements[index];
                        await using (var command = connection.CreateCommand())
                        {
                            command.CommandTimeout = timeoutSeconds;
                            command.CommandText = stmt.Text;

                            await using (var reader = await command.ExecuteReaderAsync(timeoutCts.Token))
                            {
                                var (sets, affected) = await DataStudioDriverHelpers.ReadResultSetsAsync(
                                    reader,
                                    $"语句 {index + 1} ({stmt.Keyword})",
                                    maxRows,
                                    timeoutCts.Token);
                                allSets.AddRange(sets);
                                totalAffected += affected;
                            }
                        }
                    }
                }
                catch (MySqlException ex) when (ex.Number == 1792)
                {
                    throw new DataStudioException(403, "db_connection_readonly", $"MySQL 只读事务拒绝写入操作: {ex.Message}", ex);
                }
                catch (MySqlException ex)
                {
                    throw new DataStudioException(400, "db_query_failed", ex.Message, ex);
                }
                finally
                {
                    if (settings.ReadOnly)
                    {
                        await RollbackQuietlyAsync(connection);
                    }
                }

                sw.Stop();
                return new DataStudioExecutionResult(
                    Classification: classification,
                    DurationMs: Math.Max(1, sw.ElapsedMilliseconds),
                    TotalAffectedRows: totalAffected,
                    ResultSets: allSets.ToArray());
            }
        }
    }

    /// <summary>
    /// 解析有效的 MySQL 数据库 schema 名称, 均为空时抛出 400
    /// </summary>
    /// <param name="settings">连接参数</param>
    /// <param name="schema">请求显式传入的 schema</param>
    /// <returns>非空 schema 名称</returns>
    private static string ResolveEffectiveSchema(DataStudioConnectionSettings settings, string? schema)
    {
        if (!string.IsNullOrWhiteSpace(schema))
        {
            return schema.Trim();
        }

        if (!string.IsNullOrWhiteSpace(settings.Database))
        {
            return settings.Database.Trim();
        }

        throw new DataStudioException(400, "db_schema_required", "MySQL 表结构与数据浏览必须指定数据库 Schema 名称");
    }

    /// <summary>
    /// 在已打开的 MySQL 连接上启动引擎级只读事务
    /// </summary>
    /// <param name="connection">已打开连接</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>异步命令完成任务</returns>
    private static async Task StartReadOnlyTransactionAsync(MySqlConnection connection, CancellationToken cancellationToken)
    {
        await using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "START TRANSACTION READ ONLY;";
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    /// <summary>
    /// 安静回滚当前连接上的只读事务
    /// </summary>
    /// <param name="connection">已打开连接</param>
    /// <returns>异步回滚任务</returns>
    private static async Task RollbackQuietlyAsync(MySqlConnection connection)
    {
        try
        {
            await using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = "ROLLBACK;";
                await cmd.ExecuteNonQueryAsync(CancellationToken.None);
            }
        }
        catch (Exception)
        {
        }
    }

    /// <summary>
    /// 按连接参数构造禁用长驻连接池与本地文件导入的 MySqlConnection
    /// </summary>
    /// <param name="settings">连接参数</param>
    /// <param name="timeoutSeconds">命令超时秒数</param>
    /// <returns>未打开的 MySqlConnection</returns>
    private static MySqlConnection CreateConnection(DataStudioConnectionSettings settings, int timeoutSeconds)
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
}
