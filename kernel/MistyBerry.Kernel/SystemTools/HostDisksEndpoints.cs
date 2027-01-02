using System.Globalization;
using System.Text.Json;
using MistyBerry.HostBridge;
using MistyBerry.HostBridge.Disks;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.SystemTools;

namespace MistyBerry.Kernel.Core;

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
            api.WithAccess("mistyberry-disks", () => api.HostResult(api.DiskTopology))));
        routes.MapGet("/system/host/disks/smart", invoke(api =>
            api.WithAccess("mistyberry-disks", () => api.HostResult(api.DiskSmart))));
        routes.MapGet("/system/host/disks/smart/overview", invoke(api =>
            api.WithAccess("mistyberry-disks", api.DiskSmartOverview)));
        routes.MapGet("/system/host/disks/smart/assets/{id}/snapshots", invoke(api =>
            api.WithAccess("mistyberry-disks", api.DiskSmartSnapshots)));
        routes.MapPost("/system/host/disks/smart/probe", invoke(api =>
            api.WithAccess("mistyberry-disks", () => api.HostResult(api.DiskSmartProbe))));
        routes.MapPost("/system/host/disks/smart/selftest", invoke(api =>
            api.WithSudoAccess("mistyberry-disks", () => api.HostResult(api.DiskSmartSelfTest), "disks.smart.selftest")));
        routes.MapGet("/system/host/disks/smart/dictionary", invoke(api =>
            api.WithAccess("mistyberry-disks", api.DiskSmartDictionaryList)));
        routes.MapPost("/system/host/disks/smart/dictionary", invoke(api =>
            api.WithAccess("mistyberry-disks", api.DiskSmartDictionarySave)));
        routes.MapPut("/system/host/disks/smart/settings", invoke(api =>
            api.WithAccess("mistyberry-disks", api.DiskSmartSettingsUpdate)));
        routes.MapGet("/system/host/disks/operations/journal", invoke(api =>
            api.WithAccess("mistyberry-disks", () => api.HostResult(api.DiskJournal))));
        routes.MapPost("/system/host/disks/operations/preview", invoke(api =>
            api.WithSudoAccess("mistyberry-disks", () => api.HostResult(() => api.DiskOperation(false)), "disks.preview")));
        routes.MapPost("/system/host/disks/operations/submit", invoke(api =>
            api.WithSudoAccess("mistyberry-disks", () => api.HostResult(() => api.DiskOperation(true)), "disks.submit")));
    }

    /// <summary>
    /// 读取持久化 SMART 中文健康概览, 活跃告警与巡检策略
    /// </summary>
    /// <returns>SMART 概览响应</returns>
    private async Task<IResult> DiskSmartOverview()
    {
        var overview = await HostDiskSmartService.GetOverviewAsync(Ops, Ct);
        return Results.Json(overview, KernelJsonContext.Default.HostSmartOverviewDto);
    }

    /// <summary>
    /// 查询单块物理磁盘资产的历史 SMART 快照趋势
    /// </summary>
    /// <returns>历史快照数组响应</returns>
    private async Task<IResult> DiskSmartSnapshots()
    {
        var rawId = context.Request.RouteValues["id"] as string;
        if (!long.TryParse(rawId, NumberStyles.None, CultureInfo.InvariantCulture, out var assetId))
        {
            return Error(400, "validation_failed");
        }
        var limit = HostCount("limit", 60);
        var items = await HostDiskSmartService.ListSnapshotsAsync(Ops, assetId, limit, Ct);
        return items == null
            ? Error(404, "not_found")
            : Results.Json(items, KernelJsonContext.Default.HostSmartSnapshotDtoArray);
    }

    /// <summary>
    /// 实时采集物理磁盘 SMART 原始报告并使用中文知识库解码归档
    /// </summary>
    /// <returns>更新后的 SMART 概览响应</returns>
    private async Task<IResult> DiskSmartProbe()
    {
        var input = context.Request.ContentLength is > 0
            ? await Read(KernelJsonContext.Default.HostSmartProbeInput)
            : new HostSmartProbeInput();
        var settings = await HostDiskSmartService.GetOrCreateSettingsAsync(Ops, Ct);
        var allowWake = input.AllowWake ?? string.Equals(settings.StandbyPolicy, "AllowWake", StringComparison.OrdinalIgnoreCase);
        var smartReq = new HostSmartReadRequest(
            string.IsNullOrWhiteSpace(input.DevicePath) ? null : input.DevicePath.Trim(),
            allowWake ? HostSmartPowerPolicy.AllowWake : HostSmartPowerPolicy.SkipSleeping);
        var json = HostBridgeJsonContext.Default;
        var topology = HostBridge.IsSocketPresent
            ? await HostBridge.InvokeAsync("host.disks.topology", null, json.HostStorageTopologySnapshot, Ct)
            : new HostStorageTopologyInspector(readLuksMetadata: false).InspectTopology(hostAgentConnected: false);
        var reports = HostBridge.IsSocketPresent
            ? await HostBridge.InvokeAsync("host.disks.smart",
                JsonSerializer.Serialize(smartReq, json.HostSmartReadRequest), json.HostSmartDeviceReportArray, Ct)
            : await new HostNativeSmartReader().ReadSmartAsync(smartReq, Ct);
        var overview = await HostDiskSmartService.PersistReportsAsync(Ops, reports, topology, "manual", Ct);
        return Results.Json(overview, KernelJsonContext.Default.HostSmartOverviewDto);
    }

    /// <summary>
    /// 通过特权宿主代理下发非破坏性 SMART 硬件自检或中止指令
    /// </summary>
    /// <returns>自检受理回执</returns>
    private async Task<IResult> DiskSmartSelfTest()
    {
        if (!HostBridge.IsSocketPresent)
        {
            return Error(503, "host_bridge_unavailable");
        }
        var input = await Read(HostBridgeJsonContext.Default.HostSmartSelfTestRequest);
        var mode = (input.Mode ?? "").Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(input.DevicePath) || mode is not ("short" or "extended" or "abort"))
        {
            return Error(400, "validation_failed");
        }
        var normalized = new HostSmartSelfTestRequest(input.DevicePath.Trim(), mode);
        AuditTarget = normalized.DevicePath;
        var result = await HostBridge.InvokeAsync("host.disks.smart.selftest",
            JsonSerializer.Serialize(normalized, HostBridgeJsonContext.Default.HostSmartSelfTestRequest),
            HostBridgeJsonContext.Default.HostActionResultPayload, Ct);
        return Results.Json(new HostSmartSelfTestResultDto(normalized.DevicePath, mode, result.Ok, result.Output),
            KernelJsonContext.Default.HostSmartSelfTestResultDto);
    }

    /// <summary>
    /// 分页检索 SMART 中文指标知识库
    /// </summary>
    /// <returns>分页词典响应</returns>
    private async Task<IResult> DiskSmartDictionaryList()
    {
        var q = context.Request.Query;
        var page = HostCount("page", 1);
        var pageSize = HostCount("pageSize", 50);
        var result = await HostDiskSmartService.ListDictionaryAsync(
            Ops,
            page,
            pageSize,
            q["protocol"].FirstOrDefault(),
            q["category"].FirstOrDefault(),
            q["keyword"].FirstOrDefault(),
            Ct);
        return Results.Json(result, KernelJsonContext.Default.HostSmartDictionaryPageDto);
    }

    /// <summary>
    /// 新增自定义 SMART 中文词条或更新既有词条
    /// </summary>
    /// <returns>保存后的词条响应</returns>
    private async Task<IResult> DiskSmartDictionarySave()
    {
        var input = await Read(KernelJsonContext.Default.SaveHostSmartDictionaryInput);
        var (status, errorCode, item) = await HostDiskSmartService.SaveDictionaryEntryAsync(Ops, input, Ct);
        return errorCode != null || item == null
            ? Error(status, errorCode ?? "validation_failed")
            : Results.Json(item, KernelJsonContext.Default.HostSmartDictionaryItemDto);
    }

    /// <summary>
    /// 更新磁盘 SMART 定时巡检与温度告警设置
    /// </summary>
    /// <returns>更新后的设置响应</returns>
    private async Task<IResult> DiskSmartSettingsUpdate()
    {
        var input = await Read(KernelJsonContext.Default.SaveHostDiskInspectionSettingsInput);
        var (status, errorCode, settings) = await HostDiskSmartService.UpdateSettingsAsync(Ops, input, Ct);
        return errorCode != null || settings == null
            ? Error(status, errorCode ?? "validation_failed")
            : Results.Json(settings, KernelJsonContext.Default.HostDiskInspectionSettingsDto);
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
