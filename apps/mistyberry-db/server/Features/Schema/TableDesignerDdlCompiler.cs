using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MistyBerry.AppSdk;
using MistyBerry.DataStudio.Drivers;

namespace MistyBerry.DataStudio;

/// <summary>
/// 提供跨 PostgreSQL, MySQL 与 SQLite 三引擎的可视化表设计器 DDL 编译器, SQLite 事务表重建迁移器, 字段物理重排与表运维工具
/// </summary>
/// <param name="studio">连接档案解析中心</param>
/// <param name="sdk">内核审计与能力客户端</param>
internal sealed class TableDesignerDdlCompiler(Studio studio, IMistyBerryKernelSdkClient sdk)
{
    /// <summary>
    /// 编译或执行表设计器新建表与已有表差量修改请求 (自动处理 SQLite 表重建迁移)
    /// </summary>
    /// <param name="owner">当前桌面账号标识</param>
    /// <param name="request">表设计器保存请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>编译生成的 DDL 语句, 重建标记与执行结果</returns>
    public async Task<TableDesignerSaveResponse> SaveTableAsync(
        long owner,
        TableDesignerSaveRequest request,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request.Draft);
        var draftTableName = request.Draft.EffectiveName;
        DataStudioDriverHelpers.ValidateIdentifier(draftTableName);
        if (request.Draft.Columns is null || request.Draft.Columns.Length == 0)
        {
            throw new DataStudioException(400, "db_table_columns_empty", "数据表至少需要定义一个字段");
        }

        var targetDbOverride = request.Database ?? request.Draft.Database;
        var targetSchemaInput = request.Schema ?? request.Draft.Schema;
        var settings = await SchemaConnectionHelper.ResolveRelationalAsync(
            studio,
            owner,
            request.ConnectionId,
            request.SqliteFilePath,
            targetDbOverride,
            ct);

        var (effectiveDb, effectiveSchema) = SchemaConnectionHelper.ResolveNamespace(
            settings,
            targetDbOverride,
            targetSchemaInput);
        var execSettings = settings.Engine is DataStudioEngines.Postgres or DataStudioEngines.MySql
            ? settings with { Database = effectiveDb }
            : settings;

        var normalizedDraft = request.Draft with
        {
            Database = effectiveDb,
            Schema = effectiveSchema,
            Name = draftTableName,
            TableName = draftTableName,
        };

        string[] statements;
        var requiresRebuild = false;

        if (request.IsNewTable)
        {
            statements = CompileCreateStatements(settings.Engine, normalizedDraft);
        }
        else
        {
            var original = request.Original;
            if (original is null)
            {
                var lookupName = !string.IsNullOrWhiteSpace(request.Draft.OriginalTableName)
                    ? request.Draft.OriginalTableName.Trim()
                    : draftTableName;
                original = await CatalogExplorerService.InspectTableAstCoreAsync(
                    execSettings,
                    effectiveDb,
                    effectiveSchema,
                    lookupName,
                    ct);
            }
            else
            {
                var origName = original.EffectiveName;
                original = original with
                {
                    Database = effectiveDb,
                    Schema = string.IsNullOrWhiteSpace(original.Schema) ? effectiveSchema : original.Schema.Trim(),
                    Name = origName,
                    TableName = origName,
                };
            }

            string? pgPkName = null;
            if (settings.Engine == DataStudioEngines.Postgres)
            {
                pgPkName = await TryLookupPostgresPrimaryKeyNameAsync(execSettings, original.Schema ?? effectiveSchema, original.EffectiveName, ct);
            }

            (statements, requiresRebuild) = CompileDeltaStatements(settings.Engine, original, normalizedDraft, pgPkName);
        }

        var warnings = requiresRebuild
            ? new[] { "SQLite 将通过原子事务临时表重建完成本次结构与数据迁移" }
            : Array.Empty<string>();
        var sqlText = SchemaConnectionHelper.JoinSqlStatements(statements);
        if (request.PreviewOnly)
        {
            var previewMsg = statements.Length == 0
                ? "未检测到表结构差异"
                : requiresRebuild
                    ? "已生成 SQLite 事务性表重建迁移脚本预览"
                    : "已生成表结构变更 SQL 预览";
            return new TableDesignerSaveResponse(
                Executed: false,
                RequiresSqliteRebuild: requiresRebuild,
                Statements: statements,
                SqlStatements: statements,
                Warnings: warnings,
                Sql: sqlText,
                Message: previewMsg);
        }

        if (statements.Length == 0)
        {
            return new TableDesignerSaveResponse(
                Executed: false,
                RequiresSqliteRebuild: false,
                Statements: [],
                SqlStatements: [],
                Warnings: [],
                Sql: string.Empty,
                Message: "表结构与当前数据库一致, 无需执行变更");
        }

        await SchemaConnectionHelper.EnsureWriteAuthorizedAsync(
            sdk,
            owner,
            request.ConnectionId,
            execSettings,
            request.ConfirmWrite,
            previewOnly: false,
            action: request.IsNewTable ? "designer.table.create" : "designer.table.alter",
            detail: $"table={effectiveSchema}.{draftTableName} rebuild={requiresRebuild}",
            ct: ct);

        await SchemaConnectionHelper.ExecuteStatementsAsync(execSettings, statements, useTransaction: true, ct);
        return new TableDesignerSaveResponse(
            Executed: true,
            RequiresSqliteRebuild: requiresRebuild,
            Statements: statements,
            SqlStatements: statements,
            Warnings: warnings,
            Sql: sqlText,
            Message: request.IsNewTable
                ? $"已创建数据表 {draftTableName}"
                : $"已保存数据表 {draftTableName} 的结构变更");
    }

    /// <summary>
    /// 将拖拽后的字段顺序物理写入数据库表结构 (MySQL 使用 MODIFY COLUMN FIRST/AFTER, SQLite 使用表重建, PG 返回不支持物理重排)
    /// </summary>
    /// <param name="owner">当前桌面账号标识</param>
    /// <param name="request">字段物理重排请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>物理重排支持标记, 预览 SQL 与执行状态</returns>
    public async Task<TableColumnReorderResponse> ReorderColumnsAsync(
        long owner,
        TableColumnReorderRequest request,
        CancellationToken ct)
    {
        DataStudioDriverHelpers.ValidateIdentifier(request.Table);
        var desiredOrder = request.EffectiveColumns;
        if (desiredOrder.Length == 0)
        {
            throw new DataStudioException(400, "db_column_order_empty", "目标字段顺序列表不能为空");
        }

        var settings = await SchemaConnectionHelper.ResolveRelationalAsync(
            studio,
            owner,
            request.ConnectionId,
            request.SqliteFilePath,
            request.Database,
            ct);

        if (settings.Engine == DataStudioEngines.Postgres)
        {
            return new TableColumnReorderResponse(
                Engine: DataStudioEngines.Postgres,
                SupportedPhysically: false,
                RequiresSqliteRebuild: false,
                Executed: false,
                Statements: [],
                SqlStatements: [],
                Sql: string.Empty,
                Message: "PostgreSQL 不支持原地修改物理列顺序, 已使用本地表视图配置持久化显示顺序");
        }

        var (effectiveDb, effectiveSchema) = SchemaConnectionHelper.ResolveNamespace(settings, request.Database, request.Schema);
        var cleanTable = request.Table.Trim();

        if (settings.Engine == DataStudioEngines.MySql)
        {
            var execSettings = settings with { Database = effectiveDb };
            var statements = await BuildMySqlPhysicalReorderStatementsAsync(execSettings, effectiveDb!, cleanTable, desiredOrder, ct);
            var sqlText = SchemaConnectionHelper.JoinSqlStatements(statements);

            if (request.PreviewOnly || statements.Length == 0)
            {
                return new TableColumnReorderResponse(
                    Engine: DataStudioEngines.MySql,
                    SupportedPhysically: true,
                    RequiresSqliteRebuild: false,
                    Executed: false,
                    Statements: statements,
                    SqlStatements: statements,
                    Sql: sqlText,
                    Message: statements.Length == 0 ? "当前表字段物理顺序已与目标顺序一致" : "已生成 MySQL 字段物理重排 SQL 预览");
            }

            await SchemaConnectionHelper.EnsureWriteAuthorizedAsync(
                sdk,
                owner,
                request.ConnectionId,
                execSettings,
                request.ConfirmWrite,
                previewOnly: false,
                action: "designer.table.reorder_columns",
                detail: $"table={effectiveDb}.{cleanTable}",
                ct: ct);

            await SchemaConnectionHelper.ExecuteStatementsAsync(execSettings, statements, useTransaction: false, ct);
            return new TableColumnReorderResponse(
                Engine: DataStudioEngines.MySql,
                SupportedPhysically: true,
                RequiresSqliteRebuild: false,
                Executed: true,
                Statements: statements,
                SqlStatements: statements,
                Sql: sqlText,
                Message: $"已将表 {cleanTable} 的字段物理顺序写入 MySQL 表结构");
        }

        // SQLite 通过事务性表重建脚本实现字段物理重排
        var originalAst = await CatalogExplorerService.InspectTableAstCoreAsync(settings, "main", effectiveSchema, cleanTable, ct);
        var reorderedCols = ApplyColumnPermutation(originalAst.Columns, desiredOrder);
        if (ColumnsHaveSameNamesInOrder(originalAst.Columns, reorderedCols))
        {
            return new TableColumnReorderResponse(
                Engine: DataStudioEngines.Sqlite,
                SupportedPhysically: true,
                RequiresSqliteRebuild: false,
                Executed: false,
                Statements: [],
                SqlStatements: [],
                Sql: string.Empty,
                Message: "当前 SQLite 表字段物理顺序已与目标顺序一致");
        }

        var draftAst = originalAst with { Columns = reorderedCols };
        var rebuildStatements = BuildSqliteRebuildStatements(originalAst, draftAst);
        var rebuildSql = SchemaConnectionHelper.JoinSqlStatements(rebuildStatements);

        if (request.PreviewOnly)
        {
            return new TableColumnReorderResponse(
                Engine: DataStudioEngines.Sqlite,
                SupportedPhysically: true,
                RequiresSqliteRebuild: true,
                Executed: false,
                Statements: rebuildStatements,
                SqlStatements: rebuildStatements,
                Sql: rebuildSql,
                Message: "已生成 SQLite 字段顺序重建迁移脚本预览");
        }

        await SchemaConnectionHelper.EnsureWriteAuthorizedAsync(
            sdk,
            owner,
            request.ConnectionId,
            settings,
            request.ConfirmWrite,
            previewOnly: false,
            action: "designer.table.reorder_columns",
            detail: $"table={cleanTable} rebuild=true",
            ct: ct);

        await SchemaConnectionHelper.ExecuteStatementsAsync(settings, rebuildStatements, useTransaction: false, ct);
        return new TableColumnReorderResponse(
            Engine: DataStudioEngines.Sqlite,
            SupportedPhysically: true,
            RequiresSqliteRebuild: true,
            Executed: true,
            Statements: rebuildStatements,
            SqlStatements: rebuildStatements,
            Sql: rebuildSql,
            Message: $"已通过事务性表重建更新 SQLite 表 {cleanTable} 的物理字段顺序");
    }

    /// <summary>
    /// 编译或执行表级运维指令 (清空, 删除, 复制结构/数据, 重命名, Vacuum, Analyze, Optimize, 完整性检查与物化视图刷新)
    /// </summary>
    /// <param name="owner">当前桌面账号标识</param>
    /// <param name="request">表运维请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>运维语句与可选诊断结果集</returns>
    public async Task<TableMaintainResponse> MaintainTableAsync(
        long owner,
        TableMaintainRequest request,
        CancellationToken ct)
    {
        DataStudioDriverHelpers.ValidateIdentifier(request.Table);
        var op = request.EffectiveOperation;
        var settings = await SchemaConnectionHelper.ResolveRelationalAsync(
            studio,
            owner,
            request.ConnectionId,
            request.SqliteFilePath,
            request.Database,
            ct);
        var (effectiveDb, effectiveSchema) = SchemaConnectionHelper.ResolveNamespace(settings, request.Database, request.Schema);
        var execSettings = settings.Engine is DataStudioEngines.Postgres or DataStudioEngines.MySql
            ? settings with { Database = effectiveDb }
            : settings;

        var (statements, useTx, isReadOnlyOp) = await BuildTableMaintainPlanAsync(
            execSettings,
            effectiveDb,
            effectiveSchema,
            request,
            op,
            ct);
        var sqlText = SchemaConnectionHelper.JoinSqlStatements(statements);

        if (request.PreviewOnly)
        {
            var previewMsg = $"已生成 {op} 运维 SQL 预览";
            return new TableMaintainResponse(
                Executed: false,
                Operation: op,
                Statements: statements,
                SqlStatements: statements,
                Sql: sqlText,
                Message: previewMsg,
                Messages: [previewMsg],
                ResultSets: []);
        }

        if (!isReadOnlyOp)
        {
            await SchemaConnectionHelper.EnsureWriteAuthorizedAsync(
                sdk,
                owner,
                request.ConnectionId,
                execSettings,
                request.ConfirmWrite,
                previewOnly: false,
                action: $"designer.table.maintain.{op.ToLowerInvariant()}",
                detail: $"table={effectiveSchema}.{request.Table.Trim()}",
                ct: ct);
        }

        DataStudioResultSet[] sets;
        if (isReadOnlyOp && settings.Engine == DataStudioEngines.Sqlite)
        {
            sets = await RunSqliteReadOnlyDiagnosticAsync(execSettings, statements, ct);
        }
        else
        {
            sets = await SchemaConnectionHelper.ExecuteStatementsAsync(execSettings, statements, useTx, ct);
        }

        var doneMsg = $"已完成表 {request.Table.Trim()} 的 {op} 运维操作";
        var detailMsgs = sets
            .SelectMany(static s => s.Rows.Select(static r => string.Join(" | ", r.Select(static c => c?.ToString() ?? "NULL"))))
            .Where(static line => !string.IsNullOrWhiteSpace(line))
            .DefaultIfEmpty(doneMsg)
            .ToArray();

        return new TableMaintainResponse(
            Executed: true,
            Operation: op,
            Statements: statements,
            SqlStatements: statements,
            Sql: sqlText,
            Message: doneMsg,
            Messages: detailMsgs,
            ResultSets: sets);
    }

    /// <summary>
    /// 按引擎方言编译新建表的完整 DDL 语句数组 (包含建表, 索引, 注释, 规则与触发器)
    /// </summary>
    /// <param name="engine">规范化引擎标识</param>
    /// <param name="ast">表设计 AST</param>
    /// <param name="omitForeignKeys">是否在 CREATE TABLE 内暂缓生成外键以便打破循环依赖</param>
    /// <returns>有序 DDL 语句数组</returns>
    internal static string[] CompileCreateStatements(string engine, TableDesignAst ast, bool omitForeignKeys = false)
    {
        var tableName = ast.EffectiveName;
        var statements = new List<string>
        {
            CompileCreateTableCoreSql(engine, ast, tableName, omitForeignKeys),
        };

        // 追加独立索引定义
        foreach (var idx in ast.Indexes ?? [])
        {
            statements.Add(CompileCreateIndexSql(engine, ast.Database, ast.Schema, tableName, idx));
            if (engine == DataStudioEngines.Postgres && !string.IsNullOrWhiteSpace(idx.Comment))
            {
                var qIdx = SchemaConnectionHelper.QuoteQualifiedObject(engine, ast.Database, ast.Schema, idx.Name);
                statements.Add($"COMMENT ON INDEX {qIdx} IS {SchemaConnectionHelper.QuoteLiteral(engine, idx.Comment)}");
            }
        }

        // PostgreSQL 表与字段注释采用独立 COMMENT ON 语句
        if (engine == DataStudioEngines.Postgres)
        {
            var qTable = SchemaConnectionHelper.QuoteQualifiedObject(engine, ast.Database, ast.Schema, tableName);
            if (!string.IsNullOrWhiteSpace(ast.Comment))
            {
                statements.Add($"COMMENT ON TABLE {qTable} IS {SchemaConnectionHelper.QuoteLiteral(engine, ast.Comment)}");
            }

            foreach (var col in ast.Columns)
            {
                if (!string.IsNullOrWhiteSpace(col.Comment))
                {
                    var qCol = DataStudioDriverHelpers.QuoteDoubleQuote(col.Name);
                    statements.Add($"COMMENT ON COLUMN {qTable}.{qCol} IS {SchemaConnectionHelper.QuoteLiteral(engine, col.Comment)}");
                }
            }

            foreach (var rule in ast.Rules ?? [])
            {
                statements.Add(CompilePgRuleSql(ast.Schema, tableName, rule));
            }
        }

        // 追加表级触发器
        foreach (var trig in ast.Triggers ?? [])
        {
            statements.Add(CompileCreateTriggerSql(engine, ast.Database, ast.Schema, tableName, trig));
        }

        return statements.ToArray();
    }

    /// <summary>
    /// 编译单条独立新增外键约束的 ALTER TABLE 语句, 用于解决跨表循环外键拓扑建表
    /// </summary>
    /// <param name="engine">规范化引擎标识</param>
    /// <param name="ast">子表设计 AST</param>
    /// <param name="fk">待补充的外键约束定义</param>
    /// <returns>ALTER TABLE ADD CONSTRAINT FOREIGN KEY 语句</returns>
    internal static string CompileAddForeignKeyStatement(string engine, TableDesignAst ast, TableForeignKeyDesign fk)
    {
        var qTable = SchemaConnectionHelper.QuoteQualifiedObject(engine, ast.Database, ast.Schema, ast.EffectiveName);
        var fkClause = FormatForeignKeyConstraintClause(engine, ast.Database, ast.Schema, fk);
        return $"ALTER TABLE {qTable} ADD {fkClause}";
    }

    /// <summary>
    /// 编译已有表从 original 到 draft 的差量变更 DDL 语句列表与 SQLite 重建判定
    /// </summary>
    /// <param name="engine">规范化引擎标识</param>
    /// <param name="original">修改前原始表 AST</param>
    /// <param name="draft">修改后目标表 AST</param>
    /// <param name="pgPkConstraintName">PostgreSQL 当前主键约束名</param>
    /// <returns>差量语句数组与是否需要 SQLite 重建二元组</returns>
    internal static (string[] Statements, bool RequiresSqliteRebuild) CompileDeltaStatements(
        string engine,
        TableDesignAst original,
        TableDesignAst draft,
        string? pgPkConstraintName = null)
    {
        if (engine == DataStudioEngines.Sqlite)
        {
            return CompileSqliteDeltaOrRebuild(original, draft);
        }

        if (engine == DataStudioEngines.Postgres)
        {
            return (CompilePostgresDeltaStatements(original, draft, pgPkConstraintName), false);
        }

        return (CompileMySqlDeltaStatements(original, draft), false);
    }

    /// <summary>
    /// 编译单表核心 CREATE TABLE 主体语句 (不含外部独立索引与触发器)
    /// </summary>
    /// <param name="engine">引擎标识</param>
    /// <param name="ast">表设计 AST</param>
    /// <param name="overrideTableName">可选覆盖生成的物理表名如 SQLite 临时重建表</param>
    /// <param name="omitForeignKeys">是否省略表内 FOREIGN KEY 子句</param>
    /// <returns>单条 CREATE TABLE 语句</returns>
    private static string CompileCreateTableCoreSql(
        string engine,
        TableDesignAst ast,
        string overrideTableName,
        bool omitForeignKeys)
    {
        var qTable = SchemaConnectionHelper.QuoteQualifiedObject(engine, ast.Database, ast.Schema, overrideTableName);
        var unloggedPrefix = engine == DataStudioEngines.Postgres && ast.Options?.Unlogged == true
            ? "UNLOGGED "
            : string.Empty;

        var pkCols = ast.Columns
            .Where(static c => c.PrimaryKeyOrder is > 0)
            .OrderBy(static c => c.PrimaryKeyOrder!.Value)
            .ToArray();

        // SQLite 单列整型自增主键必须内联写成 INTEGER PRIMARY KEY AUTOINCREMENT
        var sqliteInlineAutoPk = engine == DataStudioEngines.Sqlite &&
            pkCols.Length == 1 &&
            pkCols[0].AutoIncrement;

        var bodyEntries = new List<(string Sql, string? SqliteTrailingComment)>();
        foreach (var col in ast.Columns)
        {
            var isInlineSqlitePk = sqliteInlineAutoPk &&
                string.Equals(col.Name, pkCols[0].Name, StringComparison.OrdinalIgnoreCase);
            var colSql = FormatColumnDefinition(engine, col, isInlineSqlitePk);
            var sqliteComment = engine == DataStudioEngines.Sqlite && !string.IsNullOrWhiteSpace(col.Comment)
                ? SanitizeSingleLineComment(col.Comment)
                : null;
            bodyEntries.Add((colSql, sqliteComment));
        }

        if (pkCols.Length > 0 && !sqliteInlineAutoPk)
        {
            var pkList = string.Join(", ", pkCols.Select(c => SchemaConnectionHelper.QuoteIdentifier(engine, c.Name)));
            bodyEntries.Add(($"PRIMARY KEY ({pkList})", null));
        }

        foreach (var uq in ast.UniqueKeys ?? [])
        {
            if (uq.Columns is { Length: > 0 })
            {
                var cols = string.Join(", ", uq.Columns.Select(c => SchemaConnectionHelper.QuoteIdentifier(engine, c)));
                var prefix = string.IsNullOrWhiteSpace(uq.Name)
                    ? string.Empty
                    : $"CONSTRAINT {SchemaConnectionHelper.QuoteIdentifier(engine, uq.Name)} ";
                bodyEntries.Add(($"{prefix}UNIQUE ({cols})", null));
            }
        }

        foreach (var chk in ast.Checks ?? [])
        {
            bodyEntries.Add((FormatCheckConstraintClause(engine, chk), null));
        }

        if (!omitForeignKeys)
        {
            foreach (var fk in ast.ForeignKeys ?? [])
            {
                if (fk.Columns is { Length: > 0 } && fk.ReferencedColumns is { Length: > 0 })
                {
                    bodyEntries.Add((FormatForeignKeyConstraintClause(engine, ast.Database, ast.Schema, fk), null));
                }
            }
        }

        if (engine == DataStudioEngines.Postgres)
        {
            foreach (var ex in ast.Excludes ?? [])
            {
                bodyEntries.Add((FormatPgExcludeConstraintClause(ex), null));
            }
        }

        var sb = new StringBuilder();
        sb.Append("CREATE ").Append(unloggedPrefix).Append("TABLE ").Append(qTable).AppendLine(" (");
        if (engine == DataStudioEngines.Sqlite && !string.IsNullOrWhiteSpace(ast.Comment))
        {
            sb.Append("    -- @table: ").AppendLine(SanitizeSingleLineComment(ast.Comment));
        }

        for (var i = 0; i < bodyEntries.Count; i++)
        {
            var (clauseSql, trailingComment) = bodyEntries[i];
            sb.Append("    ").Append(clauseSql);
            if (i < bodyEntries.Count - 1)
            {
                sb.Append(',');
            }

            if (!string.IsNullOrWhiteSpace(trailingComment))
            {
                sb.Append(" -- ").Append(trailingComment);
            }

            sb.AppendLine();
        }

        sb.Append(')');

        AppendTableOptionsSuffix(sb, engine, ast);
        return sb.ToString();
    }

    /// <summary>
    /// 按引擎方言格式化单列的完整字段定义片段
    /// </summary>
    /// <param name="engine">引擎标识</param>
    /// <param name="col">列设计对象</param>
    /// <param name="sqliteInlineAutoPk">是否作为 SQLite 内联自增主键输出</param>
    /// <returns>列定义 SQL 子句</returns>
    private static string FormatColumnDefinition(string engine, TableColumnDesign col, bool sqliteInlineAutoPk)
    {
        var qName = SchemaConnectionHelper.QuoteIdentifier(engine, col.Name);
        var fullType = FormatColumnType(engine, col);
        var isNullable = col.EffectiveNullable;
        var isGenerated = col.EffectiveIsGenerated;
        var sb = new StringBuilder();
        sb.Append(qName).Append(' ').Append(fullType);

        if (engine == DataStudioEngines.MySql)
        {
            if (col.IsUnsigned && !Regex.IsMatch(fullType, @"(?i)\bunsigned\b", RegexOptions.CultureInvariant))
            {
                sb.Append(" UNSIGNED");
            }

            if (col.IsZerofill && !Regex.IsMatch(fullType, @"(?i)\bzerofill\b", RegexOptions.CultureInvariant))
            {
                sb.Append(" ZEROFILL");
            }

            if (!string.IsNullOrWhiteSpace(col.Charset))
            {
                sb.Append(" CHARACTER SET ").Append(SchemaConnectionHelper.SanitizeDataType(col.Charset));
            }

            if (!string.IsNullOrWhiteSpace(col.Collation))
            {
                sb.Append(" COLLATE ").Append(SchemaConnectionHelper.SanitizeDataType(col.Collation));
            }

            if (isGenerated)
            {
                var expr = SchemaConnectionHelper.ValidateInlineExpression(col.GeneratedExpression, "生成列表达式");
                var kind = string.Equals(col.GeneratedKind, "STORED", StringComparison.OrdinalIgnoreCase) ? "STORED" : "VIRTUAL";
                sb.Append(" GENERATED ALWAYS AS (").Append(expr).Append(") ").Append(kind);
                if (!isNullable)
                {
                    sb.Append(" NOT NULL");
                }
            }
            else
            {
                sb.Append(isNullable && col.PrimaryKeyOrder is null or <= 0 ? " NULL" : " NOT NULL");
                if (!string.IsNullOrWhiteSpace(col.DefaultValue) && !col.AutoIncrement)
                {
                    sb.Append(' ').Append(FormatDefaultClause(engine, col.DataType, col.DefaultValue));
                }

                if (col.AutoIncrement)
                {
                    sb.Append(" AUTO_INCREMENT");
                }

                if (col.OnUpdateCurrentTimestamp)
                {
                    sb.Append(" ON UPDATE CURRENT_TIMESTAMP");
                }
            }

            if (!string.IsNullOrWhiteSpace(col.Comment))
            {
                sb.Append(" COMMENT ").Append(SchemaConnectionHelper.QuoteLiteral(engine, col.Comment));
            }

            return sb.ToString();
        }

        if (engine == DataStudioEngines.Postgres)
        {
            if (!string.IsNullOrWhiteSpace(col.Collation))
            {
                sb.Append(" COLLATE ").Append(DataStudioDriverHelpers.QuoteDoubleQuote(col.Collation));
            }

            if (isGenerated)
            {
                var expr = SchemaConnectionHelper.ValidateInlineExpression(col.GeneratedExpression, "生成列表达式");
                sb.Append(" GENERATED ALWAYS AS (").Append(expr).Append(") STORED");
                if (!isNullable)
                {
                    sb.Append(" NOT NULL");
                }
            }
            else
            {
                if (!isNullable || col.PrimaryKeyOrder is > 0 || col.AutoIncrement)
                {
                    sb.Append(" NOT NULL");
                }

                var isSerialType = fullType.Equals("serial", StringComparison.OrdinalIgnoreCase) ||
                    fullType.Equals("bigserial", StringComparison.OrdinalIgnoreCase) ||
                    fullType.Equals("smallserial", StringComparison.OrdinalIgnoreCase);

                if (col.AutoIncrement && !isSerialType)
                {
                    var mode = string.Equals(col.IdentityMode, "BY DEFAULT", StringComparison.OrdinalIgnoreCase)
                        ? "BY DEFAULT"
                        : "ALWAYS";
                    sb.Append(" GENERATED ").Append(mode).Append(" AS IDENTITY");
                }
                else if (!string.IsNullOrWhiteSpace(col.DefaultValue))
                {
                    sb.Append(' ').Append(FormatDefaultClause(engine, col.DataType, col.DefaultValue));
                }
            }

            return sb.ToString();
        }

        // SQLite 方言列定义
        if (sqliteInlineAutoPk)
        {
            return $"{qName} INTEGER PRIMARY KEY AUTOINCREMENT";
        }

        if (!string.IsNullOrWhiteSpace(col.Collation))
        {
            sb.Append(" COLLATE ").Append(SchemaConnectionHelper.SanitizeDataType(col.Collation));
        }

        if (isGenerated)
        {
            var expr = SchemaConnectionHelper.ValidateInlineExpression(col.GeneratedExpression, "生成列表达式");
            var kind = string.Equals(col.GeneratedKind, "STORED", StringComparison.OrdinalIgnoreCase) ? "STORED" : "VIRTUAL";
            sb.Append(" GENERATED ALWAYS AS (").Append(expr).Append(") ").Append(kind);
            if (!isNullable)
            {
                sb.Append(" NOT NULL");
            }
        }
        else
        {
            if (!isNullable || col.PrimaryKeyOrder is > 0)
            {
                sb.Append(" NOT NULL");
            }

            if (!string.IsNullOrWhiteSpace(col.DefaultValue))
            {
                sb.Append(' ').Append(FormatDefaultClause(engine, col.DataType, col.DefaultValue));
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// 组装带长度, 精度与数组维度的完整列数据类型文本
    /// </summary>
    /// <param name="engine">引擎标识</param>
    /// <param name="col">列设计对象</param>
    /// <returns>完整类型声明</returns>
    private static string FormatColumnType(string engine, TableColumnDesign col)
    {
        var raw = col.DataType?.Trim() ?? "TEXT";
        if (engine == DataStudioEngines.MySql &&
            (raw.StartsWith("enum(", StringComparison.OrdinalIgnoreCase) ||
             raw.StartsWith("set(", StringComparison.OrdinalIgnoreCase)))
        {
            if (raw.Contains('\0', StringComparison.Ordinal) || SchemaConnectionHelper.ContainsUnquotedSemicolon(raw))
            {
                throw new DataStudioException(400, "db_datatype_invalid", "非法的 ENUM/SET 类型定义");
            }

            return raw;
        }

        var baseType = SchemaConnectionHelper.SanitizeDataType(raw);
        var sb = new StringBuilder(baseType);
        if (!baseType.Contains('(') && col.Length is > 0)
        {
            if (col.Scale is >= 0)
            {
                sb.Append('(')
                    .Append(col.Length.Value.ToString(CultureInfo.InvariantCulture))
                    .Append(", ")
                    .Append(col.Scale.Value.ToString(CultureInfo.InvariantCulture))
                    .Append(')');
            }
            else
            {
                sb.Append('(')
                    .Append(col.Length.Value.ToString(CultureInfo.InvariantCulture))
                    .Append(')');
            }
        }

        if (engine == DataStudioEngines.Postgres && col.ArrayDimensions > 0)
        {
            for (var d = 0; d < Math.Min(col.ArrayDimensions, 6); d++)
            {
                sb.Append("[]");
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// 安全格式化字段 DEFAULT 默认值子句, 智能区分表达式关键字与普通字符串字面量
    /// </summary>
    /// <param name="engine">引擎标识</param>
    /// <param name="dataType">字段类型</param>
    /// <param name="defaultValue">用户输入或数据库逆向的默认值</param>
    /// <returns>DEFAULT 子句</returns>
    private static string FormatDefaultClause(string engine, string dataType, string defaultValue)
    {
        var trimmed = SchemaConnectionHelper.ValidateInlineExpression(defaultValue, "列默认值");
        if (trimmed.Equals("NULL", StringComparison.OrdinalIgnoreCase))
        {
            return "DEFAULT NULL";
        }

        // 已带单引号, 括号表达式, 类型转换 :: 或常见内置时间/布尔/数字字面量保持原样输出
        if ((trimmed.StartsWith('\'') && trimmed.EndsWith('\'')) ||
            (trimmed.StartsWith('(') && trimmed.EndsWith(')')) ||
            trimmed.Contains("::", StringComparison.Ordinal) ||
            trimmed.Equals("TRUE", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("FALSE", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("CURRENT_", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("NOW(", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("gen_random_uuid(", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("uuid_generate_", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("nextval(", StringComparison.OrdinalIgnoreCase) ||
            decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture, out _))
        {
            return $"DEFAULT {trimmed}";
        }

        // 字符串或日期类型且未包裹引号时自动安全包裹字面量
        if (Regex.IsMatch(dataType, @"(?i)(char|text|clob|enum|set|date|time|uuid|json)", RegexOptions.CultureInvariant))
        {
            return $"DEFAULT {SchemaConnectionHelper.QuoteLiteral(engine, trimmed)}";
        }

        return $"DEFAULT {trimmed}";
    }

    /// <summary>
    /// 格式化表级 CHECK 检查约束子句
    /// </summary>
    /// <param name="engine">引擎标识</param>
    /// <param name="chk">检查约束设计项</param>
    /// <returns>CONSTRAINT ... CHECK (...) 子句</returns>
    private static string FormatCheckConstraintClause(string engine, TableCheckDesign chk)
    {
        var expr = SchemaConnectionHelper.ValidateInlineExpression(chk.Expression, "检查约束表达式");
        var prefix = string.IsNullOrWhiteSpace(chk.Name)
            ? string.Empty
            : $"CONSTRAINT {SchemaConnectionHelper.QuoteIdentifier(engine, chk.Name)} ";
        var sb = new StringBuilder();
        sb.Append(prefix).Append("CHECK (").Append(expr).Append(')');
        if (engine == DataStudioEngines.Postgres)
        {
            if (chk.NoInherit)
            {
                sb.Append(" NO INHERIT");
            }

            if (chk.NotValid)
            {
                sb.Append(" NOT VALID");
            }
        }
        else if (engine == DataStudioEngines.MySql && !chk.Enforced)
        {
            sb.Append(" NOT ENFORCED");
        }

        return sb.ToString();
    }

    /// <summary>
    /// 格式化表级 FOREIGN KEY 外键约束子句
    /// </summary>
    /// <param name="engine">引擎标识</param>
    /// <param name="defaultDatabase">当前表所在数据库</param>
    /// <param name="defaultSchema">当前表所在模式</param>
    /// <param name="fk">外键设计项</param>
    /// <returns>CONSTRAINT ... FOREIGN KEY 子句</returns>
    private static string FormatForeignKeyConstraintClause(
        string engine,
        string? defaultDatabase,
        string? defaultSchema,
        TableForeignKeyDesign fk)
    {
        var localCols = string.Join(", ", fk.Columns.Select(c => SchemaConnectionHelper.QuoteIdentifier(engine, c)));
        var refCols = string.Join(", ", fk.ReferencedColumns.Select(c => SchemaConnectionHelper.QuoteIdentifier(engine, c)));
        var refTarget = engine == DataStudioEngines.Sqlite
            ? DataStudioDriverHelpers.QuoteDoubleQuote(fk.ReferencedTable)
            : SchemaConnectionHelper.QuoteQualifiedObject(
                engine,
                engine == DataStudioEngines.MySql ? (fk.ReferencedSchema ?? defaultDatabase) : defaultDatabase,
                fk.ReferencedSchema ?? defaultSchema,
                fk.ReferencedTable);

        var prefix = string.IsNullOrWhiteSpace(fk.Name) || engine == DataStudioEngines.Sqlite
            ? string.Empty
            : $"CONSTRAINT {SchemaConnectionHelper.QuoteIdentifier(engine, fk.Name)} ";

        var sb = new StringBuilder();
        sb.Append(prefix)
            .Append("FOREIGN KEY (")
            .Append(localCols)
            .Append(") REFERENCES ")
            .Append(refTarget)
            .Append(" (")
            .Append(refCols)
            .Append(')');

        var onDel = NormalizeFkAction(fk.OnDelete);
        if (onDel != "NO ACTION")
        {
            sb.Append(" ON DELETE ").Append(onDel);
        }

        var onUpd = NormalizeFkAction(fk.OnUpdate);
        if (onUpd != "NO ACTION")
        {
            sb.Append(" ON UPDATE ").Append(onUpd);
        }

        if (engine == DataStudioEngines.Postgres && fk.Deferrable)
        {
            sb.Append(" DEFERRABLE");
            sb.Append(fk.InitiallyDeferred ? " INITIALLY DEFERRED" : " INITIALLY IMMEDIATE");
        }

        return sb.ToString();
    }

    /// <summary>
    /// 校验并规范化外键 ON DELETE / ON UPDATE 动作关键字
    /// </summary>
    /// <param name="action">原始动作名</param>
    /// <returns>标准大写动作名</returns>
    private static string NormalizeFkAction(string? action) =>
        action?.Trim().ToUpperInvariant() switch
        {
            "CASCADE" => "CASCADE",
            "RESTRICT" => "RESTRICT",
            "SET NULL" => "SET NULL",
            "SET DEFAULT" => "SET DEFAULT",
            _ => "NO ACTION",
        };

    /// <summary>
    /// 格式化 PostgreSQL EXCLUDE 排他约束子句
    /// </summary>
    /// <param name="ex">排他约束设计项</param>
    /// <returns>CONSTRAINT ... EXCLUDE 子句</returns>
    private static string FormatPgExcludeConstraintClause(TableExcludeDesign ex)
    {
        var method = string.IsNullOrWhiteSpace(ex.IndexMethod)
            ? "gist"
            : SchemaConnectionHelper.SanitizeDataType(ex.IndexMethod.ToLowerInvariant());
        var rawElems = ex.Elements is { Length: > 0 }
            ? string.Join(
                ", ",
                ex.Elements.Select(static e =>
                {
                    var exprPart = e.Expression.Contains('(')
                        ? e.Expression.Trim()
                        : DataStudioDriverHelpers.QuoteDoubleQuote(e.Expression);
                    var opPart = string.IsNullOrWhiteSpace(e.Operator) ? "=" : e.Operator.Trim();
                    return $"{exprPart} WITH {opPart}";
                }))
            : ex.Definition;
        var elems = SchemaConnectionHelper.ValidateInlineExpression(rawElems, "排他约束元素");
        var prefix = string.IsNullOrWhiteSpace(ex.Name)
            ? string.Empty
            : $"CONSTRAINT {DataStudioDriverHelpers.QuoteDoubleQuote(ex.Name)} ";
        var sb = new StringBuilder();
        sb.Append(prefix).Append("EXCLUDE USING ").Append(method).Append(" (").Append(elems).Append(')');
        if (!string.IsNullOrWhiteSpace(ex.WhereClause))
        {
            var pred = SchemaConnectionHelper.ValidateInlineExpression(ex.WhereClause, "排他约束过滤条件");
            sb.Append(" WHERE (").Append(pred).Append(')');
        }

        return sb.ToString();
    }

    /// <summary>
    /// 向 CREATE TABLE 闭合括号后追加各引擎专属表存储选项后缀
    /// </summary>
    /// <param name="sb">目标构建器</param>
    /// <param name="engine">引擎标识</param>
    /// <param name="ast">表设计 AST</param>
    private static void AppendTableOptionsSuffix(StringBuilder sb, string engine, TableDesignAst ast)
    {
        var opts = ast.Options;
        if (engine == DataStudioEngines.MySql)
        {
            if (!string.IsNullOrWhiteSpace(opts?.EffectiveMysqlEngine))
            {
                sb.Append(" ENGINE=").Append(SchemaConnectionHelper.SanitizeDataType(opts.EffectiveMysqlEngine));
            }

            if (!string.IsNullOrWhiteSpace(opts?.Charset))
            {
                sb.Append(" DEFAULT CHARSET=").Append(SchemaConnectionHelper.SanitizeDataType(opts.Charset));
            }

            if (!string.IsNullOrWhiteSpace(opts?.Collation))
            {
                sb.Append(" COLLATE=").Append(SchemaConnectionHelper.SanitizeDataType(opts.Collation));
            }

            if (opts?.EffectiveAutoIncrement is > 0)
            {
                sb.Append(" AUTO_INCREMENT=").Append(opts.EffectiveAutoIncrement.Value.ToString(CultureInfo.InvariantCulture));
            }

            if (!string.IsNullOrWhiteSpace(opts?.RowFormat))
            {
                sb.Append(" ROW_FORMAT=").Append(SchemaConnectionHelper.SanitizeDataType(opts.RowFormat));
            }

            if (!string.IsNullOrWhiteSpace(ast.Comment))
            {
                sb.Append(" COMMENT=").Append(SchemaConnectionHelper.QuoteLiteral(engine, ast.Comment));
            }

            return;
        }

        if (engine == DataStudioEngines.Postgres)
        {
            var pgStrat = !string.IsNullOrWhiteSpace(ast.Partitions?.Strategy)
                ? ast.Partitions.Strategy
                : opts?.PartitionStrategy;
            var pgPartKey = !string.IsNullOrWhiteSpace(ast.Partitions?.Expression)
                ? ast.Partitions.Expression
                : opts?.PartitionKey;
            if (!string.IsNullOrWhiteSpace(pgStrat) && !string.IsNullOrWhiteSpace(pgPartKey))
            {
                var strat = pgStrat.Trim().ToUpperInvariant() switch
                {
                    "RANGE" => "RANGE",
                    "LIST" => "LIST",
                    "HASH" => "HASH",
                    _ => throw new DataStudioException(400, "db_partition_invalid", "PostgreSQL 分区策略仅支持 RANGE, LIST 或 HASH"),
                };
                var keyExpr = SchemaConnectionHelper.ValidateInlineExpression(pgPartKey, "分区键");
                if (ast.Columns.Any(c => string.Equals(c.Name, keyExpr, StringComparison.Ordinal)))
                {
                    keyExpr = DataStudioDriverHelpers.QuoteDoubleQuote(keyExpr);
                }

                sb.Append(" PARTITION BY ").Append(strat).Append(" (").Append(keyExpr).Append(')');
            }

            if (!string.IsNullOrWhiteSpace(opts?.Tablespace))
            {
                sb.Append(" TABLESPACE ").Append(DataStudioDriverHelpers.QuoteDoubleQuote(opts.Tablespace));
            }

            return;
        }

        // SQLite WITHOUT ROWID 与 STRICT 尾部修饰
        var sqliteFlags = new List<string>(2);
        if (opts?.WithoutRowId == true)
        {
            sqliteFlags.Add("WITHOUT ROWID");
        }

        if (opts?.Strict == true)
        {
            sqliteFlags.Add("STRICT");
        }

        if (sqliteFlags.Count > 0)
        {
            sb.Append(' ').Append(string.Join(", ", sqliteFlags));
        }
    }

    /// <summary>
    /// 按引擎方言编译单条 CREATE INDEX 语句
    /// </summary>
    /// <param name="engine">引擎标识</param>
    /// <param name="database">数据库名</param>
    /// <param name="schema">模式名</param>
    /// <param name="tableName">所属表名</param>
    /// <param name="idx">索引设计项</param>
    /// <returns>CREATE INDEX 语句</returns>
    internal static string CompileCreateIndexSql(
        string engine,
        string? database,
        string? schema,
        string tableName,
        TableIndexDesign idx)
    {
        DataStudioDriverHelpers.ValidateIdentifier(idx.Name);
        if (idx.Columns is null || idx.Columns.Length == 0)
        {
            throw new DataStudioException(400, "db_index_columns_empty", $"索引 {idx.Name} 至少需要包含一列");
        }

        var qTable = SchemaConnectionHelper.QuoteQualifiedObject(engine, database, schema, tableName);
        var methodUpper = idx.Method?.Trim().ToUpperInvariant();

        if (engine == DataStudioEngines.MySql)
        {
            var qIdx = DataStudioDriverHelpers.QuoteBacktick(idx.Name);
            var prefix = methodUpper is "FULLTEXT" or "SPATIAL"
                ? methodUpper + " "
                : idx.Unique
                    ? "UNIQUE "
                    : string.Empty;
            var cols = string.Join(", ", idx.Columns.Select(static c =>
            {
                var qCol = DataStudioDriverHelpers.QuoteBacktick(c.EffectiveColumn);
                var subVal = c.EffectiveSubPart;
                var sub = subVal is > 0 ? $"({subVal.Value.ToString(CultureInfo.InvariantCulture)})" : string.Empty;
                var dir = c.EffectiveDirection == "DESC" ? " DESC" : " ASC";
                return $"{qCol}{sub}{dir}";
            }));
            var usingClause = methodUpper is "BTREE" or "HASH" ? $" USING {methodUpper}" : string.Empty;
            var commentClause = string.IsNullOrWhiteSpace(idx.Comment)
                ? string.Empty
                : $" COMMENT {SchemaConnectionHelper.QuoteLiteral(engine, idx.Comment)}";
            return $"CREATE {prefix}INDEX {qIdx} ON {qTable} ({cols}){usingClause}{commentClause}";
        }

        if (engine == DataStudioEngines.Postgres)
        {
            var qIdx = DataStudioDriverHelpers.QuoteDoubleQuote(idx.Name);
            var uniqueKw = idx.Unique ? "UNIQUE " : string.Empty;
            var methodKw = string.IsNullOrWhiteSpace(methodUpper)
                ? string.Empty
                : $" USING {SchemaConnectionHelper.SanitizeDataType(methodUpper.ToLowerInvariant())}";
            var cols = string.Join(", ", idx.Columns.Select(static c =>
            {
                var colText = c.EffectiveColumn;
                var colToken = colText.Contains('(')
                    ? SchemaConnectionHelper.ValidateInlineExpression(colText, "索引表达式")
                    : DataStudioDriverHelpers.QuoteDoubleQuote(colText);
                var opCls = string.IsNullOrWhiteSpace(c.OpClass)
                    ? string.Empty
                    : " " + SchemaConnectionHelper.SanitizeDataType(c.OpClass);
                var dir = c.EffectiveDirection == "DESC" ? " DESC" : string.Empty;
                var nulls = c.NullsOrder?.Trim().ToUpperInvariant() is "NULLS FIRST" or "NULLS LAST"
                    ? " " + c.NullsOrder.Trim().ToUpperInvariant()
                    : string.Empty;
                return $"{colToken}{opCls}{dir}{nulls}";
            }));
            var whereClause = string.IsNullOrWhiteSpace(idx.WhereClause)
                ? string.Empty
                : $" WHERE {SchemaConnectionHelper.ValidateInlineExpression(idx.WhereClause, "局部索引条件")}";
            return $"CREATE {uniqueKw}INDEX {qIdx} ON {qTable}{methodKw} ({cols}){whereClause}";
        }

        // SQLite CREATE INDEX
        var qSqIdx = DataStudioDriverHelpers.QuoteDoubleQuote(idx.Name);
        var sqUnique = idx.Unique ? "UNIQUE " : string.Empty;
        var sqCols = string.Join(", ", idx.Columns.Select(static c =>
        {
            var qCol = DataStudioDriverHelpers.QuoteDoubleQuote(c.EffectiveColumn);
            var dir = c.EffectiveDirection == "DESC" ? " DESC" : string.Empty;
            return $"{qCol}{dir}";
        }));
        var sqWhere = string.IsNullOrWhiteSpace(idx.WhereClause)
            ? string.Empty
            : $" WHERE {SchemaConnectionHelper.ValidateInlineExpression(idx.WhereClause, "局部索引条件")}";
        return $"CREATE {sqUnique}INDEX {qSqIdx} ON {qTable} ({sqCols}){sqWhere}";
    }

    /// <summary>
    /// 编译 PostgreSQL 表级重写规则 CREATE OR REPLACE RULE 语句
    /// </summary>
    /// <param name="schema">模式名称</param>
    /// <param name="tableName">表名称</param>
    /// <param name="rule">规则设计项</param>
    /// <returns>CREATE OR REPLACE RULE 语句</returns>
    private static string CompilePgRuleSql(string? schema, string tableName, TableRuleDesign rule)
    {
        DataStudioDriverHelpers.ValidateIdentifier(rule.Name);
        var qRule = DataStudioDriverHelpers.QuoteDoubleQuote(rule.Name);
        var qTable = SchemaConnectionHelper.QuoteQualifiedObject(DataStudioEngines.Postgres, null, schema, tableName);
        var ev = rule.Event?.Trim().ToUpperInvariant() switch
        {
            "SELECT" => "SELECT",
            "INSERT" => "INSERT",
            "UPDATE" => "UPDATE",
            "DELETE" => "DELETE",
            _ => throw new DataStudioException(400, "db_rule_event_invalid", $"不支持的 PostgreSQL 规则事件: {rule.Event}"),
        };
        var wherePart = string.IsNullOrWhiteSpace(rule.WhereClause)
            ? string.Empty
            : $" WHERE {SchemaConnectionHelper.ValidateInlineExpression(rule.WhereClause, "规则过滤条件")}";
        var mode = rule.DoInstead ? "INSTEAD" : "ALSO";
        var rawCmd = rule.EffectiveCommand;
        var cmdBody = rawCmd.Equals("NOTHING", StringComparison.OrdinalIgnoreCase)
            ? "NOTHING"
            : SchemaConnectionHelper.ValidateInlineExpression(rawCmd.TrimEnd(';'), "规则执行体");
        return $"CREATE OR REPLACE RULE {qRule} AS ON {ev} TO {qTable}{wherePart} DO {mode} {cmdBody}";
    }

    /// <summary>
    /// 按引擎方言编译表级触发器 CREATE TRIGGER 语句
    /// </summary>
    /// <param name="engine">引擎标识</param>
    /// <param name="database">数据库名称</param>
    /// <param name="schema">模式名称</param>
    /// <param name="tableName">目标表名</param>
    /// <param name="trig">触发器设计项</param>
    /// <returns>CREATE TRIGGER 语句</returns>
    internal static string CompileCreateTriggerSql(
        string engine,
        string? database,
        string? schema,
        string tableName,
        TableTriggerDesign trig)
    {
        DataStudioDriverHelpers.ValidateIdentifier(trig.Name);
        var timing = trig.Timing?.Trim().ToUpperInvariant() switch
        {
            "BEFORE" => "BEFORE",
            "INSTEAD OF" => "INSTEAD OF",
            _ => "AFTER",
        };

        var validEvents = (trig.Events ?? ["INSERT"])
            .Select(static e => e.Trim().ToUpperInvariant())
            .Where(static e => e is "INSERT" or "UPDATE" or "DELETE" or "TRUNCATE")
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (validEvents.Length == 0)
        {
            throw new DataStudioException(400, "db_trigger_event_invalid", $"触发器 {trig.Name} 必须指定合法的触发事件");
        }

        var qTable = SchemaConnectionHelper.QuoteQualifiedObject(engine, database, schema, tableName);

        if (engine == DataStudioEngines.Postgres)
        {
            var qName = DataStudioDriverHelpers.QuoteDoubleQuote(trig.Name);
            var evJoin = string.Join(" OR ", validEvents);
            var gran = trig.EffectiveLevel;
            var whenClause = string.IsNullOrWhiteSpace(trig.WhenCondition)
                ? string.Empty
                : $" WHEN ({SchemaConnectionHelper.ValidateInlineExpression(trig.WhenCondition, "触发器 WHEN 条件")})";

            string execClause;
            if (!string.IsNullOrWhiteSpace(trig.FunctionName))
            {
                var fnTarget = SchemaConnectionHelper.QuoteQualifiedObject(
                    engine,
                    null,
                    string.IsNullOrWhiteSpace(trig.FunctionSchema) ? schema : trig.FunctionSchema,
                    trig.FunctionName);
                var fnArgs = string.IsNullOrWhiteSpace(trig.FunctionArgs)
                    ? string.Empty
                    : SchemaConnectionHelper.ValidateInlineExpression(trig.FunctionArgs, "触发器函数参数");
                execClause = $"EXECUTE FUNCTION {fnTarget}({fnArgs})";
            }
            else
            {
                var rawBody = SchemaConnectionHelper.ValidateInlineExpression(trig.EffectiveBody.TrimEnd(';'), "触发器函数调用");
                execClause = rawBody.StartsWith("EXECUTE ", StringComparison.OrdinalIgnoreCase)
                    ? rawBody
                    : $"EXECUTE FUNCTION {rawBody}";
            }

            return $"CREATE TRIGGER {qName} {timing} {evJoin} ON {qTable} FOR EACH {gran}{whenClause} {execClause}";
        }

        if (engine == DataStudioEngines.MySql)
        {
            var qTrig = SchemaConnectionHelper.QuoteQualifiedObject(engine, database, schema, trig.Name);
            var body = trig.EffectiveBody.TrimEnd(';');
            if (string.IsNullOrWhiteSpace(body) || body.Contains('\0', StringComparison.Ordinal))
            {
                throw new DataStudioException(400, "db_trigger_body_invalid", "MySQL 触发器执行体不能为空");
            }

            return $"CREATE TRIGGER {qTrig} {timing} {validEvents[0]} ON {qTable} FOR EACH ROW {body}";
        }

        // SQLite CREATE TRIGGER
        var qSqName = DataStudioDriverHelpers.QuoteDoubleQuote(trig.Name);
        var sqWhen = string.IsNullOrWhiteSpace(trig.WhenCondition)
            ? string.Empty
            : $" WHEN ({SchemaConnectionHelper.ValidateInlineExpression(trig.WhenCondition, "触发器 WHEN 条件")})";
        var sqBody = trig.EffectiveBody.TrimEnd(';').Trim();
        if (string.IsNullOrWhiteSpace(sqBody) || sqBody.Contains('\0', StringComparison.Ordinal))
        {
            throw new DataStudioException(400, "db_trigger_body_invalid", "SQLite 触发器执行体不能为空");
        }

        if (!sqBody.StartsWith("BEGIN", StringComparison.OrdinalIgnoreCase))
        {
            sqBody = $"BEGIN {sqBody}; END";
        }

        return $"CREATE TRIGGER {qSqName} {timing} {validEvents[0]} ON {qTable} FOR EACH ROW{sqWhen} {sqBody}";
    }

    /// <summary>
    /// 编译 PostgreSQL 已有表的差量 ALTER TABLE 语句序列
    /// </summary>
    /// <param name="original">原始表 AST</param>
    /// <param name="draft">目标表 AST</param>
    /// <param name="pgPkConstraintName">已查询到的原主键约束名</param>
    /// <returns>有序差量 SQL 语句数组</returns>
    private static string[] CompilePostgresDeltaStatements(
        TableDesignAst original,
        TableDesignAst draft,
        string? pgPkConstraintName)
    {
        var stmts = new List<string>();
        const string engine = DataStudioEngines.Postgres;
        var schema = draft.Schema ?? original.Schema ?? "public";
        var origTableName = original.EffectiveName;
        var draftTableName = draft.EffectiveName;
        var currentTableName = origTableName;
        var qTable = SchemaConnectionHelper.QuoteQualifiedObject(engine, draft.Database, schema, currentTableName);

        // 1. 表重命名
        if (!string.Equals(origTableName, draftTableName, StringComparison.Ordinal))
        {
            stmts.Add($"ALTER TABLE {qTable} RENAME TO {DataStudioDriverHelpers.QuoteDoubleQuote(draftTableName)}");
            currentTableName = draftTableName;
            qTable = SchemaConnectionHelper.QuoteQualifiedObject(engine, draft.Database, schema, currentTableName);
        }

        // 2. 表存储属性变更 (UNLOGGED / TABLESPACE)
        var origUnlogged = original.Options?.Unlogged == true;
        var draftUnlogged = draft.Options?.Unlogged == true;
        if (origUnlogged != draftUnlogged)
        {
            stmts.Add($"ALTER TABLE {qTable} SET {(draftUnlogged ? "UNLOGGED" : "LOGGED")}");
        }

        if (!string.Equals(original.Options?.Tablespace ?? string.Empty, draft.Options?.Tablespace ?? string.Empty, StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(draft.Options?.Tablespace))
        {
            stmts.Add($"ALTER TABLE {qTable} SET TABLESPACE {DataStudioDriverHelpers.QuoteDoubleQuote(draft.Options.Tablespace)}");
        }

        // 3. 先清理被删除或发生变更的子对象 (触发器, 规则, 索引, 外键, 检查, 排他, 唯一键)
        DiffNamedSubItems(
            original.Triggers ?? [],
            draft.Triggers ?? [],
            static t => t.Name,
            static t => t.OriginalName,
            (oldTrig, newTrig) => CompileCreateTriggerSql(engine, draft.Database, schema, currentTableName, oldTrig) ==
                                  CompileCreateTriggerSql(engine, draft.Database, schema, currentTableName, newTrig),
            onDrop: oldTrig => stmts.Add($"DROP TRIGGER IF EXISTS {DataStudioDriverHelpers.QuoteDoubleQuote(oldTrig.Name)} ON {qTable}"),
            onAdd: null);

        DiffNamedSubItems(
            original.Rules ?? [],
            draft.Rules ?? [],
            static r => r.Name,
            static r => r.OriginalName,
            (oldRule, newRule) => CompilePgRuleSql(schema, currentTableName, oldRule) == CompilePgRuleSql(schema, currentTableName, newRule),
            onDrop: oldRule => stmts.Add($"DROP RULE IF EXISTS {DataStudioDriverHelpers.QuoteDoubleQuote(oldRule.Name)} ON {qTable}"),
            onAdd: null);

        DiffNamedSubItems(
            original.Indexes ?? [],
            draft.Indexes ?? [],
            static i => i.Name,
            static i => i.OriginalName,
            (oldIdx, newIdx) => CompileCreateIndexSql(engine, draft.Database, schema, currentTableName, oldIdx) ==
                                CompileCreateIndexSql(engine, draft.Database, schema, currentTableName, newIdx) &&
                                string.Equals(oldIdx.Comment ?? string.Empty, newIdx.Comment ?? string.Empty, StringComparison.Ordinal),
            onDrop: oldIdx => stmts.Add($"DROP INDEX IF EXISTS {SchemaConnectionHelper.QuoteQualifiedObject(engine, draft.Database, schema, oldIdx.Name)}"),
            onAdd: null);

        DiffNamedSubItems(
            original.ForeignKeys ?? [],
            draft.ForeignKeys ?? [],
            static f => f.Name,
            static f => f.OriginalName,
            (a, b) => FormatForeignKeyConstraintClause(engine, draft.Database, schema, a) ==
                      FormatForeignKeyConstraintClause(engine, draft.Database, schema, b),
            onDrop: oldFk => stmts.Add($"ALTER TABLE {qTable} DROP CONSTRAINT IF EXISTS {DataStudioDriverHelpers.QuoteDoubleQuote(oldFk.Name)}"),
            onAdd: null);

        DiffNamedSubItems(
            original.Checks ?? [],
            draft.Checks ?? [],
            static c => c.Name,
            static c => c.OriginalName,
            static (a, b) => FormatCheckConstraintClause(engine, a) == FormatCheckConstraintClause(engine, b),
            onDrop: oldChk => stmts.Add($"ALTER TABLE {qTable} DROP CONSTRAINT IF EXISTS {DataStudioDriverHelpers.QuoteDoubleQuote(oldChk.Name)}"),
            onAdd: null);

        DiffNamedSubItems(
            original.Excludes ?? [],
            draft.Excludes ?? [],
            static x => x.Name,
            static x => x.OriginalName,
            static (a, b) => FormatPgExcludeConstraintClause(a) == FormatPgExcludeConstraintClause(b),
            onDrop: oldEx => stmts.Add($"ALTER TABLE {qTable} DROP CONSTRAINT IF EXISTS {DataStudioDriverHelpers.QuoteDoubleQuote(oldEx.Name)}"),
            onAdd: null);

        DiffNamedSubItems(
            original.UniqueKeys ?? [],
            draft.UniqueKeys ?? [],
            static u => u.Name,
            static u => u.OriginalName,
            static (a, b) => string.Equals(a.Name, b.Name, StringComparison.Ordinal) && a.Columns.SequenceEqual(b.Columns, StringComparer.Ordinal),
            onDrop: oldUq => stmts.Add($"ALTER TABLE {qTable} DROP CONSTRAINT IF EXISTS {DataStudioDriverHelpers.QuoteDoubleQuote(oldUq.Name)}"),
            onAdd: null);

        // 4. 主键变更前置删除旧主键
        var (matchedCols, addedCols, droppedCols) = MatchColumns(original.Columns, draft.Columns, StringComparer.Ordinal);
        var origPks = original.Columns.Where(static c => c.PrimaryKeyOrder is > 0).OrderBy(static c => c.PrimaryKeyOrder!.Value).Select(static c => c.Name).ToArray();
        var draftPks = draft.Columns.Where(static c => c.PrimaryKeyOrder is > 0).OrderBy(static c => c.PrimaryKeyOrder!.Value).Select(static c => c.Name).ToArray();
        var renamedMap = matchedCols.ToDictionary(static p => p.Orig.Name, static p => p.Draft.Name, StringComparer.Ordinal);
        var mappedOrigPks = origPks.Select(n => renamedMap.TryGetValue(n, out var nn) ? nn : n).ToArray();
        var pkChanged = !mappedOrigPks.SequenceEqual(draftPks, StringComparer.Ordinal);

        if (pkChanged && origPks.Length > 0)
        {
            var pkName = string.IsNullOrWhiteSpace(pgPkConstraintName) ? $"{origTableName}_pkey" : pgPkConstraintName;
            stmts.Add($"ALTER TABLE {qTable} DROP CONSTRAINT IF EXISTS {DataStudioDriverHelpers.QuoteDoubleQuote(pkName)}");
        }

        // 5. 列级删除, 重命名, 修改类型/非空/默认值与新增列
        foreach (var dropped in droppedCols)
        {
            stmts.Add($"ALTER TABLE {qTable} DROP COLUMN {DataStudioDriverHelpers.QuoteDoubleQuote(dropped.Name)}");
        }

        foreach (var (origCol, draftCol) in matchedCols)
        {
            if (!string.Equals(origCol.Name, draftCol.Name, StringComparison.Ordinal))
            {
                stmts.Add(
                    $"ALTER TABLE {qTable} RENAME COLUMN {DataStudioDriverHelpers.QuoteDoubleQuote(origCol.Name)} TO {DataStudioDriverHelpers.QuoteDoubleQuote(draftCol.Name)}");
            }

            var qCol = DataStudioDriverHelpers.QuoteDoubleQuote(draftCol.Name);
            var origType = FormatColumnType(engine, origCol);
            var draftType = FormatColumnType(engine, draftCol);
            if (!string.Equals(origType, draftType, StringComparison.OrdinalIgnoreCase))
            {
                stmts.Add($"ALTER TABLE {qTable} ALTER COLUMN {qCol} TYPE {draftType} USING {qCol}::{draftType}");
            }

            var origNotNull = !origCol.EffectiveNullable || origCol.PrimaryKeyOrder is > 0;
            var draftNotNull = !draftCol.EffectiveNullable || draftCol.PrimaryKeyOrder is > 0;
            if (origNotNull != draftNotNull)
            {
                stmts.Add($"ALTER TABLE {qTable} ALTER COLUMN {qCol} {(draftNotNull ? "SET NOT NULL" : "DROP NOT NULL")}");
            }

            if (!draftCol.EffectiveIsGenerated && !draftCol.AutoIncrement)
            {
                var origDef = (origCol.DefaultValue ?? string.Empty).Trim();
                var draftDef = (draftCol.DefaultValue ?? string.Empty).Trim();
                if (!string.Equals(origDef, draftDef, StringComparison.Ordinal))
                {
                    if (draftDef.Length == 0)
                    {
                        stmts.Add($"ALTER TABLE {qTable} ALTER COLUMN {qCol} DROP DEFAULT");
                    }
                    else
                    {
                        var defClause = FormatDefaultClause(engine, draftCol.DataType, draftDef);
                        stmts.Add($"ALTER TABLE {qTable} ALTER COLUMN {qCol} SET {defClause}");
                    }
                }
            }

            if (!string.Equals(origCol.Comment ?? string.Empty, draftCol.Comment ?? string.Empty, StringComparison.Ordinal))
            {
                var commentVal = string.IsNullOrWhiteSpace(draftCol.Comment)
                    ? "NULL"
                    : SchemaConnectionHelper.QuoteLiteral(engine, draftCol.Comment);
                stmts.Add($"COMMENT ON COLUMN {qTable}.{qCol} IS {commentVal}");
            }
        }

        foreach (var added in addedCols)
        {
            stmts.Add($"ALTER TABLE {qTable} ADD COLUMN {FormatColumnDefinition(engine, added, sqliteInlineAutoPk: false)}");
            if (!string.IsNullOrWhiteSpace(added.Comment))
            {
                var qCol = DataStudioDriverHelpers.QuoteDoubleQuote(added.Name);
                stmts.Add($"COMMENT ON COLUMN {qTable}.{qCol} IS {SchemaConnectionHelper.QuoteLiteral(engine, added.Comment)}");
            }
        }

        // 6. 重建变更后的主键, 约束, 索引, 规则, 触发器与表注释
        if (pkChanged && draftPks.Length > 0)
        {
            var pkColsSql = string.Join(", ", draftPks.Select(DataStudioDriverHelpers.QuoteDoubleQuote));
            stmts.Add($"ALTER TABLE {qTable} ADD PRIMARY KEY ({pkColsSql})");
        }

        DiffNamedSubItems(
            original.UniqueKeys ?? [],
            draft.UniqueKeys ?? [],
            static u => u.Name,
            static u => u.OriginalName,
            static (a, b) => string.Equals(a.Name, b.Name, StringComparison.Ordinal) && a.Columns.SequenceEqual(b.Columns, StringComparer.Ordinal),
            onDrop: null,
            onAdd: newUq =>
            {
                var cols = string.Join(", ", newUq.Columns.Select(DataStudioDriverHelpers.QuoteDoubleQuote));
                var conPrefix = string.IsNullOrWhiteSpace(newUq.Name)
                    ? string.Empty
                    : $"CONSTRAINT {DataStudioDriverHelpers.QuoteDoubleQuote(newUq.Name)} ";
                stmts.Add($"ALTER TABLE {qTable} ADD {conPrefix}UNIQUE ({cols})");
            });

        DiffNamedSubItems(
            original.Checks ?? [],
            draft.Checks ?? [],
            static c => c.Name,
            static c => c.OriginalName,
            static (a, b) => FormatCheckConstraintClause(engine, a) == FormatCheckConstraintClause(engine, b),
            onDrop: null,
            onAdd: newChk => stmts.Add($"ALTER TABLE {qTable} ADD {FormatCheckConstraintClause(engine, newChk)}"));

        DiffNamedSubItems(
            original.Excludes ?? [],
            draft.Excludes ?? [],
            static x => x.Name,
            static x => x.OriginalName,
            static (a, b) => FormatPgExcludeConstraintClause(a) == FormatPgExcludeConstraintClause(b),
            onDrop: null,
            onAdd: newEx => stmts.Add($"ALTER TABLE {qTable} ADD {FormatPgExcludeConstraintClause(newEx)}"));

        DiffNamedSubItems(
            original.ForeignKeys ?? [],
            draft.ForeignKeys ?? [],
            static f => f.Name,
            static f => f.OriginalName,
            (a, b) => FormatForeignKeyConstraintClause(engine, draft.Database, schema, a) ==
                      FormatForeignKeyConstraintClause(engine, draft.Database, schema, b),
            onDrop: null,
            onAdd: newFk => stmts.Add($"ALTER TABLE {qTable} ADD {FormatForeignKeyConstraintClause(engine, draft.Database, schema, newFk)}"));

        DiffNamedSubItems(
            original.Indexes ?? [],
            draft.Indexes ?? [],
            static i => i.Name,
            static i => i.OriginalName,
            (oldIdx, newIdx) => CompileCreateIndexSql(engine, draft.Database, schema, currentTableName, oldIdx) ==
                                CompileCreateIndexSql(engine, draft.Database, schema, currentTableName, newIdx) &&
                                string.Equals(oldIdx.Comment ?? string.Empty, newIdx.Comment ?? string.Empty, StringComparison.Ordinal),
            onDrop: null,
            onAdd: newIdx =>
            {
                stmts.Add(CompileCreateIndexSql(engine, draft.Database, schema, currentTableName, newIdx));
                if (!string.IsNullOrWhiteSpace(newIdx.Comment))
                {
                    var qIdx = SchemaConnectionHelper.QuoteQualifiedObject(engine, draft.Database, schema, newIdx.Name);
                    stmts.Add($"COMMENT ON INDEX {qIdx} IS {SchemaConnectionHelper.QuoteLiteral(engine, newIdx.Comment)}");
                }
            });

        DiffNamedSubItems(
            original.Rules ?? [],
            draft.Rules ?? [],
            static r => r.Name,
            static r => r.OriginalName,
            (oldRule, newRule) => CompilePgRuleSql(schema, currentTableName, oldRule) == CompilePgRuleSql(schema, currentTableName, newRule),
            onDrop: null,
            onAdd: newRule => stmts.Add(CompilePgRuleSql(schema, currentTableName, newRule)));

        DiffNamedSubItems(
            original.Triggers ?? [],
            draft.Triggers ?? [],
            static t => t.Name,
            static t => t.OriginalName,
            (oldTrig, newTrig) => CompileCreateTriggerSql(engine, draft.Database, schema, currentTableName, oldTrig) ==
                                  CompileCreateTriggerSql(engine, draft.Database, schema, currentTableName, newTrig),
            onDrop: null,
            onAdd: newTrig => stmts.Add(CompileCreateTriggerSql(engine, draft.Database, schema, currentTableName, newTrig)));

        if (!string.Equals(original.Comment ?? string.Empty, draft.Comment ?? string.Empty, StringComparison.Ordinal))
        {
            var tblComment = string.IsNullOrWhiteSpace(draft.Comment)
                ? "NULL"
                : SchemaConnectionHelper.QuoteLiteral(engine, draft.Comment);
            stmts.Add($"COMMENT ON TABLE {qTable} IS {tblComment}");
        }

        return stmts.ToArray();
    }

    /// <summary>
    /// 编译 MySQL 已有表的差量 ALTER TABLE 语句序列
    /// </summary>
    /// <param name="original">原始表 AST</param>
    /// <param name="draft">目标表 AST</param>
    /// <returns>有序差量 SQL 语句数组</returns>
    private static string[] CompileMySqlDeltaStatements(TableDesignAst original, TableDesignAst draft)
    {
        var stmts = new List<string>();
        const string engine = DataStudioEngines.MySql;
        var db = draft.Database ?? draft.Schema ?? original.Database ?? original.Schema;
        var origTableName = original.EffectiveName;
        var draftTableName = draft.EffectiveName;
        var currentTableName = origTableName;
        var qTable = SchemaConnectionHelper.QuoteQualifiedObject(engine, db, db, currentTableName);

        if (!string.Equals(origTableName, draftTableName, StringComparison.OrdinalIgnoreCase))
        {
            var qNew = SchemaConnectionHelper.QuoteQualifiedObject(engine, db, db, draftTableName);
            stmts.Add($"RENAME TABLE {qTable} TO {qNew}");
            currentTableName = draftTableName;
            qTable = qNew;
        }

        // 先删除变更或移除的触发器, 外键, 检查, 唯一键与索引
        DiffNamedSubItems(
            original.Triggers ?? [],
            draft.Triggers ?? [],
            static t => t.Name,
            static t => t.OriginalName,
            (a, b) => CompileCreateTriggerSql(engine, db, db, currentTableName, a) ==
                      CompileCreateTriggerSql(engine, db, db, currentTableName, b),
            onDrop: oldTrig => stmts.Add($"DROP TRIGGER IF EXISTS {SchemaConnectionHelper.QuoteQualifiedObject(engine, db, db, oldTrig.Name)}"),
            onAdd: null);

        DiffNamedSubItems(
            original.ForeignKeys ?? [],
            draft.ForeignKeys ?? [],
            static f => f.Name,
            static f => f.OriginalName,
            (a, b) => FormatForeignKeyConstraintClause(engine, db, db, a) == FormatForeignKeyConstraintClause(engine, db, db, b),
            onDrop: oldFk => stmts.Add($"ALTER TABLE {qTable} DROP FOREIGN KEY {DataStudioDriverHelpers.QuoteBacktick(oldFk.Name)}"),
            onAdd: null);

        DiffNamedSubItems(
            original.Checks ?? [],
            draft.Checks ?? [],
            static c => c.Name,
            static c => c.OriginalName,
            static (a, b) => FormatCheckConstraintClause(engine, a) == FormatCheckConstraintClause(engine, b),
            onDrop: oldChk => stmts.Add($"ALTER TABLE {qTable} DROP CHECK {DataStudioDriverHelpers.QuoteBacktick(oldChk.Name)}"),
            onAdd: null);

        DiffNamedSubItems(
            original.UniqueKeys ?? [],
            draft.UniqueKeys ?? [],
            static u => u.Name,
            static u => u.OriginalName,
            static (a, b) => string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase) &&
                             a.Columns.SequenceEqual(b.Columns, StringComparer.OrdinalIgnoreCase),
            onDrop: oldUq => stmts.Add($"ALTER TABLE {qTable} DROP INDEX {DataStudioDriverHelpers.QuoteBacktick(oldUq.Name)}"),
            onAdd: null);

        DiffNamedSubItems(
            original.Indexes ?? [],
            draft.Indexes ?? [],
            static i => i.Name,
            static i => i.OriginalName,
            (a, b) => CompileCreateIndexSql(engine, db, db, currentTableName, a) == CompileCreateIndexSql(engine, db, db, currentTableName, b),
            onDrop: oldIdx => stmts.Add($"DROP INDEX {DataStudioDriverHelpers.QuoteBacktick(oldIdx.Name)} ON {qTable}"),
            onAdd: null);

        var (matchedCols, addedCols, droppedCols) = MatchColumns(original.Columns, draft.Columns, StringComparer.OrdinalIgnoreCase);

        var origPks = original.Columns.Where(static c => c.PrimaryKeyOrder is > 0).OrderBy(static c => c.PrimaryKeyOrder!.Value).Select(static c => c.Name).ToArray();
        var draftPks = draft.Columns.Where(static c => c.PrimaryKeyOrder is > 0).OrderBy(static c => c.PrimaryKeyOrder!.Value).Select(static c => c.Name).ToArray();
        var renamedMap = matchedCols.ToDictionary(static p => p.Orig.Name, static p => p.Draft.Name, StringComparer.OrdinalIgnoreCase);
        var mappedOrigPks = origPks.Select(n => renamedMap.TryGetValue(n, out var nn) ? nn : n).ToArray();
        var pkChanged = !mappedOrigPks.SequenceEqual(draftPks, StringComparer.OrdinalIgnoreCase);

        if (pkChanged && origPks.Length > 0)
        {
            // 若旧自增列不再为主键, 需先移除 AUTO_INCREMENT 才能 DROP PRIMARY KEY
            foreach (var (origCol, draftCol) in matchedCols)
            {
                if (origCol.AutoIncrement && !draftCol.AutoIncrement)
                {
                    stmts.Add($"ALTER TABLE {qTable} MODIFY COLUMN {FormatColumnDefinition(engine, draftCol, false)}");
                }
            }

            stmts.Add($"ALTER TABLE {qTable} DROP PRIMARY KEY");
        }

        foreach (var dropped in droppedCols)
        {
            stmts.Add($"ALTER TABLE {qTable} DROP COLUMN {DataStudioDriverHelpers.QuoteBacktick(dropped.Name)}");
        }

        foreach (var (origCol, draftCol) in matchedCols)
        {
            var origDefSql = FormatColumnDefinition(engine, origCol with { Name = draftCol.Name }, false);
            var draftDefSql = FormatColumnDefinition(engine, draftCol, false);
            if (!string.Equals(origCol.Name, draftCol.Name, StringComparison.Ordinal))
            {
                stmts.Add($"ALTER TABLE {qTable} CHANGE COLUMN {DataStudioDriverHelpers.QuoteBacktick(origCol.Name)} {draftDefSql}");
            }
            else if (!string.Equals(origDefSql, draftDefSql, StringComparison.Ordinal))
            {
                stmts.Add($"ALTER TABLE {qTable} MODIFY COLUMN {draftDefSql}");
            }
        }

        foreach (var added in addedCols)
        {
            stmts.Add($"ALTER TABLE {qTable} ADD COLUMN {FormatColumnDefinition(engine, added, false)}");
        }

        if (pkChanged && draftPks.Length > 0)
        {
            var pkSql = string.Join(", ", draftPks.Select(DataStudioDriverHelpers.QuoteBacktick));
            stmts.Add($"ALTER TABLE {qTable} ADD PRIMARY KEY ({pkSql})");
        }

        DiffNamedSubItems(
            original.UniqueKeys ?? [],
            draft.UniqueKeys ?? [],
            static u => u.Name,
            static u => u.OriginalName,
            static (a, b) => string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase) &&
                             a.Columns.SequenceEqual(b.Columns, StringComparer.OrdinalIgnoreCase),
            onDrop: null,
            onAdd: newUq =>
            {
                var cols = string.Join(", ", newUq.Columns.Select(DataStudioDriverHelpers.QuoteBacktick));
                var prefix = string.IsNullOrWhiteSpace(newUq.Name) ? string.Empty : $"CONSTRAINT {DataStudioDriverHelpers.QuoteBacktick(newUq.Name)} ";
                stmts.Add($"ALTER TABLE {qTable} ADD {prefix}UNIQUE ({cols})");
            });

        DiffNamedSubItems(
            original.Checks ?? [],
            draft.Checks ?? [],
            static c => c.Name,
            static c => c.OriginalName,
            static (a, b) => FormatCheckConstraintClause(engine, a) == FormatCheckConstraintClause(engine, b),
            onDrop: null,
            onAdd: newChk => stmts.Add($"ALTER TABLE {qTable} ADD {FormatCheckConstraintClause(engine, newChk)}"));

        DiffNamedSubItems(
            original.ForeignKeys ?? [],
            draft.ForeignKeys ?? [],
            static f => f.Name,
            static f => f.OriginalName,
            (a, b) => FormatForeignKeyConstraintClause(engine, db, db, a) == FormatForeignKeyConstraintClause(engine, db, db, b),
            onDrop: null,
            onAdd: newFk => stmts.Add($"ALTER TABLE {qTable} ADD {FormatForeignKeyConstraintClause(engine, db, db, newFk)}"));

        DiffNamedSubItems(
            original.Indexes ?? [],
            draft.Indexes ?? [],
            static i => i.Name,
            static i => i.OriginalName,
            (a, b) => CompileCreateIndexSql(engine, db, db, currentTableName, a) == CompileCreateIndexSql(engine, db, db, currentTableName, b),
            onDrop: null,
            onAdd: newIdx => stmts.Add(CompileCreateIndexSql(engine, db, db, currentTableName, newIdx)));

        DiffNamedSubItems(
            original.Triggers ?? [],
            draft.Triggers ?? [],
            static t => t.Name,
            static t => t.OriginalName,
            (a, b) => CompileCreateTriggerSql(engine, db, db, currentTableName, a) ==
                      CompileCreateTriggerSql(engine, db, db, currentTableName, b),
            onDrop: null,
            onAdd: newTrig => stmts.Add(CompileCreateTriggerSql(engine, db, db, currentTableName, newTrig)));

        // 表选项与表注释修改
        var tableOptMods = new List<string>();
        if (!string.IsNullOrWhiteSpace(draft.Options?.EffectiveMysqlEngine) &&
            !string.Equals(original.Options?.EffectiveMysqlEngine, draft.Options.EffectiveMysqlEngine, StringComparison.OrdinalIgnoreCase))
        {
            tableOptMods.Add($"ENGINE={SchemaConnectionHelper.SanitizeDataType(draft.Options.EffectiveMysqlEngine)}");
        }

        if (!string.IsNullOrWhiteSpace(draft.Options?.Charset) &&
            !string.Equals(original.Options?.Charset, draft.Options.Charset, StringComparison.OrdinalIgnoreCase))
        {
            tableOptMods.Add($"CHARACTER SET {SchemaConnectionHelper.SanitizeDataType(draft.Options.Charset)}");
        }

        if (!string.IsNullOrWhiteSpace(draft.Options?.Collation) &&
            !string.Equals(original.Options?.Collation, draft.Options.Collation, StringComparison.OrdinalIgnoreCase))
        {
            tableOptMods.Add($"COLLATE {SchemaConnectionHelper.SanitizeDataType(draft.Options.Collation)}");
        }

        if (draft.Options?.EffectiveAutoIncrement is > 0 &&
            original.Options?.EffectiveAutoIncrement != draft.Options.EffectiveAutoIncrement)
        {
            tableOptMods.Add($"AUTO_INCREMENT={draft.Options.EffectiveAutoIncrement.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        if (!string.Equals(original.Comment ?? string.Empty, draft.Comment ?? string.Empty, StringComparison.Ordinal))
        {
            tableOptMods.Add($"COMMENT={SchemaConnectionHelper.QuoteLiteral(engine, draft.Comment)}");
        }

        if (tableOptMods.Count > 0)
        {
            stmts.Add($"ALTER TABLE {qTable} {string.Join(", ", tableOptMods)}");
        }

        return stmts.ToArray();
    }

    /// <summary>
    /// 判定 SQLite 已有表修改能否走原生轻量 ALTER TABLE, 否则自动生成安全事务表重建迁移脚本
    /// </summary>
    /// <param name="original">原始表 AST</param>
    /// <param name="draft">目标表 AST</param>
    /// <returns>迁移语句数组与是否触发重建标志</returns>
    private static (string[] Statements, bool RequiresSqliteRebuild) CompileSqliteDeltaOrRebuild(
        TableDesignAst original,
        TableDesignAst draft)
    {
        const string engine = DataStudioEngines.Sqlite;
        var (matchedCols, addedCols, droppedCols) = MatchColumns(original.Columns, draft.Columns, StringComparer.OrdinalIgnoreCase);

        var requiresRebuild = droppedCols.Count > 0;

        // 检查存量列是否发生顺序重排或类型/非空/默认值/生成列/主键/注释修改
        if (!requiresRebuild)
        {
            var prevOrigIdx = -1;
            foreach (var (origCol, draftCol) in matchedCols)
            {
                var origIdx = Array.FindIndex(original.Columns, c => string.Equals(c.Name, origCol.Name, StringComparison.OrdinalIgnoreCase));
                if (origIdx < prevOrigIdx)
                {
                    requiresRebuild = true;
                    break;
                }

                prevOrigIdx = origIdx;

                var normalizedOrig = FormatColumnDefinition(engine, origCol with { Name = draftCol.Name }, false);
                var normalizedDraft = FormatColumnDefinition(engine, draftCol, false);
                if (!string.Equals(normalizedOrig, normalizedDraft, StringComparison.Ordinal) ||
                    origCol.PrimaryKeyOrder != draftCol.PrimaryKeyOrder ||
                    origCol.AutoIncrement != draftCol.AutoIncrement ||
                    !string.Equals(origCol.Comment ?? string.Empty, draftCol.Comment ?? string.Empty, StringComparison.Ordinal))
                {
                    requiresRebuild = true;
                    break;
                }
            }
        }

        // 检查新增列是否全部位于末尾且满足 SQLite ADD COLUMN 原生约束
        if (!requiresRebuild && addedCols.Count > 0)
        {
            var firstAddedPos = draft.Columns.Length;
            foreach (var added in addedCols)
            {
                var pos = Array.FindIndex(draft.Columns, c => string.Equals(c.Name, added.Name, StringComparison.OrdinalIgnoreCase));
                if (pos < firstAddedPos)
                {
                    firstAddedPos = pos;
                }

                if (added.PrimaryKeyOrder is > 0 ||
                    added.AutoIncrement ||
                    (added.EffectiveIsGenerated && string.Equals(added.GeneratedKind, "STORED", StringComparison.OrdinalIgnoreCase)) ||
                    (!added.EffectiveNullable && string.IsNullOrWhiteSpace(added.DefaultValue)) ||
                    !string.IsNullOrWhiteSpace(added.Comment))
                {
                    requiresRebuild = true;
                    break;
                }
            }

            if (firstAddedPos < matchedCols.Count)
            {
                requiresRebuild = true;
            }
        }

        // 检查表级约束, 存储选项与表注释是否变化
        if (!requiresRebuild)
        {
            var origOpt = original.Options ?? new TableStorageOptions();
            var draftOpt = draft.Options ?? new TableStorageOptions();
            if (origOpt.WithoutRowId != draftOpt.WithoutRowId ||
                origOpt.Strict != draftOpt.Strict ||
                !string.Equals(original.Comment ?? string.Empty, draft.Comment ?? string.Empty, StringComparison.Ordinal) ||
                !ConstraintsIdentical(engine, original, draft))
            {
                requiresRebuild = true;
            }
        }

        if (requiresRebuild)
        {
            return (BuildSqliteRebuildStatements(original, draft), true);
        }

        // 原生轻量 SQLite ALTER TABLE 路径
        var stmts = new List<string>();
        var origTableName = original.EffectiveName;
        var draftTableName = draft.EffectiveName;
        var currentTable = origTableName;
        var qTable = DataStudioDriverHelpers.QuoteDoubleQuote(currentTable);

        if (!string.Equals(origTableName, draftTableName, StringComparison.Ordinal))
        {
            stmts.Add($"ALTER TABLE {qTable} RENAME TO {DataStudioDriverHelpers.QuoteDoubleQuote(draftTableName)}");
            currentTable = draftTableName;
            qTable = DataStudioDriverHelpers.QuoteDoubleQuote(currentTable);
        }

        foreach (var (origCol, draftCol) in matchedCols)
        {
            if (!string.Equals(origCol.Name, draftCol.Name, StringComparison.Ordinal))
            {
                stmts.Add(
                    $"ALTER TABLE {qTable} RENAME COLUMN {DataStudioDriverHelpers.QuoteDoubleQuote(origCol.Name)} TO {DataStudioDriverHelpers.QuoteDoubleQuote(draftCol.Name)}");
            }
        }

        foreach (var added in addedCols)
        {
            stmts.Add($"ALTER TABLE {qTable} ADD COLUMN {FormatColumnDefinition(engine, added, false)}");
        }

        DiffNamedSubItems(
            original.Triggers ?? [],
            draft.Triggers ?? [],
            static t => t.Name,
            static t => t.OriginalName,
            (a, b) => CompileCreateTriggerSql(engine, "main", "main", currentTable, a) ==
                      CompileCreateTriggerSql(engine, "main", "main", currentTable, b),
            onDrop: oldTrig => stmts.Add($"DROP TRIGGER IF EXISTS {DataStudioDriverHelpers.QuoteDoubleQuote(oldTrig.Name)}"),
            onAdd: newTrig => stmts.Add(CompileCreateTriggerSql(engine, "main", "main", currentTable, newTrig)));

        DiffNamedSubItems(
            original.Indexes ?? [],
            draft.Indexes ?? [],
            static i => i.Name,
            static i => i.OriginalName,
            (a, b) => CompileCreateIndexSql(engine, "main", "main", currentTable, a) ==
                      CompileCreateIndexSql(engine, "main", "main", currentTable, b),
            onDrop: oldIdx => stmts.Add($"DROP INDEX IF EXISTS {DataStudioDriverHelpers.QuoteDoubleQuote(oldIdx.Name)}"),
            onAdd: newIdx => stmts.Add(CompileCreateIndexSql(engine, "main", "main", currentTable, newIdx)));

        return (stmts.ToArray(), false);
    }

    /// <summary>
    /// 生成 SQLite 安全的事务性临时表重建脚本 (关闭外键检查 -> 建临时表 -> 拷贝重叠列数据 -> 删旧表 -> 改名 -> 重建索引触发器 -> 提交并开启外键)
    /// </summary>
    /// <param name="original">原始表 AST</param>
    /// <param name="draft">目标表 AST</param>
    /// <returns>完整 SQLite 事务重建语句数组</returns>
    private static string[] BuildSqliteRebuildStatements(TableDesignAst original, TableDesignAst draft)
    {
        const string engine = DataStudioEngines.Sqlite;
        var origName = original.EffectiveName;
        var draftName = draft.EffectiveName;
        var tempTableName = $"_mistyberry_rebuild_{draftName}";
        var qTemp = DataStudioDriverHelpers.QuoteDoubleQuote(tempTableName);
        var qOld = DataStudioDriverHelpers.QuoteDoubleQuote(origName);
        var qNew = DataStudioDriverHelpers.QuoteDoubleQuote(draftName);

        var stmts = new List<string>
        {
            "PRAGMA foreign_keys=OFF",
            "BEGIN TRANSACTION",
            CompileCreateTableCoreSql(engine, draft, tempTableName, omitForeignKeys: false),
        };

        var (matchedCols, _, _) = MatchColumns(original.Columns, draft.Columns, StringComparer.OrdinalIgnoreCase);
        // 排除目标表中由引擎自动计算的生成列
        var copyPairs = matchedCols
            .Where(static pair => !pair.Draft.EffectiveIsGenerated)
            .ToArray();

        if (copyPairs.Length > 0)
        {
            var destCols = string.Join(", ", copyPairs.Select(static p => DataStudioDriverHelpers.QuoteDoubleQuote(p.Draft.Name)));
            var srcCols = string.Join(", ", copyPairs.Select(static p => DataStudioDriverHelpers.QuoteDoubleQuote(p.Orig.Name)));
            stmts.Add($"INSERT INTO {qTemp} ({destCols}) SELECT {srcCols} FROM {qOld}");
        }

        stmts.Add($"DROP TABLE {qOld}");
        stmts.Add($"ALTER TABLE {qTemp} RENAME TO {qNew}");

        foreach (var idx in draft.Indexes ?? [])
        {
            stmts.Add(CompileCreateIndexSql(engine, "main", "main", draftName, idx));
        }

        foreach (var trig in draft.Triggers ?? [])
        {
            stmts.Add(CompileCreateTriggerSql(engine, "main", "main", draftName, trig));
        }

        stmts.Add("COMMIT");
        stmts.Add("PRAGMA foreign_keys=ON");
        return stmts.ToArray();
    }

    /// <summary>
    /// 判断两个表 AST 的唯一键, 检查约束与外键约束集合是否完全一致
    /// </summary>
    /// <param name="engine">引擎标识</param>
    /// <param name="a">左表 AST</param>
    /// <param name="b">右表 AST</param>
    /// <returns>完全一致时返回 true</returns>
    private static bool ConstraintsIdentical(string engine, TableDesignAst a, TableDesignAst b)
    {
        var aUqs = (a.UniqueKeys ?? []).Select(static u => string.Join(',', u.Columns)).OrderBy(static s => s, StringComparer.OrdinalIgnoreCase);
        var bUqs = (b.UniqueKeys ?? []).Select(static u => string.Join(',', u.Columns)).OrderBy(static s => s, StringComparer.OrdinalIgnoreCase);
        if (!aUqs.SequenceEqual(bUqs, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        var aChks = (a.Checks ?? []).Select(c => FormatCheckConstraintClause(engine, c)).OrderBy(static s => s, StringComparer.Ordinal);
        var bChks = (b.Checks ?? []).Select(c => FormatCheckConstraintClause(engine, c)).OrderBy(static s => s, StringComparer.Ordinal);
        if (!aChks.SequenceEqual(bChks, StringComparer.Ordinal))
        {
            return false;
        }

        var aFks = (a.ForeignKeys ?? []).Select(f => FormatForeignKeyConstraintClause(engine, a.Database, a.Schema, f)).OrderBy(static s => s, StringComparer.Ordinal);
        var bFks = (b.ForeignKeys ?? []).Select(f => FormatForeignKeyConstraintClause(engine, b.Database, b.Schema, f)).OrderBy(static s => s, StringComparer.Ordinal);
        return aFks.SequenceEqual(bFks, StringComparer.Ordinal);
    }

    /// <summary>
    /// 按 OriginalName, Id 与当前 Name 三级优先级配对修改前后的列集合, 精确区分重命名列与增删列
    /// </summary>
    /// <param name="origColumns">原始列数组</param>
    /// <param name="draftColumns">草稿列数组</param>
    /// <param name="comparer">名称比较器</param>
    /// <returns>已配对列对, 新增列与删除列三元组</returns>
    private static (List<(TableColumnDesign Orig, TableColumnDesign Draft)> Matched, List<TableColumnDesign> Added, List<TableColumnDesign> Dropped)
        MatchColumns(
            IReadOnlyList<TableColumnDesign> origColumns,
            IReadOnlyList<TableColumnDesign> draftColumns,
            StringComparer comparer)
    {
        var usedOrigIndices = new HashSet<int>();
        var matched = new List<(TableColumnDesign Orig, TableColumnDesign Draft)>();
        var added = new List<TableColumnDesign>();

        foreach (var dCol in draftColumns)
        {
            var foundIdx = -1;
            if (!string.IsNullOrWhiteSpace(dCol.OriginalName))
            {
                for (var i = 0; i < origColumns.Count; i++)
                {
                    if (!usedOrigIndices.Contains(i) && comparer.Equals(origColumns[i].Name, dCol.OriginalName.Trim()))
                    {
                        foundIdx = i;
                        break;
                    }
                }
            }

            if (foundIdx < 0 && !string.IsNullOrWhiteSpace(dCol.Id))
            {
                for (var i = 0; i < origColumns.Count; i++)
                {
                    if (!usedOrigIndices.Contains(i) &&
                        !string.IsNullOrWhiteSpace(origColumns[i].Id) &&
                        string.Equals(origColumns[i].Id, dCol.Id, StringComparison.Ordinal))
                    {
                        foundIdx = i;
                        break;
                    }
                }
            }

            if (foundIdx < 0)
            {
                for (var i = 0; i < origColumns.Count; i++)
                {
                    if (!usedOrigIndices.Contains(i) && comparer.Equals(origColumns[i].Name, dCol.Name.Trim()))
                    {
                        foundIdx = i;
                        break;
                    }
                }
            }

            if (foundIdx >= 0)
            {
                usedOrigIndices.Add(foundIdx);
                matched.Add((origColumns[foundIdx], dCol));
            }
            else
            {
                added.Add(dCol);
            }
        }

        var dropped = new List<TableColumnDesign>();
        for (var i = 0; i < origColumns.Count; i++)
        {
            if (!usedOrigIndices.Contains(i))
            {
                dropped.Add(origColumns[i]);
            }
        }

        return (matched, added, dropped);
    }

    /// <summary>
    /// 通用比对表内命名子项 (索引, 外键, 唯一键, 检查, 排他, 规则, 触发器) 并在发生变化或删除新增时触发回调
    /// </summary>
    /// <typeparam name="T">子项记录类型</typeparam>
    /// <param name="originals">原始子项列表</param>
    /// <param name="drafts">草稿子项列表</param>
    /// <param name="nameSelector">当前名称提取器</param>
    /// <param name="origNameSelector">原始名称提取器</param>
    /// <param name="equalsPredicate">语义相等判断器</param>
    /// <param name="onDrop">需要移除旧子项时的回调</param>
    /// <param name="onAdd">需要创建新子项时的回调</param>
    private static void DiffNamedSubItems<T>(
        IReadOnlyList<T> originals,
        IReadOnlyList<T> drafts,
        Func<T, string> nameSelector,
        Func<T, string?> origNameSelector,
        Func<T, T, bool> equalsPredicate,
        Action<T>? onDrop,
        Action<T>? onAdd)
    {
        var matchedOrig = new HashSet<int>();
        var matchedPairs = new List<(int OrigIndex, T DraftItem)>();
        var pureAdded = new List<T>();

        foreach (var d in drafts)
        {
            var refName = !string.IsNullOrWhiteSpace(origNameSelector(d)) ? origNameSelector(d)! : nameSelector(d);
            var idx = -1;
            for (var i = 0; i < originals.Count; i++)
            {
                if (!matchedOrig.Contains(i) &&
                    string.Equals(nameSelector(originals[i]), refName, StringComparison.OrdinalIgnoreCase))
                {
                    idx = i;
                    break;
                }
            }

            if (idx >= 0)
            {
                matchedOrig.Add(idx);
                matchedPairs.Add((idx, d));
            }
            else
            {
                pureAdded.Add(d);
            }
        }

        if (onDrop is not null)
        {
            for (var i = 0; i < originals.Count; i++)
            {
                if (!matchedOrig.Contains(i))
                {
                    onDrop(originals[i]);
                }
            }

            foreach (var (origIdx, draftItem) in matchedPairs)
            {
                if (!equalsPredicate(originals[origIdx], draftItem))
                {
                    onDrop(originals[origIdx]);
                }
            }
        }

        if (onAdd is not null)
        {
            foreach (var (origIdx, draftItem) in matchedPairs)
            {
                if (!equalsPredicate(originals[origIdx], draftItem))
                {
                    onAdd(draftItem);
                }
            }

            foreach (var added in pureAdded)
            {
                onAdd(added);
            }
        }
    }

    /// <summary>
    /// 读取 MySQL 当前表各列完整定义并生成零属性丢失的 ALTER TABLE MODIFY COLUMN FIRST / AFTER 物理重排语句
    /// </summary>
    /// <param name="settings">目标库连接参数</param>
    /// <param name="database">数据库名称</param>
    /// <param name="table">表名称</param>
    /// <param name="desiredOrder">期望列名排列数组</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>生成的 ALTER TABLE 语句数组</returns>
    private static async Task<string[]> BuildMySqlPhysicalReorderStatementsAsync(
        DataStudioConnectionSettings settings,
        string database,
        string table,
        string[] desiredOrder,
        CancellationToken ct)
    {
        var currentDefs = new List<(string Name, string FullDefinition)>();
        await using (var conn = await SchemaConnectionHelper.OpenMySqlConnectionAsync(settings, 30, ct))
        {
            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = """
                                  SELECT COLUMN_NAME,
                                         DATA_TYPE,
                                         COLUMN_TYPE,
                                         IS_NULLABLE,
                                         COLUMN_DEFAULT,
                                         EXTRA,
                                         GENERATION_EXPRESSION,
                                         CHARACTER_SET_NAME,
                                         COLLATION_NAME,
                                         COLUMN_COMMENT
                                  FROM information_schema.COLUMNS
                                  WHERE TABLE_SCHEMA = @db
                                    AND TABLE_NAME = @table
                                  ORDER BY ORDINAL_POSITION;
                                  """;
                DataStudioDriverHelpers.AddParameter(cmd, "@db", database);
                DataStudioDriverHelpers.AddParameter(cmd, "@table", table);
                await using (var reader = await cmd.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        var colName = reader.GetString(0);
                        var dataType = reader.GetString(1);
                        var colType = reader.GetString(2);
                        var isNullable = string.Equals(reader.GetString(3), "YES", StringComparison.OrdinalIgnoreCase);
                        var colDefault = reader.IsDBNull(4) ? null : Convert.ToString(reader.GetValue(4), CultureInfo.InvariantCulture);
                        var extra = reader.IsDBNull(5) ? string.Empty : reader.GetString(5);
                        var genExpr = reader.IsDBNull(6) || string.IsNullOrWhiteSpace(reader.GetString(6)) ? null : reader.GetString(6);
                        var charset = reader.IsDBNull(7) ? null : reader.GetString(7);
                        var collation = reader.IsDBNull(8) ? null : reader.GetString(8);
                        var comment = reader.IsDBNull(9) || string.IsNullOrWhiteSpace(reader.GetString(9)) ? null : reader.GetString(9);

                        var sb = new StringBuilder();
                        sb.Append(DataStudioDriverHelpers.QuoteBacktick(colName)).Append(' ').Append(colType);

                        if (!string.IsNullOrWhiteSpace(charset))
                        {
                            sb.Append(" CHARACTER SET ").Append(charset);
                        }

                        if (!string.IsNullOrWhiteSpace(collation))
                        {
                            sb.Append(" COLLATE ").Append(collation);
                        }

                        var isVirtual = extra.Contains("VIRTUAL GENERATED", StringComparison.OrdinalIgnoreCase);
                        var isStored = extra.Contains("STORED GENERATED", StringComparison.OrdinalIgnoreCase);
                        if ((isVirtual || isStored) && !string.IsNullOrWhiteSpace(genExpr))
                        {
                            sb.Append(" GENERATED ALWAYS AS (").Append(genExpr).Append(") ").Append(isStored ? "STORED" : "VIRTUAL");
                            if (!isNullable)
                            {
                                sb.Append(" NOT NULL");
                            }
                        }
                        else
                        {
                            sb.Append(isNullable ? " NULL" : " NOT NULL");
                            if (colDefault is not null && !extra.Contains("auto_increment", StringComparison.OrdinalIgnoreCase))
                            {
                                if (extra.Contains("DEFAULT_GENERATED", StringComparison.OrdinalIgnoreCase))
                                {
                                    sb.Append(" DEFAULT ").Append(colDefault);
                                }
                                else
                                {
                                    sb.Append(' ').Append(FormatDefaultClause(DataStudioEngines.MySql, dataType, colDefault));
                                }
                            }

                            if (extra.Contains("auto_increment", StringComparison.OrdinalIgnoreCase))
                            {
                                sb.Append(" AUTO_INCREMENT");
                            }

                            if (extra.Contains("on update CURRENT_TIMESTAMP", StringComparison.OrdinalIgnoreCase))
                            {
                                sb.Append(" ON UPDATE CURRENT_TIMESTAMP");
                            }
                        }

                        if (!string.IsNullOrWhiteSpace(comment))
                        {
                            sb.Append(" COMMENT ").Append(SchemaConnectionHelper.QuoteLiteral(DataStudioEngines.MySql, comment));
                        }

                        currentDefs.Add((colName, sb.ToString()));
                    }
                }
            }
        }

        if (currentDefs.Count == 0)
        {
            throw new DataStudioException(404, "db_table_not_found", $"未找到 MySQL 数据表: {database}.{table}");
        }

        var byName = currentDefs.ToDictionary(static d => d.Name, static d => d, StringComparer.OrdinalIgnoreCase);
        var ordered = new List<(string Name, string FullDefinition)>(currentDefs.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var reqCol in desiredOrder)
        {
            if (!string.IsNullOrWhiteSpace(reqCol) &&
                byName.TryGetValue(reqCol.Trim(), out var item) &&
                seen.Add(item.Name))
            {
                ordered.Add(item);
            }
        }

        foreach (var origItem in currentDefs)
        {
            if (seen.Add(origItem.Name))
            {
                ordered.Add(origItem);
            }
        }

        if (ordered.Select(static x => x.Name).SequenceEqual(currentDefs.Select(static x => x.Name), StringComparer.Ordinal))
        {
            return [];
        }

        var clauses = new List<string>(ordered.Count);
        for (var i = 0; i < ordered.Count; i++)
        {
            var posSql = i == 0
                ? "FIRST"
                : $"AFTER {DataStudioDriverHelpers.QuoteBacktick(ordered[i - 1].Name)}";
            clauses.Add($"MODIFY COLUMN {ordered[i].FullDefinition} {posSql}");
        }

        var qTable = $"{DataStudioDriverHelpers.QuoteBacktick(database)}.{DataStudioDriverHelpers.QuoteBacktick(table)}";
        return [$"ALTER TABLE {qTable}\n    {string.Join(",\n    ", clauses)}"];
    }

    /// <summary>
    /// 按指定列名排列顺序重排表设计列数组并保留遗漏列在末尾
    /// </summary>
    /// <param name="columns">原始列数组</param>
    /// <param name="desiredOrder">期望列名顺序</param>
    /// <returns>重排后的列数组</returns>
    private static TableColumnDesign[] ApplyColumnPermutation(TableColumnDesign[] columns, string[] desiredOrder)
    {
        var map = columns.ToDictionary(static c => c.Name, static c => c, StringComparer.OrdinalIgnoreCase);
        var result = new List<TableColumnDesign>(columns.Length);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var name in desiredOrder)
        {
            if (!string.IsNullOrWhiteSpace(name) &&
                map.TryGetValue(name.Trim(), out var col) &&
                seen.Add(col.Name))
            {
                result.Add(col);
            }
        }

        foreach (var col in columns)
        {
            if (seen.Add(col.Name))
            {
                result.Add(col);
            }
        }

        return result.ToArray();
    }

    /// <summary>
    /// 检查两个列数组的列名顺序是否完全相同
    /// </summary>
    /// <param name="left">左列数组</param>
    /// <param name="right">右列数组</param>
    /// <returns>顺序完全相同时返回 true</returns>
    private static bool ColumnsHaveSameNamesInOrder(TableColumnDesign[] left, TableColumnDesign[] right) =>
        left.Length == right.Length &&
        left.Select(static c => c.Name).SequenceEqual(right.Select(static c => c.Name), StringComparer.Ordinal);

    /// <summary>
    /// 构造表级运维操作的方言语句与执行事务计划
    /// </summary>
    /// <param name="settings">目标库连接参数</param>
    /// <param name="database">数据库名称</param>
    /// <param name="schema">模式名称</param>
    /// <param name="request">运维请求</param>
    /// <param name="op">规范化操作名</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>语句数组, 是否开启事务与是否纯只读诊断三元组</returns>
    private static async Task<(string[] Statements, bool UseTransaction, bool IsReadOnlyOp)> BuildTableMaintainPlanAsync(
        DataStudioConnectionSettings settings,
        string? database,
        string schema,
        TableMaintainRequest request,
        string op,
        CancellationToken ct)
    {
        var engine = settings.Engine;
        var tableName = request.Table.Trim();
        var qTable = SchemaConnectionHelper.QuoteQualifiedObject(engine, database, schema, tableName);

        switch (op.ToLowerInvariant())
        {
            case "truncate":
            {
                if (engine == DataStudioEngines.Postgres)
                {
                    var cascade = request.Cascade ? " CASCADE" : string.Empty;
                    return ([$"TRUNCATE TABLE {qTable}{cascade}"], true, false);
                }

                if (engine == DataStudioEngines.MySql)
                {
                    return ([$"TRUNCATE TABLE {qTable}"], false, false);
                }

                return ([$"DELETE FROM {qTable}"], true, false);
            }
            case "drop":
            {
                if (engine == DataStudioEngines.Postgres)
                {
                    var cascade = request.Cascade ? " CASCADE" : string.Empty;
                    return ([$"DROP TABLE IF EXISTS {qTable}{cascade}"], true, false);
                }

                return ([$"DROP TABLE IF EXISTS {qTable}"], engine == DataStudioEngines.Sqlite, false);
            }
            case "rename":
            {
                DataStudioDriverHelpers.ValidateIdentifier(request.TargetName);
                var newName = request.TargetName!.Trim();
                if (engine == DataStudioEngines.MySql)
                {
                    var qTarget = SchemaConnectionHelper.QuoteQualifiedObject(engine, database, schema, newName);
                    return ([$"RENAME TABLE {qTable} TO {qTarget}"], false, false);
                }

                return ([$"ALTER TABLE {qTable} RENAME TO {DataStudioDriverHelpers.QuoteDoubleQuote(newName)}"], true, false);
            }
            case "duplicatestructure" or "duplicatewithdata":
            {
                DataStudioDriverHelpers.ValidateIdentifier(request.TargetName);
                var targetName = request.TargetName!.Trim();
                var withData = op.Equals("duplicateWithData", StringComparison.OrdinalIgnoreCase);
                var qTarget = SchemaConnectionHelper.QuoteQualifiedObject(engine, database, schema, targetName);

                if (engine == DataStudioEngines.Postgres)
                {
                    var list = new List<string>
                    {
                        $"CREATE TABLE {qTarget} (LIKE {qTable} INCLUDING ALL)",
                    };
                    if (withData)
                    {
                        list.Add($"INSERT INTO {qTarget} SELECT * FROM {qTable}");
                    }

                    return (list.ToArray(), true, false);
                }

                if (engine == DataStudioEngines.MySql)
                {
                    var list = new List<string>
                    {
                        $"CREATE TABLE {qTarget} LIKE {qTable}",
                    };
                    if (withData)
                    {
                        list.Add($"INSERT INTO {qTarget} SELECT * FROM {qTable}");
                    }

                    return (list.ToArray(), false, false);
                }

                var srcAst = await CatalogExplorerService.InspectTableAstCoreAsync(settings, database, schema, tableName, ct);
                var clonedAst = srcAst with
                {
                    Name = targetName,
                    TableName = targetName,
                    Indexes = (srcAst.Indexes ?? [])
                        .Select(idx => idx with { Name = $"{targetName}_{idx.Name}" })
                        .ToArray(),
                    Triggers = [],
                };
                var sqList = CompileCreateStatements(engine, clonedAst).ToList();
                if (withData)
                {
                    sqList.Add($"INSERT INTO {qTarget} SELECT * FROM {qTable}");
                }

                return (sqList.ToArray(), true, false);
            }
            case "vacuum":
            {
                if (engine == DataStudioEngines.Postgres)
                {
                    return ([$"VACUUM {qTable}"], false, false);
                }

                if (engine == DataStudioEngines.MySql)
                {
                    return ([$"OPTIMIZE TABLE {qTable}"], false, false);
                }

                return (["VACUUM"], false, false);
            }
            case "analyze":
            {
                if (engine == DataStudioEngines.Postgres)
                {
                    return ([$"ANALYZE {qTable}"], false, false);
                }

                if (engine == DataStudioEngines.MySql)
                {
                    return ([$"ANALYZE TABLE {qTable}"], false, false);
                }

                return ([$"ANALYZE {qTable}"], false, false);
            }
            case "optimize":
            {
                if (engine == DataStudioEngines.Postgres)
                {
                    return ([$"VACUUM (ANALYZE) {qTable}"], false, false);
                }

                if (engine == DataStudioEngines.MySql)
                {
                    return ([$"OPTIMIZE TABLE {qTable}"], false, false);
                }

                return (["PRAGMA optimize"], false, false);
            }
            case "integritycheck":
            {
                if (engine == DataStudioEngines.MySql)
                {
                    return ([$"CHECK TABLE {qTable}"], false, true);
                }

                if (engine == DataStudioEngines.Sqlite)
                {
                    return ([$"PRAGMA integrity_check({qTable})", $"PRAGMA foreign_key_check({qTable})"], false, true);
                }

                var litSchema = SchemaConnectionHelper.QuoteLiteral(engine, schema);
                var litTable = SchemaConnectionHelper.QuoteLiteral(engine, tableName);
                var pgSql =
                    $"SELECT c.relname AS table_name, CAST(c.reltuples AS bigint) AS estimated_rows, pg_catalog.pg_size_pretty(pg_catalog.pg_total_relation_size(c.oid)) AS total_size FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = {litSchema} AND c.relname = {litTable}";
                return ([pgSql], false, true);
            }
            case "refreshmaterializedview":
            {
                if (engine != DataStudioEngines.Postgres)
                {
                    throw new DataStudioException(400, "db_feature_unsupported", "仅 PostgreSQL 引擎支持刷新物化视图");
                }

                var concurrently = request.Concurrently ? " CONCURRENTLY" : string.Empty;
                return ([$"REFRESH MATERIALIZED VIEW{concurrently} {qTable}"], !request.Concurrently, false);
            }
            default:
                throw new DataStudioException(400, "db_operation_invalid", $"不支持的表运维操作: {op}");
        }
    }

    /// <summary>
    /// 在只读 SQLite 连接上运行完整性诊断 PRAGMA 语句并收集结果集
    /// </summary>
    /// <param name="settings">SQLite 连接参数</param>
    /// <param name="statements">诊断语句列表</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>结果集数组</returns>
    private static async Task<DataStudioResultSet[]> RunSqliteReadOnlyDiagnosticAsync(
        DataStudioConnectionSettings settings,
        IReadOnlyList<string> statements,
        CancellationToken ct)
    {
        var results = new List<DataStudioResultSet>();
        await using (var conn = await SchemaConnectionHelper.OpenSqliteConnectionAsync(settings, readOnly: true, 15, ct))
        {
            for (var i = 0; i < statements.Count; i++)
            {
                await using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = statements[i];
                    await using (var reader = await cmd.ExecuteReaderAsync(ct))
                    {
                        var (sets, _) = await DataStudioDriverHelpers.ReadResultSetsAsync(reader, $"诊断 {i + 1}", 200, ct);
                        results.AddRange(sets);
                    }
                }
            }
        }

        return results.ToArray();
    }

    /// <summary>
    /// 查询 PostgreSQL 目标表当前主键约束的确切名称以便生成准确的 DROP CONSTRAINT 语句
    /// </summary>
    /// <param name="settings">PostgreSQL 连接参数</param>
    /// <param name="schema">模式名称</param>
    /// <param name="table">表名称</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>主键约束名或空值</returns>
    private static async Task<string?> TryLookupPostgresPrimaryKeyNameAsync(
        DataStudioConnectionSettings settings,
        string schema,
        string table,
        CancellationToken ct)
    {
        try
        {
            await using (var conn = await SchemaConnectionHelper.OpenPostgresConnectionAsync(settings, 30, ct))
            {
                await using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = """
                                      SELECT con.conname
                                      FROM pg_catalog.pg_constraint con
                                      JOIN pg_catalog.pg_class c ON c.oid = con.conrelid
                                      JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                                      WHERE n.nspname = @schema
                                        AND c.relname = @table
                                        AND con.contype = 'p'
                                      LIMIT 1;
                                      """;
                    DataStudioDriverHelpers.AddParameter(cmd, "@schema", schema);
                    DataStudioDriverHelpers.AddParameter(cmd, "@table", table);
                    return await cmd.ExecuteScalarAsync(ct) as string;
                }
            }
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 将多行注释清洗为单行文本以便嵌入 SQLite 行内 -- 注释且不破坏括号语法边界
    /// </summary>
    /// <param name="comment">原始注释</param>
    /// <returns>单行安全注释</returns>
    private static string SanitizeSingleLineComment(string comment) =>
        comment.Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Replace("\0", string.Empty, StringComparison.Ordinal)
            .Trim();
}
