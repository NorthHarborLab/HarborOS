using System.Diagnostics;
using System.Globalization;
using System.Text;
using Npgsql;

namespace Harbor.DataStudio.Drivers;

/// <summary>
/// 提供 PostgreSQL 网络数据库的数据工作台驱动实现, 只读连接统一运行于 SET TRANSACTION READ ONLY 回滚事务内
/// </summary>
public sealed class PostgresDataStudioDriver : IDataStudioDriver
{
    /// <summary>
    /// 获取 PostgreSQL 引擎标识
    /// </summary>
    public string Engine => DataStudioEngines.Postgres;

    /// <summary>
    /// 测试目标 PostgreSQL 实例连通性与服务端版本, 失败时返回不可达结果而不抛出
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
            await using (var source = CreateSource(settings, DataStudioLimits.DefaultTimeoutSeconds))
            {
                await using (var connection = source.CreateConnection())
                {
                    await connection.OpenAsync(cancellationToken);
                    await using (var cmd = connection.CreateCommand())
                    {
                        cmd.CommandText = "SHOW server_version;";
                        var version = Convert.ToString(await cmd.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
                        sw.Stop();
                        return new DataStudioTestResult(
                            Reachable: true,
                            Engine: Engine,
                            ServerVersion: string.IsNullOrWhiteSpace(version) ? connection.PostgreSqlVersion.ToString() : $"PostgreSQL {version}",
                            LatencyMs: Math.Max(1, sw.ElapsedMilliseconds),
                            ReadOnly: settings.ReadOnly,
                            Message: settings.ReadOnly ? "PostgreSQL 只读连接测试成功" : "PostgreSQL 读写连接测试成功");
                    }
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
    /// 列出 PostgreSQL 实例中的用户 schema 及表, 视图, 索引, 函数与触发器对象
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <param name="schema">可选过滤 schema</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>schema 列表与对象树</returns>
    public async Task<DataStudioObjectList> ListObjectsAsync(
        DataStudioConnectionSettings settings,
        string? schema,
        CancellationToken cancellationToken)
    {
        await using (var source = CreateSource(settings, DataStudioLimits.DefaultTimeoutSeconds))
        {
            await using (var connection = source.CreateConnection())
            {
                await connection.OpenAsync(cancellationToken);
                await using (var tx = await connection.BeginTransactionAsync(cancellationToken))
                {
                    try
                    {
                        await SetReadOnlyTransactionAsync(connection, tx, cancellationToken);

                        var schemas = new List<string>();
                        await using (var schemaCmd = connection.CreateCommand())
                        {
                            schemaCmd.Transaction = tx;
                            schemaCmd.CommandText = """
                                                    SELECT nspname
                                                    FROM pg_namespace
                                                    WHERE nspname NOT IN ('pg_catalog', 'information_schema', 'pg_toast')
                                                      AND nspname NOT LIKE 'pg_temp_%'
                                                      AND nspname NOT LIKE 'pg_toast_temp_%'
                                                    ORDER BY CASE WHEN nspname = 'public' THEN 0 ELSE 1 END, nspname;
                                                    """;
                            await using (var reader = await schemaCmd.ExecuteReaderAsync(cancellationToken))
                            {
                                while (await reader.ReadAsync(cancellationToken))
                                {
                                    schemas.Add(reader.GetString(0));
                                }
                            }
                        }

                        var filterSchema = string.IsNullOrWhiteSpace(schema) ? null : schema.Trim();
                        var items = new List<DataStudioObjectItem>();
                        await using (var objCmd = connection.CreateCommand())
                        {
                            objCmd.Transaction = tx;
                            objCmd.CommandText = """
                                                 SELECT s.nspname AS schema_name,
                                                        c.relname AS object_name,
                                                        CASE c.relkind
                                                            WHEN 'r' THEN 'table'
                                                            WHEN 'p' THEN 'table'
                                                            WHEN 'v' THEN 'view'
                                                            WHEN 'm' THEN 'view'
                                                            WHEN 'i' THEN 'index'
                                                            WHEN 'I' THEN 'index'
                                                            ELSE 'table'
                                                        END AS object_kind,
                                                        CASE WHEN c.relkind IN ('r', 'p') AND c.reltuples >= 0
                                                             THEN CAST(c.reltuples AS bigint)
                                                             ELSE NULL
                                                        END AS estimated_rows
                                                 FROM pg_class c
                                                 JOIN pg_namespace s ON s.oid = c.relnamespace
                                                 WHERE c.relkind IN ('r', 'p', 'v', 'm', 'i', 'I')
                                                   AND s.nspname NOT IN ('pg_catalog', 'information_schema', 'pg_toast')
                                                   AND s.nspname NOT LIKE 'pg_temp_%'
                                                   AND (@schema IS NULL OR s.nspname = @schema)
                                                 UNION ALL
                                                 SELECT s.nspname AS schema_name,
                                                        p.proname AS object_name,
                                                        'function' AS object_kind,
                                                        NULL AS estimated_rows
                                                 FROM pg_proc p
                                                 JOIN pg_namespace s ON s.oid = p.pronamespace
                                                 WHERE s.nspname NOT IN ('pg_catalog', 'information_schema', 'pg_toast')
                                                   AND (@schema IS NULL OR s.nspname = @schema)
                                                 UNION ALL
                                                 SELECT s.nspname AS schema_name,
                                                        t.tgname AS object_name,
                                                        'trigger' AS object_kind,
                                                        NULL AS estimated_rows
                                                 FROM pg_trigger t
                                                 JOIN pg_class c ON c.oid = t.tgrelid
                                                 JOIN pg_namespace s ON s.oid = c.relnamespace
                                                 WHERE NOT t.tgisinternal
                                                   AND s.nspname NOT IN ('pg_catalog', 'information_schema', 'pg_toast')
                                                   AND (@schema IS NULL OR s.nspname = @schema)
                                                 ORDER BY 1, 3, 2;
                                                 """;
                            objCmd.Parameters.Add("@schema", NpgsqlTypes.NpgsqlDbType.Text).Value = (object?)filterSchema ?? DBNull.Value;
                            await using (var reader = await objCmd.ExecuteReaderAsync(cancellationToken))
                            {
                                while (await reader.ReadAsync(cancellationToken))
                                {
                                    items.Add(new DataStudioObjectItem(
                                        Name: reader.GetString(1),
                                        Schema: reader.GetString(0),
                                        Kind: reader.GetString(2),
                                        EstimatedRows: reader.IsDBNull(3) ? null : reader.GetInt64(3)));
                                }
                            }
                        }

                        return new DataStudioObjectList(Engine, schemas.ToArray(), items.ToArray());
                    }
                    finally
                    {
                        await tx.RollbackAsync(CancellationToken.None);
                    }
                }
            }
        }
    }

    /// <summary>
    /// 读取 PostgreSQL 单表的列信息, 主键, 索引与合成建表 DDL
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <param name="schema">可选 schema, 默认 public</param>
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
        var effectiveSchema = string.IsNullOrWhiteSpace(schema) ? "public" : schema.Trim();
        var cleanTable = table.Trim();

        await using (var source = CreateSource(settings, DataStudioLimits.DefaultTimeoutSeconds))
        {
            await using (var connection = source.CreateConnection())
            {
                await connection.OpenAsync(cancellationToken);
                await using (var tx = await connection.BeginTransactionAsync(cancellationToken))
                {
                    try
                    {
                        await SetReadOnlyTransactionAsync(connection, tx, cancellationToken);

                        var columns = new List<DataStudioColumnInfo>();
                        await using (var colCmd = connection.CreateCommand())
                        {
                            colCmd.Transaction = tx;
                            colCmd.CommandText = """
                                                 SELECT a.attname AS column_name,
                                                        pg_catalog.format_type(a.atttypid, a.atttypmod) AS data_type,
                                                        NOT a.attnotnull AS is_nullable,
                                                        pg_catalog.pg_get_expr(d.adbin, d.adrelid) AS column_default,
                                                        EXISTS (
                                                            SELECT 1
                                                            FROM pg_index ix
                                                            WHERE ix.indrelid = c.oid
                                                              AND ix.indisprimary
                                                              AND a.attnum = ANY(ix.indkey)
                                                        ) AS is_pk
                                                 FROM pg_class c
                                                 JOIN pg_namespace n ON n.oid = c.relnamespace
                                                 JOIN pg_attribute a ON a.attrelid = c.oid
                                                 LEFT JOIN pg_attrdef d ON d.adrelid = c.oid AND d.adnum = a.attnum
                                                 WHERE n.nspname = @schema
                                                   AND c.relname = @table
                                                   AND a.attnum > 0
                                                   AND NOT a.attisdropped
                                                 ORDER BY a.attnum;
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
                                        Nullable: reader.GetBoolean(2),
                                        IsPrimaryKey: reader.GetBoolean(4),
                                        DefaultValue: reader.IsDBNull(3) ? null : reader.GetString(3)));
                                }
                            }
                        }

                        if (columns.Count == 0)
                        {
                            throw new DataStudioException(404, "db_table_not_found", $"未找到目标表或视图: {effectiveSchema}.{cleanTable}");
                        }

                        var indexes = new List<DataStudioIndexInfo>();
                        var indexDefs = new List<string>();
                        await using (var idxCmd = connection.CreateCommand())
                        {
                            idxCmd.Transaction = tx;
                            idxCmd.CommandText = """
                                                 SELECT ic.relname AS index_name,
                                                        ix.indisunique AS is_unique,
                                                        ARRAY(
                                                            SELECT pg_get_indexdef(ix.indexrelid, k + 1, true)
                                                            FROM generate_subscripts(ix.indkey, 1) AS k
                                                            ORDER BY k
                                                        ) AS index_columns,
                                                        pg_get_indexdef(ix.indexrelid) AS index_ddl
                                                 FROM pg_class t
                                                 JOIN pg_namespace n ON n.oid = t.relnamespace
                                                 JOIN pg_index ix ON ix.indrelid = t.oid
                                                 JOIN pg_class ic ON ic.oid = ix.indexrelid
                                                 WHERE n.nspname = @schema
                                                   AND t.relname = @table
                                                 ORDER BY ix.indisprimary DESC, ic.relname;
                                                 """;
                            DataStudioDriverHelpers.AddParameter(idxCmd, "@schema", effectiveSchema);
                            DataStudioDriverHelpers.AddParameter(idxCmd, "@table", cleanTable);
                            await using (var reader = await idxCmd.ExecuteReaderAsync(cancellationToken))
                            {
                                while (await reader.ReadAsync(cancellationToken))
                                {
                                    var cols = reader.IsDBNull(2) ? [] : reader.GetFieldValue<string[]>(2);
                                    indexes.Add(new DataStudioIndexInfo(
                                        Name: reader.GetString(0),
                                        Unique: reader.GetBoolean(1),
                                        Columns: cols));
                                    if (!reader.IsDBNull(3))
                                    {
                                        indexDefs.Add(reader.GetString(3) + ";");
                                    }
                                }
                            }
                        }

                        var ddl = BuildSynthesizedPostgresDdl(effectiveSchema, cleanTable, columns, indexDefs);
                        return new DataStudioTableDescription(
                            Schema: effectiveSchema,
                            Table: cleanTable,
                            Ddl: ddl,
                            Columns: columns.ToArray(),
                            Indexes: indexes.ToArray());
                    }
                    finally
                    {
                        await tx.RollbackAsync(CancellationToken.None);
                    }
                }
            }
        }
    }

    /// <summary>
    /// 按双引号转义 schema 与表名并在只读事务中参数化分页查询 PostgreSQL 表数据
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
        var effectiveSchema = string.IsNullOrWhiteSpace(request.Schema) ? "public" : request.Schema.Trim();
        var page = Math.Max(1, request.Page);
        var pageSize = DataStudioLimits.ClampPageSize(request.PageSize);
        var offset = (long)(page - 1) * pageSize;
        var (timeoutSeconds, timeoutCts) = DataStudioDriverHelpers.CreateTimeoutScope(request.TimeoutSeconds, cancellationToken);
        using (timeoutCts)
        {
            var sw = Stopwatch.StartNew();
            await using (var source = CreateSource(settings, timeoutSeconds))
            {
                await using (var connection = source.CreateConnection())
                {
                    await connection.OpenAsync(timeoutCts.Token);
                    await using (var tx = await connection.BeginTransactionAsync(timeoutCts.Token))
                    {
                        try
                        {
                            await SetReadOnlyTransactionAsync(connection, tx, timeoutCts.Token);

                            var qualifiedTable =
                                $"{DataStudioDriverHelpers.QuoteDoubleQuote(effectiveSchema)}.{DataStudioDriverHelpers.QuoteDoubleQuote(request.Table)}";
                            var (whereSql, hasParam, paramVal) = DataStudioDriverHelpers.BuildParameterizedFilter(
                                request.FilterColumn,
                                request.FilterOperator,
                                request.FilterValue,
                                DataStudioDriverHelpers.QuoteDoubleQuote,
                                "@p_filter",
                                castColumnAsTextForLike: true);
                            var orderSql = DataStudioDriverHelpers.BuildOrderByClause(
                                request.SortColumn,
                                request.SortOrder,
                                DataStudioDriverHelpers.QuoteDoubleQuote);

                            long total;
                            await using (var countCmd = connection.CreateCommand())
                            {
                                countCmd.Transaction = tx;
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
                                dataCmd.Transaction = tx;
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
                        catch (PostgresException ex)
                        {
                            throw new DataStudioException(400, "db_query_failed", ex.MessageText, ex);
                        }
                        finally
                        {
                            await tx.RollbackAsync(CancellationToken.None);
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// 执行 PostgreSQL 用户 SQL 批次, 只读连接开启 SET TRANSACTION READ ONLY 并在结束后回滚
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
            throw new DataStudioException(403, "db_connection_readonly", "当前 PostgreSQL 连接为只读模式, 禁止执行写入或 DDL 语句");
        }

        var maxRows = DataStudioLimits.ClampRows(request.MaxRows);
        var (timeoutSeconds, timeoutCts) = DataStudioDriverHelpers.CreateTimeoutScope(request.TimeoutSeconds, cancellationToken);
        using (timeoutCts)
        {
            var sw = Stopwatch.StartNew();
            await using (var source = CreateSource(settings, timeoutSeconds))
            {
                await using (var connection = source.CreateConnection())
                {
                    await connection.OpenAsync(timeoutCts.Token);

                    var allSets = new List<DataStudioResultSet>(statements.Count);
                    long totalAffected = 0;

                    NpgsqlTransaction? readOnlyTx = null;
                    try
                    {
                        if (settings.ReadOnly)
                        {
                            readOnlyTx = await connection.BeginTransactionAsync(timeoutCts.Token);
                            await SetReadOnlyTransactionAsync(connection, readOnlyTx, timeoutCts.Token);
                        }

                        for (var index = 0; index < statements.Count; index++)
                        {
                            var stmt = statements[index];
                            await using (var command = connection.CreateCommand())
                            {
                                command.Transaction = readOnlyTx;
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
                    catch (PostgresException ex) when (string.Equals(ex.SqlState, "25006", StringComparison.Ordinal))
                    {
                        throw new DataStudioException(403, "db_connection_readonly", $"PostgreSQL 只读事务拒绝写入操作: {ex.MessageText}", ex);
                    }
                    catch (PostgresException ex)
                    {
                        throw new DataStudioException(400, "db_query_failed", ex.MessageText, ex);
                    }
                    finally
                    {
                        if (readOnlyTx is not null)
                        {
                            await readOnlyTx.RollbackAsync(CancellationToken.None);
                            await readOnlyTx.DisposeAsync();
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
    }

    /// <summary>
    /// 在当前 PostgreSQL 事务内显式开启只读保护
    /// </summary>
    /// <param name="connection">已打开连接</param>
    /// <param name="transaction">当前事务</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>异步命令完成任务</returns>
    private static async Task SetReadOnlyTransactionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using (var roCmd = connection.CreateCommand())
        {
            roCmd.Transaction = transaction;
            roCmd.CommandText = "SET TRANSACTION READ ONLY;";
            await roCmd.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    /// <summary>
    /// 按连接参数构造禁用长驻连接池的 NpgsqlConnection
    /// </summary>
    /// <param name="settings">连接参数</param>
    /// <param name="timeoutSeconds">命令超时秒数</param>
    /// <returns>支持传输加密与数组的精简数据源</returns>
    private static NpgsqlDataSource CreateSource(DataStudioConnectionSettings settings, int timeoutSeconds)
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
    /// 基于目录元数据合成为用户可读的 PostgreSQL CREATE TABLE 与索引 DDL
    /// </summary>
    /// <param name="schema">schema 名称</param>
    /// <param name="table">表名</param>
    /// <param name="columns">列清单</param>
    /// <param name="indexDefs">索引 DDL 列表</param>
    /// <returns>合成的 DDL 文本</returns>
    private static string BuildSynthesizedPostgresDdl(
        string schema,
        string table,
        List<DataStudioColumnInfo> columns,
        List<string> indexDefs)
    {
        var sb = new StringBuilder();
        sb.Append("CREATE TABLE ")
            .Append(DataStudioDriverHelpers.QuoteDoubleQuote(schema))
            .Append('.')
            .Append(DataStudioDriverHelpers.QuoteDoubleQuote(table))
            .AppendLine(" (");

        var pks = columns.Where(static c => c.IsPrimaryKey).Select(static c => DataStudioDriverHelpers.QuoteDoubleQuote(c.Name)).ToArray();
        for (var i = 0; i < columns.Count; i++)
        {
            var col = columns[i];
            sb.Append("    ")
                .Append(DataStudioDriverHelpers.QuoteDoubleQuote(col.Name))
                .Append(' ')
                .Append(col.DataType);
            if (!col.Nullable)
            {
                sb.Append(" NOT NULL");
            }

            if (!string.IsNullOrWhiteSpace(col.DefaultValue))
            {
                sb.Append(" DEFAULT ").Append(col.DefaultValue);
            }

            if (i < columns.Count - 1 || pks.Length > 0)
            {
                sb.Append(',');
            }

            sb.AppendLine();
        }

        if (pks.Length > 0)
        {
            sb.Append("    PRIMARY KEY (").Append(string.Join(", ", pks)).AppendLine(")");
        }

        sb.AppendLine(");");
        foreach (var indexDef in indexDefs)
        {
            sb.AppendLine(indexDef);
        }

        return sb.ToString().TrimEnd();
    }
}
