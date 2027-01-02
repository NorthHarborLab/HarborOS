using MistyBerry.AppSdk;

namespace MistyBerry.DataStudio;

/// <summary>
/// 注册 MistyBerry DB 2.0 多引擎目录内省, 表/视图/例程/用户可视化设计器, 会话监控与结构同步 Minimal API 路由
/// </summary>
internal static class SchemaEndpoints
{
    /// <summary>
    /// 向宿主 WebApplication 挂载全部 /v2 目录, 可视化设计器, 权限矩阵, 会话监控与结构同步端点
    /// </summary>
    /// <param name="app">Minimal API 应用构建实例</param>
    /// <param name="studio">连接档案与凭据协调服务</param>
    /// <param name="sdk">内核 SDK 客户端</param>
    /// <returns>完成路由挂载的 WebApplication 实例</returns>
    public static WebApplication MapSchemaEndpoints(
        this WebApplication app,
        Studio studio,
        IMistyBerryKernelSdkClient sdk)
    {
        var catalog = new CatalogExplorerService(studio, sdk);
        var tableCompiler = new TableDesignerDdlCompiler(studio, sdk);
        var objectDesigner = new ObjectAndUserDesignerService(studio, sdk);
        var structureSync = new StructureSyncService(studio, sdk);

        // 1. 多引擎目录层级, 命名空间管理, 富对象列表, 表子特性树与逆向 ER 图
        app.MapPost("/v2/catalog/hierarchy", (HttpContext ctx, CatalogHierarchyRequest req, CancellationToken ct) =>
            catalog.GetHierarchyAsync(ctx.GetMistyBerryCaller().AccountId, req, ct));

        app.MapPost("/v2/catalog/namespace/manage", (HttpContext ctx, NamespaceManageRequest req, CancellationToken ct) =>
            catalog.ManageNamespaceAsync(ctx.GetMistyBerryCaller().AccountId, req, ct));

        app.MapPost("/v2/catalog/objects", (HttpContext ctx, CatalogObjectsRequest req, CancellationToken ct) =>
            catalog.ListRichObjectsAsync(ctx.GetMistyBerryCaller().AccountId, req, ct));

        app.MapPost("/v2/catalog/autocomplete-columns", (HttpContext ctx, AutocompleteColumnsRequest req, CancellationToken ct) =>
            catalog.ListAutocompleteColumnsAsync(ctx.GetMistyBerryCaller().AccountId, req, ct));

        app.MapPost("/v2/catalog/table-subfeatures", (HttpContext ctx, TableSubfeaturesRequest req, CancellationToken ct) =>
            catalog.InspectTableSubfeaturesAsync(ctx.GetMistyBerryCaller().AccountId, req, ct));

        app.MapPost("/v2/catalog/er-diagram", (HttpContext ctx, ErDiagramRequest req, CancellationToken ct) =>
            catalog.BuildErDiagramAsync(ctx.GetMistyBerryCaller().AccountId, req, ct));

        // 2. 表可视化设计器, 物理字段重排与表运维工具
        app.MapPost("/v2/designers/table/save", (HttpContext ctx, TableDesignerSaveRequest req, CancellationToken ct) =>
            tableCompiler.SaveTableAsync(ctx.GetMistyBerryCaller().AccountId, req, ct));

        app.MapPost("/v2/designers/table/reorder-columns", (HttpContext ctx, TableColumnReorderRequest req, CancellationToken ct) =>
            tableCompiler.ReorderColumnsAsync(ctx.GetMistyBerryCaller().AccountId, req, ct));

        app.MapPost("/v2/designers/table/maintain", (HttpContext ctx, TableMaintainRequest req, CancellationToken ct) =>
            tableCompiler.MaintainTableAsync(ctx.GetMistyBerryCaller().AccountId, req, ct));

        // 3. 视图/物化视图设计器与函数/存储过程/定时事件设计器及运行器
        app.MapPost("/v2/designers/view/inspect", (HttpContext ctx, ViewInspectRequest req, CancellationToken ct) =>
            objectDesigner.InspectViewAsync(ctx.GetMistyBerryCaller().AccountId, req, ct));

        app.MapPost("/v2/designers/view/save", (HttpContext ctx, ViewSaveRequest req, CancellationToken ct) =>
            objectDesigner.SaveViewAsync(ctx.GetMistyBerryCaller().AccountId, req, ct));

        app.MapPost("/v2/designers/routine/inspect", (HttpContext ctx, RoutineInspectRequest req, CancellationToken ct) =>
            objectDesigner.InspectRoutineAsync(ctx.GetMistyBerryCaller().AccountId, req, ct));

        app.MapPost("/v2/designers/routine/save", (HttpContext ctx, RoutineSaveRequest req, CancellationToken ct) =>
            objectDesigner.SaveRoutineAsync(ctx.GetMistyBerryCaller().AccountId, req, ct));

        app.MapPost("/v2/designers/routine/execute", (HttpContext ctx, RoutineExecuteRequest req, CancellationToken ct) =>
            objectDesigner.ExecuteRoutineAsync(ctx.GetMistyBerryCaller().AccountId, req, ct));

        // 4. 数据库用户/角色与权限矩阵管理
        app.MapPost("/v2/users/list", (HttpContext ctx, DbUsersListRequest req, CancellationToken ct) =>
            objectDesigner.ListUsersAsync(ctx.GetMistyBerryCaller().AccountId, req, ct));

        app.MapPost("/v2/users/inspect", (HttpContext ctx, DbUserInspectRequest req, CancellationToken ct) =>
            objectDesigner.InspectUserAsync(ctx.GetMistyBerryCaller().AccountId, req, ct));

        app.MapPost("/v2/users/save", (HttpContext ctx, DbUserSaveRequest req, CancellationToken ct) =>
            objectDesigner.SaveUserAsync(ctx.GetMistyBerryCaller().AccountId, req, ct));

        app.MapPost("/v2/users/drop", (HttpContext ctx, DbUserDropRequest req, CancellationToken ct) =>
            objectDesigner.DropUserAsync(ctx.GetMistyBerryCaller().AccountId, req, ct));

        // 5. 服务器活跃会话与锁阻塞监控
        app.MapPost("/v2/monitor/sessions", (HttpContext ctx, ServerSessionsRequest req, CancellationToken ct) =>
            objectDesigner.ListSessionsAsync(ctx.GetMistyBerryCaller().AccountId, req, ct));

        app.MapPost("/v2/monitor/kill", (HttpContext ctx, ServerSessionKillRequest req, CancellationToken ct) =>
            objectDesigner.KillSessionAsync(ctx.GetMistyBerryCaller().AccountId, req, ct));

        // 6. 同引擎跨模式/跨库/跨连接结构同步比对与部署
        app.MapPost("/v2/structure-sync/compare", (HttpContext ctx, StructureSyncCompareRequest req, CancellationToken ct) =>
            structureSync.CompareAsync(ctx.GetMistyBerryCaller().AccountId, req, ct));

        app.MapPost("/v2/structure-sync/deploy", (HttpContext ctx, StructureSyncDeployRequest req, CancellationToken ct) =>
            structureSync.DeployAsync(ctx.GetMistyBerryCaller().AccountId, req, ct));

        return app;
    }
}
