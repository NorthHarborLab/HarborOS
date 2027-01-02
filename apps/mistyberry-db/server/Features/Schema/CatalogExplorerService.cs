using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MistyBerry.AppSdk;
using MistyBerry.DataStudio.Drivers;
using Microsoft.Data.Sqlite;
using MySqlConnector;
using Npgsql;

namespace MistyBerry.DataStudio;

/// <summary>
/// 提供多引擎数据库与模式层级内省, 命名空间管理, 富对象目录, 表全量子特性 AST 回填及逆向 ER 关系图提取服务
/// </summary>
/// <param name="studio">连接解析与密钥协调中心</param>
/// <param name="sdk">内核审计与授权客户端</param>
internal sealed class CatalogExplorerService(Studio studio, IMistyBerryKernelSdkClient sdk)
{
    /// <summary>
    /// 小体积 SQLite 文件允许在目录列表中快速统计准确表行数的字节阈值 (16 MiB)
    /// </summary>
    private const long SqliteEagerRowCountLimitBytes = 16 * 1024 * 1024;

    /// <summary>
    /// 读取目标连接的多层数据库与模式树及当前数据库引擎能力矩阵
    /// </summary>
    /// <param name="owner">当前桌面账号标识</param>
    /// <param name="request">目录层级查询参数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>数据库与模式目录树及引擎能力矩阵</returns>
    public async Task<CatalogHierarchyResponse> GetHierarchyAsync(
        long owner,
        CatalogHierarchyRequest request,
        CancellationToken ct)
    {
        var baseSettings = await SchemaConnectionHelper.ResolveRelationalAsync(
            studio,
            owner,
            request.ConnectionId,
            request.SqliteFilePath,
            null,
            ct);
        var capabilities = SchemaConnectionHelper.GetCapabilities(baseSettings.Engine);

        if (baseSettings.Engine == DataStudioEngines.Sqlite)
        {
            var fileInfo = SqliteFileProbe.Inspect(baseSettings.SqliteFilePath);
            var effectiveReadOnly = baseSettings.ReadOnly || !fileInfo.WritableByProcess;
            var mainSchema = new CatalogSchemaNode("main", null, IsDefault: true);
            var mainDb = new CatalogDatabaseNode("main", null, "UTF-8", "BINARY", IsCurrent: true, [mainSchema]);
            return new CatalogHierarchyResponse(
                DataStudioEngines.Sqlite,
                CurrentDatabase: "main",
                CurrentSchema: "main",
                ReadOnly: effectiveReadOnly,
                Capabilities: capabilities,
                Databases: [mainDb]);
        }

        if (baseSettings.Engine == DataStudioEngines.Postgres)
        {
            return await GetPostgresHierarchyAsync(baseSettings, request.Database, capabilities, ct);
        }

        return await GetMySqlHierarchyAsync(baseSettings, request.Database, capabilities, ct);
    }

    /// <summary>
    /// 编译或执行 PostgreSQL 与 MySQL 的数据库和 Schema 新建, 重命名, 修改属性及删除操作
    /// </summary>
    /// <param name="owner">当前桌面账号标识</param>
    /// <param name="request">命名空间管理请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>编译生成的语句列表与执行状态</returns>
    public async Task<NamespaceManageResponse> ManageNamespaceAsync(
        long owner,
        NamespaceManageRequest request,
        CancellationToken ct)
    {
        DataStudioDriverHelpers.ValidateIdentifier(request.Name);
        var settings = await SchemaConnectionHelper.ResolveRelationalAsync(
            studio,
            owner,
            request.ConnectionId,
            request.SqliteFilePath,
            null,
            ct);

        if (settings.Engine == DataStudioEngines.Sqlite)
        {
            throw new DataStudioException(400, "db_feature_unsupported", "SQLite 为单文件数据库, 不支持新建或删除独立数据库与 Schema");
        }

        var (targetKind, op) = ResolveNamespaceTargetAndOperation(request);

        var (statements, execSettings, useTx) = settings.Engine == DataStudioEngines.Postgres
            ? BuildPostgresNamespaceDdl(settings, request, targetKind, op)
            : BuildMySqlNamespaceDdl(settings, request, targetKind, op);

        var sqlText = SchemaConnectionHelper.JoinSqlStatements(statements);
        if (request.PreviewOnly)
        {
            return new NamespaceManageResponse(
                Executed: false,
                Statements: statements,
                SqlStatements: statements,
                Sql: sqlText,
                Message: "已生成命名空间操作 SQL 预览");
        }

        await SchemaConnectionHelper.EnsureWriteAuthorizedAsync(
            sdk,
            owner,
            request.ConnectionId,
            execSettings,
            request.ConfirmWrite,
            previewOnly: false,
            action: $"catalog.{targetKind}.{op}",
            detail: $"target={request.Name.Trim()}",
            ct: ct);

        await SchemaConnectionHelper.ExecuteStatementsAsync(execSettings, statements, useTx, ct);
        return new NamespaceManageResponse(
            Executed: true,
            Statements: statements,
            SqlStatements: statements,
            Sql: sqlText,
            Message: $"已完成 {targetKind} ({request.Name.Trim()}) 的 {op} 操作");
    }

    /// <summary>
    /// 按指定数据库与模式列举表, 视图, 物化视图, 函数, 存储过程, 事件, 序列, 类型, 索引与触发器目录
    /// </summary>
    /// <param name="owner">当前桌面账号标识</param>
    /// <param name="request">对象目录查询请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>带注释, 估算行数与函数签名的富对象列表</returns>
    public async Task<CatalogObjectsResponse> ListRichObjectsAsync(
        long owner,
        CatalogObjectsRequest request,
        CancellationToken ct)
    {
        var settings = await SchemaConnectionHelper.ResolveRelationalAsync(
            studio,
            owner,
            request.ConnectionId,
            request.SqliteFilePath,
            request.Database,
            ct);
        var (effectiveDb, effectiveSchema) = SchemaConnectionHelper.ResolveNamespace(settings, request.Database, request.Schema);
        HashSet<string>? kindFilter = request.Kinds is { Length: > 0 }
            ? new HashSet<string>(request.Kinds.Where(static k => !string.IsNullOrWhiteSpace(k)), StringComparer.OrdinalIgnoreCase)
            : null;

        var items = settings.Engine switch
        {
            DataStudioEngines.Postgres => await ListPostgresRichObjectsAsync(settings with { Database = effectiveDb }, effectiveSchema, ct),
            DataStudioEngines.MySql => await ListMySqlRichObjectsAsync(settings with { Database = effectiveDb }, effectiveDb!, ct),
            _ => await ListSqliteRichObjectsAsync(settings, effectiveSchema, ct),
        };

        if (kindFilter is not null)
        {
            items = items.Where(item => kindFilter.Contains(item.Kind)).ToList();
        }

        return new CatalogObjectsResponse(
            settings.Engine,
            effectiveDb,
            effectiveSchema,
            items.ToArray());
    }

    /// <summary>
    /// 使用单条极速目录查询一次性拉取指定模式下的表与视图列名, 声明类型, 注释及主键标记以供 SQL 智能补全
    /// </summary>
    /// <param name="owner">当前桌面账号标识</param>
    /// <param name="request">轻量级补全列元数据查询请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>当前数据库与模式下的智能补全列元数据集合</returns>
    public async Task<AutocompleteColumnsResponse> ListAutocompleteColumnsAsync(
        long owner,
        AutocompleteColumnsRequest request,
        CancellationToken ct)
    {
        var settings = await SchemaConnectionHelper.ResolveRelationalAsync(
            studio,
            owner,
            request.ConnectionId,
            request.SqliteFilePath,
            request.Database,
            ct);
        var (effectiveDb, effectiveSchema) = SchemaConnectionHelper.ResolveNamespace(settings, request.Database, request.Schema);

        var columns = settings.Engine switch
        {
            DataStudioEngines.Postgres => await ListPostgresAutocompleteColumnsAsync(
                settings with { Database = effectiveDb },
                effectiveSchema,
                ct),
            DataStudioEngines.MySql => await ListMySqlAutocompleteColumnsAsync(
                settings with { Database = effectiveDb },
                effectiveDb!,
                ct),
            _ => await ListSqliteAutocompleteColumnsAsync(settings, ct),
        };

        return new AutocompleteColumnsResponse(effectiveDb, effectiveSchema, columns);
    }

    /// <summary>
    /// 按账号上下文解析连接并完整内省单表全量设计 AST 与子特性集合
    /// </summary>
    /// <param name="owner">当前桌面账号标识</param>
    /// <param name="request">单表子特性内省请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完整表设计 AST</returns>
    public async Task<TableDesignAst> InspectTableSubfeaturesAsync(
        long owner,
        TableSubfeaturesRequest request,
        CancellationToken ct)
    {
        var settings = await SchemaConnectionHelper.ResolveRelationalAsync(
            studio,
            owner,
            request.ConnectionId,
            request.SqliteFilePath,
            request.Database,
            ct);
        return await InspectTableAstCoreAsync(settings, request.Database, request.Schema, request.Table, ct);
    }

    /// <summary>
    /// 基于已解析的连接参数内省指定表的全量设计 AST, 供表设计器重排与结构同步直接复用
    /// </summary>
    /// <param name="settings">已解析关系型连接参数</param>
    /// <param name="database">可选目标数据库名</param>
    /// <param name="schema">可选目标模式名</param>
    /// <param name="table">目标表名</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完整表设计 AST</returns>
    internal static async Task<TableDesignAst> InspectTableAstCoreAsync(
        DataStudioConnectionSettings settings,
        string? database,
        string? schema,
        string table,
        CancellationToken ct)
    {
        DataStudioDriverHelpers.ValidateIdentifier(table);
        var cleanTable = table.Trim();
        var (effectiveDb, effectiveSchema) = SchemaConnectionHelper.ResolveNamespace(settings, database, schema);

        return settings.Engine switch
        {
            DataStudioEngines.Postgres => await InspectPostgresTableAstAsync(
                settings with { Database = effectiveDb },
                effectiveDb!,
                effectiveSchema,
                cleanTable,
                ct),
            DataStudioEngines.MySql => await InspectMySqlTableAstAsync(
                settings with { Database = effectiveDb },
                effectiveDb!,
                cleanTable,
                ct),
            _ => await InspectSqliteTableAstAsync(settings, effectiveSchema, cleanTable, ct),
        };
    }

    /// <summary>
    /// 批量提取指定库或模式下全部数据表节点, 主外键标记与外键关联边供前端渲染逆向 ER 图
    /// </summary>
    /// <param name="owner">当前桌面账号标识</param>
    /// <param name="request">逆向 ER 图提取请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>ER 图表实体与外键关联边响应</returns>
    public async Task<ErDiagramResponse> BuildErDiagramAsync(
        long owner,
        ErDiagramRequest request,
        CancellationToken ct)
    {
        var settings = await SchemaConnectionHelper.ResolveRelationalAsync(
            studio,
            owner,
            request.ConnectionId,
            request.SqliteFilePath,
            request.Database,
            ct);
        var (effectiveDb, effectiveSchema) = SchemaConnectionHelper.ResolveNamespace(settings, request.Database, request.Schema);

        return settings.Engine switch
        {
            DataStudioEngines.Postgres => await BuildPostgresErDiagramAsync(
                settings with { Database = effectiveDb },
                effectiveDb!,
                effectiveSchema,
                ct),
            DataStudioEngines.MySql => await BuildMySqlErDiagramAsync(
                settings with { Database = effectiveDb },
                effectiveDb!,
                ct),
            _ => await BuildSqliteErDiagramAsync(settings, effectiveSchema, ct),
        };
    }

    /// <summary>
    /// 查询 PostgreSQL 实例下全部非模板数据库及目标选中数据库下的全部用户 Schema, 目标库与初始库一致时复用同一连接
    /// </summary>
    /// <param name="baseSettings">基础连接参数</param>
    /// <param name="requestedDatabase">请求展开的目标数据库名</param>
    /// <param name="capabilities">PostgreSQL 能力矩阵</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>PostgreSQL 多层目录树</returns>
    private static async Task<CatalogHierarchyResponse> GetPostgresHierarchyAsync(
        DataStudioConnectionSettings baseSettings,
        string? requestedDatabase,
        EngineFeatureCapabilities capabilities,
        CancellationToken ct)
    {
        var initialDb = string.IsNullOrWhiteSpace(baseSettings.Database)
            ? "postgres"
            : baseSettings.Database.Trim();
        var targetDb = !string.IsNullOrWhiteSpace(requestedDatabase)
            ? requestedDatabase.Trim()
            : initialDb;

        var dbRows = new List<(string Name, string? Owner, string? Encoding, string? Collate)>();
        List<CatalogSchemaNode>? schemas = null;

        await using (var conn = await SchemaConnectionHelper.OpenPostgresConnectionAsync(baseSettings, 20, ct))
        {
            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = """
                                  SELECT d.datname,
                                         pg_catalog.pg_get_userbyid(d.datdba) AS owner_name,
                                         pg_catalog.pg_encoding_to_char(d.encoding) AS encoding_name,
                                         d.datcollate
                                  FROM pg_catalog.pg_database d
                                  WHERE NOT d.datistemplate
                                    AND d.datallowconn
                                  ORDER BY CASE WHEN d.datname = @target THEN 0 ELSE 1 END, d.datname;
                                  """;
                DataStudioDriverHelpers.AddParameter(cmd, "@target", targetDb);
                await using (var reader = await cmd.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        dbRows.Add((
                            reader.GetString(0),
                            reader.IsDBNull(1) ? null : reader.GetString(1),
                            reader.IsDBNull(2) ? null : reader.GetString(2),
                            reader.IsDBNull(3) ? null : reader.GetString(3)));
                    }
                }
            }

            if (dbRows.Count > 0 && !dbRows.Any(d => string.Equals(d.Name, targetDb, StringComparison.Ordinal)))
            {
                targetDb = dbRows[0].Name;
            }

            if (string.Equals(targetDb, initialDb, StringComparison.Ordinal))
            {
                schemas = await ReadPostgresSchemasAsync(conn, ct);
            }
        }

        if (schemas is null)
        {
            await using (var targetConn = await SchemaConnectionHelper.OpenPostgresConnectionAsync(
                             baseSettings with { Database = targetDb },
                             20,
                             ct))
            {
                schemas = await ReadPostgresSchemasAsync(targetConn, ct);
            }
        }

        var currentSchema = schemas.FirstOrDefault(static s => s.IsDefault)?.Name
            ?? schemas.FirstOrDefault()?.Name
            ?? "public";

        var dbNodes = dbRows
            .Select(d =>
            {
                var isCurrent = string.Equals(d.Name, targetDb, StringComparison.Ordinal);
                return new CatalogDatabaseNode(
                    d.Name,
                    d.Owner,
                    d.Encoding,
                    d.Collate,
                    isCurrent,
                    isCurrent ? schemas.ToArray() : []);
            })
            .ToArray();

        return new CatalogHierarchyResponse(
            DataStudioEngines.Postgres,
            targetDb,
            currentSchema,
            baseSettings.ReadOnly,
            capabilities,
            dbNodes);
    }

    /// <summary>
    /// 在已打开的 PostgreSQL 连接上查询当前数据库的全部可见用户 Schema 列表
    /// </summary>
    /// <param name="connection">已打开的池化 PostgreSQL 连接</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>按 public 优先与名称排序的 Schema 节点列表</returns>
    private static async Task<List<CatalogSchemaNode>> ReadPostgresSchemasAsync(
        NpgsqlConnection connection,
        CancellationToken ct)
    {
        var schemas = new List<CatalogSchemaNode>();
        await using (var schemaCmd = connection.CreateCommand())
        {
            schemaCmd.CommandText = """
                                    SELECT n.nspname,
                                           pg_catalog.pg_get_userbyid(n.nspowner) AS owner_name
                                    FROM pg_catalog.pg_namespace n
                                    WHERE n.nspname NOT IN ('pg_catalog', 'information_schema', 'pg_toast')
                                      AND n.nspname NOT LIKE 'pg_temp_%'
                                      AND n.nspname NOT LIKE 'pg_toast_temp_%'
                                    ORDER BY CASE WHEN n.nspname = 'public' THEN 0 ELSE 1 END, n.nspname;
                                    """;
            await using (var reader = await schemaCmd.ExecuteReaderAsync(ct))
            {
                while (await reader.ReadAsync(ct))
                {
                    var name = reader.GetString(0);
                    var owner = reader.IsDBNull(1) ? null : reader.GetString(1);
                    schemas.Add(new CatalogSchemaNode(name, owner, string.Equals(name, "public", StringComparison.Ordinal)));
                }
            }
        }

        return schemas;
    }

    /// <summary>
    /// 查询 MySQL 实例下全部可见用户数据库及其默认字符集与排序规则
    /// </summary>
    /// <param name="baseSettings">基础连接参数</param>
    /// <param name="requestedDatabase">请求选中的数据库名</param>
    /// <param name="capabilities">MySQL 能力矩阵</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>MySQL 数据库层级列表</returns>
    private static async Task<CatalogHierarchyResponse> GetMySqlHierarchyAsync(
        DataStudioConnectionSettings baseSettings,
        string? requestedDatabase,
        EngineFeatureCapabilities capabilities,
        CancellationToken ct)
    {
        var targetDb = !string.IsNullOrWhiteSpace(requestedDatabase)
            ? requestedDatabase.Trim()
            : baseSettings.Database?.Trim();

        var dbs = new List<(string Name, string? Charset, string? Collation)>();
        await using (var conn = await SchemaConnectionHelper.OpenMySqlConnectionAsync(baseSettings with { Database = string.Empty }, 20, ct))
        {
            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = """
                                  SELECT SCHEMA_NAME,
                                         DEFAULT_CHARACTER_SET_NAME,
                                         DEFAULT_COLLATION_NAME
                                  FROM information_schema.SCHEMATA
                                  WHERE SCHEMA_NAME NOT IN ('information_schema', 'mysql', 'performance_schema', 'sys')
                                  ORDER BY SCHEMA_NAME;
                                  """;
                await using (var reader = await cmd.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        dbs.Add((
                            reader.GetString(0),
                            reader.IsDBNull(1) ? null : reader.GetString(1),
                            reader.IsDBNull(2) ? null : reader.GetString(2)));
                    }
                }
            }
        }

        if (string.IsNullOrWhiteSpace(targetDb) && dbs.Count > 0)
        {
            targetDb = dbs[0].Name;
        }

        var nodes = dbs
            .Select(d => new CatalogDatabaseNode(
                d.Name,
                Owner: null,
                Charset: d.Charset,
                Collation: d.Collation,
                IsCurrent: string.Equals(d.Name, targetDb, StringComparison.OrdinalIgnoreCase),
                Schemas: []))
            .ToArray();

        return new CatalogHierarchyResponse(
            DataStudioEngines.MySql,
            targetDb,
            targetDb,
            baseSettings.ReadOnly,
            capabilities,
            nodes);
    }

    /// <summary>
    /// 构造 PostgreSQL 数据库或 Schema 的 CREATE, ALTER, RENAME 与 DROP DDL 语句及执行连接策略
    /// </summary>
    /// <param name="settings">当前连接参数</param>
    /// <param name="request">命名空间请求</param>
    /// <param name="targetKind">目标类别 database 或 schema</param>
    /// <param name="op">操作动作</param>
    /// <returns>DDL 语句数组, 执行连接参数与是否开启事务三元组</returns>
    private static (string[] Statements, DataStudioConnectionSettings ExecSettings, bool UseTransaction) BuildPostgresNamespaceDdl(
        DataStudioConnectionSettings settings,
        NamespaceManageRequest request,
        string targetKind,
        string op)
    {
        var qName = DataStudioDriverHelpers.QuoteDoubleQuote(request.Name);
        var statements = new List<string>();

        if (targetKind == "schema")
        {
            var hostDb = !string.IsNullOrWhiteSpace(request.Database)
                ? request.Database.Trim()
                : !string.IsNullOrWhiteSpace(settings.Database)
                    ? settings.Database.Trim()
                    : "postgres";
            var execSettings = settings with { Database = hostDb };

            switch (op)
            {
                case "create":
                {
                    var auth = string.IsNullOrWhiteSpace(request.Owner)
                        ? string.Empty
                        : $" AUTHORIZATION {DataStudioDriverHelpers.QuoteDoubleQuote(request.Owner)}";
                    statements.Add($"CREATE SCHEMA {qName}{auth}");
                    break;
                }
                case "rename":
                {
                    DataStudioDriverHelpers.ValidateIdentifier(request.NewName);
                    statements.Add($"ALTER SCHEMA {qName} RENAME TO {DataStudioDriverHelpers.QuoteDoubleQuote(request.NewName)}");
                    break;
                }
                case "alter":
                {
                    var currentName = request.Name.Trim();
                    if (!string.IsNullOrWhiteSpace(request.NewName) &&
                        !string.Equals(request.NewName.Trim(), currentName, StringComparison.Ordinal))
                    {
                        statements.Add($"ALTER SCHEMA {qName} RENAME TO {DataStudioDriverHelpers.QuoteDoubleQuote(request.NewName)}");
                        currentName = request.NewName.Trim();
                    }

                    if (!string.IsNullOrWhiteSpace(request.Owner))
                    {
                        statements.Add(
                            $"ALTER SCHEMA {DataStudioDriverHelpers.QuoteDoubleQuote(currentName)} OWNER TO {DataStudioDriverHelpers.QuoteDoubleQuote(request.Owner)}");
                    }

                    break;
                }
                case "drop":
                {
                    var ifExists = request.IfExists ? " IF EXISTS" : string.Empty;
                    var cascade = request.Cascade ? " CASCADE" : " RESTRICT";
                    statements.Add($"DROP SCHEMA{ifExists} {qName}{cascade}");
                    break;
                }
                default:
                    throw new DataStudioException(400, "db_operation_invalid", $"不支持的 PostgreSQL Schema 操作: {op}");
            }

            if (statements.Count == 0)
            {
                throw new DataStudioException(400, "db_noop_change", "未提交任何 Schema 变更属性");
            }

            return (statements.ToArray(), execSettings, true);
        }

        if (targetKind == "database")
        {
            var maintenanceDb = string.IsNullOrWhiteSpace(settings.Database) ||
                                string.Equals(settings.Database.Trim(), request.Name.Trim(), StringComparison.Ordinal)
                ? (string.Equals(request.Name.Trim(), "postgres", StringComparison.Ordinal) ? "template1" : "postgres")
                : settings.Database.Trim();
            var execSettings = settings with { Database = maintenanceDb };

            switch (op)
            {
                case "create":
                {
                    var opts = new List<string>();
                    if (!string.IsNullOrWhiteSpace(request.Owner))
                    {
                        opts.Add($"OWNER = {DataStudioDriverHelpers.QuoteDoubleQuote(request.Owner)}");
                    }

                    if (!string.IsNullOrWhiteSpace(request.Charset))
                    {
                        opts.Add($"ENCODING = {SchemaConnectionHelper.QuoteLiteral(DataStudioEngines.Postgres, request.Charset.Trim())}");
                    }

                    if (!string.IsNullOrWhiteSpace(request.Collation))
                    {
                        var lit = SchemaConnectionHelper.QuoteLiteral(DataStudioEngines.Postgres, request.Collation.Trim());
                        opts.Add($"LC_COLLATE = {lit}");
                        opts.Add($"LC_CTYPE = {lit}");
                        opts.Add("TEMPLATE = template0");
                    }

                    var withClause = opts.Count > 0 ? $" WITH {string.Join(' ', opts)}" : string.Empty;
                    statements.Add($"CREATE DATABASE {qName}{withClause}");
                    break;
                }
                case "rename":
                {
                    DataStudioDriverHelpers.ValidateIdentifier(request.NewName);
                    statements.Add($"ALTER DATABASE {qName} RENAME TO {DataStudioDriverHelpers.QuoteDoubleQuote(request.NewName)}");
                    break;
                }
                case "alter":
                {
                    var currentName = request.Name.Trim();
                    if (!string.IsNullOrWhiteSpace(request.NewName) &&
                        !string.Equals(request.NewName.Trim(), currentName, StringComparison.Ordinal))
                    {
                        statements.Add($"ALTER DATABASE {qName} RENAME TO {DataStudioDriverHelpers.QuoteDoubleQuote(request.NewName)}");
                        currentName = request.NewName.Trim();
                    }

                    if (!string.IsNullOrWhiteSpace(request.Owner))
                    {
                        statements.Add(
                            $"ALTER DATABASE {DataStudioDriverHelpers.QuoteDoubleQuote(currentName)} OWNER TO {DataStudioDriverHelpers.QuoteDoubleQuote(request.Owner)}");
                    }

                    break;
                }
                case "drop":
                {
                    var ifExists = request.IfExists ? " IF EXISTS" : string.Empty;
                    var force = request.Cascade ? " WITH (FORCE)" : string.Empty;
                    statements.Add($"DROP DATABASE{ifExists} {qName}{force}");
                    break;
                }
                default:
                    throw new DataStudioException(400, "db_operation_invalid", $"不支持的 PostgreSQL Database 操作: {op}");
            }

            if (statements.Count == 0)
            {
                throw new DataStudioException(400, "db_noop_change", "未提交任何数据库属性修改");
            }

            // PostgreSQL 的 CREATE/DROP DATABASE 严禁在事务块内运行
            return (statements.ToArray(), execSettings, false);
        }

        throw new DataStudioException(400, "db_target_invalid", $"不支持的命名空间目标类型: {targetKind}");
    }

    /// <summary>
    /// 构造 MySQL 数据库的 CREATE, ALTER 字符集排序规则与 DROP 语句
    /// </summary>
    /// <param name="settings">当前连接参数</param>
    /// <param name="request">命名空间请求</param>
    /// <param name="targetKind">目标类别 database 或 schema</param>
    /// <param name="op">操作动作</param>
    /// <returns>DDL 语句数组, 无库级锁定的实例连接参数与事务标志</returns>
    private static (string[] Statements, DataStudioConnectionSettings ExecSettings, bool UseTransaction) BuildMySqlNamespaceDdl(
        DataStudioConnectionSettings settings,
        NamespaceManageRequest request,
        string targetKind,
        string op)
    {
        if (targetKind is not ("database" or "schema"))
        {
            throw new DataStudioException(400, "db_target_invalid", $"不支持的 MySQL 命名空间目标类型: {targetKind}");
        }

        var qName = DataStudioDriverHelpers.QuoteBacktick(request.Name);
        var execSettings = settings with { Database = string.Empty };

        switch (op)
        {
            case "create":
            {
                var charset = string.IsNullOrWhiteSpace(request.Charset)
                    ? "utf8mb4"
                    : SchemaConnectionHelper.SanitizeDataType(request.Charset);
                var collate = string.IsNullOrWhiteSpace(request.Collation)
                    ? string.Empty
                    : $" COLLATE {SchemaConnectionHelper.SanitizeDataType(request.Collation)}";
                return ([$"CREATE DATABASE {qName} CHARACTER SET {charset}{collate}"], execSettings, false);
            }
            case "alter":
            {
                if (!string.IsNullOrWhiteSpace(request.NewName) &&
                    !string.Equals(request.NewName.Trim(), request.Name.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    throw new DataStudioException(400, "db_feature_unsupported", "MySQL 原生不支持直接重命名数据库, 请新建库并使用结构与数据同步迁移");
                }

                var clauses = new List<string>();
                if (!string.IsNullOrWhiteSpace(request.Charset))
                {
                    clauses.Add($"CHARACTER SET {SchemaConnectionHelper.SanitizeDataType(request.Charset)}");
                }

                if (!string.IsNullOrWhiteSpace(request.Collation))
                {
                    clauses.Add($"COLLATE {SchemaConnectionHelper.SanitizeDataType(request.Collation)}");
                }

                if (clauses.Count == 0)
                {
                    throw new DataStudioException(400, "db_noop_change", "请指定要修改的 MySQL 字符集或排序规则");
                }

                return ([$"ALTER DATABASE {qName} {string.Join(' ', clauses)}"], execSettings, false);
            }
            case "rename":
                throw new DataStudioException(400, "db_feature_unsupported", "MySQL 原生不支持 RENAME DATABASE");
            case "drop":
            {
                var ifExists = request.IfExists ? " IF EXISTS" : string.Empty;
                return ([$"DROP DATABASE{ifExists} {qName}"], execSettings, false);
            }
            default:
                throw new DataStudioException(400, "db_operation_invalid", $"不支持的 MySQL 数据库管理操作: {op}");
        }
    }

    /// <summary>
    /// 在只读事务内枚举 PostgreSQL 指定 Schema 的全量丰富对象目录
    /// </summary>
    /// <param name="settings">目标数据库已解析参数</param>
    /// <param name="schema">模式名称</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>富对象目录列表</returns>
    private static async Task<List<CatalogRichObjectItem>> ListPostgresRichObjectsAsync(
        DataStudioConnectionSettings settings,
        string schema,
        CancellationToken ct)
    {
        var items = new List<CatalogRichObjectItem>();
        await using (var source = SchemaConnectionHelper.CreatePostgresSource(settings))
        {
            await using (var conn = await source.OpenConnectionAsync(ct))
            {
                await using (var tx = await conn.BeginTransactionAsync(ct))
                {
                    try
                    {
                        await using (var roCmd = conn.CreateCommand())
                        {
                            roCmd.Transaction = tx;
                            roCmd.CommandText = "SET TRANSACTION READ ONLY;";
                            await roCmd.ExecuteNonQueryAsync(ct);
                        }

                        await using (var cmd = conn.CreateCommand())
                        {
                            cmd.Transaction = tx;
                            cmd.CommandText = """
                                              SELECT c.relname AS obj_name,
                                                     CASE c.relkind
                                                         WHEN 'r' THEN 'table'
                                                         WHEN 'p' THEN 'table'
                                                         WHEN 'f' THEN 'table'
                                                         WHEN 'v' THEN 'view'
                                                         WHEN 'm' THEN 'materializedView'
                                                         WHEN 'S' THEN 'sequence'
                                                         WHEN 'i' THEN 'index'
                                                         WHEN 'I' THEN 'index'
                                                         ELSE 'table'
                                                     END AS obj_kind,
                                                     obj_description(c.oid, 'pg_class') AS obj_comment,
                                                     CASE WHEN c.relkind IN ('r', 'p') AND c.reltuples >= 0
                                                          THEN CAST(c.reltuples AS bigint)
                                                          ELSE NULL
                                                     END AS est_rows,
                                                     pt.relname AS parent_table,
                                                     NULL::text AS sig_text,
                                                     NULL::text AS ret_type
                                              FROM pg_catalog.pg_class c
                                              JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                                              LEFT JOIN pg_catalog.pg_index ix ON ix.indexrelid = c.oid
                                              LEFT JOIN pg_catalog.pg_class pt ON pt.oid = ix.indrelid
                                              WHERE n.nspname = @schema
                                                AND c.relkind IN ('r', 'p', 'f', 'v', 'm', 'S', 'i', 'I')
                                                AND NOT c.relispartition
                                              UNION ALL
                                              SELECT p.proname AS obj_name,
                                                     CASE WHEN p.prokind = 'p' THEN 'procedure' ELSE 'function' END AS obj_kind,
                                                     obj_description(p.oid, 'pg_proc') AS obj_comment,
                                                     NULL::bigint AS est_rows,
                                                     NULL::text AS parent_table,
                                                     pg_catalog.pg_get_function_identity_arguments(p.oid) AS sig_text,
                                                     CASE WHEN p.prokind = 'p' THEN NULL
                                                          ELSE pg_catalog.pg_get_function_result(p.oid)
                                                     END AS ret_type
                                              FROM pg_catalog.pg_proc p
                                              JOIN pg_catalog.pg_namespace n ON n.oid = p.pronamespace
                                              WHERE n.nspname = @schema
                                                AND p.prokind IN ('f', 'p')
                                              UNION ALL
                                              SELECT t.typname AS obj_name,
                                                     'type' AS obj_kind,
                                                     obj_description(t.oid, 'pg_type') AS obj_comment,
                                                     NULL::bigint AS est_rows,
                                                     NULL::text AS parent_table,
                                                     NULL::text AS sig_text,
                                                     CASE t.typtype
                                                         WHEN 'e' THEN 'enum'
                                                         WHEN 'c' THEN 'composite'
                                                         WHEN 'd' THEN 'domain'
                                                         ELSE t.typtype::text
                                                     END AS ret_type
                                              FROM pg_catalog.pg_type t
                                              JOIN pg_catalog.pg_namespace n ON n.oid = t.typnamespace
                                              LEFT JOIN pg_catalog.pg_class tc ON tc.oid = t.typrelid
                                              WHERE n.nspname = @schema
                                                AND (t.typtype IN ('e', 'd') OR (t.typtype = 'c' AND tc.relkind = 'c'))
                                              UNION ALL
                                              SELECT tg.tgname AS obj_name,
                                                     'trigger' AS obj_kind,
                                                     obj_description(tg.oid, 'pg_trigger') AS obj_comment,
                                                     NULL::bigint AS est_rows,
                                                     tbl.relname AS parent_table,
                                                     NULL::text AS sig_text,
                                                     NULL::text AS ret_type
                                              FROM pg_catalog.pg_trigger tg
                                              JOIN pg_catalog.pg_class tbl ON tbl.oid = tg.tgrelid
                                              JOIN pg_catalog.pg_namespace n ON n.oid = tbl.relnamespace
                                              WHERE n.nspname = @schema
                                                AND NOT tg.tgisinternal
                                              ORDER BY 2, 1;
                                              """;
                            DataStudioDriverHelpers.AddParameter(cmd, "@schema", schema);
                            await using (var reader = await cmd.ExecuteReaderAsync(ct))
                            {
                                while (await reader.ReadAsync(ct))
                                {
                                    var sigVal = reader.IsDBNull(5) ? null : reader.GetString(5);
                                    items.Add(new CatalogRichObjectItem(
                                        Name: reader.GetString(0),
                                        Schema: schema,
                                        Kind: reader.GetString(1),
                                        Database: settings.Database,
                                        Comment: reader.IsDBNull(2) ? null : reader.GetString(2),
                                        EstimatedRows: reader.IsDBNull(3) ? null : reader.GetInt64(3),
                                        TableName: reader.IsDBNull(4) ? null : reader.GetString(4),
                                        Signature: sigVal,
                                        ArgumentSignature: sigVal,
                                        ReturnType: reader.IsDBNull(6) ? null : reader.GetString(6)));
                                }
                            }
                        }

                        return items;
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
    /// 在只读事务内枚举 MySQL 指定数据库的全量丰富对象目录 (含定时事件与例程参数签名)
    /// </summary>
    /// <param name="settings">目标数据库参数</param>
    /// <param name="database">数据库名称</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>富对象目录列表</returns>
    private static async Task<List<CatalogRichObjectItem>> ListMySqlRichObjectsAsync(
        DataStudioConnectionSettings settings,
        string database,
        CancellationToken ct)
    {
        var items = new List<CatalogRichObjectItem>();
        await using (var conn = await SchemaConnectionHelper.OpenMySqlConnectionAsync(settings, 30, ct))
        {
            await using (var roCmd = conn.CreateCommand())
            {
                roCmd.CommandText = "START TRANSACTION READ ONLY;";
                await roCmd.ExecuteNonQueryAsync(ct);
            }

            try
            {
                // 预先聚合函数与存储过程参数签名摘要
                var routineSigs = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                await using (var paramCmd = conn.CreateCommand())
                {
                    paramCmd.CommandText = """
                                           SELECT SPECIFIC_NAME,
                                                  ROUTINE_TYPE,
                                                  PARAMETER_MODE,
                                                  PARAMETER_NAME,
                                                  DTD_IDENTIFIER
                                           FROM information_schema.PARAMETERS
                                           WHERE SPECIFIC_SCHEMA = @db
                                             AND ORDINAL_POSITION > 0
                                           ORDER BY SPECIFIC_NAME, ORDINAL_POSITION;
                                           """;
                    DataStudioDriverHelpers.AddParameter(paramCmd, "@db", database);
                    await using (var reader = await paramCmd.ExecuteReaderAsync(ct))
                    {
                        while (await reader.ReadAsync(ct))
                        {
                            var rName = reader.GetString(0);
                            var rType = reader.GetString(1);
                            var key = $"{rType}:{rName}";
                            if (!routineSigs.TryGetValue(key, out var list))
                            {
                                list = new List<string>();
                                routineSigs[key] = list;
                            }

                            var mode = reader.IsDBNull(2) ? "IN" : reader.GetString(2);
                            var pName = reader.IsDBNull(3) ? string.Empty : reader.GetString(3);
                            var dtd = reader.IsDBNull(4) ? string.Empty : reader.GetString(4);
                            list.Add(mode == "IN" ? $"{pName} {dtd}".Trim() : $"{mode} {pName} {dtd}".Trim());
                        }
                    }
                }

                await using (var tblCmd = conn.CreateCommand())
                {
                    tblCmd.CommandText = """
                                         SELECT TABLE_NAME,
                                                CASE WHEN TABLE_TYPE = 'VIEW' THEN 'view' ELSE 'table' END AS obj_kind,
                                                TABLE_COMMENT,
                                                TABLE_ROWS,
                                                ENGINE,
                                                UPDATE_TIME
                                         FROM information_schema.TABLES
                                         WHERE TABLE_SCHEMA = @db
                                         ORDER BY obj_kind, TABLE_NAME;
                                         """;
                    DataStudioDriverHelpers.AddParameter(tblCmd, "@db", database);
                    await using (var reader = await tblCmd.ExecuteReaderAsync(ct))
                    {
                        while (await reader.ReadAsync(ct))
                        {
                            var comment = reader.IsDBNull(2) || string.IsNullOrWhiteSpace(reader.GetString(2))
                                ? null
                                : reader.GetString(2);
                            long? rows = reader.IsDBNull(3)
                                ? null
                                : Convert.ToInt64(reader.GetValue(3), CultureInfo.InvariantCulture);
                            var engineName = reader.IsDBNull(4) ? null : reader.GetString(4);
                            var updated = reader.IsDBNull(5)
                                ? null
                                : Convert.ToString(reader.GetValue(5), CultureInfo.InvariantCulture);
                            items.Add(new CatalogRichObjectItem(
                                Name: reader.GetString(0),
                                Schema: database,
                                Kind: reader.GetString(1),
                                Comment: comment,
                                EstimatedRows: rows,
                                EngineName: engineName,
                                UpdatedAt: updated));
                        }
                    }
                }

                await using (var rtCmd = conn.CreateCommand())
                {
                    rtCmd.CommandText = """
                                        SELECT ROUTINE_NAME,
                                               ROUTINE_TYPE,
                                               ROUTINE_COMMENT,
                                               DTD_IDENTIFIER
                                        FROM information_schema.ROUTINES
                                        WHERE ROUTINE_SCHEMA = @db
                                        ORDER BY ROUTINE_TYPE, ROUTINE_NAME;
                                        """;
                    DataStudioDriverHelpers.AddParameter(rtCmd, "@db", database);
                    await using (var reader = await rtCmd.ExecuteReaderAsync(ct))
                    {
                        while (await reader.ReadAsync(ct))
                        {
                            var rName = reader.GetString(0);
                            var rType = reader.GetString(1);
                            var kind = string.Equals(rType, "PROCEDURE", StringComparison.OrdinalIgnoreCase)
                                ? "procedure"
                                : "function";
                            routineSigs.TryGetValue($"{rType}:{rName}", out var sigParts);
                            var sig = sigParts is { Count: > 0 } ? string.Join(", ", sigParts) : string.Empty;
                            items.Add(new CatalogRichObjectItem(
                                Name: rName,
                                Schema: database,
                                Kind: kind,
                                Database: database,
                                Comment: reader.IsDBNull(2) || string.IsNullOrWhiteSpace(reader.GetString(2)) ? null : reader.GetString(2),
                                Signature: sig,
                                ArgumentSignature: sig,
                                ReturnType: reader.IsDBNull(3) ? null : reader.GetString(3)));
                        }
                    }
                }

                await using (var evCmd = conn.CreateCommand())
                {
                    evCmd.CommandText = """
                                        SELECT EVENT_NAME,
                                               EVENT_COMMENT,
                                               EVENT_TYPE,
                                               EXECUTE_AT,
                                               INTERVAL_VALUE,
                                               INTERVAL_FIELD,
                                               STATUS
                                        FROM information_schema.EVENTS
                                        WHERE EVENT_SCHEMA = @db
                                        ORDER BY EVENT_NAME;
                                        """;
                    DataStudioDriverHelpers.AddParameter(evCmd, "@db", database);
                    await using (var reader = await evCmd.ExecuteReaderAsync(ct))
                    {
                        while (await reader.ReadAsync(ct))
                        {
                            var evType = reader.IsDBNull(2) ? "RECURRING" : reader.GetString(2);
                            var schedule = string.Equals(evType, "ONE TIME", StringComparison.OrdinalIgnoreCase)
                                ? $"AT {Convert.ToString(reader.GetValue(3), CultureInfo.InvariantCulture)}"
                                : $"EVERY {Convert.ToString(reader.GetValue(4), CultureInfo.InvariantCulture)} {Convert.ToString(reader.GetValue(5), CultureInfo.InvariantCulture)}";
                            var status = reader.IsDBNull(6) ? string.Empty : reader.GetString(6);
                            items.Add(new CatalogRichObjectItem(
                                Name: reader.GetString(0),
                                Schema: database,
                                Kind: "event",
                                Comment: reader.IsDBNull(1) || string.IsNullOrWhiteSpace(reader.GetString(1)) ? null : reader.GetString(1),
                                Signature: status,
                                ReturnType: schedule.Trim()));
                        }
                    }
                }

                await using (var idxCmd = conn.CreateCommand())
                {
                    idxCmd.CommandText = """
                                         SELECT INDEX_NAME,
                                                TABLE_NAME,
                                                MAX(INDEX_COMMENT)
                                         FROM information_schema.STATISTICS
                                         WHERE TABLE_SCHEMA = @db
                                           AND INDEX_NAME <> 'PRIMARY'
                                         GROUP BY TABLE_NAME, INDEX_NAME
                                         ORDER BY TABLE_NAME, INDEX_NAME;
                                         """;
                    DataStudioDriverHelpers.AddParameter(idxCmd, "@db", database);
                    await using (var reader = await idxCmd.ExecuteReaderAsync(ct))
                    {
                        while (await reader.ReadAsync(ct))
                        {
                            items.Add(new CatalogRichObjectItem(
                                Name: reader.GetString(0),
                                Schema: database,
                                Kind: "index",
                                Comment: reader.IsDBNull(2) || string.IsNullOrWhiteSpace(reader.GetString(2)) ? null : reader.GetString(2),
                                TableName: reader.GetString(1)));
                        }
                    }
                }

                await using (var tgCmd = conn.CreateCommand())
                {
                    tgCmd.CommandText = """
                                        SELECT TRIGGER_NAME,
                                               EVENT_OBJECT_TABLE,
                                               ACTION_TIMING,
                                               EVENT_MANIPULATION
                                        FROM information_schema.TRIGGERS
                                        WHERE TRIGGER_SCHEMA = @db
                                        ORDER BY TRIGGER_NAME;
                                        """;
                    DataStudioDriverHelpers.AddParameter(tgCmd, "@db", database);
                    await using (var reader = await tgCmd.ExecuteReaderAsync(ct))
                    {
                        while (await reader.ReadAsync(ct))
                        {
                            items.Add(new CatalogRichObjectItem(
                                Name: reader.GetString(0),
                                Schema: database,
                                Kind: "trigger",
                                TableName: reader.GetString(1),
                                ReturnType: $"{reader.GetString(2)} {reader.GetString(3)}"));
                        }
                    }
                }

                return items;
            }
            finally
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

    /// <summary>
    /// 枚举 SQLite 数据库文件中的表, 视图, 索引与触发器并提取行注释及估算行数
    /// </summary>
    /// <param name="settings">SQLite 连接参数</param>
    /// <param name="schema">模式名默认 main</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>富对象目录列表</returns>
    private static async Task<List<CatalogRichObjectItem>> ListSqliteRichObjectsAsync(
        DataStudioConnectionSettings settings,
        string schema,
        CancellationToken ct)
    {
        var fileInfo = SqliteFileProbe.Inspect(settings.SqliteFilePath);
        if (fileInfo.SizeBytes == 0)
        {
            return [];
        }

        var rawRows = new List<(string Name, string Kind, string TableName, string? Sql)>();
        await using (var conn = await SchemaConnectionHelper.OpenSqliteConnectionAsync(settings, readOnly: true, 15, ct))
        {
            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = """
                                  SELECT name, type, tbl_name, sql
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
                await using (var reader = await cmd.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        rawRows.Add((
                            reader.GetString(0),
                            reader.GetString(1).ToLowerInvariant(),
                            reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                            reader.IsDBNull(3) ? null : reader.GetString(3)));
                    }
                }
            }

            var items = new List<CatalogRichObjectItem>(rawRows.Count);
            foreach (var row in rawRows)
            {
                long? estRows = null;
                if (row.Kind == "table" && fileInfo.SizeBytes <= SqliteEagerRowCountLimitBytes)
                {
                    estRows = await TryCountSqliteRowsAsync(conn, row.Name, ct);
                }

                items.Add(new CatalogRichObjectItem(
                    Name: row.Name,
                    Schema: schema,
                    Kind: row.Kind,
                    Comment: SqliteDdlParser.ExtractObjectComment(row.Sql),
                    EstimatedRows: estRows,
                    TableName: row.Kind is "index" or "trigger" ? row.TableName : null));
            }

            return items;
        }
    }

    /// <summary>
    /// 在短超时保护下统计 SQLite 小表行数, 异常时返回空值
    /// </summary>
    /// <param name="connection">只读 SQLite 连接</param>
    /// <param name="tableName">表名</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>记录数或空值</returns>
    private static async Task<long?> TryCountSqliteRowsAsync(SqliteConnection connection, string tableName, CancellationToken ct)
    {
        try
        {
            await using (var cmd = connection.CreateCommand())
            {
                cmd.CommandTimeout = 3;
                cmd.CommandText = $"SELECT COUNT(*) FROM {DataStudioDriverHelpers.QuoteDoubleQuote(tableName)};";
                var val = await cmd.ExecuteScalarAsync(ct);
                return val is null or DBNull ? null : Convert.ToInt64(val, CultureInfo.InvariantCulture);
            }
        }
        catch (SqliteException)
        {
            return null;
        }
    }

    /// <summary>
    /// 完整内省 PostgreSQL 单表的全量设计 AST (含排除约束, 重写规则, 分区与表空间选项)
    /// </summary>
    /// <param name="settings">目标数据库参数</param>
    /// <param name="database">数据库名称</param>
    /// <param name="schema">模式名称</param>
    /// <param name="table">目标表名</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>PostgreSQL 表设计 AST</returns>
    private static async Task<TableDesignAst> InspectPostgresTableAstAsync(
        DataStudioConnectionSettings settings,
        string database,
        string schema,
        string table,
        CancellationToken ct)
    {
        await using (var source = SchemaConnectionHelper.CreatePostgresSource(settings))
        {
            await using (var conn = await source.OpenConnectionAsync(ct))
            {
                await using (var tx = await conn.BeginTransactionAsync(ct))
                {
                    try
                    {
                        await using (var roCmd = conn.CreateCommand())
                        {
                            roCmd.Transaction = tx;
                            roCmd.CommandText = "SET TRANSACTION READ ONLY;";
                            await roCmd.ExecuteNonQueryAsync(ct);
                        }

                        var relKind = 'r';
                        var unlogged = false;
                        string? tablespace = null;
                        string? tableComment = null;
                        string? partStrat = null;
                        string? partKey = null;

                        await using (var metaCmd = conn.CreateCommand())
                        {
                            metaCmd.Transaction = tx;
                            metaCmd.CommandText = """
                                                  SELECT c.relkind::text,
                                                         c.relpersistence::text,
                                                         ts.spcname,
                                                         obj_description(c.oid, 'pg_class'),
                                                         pt.partstrat::text,
                                                         CASE WHEN c.relkind = 'p' THEN pg_catalog.pg_get_partkeydef(c.oid) ELSE NULL END
                                                  FROM pg_catalog.pg_class c
                                                  JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                                                  LEFT JOIN pg_catalog.pg_tablespace ts ON ts.oid = c.reltablespace
                                                  LEFT JOIN pg_catalog.pg_partitioned_table pt ON pt.partrelid = c.oid
                                                  WHERE n.nspname = @schema
                                                    AND c.relname = @table
                                                    AND c.relkind IN ('r', 'p', 'f');
                                                  """;
                            DataStudioDriverHelpers.AddParameter(metaCmd, "@schema", schema);
                            DataStudioDriverHelpers.AddParameter(metaCmd, "@table", table);
                            await using (var reader = await metaCmd.ExecuteReaderAsync(ct))
                            {
                                if (!await reader.ReadAsync(ct))
                                {
                                    throw new DataStudioException(404, "db_table_not_found", $"未找到 PostgreSQL 数据表: {schema}.{table}");
                                }

                                relKind = reader.GetString(0)[0];
                                unlogged = reader.GetString(1) == "u";
                                tablespace = reader.IsDBNull(2) ? null : reader.GetString(2);
                                tableComment = reader.IsDBNull(3) ? null : reader.GetString(3);
                                if (!reader.IsDBNull(4))
                                {
                                    partStrat = reader.GetString(4) switch
                                    {
                                        "r" => "RANGE",
                                        "l" => "LIST",
                                        "h" => "HASH",
                                        var other => other,
                                    };
                                }

                                partKey = reader.IsDBNull(5) ? null : reader.GetString(5);
                            }
                        }

                        // 查询主键列及其联合主键序号 (1-based)
                        var pkOrders = new Dictionary<short, int>();
                        await using (var pkCmd = conn.CreateCommand())
                        {
                            pkCmd.Transaction = tx;
                            pkCmd.CommandText = """
                                                SELECT k.attnum::smallint, k.ord::int
                                                FROM pg_catalog.pg_class c
                                                JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                                                JOIN pg_catalog.pg_index ix ON ix.indrelid = c.oid AND ix.indisprimary
                                                CROSS JOIN LATERAL unnest(ix.indkey) WITH ORDINALITY AS k(attnum, ord)
                                                WHERE n.nspname = @schema AND c.relname = @table;
                                                """;
                            DataStudioDriverHelpers.AddParameter(pkCmd, "@schema", schema);
                            DataStudioDriverHelpers.AddParameter(pkCmd, "@table", table);
                            await using (var reader = await pkCmd.ExecuteReaderAsync(ct))
                            {
                                while (await reader.ReadAsync(ct))
                                {
                                    pkOrders[reader.GetInt16(0)] = reader.GetInt32(1);
                                }
                            }
                        }

                        var attNameByNum = new Dictionary<short, string>();
                        var columns = new List<TableColumnDesign>();
                        await using (var colCmd = conn.CreateCommand())
                        {
                            colCmd.Transaction = tx;
                            colCmd.CommandText = """
                                                 SELECT a.attnum,
                                                        a.attname,
                                                        pg_catalog.format_type(a.atttypid, a.atttypmod) AS formatted_type,
                                                        a.attndims,
                                                        NOT a.attnotnull AS is_nullable,
                                                        a.attidentity::text,
                                                        a.attgenerated::text,
                                                        pg_catalog.pg_get_expr(d.adbin, d.adrelid) AS default_expr,
                                                        col_description(c.oid, a.attnum) AS col_comment,
                                                        CASE WHEN coll.collname IS NOT NULL AND coll.collname <> 'default'
                                                             THEN coll.collname
                                                             ELSE NULL
                                                        END AS coll_name
                                                 FROM pg_catalog.pg_class c
                                                 JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                                                 JOIN pg_catalog.pg_attribute a ON a.attrelid = c.oid
                                                 LEFT JOIN pg_catalog.pg_attrdef d ON d.adrelid = c.oid AND d.adnum = a.attnum
                                                 LEFT JOIN pg_catalog.pg_collation coll ON coll.oid = a.attcollation
                                                 WHERE n.nspname = @schema
                                                   AND c.relname = @table
                                                   AND a.attnum > 0
                                                   AND NOT a.attisdropped
                                                 ORDER BY a.attnum;
                                                 """;
                            DataStudioDriverHelpers.AddParameter(colCmd, "@schema", schema);
                            DataStudioDriverHelpers.AddParameter(colCmd, "@table", table);
                            await using (var reader = await colCmd.ExecuteReaderAsync(ct))
                            {
                                while (await reader.ReadAsync(ct))
                                {
                                    var attNum = reader.GetInt16(0);
                                    var colName = reader.GetString(1);
                                    attNameByNum[attNum] = colName;
                                    var formattedType = reader.GetString(2);
                                    var attDims = reader.GetInt32(3);
                                    var isNullable = reader.GetBoolean(4);
                                    var identityFlag = reader.IsDBNull(5) ? string.Empty : reader.GetString(5);
                                    var genFlag = reader.IsDBNull(6) ? string.Empty : reader.GetString(6);
                                    var defaultExpr = reader.IsDBNull(7) ? null : reader.GetString(7);
                                    var colComment = reader.IsDBNull(8) ? null : reader.GetString(8);
                                    var collName = reader.IsDBNull(9) ? null : reader.GetString(9);

                                    var (baseType, len, scale, parsedDims) = SchemaConnectionHelper.ParseDeclaredType(formattedType);
                                    var arrayDims = Math.Max(attDims, parsedDims);
                                    var isGenerated = genFlag == "s";
                                    var isSerialDefault = !isGenerated &&
                                        defaultExpr is not null &&
                                        defaultExpr.StartsWith("nextval(", StringComparison.OrdinalIgnoreCase);
                                    var isIdentity = identityFlag is "a" or "d";
                                    var identityMode = identityFlag == "a" ? "ALWAYS" : identityFlag == "d" ? "BY DEFAULT" : null;

                                    columns.Add(new TableColumnDesign(
                                        Name: colName,
                                        OriginalName: colName,
                                        Id: colName,
                                        DataType: baseType,
                                        Length: len,
                                        Scale: scale,
                                        Nullable: isNullable,
                                        NotNull: !isNullable,
                                        PrimaryKeyOrder: pkOrders.TryGetValue(attNum, out var pkOrd) ? pkOrd : null,
                                        AutoIncrement: isIdentity || isSerialDefault,
                                        IdentityMode: identityMode,
                                        IsGenerated: isGenerated,
                                        GeneratedKind: isGenerated ? "STORED" : null,
                                        GeneratedExpression: isGenerated ? defaultExpr : null,
                                        Collation: collName,
                                        ArrayDimensions: arrayDims,
                                        DefaultValue: isGenerated || isSerialDefault ? null : defaultExpr,
                                        Comment: colComment));
                                }
                            }
                        }

                        var uniqueKeys = new List<TableUniqueKeyDesign>();
                        var checks = new List<TableCheckDesign>();
                        var foreignKeys = new List<TableForeignKeyDesign>();
                        var excludes = new List<TableExcludeDesign>();

                        await using (var conCmd = conn.CreateCommand())
                        {
                            conCmd.Transaction = tx;
                            conCmd.CommandText = """
                                                 SELECT con.conname,
                                                        con.contype::text,
                                                        pg_catalog.pg_get_constraintdef(con.oid, true) AS con_def,
                                                        con.conkey,
                                                        fn.nspname AS ref_schema,
                                                        fc.relname AS ref_table,
                                                        ARRAY(
                                                            SELECT fa.attname
                                                            FROM unnest(con.confkey) WITH ORDINALITY AS fk(attnum, ord)
                                                            JOIN pg_catalog.pg_attribute fa ON fa.attrelid = con.confrelid AND fa.attnum = fk.attnum
                                                            ORDER BY fk.ord
                                                        ) AS ref_cols,
                                                        con.confdeltype::text,
                                                        con.confupdtype::text,
                                                        con.condeferrable,
                                                        con.condeferred,
                                                        con.connoinherit,
                                                        NOT con.convalidated AS not_valid
                                                 FROM pg_catalog.pg_class c
                                                 JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                                                 JOIN pg_catalog.pg_constraint con ON con.conrelid = c.oid
                                                 LEFT JOIN pg_catalog.pg_class fc ON fc.oid = con.confrelid
                                                 LEFT JOIN pg_catalog.pg_namespace fn ON fn.oid = fc.relnamespace
                                                 WHERE n.nspname = @schema
                                                   AND c.relname = @table
                                                   AND con.contype IN ('u', 'c', 'f', 'x')
                                                 ORDER BY con.conname;
                                                 """;
                            DataStudioDriverHelpers.AddParameter(conCmd, "@schema", schema);
                            DataStudioDriverHelpers.AddParameter(conCmd, "@table", table);
                            await using (var reader = await conCmd.ExecuteReaderAsync(ct))
                            {
                                while (await reader.ReadAsync(ct))
                                {
                                    var conName = reader.GetString(0);
                                    var conType = reader.GetString(1);
                                    var conDef = reader.GetString(2);
                                    var conKeys = reader.IsDBNull(3) ? [] : reader.GetFieldValue<short[]>(3);
                                    var localCols = conKeys
                                        .Select(k => attNameByNum.TryGetValue(k, out var nm) ? nm : string.Empty)
                                        .Where(static s => s.Length > 0)
                                        .ToArray();

                                    if (conType == "u")
                                    {
                                        uniqueKeys.Add(new TableUniqueKeyDesign(conName, localCols, OriginalName: conName));
                                    }
                                    else if (conType == "c")
                                    {
                                        var expr = UnwrapPgCheckExpression(conDef);
                                        checks.Add(new TableCheckDesign(
                                            conName,
                                            expr,
                                            OriginalName: conName,
                                            NoInherit: reader.GetBoolean(11),
                                            NotValid: reader.GetBoolean(12)));
                                    }
                                    else if (conType == "f")
                                    {
                                        var refSchema = reader.IsDBNull(4) ? schema : reader.GetString(4);
                                        var refTable = reader.IsDBNull(5) ? string.Empty : reader.GetString(5);
                                        var refCols = reader.IsDBNull(6) ? [] : reader.GetFieldValue<string[]>(6);
                                        foreignKeys.Add(new TableForeignKeyDesign(
                                            Name: conName,
                                            OriginalName: conName,
                                            Columns: localCols,
                                            ReferencedSchema: refSchema,
                                            ReferencedTable: refTable,
                                            ReferencedColumns: refCols,
                                            OnDelete: MapPgFkAction(reader.IsDBNull(7) ? "a" : reader.GetString(7)),
                                            OnUpdate: MapPgFkAction(reader.IsDBNull(8) ? "a" : reader.GetString(8)),
                                            Deferrable: reader.GetBoolean(9),
                                            InitiallyDeferred: reader.GetBoolean(10)));
                                    }
                                    else if (conType == "x")
                                    {
                                        excludes.Add(ParsePgExcludeConstraint(conName, conDef));
                                    }
                                }
                            }
                        }

                        var indexes = new List<TableIndexDesign>();
                        await using (var idxCmd = conn.CreateCommand())
                        {
                            idxCmd.Transaction = tx;
                            idxCmd.CommandText = """
                                                 SELECT ic.relname AS index_name,
                                                        ix.indisunique AS is_unique,
                                                        UPPER(am.amname) AS method_name,
                                                        ARRAY(
                                                            SELECT pg_catalog.pg_get_indexdef(ix.indexrelid, k + 1, true)
                                                            FROM generate_subscripts(ix.indkey, 1) AS k
                                                            ORDER BY k
                                                        ) AS col_exprs,
                                                        ARRAY(
                                                            SELECT ix.indoption[k]::int
                                                            FROM generate_subscripts(ix.indkey, 1) AS k
                                                            ORDER BY k
                                                        ) AS col_opts,
                                                        pg_catalog.pg_get_expr(ix.indpred, ix.indrelid) AS where_expr,
                                                        obj_description(ic.oid, 'pg_class') AS idx_comment
                                                 FROM pg_catalog.pg_class t
                                                 JOIN pg_catalog.pg_namespace n ON n.oid = t.relnamespace
                                                 JOIN pg_catalog.pg_index ix ON ix.indrelid = t.oid
                                                 JOIN pg_catalog.pg_class ic ON ic.oid = ix.indexrelid
                                                 JOIN pg_catalog.pg_am am ON am.oid = ic.relam
                                                 WHERE n.nspname = @schema
                                                   AND t.relname = @table
                                                   AND NOT ix.indisprimary
                                                   AND NOT EXISTS (
                                                       SELECT 1 FROM pg_catalog.pg_constraint con WHERE con.conindid = ix.indexrelid
                                                   )
                                                 ORDER BY ic.relname;
                                                 """;
                            DataStudioDriverHelpers.AddParameter(idxCmd, "@schema", schema);
                            DataStudioDriverHelpers.AddParameter(idxCmd, "@table", table);
                            await using (var reader = await idxCmd.ExecuteReaderAsync(ct))
                            {
                                while (await reader.ReadAsync(ct))
                                {
                                    var idxName = reader.GetString(0);
                                    var isUnique = reader.GetBoolean(1);
                                    var method = reader.GetString(2);
                                    var colExprs = reader.IsDBNull(3) ? [] : reader.GetFieldValue<string[]>(3);
                                    var colOpts = reader.IsDBNull(4) ? [] : reader.GetFieldValue<int[]>(4);
                                    var whereExpr = reader.IsDBNull(5) ? null : reader.GetString(5);
                                    var idxComment = reader.IsDBNull(6) ? null : reader.GetString(6);

                                    var idxCols = new TableIndexColumnDesign[colExprs.Length];
                                    for (var i = 0; i < colExprs.Length; i++)
                                    {
                                        var opt = i < colOpts.Length ? colOpts[i] : 0;
                                        var isDesc = (opt & 1) != 0;
                                        var rawCol = UnquotePgIndexColumn(colExprs[i]);
                                        var dirStr = isDesc ? "DESC" : "ASC";
                                        idxCols[i] = new TableIndexColumnDesign(
                                            Column: rawCol,
                                            ColumnName: rawCol,
                                            Direction: dirStr,
                                            SortOrder: dirStr);
                                    }

                                    indexes.Add(new TableIndexDesign(
                                        Name: idxName,
                                        OriginalName: idxName,
                                        Columns: idxCols,
                                        Unique: isUnique,
                                        Method: method,
                                        WhereClause: whereExpr,
                                        Comment: idxComment));
                                }
                            }
                        }

                        var rules = new List<TableRuleDesign>();
                        await using (var ruleCmd = conn.CreateCommand())
                        {
                            ruleCmd.Transaction = tx;
                            ruleCmd.CommandText = """
                                                  SELECT rw.rulename,
                                                         rw.ev_type::text,
                                                         rw.is_instead,
                                                         pg_catalog.pg_get_ruledef(rw.oid, true)
                                                  FROM pg_catalog.pg_rewrite rw
                                                  JOIN pg_catalog.pg_class c ON c.oid = rw.ev_class
                                                  JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                                                  WHERE n.nspname = @schema
                                                    AND c.relname = @table
                                                    AND rw.rulename <> '_RETURN'
                                                  ORDER BY rw.rulename;
                                                  """;
                            DataStudioDriverHelpers.AddParameter(ruleCmd, "@schema", schema);
                            DataStudioDriverHelpers.AddParameter(ruleCmd, "@table", table);
                            await using (var reader = await ruleCmd.ExecuteReaderAsync(ct))
                            {
                                while (await reader.ReadAsync(ct))
                                {
                                    var rName = reader.GetString(0);
                                    var evCode = reader.GetString(1);
                                    var isInstead = reader.GetBoolean(2);
                                    var def = reader.GetString(3);
                                    var evName = evCode switch
                                    {
                                        "1" => "SELECT",
                                        "2" => "UPDATE",
                                        "3" => "INSERT",
                                        "4" => "DELETE",
                                        _ => "SELECT",
                                    };
                                    var (whereClause, cmdText) = ExtractPgRuleBody(def);
                                    rules.Add(new TableRuleDesign(
                                        Name: rName,
                                        OriginalName: rName,
                                        Event: evName,
                                        Command: cmdText,
                                        CommandsSql: cmdText,
                                        DoInstead: isInstead,
                                        WhereClause: whereClause,
                                        Definition: def));
                                }
                            }
                        }

                        var triggers = new List<TableTriggerDesign>();
                        await using (var tgCmd = conn.CreateCommand())
                        {
                            tgCmd.Transaction = tx;
                            tgCmd.CommandText = """
                                                SELECT tg.tgname,
                                                       tg.tgtype::int,
                                                       tg.tgenabled::text,
                                                       pn.nspname AS fn_schema,
                                                       p.proname AS fn_name,
                                                       pg_catalog.pg_get_triggerdef(tg.oid, true) AS tg_def
                                                FROM pg_catalog.pg_trigger tg
                                                JOIN pg_catalog.pg_class c ON c.oid = tg.tgrelid
                                                JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                                                JOIN pg_catalog.pg_proc p ON p.oid = tg.tgfoid
                                                JOIN pg_catalog.pg_namespace pn ON pn.oid = p.pronamespace
                                                WHERE n.nspname = @schema
                                                  AND c.relname = @table
                                                  AND NOT tg.tgisinternal
                                                ORDER BY tg.tgname;
                                                """;
                            DataStudioDriverHelpers.AddParameter(tgCmd, "@schema", schema);
                            DataStudioDriverHelpers.AddParameter(tgCmd, "@table", table);
                            await using (var reader = await tgCmd.ExecuteReaderAsync(ct))
                            {
                                while (await reader.ReadAsync(ct))
                                {
                                    var tgName = reader.GetString(0);
                                    var tgType = reader.GetInt32(1);
                                    var enabled = reader.GetString(2) != "D";
                                    var fnSchema = reader.GetString(3);
                                    var fnName = reader.GetString(4);
                                    var tgDef = reader.GetString(5);

                                    var timing = (tgType & 2) != 0
                                        ? "BEFORE"
                                        : (tgType & 64) != 0
                                            ? "INSTEAD OF"
                                            : "AFTER";
                                    var events = new List<string>();
                                    if ((tgType & 4) != 0)
                                    {
                                        events.Add("INSERT");
                                    }

                                    if ((tgType & 8) != 0)
                                    {
                                        events.Add("DELETE");
                                    }

                                    if ((tgType & 16) != 0)
                                    {
                                        events.Add("UPDATE");
                                    }

                                    if ((tgType & 32) != 0)
                                    {
                                        events.Add("TRUNCATE");
                                    }

                                    var forEach = (tgType & 1) != 0 ? "ROW" : "STATEMENT";
                                    var execBody = $"EXECUTE FUNCTION {DataStudioDriverHelpers.QuoteDoubleQuote(fnSchema)}.{DataStudioDriverHelpers.QuoteDoubleQuote(fnName)}()";
                                    triggers.Add(new TableTriggerDesign(
                                        Name: tgName,
                                        OriginalName: tgName,
                                        Timing: timing,
                                        Events: events.ToArray(),
                                        Body: execBody,
                                        BodySql: execBody,
                                        ForEach: forEach,
                                        Level: forEach,
                                        FunctionSchema: fnSchema,
                                        FunctionName: fnName,
                                        Enabled: enabled,
                                        Definition: tgDef));
                                }
                            }
                        }

                        var partitions = new List<TablePartitionItemDesign>();
                        if (relKind == 'p')
                        {
                            await using (var partCmd = conn.CreateCommand())
                            {
                                partCmd.Transaction = tx;
                                partCmd.CommandText = """
                                                      SELECT child.relname,
                                                             pg_catalog.pg_get_expr(child.relpartbound, child.oid)
                                                      FROM pg_catalog.pg_inherits inh
                                                      JOIN pg_catalog.pg_class parent ON parent.oid = inh.inhparent
                                                      JOIN pg_catalog.pg_namespace n ON n.oid = parent.relnamespace
                                                      JOIN pg_catalog.pg_class child ON child.oid = inh.inhrelid
                                                      WHERE n.nspname = @schema
                                                        AND parent.relname = @table
                                                      ORDER BY child.relname;
                                                      """;
                                DataStudioDriverHelpers.AddParameter(partCmd, "@schema", schema);
                                DataStudioDriverHelpers.AddParameter(partCmd, "@table", table);
                                await using (var reader = await partCmd.ExecuteReaderAsync(ct))
                                {
                                    while (await reader.ReadAsync(ct))
                                    {
                                        partitions.Add(new TablePartitionItemDesign(
                                            Name: reader.GetString(0),
                                            BoundExpression: reader.IsDBNull(1) ? string.Empty : reader.GetString(1)));
                                    }
                                }
                            }
                        }

                        var options = new TableStorageOptions(
                            Tablespace: tablespace,
                            Unlogged: unlogged,
                            PartitionStrategy: partStrat,
                            PartitionKey: partKey);

                        var draftAst = new TableDesignAst(
                            Columns: columns.ToArray(),
                            Name: table,
                            TableName: table,
                            OriginalTableName: table,
                            Database: database,
                            Schema: schema,
                            Comment: tableComment,
                            Indexes: indexes.ToArray(),
                            ForeignKeys: foreignKeys.ToArray(),
                            UniqueKeys: uniqueKeys.ToArray(),
                            Checks: checks.ToArray(),
                            Excludes: excludes.ToArray(),
                            Rules: rules.ToArray(),
                            Triggers: triggers.ToArray(),
                            Partitions: new TablePartitionSpecDesign(partStrat, partKey, partitions.ToArray()),
                            Options: options);

                        var fullDdl = SchemaConnectionHelper.JoinSqlStatements(
                            TableDesignerDdlCompiler.CompileCreateStatements(DataStudioEngines.Postgres, draftAst));
                        return draftAst with { Ddl = fullDdl };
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
    /// 完整内省 MySQL 单表全量设计 AST (含列级 Unsigned, Zerofill, OnUpdate, 引擎字符集及分区与触发器)
    /// </summary>
    /// <param name="settings">目标数据库参数</param>
    /// <param name="database">数据库名称</param>
    /// <param name="table">目标表名</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>MySQL 表设计 AST</returns>
    private static async Task<TableDesignAst> InspectMySqlTableAstAsync(
        DataStudioConnectionSettings settings,
        string database,
        string table,
        CancellationToken ct)
    {
        await using (var conn = await SchemaConnectionHelper.OpenMySqlConnectionAsync(settings, 30, ct))
        {
            await using (var roCmd = conn.CreateCommand())
            {
                roCmd.CommandText = "START TRANSACTION READ ONLY;";
                await roCmd.ExecuteNonQueryAsync(ct);
            }

            try
            {
                string? engineName = null;
                string? tableCollation = null;
                string? tableCharset = null;
                long? autoIncVal = null;
                string? rowFormat = null;
                string? tableComment = null;

                await using (var metaCmd = conn.CreateCommand())
                {
                    metaCmd.CommandText = """
                                          SELECT t.ENGINE,
                                                 t.TABLE_COLLATION,
                                                 ccsa.CHARACTER_SET_NAME,
                                                 t.AUTO_INCREMENT,
                                                 t.ROW_FORMAT,
                                                 t.TABLE_COMMENT
                                          FROM information_schema.TABLES t
                                          LEFT JOIN information_schema.COLLATION_CHARACTER_SET_APPLICABILITY ccsa
                                                 ON ccsa.COLLATION_NAME = t.TABLE_COLLATION
                                          WHERE t.TABLE_SCHEMA = @db
                                            AND t.TABLE_NAME = @table
                                            AND t.TABLE_TYPE = 'BASE TABLE';
                                          """;
                    DataStudioDriverHelpers.AddParameter(metaCmd, "@db", database);
                    DataStudioDriverHelpers.AddParameter(metaCmd, "@table", table);
                    await using (var reader = await metaCmd.ExecuteReaderAsync(ct))
                    {
                        if (!await reader.ReadAsync(ct))
                        {
                            throw new DataStudioException(404, "db_table_not_found", $"未找到 MySQL 数据表: {database}.{table}");
                        }

                        engineName = reader.IsDBNull(0) ? null : reader.GetString(0);
                        tableCollation = reader.IsDBNull(1) ? null : reader.GetString(1);
                        tableCharset = reader.IsDBNull(2) ? null : reader.GetString(2);
                        autoIncVal = reader.IsDBNull(3) ? null : Convert.ToInt64(reader.GetValue(3), CultureInfo.InvariantCulture);
                        rowFormat = reader.IsDBNull(4) ? null : reader.GetString(4);
                        tableComment = reader.IsDBNull(5) || string.IsNullOrWhiteSpace(reader.GetString(5)) ? null : reader.GetString(5);
                    }
                }

                // 读取主键序号与唯一键列表
                var pkOrders = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                var uniqueGroups = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                await using (var keyCmd = conn.CreateCommand())
                {
                    keyCmd.CommandText = """
                                         SELECT tc.CONSTRAINT_NAME,
                                                tc.CONSTRAINT_TYPE,
                                                kcu.COLUMN_NAME,
                                                kcu.ORDINAL_POSITION
                                         FROM information_schema.TABLE_CONSTRAINTS tc
                                         JOIN information_schema.KEY_COLUMN_USAGE kcu
                                           ON kcu.CONSTRAINT_SCHEMA = tc.CONSTRAINT_SCHEMA
                                          AND kcu.TABLE_NAME = tc.TABLE_NAME
                                          AND kcu.CONSTRAINT_NAME = tc.CONSTRAINT_NAME
                                         WHERE tc.TABLE_SCHEMA = @db
                                           AND tc.TABLE_NAME = @table
                                           AND tc.CONSTRAINT_TYPE IN ('PRIMARY KEY', 'UNIQUE')
                                         ORDER BY tc.CONSTRAINT_NAME, kcu.ORDINAL_POSITION;
                                         """;
                    DataStudioDriverHelpers.AddParameter(keyCmd, "@db", database);
                    DataStudioDriverHelpers.AddParameter(keyCmd, "@table", table);
                    await using (var reader = await keyCmd.ExecuteReaderAsync(ct))
                    {
                        while (await reader.ReadAsync(ct))
                        {
                            var conName = reader.GetString(0);
                            var conType = reader.GetString(1);
                            var colName = reader.GetString(2);
                            var ord = Convert.ToInt32(reader.GetValue(3), CultureInfo.InvariantCulture);
                            if (string.Equals(conType, "PRIMARY KEY", StringComparison.OrdinalIgnoreCase))
                            {
                                pkOrders[colName] = ord;
                            }
                            else
                            {
                                if (!uniqueGroups.TryGetValue(conName, out var cols))
                                {
                                    cols = new List<string>();
                                    uniqueGroups[conName] = cols;
                                }

                                cols.Add(colName);
                            }
                        }
                    }
                }

                var columns = new List<TableColumnDesign>();
                await using (var colCmd = conn.CreateCommand())
                {
                    colCmd.CommandText = """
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
                    DataStudioDriverHelpers.AddParameter(colCmd, "@db", database);
                    DataStudioDriverHelpers.AddParameter(colCmd, "@table", table);
                    await using (var reader = await colCmd.ExecuteReaderAsync(ct))
                    {
                        while (await reader.ReadAsync(ct))
                        {
                            var colName = reader.GetString(0);
                            var dataType = reader.GetString(1);
                            var columnType = reader.GetString(2);
                            var nullable = string.Equals(reader.GetString(3), "YES", StringComparison.OrdinalIgnoreCase);
                            var defaultVal = reader.IsDBNull(4)
                                ? null
                                : Convert.ToString(reader.GetValue(4), CultureInfo.InvariantCulture);
                            var extra = reader.IsDBNull(5) ? string.Empty : reader.GetString(5);
                            var genExpr = reader.IsDBNull(6) || string.IsNullOrWhiteSpace(reader.GetString(6))
                                ? null
                                : reader.GetString(6);
                            var charset = reader.IsDBNull(7) ? null : reader.GetString(7);
                            var collation = reader.IsDBNull(8) ? null : reader.GetString(8);
                            var comment = reader.IsDBNull(9) || string.IsNullOrWhiteSpace(reader.GetString(9))
                                ? null
                                : reader.GetString(9);

                            var isUnsigned = Regex.IsMatch(columnType, @"(?i)\bunsigned\b", RegexOptions.CultureInvariant);
                            var isZerofill = Regex.IsMatch(columnType, @"(?i)\bzerofill\b", RegexOptions.CultureInvariant);
                            var autoInc = extra.Contains("auto_increment", StringComparison.OrdinalIgnoreCase);
                            var onUpdateTs = extra.Contains("on update CURRENT_TIMESTAMP", StringComparison.OrdinalIgnoreCase);
                            var isVirtual = extra.Contains("VIRTUAL GENERATED", StringComparison.OrdinalIgnoreCase);
                            var isStored = extra.Contains("STORED GENERATED", StringComparison.OrdinalIgnoreCase);
                            var isGen = (isVirtual || isStored) && !string.IsNullOrWhiteSpace(genExpr);

                            string finalBaseType;
                            int? len = null;
                            int? scale = null;
                            if (dataType.Equals("enum", StringComparison.OrdinalIgnoreCase) ||
                                dataType.Equals("set", StringComparison.OrdinalIgnoreCase))
                            {
                                // 保留 enum('a','b') 完整类型签名
                                finalBaseType = columnType;
                            }
                            else
                            {
                                var parsed = SchemaConnectionHelper.ParseDeclaredType(columnType);
                                finalBaseType = parsed.BaseType;
                                len = parsed.Length;
                                scale = parsed.Scale;
                            }

                            columns.Add(new TableColumnDesign(
                                Name: colName,
                                OriginalName: colName,
                                Id: colName,
                                DataType: finalBaseType,
                                Length: len,
                                Scale: scale,
                                Nullable: nullable,
                                NotNull: !nullable,
                                PrimaryKeyOrder: pkOrders.TryGetValue(colName, out var pkOrd) ? pkOrd : null,
                                AutoIncrement: autoInc,
                                IsGenerated: isGen,
                                GeneratedKind: isStored ? "STORED" : isVirtual ? "VIRTUAL" : null,
                                GeneratedExpression: isGen ? genExpr : null,
                                IsUnsigned: isUnsigned,
                                IsZerofill: isZerofill,
                                OnUpdateCurrentTimestamp: onUpdateTs,
                                Charset: charset,
                                Collation: collation,
                                DefaultValue: isGen ? null : defaultVal,
                                Comment: comment));
                        }
                    }
                }

                var fkGroups = new Dictionary<string, (List<string> Cols, string RefSchema, string RefTable, List<string> RefCols, string OnDel, string OnUpd)>(
                    StringComparer.OrdinalIgnoreCase);
                await using (var fkCmd = conn.CreateCommand())
                {
                    fkCmd.CommandText = """
                                        SELECT kcu.CONSTRAINT_NAME,
                                               kcu.COLUMN_NAME,
                                               kcu.REFERENCED_TABLE_SCHEMA,
                                               kcu.REFERENCED_TABLE_NAME,
                                               kcu.REFERENCED_COLUMN_NAME,
                                               rc.DELETE_RULE,
                                               rc.UPDATE_RULE
                                        FROM information_schema.KEY_COLUMN_USAGE kcu
                                        JOIN information_schema.REFERENTIAL_CONSTRAINTS rc
                                          ON rc.CONSTRAINT_SCHEMA = kcu.CONSTRAINT_SCHEMA
                                         AND rc.TABLE_NAME = kcu.TABLE_NAME
                                         AND rc.CONSTRAINT_NAME = kcu.CONSTRAINT_NAME
                                        WHERE kcu.TABLE_SCHEMA = @db
                                          AND kcu.TABLE_NAME = @table
                                          AND kcu.REFERENCED_TABLE_NAME IS NOT NULL
                                        ORDER BY kcu.CONSTRAINT_NAME, kcu.ORDINAL_POSITION;
                                        """;
                    DataStudioDriverHelpers.AddParameter(fkCmd, "@db", database);
                    DataStudioDriverHelpers.AddParameter(fkCmd, "@table", table);
                    await using (var reader = await fkCmd.ExecuteReaderAsync(ct))
                    {
                        while (await reader.ReadAsync(ct))
                        {
                            var name = reader.GetString(0);
                            if (!fkGroups.TryGetValue(name, out var grp))
                            {
                                grp = (
                                    new List<string>(),
                                    reader.GetString(2),
                                    reader.GetString(3),
                                    new List<string>(),
                                    reader.GetString(5),
                                    reader.GetString(6));
                                fkGroups[name] = grp;
                            }

                            grp.Cols.Add(reader.GetString(1));
                            grp.RefCols.Add(reader.GetString(4));
                        }
                    }
                }

                var foreignKeys = fkGroups
                    .Select(kv => new TableForeignKeyDesign(
                        Name: kv.Key,
                        OriginalName: kv.Key,
                        Columns: kv.Value.Cols.ToArray(),
                        ReferencedSchema: kv.Value.RefSchema,
                        ReferencedTable: kv.Value.RefTable,
                        ReferencedColumns: kv.Value.RefCols.ToArray(),
                        OnDelete: kv.Value.OnDel,
                        OnUpdate: kv.Value.OnUpd))
                    .ToArray();

                var checks = new List<TableCheckDesign>();
                try
                {
                    await using (var chkCmd = conn.CreateCommand())
                    {
                        chkCmd.CommandText = """
                                             SELECT tc.CONSTRAINT_NAME,
                                                    cc.CHECK_CLAUSE
                                             FROM information_schema.TABLE_CONSTRAINTS tc
                                             JOIN information_schema.CHECK_CONSTRAINTS cc
                                               ON cc.CONSTRAINT_SCHEMA = tc.CONSTRAINT_SCHEMA
                                              AND cc.CONSTRAINT_NAME = tc.CONSTRAINT_NAME
                                             WHERE tc.TABLE_SCHEMA = @db
                                               AND tc.TABLE_NAME = @table
                                               AND tc.CONSTRAINT_TYPE = 'CHECK'
                                             ORDER BY tc.CONSTRAINT_NAME;
                                             """;
                        DataStudioDriverHelpers.AddParameter(chkCmd, "@db", database);
                        DataStudioDriverHelpers.AddParameter(chkCmd, "@table", table);
                        await using (var reader = await chkCmd.ExecuteReaderAsync(ct))
                        {
                            while (await reader.ReadAsync(ct))
                            {
                                var cName = reader.GetString(0);
                                checks.Add(new TableCheckDesign(cName, reader.GetString(1), OriginalName: cName));
                            }
                        }
                    }
                }
                catch (MySqlException)
                {
                }

                var idxGroups = new Dictionary<string, (bool Unique, string Method, string? Comment, List<TableIndexColumnDesign> Cols)>(
                    StringComparer.OrdinalIgnoreCase);
                await using (var idxCmd = conn.CreateCommand())
                {
                    idxCmd.CommandText = """
                                         SELECT INDEX_NAME,
                                                NON_UNIQUE,
                                                INDEX_TYPE,
                                                COLUMN_NAME,
                                                SUB_PART,
                                                COLLATION,
                                                INDEX_COMMENT
                                         FROM information_schema.STATISTICS
                                         WHERE TABLE_SCHEMA = @db
                                           AND TABLE_NAME = @table
                                           AND INDEX_NAME <> 'PRIMARY'
                                         ORDER BY INDEX_NAME, SEQ_IN_INDEX;
                                         """;
                    DataStudioDriverHelpers.AddParameter(idxCmd, "@db", database);
                    DataStudioDriverHelpers.AddParameter(idxCmd, "@table", table);
                    await using (var reader = await idxCmd.ExecuteReaderAsync(ct))
                    {
                        while (await reader.ReadAsync(ct))
                        {
                            var idxName = reader.GetString(0);
                            if (uniqueGroups.ContainsKey(idxName))
                            {
                                continue;
                            }

                            var isUnique = Convert.ToInt32(reader.GetValue(1), CultureInfo.InvariantCulture) == 0;
                            var method = reader.IsDBNull(2) ? "BTREE" : reader.GetString(2);
                            var colName = reader.IsDBNull(3) ? string.Empty : reader.GetString(3);
                            int? subPart = reader.IsDBNull(4) ? null : Convert.ToInt32(reader.GetValue(4), CultureInfo.InvariantCulture);
                            var collFlag = reader.IsDBNull(5) ? "A" : reader.GetString(5);
                            var idxComment = reader.IsDBNull(6) || string.IsNullOrWhiteSpace(reader.GetString(6)) ? null : reader.GetString(6);

                            if (!idxGroups.TryGetValue(idxName, out var grp))
                            {
                                grp = (isUnique, method, idxComment, new List<TableIndexColumnDesign>());
                                idxGroups[idxName] = grp;
                            }

                            if (!string.IsNullOrWhiteSpace(colName))
                            {
                                var dirStr = collFlag == "D" ? "DESC" : "ASC";
                                grp.Cols.Add(new TableIndexColumnDesign(
                                    Column: colName,
                                    ColumnName: colName,
                                    Direction: dirStr,
                                    SortOrder: dirStr,
                                    SubPart: subPart,
                                    Length: subPart));
                            }
                        }
                    }
                }

                var triggers = new List<TableTriggerDesign>();
                await using (var tgCmd = conn.CreateCommand())
                {
                    tgCmd.CommandText = """
                                        SELECT TRIGGER_NAME,
                                               ACTION_TIMING,
                                               EVENT_MANIPULATION,
                                               ACTION_STATEMENT
                                        FROM information_schema.TRIGGERS
                                        WHERE EVENT_OBJECT_SCHEMA = @db
                                          AND EVENT_OBJECT_TABLE = @table
                                        ORDER BY TRIGGER_NAME;
                                        """;
                    DataStudioDriverHelpers.AddParameter(tgCmd, "@db", database);
                    DataStudioDriverHelpers.AddParameter(tgCmd, "@table", table);
                    await using (var reader = await tgCmd.ExecuteReaderAsync(ct))
                    {
                        while (await reader.ReadAsync(ct))
                        {
                            var tgName = reader.GetString(0);
                            var tgBody = reader.GetString(3);
                            triggers.Add(new TableTriggerDesign(
                                Name: tgName,
                                OriginalName: tgName,
                                Timing: reader.GetString(1).ToUpperInvariant(),
                                Events: [reader.GetString(2).ToUpperInvariant()],
                                Body: tgBody,
                                BodySql: tgBody,
                                ForEach: "ROW",
                                Level: "ROW"));
                        }
                    }
                }

                var partitions = new List<TablePartitionItemDesign>();
                string? myPartStrat = null;
                string? myPartExpr = null;
                await using (var partCmd = conn.CreateCommand())
                {
                    partCmd.CommandText = """
                                          SELECT PARTITION_NAME,
                                                 PARTITION_METHOD,
                                                 PARTITION_EXPRESSION,
                                                 PARTITION_DESCRIPTION
                                          FROM information_schema.PARTITIONS
                                          WHERE TABLE_SCHEMA = @db
                                            AND TABLE_NAME = @table
                                            AND PARTITION_NAME IS NOT NULL
                                          ORDER BY PARTITION_ORDINAL_POSITION;
                                          """;
                    DataStudioDriverHelpers.AddParameter(partCmd, "@db", database);
                    DataStudioDriverHelpers.AddParameter(partCmd, "@table", table);
                    await using (var reader = await partCmd.ExecuteReaderAsync(ct))
                    {
                        while (await reader.ReadAsync(ct))
                        {
                            myPartStrat ??= reader.IsDBNull(1) ? null : reader.GetString(1);
                            myPartExpr ??= reader.IsDBNull(2) ? null : reader.GetString(2);
                            partitions.Add(new TablePartitionItemDesign(
                                Name: reader.GetString(0),
                                BoundExpression: reader.IsDBNull(3) ? string.Empty : reader.GetString(3)));
                        }
                    }
                }

                string? rawDdl = null;
                try
                {
                    var qualified = $"{DataStudioDriverHelpers.QuoteBacktick(database)}.{DataStudioDriverHelpers.QuoteBacktick(table)}";
                    await using (var ddlCmd = conn.CreateCommand())
                    {
                        ddlCmd.CommandText = $"SHOW CREATE TABLE {qualified};";
                        await using (var reader = await ddlCmd.ExecuteReaderAsync(ct))
                        {
                            if (await reader.ReadAsync(ct) && reader.FieldCount >= 2 && !reader.IsDBNull(1))
                            {
                                rawDdl = reader.GetString(1);
                            }
                        }
                    }
                }
                catch (MySqlException)
                {
                }

                var uniqueKeys = uniqueGroups
                    .Select(kv => new TableUniqueKeyDesign(kv.Key, kv.Value.ToArray(), OriginalName: kv.Key))
                    .ToArray();
                var indexes = idxGroups
                    .Select(kv => new TableIndexDesign(
                        Name: kv.Key,
                        OriginalName: kv.Key,
                        Columns: kv.Value.Cols.ToArray(),
                        Unique: kv.Value.Unique,
                        Method: kv.Value.Method,
                        Comment: kv.Value.Comment))
                    .ToArray();

                var options = new TableStorageOptions(
                    Engine: engineName,
                    MysqlEngine: engineName,
                    Charset: tableCharset,
                    Collation: tableCollation,
                    AutoIncrement: autoIncVal,
                    AutoIncrementStart: autoIncVal,
                    RowFormat: rowFormat,
                    PartitionStrategy: myPartStrat,
                    PartitionKey: myPartExpr);

                var ast = new TableDesignAst(
                    Columns: columns.ToArray(),
                    Name: table,
                    TableName: table,
                    OriginalTableName: table,
                    Database: database,
                    Schema: database,
                    Comment: tableComment,
                    Indexes: indexes,
                    ForeignKeys: foreignKeys,
                    UniqueKeys: uniqueKeys,
                    Checks: checks.ToArray(),
                    Excludes: [],
                    Rules: [],
                    Triggers: triggers.ToArray(),
                    Partitions: new TablePartitionSpecDesign(myPartStrat, myPartExpr, partitions.ToArray()),
                    Options: options);

                return ast with
                {
                    Ddl = rawDdl ?? SchemaConnectionHelper.JoinSqlStatements(
                        TableDesignerDdlCompiler.CompileCreateStatements(DataStudioEngines.MySql, ast)),
                };
            }
            finally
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

    /// <summary>
    /// 完整内省 SQLite 单表全量设计 AST (结合 PRAGMA table_xinfo, index_list, foreign_key_list 与建表 SQL 词法解析)
    /// </summary>
    /// <param name="settings">SQLite 连接参数</param>
    /// <param name="schema">模式名默认 main</param>
    /// <param name="table">目标表名</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>SQLite 表设计 AST</returns>
    private static async Task<TableDesignAst> InspectSqliteTableAstAsync(
        DataStudioConnectionSettings settings,
        string schema,
        string table,
        CancellationToken ct)
    {
        await using (var conn = await SchemaConnectionHelper.OpenSqliteConnectionAsync(settings, readOnly: true, 15, ct))
        {
            string? tableSql;
            await using (var ddlCmd = conn.CreateCommand())
            {
                ddlCmd.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'table' AND name = @name;";
                DataStudioDriverHelpers.AddParameter(ddlCmd, "@name", table);
                var scalar = await ddlCmd.ExecuteScalarAsync(ct);
                if (scalar is null)
                {
                    throw new DataStudioException(404, "db_table_not_found", $"未找到 SQLite 数据表: {table}");
                }

                tableSql = scalar as string;
            }

            var parsedDdl = SqliteDdlParser.ParseCreateTable(tableSql);
            var quotedTable = DataStudioDriverHelpers.QuoteDoubleQuote(table);

            var columns = new List<TableColumnDesign>();
            await using (var colCmd = conn.CreateCommand())
            {
                colCmd.CommandText = $"PRAGMA table_xinfo({quotedTable});";
                await using (var reader = await colCmd.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        var hidden = reader.FieldCount > 6 && !reader.IsDBNull(6) ? reader.GetInt32(6) : 0;
                        if (hidden == 1)
                        {
                            continue;
                        }

                        var colName = reader.GetString(1);
                        var rawType = reader.IsDBNull(2) || string.IsNullOrWhiteSpace(reader.GetString(2))
                            ? "TEXT"
                            : reader.GetString(2);
                        var notNull = !reader.IsDBNull(3) && reader.GetInt32(3) != 0;
                        var defaultVal = reader.IsDBNull(4)
                            ? null
                            : Convert.ToString(reader.GetValue(4), CultureInfo.InvariantCulture);
                        var pkOrd = reader.IsDBNull(5) ? 0 : reader.GetInt32(5);

                        var (baseType, len, scale, _) = SchemaConnectionHelper.ParseDeclaredType(rawType);
                        var isGenerated = hidden is 2 or 3 || parsedDdl.GeneratedExpressions.ContainsKey(colName);
                        string? genKind = hidden == 3 ? "STORED" : hidden == 2 ? "VIRTUAL" : null;
                        string? genExpr = null;
                        if (parsedDdl.GeneratedExpressions.TryGetValue(colName, out var genMeta))
                        {
                            genExpr = genMeta.Expression;
                            genKind ??= genMeta.Kind;
                        }

                        parsedDdl.ColumnComments.TryGetValue(colName, out var colComment);
                        parsedDdl.ColumnCollations.TryGetValue(colName, out var colColl);

                        var sqNullable = !notNull && pkOrd == 0;
                        columns.Add(new TableColumnDesign(
                            Name: colName,
                            OriginalName: colName,
                            Id: colName,
                            DataType: baseType,
                            Length: len,
                            Scale: scale,
                            Nullable: sqNullable,
                            NotNull: !sqNullable,
                            PrimaryKeyOrder: pkOrd > 0 ? pkOrd : null,
                            AutoIncrement: parsedDdl.AutoIncrementColumns.Contains(colName),
                            IsGenerated: isGenerated,
                            GeneratedKind: genKind,
                            GeneratedExpression: genExpr,
                            Collation: colColl,
                            DefaultValue: isGenerated ? null : defaultVal,
                            Comment: colComment));
                    }
                }
            }

            // 读取索引与唯一约束列表
            var indexMeta = new List<(string Name, bool Unique, string Origin)>();
            await using (var idxListCmd = conn.CreateCommand())
            {
                idxListCmd.CommandText = $"PRAGMA index_list({quotedTable});";
                await using (var reader = await idxListCmd.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        var idxName = reader.GetString(1);
                        var unique = !reader.IsDBNull(2) && reader.GetInt32(2) != 0;
                        var origin = reader.FieldCount > 3 && !reader.IsDBNull(3) ? reader.GetString(3) : "c";
                        indexMeta.Add((idxName, unique, origin));
                    }
                }
            }

            var indexSqlMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            await using (var idxSqlCmd = conn.CreateCommand())
            {
                idxSqlCmd.CommandText = "SELECT name, sql FROM sqlite_master WHERE type = 'index' AND tbl_name = @tbl AND sql IS NOT NULL;";
                DataStudioDriverHelpers.AddParameter(idxSqlCmd, "@tbl", table);
                await using (var reader = await idxSqlCmd.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        indexSqlMap[reader.GetString(0)] = reader.GetString(1);
                    }
                }
            }

            var indexes = new List<TableIndexDesign>();
            var uniqueKeys = new List<TableUniqueKeyDesign>();
            foreach (var (idxName, isUnique, origin) in indexMeta)
            {
                if (origin == "pk")
                {
                    continue;
                }

                var colItems = new List<TableIndexColumnDesign>();
                await using (var xinfoCmd = conn.CreateCommand())
                {
                    xinfoCmd.CommandText = $"PRAGMA index_xinfo({DataStudioDriverHelpers.QuoteDoubleQuote(idxName)});";
                    await using (var reader = await xinfoCmd.ExecuteReaderAsync(ct))
                    {
                        while (await reader.ReadAsync(ct))
                        {
                            var isKey = reader.FieldCount > 5 && !reader.IsDBNull(5) ? reader.GetInt32(5) != 0 : true;
                            if (!isKey || reader.IsDBNull(2))
                            {
                                continue;
                            }

                            var desc = reader.FieldCount > 3 && !reader.IsDBNull(3) && reader.GetInt32(3) != 0;
                            var cName = reader.GetString(2);
                            var dirStr = desc ? "DESC" : "ASC";
                            colItems.Add(new TableIndexColumnDesign(
                                Column: cName,
                                ColumnName: cName,
                                Direction: dirStr,
                                SortOrder: dirStr));
                        }
                    }
                }

                if (origin == "u")
                {
                    uniqueKeys.Add(new TableUniqueKeyDesign(
                        Name: idxName,
                        OriginalName: idxName,
                        Columns: colItems.Select(static c => c.EffectiveColumn).ToArray()));
                }
                else
                {
                    indexSqlMap.TryGetValue(idxName, out var rawIdxSql);
                    indexes.Add(new TableIndexDesign(
                        Name: idxName,
                        OriginalName: idxName,
                        Columns: colItems.ToArray(),
                        Unique: isUnique,
                        Method: "BTREE",
                        WhereClause: SqliteDdlParser.ExtractIndexWhereClause(rawIdxSql)));
                }
            }

            var fkGroups = new Dictionary<int, (string RefTable, List<string> Cols, List<string> RefCols, string OnUpdate, string OnDelete)>();
            await using (var fkCmd = conn.CreateCommand())
            {
                fkCmd.CommandText = $"PRAGMA foreign_key_list({quotedTable});";
                await using (var reader = await fkCmd.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        var id = reader.GetInt32(0);
                        var refTbl = reader.GetString(2);
                        var fromCol = reader.GetString(3);
                        var toCol = reader.IsDBNull(4) ? "id" : reader.GetString(4);
                        var onUpd = reader.IsDBNull(5) ? "NO ACTION" : reader.GetString(5);
                        var onDel = reader.IsDBNull(6) ? "NO ACTION" : reader.GetString(6);
                        if (!fkGroups.TryGetValue(id, out var grp))
                        {
                            grp = (refTbl, new List<string>(), new List<string>(), onUpd, onDel);
                            fkGroups[id] = grp;
                        }

                        grp.Cols.Add(fromCol);
                        grp.RefCols.Add(toCol);
                    }
                }
            }

            var foreignKeys = fkGroups
                .OrderBy(static kv => kv.Key)
                .Select(kv =>
                {
                    var fkName = $"fk_{table}_{kv.Key + 1}";
                    return new TableForeignKeyDesign(
                        Name: fkName,
                        OriginalName: fkName,
                        Columns: kv.Value.Cols.ToArray(),
                        ReferencedSchema: schema,
                        ReferencedTable: kv.Value.RefTable,
                        ReferencedColumns: kv.Value.RefCols.ToArray(),
                        OnDelete: kv.Value.OnDelete,
                        OnUpdate: kv.Value.OnUpdate);
                })
                .ToArray();

            var triggers = new List<TableTriggerDesign>();
            var triggerDdls = new List<string>();
            await using (var tgCmd = conn.CreateCommand())
            {
                tgCmd.CommandText = "SELECT name, sql FROM sqlite_master WHERE type = 'trigger' AND tbl_name = @tbl ORDER BY name;";
                DataStudioDriverHelpers.AddParameter(tgCmd, "@tbl", table);
                await using (var reader = await tgCmd.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        var tgName = reader.GetString(0);
                        var tgSql = reader.IsDBNull(1) ? null : reader.GetString(1);
                        triggers.Add(SqliteDdlParser.ParseTrigger(tgName, tgSql));
                        if (!string.IsNullOrWhiteSpace(tgSql))
                        {
                            triggerDdls.Add(tgSql.Trim());
                        }
                    }
                }
            }

            var fullDdlParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(tableSql))
            {
                fullDdlParts.Add(tableSql.Trim());
            }

            fullDdlParts.AddRange(indexSqlMap.Values);
            fullDdlParts.AddRange(triggerDdls);

            return new TableDesignAst(
                Columns: columns.ToArray(),
                Name: table,
                TableName: table,
                OriginalTableName: table,
                Database: "main",
                Schema: schema,
                Comment: parsedDdl.TableComment,
                Indexes: indexes.ToArray(),
                ForeignKeys: foreignKeys,
                UniqueKeys: uniqueKeys.ToArray(),
                Checks: parsedDdl.Checks,
                Excludes: [],
                Rules: [],
                Triggers: triggers.ToArray(),
                Partitions: new TablePartitionSpecDesign(null, null, []),
                Options: new TableStorageOptions(
                    WithoutRowId: parsedDdl.WithoutRowId,
                    Strict: parsedDdl.Strict),
                Ddl: SchemaConnectionHelper.JoinSqlStatements(fullDdlParts));
        }
    }

    /// <summary>
    /// 批量提取 PostgreSQL 指定 Schema 的全部表列摘要与外键关联边
    /// </summary>
    /// <param name="settings">目标库连接参数</param>
    /// <param name="database">数据库名称</param>
    /// <param name="schema">模式名称</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>逆向 ER 图数据</returns>
    private static async Task<ErDiagramResponse> BuildPostgresErDiagramAsync(
        DataStudioConnectionSettings settings,
        string database,
        string schema,
        CancellationToken ct)
    {
        await using (var source = SchemaConnectionHelper.CreatePostgresSource(settings))
        {
            await using (var conn = await source.OpenConnectionAsync(ct))
            {
                await using (var tx = await conn.BeginTransactionAsync(ct))
                {
                    try
                    {
                        await using (var roCmd = conn.CreateCommand())
                        {
                            roCmd.Transaction = tx;
                            roCmd.CommandText = "SET TRANSACTION READ ONLY;";
                            await roCmd.ExecuteNonQueryAsync(ct);
                        }

                        var relations = new List<ErDiagramRelationEdge>();
                        var fkColumnSet = new HashSet<string>(StringComparer.Ordinal);
                        await using (var fkCmd = conn.CreateCommand())
                        {
                            fkCmd.CommandText = """
                                                SELECT con.conname,
                                                       sn.nspname AS src_schema,
                                                       sc.relname AS src_table,
                                                       ARRAY(
                                                           SELECT sa.attname
                                                           FROM unnest(con.conkey) WITH ORDINALITY AS sk(attnum, ord)
                                                           JOIN pg_catalog.pg_attribute sa ON sa.attrelid = con.conrelid AND sa.attnum = sk.attnum
                                                           ORDER BY sk.ord
                                                       ) AS src_cols,
                                                       tn.nspname AS tgt_schema,
                                                       tc.relname AS tgt_table,
                                                       ARRAY(
                                                           SELECT ta.attname
                                                           FROM unnest(con.confkey) WITH ORDINALITY AS tk(attnum, ord)
                                                           JOIN pg_catalog.pg_attribute ta ON ta.attrelid = con.confrelid AND ta.attnum = tk.attnum
                                                           ORDER BY tk.ord
                                                       ) AS tgt_cols,
                                                       con.confdeltype::text,
                                                       con.confupdtype::text
                                                FROM pg_catalog.pg_constraint con
                                                JOIN pg_catalog.pg_class sc ON sc.oid = con.conrelid
                                                JOIN pg_catalog.pg_namespace sn ON sn.oid = sc.relnamespace
                                                JOIN pg_catalog.pg_class tc ON tc.oid = con.confrelid
                                                JOIN pg_catalog.pg_namespace tn ON tn.oid = tc.relnamespace
                                                WHERE sn.nspname = @schema
                                                  AND con.contype = 'f'
                                                ORDER BY sc.relname, con.conname;
                                                """;
                            fkCmd.Transaction = tx;
                            DataStudioDriverHelpers.AddParameter(fkCmd, "@schema", schema);
                            await using (var reader = await fkCmd.ExecuteReaderAsync(ct))
                            {
                                while (await reader.ReadAsync(ct))
                                {
                                    var srcTbl = reader.GetString(2);
                                    var srcCols = reader.GetFieldValue<string[]>(3);
                                    foreach (var c in srcCols)
                                    {
                                        fkColumnSet.Add($"{srcTbl}.{c}");
                                    }

                                    var conName = reader.GetString(0);
                                    relations.Add(new ErDiagramRelationEdge(
                                        Name: conName,
                                        ConstraintName: conName,
                                        SourceSchema: reader.GetString(1),
                                        SourceTable: srcTbl,
                                        SourceColumns: srcCols,
                                        TargetSchema: reader.GetString(4),
                                        TargetTable: reader.GetString(5),
                                        TargetColumns: reader.GetFieldValue<string[]>(6),
                                        OnDelete: MapPgFkAction(reader.GetString(7)),
                                        OnUpdate: MapPgFkAction(reader.GetString(8))));
                                }
                            }
                        }

                        var tableMap = new Dictionary<string, (string? Comment, long? Rows, List<ErDiagramColumnNode> Cols)>(StringComparer.Ordinal);
                        await using (var colCmd = conn.CreateCommand())
                        {
                            colCmd.Transaction = tx;
                            colCmd.CommandText = """
                                                 SELECT c.relname,
                                                        obj_description(c.oid, 'pg_class') AS tbl_comment,
                                                        CASE WHEN c.reltuples >= 0 THEN CAST(c.reltuples AS bigint) ELSE NULL END AS est_rows,
                                                        a.attname,
                                                        pg_catalog.format_type(a.atttypid, a.atttypmod) AS col_type,
                                                        NOT a.attnotnull AS is_nullable,
                                                        EXISTS (
                                                            SELECT 1 FROM pg_catalog.pg_index ix
                                                            WHERE ix.indrelid = c.oid AND ix.indisprimary AND a.attnum = ANY(ix.indkey)
                                                        ) AS is_pk,
                                                        col_description(c.oid, a.attnum) AS col_comment
                                                 FROM pg_catalog.pg_class c
                                                 JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                                                 JOIN pg_catalog.pg_attribute a ON a.attrelid = c.oid
                                                 WHERE n.nspname = @schema
                                                   AND c.relkind IN ('r', 'p')
                                                   AND NOT c.relispartition
                                                   AND a.attnum > 0
                                                   AND NOT a.attisdropped
                                                 ORDER BY c.relname, a.attnum;
                                                 """;
                            DataStudioDriverHelpers.AddParameter(colCmd, "@schema", schema);
                            await using (var reader = await colCmd.ExecuteReaderAsync(ct))
                            {
                                while (await reader.ReadAsync(ct))
                                {
                                    var tblName = reader.GetString(0);
                                    if (!tableMap.TryGetValue(tblName, out var entry))
                                    {
                                        entry = (
                                            reader.IsDBNull(1) ? null : reader.GetString(1),
                                            reader.IsDBNull(2) ? null : reader.GetInt64(2),
                                            new List<ErDiagramColumnNode>());
                                        tableMap[tblName] = entry;
                                    }

                                    var colName = reader.GetString(3);
                                    entry.Cols.Add(new ErDiagramColumnNode(
                                        Name: colName,
                                        DataType: reader.GetString(4),
                                        Nullable: reader.GetBoolean(5),
                                        IsPrimaryKey: reader.GetBoolean(6),
                                        IsForeignKey: fkColumnSet.Contains($"{tblName}.{colName}"),
                                        Comment: reader.IsDBNull(7) ? null : reader.GetString(7)));
                                }
                            }
                        }

                        var tables = tableMap
                            .OrderBy(static kv => kv.Key, StringComparer.Ordinal)
                            .Select(kv => new ErDiagramTableNode(
                                Name: kv.Key,
                                Schema: schema,
                                Comment: kv.Value.Comment,
                                EstimatedRows: kv.Value.Rows,
                                Columns: kv.Value.Cols.ToArray()))
                            .ToArray();

                        return new ErDiagramResponse(DataStudioEngines.Postgres, database, schema, tables, relations.ToArray());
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
    /// 批量提取 MySQL 指定数据库的全部表列摘要与外键关联边
    /// </summary>
    /// <param name="settings">目标库连接参数</param>
    /// <param name="database">数据库名称</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>逆向 ER 图数据</returns>
    private static async Task<ErDiagramResponse> BuildMySqlErDiagramAsync(
        DataStudioConnectionSettings settings,
        string database,
        CancellationToken ct)
    {
        await using (var conn = await SchemaConnectionHelper.OpenMySqlConnectionAsync(settings, 30, ct))
        {
            await using (var roCmd = conn.CreateCommand())
            {
                roCmd.CommandText = "START TRANSACTION READ ONLY;";
                await roCmd.ExecuteNonQueryAsync(ct);
            }

            try
            {
                var fkGroups = new Dictionary<string, (string SrcTable, List<string> SrcCols, string TgtSchema, string TgtTable, List<string> TgtCols, string OnDel, string OnUpd)>(
                    StringComparer.OrdinalIgnoreCase);
                var fkColSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                await using (var fkCmd = conn.CreateCommand())
                {
                    fkCmd.CommandText = """
                                        SELECT kcu.CONSTRAINT_NAME,
                                               kcu.TABLE_NAME,
                                               kcu.COLUMN_NAME,
                                               kcu.REFERENCED_TABLE_SCHEMA,
                                               kcu.REFERENCED_TABLE_NAME,
                                               kcu.REFERENCED_COLUMN_NAME,
                                               rc.DELETE_RULE,
                                               rc.UPDATE_RULE
                                        FROM information_schema.KEY_COLUMN_USAGE kcu
                                        JOIN information_schema.REFERENTIAL_CONSTRAINTS rc
                                          ON rc.CONSTRAINT_SCHEMA = kcu.CONSTRAINT_SCHEMA
                                         AND rc.TABLE_NAME = kcu.TABLE_NAME
                                         AND rc.CONSTRAINT_NAME = kcu.CONSTRAINT_NAME
                                        WHERE kcu.TABLE_SCHEMA = @db
                                          AND kcu.REFERENCED_TABLE_NAME IS NOT NULL
                                        ORDER BY kcu.TABLE_NAME, kcu.CONSTRAINT_NAME, kcu.ORDINAL_POSITION;
                                        """;
                    DataStudioDriverHelpers.AddParameter(fkCmd, "@db", database);
                    await using (var reader = await fkCmd.ExecuteReaderAsync(ct))
                    {
                        while (await reader.ReadAsync(ct))
                        {
                            var conName = reader.GetString(0);
                            var srcTbl = reader.GetString(1);
                            var srcCol = reader.GetString(2);
                            var key = $"{srcTbl}::{conName}";
                            fkColSet.Add($"{srcTbl}.{srcCol}");
                            if (!fkGroups.TryGetValue(key, out var grp))
                            {
                                grp = (
                                    srcTbl,
                                    new List<string>(),
                                    reader.GetString(3),
                                    reader.GetString(4),
                                    new List<string>(),
                                    reader.GetString(6),
                                    reader.GetString(7));
                                fkGroups[key] = grp;
                            }

                            grp.SrcCols.Add(srcCol);
                            grp.TgtCols.Add(reader.GetString(5));
                        }
                    }
                }

                var tableMeta = new Dictionary<string, (string? Comment, long? Rows, List<ErDiagramColumnNode> Cols)>(StringComparer.OrdinalIgnoreCase);
                await using (var tblCmd = conn.CreateCommand())
                {
                    tblCmd.CommandText = """
                                         SELECT TABLE_NAME,
                                                TABLE_COMMENT,
                                                TABLE_ROWS
                                         FROM information_schema.TABLES
                                         WHERE TABLE_SCHEMA = @db
                                           AND TABLE_TYPE = 'BASE TABLE'
                                         ORDER BY TABLE_NAME;
                                         """;
                    DataStudioDriverHelpers.AddParameter(tblCmd, "@db", database);
                    await using (var reader = await tblCmd.ExecuteReaderAsync(ct))
                    {
                        while (await reader.ReadAsync(ct))
                        {
                            var tName = reader.GetString(0);
                            var comment = reader.IsDBNull(1) || string.IsNullOrWhiteSpace(reader.GetString(1)) ? null : reader.GetString(1);
                            long? rows = reader.IsDBNull(2) ? null : Convert.ToInt64(reader.GetValue(2), CultureInfo.InvariantCulture);
                            tableMeta[tName] = (comment, rows, new List<ErDiagramColumnNode>());
                        }
                    }
                }

                await using (var colCmd = conn.CreateCommand())
                {
                    colCmd.CommandText = """
                                         SELECT TABLE_NAME,
                                                COLUMN_NAME,
                                                COLUMN_TYPE,
                                                IS_NULLABLE,
                                                COLUMN_KEY,
                                                COLUMN_COMMENT
                                         FROM information_schema.COLUMNS
                                         WHERE TABLE_SCHEMA = @db
                                         ORDER BY TABLE_NAME, ORDINAL_POSITION;
                                         """;
                    DataStudioDriverHelpers.AddParameter(colCmd, "@db", database);
                    await using (var reader = await colCmd.ExecuteReaderAsync(ct))
                    {
                        while (await reader.ReadAsync(ct))
                        {
                            var tName = reader.GetString(0);
                            if (!tableMeta.TryGetValue(tName, out var entry))
                            {
                                continue;
                            }

                            var colName = reader.GetString(1);
                            entry.Cols.Add(new ErDiagramColumnNode(
                                Name: colName,
                                DataType: reader.GetString(2),
                                Nullable: string.Equals(reader.GetString(3), "YES", StringComparison.OrdinalIgnoreCase),
                                IsPrimaryKey: string.Equals(reader.GetString(4), "PRI", StringComparison.OrdinalIgnoreCase),
                                IsForeignKey: fkColSet.Contains($"{tName}.{colName}"),
                                Comment: reader.IsDBNull(5) || string.IsNullOrWhiteSpace(reader.GetString(5)) ? null : reader.GetString(5)));
                        }
                    }
                }

                var tables = tableMeta
                    .Select(kv => new ErDiagramTableNode(
                        Name: kv.Key,
                        Schema: database,
                        Comment: kv.Value.Comment,
                        EstimatedRows: kv.Value.Rows,
                        Columns: kv.Value.Cols.ToArray()))
                    .ToArray();

                var relations = fkGroups
                    .Select(kv =>
                    {
                        var sepIdx = kv.Key.IndexOf("::", StringComparison.Ordinal);
                        var cName = sepIdx >= 0 ? kv.Key[(sepIdx + 2)..] : kv.Key;
                        return new ErDiagramRelationEdge(
                            Name: cName,
                            ConstraintName: cName,
                            SourceSchema: database,
                            SourceTable: kv.Value.SrcTable,
                            SourceColumns: kv.Value.SrcCols.ToArray(),
                            TargetSchema: kv.Value.TgtSchema,
                            TargetTable: kv.Value.TgtTable,
                            TargetColumns: kv.Value.TgtCols.ToArray(),
                            OnDelete: kv.Value.OnDel,
                            OnUpdate: kv.Value.OnUpd);
                    })
                    .ToArray();

                return new ErDiagramResponse(DataStudioEngines.MySql, database, database, tables, relations);
            }
            finally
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

    /// <summary>
    /// 提取 SQLite 数据库全部表节点与外键关系边
    /// </summary>
    /// <param name="settings">SQLite 连接参数</param>
    /// <param name="schema">模式名称默认 main</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>逆向 ER 图数据</returns>
    private static async Task<ErDiagramResponse> BuildSqliteErDiagramAsync(
        DataStudioConnectionSettings settings,
        string schema,
        CancellationToken ct)
    {
        var fileInfo = SqliteFileProbe.Inspect(settings.SqliteFilePath);
        if (fileInfo.SizeBytes == 0)
        {
            return new ErDiagramResponse(DataStudioEngines.Sqlite, "main", schema, [], []);
        }

        await using (var conn = await SchemaConnectionHelper.OpenSqliteConnectionAsync(settings, readOnly: true, 15, ct))
        {
            var tableDdls = new List<(string Name, string? Sql)>();
            await using (var tblCmd = conn.CreateCommand())
            {
                tblCmd.CommandText = """
                                     SELECT name, sql
                                     FROM sqlite_master
                                     WHERE type = 'table'
                                       AND name NOT LIKE 'sqlite_%'
                                     ORDER BY name;
                                     """;
                await using (var reader = await tblCmd.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        tableDdls.Add((reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1)));
                    }
                }
            }

            var tables = new List<ErDiagramTableNode>(tableDdls.Count);
            var relations = new List<ErDiagramRelationEdge>();

            foreach (var (tName, tSql) in tableDdls)
            {
                var parsed = SqliteDdlParser.ParseCreateTable(tSql);
                var qTbl = DataStudioDriverHelpers.QuoteDoubleQuote(tName);
                var fkCols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                var fkGroups = new Dictionary<int, (string RefTable, List<string> Cols, List<string> RefCols, string OnUpdate, string OnDelete)>();
                await using (var fkCmd = conn.CreateCommand())
                {
                    fkCmd.CommandText = $"PRAGMA foreign_key_list({qTbl});";
                    await using (var reader = await fkCmd.ExecuteReaderAsync(ct))
                    {
                        while (await reader.ReadAsync(ct))
                        {
                            var id = reader.GetInt32(0);
                            var refTbl = reader.GetString(2);
                            var srcCol = reader.GetString(3);
                            var tgtCol = reader.IsDBNull(4) ? "id" : reader.GetString(4);
                            var onUpd = reader.IsDBNull(5) ? "NO ACTION" : reader.GetString(5);
                            var onDel = reader.IsDBNull(6) ? "NO ACTION" : reader.GetString(6);
                            fkCols.Add(srcCol);
                            if (!fkGroups.TryGetValue(id, out var grp))
                            {
                                grp = (refTbl, new List<string>(), new List<string>(), onUpd, onDel);
                                fkGroups[id] = grp;
                            }

                            grp.Cols.Add(srcCol);
                            grp.RefCols.Add(tgtCol);
                        }
                    }
                }

                foreach (var kv in fkGroups.OrderBy(static p => p.Key))
                {
                    var sqFkName = $"fk_{tName}_{kv.Key + 1}";
                    relations.Add(new ErDiagramRelationEdge(
                        Name: sqFkName,
                        ConstraintName: sqFkName,
                        SourceSchema: schema,
                        SourceTable: tName,
                        SourceColumns: kv.Value.Cols.ToArray(),
                        TargetSchema: schema,
                        TargetTable: kv.Value.RefTable,
                        TargetColumns: kv.Value.RefCols.ToArray(),
                        OnDelete: kv.Value.OnDelete,
                        OnUpdate: kv.Value.OnUpdate));
                }

                var cols = new List<ErDiagramColumnNode>();
                await using (var colCmd = conn.CreateCommand())
                {
                    colCmd.CommandText = $"PRAGMA table_info({qTbl});";
                    await using (var reader = await colCmd.ExecuteReaderAsync(ct))
                    {
                        while (await reader.ReadAsync(ct))
                        {
                            var colName = reader.GetString(1);
                            var dType = reader.IsDBNull(2) || string.IsNullOrWhiteSpace(reader.GetString(2))
                                ? "ANY"
                                : reader.GetString(2);
                            var notNull = !reader.IsDBNull(3) && reader.GetInt32(3) != 0;
                            var pk = !reader.IsDBNull(5) && reader.GetInt32(5) > 0;
                            parsed.ColumnComments.TryGetValue(colName, out var colComment);
                            cols.Add(new ErDiagramColumnNode(
                                Name: colName,
                                DataType: dType,
                                Nullable: !notNull && !pk,
                                IsPrimaryKey: pk,
                                IsForeignKey: fkCols.Contains(colName),
                                Comment: colComment));
                        }
                    }
                }

                var estRows = fileInfo.SizeBytes <= SqliteEagerRowCountLimitBytes
                    ? await TryCountSqliteRowsAsync(conn, tName, ct)
                    : null;

                tables.Add(new ErDiagramTableNode(
                    Name: tName,
                    Schema: schema,
                    Comment: parsed.TableComment,
                    EstimatedRows: estRows,
                    Columns: cols.ToArray()));
            }

            return new ErDiagramResponse(DataStudioEngines.Sqlite, "main", schema, tables.ToArray(), relations.ToArray());
        }
    }

    /// <summary>
    /// 将 PostgreSQL pg_constraint 外键动作单字符码转换为标准 SQL 规则名
    /// </summary>
    /// <param name="code">单字符规则代码</param>
    /// <returns>标准 SQL 动作文本</returns>
    private static string MapPgFkAction(string code) => code switch
    {
        "c" => "CASCADE",
        "r" => "RESTRICT",
        "n" => "SET NULL",
        "d" => "SET DEFAULT",
        _ => "NO ACTION",
    };

    /// <summary>
    /// 剥离 PostgreSQL pg_get_constraintdef 返回的 CHECK (...) 外层包装与附加标志
    /// </summary>
    /// <param name="conDef">原始约束定义文本</param>
    /// <returns>纯净的检查布尔表达式</returns>
    private static string UnwrapPgCheckExpression(string conDef)
    {
        var text = conDef.Trim();
        text = Regex.Replace(text, @"(?i)\s+NOT\s+VALID\s*$", string.Empty, RegexOptions.CultureInvariant);
        text = Regex.Replace(text, @"(?i)\s+NO\s+INHERIT\s*$", string.Empty, RegexOptions.CultureInvariant);
        if (text.StartsWith("CHECK", StringComparison.OrdinalIgnoreCase))
        {
            text = text[5..].Trim();
        }

        if (text.StartsWith('(') && text.EndsWith(')') && text.Length >= 2)
        {
            text = text[1..^1].Trim();
        }

        return text;
    }

    /// <summary>
    /// 解析命名空间管理请求中的组合动作名或分离的目标类别与操作名
    /// </summary>
    /// <param name="request">命名空间请求</param>
    /// <returns>目标类别与规范化动作二元组</returns>
    private static (string TargetKind, string Operation) ResolveNamespaceTargetAndOperation(NamespaceManageRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.Action))
        {
            return request.Action.Trim() switch
            {
                "createDatabase" => ("database", "create"),
                "alterDatabase" => ("database", "alter"),
                "renameDatabase" => ("database", "rename"),
                "dropDatabase" => ("database", "drop"),
                "createSchema" => ("schema", "create"),
                "renameSchema" => ("schema", "rename"),
                "alterSchema" or "alterSchemaOwner" => ("schema", "alter"),
                "dropSchema" => ("schema", "drop"),
                var other => ((request.TargetKind ?? "database").Trim().ToLowerInvariant(), other.ToLowerInvariant()),
            };
        }

        return (
            (request.TargetKind ?? "database").Trim().ToLowerInvariant(),
            (request.Operation ?? "create").Trim().ToLowerInvariant());
    }

    /// <summary>
    /// 将 PostgreSQL EXCLUDE 约束定义拆解为索引方法, 结构化元素数组与可选 WHERE 谓词
    /// </summary>
    /// <param name="name">排他约束名称</param>
    /// <param name="conDef">pg_get_constraintdef 文本</param>
    /// <returns>排他约束设计记录</returns>
    private static TableExcludeDesign ParsePgExcludeConstraint(string name, string conDef)
    {
        var match = Regex.Match(
            conDef.Trim(),
            @"(?is)^EXCLUDE\s+(?:USING\s+(?<method>[A-Za-z0-9_]+)\s*)?\((?<elems>.+)\)(?:\s+WHERE\s*\((?<where>.+)\))?$",
            RegexOptions.CultureInvariant);
        if (!match.Success)
        {
            return new TableExcludeDesign(name, OriginalName: name, Definition: conDef);
        }

        var method = string.IsNullOrWhiteSpace(match.Groups["method"].Value) ? "gist" : match.Groups["method"].Value;
        var elemsRaw = match.Groups["elems"].Value.Trim();
        var whereClause = string.IsNullOrWhiteSpace(match.Groups["where"].Value) ? null : match.Groups["where"].Value.Trim();

        var parsedElements = new List<TableExcludeElementDesign>();
        foreach (var part in elemsRaw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var withIdx = part.LastIndexOf(" WITH ", StringComparison.OrdinalIgnoreCase);
            if (withIdx > 0)
            {
                parsedElements.Add(new TableExcludeElementDesign(
                    Expression: part[..withIdx].Trim(),
                    Operator: part[(withIdx + 6)..].Trim()));
            }
            else
            {
                parsedElements.Add(new TableExcludeElementDesign(part, "="));
            }
        }

        return new TableExcludeDesign(
            Name: name,
            OriginalName: name,
            IndexMethod: method,
            Elements: parsedElements.ToArray(),
            Definition: elemsRaw,
            WhereClause: whereClause);
    }

    /// <summary>
    /// 还原 pg_get_indexdef 单列输出中的外层双引号
    /// </summary>
    /// <param name="colExpr">单列索引定义片段</param>
    /// <returns>还原后的列名或保留复杂函数表达式</returns>
    private static string UnquotePgIndexColumn(string colExpr)
    {
        var t = colExpr.Trim();
        if (t.Length >= 2 && t[0] == '"' && t[^1] == '"' && !t[1..^1].Contains('('))
        {
            return t[1..^1].Replace("\"\"", "\"", StringComparison.Ordinal);
        }

        return t;
    }

    /// <summary>
    /// 从 pg_get_ruledef 完整 CREATE RULE 文本中提取可选 WHERE 条件与 DO 动作主体
    /// </summary>
    /// <param name="ruleDef">原始规则 DDL</param>
    /// <returns>WHERE 表达式与命令动作二元组</returns>
    private static (string? WhereClause, string Command) ExtractPgRuleBody(string ruleDef)
    {
        var match = Regex.Match(
            ruleDef.Trim().TrimEnd(';'),
            @"(?is)\bON\s+(?:SELECT|INSERT|UPDATE|DELETE)\s+TO\s+.+?(?:\s+WHERE\s+(?<where>.+?))?\s+DO\s+(?:INSTEAD\s+|ALSO\s+)?(?<cmd>.+)$",
            RegexOptions.CultureInvariant);
        if (!match.Success)
        {
            return (null, "NOTHING");
        }

        var whereText = string.IsNullOrWhiteSpace(match.Groups["where"].Value) ? null : match.Groups["where"].Value.Trim();
        var cmdText = match.Groups["cmd"].Value.Trim();
        return (whereText, cmdText);
    }

    /// <summary>
    /// 使用单条目录 SQL 拉取 PostgreSQL 指定 Schema 下全部表与视图的列名, 类型, 注释及主键标记
    /// </summary>
    /// <param name="settings">目标库连接参数</param>
    /// <param name="schema">模式名称</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>原样保留大小写的轻量补全列元数据数组</returns>
    private static async Task<AutocompleteColumnItem[]> ListPostgresAutocompleteColumnsAsync(
        DataStudioConnectionSettings settings,
        string schema,
        CancellationToken ct)
    {
        var items = new List<AutocompleteColumnItem>(128);
        await using (var conn = await SchemaConnectionHelper.OpenPostgresConnectionAsync(settings, 20, ct))
        {
            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandTimeout = 20;
                cmd.CommandText = """
                                  SELECT c.relname AS table_name,
                                         a.attname AS column_name,
                                         pg_catalog.format_type(a.atttypid, a.atttypmod) AS data_type,
                                         pg_catalog.col_description(c.oid, a.attnum) AS col_comment,
                                         EXISTS (
                                             SELECT 1
                                             FROM pg_catalog.pg_index ix
                                             WHERE ix.indrelid = c.oid
                                               AND ix.indisprimary
                                               AND a.attnum = ANY(ix.indkey)
                                         ) AS is_pk
                                  FROM pg_catalog.pg_class c
                                  JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                                  JOIN pg_catalog.pg_attribute a ON a.attrelid = c.oid
                                  WHERE n.nspname = @schema
                                    AND c.relkind IN ('r', 'p', 'f', 'v', 'm')
                                    AND NOT c.relispartition
                                    AND a.attnum > 0
                                    AND NOT a.attisdropped
                                  ORDER BY c.relname, a.attnum;
                                  """;
                DataStudioDriverHelpers.AddParameter(cmd, "@schema", schema);
                await using (var reader = await cmd.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        items.Add(new AutocompleteColumnItem(
                            Table: reader.GetString(0),
                            Column: reader.GetString(1),
                            DataType: reader.GetString(2),
                            Comment: reader.IsDBNull(3) ? null : reader.GetString(3),
                            IsPrimaryKey: reader.GetBoolean(4)));
                    }
                }
            }
        }

        return items.ToArray();
    }

    /// <summary>
    /// 使用单条目录 SQL 拉取 MySQL 指定数据库下全部表与视图的列名, 类型, 注释及主键标记
    /// </summary>
    /// <param name="settings">目标库连接参数</param>
    /// <param name="database">数据库名称</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>轻量补全列元数据数组</returns>
    private static async Task<AutocompleteColumnItem[]> ListMySqlAutocompleteColumnsAsync(
        DataStudioConnectionSettings settings,
        string database,
        CancellationToken ct)
    {
        var items = new List<AutocompleteColumnItem>(128);
        await using (var conn = await SchemaConnectionHelper.OpenMySqlConnectionAsync(settings, 20, ct))
        {
            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandTimeout = 20;
                cmd.CommandText = """
                                  SELECT TABLE_NAME,
                                         COLUMN_NAME,
                                         COLUMN_TYPE,
                                         COLUMN_COMMENT,
                                         COLUMN_KEY
                                  FROM information_schema.COLUMNS
                                  WHERE TABLE_SCHEMA = @db
                                  ORDER BY TABLE_NAME, ORDINAL_POSITION;
                                  """;
                DataStudioDriverHelpers.AddParameter(cmd, "@db", database);
                await using (var reader = await cmd.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        var comment = reader.IsDBNull(3) || string.IsNullOrWhiteSpace(reader.GetString(3))
                            ? null
                            : reader.GetString(3);
                        var isPk = !reader.IsDBNull(4) &&
                                   string.Equals(reader.GetString(4), "PRI", StringComparison.OrdinalIgnoreCase);
                        items.Add(new AutocompleteColumnItem(
                            Table: reader.GetString(0),
                            Column: reader.GetString(1),
                            DataType: reader.GetString(2),
                            Comment: comment,
                            IsPrimaryKey: isPk));
                    }
                }
            }
        }

        return items.ToArray();
    }

    /// <summary>
    /// 使用单条表值 PRAGMA 目录 SQL 一次性提取 SQLite 全部表与视图的列名, 类型, 建表行内注释及主键标记
    /// </summary>
    /// <param name="settings">SQLite 连接参数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>轻量补全列元数据数组</returns>
    private static async Task<AutocompleteColumnItem[]> ListSqliteAutocompleteColumnsAsync(
        DataStudioConnectionSettings settings,
        CancellationToken ct)
    {
        var fileInfo = SqliteFileProbe.Inspect(settings.SqliteFilePath);
        if (fileInfo.SizeBytes == 0)
        {
            return [];
        }

        await using (var conn = await SchemaConnectionHelper.OpenSqliteConnectionAsync(settings, readOnly: true, 15, ct))
        {
            try
            {
                return await QuerySqliteAutocompleteColumnsCoreAsync(conn, includeViews: true, ct);
            }
            catch (SqliteException)
            {
                return await QuerySqliteAutocompleteColumnsCoreAsync(conn, includeViews: false, ct);
            }
        }
    }

    /// <summary>
    /// 在已打开的只读 SQLite 连接上通过单条 sqlite_master JOIN pragma_table_info 查询收集全部列定义
    /// </summary>
    /// <param name="conn">只读 SQLite 连接</param>
    /// <param name="includeViews">是否同时包含视图列, 存在失效视图时可回退仅查物理表</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>轻量补全列元数据数组</returns>
    private static async Task<AutocompleteColumnItem[]> QuerySqliteAutocompleteColumnsCoreAsync(
        SqliteConnection conn,
        bool includeViews,
        CancellationToken ct)
    {
        var items = new List<AutocompleteColumnItem>(64);
        var commentCache = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);

        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = includeViews
                ? """
                  SELECT m.name,
                         p.name,
                         COALESCE(NULLIF(p.type, ''), 'ANY'),
                         m.sql,
                         p.pk
                  FROM sqlite_master m
                  JOIN pragma_table_info(m.name) p
                  WHERE m.type IN ('table', 'view')
                    AND m.name NOT LIKE 'sqlite_%'
                  ORDER BY m.name, p.cid;
                  """
                : """
                  SELECT m.name,
                         p.name,
                         COALESCE(NULLIF(p.type, ''), 'ANY'),
                         m.sql,
                         p.pk
                  FROM sqlite_master m
                  JOIN pragma_table_info(m.name) p
                  WHERE m.type = 'table'
                    AND m.name NOT LIKE 'sqlite_%'
                  ORDER BY m.name, p.cid;
                  """;

            await using (var reader = await cmd.ExecuteReaderAsync(ct))
            {
                while (await reader.ReadAsync(ct))
                {
                    var tableName = reader.GetString(0);
                    var colName = reader.GetString(1);
                    var dataType = reader.GetString(2);
                    var ddl = reader.IsDBNull(3) ? null : reader.GetString(3);
                    var isPk = !reader.IsDBNull(4) && reader.GetInt32(4) > 0;

                    if (!commentCache.TryGetValue(tableName, out var colComments))
                    {
                        colComments = SqliteDdlParser.ParseCreateTable(ddl).ColumnComments;
                        commentCache[tableName] = colComments;
                    }

                    colComments.TryGetValue(colName, out var comment);
                    items.Add(new AutocompleteColumnItem(
                        Table: tableName,
                        Column: colName,
                        DataType: dataType,
                        Comment: comment,
                        IsPrimaryKey: isPk));
                }
            }
        }

        return items.ToArray();
    }
}
