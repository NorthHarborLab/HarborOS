using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.SystemTools;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 仅在独立的人工审批流程内应用和撤销服务自启配置
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 在管理员会话中绑定宿主桥和当前服务管理应用
    /// </summary>
    /// <returns>不包含服务配置原文的回执</returns>
    private async Task<IResult> ApprovedServiceAsync()
    {
        if (!User.Profile.IsAdmin || !HostBridge.IsSocketPresent)
        {
            return Error(403, "host_access_denied");
        }
        var input = await Read(KernelJsonContext.Default.JsonObject);
        var unit = input["unit"]?.ToString() ?? "";
        var action = input["action"]?.ToString() ?? "";
        var step = context.Request.RouteValues["step"]?.ToString() ?? "";
        var id = context.Request.RouteValues["operation"]?.ToString() ?? "";
        if (!HostCommandRunner.ValidUnit(unit) || action is not ("enable" or "disable") ||
            step is not ("request" or "apply" or "revert" or "check"))
        {
            return Error();
        }
        var version = await db.QuerySingleOrDefaultAsync(
            "SELECT active_version FROM installed_apps WHERE app_id='host-services' AND enabled=1",
            r => r.GetString(0), null, Ct);
        if (version is null)
        {
            return Error(403, "host_access_denied");
        }
        var json = HostBridgeJsonContext.Default;
        try
        {
            var receipt = await ApprovedService.RunAsync(Governance, SnowflakeId.Parse(User.Profile.Id),
                version, id, unit, action, step, async token =>
                await HostBridge.InvokeAsync("host.services.detail",
                    JsonSerializer.Serialize(new HostServiceDetailPayload(unit), json.HostServiceDetailPayload),
                    json.HostServiceDetailEntry, token) ?? throw new UnauthorizedAccessException(),
                async (change, token) => (await HostBridge.InvokeAsync("host.services.action",
                    JsonSerializer.Serialize(new HostServiceActionPayload(unit, change), json.HostServiceActionPayload),
                    json.HostActionResultPayload, token)).Ok, Ct);
            return Results.Json(receipt, KernelJsonContext.Default.JsonObject);
        }
        catch (UnauthorizedAccessException)
        {
            return GovernanceError(409, "operation_changed");
        }
    }
}

/// <summary>
/// 为自启配置建立独立的可验证快照, 不启动或停止运行中的服务
/// </summary>
internal static class ApprovedService
{
    /// <summary>
    /// 比对原配置和运行状态, 写入前认领且在故障后只允许核验
    /// </summary>
    /// <param name="service">人工治理服务</param>
    /// <param name="actor">已提权的管理员</param>
    /// <param name="version">服务管理应用版本</param>
    /// <param name="id">持久操作号</param>
    /// <param name="unit">服务单元</param>
    /// <param name="action">期望的自启变更</param>
    /// <param name="step">申请, 应用, 撤销或核对</param>
    /// <param name="inspect">宿主只读检查</param>
    /// <param name="write">受限的自启配置方法</param>
    /// <param name="ct">取消信号</param>
    /// <returns>最小操作结果</returns>
    internal static async Task<JsonObject> RunAsync(GovernanceService service, long actor, string version, string id,
        string unit, string action, string step, Func<CancellationToken, Task<HostServiceDetailEntry>> inspect,
        Func<string, CancellationToken, Task<bool>> write, CancellationToken ct)
    {
        const string app = "host-services";
        var before = action == "enable" ? "disabled" : "enabled";
        var after = action == "enable" ? "enabled" : "disabled";
        var snapshot = await inspect(ct);
        if (snapshot.Service.Unit != unit || snapshot.Service.LoadState != "loaded" ||
            snapshot.Service.ActiveState is not ("active" or "inactive") || string.IsNullOrWhiteSpace(snapshot.UnitFileContent))
        {
            throw new UnauthorizedAccessException();
        }
        var digest = Snapshot(snapshot);
        var intent = new OperationIntent(actor, app, version, id, id, "service.configure",
            $"{unit} {before} -> {after}", digest, 0, 600);
        if (step == "request")
        {
            if (snapshot.Service.EnabledState != before)
            {
                throw new UnauthorizedAccessException();
            }
            await service.RequestOperationAsync(intent, ct);
            return await service.OperationReceiptAsync(actor, app, id, false, ct);
        }
        if (await service.FindOperationAsync(actor, app, id, ct) != intent)
        {
            throw new UnauthorizedAccessException();
        }
        var receipt = await service.OperationReceiptAsync(actor, app, id, false, ct);
        var ticket = SnowflakeId.Parse(receipt["consentId"]!.ToString());
        var status = receipt["status"]!.ToString();
        var undo = step == "revert";
        if (step == "check")
        {
            if (status == "unknown" && snapshot.Service.EnabledState == after)
            {
                await service.AdvanceOperationAsync(ticket, status, "executed", null, ct);
            }
            else if (status is "compensating" or "compensation_failed" && snapshot.Service.EnabledState == before)
            {
                await service.AdvanceOperationAsync(ticket, status, "reverted", null, ct);
            }
            return await service.OperationReceiptAsync(actor, app, id, true, ct);
        }
        if (snapshot.Service.EnabledState != (undo ? after : before))
        {
            throw new UnauthorizedAccessException();
        }
        if (undo)
        {
            if (!await service.AdvanceOperationAsync(ticket, "executed", "compensating", null, ct))
            {
                throw new UnauthorizedAccessException();
            }
        }
        else
        {
            await service.ClaimOperationAsync(intent, ct);
        }
        var result = undo ? "compensation_failed" : "unknown";
        try
        {
            var verified = await inspect(ct);
            if (Snapshot(verified) != digest || verified.Service.EnabledState != snapshot.Service.EnabledState)
            {
                result = undo ? "compensation_failed" : "failed";
            }
            else
            {
                var applied = await write(undo ? action == "enable" ? "disable" : "enable" : action, ct);
                var observed = await inspect(ct);
                if (applied && Snapshot(observed) == digest && observed.Service.EnabledState == (undo ? before : after))
                {
                    result = undo ? "reverted" : "executed";
                }
            }
        }
        finally
        {
            await service.AdvanceOperationAsync(ticket, undo ? "compensating" : "executing", result, null, CancellationToken.None);
        }
        return await service.OperationReceiptAsync(actor, app, id, true, ct);
    }

    /// <summary>
    /// 摘要不含自启位, 该位单独按预期状态比对
    /// </summary>
    /// <param name="entry">服务状态和单元正文</param>
    /// <returns>不泄露路径和正文的配置摘要</returns>
    private static string Snapshot(HostServiceDetailEntry entry)
    {
        var fields = new JsonArray(entry.Service.Unit, entry.Service.LoadState, entry.Service.ActiveState,
            entry.Service.SubState, entry.FragmentPath, entry.UnitFileContent);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(fields.ToJsonString())));
    }
}
