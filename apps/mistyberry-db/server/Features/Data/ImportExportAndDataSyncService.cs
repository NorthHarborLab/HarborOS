using System.Buffers;
using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using System.Text.Json;
using MistyBerry.AppSdk;
using MistyBerry.DataStudio.Drivers;
using Microsoft.Data.Sqlite;
using MySqlConnector;
using Npgsql;

namespace MistyBerry.DataStudio;

/// <summary>
/// 提供多格式流式数据导出(含零反射 OpenXML XLSX 与 SQL 转储), 四模式数据导入向导, 大型 SQL 脚本流式执行与主键游标数据同步服务
/// </summary>
/// <param name="studio">连接档案与写操作门控协调器</param>
/// <param name="sdk">系统内核文件授权与审计客户端</param>
internal sealed class ImportExportAndDataSyncService(
    Studio studio,
    IMistyBerryKernelSdkClient sdk)
{
    /// <summary>
    /// 导入与脚本流式执行收集的最大错误诊断条数
    /// </summary>
    private const int MaxCollectedErrors = 50;

    /// <summary>
    /// 数据同步部署预览最多展示的 SQL 语句条数
    /// </summary>
    private const int MaxDeployPreviewStatements = 200;

    /// <summary>
    /// 表示单张工作表在内存中的流式缓冲数据以用于构建多表 XLSX 工作簿
    /// </summary>
    /// <param name="SheetName">清洗后的工作表名</param>
    /// <param name="Headers">列标题数组</param>
    /// <param name="Rows">原始标量单元格行列表</param>
    private sealed record XlsxSheetBuffer(
        string SheetName,
        string[] Headers,
        List<object?[]> Rows);

    /// <summary>
    /// 表示数据同步中单条待应用到目标表的增量变更记录
    /// </summary>
    /// <param name="DiffKind">变更类型 insert, update 或 delete</param>
    /// <param name="RowValues">与共有列同序的值数组</param>
    /// <param name="ChangedIndices">update 时发生变化的非主键列下标集合</param>
    private sealed record SyncRowAction(
        string DiffKind,
        object?[] RowValues,
        int[] ChangedIndices);

    /// <summary>
    /// 执行单表筛选结果, 多表批量或自定义只读 SQL 的多格式流式导出
    /// </summary>
    /// <param name="owner">桌面账号标识</param>
    /// <param name="input">流式导出请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>文本或 Base64 编码的导出文件内容与行数统计</returns>
    internal async Task<DataExportResult> ExportAsync(
        long owner,
        DataExportInput input,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var format = NormalizeExportFormat(input.Format);
        var maxRows = input.MaxRows is null or <= 0
            ? DataStudioLimits.MaxExportRows
            : Math.Min(input.MaxRows.Value, DataStudioLimits.MaxExportRows);

        var (timeoutSeconds, timeoutCts) = DataStudioDriverHelpers.CreateTimeoutScope(input.TimeoutSeconds, ct);
        using (timeoutCts)
        {
            var settings = await studio.ResolveAsync(owner, input.ConnectionId, input.SqliteFilePath, input.Database, timeoutCts.Token);
            var targetTables = ResolveExportTargetTables(input);
            var hasCustomSql = !string.IsNullOrWhiteSpace(input.CustomSql);

            if (!hasCustomSql && targetTables.Count == 0)
            {
                throw new DataStudioException(400, "db_export_source_required", "导出数据必须指定目标表列表或自定义 SELECT 语句");
            }
            if (hasCustomSql)
            {
                var cls = SqlStatementClassifier.Classify(input.CustomSql);
                if (cls != SqlStatementClassifier.Read)
                {
                    throw new DataStudioException(403, "db_export_readonly_sql", "自定义 SQL 导出仅允许执行只读查询语句");
                }
            }

            await using (var managed = await RelationalConnectionPool.OpenRelationalConnectionAsync(
                             settings,
                             timeoutSeconds,
                             forceReadOnly: true,
                             timeoutCts.Token))
            {
                return await AdvancedBrowseAndCrudService.ExecuteReadOnlyScopedAsync(
                    managed.Connection,
                    settings,
                    async (conn, tx, token) =>
                    {
                        var baseFileName = hasCustomSql
                            ? "query_export"
                            : targetTables.Count == 1
                                ? SanitizeFileName(targetTables[0])
                                : SanitizeFileName(settings.Database ?? "database") + "_export";

                        if (format == "sql")
                        {
                            var (sqlText, dumpedRows) = await BuildSqlDumpAsync(
                                conn,
                                tx,
                                settings,
                                input,
                                targetTables,
                                maxRows,
                                timeoutSeconds,
                                token);
                            var sqlBytes = Encoding.UTF8.GetByteCount(sqlText);
                            sw.Stop();
                            return new DataExportResult(
                                FileName: $"{baseFileName}.sql",
                                Format: "sql",
                                MimeType: "application/sql; charset=utf-8",
                                IsBase64: false,
                                Content: sqlText,
                                RowCount: dumpedRows,
                                ByteLength: sqlBytes,
                                DurationMs: Math.Max(1, sw.ElapsedMilliseconds));
                        }

                        if (format == "xlsx")
                        {
                            var (xlsxBytes, totalRows) = await BuildXlsxArchiveAsync(
                                conn,
                                tx,
                                settings,
                                input,
                                targetTables,
                                maxRows,
                                timeoutSeconds,
                                token);
                            sw.Stop();
                            return new DataExportResult(
                                FileName: $"{baseFileName}.xlsx",
                                Format: "xlsx",
                                MimeType: "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                                IsBase64: true,
                                Content: Convert.ToBase64String(xlsxBytes),
                                RowCount: totalRows,
                                ByteLength: xlsxBytes.LongLength,
                                DurationMs: Math.Max(1, sw.ElapsedMilliseconds));
                        }

                        var primaryTable = hasCustomSql ? null : targetTables[0];
                        var (textContent, exportedRows, ext, mime) = await BuildTextFormattedExportAsync(
                            conn,
                            tx,
                            settings,
                            input,
                            primaryTable,
                            format,
                            maxRows,
                            timeoutSeconds,
                            token);
                        var byteLen = Encoding.UTF8.GetByteCount(textContent);
                        sw.Stop();
                        return new DataExportResult(
                            FileName: $"{baseFileName}.{ext}",
                            Format: format,
                            MimeType: mime,
                            IsBase64: false,
                            Content: textContent,
                            RowCount: exportedRows,
                            ByteLength: byteLen,
                            DurationMs: Math.Max(1, sw.ElapsedMilliseconds));
                    },
                    timeoutCts.Token);
            }
        }
    }

    /// <summary>
    /// 预览授权文件或原始文本的前 50 行样本数据并自动推导源格式, 字段类型与建议目标列名
    /// </summary>
    /// <param name="input">导入预览请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>格式检测与列推导预览结果</returns>
    internal async Task<DataImportPreviewResult> PreviewImportAsync(
        DataImportPreviewInput input,
        CancellationToken ct)
    {
        var (reader, fileName, detectedFormat) = await OpenImportReaderAsync(
            input.GrantToken,
            input.RawContent,
            input.Format,
            ct);
        using (reader)
        {
            var (headers, rows) = await ReadParsedRowsAsync(
                reader,
                detectedFormat,
                input.HasHeader,
                input.Delimiter,
                DataStudioLimits.MaxImportPreviewRows,
                ct);

            var inferences = InferImportColumns(headers, rows);
            return new DataImportPreviewResult(
                DetectedFormat: detectedFormat,
                FileName: fileName,
                Columns: inferences,
                SampleRows: rows.ToArray(),
                TotalPreviewRows: rows.Count);
        }
    }

    /// <summary>
    /// 按列映射规则将 CSV, TSV, JSON 或 NDJSON 数据导入目标表, 支持自动建表与 insert/update/upsert/replace 四种模式
    /// </summary>
    /// <param name="owner">桌面账号标识</param>
    /// <param name="input">导入执行请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>导入执行统计与行级错误列表</returns>
    internal async Task<DataImportExecuteResult> ExecuteImportAsync(
        long owner,
        DataImportExecuteInput input,
        CancellationToken ct)
    {
        DataStudioDriverHelpers.ValidateIdentifier(input.TargetTable);
        var mode = NormalizeImportMode(input.Mode);
        var sw = Stopwatch.StartNew();
        var (timeoutSeconds, timeoutCts) = DataStudioDriverHelpers.CreateTimeoutScope(input.TimeoutSeconds, ct);
        using (timeoutCts)
        {
            var settings = await studio.ResolveAsync(owner, input.ConnectionId, input.SqliteFilePath, input.Database, timeoutCts.Token);
            await studio.AuthorizeWriteAsync(owner, input.ConnectionId, settings, input.ConfirmWrite, $"io.import.{mode}.authorize", timeoutCts.Token);

            var (reader, _, detectedFormat) = await OpenImportReaderAsync(
                input.GrantToken,
                input.RawContent,
                input.Format,
                timeoutCts.Token);

            List<string?[]> allRows;
            string[] sourceHeaders;
            using (reader)
            {
                (sourceHeaders, allRows) = await ReadParsedRowsAsync(
                    reader,
                    detectedFormat,
                    input.HasHeader,
                    input.Delimiter,
                    DataStudioLimits.MaxExportRows,
                    timeoutCts.Token);
            }

            if (sourceHeaders.Length == 0)
            {
                throw new DataStudioException(400, "db_import_empty", "导入源未包含可解析的列结构或记录");
            }

            var activeMappings = ResolveEffectiveMappings(sourceHeaders, allRows, input.Mappings);
            if (activeMappings.Count == 0)
            {
                throw new DataStudioException(400, "db_import_no_columns", "请至少保留一列有效的导入字段映射");
            }

            await using (var managed = await RelationalConnectionPool.OpenRelationalConnectionAsync(
                             settings,
                             timeoutSeconds,
                             forceReadOnly: false,
                             timeoutCts.Token))
            {
                var conn = managed.Connection;
                var tableCreated = false;
                var (existingCols, _, _) = await AdvancedBrowseAndCrudService.InspectTableMetadataAsync(
                    conn,
                    null,
                    settings,
                    input.Schema,
                    input.TargetTable,
                    timeoutCts.Token);

                if (existingCols.Length == 0)
                {
                    if (!input.AutoCreateTable)
                    {
                        throw new DataStudioException(404, "db_table_not_found", $"目标表 {input.TargetTable} 不存在, 请开启自动建表或先创建表");
                    }

                    await CreateTargetTableForImportAsync(conn, settings, input.Schema, input.TargetTable, activeMappings, timeoutSeconds, timeoutCts.Token);
                    tableCreated = true;
                    (existingCols, _, _) = await AdvancedBrowseAndCrudService.InspectTableMetadataAsync(
                        conn,
                        null,
                        settings,
                        input.Schema,
                        input.TargetTable,
                        timeoutCts.Token);
                }

                var colMetaMap = AdvancedBrowseAndCrudService.BuildColumnMetaMap(settings.Engine, existingCols);
                var keyTargets = ResolveImportKeyColumns(settings.Engine, activeMappings, existingCols, mode);
                var qualifiedTable = AdvancedBrowseAndCrudService.FormatQualifiedTable(settings, input.Schema, input.TargetTable);
                var quote = AdvancedBrowseAndCrudService.GetIdentifierQuoter(settings.Engine);

                var rowSql = BuildImportRowSql(settings.Engine, qualifiedTable, quote, activeMappings, keyTargets, mode);
                long processed = 0;
                long succeeded = 0;
                long failed = 0;
                var errors = new List<string>();

                if (input.SingleTransaction)
                {
                    await using (var tx = await conn.BeginTransactionAsync(timeoutCts.Token))
                    {
                        try
                        {
                            if (mode == "replace")
                            {
                                await using (var clearCmd = conn.CreateCommand())
                                {
                                    clearCmd.Transaction = tx;
                                    clearCmd.CommandTimeout = timeoutSeconds;
                                    clearCmd.CommandText = $"DELETE FROM {qualifiedTable};";
                                    await clearCmd.ExecuteNonQueryAsync(timeoutCts.Token);
                                }
                            }

                            for (var rowIdx = 0; rowIdx < allRows.Count; rowIdx++)
                            {
                                processed++;
                                var spName = $"_imp_sp_{rowIdx}";
                                if (input.ContinueOnError)
                                {
                                    await ExecuteSimpleNonQueryAsync(conn, tx, $"SAVEPOINT {spName};", timeoutCts.Token);
                                }

                                try
                                {
                                    await ExecuteSingleImportRowAsync(
                                        conn,
                                        tx,
                                        settings.Engine,
                                        rowSql,
                                        activeMappings,
                                        colMetaMap,
                                        allRows[rowIdx],
                                        timeoutSeconds,
                                        timeoutCts.Token);
                                    succeeded++;
                                    if (input.ContinueOnError)
                                    {
                                        await ExecuteSimpleNonQueryAsync(conn, tx, $"RELEASE SAVEPOINT {spName};", timeoutCts.Token);
                                    }
                                }
                                catch (Exception ex) when (ex is PostgresException or MySqlException or SqliteException or FormatException)
                                {
                                    failed++;
                                    if (errors.Count < MaxCollectedErrors)
                                    {
                                        errors.Add($"第 {rowIdx + 1} 行失败: {ex.Message}");
                                    }

                                    if (!input.ContinueOnError)
                                    {
                                        await SafeRollbackAsync(tx);
                                        throw AdvancedBrowseAndCrudService.WrapDbException(ex);
                                    }

                                    await ExecuteSimpleNonQueryAsync(conn, tx, $"ROLLBACK TO SAVEPOINT {spName};", CancellationToken.None);
                                    await ExecuteSimpleNonQueryAsync(conn, tx, $"RELEASE SAVEPOINT {spName};", CancellationToken.None);
                                }
                            }

                            await tx.CommitAsync(timeoutCts.Token);
                        }
                        catch
                        {
                            await SafeRollbackAsync(tx);
                            throw;
                        }
                    }
                }
                else
                {
                    if (mode == "replace")
                    {
                        await using (var clearCmd = conn.CreateCommand())
                        {
                            clearCmd.CommandTimeout = timeoutSeconds;
                            clearCmd.CommandText = $"DELETE FROM {qualifiedTable};";
                            await clearCmd.ExecuteNonQueryAsync(timeoutCts.Token);
                        }
                    }

                    for (var batchStart = 0; batchStart < allRows.Count; batchStart += DataStudioLimits.ImportBatchSize)
                    {
                        var batchEnd = Math.Min(allRows.Count, batchStart + DataStudioLimits.ImportBatchSize);
                        await using (var tx = await conn.BeginTransactionAsync(timeoutCts.Token))
                        {
                            try
                            {
                                for (var rowIdx = batchStart; rowIdx < batchEnd; rowIdx++)
                                {
                                    processed++;
                                    var spName = $"_imp_bsp_{rowIdx}";
                                    if (input.ContinueOnError)
                                    {
                                        await ExecuteSimpleNonQueryAsync(conn, tx, $"SAVEPOINT {spName};", timeoutCts.Token);
                                    }

                                    try
                                    {
                                        await ExecuteSingleImportRowAsync(
                                            conn,
                                            tx,
                                            settings.Engine,
                                            rowSql,
                                            activeMappings,
                                            colMetaMap,
                                            allRows[rowIdx],
                                            timeoutSeconds,
                                            timeoutCts.Token);
                                        succeeded++;
                                        if (input.ContinueOnError)
                                        {
                                            await ExecuteSimpleNonQueryAsync(conn, tx, $"RELEASE SAVEPOINT {spName};", timeoutCts.Token);
                                        }
                                    }
                                    catch (Exception ex) when (ex is PostgresException or MySqlException or SqliteException or FormatException)
                                    {
                                        failed++;
                                        if (errors.Count < MaxCollectedErrors)
                                        {
                                            errors.Add($"第 {rowIdx + 1} 行失败: {ex.Message}");
                                        }

                                        if (!input.ContinueOnError)
                                        {
                                            await SafeRollbackAsync(tx);
                                            throw AdvancedBrowseAndCrudService.WrapDbException(ex);
                                        }

                                        await ExecuteSimpleNonQueryAsync(conn, tx, $"ROLLBACK TO SAVEPOINT {spName};", CancellationToken.None);
                                        await ExecuteSimpleNonQueryAsync(conn, tx, $"RELEASE SAVEPOINT {spName};", CancellationToken.None);
                                    }
                                }

                                await tx.CommitAsync(timeoutCts.Token);
                            }
                            catch
                            {
                                await SafeRollbackAsync(tx);
                                throw;
                            }
                        }
                    }
                }

                sw.Stop();
                return new DataImportExecuteResult(
                    TargetTable: input.TargetTable.Trim(),
                    Mode: mode,
                    TableCreated: tableCreated,
                    ProcessedRows: processed,
                    SucceededRows: succeeded,
                    FailedRows: failed,
                    Errors: errors.ToArray(),
                    DurationMs: Math.Max(1, sw.ElapsedMilliseconds));
            }
        }
    }

    /// <summary>
    /// 流式分句执行超过 1 MiB 的大型授权 .sql 脚本文件, 避免一次性将大文件读入托管堆
    /// </summary>
    /// <param name="owner">桌面账号标识</param>
    /// <param name="input">SQL 脚本文件执行请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>逐语句执行汇总统计报告</returns>
    internal async Task<SqlFileExecuteResult> ExecuteSqlFileAsync(
        long owner,
        SqlFileExecuteInput input,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var (timeoutSeconds, timeoutCts) = DataStudioDriverHelpers.CreateTimeoutScope(input.TimeoutSeconds, ct);
        using (timeoutCts)
        {
            var settings = await studio.ResolveAsync(owner, input.ConnectionId, input.SqliteFilePath, input.Database, timeoutCts.Token);
            await studio.AuthorizeWriteAsync(owner, input.ConnectionId, settings, input.ConfirmWrite, "io.sql_file.authorize", timeoutCts.Token);

            TextReader sqlReader;
            string fileName;
            long fileSizeBytes;

            if (!string.IsNullOrWhiteSpace(input.GrantToken))
            {
                var file = await ResolveAuthorizedFileAsync(input.GrantToken, timeoutCts.Token);
                if (!file.Extension.Equals(".sql", StringComparison.OrdinalIgnoreCase))
                {
                    throw new DataStudioException(400, "script_invalid", "流式执行仅支持 .sql 扩展名脚本文件");
                }
                if (file.Length > DataStudioLimits.MaxSqlFileBytes)
                {
                    throw new DataStudioException(413, "script_too_large", "SQL 文件体积超出 64 MiB 安全上限");
                }

                fileName = file.Name;
                fileSizeBytes = file.Length;
                sqlReader = new StreamReader(
                    new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 65536, useAsync: true),
                    Encoding.UTF8,
                    detectEncodingFromByteOrderMarks: true);
            }
            else if (!string.IsNullOrWhiteSpace(input.RawSql))
            {
                fileName = "inline.sql";
                fileSizeBytes = Encoding.UTF8.GetByteCount(input.RawSql);
                sqlReader = new StringReader(input.RawSql);
            }
            else
            {
                throw new DataStudioException(400, "grant_required", "请选择要执行的 .sql 脚本文件");
            }

            using (sqlReader)
            {
                await using (var managed = await RelationalConnectionPool.OpenRelationalConnectionAsync(
                                 settings,
                                 timeoutSeconds,
                                 forceReadOnly: false,
                                 timeoutCts.Token))
                {
                    var conn = managed.Connection;
                    DbTransaction? tx = input.SingleTransaction
                        ? await conn.BeginTransactionAsync(timeoutCts.Token)
                        : null;

                    var totalStatements = 0;
                    var succeeded = 0;
                    var failed = 0;
                    long totalAffected = 0;
                    var errors = new List<string>();

                    try
                    {
                        if (!string.IsNullOrWhiteSpace(input.Schema))
                        {
                            var cleanSchema = input.Schema.Trim();
                            DataStudioDriverHelpers.ValidateIdentifier(cleanSchema);
                            if (settings.Engine == DataStudioEngines.Postgres)
                            {
                                await ExecuteSimpleNonQueryAsync(
                                    conn,
                                    tx,
                                    $"SET search_path TO {DataStudioDriverHelpers.QuoteDoubleQuote(cleanSchema)}, public;",
                                    timeoutCts.Token);
                            }
                            else if (settings.Engine == DataStudioEngines.MySql)
                            {
                                await ExecuteSimpleNonQueryAsync(
                                    conn,
                                    tx,
                                    $"USE {DataStudioDriverHelpers.QuoteBacktick(cleanSchema)};",
                                    timeoutCts.Token);
                            }
                        }

                        await foreach (var statement in StreamSqlStatementsAsync(sqlReader, settings.Engine, timeoutCts.Token))
                        {
                            if (statement.Contains("/*!", StringComparison.Ordinal) ||
                                statement.Contains("/*M!", StringComparison.OrdinalIgnoreCase))
                            {
                                throw new DataStudioException(400, "db_executable_comment", "SQL 脚本包含不受支持的可执行注释");
                            }

                            totalStatements++;
                            var spName = $"_sqlf_sp_{totalStatements}";
                            if (tx != null && input.ContinueOnError)
                            {
                                await ExecuteSimpleNonQueryAsync(conn, tx, $"SAVEPOINT {spName};", timeoutCts.Token);
                            }

                            try
                            {
                                await using (var cmd = conn.CreateCommand())
                                {
                                    cmd.Transaction = tx;
                                    cmd.CommandTimeout = timeoutSeconds;
                                    cmd.CommandText = statement;
                                    var affected = await cmd.ExecuteNonQueryAsync(timeoutCts.Token);
                                    if (affected > 0)
                                    {
                                        totalAffected += affected;
                                    }
                                }

                                succeeded++;
                                if (tx != null && input.ContinueOnError)
                                {
                                    await ExecuteSimpleNonQueryAsync(conn, tx, $"RELEASE SAVEPOINT {spName};", timeoutCts.Token);
                                }
                            }
                            catch (Exception ex) when (ex is PostgresException or MySqlException or SqliteException)
                            {
                                failed++;
                                if (errors.Count < MaxCollectedErrors)
                                {
                                    errors.Add($"语句 #{totalStatements} 失败: {ex.Message}");
                                }

                                if (!input.ContinueOnError)
                                {
                                    if (tx != null)
                                    {
                                        await SafeRollbackAsync(tx);
                                    }

                                    throw AdvancedBrowseAndCrudService.WrapDbException(ex);
                                }

                                if (tx != null)
                                {
                                    await ExecuteSimpleNonQueryAsync(conn, tx, $"ROLLBACK TO SAVEPOINT {spName};", CancellationToken.None);
                                    await ExecuteSimpleNonQueryAsync(conn, tx, $"RELEASE SAVEPOINT {spName};", CancellationToken.None);
                                }
                            }
                        }

                        if (tx != null)
                        {
                            await tx.CommitAsync(timeoutCts.Token);
                        }
                    }
                    finally
                    {
                        if (tx != null)
                        {
                            await tx.DisposeAsync();
                        }
                    }

                    sw.Stop();
                    return new SqlFileExecuteResult(
                        FileName: fileName,
                        FileSizeBytes: fileSizeBytes,
                        TotalStatements: totalStatements,
                        SucceededStatements: succeeded,
                        FailedStatements: failed,
                        TotalAffectedRows: totalAffected,
                        Errors: errors.ToArray(),
                        DurationMs: Math.Max(1, sw.ElapsedMilliseconds));
                }
            }
        }
    }

    /// <summary>
    /// 按主键二进制排序游标对同引擎源表与目标表执行流式归并比对, 输出增删改一致行数与单元格级差异样本
    /// </summary>
    /// <param name="owner">桌面账号标识</param>
    /// <param name="input">数据同步比对请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>逐表差异统计与样本报告</returns>
    internal async Task<DataSyncCompareResult> CompareDataSyncAsync(
        long owner,
        DataSyncCompareInput input,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var (timeoutSeconds, timeoutCts) = DataStudioDriverHelpers.CreateTimeoutScope(input.TimeoutSeconds, ct);
        using (timeoutCts)
        {
            var srcSettings = await studio.ResolveAsync(owner, input.SourceConnectionId, input.SourceSqliteFilePath, input.SourceDatabase, timeoutCts.Token);
            var tgtSettings = await studio.ResolveAsync(owner, input.TargetConnectionId, input.TargetSqliteFilePath, input.TargetDatabase, timeoutCts.Token);

            if (!string.Equals(srcSettings.Engine, tgtSettings.Engine, StringComparison.Ordinal))
            {
                throw new DataStudioException(400, "db_sync_engine_mismatch", "数据同步要求源连接与目标连接属于同一数据库引擎");
            }

            var maxSamples = input.MaxSamplesPerTable <= 0
                ? 50
                : Math.Min(input.MaxSamplesPerTable, DataStudioLimits.MaxSyncDiffSamples);
            var tablePairs = await ResolveSyncTablePairsAsync(
                srcSettings,
                input.SourceSchema,
                input.SourceTable,
                tgtSettings,
                input.TargetSchema,
                input.TargetTable,
                input.Tables,
                timeoutCts.Token);

            await using (var srcManaged = await RelationalConnectionPool.OpenRelationalConnectionAsync(srcSettings, timeoutSeconds, forceReadOnly: true, timeoutCts.Token))
            {
                await using (var tgtManaged = await RelationalConnectionPool.OpenRelationalConnectionAsync(tgtSettings, timeoutSeconds, forceReadOnly: true, timeoutCts.Token))
                {
                    var summaries = new List<DataSyncTableSummary>(tablePairs.Count);
                    long totalSame = 0;
                    long totalIns = 0;
                    long totalUpd = 0;
                    long totalDel = 0;

                    foreach (var (srcTable, tgtTable) in tablePairs)
                    {
                        var (summary, _) = await CompareSingleTablePairAsync(
                            srcManaged.Connection,
                            srcSettings,
                            input.SourceSchema,
                            srcTable,
                            tgtManaged.Connection,
                            tgtSettings,
                            input.TargetSchema,
                            tgtTable,
                            maxSamples,
                            collectDeployActions: false,
                            timeoutSeconds,
                            timeoutCts.Token);

                        summaries.Add(summary);
                        totalSame += summary.SameCount;
                        totalIns += summary.InsertCount;
                        totalUpd += summary.UpdateCount;
                        totalDel += summary.DeleteCount;
                    }

                    sw.Stop();
                    return new DataSyncCompareResult(
                        Engine: srcSettings.Engine,
                        Tables: summaries.ToArray(),
                        TotalSameCount: totalSame,
                        TotalInsertCount: totalIns,
                        TotalUpdateCount: totalUpd,
                        TotalDeleteCount: totalDel,
                        DurationMs: Math.Max(1, sw.ElapsedMilliseconds));
                }
            }
        }
    }

    /// <summary>
    /// 按用户勾选的插入, 更新与删除操作对目标表执行增量事务化数据同步部署或 SQL 脚本预览
    /// </summary>
    /// <param name="owner">桌面账号标识</param>
    /// <param name="input">数据同步部署请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>预览 SQL 列表或目标库受影响行数</returns>
    internal async Task<DataSyncDeployResult> DeployDataSyncAsync(
        long owner,
        DataSyncDeployInput input,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var (timeoutSeconds, timeoutCts) = DataStudioDriverHelpers.CreateTimeoutScope(input.TimeoutSeconds, ct);
        using (timeoutCts)
        {
            var srcSettings = await studio.ResolveAsync(owner, input.SourceConnectionId, input.SourceSqliteFilePath, input.SourceDatabase, timeoutCts.Token);
            var tgtSettings = await studio.ResolveAsync(owner, input.TargetConnectionId, input.TargetSqliteFilePath, input.TargetDatabase, timeoutCts.Token);

            if (!string.Equals(srcSettings.Engine, tgtSettings.Engine, StringComparison.Ordinal))
            {
                throw new DataStudioException(400, "db_sync_engine_mismatch", "数据同步部署要求源与目标为同一数据库引擎");
            }

            if (!input.PreviewOnly)
            {
                await studio.AuthorizeWriteAsync(owner, input.TargetConnectionId, tgtSettings, input.ConfirmWrite, "data_sync.deploy.authorize", timeoutCts.Token);
            }

            var tablePairs = await ResolveSyncTablePairsAsync(
                srcSettings,
                input.SourceSchema,
                input.SourceTable,
                tgtSettings,
                input.TargetSchema,
                input.TargetTable,
                input.Tables,
                timeoutCts.Token);

            var rawPlan = new List<(string TargetTable, string[] CommonCols, int PkCount, List<SyncRowAction> Actions, string[] ParentTables)>();
            await using (var srcManaged = await RelationalConnectionPool.OpenRelationalConnectionAsync(srcSettings, timeoutSeconds, forceReadOnly: true, timeoutCts.Token))
            {
                await using (var tgtReadManaged = await RelationalConnectionPool.OpenRelationalConnectionAsync(tgtSettings, timeoutSeconds, forceReadOnly: true, timeoutCts.Token))
                {
                    foreach (var (srcTable, tgtTable) in tablePairs)
                    {
                        var (summary, actions) = await CompareSingleTablePairAsync(
                            srcManaged.Connection,
                            srcSettings,
                            input.SourceSchema,
                            srcTable,
                            tgtReadManaged.Connection,
                            tgtSettings,
                            input.TargetSchema,
                            tgtTable,
                            maxSamples: 0,
                            collectDeployActions: true,
                            timeoutSeconds,
                            timeoutCts.Token);

                        if (summary.SkippedReason == null && actions.Count > 0)
                        {
                            var (tgtCols, _, _) = await AdvancedBrowseAndCrudService.InspectTableMetadataAsync(
                                tgtReadManaged.Connection,
                                null,
                                tgtSettings,
                                input.TargetSchema,
                                tgtTable,
                                timeoutCts.Token);
                            var sameTableComparer = tgtSettings.Engine == DataStudioEngines.Postgres
                                ? StringComparison.Ordinal
                                : StringComparison.OrdinalIgnoreCase;
                            var parentDistinctComparer = tgtSettings.Engine == DataStudioEngines.Postgres
                                ? StringComparer.Ordinal
                                : StringComparer.OrdinalIgnoreCase;
                            var parents = tgtCols
                                .Where(c => c.IsForeignKey &&
                                            !string.IsNullOrWhiteSpace(c.FkTargetTable) &&
                                            !string.Equals(c.FkTargetTable, tgtTable, sameTableComparer))
                                .Select(static c => c.FkTargetTable!.Trim())
                                .Distinct(parentDistinctComparer)
                                .ToArray();
                            rawPlan.Add((tgtTable, summary.Columns, summary.PrimaryKeys.Length, actions, parents));
                        }
                    }
                }
            }

            var orderedForward = SortSyncPlansTopologically(tgtSettings.Engine, rawPlan);
            var orderedReverse = orderedForward.AsEnumerable().Reverse().ToList();

            var quote = AdvancedBrowseAndCrudService.GetIdentifierQuoter(tgtSettings.Engine);
            var previewStatements = new List<string>();
            long plannedInserts = 0;
            long plannedUpdates = 0;
            long plannedDeletes = 0;
            long totalAffected = 0;

            if (input.PreviewOnly)
            {
                if (input.ApplyDeletes)
                {
                    foreach (var (tgtTable, cols, pkCount, actions) in orderedReverse)
                    {
                        var qualifiedTarget = AdvancedBrowseAndCrudService.FormatQualifiedTable(tgtSettings, input.TargetSchema, tgtTable);
                        foreach (var act in actions)
                        {
                            if (act.DiffKind != "delete")
                            {
                                continue;
                            }

                            var (_, previewSql, _) = BuildSyncActionSql(qualifiedTarget, quote, cols, pkCount, act);
                            if (previewStatements.Count < MaxDeployPreviewStatements)
                            {
                                previewStatements.Add(previewSql);
                            }

                            plannedDeletes++;
                        }
                    }
                }

                if (input.ApplyInserts || input.ApplyUpdates)
                {
                    foreach (var (tgtTable, cols, pkCount, actions) in orderedForward)
                    {
                        var qualifiedTarget = AdvancedBrowseAndCrudService.FormatQualifiedTable(tgtSettings, input.TargetSchema, tgtTable);
                        foreach (var act in actions)
                        {
                            if (act.DiffKind == "delete" ||
                                (act.DiffKind == "insert" && !input.ApplyInserts) ||
                                (act.DiffKind == "update" && !input.ApplyUpdates))
                            {
                                continue;
                            }

                            var (_, previewSql, _) = BuildSyncActionSql(qualifiedTarget, quote, cols, pkCount, act);
                            if (previewStatements.Count < MaxDeployPreviewStatements)
                            {
                                previewStatements.Add(previewSql);
                            }

                            if (act.DiffKind == "insert")
                            {
                                plannedInserts++;
                            }
                            else if (act.DiffKind == "update")
                            {
                                plannedUpdates++;
                            }
                        }
                    }
                }

                sw.Stop();
                return new DataSyncDeployResult(
                    PreviewOnly: true,
                    PreviewStatements: previewStatements.ToArray(),
                    InsertedCount: plannedInserts,
                    UpdatedCount: plannedUpdates,
                    DeletedCount: plannedDeletes,
                    TotalAffectedRows: 0,
                    DurationMs: Math.Max(1, sw.ElapsedMilliseconds));
            }

            await using (var tgtWriteManaged = await RelationalConnectionPool.OpenRelationalConnectionAsync(
                             tgtSettings,
                             timeoutSeconds,
                             forceReadOnly: false,
                             timeoutCts.Token))
            {
                var conn = tgtWriteManaged.Connection;
                await using (var tx = await conn.BeginTransactionAsync(timeoutCts.Token))
                {
                    try
                    {
                        if (input.ApplyDeletes)
                        {
                            foreach (var (tgtTable, cols, pkCount, actions) in orderedReverse)
                            {
                                var qualifiedTarget = AdvancedBrowseAndCrudService.FormatQualifiedTable(tgtSettings, input.TargetSchema, tgtTable);
                                foreach (var act in actions)
                                {
                                    if (act.DiffKind != "delete")
                                    {
                                        continue;
                                    }

                                    var (execSql, previewSql, parameters) = BuildSyncActionSql(qualifiedTarget, quote, cols, pkCount, act);
                                    if (previewStatements.Count < MaxDeployPreviewStatements)
                                    {
                                        previewStatements.Add(previewSql);
                                    }

                                    await using (var cmd = conn.CreateCommand())
                                    {
                                        cmd.Transaction = tx;
                                        cmd.CommandTimeout = timeoutSeconds;
                                        cmd.CommandText = execSql;
                                        foreach (var (pName, pVal) in parameters)
                                        {
                                            DataStudioDriverHelpers.AddParameter(cmd, pName, pVal);
                                        }

                                        var affected = Math.Max(0, await cmd.ExecuteNonQueryAsync(timeoutCts.Token));
                                        totalAffected += affected;
                                        plannedDeletes += affected;
                                    }
                                }
                            }
                        }

                        if (input.ApplyInserts || input.ApplyUpdates)
                        {
                            foreach (var (tgtTable, cols, pkCount, actions) in orderedForward)
                            {
                                var qualifiedTarget = AdvancedBrowseAndCrudService.FormatQualifiedTable(tgtSettings, input.TargetSchema, tgtTable);
                                foreach (var act in actions)
                                {
                                    if (act.DiffKind == "delete" ||
                                        (act.DiffKind == "insert" && !input.ApplyInserts) ||
                                        (act.DiffKind == "update" && !input.ApplyUpdates))
                                    {
                                        continue;
                                    }

                                    var (execSql, previewSql, parameters) = BuildSyncActionSql(qualifiedTarget, quote, cols, pkCount, act);
                                    if (previewStatements.Count < MaxDeployPreviewStatements)
                                    {
                                        previewStatements.Add(previewSql);
                                    }

                                    await using (var cmd = conn.CreateCommand())
                                    {
                                        cmd.Transaction = tx;
                                        cmd.CommandTimeout = timeoutSeconds;
                                        cmd.CommandText = execSql;
                                        foreach (var (pName, pVal) in parameters)
                                        {
                                            DataStudioDriverHelpers.AddParameter(cmd, pName, pVal);
                                        }

                                        var affected = Math.Max(0, await cmd.ExecuteNonQueryAsync(timeoutCts.Token));
                                        totalAffected += affected;
                                        if (act.DiffKind == "insert")
                                        {
                                            plannedInserts += affected;
                                        }
                                        else if (act.DiffKind == "update")
                                        {
                                            plannedUpdates += affected;
                                        }
                                    }
                                }
                            }
                        }

                        await tx.CommitAsync(timeoutCts.Token);
                    }
                    catch (Exception ex) when (ex is PostgresException or MySqlException or SqliteException)
                    {
                        await SafeRollbackAsync(tx);
                        throw AdvancedBrowseAndCrudService.WrapDbException(ex);
                    }
                    catch
                    {
                        await SafeRollbackAsync(tx);
                        throw;
                    }
                }
            }

            sw.Stop();
            return new DataSyncDeployResult(
                PreviewOnly: false,
                PreviewStatements: previewStatements.ToArray(),
                InsertedCount: plannedInserts,
                UpdatedCount: plannedUpdates,
                DeletedCount: plannedDeletes,
                TotalAffectedRows: totalAffected,
                DurationMs: Math.Max(1, sw.ElapsedMilliseconds));
        }
    }

    /// <summary>
    /// 对单对源表与目标表打开按主键二进制顺序排列的双游标流式归并比对
    /// </summary>
    /// <param name="srcConn">源数据库连接</param>
    /// <param name="srcSettings">源连接配置</param>
    /// <param name="srcSchema">源模式名</param>
    /// <param name="srcTable">源表名</param>
    /// <param name="tgtConn">目标数据库连接</param>
    /// <param name="tgtSettings">目标连接配置</param>
    /// <param name="tgtSchema">目标模式名</param>
    /// <param name="tgtTable">目标表名</param>
    /// <param name="maxSamples">保留样本上限</param>
    /// <param name="collectDeployActions">是否收集增量变更动作以供部署</param>
    /// <param name="timeoutSeconds">命令超时秒数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>单表比对统计摘要与待执行动作列表</returns>
    private static async Task<(DataSyncTableSummary Summary, List<SyncRowAction> Actions)> CompareSingleTablePairAsync(
        DbConnection srcConn,
        DataStudioConnectionSettings srcSettings,
        string? srcSchema,
        string srcTable,
        DbConnection tgtConn,
        DataStudioConnectionSettings tgtSettings,
        string? tgtSchema,
        string tgtTable,
        int maxSamples,
        bool collectDeployActions,
        int timeoutSeconds,
        CancellationToken ct)
    {
        var actions = new List<SyncRowAction>();
        var (srcCols, _, _) = await AdvancedBrowseAndCrudService.InspectTableMetadataAsync(srcConn, null, srcSettings, srcSchema, srcTable, ct);
        var (tgtCols, _, _) = await AdvancedBrowseAndCrudService.InspectTableMetadataAsync(tgtConn, null, tgtSettings, tgtSchema, tgtTable, ct);

        if (srcCols.Length == 0 || tgtCols.Length == 0)
        {
            return (new DataSyncTableSummary(srcTable, tgtTable, [], [], "源表或目标表不存在", 0, 0, 0, 0, []), actions);
        }

        var colComparer = srcSettings.Engine == DataStudioEngines.Postgres
            ? StringComparer.Ordinal
            : StringComparer.OrdinalIgnoreCase;
        var srcPks = srcCols.Where(static c => c.IsPrimaryKey).OrderBy(static c => c.PrimaryKeyOrder).ToArray();
        var tgtPks = tgtCols.Where(static c => c.IsPrimaryKey).OrderBy(static c => c.PrimaryKeyOrder).ToArray();
        if (srcPks.Length == 0 || srcPks.Length != tgtPks.Length ||
            !srcPks.Select(static p => p.Name).SequenceEqual(tgtPks.Select(static p => p.Name), colComparer))
        {
            return (new DataSyncTableSummary(srcTable, tgtTable, [], [], "源表与目标表必须具备相同的主键列集合", 0, 0, 0, 0, []), actions);
        }

        var tgtColSet = AdvancedBrowseAndCrudService.BuildColumnMetaMap(tgtSettings.Engine, tgtCols);
        var pkNames = srcPks.Select(static p => p.Name).ToArray();
        var nonPkCommon = srcCols
            .Where(c => !c.IsPrimaryKey && tgtColSet.ContainsKey(c.Name))
            .Select(static c => c.Name)
            .ToArray();
        var orderedColumns = pkNames.Concat(nonPkCommon).ToArray();
        var pkMetaList = srcPks;

        var quote = AdvancedBrowseAndCrudService.GetIdentifierQuoter(srcSettings.Engine);
        var selectCols = string.Join(", ", orderedColumns.Select(quote));
        var orderExprs = pkMetaList
            .Select(pk => BuildBinaryOrderedPkExpression(srcSettings.Engine, quote(pk.Name), pk.DataType))
            .ToArray();
        var orderClause = string.Join(", ", orderExprs);

        var srcQualified = AdvancedBrowseAndCrudService.FormatQualifiedTable(srcSettings, srcSchema, srcTable);
        var tgtQualified = AdvancedBrowseAndCrudService.FormatQualifiedTable(tgtSettings, tgtSchema, tgtTable);

        await using (var srcCmd = srcConn.CreateCommand())
        {
            srcCmd.CommandTimeout = timeoutSeconds;
            srcCmd.CommandText = $"SELECT {selectCols} FROM {srcQualified} ORDER BY {orderClause};";
            await using (var tgtCmd = tgtConn.CreateCommand())
            {
                tgtCmd.CommandTimeout = timeoutSeconds;
                tgtCmd.CommandText = $"SELECT {selectCols} FROM {tgtQualified} ORDER BY {orderClause};";

                await using (var srcReader = await srcCmd.ExecuteReaderAsync(ct))
                {
                    await using (var tgtReader = await tgtCmd.ExecuteReaderAsync(ct))
                    {
                        var hasSrc = await srcReader.ReadAsync(ct);
                        var hasTgt = await tgtReader.ReadAsync(ct);
                        object?[]? srcRow = hasSrc ? ReadRawRow(srcReader, orderedColumns.Length) : null;
                        object?[]? tgtRow = hasTgt ? ReadRawRow(tgtReader, orderedColumns.Length) : null;

                        long sameCount = 0;
                        long insertCount = 0;
                        long updateCount = 0;
                        long deleteCount = 0;
                        var samples = new List<DataSyncRowDiffSample>(Math.Min(maxSamples, 64));
                        var pkCount = pkNames.Length;

                        while (hasSrc || hasTgt)
                        {
                            int cmp;
                            if (hasSrc && !hasTgt)
                            {
                                cmp = -1;
                            }
                            else if (!hasSrc && hasTgt)
                            {
                                cmp = 1;
                            }
                            else
                            {
                                cmp = ComparePrimaryKeyTuples(srcRow!, tgtRow!, pkCount);
                            }

                            if (cmp < 0)
                            {
                                insertCount++;
                                if (samples.Count < maxSamples)
                                {
                                    samples.Add(new DataSyncRowDiffSample(
                                        DiffKind: "insert",
                                        Key: BuildRowJsonDictionary(orderedColumns, srcRow!, pkCount, onlyPk: true),
                                        SourceRow: BuildRowJsonDictionary(orderedColumns, srcRow!, pkCount, onlyPk: false),
                                        TargetRow: null,
                                        ChangedColumns: []));
                                }
                                if (collectDeployActions)
                                {
                                    actions.Add(new SyncRowAction("insert", srcRow!, []));
                                }

                                hasSrc = await srcReader.ReadAsync(ct);
                                srcRow = hasSrc ? ReadRawRow(srcReader, orderedColumns.Length) : null;
                            }
                            else if (cmp > 0)
                            {
                                deleteCount++;
                                if (samples.Count < maxSamples)
                                {
                                    samples.Add(new DataSyncRowDiffSample(
                                        DiffKind: "delete",
                                        Key: BuildRowJsonDictionary(orderedColumns, tgtRow!, pkCount, onlyPk: true),
                                        SourceRow: null,
                                        TargetRow: BuildRowJsonDictionary(orderedColumns, tgtRow!, pkCount, onlyPk: false),
                                        ChangedColumns: []));
                                }
                                if (collectDeployActions)
                                {
                                    actions.Add(new SyncRowAction("delete", tgtRow!, []));
                                }

                                hasTgt = await tgtReader.ReadAsync(ct);
                                tgtRow = hasTgt ? ReadRawRow(tgtReader, orderedColumns.Length) : null;
                            }
                            else
                            {
                                var changedIndices = FindChangedColumnIndices(srcRow!, tgtRow!, pkCount, orderedColumns.Length);
                                if (changedIndices.Length == 0)
                                {
                                    sameCount++;
                                }
                                else
                                {
                                    updateCount++;
                                    if (samples.Count < maxSamples)
                                    {
                                        var changedNames = changedIndices.Select(idx => orderedColumns[idx]).ToArray();
                                        samples.Add(new DataSyncRowDiffSample(
                                            DiffKind: "update",
                                            Key: BuildRowJsonDictionary(orderedColumns, srcRow!, pkCount, onlyPk: true),
                                            SourceRow: BuildRowJsonDictionary(orderedColumns, srcRow!, pkCount, onlyPk: false),
                                            TargetRow: BuildRowJsonDictionary(orderedColumns, tgtRow!, pkCount, onlyPk: false),
                                            ChangedColumns: changedNames));
                                    }
                                    if (collectDeployActions)
                                    {
                                        actions.Add(new SyncRowAction("update", srcRow!, changedIndices));
                                    }
                                }

                                hasSrc = await srcReader.ReadAsync(ct);
                                srcRow = hasSrc ? ReadRawRow(srcReader, orderedColumns.Length) : null;
                                hasTgt = await tgtReader.ReadAsync(ct);
                                tgtRow = hasTgt ? ReadRawRow(tgtReader, orderedColumns.Length) : null;
                            }
                        }

                        var summary = new DataSyncTableSummary(
                            SourceTable: srcTable,
                            TargetTable: tgtTable,
                            PrimaryKeys: pkNames,
                            Columns: orderedColumns,
                            SkippedReason: null,
                            SameCount: sameCount,
                            InsertCount: insertCount,
                            UpdateCount: updateCount,
                            DeleteCount: deleteCount,
                            Samples: samples.ToArray());
                        return (summary, actions);
                    }
                }
            }
        }
    }

    /// <summary>
    /// 构造与托管 Ordinal 字节序完全一致的主键 ORDER BY 表达式, 避免跨区域排序规则导致归并游标错位
    /// </summary>
    /// <param name="engine">引擎标识</param>
    /// <param name="quotedPk">已转义主键列</param>
    /// <param name="dataType">主键列类型</param>
    /// <returns>方言 ORDER BY 项</returns>
    private static string BuildBinaryOrderedPkExpression(string engine, string quotedPk, string dataType)
    {
        var lower = dataType.Trim().ToLowerInvariant();
        var isText = lower.Contains("char", StringComparison.Ordinal) ||
                     lower.Contains("text", StringComparison.Ordinal) ||
                     lower.Contains("clob", StringComparison.Ordinal);
        if (!isText)
        {
            return $"{quotedPk} ASC";
        }

        return engine switch
        {
            DataStudioEngines.Postgres => $"{quotedPk} COLLATE \"C\" ASC",
            DataStudioEngines.MySql => $"CAST({quotedPk} AS BINARY) ASC",
            _ => $"{quotedPk} COLLATE BINARY ASC",
        };
    }

    /// <summary>
    /// 从读取器当前行提取指定列数的原始 CLR 值数组, 将 DBNull 归一化为 null
    /// </summary>
    /// <param name="reader">数据读取器</param>
    /// <param name="columnCount">列数量</param>
    /// <returns>原始单元格数组</returns>
    private static object?[] ReadRawRow(DbDataReader reader, int columnCount)
    {
        var row = new object?[columnCount];
        for (var i = 0; i < columnCount; i++)
        {
            row[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);
        }

        return row;
    }

    /// <summary>
    /// 按主键列顺序比较源行与目标行的主键元组大小
    /// </summary>
    /// <param name="left">源行值数组</param>
    /// <param name="right">目标行值数组</param>
    /// <param name="pkCount">前导主键列数量</param>
    /// <returns>负数表示源更小, 零表示主键相等, 正数表示源更大</returns>
    private static int ComparePrimaryKeyTuples(object?[] left, object?[] right, int pkCount)
    {
        for (var i = 0; i < pkCount; i++)
        {
            var cmp = CompareCellScalar(left[i], right[i]);
            if (cmp != 0)
            {
                return cmp;
            }
        }

        return 0;
    }

    /// <summary>
    /// 比较两个数据库标量或字节数组的大小关系
    /// </summary>
    /// <param name="a">左操作数</param>
    /// <param name="b">右操作数</param>
    /// <returns>比较结果</returns>
    private static int CompareCellScalar(object? a, object? b)
    {
        if (a is null && b is null)
        {
            return 0;
        }
        if (a is null)
        {
            return -1;
        }
        if (b is null)
        {
            return 1;
        }

        if (IsIntegerValue(a, out var la) && IsIntegerValue(b, out var lb))
        {
            return la.CompareTo(lb);
        }
        if (IsDecimalValue(a, out var da) && IsDecimalValue(b, out var db))
        {
            return da.CompareTo(db);
        }
        if (a is double fa && b is double fb)
        {
            return fa.CompareTo(fb);
        }
        if (a is Guid ga && b is Guid gb)
        {
            return string.CompareOrdinal(ga.ToString("D"), gb.ToString("D"));
        }
        if (a is byte[] ba && b is byte[] bb)
        {
            return ba.AsSpan().SequenceCompareTo(bb);
        }

        var sa = Convert.ToString(DataStudioDriverHelpers.FormatCellValue(a), CultureInfo.InvariantCulture) ?? string.Empty;
        var sb = Convert.ToString(DataStudioDriverHelpers.FormatCellValue(b), CultureInfo.InvariantCulture) ?? string.Empty;
        return string.CompareOrdinal(sa, sb);
    }

    /// <summary>
    /// 检查相同主键的源行与目标行在非主键列上是否存在差异并返回差异列下标列表
    /// </summary>
    /// <param name="srcRow">源行</param>
    /// <param name="tgtRow">目标行</param>
    /// <param name="pkCount">主键列数</param>
    /// <param name="totalCols">总共有列数</param>
    /// <returns>存在差异的列下标数组</returns>
    private static int[] FindChangedColumnIndices(object?[] srcRow, object?[] tgtRow, int pkCount, int totalCols)
    {
        List<int>? diffs = null;
        for (var i = pkCount; i < totalCols; i++)
        {
            if (!AreCellValuesEqual(srcRow[i], tgtRow[i]))
            {
                diffs ??= new List<int>();
                diffs.Add(i);
            }
        }

        return diffs?.ToArray() ?? [];
    }

    /// <summary>
    /// 判断两个数据库字段值在语义与字节内容上是否等价
    /// </summary>
    /// <param name="a">源字段值</param>
    /// <param name="b">目标字段值</param>
    /// <returns>相等时返回 true</returns>
    private static bool AreCellValuesEqual(object? a, object? b)
    {
        if (a is null && b is null)
        {
            return true;
        }
        if (a is null || b is null)
        {
            return false;
        }
        if (a is byte[] ba && b is byte[] bb)
        {
            return ba.AsSpan().SequenceEqual(bb);
        }

        return CompareCellScalar(a, b) == 0;
    }

    /// <summary>
    /// 判断对象是否为有符号整数类型并转为 Int64
    /// </summary>
    /// <param name="val">待检查值</param>
    /// <param name="result">转换后的 64 位整数</param>
    /// <returns>为整数时返回 true</returns>
    private static bool IsIntegerValue(object val, out long result)
    {
        switch (val)
        {
            case byte v:
                result = v;
                return true;
            case sbyte v:
                result = v;
                return true;
            case short v:
                result = v;
                return true;
            case ushort v:
                result = v;
                return true;
            case int v:
                result = v;
                return true;
            case uint v:
                result = v;
                return true;
            case long v:
                result = v;
                return true;
            default:
                result = 0;
                return false;
        }
    }

    /// <summary>
    /// 判断对象是否为高精度十进制或整数类型并转为 Decimal
    /// </summary>
    /// <param name="val">待检查值</param>
    /// <param name="result">转换后的十进制数</param>
    /// <returns>可精确表示为 Decimal 时返回 true</returns>
    private static bool IsDecimalValue(object val, out decimal result)
    {
        if (val is decimal d)
        {
            result = d;
            return true;
        }
        if (IsIntegerValue(val, out var l))
        {
            result = l;
            return true;
        }

        result = 0;
        return false;
    }

    /// <summary>
    /// 使用 Utf8JsonWriter 零反射将行单元格数组转换为 Dictionary&lt;string, JsonElement&gt; 样本字典
    /// </summary>
    /// <param name="columns">列名数组</param>
    /// <param name="row">单元格值数组</param>
    /// <param name="pkCount">主键列数</param>
    /// <param name="onlyPk">是否仅序列化前导主键列</param>
    /// <returns>零反射构造的键值字典</returns>
    private static Dictionary<string, JsonElement> BuildRowJsonDictionary(
        string[] columns,
        object?[] row,
        int pkCount,
        bool onlyPk)
    {
        var count = onlyPk ? pkCount : columns.Length;
        var dict = new Dictionary<string, JsonElement>(count, StringComparer.Ordinal);
        var buffer = new ArrayBufferWriter<byte>(128);

        for (var i = 0; i < count; i++)
        {
            buffer.Clear();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                WriteFormattedJsonScalar(writer, DataStudioDriverHelpers.FormatCellValue(row[i]));
            }

            using (var doc = JsonDocument.Parse(buffer.WrittenMemory))
            {
                dict[columns[i]] = doc.RootElement.Clone();
            }
        }

        return dict;
    }

    /// <summary>
    /// 为数据同步单条差异记录构造参数化 SQL, 预览 SQL 与绑定参数列表
    /// </summary>
    /// <param name="qualifiedTarget">目标限定表名</param>
    /// <param name="quote">方言标识符转义函数</param>
    /// <param name="columns">共有列名数组</param>
    /// <param name="pkCount">前导主键列数量</param>
    /// <param name="action">单行同步动作</param>
    /// <returns>可执行 SQL, 预览 SQL 与参数集合</returns>
    private static (string ExecSql, string PreviewSql, List<(string Name, object? Value)> Parameters) BuildSyncActionSql(
        string qualifiedTarget,
        Func<string, string> quote,
        string[] columns,
        int pkCount,
        SyncRowAction action)
    {
        var parameters = new List<(string Name, object? Value)>();
        if (action.DiffKind == "insert")
        {
            var colList = string.Join(", ", columns.Select(quote));
            var placeholders = new string[columns.Length];
            var literals = new string[columns.Length];
            for (var i = 0; i < columns.Length; i++)
            {
                var pName = $"@p_s{i}";
                placeholders[i] = pName;
                literals[i] = AdvancedBrowseAndCrudService.FormatPreviewLiteral(action.RowValues[i]);
                parameters.Add((pName, action.RowValues[i]));
            }

            return (
                $"INSERT INTO {qualifiedTarget} ({colList}) VALUES ({string.Join(", ", placeholders)});",
                $"INSERT INTO {qualifiedTarget} ({colList}) VALUES ({string.Join(", ", literals)});",
                parameters);
        }

        var pkPredicates = new string[pkCount];
        var pkPreviews = new string[pkCount];
        var pSeq = 0;
        for (var i = 0; i < pkCount; i++)
        {
            var qCol = quote(columns[i]);
            var val = action.RowValues[i];
            if (val is null or DBNull)
            {
                pkPredicates[i] = $"{qCol} IS NULL";
                pkPreviews[i] = $"{qCol} IS NULL";
            }
            else
            {
                var pName = $"@p_k{pSeq++}";
                pkPredicates[i] = $"{qCol} = {pName}";
                pkPreviews[i] = $"{qCol} = {AdvancedBrowseAndCrudService.FormatPreviewLiteral(val)}";
                parameters.Add((pName, val));
            }
        }

        if (action.DiffKind == "update")
        {
            var setClauses = new List<string>(action.ChangedIndices.Length);
            var setPreviews = new List<string>(action.ChangedIndices.Length);
            foreach (var colIdx in action.ChangedIndices)
            {
                var qCol = quote(columns[colIdx]);
                var val = action.RowValues[colIdx];
                var pName = $"@p_u{pSeq++}";
                setClauses.Add($"{qCol} = {pName}");
                setPreviews.Add($"{qCol} = {AdvancedBrowseAndCrudService.FormatPreviewLiteral(val)}");
                parameters.Add((pName, val));
            }

            return (
                $"UPDATE {qualifiedTarget} SET {string.Join(", ", setClauses)} WHERE {string.Join(" AND ", pkPredicates)};",
                $"UPDATE {qualifiedTarget} SET {string.Join(", ", setPreviews)} WHERE {string.Join(" AND ", pkPreviews)};",
                parameters);
        }

        return (
            $"DELETE FROM {qualifiedTarget} WHERE {string.Join(" AND ", pkPredicates)};",
            $"DELETE FROM {qualifiedTarget} WHERE {string.Join(" AND ", pkPreviews)};",
            parameters);
    }

    /// <summary>
    /// 解析数据同步需要比对的源表与目标表配对列表, 未指定单表时自动发现两侧同名用户表
    /// </summary>
    /// <param name="srcSettings">源连接参数</param>
    /// <param name="srcSchema">源模式</param>
    /// <param name="srcTable">可选源表</param>
    /// <param name="tgtSettings">目标连接参数</param>
    /// <param name="tgtSchema">目标模式</param>
    /// <param name="tgtTable">可选目标表</param>
    /// <param name="tables">可选表清单</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>源表与目标表名称配对列表</returns>
    private static async Task<List<(string SourceTable, string TargetTable)>> ResolveSyncTablePairsAsync(
        DataStudioConnectionSettings srcSettings,
        string? srcSchema,
        string? srcTable,
        DataStudioConnectionSettings tgtSettings,
        string? tgtSchema,
        string? tgtTable,
        string[]? tables,
        CancellationToken ct)
    {
        var pairs = new List<(string SourceTable, string TargetTable)>();
        if (!string.IsNullOrWhiteSpace(srcTable))
        {
            var s = srcTable.Trim();
            var t = string.IsNullOrWhiteSpace(tgtTable) ? s : tgtTable.Trim();
            DataStudioDriverHelpers.ValidateIdentifier(s);
            DataStudioDriverHelpers.ValidateIdentifier(t);
            pairs.Add((s, t));
            return pairs;
        }

        if (tables is { Length: > 0 })
        {
            foreach (var tbl in tables)
            {
                if (!string.IsNullOrWhiteSpace(tbl))
                {
                    var clean = tbl.Trim();
                    DataStudioDriverHelpers.ValidateIdentifier(clean);
                    pairs.Add((clean, clean));
                }
            }

            return pairs;
        }

        var driver = Studio.Driver(srcSettings);
        var srcObjects = await driver.ListObjectsAsync(srcSettings, srcSchema, ct);
        var tgtObjects = await driver.ListObjectsAsync(tgtSettings, tgtSchema, ct);
        var tableComparer = srcSettings.Engine == DataStudioEngines.Postgres
            ? StringComparer.Ordinal
            : StringComparer.OrdinalIgnoreCase;
        var tgtTableNames = tgtObjects.Items
            .Where(static i => i.Kind == "table")
            .Select(static i => i.Name)
            .ToHashSet(tableComparer);

        foreach (var item in srcObjects.Items)
        {
            if (item.Kind == "table" && tgtTableNames.Contains(item.Name))
            {
                pairs.Add((item.Name, item.Name));
            }
        }

        return pairs;
    }

    /// <summary>
    /// 构造支持 structure, data 或 both 模式的 SQL 转储脚本并统计导出总行数
    /// </summary>
    /// <param name="conn">已打开只读连接</param>
    /// <param name="tx">可选只读事务</param>
    /// <param name="settings">连接配置</param>
    /// <param name="input">导出输入</param>
    /// <param name="targetTables">目标表清单</param>
    /// <param name="maxRows">最大导出行数</param>
    /// <param name="timeoutSeconds">命令超时秒数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完整 SQL 脚本与总导出行数</returns>
    private static async Task<(string SqlContent, long TotalRows)> BuildSqlDumpAsync(
        DbConnection conn,
        DbTransaction? tx,
        DataStudioConnectionSettings settings,
        DataExportInput input,
        List<string> targetTables,
        int maxRows,
        int timeoutSeconds,
        CancellationToken ct)
    {
        var dumpMode = input.SqlDumpMode?.Trim().ToLowerInvariant() switch
        {
            "data" => "data",
            "structure" => "structure",
            _ => "both",
        };

        var sb = new StringBuilder(4096);
        sb.AppendLine($"-- MistyBerry DB 2.0 SQL Dump ({settings.Engine})");
        sb.AppendLine($"-- Generated at {DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)}");
        sb.AppendLine();

        var quote = AdvancedBrowseAndCrudService.GetIdentifierQuoter(settings.Engine);
        long totalRows = 0;

        if (!string.IsNullOrWhiteSpace(input.CustomSql))
        {
            var outTable = string.IsNullOrWhiteSpace(input.Table) ? "exported_rows" : input.Table.Trim();
            var qualifiedOutTable = !string.IsNullOrWhiteSpace(input.Schema)
                ? AdvancedBrowseAndCrudService.FormatQualifiedTable(settings, input.Schema, outTable)
                : quote(outTable);
            await using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandTimeout = timeoutSeconds;
                cmd.CommandText = input.CustomSql;
                await using (var reader = await cmd.ExecuteReaderAsync(ct))
                {
                    totalRows += await AppendReaderAsSqlInsertsAsync(reader, settings.Engine, qualifiedOutTable, quote, sb, maxRows, ct);
                }
            }

            return (sb.ToString(), totalRows);
        }

        var driver = Studio.Driver(settings);
        foreach (var table in targetTables)
        {
            var qualified = AdvancedBrowseAndCrudService.FormatQualifiedTable(settings, input.Schema, table);
            sb.AppendLine($"-- Table: {table}");
            if (dumpMode is "structure" or "both")
            {
                var desc = await driver.DescribeTableAsync(settings, input.Schema, table, ct);
                if (!string.IsNullOrWhiteSpace(desc.Ddl))
                {
                    var ddl = desc.Ddl.TrimEnd();
                    sb.AppendLine(ddl.EndsWith(';') ? ddl : ddl + ";");
                    sb.AppendLine();
                }
            }

            if (dumpMode is "data" or "both" && totalRows < maxRows)
            {
                var remaining = (int)(maxRows - totalRows);
                await using (var cmd = await CreateExportSelectCommandAsync(conn, tx, settings, input, table, timeoutSeconds, ct))
                {
                    await using (var reader = await cmd.ExecuteReaderAsync(ct))
                    {
                        totalRows += await AppendReaderAsSqlInsertsAsync(reader, settings.Engine, qualified, quote, sb, remaining, ct);
                    }
                }

                sb.AppendLine();
            }
        }

        return (sb.ToString(), totalRows);
    }

    /// <summary>
    /// 从读取器流式遍历行并拼接标准方言转义的 INSERT 语句
    /// </summary>
    /// <param name="reader">数据读取器</param>
    /// <param name="engine">引擎标识</param>
    /// <param name="qualifiedTable">目标限定表名</param>
    /// <param name="quote">方言标识符转义委托</param>
    /// <param name="sb">输出脚本缓冲区</param>
    /// <param name="maxRows">最大导出行数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>本结果集输出的记录行数</returns>
    private static async Task<long> AppendReaderAsSqlInsertsAsync(
        DbDataReader reader,
        string engine,
        string qualifiedTable,
        Func<string, string> quote,
        StringBuilder sb,
        int maxRows,
        CancellationToken ct)
    {
        var cols = DataStudioDriverHelpers.ExtractColumns(reader);
        if (cols.Length == 0)
        {
            return 0;
        }

        var colHeader = string.Join(", ", cols.Select(c => quote(c.Name)));
        long count = 0;
        var rowLiterals = new string[cols.Length];

        while (count < maxRows && await reader.ReadAsync(ct))
        {
            for (var i = 0; i < cols.Length; i++)
            {
                rowLiterals[i] = reader.IsDBNull(i)
                    ? "NULL"
                    : FormatDialectSqlLiteral(engine, reader.GetValue(i));
            }

            sb.Append("INSERT INTO ")
                .Append(qualifiedTable)
                .Append(" (")
                .Append(colHeader)
                .Append(") VALUES (")
                .Append(string.Join(", ", rowLiterals))
                .AppendLine(");");
            count++;
        }

        return count;
    }

    /// <summary>
    /// 使用内置 ZipArchive 零反射构建符合 OpenXML 标准的 .xlsx 二进制字节流
    /// </summary>
    /// <param name="conn">已打开只读连接</param>
    /// <param name="tx">可选只读事务</param>
    /// <param name="settings">连接配置</param>
    /// <param name="input">导出输入</param>
    /// <param name="targetTables">目标表列表</param>
    /// <param name="maxRows">最大导出总行数</param>
    /// <param name="timeoutSeconds">命令超时秒数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>XLSX 归档字节数组与累计导出行数</returns>
    private static async Task<(byte[] ArchiveBytes, long TotalRows)> BuildXlsxArchiveAsync(
        DbConnection conn,
        DbTransaction? tx,
        DataStudioConnectionSettings settings,
        DataExportInput input,
        List<string> targetTables,
        int maxRows,
        int timeoutSeconds,
        CancellationToken ct)
    {
        var sheets = new List<XlsxSheetBuffer>();
        var usedSheetNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long totalRows = 0;

        if (!string.IsNullOrWhiteSpace(input.CustomSql))
        {
            await using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandTimeout = timeoutSeconds;
                cmd.CommandText = input.CustomSql;
                await using (var reader = await cmd.ExecuteReaderAsync(ct))
                {
                    var sheet = await ReadSheetBufferAsync(reader, "QueryResult", usedSheetNames, maxRows, ct);
                    totalRows += sheet.Rows.Count;
                    sheets.Add(sheet);
                }
            }
        }
        else
        {
            foreach (var table in targetTables)
            {
                if (totalRows >= maxRows)
                {
                    break;
                }

                var remaining = (int)(maxRows - totalRows);
                await using (var cmd = await CreateExportSelectCommandAsync(conn, tx, settings, input, table, timeoutSeconds, ct))
                {
                    await using (var reader = await cmd.ExecuteReaderAsync(ct))
                    {
                        var sheet = await ReadSheetBufferAsync(reader, table, usedSheetNames, remaining, ct);
                        totalRows += sheet.Rows.Count;
                        sheets.Add(sheet);
                    }
                }
            }
        }

        if (sheets.Count == 0)
        {
            sheets.Add(new XlsxSheetBuffer("Sheet1", [], []));
        }

        using (var ms = new MemoryStream())
        {
            using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            {
                WriteZipXmlEntry(archive, "[Content_Types].xml", BuildXlsxContentTypesXml(sheets.Count));
                WriteZipXmlEntry(archive, "_rels/.rels", """
                    <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                    <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                      <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
                    </Relationships>
                    """);
                WriteZipXmlEntry(archive, "xl/workbook.xml", BuildXlsxWorkbookXml(sheets));
                WriteZipXmlEntry(archive, "xl/_rels/workbook.xml.rels", BuildXlsxWorkbookRelsXml(sheets.Count));
                WriteZipXmlEntry(archive, "xl/styles.xml", """
                    <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                    <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                      <fonts count="2">
                        <font><sz val="11"/><name val="Calibri"/></font>
                        <font><b/><sz val="11"/><name val="Calibri"/></font>
                      </fonts>
                      <fills count="2">
                        <fill><patternFill patternType="none"/></fill>
                        <fill><patternFill patternType="gray125"/></fill>
                      </fills>
                      <borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>
                      <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
                      <cellXfs count="2">
                        <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
                        <xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/>
                      </cellXfs>
                    </styleSheet>
                    """);

                for (var i = 0; i < sheets.Count; i++)
                {
                    WriteZipXmlEntry(
                        archive,
                        $"xl/worksheets/sheet{i + 1}.xml",
                        BuildXlsxWorksheetXml(sheets[i], input.IncludeHeaders));
                }
            }

            return (ms.ToArray(), totalRows);
        }
    }

    /// <summary>
    /// 从读取器读取单张工作表所需的列头与行数组并生成合法唯一的 31 字符内工作表名称
    /// </summary>
    /// <param name="reader">数据读取器</param>
    /// <param name="rawName">原始表名</param>
    /// <param name="usedNames">已占用工作表名集合</param>
    /// <param name="maxRows">最大读取行数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>工作表数据缓冲</returns>
    private static async Task<XlsxSheetBuffer> ReadSheetBufferAsync(
        DbDataReader reader,
        string rawName,
        HashSet<string> usedNames,
        int maxRows,
        CancellationToken ct)
    {
        var cols = DataStudioDriverHelpers.ExtractColumns(reader).Select(static c => c.Name).ToArray();
        var rows = new List<object?[]>();
        while (rows.Count < maxRows && await reader.ReadAsync(ct))
        {
            var row = new object?[cols.Length];
            for (var i = 0; i < cols.Length; i++)
            {
                row[i] = DataStudioDriverHelpers.FormatCellValue(reader.GetValue(i));
            }

            rows.Add(row);
        }

        var sanitized = new StringBuilder();
        foreach (var ch in rawName)
        {
            if (ch is not (':' or '\\' or '/' or '?' or '*' or '[' or ']') && !char.IsControl(ch))
            {
                sanitized.Append(ch);
            }
        }

        var baseName = sanitized.Length == 0 ? "Sheet" : sanitized.ToString();
        if (baseName.Length > 28)
        {
            baseName = baseName[..28];
        }

        var candidate = baseName;
        var suffix = 1;
        while (!usedNames.Add(candidate))
        {
            suffix++;
            candidate = $"{baseName}_{suffix}";
        }

        return new XlsxSheetBuffer(candidate, cols, rows);
    }

    /// <summary>
    /// 构造 CSV, TSV, JSON, NDJSON 或 Markdown 文本格式的流式导出结果
    /// </summary>
    /// <param name="conn">已打开只读连接</param>
    /// <param name="tx">可选只读事务</param>
    /// <param name="settings">连接配置</param>
    /// <param name="input">导出输入</param>
    /// <param name="table">可选单表名称</param>
    /// <param name="format">规范化导出格式</param>
    /// <param name="maxRows">最大导出行数</param>
    /// <param name="timeoutSeconds">命令超时秒数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>文本内容, 行数, 扩展名与 MIME 类型</returns>
    private static async Task<(string Content, long RowCount, string Extension, string MimeType)> BuildTextFormattedExportAsync(
        DbConnection conn,
        DbTransaction? tx,
        DataStudioConnectionSettings settings,
        DataExportInput input,
        string? table,
        string format,
        int maxRows,
        int timeoutSeconds,
        CancellationToken ct)
    {
        await using (var cmd = !string.IsNullOrWhiteSpace(input.CustomSql)
                         ? CreateCustomSqlCommand(conn, tx, input.CustomSql, timeoutSeconds)
                         : await CreateExportSelectCommandAsync(conn, tx, settings, input, table!, timeoutSeconds, ct))
        {
            await using (var reader = await cmd.ExecuteReaderAsync(ct))
            {
                var cols = DataStudioDriverHelpers.ExtractColumns(reader);
                long rowCount = 0;

                if (format == "json")
                {
                    using (var ms = new MemoryStream())
                    {
                        await using (var writer = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
                        {
                            writer.WriteStartArray();
                            while (rowCount < maxRows && await reader.ReadAsync(ct))
                            {
                                writer.WriteStartObject();
                                for (var i = 0; i < cols.Length; i++)
                                {
                                    writer.WritePropertyName(cols[i].Name);
                                    WriteFormattedJsonScalar(writer, DataStudioDriverHelpers.FormatCellValue(reader.GetValue(i)));
                                }

                                writer.WriteEndObject();
                                rowCount++;
                                if (rowCount % DataStudioLimits.ExportBatchSize == 0)
                                {
                                    await writer.FlushAsync(ct);
                                }
                            }

                            writer.WriteEndArray();
                            await writer.FlushAsync(ct);
                        }

                        return (Encoding.UTF8.GetString(ms.ToArray()), rowCount, "json", "application/json; charset=utf-8");
                    }
                }

                if (format == "ndjson")
                {
                    using (var ms = new MemoryStream())
                    {
                        var newline = "\n"u8.ToArray();
                        while (rowCount < maxRows && await reader.ReadAsync(ct))
                        {
                            await using (var writer = new Utf8JsonWriter(ms))
                            {
                                writer.WriteStartObject();
                                for (var i = 0; i < cols.Length; i++)
                                {
                                    writer.WritePropertyName(cols[i].Name);
                                    WriteFormattedJsonScalar(writer, DataStudioDriverHelpers.FormatCellValue(reader.GetValue(i)));
                                }

                                writer.WriteEndObject();
                                await writer.FlushAsync(ct);
                            }

                            await ms.WriteAsync(newline, ct);
                            rowCount++;
                        }

                        return (Encoding.UTF8.GetString(ms.ToArray()), rowCount, "ndjson", "application/x-ndjson; charset=utf-8");
                    }
                }

                var sb = new StringBuilder(4096);
                if (format == "markdown")
                {
                    sb.Append("| ").Append(string.Join(" | ", cols.Select(static c => EscapeMarkdownCell(c.Name)))).AppendLine(" |");
                    sb.Append("| ").Append(string.Join(" | ", cols.Select(static _ => "---"))).AppendLine(" |");
                    var cells = new string[cols.Length];
                    while (rowCount < maxRows && await reader.ReadAsync(ct))
                    {
                        for (var i = 0; i < cols.Length; i++)
                        {
                            var formatted = DataStudioDriverHelpers.FormatCellValue(reader.GetValue(i));
                            cells[i] = formatted == null ? "NULL" : EscapeMarkdownCell(Convert.ToString(formatted, CultureInfo.InvariantCulture) ?? string.Empty);
                        }

                        sb.Append("| ").Append(string.Join(" | ", cells)).AppendLine(" |");
                        rowCount++;
                    }

                    return (sb.ToString(), rowCount, "md", "text/markdown; charset=utf-8");
                }

                var isTsv = format == "tsv";
                var sep = isTsv ? '\t' : ',';
                if (input.IncludeHeaders && cols.Length > 0)
                {
                    sb.AppendLine(string.Join(sep, cols.Select(c => FormatDelimitedField(c.Name, sep, isTsv))));
                }

                var fields = new string[cols.Length];
                while (rowCount < maxRows && await reader.ReadAsync(ct))
                {
                    for (var i = 0; i < cols.Length; i++)
                    {
                        var formatted = DataStudioDriverHelpers.FormatCellValue(reader.GetValue(i));
                        var text = formatted == null ? string.Empty : Convert.ToString(formatted, CultureInfo.InvariantCulture) ?? string.Empty;
                        fields[i] = FormatDelimitedField(text, sep, isTsv);
                    }

                    sb.AppendLine(string.Join(sep, fields));
                    rowCount++;
                }

                return isTsv
                    ? (sb.ToString(), rowCount, "tsv", "text/tab-separated-values; charset=utf-8")
                    : (sb.ToString(), rowCount, "csv", "text/csv; charset=utf-8");
            }
        }
    }

    /// <summary>
    /// 构造带筛选条件树, 多列排序与指定列投影的单表导出 DbCommand
    /// </summary>
    /// <param name="conn">已打开连接</param>
    /// <param name="tx">可选当前事务</param>
    /// <param name="settings">连接配置</param>
    /// <param name="input">导出输入</param>
    /// <param name="table">目标表名</param>
    /// <param name="timeoutSeconds">命令超时秒数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>绑定好参数的查询命令</returns>
    private static async Task<DbCommand> CreateExportSelectCommandAsync(
        DbConnection conn,
        DbTransaction? tx,
        DataStudioConnectionSettings settings,
        DataExportInput input,
        string table,
        int timeoutSeconds,
        CancellationToken ct)
    {
        var (columns, _, _) = await AdvancedBrowseAndCrudService.InspectTableMetadataAsync(conn, tx, settings, input.Schema, table, ct);
        var colTypeMap = AdvancedBrowseAndCrudService.BuildColumnTypeMap(settings.Engine, columns);
        var compiled = FilterTreeCompiler.Compile(settings.Engine, input.FilterTree, input.Sorts, colTypeMap);
        var quote = AdvancedBrowseAndCrudService.GetIdentifierQuoter(settings.Engine);
        var qualifiedTable = AdvancedBrowseAndCrudService.FormatQualifiedTable(settings, input.Schema, table);

        var projection = "*";
        if (input.SelectedColumns is { Length: > 0 })
        {
            var validCols = input.SelectedColumns
                .Where(static c => !string.IsNullOrWhiteSpace(c))
                .Select(c =>
                {
                    DataStudioDriverHelpers.ValidateIdentifier(c);
                    return quote(c.Trim());
                })
                .ToArray();
            if (validCols.Length > 0)
            {
                projection = string.Join(", ", validCols);
            }
        }

        var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandTimeout = timeoutSeconds;
        cmd.CommandText = $"SELECT {projection} FROM {qualifiedTable}{compiled.WhereSql}{compiled.OrderBySql};";
        compiled.BindTo(cmd);
        return cmd;
    }

    /// <summary>
    /// 创建自定义只读 SQL 的导出命令
    /// </summary>
    /// <param name="conn">已打开连接</param>
    /// <param name="tx">可选当前事务</param>
    /// <param name="customSql">只读查询文本</param>
    /// <param name="timeoutSeconds">命令超时秒数</param>
    /// <returns>未执行的 DbCommand</returns>
    private static DbCommand CreateCustomSqlCommand(DbConnection conn, DbTransaction? tx, string customSql, int timeoutSeconds)
    {
        var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandTimeout = timeoutSeconds;
        cmd.CommandText = customSql;
        return cmd;
    }

    /// <summary>
    /// 解析导入源输入为 TextReader, 文件名及规范化数据格式标识
    /// </summary>
    /// <param name="grantToken">可选文件授权令牌</param>
    /// <param name="rawContent">可选直接传入文本</param>
    /// <param name="requestedFormat">可选显式格式</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>文本读取器, 文件名与识别出的格式</returns>
    private async Task<(TextReader Reader, string? FileName, string Format)> OpenImportReaderAsync(
        string? grantToken,
        string? rawContent,
        string? requestedFormat,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(grantToken))
        {
            var file = await ResolveAuthorizedFileAsync(grantToken, ct);
            if (file.Length > DataStudioLimits.MaxSqlFileBytes)
            {
                throw new DataStudioException(413, "import_file_too_large", "导入数据文件超出 64 MiB 安全上限");
            }

            var extFormat = file.Extension.ToLowerInvariant() switch
            {
                ".tsv" => "tsv",
                ".json" => "json",
                ".ndjson" or ".jsonl" => "ndjson",
                _ => "csv",
            };
            var fmt = string.IsNullOrWhiteSpace(requestedFormat) ? extFormat : NormalizeImportFormat(requestedFormat);
            var reader = new StreamReader(
                new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 32768, useAsync: true),
                Encoding.UTF8,
                detectEncodingFromByteOrderMarks: true);
            return (reader, file.Name, fmt);
        }

        if (!string.IsNullOrWhiteSpace(rawContent))
        {
            var trimmed = rawContent.AsSpan().TrimStart();
            var autoFmt = trimmed.StartsWith("[", StringComparison.Ordinal)
                ? "json"
                : trimmed.StartsWith("{", StringComparison.Ordinal)
                    ? "ndjson"
                    : rawContent.Contains('\t', StringComparison.Ordinal) && !rawContent.Contains(',', StringComparison.Ordinal)
                        ? "tsv"
                        : "csv";
            var fmt = string.IsNullOrWhiteSpace(requestedFormat) ? autoFmt : NormalizeImportFormat(requestedFormat);
            return (new StringReader(rawContent), null, fmt);
        }

        throw new DataStudioException(400, "import_source_required", "请提供授权导入文件或粘贴待导入数据内容");
    }

    /// <summary>
    /// 按 CSV, TSV, JSON 或 NDJSON 格式流式解析列名数组与指定上限的行列表
    /// </summary>
    /// <param name="reader">源文本读取器</param>
    /// <param name="format">源格式</param>
    /// <param name="hasHeader">分隔符文本首行是否为列名</param>
    /// <param name="customDelimiter">可选自定义分隔符</param>
    /// <param name="maxRows">读取行数上限</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>源列名数组与二维字符串行集合</returns>
    private static async Task<(string[] Headers, List<string?[]> Rows)> ReadParsedRowsAsync(
        TextReader reader,
        string format,
        bool hasHeader,
        string? customDelimiter,
        int maxRows,
        CancellationToken ct)
    {
        if (format == "json")
        {
            var allJson = await reader.ReadToEndAsync(ct);
            using (var doc = JsonDocument.Parse(allJson))
            {
                var arrayElem = doc.RootElement;
                if (arrayElem.ValueKind == JsonValueKind.Object)
                {
                    if (arrayElem.TryGetProperty("rows", out var r) && r.ValueKind == JsonValueKind.Array)
                    {
                        arrayElem = r;
                    }
                    else if (arrayElem.TryGetProperty("items", out var it) && it.ValueKind == JsonValueKind.Array)
                    {
                        arrayElem = it;
                    }
                    else
                    {
                        return ParseJsonObjectsToGrid([arrayElem], maxRows);
                    }
                }

                if (arrayElem.ValueKind != JsonValueKind.Array)
                {
                    throw new DataStudioException(400, "import_json_invalid", "JSON 导入源必须是对象数组");
                }

                var items = new List<JsonElement>();
                foreach (var elem in arrayElem.EnumerateArray())
                {
                    if (elem.ValueKind == JsonValueKind.Object)
                    {
                        items.Add(elem);
                        if (items.Count >= maxRows)
                        {
                            break;
                        }
                    }
                }

                return ParseJsonObjectsToGrid(items, maxRows);
            }
        }

        if (format == "ndjson")
        {
            var colList = new List<string>();
            var colIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            var tempMaps = new List<Dictionary<string, string?>>();
            string? line;
            while (tempMaps.Count < maxRows && (line = await reader.ReadLineAsync(ct)) != null)
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                using (var doc = JsonDocument.Parse(line))
                {
                    if (doc.RootElement.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var rowDict = new Dictionary<string, string?>(StringComparer.Ordinal);
                    foreach (var prop in doc.RootElement.EnumerateObject())
                    {
                        if (!colIndex.ContainsKey(prop.Name))
                        {
                            colIndex[prop.Name] = colList.Count;
                            colList.Add(prop.Name);
                        }

                        rowDict[prop.Name] = JsonElementToNullableString(prop.Value);
                    }

                    tempMaps.Add(rowDict);
                }
            }

            var headers = colList.ToArray();
            var rows = new List<string?[]>(tempMaps.Count);
            foreach (var map in tempMaps)
            {
                var row = new string?[headers.Length];
                for (var i = 0; i < headers.Length; i++)
                {
                    map.TryGetValue(headers[i], out row[i]);
                }

                rows.Add(row);
            }

            return (headers, rows);
        }

        var delimiter = !string.IsNullOrEmpty(customDelimiter)
            ? customDelimiter[0]
            : format == "tsv" ? '\t' : ',';
        return await ParseDelimitedRecordsAsync(reader, delimiter, hasHeader, maxRows, ct);
    }

    /// <summary>
    /// 将 JSON 对象列表对齐为统一列头数组与二维字符串行列表
    /// </summary>
    /// <param name="objects">JSON 对象列表</param>
    /// <param name="maxRows">最大行数</param>
    /// <returns>列头与行列表</returns>
    private static (string[] Headers, List<string?[]> Rows) ParseJsonObjectsToGrid(List<JsonElement> objects, int maxRows)
    {
        var headers = new List<string>();
        var headerSet = new HashSet<string>(StringComparer.Ordinal);
        foreach (var obj in objects)
        {
            foreach (var prop in obj.EnumerateObject())
            {
                if (headerSet.Add(prop.Name))
                {
                    headers.Add(prop.Name);
                }
            }
        }

        var headerArr = headers.ToArray();
        var rows = new List<string?[]>(Math.Min(objects.Count, maxRows));
        foreach (var obj in objects)
        {
            if (rows.Count >= maxRows)
            {
                break;
            }

            var row = new string?[headerArr.Length];
            for (var i = 0; i < headerArr.Length; i++)
            {
                row[i] = obj.TryGetProperty(headerArr[i], out var val) ? JsonElementToNullableString(val) : null;
            }

            rows.Add(row);
        }

        return (headerArr, rows);
    }

    /// <summary>
    /// 按 RFC 4180 规范流式解析支持双引号转义与跨行单元格的 CSV 或 TSV 文本
    /// </summary>
    /// <param name="reader">文本读取器</param>
    /// <param name="delimiter">字段分隔符</param>
    /// <param name="hasHeader">首行是否为表头</param>
    /// <param name="maxRows">最大数据行数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>列名数组与二维行集合</returns>
    private static async Task<(string[] Headers, List<string?[]> Rows)> ParseDelimitedRecordsAsync(
        TextReader reader,
        char delimiter,
        bool hasHeader,
        int maxRows,
        CancellationToken ct)
    {
        var rawRecords = new List<List<string>>();
        var currentRecord = new List<string>();
        var currentField = new StringBuilder();
        var inQuotes = false;
        var fieldWasQuoted = false;
        var targetRecordCount = hasHeader ? maxRows + 1 : maxRows;
        var buffer = new char[8192];
        int readCount;

        while (rawRecords.Count < targetRecordCount && (readCount = await reader.ReadAsync(buffer.AsMemory(), ct)) > 0)
        {
            for (var i = 0; i < readCount && rawRecords.Count < targetRecordCount; i++)
            {
                var ch = buffer[i];
                if (inQuotes)
                {
                    if (ch == '"')
                    {
                        if (i + 1 < readCount && buffer[i + 1] == '"')
                        {
                            currentField.Append('"');
                            i++;
                        }
                        else
                        {
                            inQuotes = false;
                        }
                    }
                    else
                    {
                        currentField.Append(ch);
                    }

                    continue;
                }

                if (ch == '"' && currentField.Length == 0 && !fieldWasQuoted)
                {
                    inQuotes = true;
                    fieldWasQuoted = true;
                }
                else if (ch == delimiter)
                {
                    currentRecord.Add(currentField.ToString());
                    currentField.Clear();
                    fieldWasQuoted = false;
                }
                else if (ch is '\r' or '\n')
                {
                    if (ch == '\r' && i + 1 < readCount && buffer[i + 1] == '\n')
                    {
                        i++;
                    }

                    if (currentRecord.Count > 0 || currentField.Length > 0 || fieldWasQuoted)
                    {
                        currentRecord.Add(currentField.ToString());
                        rawRecords.Add(currentRecord);
                        currentRecord = new List<string>();
                        currentField.Clear();
                        fieldWasQuoted = false;
                    }
                }
                else
                {
                    currentField.Append(ch);
                }
            }
        }

        if (rawRecords.Count < targetRecordCount && (currentRecord.Count > 0 || currentField.Length > 0 || fieldWasQuoted))
        {
            currentRecord.Add(currentField.ToString());
            rawRecords.Add(currentRecord);
        }

        if (rawRecords.Count == 0)
        {
            return ([], []);
        }

        string[] headers;
        int startRow;
        if (hasHeader)
        {
            headers = rawRecords[0]
                .Select((h, idx) => string.IsNullOrWhiteSpace(h) ? $"col_{idx + 1}" : h.Trim())
                .ToArray();
            startRow = 1;
        }
        else
        {
            var maxWidth = rawRecords.Max(static r => r.Count);
            headers = Enumerable.Range(1, maxWidth).Select(static idx => $"col_{idx}").ToArray();
            startRow = 0;
        }

        var rows = new List<string?[]>(Math.Max(0, rawRecords.Count - startRow));
        for (var r = startRow; r < rawRecords.Count && rows.Count < maxRows; r++)
        {
            var rec = rawRecords[r];
            var arr = new string?[headers.Length];
            for (var c = 0; c < headers.Length; c++)
            {
                var cell = c < rec.Count ? rec[c] : null;
                arr[c] = string.IsNullOrEmpty(cell) ? null : cell;
            }

            rows.Add(arr);
        }

        return (headers, rows);
    }

    /// <summary>
    /// 基于样本行自动推导各源字段的清洗目标列名, SQL 通用数据类型与可空性
    /// </summary>
    /// <param name="headers">源列名数组</param>
    /// <param name="rows">样本行集合</param>
    /// <returns>列推导结果数组</returns>
    private static ImportColumnInference[] InferImportColumns(string[] headers, List<string?[]> rows)
    {
        var result = new ImportColumnInference[headers.Length];
        for (var c = 0; c < headers.Length; c++)
        {
            var nullable = false;
            var nonNullCount = 0;
            var allInt = true;
            var allFloat = true;
            var allBool = true;
            string? sample = null;

            foreach (var row in rows)
            {
                var val = c < row.Length ? row[c] : null;
                if (string.IsNullOrEmpty(val))
                {
                    nullable = true;
                    continue;
                }

                nonNullCount++;
                sample ??= val;
                if (!long.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                {
                    allInt = false;
                }
                if (!double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) || !double.IsFinite(d))
                {
                    allFloat = false;
                }
                if (!bool.TryParse(val, out _))
                {
                    allBool = false;
                }
            }

            var inferredType = nonNullCount == 0
                ? "TEXT"
                : allBool
                    ? "BOOLEAN"
                    : allInt
                        ? "INTEGER"
                        : allFloat
                            ? "DOUBLE PRECISION"
                            : "TEXT";

            result[c] = new ImportColumnInference(
                SourceColumn: headers[c],
                SuggestedTargetColumn: SanitizeIdentifierName(headers[c], c + 1),
                InferredType: inferredType,
                Nullable: nullable || nonNullCount == 0,
                SampleValue: sample);
        }

        return result;
    }

    /// <summary>
    /// 合并用户提交的列映射与自动推导默认映射并记录各列在源行中的下标
    /// </summary>
    /// <param name="sourceHeaders">源列名数组</param>
    /// <param name="rows">源行样本</param>
    /// <param name="requestedMappings">用户自定义映射</param>
    /// <returns>有效导入列映射及源列索引列表</returns>
    private static List<(int SourceIndex, string TargetColumn, string TargetType, bool IsKey)> ResolveEffectiveMappings(
        string[] sourceHeaders,
        List<string?[]> rows,
        ImportColumnMapping[]? requestedMappings)
    {
        var inferred = InferImportColumns(sourceHeaders, rows.Take(DataStudioLimits.MaxImportPreviewRows).ToList());
        var sourceIdxMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < sourceHeaders.Length; i++)
        {
            sourceIdxMap[sourceHeaders[i]] = i;
        }

        var result = new List<(int SourceIndex, string TargetColumn, string TargetType, bool IsKey)>();
        if (requestedMappings is { Length: > 0 })
        {
            foreach (var map in requestedMappings)
            {
                if (map == null || map.Ignore || string.IsNullOrWhiteSpace(map.TargetColumn))
                {
                    continue;
                }
                if (!sourceIdxMap.TryGetValue(map.SourceColumn, out var srcIdx))
                {
                    continue;
                }

                var cleanTarget = map.TargetColumn.Trim();
                DataStudioDriverHelpers.ValidateIdentifier(cleanTarget);
                var targetType = string.IsNullOrWhiteSpace(map.TargetType) ? inferred[srcIdx].InferredType : map.TargetType.Trim();
                result.Add((srcIdx, cleanTarget, targetType, map.IsKey));
            }

            return result;
        }

        for (var i = 0; i < inferred.Length; i++)
        {
            result.Add((i, inferred[i].SuggestedTargetColumn, inferred[i].InferredType, false));
        }

        return result;
    }

    /// <summary>
    /// 当开启自动建表且目标表不存在时按方言生成并执行 CREATE TABLE 语句
    /// </summary>
    /// <param name="conn">已打开连接</param>
    /// <param name="settings">连接配置</param>
    /// <param name="schema">可选模式名</param>
    /// <param name="table">目标表名</param>
    /// <param name="mappings">有效列映射</param>
    /// <param name="timeoutSeconds">超时秒数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>建表任务</returns>
    private static async Task CreateTargetTableForImportAsync(
        DbConnection conn,
        DataStudioConnectionSettings settings,
        string? schema,
        string table,
        List<(int SourceIndex, string TargetColumn, string TargetType, bool IsKey)> mappings,
        int timeoutSeconds,
        CancellationToken ct)
    {
        var quote = AdvancedBrowseAndCrudService.GetIdentifierQuoter(settings.Engine);
        var qualified = AdvancedBrowseAndCrudService.FormatQualifiedTable(settings, schema, table);
        var defs = new List<string>(mappings.Count + 1);
        var keys = new List<string>();

        foreach (var (_, targetCol, rawType, isKey) in mappings)
        {
            var sqlType = MapGenericTypeToDialect(settings.Engine, rawType, isKey);
            defs.Add($"{quote(targetCol)} {sqlType}{(isKey ? " NOT NULL" : string.Empty)}");
            if (isKey)
            {
                keys.Add(quote(targetCol));
            }
        }

        if (keys.Count > 0)
        {
            defs.Add($"PRIMARY KEY ({string.Join(", ", keys)})");
        }

        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandTimeout = timeoutSeconds;
            cmd.CommandText = $"CREATE TABLE IF NOT EXISTS {qualified} ({string.Join(", ", defs)});";
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    /// <summary>
    /// 解析 update 与 upsert 导入模式所需的主键匹配列名集合
    /// </summary>
    /// <param name="engine">目标数据库引擎标识</param>
    /// <param name="mappings">有效列映射</param>
    /// <param name="existingCols">目标表列元数据</param>
    /// <param name="mode">导入模式</param>
    /// <returns>主键匹配目标列名集合</returns>
    private static HashSet<string> ResolveImportKeyColumns(
        string engine,
        List<(int SourceIndex, string TargetColumn, string TargetType, bool IsKey)> mappings,
        TableColumnRichMeta[] existingCols,
        string mode)
    {
        var colComparer = engine == DataStudioEngines.Postgres
            ? StringComparer.Ordinal
            : StringComparer.OrdinalIgnoreCase;
        var keys = mappings
            .Where(static m => m.IsKey)
            .Select(static m => m.TargetColumn)
            .ToHashSet(colComparer);

        if (keys.Count == 0)
        {
            var mappedSet = mappings.Select(static m => m.TargetColumn).ToHashSet(colComparer);
            foreach (var col in existingCols)
            {
                if (col.IsPrimaryKey && mappedSet.Contains(col.Name))
                {
                    keys.Add(col.Name);
                }
            }
        }

        if (mode is "update" or "upsert" && keys.Count == 0)
        {
            throw new DataStudioException(400, "db_import_key_required", $"{mode} 导入模式要求在字段映射中勾选至少一列主键匹配字段");
        }

        return keys;
    }

    /// <summary>
    /// 按引擎方言与四种导入模式(insert, update, upsert, replace)生成单行参数化写入 SQL 模板
    /// </summary>
    /// <param name="engine">引擎标识</param>
    /// <param name="qualifiedTable">目标表全名</param>
    /// <param name="quote">方言标识符转义委托</param>
    /// <param name="mappings">有效列映射</param>
    /// <param name="keyTargets">主键匹配列名集合</param>
    /// <param name="mode">规范化导入模式</param>
    /// <returns>带 @p_m0..@p_mN 参数占位符的 SQL 语句</returns>
    private static string BuildImportRowSql(
        string engine,
        string qualifiedTable,
        Func<string, string> quote,
        List<(int SourceIndex, string TargetColumn, string TargetType, bool IsKey)> mappings,
        HashSet<string> keyTargets,
        string mode)
    {
        if (mode == "update")
        {
            var sets = new List<string>();
            var wheres = new List<string>();
            for (var i = 0; i < mappings.Count; i++)
            {
                var qCol = quote(mappings[i].TargetColumn);
                var p = $"@p_m{i}";
                if (keyTargets.Contains(mappings[i].TargetColumn))
                {
                    wheres.Add($"{qCol} = {p}");
                }
                else
                {
                    sets.Add($"{qCol} = {p}");
                }
            }

            if (sets.Count == 0)
            {
                throw new DataStudioException(400, "db_import_update_no_nonkey", "update 导入模式除了主键列外至少需要包含一列待更新字段");
            }

            return $"UPDATE {qualifiedTable} SET {string.Join(", ", sets)} WHERE {string.Join(" AND ", wheres)};";
        }

        var cols = mappings.Select(m => quote(m.TargetColumn)).ToArray();
        var placeholders = Enumerable.Range(0, mappings.Count).Select(static i => $"@p_m{i}").ToArray();
        var baseInsert = $"INSERT INTO {qualifiedTable} ({string.Join(", ", cols)}) VALUES ({string.Join(", ", placeholders)})";

        if (mode != "upsert")
        {
            return baseInsert + ";";
        }

        var nonKeys = mappings
            .Where(m => !keyTargets.Contains(m.TargetColumn))
            .Select(m => m.TargetColumn)
            .ToArray();

        if (engine == DataStudioEngines.MySql)
        {
            var updates = nonKeys.Length > 0
                ? string.Join(", ", nonKeys.Select(c => $"{quote(c)} = VALUES({quote(c)})"))
                : $"{quote(mappings[0].TargetColumn)} = {quote(mappings[0].TargetColumn)}";
            return $"{baseInsert} ON DUPLICATE KEY UPDATE {updates};";
        }

        var conflictCols = string.Join(", ", mappings.Where(m => keyTargets.Contains(m.TargetColumn)).Select(m => quote(m.TargetColumn)));
        if (nonKeys.Length == 0)
        {
            return $"{baseInsert} ON CONFLICT ({conflictCols}) DO NOTHING;";
        }

        var pgUpdates = string.Join(", ", nonKeys.Select(c => $"{quote(c)} = EXCLUDED.{quote(c)}"));
        return $"{baseInsert} ON CONFLICT ({conflictCols}) DO UPDATE SET {pgUpdates};";
    }

    /// <summary>
    /// 按目标列类型转换单行源字符串数组并执行单条导入 DbCommand
    /// </summary>
    /// <param name="conn">已打开连接</param>
    /// <param name="tx">当前事务</param>
    /// <param name="engine">数据库引擎</param>
    /// <param name="rowSql">参数化导入 SQL</param>
    /// <param name="mappings">列映射列表</param>
    /// <param name="colMetaMap">目标列元数据字典</param>
    /// <param name="sourceRow">单行源数据</param>
    /// <param name="timeoutSeconds">命令超时秒数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步写入完成任务</returns>
    private static async Task ExecuteSingleImportRowAsync(
        DbConnection conn,
        DbTransaction tx,
        string engine,
        string rowSql,
        List<(int SourceIndex, string TargetColumn, string TargetType, bool IsKey)> mappings,
        IReadOnlyDictionary<string, TableColumnRichMeta> colMetaMap,
        string?[] sourceRow,
        int timeoutSeconds,
        CancellationToken ct)
    {
        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandTimeout = timeoutSeconds;
            cmd.CommandText = rowSql;

            for (var i = 0; i < mappings.Count; i++)
            {
                var (srcIdx, targetCol, fallbackType, _) = mappings[i];
                var rawCell = srcIdx < sourceRow.Length ? sourceRow[srcIdx] : null;
                var declaredType = colMetaMap.TryGetValue(targetCol, out var meta) ? meta.DataType : fallbackType;
                var coerced = CoerceImportStringForColumn(rawCell, declaredType, engine);
                DataStudioDriverHelpers.AddParameter(cmd, $"@p_m{i}", coerced);
            }

            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    /// <summary>
    /// 将导入源字符串单元格按目标列类型与数据库方言转换为强类型参数对象
    /// </summary>
    /// <param name="rawCell">源文本单元格</param>
    /// <param name="declaredType">目标列类型</param>
    /// <param name="engine">数据库引擎</param>
    /// <returns>数据库参数对象或 null</returns>
    private static object? CoerceImportStringForColumn(string? rawCell, string? declaredType, string engine)
    {
        if (rawCell == null)
        {
            return null;
        }

        var lower = declaredType?.Trim().ToLowerInvariant() ?? "text";
        if (lower.Contains("char", StringComparison.Ordinal) ||
            lower.Contains("text", StringComparison.Ordinal) ||
            lower.Contains("clob", StringComparison.Ordinal))
        {
            return rawCell;
        }
        if (string.IsNullOrWhiteSpace(rawCell))
        {
            return null;
        }
        if (lower.StartsWith("bool", StringComparison.Ordinal) || lower == "tinyint(1)")
        {
            if (bool.TryParse(rawCell, out var b))
            {
                return b;
            }
            if (rawCell is "1" or "t" or "yes")
            {
                return true;
            }
            if (rawCell is "0" or "f" or "no")
            {
                return false;
            }
        }
        if (lower.Contains("int", StringComparison.Ordinal) || lower.Contains("serial", StringComparison.Ordinal))
        {
            return long.Parse(rawCell, NumberStyles.Integer, CultureInfo.InvariantCulture);
        }
        if (lower.Contains("numeric", StringComparison.Ordinal) || lower.Contains("decimal", StringComparison.Ordinal))
        {
            return decimal.Parse(rawCell, NumberStyles.Number, CultureInfo.InvariantCulture);
        }
        if (lower.Contains("float", StringComparison.Ordinal) || lower.Contains("double", StringComparison.Ordinal) || lower.Contains("real", StringComparison.Ordinal))
        {
            return double.Parse(rawCell, NumberStyles.Float, CultureInfo.InvariantCulture);
        }
        if (lower == "uuid")
        {
            return Guid.Parse(rawCell);
        }
        if (engine == DataStudioEngines.Postgres)
        {
            if (lower == "date" && DateOnly.TryParse(rawCell, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            {
                return d;
            }
            if (lower.StartsWith("timestamp", StringComparison.Ordinal) &&
                DateTimeOffset.TryParse(rawCell, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dto))
            {
                return lower.Contains("with time zone", StringComparison.Ordinal) || lower == "timestamptz"
                    ? dto.UtcDateTime
                    : DateTime.SpecifyKind(dto.DateTime, DateTimeKind.Unspecified);
            }
        }

        return rawCell;
    }

    /// <summary>
    /// 按目标表外键引用依赖进行拓扑排序, 输出父表在前子表在后的确定性同步序列
    /// </summary>
    /// <param name="engine">目标数据库引擎标识</param>
    /// <param name="plans">待排序的单表同步执行计划集合</param>
    /// <returns>按外键父到子顺序排列的同步计划列表</returns>
    private static List<(string TargetTable, string[] CommonCols, int PkCount, List<SyncRowAction> Actions)> SortSyncPlansTopologically(
        string engine,
        List<(string TargetTable, string[] CommonCols, int PkCount, List<SyncRowAction> Actions, string[] ParentTables)> plans)
    {
        var count = plans.Count;
        if (count <= 1)
        {
            return plans.Select(static p => (p.TargetTable, p.CommonCols, p.PkCount, p.Actions)).ToList();
        }

        var tableComparer = engine == DataStudioEngines.Postgres
            ? StringComparer.Ordinal
            : StringComparer.OrdinalIgnoreCase;
        var indexByTable = new Dictionary<string, int>(count, tableComparer);
        for (var i = 0; i < count; i++)
        {
            indexByTable.TryAdd(plans[i].TargetTable, i);
        }

        var indegree = new int[count];
        var dependents = new List<int>[count];
        for (var i = 0; i < count; i++)
        {
            dependents[i] = [];
        }

        for (var childIdx = 0; childIdx < count; childIdx++)
        {
            foreach (var parentName in plans[childIdx].ParentTables)
            {
                if (indexByTable.TryGetValue(parentName, out var parentIdx) && parentIdx != childIdx)
                {
                    dependents[parentIdx].Add(childIdx);
                    indegree[childIdx]++;
                }
            }
        }

        var ready = new SortedSet<int>();
        for (var i = 0; i < count; i++)
        {
            if (indegree[i] == 0)
            {
                ready.Add(i);
            }
        }

        var orderedIndices = new List<int>(count);
        var visited = new bool[count];
        while (ready.Count > 0)
        {
            var next = ready.Min;
            ready.Remove(next);
            visited[next] = true;
            orderedIndices.Add(next);

            foreach (var dep in dependents[next])
            {
                indegree[dep]--;
                if (indegree[dep] == 0 && !visited[dep])
                {
                    ready.Add(dep);
                }
            }
        }

        for (var i = 0; i < count; i++)
        {
            if (!visited[i])
            {
                orderedIndices.Add(i);
            }
        }

        var result = new List<(string TargetTable, string[] CommonCols, int PkCount, List<SyncRowAction> Actions)>(count);
        foreach (var idx in orderedIndices)
        {
            var item = plans[idx];
            result.Add((item.TargetTable, item.CommonCols, item.PkCount, item.Actions));
        }

        return result;
    }

    /// <summary>
    /// 使用有限状态机从 TextReader 流式切分顶层分号分隔的 SQL 语句, 支持块注释, 引号转义, PostgreSQL 美元引号与触发器例程 BEGIN...END 复合块
    /// </summary>
    /// <param name="reader">SQL 字符流读取器</param>
    /// <param name="engine">目标数据库引擎标识, 用于决定引号内反斜杠转义语义</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>逐条产出的非空 SQL 语句异步序列</returns>
    private static async IAsyncEnumerable<string> StreamSqlStatementsAsync(
        TextReader reader,
        string engine,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var sb = new StringBuilder(1024);
        var wordBuf = new StringBuilder(32);
        var wordPrecededByDot = false;
        var lastSigChar = '\0';
        var tracker = new SqlStatementClassifier.CompoundBlockTracker();
        var hasCode = false;
        var mode = 0; // 0: normal, 1: line comment, 2: block comment, 3: quote, 4: bracket, 5: dollar quote
        var activeQuote = '\0';
        var dollarTag = string.Empty;
        var pending = new StringBuilder(8192);
        var readBuf = new char[8192];
        var pos = 0;
        var eof = false;
        var allowBackslashEscape = engine == DataStudioEngines.MySql;

        void FlushCurrentWord()
        {
            if (wordBuf.Length == 0)
            {
                return;
            }

            tracker.OnWord(wordBuf.ToString(), wordPrecededByDot);
            wordBuf.Clear();
            wordPrecededByDot = false;
            lastSigChar = 'W';
        }

        while (!eof || pos < pending.Length)
        {
            if (pos >= 4096)
            {
                pending.Remove(0, pos);
                pos = 0;
            }

            if (!eof && (pending.Length - pos) < 128)
            {
                if (pos > 0)
                {
                    pending.Remove(0, pos);
                    pos = 0;
                }

                var n = await reader.ReadAsync(readBuf.AsMemory(), ct);
                if (n == 0)
                {
                    eof = true;
                }
                else
                {
                    pending.Append(readBuf, 0, n);
                }
            }

            var remaining = pending.Length - pos;
            if (remaining <= 0)
            {
                break;
            }

            var ch = pending[pos];
            var next = remaining > 1 ? pending[pos + 1] : '\0';

            if (mode == 1)
            {
                pos++;
                sb.Append(ch);
                if (ch == '\n')
                {
                    mode = 0;
                }
                continue;
            }

            if (mode == 2)
            {
                if (ch == '*' && next == '/')
                {
                    pos += 2;
                    sb.Append("*/");
                    mode = 0;
                }
                else
                {
                    pos++;
                    sb.Append(ch);
                }
                continue;
            }

            if (mode == 3)
            {
                if (allowBackslashEscape && ch == '\\' && activeQuote is '\'' or '"' && remaining >= 2)
                {
                    sb.Append(ch).Append(next);
                    pos += 2;
                    continue;
                }
                if (ch == activeQuote)
                {
                    if (next == activeQuote)
                    {
                        sb.Append(ch).Append(next);
                        pos += 2;
                        continue;
                    }

                    sb.Append(ch);
                    pos++;
                    mode = 0;
                    continue;
                }

                sb.Append(ch);
                pos++;
                continue;
            }

            if (mode == 4)
            {
                if (ch == ']')
                {
                    if (next == ']')
                    {
                        sb.Append("]]");
                        pos += 2;
                        continue;
                    }

                    sb.Append(']');
                    pos++;
                    mode = 0;
                    continue;
                }

                sb.Append(ch);
                pos++;
                continue;
            }

            if (mode == 5)
            {
                if (ch == '$' && remaining >= dollarTag.Length && MatchesPrefix(pending, pos, dollarTag))
                {
                    sb.Append(dollarTag);
                    pos += dollarTag.Length;
                    mode = 0;
                    continue;
                }

                sb.Append(ch);
                pos++;
                continue;
            }

            if (wordBuf.Length > 0 && (char.IsLetterOrDigit(ch) || ch == '_'))
            {
                if (wordBuf.Length < 32)
                {
                    wordBuf.Append(char.ToUpperInvariant(ch));
                }
                else if (wordBuf.Length == 32)
                {
                    wordBuf.Append('X');
                }

                hasCode = true;
                sb.Append(ch);
                pos++;
                continue;
            }

            if (wordBuf.Length == 0 && (char.IsLetter(ch) || ch == '_'))
            {
                wordPrecededByDot = lastSigChar == '.';
                wordBuf.Append(char.ToUpperInvariant(ch));
                hasCode = true;
                sb.Append(ch);
                pos++;
                continue;
            }

            FlushCurrentWord();

            if (char.IsWhiteSpace(ch))
            {
                sb.Append(ch);
                pos++;
                continue;
            }

            if ((ch == '-' && next == '-') || ch == '#')
            {
                var len = ch == '#' ? 1 : 2;
                for (var k = 0; k < len; k++)
                {
                    sb.Append(pending[pos + k]);
                }

                pos += len;
                mode = 1;
                continue;
            }

            if (ch == '/' && next == '*')
            {
                sb.Append("/*");
                pos += 2;
                mode = 2;
                continue;
            }

            if (ch is '\'' or '"' or '`')
            {
                tracker.OnSymbol(ch);
                lastSigChar = ch;
                activeQuote = ch;
                hasCode = true;
                sb.Append(ch);
                pos++;
                mode = 3;
                continue;
            }

            if (ch == '[')
            {
                tracker.OnSymbol(ch);
                lastSigChar = ']';
                hasCode = true;
                sb.Append(ch);
                pos++;
                mode = 4;
                continue;
            }

            if (ch == '$' && TryMatchDollarTag(pending, pos, out var detectedTag))
            {
                tracker.OnSymbol(ch);
                lastSigChar = '$';
                dollarTag = detectedTag;
                hasCode = true;
                sb.Append(dollarTag);
                pos += dollarTag.Length;
                mode = 5;
                continue;
            }

            if (ch == ';')
            {
                tracker.OnSymbol(';');
                pos++;
                if (tracker.IsInsideBlock)
                {
                    lastSigChar = ';';
                    sb.Append(';');
                    continue;
                }

                if (hasCode)
                {
                    var stmt = sb.ToString().Trim();
                    if (stmt.Length > 0)
                    {
                        yield return stmt;
                    }
                }

                sb.Clear();
                tracker.Reset();
                lastSigChar = '\0';
                hasCode = false;
                continue;
            }

            tracker.OnSymbol(ch);
            lastSigChar = ch;
            hasCode = true;
            sb.Append(ch);
            pos++;
        }

        FlushCurrentWord();

        if (hasCode)
        {
            var tail = sb.ToString().Trim();
            if (tail.Length > 0)
            {
                yield return tail;
            }
        }
    }

    /// <summary>
    /// 检查字符缓冲区指定偏移处是否匹配给定的美元引号标签前缀
    /// </summary>
    /// <param name="buffer">待检缓冲区</param>
    /// <param name="offset">当前读取游标偏移</param>
    /// <param name="prefix">美元标签</param>
    /// <returns>完全匹配时返回 true</returns>
    private static bool MatchesPrefix(StringBuilder buffer, int offset, string prefix)
    {
        if (buffer.Length - offset < prefix.Length)
        {
            return false;
        }

        for (var i = 0; i < prefix.Length; i++)
        {
            if (buffer[offset + i] != prefix[i])
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 尝试从缓冲区指定偏移美元符号处解析合法的 PostgreSQL 美元引号标签如 $$ 或 $fn$
    /// </summary>
    /// <param name="buffer">流式字符缓冲区</param>
    /// <param name="offset">当前读取游标偏移</param>
    /// <param name="tag">解析出的标签</param>
    /// <returns>命中合法美元引号标签时返回 true</returns>
    private static bool TryMatchDollarTag(StringBuilder buffer, int offset, out string tag)
    {
        tag = string.Empty;
        var remaining = buffer.Length - offset;
        if (remaining < 2 || buffer[offset] != '$')
        {
            return false;
        }
        if (buffer[offset + 1] == '$')
        {
            tag = "$$";
            return true;
        }
        if (!(char.IsLetter(buffer[offset + 1]) || buffer[offset + 1] == '_'))
        {
            return false;
        }

        var idx = 2;
        while (idx < remaining && idx < 64 && (char.IsLetterOrDigit(buffer[offset + idx]) || buffer[offset + idx] == '_'))
        {
            idx++;
        }

        if (idx < remaining && buffer[offset + idx] == '$')
        {
            var chars = new char[idx + 1];
            buffer.CopyTo(offset, chars, 0, idx + 1);
            tag = new string(chars);
            return true;
        }

        return false;
    }

    /// <summary>
    /// 校验系统文件授权令牌并返回安全校验后的单文件 FileInfo, 拒绝目录, 符号链接与系统保护数据库文件
    /// </summary>
    /// <param name="token">文件授权令牌</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>受信任的本地单文件信息</returns>
    private async Task<FileInfo> ResolveAuthorizedFileAsync(string token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 4096 ||
            token.IndexOfAny(['/', '\\', '\0', '\r', '\n']) >= 0 || token is "." or "..")
        {
            throw new DataStudioException(400, "grant_required", "请通过系统文件选择器授权目标文件");
        }

        var grant = await sdk.ResolveFileGrantPathAsync(token, ct);
        if (grant.IsDirectory || !Path.IsPathFullyQualified(grant.Path))
        {
            throw new DataStudioException(403, "grant_invalid", "文件授权无效, 请选择单个普通文件");
        }

        var fullPath = Path.GetFullPath(grant.Path);
        var info = new FileInfo(fullPath);
        var lowerName = info.Name.ToLowerInvariant();
        if (!info.Exists || info.LinkTarget != null ||
            lowerName is "db-studio.db" or "local-file-index.db" ||
            lowerName.StartsWith("os_", StringComparison.Ordinal))
        {
            throw new DataStudioException(403, "grant_protected", "所选文件不存在或受系统安全策略保护");
        }

        return info;
    }

    /// <summary>
    /// 将已格式化单元格标量零反射写入 Utf8JsonWriter
    /// </summary>
    /// <param name="writer">JSON 写入器</param>
    /// <param name="formattedValue">经 FormatCellValue 处理的标量</param>
    private static void WriteFormattedJsonScalar(Utf8JsonWriter writer, object? formattedValue)
    {
        switch (formattedValue)
        {
            case null:
                writer.WriteNullValue();
                break;
            case bool b:
                writer.WriteBooleanValue(b);
                break;
            case int i:
                writer.WriteNumberValue(i);
                break;
            case long l:
                writer.WriteNumberValue(l);
                break;
            case double d when double.IsFinite(d):
                writer.WriteNumberValue(d);
                break;
            case string s:
                writer.WriteStringValue(s);
                break;
            default:
                writer.WriteStringValue(Convert.ToString(formattedValue, CultureInfo.InvariantCulture) ?? string.Empty);
                break;
        }
    }

    /// <summary>
    /// 按目标数据库方言格式化 SQL Dump 中的 INSERT 字段字面量
    /// </summary>
    /// <param name="engine">引擎标识</param>
    /// <param name="raw">原始数据库字段值</param>
    /// <returns>安全转义的 SQL 字面量</returns>
    private static string FormatDialectSqlLiteral(string engine, object raw)
    {
        switch (raw)
        {
            case bool b:
                return engine == DataStudioEngines.Sqlite ? (b ? "1" : "0") : (b ? "TRUE" : "FALSE");
            case byte or sbyte or short or ushort or int or uint or long or ulong or decimal:
                return Convert.ToString(raw, CultureInfo.InvariantCulture) ?? "0";
            case float f when float.IsFinite(f):
                return f.ToString(CultureInfo.InvariantCulture);
            case double d when double.IsFinite(d):
                return d.ToString(CultureInfo.InvariantCulture);
            case byte[] bytes:
                return engine == DataStudioEngines.Postgres
                    ? $"'\\x{Convert.ToHexStringLower(bytes)}'"
                    : $"X'{Convert.ToHexString(bytes)}'";
            case ReadOnlyMemory<byte> mem:
                return engine == DataStudioEngines.Postgres
                    ? $"'\\x{Convert.ToHexStringLower(mem.Span)}'"
                    : $"X'{Convert.ToHexString(mem.Span)}'";
            case DateTime dt:
            {
                var norm = dt.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(dt, DateTimeKind.Utc) : dt.ToUniversalTime();
                return $"'{norm.ToString("yyyy-MM-dd HH:mm:ss.ffffff", CultureInfo.InvariantCulture)}'";
            }
            case DateTimeOffset dto:
                return $"'{dto.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)}'";
            default:
            {
                var text = Convert.ToString(raw, CultureInfo.InvariantCulture) ?? string.Empty;
                var escaped = text.Replace("'", "''", StringComparison.Ordinal);
                if (engine == DataStudioEngines.MySql)
                {
                    escaped = escaped.Replace("\\", "\\\\", StringComparison.Ordinal);
                }

                return $"'{escaped}'";
            }
        }
    }

    /// <summary>
    /// 向 ZipArchive 写入 UTF-8 无 BOM 的 XML 条目
    /// </summary>
    /// <param name="archive">ZIP 归档</param>
    /// <param name="entryPath">内部路径</param>
    /// <param name="xmlContent">XML 正文</param>
    private static void WriteZipXmlEntry(ZipArchive archive, string entryPath, string xmlContent)
    {
        var entry = archive.CreateEntry(entryPath, CompressionLevel.Fastest);
        using (var stream = entry.Open())
        {
            using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
            {
                writer.Write(xmlContent);
            }
        }
    }

    /// <summary>
    /// 生成 OpenXML [Content_Types].xml 内容
    /// </summary>
    /// <param name="sheetCount">工作表数量</param>
    /// <returns>XML 文本</returns>
    private static string BuildXlsxContentTypesXml(int sheetCount)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
        sb.AppendLine("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">");
        sb.AppendLine("  <Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>");
        sb.AppendLine("  <Default Extension=\"xml\" ContentType=\"application/xml\"/>");
        sb.AppendLine("  <Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>");
        sb.AppendLine("  <Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>");
        for (var i = 1; i <= sheetCount; i++)
        {
            sb.AppendLine($"  <Override PartName=\"/xl/worksheets/sheet{i}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
        }

        sb.AppendLine("</Types>");
        return sb.ToString();
    }

    /// <summary>
    /// 生成 OpenXML xl/workbook.xml 内容
    /// </summary>
    /// <param name="sheets">工作表列表</param>
    /// <returns>XML 文本</returns>
    private static string BuildXlsxWorkbookXml(List<XlsxSheetBuffer> sheets)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
        sb.AppendLine("<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">");
        sb.AppendLine("  <sheets>");
        for (var i = 0; i < sheets.Count; i++)
        {
            var escapedName = SecurityElement.Escape(sheets[i].SheetName) ?? $"Sheet{i + 1}";
            sb.AppendLine($"    <sheet name=\"{escapedName}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>");
        }

        sb.AppendLine("  </sheets>");
        sb.AppendLine("</workbook>");
        return sb.ToString();
    }

    /// <summary>
    /// 生成 OpenXML xl/_rels/workbook.xml.rels 关系描述 XML
    /// </summary>
    /// <param name="sheetCount">工作表数量</param>
    /// <returns>XML 文本</returns>
    private static string BuildXlsxWorkbookRelsXml(int sheetCount)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
        sb.AppendLine("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
        for (var i = 1; i <= sheetCount; i++)
        {
            sb.AppendLine($"  <Relationship Id=\"rId{i}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{i}.xml\"/>");
        }

        sb.AppendLine($"  <Relationship Id=\"rId{sheetCount + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>");
        sb.AppendLine("</Relationships>");
        return sb.ToString();
    }

    /// <summary>
    /// 生成单张 OpenXML 工作表 xl/worksheets/sheetN.xml 内容
    /// </summary>
    /// <param name="sheet">工作表数据缓冲</param>
    /// <param name="includeHeaders">是否输出首行加粗列头</param>
    /// <returns>XML 文本</returns>
    private static string BuildXlsxWorksheetXml(XlsxSheetBuffer sheet, bool includeHeaders)
    {
        var sb = new StringBuilder(4096);
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
        sb.AppendLine("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");
        sb.AppendLine("  <sheetData>");

        var excelRow = 0;
        if (includeHeaders && sheet.Headers.Length > 0)
        {
            excelRow++;
            sb.Append($"    <row r=\"{excelRow}\">");
            for (var c = 0; c < sheet.Headers.Length; c++)
            {
                var cellRef = GetExcelColumnName(c) + excelRow.ToString(CultureInfo.InvariantCulture);
                var safeText = SanitizeXmlText(sheet.Headers[c]);
                sb.Append($"<c r=\"{cellRef}\" s=\"1\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{safeText}</t></is></c>");
            }

            sb.AppendLine("</row>");
        }

        foreach (var row in sheet.Rows)
        {
            excelRow++;
            sb.Append($"    <row r=\"{excelRow}\">");
            for (var c = 0; c < row.Length; c++)
            {
                var val = row[c];
                if (val == null)
                {
                    continue;
                }

                var cellRef = GetExcelColumnName(c) + excelRow.ToString(CultureInfo.InvariantCulture);
                switch (val)
                {
                    case bool b:
                        sb.Append($"<c r=\"{cellRef}\" t=\"b\"><v>{(b ? "1" : "0")}</v></c>");
                        break;
                    case int or long:
                        sb.Append($"<c r=\"{cellRef}\"><v>{Convert.ToString(val, CultureInfo.InvariantCulture)}</v></c>");
                        break;
                    case double d when double.IsFinite(d):
                        sb.Append($"<c r=\"{cellRef}\"><v>{d.ToString(CultureInfo.InvariantCulture)}</v></c>");
                        break;
                    default:
                    {
                        var safe = SanitizeXmlText(Convert.ToString(val, CultureInfo.InvariantCulture) ?? string.Empty);
                        sb.Append($"<c r=\"{cellRef}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{safe}</t></is></c>");
                        break;
                    }
                }
            }

            sb.AppendLine("</row>");
        }

        sb.AppendLine("  </sheetData>");
        sb.AppendLine("</worksheet>");
        return sb.ToString();
    }

    /// <summary>
    /// 将从 0 开始的列索引转换为 Excel 列字母如 A, Z, AA
    /// </summary>
    /// <param name="columnIndex">从 0 开始的列序号</param>
    /// <returns>大写字母列标</returns>
    private static string GetExcelColumnName(int columnIndex)
    {
        var dividend = columnIndex + 1;
        var name = string.Empty;
        while (dividend > 0)
        {
            var modulo = (dividend - 1) % 26;
            name = (char)('A' + modulo) + name;
            dividend = (dividend - modulo) / 26;
        }

        return name;
    }

    /// <summary>
    /// 剥离 XML 1.0 非法控制字符并执行实体转义以确保 Excel 可无报错打开文档
    /// </summary>
    /// <param name="raw">原始单元格字符串</param>
    /// <returns>合法 XML 文本</returns>
    private static string SanitizeXmlText(string raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw)
        {
            if (ch is '\t' or '\n' or '\r' || ch >= 0x20)
            {
                sb.Append(ch);
            }
        }

        return SecurityElement.Escape(sb.ToString()) ?? string.Empty;
    }

    /// <summary>
    /// 规范化导出格式名称并拒绝未知格式
    /// </summary>
    /// <param name="format">请求的格式</param>
    /// <returns>标准小写格式名</returns>
    private static string NormalizeExportFormat(string? format) =>
        format?.Trim().ToLowerInvariant() switch
        {
            null or "" or "csv" => "csv",
            "tsv" => "tsv",
            "json" => "json",
            "ndjson" or "jsonl" => "ndjson",
            "sql" => "sql",
            "markdown" or "md" => "markdown",
            "xlsx" or "excel" => "xlsx",
            _ => throw new DataStudioException(400, "db_export_format_invalid", $"不支持的导出格式: {format}"),
        };

    /// <summary>
    /// 规范化导入格式名称
    /// </summary>
    /// <param name="format">请求的导入格式</param>
    /// <returns>标准小写导入格式名</returns>
    private static string NormalizeImportFormat(string? format) =>
        format?.Trim().ToLowerInvariant() switch
        {
            "csv" => "csv",
            "tsv" => "tsv",
            "json" => "json",
            "ndjson" or "jsonl" => "ndjson",
            _ => throw new DataStudioException(400, "db_import_format_invalid", $"不支持的导入格式: {format}"),
        };

    /// <summary>
    /// 规范化导入写入模式名称
    /// </summary>
    /// <param name="mode">请求的导入模式</param>
    /// <returns>标准模式名 insert, update, upsert 或 replace</returns>
    private static string NormalizeImportMode(string? mode) =>
        mode?.Trim().ToLowerInvariant() switch
        {
            null or "" or "insert" or "append" => "insert",
            "update" => "update",
            "upsert" => "upsert",
            "replace" or "overwrite" => "replace",
            _ => throw new DataStudioException(400, "db_import_mode_invalid", $"不支持的导入模式: {mode}"),
        };

    /// <summary>
    /// 提取导出请求中的有序目标表名列表并校验标识符
    /// </summary>
    /// <param name="input">导出请求</param>
    /// <returns>去重后的目标表名列表</returns>
    private static List<string> ResolveExportTargetTables(DataExportInput input)
    {
        var list = new List<string>();
        if (input.Tables is { Length: > 0 })
        {
            foreach (var t in input.Tables)
            {
                if (!string.IsNullOrWhiteSpace(t))
                {
                    var clean = t.Trim();
                    DataStudioDriverHelpers.ValidateIdentifier(clean);
                    if (!list.Contains(clean, StringComparer.Ordinal))
                    {
                        list.Add(clean);
                    }
                }
            }
        }
        else if (!string.IsNullOrWhiteSpace(input.Table))
        {
            var clean = input.Table.Trim();
            DataStudioDriverHelpers.ValidateIdentifier(clean);
            list.Add(clean);
        }

        return list;
    }

    /// <summary>
    /// 将通用推导 SQL 类型映射为具体数据库引擎支持自动建表与主键索引的方言类型
    /// </summary>
    /// <param name="engine">引擎标识</param>
    /// <param name="genericType">通用类型名称</param>
    /// <param name="isKey">是否为主键列</param>
    /// <returns>方言列类型文本</returns>
    private static string MapGenericTypeToDialect(string engine, string genericType, bool isKey)
    {
        var upper = genericType.Trim().ToUpperInvariant();
        if (engine == DataStudioEngines.MySql)
        {
            return upper switch
            {
                "INTEGER" or "INT" or "BIGINT" => "BIGINT",
                "DOUBLE PRECISION" or "REAL" or "FLOAT" or "DOUBLE" => "DOUBLE",
                "BOOLEAN" or "BOOL" => "TINYINT(1)",
                "TEXT" when isKey => "VARCHAR(255)",
                "TEXT" => "LONGTEXT",
                _ => isKey && upper.Contains("TEXT", StringComparison.Ordinal) ? "VARCHAR(255)" : genericType.Trim(),
            };
        }

        if (engine == DataStudioEngines.Postgres)
        {
            return upper switch
            {
                "INTEGER" or "BIGINT" => "BIGINT",
                "DOUBLE PRECISION" or "REAL" or "DOUBLE" => "DOUBLE PRECISION",
                "BOOLEAN" or "BOOL" => "BOOLEAN",
                "TEXT" => "TEXT",
                _ => genericType.Trim(),
            };
        }

        return upper switch
        {
            "INTEGER" or "INT" or "BIGINT" => "INTEGER",
            "DOUBLE PRECISION" or "REAL" or "DOUBLE" or "FLOAT" => "REAL",
            "BOOLEAN" or "BOOL" => "INTEGER",
            _ => "TEXT",
        };
    }

    /// <summary>
    /// 按 RFC 4180 或 TSV 规则转义单个文本字段
    /// </summary>
    /// <param name="value">字段文本</param>
    /// <param name="delimiter">分隔字符</param>
    /// <param name="isTsv">是否为 TSV 模式</param>
    /// <returns>转义后的输出字段</returns>
    private static string FormatDelimitedField(string value, char delimiter, bool isTsv)
    {
        if (isTsv && !value.Contains('"', StringComparison.Ordinal))
        {
            return value
                .Replace("\t", "    ", StringComparison.Ordinal)
                .Replace("\r", " ", StringComparison.Ordinal)
                .Replace("\n", " ", StringComparison.Ordinal);
        }

        if (value.Contains(delimiter, StringComparison.Ordinal) ||
            value.Contains('"', StringComparison.Ordinal) ||
            value.Contains('\n', StringComparison.Ordinal) ||
            value.Contains('\r', StringComparison.Ordinal))
        {
            return $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        }

        return value;
    }

    /// <summary>
    /// 转义 Markdown 表格单元格中的竖线与换行符
    /// </summary>
    /// <param name="raw">原始单元格文本</param>
    /// <returns>安全的 Markdown 表格单元格</returns>
    private static string EscapeMarkdownCell(string raw) =>
        raw.Replace("|", "\\|", StringComparison.Ordinal)
            .Replace("\r\n", "<br>", StringComparison.Ordinal)
            .Replace("\n", "<br>", StringComparison.Ordinal)
            .Replace("\r", "<br>", StringComparison.Ordinal);

    /// <summary>
    /// 将 JsonElement 提取为可空字符串以供导入类型推导与写入绑定使用
    /// </summary>
    /// <param name="elem">JSON 元素</param>
    /// <returns>字符串表示或 null</returns>
    private static string? JsonElementToNullableString(JsonElement elem) =>
        elem.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            JsonValueKind.String => elem.GetString(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => elem.GetRawText(),
        };

    /// <summary>
    /// 清洗外部文件表头名称为合法安全的 SQL 列标识符
    /// </summary>
    /// <param name="raw">原始表头</param>
    /// <param name="fallbackIndex">空表头回退序号</param>
    /// <returns>清洗后的列名</returns>
    private static string SanitizeIdentifierName(string? raw, int fallbackIndex)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return $"col_{fallbackIndex}";
        }

        var sb = new StringBuilder();
        foreach (var ch in raw.Trim())
        {
            if (char.IsLetterOrDigit(ch) || ch == '_')
            {
                sb.Append(ch);
            }
            else if (char.IsWhiteSpace(ch) || ch is '-' or '.')
            {
                sb.Append('_');
            }
        }

        var clean = sb.ToString().Trim('_');
        if (clean.Length == 0)
        {
            return $"col_{fallbackIndex}";
        }
        if (char.IsDigit(clean[0]))
        {
            return "c_" + clean;
        }

        return clean;
    }

    /// <summary>
    /// 清洗下载文件名中的危险路径字符
    /// </summary>
    /// <param name="raw">原始名称</param>
    /// <returns>安全的文件主名</returns>
    private static string SanitizeFileName(string raw)
    {
        var sb = new StringBuilder();
        foreach (var ch in raw.Trim())
        {
            if (char.IsLetterOrDigit(ch) || ch is '_' or '-')
            {
                sb.Append(ch);
            }
            else
            {
                sb.Append('_');
            }
        }

        return sb.Length == 0 ? "export" : sb.ToString();
    }

    /// <summary>
    /// 执行一条不返回结果集的控制命令如 SAVEPOINT 或 USE
    /// </summary>
    /// <param name="conn">数据库连接</param>
    /// <param name="tx">可选当前事务</param>
    /// <param name="sql">命令文本</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步完成任务</returns>
    private static async Task ExecuteSimpleNonQueryAsync(
        DbConnection conn,
        DbTransaction? tx,
        string sql,
        CancellationToken ct)
    {
        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = sql;
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    /// <summary>
    /// 安静回滚失败的数据库事务
    /// </summary>
    /// <param name="tx">待回滚事务</param>
    /// <returns>回滚完成任务</returns>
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
}
