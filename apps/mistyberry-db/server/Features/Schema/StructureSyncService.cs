using System.Text;
using MistyBerry.AppSdk;

namespace MistyBerry.DataStudio;

/// <summary>
/// 提供同引擎跨模式, 跨数据库与跨连接的全量结构比对, 并排规范化 DDL 生成与外键拓扑排序迁移部署服务
/// </summary>
/// <param name="studio">连接解析与凭据协调服务</param>
/// <param name="sdk">内核审计与授权客户端</param>
internal sealed class StructureSyncService(Studio studio, IMistyBerryKernelSdkClient sdk)
{
    /// <summary>
    /// 比对源端与目标端的表, 字段, 索引, 外键, 唯一键, 检查约束, 视图, 函数过程与触发器结构差异并输出拓扑排序脚本
    /// </summary>
    /// <param name="owner">当前桌面账号标识</param>
    /// <param name="request">结构同步比对请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>分类差异列表与外键拓扑排序后的全量迁移脚本</returns>
    public async Task<StructureSyncCompareResponse> CompareAsync(
        long owner,
        StructureSyncCompareRequest request,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request.Source);
        ArgumentNullException.ThrowIfNull(request.Target);

        var sourceBase = await SchemaConnectionHelper.ResolveRelationalAsync(
            studio,
            owner,
            request.Source.ConnectionId,
            request.Source.SqliteFilePath,
            request.Source.Database,
            ct);
        var targetBase = await SchemaConnectionHelper.ResolveRelationalAsync(
            studio,
            owner,
            request.Target.ConnectionId,
            request.Target.SqliteFilePath,
            request.Target.Database,
            ct);

        if (!string.Equals(sourceBase.Engine, targetBase.Engine, StringComparison.Ordinal))
        {
            throw new DataStudioException(
                400,
                "db_sync_engine_mismatch",
                $"结构同步要求源端 ({sourceBase.Engine}) 与目标端 ({targetBase.Engine}) 使用相同的数据库引擎");
        }

        var engine = sourceBase.Engine;
        var (srcDb, srcSchema) = SchemaConnectionHelper.ResolveNamespace(sourceBase, request.Source.Database, request.Source.Schema);
        var (tgtDb, tgtSchema) = SchemaConnectionHelper.ResolveNamespace(targetBase, request.Target.Database, request.Target.Schema);

        var srcSettings = engine is DataStudioEngines.Postgres or DataStudioEngines.MySql
            ? sourceBase with { Database = srcDb }
            : sourceBase;
        var tgtSettings = engine is DataStudioEngines.Postgres or DataStudioEngines.MySql
            ? targetBase with { Database = tgtDb }
            : targetBase;

        var kindFilter = ResolveObjectKindFilter(request);
        var nameComparer = engine == DataStudioEngines.Postgres ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

        var catalog = new CatalogExplorerService(studio, sdk);
        var srcObjects = (await catalog.ListRichObjectsAsync(
                owner,
                new CatalogObjectsRequest(request.Source.ConnectionId, request.Source.SqliteFilePath, srcDb, srcSchema),
                ct))
            .Items;
        var tgtObjects = (await catalog.ListRichObjectsAsync(
                owner,
                new CatalogObjectsRequest(request.Target.ConnectionId, request.Target.SqliteFilePath, tgtDb, tgtSchema),
                ct))
            .Items;

        var rawDiffs = new List<StructureSyncDiffItem>();
        var sourceTableAsts = new Dictionary<string, TableDesignAst>(nameComparer);
        var targetTableAsts = new Dictionary<string, TableDesignAst>(nameComparer);

        // 1. 表与表级触发器内省与比对
        var compareTables = kindFilter is null || kindFilter.Contains("table");
        var compareTriggers = kindFilter is null || kindFilter.Contains("trigger");
        if (compareTables || compareTriggers)
        {
            foreach (var tbl in srcObjects.Where(static o => o.Kind == "table"))
            {
                var ast = await CatalogExplorerService.InspectTableAstCoreAsync(srcSettings, srcDb, srcSchema, tbl.Name, ct);
                sourceTableAsts[tbl.Name] = RebindTableNamespace(ast, srcSchema, tgtDb, tgtSchema);
            }

            foreach (var tbl in tgtObjects.Where(static o => o.Kind == "table"))
            {
                var ast = await CatalogExplorerService.InspectTableAstCoreAsync(tgtSettings, tgtDb, tgtSchema, tbl.Name, ct);
                targetTableAsts[tbl.Name] = RebindTableNamespace(ast, tgtSchema, tgtDb, tgtSchema);
            }
        }

        if (compareTables)
        {
            var allTableNames = sourceTableAsts.Keys
                .Union(targetTableAsts.Keys, nameComparer)
                .OrderBy(static n => n, nameComparer)
                .ToArray();

            foreach (var tblName in allTableNames)
            {
                var inSrc = sourceTableAsts.TryGetValue(tblName, out var srcAst);
                var inTgt = targetTableAsts.TryGetValue(tblName, out var tgtAst);
                var id = $"table:{tblName}";

                // 剥离触发器到独立 trigger 差异项以避免重复生成 CREATE TRIGGER
                var srcTableOnly = srcAst is null ? null : srcAst with { Triggers = [] };
                var tgtTableOnly = tgtAst is null ? null : tgtAst with { Triggers = [] };

                var srcNormDdl = srcTableOnly is null
                    ? string.Empty
                    : SchemaConnectionHelper.JoinSqlStatements(TableDesignerDdlCompiler.CompileCreateStatements(engine, srcTableOnly));
                var tgtNormDdl = tgtTableOnly is null
                    ? string.Empty
                    : SchemaConnectionHelper.JoinSqlStatements(TableDesignerDdlCompiler.CompileCreateStatements(engine, tgtTableOnly));

                var fkDeps = (srcTableOnly?.ForeignKeys ?? [])
                    .Select(static fk => fk.ReferencedTable)
                    .Where(refTbl => !string.IsNullOrWhiteSpace(refTbl) && !nameComparer.Equals(refTbl, tblName))
                    .Distinct(nameComparer)
                    .Select(static refTbl => $"table:{refTbl}")
                    .ToArray();

                if (inSrc && !inTgt)
                {
                    var createStmts = TableDesignerDdlCompiler.CompileCreateStatements(engine, srcTableOnly!);
                    rawDiffs.Add(CreateDiffItem(
                        id,
                        "table",
                        tgtSchema,
                        tblName,
                        "create",
                        $"目标库缺失表 {tblName} ({srcTableOnly!.Columns.Length} 列)",
                        srcNormDdl,
                        string.Empty,
                        createStmts,
                        fkDeps));
                }
                else if (!inSrc && inTgt)
                {
                    if (!request.IncludeDrops)
                    {
                        continue;
                    }

                    var qTbl = SchemaConnectionHelper.QuoteQualifiedObject(engine, tgtDb, tgtSchema, tblName);
                    var tgtFkDeps = (tgtTableOnly!.ForeignKeys ?? [])
                        .Select(static fk => fk.ReferencedTable)
                        .Where(refTbl => !string.IsNullOrWhiteSpace(refTbl) && !nameComparer.Equals(refTbl, tblName))
                        .Distinct(nameComparer)
                        .Select(static refTbl => $"table:{refTbl}")
                        .ToArray();

                    rawDiffs.Add(CreateDiffItem(
                        id,
                        "table",
                        tgtSchema,
                        tblName,
                        "drop",
                        $"源库不存在该表, 待删除目标表 {tblName}",
                        string.Empty,
                        tgtNormDdl,
                        [$"DROP TABLE IF EXISTS {qTbl}"],
                        tgtFkDeps));
                }
                else if (srcTableOnly is not null && tgtTableOnly is not null)
                {
                    var (deltaStmts, _) = TableDesignerDdlCompiler.CompileDeltaStatements(engine, tgtTableOnly, srcTableOnly);
                    if (deltaStmts.Length == 0 || string.Equals(srcNormDdl, tgtNormDdl, StringComparison.Ordinal))
                    {
                        rawDiffs.Add(CreateDiffItem(
                            id,
                            "table",
                            tgtSchema,
                            tblName,
                            "identical",
                            "表结构一致",
                            srcNormDdl,
                            tgtNormDdl,
                            [],
                            fkDeps));
                    }
                    else
                    {
                        rawDiffs.Add(CreateDiffItem(
                            id,
                            "table",
                            tgtSchema,
                            tblName,
                            "alter",
                            SummarizeTableDifferences(tgtTableOnly, srcTableOnly, nameComparer),
                            srcNormDdl,
                            tgtNormDdl,
                            deltaStmts,
                            fkDeps));
                    }
                }
            }
        }

        // 2. 独立触发器差异比对
        if (compareTriggers)
        {
            var srcTriggers = ExtractTriggerMap(sourceTableAsts, nameComparer);
            var tgtTriggers = ExtractTriggerMap(targetTableAsts, nameComparer);
            var allTrigKeys = srcTriggers.Keys.Union(tgtTriggers.Keys, nameComparer).OrderBy(static k => k, nameComparer);

            foreach (var key in allTrigKeys)
            {
                var inSrc = srcTriggers.TryGetValue(key, out var srcEntry);
                var inTgt = tgtTriggers.TryGetValue(key, out var tgtEntry);
                var tableName = inSrc ? srcEntry.TableName : tgtEntry.TableName;
                var trigName = inSrc ? srcEntry.Trigger.Name : tgtEntry.Trigger.Name;
                var id = $"trigger:{tableName}.{trigName}";
                var deps = new[] { $"table:{tableName}" };

                var srcDdl = inSrc
                    ? TableDesignerDdlCompiler.CompileCreateTriggerSql(engine, tgtDb, tgtSchema, tableName, srcEntry.Trigger) + ";"
                    : string.Empty;
                var tgtDdl = inTgt
                    ? TableDesignerDdlCompiler.CompileCreateTriggerSql(engine, tgtDb, tgtSchema, tableName, tgtEntry.Trigger) + ";"
                    : string.Empty;

                if (inSrc && !inTgt)
                {
                    rawDiffs.Add(CreateDiffItem(
                        id,
                        "trigger",
                        tgtSchema,
                        $"{tableName}.{trigName}",
                        "create",
                        $"新增表 {tableName} 触发器 {trigName}",
                        srcDdl,
                        string.Empty,
                        [TableDesignerDdlCompiler.CompileCreateTriggerSql(engine, tgtDb, tgtSchema, tableName, srcEntry.Trigger)],
                        deps));
                }
                else if (!inSrc && inTgt)
                {
                    if (!request.IncludeDrops)
                    {
                        continue;
                    }

                    // 若目标父表本身已计划删除, 跳过冗余触发器删除
                    if (compareTables && !sourceTableAsts.ContainsKey(tableName))
                    {
                        continue;
                    }

                    rawDiffs.Add(CreateDiffItem(
                        id,
                        "trigger",
                        tgtSchema,
                        $"{tableName}.{trigName}",
                        "drop",
                        $"删除多余触发器 {trigName}",
                        string.Empty,
                        tgtDdl,
                        [BuildDropTriggerSql(engine, tgtDb, tgtSchema, tableName, trigName)],
                        deps));
                }
                else if (string.Equals(srcDdl, tgtDdl, StringComparison.Ordinal))
                {
                    rawDiffs.Add(CreateDiffItem(
                        id,
                        "trigger",
                        tgtSchema,
                        $"{tableName}.{trigName}",
                        "identical",
                        "触发器一致",
                        srcDdl,
                        tgtDdl,
                        [],
                        deps));
                }
                else
                {
                    rawDiffs.Add(CreateDiffItem(
                        id,
                        "trigger",
                        tgtSchema,
                        $"{tableName}.{trigName}",
                        "alter",
                        $"重建修改后的触发器 {trigName}",
                        srcDdl,
                        tgtDdl,
                        [
                            BuildDropTriggerSql(engine, tgtDb, tgtSchema, tableName, trigName),
                            TableDesignerDdlCompiler.CompileCreateTriggerSql(engine, tgtDb, tgtSchema, tableName, srcEntry.Trigger),
                        ],
                        deps));
                }
            }
        }

        // 3. 视图与物化视图比对
        foreach (var viewKind in new[] { "view", "materializedView" })
        {
            if (kindFilter is not null && !kindFilter.Contains(viewKind))
            {
                continue;
            }

            var isMat = viewKind == "materializedView";
            if (isMat && engine != DataStudioEngines.Postgres)
            {
                continue;
            }

            var srcViews = srcObjects.Where(o => o.Kind == viewKind).Select(static o => o.Name).ToHashSet(nameComparer);
            var tgtViews = tgtObjects.Where(o => o.Kind == viewKind).Select(static o => o.Name).ToHashSet(nameComparer);
            var allViews = srcViews.Union(tgtViews, nameComparer).OrderBy(static n => n, nameComparer);

            foreach (var vName in allViews)
            {
                var inSrc = srcViews.Contains(vName);
                var inTgt = tgtViews.Contains(vName);
                var id = $"{viewKind}:{vName}";

                ViewDesignAst? srcView = null;
                ViewDesignAst? tgtView = null;
                if (inSrc)
                {
                    var inspected = await ObjectAndUserDesignerService.InspectViewCoreAsync(srcSettings, srcDb, srcSchema, vName, isMat, ct);
                    srcView = inspected with { Database = tgtDb, Schema = tgtSchema };
                }

                if (inTgt)
                {
                    var inspected = await ObjectAndUserDesignerService.InspectViewCoreAsync(tgtSettings, tgtDb, tgtSchema, vName, isMat, ct);
                    tgtView = inspected with { Database = tgtDb, Schema = tgtSchema };
                }

                var srcDdl = srcView is null
                    ? string.Empty
                    : SchemaConnectionHelper.JoinSqlStatements(ObjectAndUserDesignerService.CompileViewSaveStatements(engine, true, null, srcView));
                var tgtDdl = tgtView is null
                    ? string.Empty
                    : SchemaConnectionHelper.JoinSqlStatements(ObjectAndUserDesignerService.CompileViewSaveStatements(engine, true, null, tgtView));

                if (inSrc && !inTgt)
                {
                    var stmts = ObjectAndUserDesignerService.CompileViewSaveStatements(engine, true, null, srcView!);
                    rawDiffs.Add(CreateDiffItem(
                        id,
                        viewKind,
                        tgtSchema,
                        vName,
                        "create",
                        $"新增{(isMat ? "物化视图" : "视图")} {vName}",
                        srcDdl,
                        string.Empty,
                        stmts,
                        []));
                }
                else if (!inSrc && inTgt)
                {
                    if (!request.IncludeDrops)
                    {
                        continue;
                    }

                    var qView = SchemaConnectionHelper.QuoteQualifiedObject(engine, tgtDb, tgtSchema, vName);
                    var dropKw = isMat ? "DROP MATERIALIZED VIEW IF EXISTS" : "DROP VIEW IF EXISTS";
                    rawDiffs.Add(CreateDiffItem(
                        id,
                        viewKind,
                        tgtSchema,
                        vName,
                        "drop",
                        $"删除目标端多余{(isMat ? "物化视图" : "视图")} {vName}",
                        string.Empty,
                        tgtDdl,
                        [$"{dropKw} {qView}"],
                        []));
                }
                else if (string.Equals(NormalizeWhitespace(srcDdl), NormalizeWhitespace(tgtDdl), StringComparison.OrdinalIgnoreCase))
                {
                    rawDiffs.Add(CreateDiffItem(
                        id,
                        viewKind,
                        tgtSchema,
                        vName,
                        "identical",
                        "视图定义一致",
                        srcDdl,
                        tgtDdl,
                        [],
                        []));
                }
                else
                {
                    var stmts = ObjectAndUserDesignerService.CompileViewSaveStatements(engine, false, tgtView, srcView!);
                    rawDiffs.Add(CreateDiffItem(
                        id,
                        viewKind,
                        tgtSchema,
                        vName,
                        "alter",
                        $"更新视图 {vName} 的查询定义或选项",
                        srcDdl,
                        tgtDdl,
                        stmts,
                        []));
                }
            }
        }

        // 4. 函数与存储过程比对 (PG 与 MySQL)
        if (engine is DataStudioEngines.Postgres or DataStudioEngines.MySql)
        {
            foreach (var rtKind in new[] { "function", "procedure" })
            {
                if (kindFilter is not null && !kindFilter.Contains(rtKind))
                {
                    continue;
                }

                var srcRoutines = srcObjects
                    .Where(o => o.Kind == rtKind)
                    .ToDictionary(o => FormatRoutineCompareKey(engine, o), o => o, nameComparer);
                var tgtRoutines = tgtObjects
                    .Where(o => o.Kind == rtKind)
                    .ToDictionary(o => FormatRoutineCompareKey(engine, o), o => o, nameComparer);

                foreach (var key in srcRoutines.Keys.Union(tgtRoutines.Keys, nameComparer).OrderBy(static k => k, nameComparer))
                {
                    var inSrc = srcRoutines.TryGetValue(key, out var srcMeta);
                    var inTgt = tgtRoutines.TryGetValue(key, out var tgtMeta);
                    var objName = inSrc ? srcMeta!.Name : tgtMeta!.Name;
                    var sig = inSrc ? srcMeta!.Signature : tgtMeta!.Signature;
                    var displayName = engine == DataStudioEngines.Postgres && !string.IsNullOrWhiteSpace(sig)
                        ? $"{objName}({sig})"
                        : objName;
                    var id = $"{rtKind}:{displayName}";

                    RoutineDesignAst? srcRt = null;
                    RoutineDesignAst? tgtRt = null;
                    if (inSrc)
                    {
                        var inspected = await ObjectAndUserDesignerService.InspectRoutineCoreAsync(srcSettings, srcDb, srcSchema, objName, rtKind, sig, ct);
                        srcRt = inspected with { Database = tgtDb, Schema = tgtSchema };
                    }

                    if (inTgt)
                    {
                        var inspected = await ObjectAndUserDesignerService.InspectRoutineCoreAsync(tgtSettings, tgtDb, tgtSchema, objName, rtKind, sig, ct);
                        tgtRt = inspected with { Database = tgtDb, Schema = tgtSchema };
                    }

                    var srcDdl = srcRt is null
                        ? string.Empty
                        : SchemaConnectionHelper.JoinSqlStatements(ObjectAndUserDesignerService.CompileRoutineSaveStatements(engine, true, null, srcRt));
                    var tgtDdl = tgtRt is null
                        ? string.Empty
                        : SchemaConnectionHelper.JoinSqlStatements(ObjectAndUserDesignerService.CompileRoutineSaveStatements(engine, true, null, tgtRt));

                    if (inSrc && !inTgt)
                    {
                        var stmts = ObjectAndUserDesignerService.CompileRoutineSaveStatements(engine, true, null, srcRt!);
                        rawDiffs.Add(CreateDiffItem(
                            id,
                            rtKind,
                            tgtSchema,
                            displayName,
                            "create",
                            $"新增{(rtKind == "procedure" ? "存储过程" : "函数")} {displayName}",
                            srcDdl,
                            string.Empty,
                            stmts,
                            []));
                    }
                    else if (!inSrc && inTgt)
                    {
                        if (!request.IncludeDrops)
                        {
                            continue;
                        }

                        var qObj = SchemaConnectionHelper.QuoteQualifiedObject(engine, tgtDb, tgtSchema, objName);
                        var kw = rtKind == "procedure" ? "PROCEDURE" : "FUNCTION";
                        var sigSuffix = engine == DataStudioEngines.Postgres && sig is not null ? $"({sig})" : string.Empty;
                        rawDiffs.Add(CreateDiffItem(
                            id,
                            rtKind,
                            tgtSchema,
                            displayName,
                            "drop",
                            $"删除目标端多余{kw} {displayName}",
                            string.Empty,
                            tgtDdl,
                            [$"DROP {kw} IF EXISTS {qObj}{sigSuffix}"],
                            []));
                    }
                    else if (string.Equals(NormalizeWhitespace(srcDdl), NormalizeWhitespace(tgtDdl), StringComparison.Ordinal))
                    {
                        rawDiffs.Add(CreateDiffItem(
                            id,
                            rtKind,
                            tgtSchema,
                            displayName,
                            "identical",
                            "定义一致",
                            srcDdl,
                            tgtDdl,
                            [],
                            []));
                    }
                    else
                    {
                        var stmts = ObjectAndUserDesignerService.CompileRoutineSaveStatements(engine, false, tgtRt, srcRt!);
                        rawDiffs.Add(CreateDiffItem(
                            id,
                            rtKind,
                            tgtSchema,
                            displayName,
                            "alter",
                            $"更新 {displayName} 的签名或源码实现",
                            srcDdl,
                            tgtDdl,
                            stmts,
                            []));
                    }
                }
            }
        }

        // 5. 按外键依赖与对象层级做拓扑排序与循环外键拆解
        var (sortedItems, orderedMigrationStmts) = SortAndAssembleTopologicalMigration(
            engine,
            rawDiffs,
            sourceTableAsts);

        return new StructureSyncCompareResponse(
            Engine: engine,
            CreateCount: sortedItems.Count(static i => i.Action == "create"),
            AlterCount: sortedItems.Count(static i => i.Action == "alter"),
            DropCount: sortedItems.Count(static i => i.Action == "drop"),
            IdenticalCount: sortedItems.Count(static i => i.Action == "identical"),
            Items: sortedItems,
            OrderedMigrationStatements: orderedMigrationStmts,
            SqlStatements: orderedMigrationStmts,
            FullMigrationSql: SchemaConnectionHelper.JoinSqlStatements(orderedMigrationStmts));
    }

    /// <summary>
    /// 在目标数据库预览或部署勾选的结构同步迁移脚本
    /// </summary>
    /// <param name="owner">当前桌面账号标识</param>
    /// <param name="request">结构同步部署请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>部署语句数组与执行状态</returns>
    public async Task<StructureSyncDeployResponse> DeployAsync(
        long owner,
        StructureSyncDeployRequest request,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request.Target);
        var targetBase = await SchemaConnectionHelper.ResolveRelationalAsync(
            studio,
            owner,
            request.Target.ConnectionId,
            request.Target.SqliteFilePath,
            request.Target.Database,
            ct);
        var (tgtDb, _) = SchemaConnectionHelper.ResolveNamespace(targetBase, request.Target.Database, request.Target.Schema);
        var execSettings = targetBase.Engine is DataStudioEngines.Postgres or DataStudioEngines.MySql
            ? targetBase with { Database = tgtDb }
            : targetBase;

        var candidateStatements = request.EffectiveStatements;
        string[] statements;
        if (request.Source is not null && (request.SelectedItemIds is { Length: > 0 } || (request.SelectedItemIds is null && candidateStatements.Length == 0)))
        {
            var comparison = await CompareAsync(
                owner,
                new StructureSyncCompareRequest(request.Source, request.Target, request.IncludeDrops),
                ct);

            if (request.SelectedItemIds is { Length: > 0 })
            {
                var selectedSet = new HashSet<string>(request.SelectedItemIds, StringComparer.OrdinalIgnoreCase);
                statements = comparison.Items
                    .Where(item => item.Action != "identical" &&
                                   (selectedSet.Contains(item.Id) || selectedSet.Contains(item.ObjectName)))
                    .SelectMany(static item => item.MigrationStatements)
                    .ToArray();
            }
            else
            {
                statements = comparison.OrderedMigrationStatements;
            }
        }
        else if (candidateStatements.Length > 0)
        {
            var validated = new List<string>();
            foreach (var raw in candidateStatements)
            {
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    foreach (var part in SqlStatementClassifier.Split(raw))
                    {
                        validated.Add(part.Text);
                    }
                }
            }

            statements = validated.ToArray();
        }
        else
        {
            statements = [];
        }

        var sqlText = SchemaConnectionHelper.JoinSqlStatements(statements);
        if (request.PreviewOnly)
        {
            var previewMsg = statements.Length == 0 ? "未勾选任何需要迁移的差异对象" : "已生成拓扑排序后的结构迁移部署预览";
            return new StructureSyncDeployResponse(
                Executed: false,
                ExecutedStatementCount: statements.Length,
                ExecutedCount: statements.Length,
                Statements: statements,
                SqlStatements: statements,
                Sql: sqlText,
                Message: previewMsg,
                Messages: [previewMsg]);
        }

        if (statements.Length == 0)
        {
            const string noopMsg = "源端与目标端无可部署的结构变更";
            return new StructureSyncDeployResponse(
                Executed: false,
                ExecutedStatementCount: 0,
                ExecutedCount: 0,
                Statements: [],
                SqlStatements: [],
                Sql: string.Empty,
                Message: noopMsg,
                Messages: [noopMsg]);
        }

        await SchemaConnectionHelper.EnsureWriteAuthorizedAsync(
            sdk,
            owner,
            request.Target.ConnectionId,
            execSettings,
            request.ConfirmWrite,
            previewOnly: false,
            action: "structure_sync.deploy",
            detail: $"engine={execSettings.Engine} statements={statements.Length}",
            ct: ct);

        await SchemaConnectionHelper.ExecuteStatementsAsync(execSettings, statements, useTransaction: true, ct);
        var doneMsg = $"已在目标库成功部署 {statements.Length} 条结构同步语句";
        return new StructureSyncDeployResponse(
            Executed: true,
            ExecutedStatementCount: statements.Length,
            ExecutedCount: statements.Length,
            Statements: statements,
            SqlStatements: statements,
            Sql: sqlText,
            Message: doneMsg,
            Messages: [doneMsg]);
    }

    /// <summary>
    /// 对全部差异项执行基于外键引用关系的拓扑排序并在存在循环外键时自动拆解后置 ADD FOREIGN KEY
    /// </summary>
    /// <param name="engine">引擎标识</param>
    /// <param name="items">原始差异项列表</param>
    /// <param name="sourceTables">已绑定至目标命名空间的源表 AST 字典</param>
    /// <returns>拓扑有序差异项与完整迁移语句序列二元组</returns>
    private static (StructureSyncDiffItem[] SortedItems, string[] OrderedStatements) SortAndAssembleTopologicalMigration(
        string engine,
        List<StructureSyncDiffItem> items,
        Dictionary<string, TableDesignAst> sourceTables)
    {
        var drops = items.Where(static i => i.Action == "drop").ToList();
        var active = items.Where(static i => i.Action is "create" or "alter").ToList();
        var identicals = items.Where(static i => i.Action == "identical").OrderBy(static i => i.Id, StringComparer.Ordinal).ToList();

        // 1. 删除项采用逆序拓扑: 触发器 -> 视图 -> 子表 (依赖父表者先删) -> 父表 -> 函数过程
        var sortedDrops = SortDropsReverseTopologically(drops);

        // 2. 创建与修改项采用正序拓扑: 函数过程 -> 父表 -> 子表 -> 视图 -> 触发器
        var activeMap = active.ToDictionary(static i => i.Id, static i => i, StringComparer.OrdinalIgnoreCase);
        var outgoing = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var inDegree = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in active)
        {
            outgoing[item.Id] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            inDegree[item.Id] = 0;
        }

        void AddEdge(string fromId, string toId)
        {
            if (string.Equals(fromId, toId, StringComparison.OrdinalIgnoreCase) ||
                !activeMap.ContainsKey(fromId) ||
                !activeMap.ContainsKey(toId))
            {
                return;
            }

            if (outgoing[fromId].Add(toId))
            {
                inDegree[toId]++;
            }
        }

        var routineIds = active.Where(static i => i.ObjectKind is "function" or "procedure").Select(static i => i.Id).ToArray();
        var tableIds = active.Where(static i => i.ObjectKind == "table").Select(static i => i.Id).ToArray();
        var viewIds = active.Where(static i => i.ObjectKind is "view" or "materializedView").Select(static i => i.Id).ToArray();

        foreach (var rId in routineIds)
        {
            foreach (var tId in tableIds)
            {
                AddEdge(rId, tId);
            }

            foreach (var vId in viewIds)
            {
                AddEdge(rId, vId);
            }
        }

        foreach (var item in active)
        {
            foreach (var depId in item.Dependencies)
            {
                AddEdge(depId, item.Id);
            }
        }

        foreach (var tId in tableIds)
        {
            foreach (var vId in viewIds)
            {
                AddEdge(tId, vId);
            }
        }

        var ready = new SortedSet<string>(
            inDegree.Where(static kv => kv.Value == 0).Select(static kv => kv.Key),
            Comparer<string>.Create((a, b) =>
            {
                var priCmp = GetCreateOrderPriority(activeMap[a].ObjectKind).CompareTo(GetCreateOrderPriority(activeMap[b].ObjectKind));
                return priCmp != 0 ? priCmp : string.Compare(a, b, StringComparison.Ordinal);
            }));

        var sortedActive = new List<StructureSyncDiffItem>(active.Count);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        while (ready.Count > 0)
        {
            var nextId = ready.Min!;
            ready.Remove(nextId);
            visited.Add(nextId);
            sortedActive.Add(activeMap[nextId]);

            foreach (var dependent in outgoing[nextId])
            {
                inDegree[dependent]--;
                if (inDegree[dependent] == 0)
                {
                    ready.Add(dependent);
                }
            }
        }

        // 处理残余循环外键节点: 先无外键建表, 再追加 ALTER TABLE ADD FOREIGN KEY
        var deferredCyclicFkStatements = new List<string>();
        if (visited.Count < active.Count)
        {
            var remaining = active
                .Where(i => !visited.Contains(i.Id))
                .OrderBy(static i => GetCreateOrderPriority(i.ObjectKind))
                .ThenBy(static i => i.Id, StringComparer.Ordinal);

            foreach (var cycleItem in remaining)
            {
                if (cycleItem.ObjectKind == "table" &&
                    cycleItem.Action == "create" &&
                    engine != DataStudioEngines.Sqlite &&
                    sourceTables.TryGetValue(cycleItem.ObjectName, out var srcAst) &&
                    srcAst.ForeignKeys is { Length: > 0 })
                {
                    var withoutFk = TableDesignerDdlCompiler.CompileCreateStatements(engine, srcAst with { Triggers = [] }, omitForeignKeys: true);
                    foreach (var fk in srcAst.ForeignKeys)
                    {
                        deferredCyclicFkStatements.Add(TableDesignerDdlCompiler.CompileAddForeignKeyStatement(engine, srcAst, fk));
                    }

                    sortedActive.Add(cycleItem with
                    {
                        MigrationStatements = withoutFk,
                        MigrationSql = withoutFk,
                    });
                }
                else
                {
                    sortedActive.Add(cycleItem);
                }
            }
        }

        var allSortedItems = new List<StructureSyncDiffItem>(items.Count);
        allSortedItems.AddRange(sortedDrops);
        allSortedItems.AddRange(sortedActive);
        allSortedItems.AddRange(identicals);

        for (var idx = 0; idx < allSortedItems.Count; idx++)
        {
            allSortedItems[idx] = allSortedItems[idx] with { DependencyOrder = idx };
        }

        var allStatements = new List<string>();
        foreach (var d in sortedDrops)
        {
            allStatements.AddRange(d.MigrationStatements);
        }

        foreach (var a in sortedActive)
        {
            allStatements.AddRange(a.MigrationStatements);
        }

        allStatements.AddRange(deferredCyclicFkStatements);

        return (allSortedItems.ToArray(), allStatements.ToArray());
    }

    /// <summary>
    /// 将待删除对象按逆向依赖顺序排列 (触发器 -> 视图 -> 子表 -> 父表 -> 函数)
    /// </summary>
    /// <param name="drops">待删除差异项</param>
    /// <returns>逆序拓扑排列的删除项</returns>
    private static List<StructureSyncDiffItem> SortDropsReverseTopologically(List<StructureSyncDiffItem> drops)
    {
        if (drops.Count <= 1)
        {
            return drops;
        }

        var tableDrops = drops.Where(static d => d.ObjectKind == "table").ToList();
        var dropMap = tableDrops.ToDictionary(static d => d.Id, static d => d, StringComparer.OrdinalIgnoreCase);
        var outgoing = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var inDegree = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var t in tableDrops)
        {
            outgoing[t.Id] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            inDegree[t.Id] = 0;
        }

        // 子表依赖父表, 因此删除时子表必须排在父表之前: 建立边 child -> parent
        foreach (var child in tableDrops)
        {
            foreach (var parentId in child.Dependencies)
            {
                if (!string.Equals(child.Id, parentId, StringComparison.OrdinalIgnoreCase) &&
                    dropMap.ContainsKey(parentId) &&
                    outgoing[child.Id].Add(parentId))
                {
                    inDegree[parentId]++;
                }
            }
        }

        var queue = new SortedSet<string>(
            inDegree.Where(static kv => kv.Value == 0).Select(static kv => kv.Key),
            StringComparer.Ordinal);
        var orderedTables = new List<StructureSyncDiffItem>(tableDrops.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        while (queue.Count > 0)
        {
            var id = queue.Min!;
            queue.Remove(id);
            seen.Add(id);
            orderedTables.Add(dropMap[id]);

            foreach (var parentId in outgoing[id])
            {
                inDegree[parentId]--;
                if (inDegree[parentId] == 0)
                {
                    queue.Add(parentId);
                }
            }
        }

        foreach (var rem in tableDrops.Where(t => !seen.Contains(t.Id)))
        {
            orderedTables.Add(rem);
        }

        var result = new List<StructureSyncDiffItem>(drops.Count);
        result.AddRange(drops.Where(static d => d.ObjectKind == "trigger").OrderBy(static d => d.Id, StringComparer.Ordinal));
        result.AddRange(drops.Where(static d => d.ObjectKind is "materializedView" or "view").OrderBy(static d => d.Id, StringComparer.Ordinal));
        result.AddRange(orderedTables);
        result.AddRange(drops.Where(static d => d.ObjectKind is "procedure" or "function").OrderBy(static d => d.Id, StringComparer.Ordinal));
        return result;
    }

    /// <summary>
    /// 返回不同对象类别在正向创建时的基础层级优先级
    /// </summary>
    /// <param name="objectKind">对象类别</param>
    /// <returns>从小到大的优先级序号</returns>
    private static int GetCreateOrderPriority(string objectKind) => objectKind switch
    {
        "function" => 1,
        "procedure" => 2,
        "table" => 3,
        "view" => 4,
        "materializedView" => 5,
        "trigger" => 6,
        _ => 7,
    };

    /// <summary>
    /// 将表 AST 的所属库与模式及同模式外键引用统一重绑定到目标命名空间以消除跨库比对噪音
    /// </summary>
    /// <param name="ast">原始表 AST</param>
    /// <param name="originalLocalSchema">该表原本所处的本地模式名</param>
    /// <param name="targetDb">目标数据库名</param>
    /// <param name="targetSchema">目标模式名</param>
    /// <returns>规范化命名空间后的表 AST</returns>
    private static TableDesignAst RebindTableNamespace(
        TableDesignAst ast,
        string originalLocalSchema,
        string? targetDb,
        string targetSchema)
    {
        var reboundFks = (ast.ForeignKeys ?? [])
            .Select(fk =>
            {
                var isLocalRef = string.IsNullOrWhiteSpace(fk.ReferencedSchema) ||
                    string.Equals(fk.ReferencedSchema, originalLocalSchema, StringComparison.OrdinalIgnoreCase);
                return isLocalRef ? fk with { ReferencedSchema = targetSchema } : fk;
            })
            .ToArray();

        return ast with
        {
            Database = targetDb,
            Schema = targetSchema,
            ForeignKeys = reboundFks,
        };
    }

    /// <summary>
    /// 提取表集合中的全部触发器映射表
    /// </summary>
    /// <param name="tables">表 AST 字典</param>
    /// <param name="comparer">名称比较器</param>
    /// <returns>按 表名.触发器名 索引的触发器字典</returns>
    private static Dictionary<string, (string TableName, TableTriggerDesign Trigger)> ExtractTriggerMap(
        Dictionary<string, TableDesignAst> tables,
        StringComparer comparer)
    {
        var map = new Dictionary<string, (string TableName, TableTriggerDesign Trigger)>(comparer);
        foreach (var (tblName, ast) in tables)
        {
            foreach (var trig in ast.Triggers ?? [])
            {
                map[$"{tblName}.{trig.Name}"] = (tblName, trig);
            }
        }

        return map;
    }

    /// <summary>
    /// 按引擎方言构造删除指定触发器的 DROP TRIGGER 语句
    /// </summary>
    /// <param name="engine">引擎标识</param>
    /// <param name="database">数据库名</param>
    /// <param name="schema">模式名</param>
    /// <param name="tableName">所属表名</param>
    /// <param name="triggerName">触发器名称</param>
    /// <returns>DROP TRIGGER 语句</returns>
    private static string BuildDropTriggerSql(
        string engine,
        string? database,
        string schema,
        string tableName,
        string triggerName)
    {
        if (engine == DataStudioEngines.Postgres)
        {
            var qTbl = SchemaConnectionHelper.QuoteQualifiedObject(engine, database, schema, tableName);
            return $"DROP TRIGGER IF EXISTS {SchemaConnectionHelper.QuoteIdentifier(engine, triggerName)} ON {qTbl}";
        }

        if (engine == DataStudioEngines.MySql)
        {
            return $"DROP TRIGGER IF EXISTS {SchemaConnectionHelper.QuoteQualifiedObject(engine, database, schema, triggerName)}";
        }

        return $"DROP TRIGGER IF EXISTS {SchemaConnectionHelper.QuoteIdentifier(engine, triggerName)}";
    }

    /// <summary>
    /// 生成目标表与源表之间人类可读的字段, 索引与约束差异摘要
    /// </summary>
    /// <param name="target">目标端现有表 AST</param>
    /// <param name="source">源端期望表 AST</param>
    /// <param name="comparer">名称比较器</param>
    /// <returns>中文差异摘要文本</returns>
    private static string SummarizeTableDifferences(
        TableDesignAst target,
        TableDesignAst source,
        StringComparer comparer)
    {
        var parts = new List<string>();
        var tgtCols = target.Columns.Select(static c => c.Name).ToHashSet(comparer);
        var srcCols = source.Columns.Select(static c => c.Name).ToHashSet(comparer);

        var addedCols = srcCols.Except(tgtCols, comparer).ToArray();
        var droppedCols = tgtCols.Except(srcCols, comparer).ToArray();

        if (addedCols.Length > 0)
        {
            parts.Add($"新增字段 {string.Join(", ", addedCols)}");
        }

        if (droppedCols.Length > 0)
        {
            parts.Add($"删除字段 {string.Join(", ", droppedCols)}");
        }

        var tgtIdxs = (target.Indexes ?? []).Select(static i => i.Name).ToHashSet(comparer);
        var srcIdxs = (source.Indexes ?? []).Select(static i => i.Name).ToHashSet(comparer);
        var addedIdxs = srcIdxs.Except(tgtIdxs, comparer).Count();
        var droppedIdxs = tgtIdxs.Except(srcIdxs, comparer).Count();
        if (addedIdxs > 0 || droppedIdxs > 0)
        {
            parts.Add($"索引变更 (+{addedIdxs}/-{droppedIdxs})");
        }

        if (parts.Count == 0)
        {
            parts.Add("字段类型, 约束或注释存在差异");
        }

        return string.Join("; ", parts);
    }

    /// <summary>
    /// 综合请求中的 ObjectKinds 数组或分类布尔开关解析参与比对的对象类别过滤器
    /// </summary>
    /// <param name="request">结构同步比对请求</param>
    /// <returns>限定的对象类别集合, 全选时为空</returns>
    private static HashSet<string>? ResolveObjectKindFilter(StructureSyncCompareRequest request)
    {
        if (request.ObjectKinds is { Length: > 0 })
        {
            return new HashSet<string>(
                request.ObjectKinds.Where(static k => !string.IsNullOrWhiteSpace(k)),
                StringComparer.OrdinalIgnoreCase);
        }

        if (request.IncludeTables is null &&
            request.IncludeViews is null &&
            request.IncludeRoutines is null &&
            request.IncludeTriggers is null)
        {
            return null;
        }

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (request.IncludeTables != false)
        {
            set.Add("table");
        }

        if (request.IncludeViews != false)
        {
            set.Add("view");
            set.Add("materializedView");
        }

        if (request.IncludeRoutines != false)
        {
            set.Add("function");
            set.Add("procedure");
        }

        if (request.IncludeTriggers != false)
        {
            set.Add("trigger");
        }

        return set;
    }

    /// <summary>
    /// 构造同时填充前后端对齐字段的结构差异项实例
    /// </summary>
    /// <param name="id">对象唯一键</param>
    /// <param name="objectKind">对象类别</param>
    /// <param name="schema">所属模式</param>
    /// <param name="objectName">对象名称</param>
    /// <param name="action">差异状态</param>
    /// <param name="summary">中文摘要</param>
    /// <param name="sourceDdl">源端规范化 DDL</param>
    /// <param name="targetDdl">目标端规范化 DDL</param>
    /// <param name="statements">迁移语句列表</param>
    /// <param name="dependencies">拓扑前置依赖键列表</param>
    /// <returns>结构差异项实例</returns>
    private static StructureSyncDiffItem CreateDiffItem(
        string id,
        string objectKind,
        string schema,
        string objectName,
        string action,
        string summary,
        string sourceDdl,
        string targetDdl,
        string[] statements,
        string[] dependencies) =>
        new(
            Id: id,
            ObjectKind: objectKind,
            Schema: schema,
            ObjectName: objectName,
            Action: action,
            Status: action,
            Summary: summary,
            SourceDdl: sourceDdl,
            TargetDdl: targetDdl,
            MigrationStatements: statements,
            MigrationSql: statements,
            DependencyOrder: 0,
            Dependencies: dependencies);

    /// <summary>
    /// 构造区分 PostgreSQL 重载函数的比对唯一键
    /// </summary>
    /// <param name="engine">引擎标识</param>
    /// <param name="item">目录对象条目</param>
    /// <returns>比对唯一键</returns>
    private static string FormatRoutineCompareKey(string engine, CatalogRichObjectItem item) =>
        engine == DataStudioEngines.Postgres && item.Signature is not null
            ? $"{item.Name}({item.Signature})"
            : item.Name;

    /// <summary>
    /// 压缩连续空白字符以便对跨环境视图或函数 DDL 做语义等价判定
    /// </summary>
    /// <param name="ddl">原始 DDL 文本</param>
    /// <returns>空白归一化后的文本</returns>
    private static string NormalizeWhitespace(string ddl)
    {
        var sb = new StringBuilder(ddl.Length);
        var prevSpace = false;
        foreach (var ch in ddl.Trim())
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!prevSpace)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
            }
            else
            {
                sb.Append(ch);
                prevSpace = false;
            }
        }

        return sb.ToString();
    }
}
