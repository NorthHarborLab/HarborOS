using System.Text.Json;
using Harbor.HostBridge;
using Harbor.HostBridge.Disks;
using Harbor.Kernel.Contracts;

namespace Harbor.Kernel.Core;

/// <summary>
/// 提供磁盘拓扑和受控存储操作
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 注册磁盘查询和提权操作
    /// </summary>
    /// <param name="routes">路由组</param>
    /// <param name="invoke">请求处理器</param>
    internal static void MapHostDisks(RouteGroupBuilder routes, Func<Func<CoreApi, Task<IResult>>, RequestDelegate> invoke)
    {
        routes.MapGet("/system/host/disks/topology", invoke(api =>
            api.WithAccess("harbor-disks", () => api.HostResult(api.DiskTopology))));
        routes.MapGet("/system/host/disks/smart", invoke(api =>
            api.WithAccess("harbor-disks", () => api.HostResult(api.DiskSmart))));
        routes.MapGet("/system/host/disks/operations/journal", invoke(api =>
            api.WithAccess("harbor-disks", () => api.HostResult(api.DiskJournal))));
        routes.MapPost("/system/host/disks/operations/preview", invoke(api =>
            api.WithSudoAccess("harbor-disks", () => api.HostResult(() => api.DiskOperation(false)), "disks.preview")));
        routes.MapPost("/system/host/disks/operations/submit", invoke(api =>
            api.WithSudoAccess("harbor-disks", () => api.HostResult(() => api.DiskOperation(true)), "disks.submit")));
    }

    /// <summary>
    /// 离线时跳过加密卷元数据采集
    /// </summary>
    /// <returns>存储拓扑快照</returns>
    private async Task<IResult> DiskTopology()
    {
        var type = HostBridgeJsonContext.Default.HostStorageTopologySnapshot;
        var snapshot = HostBridge.IsSocketPresent
            ? await HostBridge.InvokeAsync("host.disks.topology", null, type, Ct)
            : new HostStorageTopologyInspector(readLuksMetadata: false).InspectTopology(hostAgentConnected: false);
        return Results.Json(snapshot, type);
    }

    /// <summary>
    /// 查询指定设备或全部设备的健康状态
    /// </summary>
    /// <returns>磁盘健康报告列表</returns>
    private async Task<IResult> DiskSmart()
    {
        var query = context.Request.Query;
        var wake = bool.TryParse(query["includeStandby"], out var include) && include;
        var request = new HostSmartReadRequest(query["devicePath"].FirstOrDefault(),
            wake ? HostSmartPowerPolicy.AllowWake : HostSmartPowerPolicy.SkipSleeping);
        var json = HostBridgeJsonContext.Default;
        var items = HostBridge.IsSocketPresent
            ? await HostBridge.InvokeAsync("host.disks.smart", JsonSerializer.Serialize(request, json.HostSmartReadRequest),
                json.HostSmartDeviceReportArray, Ct)
            : await new HostNativeSmartReader().ReadSmartAsync(request, Ct);
        return Results.Json(new HostSmartReportListResponse(items), KernelJsonContext.Default.HostSmartReportListResponse);
    }

    /// <summary>
    /// 读取最近磁盘操作
    /// </summary>
    /// <returns>操作日志列表</returns>
    private async Task<IResult> DiskJournal()
    {
        var items = HostBridge.IsSocketPresent ? await HostBridge.InvokeAsync("host.disks.journal", null,
            HostBridgeJsonContext.Default.HostDiskOperationExecutionResultArray, Ct) : [];
        return Results.Json(new HostDiskJournalListResponse(items), KernelJsonContext.Default.HostDiskJournalListResponse);
    }

    /// <summary>
    /// 通过宿主代理预检或执行存储操作
    /// </summary>
    /// <param name="submit">是否执行已确认计划</param>
    /// <returns>预检或执行结果</returns>
    private async Task<IResult> DiskOperation(bool submit)
    {
        if (!HostBridge.IsSocketPresent)
        {
            return Error(503, "host_bridge_unavailable");
        }
        var json = HostBridgeJsonContext.Default;
        try
        {
            if (submit)
            {
                var input = await Read(json.HostDiskOperationSubmitRequest);
                var result = await HostBridge.InvokeAsync("host.disks.submit",
                    JsonSerializer.Serialize(input, json.HostDiskOperationSubmitRequest), json.HostDiskOperationExecutionResult, Ct);
                return Results.Json(result, json.HostDiskOperationExecutionResult);
            }
            var plan = await Read(json.HostDiskOperationPreviewRequest);
            var preview = await HostBridge.InvokeAsync("host.disks.preview",
                JsonSerializer.Serialize(plan, json.HostDiskOperationPreviewRequest), json.HostDiskOperationPreviewResult, Ct);
            return Results.Json(preview, json.HostDiskOperationPreviewResult);
        }
        catch (HostBridgeException ex) when (!submit || ex.StatusCode is 400 or 403 or 409)
        {
            return Error(400, "disk_operation_rejected");
        }
    }
}
