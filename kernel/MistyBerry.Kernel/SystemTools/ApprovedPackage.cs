using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Packages;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 将软件变更限定在已提权管理员和内核受信本地仓库
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 申请, 应用, 核对或回退已审批的本地签名包
    /// </summary>
    /// <returns>不含私库内容和备份路径的审批回执</returns>
    private async Task<IResult> ApprovedPackageAsync()
    {
        if (!User.Profile.IsAdmin)
        {
            return Error(403, "host_access_denied");
        }
        var id = context.Request.RouteValues["operation"]?.ToString() ?? "";
        var step = context.Request.RouteValues["step"]?.ToString() ?? "";
        if (id.Length != 32 || !id.All(char.IsAsciiHexDigitLower) || step is not ("request" or "apply" or "revert" or "check"))
        {
            return Error();
        }
        var version = await db.QueryScalarStringAsync(
            "SELECT active_version FROM installed_apps WHERE app_id='mistyberry-store' AND enabled=1", null, Ct);
        if (version is null)
        {
            return Error(403, "host_access_denied");
        }
        var actor = SnowflakeId.Parse(User.Profile.Id);
        var governance = Governance;
        const string app = "mistyberry-store";
        try
        {
            if (step is "request" or "apply")
            {
                var input = await Read(KernelJsonContext.Default.JsonObject);
                if (input.Count != 2 || input["packageFileName"] is not JsonValue name ||
                    !name.TryGetValue<string>(out var file) || !MbpkgPackageInstaller.ValidPackageName(file) ||
                    input["grantedCapabilities"] is not JsonArray grants ||
                    grants.Any(n => n is not JsonValue v || !v.TryGetValue<string>(out _)))
                {
                    return Error();
                }
                var path = Path.Combine(options.PackagesCatalogDirectory, file);
                if ((await LoadSources("local-default")).SingleOrDefault().Source is not { Enabled: true } ||
                    !File.Exists(path) || File.ResolveLinkTarget(path, false) != null)
                {
                    return Error(404, "not_found");
                }
                await using var stream = File.OpenRead(path);
                if (stream.Length is <= 0 or > PackageLimit)
                {
                    return Error(413, "mbpkg_invalid_package");
                }
                var bytes = new byte[(int)stream.Length];
                await stream.ReadExactlyAsync(bytes, Ct);
                await Installer.ApplyApprovedAsync(governance, actor, version, id, file, bytes,
                    grants.Select(g => g!.GetValue<string>()).ToArray(), step == "request", Ct);
            }
            else
            {
                var operation = await governance.FindOperationAsync(actor, app, id, Ct);
                if (operation.Kind is not ("package.install" or "package.upgrade") ||
                    step == "revert" && operation.Version != version)
                {
                    throw new UnauthorizedAccessException();
                }
                var receipt = await governance.OperationReceiptAsync(actor, app, id, false, Ct);
                var ticket = SnowflakeId.Parse(receipt["consentId"]!.ToString());
                await Installer.ReconcilePackageAsync(governance, ticket, receipt["status"]!.ToString(), step == "revert", Ct);
            }
            var result = await governance.OperationReceiptAsync(actor, app, id, true, Ct);
            return Results.Json(result, KernelJsonContext.Default.JsonObject);
        }
        catch (MbpkgInstallException ex)
        {
            return Error(ex.StatusCode, ex.ErrorCode);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Data.Common.DbException or IOException or HostBridgeException or
            ArgumentException or InvalidDataException or JsonException)
        {
            return GovernanceError(409, "operation_changed");
        }
    }
}
