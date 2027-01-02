using MistyBerry.AppSdk;

namespace MistyBerry.DataStudio;

/// <summary>
/// 挂载 MistyBerry DB 2.0 数据工作台, 交互式事务, 筛选分析, 查询历史及流式导入导出与数据同步的全部 /v2 端点
/// </summary>
internal static class DataEndpoints
{
    /// <summary>
    /// 将数据工作台与流式引擎路由统一注册到 Minimal API 应用管道
    /// </summary>
    /// <param name="app">Web 应用宿主实例</param>
    /// <param name="studio">连接档案与写入授权协调器</param>
    /// <param name="store">账号隔离的本地配置, 保存查询与历史存储</param>
    /// <param name="sdk">系统内核能力客户端</param>
    /// <param name="txManager">有状态交互式事务会话管理器</param>
    internal static void MapDataEndpoints(
        this WebApplication app,
        Studio studio,
        ProfileStore store,
        IMistyBerryKernelSdkClient sdk,
        TransactionSessionManager txManager)
    {
        var browseAndCrud = new AdvancedBrowseAndCrudService(studio, store, txManager);
        var ioAndSync = new ImportExportAndDataSyncService(studio, sdk);

        app.MapGet("/v2/secrets", (CancellationToken ct) =>
            sdk.ListSecretsAsync(ct));

        var txGroup = app.MapGroup("/v2/transactions");
        txGroup.MapGet("", (HttpContext ctx, CancellationToken _) =>
            txManager.ListAsync(ctx.GetMistyBerryCaller().AccountId));
        txGroup.MapPost("", (HttpContext ctx, CancellationToken _) =>
            txManager.ListAsync(ctx.GetMistyBerryCaller().AccountId));
        txGroup.MapPost("/begin", (HttpContext ctx, TransactionBeginInput input, CancellationToken ct) =>
            txManager.BeginAsync(ctx.GetMistyBerryCaller().AccountId, studio, sdk, input, ct));
        txGroup.MapPost("/commit", (HttpContext ctx, TransactionActionInput input, CancellationToken ct) =>
            txManager.CommitAsync(ctx.GetMistyBerryCaller().AccountId, input, sdk, ct));
        txGroup.MapPost("/rollback", (HttpContext ctx, TransactionActionInput input, CancellationToken ct) =>
            txManager.RollbackAsync(ctx.GetMistyBerryCaller().AccountId, input, sdk, ct));

        var tablesGroup = app.MapGroup("/v2/tables");
        tablesGroup.MapPost("/rows", (HttpContext ctx, TableBrowseV2Input input, CancellationToken ct) =>
            browseAndCrud.BrowseTableRowsAsync(ctx.GetMistyBerryCaller().AccountId, input, ct));
        tablesGroup.MapPost("/count", (HttpContext ctx, TableCountInput input, CancellationToken ct) =>
            browseAndCrud.CountTableRowsAsync(ctx.GetMistyBerryCaller().AccountId, input, ct));
        tablesGroup.MapPost("/cell", (HttpContext ctx, TableCellReadInput input, CancellationToken ct) =>
            browseAndCrud.ReadRawCellAsync(ctx.GetMistyBerryCaller().AccountId, input, ct));
        tablesGroup.MapPost("/mutate", (HttpContext ctx, TableMutateInput input, CancellationToken ct) =>
            browseAndCrud.MutateTableRowsAsync(ctx.GetMistyBerryCaller().AccountId, input, ct));
        tablesGroup.MapPost("/analyze", (HttpContext ctx, TableAnalyzeInput input, CancellationToken ct) =>
            browseAndCrud.AnalyzeTableAsync(ctx.GetMistyBerryCaller().AccountId, input, ct));

        var configGroup = app.MapGroup("/v2/table-configs");
        configGroup.MapPost("/get", (HttpContext ctx, TableConfigQueryInput input) =>
            store.GetTableConfig(ctx.GetMistyBerryCaller().AccountId, input));
        configGroup.MapPost("/save", (HttpContext ctx, TableConfigSaveInput input) =>
            store.SaveTableConfig(ctx.GetMistyBerryCaller().AccountId, input));

        app.MapGet("/v2/saved-queries", (HttpContext ctx, string? connectionId, string? database, string? schema) =>
        {
            var items = store.ListSavedQueries(ctx.GetMistyBerryCaller().AccountId, connectionId, database, schema);
            return new SavedQueryList(items, items.Length);
        });
        app.MapPost("/v2/saved-queries", (HttpContext ctx, SavedQueryInput input) =>
            store.SaveQuery(ctx.GetMistyBerryCaller().AccountId, input));
        app.MapPut("/v2/saved-queries/{id}", (HttpContext ctx, string id, SavedQueryInput input) =>
            store.SaveQuery(ctx.GetMistyBerryCaller().AccountId, input with { Id = id }));
        app.MapDelete("/v2/saved-queries/{id}", (HttpContext ctx, string id) =>
            new DeleteResult(store.DeleteSavedQuery(ctx.GetMistyBerryCaller().AccountId, id)));

        app.MapGet("/v2/query-history", (HttpContext ctx, string? connectionId, int? limit) =>
        {
            var items = store.ListQueryHistory(ctx.GetMistyBerryCaller().AccountId, connectionId, limit ?? 200);
            return new QueryHistoryList(items, items.Length);
        });
        app.MapDelete("/v2/query-history", (HttpContext ctx, string? connectionId) =>
            new DeleteResult(store.ClearQueryHistory(ctx.GetMistyBerryCaller().AccountId, connectionId)));

        var sqlGroup = app.MapGroup("/v2/sql");
        sqlGroup.MapPost("/execute", (HttpContext ctx, SqlExecuteV2Input input, CancellationToken ct) =>
            browseAndCrud.ExecuteSqlAsync(ctx.GetMistyBerryCaller().AccountId, input, ct));
        sqlGroup.MapPost("/explain", (HttpContext ctx, SqlExplainInput input, CancellationToken ct) =>
            browseAndCrud.ExplainSqlAsync(ctx.GetMistyBerryCaller().AccountId, input, ct));

        var ioGroup = app.MapGroup("/v2/io");
        ioGroup.MapPost("/export", (HttpContext ctx, DataExportInput input, CancellationToken ct) =>
            ioAndSync.ExportAsync(ctx.GetMistyBerryCaller().AccountId, input, ct));
        ioGroup.MapPost("/import/preview", (DataImportPreviewInput input, CancellationToken ct) =>
            ioAndSync.PreviewImportAsync(input, ct));
        ioGroup.MapPost("/import/execute", (HttpContext ctx, DataImportExecuteInput input, CancellationToken ct) =>
            ioAndSync.ExecuteImportAsync(ctx.GetMistyBerryCaller().AccountId, input, ct));
        ioGroup.MapPost("/sql-file/execute", (HttpContext ctx, SqlFileExecuteInput input, CancellationToken ct) =>
            ioAndSync.ExecuteSqlFileAsync(ctx.GetMistyBerryCaller().AccountId, input, ct));

        var syncGroup = app.MapGroup("/v2/data-sync");
        syncGroup.MapPost("/compare", (HttpContext ctx, DataSyncCompareInput input, CancellationToken ct) =>
            ioAndSync.CompareDataSyncAsync(ctx.GetMistyBerryCaller().AccountId, input, ct));
        syncGroup.MapPost("/deploy", (HttpContext ctx, DataSyncDeployInput input, CancellationToken ct) =>
            ioAndSync.DeployDataSyncAsync(ctx.GetMistyBerryCaller().AccountId, input, ct));
    }
}
