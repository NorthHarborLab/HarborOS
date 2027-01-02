using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using MistyBerry.DataStudio.Drivers;
using Microsoft.Data.Sqlite;
using MySqlConnector;
using Npgsql;

namespace MistyBerry.DataStudio;

/// <summary>
/// 提供 MistyBerry DB 2.0 增强数据浏览, 原始大字段拉取, 行内批量增删改, 列画像分析及手动 SQL 与可视化执行计划服务
/// </summary>
/// <param name="studio">连接档案与写入授权协调器</param>
/// <param name="store">账号隔离的本地配置与查询历史存储</param>
/// <param name="txManager">有状态交互式事务会话管理器</param>
internal sealed class AdvancedBrowseAndCrudService(
    Studio studio,
    ProfileStore store,
    TransactionSessionManager txManager)
{
    /// <summary>
    /// 单表画像分析最多扫描的列数量上限
    /// </summary>
    private const int MaxAnalyzedColumns = 64;

    /// <summary>
    /// 表示编译后的单条参数化数据变更命令及其可读 SQL 预览
    /// </summary>
    /// <param name="Kind">操作类型 insert, update 或 delete</param>
    /// <param name="Sql">带占位符的可执行参数化 SQL</param>
    /// <param name="PreviewSql">用于前端审阅的参数注释预览 SQL</param>
    /// <param name="Parameters">待绑定的命令参数列表</param>
    private sealed record CompiledMutationCommand(
        string Kind,
        string Sql,
        string PreviewSql,
        IReadOnlyList<(string Name, object? Value)> Parameters);

    /// <summary>
    /// 表示 SQLite EXPLAIN QUERY PLAN 返回的原始单行计划记录
    /// </summary>
    /// <param name="Id">节点编号</param>
    /// <param name="ParentId">父节点编号</param>
    /// <param name="Detail">扫描说明文本</param>
    private sealed record SqlitePlanRow(
        int Id,
        int ParentId,
        string Detail);

    /// <summary>
    /// 执行支持未提交事务可见性, 50000 行上限, 按需计数与三行富表头元数据的单表分页浏览
    /// </summary>
    /// <param name="owner">桌面账号标识</param>
    /// <param name="input">浏览请求参数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>富列头元数据与当前页行集</returns>
    internal async Task<TableBrowseV2Result> BrowseTableRowsAsync(
        long owner,
        TableBrowseV2Input input,
        CancellationToken ct)
    {
        DataStudioDriverHelpers.ValidateIdentifier(input.Table);
        var (timeoutSeconds, timeoutCts) = DataStudioDriverHelpers.CreateTimeoutScope(input.TimeoutSeconds, ct);
        using (timeoutCts)
        {
            if (!string.IsNullOrWhiteSpace(input.TransactionId))
            {
                return await txManager.ExecuteInTransactionAsync(
                    owner,
                    input.TransactionId,
                    incrementStatementCount: false,
                    (conn, tx, settings, token) => BrowseCoreAsync(conn, tx, settings, input, timeoutSeconds, token),
                    timeoutCts.Token);
            }

            var resolved = await studio.ResolveAsync(owner, input.ConnectionId, input.SqliteFilePath, input.Database, timeoutCts.Token);
            await using (var managed = await RelationalConnectionPool.OpenRelationalConnectionAsync(
                             resolved,
                             timeoutSeconds,
                             forceReadOnly: true,
                             timeoutCts.Token))
            {
                return await ExecuteReadOnlyScopedAsync(
                    managed.Connection,
                    resolved,
                    (conn, tx, token) => BrowseCoreAsync(conn, tx, resolved, input, timeoutSeconds, token),
                    timeoutCts.Token);
            }
        }
    }

    /// <summary>
    /// 按需精确统计满足当前递归筛选条件树的目标表总行数
    /// </summary>
    /// <param name="owner">桌面账号标识</param>
    /// <param name="input">精确计数请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>精确总行数与耗时</returns>
    internal async Task<TableCountResult> CountTableRowsAsync(
        long owner,
        TableCountInput input,
        CancellationToken ct)
    {
        DataStudioDriverHelpers.ValidateIdentifier(input.Table);
        var (timeoutSeconds, timeoutCts) = DataStudioDriverHelpers.CreateTimeoutScope(input.TimeoutSeconds, ct);
        using (timeoutCts)
        {
            if (!string.IsNullOrWhiteSpace(input.TransactionId))
            {
                return await txManager.ExecuteInTransactionAsync(
                    owner,
                    input.TransactionId,
                    incrementStatementCount: false,
                    (conn, tx, settings, token) => CountCoreAsync(conn, tx, settings, input, timeoutSeconds, token),
                    timeoutCts.Token);
            }

            var resolved = await studio.ResolveAsync(owner, input.ConnectionId, input.SqliteFilePath, input.Database, timeoutCts.Token);
            await using (var managed = await RelationalConnectionPool.OpenRelationalConnectionAsync(
                             resolved,
                             timeoutSeconds,
                             forceReadOnly: true,
                             timeoutCts.Token))
            {
                return await ExecuteReadOnlyScopedAsync(
                    managed.Connection,
                    resolved,
                    (conn, tx, token) => CountCoreAsync(conn, tx, resolved, input, timeoutSeconds, token),
                    timeoutCts.Token);
            }
        }
    }

    /// <summary>
    /// 按主键或物理定位符参数化读取最大 8 MiB 的未截断原始单元格内容与图片 MIME 类型
    /// </summary>
    /// <param name="owner">桌面账号标识</param>
    /// <param name="input">原始单元格读取请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>未截断文本, Base64 字节载荷与嗅探出的 MIME 类型</returns>
    internal async Task<TableCellReadResult> ReadRawCellAsync(
        long owner,
        TableCellReadInput input,
        CancellationToken ct)
    {
        DataStudioDriverHelpers.ValidateIdentifier(input.Table);
        DataStudioDriverHelpers.ValidateIdentifier(input.Column);
        var (timeoutSeconds, timeoutCts) = DataStudioDriverHelpers.CreateTimeoutScope(input.TimeoutSeconds, ct);
        using (timeoutCts)
        {
            if (!string.IsNullOrWhiteSpace(input.TransactionId))
            {
                return await txManager.ExecuteInTransactionAsync(
                    owner,
                    input.TransactionId,
                    incrementStatementCount: false,
                    (conn, tx, settings, token) => ReadRawCellCoreAsync(conn, tx, settings, input, timeoutSeconds, token),
                    timeoutCts.Token);
            }

            var resolved = await studio.ResolveAsync(owner, input.ConnectionId, input.SqliteFilePath, input.Database, timeoutCts.Token);
            await using (var managed = await RelationalConnectionPool.OpenRelationalConnectionAsync(
                             resolved,
                             timeoutSeconds,
                             forceReadOnly: true,
                             timeoutCts.Token))
            {
                return await ExecuteReadOnlyScopedAsync(
                    managed.Connection,
                    resolved,
                    (conn, tx, token) => ReadRawCellCoreAsync(conn, tx, resolved, input, timeoutSeconds, token),
                    timeoutCts.Token);
            }
        }
    }

    /// <summary>
    /// 编译或原子执行数据网格行内批量增删改, 支持预览模式, 交互式未提交事务与无主键全列匹配保护
    /// </summary>
    /// <param name="owner">桌面账号标识</param>
    /// <param name="input">批量行内变更请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>预览 SQL 清单或受影响行数统计</returns>
    internal async Task<TableMutateResult> MutateTableRowsAsync(
        long owner,
        TableMutateInput input,
        CancellationToken ct)
    {
        DataStudioDriverHelpers.ValidateIdentifier(input.Table);
        var sw = Stopwatch.StartNew();
        var (timeoutSeconds, timeoutCts) = DataStudioDriverHelpers.CreateTimeoutScope(input.TimeoutSeconds, ct);
        using (timeoutCts)
        {
            var inInteractiveTx = !string.IsNullOrWhiteSpace(input.TransactionId);
            if (inInteractiveTx)
            {
                return await txManager.ExecuteInTransactionAsync(
                    owner,
                    input.TransactionId!,
                    incrementStatementCount: !input.PreviewOnly,
                    async (conn, tx, settings, token) =>
                    {
                        if (!input.PreviewOnly)
                        {
                            await studio.AuthorizeWriteAsync(owner, input.ConnectionId, settings, input.ConfirmWrite, "table.mutate.authorize", token);
                        }

                        var (columns, _, _) = await InspectTableMetadataAsync(conn, tx, settings, input.Schema, input.Table, token);
                        var commands = BuildMutationCommands(settings, input.Schema, input.Table, columns, input);
                        if (input.PreviewOnly)
                        {
                            sw.Stop();
                            return BuildPreviewMutateResult(commands, inTransaction: true, sw.ElapsedMilliseconds);
                        }

                        var affected = await ExecuteMutationCommandsAsync(conn, tx, commands, timeoutSeconds, token);
                        sw.Stop();
                        return new TableMutateResult(
                            PreviewOnly: false,
                            PreviewStatements: commands.Select(static c => c.PreviewSql).ToArray(),
                            InsertedCount: affected.Inserted,
                            UpdatedCount: affected.Updated,
                            DeletedCount: affected.Deleted,
                            TotalAffectedRows: affected.Total,
                            InTransaction: true,
                            DurationMs: Math.Max(1, sw.ElapsedMilliseconds));
                    },
                    timeoutCts.Token);
            }

            var resolved = await studio.ResolveAsync(owner, input.ConnectionId, input.SqliteFilePath, input.Database, timeoutCts.Token);
            if (!input.PreviewOnly)
            {
                await studio.AuthorizeWriteAsync(owner, input.ConnectionId, resolved, input.ConfirmWrite, "table.mutate.authorize", timeoutCts.Token);
            }

            await using (var managed = await RelationalConnectionPool.OpenRelationalConnectionAsync(
                             resolved,
                             timeoutSeconds,
                             forceReadOnly: input.PreviewOnly,
                             timeoutCts.Token))
            {
                var (columns, _, _) = await InspectTableMetadataAsync(managed.Connection, null, resolved, input.Schema, input.Table, timeoutCts.Token);
                var commands = BuildMutationCommands(resolved, input.Schema, input.Table, columns, input);
                if (input.PreviewOnly)
                {
                    sw.Stop();
                    return BuildPreviewMutateResult(commands, inTransaction: false, sw.ElapsedMilliseconds);
                }

                await using (var tx = await managed.Connection.BeginTransactionAsync(timeoutCts.Token))
                {
                    try
                    {
                        var affected = await ExecuteMutationCommandsAsync(managed.Connection, tx, commands, timeoutSeconds, timeoutCts.Token);
                        await tx.CommitAsync(timeoutCts.Token);
                        sw.Stop();
                        return new TableMutateResult(
                            PreviewOnly: false,
                            PreviewStatements: commands.Select(static c => c.PreviewSql).ToArray(),
                            InsertedCount: affected.Inserted,
                            UpdatedCount: affected.Updated,
                            DeletedCount: affected.Deleted,
                            TotalAffectedRows: affected.Total,
                            InTransaction: false,
                            DurationMs: Math.Max(1, sw.ElapsedMilliseconds));
                    }
                    catch (Exception ex) when (ex is PostgresException or MySqlException or SqliteException)
                    {
                        await SafeRollbackAsync(tx);
                        throw WrapDbException(ex);
                    }
                    catch
                    {
                        await SafeRollbackAsync(tx);
                        throw;
                    }
                }
            }
        }
    }

    /// <summary>
    /// 执行目标表各列的非空率, 唯一值基数, 数值极值均值总和与 Top 10 频次分布画像分析
    /// </summary>
    /// <param name="owner">桌面账号标识</param>
    /// <param name="input">画像分析请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>单表全列统计画像结果</returns>
    internal async Task<TableAnalyzeResult> AnalyzeTableAsync(
        long owner,
        TableAnalyzeInput input,
        CancellationToken ct)
    {
        DataStudioDriverHelpers.ValidateIdentifier(input.Table);
        var (timeoutSeconds, timeoutCts) = DataStudioDriverHelpers.CreateTimeoutScope(input.TimeoutSeconds, ct);
        using (timeoutCts)
        {
            if (!string.IsNullOrWhiteSpace(input.TransactionId))
            {
                return await txManager.ExecuteInTransactionAsync(
                    owner,
                    input.TransactionId,
                    incrementStatementCount: false,
                    (conn, tx, settings, token) => AnalyzeCoreAsync(conn, tx, settings, input, timeoutSeconds, token),
                    timeoutCts.Token);
            }

            var resolved = await studio.ResolveAsync(owner, input.ConnectionId, input.SqliteFilePath, input.Database, timeoutCts.Token);
            await using (var managed = await RelationalConnectionPool.OpenRelationalConnectionAsync(
                             resolved,
                             timeoutSeconds,
                             forceReadOnly: true,
                             timeoutCts.Token))
            {
                return await ExecuteReadOnlyScopedAsync(
                    managed.Connection,
                    resolved,
                    (conn, tx, token) => AnalyzeCoreAsync(conn, tx, resolved, input, timeoutSeconds, token),
                    timeoutCts.Token);
            }
        }
    }

    /// <summary>
    /// 执行升级版手动 SQL 脚本, 支持绑定未提交事务, 切换模式, 遇错继续, Notice 捕获与历史记录落库
    /// </summary>
    /// <param name="owner">桌面账号标识</param>
    /// <param name="input">SQL 执行请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>结果集列表与逐语句详细日志消息</returns>
    internal async Task<SqlExecuteV2Result> ExecuteSqlAsync(
        long owner,
        SqlExecuteV2Input input,
        CancellationToken ct)
    {
        var statements = SqlStatementClassifier.Split(input.Sql);
        var classification = SqlStatementClassifier.Classify(input.Sql);
        var maxRows = DataStudioLimits.ClampBrowseRows(input.MaxRows, limitEnabled: true, defaultRows: DataStudioLimits.DefaultMaxRows);
        var (timeoutSeconds, timeoutCts) = DataStudioDriverHelpers.CreateTimeoutScope(input.TimeoutSeconds, ct);
        using (timeoutCts)
        {
            var inInteractiveTx = !string.IsNullOrWhiteSpace(input.TransactionId);
            if (inInteractiveTx)
            {
                return await txManager.ExecuteInTransactionAsync(
                    owner,
                    input.TransactionId!,
                    incrementStatementCount: true,
                    async (conn, tx, settings, token) =>
                    {
                        if (classification != SqlStatementClassifier.Read)
                        {
                            await studio.AuthorizeWriteAsync(owner, input.ConnectionId, settings, input.ConfirmWrite, $"sql.{classification}.authorize", token);
                        }

                        return await RunStatementsOnConnectionAsync(
                            owner,
                            conn,
                            tx,
                            settings,
                            input,
                            statements,
                            classification,
                            maxRows,
                            timeoutSeconds,
                            inInteractiveTx: true,
                            useSavepointOnContinue: input.ContinueOnError,
                            token);
                    },
                    timeoutCts.Token);
            }

            var resolved = await studio.ResolveAsync(owner, input.ConnectionId, input.SqliteFilePath, input.Database, timeoutCts.Token);
            if (classification != SqlStatementClassifier.Read)
            {
                await studio.AuthorizeWriteAsync(owner, input.ConnectionId, resolved, input.ConfirmWrite, $"sql.{classification}.authorize", timeoutCts.Token);
            }
            else
            {
                resolved = resolved with { ReadOnly = true };
            }

            await using (var managed = await RelationalConnectionPool.OpenRelationalConnectionAsync(
                             resolved,
                             timeoutSeconds,
                             forceReadOnly: resolved.ReadOnly,
                             timeoutCts.Token))
            {
                if (resolved.ReadOnly)
                {
                    return await ExecuteReadOnlyScopedAsync(
                        managed.Connection,
                        resolved,
                        (conn, tx, token) => RunStatementsOnConnectionAsync(
                            owner,
                            conn,
                            tx,
                            resolved,
                            input,
                            statements,
                            classification,
                            maxRows,
                            timeoutSeconds,
                            inInteractiveTx: false,
                            useSavepointOnContinue: input.ContinueOnError && tx != null,
                            token),
                        timeoutCts.Token);
                }

                return await RunStatementsOnConnectionAsync(
                    owner,
                    managed.Connection,
                    transaction: null,
                    resolved,
                    input,
                    statements,
                    classification,
                    maxRows,
                    timeoutSeconds,
                    inInteractiveTx: false,
                    useSavepointOnContinue: false,
                    timeoutCts.Token);
            }
        }
    }

    /// <summary>
    /// 解析 PostgreSQL, MySQL 与 SQLite 的查询执行计划并统一转换为树状节点与全表扫描告警
    /// </summary>
    /// <param name="owner">桌面账号标识</param>
    /// <param name="input">执行计划请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>树状可视化执行计划与汇总告警</returns>
    internal async Task<SqlExplainResult> ExplainSqlAsync(
        long owner,
        SqlExplainInput input,
        CancellationToken ct)
    {
        var statements = SqlStatementClassifier.Split(input.Sql);
        var primaryStmt = statements[0];
        var (timeoutSeconds, timeoutCts) = DataStudioDriverHelpers.CreateTimeoutScope(input.TimeoutSeconds, ct);
        using (timeoutCts)
        {
            if (!string.IsNullOrWhiteSpace(input.TransactionId))
            {
                return await txManager.ExecuteInTransactionAsync(
                    owner,
                    input.TransactionId,
                    incrementStatementCount: false,
                    async (conn, tx, settings, token) =>
                    {
                        if (input.Analyze && primaryStmt.Classification != SqlStatementClassifier.Read)
                        {
                            await studio.AuthorizeWriteAsync(owner, input.ConnectionId, settings, input.ConfirmWrite, "sql.explain_analyze.authorize", token);
                        }

                        return await ExplainCoreAsync(conn, tx, settings, input, primaryStmt.Text, timeoutSeconds, token);
                    },
                    timeoutCts.Token);
            }

            var resolved = await studio.ResolveAsync(owner, input.ConnectionId, input.SqliteFilePath, input.Database, timeoutCts.Token);
            var requiresWrite = input.Analyze && primaryStmt.Classification != SqlStatementClassifier.Read;
            if (requiresWrite)
            {
                await studio.AuthorizeWriteAsync(owner, input.ConnectionId, resolved, input.ConfirmWrite, "sql.explain_analyze.authorize", timeoutCts.Token);
            }

            await using (var managed = await RelationalConnectionPool.OpenRelationalConnectionAsync(
                             resolved,
                             timeoutSeconds,
                             forceReadOnly: !requiresWrite,
                             timeoutCts.Token))
            {
                if (!requiresWrite)
                {
                    return await ExecuteReadOnlyScopedAsync(
                        managed.Connection,
                        resolved,
                        (conn, tx, token) => ExplainCoreAsync(conn, tx, resolved, input, primaryStmt.Text, timeoutSeconds, token),
                        timeoutCts.Token);
                }

                return await ExplainCoreAsync(managed.Connection, null, resolved, input, primaryStmt.Text, timeoutSeconds, timeoutCts.Token);
            }
        }
    }

    /// <summary>
    /// 在已打开连接上执行单表浏览核心逻辑, 包含富元数据提取, 物理行定位符提取与超限检测
    /// </summary>
    /// <param name="connection">数据库连接</param>
    /// <param name="transaction">可选当前事务</param>
    /// <param name="settings">连接配置</param>
    /// <param name="input">浏览请求</param>
    /// <param name="timeoutSeconds">命令超时秒数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>单表浏览响应</returns>
    private static async Task<TableBrowseV2Result> BrowseCoreAsync(
        DbConnection connection,
        DbTransaction? transaction,
        DataStudioConnectionSettings settings,
        TableBrowseV2Input input,
        int timeoutSeconds,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var (columns, estimatedRows, supportsRowLocator) = await InspectTableMetadataAsync(
                connection,
                transaction,
                settings,
                input.Schema,
                input.Table,
                ct);

            var columnTypes = BuildColumnTypeMap(settings.Engine, columns);
            var compiled = FilterTreeCompiler.Compile(settings.Engine, input.FilterTree, input.Sorts, columnTypes);
            var qualifiedTable = FormatQualifiedTable(settings, input.Schema, input.Table);

            var requestedLimit = input.MaxRows ?? input.PageSize;
            var effectivePageSize = DataStudioLimits.ClampBrowseRows(requestedLimit, input.LimitEnabled, defaultRows: 100);
            var page = Math.Max(1, input.Page);
            var offset = (long)(page - 1) * effectivePageSize;

            long? exactTotal = null;
            if (input.IncludeTotalCount)
            {
                await using (var countCmd = connection.CreateCommand())
                {
                    countCmd.Transaction = transaction;
                    countCmd.CommandTimeout = timeoutSeconds;
                    countCmd.CommandText = $"SELECT COUNT(*) FROM {qualifiedTable}{compiled.WhereSql};";
                    compiled.BindTo(countCmd);
                    exactTotal = Convert.ToInt64(await countCmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
                }
            }

            var hasPk = columns.Any(static c => c.IsPrimaryKey);
            var fetchRowLocator = !hasPk && supportsRowLocator;
            var selectSql = fetchRowLocator
                ? settings.Engine == DataStudioEngines.Postgres
                    ? $"SELECT CAST(t.\"ctid\" AS text) AS \"__hdb_loc\", t.* FROM {qualifiedTable} AS t{compiled.WhereSql}{compiled.OrderBySql} LIMIT @p_hdb_limit OFFSET @p_hdb_offset;"
                    : $"SELECT CAST(t.\"rowid\" AS text) AS \"__hdb_loc\", t.* FROM {qualifiedTable} AS t{compiled.WhereSql}{compiled.OrderBySql} LIMIT @p_hdb_limit OFFSET @p_hdb_offset;"
                : $"SELECT * FROM {qualifiedTable}{compiled.WhereSql}{compiled.OrderBySql} LIMIT @p_hdb_limit OFFSET @p_hdb_offset;";

            var fetchLimit = effectivePageSize + 1;
            var rows = new List<object?[]>(Math.Min(effectivePageSize, 256));
            List<string?>? locators = fetchRowLocator ? new List<string?>(Math.Min(effectivePageSize, 256)) : null;
            TableColumnRichMeta[] finalColumns = columns;
            var hasMore = false;

            await using (var dataCmd = connection.CreateCommand())
            {
                dataCmd.Transaction = transaction;
                dataCmd.CommandTimeout = timeoutSeconds;
                dataCmd.CommandText = selectSql;
                compiled.BindTo(dataCmd);
                DataStudioDriverHelpers.AddParameter(dataCmd, "@p_hdb_limit", fetchLimit);
                DataStudioDriverHelpers.AddParameter(dataCmd, "@p_hdb_offset", offset);

                await using (var reader = await dataCmd.ExecuteReaderAsync(ct))
                {
                    var colOffset = fetchRowLocator ? 1 : 0;
                    var dataColCount = Math.Max(0, reader.FieldCount - colOffset);
                    if (finalColumns.Length == 0 && dataColCount > 0)
                    {
                        var extracted = DataStudioDriverHelpers.ExtractColumns(reader);
                        finalColumns = extracted
                            .Skip(colOffset)
                            .Select(static c => new TableColumnRichMeta(
                                Name: c.Name,
                                DataType: c.DataType,
                                Comment: null,
                                IsPrimaryKey: false,
                                PrimaryKeyOrder: 0,
                                IsForeignKey: false,
                                FkTargetSchema: null,
                                FkTargetTable: null,
                                FkTargetColumn: null,
                                Nullable: true,
                                DefaultValue: null,
                                IsAutoIncrement: false))
                            .ToArray();
                    }

                    while (await reader.ReadAsync(ct))
                    {
                        if (rows.Count >= effectivePageSize)
                        {
                            hasMore = true;
                            break;
                        }

                        if (fetchRowLocator && locators != null)
                        {
                            locators.Add(reader.IsDBNull(0) ? null : Convert.ToString(reader.GetValue(0), CultureInfo.InvariantCulture));
                        }

                        var row = new object?[dataColCount];
                        for (var i = 0; i < dataColCount; i++)
                        {
                            row[i] = DataStudioDriverHelpers.FormatCellValue(reader.GetValue(i + colOffset));
                        }

                        rows.Add(row);
                    }
                }
            }

            if (!input.IncludeTotalCount && string.IsNullOrEmpty(compiled.WhereSql) && !hasMore && page == 1)
            {
                exactTotal = rows.Count;
            }

            sw.Stop();
            return new TableBrowseV2Result(
                Columns: finalColumns,
                Rows: rows.ToArray(),
                RowLocators: locators?.ToArray(),
                Total: exactTotal,
                EstimatedTotal: exactTotal ?? estimatedRows,
                TotalIsExact: exactTotal.HasValue,
                Page: page,
                PageSize: effectivePageSize,
                LimitEnabled: input.LimitEnabled,
                HasMore: hasMore,
                CompiledWhereSql: compiled.WhereSql.Trim(),
                CompiledOrderSql: compiled.OrderBySql.Trim(),
                DurationMs: Math.Max(1, sw.ElapsedMilliseconds));
        }
        catch (Exception ex) when (ex is PostgresException or MySqlException or SqliteException)
        {
            throw WrapDbException(ex);
        }
    }

    /// <summary>
    /// 在已打开连接上执行满足筛选条件树的精确 COUNT(*) 查询
    /// </summary>
    /// <param name="connection">数据库连接</param>
    /// <param name="transaction">可选当前事务</param>
    /// <param name="settings">连接配置</param>
    /// <param name="input">精确计数请求</param>
    /// <param name="timeoutSeconds">超时秒数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>精确总行数与耗时</returns>
    private static async Task<TableCountResult> CountCoreAsync(
        DbConnection connection,
        DbTransaction? transaction,
        DataStudioConnectionSettings settings,
        TableCountInput input,
        int timeoutSeconds,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var (columns, _, _) = await InspectTableMetadataAsync(connection, transaction, settings, input.Schema, input.Table, ct);
            var compiled = FilterTreeCompiler.Compile(settings.Engine, input.FilterTree, null, BuildColumnTypeMap(settings.Engine, columns));
            var qualifiedTable = FormatQualifiedTable(settings, input.Schema, input.Table);

            await using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandTimeout = timeoutSeconds;
                cmd.CommandText = $"SELECT COUNT(*) FROM {qualifiedTable}{compiled.WhereSql};";
                compiled.BindTo(cmd);
                var total = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
                sw.Stop();
                return new TableCountResult(total, Math.Max(1, sw.ElapsedMilliseconds));
            }
        }
        catch (Exception ex) when (ex is PostgresException or MySqlException or SqliteException)
        {
            throw WrapDbException(ex);
        }
    }

    /// <summary>
    /// 在已打开连接上按主键或行定位符拉取最大 8 MiB 的未截断原始单元格内容
    /// </summary>
    /// <param name="connection">数据库连接</param>
    /// <param name="transaction">可选当前事务</param>
    /// <param name="settings">连接配置</param>
    /// <param name="input">单元格读取请求</param>
    /// <param name="timeoutSeconds">超时秒数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>原始单元格数据与图片 MIME 类型</returns>
    private static async Task<TableCellReadResult> ReadRawCellCoreAsync(
        DbConnection connection,
        DbTransaction? transaction,
        DataStudioConnectionSettings settings,
        TableCellReadInput input,
        int timeoutSeconds,
        CancellationToken ct)
    {
        var hasKeys = input.PrimaryKey is { Count: > 0 };
        var hasLocator = !string.IsNullOrWhiteSpace(input.RowLocator) &&
                         settings.Engine is DataStudioEngines.Postgres or DataStudioEngines.Sqlite;
        if (!hasKeys && !hasLocator)
        {
            throw new DataStudioException(400, "db_cell_key_required", "读取原始大字段必须提供主键或行定位信息");
        }

        try
        {
            var (columns, _, _) = await InspectTableMetadataAsync(connection, transaction, settings, input.Schema, input.Table, ct);
            var colMap = BuildColumnMetaMap(settings.Engine, columns);
            var targetMeta = ResolveColumnMeta(colMap, columns, input.Column);
            var targetColName = targetMeta?.Name ?? input.Column.Trim();
            var quote = GetIdentifierQuoter(settings.Engine);
            var qualifiedTable = FormatQualifiedTable(settings, input.Schema, input.Table);

            var predicates = new List<string>();
            var parameters = new List<(string Name, object? Value)>();
            var pIdx = 0;

            if (hasLocator)
            {
                var locParam = $"@p_c{pIdx++}";
                if (settings.Engine == DataStudioEngines.Postgres)
                {
                    predicates.Add($"\"ctid\" = CAST({locParam} AS tid)");
                    parameters.Add((locParam, input.RowLocator!.Trim()));
                }
                else if (long.TryParse(input.RowLocator!.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rowIdVal))
                {
                    predicates.Add($"\"rowid\" = {locParam}");
                    parameters.Add((locParam, rowIdVal));
                }
            }

            if (hasKeys)
            {
                foreach (var pair in input.PrimaryKey!)
                {
                    DataStudioDriverHelpers.ValidateIdentifier(pair.Key);
                    var keyMeta = ResolveColumnMeta(colMap, columns, pair.Key);
                    var quotedKey = quote(keyMeta?.Name ?? pair.Key);
                    if (pair.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                    {
                        predicates.Add($"{quotedKey} IS NULL");
                    }
                    else
                    {
                        var dbVal = ConvertJsonElementForColumn(pair.Value, keyMeta?.DataType, settings.Engine);
                        if (dbVal is string strVal && strVal.Contains("…[truncated ", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        var pName = $"@p_c{pIdx++}";
                        predicates.Add($"{quotedKey} = {pName}");
                        parameters.Add((pName, dbVal));
                    }
                }
            }

            if (predicates.Count == 0)
            {
                throw new DataStudioException(400, "db_cell_key_required", "无法构造有效的单元格行匹配条件");
            }

            await using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandTimeout = timeoutSeconds;
                cmd.CommandText = $"SELECT {quote(targetColName)} FROM {qualifiedTable} WHERE {string.Join(" AND ", predicates)} LIMIT 1;";
                foreach (var (name, val) in parameters)
                {
                    DataStudioDriverHelpers.AddParameter(cmd, name, val);
                }

                await using (var reader = await cmd.ExecuteReaderAsync(ct))
                {
                    if (!await reader.ReadAsync(ct))
                    {
                        throw new DataStudioException(404, "db_row_not_found", "未找到对应的目标行记录");
                    }

                    var reportedType = targetMeta?.DataType ?? reader.GetDataTypeName(0);
                    if (reader.IsDBNull(0))
                    {
                        return new TableCellReadResult(
                            Column: targetColName,
                            DataType: reportedType,
                            IsNull: true,
                            IsBinary: false,
                            ByteLength: 0,
                            Truncated: false,
                            TextValue: null,
                            Base64Value: null,
                            MimeType: null);
                    }

                    var rawVal = reader.GetValue(0);
                    if (rawVal is byte[] rawBytes)
                    {
                        return BuildBinaryCellResult(targetColName, reportedType, rawBytes);
                    }
                    if (rawVal is ReadOnlyMemory<byte> memBytes)
                    {
                        return BuildBinaryCellResult(targetColName, reportedType, memBytes.ToArray());
                    }

                    var text = rawVal switch
                    {
                        string s => s,
                        DateTime dt => (dt.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(dt, DateTimeKind.Utc) : dt.ToUniversalTime())
                            .ToString("O", CultureInfo.InvariantCulture),
                        DateTimeOffset dto => dto.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                        _ => Convert.ToString(rawVal, CultureInfo.InvariantCulture) ?? string.Empty,
                    };

                    var utf8Bytes = Encoding.UTF8.GetBytes(text);
                    var truncated = utf8Bytes.Length > DataStudioLimits.MaxRawCellBytes;
                    if (truncated)
                    {
                        var end = DataStudioLimits.MaxRawCellBytes;
                        while (end > 0 && (utf8Bytes[end] & 0xC0) == 0x80)
                        {
                            end--;
                        }

                        var sliced = utf8Bytes[..end];
                        var slicedText = Encoding.UTF8.GetString(sliced);
                        return new TableCellReadResult(
                            Column: targetColName,
                            DataType: reportedType,
                            IsNull: false,
                            IsBinary: false,
                            ByteLength: utf8Bytes.Length,
                            Truncated: true,
                            TextValue: slicedText,
                            Base64Value: Convert.ToBase64String(sliced),
                            MimeType: SniffImageMimeType(sliced, slicedText));
                    }

                    return new TableCellReadResult(
                        Column: targetColName,
                        DataType: reportedType,
                        IsNull: false,
                        IsBinary: false,
                        ByteLength: utf8Bytes.Length,
                        Truncated: false,
                        TextValue: text,
                        Base64Value: Convert.ToBase64String(utf8Bytes),
                        MimeType: SniffImageMimeType(utf8Bytes, text));
                }
            }
        }
        catch (Exception ex) when (ex is PostgresException or MySqlException or SqliteException)
        {
            throw WrapDbException(ex);
        }
    }

    /// <summary>
    /// 组装二进制字节单元格结果, 执行 8 MiB 边界保护, UTF-8 探测与图像魔数嗅探
    /// </summary>
    /// <param name="column">列名</param>
    /// <param name="dataType">列类型</param>
    /// <param name="rawBytes">原始字节数组</param>
    /// <returns>单元格详情结果</returns>
    private static TableCellReadResult BuildBinaryCellResult(string column, string dataType, byte[] rawBytes)
    {
        var totalLength = rawBytes.LongLength;
        var truncated = rawBytes.Length > DataStudioLimits.MaxRawCellBytes;
        var effectiveBytes = truncated ? rawBytes[..DataStudioLimits.MaxRawCellBytes] : rawBytes;
        string? decodedText = null;
        try
        {
            var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            decodedText = strictUtf8.GetString(effectiveBytes);
        }
        catch (DecoderFallbackException)
        {
        }

        var mime = SniffImageMimeType(effectiveBytes, decodedText);
        return new TableCellReadResult(
            Column: column,
            DataType: dataType,
            IsNull: false,
            IsBinary: true,
            ByteLength: totalLength,
            Truncated: truncated,
            TextValue: mime is null ? decodedText : null,
            Base64Value: Convert.ToBase64String(effectiveBytes),
            MimeType: mime);
    }

    /// <summary>
    /// 根据字节魔数头或 SVG/DataURL 文本前缀零反射嗅探常见图像 MIME 类型
    /// </summary>
    /// <param name="bytes">字节切片</param>
    /// <param name="text">可选解码文本</param>
    /// <returns>匹配的图像 MIME 类型或 null</returns>
    private static string? SniffImageMimeType(ReadOnlySpan<byte> bytes, string? text)
    {
        if (bytes.Length >= 8 &&
            bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47 &&
            bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A)
        {
            return "image/png";
        }

        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return "image/jpeg";
        }

        if (bytes.Length >= 6 &&
            bytes[0] == (byte)'G' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'8' &&
            (bytes[4] == (byte)'7' || bytes[4] == (byte)'9') && bytes[5] == (byte)'a')
        {
            return "image/gif";
        }

        if (bytes.Length >= 12 &&
            bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F' &&
            bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P')
        {
            return "image/webp";
        }

        if (bytes.Length >= 2 && bytes[0] == (byte)'B' && bytes[1] == (byte)'M')
        {
            return "image/bmp";
        }

        if (!string.IsNullOrWhiteSpace(text))
        {
            var trimmed = text.AsSpan().TrimStart();
            if (trimmed.StartsWith("<svg", StringComparison.OrdinalIgnoreCase) ||
                (trimmed.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase) &&
                 trimmed.Length <= 262144 &&
                 trimmed.Contains("<svg", StringComparison.OrdinalIgnoreCase)))
            {
                return "image/svg+xml";
            }
        }

        return null;
    }

    /// <summary>
    /// 编译批量增删改请求为参数化命令集合, 对无主键表强制应用全列匹配与单行限制保护
    /// </summary>
    /// <param name="settings">连接配置</param>
    /// <param name="schema">可选模式名</param>
    /// <param name="table">目标表名</param>
    /// <param name="columns">表列元数据</param>
    /// <param name="input">批量变更输入</param>
    /// <returns>按先删后改再增或请求顺序组织的命令清单</returns>
    private static List<CompiledMutationCommand> BuildMutationCommands(
        DataStudioConnectionSettings settings,
        string? schema,
        string table,
        TableColumnRichMeta[] columns,
        TableMutateInput input)
    {
        var quote = GetIdentifierQuoter(settings.Engine);
        var qualifiedTable = FormatQualifiedTable(settings, schema, table);
        var colMap = BuildColumnMetaMap(settings.Engine, columns);
        var pkColumns = columns
            .Where(static c => c.IsPrimaryKey)
            .OrderBy(static c => c.PrimaryKeyOrder)
            .Select(static c => c.Name)
            .ToArray();

        var commands = new List<CompiledMutationCommand>();

        if (input.Inserts != null)
        {
            foreach (var row in input.Inserts)
            {
                if (row == null)
                {
                    continue;
                }

                if (row.Count == 0)
                {
                    var emptyInsertSql = settings.Engine == DataStudioEngines.MySql
                        ? $"INSERT INTO {qualifiedTable} () VALUES ();"
                        : $"INSERT INTO {qualifiedTable} DEFAULT VALUES;";
                    commands.Add(new CompiledMutationCommand("insert", emptyInsertSql, emptyInsertSql, []));
                    continue;
                }

                var colNames = new List<string>(row.Count);
                var placeholders = new List<string>(row.Count);
                var previewLiterals = new List<string>(row.Count);
                var parameters = new List<(string Name, object? Value)>(row.Count);
                var idx = 0;

                foreach (var pair in row)
                {
                    DataStudioDriverHelpers.ValidateIdentifier(pair.Key);
                    var meta = ResolveColumnMeta(colMap, columns, pair.Key);
                    colNames.Add(quote(meta?.Name ?? pair.Key));
                    var dbVal = ConvertJsonElementForColumn(pair.Value, meta?.DataType, settings.Engine);
                    var pName = $"@p_i{idx++}";
                    placeholders.Add(pName);
                    parameters.Add((pName, dbVal));
                    previewLiterals.Add(FormatPreviewLiteral(dbVal));
                }

                var sql = $"INSERT INTO {qualifiedTable} ({string.Join(", ", colNames)}) VALUES ({string.Join(", ", placeholders)});";
                var preview = $"INSERT INTO {qualifiedTable} ({string.Join(", ", colNames)}) VALUES ({string.Join(", ", previewLiterals)});";
                commands.Add(new CompiledMutationCommand("insert", sql, preview, parameters));
            }
        }

        if (input.Updates != null)
        {
            foreach (var item in input.Updates)
            {
                if (item?.Changes == null || item.Changes.Count == 0)
                {
                    continue;
                }

                var setClauses = new List<string>(item.Changes.Count);
                var previewSets = new List<string>(item.Changes.Count);
                var parameters = new List<(string Name, object? Value)>();
                var pIdx = 0;

                foreach (var change in item.Changes)
                {
                    DataStudioDriverHelpers.ValidateIdentifier(change.Key);
                    var meta = ResolveColumnMeta(colMap, columns, change.Key);
                    var quotedCol = quote(meta?.Name ?? change.Key);
                    var dbVal = ConvertJsonElementForColumn(change.Value, meta?.DataType, settings.Engine);
                    var pName = $"@p_u{pIdx++}";
                    setClauses.Add($"{quotedCol} = {pName}");
                    previewSets.Add($"{quotedCol} = {FormatPreviewLiteral(dbVal)}");
                    parameters.Add((pName, dbVal));
                }

                var (whereSql, previewWhere, limitSuffix) = BuildRowTargetWhereClause(
                    settings.Engine,
                    qualifiedTable,
                    pkColumns,
                    columns,
                    colMap,
                    quote,
                    item.Keys,
                    item.OriginalRow,
                    item.RowLocator,
                    parameters,
                    ref pIdx);

                var sql = $"UPDATE {qualifiedTable} SET {string.Join(", ", setClauses)} WHERE {whereSql}{limitSuffix};";
                var preview = $"UPDATE {qualifiedTable} SET {string.Join(", ", previewSets)} WHERE {previewWhere}{limitSuffix};";
                commands.Add(new CompiledMutationCommand("update", sql, preview, parameters));
            }
        }

        if (input.Deletes != null)
        {
            foreach (var item in input.Deletes)
            {
                if (item == null)
                {
                    continue;
                }

                var parameters = new List<(string Name, object? Value)>();
                var pIdx = 0;
                var (whereSql, previewWhere, limitSuffix) = BuildRowTargetWhereClause(
                    settings.Engine,
                    qualifiedTable,
                    pkColumns,
                    columns,
                    colMap,
                    quote,
                    item.Keys,
                    item.OriginalRow,
                    item.RowLocator,
                    parameters,
                    ref pIdx);

                var sql = $"DELETE FROM {qualifiedTable} WHERE {whereSql}{limitSuffix};";
                var preview = $"DELETE FROM {qualifiedTable} WHERE {previewWhere}{limitSuffix};";
                commands.Add(new CompiledMutationCommand("delete", sql, preview, parameters));
            }
        }

        return commands;
    }

    /// <summary>
    /// 构造单行更新或删除的精确匹配条件, 有主键表按主键匹配, 无主键表强制执行全列匹配加 ctid/rowid/LIMIT 1 单行保护
    /// </summary>
    /// <param name="engine">数据库引擎标识</param>
    /// <param name="qualifiedTable">转义后的表全名</param>
    /// <param name="pkColumns">主键列名数组</param>
    /// <param name="columns">完整列元数据数组</param>
    /// <param name="colMap">列元数据字典</param>
    /// <param name="quote">标识符转义委托</param>
    /// <param name="keys">可选主键键值字典</param>
    /// <param name="originalRow">可选原始整行字典</param>
    /// <param name="rowLocator">可选底层物理定位符</param>
    /// <param name="parameters">命令参数集合</param>
    /// <param name="pIdx">参数递增计数</param>
    /// <returns>可执行 WHERE, 预览 WHERE 与可选 MySQL LIMIT 1 尾缀</returns>
    private static (string WhereSql, string PreviewWhere, string LimitSuffix) BuildRowTargetWhereClause(
        string engine,
        string qualifiedTable,
        string[] pkColumns,
        TableColumnRichMeta[] columns,
        IReadOnlyDictionary<string, TableColumnRichMeta> colMap,
        Func<string, string> quote,
        Dictionary<string, JsonElement>? keys,
        Dictionary<string, JsonElement>? originalRow,
        string? rowLocator,
        List<(string Name, object? Value)> parameters,
        ref int pIdx)
    {
        if (pkColumns.Length > 0)
        {
            var pkClauses = new List<string>(pkColumns.Length);
            var pkPreviews = new List<string>(pkColumns.Length);
            foreach (var pkCol in pkColumns)
            {
                JsonElement pkElem = default;
                var found = (keys != null && TryGetCaseInsensitive(keys, pkCol, out pkElem)) ||
                            (originalRow != null && TryGetCaseInsensitive(originalRow, pkCol, out pkElem));
                if (!found)
                {
                    throw new DataStudioException(400, "db_pk_required", $"更新或删除操作缺少主键列 {pkCol} 的匹配值");
                }

                var quotedPk = quote(pkCol);
                if (pkElem.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                {
                    pkClauses.Add($"{quotedPk} IS NULL");
                    pkPreviews.Add($"{quotedPk} IS NULL");
                }
                else
                {
                    var meta = ResolveColumnMeta(colMap, columns, pkCol);
                    var dbVal = ConvertJsonElementForColumn(pkElem, meta?.DataType, engine);
                    var pName = $"@p_k{pIdx++}";
                    pkClauses.Add($"{quotedPk} = {pName}");
                    pkPreviews.Add($"{quotedPk} = {FormatPreviewLiteral(dbVal)}");
                    parameters.Add((pName, dbVal));
                }
            }

            return (string.Join(" AND ", pkClauses), string.Join(" AND ", pkPreviews), string.Empty);
        }

        if (originalRow is null || originalRow.Count == 0)
        {
            throw new DataStudioException(400, "db_row_match_required", "该表未定义主键, 更新或删除必须提供 originalRow 完整原始行进行全列匹配保护");
        }

        var matchClauses = new List<string>(originalRow.Count);
        var previewMatches = new List<string>(originalRow.Count);
        foreach (var pair in originalRow)
        {
            DataStudioDriverHelpers.ValidateIdentifier(pair.Key);
            var meta = ResolveColumnMeta(colMap, columns, pair.Key);
            var quotedCol = quote(meta?.Name ?? pair.Key);
            if (pair.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            {
                matchClauses.Add($"{quotedCol} IS NULL");
                previewMatches.Add($"{quotedCol} IS NULL");
            }
            else
            {
                var dbVal = ConvertJsonElementForColumn(pair.Value, meta?.DataType, engine);
                if (dbVal is string s && s.Contains("…[truncated ", StringComparison.Ordinal))
                {
                    continue;
                }

                var pName = $"@p_m{pIdx++}";
                matchClauses.Add($"{quotedCol} = {pName}");
                previewMatches.Add($"{quotedCol} = {FormatPreviewLiteral(dbVal)}");
                parameters.Add((pName, dbVal));
            }
        }

        if (matchClauses.Count == 0)
        {
            throw new DataStudioException(400, "db_row_match_required", "无主键表全列匹配条件为空, 无法安全执行修改");
        }

        var fullMatchSql = string.Join(" AND ", matchClauses);
        var fullMatchPreview = string.Join(" AND ", previewMatches);

        if (engine == DataStudioEngines.Postgres)
        {
            if (!string.IsNullOrWhiteSpace(rowLocator))
            {
                var locParam = $"@p_loc{pIdx++}";
                parameters.Add((locParam, rowLocator.Trim()));
                return (
                    $"\"ctid\" = CAST({locParam} AS tid) AND ({fullMatchSql})",
                    $"\"ctid\" = CAST({FormatPreviewLiteral(rowLocator.Trim())} AS tid) AND ({fullMatchPreview})",
                    string.Empty);
            }

            return (
                $"\"ctid\" IN (SELECT \"ctid\" FROM {qualifiedTable} WHERE {fullMatchSql} LIMIT 1)",
                $"\"ctid\" IN (SELECT \"ctid\" FROM {qualifiedTable} WHERE {fullMatchPreview} LIMIT 1)",
                string.Empty);
        }

        if (engine == DataStudioEngines.Sqlite)
        {
            if (!string.IsNullOrWhiteSpace(rowLocator) &&
                long.TryParse(rowLocator.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rid))
            {
                var locParam = $"@p_loc{pIdx++}";
                parameters.Add((locParam, rid));
                return (
                    $"\"rowid\" = {locParam} AND ({fullMatchSql})",
                    $"\"rowid\" = {rid.ToString(CultureInfo.InvariantCulture)} AND ({fullMatchPreview})",
                    string.Empty);
            }

            return (
                $"\"rowid\" IN (SELECT \"rowid\" FROM {qualifiedTable} WHERE {fullMatchSql} LIMIT 1)",
                $"\"rowid\" IN (SELECT \"rowid\" FROM {qualifiedTable} WHERE {fullMatchPreview} LIMIT 1)",
                string.Empty);
        }

        return (fullMatchSql, fullMatchPreview, " LIMIT 1");
    }

    /// <summary>
    /// 组装纯预览模式下的行内变更统计响应
    /// </summary>
    /// <param name="commands">已编译命令集合</param>
    /// <param name="inTransaction">是否关联活跃事务</param>
    /// <param name="elapsedMs">编译耗时毫秒</param>
    /// <returns>仅预览结果</returns>
    private static TableMutateResult BuildPreviewMutateResult(
        List<CompiledMutationCommand> commands,
        bool inTransaction,
        long elapsedMs)
    {
        var ins = commands.Count(static c => c.Kind == "insert");
        var upd = commands.Count(static c => c.Kind == "update");
        var del = commands.Count(static c => c.Kind == "delete");
        return new TableMutateResult(
            PreviewOnly: true,
            PreviewStatements: commands.Select(static c => c.PreviewSql).ToArray(),
            InsertedCount: ins,
            UpdatedCount: upd,
            DeletedCount: del,
            TotalAffectedRows: 0,
            InTransaction: inTransaction,
            DurationMs: Math.Max(1, elapsedMs));
    }

    /// <summary>
    /// 在绑定事务上依次执行全部行内增删改命令并分类统计影响行数
    /// </summary>
    /// <param name="connection">已打开连接</param>
    /// <param name="transaction">活跃事务</param>
    /// <param name="commands">已编译命令列表</param>
    /// <param name="timeoutSeconds">命令超时秒数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>插入, 更新, 删除与总受影响行数</returns>
    private static async Task<(int Inserted, int Updated, int Deleted, long Total)> ExecuteMutationCommandsAsync(
        DbConnection connection,
        DbTransaction transaction,
        List<CompiledMutationCommand> commands,
        int timeoutSeconds,
        CancellationToken ct)
    {
        var inserted = 0;
        var updated = 0;
        var deleted = 0;
        long total = 0;

        foreach (var cmdSpec in commands)
        {
            await using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandTimeout = timeoutSeconds;
                cmd.CommandText = cmdSpec.Sql;
                foreach (var (name, val) in cmdSpec.Parameters)
                {
                    DataStudioDriverHelpers.AddParameter(cmd, name, val);
                }

                var affected = Math.Max(0, await cmd.ExecuteNonQueryAsync(ct));
                total += affected;
                switch (cmdSpec.Kind)
                {
                    case "insert":
                        inserted += affected;
                        break;
                    case "update":
                        updated += affected;
                        break;
                    case "delete":
                        deleted += affected;
                        break;
                }
            }
        }

        return (inserted, updated, deleted, total);
    }

    /// <summary>
    /// 在已打开连接上执行单表各列的数据质量与高频值分布画像查询
    /// </summary>
    /// <param name="connection">数据库连接</param>
    /// <param name="transaction">可选当前事务</param>
    /// <param name="settings">连接配置</param>
    /// <param name="input">画像分析请求</param>
    /// <param name="timeoutSeconds">超时秒数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>列级画像分析报告</returns>
    private static async Task<TableAnalyzeResult> AnalyzeCoreAsync(
        DbConnection connection,
        DbTransaction? transaction,
        DataStudioConnectionSettings settings,
        TableAnalyzeInput input,
        int timeoutSeconds,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var (columns, _, _) = await InspectTableMetadataAsync(connection, transaction, settings, input.Schema, input.Table, ct);
            var compiled = FilterTreeCompiler.Compile(settings.Engine, input.FilterTree, null, BuildColumnTypeMap(settings.Engine, columns));
            var qualifiedTable = FormatQualifiedTable(settings, input.Schema, input.Table);
            var quote = GetIdentifierQuoter(settings.Engine);

            long totalRows;
            await using (var countCmd = connection.CreateCommand())
            {
                countCmd.Transaction = transaction;
                countCmd.CommandTimeout = timeoutSeconds;
                countCmd.CommandText = $"SELECT COUNT(*) FROM {qualifiedTable}{compiled.WhereSql};";
                compiled.BindTo(countCmd);
                totalRows = Convert.ToInt64(await countCmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
            }

            var targetCols = columns.Take(MaxAnalyzedColumns).ToArray();
            var stats = new List<ColumnProfileStat>(targetCols.Length);

            foreach (var col in targetCols)
            {
                var isNumeric = IsNumericSqlType(col.DataType);
                var isBinaryOrComplex = IsBinaryOrUnorderableType(col.DataType);
                if (totalRows == 0)
                {
                    stats.Add(new ColumnProfileStat(
                        Column: col.Name,
                        DataType: col.DataType,
                        IsNumeric: isNumeric,
                        NonNullCount: 0,
                        NullCount: 0,
                        NullRate: 0,
                        DistinctCount: 0,
                        MinValue: null,
                        MaxValue: null,
                        AvgValue: null,
                        SumValue: null,
                        TopValues: []));
                    continue;
                }

                var quotedCol = quote(col.Name);
                var textExpr = settings.Engine == DataStudioEngines.MySql
                    ? $"CAST({quotedCol} AS CHAR)"
                    : $"CAST({quotedCol} AS TEXT)";
                var comparableExpr = isBinaryOrComplex ? textExpr : quotedCol;
                var floatCastType = settings.Engine switch
                {
                    DataStudioEngines.Postgres => "DOUBLE PRECISION",
                    DataStudioEngines.MySql => "DOUBLE",
                    _ => "REAL",
                };

                long nonNullCount = 0;
                long distinctCount = 0;
                string? minVal = null;
                string? maxVal = null;
                double? avgVal = null;
                double? sumVal = null;

                var aggSql = isNumeric
                    ? $"SELECT COUNT({quotedCol}), COUNT(DISTINCT {comparableExpr}), MIN({comparableExpr}), MAX({comparableExpr}), AVG(CAST({quotedCol} AS {floatCastType})), SUM(CAST({quotedCol} AS {floatCastType})) FROM {qualifiedTable}{compiled.WhereSql};"
                    : $"SELECT COUNT({quotedCol}), COUNT(DISTINCT {comparableExpr}), MIN({comparableExpr}), MAX({comparableExpr}) FROM {qualifiedTable}{compiled.WhereSql};";

                await using (var aggCmd = connection.CreateCommand())
                {
                    aggCmd.Transaction = transaction;
                    aggCmd.CommandTimeout = timeoutSeconds;
                    aggCmd.CommandText = aggSql;
                    compiled.BindTo(aggCmd);
                    await using (var reader = await aggCmd.ExecuteReaderAsync(ct))
                    {
                        if (await reader.ReadAsync(ct))
                        {
                            nonNullCount = reader.IsDBNull(0) ? 0 : Convert.ToInt64(reader.GetValue(0), CultureInfo.InvariantCulture);
                            distinctCount = reader.IsDBNull(1) ? 0 : Convert.ToInt64(reader.GetValue(1), CultureInfo.InvariantCulture);
                            minVal = reader.IsDBNull(2) ? null : Convert.ToString(DataStudioDriverHelpers.FormatCellValue(reader.GetValue(2)), CultureInfo.InvariantCulture);
                            maxVal = reader.IsDBNull(3) ? null : Convert.ToString(DataStudioDriverHelpers.FormatCellValue(reader.GetValue(3)), CultureInfo.InvariantCulture);
                            if (isNumeric && reader.FieldCount >= 6)
                            {
                                avgVal = reader.IsDBNull(4) ? null : Math.Round(Convert.ToDouble(reader.GetValue(4), CultureInfo.InvariantCulture), 4);
                                sumVal = reader.IsDBNull(5) ? null : Math.Round(Convert.ToDouble(reader.GetValue(5), CultureInfo.InvariantCulture), 4);
                            }
                        }
                    }
                }

                var topWhere = string.IsNullOrWhiteSpace(compiled.WhereSql)
                    ? $" WHERE {quotedCol} IS NOT NULL"
                    : $"{compiled.WhereSql} AND {quotedCol} IS NOT NULL";
                var topValues = new List<ColumnTopValueItem>(10);

                await using (var topCmd = connection.CreateCommand())
                {
                    topCmd.Transaction = transaction;
                    topCmd.CommandTimeout = timeoutSeconds;
                    topCmd.CommandText = $"SELECT {comparableExpr} AS v, COUNT(*) AS cnt FROM {qualifiedTable}{topWhere} GROUP BY {comparableExpr} ORDER BY cnt DESC LIMIT 10;";
                    compiled.BindTo(topCmd);
                    await using (var reader = await topCmd.ExecuteReaderAsync(ct))
                    {
                        while (await reader.ReadAsync(ct))
                        {
                            var formatted = Convert.ToString(DataStudioDriverHelpers.FormatCellValue(reader.GetValue(0)), CultureInfo.InvariantCulture);
                            var cnt = Convert.ToInt64(reader.GetValue(1), CultureInfo.InvariantCulture);
                            var ratio = totalRows > 0 ? Math.Round((double)cnt / totalRows, 4) : 0;
                            topValues.Add(new ColumnTopValueItem(formatted, cnt, ratio));
                        }
                    }
                }

                var nullCount = Math.Max(0, totalRows - nonNullCount);
                var nullRate = totalRows > 0 ? Math.Round((double)nullCount / totalRows, 4) : 0;
                stats.Add(new ColumnProfileStat(
                    Column: col.Name,
                    DataType: col.DataType,
                    IsNumeric: isNumeric,
                    NonNullCount: nonNullCount,
                    NullCount: nullCount,
                    NullRate: nullRate,
                    DistinctCount: distinctCount,
                    MinValue: minVal,
                    MaxValue: maxVal,
                    AvgValue: avgVal,
                    SumValue: sumVal,
                    TopValues: topValues.ToArray()));
            }

            sw.Stop();
            return new TableAnalyzeResult(
                Schema: ResolveDisplaySchema(settings, input.Schema),
                Table: input.Table.Trim(),
                TotalRows: totalRows,
                Columns: stats.ToArray(),
                DurationMs: Math.Max(1, sw.ElapsedMilliseconds));
        }
        catch (Exception ex) when (ex is PostgresException or MySqlException or SqliteException)
        {
            throw WrapDbException(ex);
        }
    }

    /// <summary>
    /// 在指定连接与事务上下文中逐条运行用户 SQL 语句, 收集 Notice 通知并持久化至执行历史表
    /// </summary>
    /// <param name="owner">桌面账号标识</param>
    /// <param name="connection">已打开连接</param>
    /// <param name="transaction">可选当前事务</param>
    /// <param name="settings">连接配置</param>
    /// <param name="input">SQL 执行请求</param>
    /// <param name="statements">切分后的语句序列</param>
    /// <param name="classification">整体分类</param>
    /// <param name="maxRows">单结果集最大行数</param>
    /// <param name="timeoutSeconds">单语句超时秒数</param>
    /// <param name="inInteractiveTx">是否位于交互式事务中</param>
    /// <param name="useSavepointOnContinue">事务内遇错继续是否启用 SAVEPOINT 保护</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完整结果集与逐句执行消息</returns>
    private async Task<SqlExecuteV2Result> RunStatementsOnConnectionAsync(
        long owner,
        DbConnection connection,
        DbTransaction? transaction,
        DataStudioConnectionSettings settings,
        SqlExecuteV2Input input,
        IReadOnlyList<SqlStatementInfo> statements,
        string classification,
        int maxRows,
        int timeoutSeconds,
        bool inInteractiveTx,
        bool useSavepointOnContinue,
        CancellationToken ct)
    {
        var totalSw = Stopwatch.StartNew();
        var allSets = new List<DataStudioResultSet>(statements.Count);
        var logs = new List<SqlStatementLogEntry>(statements.Count);
        var currentNotices = new List<string>();
        long totalAffected = 0;
        var successCount = 0;
        var errorCount = 0;

        NoticeEventHandler? pgHandler = null;
        MySqlInfoMessageEventHandler? myHandler = null;

        if (connection is NpgsqlConnection pgConn)
        {
            pgHandler = (_, args) =>
            {
                if (!string.IsNullOrWhiteSpace(args.Notice.MessageText))
                {
                    currentNotices.Add($"{args.Notice.Severity}: {args.Notice.MessageText}");
                }
            };
            pgConn.Notice += pgHandler;
        }
        else if (connection is MySqlConnection myConn)
        {
            myHandler = (_, args) =>
            {
                foreach (var err in args.Errors)
                {
                    if (!string.IsNullOrWhiteSpace(err.Message))
                    {
                        currentNotices.Add($"{err.Level}: {err.Message}");
                    }
                }
            };
            myConn.InfoMessage += myHandler;
        }

        var connKey = input.ConnectionId?.Trim() ?? "sqlite-grant";
        var dbName = settings.Database ?? string.Empty;
        var schemaName = ResolveDisplaySchema(settings, input.Schema) ?? string.Empty;

        try
        {
            await ApplyOptionalSchemaContextAsync(connection, transaction, settings, input.Schema, ct);

            for (var index = 0; index < statements.Count; index++)
            {
                var stmt = statements[index];
                var stmtSw = Stopwatch.StartNew();
                currentNotices.Clear();
                var snippet = stmt.Text.Length > 160 ? stmt.Text[..160] + "..." : stmt.Text;
                var spName = $"_hdb_sp_{index}";

                if (useSavepointOnContinue && transaction != null)
                {
                    await ExecuteControlSqlAsync(connection, transaction, $"SAVEPOINT {spName};", ct);
                }

                try
                {
                    await using (var cmd = connection.CreateCommand())
                    {
                        cmd.Transaction = transaction;
                        cmd.CommandTimeout = timeoutSeconds;
                        cmd.CommandText = stmt.Text;

                        await using (var reader = await cmd.ExecuteReaderAsync(ct))
                        {
                            var (sets, affected) = await DataStudioDriverHelpers.ReadResultSetsAsync(
                                reader,
                                $"语句 {index + 1} ({stmt.Keyword})",
                                maxRows,
                                ct);
                            stmtSw.Stop();
                            allSets.AddRange(sets);
                            totalAffected += affected;
                            successCount++;

                            var returnedRows = sets.Sum(static s => s.RowCount);
                            var summaryMsg = sets.FirstOrDefault()?.Message ?? $"影响 {affected} 行";
                            logs.Add(new SqlStatementLogEntry(
                                StatementIndex: index + 1,
                                SqlSnippet: snippet,
                                Keyword: stmt.Keyword,
                                Status: "success",
                                DurationMs: Math.Max(1, stmtSw.ElapsedMilliseconds),
                                AffectedRows: affected,
                                ReturnedRows: returnedRows,
                                Message: summaryMsg,
                                Notices: currentNotices.ToArray()));
                        }
                    }

                    if (useSavepointOnContinue && transaction != null)
                    {
                        await ExecuteControlSqlAsync(connection, transaction, $"RELEASE SAVEPOINT {spName};", ct);
                    }
                }
                catch (Exception ex) when (ex is PostgresException or MySqlException or SqliteException)
                {
                    stmtSw.Stop();
                    errorCount++;
                    if (useSavepointOnContinue && transaction != null)
                    {
                        try
                        {
                            await ExecuteControlSqlAsync(connection, transaction, $"ROLLBACK TO SAVEPOINT {spName};", CancellationToken.None);
                            await ExecuteControlSqlAsync(connection, transaction, $"RELEASE SAVEPOINT {spName};", CancellationToken.None);
                        }
                        catch (Exception)
                        {
                        }
                    }

                    var wrapped = WrapDbException(ex);
                    logs.Add(new SqlStatementLogEntry(
                        StatementIndex: index + 1,
                        SqlSnippet: snippet,
                        Keyword: stmt.Keyword,
                        Status: "error",
                        DurationMs: Math.Max(1, stmtSw.ElapsedMilliseconds),
                        AffectedRows: null,
                        ReturnedRows: null,
                        Message: wrapped.Message,
                        Notices: currentNotices.ToArray()));

                    if (!input.ContinueOnError)
                    {
                        totalSw.Stop();
                        RecordHistorySafe(owner, connKey, dbName, schemaName, input.Sql, classification, totalSw.ElapsedMilliseconds, totalAffected, "error");
                        throw wrapped;
                    }
                }
            }

            totalSw.Stop();
            RecordHistorySafe(
                owner,
                connKey,
                dbName,
                schemaName,
                input.Sql,
                classification,
                totalSw.ElapsedMilliseconds,
                totalAffected,
                errorCount > 0 ? "error" : "success");

            return new SqlExecuteV2Result(
                Classification: classification,
                DurationMs: Math.Max(1, totalSw.ElapsedMilliseconds),
                TotalAffectedRows: totalAffected,
                StatementCount: statements.Count,
                SuccessCount: successCount,
                ErrorCount: errorCount,
                InTransaction: inInteractiveTx,
                TransactionId: inInteractiveTx ? input.TransactionId : null,
                ResultSets: allSets.ToArray(),
                Messages: logs.ToArray());
        }
        finally
        {
            if (pgHandler != null && connection is NpgsqlConnection pg)
            {
                pg.Notice -= pgHandler;
            }
            if (myHandler != null && connection is MySqlConnection my)
            {
                my.InfoMessage -= myHandler;
            }
        }
    }

    /// <summary>
    /// 在连接上运行引擎对应的 EXPLAIN 指令并将输出解析为统一树节点与全表扫描告警
    /// </summary>
    /// <param name="connection">已打开连接</param>
    /// <param name="transaction">可选当前事务</param>
    /// <param name="settings">连接配置</param>
    /// <param name="input">执行计划输入</param>
    /// <param name="statementSql">待分析的单条 SQL</param>
    /// <param name="timeoutSeconds">命令超时秒数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>归一化执行计划结果</returns>
    private static async Task<SqlExplainResult> ExplainCoreAsync(
        DbConnection connection,
        DbTransaction? transaction,
        DataStudioConnectionSettings settings,
        SqlExplainInput input,
        string statementSql,
        int timeoutSeconds,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var warnings = new List<string>();
        try
        {
            await ApplyOptionalSchemaContextAsync(connection, transaction, settings, input.Schema, ct);

            if (settings.Engine == DataStudioEngines.Postgres)
            {
                var opts = input.Analyze ? "FORMAT JSON, COSTS TRUE, ANALYZE TRUE, BUFFERS TRUE" : "FORMAT JSON, COSTS TRUE";
                await using (var cmd = connection.CreateCommand())
                {
                    cmd.Transaction = transaction;
                    cmd.CommandTimeout = timeoutSeconds;
                    cmd.CommandText = $"EXPLAIN ({opts}) {statementSql}";
                    var rawJson = Convert.ToString(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture) ?? "[]";
                    var nodeId = 0;
                    var nodes = ParsePostgresExplainJson(rawJson, warnings, ref nodeId);
                    var topCost = nodes.FirstOrDefault()?.TotalCost;
                    sw.Stop();
                    return new SqlExplainResult(
                        Engine: settings.Engine,
                        RawPlan: rawJson,
                        Nodes: nodes,
                        Warnings: warnings.ToArray(),
                        TotalCost: topCost,
                        DurationMs: Math.Max(1, sw.ElapsedMilliseconds));
                }
            }

            if (settings.Engine == DataStudioEngines.MySql)
            {
                await using (var cmd = connection.CreateCommand())
                {
                    cmd.Transaction = transaction;
                    cmd.CommandTimeout = timeoutSeconds;
                    cmd.CommandText = $"EXPLAIN FORMAT=JSON {statementSql}";
                    var rawJson = Convert.ToString(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture) ?? "{}";
                    var nodeId = 0;
                    var nodes = ParseMySqlExplainJson(rawJson, warnings, ref nodeId);
                    var topCost = nodes.FirstOrDefault()?.TotalCost;
                    sw.Stop();
                    return new SqlExplainResult(
                        Engine: settings.Engine,
                        RawPlan: rawJson,
                        Nodes: nodes,
                        Warnings: warnings.ToArray(),
                        TotalCost: topCost,
                        DurationMs: Math.Max(1, sw.ElapsedMilliseconds));
                }
            }

            await using (var sqliteCmd = connection.CreateCommand())
            {
                sqliteCmd.Transaction = transaction;
                sqliteCmd.CommandTimeout = timeoutSeconds;
                sqliteCmd.CommandText = $"EXPLAIN QUERY PLAN {statementSql}";
                var planRows = new List<SqlitePlanRow>();
                var rawBuilder = new StringBuilder();
                await using (var reader = await sqliteCmd.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        var id = reader.FieldCount > 0 && !reader.IsDBNull(0) ? Convert.ToInt32(reader.GetValue(0), CultureInfo.InvariantCulture) : planRows.Count + 1;
                        var parent = reader.FieldCount > 1 && !reader.IsDBNull(1) ? Convert.ToInt32(reader.GetValue(1), CultureInfo.InvariantCulture) : 0;
                        var detailCol = Math.Min(3, reader.FieldCount - 1);
                        var detail = reader.IsDBNull(detailCol) ? string.Empty : Convert.ToString(reader.GetValue(detailCol), CultureInfo.InvariantCulture) ?? string.Empty;
                        planRows.Add(new SqlitePlanRow(id, parent, detail));
                        rawBuilder.AppendLine($"[{id} <- {parent}] {detail}");
                    }
                }

                var nodes = BuildSqlitePlanTree(planRows, warnings);
                sw.Stop();
                return new SqlExplainResult(
                    Engine: settings.Engine,
                    RawPlan: rawBuilder.ToString().TrimEnd(),
                    Nodes: nodes,
                    Warnings: warnings.ToArray(),
                    TotalCost: null,
                    DurationMs: Math.Max(1, sw.ElapsedMilliseconds));
            }
        }
        catch (Exception ex) when (ex is PostgresException or MySqlException or SqliteException)
        {
            throw WrapDbException(ex);
        }
    }

    /// <summary>
    /// 零反射解析 PostgreSQL EXPLAIN (FORMAT JSON) 输出为统一树状计划节点并提取全表扫描告警
    /// </summary>
    /// <param name="rawJson">PostgreSQL 返回的 JSON 字符串</param>
    /// <param name="warnings">告警收集器</param>
    /// <param name="nodeSeq">节点递增序号</param>
    /// <returns>根节点数组</returns>
    private static ExplainPlanNode[] ParsePostgresExplainJson(
        string rawJson,
        List<string> warnings,
        ref int nodeSeq)
    {
        using (var doc = JsonDocument.Parse(rawJson))
        {
            var roots = new List<ExplainPlanNode>();
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in doc.RootElement.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("Plan", out var planElem))
                    {
                        roots.Add(ParsePostgresPlanElement(planElem, warnings, ref nodeSeq));
                    }
                }
            }

            return roots.ToArray();
        }
    }

    /// <summary>
    /// 递归转换单个 PostgreSQL Plan JSON 对象为 ExplainPlanNode
    /// </summary>
    /// <param name="plan">当前 Plan JSON 元素</param>
    /// <param name="warnings">告警收集器</param>
    /// <param name="nodeSeq">节点递增序号</param>
    /// <returns>转换后的节点</returns>
    private static ExplainPlanNode ParsePostgresPlanElement(
        JsonElement plan,
        List<string> warnings,
        ref int nodeSeq)
    {
        nodeSeq++;
        var id = $"pg-{nodeSeq}";
        var nodeType = ReadJsonString(plan, "Node Type") ?? "Plan";
        var relation = ReadJsonString(plan, "Relation Name");
        var indexName = ReadJsonString(plan, "Index Name");
        var objectName = relation ?? indexName;
        var startupCost = ReadJsonDouble(plan, "Startup Cost");
        var totalCost = ReadJsonDouble(plan, "Total Cost");
        var planRows = ReadJsonLong(plan, "Plan Rows");
        var actualRows = ReadJsonLong(plan, "Actual Rows");
        var actualTime = ReadJsonDouble(plan, "Actual Total Time");
        var filter = ReadJsonString(plan, "Filter") ?? ReadJsonString(plan, "Index Cond") ?? ReadJsonString(plan, "Hash Cond");
        var isSeqScan = string.Equals(nodeType, "Seq Scan", StringComparison.OrdinalIgnoreCase);
        string? warning = null;
        if (isSeqScan)
        {
            warning = string.IsNullOrWhiteSpace(relation)
                ? "检测到顺序全表扫描 (Seq Scan)"
                : $"表 {relation} 发生全表顺序扫描 (Seq Scan), 建议核查过滤列索引";
            warnings.Add(warning);
        }

        var children = new List<ExplainPlanNode>();
        if (plan.TryGetProperty("Plans", out var subPlans) && subPlans.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in subPlans.EnumerateArray())
            {
                children.Add(ParsePostgresPlanElement(child, warnings, ref nodeSeq));
            }
        }

        return new ExplainPlanNode(
            Id: id,
            Operation: nodeType,
            ObjectName: objectName,
            AccessType: indexName != null ? $"{nodeType} ({indexName})" : nodeType,
            StartupCost: startupCost,
            TotalCost: totalCost,
            PlanRows: planRows,
            ActualRows: actualRows,
            ActualTimeMs: actualTime,
            Filter: filter,
            Extra: ReadJsonString(plan, "Join Type"),
            IsFullTableScan: isSeqScan,
            Warning: warning,
            Children: children.ToArray());
    }

    /// <summary>
    /// 零反射解析 MySQL EXPLAIN FORMAT=JSON 输出为统一树状计划节点并标记 type=ALL 全表扫描
    /// </summary>
    /// <param name="rawJson">MySQL 返回的 JSON 字符串</param>
    /// <param name="warnings">告警收集器</param>
    /// <param name="nodeSeq">节点递增序号</param>
    /// <returns>根节点数组</returns>
    private static ExplainPlanNode[] ParseMySqlExplainJson(
        string rawJson,
        List<string> warnings,
        ref int nodeSeq)
    {
        using (var doc = JsonDocument.Parse(rawJson))
        {
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("query_block", out var qb))
            {
                return [ParseMySqlBlockElement(qb, "Query Block", warnings, ref nodeSeq)];
            }

            return [];
        }
    }

    /// <summary>
    /// 递归解析 MySQL query_block 下的 table, nested_loop, ordering_operation 等子结构
    /// </summary>
    /// <param name="elem">当前 JSON 节点</param>
    /// <param name="defaultOp">默认算子名</param>
    /// <param name="warnings">告警收集器</param>
    /// <param name="nodeSeq">节点递增序号</param>
    /// <returns>统一树节点</returns>
    private static ExplainPlanNode ParseMySqlBlockElement(
        JsonElement elem,
        string defaultOp,
        List<string> warnings,
        ref int nodeSeq)
    {
        nodeSeq++;
        var id = $"my-{nodeSeq}";
        double? totalCost = null;
        if (elem.TryGetProperty("cost_info", out var costInfo) && costInfo.ValueKind == JsonValueKind.Object)
        {
            totalCost = ReadJsonDouble(costInfo, "query_cost") ??
                        ReadJsonDouble(costInfo, "read_cost") ??
                        ReadJsonDouble(costInfo, "eval_cost");
        }

        if (elem.TryGetProperty("table", out var tableObj) && tableObj.ValueKind == JsonValueKind.Object &&
            defaultOp == "TableStep")
        {
            return ParseMySqlTableElement(tableObj, warnings, ref nodeSeq);
        }

        var children = new List<ExplainPlanNode>();
        if (elem.TryGetProperty("ordering_operation", out var ord) && ord.ValueKind == JsonValueKind.Object)
        {
            var usingFilesort = ord.TryGetProperty("using_filesort", out var fs) && fs.ValueKind == JsonValueKind.True;
            var ordChild = ParseMySqlBlockElement(ord, usingFilesort ? "Ordering (Filesort)" : "Ordering", warnings, ref nodeSeq);
            children.Add(ordChild);
        }
        else if (elem.TryGetProperty("grouping_operation", out var grp) && grp.ValueKind == JsonValueKind.Object)
        {
            children.Add(ParseMySqlBlockElement(grp, "Grouping", warnings, ref nodeSeq));
        }
        else
        {
            if (elem.TryGetProperty("nested_loop", out var nl) && nl.ValueKind == JsonValueKind.Array)
            {
                foreach (var step in nl.EnumerateArray())
                {
                    if (step.ValueKind == JsonValueKind.Object && step.TryGetProperty("table", out var stepTbl))
                    {
                        children.Add(ParseMySqlTableElement(stepTbl, warnings, ref nodeSeq));
                    }
                    else
                    {
                        children.Add(ParseMySqlBlockElement(step, "Nested Loop Step", warnings, ref nodeSeq));
                    }
                }
            }
            if (elem.TryGetProperty("table", out var directTbl) && directTbl.ValueKind == JsonValueKind.Object)
            {
                children.Add(ParseMySqlTableElement(directTbl, warnings, ref nodeSeq));
            }
        }

        return new ExplainPlanNode(
            Id: id,
            Operation: defaultOp,
            ObjectName: null,
            AccessType: null,
            StartupCost: null,
            TotalCost: totalCost,
            PlanRows: null,
            ActualRows: null,
            ActualTimeMs: null,
            Filter: null,
            Extra: null,
            IsFullTableScan: false,
            Warning: null,
            Children: children.ToArray());
    }

    /// <summary>
    /// 解析 MySQL EXPLAIN JSON 中的单个 table 访问算子节点
    /// </summary>
    /// <param name="tableObj">table JSON 对象</param>
    /// <param name="warnings">告警收集器</param>
    /// <param name="nodeSeq">节点递增序号</param>
    /// <returns>表访问计划节点</returns>
    private static ExplainPlanNode ParseMySqlTableElement(
        JsonElement tableObj,
        List<string> warnings,
        ref int nodeSeq)
    {
        nodeSeq++;
        var id = $"my-{nodeSeq}";
        var tableName = ReadJsonString(tableObj, "table_name") ?? "table";
        var accessType = ReadJsonString(tableObj, "access_type") ?? "UNKNOWN";
        var key = ReadJsonString(tableObj, "key");
        var rowsExamined = ReadJsonLong(tableObj, "rows_examined_per_scan") ?? ReadJsonLong(tableObj, "rows_produced_per_join");
        var condition = ReadJsonString(tableObj, "attached_condition");
        double? cost = null;
        if (tableObj.TryGetProperty("cost_info", out var ci) && ci.ValueKind == JsonValueKind.Object)
        {
            var readCost = ReadJsonDouble(ci, "read_cost") ?? 0;
            var evalCost = ReadJsonDouble(ci, "eval_cost") ?? 0;
            if (readCost > 0 || evalCost > 0)
            {
                cost = Math.Round(readCost + evalCost, 4);
            }
        }

        var isFullScan = string.Equals(accessType, "ALL", StringComparison.OrdinalIgnoreCase);
        string? warning = null;
        if (isFullScan)
        {
            warning = $"表 {tableName} 发生全表扫描 (access_type=ALL), 未命中索引";
            warnings.Add(warning);
        }

        return new ExplainPlanNode(
            Id: id,
            Operation: $"Table Scan ({accessType})",
            ObjectName: tableName,
            AccessType: key != null ? $"{accessType} (key: {key})" : accessType,
            StartupCost: null,
            TotalCost: cost,
            PlanRows: rowsExamined,
            ActualRows: null,
            ActualTimeMs: null,
            Filter: condition,
            Extra: key != null ? $"key={key}" : null,
            IsFullTableScan: isFullScan,
            Warning: warning,
            Children: []);
    }

    /// <summary>
    /// 将 SQLite EXPLAIN QUERY PLAN 的父子行列表组装为树状 ExplainPlanNode 数组并识别全表 SCAN
    /// </summary>
    /// <param name="rows">SQLite 计划行列表</param>
    /// <param name="warnings">告警收集器</param>
    /// <returns>根节点数组</returns>
    private static ExplainPlanNode[] BuildSqlitePlanTree(
        List<SqlitePlanRow> rows,
        List<string> warnings)
    {
        var childLookup = rows.ToLookup(static r => r.ParentId);
        var knownIds = rows.Select(static r => r.Id).ToHashSet();

        ExplainPlanNode BuildNode(SqlitePlanRow row)
        {
            var detail = row.Detail.Trim();
            var isScan = (detail.StartsWith("SCAN ", StringComparison.OrdinalIgnoreCase) ||
                          detail.StartsWith("SCAN TABLE ", StringComparison.OrdinalIgnoreCase)) &&
                         !detail.Contains("USING INDEX", StringComparison.OrdinalIgnoreCase) &&
                         !detail.Contains("USING COVERING INDEX", StringComparison.OrdinalIgnoreCase) &&
                         !detail.Contains("USING INTEGER PRIMARY KEY", StringComparison.OrdinalIgnoreCase);

            string? objName = null;
            var tokens = detail.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length >= 2)
            {
                objName = string.Equals(tokens[1], "TABLE", StringComparison.OrdinalIgnoreCase) && tokens.Length >= 3
                    ? tokens[2]
                    : tokens[1];
            }

            string? warning = null;
            if (isScan)
            {
                warning = $"SQLite 全表扫描: {detail}";
                warnings.Add(warning);
            }

            var children = childLookup[row.Id].Select(BuildNode).ToArray();
            return new ExplainPlanNode(
                Id: $"sq-{row.Id}",
                Operation: detail,
                ObjectName: objName,
                AccessType: tokens.FirstOrDefault(),
                StartupCost: null,
                TotalCost: null,
                PlanRows: null,
                ActualRows: null,
                ActualTimeMs: null,
                Filter: null,
                Extra: null,
                IsFullTableScan: isScan,
                Warning: warning,
                Children: children);
        }

        return rows
            .Where(r => !knownIds.Contains(r.ParentId) || r.ParentId == r.Id)
            .Select(BuildNode)
            .ToArray();
    }

    /// <summary>
    /// 按数据库方言读取单表富列元数据(含注释, 联合主键序号, 外键引用, 自增标记), 估算行数与物理定位能力
    /// </summary>
    /// <param name="connection">已打开连接</param>
    /// <param name="transaction">可选当前事务</param>
    /// <param name="settings">连接配置</param>
    /// <param name="schema">可选模式名</param>
    /// <param name="table">目标表名</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>富列元数据数组, 目录估算总行数及是否支持物理行定位符</returns>
    internal static async Task<(TableColumnRichMeta[] Columns, long? EstimatedRows, bool SupportsRowLocator)> InspectTableMetadataAsync(
        DbConnection connection,
        DbTransaction? transaction,
        DataStudioConnectionSettings settings,
        string? schema,
        string table,
        CancellationToken ct)
    {
        var cleanTable = table.Trim();
        DataStudioDriverHelpers.ValidateIdentifier(cleanTable);

        if (settings.Engine == DataStudioEngines.Postgres)
        {
            var effectiveSchema = string.IsNullOrWhiteSpace(schema) ? "public" : schema.Trim();
            long? estimated = null;
            var relKind = "r";

            await using (var relCmd = connection.CreateCommand())
            {
                relCmd.Transaction = transaction;
                relCmd.CommandText = """
                    SELECT c.relkind::text,
                           CASE WHEN c.reltuples >= 0 THEN CAST(c.reltuples AS bigint) ELSE NULL END
                    FROM pg_class c
                    JOIN pg_namespace n ON n.oid = c.relnamespace
                    WHERE n.nspname = @schema AND c.relname = @table;
                    """;
                DataStudioDriverHelpers.AddParameter(relCmd, "@schema", effectiveSchema);
                DataStudioDriverHelpers.AddParameter(relCmd, "@table", cleanTable);
                await using (var reader = await relCmd.ExecuteReaderAsync(ct))
                {
                    if (await reader.ReadAsync(ct))
                    {
                        relKind = reader.IsDBNull(0) ? "r" : reader.GetString(0);
                        estimated = reader.IsDBNull(1) ? null : reader.GetInt64(1);
                    }
                }
            }

            var fkMap = new Dictionary<string, (string Schema, string Table, string Column)>(StringComparer.Ordinal);
            await using (var fkCmd = connection.CreateCommand())
            {
                fkCmd.Transaction = transaction;
                fkCmd.CommandText = """
                    SELECT a.attname,
                           fn.nspname,
                           fc.relname,
                           fa.attname
                    FROM pg_constraint con
                    JOIN pg_class c ON c.oid = con.conrelid
                    JOIN pg_namespace n ON n.oid = c.relnamespace
                    JOIN pg_class fc ON fc.oid = con.confrelid
                    JOIN pg_namespace fn ON fn.oid = fc.relnamespace
                    JOIN LATERAL generate_subscripts(con.conkey, 1) AS sub(i) ON TRUE
                    JOIN pg_attribute a ON a.attrelid = c.oid AND a.attnum = con.conkey[sub.i]
                    JOIN pg_attribute fa ON fa.attrelid = fc.oid AND fa.attnum = con.confkey[sub.i]
                    WHERE con.contype = 'f'
                      AND n.nspname = @schema
                      AND c.relname = @table;
                    """;
                DataStudioDriverHelpers.AddParameter(fkCmd, "@schema", effectiveSchema);
                DataStudioDriverHelpers.AddParameter(fkCmd, "@table", cleanTable);
                await using (var reader = await fkCmd.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        fkMap[reader.GetString(0)] = (reader.GetString(1), reader.GetString(2), reader.GetString(3));
                    }
                }
            }

            var cols = new List<TableColumnRichMeta>();
            await using (var colCmd = connection.CreateCommand())
            {
                colCmd.Transaction = transaction;
                colCmd.CommandText = """
                    SELECT a.attname,
                           pg_catalog.format_type(a.atttypid, a.atttypmod) AS data_type,
                           pg_catalog.col_description(c.oid, a.attnum) AS col_comment,
                           NOT a.attnotnull AS is_nullable,
                           pg_catalog.pg_get_expr(d.adbin, d.adrelid) AS column_default,
                           COALESCE((
                               SELECT pos.ord::int
                               FROM pg_index ix
                               JOIN LATERAL unnest(ix.indkey) WITH ORDINALITY AS pos(attnum, ord) ON pos.attnum = a.attnum
                               WHERE ix.indrelid = c.oid AND ix.indisprimary
                               LIMIT 1
                           ), 0) AS pk_order,
                           (a.attidentity <> '') AS is_identity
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
                await using (var reader = await colCmd.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        var colName = reader.GetString(0);
                        var dataType = reader.GetString(1);
                        var comment = reader.IsDBNull(2) ? null : reader.GetString(2);
                        var nullable = reader.GetBoolean(3);
                        var defaultVal = reader.IsDBNull(4) ? null : reader.GetString(4);
                        var pkOrder = reader.IsDBNull(5) ? 0 : reader.GetInt32(5);
                        var isIdentity = !reader.IsDBNull(6) && reader.GetBoolean(6);
                        var isAutoInc = isIdentity || (defaultVal?.StartsWith("nextval(", StringComparison.OrdinalIgnoreCase) ?? false);
                        var hasFk = fkMap.TryGetValue(colName, out var fk);

                        cols.Add(new TableColumnRichMeta(
                            Name: colName,
                            DataType: dataType,
                            Comment: comment,
                            IsPrimaryKey: pkOrder > 0,
                            PrimaryKeyOrder: pkOrder,
                            IsForeignKey: hasFk,
                            FkTargetSchema: hasFk ? fk.Schema : null,
                            FkTargetTable: hasFk ? fk.Table : null,
                            FkTargetColumn: hasFk ? fk.Column : null,
                            Nullable: nullable,
                            DefaultValue: defaultVal,
                            IsAutoIncrement: isAutoInc));
                    }
                }
            }

            return (cols.ToArray(), estimated, relKind is "r" or "p");
        }

        if (settings.Engine == DataStudioEngines.MySql)
        {
            var effectiveDb = ResolveDisplaySchema(settings, schema);
            if (string.IsNullOrWhiteSpace(effectiveDb))
            {
                throw new DataStudioException(400, "db_schema_required", "MySQL 数据浏览与编辑必须指定数据库名称");
            }

            long? estimated = null;
            await using (var tblCmd = connection.CreateCommand())
            {
                tblCmd.Transaction = transaction;
                tblCmd.CommandText = "SELECT TABLE_ROWS FROM information_schema.TABLES WHERE TABLE_SCHEMA = @db AND TABLE_NAME = @table;";
                DataStudioDriverHelpers.AddParameter(tblCmd, "@db", effectiveDb);
                DataStudioDriverHelpers.AddParameter(tblCmd, "@table", cleanTable);
                var rawEst = await tblCmd.ExecuteScalarAsync(ct);
                if (rawEst is not (null or DBNull))
                {
                    estimated = Convert.ToInt64(rawEst, CultureInfo.InvariantCulture);
                }
            }

            var pkOrderMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            await using (var pkCmd = connection.CreateCommand())
            {
                pkCmd.Transaction = transaction;
                pkCmd.CommandText = """
                    SELECT COLUMN_NAME, SEQ_IN_INDEX
                    FROM information_schema.STATISTICS
                    WHERE TABLE_SCHEMA = @db AND TABLE_NAME = @table AND INDEX_NAME = 'PRIMARY'
                    ORDER BY SEQ_IN_INDEX;
                    """;
                DataStudioDriverHelpers.AddParameter(pkCmd, "@db", effectiveDb);
                DataStudioDriverHelpers.AddParameter(pkCmd, "@table", cleanTable);
                await using (var reader = await pkCmd.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        if (!reader.IsDBNull(0) && !reader.IsDBNull(1))
                        {
                            pkOrderMap[reader.GetString(0)] = Convert.ToInt32(reader.GetValue(1), CultureInfo.InvariantCulture);
                        }
                    }
                }
            }

            var fkMap = new Dictionary<string, (string Schema, string Table, string Column)>(StringComparer.OrdinalIgnoreCase);
            await using (var fkCmd = connection.CreateCommand())
            {
                fkCmd.Transaction = transaction;
                fkCmd.CommandText = """
                    SELECT COLUMN_NAME, REFERENCED_TABLE_SCHEMA, REFERENCED_TABLE_NAME, REFERENCED_COLUMN_NAME
                    FROM information_schema.KEY_COLUMN_USAGE
                    WHERE TABLE_SCHEMA = @db
                      AND TABLE_NAME = @table
                      AND REFERENCED_TABLE_NAME IS NOT NULL;
                    """;
                DataStudioDriverHelpers.AddParameter(fkCmd, "@db", effectiveDb);
                DataStudioDriverHelpers.AddParameter(fkCmd, "@table", cleanTable);
                await using (var reader = await fkCmd.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        fkMap[reader.GetString(0)] = (
                            reader.IsDBNull(1) ? effectiveDb : reader.GetString(1),
                            reader.GetString(2),
                            reader.GetString(3));
                    }
                }
            }

            var cols = new List<TableColumnRichMeta>();
            await using (var colCmd = connection.CreateCommand())
            {
                colCmd.Transaction = transaction;
                colCmd.CommandText = """
                    SELECT COLUMN_NAME, COLUMN_TYPE, COLUMN_COMMENT, IS_NULLABLE, COLUMN_DEFAULT, COLUMN_KEY, EXTRA
                    FROM information_schema.COLUMNS
                    WHERE TABLE_SCHEMA = @db AND TABLE_NAME = @table
                    ORDER BY ORDINAL_POSITION;
                    """;
                DataStudioDriverHelpers.AddParameter(colCmd, "@db", effectiveDb);
                DataStudioDriverHelpers.AddParameter(colCmd, "@table", cleanTable);
                await using (var reader = await colCmd.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        var colName = reader.GetString(0);
                        var colType = reader.GetString(1);
                        var comment = reader.IsDBNull(2) || string.IsNullOrWhiteSpace(reader.GetString(2)) ? null : reader.GetString(2);
                        var nullable = string.Equals(reader.GetString(3), "YES", StringComparison.OrdinalIgnoreCase);
                        var defaultVal = reader.IsDBNull(4) ? null : Convert.ToString(reader.GetValue(4), CultureInfo.InvariantCulture);
                        var colKey = reader.IsDBNull(5) ? string.Empty : reader.GetString(5);
                        var extra = reader.IsDBNull(6) ? string.Empty : reader.GetString(6);
                        var pkOrder = pkOrderMap.TryGetValue(colName, out var seq)
                            ? seq
                            : string.Equals(colKey, "PRI", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                        var hasFk = fkMap.TryGetValue(colName, out var fk);

                        cols.Add(new TableColumnRichMeta(
                            Name: colName,
                            DataType: colType,
                            Comment: comment,
                            IsPrimaryKey: pkOrder > 0,
                            PrimaryKeyOrder: pkOrder,
                            IsForeignKey: hasFk,
                            FkTargetSchema: hasFk ? fk.Schema : null,
                            FkTargetTable: hasFk ? fk.Table : null,
                            FkTargetColumn: hasFk ? fk.Column : null,
                            Nullable: nullable,
                            DefaultValue: defaultVal,
                            IsAutoIncrement: extra.Contains("auto_increment", StringComparison.OrdinalIgnoreCase)));
                    }
                }
            }

            return (cols.ToArray(), estimated, false);
        }

        string? sqliteDdl = null;
        string? sqliteObjType = null;
        await using (var ddlCmd = connection.CreateCommand())
        {
            ddlCmd.Transaction = transaction;
            ddlCmd.CommandText = "SELECT type, sql FROM sqlite_master WHERE type IN ('table', 'view') AND name = @name;";
            DataStudioDriverHelpers.AddParameter(ddlCmd, "@name", cleanTable);
            await using (var reader = await ddlCmd.ExecuteReaderAsync(ct))
            {
                if (await reader.ReadAsync(ct))
                {
                    sqliteObjType = reader.IsDBNull(0) ? null : reader.GetString(0);
                    sqliteDdl = reader.IsDBNull(1) ? null : reader.GetString(1);
                }
            }
        }

        var sqliteComments = ExtractSqliteColumnComments(sqliteDdl);
        var hasAutoincrementInDdl = sqliteDdl?.Contains("AUTOINCREMENT", StringComparison.OrdinalIgnoreCase) ?? false;
        var withoutRowId = sqliteDdl?.Contains("WITHOUT ROWID", StringComparison.OrdinalIgnoreCase) ?? false;
        var quotedSqliteTable = DataStudioDriverHelpers.QuoteDoubleQuote(cleanTable);

        var sqliteFks = new Dictionary<string, (string Table, string Column)>(StringComparer.OrdinalIgnoreCase);
        if (string.Equals(sqliteObjType, "table", StringComparison.OrdinalIgnoreCase))
        {
            await using (var fkCmd = connection.CreateCommand())
            {
                fkCmd.Transaction = transaction;
                fkCmd.CommandText = $"PRAGMA foreign_key_list({quotedSqliteTable});";
                await using (var reader = await fkCmd.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        var refTable = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);
                        var fromCol = reader.IsDBNull(3) ? string.Empty : reader.GetString(3);
                        var toCol = reader.IsDBNull(4) ? string.Empty : reader.GetString(4);
                        if (!string.IsNullOrEmpty(fromCol) && !string.IsNullOrEmpty(refTable))
                        {
                            sqliteFks[fromCol] = (refTable, toCol);
                        }
                    }
                }
            }
        }

        var sqliteCols = new List<TableColumnRichMeta>();
        await using (var infoCmd = connection.CreateCommand())
        {
            infoCmd.Transaction = transaction;
            infoCmd.CommandText = $"PRAGMA table_info({quotedSqliteTable});";
            await using (var reader = await infoCmd.ExecuteReaderAsync(ct))
            {
                while (await reader.ReadAsync(ct))
                {
                    var colName = reader.GetString(1);
                    var colType = reader.IsDBNull(2) || string.IsNullOrWhiteSpace(reader.GetString(2)) ? "ANY" : reader.GetString(2);
                    var notNull = !reader.IsDBNull(3) && reader.GetInt32(3) != 0;
                    var defaultVal = reader.IsDBNull(4) ? null : Convert.ToString(reader.GetValue(4), CultureInfo.InvariantCulture);
                    var pkOrder = reader.IsDBNull(5) ? 0 : reader.GetInt32(5);
                    sqliteComments.TryGetValue(colName, out var comment);
                    var hasFk = sqliteFks.TryGetValue(colName, out var fk);
                    var isAutoInc = pkOrder == 1 && (hasAutoincrementInDdl || string.Equals(colType.Trim(), "INTEGER", StringComparison.OrdinalIgnoreCase));

                    sqliteCols.Add(new TableColumnRichMeta(
                        Name: colName,
                        DataType: colType,
                        Comment: comment,
                        IsPrimaryKey: pkOrder > 0,
                        PrimaryKeyOrder: pkOrder,
                        IsForeignKey: hasFk,
                        FkTargetSchema: hasFk ? "main" : null,
                        FkTargetTable: hasFk ? fk.Table : null,
                        FkTargetColumn: hasFk ? fk.Column : null,
                        Nullable: !notNull && pkOrder == 0,
                        DefaultValue: defaultVal,
                        IsAutoIncrement: isAutoInc));
                }
            }
        }

        var supportsRowId = string.Equals(sqliteObjType, "table", StringComparison.OrdinalIgnoreCase) && !withoutRowId;
        return (sqliteCols.ToArray(), null, supportsRowId);
    }

    /// <summary>
    /// 从 SQLite CREATE TABLE 建表 DDL 文本中零正则提取各列的行尾单行注释与块注释作为字段说明
    /// </summary>
    /// <param name="ddl">SQLite 原始建表语句</param>
    /// <returns>不区分大小写的列名到注释文本映射</returns>
    internal static Dictionary<string, string> ExtractSqliteColumnComments(string? ddl)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(ddl))
        {
            return result;
        }

        var openParen = ddl.IndexOf('(');
        var closeParen = ddl.LastIndexOf(')');
        if (openParen < 0 || closeParen <= openParen)
        {
            return result;
        }

        var body = ddl[(openParen + 1)..closeParen];
        var lines = body.Split('\n');
        string? lastSeenCol = null;

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            string? inlineComment = null;
            var dashIdx = FindUnquotedToken(line, "--");
            var codeSegment = line;
            if (dashIdx >= 0)
            {
                inlineComment = line[(dashIdx + 2)..].Trim();
                codeSegment = line[..dashIdx].Trim();
            }
            else
            {
                var blockStart = FindUnquotedToken(line, "/*");
                if (blockStart >= 0)
                {
                    var blockEnd = line.IndexOf("*/", blockStart + 2, StringComparison.Ordinal);
                    if (blockEnd > blockStart)
                    {
                        inlineComment = line[(blockStart + 2)..blockEnd].Trim();
                    }
                }
            }

            var candidateCol = TryReadLeadingColumnIdentifier(codeSegment);
            if (!string.IsNullOrWhiteSpace(candidateCol))
            {
                lastSeenCol = candidateCol;
            }

            if (!string.IsNullOrWhiteSpace(inlineComment) && !string.IsNullOrWhiteSpace(candidateCol ?? lastSeenCol))
            {
                result[candidateCol ?? lastSeenCol!] = inlineComment;
            }
        }

        return result;
    }

    /// <summary>
    /// 在引号字面量之外定位注释起始标记位置
    /// </summary>
    /// <param name="line">单行 DDL 文本</param>
    /// <param name="token">待定位标记如 -- 或 /*</param>
    /// <returns>命中索引或 -1</returns>
    private static int FindUnquotedToken(string line, string token)
    {
        char? quote = null;
        for (var i = 0; i <= line.Length - token.Length; i++)
        {
            var ch = line[i];
            if (quote.HasValue)
            {
                if (ch == quote.Value)
                {
                    quote = null;
                }
                continue;
            }

            if (ch is '\'' or '"' or '`')
            {
                quote = ch;
                continue;
            }

            if (line.AsSpan(i).StartsWith(token, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// 从 SQLite 表定义单行头部提取列名并排除表级 PRIMARY KEY, FOREIGN KEY, UNIQUE, CHECK 与 CONSTRAINT 关键字
    /// </summary>
    /// <param name="segment">剥离注释后的单行文本</param>
    /// <returns>解析出的列名或 null</returns>
    private static string? TryReadLeadingColumnIdentifier(string segment)
    {
        var trimmed = segment.TrimStart(',', ' ', '\t', '\r');
        if (trimmed.Length == 0)
        {
            return null;
        }

        if (trimmed[0] is '"' or '`' or '[')
        {
            var endChar = trimmed[0] == '[' ? ']' : trimmed[0];
            var closeIdx = trimmed.IndexOf(endChar, 1);
            return closeIdx > 1 ? trimmed[1..closeIdx] : null;
        }

        var end = 0;
        while (end < trimmed.Length && (char.IsLetterOrDigit(trimmed[end]) || trimmed[end] == '_'))
        {
            end++;
        }

        if (end == 0)
        {
            return null;
        }

        var word = trimmed[..end];
        if (word.Equals("PRIMARY", StringComparison.OrdinalIgnoreCase) ||
            word.Equals("FOREIGN", StringComparison.OrdinalIgnoreCase) ||
            word.Equals("UNIQUE", StringComparison.OrdinalIgnoreCase) ||
            word.Equals("CHECK", StringComparison.OrdinalIgnoreCase) ||
            word.Equals("CONSTRAINT", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return word;
    }

    /// <summary>
    /// 将客户端传入的动态 JsonElement 按目标列声明类型与引擎方言转换为零反射 ADO.NET 参数对象
    /// </summary>
    /// <param name="element">JSON 单元格值</param>
    /// <param name="declaredType">可选列声明类型</param>
    /// <param name="engine">数据库引擎标识</param>
    /// <returns>数据库驱动可直接绑定的 CLR 值</returns>
    internal static object? ConvertJsonElementForColumn(JsonElement element, string? declaredType, string engine)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                return null;
            case JsonValueKind.True:
                return true;
            case JsonValueKind.False:
                return false;
            case JsonValueKind.Number:
            {
                if (element.TryGetInt64(out var l))
                {
                    return l;
                }
                if (element.TryGetDecimal(out var dec))
                {
                    return dec;
                }

                return element.GetDouble();
            }
            case JsonValueKind.Object:
            case JsonValueKind.Array:
                return element.GetRawText();
            case JsonValueKind.String:
            {
                var raw = element.GetString() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(declaredType))
                {
                    return raw;
                }

                var lower = declaredType.Trim().ToLowerInvariant();
                if (lower.Contains("bytea", StringComparison.Ordinal) ||
                    lower.Contains("blob", StringComparison.Ordinal) ||
                    lower.Contains("binary", StringComparison.Ordinal))
                {
                    if (raw.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            return Convert.FromHexString(raw[2..]);
                        }
                        catch (FormatException)
                        {
                        }
                    }
                    if (raw.StartsWith("base64:", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            return Convert.FromBase64String(raw[7..]);
                        }
                        catch (FormatException)
                        {
                        }
                    }
                }

                if (lower.StartsWith("bool", StringComparison.Ordinal))
                {
                    if (bool.TryParse(raw, out var b))
                    {
                        return b;
                    }
                }
                else if (lower.Contains("int", StringComparison.Ordinal) || lower.Contains("serial", StringComparison.Ordinal))
                {
                    if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var lv))
                    {
                        return lv;
                    }
                }
                else if (lower.Contains("numeric", StringComparison.Ordinal) || lower.Contains("decimal", StringComparison.Ordinal))
                {
                    if (decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var dv))
                    {
                        return dv;
                    }
                }
                else if (lower.Contains("float", StringComparison.Ordinal) || lower.Contains("double", StringComparison.Ordinal) || lower.Contains("real", StringComparison.Ordinal))
                {
                    if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var fv) && double.IsFinite(fv))
                    {
                        return fv;
                    }
                }
                else if (lower == "uuid" && Guid.TryParse(raw, out var gv))
                {
                    return gv;
                }
                else if (engine == DataStudioEngines.Postgres)
                {
                    if (lower == "date" && DateOnly.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                    {
                        return d;
                    }
                    if (lower.StartsWith("timestamp", StringComparison.Ordinal) &&
                        DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dto))
                    {
                        return lower.Contains("with time zone", StringComparison.Ordinal) || lower == "timestamptz"
                            ? dto.UtcDateTime
                            : DateTime.SpecifyKind(dto.DateTime, DateTimeKind.Unspecified);
                    }
                }

                return raw;
            }
            default:
                return element.GetRawText();
        }
    }

    /// <summary>
    /// 按引擎方言格式化完整的限定表名如 "schema"."table" 或 `db`.`table`
    /// </summary>
    /// <param name="settings">连接配置</param>
    /// <param name="schema">可选模式名</param>
    /// <param name="table">目标表名</param>
    /// <returns>安全转义后的限定表名</returns>
    internal static string FormatQualifiedTable(
        DataStudioConnectionSettings settings,
        string? schema,
        string table)
    {
        if (settings.Engine == DataStudioEngines.MySql)
        {
            var db = ResolveDisplaySchema(settings, schema);
            return string.IsNullOrWhiteSpace(db)
                ? DataStudioDriverHelpers.QuoteBacktick(table)
                : $"{DataStudioDriverHelpers.QuoteBacktick(db)}.{DataStudioDriverHelpers.QuoteBacktick(table)}";
        }

        if (settings.Engine == DataStudioEngines.Postgres)
        {
            var pgSchema = string.IsNullOrWhiteSpace(schema) ? "public" : schema.Trim();
            return $"{DataStudioDriverHelpers.QuoteDoubleQuote(pgSchema)}.{DataStudioDriverHelpers.QuoteDoubleQuote(table)}";
        }

        return DataStudioDriverHelpers.QuoteDoubleQuote(table);
    }

    /// <summary>
    /// 获取目标数据库方言的标识符转义函数
    /// </summary>
    /// <param name="engine">引擎名称</param>
    /// <returns>标识符转义函数</returns>
    internal static Func<string, string> GetIdentifierQuoter(string engine) =>
        engine == DataStudioEngines.MySql
            ? DataStudioDriverHelpers.QuoteBacktick
            : DataStudioDriverHelpers.QuoteDoubleQuote;

    /// <summary>
    /// 解析用于展示或查询的有效模式名称
    /// </summary>
    /// <param name="settings">连接配置</param>
    /// <param name="schema">显式传入的模式名</param>
    /// <returns>生效模式名称</returns>
    internal static string? ResolveDisplaySchema(DataStudioConnectionSettings settings, string? schema)
    {
        if (!string.IsNullOrWhiteSpace(schema))
        {
            return schema.Trim();
        }

        return settings.Engine switch
        {
            DataStudioEngines.Postgres => "public",
            DataStudioEngines.MySql => string.IsNullOrWhiteSpace(settings.Database) ? null : settings.Database.Trim(),
            _ => "main",
        };
    }

    /// <summary>
    /// 在 PostgreSQL 或 MySQL 上开启引擎级只读回滚事务作用域以保护查询和 EXPLAIN 不产生写入副作用
    /// </summary>
    /// <typeparam name="T">返回结果类型</typeparam>
    /// <param name="connection">已打开连接</param>
    /// <param name="settings">连接配置</param>
    /// <param name="work">查询逻辑委托</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>查询结果</returns>
    internal static async Task<T> ExecuteReadOnlyScopedAsync<T>(
        DbConnection connection,
        DataStudioConnectionSettings settings,
        Func<DbConnection, DbTransaction?, CancellationToken, Task<T>> work,
        CancellationToken ct)
    {
        if (settings.Engine == DataStudioEngines.Postgres)
        {
            await using (var tx = await connection.BeginTransactionAsync(ct))
            {
                try
                {
                    await ExecuteControlSqlAsync(connection, tx, "SET TRANSACTION READ ONLY;", ct);
                    return await work(connection, tx, ct);
                }
                finally
                {
                    await SafeRollbackAsync(tx);
                }
            }
        }

        if (settings.Engine == DataStudioEngines.MySql)
        {
            await ExecuteControlSqlAsync(connection, null, "START TRANSACTION READ ONLY;", ct);
            try
            {
                return await work(connection, null, ct);
            }
            finally
            {
                try
                {
                    await ExecuteControlSqlAsync(connection, null, "ROLLBACK;", CancellationToken.None);
                }
                catch (Exception)
                {
                }
            }
        }

        return await work(connection, null, ct);
    }

    /// <summary>
    /// 为手动 SQL 或 EXPLAIN 按需切换 PostgreSQL search_path 或 MySQL 当前数据库上下文
    /// </summary>
    /// <param name="connection">数据库连接</param>
    /// <param name="transaction">可选当前事务</param>
    /// <param name="settings">连接配置</param>
    /// <param name="schema">可选目标模式名</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>切换完成任务</returns>
    private static async Task ApplyOptionalSchemaContextAsync(
        DbConnection connection,
        DbTransaction? transaction,
        DataStudioConnectionSettings settings,
        string? schema,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(schema))
        {
            return;
        }

        var clean = schema.Trim();
        DataStudioDriverHelpers.ValidateIdentifier(clean);
        if (settings.Engine == DataStudioEngines.Postgres)
        {
            var setCmd = transaction != null
                ? $"SET LOCAL search_path TO {DataStudioDriverHelpers.QuoteDoubleQuote(clean)}, public;"
                : $"SET search_path TO {DataStudioDriverHelpers.QuoteDoubleQuote(clean)}, public;";
            await ExecuteControlSqlAsync(connection, transaction, setCmd, ct);
        }
        else if (settings.Engine == DataStudioEngines.MySql)
        {
            await ExecuteControlSqlAsync(connection, transaction, $"USE {DataStudioDriverHelpers.QuoteBacktick(clean)};", ct);
        }
    }

    /// <summary>
    /// 执行一条轻量会话控制语句如 SET TRANSACTION READ ONLY 或 SAVEPOINT
    /// </summary>
    /// <param name="connection">已打开连接</param>
    /// <param name="transaction">可选当前事务</param>
    /// <param name="sql">控制语句文本</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>执行完成任务</returns>
    private static async Task ExecuteControlSqlAsync(
        DbConnection connection,
        DbTransaction? transaction,
        string sql,
        CancellationToken ct)
    {
        await using (var cmd = connection.CreateCommand())
        {
            cmd.Transaction = transaction;
            cmd.CommandText = sql;
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    /// <summary>
    /// 安全静默回滚事务以防清理阶段异常掩盖原始失败原因
    /// </summary>
    /// <param name="tx">事务句柄</param>
    /// <returns>回滚任务</returns>
    private static async Task SafeRollbackAsync(DbTransaction tx)
    {
        try
        {
            await tx.RollbackAsync(CancellationToken.None);
        }
        catch (Exception)
        {
        }
    }

    /// <summary>
    /// 安全写入一条 SQL 执行历史, 本地日志写入异常不阻断主查询结果返回
    /// </summary>
    /// <param name="owner">账号标识</param>
    /// <param name="connKey">连接标识</param>
    /// <param name="dbName">数据库名</param>
    /// <param name="schemaName">模式名</param>
    /// <param name="sql">SQL 文本</param>
    /// <param name="classification">语句分类</param>
    /// <param name="durationMs">耗时毫秒</param>
    /// <param name="affectedRows">影响行数</param>
    /// <param name="status">执行状态</param>
    private void RecordHistorySafe(
        long owner,
        string connKey,
        string dbName,
        string schemaName,
        string sql,
        string classification,
        long durationMs,
        long affectedRows,
        string status)
    {
        try
        {
            store.AppendQueryHistory(
                owner,
                new QueryHistoryEntry(
                    Id: Guid.NewGuid().ToString("N"),
                    ConnectionId: connKey,
                    DbName: dbName,
                    SchemaName: schemaName,
                    SqlText: sql,
                    Classification: classification,
                    DurationMs: Math.Max(1, durationMs),
                    AffectedRows: affectedRows,
                    Status: status,
                    ExecutedAt: DateTimeOffset.UtcNow));
        }
        catch (Exception)
        {
        }
    }

    /// <summary>
    /// 将各数据库驱动原生异常统一包装为携带清晰错误信息与只读识别码的 DataStudioException
    /// </summary>
    /// <param name="ex">原始驱动异常</param>
    /// <returns>业务异常实例</returns>
    internal static DataStudioException WrapDbException(Exception ex) =>
        ex switch
        {
            PostgresException pg when pg.SqlState == "25006" =>
                new DataStudioException(403, "db_connection_readonly", $"PostgreSQL 只读保护拒绝写入: {pg.MessageText}", pg),
            PostgresException pg =>
                new DataStudioException(400, "db_query_failed", pg.MessageText, pg),
            MySqlException my when my.Number == 1792 =>
                new DataStudioException(403, "db_connection_readonly", $"MySQL 只读保护拒绝写入: {my.Message}", my),
            MySqlException my =>
                new DataStudioException(400, "db_query_failed", my.Message, my),
            SqliteException sq when sq.SqliteErrorCode == 8 =>
                new DataStudioException(403, "db_connection_readonly", $"SQLite 只读连接拒绝写入: {sq.Message}", sq),
            SqliteException sq =>
                new DataStudioException(400, "db_query_failed", sq.Message, sq),
            _ => new DataStudioException(400, "db_query_failed", ex.Message, ex),
        };

    /// <summary>
    /// 按引擎大小写语义构造列名到数据库声明类型的映射字典, 防止 PostgreSQL 大小写同名异列冲突
    /// </summary>
    /// <param name="engine">数据库引擎标识</param>
    /// <param name="columns">富列元数据数组</param>
    /// <returns>列类型字典</returns>
    internal static Dictionary<string, string> BuildColumnTypeMap(string engine, TableColumnRichMeta[] columns)
    {
        var comparer = engine == DataStudioEngines.Postgres
            ? StringComparer.Ordinal
            : StringComparer.OrdinalIgnoreCase;
        var map = new Dictionary<string, string>(columns.Length, comparer);
        foreach (var col in columns)
        {
            map[col.Name] = col.DataType;
        }

        return map;
    }

    /// <summary>
    /// 按引擎大小写语义构造列名到富列元数据的安全映射字典, 避免 ToDictionary 在大小写异列时抛出重复键异常
    /// </summary>
    /// <param name="engine">数据库引擎标识</param>
    /// <param name="columns">富列元数据数组</param>
    /// <returns>列元数据字典</returns>
    internal static Dictionary<string, TableColumnRichMeta> BuildColumnMetaMap(string engine, TableColumnRichMeta[] columns)
    {
        var comparer = engine == DataStudioEngines.Postgres
            ? StringComparer.Ordinal
            : StringComparer.OrdinalIgnoreCase;
        var map = new Dictionary<string, TableColumnRichMeta>(columns.Length, comparer);
        foreach (var col in columns)
        {
            map[col.Name] = col;
        }

        return map;
    }

    /// <summary>
    /// 优先按精确大小写匹配列元数据, 未命中且仅存在唯一不区分大小写候选列时安全回退至真实列名元数据
    /// </summary>
    /// <param name="colMap">预构建列元数据字典</param>
    /// <param name="columns">完整列元数据数组</param>
    /// <param name="columnName">请求传入列名</param>
    /// <returns>匹配的列元数据或空值</returns>
    internal static TableColumnRichMeta? ResolveColumnMeta(
        IReadOnlyDictionary<string, TableColumnRichMeta> colMap,
        TableColumnRichMeta[] columns,
        string? columnName)
    {
        if (string.IsNullOrWhiteSpace(columnName))
        {
            return null;
        }

        var trimmed = columnName.Trim();
        if (colMap.TryGetValue(trimmed, out var exact))
        {
            return exact;
        }

        TableColumnRichMeta? fallback = null;
        foreach (var col in columns)
        {
            if (string.Equals(col.Name, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                if (fallback is not null)
                {
                    return null;
                }

                fallback = col;
            }
        }

        return fallback;
    }

    /// <summary>
    /// 判断列声明类型是否属于支持极值均值总和聚合的数值类型
    /// </summary>
    /// <param name="dataType">列声明类型</param>
    /// <returns>为数值类型时返回 true</returns>
    private static bool IsNumericSqlType(string? dataType)
    {
        if (string.IsNullOrWhiteSpace(dataType))
        {
            return false;
        }

        var lower = dataType.Trim().ToLowerInvariant();
        return lower.Contains("int", StringComparison.Ordinal) ||
               lower.Contains("serial", StringComparison.Ordinal) ||
               lower.Contains("numeric", StringComparison.Ordinal) ||
               lower.Contains("decimal", StringComparison.Ordinal) ||
               lower.Contains("float", StringComparison.Ordinal) ||
               lower.Contains("double", StringComparison.Ordinal) ||
               lower.Contains("real", StringComparison.Ordinal) ||
               lower is "number" or "money";
    }

    /// <summary>
    /// 判断列类型是否为不支持直接 MIN/MAX/GROUP BY 比较的二进制或无默认排序算子类型如 bytea 或 json
    /// </summary>
    /// <param name="dataType">列声明类型</param>
    /// <returns>需要先转文本再分组比较时返回 true</returns>
    private static bool IsBinaryOrUnorderableType(string? dataType)
    {
        if (string.IsNullOrWhiteSpace(dataType))
        {
            return false;
        }

        var lower = dataType.Trim().ToLowerInvariant();
        return lower.Contains("bytea", StringComparison.Ordinal) ||
               lower.Contains("blob", StringComparison.Ordinal) ||
               lower.Contains("binary", StringComparison.Ordinal) ||
               lower == "json" ||
               lower == "xml";
    }

    /// <summary>
    /// 在字典中按不区分大小写方式查找目标键对应的 JsonElement
    /// </summary>
    /// <param name="dict">源键值字典</param>
    /// <param name="key">目标列名</param>
    /// <param name="value">命中的 JsonElement</param>
    /// <returns>找到时返回 true</returns>
    private static bool TryGetCaseInsensitive(
        Dictionary<string, JsonElement> dict,
        string key,
        out JsonElement value)
    {
        if (dict.TryGetValue(key, out value))
        {
            return true;
        }

        foreach (var pair in dict)
        {
            if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                value = pair.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    /// <summary>
    /// 将参数对象格式化为仅供前端 SQL 预览审阅使用的可读字面量文本
    /// </summary>
    /// <param name="value">参数对象</param>
    /// <returns>SQL 字面量预览串</returns>
    internal static string FormatPreviewLiteral(object? value) =>
        value switch
        {
            null or DBNull => "NULL",
            bool b => b ? "TRUE" : "FALSE",
            int or long or short or byte or sbyte or ushort or uint or ulong =>
                Convert.ToString(value, CultureInfo.InvariantCulture) ?? "0",
            float f when float.IsFinite(f) => f.ToString(CultureInfo.InvariantCulture),
            double d when double.IsFinite(d) => d.ToString(CultureInfo.InvariantCulture),
            decimal dec => dec.ToString(CultureInfo.InvariantCulture),
            byte[] bytes => $"X'{Convert.ToHexString(bytes.Length > 32 ? bytes[..32] : bytes)}'",
            DateTime dt => $"'{dt.ToString("O", CultureInfo.InvariantCulture)}'",
            DateTimeOffset dto => $"'{dto.ToString("O", CultureInfo.InvariantCulture)}'",
            _ => $"'{(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty).Replace("'", "''", StringComparison.Ordinal)}'",
        };

    /// <summary>
    /// 安全读取 JSON 对象中的字符串属性
    /// </summary>
    /// <param name="obj">JSON 对象</param>
    /// <param name="propName">属性名称</param>
    /// <returns>非空字符串或 null</returns>
    private static string? ReadJsonString(JsonElement obj, string propName) =>
        obj.TryGetProperty(propName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    /// <summary>
    /// 安全读取 JSON 对象中的双精度数值或数值字符串属性
    /// </summary>
    /// <param name="obj">JSON 对象</param>
    /// <param name="propName">属性名称</param>
    /// <returns>双精度浮点数或 null</returns>
    private static double? ReadJsonDouble(JsonElement obj, string propName)
    {
        if (!obj.TryGetProperty(propName, out var prop))
        {
            return null;
        }
        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out var d))
        {
            return d;
        }
        if (prop.ValueKind == JsonValueKind.String &&
            double.TryParse(prop.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        return null;
    }

    /// <summary>
    /// 安全读取 JSON 对象中的 64 位整数或数值字符串属性
    /// </summary>
    /// <param name="obj">JSON 对象</param>
    /// <param name="propName">属性名称</param>
    /// <returns>整数值或 null</returns>
    private static long? ReadJsonLong(JsonElement obj, string propName)
    {
        if (!obj.TryGetProperty(propName, out var prop))
        {
            return null;
        }
        if (prop.ValueKind == JsonValueKind.Number)
        {
            if (prop.TryGetInt64(out var l))
            {
                return l;
            }
            if (prop.TryGetDouble(out var d))
            {
                return (long)Math.Round(d);
            }
        }
        if (prop.ValueKind == JsonValueKind.String &&
            long.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        return null;
    }
}
