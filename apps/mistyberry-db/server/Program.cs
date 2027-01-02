using MistyBerry.AppSdk;
using MistyBerry.DataStudio.Drivers;

namespace MistyBerry.DataStudio;

/// <summary>
/// 在应用专属套接字或本地开发回环端口托管数据库工作台
/// </summary>
internal static class Program
{
    /// <summary>
    /// 注册零反射源生成契约, 网关身份管线与数据库工作台路由端点
    /// </summary>
    /// <param name="args">进程启动参数</param>
    public static void Main(string[] args)
    {
        var builder = MistyBerryAppHost.CreateAppBuilder(args);
        builder.AddMistyBerryApp(DbJson.Default);
        var app = builder.Build();

        var runtime = app.Services.GetRequiredService<MistyBerryAppRuntime>();
        var sdk = app.Services.GetRequiredService<IMistyBerryKernelSdkClient>();
        var store = new ProfileStore(runtime.DataDir);
        var studio = new Studio(store, sdk);
        var txManager = new TransactionSessionManager();
        app.Lifetime.ApplicationStopping.Register(txManager.RollbackAll);
        app.Lifetime.ApplicationStopping.Register(RelationalConnectionPool.DisposeAll);

        app.UseMistyBerryGateway();
        app.Use(async (ctx, next) =>
        {
            try
            {
                await next(ctx);
            }
            catch (Exception ex) when (ex is not MistyBerrySdkException and not UnauthorizedAccessException &&
                                       !ctx.Response.HasStarted &&
                                       !ctx.RequestAborted.IsCancellationRequested)
            {
                var (status, code, zh, en) = ex switch
                {
                    DataStudioException e => (e.StatusCode, e.Code, e.Message, MapEnglishErrorMessage(e)),
                    OperationCanceledException => (504, "timeout", "数据库请求超时", "Database operation timed out"),
                    BadHttpRequestException or ArgumentException => (400, "invalid_request", "请求格式错误", "Invalid request"),
                    _ => (502, "db_operation_failed", "数据库操作失败, 请检查连接和参数", "Check connection and parameters")
                };
                ctx.Response.StatusCode = status;
                var english = ctx.Request.Headers.AcceptLanguage.ToString().StartsWith("en", StringComparison.OrdinalIgnoreCase);
                await ctx.Response.WriteAsJsonAsync(
                    new MistyBerrySdkErrorResponse(code, english ? en : zh),
                    MistyBerryAppSdkJsonContext.Default.MistyBerrySdkErrorResponse);
            }
        });

        app.MapGet("/status", () => new RuntimeStatus("ok", "2.1.1"));
        app.MapDataEndpoints(studio, store, sdk, txManager);
        app.MapSchemaEndpoints(studio, sdk);
        app.MapGet("/connections", (HttpContext ctx) =>
        {
            var items = store.List(ctx.GetMistyBerryCaller().AccountId);
            return new ProfileList(items, items.Length);
        });
        app.MapGet("/connections/{id}", (HttpContext ctx, string id) =>
            store.Get(ctx.GetMistyBerryCaller().AccountId, id));
        app.MapPost("/connections", (HttpContext ctx, ProfileInput input, CancellationToken ct) =>
            studio.SaveAsync(ctx.GetMistyBerryCaller().AccountId, null, input, ct));
        app.MapPut("/connections/{id}", (HttpContext ctx, string id, ProfileInput input, CancellationToken ct) =>
            studio.SaveAsync(ctx.GetMistyBerryCaller().AccountId, id, input, ct));
        app.MapDelete("/connections/{id}", (HttpContext ctx, string id, int? version) =>
            studio.Delete(ctx.GetMistyBerryCaller().AccountId, id, version));
        app.MapPost("/connections/{id}/test", (HttpContext ctx, string id, CancellationToken ct) =>
            studio.TestAsync(ctx.GetMistyBerryCaller().AccountId, id, ct));
        app.MapPost("/sqlite/inspect", (HttpContext ctx, GrantInput input, CancellationToken ct) =>
            studio.InspectAsync(ctx.GetMistyBerryCaller().AccountId, input.GrantToken, ct));
        app.MapPost("/sql/script", (GrantInput input, CancellationToken ct) =>
            studio.ScriptAsync(input.GrantToken, ct));
        app.MapPost("/objects", async (HttpContext ctx, ObjectInput input, CancellationToken ct) =>
        {
            var settings = await studio.ResolveAsync(ctx.GetMistyBerryCaller().AccountId, input.ConnectionId, input.SqliteFilePath, ct);
            return await Studio.Driver(settings).ListObjectsAsync(settings, input.Schema, ct);
        });
        app.MapPost("/tables/describe", async (HttpContext ctx, ObjectInput input, CancellationToken ct) =>
        {
            var settings = await studio.ResolveAsync(ctx.GetMistyBerryCaller().AccountId, input.ConnectionId, input.SqliteFilePath, ct);
            return await Studio.Driver(settings).DescribeTableAsync(settings, input.Schema, input.Table ?? "", ct);
        });
        app.MapPost("/tables/rows", async (HttpContext ctx, PageInput input, CancellationToken ct) =>
        {
            var settings = await studio.ResolveAsync(ctx.GetMistyBerryCaller().AccountId, input.ConnectionId, input.SqliteFilePath, ct);
            return await Studio.Driver(settings).BrowseTableAsync(
                settings,
                new(
                    input.Schema,
                    input.Table,
                    input.Page,
                    input.PageSize,
                    input.SortColumn,
                    input.SortOrder,
                    input.FilterColumn,
                    input.FilterOperator,
                    input.FilterValue,
                    input.TimeoutSeconds),
                ct);
        });
        app.MapPost("/sql/execute", (HttpContext ctx, SqlInput input, CancellationToken ct) =>
            studio.ExecuteAsync(ctx.GetMistyBerryCaller().AccountId, input, ct));

        var redis = app.MapGroup("/connections/{id}/redis");
        redis.MapPost("/keys", async (HttpContext ctx, string id, ScanInput input, CancellationToken ct) =>
        {
            using (var client = await studio.RedisAsync(ctx.GetMistyBerryCaller().AccountId, id, null, false, ct))
            {
                return await new RedisOperations(client).ScanAsync(input);
            }
        });
        redis.MapPost("/get", async (HttpContext ctx, string id, KeyInput input, CancellationToken ct) =>
        {
            using (var client = await studio.RedisAsync(ctx.GetMistyBerryCaller().AccountId, id, null, false, ct))
            {
                return await new RedisOperations(client).GetAsync(input.Key);
            }
        });
        redis.MapPost("/save", async (HttpContext ctx, string id, SaveInput input, CancellationToken ct) =>
        {
            using (var client = await studio.RedisAsync(ctx.GetMistyBerryCaller().AccountId, id, "redis.save.authorize", input.ConfirmWrite, ct))
            {
                return await new RedisOperations(client).SaveAsync(input);
            }
        });
        redis.MapPost("/delete", async (HttpContext ctx, string id, KeyInput input, CancellationToken ct) =>
        {
            using (var client = await studio.RedisAsync(ctx.GetMistyBerryCaller().AccountId, id, "redis.delete.authorize", input.ConfirmWrite, ct))
            {
                return new DeleteResult(await client.ExecuteAsync("DEL", input.Key) is "1");
            }
        });
        redis.MapPost("/command", async (HttpContext ctx, string id, CommandInput input, CancellationToken ct) =>
        {
            var command = RedisCommandPolicy.Parse(input.CommandLine);
            RedisCommandPolicy.EnsureAllowed(command);
            using (var client = await studio.RedisAsync(
                       ctx.GetMistyBerryCaller().AccountId,
                       id,
                       command.IsWrite ? "redis.command.authorize" : null,
                       input.ConfirmWrite,
                       ct))
            {
                return await new RedisOperations(client).CommandAsync(command);
            }
        });

        app.Run();
    }

    /// <summary>
    /// 将业务异常稳定错误码映射为面向英文界面的本地化提示文案
    /// </summary>
    /// <param name="e">数据工作台业务异常实例</param>
    /// <returns>对应的英文错误描述文本</returns>
    private static string MapEnglishErrorMessage(DataStudioException e) => e.Code switch
    {
        "db_write_confirmation_required" => "Confirm the change to data or schema before continuing",
        "db_connection_readonly" => "This connection is read-only",
        "db_conflict" => "The connection has changed. Refresh and retry",
        "db_missing" => "Connection profile not found",
        "db_invalid" => "Check the connection name, host, port and options",
        "db_group_invalid" => "Group name must be up to 64 characters without control characters",
        "db_env_color_invalid" => "Environment color must be none, dev, staging or prod",
        "db_engine_unsupported" => "Database engine must be sqlite, postgres, mysql or redis",
        "db_not_relational" => "Select a relational database connection for this operation",
        "db_host_required" => "Database host is required",
        "db_schema_required" => "Database or schema name is required",
        "db_table_required" => "Table name is required",
        "db_target_required" => "Provide a connection ID or an authorized SQLite file token",
        "db_target_invalid" => "Invalid namespace target kind",
        "db_identifier_invalid" => "Database, schema, table or column identifier is invalid",
        "db_literal_invalid" => "SQL literal cannot contain null bytes",
        "db_datatype_invalid" => "Column data type is required",
        "db_expression_invalid" => "Required SQL expression cannot be empty",
        "db_feature_unsupported" => "This feature is not supported by the selected database engine",
        "db_operation_invalid" => "Unsupported database management operation",
        "db_noop_change" => "No schema changes were submitted",
        "db_table_not_found" => "Target table or view was not found",
        "db_view_not_found" => "Target view was not found",
        "db_routine_not_found" => "Target function or procedure was not found",
        "db_event_not_found" => "Target scheduled event was not found",
        "db_user_not_found" => "Target database user or role was not found",
        "db_row_not_found" => "Target row was not found",
        "db_pk_required" => "Primary key value is required to update or delete this row",
        "db_row_match_required" => "Full original row values are required to modify a table without a primary key",
        "db_cell_key_required" => "Primary key or row locator is required to read the raw cell",
        "db_table_columns_empty" => "A table must define at least one column",
        "db_column_order_empty" => "Target column order list cannot be empty",
        "db_index_columns_empty" => "An index must include at least one column",
        "db_partition_invalid" => "Partition strategy or expression is invalid",
        "db_rule_event_invalid" => "Unsupported PostgreSQL rule event",
        "db_trigger_body_invalid" => "Trigger body cannot be empty",
        "db_trigger_event_invalid" => "Trigger must specify at least one valid event",
        "db_routine_body_invalid" => "Routine body is invalid",
        "db_privilege_invalid" => "Unsupported or invalid database privilege keyword",
        "db_pid_invalid" => "Target session PID must be a positive integer",
        "db_filter_operator_invalid" => "Unsupported filter operator",
        "db_filter_too_deep" => "Filter condition tree exceeds the maximum nesting depth",
        "db_filter_too_many_params" => "Filter condition tree exceeds the parameter limit",
        "db_transaction_not_found" => "Interactive transaction was not found or has already closed",
        "db_transaction_expired" => "Interactive transaction timed out due to inactivity and was rolled back",
        "db_transaction_limit_exceeded" => "Too many active interactive transactions for this account",
        "db_transaction_conflict" => "Transaction session conflict. Please retry",
        "db_isolation_invalid" => "Unsupported transaction isolation level",
        "db_query_name_invalid" => "Saved query name must be 1 to 128 characters",
        "db_sql_empty" => "SQL statement text cannot be empty",
        "db_executable_comment" => "Executable MySQL comments are not allowed in batch scripts",
        "db_sync_engine_mismatch" => "Source and target connections must use the same database engine",
        "db_export_format_invalid" => "Unsupported export format",
        "db_export_source_required" => "Select at least one table or provide a custom SELECT query to export",
        "db_export_readonly_sql" => "Custom SQL export allows read-only SELECT queries only",
        "db_import_format_invalid" => "Unsupported import data format",
        "db_import_mode_invalid" => "Unsupported import mode",
        "db_import_empty" => "The import source contains no parseable columns or rows",
        "db_import_no_columns" => "Keep at least one mapped column for import",
        "db_import_key_required" => "Select at least one key column in field mappings for this import mode",
        "db_import_update_no_nonkey" => "Update import mode requires at least one non-key column to update",
        "import_source_required" => "Select an authorized data file or paste raw content to import",
        "import_file_too_large" => "Import file exceeds the 64 MiB safety limit",
        "import_json_invalid" => "JSON import content must be an array of objects",
        "grant_required" => "Authorize the target file in the system file picker first",
        "grant_invalid" => "Invalid file authorization. Select a single regular file",
        "grant_protected" => "The selected file does not exist or is protected by system policy",
        "script_invalid" => "Select a valid .sql script file",
        "script_too_large" => "SQL script file exceeds the size limit",
        "secret_invalid" => "Invalid secret reference",
        "secret_not_accessible" => "Cannot access the selected secret. Authorize it for MistyBerry DB in Secret Vault or re-enter the password directly",
        "sqlite_authorizer" => "Could not enable SQLite file sandbox protection",
        "sqlite_file_io_error" => "Could not read the SQLite database file",
        "sqlite_file_not_found" => "The specified SQLite file does not exist",
        "sqlite_file_readonly" => "Write access to this SQLite file is not authorized",
        "sqlite_file_unreadable" => "Could not read the authorized SQLite file",
        "sqlite_header_invalid" => "The selected file is not a valid SQLite 3 database",
        "sqlite_path_invalid" => "Invalid SQLite file path",
        "sqlite_path_is_directory" => "Select a SQLite file instead of a directory",
        "sqlite_protected" => "Select a regular user database file",
        "redis_command_forbidden" => "This Redis command is blocked by safety policy",
        "redis_command_invalid" => "Enter a valid Redis command",
        "redis_error" => "Redis rejected the command. Check authentication, permissions and arguments",
        "redis_invalid" => "Check the Redis key, TTL and entry values",
        "redis_missing" => "Redis key has expired or does not exist",
        "redis_required" => "Select a Redis connection",
        "redis_type" => "Use the Redis console to inspect this key type",
        "db_query_failed" => e.Message,
        _ => "Database request failed (" + e.Code + ")"
    };
}
