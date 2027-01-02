using System.Diagnostics;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace MistyBerry.DataStudio.Drivers;

/// <summary>
/// 提供 SQLite 本机文件数据库的数据工作台驱动实现, 支持授权文件与引擎级只读打开保护
/// </summary>
public sealed class SqliteDataStudioDriver : IDataStudioDriver
{
    /// <summary>
    /// 小库保留对象树行数提示, 超过 16 MiB 的文件仅在浏览指定表时统计准确总数
    /// </summary>
    private const long EagerCountLimitBytes = 16 * 1024 * 1024;

    /// <summary>
    /// 获取 SQLite 引擎标识
    /// </summary>
    public string Engine => DataStudioEngines.Sqlite;

    /// <summary>
    /// 测试 SQLite 文件打开与引擎版本查询, 失败时返回不可达结果而不抛出
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>连通性探测结果</returns>
    public async Task<DataStudioTestResult> TestAsync(
        DataStudioConnectionSettings settings,
        CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var fileInfo = SqliteFileProbe.Inspect(settings.SqliteFilePath);
            var effectiveReadOnly = settings.ReadOnly || !fileInfo.WritableByProcess;
            await using (var connection = CreateConnection(fileInfo.FilePath, effectiveReadOnly,
                DataStudioLimits.DefaultTimeoutSeconds))
            {
                await connection.OpenAsync(cancellationToken);

                await using (var cmd = connection.CreateCommand())
                {
                    cmd.CommandText = "SELECT sqlite_version();";
                    var version = Convert.ToString(await cmd.ExecuteScalarAsync(cancellationToken),
                        CultureInfo.InvariantCulture);
                    sw.Stop();
                    return new DataStudioTestResult(
                        Reachable: true,
                        Engine: Engine,
                        ServerVersion: string.IsNullOrWhiteSpace(version) ? connection.ServerVersion : $"SQLite {version}",
                        LatencyMs: Math.Max(1, sw.ElapsedMilliseconds),
                        ReadOnly: effectiveReadOnly,
                        Message: effectiveReadOnly ? "SQLite 只读连接测试成功" : "SQLite 读写连接测试成功");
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
    /// 列出 SQLite 数据库中的表, 视图, 索引与触发器并估算各表行数
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <param name="schema">可选 schema 名称, SQLite 默认 main</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>schema 与对象树列表</returns>
    public async Task<DataStudioObjectList> ListObjectsAsync(
        DataStudioConnectionSettings settings,
        string? schema,
        CancellationToken cancellationToken)
    {
        var fileInfo = SqliteFileProbe.Inspect(settings.SqliteFilePath);
        if (fileInfo.SizeBytes == 0)
        {
            return new DataStudioObjectList(Engine, ["main"], []);
        }

        await using (var connection =
            CreateConnection(fileInfo.FilePath, readOnly: true, DataStudioLimits.DefaultTimeoutSeconds))
        {
            await connection.OpenAsync(cancellationToken);

            var targetSchema = string.IsNullOrWhiteSpace(schema) ? "main" : schema.Trim();
            var rawObjects = new List<(string Name, string Kind)>();
            await using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = """
                                  SELECT name, type
                                  FROM sqlite_master
                                  WHERE type IN ('table', 'view', 'index', 'trigger')
                                    AND name NOT LIKE 'sqlite_%'
                                  ORDER BY CASE type
                                               WHEN 'table' THEN 1
                                               WHEN 'view' THEN 2
                                               WHEN 'index' THEN 3
                                               ELSE 4
                                           END,
                                           name;
                                  """;
                await using (var reader = await cmd.ExecuteReaderAsync(cancellationToken))
                {
                    while (await reader.ReadAsync(cancellationToken))
                    {
                        rawObjects.Add((reader.GetString(0), reader.GetString(1)));
                    }
                }
            }

            var items = new List<DataStudioObjectItem>(rawObjects.Count);
            foreach (var (name, kind) in rawObjects)
            {
                long? estimatedRows = null;
                if (fileInfo.SizeBytes <= EagerCountLimitBytes &&
                    string.Equals(kind, "table", StringComparison.OrdinalIgnoreCase))
                {
                    estimatedRows = await TryCountRowsFastAsync(connection, name, cancellationToken);
                }

                items.Add(new DataStudioObjectItem(name, targetSchema, kind.ToLowerInvariant(), estimatedRows));
            }

            return new DataStudioObjectList(Engine, [targetSchema], items.ToArray());
        }
    }

    /// <summary>
    /// 读取 SQLite 指定表或视图的列信息, 主键, 索引与建表 DDL
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <param name="schema">可选 schema</param>
    /// <param name="table">表名或视图名</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>表结构详情</returns>
    public async Task<DataStudioTableDescription> DescribeTableAsync(
        DataStudioConnectionSettings settings,
        string? schema,
        string table,
        CancellationToken cancellationToken)
    {
        DataStudioDriverHelpers.ValidateIdentifier(table);
        var fileInfo = SqliteFileProbe.Inspect(settings.SqliteFilePath);
        await using (var connection =
            CreateConnection(fileInfo.FilePath, readOnly: true, DataStudioLimits.DefaultTimeoutSeconds))
        {
            await connection.OpenAsync(cancellationToken);

            string? ddl;
            await using (var ddlCmd = connection.CreateCommand())
            {
                ddlCmd.CommandText = "SELECT sql FROM sqlite_master WHERE type IN ('table', 'view') AND name = @name;";
                DataStudioDriverHelpers.AddParameter(ddlCmd, "@name", table.Trim());
                var rawDdl = await ddlCmd.ExecuteScalarAsync(cancellationToken);
                if (rawDdl is null && !await ObjectExistsAsync(connection, table.Trim(), cancellationToken))
                {
                    throw new DataStudioException(404, "db_table_not_found", $"未找到目标表或视图: {table}");
                }

                ddl = rawDdl as string;
            }

            var quotedTable = DataStudioDriverHelpers.QuoteDoubleQuote(table);
            var columns = new List<DataStudioColumnInfo>();
            await using (var colCmd = connection.CreateCommand())
            {
                colCmd.CommandText = $"PRAGMA table_info({quotedTable});";
                await using (var reader = await colCmd.ExecuteReaderAsync(cancellationToken))
                {
                    while (await reader.ReadAsync(cancellationToken))
                    {
                        var colName = reader.GetString(1);
                        var dataType = reader.IsDBNull(2) || string.IsNullOrWhiteSpace(reader.GetString(2))
                            ? "ANY"
                            : reader.GetString(2);
                        var notNull = !reader.IsDBNull(3) && reader.GetInt32(3) != 0;
                        var defaultVal = reader.IsDBNull(4)
                            ? null
                            : Convert.ToString(reader.GetValue(4), CultureInfo.InvariantCulture);
                        var pkOrder = reader.IsDBNull(5) ? 0 : reader.GetInt32(5);
                        columns.Add(new DataStudioColumnInfo(
                            Name: colName,
                            DataType: dataType,
                            Nullable: !notNull && pkOrder == 0,
                            IsPrimaryKey: pkOrder > 0,
                            DefaultValue: defaultVal));
                    }
                }
            }

            var indexHeaders = new List<(string Name, bool Unique)>();
            await using (var idxListCmd = connection.CreateCommand())
            {
                idxListCmd.CommandText = $"PRAGMA index_list({quotedTable});";
                await using (var reader = await idxListCmd.ExecuteReaderAsync(cancellationToken))
                {
                    while (await reader.ReadAsync(cancellationToken))
                    {
                        var idxName = reader.GetString(1);
                        var isUnique = !reader.IsDBNull(2) && reader.GetInt32(2) != 0;
                        indexHeaders.Add((idxName, isUnique));
                    }
                }
            }

            var indexes = new List<DataStudioIndexInfo>(indexHeaders.Count);
            foreach (var (idxName, isUnique) in indexHeaders)
            {
                var idxCols = new List<string>();
                await using (var idxInfoCmd = connection.CreateCommand())
                {
                    idxInfoCmd.CommandText = $"PRAGMA index_info({DataStudioDriverHelpers.QuoteDoubleQuote(idxName)});";
                    await using (var reader = await idxInfoCmd.ExecuteReaderAsync(cancellationToken))
                    {
                        while (await reader.ReadAsync(cancellationToken))
                        {
                            if (!reader.IsDBNull(2))
                            {
                                idxCols.Add(reader.GetString(2));
                            }
                        }

                        indexes.Add(new DataStudioIndexInfo(idxName, isUnique, idxCols.ToArray()));
                    }
                }
            }

            var effectiveSchema = string.IsNullOrWhiteSpace(schema) ? "main" : schema.Trim();
            return new DataStudioTableDescription(
                Schema: effectiveSchema,
                Table: table.Trim(),
                Ddl: ddl,
                Columns: columns.ToArray(),
                Indexes: indexes.ToArray());
        }
    }

    /// <summary>
    /// 按双引号转义标识符并参数化过滤值分页浏览 SQLite 表或视图数据
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <param name="request">分页, 排序与过滤参数</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>分页行与总行数</returns>
    public async Task<DataStudioTablePage> BrowseTableAsync(
        DataStudioConnectionSettings settings,
        DataStudioBrowseRequest request,
        CancellationToken cancellationToken)
    {
        var fileInfo = SqliteFileProbe.Inspect(settings.SqliteFilePath);
        var page = Math.Max(1, request.Page);
        var pageSize = DataStudioLimits.ClampPageSize(request.PageSize);
        var offset = (long)(page - 1) * pageSize;
        var (timeoutSeconds, timeoutCts) =
            DataStudioDriverHelpers.CreateTimeoutScope(request.TimeoutSeconds, cancellationToken);
        using (timeoutCts)
        {
            var sw = Stopwatch.StartNew();
            await using (var connection = CreateConnection(fileInfo.FilePath, readOnly: true, timeoutSeconds))
            {
                await connection.OpenAsync(timeoutCts.Token);

                var quotedTable = DataStudioDriverHelpers.QuoteDoubleQuote(request.Table);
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
                    countCmd.CommandTimeout = timeoutSeconds;
                    countCmd.CommandText = $"SELECT COUNT(*) FROM {quotedTable}{whereSql};";
                    if (hasParam)
                    {
                        DataStudioDriverHelpers.AddParameter(countCmd, "@p_filter", paramVal);
                    }

                    total = Convert.ToInt64(await countCmd.ExecuteScalarAsync(timeoutCts.Token),
                        CultureInfo.InvariantCulture);
                }

                await using (var dataCmd = connection.CreateCommand())
                {
                    dataCmd.CommandTimeout = timeoutSeconds;
                    dataCmd.CommandText = $"SELECT * FROM {quotedTable}{whereSql}{orderSql} LIMIT @p_limit OFFSET @p_offset;";
                    if (hasParam)
                    {
                        DataStudioDriverHelpers.AddParameter(dataCmd, "@p_filter", paramVal);
                    }

                    DataStudioDriverHelpers.AddParameter(dataCmd, "@p_limit", pageSize);
                    DataStudioDriverHelpers.AddParameter(dataCmd, "@p_offset", offset);

                    await using (var reader = await dataCmd.ExecuteReaderAsync(timeoutCts.Token))
                    {
                        var (sets, _) =
                            await DataStudioDriverHelpers.ReadResultSetsAsync(reader, request.Table, pageSize, timeoutCts.Token);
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
        }
    }

    /// <summary>
    /// 在 SQLite 目标库上执行用户 SQL, 只读模式下使用 SqliteOpenMode.ReadOnly 从引擎层阻断任何写入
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
            throw new DataStudioException(403, "db_connection_readonly", "当前 SQLite 连接为只读模式, 禁止执行写入或 DDL 语句");
        }

        var fileInfo = SqliteFileProbe.Inspect(settings.SqliteFilePath);
        if (!settings.ReadOnly && !fileInfo.WritableByProcess)
        {
            throw new DataStudioException(403, "sqlite_file_readonly", "无权写入该文件");
        }

        var maxRows = DataStudioLimits.ClampRows(request.MaxRows);
        var (timeoutSeconds, timeoutCts) =
            DataStudioDriverHelpers.CreateTimeoutScope(request.TimeoutSeconds, cancellationToken);
        using (timeoutCts)
        {
            var sw = Stopwatch.StartNew();
            await using (var connection = CreateConnection(fileInfo.FilePath, settings.ReadOnly, timeoutSeconds))
            {
                await connection.OpenAsync(timeoutCts.Token);

                // 通过引擎授权回调阻断 ATTACH 和 VACUUM INTO, 防止跳出单文件授权
                var result = SQLitePCL.raw.sqlite3_set_authorizer(connection.Handle,
                    static (_, action, arg, _, _, _) =>
                        action is SQLitePCL.raw.SQLITE_ATTACH or SQLitePCL.raw.SQLITE_DETACH ||
                        (action == SQLitePCL.raw.SQLITE_PRAGMA && arg?.ToLowerInvariant() is
                            "writable_schema" or "temp_store_directory" or "data_store_directory")
                            ? SQLitePCL.raw.SQLITE_DENY : SQLitePCL.raw.SQLITE_OK, null);
                if (result != SQLitePCL.raw.SQLITE_OK)
                {
                    throw new DataStudioException(403, "sqlite_authorizer", "无法启用文件授权保护");
                }

                using (timeoutCts.Token.Register(() => SQLitePCL.raw.sqlite3_interrupt(connection.Handle)))
                {
                    var allSets = new List<DataStudioResultSet>(statements.Count);
                    long totalAffected = 0;

                    try
                    {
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
                    catch (SqliteException ex) when (ex.SqliteErrorCode == 8)
                    {
                        throw new DataStudioException(403, "db_connection_readonly", $"SQLite 只读连接拒绝写入操作: {ex.Message}", ex);
                    }
                    catch (SqliteException ex)
                    {
                        throw new DataStudioException(400, "db_query_failed", ex.Message, ex);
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
    /// 构造禁用持久连接池缓存以便及时释放文件句柄的 SQLite 连接
    /// </summary>
    /// <param name="filePath">规范化 SQLite 文件绝对路径</param>
    /// <param name="readOnly">是否使用引擎级只读打开模式</param>
    /// <param name="timeoutSeconds">默认命令超时秒数</param>
    /// <returns>未打开的 SqliteConnection 实例</returns>
    private static SqliteConnection CreateConnection(string filePath, bool readOnly, int timeoutSeconds)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = filePath,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite,
            Pooling = false,
            DefaultTimeout = timeoutSeconds,
        };
        return ProfileStore.CreateConnection(builder);
    }

    /// <summary>
    /// 检查指定表或视图是否存在于 sqlite_master
    /// </summary>
    /// <param name="connection">已打开的 SQLite 连接</param>
    /// <param name="name">对象名称</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>存在时返回 true</returns>
    private static async Task<bool> ObjectExistsAsync(
        SqliteConnection connection,
        string name,
        CancellationToken cancellationToken)
    {
        await using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type IN ('table', 'view') AND name = @name;";
            DataStudioDriverHelpers.AddParameter(cmd, "@name", name);
            return Convert.ToInt64(await cmd.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture) > 0;
        }
    }

    /// <summary>
    /// 在短超时保护下统计 SQLite 表的当前行数, 虚拟表或损坏表异常时降级返回 null
    /// </summary>
    /// <param name="connection">已打开的只读连接</param>
    /// <param name="tableName">表名</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>行数或 null</returns>
    private static async Task<long?> TryCountRowsFastAsync(
        SqliteConnection connection,
        string tableName,
        CancellationToken cancellationToken)
    {
        try
        {
            await using (var cmd = connection.CreateCommand())
            {
                cmd.CommandTimeout = 3;
                cmd.CommandText = $"SELECT COUNT(*) FROM {DataStudioDriverHelpers.QuoteDoubleQuote(tableName)};";
                var scalar = await cmd.ExecuteScalarAsync(cancellationToken);
                return scalar is null or DBNull ? null : Convert.ToInt64(scalar, CultureInfo.InvariantCulture);
            }
        }
        catch (SqliteException)
        {
            return null;
        }
    }
}
