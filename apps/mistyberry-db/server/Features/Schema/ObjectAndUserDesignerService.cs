using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MistyBerry.AppSdk;
using MistyBerry.DataStudio.Drivers;
using MySqlConnector;
using Npgsql;

namespace MistyBerry.DataStudio;

/// <summary>
/// 提供视图与物化视图设计器, 函数/存储过程/定时事件设计器与参数化运行器, 数据库用户角色权限矩阵及活跃会话监控服务
/// </summary>
/// <param name="studio">连接档案与凭据解析协调器</param>
/// <param name="sdk">内核审计与能力授权客户端</param>
internal sealed class ObjectAndUserDesignerService(Studio studio, IMistyBerryKernelSdkClient sdk)
{
    /// <summary>
    /// 允许出现在 GRANT / REVOKE 权限矩阵中的安全标准 SQL 权限词条白名单
    /// </summary>
    private static readonly HashSet<string> AllowedPrivilegeTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "ALL",
        "ALL PRIVILEGES",
        "SELECT",
        "INSERT",
        "UPDATE",
        "DELETE",
        "TRUNCATE",
        "REFERENCES",
        "TRIGGER",
        "CREATE",
        "CONNECT",
        "TEMPORARY",
        "TEMP",
        "EXECUTE",
        "USAGE",
        "ALTER",
        "DROP",
        "INDEX",
        "CREATE VIEW",
        "SHOW VIEW",
        "CREATE ROUTINE",
        "ALTER ROUTINE",
        "EVENT",
        "LOCK TABLES",
        "CREATE TEMPORARY TABLES",
        "PROCESS",
        "RELOAD",
        "SHOW DATABASES",
        "REPLICATION SLAVE",
        "REPLICATION CLIENT",
    };

    /// <summary>
    /// 内省目标视图或 PostgreSQL 物化视图的查询定义与高级选项
    /// </summary>
    /// <param name="owner">当前桌面账号标识</param>
    /// <param name="request">视图内省请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>视图设计 AST</returns>
    public async Task<ViewDesignAst> InspectViewAsync(
        long owner,
        ViewInspectRequest request,
        CancellationToken ct)
    {
        var settings = await SchemaConnectionHelper.ResolveRelationalAsync(
            studio,
            owner,
            request.ConnectionId,
            request.SqliteFilePath,
            request.Database,
            ct);
        return await InspectViewCoreAsync(settings, request.Database, request.Schema, request.EffectiveName, request.IsMaterialized, ct);
    }

    /// <summary>
    /// 基于已解析连接参数内省单个视图或物化视图定义, 供设计器与结构同步共享复用
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <param name="database">目标数据库名</param>
    /// <param name="schema">目标模式名</param>
    /// <param name="viewName">视图名称</param>
    /// <param name="isMaterialized">是否为物化视图</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>视图设计 AST</returns>
    internal static async Task<ViewDesignAst> InspectViewCoreAsync(
        DataStudioConnectionSettings settings,
        string? database,
        string? schema,
        string viewName,
        bool isMaterialized,
        CancellationToken ct)
    {
        DataStudioDriverHelpers.ValidateIdentifier(viewName);
        var cleanName = viewName.Trim();
        var (effectiveDb, effectiveSchema) = SchemaConnectionHelper.ResolveNamespace(settings, database, schema);

        if (settings.Engine == DataStudioEngines.Postgres)
        {
            await using (var source = SchemaConnectionHelper.CreatePostgresSource(settings with { Database = effectiveDb }))
            {
                await using (var conn = source.CreateConnection())
                {
                    await conn.OpenAsync(ct);
                    await using (var cmd = conn.CreateCommand())
                    {
                        cmd.CommandText = """
                                          SELECT c.relkind::text,
                                                 pg_catalog.pg_get_viewdef(c.oid, true) AS view_sql,
                                                 obj_description(c.oid, 'pg_class') AS comment_text,
                                                 ts.spcname,
                                                 c.reloptions
                                          FROM pg_catalog.pg_class c
                                          JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                                          LEFT JOIN pg_catalog.pg_tablespace ts ON ts.oid = c.reltablespace
                                          WHERE n.nspname = @schema
                                            AND c.relname = @name
                                            AND c.relkind IN ('v', 'm');
                                          """;
                        DataStudioDriverHelpers.AddParameter(cmd, "@schema", effectiveSchema);
                        DataStudioDriverHelpers.AddParameter(cmd, "@name", cleanName);
                        await using (var reader = await cmd.ExecuteReaderAsync(ct))
                        {
                            if (!await reader.ReadAsync(ct))
                            {
                                throw new DataStudioException(404, "db_view_not_found", $"未找到 PostgreSQL 视图: {effectiveSchema}.{cleanName}");
                            }

                            var relKind = reader.GetString(0);
                            var mat = relKind == "m" || isMaterialized;
                            var selectSql = reader.GetString(1).Trim().TrimEnd(';');
                            var comment = reader.IsDBNull(2) ? null : reader.GetString(2);
                            var tablespace = reader.IsDBNull(3) ? null : reader.GetString(3);
                            var relOpts = reader.IsDBNull(4) ? [] : reader.GetFieldValue<string[]>(4);

                            string? checkOpt = null;
                            string? sqlSec = null;
                            foreach (var opt in relOpts)
                            {
                                if (opt.StartsWith("check_option=", StringComparison.OrdinalIgnoreCase))
                                {
                                    checkOpt = opt[13..].ToUpperInvariant();
                                }
                                else if (opt.Equals("security_invoker=true", StringComparison.OrdinalIgnoreCase))
                                {
                                    sqlSec = "INVOKER";
                                }
                            }

                            var ast = new ViewDesignAst(
                                SelectSql: selectSql,
                                Name: cleanName,
                                ViewName: cleanName,
                                Database: effectiveDb,
                                Schema: effectiveSchema,
                                OriginalName: cleanName,
                                OriginalViewName: cleanName,
                                IsMaterialized: mat,
                                CheckOption: checkOpt,
                                SqlSecurity: sqlSec,
                                Tablespace: tablespace,
                                Comment: comment);
                            var ddl = SchemaConnectionHelper.JoinSqlStatements(
                                CompileViewSaveStatements(DataStudioEngines.Postgres, isNew: true, null, ast));
                            return ast with { Ddl = ddl };
                        }
                    }
                }
            }
        }

        if (settings.Engine == DataStudioEngines.MySql)
        {
            await using (var conn = SchemaConnectionHelper.CreateMySqlConnection(settings with { Database = effectiveDb }))
            {
                await conn.OpenAsync(ct);
                string selectSql;
                string? checkOpt;
                string? secType;
                string? definer;

                await using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = """
                                      SELECT VIEW_DEFINITION,
                                             CHECK_OPTION,
                                             SECURITY_TYPE,
                                             DEFINER
                                      FROM information_schema.VIEWS
                                      WHERE TABLE_SCHEMA = @db
                                        AND TABLE_NAME = @name;
                                      """;
                    DataStudioDriverHelpers.AddParameter(cmd, "@db", effectiveDb);
                    DataStudioDriverHelpers.AddParameter(cmd, "@name", cleanName);
                    await using (var reader = await cmd.ExecuteReaderAsync(ct))
                    {
                        if (!await reader.ReadAsync(ct))
                        {
                            throw new DataStudioException(404, "db_view_not_found", $"未找到 MySQL 视图: {effectiveDb}.{cleanName}");
                        }

                        selectSql = reader.IsDBNull(0) ? "SELECT 1" : reader.GetString(0).Trim().TrimEnd(';');
                        var rawChk = reader.IsDBNull(1) ? "NONE" : reader.GetString(1);
                        checkOpt = string.Equals(rawChk, "NONE", StringComparison.OrdinalIgnoreCase) ? null : rawChk.ToUpperInvariant();
                        secType = reader.IsDBNull(2) ? null : reader.GetString(2).ToUpperInvariant();
                        definer = reader.IsDBNull(3) ? null : reader.GetString(3);
                    }
                }

                string? rawDdl = null;
                string? algorithm = null;
                try
                {
                    var qView = $"{DataStudioDriverHelpers.QuoteBacktick(effectiveDb)}.{DataStudioDriverHelpers.QuoteBacktick(cleanName)}";
                    await using (var showCmd = conn.CreateCommand())
                    {
                        showCmd.CommandText = $"SHOW CREATE VIEW {qView};";
                        await using (var reader = await showCmd.ExecuteReaderAsync(ct))
                        {
                            if (await reader.ReadAsync(ct) && reader.FieldCount >= 2 && !reader.IsDBNull(1))
                            {
                                rawDdl = reader.GetString(1);
                                var algMatch = Regex.Match(rawDdl, @"(?i)\bALGORITHM\s*=\s*(UNDEFINED|MERGE|TEMPTABLE)\b", RegexOptions.CultureInvariant);
                                if (algMatch.Success)
                                {
                                    algorithm = algMatch.Groups[1].Value.ToUpperInvariant();
                                }
                            }
                        }
                    }
                }
                catch (MySqlException)
                {
                }

                var ast = new ViewDesignAst(
                    SelectSql: selectSql,
                    Name: cleanName,
                    ViewName: cleanName,
                    Database: effectiveDb,
                    Schema: effectiveDb,
                    OriginalName: cleanName,
                    OriginalViewName: cleanName,
                    CheckOption: checkOpt,
                    Algorithm: algorithm,
                    SqlSecurity: secType,
                    Definer: definer);
                return ast with
                {
                    Ddl = rawDdl ?? SchemaConnectionHelper.JoinSqlStatements(
                        CompileViewSaveStatements(DataStudioEngines.MySql, isNew: true, null, ast)),
                };
            }
        }

        await using (var sqConn = await SchemaConnectionHelper.OpenSqliteConnectionAsync(settings, readOnly: true, 15, ct))
        {
            await using (var cmd = sqConn.CreateCommand())
            {
                cmd.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'view' AND name = @name;";
                DataStudioDriverHelpers.AddParameter(cmd, "@name", cleanName);
                var raw = await cmd.ExecuteScalarAsync(ct) as string;
                if (string.IsNullOrWhiteSpace(raw))
                {
                    throw new DataStudioException(404, "db_view_not_found", $"未找到 SQLite 视图: {cleanName}");
                }

                return new ViewDesignAst(
                    SelectSql: SqliteDdlParser.ExtractViewSelectSql(raw),
                    Name: cleanName,
                    ViewName: cleanName,
                    Database: "main",
                    Schema: effectiveSchema,
                    OriginalName: cleanName,
                    OriginalViewName: cleanName,
                    Comment: SqliteDdlParser.ExtractObjectComment(raw),
                    Ddl: raw.Trim());
            }
        }
    }

    /// <summary>
    /// 预览或保存视图及物化视图定义 (SQLite 在原子事务内安全替换校验)
    /// </summary>
    /// <param name="owner">当前桌面账号标识</param>
    /// <param name="request">视图保存请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>生成的视图 DDL 与执行状态</returns>
    public async Task<DdlSaveResult> SaveViewAsync(
        long owner,
        ViewSaveRequest request,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request.Draft);
        var draftViewName = request.Draft.EffectiveName;
        DataStudioDriverHelpers.ValidateIdentifier(draftViewName);

        var targetDb = request.Database ?? request.Draft.Database;
        var targetSchema = request.Schema ?? request.Draft.Schema;
        var isNew = request.EffectiveIsNew;
        var settings = await SchemaConnectionHelper.ResolveRelationalAsync(
            studio,
            owner,
            request.ConnectionId,
            request.SqliteFilePath,
            targetDb,
            ct);
        var (effectiveDb, effectiveSchema) = SchemaConnectionHelper.ResolveNamespace(settings, targetDb, targetSchema);
        var execSettings = settings.Engine is DataStudioEngines.Postgres or DataStudioEngines.MySql
            ? settings with { Database = effectiveDb }
            : settings;

        var normalizedDraft = request.Draft with
        {
            Database = effectiveDb,
            Schema = effectiveSchema,
            Name = draftViewName,
            ViewName = draftViewName,
        };

        var statements = CompileViewSaveStatements(settings.Engine, isNew, request.Original, normalizedDraft);
        var sqlText = SchemaConnectionHelper.JoinSqlStatements(statements);

        if (request.PreviewOnly)
        {
            return new DdlSaveResult(false, statements, statements, sqlText, "已生成视图定义 SQL 预览");
        }

        await SchemaConnectionHelper.EnsureWriteAuthorizedAsync(
            sdk,
            owner,
            request.ConnectionId,
            execSettings,
            request.ConfirmWrite,
            previewOnly: false,
            action: isNew ? "designer.view.create" : "designer.view.alter",
            detail: $"view={effectiveSchema}.{draftViewName} materialized={normalizedDraft.IsMaterialized}",
            ct: ct);

        await SchemaConnectionHelper.ExecuteStatementsAsync(execSettings, statements, useTransaction: true, ct);
        return new DdlSaveResult(true, statements, statements, sqlText, $"已保存视图 {draftViewName}");
    }

    /// <summary>
    /// 按引擎方言编译视图或物化视图的创建与替换语句数组
    /// </summary>
    /// <param name="engine">规范化引擎标识</param>
    /// <param name="isNew">是否为新建视图</param>
    /// <param name="original">编辑前原始视图 AST</param>
    /// <param name="draft">目标视图 AST</param>
    /// <returns>有序 DDL 语句数组</returns>
    internal static string[] CompileViewSaveStatements(
        string engine,
        bool isNew,
        ViewDesignAst? original,
        ViewDesignAst draft)
    {
        var selectBody = SchemaConnectionHelper.ValidateInlineExpression(
            (draft.SelectSql ?? string.Empty).Trim().TrimEnd(';'),
            "视图 SELECT 查询");
        var stmts = new List<string>();
        var colAliasSql = draft.Columns is { Length: > 0 }
            ? $" ({string.Join(", ", draft.Columns.Select(c => SchemaConnectionHelper.QuoteIdentifier(engine, c)))})"
            : string.Empty;

        var draftName = draft.EffectiveName;
        var oldViewName = original?.EffectiveName;
        if (string.IsNullOrWhiteSpace(oldViewName))
        {
            oldViewName = draft.EffectiveOriginalName;
        }

        if (engine == DataStudioEngines.Postgres)
        {
            var schema = draft.Schema ?? "public";
            var qDraft = SchemaConnectionHelper.QuoteQualifiedObject(engine, draft.Database, schema, draftName);

            if (draft.IsMaterialized)
            {
                if (!isNew && !string.IsNullOrWhiteSpace(oldViewName))
                {
                    var qOld = SchemaConnectionHelper.QuoteQualifiedObject(engine, draft.Database, schema, oldViewName);
                    stmts.Add($"DROP MATERIALIZED VIEW IF EXISTS {qOld}");
                }

                var tsClause = string.IsNullOrWhiteSpace(draft.Tablespace)
                    ? string.Empty
                    : $" TABLESPACE {DataStudioDriverHelpers.QuoteDoubleQuote(draft.Tablespace)}";
                var dataClause = draft.WithData ? "WITH DATA" : "WITH NO DATA";
                stmts.Add($"CREATE MATERIALIZED VIEW {qDraft}{colAliasSql}{tsClause} AS\n{selectBody}\n{dataClause}");
                if (!string.IsNullOrWhiteSpace(draft.Comment))
                {
                    stmts.Add($"COMMENT ON MATERIALIZED VIEW {qDraft} IS {SchemaConnectionHelper.QuoteLiteral(engine, draft.Comment)}");
                }

                return stmts.ToArray();
            }

            if (!isNew && !string.IsNullOrWhiteSpace(oldViewName) && !string.Equals(oldViewName.Trim(), draftName, StringComparison.Ordinal))
            {
                var qOld = SchemaConnectionHelper.QuoteQualifiedObject(engine, draft.Database, schema, oldViewName);
                stmts.Add($"ALTER VIEW {qOld} RENAME TO {DataStudioDriverHelpers.QuoteDoubleQuote(draftName)}");
            }

            var withOpts = string.Equals(draft.SqlSecurity, "INVOKER", StringComparison.OrdinalIgnoreCase)
                ? " WITH (security_invoker = true)"
                : string.Empty;
            var checkClause = draft.CheckOption?.Trim().ToUpperInvariant() switch
            {
                "LOCAL" => "\nWITH LOCAL CHECK OPTION",
                "CASCADED" => "\nWITH CASCADED CHECK OPTION",
                _ => string.Empty,
            };

            stmts.Add($"CREATE OR REPLACE VIEW {qDraft}{colAliasSql}{withOpts} AS\n{selectBody}{checkClause}");
            if (!string.IsNullOrWhiteSpace(draft.Comment) || (!isNew && !string.IsNullOrWhiteSpace(original?.Comment)))
            {
                var lit = string.IsNullOrWhiteSpace(draft.Comment)
                    ? "NULL"
                    : SchemaConnectionHelper.QuoteLiteral(engine, draft.Comment);
                stmts.Add($"COMMENT ON VIEW {qDraft} IS {lit}");
            }

            return stmts.ToArray();
        }

        if (engine == DataStudioEngines.MySql)
        {
            if (draft.IsMaterialized)
            {
                throw new DataStudioException(400, "db_feature_unsupported", "MySQL 不支持原生物化视图");
            }

            var db = draft.Database ?? draft.Schema;
            var qDraft = SchemaConnectionHelper.QuoteQualifiedObject(engine, db, db, draftName);
            var algClause = draft.Algorithm?.Trim().ToUpperInvariant() switch
            {
                "MERGE" => " ALGORITHM = MERGE",
                "TEMPTABLE" => " ALGORITHM = TEMPTABLE",
                "UNDEFINED" => " ALGORITHM = UNDEFINED",
                _ => string.Empty,
            };
            var secClause = draft.SqlSecurity?.Trim().ToUpperInvariant() switch
            {
                "INVOKER" => " SQL SECURITY INVOKER",
                "DEFINER" => " SQL SECURITY DEFINER",
                _ => string.Empty,
            };
            var chkClause = draft.CheckOption?.Trim().ToUpperInvariant() switch
            {
                "LOCAL" => "\nWITH LOCAL CHECK OPTION",
                "CASCADED" => "\nWITH CASCADED CHECK OPTION",
                _ => string.Empty,
            };

            stmts.Add($"CREATE OR REPLACE{algClause}{secClause} VIEW {qDraft}{colAliasSql} AS\n{selectBody}{chkClause}");

            if (!isNew && !string.IsNullOrWhiteSpace(oldViewName) && !string.Equals(oldViewName.Trim(), draftName, StringComparison.OrdinalIgnoreCase))
            {
                var qOld = SchemaConnectionHelper.QuoteQualifiedObject(engine, db, db, oldViewName);
                stmts.Add($"DROP VIEW IF EXISTS {qOld}");
            }

            return stmts.ToArray();
        }

        // SQLite 事务内先删除原视图再重建新视图, 若 SELECT 非法则整笔事务回滚保护原视图不丢失
        if (draft.IsMaterialized)
        {
            throw new DataStudioException(400, "db_feature_unsupported", "SQLite 不支持原生物化视图");
        }

        var oldSqName = !string.IsNullOrWhiteSpace(oldViewName) ? oldViewName : draftName;
        if (!isNew)
        {
            stmts.Add($"DROP VIEW IF EXISTS {DataStudioDriverHelpers.QuoteDoubleQuote(oldSqName)}");
            if (!string.Equals(oldSqName, draftName, StringComparison.OrdinalIgnoreCase))
            {
                stmts.Add($"DROP VIEW IF EXISTS {DataStudioDriverHelpers.QuoteDoubleQuote(draftName)}");
            }
        }

        stmts.Add($"CREATE VIEW {DataStudioDriverHelpers.QuoteDoubleQuote(draftName)}{colAliasSql} AS\n{selectBody}");
        return stmts.ToArray();
    }

    /// <summary>
    /// 内省目标函数, 存储过程或 MySQL 定时事件的详细参数列表与主体源码
    /// </summary>
    /// <param name="owner">当前桌面账号标识</param>
    /// <param name="request">例程内省请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>例程或定时事件设计 AST</returns>
    public async Task<RoutineDesignAst> InspectRoutineAsync(
        long owner,
        RoutineInspectRequest request,
        CancellationToken ct)
    {
        var settings = await SchemaConnectionHelper.ResolveRelationalAsync(
            studio,
            owner,
            request.ConnectionId,
            request.SqliteFilePath,
            request.Database,
            ct);
        return await InspectRoutineCoreAsync(
            settings,
            request.Database,
            request.Schema,
            request.Name,
            request.Kind,
            request.Signature,
            ct);
    }

    /// <summary>
    /// 基于已解析连接参数内省单个函数, 存储过程或定时事件 AST
    /// </summary>
    /// <param name="settings">已解析连接参数</param>
    /// <param name="database">目标数据库名</param>
    /// <param name="schema">目标模式名</param>
    /// <param name="name">例程或事件名</param>
    /// <param name="kind">类别 function, procedure 或 event</param>
    /// <param name="signature">可选重载签名</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>例程设计 AST</returns>
    internal static async Task<RoutineDesignAst> InspectRoutineCoreAsync(
        DataStudioConnectionSettings settings,
        string? database,
        string? schema,
        string name,
        string kind,
        string? signature,
        CancellationToken ct)
    {
        if (settings.Engine == DataStudioEngines.Sqlite)
        {
            throw new DataStudioException(400, "db_feature_unsupported", "SQLite 不支持持久化存储过程或自定义 SQL 函数设计器");
        }

        DataStudioDriverHelpers.ValidateIdentifier(name);
        var cleanName = name.Trim();
        var normKind = (kind ?? "function").Trim().ToLowerInvariant();
        var (effectiveDb, effectiveSchema) = SchemaConnectionHelper.ResolveNamespace(settings, database, schema);

        if (settings.Engine == DataStudioEngines.Postgres)
        {
            if (normKind == "event")
            {
                throw new DataStudioException(400, "db_feature_unsupported", "PostgreSQL 不包含内置定时 EVENT 对象");
            }

            await using (var source = SchemaConnectionHelper.CreatePostgresSource(settings with { Database = effectiveDb }))
            {
                await using (var conn = source.CreateConnection())
                {
                    await conn.OpenAsync(ct);
                    await using (var cmd = conn.CreateCommand())
                    {
                        cmd.CommandText = """
                                          SELECT p.prokind::text,
                                                 p.prosrc,
                                                 l.lanname,
                                                 p.provolatile::text,
                                                 p.prosecdef,
                                                 p.proisstrict,
                                                 pg_catalog.pg_get_function_arguments(p.oid) AS full_args,
                                                 pg_catalog.pg_get_function_identity_arguments(p.oid) AS id_args,
                                                 CASE WHEN p.prokind = 'p' THEN NULL ELSE pg_catalog.pg_get_function_result(p.oid) END AS ret_type,
                                                 obj_description(p.oid, 'pg_proc') AS comment_text,
                                                 pg_catalog.pg_get_functiondef(p.oid) AS full_ddl
                                          FROM pg_catalog.pg_proc p
                                          JOIN pg_catalog.pg_namespace n ON n.oid = p.pronamespace
                                          JOIN pg_catalog.pg_language l ON l.oid = p.prolang
                                          WHERE n.nspname = @schema
                                            AND p.proname = @name
                                            AND (@sig IS NULL OR pg_catalog.pg_get_function_identity_arguments(p.oid) = @sig)
                                          ORDER BY p.oid
                                          LIMIT 1;
                                          """;
                        DataStudioDriverHelpers.AddParameter(cmd, "@schema", effectiveSchema);
                        DataStudioDriverHelpers.AddParameter(cmd, "@name", cleanName);
                        DataStudioDriverHelpers.AddParameter(cmd, "@sig", string.IsNullOrWhiteSpace(signature) ? null : signature.Trim());
                        await using (var reader = await cmd.ExecuteReaderAsync(ct))
                        {
                            if (!await reader.ReadAsync(ct))
                            {
                                throw new DataStudioException(404, "db_routine_not_found", $"未找到 PostgreSQL 函数或过程: {effectiveSchema}.{cleanName}");
                            }

                            var proKind = reader.GetString(0) == "p" ? "procedure" : "function";
                            var body = reader.IsDBNull(1) ? string.Empty : reader.GetString(1).Trim();
                            var lang = reader.GetString(2);
                            var vol = reader.GetString(3) switch
                            {
                                "i" => "IMMUTABLE",
                                "s" => "STABLE",
                                _ => "VOLATILE",
                            };
                            var secDef = reader.GetBoolean(4);
                            var isStrict = reader.GetBoolean(5);
                            var fullArgs = reader.IsDBNull(6) ? string.Empty : reader.GetString(6);
                            var idArgs = reader.IsDBNull(7) ? string.Empty : reader.GetString(7);
                            var retType = reader.IsDBNull(8) ? null : reader.GetString(8);
                            var comment = reader.IsDBNull(9) ? null : reader.GetString(9);
                            var ddl = reader.IsDBNull(10) ? null : reader.GetString(10);

                            var returnsSet = retType is not null && retType.StartsWith("SETOF ", StringComparison.OrdinalIgnoreCase);
                            return new RoutineDesignAst(
                                Name: cleanName,
                                Kind: proKind,
                                Body: body,
                                BodySql: body,
                                Database: effectiveDb,
                                Schema: effectiveSchema,
                                OriginalName: cleanName,
                                OriginalSignature: idArgs,
                                Parameters: ParsePostgresArgumentList(fullArgs),
                                ReturnType: returnsSet ? retType![6..].Trim() : retType,
                                ReturnsSet: returnsSet,
                                Language: lang,
                                Volatility: vol,
                                Security: secDef ? "DEFINER" : "INVOKER",
                                SecurityDefiner: secDef,
                                StrictNullInput: isStrict,
                                StrictNulls: isStrict,
                                Comment: comment,
                                Ddl: ddl);
                        }
                    }
                }
            }
        }

        // MySQL 函数, 存储过程或定时事件内省
        await using (var myConn = SchemaConnectionHelper.CreateMySqlConnection(settings with { Database = effectiveDb }))
        {
            await myConn.OpenAsync(ct);

            if (normKind == "event")
            {
                await using (var evCmd = myConn.CreateCommand())
                {
                    evCmd.CommandText = """
                                        SELECT EVENT_DEFINITION,
                                               EVENT_TYPE,
                                               EXECUTE_AT,
                                               INTERVAL_VALUE,
                                               INTERVAL_FIELD,
                                               STARTS,
                                               ENDS,
                                               STATUS,
                                               ON_COMPLETION,
                                               EVENT_COMMENT
                                        FROM information_schema.EVENTS
                                        WHERE EVENT_SCHEMA = @db
                                          AND EVENT_NAME = @name;
                                        """;
                    DataStudioDriverHelpers.AddParameter(evCmd, "@db", effectiveDb);
                    DataStudioDriverHelpers.AddParameter(evCmd, "@name", cleanName);
                    await using (var reader = await evCmd.ExecuteReaderAsync(ct))
                    {
                        if (!await reader.ReadAsync(ct))
                        {
                            throw new DataStudioException(404, "db_event_not_found", $"未找到 MySQL 定时事件: {effectiveDb}.{cleanName}");
                        }

                        var evBody = reader.IsDBNull(0) ? "SELECT 1" : reader.GetString(0);
                        var evType = reader.IsDBNull(1) ? "RECURRING" : reader.GetString(1);
                        var isOnce = string.Equals(evType, "ONE TIME", StringComparison.OrdinalIgnoreCase);
                        var execAt = reader.IsDBNull(2) ? null : Convert.ToString(reader.GetValue(2), CultureInfo.InvariantCulture);
                        var intVal = reader.IsDBNull(3) ? "1" : Convert.ToString(reader.GetValue(3), CultureInfo.InvariantCulture);
                        var intField = reader.IsDBNull(4) ? "HOUR" : reader.GetString(4);
                        var starts = reader.IsDBNull(5) ? null : Convert.ToString(reader.GetValue(5), CultureInfo.InvariantCulture);
                        var ends = reader.IsDBNull(6) ? null : Convert.ToString(reader.GetValue(6), CultureInfo.InvariantCulture);
                        var status = reader.IsDBNull(7) ? "ENABLE" : reader.GetString(7);
                        var onComp = reader.IsDBNull(8) ? "PRESERVE" : reader.GetString(8);
                        var comment = reader.IsDBNull(9) || string.IsNullOrWhiteSpace(reader.GetString(9)) ? null : reader.GetString(9);

                        var preserve = !onComp.Contains("NOT", StringComparison.OrdinalIgnoreCase);
                        var enabled = !status.StartsWith("DISABLE", StringComparison.OrdinalIgnoreCase);
                        var schedKind = isOnce ? "AT" : "EVERY";
                        var ast = new RoutineDesignAst(
                            Name: cleanName,
                            Kind: "event",
                            Body: evBody,
                            BodySql: evBody,
                            Database: effectiveDb,
                            Schema: effectiveDb,
                            OriginalName: cleanName,
                            EventScheduleType: schedKind,
                            ScheduleKind: schedKind,
                            EventIntervalValue: intVal,
                            IntervalValue: intVal,
                            EventIntervalField: intField,
                            IntervalUnit: intField,
                            EventExecuteAt: execAt,
                            ExecuteAt: execAt,
                            EventStarts: starts,
                            StartsAt: starts,
                            EventEnds: ends,
                            EndsAt: ends,
                            EventStatus: status,
                            EventEnabled: enabled,
                            EventPreserveOnCompletion: preserve,
                            OnCompletionPreserve: preserve,
                            Comment: comment);
                        var ddl = SchemaConnectionHelper.JoinSqlStatements(
                            CompileRoutineSaveStatements(DataStudioEngines.MySql, isNew: true, null, ast));
                        return ast with { Ddl = ddl };
                    }
                }
            }

            var myRoutineType = normKind == "procedure" ? "PROCEDURE" : "FUNCTION";
            string bodyText;
            string? retDtd;
            bool deterministic;
            string? sqlAccess;
            string? secType;
            string? rtComment;

            await using (var rtCmd = myConn.CreateCommand())
            {
                rtCmd.CommandText = """
                                    SELECT ROUTINE_DEFINITION,
                                           DTD_IDENTIFIER,
                                           IS_DETERMINISTIC,
                                           SQL_DATA_ACCESS,
                                           SECURITY_TYPE,
                                           ROUTINE_COMMENT
                                    FROM information_schema.ROUTINES
                                    WHERE ROUTINE_SCHEMA = @db
                                      AND ROUTINE_NAME = @name
                                      AND ROUTINE_TYPE = @rtype;
                                    """;
                DataStudioDriverHelpers.AddParameter(rtCmd, "@db", effectiveDb);
                DataStudioDriverHelpers.AddParameter(rtCmd, "@name", cleanName);
                DataStudioDriverHelpers.AddParameter(rtCmd, "@rtype", myRoutineType);
                await using (var reader = await rtCmd.ExecuteReaderAsync(ct))
                {
                    if (!await reader.ReadAsync(ct))
                    {
                        throw new DataStudioException(404, "db_routine_not_found", $"未找到 MySQL {myRoutineType}: {effectiveDb}.{cleanName}");
                    }

                    bodyText = reader.IsDBNull(0) ? "BEGIN\nEND" : reader.GetString(0);
                    retDtd = reader.IsDBNull(1) ? null : reader.GetString(1);
                    deterministic = !reader.IsDBNull(2) && string.Equals(reader.GetString(2), "YES", StringComparison.OrdinalIgnoreCase);
                    sqlAccess = reader.IsDBNull(3) ? "CONTAINS SQL" : reader.GetString(3);
                    secType = reader.IsDBNull(4) ? "DEFINER" : reader.GetString(4);
                    rtComment = reader.IsDBNull(5) || string.IsNullOrWhiteSpace(reader.GetString(5)) ? null : reader.GetString(5);
                }
            }

            var parameters = new List<RoutineParameterDesign>();
            await using (var pCmd = myConn.CreateCommand())
            {
                pCmd.CommandText = """
                                   SELECT PARAMETER_MODE,
                                          PARAMETER_NAME,
                                          DTD_IDENTIFIER
                                   FROM information_schema.PARAMETERS
                                   WHERE SPECIFIC_SCHEMA = @db
                                     AND SPECIFIC_NAME = @name
                                     AND ROUTINE_TYPE = @rtype
                                     AND ORDINAL_POSITION > 0
                                   ORDER BY ORDINAL_POSITION;
                                   """;
                DataStudioDriverHelpers.AddParameter(pCmd, "@db", effectiveDb);
                DataStudioDriverHelpers.AddParameter(pCmd, "@name", cleanName);
                DataStudioDriverHelpers.AddParameter(pCmd, "@rtype", myRoutineType);
                await using (var reader = await pCmd.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        var mode = reader.IsDBNull(0) ? "IN" : reader.GetString(0).ToUpperInvariant();
                        var pName = reader.IsDBNull(1) ? $"p{parameters.Count + 1}" : reader.GetString(1);
                        var dtd = reader.IsDBNull(2) ? "INT" : reader.GetString(2);
                        parameters.Add(new RoutineParameterDesign(pName, dtd, mode));
                    }
                }
            }

            var isDefiner = string.Equals(secType, "DEFINER", StringComparison.OrdinalIgnoreCase);
            var myAst = new RoutineDesignAst(
                Name: cleanName,
                Kind: normKind == "procedure" ? "procedure" : "function",
                Body: bodyText,
                BodySql: bodyText,
                Database: effectiveDb,
                Schema: effectiveDb,
                OriginalName: cleanName,
                Parameters: parameters.ToArray(),
                ReturnType: retDtd,
                Language: "SQL",
                Security: secType,
                SecurityDefiner: isDefiner,
                Deterministic: deterministic,
                SqlDataAccess: sqlAccess,
                Comment: rtComment);
            var myDdl = SchemaConnectionHelper.JoinSqlStatements(
                CompileRoutineSaveStatements(DataStudioEngines.MySql, isNew: true, null, myAst));
            return myAst with { Ddl = myDdl };
        }
    }

    /// <summary>
    /// 预览或保存函数, 存储过程及 MySQL 定时事件定义
    /// </summary>
    /// <param name="owner">当前桌面账号标识</param>
    /// <param name="request">例程保存请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>生成的 DDL 与执行结果</returns>
    public async Task<DdlSaveResult> SaveRoutineAsync(
        long owner,
        RoutineSaveRequest request,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request.Draft);
        DataStudioDriverHelpers.ValidateIdentifier(request.Draft.Name);

        var targetDb = request.Database ?? request.Draft.Database;
        var targetSchema = request.Schema ?? request.Draft.Schema;
        var isNew = request.EffectiveIsNew;
        var settings = await SchemaConnectionHelper.ResolveRelationalAsync(
            studio,
            owner,
            request.ConnectionId,
            request.SqliteFilePath,
            targetDb,
            ct);
        if (settings.Engine == DataStudioEngines.Sqlite)
        {
            throw new DataStudioException(400, "db_feature_unsupported", "SQLite 不支持存储过程或自定义 SQL 函数设计器");
        }

        var (effectiveDb, effectiveSchema) = SchemaConnectionHelper.ResolveNamespace(settings, targetDb, targetSchema);
        var execSettings = settings with { Database = effectiveDb };
        var normalizedDraft = request.Draft with
        {
            Database = effectiveDb,
            Schema = effectiveSchema,
            Name = request.Draft.Name.Trim(),
        };

        var statements = CompileRoutineSaveStatements(settings.Engine, isNew, request.Original, normalizedDraft);
        var sqlText = SchemaConnectionHelper.JoinSqlStatements(statements);

        if (request.PreviewOnly)
        {
            return new DdlSaveResult(false, statements, statements, sqlText, "已生成例程设计 SQL 预览");
        }

        var normKind = (normalizedDraft.Kind ?? "function").Trim().ToLowerInvariant();
        await SchemaConnectionHelper.EnsureWriteAuthorizedAsync(
            sdk,
            owner,
            request.ConnectionId,
            execSettings,
            request.ConfirmWrite,
            previewOnly: false,
            action: $"designer.{normKind}.{(isNew ? "create" : "alter")}",
            detail: $"name={effectiveSchema}.{normalizedDraft.Name}",
            ct: ct);

        await SchemaConnectionHelper.ExecuteStatementsAsync(
            execSettings,
            statements,
            useTransaction: settings.Engine == DataStudioEngines.Postgres,
            ct: ct);
        return new DdlSaveResult(true, statements, statements, sqlText, $"已保存 {normalizedDraft.Kind} ({normalizedDraft.Name})");
    }

    /// <summary>
    /// 按引擎方言编译函数, 存储过程或 MySQL 定时事件的 DDL 语句列表
    /// </summary>
    /// <param name="engine">引擎标识</param>
    /// <param name="isNew">是否新建</param>
    /// <param name="original">原始 AST</param>
    /// <param name="draft">目标 AST</param>
    /// <returns>有序 DDL 语句数组</returns>
    internal static string[] CompileRoutineSaveStatements(
        string engine,
        bool isNew,
        RoutineDesignAst? original,
        RoutineDesignAst draft)
    {
        var kind = (draft.Kind ?? "function").Trim().ToLowerInvariant();
        var stmts = new List<string>();

        if (engine == DataStudioEngines.Postgres)
        {
            var isProc = kind == "procedure";
            var kw = isProc ? "PROCEDURE" : "FUNCTION";
            var schema = draft.Schema ?? "public";
            var qDraft = SchemaConnectionHelper.QuoteQualifiedObject(engine, draft.Database, schema, draft.Name);

            var paramSqlList = new List<string>();
            var idParamTypes = new List<string>();
            foreach (var p in draft.Parameters ?? [])
            {
                var mode = NormalizeParamMode(p.Mode, allowVariadic: true);
                var pType = SchemaConnectionHelper.SanitizeDataType(p.DataType);
                var pName = string.IsNullOrWhiteSpace(p.Name) ? string.Empty : DataStudioDriverHelpers.QuoteDoubleQuote(p.Name) + " ";
                var defClause = string.IsNullOrWhiteSpace(p.DefaultValue)
                    ? string.Empty
                    : $" DEFAULT {SchemaConnectionHelper.ValidateInlineExpression(p.DefaultValue, "参数默认值")}";
                var modePrefix = mode == "IN" ? string.Empty : mode + " ";
                paramSqlList.Add($"{modePrefix}{pName}{pType}{defClause}".Trim());
                if (mode != "OUT")
                {
                    idParamTypes.Add(mode == "VARIADIC" ? $"VARIADIC {pType}" : pType);
                }
            }

            var newIdSig = string.Join(", ", idParamTypes);
            var oldName = original?.Name ?? draft.OriginalName;
            var oldSig = original?.OriginalSignature ?? draft.OriginalSignature;
            if (!isNew && !string.IsNullOrWhiteSpace(oldName) &&
                (!string.Equals(oldName, draft.Name, StringComparison.Ordinal) ||
                 (oldSig is not null && !string.Equals(oldSig.Trim(), newIdSig, StringComparison.OrdinalIgnoreCase)) ||
                 (!isProc && original is not null && !string.Equals(original.ReturnType?.Trim(), draft.ReturnType?.Trim(), StringComparison.OrdinalIgnoreCase))))
            {
                var qOld = SchemaConnectionHelper.QuoteQualifiedObject(engine, draft.Database, schema, oldName);
                var sigPart = oldSig is not null ? $"({oldSig})" : string.Empty;
                stmts.Add($"DROP {kw} IF EXISTS {qOld}{sigPart}");
            }

            var lang = string.IsNullOrWhiteSpace(draft.Language)
                ? "plpgsql"
                : SchemaConnectionHelper.SanitizeDataType(draft.Language);
            var body = draft.EffectiveBody;
            if (body.Contains('\0', StringComparison.Ordinal))
            {
                throw new DataStudioException(400, "db_routine_body_invalid", "函数或过程主体不能包含空字节");
            }

            var dollarTag = ChooseSafeDollarTag(body);
            var sb = new StringBuilder();
            sb.Append("CREATE OR REPLACE ").Append(kw).Append(' ').Append(qDraft)
                .Append('(').Append(string.Join(", ", paramSqlList)).Append(')');

            if (!isProc)
            {
                var rawRet = string.IsNullOrWhiteSpace(draft.ReturnType)
                    ? "void"
                    : SchemaConnectionHelper.ValidateInlineExpression(draft.ReturnType, "函数返回类型");
                var ret = draft.ReturnsSet && !rawRet.StartsWith("SETOF ", StringComparison.OrdinalIgnoreCase) && !rawRet.StartsWith("TABLE", StringComparison.OrdinalIgnoreCase)
                    ? $"SETOF {rawRet}"
                    : rawRet;
                sb.Append("\nRETURNS ").Append(ret);
            }

            sb.Append("\nLANGUAGE ").Append(lang);

            if (!isProc)
            {
                var vol = draft.Volatility?.Trim().ToUpperInvariant() switch
                {
                    "IMMUTABLE" => "IMMUTABLE",
                    "STABLE" => "STABLE",
                    _ => "VOLATILE",
                };
                sb.Append('\n').Append(vol);
                if (draft.EffectiveStrict)
                {
                    sb.Append("\nSTRICT");
                }
            }

            if (draft.EffectiveSecurityDefiner)
            {
                sb.Append("\nSECURITY DEFINER");
            }

            sb.Append("\nAS ").Append(dollarTag).AppendLine()
                .AppendLine(body.Trim())
                .Append(dollarTag);
            stmts.Add(sb.ToString());

            if (!string.IsNullOrWhiteSpace(draft.Comment))
            {
                stmts.Add($"COMMENT ON {kw} {qDraft}({newIdSig}) IS {SchemaConnectionHelper.QuoteLiteral(engine, draft.Comment)}");
            }

            return stmts.ToArray();
        }

        // MySQL 函数, 存储过程或定时事件编译
        var db = draft.Database ?? draft.Schema;
        var qMyName = SchemaConnectionHelper.QuoteQualifiedObject(engine, db, db, draft.Name);
        var oldMyName = original?.Name ?? draft.OriginalName;

        if (kind == "event")
        {
            if (!isNew && !string.IsNullOrWhiteSpace(oldMyName))
            {
                stmts.Add($"DROP EVENT IF EXISTS {SchemaConnectionHelper.QuoteQualifiedObject(engine, db, db, oldMyName)}");
            }

            stmts.Add($"DROP EVENT IF EXISTS {qMyName}");
            var scheduleClause = BuildMySqlEventScheduleClause(draft);
            var preserve = draft.OnCompletionPreserve ?? draft.EventPreserveOnCompletion;
            var preserveClause = preserve ? "ON COMPLETION PRESERVE" : "ON COMPLETION NOT PRESERVE";
            var statusClause = draft.EventEnabled.HasValue
                ? (draft.EventEnabled.Value ? "ENABLE" : "DISABLE")
                : draft.EventStatus?.Trim().ToUpperInvariant() switch
                {
                    "DISABLE" => "DISABLE",
                    "DISABLE ON SLAVE" => "DISABLE ON SLAVE",
                    _ => "ENABLE",
                };
            var commentClause = string.IsNullOrWhiteSpace(draft.Comment)
                ? string.Empty
                : $"\nCOMMENT {SchemaConnectionHelper.QuoteLiteral(engine, draft.Comment)}";
            var rawEvBody = draft.EffectiveBody;
            var evBody = (string.IsNullOrWhiteSpace(rawEvBody) ? "SELECT 1" : rawEvBody).Trim().TrimEnd(';');
            if (evBody.Contains('\0', StringComparison.Ordinal))
            {
                throw new DataStudioException(400, "db_routine_body_invalid", "事件执行体不能包含空字节");
            }

            stmts.Add($"CREATE EVENT {qMyName}\nON SCHEDULE {scheduleClause}\n{preserveClause}\n{statusClause}{commentClause}\nDO\n{evBody}");
            return stmts.ToArray();
        }

        var isMyProc = kind == "procedure";
        var myKw = isMyProc ? "PROCEDURE" : "FUNCTION";
        if (!isNew && !string.IsNullOrWhiteSpace(oldMyName))
        {
            stmts.Add($"DROP {myKw} IF EXISTS {SchemaConnectionHelper.QuoteQualifiedObject(engine, db, db, oldMyName)}");
        }

        stmts.Add($"DROP {myKw} IF EXISTS {qMyName}");

        var myParams = new List<string>();
        foreach (var p in draft.Parameters ?? [])
        {
            DataStudioDriverHelpers.ValidateIdentifier(p.Name);
            var pType = SchemaConnectionHelper.SanitizeDataType(p.DataType);
            if (isMyProc)
            {
                var mode = NormalizeParamMode(p.Mode, allowVariadic: false);
                myParams.Add($"{mode} {DataStudioDriverHelpers.QuoteBacktick(p.Name)} {pType}");
            }
            else
            {
                myParams.Add($"{DataStudioDriverHelpers.QuoteBacktick(p.Name)} {pType}");
            }
        }

        var secSql = !draft.EffectiveSecurityDefiner && string.Equals(draft.Security, "INVOKER", StringComparison.OrdinalIgnoreCase)
            ? "SQL SECURITY INVOKER\n"
            : draft.SecurityDefiner == false
                ? "SQL SECURITY INVOKER\n"
                : "SQL SECURITY DEFINER\n";
        var detSql = draft.Deterministic ? "DETERMINISTIC\n" : "NOT DETERMINISTIC\n";
        var accessSql = draft.SqlDataAccess?.Trim().ToUpperInvariant() switch
        {
            "NO SQL" => "NO SQL\n",
            "READS SQL DATA" => "READS SQL DATA\n",
            "MODIFIES SQL DATA" => "MODIFIES SQL DATA\n",
            _ => "CONTAINS SQL\n",
        };
        var myComment = string.IsNullOrWhiteSpace(draft.Comment)
            ? string.Empty
            : $"COMMENT {SchemaConnectionHelper.QuoteLiteral(engine, draft.Comment)}\n";
        var rawMyBody = draft.EffectiveBody;
        var myBody = (string.IsNullOrWhiteSpace(rawMyBody) ? "BEGIN\nEND" : rawMyBody).Trim().TrimEnd(';');
        if (myBody.Contains('\0', StringComparison.Ordinal))
        {
            throw new DataStudioException(400, "db_routine_body_invalid", "例程主体不能包含空字节");
        }

        var mySb = new StringBuilder();
        mySb.Append("CREATE ").Append(myKw).Append(' ').Append(qMyName)
            .Append('(').Append(string.Join(", ", myParams)).AppendLine(")");
        if (!isMyProc)
        {
            var retType = SchemaConnectionHelper.SanitizeDataType(string.IsNullOrWhiteSpace(draft.ReturnType) ? "INT" : draft.ReturnType);
            mySb.Append("RETURNS ").AppendLine(retType);
        }

        mySb.Append(secSql).Append(detSql).Append(accessSql).Append(myComment).Append(myBody);
        stmts.Add(mySb.ToString());
        return stmts.ToArray();
    }

    /// <summary>
    /// 参数化拼装并执行 SELECT schema.fn(@p0, ...) 或 CALL proc(@p0, ...), 捕获结果集, OUT 参数与服务端通知日志
    /// </summary>
    /// <param name="owner">当前桌面账号标识</param>
    /// <param name="request">例程运行请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>结果集, OUT 返回值与通知列表</returns>
    public async Task<RoutineExecuteResponse> ExecuteRoutineAsync(
        long owner,
        RoutineExecuteRequest request,
        CancellationToken ct)
    {
        DataStudioDriverHelpers.ValidateIdentifier(request.Name);
        var settings = await SchemaConnectionHelper.ResolveRelationalAsync(
            studio,
            owner,
            request.ConnectionId,
            request.SqliteFilePath,
            request.Database,
            ct);

        if (settings.Engine == DataStudioEngines.Sqlite)
        {
            throw new DataStudioException(400, "db_feature_unsupported", "SQLite 不支持存储过程或自定义例程执行器");
        }

        var isProcedure = string.Equals(request.Kind, "procedure", StringComparison.OrdinalIgnoreCase);
        var (effectiveDb, effectiveSchema) = SchemaConnectionHelper.ResolveNamespace(settings, request.Database, request.Schema);
        var execSettings = settings with { Database = effectiveDb };

        // 存储过程或显式确认写入的函数走完整写门控与审计; 未确认的函数默认放入只读事务试运行以阻断未确认写副作用
        if (isProcedure || request.ConfirmWrite)
        {
            await SchemaConnectionHelper.EnsureWriteAuthorizedAsync(
                sdk,
                owner,
                request.ConnectionId,
                execSettings,
                request.ConfirmWrite,
                previewOnly: false,
                action: $"designer.routine.execute.{(isProcedure ? "procedure" : "function")}",
                detail: $"routine={effectiveSchema}.{request.Name.Trim()}",
                ct: ct);
        }

        var callArgs = request.EffectiveArguments;
        var (timeoutSec, timeoutCts) = DataStudioDriverHelpers.CreateTimeoutScope(request.TimeoutSeconds, ct);
        using (timeoutCts)
        {
            if (settings.Engine == DataStudioEngines.Postgres)
            {
                return await ExecutePostgresRoutineAsync(
                    execSettings,
                    effectiveSchema,
                    request.Name.Trim(),
                    isProcedure,
                    callArgs,
                    enforceReadOnlyTx: settings.ReadOnly || !request.ConfirmWrite,
                    allowPrompt428OnWriteAttempt: !settings.ReadOnly && !request.ConfirmWrite,
                    timeoutSec,
                    timeoutCts.Token);
            }

            return await ExecuteMySqlRoutineAsync(
                execSettings,
                effectiveDb!,
                request.Name.Trim(),
                isProcedure,
                callArgs,
                enforceReadOnlyTx: settings.ReadOnly || !request.ConfirmWrite,
                allowPrompt428OnWriteAttempt: !settings.ReadOnly && !request.ConfirmWrite,
                timeoutSec,
                timeoutCts.Token);
        }
    }

    /// <summary>
    /// 列举 PostgreSQL 全部角色或 MySQL 全部用户账号摘要
    /// </summary>
    /// <param name="owner">当前桌面账号标识</param>
    /// <param name="request">用户列表查询请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>用户或角色摘要列表</returns>
    public async Task<DbUsersListResponse> ListUsersAsync(
        long owner,
        DbUsersListRequest request,
        CancellationToken ct)
    {
        var settings = await SchemaConnectionHelper.ResolveRelationalAsync(
            studio,
            owner,
            request.ConnectionId,
            request.SqliteFilePath,
            null,
            ct);

        if (settings.Engine == DataStudioEngines.Sqlite)
        {
            return new DbUsersListResponse(DataStudioEngines.Sqlite, []);
        }

        if (settings.Engine == DataStudioEngines.Postgres)
        {
            var users = new List<DbUserSummary>();
            await using (var source = SchemaConnectionHelper.CreatePostgresSource(settings))
            {
                await using (var conn = source.CreateConnection())
                {
                    await conn.OpenAsync(ct);
                    await using (var cmd = conn.CreateCommand())
                    {
                        cmd.CommandText = """
                                          SELECT r.rolname,
                                                 r.rolcanlogin,
                                                 r.rolsuper,
                                                 r.rolconnlimit,
                                                 r.rolvaliduntil::text,
                                                 ARRAY(
                                                     SELECT pr.rolname
                                                     FROM pg_catalog.pg_auth_members m
                                                     JOIN pg_catalog.pg_roles pr ON pr.oid = m.roleid
                                                     WHERE m.member = r.oid
                                                     ORDER BY pr.rolname
                                                 ) AS member_of,
                                                 pg_catalog.shobj_description(r.oid, 'pg_authid') AS role_comment
                                          FROM pg_catalog.pg_roles r
                                          WHERE r.rolname NOT LIKE 'pg_%'
                                          ORDER BY r.rolcanlogin DESC, r.rolname;
                                          """;
                        await using (var reader = await cmd.ExecuteReaderAsync(ct))
                        {
                            while (await reader.ReadAsync(ct))
                            {
                                var rName = reader.GetString(0);
                                var canLogin = reader.GetBoolean(1);
                                users.Add(new DbUserSummary(
                                    Name: rName,
                                    Username: rName,
                                    Host: null,
                                    IsRole: !canLogin,
                                    CanLogin: canLogin,
                                    IsSuperuser: reader.GetBoolean(2),
                                    AccountLocked: !canLogin,
                                    ConnectionLimit: reader.GetInt32(3),
                                    ValidUntil: reader.IsDBNull(4) ? null : reader.GetString(4),
                                    MemberOf: reader.IsDBNull(5) ? [] : reader.GetFieldValue<string[]>(5),
                                    Comment: reader.IsDBNull(6) ? null : reader.GetString(6)));
                            }
                        }
                    }
                }
            }

            return new DbUsersListResponse(DataStudioEngines.Postgres, users.ToArray());
        }

        var myUsers = new List<DbUserSummary>();
        await using (var myConn = SchemaConnectionHelper.CreateMySqlConnection(settings with { Database = string.Empty }))
        {
            await myConn.OpenAsync(ct);
            await using (var cmd = myConn.CreateCommand())
            {
                cmd.CommandText = """
                                  SELECT User,
                                         Host,
                                         Super_priv,
                                         account_locked,
                                         max_user_connections
                                  FROM mysql.user
                                  WHERE User <> ''
                                  ORDER BY User, Host;
                                  """;
                await using (var reader = await cmd.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        var uName = reader.GetString(0);
                        var locked = !reader.IsDBNull(3) && string.Equals(reader.GetString(3), "Y", StringComparison.OrdinalIgnoreCase);
                        myUsers.Add(new DbUserSummary(
                            Name: uName,
                            Username: uName,
                            Host: reader.GetString(1),
                            IsRole: false,
                            CanLogin: !locked,
                            IsSuperuser: !reader.IsDBNull(2) && string.Equals(reader.GetString(2), "Y", StringComparison.OrdinalIgnoreCase),
                            AccountLocked: locked,
                            ConnectionLimit: reader.IsDBNull(4) ? null : Convert.ToInt32(reader.GetValue(4), CultureInfo.InvariantCulture),
                            ValidUntil: null,
                            MemberOf: []));
                    }
                }
            }
        }

        return new DbUsersListResponse(DataStudioEngines.MySql, myUsers.ToArray());
    }

    /// <summary>
    /// 内省单个 PostgreSQL 角色或 MySQL user@host 账号的属性开关与多级权限授予矩阵
    /// </summary>
    /// <param name="owner">当前桌面账号标识</param>
    /// <param name="request">用户内省请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>不含任何密码明文的用户设计 AST</returns>
    public async Task<DbUserDesignAst> InspectUserAsync(
        long owner,
        DbUserInspectRequest request,
        CancellationToken ct)
    {
        var targetUser = request.EffectiveName;
        DataStudioDriverHelpers.ValidateIdentifier(targetUser);
        var settings = await SchemaConnectionHelper.ResolveRelationalAsync(
            studio,
            owner,
            request.ConnectionId,
            request.SqliteFilePath,
            request.Database,
            ct);

        if (settings.Engine == DataStudioEngines.Sqlite)
        {
            throw new DataStudioException(400, "db_feature_unsupported", "SQLite 为嵌入式文件数据库, 不支持数据库账号权限系统");
        }

        if (settings.Engine == DataStudioEngines.Postgres)
        {
            return await InspectPostgresRoleAsync(settings, targetUser, request.Database, ct);
        }

        return await InspectMySqlUserAsync(settings, targetUser, string.IsNullOrWhiteSpace(request.Host) ? "%" : request.Host.Trim(), ct);
    }

    /// <summary>
    /// 预览或保存数据库用户/角色属性, 角色组成员及库/模式/对象多级权限 GRANT/REVOKE 变更
    /// </summary>
    /// <param name="owner">当前桌面账号标识</param>
    /// <param name="request">用户保存请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>编译生成的 SQL 与执行状态</returns>
    public async Task<DdlSaveResult> SaveUserAsync(
        long owner,
        DbUserSaveRequest request,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request.Draft);
        var draftUser = request.Draft.EffectiveName;
        DataStudioDriverHelpers.ValidateIdentifier(draftUser);

        var settings = await SchemaConnectionHelper.ResolveRelationalAsync(
            studio,
            owner,
            request.ConnectionId,
            request.SqliteFilePath,
            request.Database,
            ct);

        if (settings.Engine == DataStudioEngines.Sqlite)
        {
            throw new DataStudioException(400, "db_feature_unsupported", "SQLite 不支持数据库用户与权限管理");
        }

        var isNew = request.EffectiveIsNew;
        var statements = settings.Engine == DataStudioEngines.Postgres
            ? CompilePostgresUserSaveStatements(isNew, request.Original, request.Draft)
            : CompileMySqlUserSaveStatements(isNew, request.Original, request.Draft);
        var sqlText = SchemaConnectionHelper.JoinSqlStatements(statements);

        if (request.PreviewOnly)
        {
            return new DdlSaveResult(false, statements, statements, sqlText, "已生成用户与权限变更 SQL 预览");
        }

        if (statements.Length == 0)
        {
            return new DdlSaveResult(false, [], [], string.Empty, "用户属性与权限矩阵未发生变更");
        }

        // 审计日志仅记录目标账号名, 绝不记录任何密码内容
        await SchemaConnectionHelper.EnsureWriteAuthorizedAsync(
            sdk,
            owner,
            request.ConnectionId,
            settings,
            request.ConfirmWrite,
            previewOnly: false,
            action: isNew ? "users.create" : "users.alter",
            detail: $"targetUser={draftUser}",
            ct: ct);

        await SchemaConnectionHelper.ExecuteStatementsAsync(
            settings,
            statements,
            useTransaction: settings.Engine == DataStudioEngines.Postgres,
            ct: ct);
        return new DdlSaveResult(true, statements, statements, sqlText, $"已保存数据库账号 {draftUser} 的配置与权限");
    }

    /// <summary>
    /// 预览或删除指定的 PostgreSQL 角色或 MySQL user@host 账号
    /// </summary>
    /// <param name="owner">当前桌面账号标识</param>
    /// <param name="request">删除用户请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>删除语句与执行状态</returns>
    public async Task<DdlSaveResult> DropUserAsync(
        long owner,
        DbUserDropRequest request,
        CancellationToken ct)
    {
        var targetUser = request.EffectiveName;
        DataStudioDriverHelpers.ValidateIdentifier(targetUser);
        var settings = await SchemaConnectionHelper.ResolveRelationalAsync(
            studio,
            owner,
            request.ConnectionId,
            request.SqliteFilePath,
            null,
            ct);

        if (settings.Engine == DataStudioEngines.Sqlite)
        {
            throw new DataStudioException(400, "db_feature_unsupported", "SQLite 不支持数据库用户管理");
        }

        string[] statements;
        if (settings.Engine == DataStudioEngines.Postgres)
        {
            statements = [$"DROP ROLE IF EXISTS {DataStudioDriverHelpers.QuoteDoubleQuote(targetUser)}"];
        }
        else
        {
            var host = string.IsNullOrWhiteSpace(request.Host) ? "%" : request.Host.Trim();
            statements = [$"DROP USER IF EXISTS {FormatMySqlAccountPrincipal(targetUser, host)}"];
        }

        var sqlText = SchemaConnectionHelper.JoinSqlStatements(statements);
        if (request.PreviewOnly)
        {
            return new DdlSaveResult(false, statements, statements, sqlText, "已生成删除数据库账号 SQL 预览");
        }

        await SchemaConnectionHelper.EnsureWriteAuthorizedAsync(
            sdk,
            owner,
            request.ConnectionId,
            settings,
            request.ConfirmWrite,
            previewOnly: false,
            action: "users.drop",
            detail: $"targetUser={targetUser}",
            ct: ct);

        await SchemaConnectionHelper.ExecuteStatementsAsync(settings, statements, useTransaction: false, ct);
        return new DdlSaveResult(true, statements, statements, sqlText, $"已删除数据库账号 {targetUser}");
    }

    /// <summary>
    /// 读取 PostgreSQL pg_stat_activity 或 MySQL SHOW FULL PROCESSLIST 实时活跃会话与锁等待状态
    /// </summary>
    /// <param name="owner">当前桌面账号标识</param>
    /// <param name="request">会话监控请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>会话监控快照</returns>
    public async Task<ServerSessionsResponse> ListSessionsAsync(
        long owner,
        ServerSessionsRequest request,
        CancellationToken ct)
    {
        var settings = await SchemaConnectionHelper.ResolveRelationalAsync(
            studio,
            owner,
            request.ConnectionId,
            request.SqliteFilePath,
            null,
            ct);

        if (settings.Engine == DataStudioEngines.Sqlite)
        {
            return new ServerSessionsResponse(DataStudioEngines.Sqlite, []);
        }

        var filterDb = string.IsNullOrWhiteSpace(request.Database) ? null : request.Database.Trim();

        if (settings.Engine == DataStudioEngines.Postgres)
        {
            var sessions = new List<ServerSessionItem>();
            await using (var source = SchemaConnectionHelper.CreatePostgresSource(settings))
            {
                await using (var conn = source.CreateConnection())
                {
                    await conn.OpenAsync(ct);
                    await using (var cmd = conn.CreateCommand())
                    {
                        cmd.CommandText = """
                                          SELECT a.pid::bigint,
                                                 a.usename,
                                                 a.datname,
                                                 COALESCE(a.client_addr::text, 'local') AS client_ip,
                                                 a.application_name,
                                                 COALESCE(a.state, 'unknown') AS sess_state,
                                                 a.wait_event_type,
                                                 a.wait_event,
                                                 (pg_catalog.pg_blocking_pids(a.pid))[1]::bigint AS blocking_pid,
                                                 CASE WHEN a.query_start IS NOT NULL
                                                      THEN GREATEST(0, EXTRACT(EPOCH FROM (clock_timestamp() - a.query_start))::bigint)
                                                      ELSE NULL
                                                 END AS duration_sec,
                                                 a.query,
                                                 a.query_start::text,
                                                 (a.pid = pg_catalog.pg_backend_pid()) AS is_self
                                          FROM pg_catalog.pg_stat_activity a
                                          WHERE a.backend_type = 'client backend'
                                            AND (@db IS NULL OR a.datname = @db)
                                            AND (NOT @activeOnly OR a.state = 'active')
                                          ORDER BY (a.state = 'active') DESC, duration_sec DESC NULLS LAST, a.pid;
                                          """;
                        DataStudioDriverHelpers.AddParameter(cmd, "@db", filterDb);
                        DataStudioDriverHelpers.AddParameter(cmd, "@activeOnly", request.ActiveOnly);
                        await using (var reader = await cmd.ExecuteReaderAsync(ct))
                        {
                            while (await reader.ReadAsync(ct))
                            {
                                var clientIp = reader.IsDBNull(3) ? null : reader.GetString(3);
                                var sessState = reader.GetString(5);
                                sessions.Add(new ServerSessionItem(
                                    Pid: reader.GetInt64(0),
                                    User: reader.IsDBNull(1) ? null : reader.GetString(1),
                                    Database: reader.IsDBNull(2) ? null : reader.GetString(2),
                                    ClientAddress: clientIp,
                                    Host: clientIp,
                                    ApplicationName: reader.IsDBNull(4) ? null : reader.GetString(4),
                                    State: sessState,
                                    Command: sessState,
                                    WaitEventType: reader.IsDBNull(6) ? null : reader.GetString(6),
                                    WaitEvent: reader.IsDBNull(7) ? null : reader.GetString(7),
                                    BlockingPid: reader.IsDBNull(8) ? null : reader.GetInt64(8),
                                    DurationSeconds: reader.IsDBNull(9) ? null : reader.GetInt64(9),
                                    Query: reader.IsDBNull(10) ? null : reader.GetString(10),
                                    QueryStart: reader.IsDBNull(11) ? null : reader.GetString(11),
                                    IsCurrentSession: reader.GetBoolean(12)));
                            }
                        }
                    }
                }
            }

            return new ServerSessionsResponse(DataStudioEngines.Postgres, sessions.ToArray());
        }

        // MySQL 进程监控列表
        var mySessions = new List<ServerSessionItem>();
        await using (var myConn = SchemaConnectionHelper.CreateMySqlConnection(settings with { Database = string.Empty }))
        {
            await myConn.OpenAsync(ct);
            await using (var cmd = myConn.CreateCommand())
            {
                cmd.CommandText = """
                                  SELECT p.ID,
                                         p.USER,
                                         p.DB,
                                         p.HOST,
                                         p.COMMAND,
                                         p.STATE,
                                         p.TIME,
                                         p.INFO,
                                         (p.ID = CONNECTION_ID()) AS is_self
                                  FROM information_schema.PROCESSLIST p
                                  WHERE (@db IS NULL OR p.DB = @db)
                                    AND (NOT @activeOnly OR p.COMMAND <> 'Sleep')
                                  ORDER BY (p.COMMAND <> 'Sleep') DESC, p.TIME DESC, p.ID;
                                  """;
                DataStudioDriverHelpers.AddParameter(cmd, "@db", filterDb);
                DataStudioDriverHelpers.AddParameter(cmd, "@activeOnly", request.ActiveOnly);
                await using (var reader = await cmd.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        var command = reader.IsDBNull(4) ? "Sleep" : reader.GetString(4);
                        var stateText = reader.IsDBNull(5) || string.IsNullOrWhiteSpace(reader.GetString(5))
                            ? command
                            : $"{command} ({reader.GetString(5)})";
                        var clientHost = reader.IsDBNull(3) ? null : reader.GetString(3);
                        mySessions.Add(new ServerSessionItem(
                            Pid: Convert.ToInt64(reader.GetValue(0), CultureInfo.InvariantCulture),
                            User: reader.IsDBNull(1) ? null : reader.GetString(1),
                            Database: reader.IsDBNull(2) ? null : reader.GetString(2),
                            ClientAddress: clientHost,
                            Host: clientHost,
                            ApplicationName: null,
                            State: stateText,
                            Command: command,
                            WaitEventType: null,
                            WaitEvent: reader.IsDBNull(5) ? null : reader.GetString(5),
                            BlockingPid: null,
                            DurationSeconds: reader.IsDBNull(6) ? null : Convert.ToInt64(reader.GetValue(6), CultureInfo.InvariantCulture),
                            Query: reader.IsDBNull(7) ? null : reader.GetString(7),
                            QueryStart: null,
                            IsCurrentSession: Convert.ToInt32(reader.GetValue(8), CultureInfo.InvariantCulture) != 0));
                    }
                }
            }
        }

        return new ServerSessionsResponse(DataStudioEngines.MySql, mySessions.ToArray());
    }

    /// <summary>
    /// 取消或终止指定的 PostgreSQL 后端进程 (pg_cancel_backend / pg_terminate_backend) 或 MySQL 线程 (KILL QUERY / KILL)
    /// </summary>
    /// <param name="owner">当前桌面账号标识</param>
    /// <param name="request">会话终止请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>会话信号发送结果</returns>
    public async Task<ServerSessionKillResponse> KillSessionAsync(
        long owner,
        ServerSessionKillRequest request,
        CancellationToken ct)
    {
        if (request.Pid <= 0)
        {
            throw new DataStudioException(400, "db_pid_invalid", "目标会话 PID 必须为正整数");
        }

        var settings = await SchemaConnectionHelper.ResolveRelationalAsync(
            studio,
            owner,
            request.ConnectionId,
            request.SqliteFilePath,
            null,
            ct);

        if (settings.Engine == DataStudioEngines.Sqlite)
        {
            throw new DataStudioException(400, "db_feature_unsupported", "SQLite 不支持远程会话终止操作");
        }

        var cancelQueryOnly = request.CancelOnly == true || request.Mode?.Trim().ToLowerInvariant() is "cancel" or "query";
        var normMode = cancelQueryOnly ? "cancel" : "terminate";

        await SchemaConnectionHelper.EnsureWriteAuthorizedAsync(
            sdk,
            owner,
            request.ConnectionId,
            settings,
            request.ConfirmWrite,
            previewOnly: false,
            action: $"monitor.session.{normMode}",
            detail: $"pid={request.Pid}",
            ct: ct);

        if (settings.Engine == DataStudioEngines.Postgres)
        {
            await using (var source = SchemaConnectionHelper.CreatePostgresSource(settings))
            {
                await using (var conn = source.CreateConnection())
                {
                    await conn.OpenAsync(ct);
                    await using (var cmd = conn.CreateCommand())
                    {
                        cmd.CommandText = cancelQueryOnly
                            ? "SELECT pg_catalog.pg_cancel_backend(@pid);"
                            : "SELECT pg_catalog.pg_terminate_backend(@pid);";
                        DataStudioDriverHelpers.AddParameter(cmd, "@pid", (int)request.Pid);
                        var ok = Convert.ToBoolean(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
                        return new ServerSessionKillResponse(
                            Killed: ok,
                            Pid: request.Pid,
                            Mode: normMode,
                            Message: ok ? $"已向 PostgreSQL 会话 {request.Pid} 发送 {normMode} 信号" : $"会话 {request.Pid} 已结束或权限不足");
                    }
                }
            }
        }

        await using (var myConn = SchemaConnectionHelper.CreateMySqlConnection(settings with { Database = string.Empty }))
        {
            await myConn.OpenAsync(ct);
            await using (var cmd = myConn.CreateCommand())
            {
                cmd.CommandText = cancelQueryOnly
                    ? $"KILL QUERY {request.Pid.ToString(CultureInfo.InvariantCulture)};"
                    : $"KILL {request.Pid.ToString(CultureInfo.InvariantCulture)};";
                try
                {
                    await cmd.ExecuteNonQueryAsync(ct);
                    return new ServerSessionKillResponse(true, request.Pid, normMode, $"已向 MySQL 会话 {request.Pid} 发送 {normMode} 指令");
                }
                catch (MySqlException ex)
                {
                    throw new DataStudioException(400, "db_query_failed", $"终止 MySQL 会话失败: {ex.Message}", ex);
                }
            }
        }
    }

    /// <summary>
    /// 在 PostgreSQL 连接上参数化执行函数或存储过程并捕获 Notice 日志与返回结果集
    /// </summary>
    /// <param name="settings">目标库连接参数</param>
    /// <param name="schema">模式名称</param>
    /// <param name="name">例程名称</param>
    /// <param name="isProcedure">是否为存储过程</param>
    /// <param name="arguments">调用实参列表</param>
    /// <param name="enforceReadOnlyTx">是否强制置于只读回滚事务</param>
    /// <param name="allowPrompt428OnWriteAttempt">遇到写操作拦截时是否转换为 428 要求确认</param>
    /// <param name="timeoutSec">超时秒数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>例程运行响应</returns>
    private static async Task<RoutineExecuteResponse> ExecutePostgresRoutineAsync(
        DataStudioConnectionSettings settings,
        string schema,
        string name,
        bool isProcedure,
        RoutineCallArgument[] arguments,
        bool enforceReadOnlyTx,
        bool allowPrompt428OnWriteAttempt,
        int timeoutSec,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var notices = new List<string>();
        var outputs = new Dictionary<string, string?>(StringComparer.Ordinal);
        var qRoutine = SchemaConnectionHelper.QuoteQualifiedObject(DataStudioEngines.Postgres, settings.Database, schema, name);

        await using (var source = SchemaConnectionHelper.CreatePostgresSource(settings, timeoutSec))
        {
            await using (var conn = source.CreateConnection())
            {
                conn.Notice += (_, args) => notices.Add(args.Notice.MessageText);
                await conn.OpenAsync(ct);

                NpgsqlTransaction? roTx = null;
                try
                {
                    if (enforceReadOnlyTx)
                    {
                        roTx = await conn.BeginTransactionAsync(ct);
                        await using (var roCmd = conn.CreateCommand())
                        {
                            roCmd.Transaction = roTx;
                            roCmd.CommandText = "SET TRANSACTION READ ONLY;";
                            await roCmd.ExecuteNonQueryAsync(ct);
                        }
                    }

                    await using (var cmd = conn.CreateCommand())
                    {
                        cmd.Transaction = roTx;
                        cmd.CommandTimeout = timeoutSec;

                        var placeholders = new List<string>();
                        var paramIdx = 0;
                        foreach (var arg in arguments)
                        {
                            var mode = NormalizeParamMode(arg.Mode, allowVariadic: true);
                            if (!isProcedure && mode == "OUT")
                            {
                                continue;
                            }

                            if (isProcedure && mode == "OUT")
                            {
                                placeholders.Add("NULL");
                                continue;
                            }

                            var pName = $"@p{paramIdx++}";
                            var castSuffix = string.IsNullOrWhiteSpace(arg.DataType)
                                ? string.Empty
                                : "::" + SchemaConnectionHelper.SanitizeDataType(arg.DataType);
                            placeholders.Add($"{pName}{castSuffix}");
                            DataStudioDriverHelpers.AddParameter(
                                cmd,
                                pName,
                                arg.IsNull ? null : CoerceRoutineArgumentValue(arg.Value));
                        }

                        var sqlTemplate = isProcedure
                            ? $"CALL {qRoutine}({string.Join(", ", placeholders)})"
                            : $"SELECT * FROM {qRoutine}({string.Join(", ", placeholders)})";
                        cmd.CommandText = sqlTemplate;

                        await using (var reader = await cmd.ExecuteReaderAsync(ct))
                        {
                            var (sets, _) = await DataStudioDriverHelpers.ReadResultSetsAsync(
                                reader,
                                $"{name} 返回结果",
                                DataStudioLimits.DefaultMaxRows,
                                ct);

                            // 提取首行结果列作为 OUT/INOUT 参数键值回显
                            var outArgNames = arguments
                                .Where(static a => NormalizeParamMode(a.Mode, false) is "OUT" or "INOUT")
                                .Select(static a => a.Name)
                                .ToHashSet(StringComparer.OrdinalIgnoreCase);

                            var firstSet = sets.FirstOrDefault();
                            if (firstSet is { Rows.Length: > 0 } && (isProcedure || outArgNames.Count > 0))
                            {
                                for (var colIdx = 0; colIdx < firstSet.Columns.Length; colIdx++)
                                {
                                    var colName = firstSet.Columns[colIdx].Name;
                                    if (isProcedure || outArgNames.Contains(colName))
                                    {
                                        outputs[colName] = firstSet.Rows[0][colIdx]?.ToString();
                                    }
                                }
                            }

                            sw.Stop();
                            var pgNotices = notices.ToArray();
                            return new RoutineExecuteResponse(
                                ExecutedSql: sqlTemplate,
                                DurationMs: Math.Max(1, sw.ElapsedMilliseconds),
                                ResultSets: sets.ToArray(),
                                OutputParameters: outputs,
                                OutParameters: outputs,
                                Notices: pgNotices,
                                Messages: pgNotices);
                        }
                    }
                }
                catch (PostgresException ex) when (string.Equals(ex.SqlState, "25006", StringComparison.Ordinal))
                {
                    if (allowPrompt428OnWriteAttempt)
                    {
                        throw new DataStudioException(428, "db_write_confirmation_required", "该函数包含数据写入操作, 请确认后继续执行", ex);
                    }

                    throw new DataStudioException(403, "db_connection_readonly", $"只读连接禁止运行含写入副作用的函数: {ex.MessageText}", ex);
                }
                catch (PostgresException ex)
                {
                    throw new DataStudioException(400, "db_query_failed", ex.MessageText, ex);
                }
                finally
                {
                    if (roTx is not null)
                    {
                        await roTx.RollbackAsync(CancellationToken.None);
                        await roTx.DisposeAsync();
                    }
                }
            }
        }
    }

    /// <summary>
    /// 在 MySQL 连接上参数化执行函数或存储过程并读取会话变量捕获 OUT/INOUT 参数及 InfoMessage 日志
    /// </summary>
    /// <param name="settings">目标库连接参数</param>
    /// <param name="database">数据库名称</param>
    /// <param name="name">例程名称</param>
    /// <param name="isProcedure">是否为存储过程</param>
    /// <param name="arguments">实参数组</param>
    /// <param name="enforceReadOnlyTx">是否开启只读事务保护</param>
    /// <param name="allowPrompt428OnWriteAttempt">遇到写操作拦截时是否抛出 428 要求确认</param>
    /// <param name="timeoutSec">超时秒数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>例程运行响应</returns>
    private static async Task<RoutineExecuteResponse> ExecuteMySqlRoutineAsync(
        DataStudioConnectionSettings settings,
        string database,
        string name,
        bool isProcedure,
        RoutineCallArgument[] arguments,
        bool enforceReadOnlyTx,
        bool allowPrompt428OnWriteAttempt,
        int timeoutSec,
        CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var notices = new List<string>();
        var outputs = new Dictionary<string, string?>(StringComparer.Ordinal);
        var qRoutine = $"{DataStudioDriverHelpers.QuoteBacktick(database)}.{DataStudioDriverHelpers.QuoteBacktick(name)}";

        await using (var conn = SchemaConnectionHelper.CreateMySqlConnection(settings, timeoutSec))
        {
            conn.InfoMessage += (_, args) =>
            {
                foreach (var err in args.Errors)
                {
                    notices.Add(err.Message);
                }
            };
            await conn.OpenAsync(ct);

            try
            {
                if (enforceReadOnlyTx)
                {
                    await using (var roCmd = conn.CreateCommand())
                    {
                        roCmd.CommandText = "START TRANSACTION READ ONLY;";
                        await roCmd.ExecuteNonQueryAsync(ct);
                    }
                }

                var outVars = new List<(string ArgName, string VarName)>();
                var callTokens = new List<string>();

                await using (var callCmd = conn.CreateCommand())
                {
                    callCmd.CommandTimeout = timeoutSec;
                    for (var i = 0; i < arguments.Length; i++)
                    {
                        var arg = arguments[i];
                        var mode = NormalizeParamMode(arg.Mode, allowVariadic: false);
                        if (isProcedure && mode is "OUT" or "INOUT")
                        {
                            var varName = $"@_mistyberry_out_{i}";
                            outVars.Add((string.IsNullOrWhiteSpace(arg.Name) ? $"out_{i + 1}" : arg.Name, varName));
                            callTokens.Add(varName);

                            if (mode == "INOUT")
                            {
                                await using (var setCmd = conn.CreateCommand())
                                {
                                    setCmd.CommandText = $"SET {varName} = @val;";
                                    DataStudioDriverHelpers.AddParameter(setCmd, "@val", arg.IsNull ? null : CoerceRoutineArgumentValue(arg.Value));
                                    await setCmd.ExecuteNonQueryAsync(ct);
                                }
                            }
                        }
                        else
                        {
                            var pName = $"@p{i}";
                            callTokens.Add(pName);
                            DataStudioDriverHelpers.AddParameter(callCmd, pName, arg.IsNull ? null : CoerceRoutineArgumentValue(arg.Value));
                        }
                    }

                    var sqlTemplate = isProcedure
                        ? $"CALL {qRoutine}({string.Join(", ", callTokens)})"
                        : $"SELECT {qRoutine}({string.Join(", ", callTokens)}) AS result";
                    callCmd.CommandText = sqlTemplate;

                    List<DataStudioResultSet> sets;
                    await using (var reader = await callCmd.ExecuteReaderAsync(ct))
                    {
                        (sets, _) = await DataStudioDriverHelpers.ReadResultSetsAsync(
                            reader,
                            $"{name} 返回结果",
                            DataStudioLimits.DefaultMaxRows,
                            ct);
                    }

                    if (outVars.Count > 0)
                    {
                        var selectCols = string.Join(", ", outVars.Select(v => $"{v.VarName} AS {DataStudioDriverHelpers.QuoteBacktick(v.ArgName)}"));
                        await using (var outCmd = conn.CreateCommand())
                        {
                            outCmd.CommandText = $"SELECT {selectCols};";
                            await using (var outReader = await outCmd.ExecuteReaderAsync(ct))
                            {
                                if (await outReader.ReadAsync(ct))
                                {
                                    for (var idx = 0; idx < outVars.Count; idx++)
                                    {
                                        var formatted = DataStudioDriverHelpers.FormatCellValue(outReader.GetValue(idx));
                                        outputs[outVars[idx].ArgName] = formatted?.ToString();
                                    }
                                }
                            }
                        }
                    }

                    sw.Stop();
                    var myNotices = notices.ToArray();
                    return new RoutineExecuteResponse(
                        ExecutedSql: sqlTemplate,
                        DurationMs: Math.Max(1, sw.ElapsedMilliseconds),
                        ResultSets: sets.ToArray(),
                        OutputParameters: outputs,
                        OutParameters: outputs,
                        Notices: myNotices,
                        Messages: myNotices);
                }
            }
            catch (MySqlException ex) when (ex.Number == 1792)
            {
                if (allowPrompt428OnWriteAttempt)
                {
                    throw new DataStudioException(428, "db_write_confirmation_required", "该例程包含数据写入操作, 请确认后继续执行", ex);
                }

                throw new DataStudioException(403, "db_connection_readonly", $"只读连接禁止运行含写入操作的例程: {ex.Message}", ex);
            }
            catch (MySqlException ex)
            {
                throw new DataStudioException(400, "db_query_failed", ex.Message, ex);
            }
            finally
            {
                if (enforceReadOnlyTx)
                {
                    try
                    {
                        await using (var rbCmd = conn.CreateCommand())
                        {
                            rbCmd.CommandText = "ROLLBACK;";
                            await rbCmd.ExecuteNonQueryAsync(CancellationToken.None);
                        }
                    }
                    catch
                    {
                    }
                }
            }
        }
    }

    /// <summary>
    /// 内省 PostgreSQL 单个角色的属性开关, 所属角色组与库/模式/表权限授予项
    /// </summary>
    /// <param name="settings">PostgreSQL 连接参数</param>
    /// <param name="roleName">角色名称</param>
    /// <param name="database">可选目标库</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>PostgreSQL 角色设计 AST</returns>
    private static async Task<DbUserDesignAst> InspectPostgresRoleAsync(
        DataStudioConnectionSettings settings,
        string roleName,
        string? database,
        CancellationToken ct)
    {
        var effectiveDb = !string.IsNullOrWhiteSpace(database)
            ? database.Trim()
            : !string.IsNullOrWhiteSpace(settings.Database)
                ? settings.Database.Trim()
                : "postgres";

        await using (var source = SchemaConnectionHelper.CreatePostgresSource(settings with { Database = effectiveDb }))
        {
            await using (var conn = source.CreateConnection())
            {
                await conn.OpenAsync(ct);

                bool canLogin;
                bool isSuper;
                bool createDb;
                bool createRole;
                bool inherit;
                bool replication;
                bool bypassRls;
                int connLimit;
                string? validUntil;
                string[] memberOf;
                string? comment;

                await using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = """
                                      SELECT r.rolcanlogin,
                                             r.rolsuper,
                                             r.rolcreatedb,
                                             r.rolcreaterole,
                                             r.rolinherit,
                                             r.rolreplication,
                                             r.rolbypassrls,
                                             r.rolconnlimit,
                                             r.rolvaliduntil::text,
                                             ARRAY(
                                                 SELECT pr.rolname
                                                 FROM pg_catalog.pg_auth_members m
                                                 JOIN pg_catalog.pg_roles pr ON pr.oid = m.roleid
                                                 WHERE m.member = r.oid
                                                 ORDER BY pr.rolname
                                             ) AS member_of,
                                             pg_catalog.shobj_description(r.oid, 'pg_authid') AS role_comment
                                      FROM pg_catalog.pg_roles r
                                      WHERE r.rolname = @name;
                                      """;
                    DataStudioDriverHelpers.AddParameter(cmd, "@name", roleName);
                    await using (var reader = await cmd.ExecuteReaderAsync(ct))
                    {
                        if (!await reader.ReadAsync(ct))
                        {
                            throw new DataStudioException(404, "db_user_not_found", $"未找到 PostgreSQL 角色: {roleName}");
                        }

                        canLogin = reader.GetBoolean(0);
                        isSuper = reader.GetBoolean(1);
                        createDb = reader.GetBoolean(2);
                        createRole = reader.GetBoolean(3);
                        inherit = reader.GetBoolean(4);
                        replication = reader.GetBoolean(5);
                        bypassRls = reader.GetBoolean(6);
                        connLimit = reader.GetInt32(7);
                        validUntil = reader.IsDBNull(8) ? null : reader.GetString(8);
                        memberOf = reader.IsDBNull(9) ? [] : reader.GetFieldValue<string[]>(9);
                        comment = reader.IsDBNull(10) ? null : reader.GetString(10);
                    }
                }

                var grants = new List<DbPrivilegeGrantItem>();
                var tableGrantGroups = new Dictionary<string, (string Schema, string Table, bool GrantOpt, List<string> Privs)>(StringComparer.Ordinal);
                await using (var gCmd = conn.CreateCommand())
                {
                    gCmd.CommandText = """
                                       SELECT table_schema,
                                              table_name,
                                              privilege_type,
                                              is_grantable
                                       FROM information_schema.role_table_grants
                                       WHERE grantee = @name
                                         AND table_schema NOT IN ('pg_catalog', 'information_schema')
                                       ORDER BY table_schema, table_name, privilege_type;
                                       """;
                    DataStudioDriverHelpers.AddParameter(gCmd, "@name", roleName);
                    await using (var reader = await gCmd.ExecuteReaderAsync(ct))
                    {
                        while (await reader.ReadAsync(ct))
                        {
                            var sc = reader.GetString(0);
                            var tbl = reader.GetString(1);
                            var priv = reader.GetString(2).ToUpperInvariant();
                            var grantOpt = string.Equals(reader.GetString(3), "YES", StringComparison.OrdinalIgnoreCase);
                            var key = $"{sc}.{tbl}.{grantOpt}";
                            if (!tableGrantGroups.TryGetValue(key, out var grp))
                            {
                                grp = (sc, tbl, grantOpt, new List<string>());
                                tableGrantGroups[key] = grp;
                            }

                            grp.Privs.Add(priv);
                        }
                    }
                }

                foreach (var grp in tableGrantGroups.Values)
                {
                    grants.Add(new DbPrivilegeGrantItem(
                        Scope: "table",
                        Privileges: grp.Privs.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                        Database: effectiveDb,
                        Schema: grp.Schema,
                        ObjectName: grp.Table,
                        WithGrantOption: grp.GrantOpt));
                }

                var ast = new DbUserDesignAst(
                    Name: roleName,
                    Username: roleName,
                    OriginalName: roleName,
                    OriginalUsername: roleName,
                    Password: null,
                    IsRole: !canLogin,
                    CanLogin: canLogin,
                    IsSuperuser: isSuper,
                    CreateDb: createDb,
                    CreateRole: createRole,
                    Inherit: inherit,
                    Replication: replication,
                    BypassRls: bypassRls,
                    ConnectionLimit: connLimit,
                    ValidUntil: validUntil,
                    MemberOf: memberOf,
                    MemberOfRoles: memberOf,
                    Grants: grants.ToArray(),
                    Comment: comment);

                var ddl = SchemaConnectionHelper.JoinSqlStatements(CompilePostgresUserSaveStatements(true, null, ast));
                return ast with { Ddl = ddl };
            }
        }
    }

    /// <summary>
    /// 内省 MySQL user@host 账号的锁定状态, 资源配额, TLS 限制与 SHOW GRANTS 权限矩阵
    /// </summary>
    /// <param name="settings">MySQL 连接参数</param>
    /// <param name="userName">用户名</param>
    /// <param name="host">主机掩码</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>MySQL 用户设计 AST</returns>
    private static async Task<DbUserDesignAst> InspectMySqlUserAsync(
        DataStudioConnectionSettings settings,
        string userName,
        string host,
        CancellationToken ct)
    {
        await using (var conn = SchemaConnectionHelper.CreateMySqlConnection(settings with { Database = string.Empty }))
        {
            await conn.OpenAsync(ct);

            bool locked;
            int maxQ;
            int maxU;
            int maxC;
            int maxUC;
            string sslType;

            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = """
                                  SELECT account_locked,
                                         max_questions,
                                         max_updates,
                                         max_connections,
                                         max_user_connections,
                                         ssl_type
                                  FROM mysql.user
                                  WHERE User = @user
                                    AND Host = @host;
                                  """;
                DataStudioDriverHelpers.AddParameter(cmd, "@user", userName);
                DataStudioDriverHelpers.AddParameter(cmd, "@host", host);
                await using (var reader = await cmd.ExecuteReaderAsync(ct))
                {
                    if (!await reader.ReadAsync(ct))
                    {
                        throw new DataStudioException(404, "db_user_not_found", $"未找到 MySQL 用户: '{userName}'@'{host}'");
                    }

                    locked = !reader.IsDBNull(0) && string.Equals(reader.GetString(0), "Y", StringComparison.OrdinalIgnoreCase);
                    maxQ = Convert.ToInt32(reader.GetValue(1), CultureInfo.InvariantCulture);
                    maxU = Convert.ToInt32(reader.GetValue(2), CultureInfo.InvariantCulture);
                    maxC = Convert.ToInt32(reader.GetValue(3), CultureInfo.InvariantCulture);
                    maxUC = Convert.ToInt32(reader.GetValue(4), CultureInfo.InvariantCulture);
                    var rawSsl = reader.IsDBNull(5) ? string.Empty : reader.GetString(5);
                    sslType = rawSsl.Equals("ANY", StringComparison.OrdinalIgnoreCase)
                        ? "SSL"
                        : rawSsl.Equals("X509", StringComparison.OrdinalIgnoreCase)
                            ? "X509"
                            : "NONE";
                }
            }

            var grants = new List<DbPrivilegeGrantItem>();
            var grantLines = new List<string>();
            var principal = FormatMySqlAccountPrincipal(userName, host);
            await using (var showCmd = conn.CreateCommand())
            {
                showCmd.CommandText = $"SHOW GRANTS FOR {principal};";
                await using (var reader = await showCmd.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        var line = reader.GetString(0);
                        grantLines.Add(line);
                        var parsedGrant = TryParseMySqlShowGrantLine(line);
                        if (parsedGrant is not null)
                        {
                            grants.Add(parsedGrant);
                        }
                    }
                }
            }

            return new DbUserDesignAst(
                Name: userName,
                Username: userName,
                Host: host,
                OriginalName: userName,
                OriginalUsername: userName,
                OriginalHost: host,
                Password: null,
                IsRole: false,
                CanLogin: !locked,
                AccountLocked: locked,
                MaxQueriesPerHour: maxQ,
                MaxUpdatesPerHour: maxU,
                MaxConnectionsPerHour: maxC,
                MaxUserConnections: maxUC,
                SslType: sslType == "SSL" ? "ANY" : sslType,
                MemberOf: [],
                MemberOfRoles: [],
                Grants: grants.ToArray(),
                Ddl: SchemaConnectionHelper.JoinSqlStatements(grantLines));
        }
    }

    /// <summary>
    /// 编译 PostgreSQL 角色的创建, 属性修改, 角色组变更与多级 GRANT/REVOKE 语句序列
    /// </summary>
    /// <param name="isNew">是否新建角色</param>
    /// <param name="original">修改前原始 AST</param>
    /// <param name="draft">修改后草稿 AST</param>
    /// <returns>有序 DDL 语句数组</returns>
    private static string[] CompilePostgresUserSaveStatements(
        bool isNew,
        DbUserDesignAst? original,
        DbUserDesignAst draft)
    {
        var stmts = new List<string>();
        const string engine = DataStudioEngines.Postgres;
        var currentName = draft.EffectiveName;
        var qRole = DataStudioDriverHelpers.QuoteDoubleQuote(currentName);

        var canLogin = !draft.IsRole && draft.CanLogin;
        var roleOpts = new List<string>
        {
            canLogin ? "LOGIN" : "NOLOGIN",
            draft.IsSuperuser ? "SUPERUSER" : "NOSUPERUSER",
            draft.CreateDb ? "CREATEDB" : "NOCREATEDB",
            draft.CreateRole ? "CREATEROLE" : "NOCREATEROLE",
            draft.Inherit ? "INHERIT" : "NOINHERIT",
            draft.Replication ? "REPLICATION" : "NOREPLICATION",
            draft.BypassRls ? "BYPASSRLS" : "NOBYPASSRLS",
            $"CONNECTION LIMIT {draft.ConnectionLimit.ToString(CultureInfo.InvariantCulture)}",
        };

        if (!string.IsNullOrEmpty(draft.Password))
        {
            roleOpts.Add($"PASSWORD {SchemaConnectionHelper.QuoteLiteral(engine, draft.Password)}");
        }

        if (!string.IsNullOrWhiteSpace(draft.ValidUntil))
        {
            roleOpts.Add($"VALID UNTIL {SchemaConnectionHelper.QuoteLiteral(engine, draft.ValidUntil.Trim())}");
        }

        if (isNew)
        {
            stmts.Add($"CREATE ROLE {qRole} WITH {string.Join(' ', roleOpts)}");
        }
        else
        {
            var oldName = original?.EffectiveName ?? draft.EffectiveOriginalName;
            if (!string.IsNullOrWhiteSpace(oldName) && !string.Equals(oldName.Trim(), currentName, StringComparison.Ordinal))
            {
                stmts.Add($"ALTER ROLE {DataStudioDriverHelpers.QuoteDoubleQuote(oldName)} RENAME TO {qRole}");
            }

            stmts.Add($"ALTER ROLE {qRole} WITH {string.Join(' ', roleOpts)}");
        }

        // 角色组继承关系增删
        var origGroups = new HashSet<string>(original?.EffectiveMemberOf ?? [], StringComparer.Ordinal);
        var draftGroups = new HashSet<string>(draft.EffectiveMemberOf, StringComparer.Ordinal);
        foreach (var removedRole in origGroups.Except(draftGroups, StringComparer.Ordinal))
        {
            stmts.Add($"REVOKE {DataStudioDriverHelpers.QuoteDoubleQuote(removedRole)} FROM {qRole}");
        }

        foreach (var addedRole in draftGroups.Except(origGroups, StringComparer.Ordinal))
        {
            stmts.Add($"GRANT {DataStudioDriverHelpers.QuoteDoubleQuote(addedRole)} TO {qRole}");
        }

        // 权限矩阵差量 REVOKE 与 GRANT
        AppendPostgresGrantDiffStatements(stmts, qRole, isNew ? [] : (original?.Grants ?? []), draft.Grants ?? []);

        if (!string.IsNullOrWhiteSpace(draft.Comment) || (!isNew && !string.IsNullOrWhiteSpace(original?.Comment)))
        {
            var commentLit = string.IsNullOrWhiteSpace(draft.Comment)
                ? "NULL"
                : SchemaConnectionHelper.QuoteLiteral(engine, draft.Comment);
            stmts.Add($"COMMENT ON ROLE {qRole} IS {commentLit}");
        }

        return stmts.ToArray();
    }

    /// <summary>
    /// 编译 MySQL user@host 的 CREATE/ALTER USER, 资源限制, SSL 策略与多级 GRANT/REVOKE 语句
    /// </summary>
    /// <param name="isNew">是否新建账号</param>
    /// <param name="original">修改前原始 AST</param>
    /// <param name="draft">修改后草稿 AST</param>
    /// <returns>有序 SQL 语句数组</returns>
    private static string[] CompileMySqlUserSaveStatements(
        bool isNew,
        DbUserDesignAst? original,
        DbUserDesignAst draft)
    {
        var stmts = new List<string>();
        var draftUser = draft.EffectiveName;
        var host = string.IsNullOrWhiteSpace(draft.Host) ? "%" : draft.Host.Trim();
        var principal = FormatMySqlAccountPrincipal(draftUser, host);

        if (!isNew && original is not null)
        {
            var origUser = original.EffectiveName;
            var oldHost = string.IsNullOrWhiteSpace(original.Host) ? "%" : original.Host.Trim();
            if (!string.Equals(origUser, draftUser, StringComparison.Ordinal) ||
                !string.Equals(oldHost, host, StringComparison.Ordinal))
            {
                var oldPrincipal = FormatMySqlAccountPrincipal(origUser, oldHost);
                stmts.Add($"RENAME USER {oldPrincipal} TO {principal}");
            }
        }

        var authClause = !string.IsNullOrEmpty(draft.Password)
            ? $" IDENTIFIED BY {SchemaConnectionHelper.QuoteLiteral(DataStudioEngines.MySql, draft.Password)}"
            : string.Empty;
        var sslClause = draft.SslType?.Trim().ToUpperInvariant() switch
        {
            "SSL" or "ANY" or "SPECIFIED" => " REQUIRE SSL",
            "X509" => " REQUIRE X509",
            _ => " REQUIRE NONE",
        };
        var limitsClause =
            $" WITH MAX_QUERIES_PER_HOUR {Math.Max(0, draft.MaxQueriesPerHour).ToString(CultureInfo.InvariantCulture)}" +
            $" MAX_UPDATES_PER_HOUR {Math.Max(0, draft.MaxUpdatesPerHour).ToString(CultureInfo.InvariantCulture)}" +
            $" MAX_CONNECTIONS_PER_HOUR {Math.Max(0, draft.MaxConnectionsPerHour).ToString(CultureInfo.InvariantCulture)}" +
            $" MAX_USER_CONNECTIONS {Math.Max(0, draft.MaxUserConnections).ToString(CultureInfo.InvariantCulture)}";
        var lockClause = draft.AccountLocked ? " ACCOUNT LOCK" : " ACCOUNT UNLOCK";

        stmts.Add($"{(isNew ? "CREATE USER" : "ALTER USER")} {principal}{authClause}{sslClause}{limitsClause}{lockClause}");

        // 角色授予与撤销
        var origRoles = new HashSet<string>(original?.EffectiveMemberOf ?? [], StringComparer.OrdinalIgnoreCase);
        var draftRoles = new HashSet<string>(draft.EffectiveMemberOf, StringComparer.OrdinalIgnoreCase);
        foreach (var rev in origRoles.Except(draftRoles, StringComparer.OrdinalIgnoreCase))
        {
            stmts.Add($"REVOKE {DataStudioDriverHelpers.QuoteBacktick(rev)} FROM {principal}");
        }

        foreach (var gr in draftRoles.Except(origRoles, StringComparer.OrdinalIgnoreCase))
        {
            stmts.Add($"GRANT {DataStudioDriverHelpers.QuoteBacktick(gr)} TO {principal}");
        }

        AppendMySqlGrantDiffStatements(stmts, principal, isNew ? [] : (original?.Grants ?? []), draft.Grants ?? []);
        return stmts.ToArray();
    }

    /// <summary>
    /// 计算 PostgreSQL 角色在库, 模式, 表, 序列与函数层级的 GRANT 和 REVOKE 语句差异
    /// </summary>
    /// <param name="stmts">输出语句列表</param>
    /// <param name="qRole">已转义角色名</param>
    /// <param name="origGrants">原权限项</param>
    /// <param name="draftGrants">新权限项</param>
    private static void AppendPostgresGrantDiffStatements(
        List<string> stmts,
        string qRole,
        DbPrivilegeGrantItem[] origGrants,
        DbPrivilegeGrantItem[] draftGrants)
    {
        var origMap = GroupGrantsByTargetKey(DataStudioEngines.Postgres, origGrants);
        var draftMap = GroupGrantsByTargetKey(DataStudioEngines.Postgres, draftGrants);

        foreach (var (targetSql, origEntry) in origMap)
        {
            if (!draftMap.TryGetValue(targetSql, out var draftEntry))
            {
                if (origEntry.Privs.Count > 0)
                {
                    stmts.Add($"REVOKE {string.Join(", ", origEntry.Privs)} ON {targetSql} FROM {qRole}");
                }

                continue;
            }

            var toRevoke = origEntry.Privs.Except(draftEntry.Privs, StringComparer.OrdinalIgnoreCase).ToArray();
            if (toRevoke.Length > 0)
            {
                stmts.Add($"REVOKE {string.Join(", ", toRevoke)} ON {targetSql} FROM {qRole}");
            }
        }

        foreach (var (targetSql, draftEntry) in draftMap)
        {
            var existing = origMap.TryGetValue(targetSql, out var origEntry) ? origEntry.Privs : [];
            var toGrant = draftEntry.Privs.Except(existing, StringComparer.OrdinalIgnoreCase).ToArray();
            if (toGrant.Length > 0 || (origMap.TryGetValue(targetSql, out var prev) && !prev.GrantOpt && draftEntry.GrantOpt && draftEntry.Privs.Count > 0))
            {
                var privs = toGrant.Length > 0 ? toGrant : draftEntry.Privs.ToArray();
                var opt = draftEntry.GrantOpt ? " WITH GRANT OPTION" : string.Empty;
                stmts.Add($"GRANT {string.Join(", ", privs)} ON {targetSql} TO {qRole}{opt}");
            }
        }
    }

    /// <summary>
    /// 计算 MySQL 账号在全局, 数据库与对象层级的 GRANT 和 REVOKE 语句差异
    /// </summary>
    /// <param name="stmts">输出语句列表</param>
    /// <param name="principal">转义后的 user@host</param>
    /// <param name="origGrants">原权限项</param>
    /// <param name="draftGrants">新权限项</param>
    private static void AppendMySqlGrantDiffStatements(
        List<string> stmts,
        string principal,
        DbPrivilegeGrantItem[] origGrants,
        DbPrivilegeGrantItem[] draftGrants)
    {
        var origMap = GroupGrantsByTargetKey(DataStudioEngines.MySql, origGrants);
        var draftMap = GroupGrantsByTargetKey(DataStudioEngines.MySql, draftGrants);

        foreach (var (targetSql, origEntry) in origMap)
        {
            if (!draftMap.TryGetValue(targetSql, out var draftEntry))
            {
                if (origEntry.Privs.Count > 0)
                {
                    stmts.Add($"REVOKE {string.Join(", ", origEntry.Privs)} ON {targetSql} FROM {principal}");
                }

                continue;
            }

            var toRevoke = origEntry.Privs.Except(draftEntry.Privs, StringComparer.OrdinalIgnoreCase).ToArray();
            if (toRevoke.Length > 0)
            {
                stmts.Add($"REVOKE {string.Join(", ", toRevoke)} ON {targetSql} FROM {principal}");
            }
        }

        foreach (var (targetSql, draftEntry) in draftMap)
        {
            var existing = origMap.TryGetValue(targetSql, out var origEntry) ? origEntry.Privs : [];
            var toGrant = draftEntry.Privs.Except(existing, StringComparer.OrdinalIgnoreCase).ToArray();
            if (toGrant.Length > 0 || (origMap.TryGetValue(targetSql, out var prev) && !prev.GrantOpt && draftEntry.GrantOpt && draftEntry.Privs.Count > 0))
            {
                var privs = toGrant.Length > 0 ? toGrant : draftEntry.Privs.ToArray();
                var opt = draftEntry.GrantOpt ? " WITH GRANT OPTION" : string.Empty;
                stmts.Add($"GRANT {string.Join(", ", privs)} ON {targetSql} TO {principal}{opt}");
            }
        }
    }

    /// <summary>
    /// 按规范化授权目标对象归并权限词条并严格执行权限名白名单校验
    /// </summary>
    /// <param name="engine">引擎标识</param>
    /// <param name="items">权限授予列表</param>
    /// <returns>按目标 SQL 索引的权限集合映射</returns>
    private static Dictionary<string, (HashSet<string> Privs, bool GrantOpt)> GroupGrantsByTargetKey(
        string engine,
        DbPrivilegeGrantItem[] items)
    {
        var map = new Dictionary<string, (HashSet<string> Privs, bool GrantOpt)>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            var validPrivs = (item.Privileges ?? [])
                .Select(ValidatePrivilegeToken)
                .Where(p => !string.Equals(p, "USAGE", StringComparison.OrdinalIgnoreCase) || engine == DataStudioEngines.Postgres)
                .ToArray();
            if (validPrivs.Length == 0)
            {
                continue;
            }

            var targetSql = FormatGrantTargetObjectSql(engine, item);
            if (!map.TryGetValue(targetSql, out var entry))
            {
                entry = (new HashSet<string>(StringComparer.OrdinalIgnoreCase), item.WithGrantOption);
            }
            else if (item.WithGrantOption)
            {
                entry.GrantOpt = true;
            }

            foreach (var p in validPrivs)
            {
                entry.Privs.Add(p);
            }

            map[targetSql] = entry;
        }

        return map;
    }

    /// <summary>
    /// 校验单个 SQL 权限关键字是否处于内置安全白名单内
    /// </summary>
    /// <param name="rawPrivilege">前端提交的权限名称</param>
    /// <returns>大写标准权限关键字</returns>
    private static string ValidatePrivilegeToken(string? rawPrivilege)
    {
        var norm = Regex.Replace((rawPrivilege ?? string.Empty).Trim(), @"\s+", " ").ToUpperInvariant();
        if (!AllowedPrivilegeTokens.Contains(norm))
        {
            throw new DataStudioException(400, "db_privilege_invalid", $"不支持或非法的数据库权限关键字: {rawPrivilege}");
        }

        return norm;
    }

    /// <summary>
    /// 将多级权限目标定位信息格式化为方言安全的 GRANT ON 目标片段
    /// </summary>
    /// <param name="engine">引擎标识</param>
    /// <param name="item">权限授予项</param>
    /// <returns>ON 后的目标 SQL 文本</returns>
    private static string FormatGrantTargetObjectSql(string engine, DbPrivilegeGrantItem item)
    {
        var scope = (item.Scope ?? "table").Trim().ToLowerInvariant();
        if (engine == DataStudioEngines.Postgres)
        {
            return scope switch
            {
                "database" => $"DATABASE {DataStudioDriverHelpers.QuoteDoubleQuote(item.Database ?? item.ObjectName)}",
                "schema" => $"SCHEMA {DataStudioDriverHelpers.QuoteDoubleQuote(item.Schema ?? item.ObjectName)}",
                "sequence" => item.ObjectName == "*"
                    ? $"ALL SEQUENCES IN SCHEMA {DataStudioDriverHelpers.QuoteDoubleQuote(item.Schema ?? "public")}"
                    : $"SEQUENCE {SchemaConnectionHelper.QuoteQualifiedObject(engine, null, item.Schema, item.ObjectName ?? string.Empty)}",
                "routine" => item.ObjectName == "*"
                    ? $"ALL FUNCTIONS IN SCHEMA {DataStudioDriverHelpers.QuoteDoubleQuote(item.Schema ?? "public")}"
                    : $"FUNCTION {SchemaConnectionHelper.QuoteQualifiedObject(engine, null, item.Schema, item.ObjectName ?? string.Empty)}",
                _ => item.ObjectName == "*"
                    ? $"ALL TABLES IN SCHEMA {DataStudioDriverHelpers.QuoteDoubleQuote(item.Schema ?? "public")}"
                    : $"TABLE {SchemaConnectionHelper.QuoteQualifiedObject(engine, null, item.Schema, item.ObjectName ?? string.Empty)}",
            };
        }

        // MySQL ON *.* / `db`.* / `db`.`tbl` / PROCEDURE `db`.`proc`
        if (scope == "global" || (string.IsNullOrWhiteSpace(item.Database) && item.ObjectName is null or "*"))
        {
            return "*.*";
        }

        var qDb = DataStudioDriverHelpers.QuoteBacktick(item.Database ?? item.Schema);
        if (scope == "database" || item.ObjectName is null or "*")
        {
            return $"{qDb}.*";
        }

        var qObj = DataStudioDriverHelpers.QuoteBacktick(item.ObjectName);
        return scope == "routine" ? $"PROCEDURE {qDb}.{qObj}" : $"{qDb}.{qObj}";
    }

    /// <summary>
    /// 安全格式化 MySQL 'user'@'host' 账号主体字面量
    /// </summary>
    /// <param name="user">用户名</param>
    /// <param name="host">主机地址</param>
    /// <returns>单引号转义的账号标识</returns>
    private static string FormatMySqlAccountPrincipal(string user, string host) =>
        $"{SchemaConnectionHelper.QuoteLiteral(DataStudioEngines.MySql, user.Trim())}@{SchemaConnectionHelper.QuoteLiteral(DataStudioEngines.MySql, host.Trim())}";

    /// <summary>
    /// 解析 MySQL SHOW GRANTS 单行输出为结构化权限矩阵条目
    /// </summary>
    /// <param name="grantLine">SHOW GRANTS 输出行</param>
    /// <returns>解析成功时返回权限条目</returns>
    private static DbPrivilegeGrantItem? TryParseMySqlShowGrantLine(string grantLine)
    {
        var match = Regex.Match(
            grantLine.Trim(),
            @"^GRANT\s+(?<privs>.+?)\s+ON\s+(?:(?<objKind>PROCEDURE|FUNCTION)\s+)?(?<target>.+?)\s+TO\s+",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success)
        {
            return null;
        }

        var rawPrivs = match.Groups["privs"].Value
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(static p => p.ToUpperInvariant())
            .Where(static p => AllowedPrivilegeTokens.Contains(p) && p != "USAGE")
            .ToArray();
        if (rawPrivs.Length == 0)
        {
            return null;
        }

        var withGrant = grantLine.Contains("WITH GRANT OPTION", StringComparison.OrdinalIgnoreCase);
        var target = match.Groups["target"].Value.Trim();
        if (target == "*.*")
        {
            return new DbPrivilegeGrantItem(
                Scope: "global",
                Privileges: rawPrivs,
                ObjectName: "*",
                WithGrantOption: withGrant);
        }

        var dotIdx = target.IndexOf('.');
        if (dotIdx <= 0)
        {
            return null;
        }

        var dbPart = target[..dotIdx].Trim('`', '"', ' ');
        var objPart = target[(dotIdx + 1)..].Trim('`', '"', ' ');
        if (objPart == "*")
        {
            return new DbPrivilegeGrantItem(
                Scope: "database",
                Privileges: rawPrivs,
                Database: dbPart,
                Schema: dbPart,
                ObjectName: "*",
                WithGrantOption: withGrant);
        }

        var isRoutine = !string.IsNullOrWhiteSpace(match.Groups["objKind"].Value);
        return new DbPrivilegeGrantItem(
            Scope: isRoutine ? "routine" : "table",
            Privileges: rawPrivs,
            Database: dbPart,
            Schema: dbPart,
            ObjectName: objPart,
            WithGrantOption: withGrant);
    }

    /// <summary>
    /// 将 PostgreSQL pg_get_function_arguments 参数签名解析为结构化参数设计数组
    /// </summary>
    /// <param name="fullArgs">参数签名字符串</param>
    /// <returns>结构化参数列表</returns>
    private static RoutineParameterDesign[] ParsePostgresArgumentList(string fullArgs)
    {
        if (string.IsNullOrWhiteSpace(fullArgs))
        {
            return [];
        }

        var parts = SplitTopLevelCommaArgs(fullArgs);
        var result = new List<RoutineParameterDesign>(parts.Count);
        for (var i = 0; i < parts.Count; i++)
        {
            var seg = parts[i].Trim();
            if (seg.Length == 0)
            {
                continue;
            }

            string? defaultVal = null;
            var defMatch = Regex.Match(seg, @"(?i)\s+(?:DEFAULT|=)\s+(?<def>.+)$", RegexOptions.CultureInvariant);
            if (defMatch.Success)
            {
                defaultVal = defMatch.Groups["def"].Value.Trim();
                seg = seg[..defMatch.Index].Trim();
            }

            var mode = "IN";
            foreach (var candidate in new[] { "INOUT ", "OUT ", "IN ", "VARIADIC " })
            {
                if (seg.StartsWith(candidate, StringComparison.OrdinalIgnoreCase))
                {
                    mode = candidate.Trim().ToUpperInvariant();
                    seg = seg[candidate.Length..].Trim();
                    break;
                }
            }

            var firstSpace = seg.IndexOf(' ');
            if (firstSpace > 0)
            {
                var pName = seg[..firstSpace].Trim('"');
                var pType = seg[(firstSpace + 1)..].Trim();
                result.Add(new RoutineParameterDesign(pName, pType, mode, defaultVal));
            }
            else
            {
                result.Add(new RoutineParameterDesign($"p{i + 1}", seg, mode, defaultVal));
            }
        }

        return result.ToArray();
    }

    /// <summary>
    /// 按圆括号外层的顶层逗号切分函数参数声明
    /// </summary>
    /// <param name="text">参数签名</param>
    /// <returns>单参数文本列表</returns>
    private static List<string> SplitTopLevelCommaArgs(string text)
    {
        var list = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch == '(')
            {
                depth++;
            }
            else if (ch == ')')
            {
                depth = Math.Max(0, depth - 1);
            }
            else if (ch == ',' && depth == 0)
            {
                list.Add(text[start..i]);
                start = i + 1;
            }
        }

        if (start < text.Length)
        {
            list.Add(text[start..]);
        }

        return list;
    }

    /// <summary>
    /// 规范化函数或过程参数方向关键字
    /// </summary>
    /// <param name="mode">原始方向文本</param>
    /// <param name="allowVariadic">是否允许 PostgreSQL VARIADIC 模式</param>
    /// <returns>标准大写模式名</returns>
    private static string NormalizeParamMode(string? mode, bool allowVariadic) =>
        mode?.Trim().ToUpperInvariant() switch
        {
            "OUT" => "OUT",
            "INOUT" => "INOUT",
            "VARIADIC" when allowVariadic => "VARIADIC",
            _ => "IN",
        };

    /// <summary>
    /// 选择绝对不出现在 PostgreSQL 函数源码体内的唯一美元引号定界符以阻断定界逃逸
    /// </summary>
    /// <param name="body">函数主体文本</param>
    /// <returns>安全美元引号定界符</returns>
    private static string ChooseSafeDollarTag(string body)
    {
        var tag = "$mistyberry_fn$";
        var seq = 1;
        while (body.Contains(tag, StringComparison.OrdinalIgnoreCase))
        {
            tag = $"$mistyberry_fn_{seq++}$";
        }

        return tag;
    }

    /// <summary>
    /// 构造并校验 MySQL 定时事件的 ON SCHEDULE 调度周期子句
    /// </summary>
    /// <param name="draft">定时事件 AST</param>
    /// <returns>安全的调度子句文本</returns>
    private static string BuildMySqlEventScheduleClause(RoutineDesignAst draft)
    {
        var schedType = draft.ScheduleKind ?? draft.EventScheduleType;
        if (string.Equals(schedType, "AT", StringComparison.OrdinalIgnoreCase))
        {
            var execAt = !string.IsNullOrWhiteSpace(draft.ExecuteAt) ? draft.ExecuteAt : draft.EventExecuteAt;
            var atTime = string.IsNullOrWhiteSpace(execAt)
                ? "CURRENT_TIMESTAMP + INTERVAL 1 HOUR"
                : SchemaConnectionHelper.QuoteLiteral(DataStudioEngines.MySql, execAt.Trim());
            return $"AT {atTime}";
        }

        var rawVal = !string.IsNullOrWhiteSpace(draft.IntervalValue) ? draft.IntervalValue : draft.EventIntervalValue;
        var intervalNum = int.TryParse(rawVal, NumberStyles.Integer, CultureInfo.InvariantCulture, out var iv) && iv > 0
            ? iv
            : 1;
        var rawUnit = !string.IsNullOrWhiteSpace(draft.IntervalUnit) ? draft.IntervalUnit : draft.EventIntervalField;
        var unit = rawUnit?.Trim().ToUpperInvariant() switch
        {
            "SECOND" => "SECOND",
            "MINUTE" => "MINUTE",
            "DAY" => "DAY",
            "WEEK" => "WEEK",
            "MONTH" => "MONTH",
            _ => "HOUR",
        };

        var sb = new StringBuilder();
        sb.Append("EVERY ").Append(intervalNum.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(unit);
        var starts = !string.IsNullOrWhiteSpace(draft.StartsAt) ? draft.StartsAt : draft.EventStarts;
        if (!string.IsNullOrWhiteSpace(starts))
        {
            sb.Append(" STARTS ").Append(SchemaConnectionHelper.QuoteLiteral(DataStudioEngines.MySql, starts.Trim()));
        }

        var ends = !string.IsNullOrWhiteSpace(draft.EndsAt) ? draft.EndsAt : draft.EventEnds;
        if (!string.IsNullOrWhiteSpace(ends))
        {
            sb.Append(" ENDS ").Append(SchemaConnectionHelper.QuoteLiteral(DataStudioEngines.MySql, ends.Trim()));
        }

        return sb.ToString();
    }

    /// <summary>
    /// 将前端提交的例程调用文本参数推断为数值, 布尔或字符串对象以便底层参数化绑定
    /// </summary>
    /// <param name="rawValue">原始参数字符串</param>
    /// <returns>适配 ADO.NET 参数绑定的强类型值</returns>
    private static object? CoerceRoutineArgumentValue(string? rawValue)
    {
        if (rawValue is null)
        {
            return null;
        }

        if (long.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l))
        {
            return l;
        }

        if (double.TryParse(rawValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d))
        {
            return d;
        }

        if (bool.TryParse(rawValue, out var b))
        {
            return b;
        }

        return rawValue;
    }
}
