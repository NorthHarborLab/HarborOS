using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.SystemTools;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 提供系统运行状态与全局参数接口
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 映射系统配置接口
    /// </summary>
    /// <param name="routes">路由组</param>
    /// <param name="invoke">请求包装器</param>
    private static void MapSystemSettings(RouteGroupBuilder routes, Func<Func<CoreApi, Task<IResult>>, RequestDelegate> invoke)
    {
        routes.MapGet("/system/status", invoke(api => api.WithAccess(null, api.SystemStatus)));
        routes.MapGet("/system/settings", invoke(api => api.WithAccess(null, async () =>
            Results.Json(await api.ReadSettings(), KernelJsonContext.Default.SystemSettingsDto))));
        routes.MapPut("/system/settings", invoke(api => api.WithSudoAccess("system-settings",
            async () => await api.SaveSettings(await api.Read(KernelJsonContext.Default.SystemSettingsDto)), "system.settings")));
    }

    /// <summary>
    /// 隔离单个子系统的探测故障
    /// </summary>
    /// <param name="probe">探测操作</param>
    /// <returns>子系统是否响应</returns>
    private async Task<bool> Ready(Func<Task> probe)
    {
        try
        {
            await probe();
            return true;
        }
        catch (Exception) when (!Ct.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>
    /// 检查运行中的服务和数据库
    /// </summary>
    /// <returns>当前系统状态</returns>
    private async Task<IResult> SystemStatus()
    {
        var services = context.RequestServices;
        using var process = Process.GetCurrentProcess();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        var host = HostBridge.IsSocketPresent && await Ready(() => HostBridge.GetStatusAsync(timeout.Token));
        var status = new SystemStatusResponse(
            await Ready(() => db.QueryScalarInt64Async("SELECT EXISTS(SELECT 1 FROM accounts)", cancellationToken: Ct)),
            await Ready(() => services.GetRequiredKeyedService<SqliteDatabase>("Secrets")
                .QueryScalarInt64Async("SELECT EXISTS(SELECT 1 FROM secret_records)", cancellationToken: Ct)),
            await Ready(() => services.GetRequiredKeyedService<SqliteDatabase>("Ops")
                .QueryScalarInt64Async("SELECT EXISTS(SELECT 1 FROM notification_channels)", cancellationToken: Ct)),
            await Ready(() => services.GetRequiredKeyedService<SqliteDatabase>("Ai")
                .QueryScalarInt64Async("SELECT EXISTS(SELECT 1 FROM ai_providers)", cancellationToken: Ct)),
            await Ready(() => Audit.Query(RollingAuditStore.Month(DateTimeOffset.UtcNow), "", "", 1, Ct)),
            host, Supervisor.IsRunning, services.GetRequiredService<CronSchedulerService>().ExecuteTask is { IsCompleted: false },
            RuntimeInformation.OSDescription, KernelApplication.KernelVersion,
            (long)(DateTime.UtcNow - process.StartTime.ToUniversalTime()).TotalSeconds, RuntimeInformation.OSArchitecture.ToString());
        return Results.Json(status, KernelJsonContext.Default.SystemStatusResponse);
    }

    /// <summary>
    /// 检查系统参数范围
    /// </summary>
    /// <param name="value">待验证的配置</param>
    /// <returns>参数是否有效</returns>
    private static bool ValidSettings(SystemSettingsDto value) =>
        value.MaxSessions > 0 && value.SessionDurationHours is >= 1 and <= 8760 && value.SudoElevationTtlMinutes is >= 1 and <= 120 &&
        value.LoginFailureLimit is >= 1 and <= 100 && value.LoginLockMinutes is >= 1 and <= 1440 &&
        value.PasswordMinLength is >= 8 and <= 128 && value.AuditRetentionDays is >= 1 and <= 3650 &&
        value.PackageIdleTimeoutSeconds is >= 10 and <= 86400 && ValidLocale(value.DefaultLocale, value.DefaultTimeZoneId);

    /// <summary>
    /// 合并已保存的配置和默认参数
    /// </summary>
    /// <param name="tx">当前写事务</param>
    /// <returns>有效系统参数</returns>
    private async Task<SystemSettingsDto> ReadSettings(SqliteWriteSession? tx = null)
    {
        const string sql = "SELECT json_group_object(setting_key,json(value_json)) FROM os_settings WHERE json_valid(value_json)";
        var json = tx == null ? await db.QueryScalarStringAsync(sql, cancellationToken: Ct)
            : await tx.QueryScalarStringAsync(sql, cancellationToken: Ct);
        try
        {
            var settings = JsonSerializer.Deserialize(json ?? "{}", KernelJsonContext.Default.SystemSettingsDto);
            return settings != null && ValidSettings(settings) ? settings : new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    /// <summary>
    /// 在管理员事务内保存全局参数
    /// </summary>
    /// <param name="input">请求参数</param>
    /// <returns>已保存的参数</returns>
    private Task<IResult> SaveSettings(SystemSettingsDto input) => Write(async tx =>
    {
        if (!User.Profile.AllowSudo || !(User.Until > Now))
        {
            return Error(403, "sudo_elevation_required");
        }

        if (!ValidSettings(input))
        {
            return Error();
        }

        var now = Now;
        var settings = JsonSerializer.SerializeToElement(input, KernelJsonContext.Default.SystemSettingsDto);
        foreach (var item in settings.EnumerateObject())
        {
            await tx.ExecuteAsync("""
                INSERT INTO os_settings(setting_key,value_json,updated_at_ms,updated_by) VALUES($key,$value,$now,$actor)
                ON CONFLICT(setting_key) DO UPDATE SET value_json=$value,updated_at_ms=$now,updated_by=$actor
                """, p =>
            {
                p.AddWithValue("$key", item.Name);
                p.AddWithValue("$value", item.Value.GetRawText());
                p.AddWithValue("$now", now);
                p.AddWithValue("$actor", User.Profile.Id);
            }, Ct);
        }

        return Results.Json(input, KernelJsonContext.Default.SystemSettingsDto);
    }, admin: true);
}
