using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.SystemTools;
using MistyBerry.Sqlite;
using System.Globalization;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 应用访问控制与月度审计
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 注册月度审计接口
    /// </summary>
    /// <param name="routes">路由组</param>
    /// <param name="invoke">请求处理器</param>
    private static void MapAudit(RouteGroupBuilder routes, Func<Func<CoreApi, Task<IResult>>, RequestDelegate> invoke)
    {
        foreach (var route in new[] { "GET ", "POST ", "GET /{id}", "POST /{id}/cancel", "POST /{id}/publish", "GET /{id}/download" })
        {
            var parts = route.Split(' ');
            routes.MapMethods("/audit/exports" + parts[1], [parts[0]], invoke(api =>
                api.WithAccess("system-audit", () => api.AuditExport(parts[1]))));
        }
        routes.MapGet("/system/audit/months", invoke(api =>
            api.WithAccess("system-audit", () => api.AuditMonths())));
        routes.MapGet("/system/audit/events", invoke(api =>
            api.WithAccess("system-audit", () => api.AuditEvents())));
    }

    /// <summary>
    /// 当前审计服务
    /// </summary>
    private RollingAuditStore Audit => context.RequestServices.GetRequiredService<RollingAuditStore>();

    /// <summary>
    /// 宿主机特权守护桥接客户端
    /// </summary>
    private MistyBerry.HostBridge.IMistyBerryHostBridge HostBridge =>
        context.RequestServices.GetRequiredService<MistyBerry.HostBridge.IMistyBerryHostBridge>();

    /// <summary>
    /// 单次加密票据签发与消费库
    /// </summary>
    private MistyBerry.Crypto.OneTimeTicketStore Tickets =>
        context.RequestServices.GetRequiredService<MistyBerry.Crypto.OneTimeTicketStore>();

    /// <summary>
    /// 本次写操作的目标标识
    /// </summary>
    private string? AuditTarget { get; set; }

    /// <summary>
    /// 生成十进制雪花标识
    /// </summary>
    /// <returns>记录标识</returns>
    private static string NewId() => SnowflakeId.NewId().ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// 判断外部服务地址是否有效
    /// </summary>
    /// <param name="url">候选地址</param>
    /// <returns>是否允许请求</returns>
    private static bool WebUrl(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        uri.Scheme is "http" or "https" && uri.UserInfo.Length == 0 && uri.Host.Length > 0;

    /// <summary>
    /// 校验软件标识或其 Vue 等价标识是否已获授权
    /// </summary>
    /// <param name="appId">接口要求的软件标识</param>
    /// <param name="grants">当前账号获授的软件集合</param>
    /// <returns>是否放行访问</returns>
    private static bool MatchesAppGrant(string appId, string[] grants)
    {
        if (grants.Contains(appId))
        {
            return true;
        }

        return appId switch
        {
            "ai-playground" => grants.Contains("ai-settings"),
            "ai-settings" => grants.Contains("ai-invocations"),
            "mistyberry-file" => grants.Contains("local-files") || grants.Contains("object-storage"),
            "mistyberry-terminal" => grants.Contains("host-terminal"),
            "mistyberry-resources" => grants.Contains("host-monitor"),
            "mistyberry-disks" => grants.Contains("host-disks"),
            "mistyberry-services" => grants.Contains("host-services"),
            "mistyberry-apt" => grants.Contains("host-packages"),
            "system-logs" => grants.Contains("host-logs"),
            "mistyberry-fw" => grants.Contains("host-firewall"),
            "mistyberry-net" => grants.Contains("host-ports"),
            "mistyberry-gateway" => grants.Contains("host-gateway"),
            "mistyberry-backup" => grants.Contains("host-backup"),
            "task-scheduler" => grants.Contains("task-management"),
            "secret-vault" => grants.Contains("secret-management"),
            "user-admin" => grants.Contains("user-management"),
            "app-store" => grants.Contains("builtin-package-manager"),
            _ => false,
        };
    }

    /// <summary>
    /// 校验登录态与软件授权后执行请求
    /// </summary>
    /// <param name="appId">软件标识</param>
    /// <param name="handler">业务操作</param>
    /// <param name="action">审计动作</param>
    /// <returns>接口结果</returns>
    private async Task<IResult> WithAccess(string? appId, Func<Task<IResult>> handler, string? action = null)
    {
        if (await Authenticate(null, false) is { } failure)
        {
            return failure;
        }

        var grants = User.Profile.GrantedAppIds;
        if (appId != null && !User.Profile.IsAdmin && !MatchesAppGrant(appId, grants))
        {
            return Error(403, "app_access_denied");
        }

        IResult result;
        try
        {
            result = await handler();
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex) when (ex.SqliteExtendedErrorCode == 2067)
        {
            result = Error(409, "duplicate_key");
        }

        return action == null ? result : await Audited(result, action);
    }

    /// <summary>
    /// 校验软件访问授权与有效 Sudo 短时提权会话后执行高危宿主机操作
    /// </summary>
    /// <param name="appId">软件标识</param>
    /// <param name="handler">特权业务操作</param>
    /// <param name="action">审计动作标识</param>
    /// <returns>接口结果</returns>
    private Task<IResult> WithSudoAccess(string appId, Func<Task<IResult>> handler, string action) =>
        WithAccess(appId, async () =>
        {
            if (!User.Profile.AllowSudo)
            {
                return Error(403, "sudo_not_permitted");
            }

            if ((User.Until ?? 0) <= Now)
            {
                return Error(403, "sudo_elevation_required");
            }

            return await handler();
        }, action);

    /// <summary>
    /// 记录操作及结果并保留原响应
    /// </summary>
    /// <param name="result">业务响应</param>
    /// <param name="action">动作</param>
    /// <param name="username">登录名</param>
    /// <returns>原始响应</returns>
    private async Task<IResult> Audited(IResult result, string action, string? username = null)
    {
        var failed = result is IStatusCodeHttpResult { StatusCode: >= 400 } ||
            result is IValueHttpResult { Value: CronRunDto { Status: "failed" } };
        await Audit.RecordAsync(action.Split('.')[0], action, User?.Profile.Username ?? username ?? "",
            User == null ? null : SnowflakeId.Parse(User.Profile.Id), AuditTarget ?? TargetId,
            failed ? "failed" : "success", "", context.Connection.RemoteIpAddress?.ToString() ?? "");
        return result;
    }

    /// <summary>
    /// 获取已有审计分片对应的月份列表
    /// </summary>
    /// <returns>月份响应</returns>
    private Task<IResult> AuditMonths() => Task.FromResult(Results.Json(
        new AuditMonths(Audit.Months()), KernelJsonContext.Default.AuditMonths));

    /// <summary>
    /// 筛选审计事件
    /// </summary>
    /// <returns>事件响应</returns>
    private async Task<IResult> AuditEvents()
    {
        var q = context.Request.Query;
        var month = q["month"].ToString();
        if (month.Length == 0)
        {
            month = RollingAuditStore.Month(DateTimeOffset.UtcNow);
        }

        var limit = 200;
        if (!RollingAuditStore.Valid(month) || (q.ContainsKey("limit") && !int.TryParse(q["limit"], out limit)) || limit < 1)
        {
            return Error();
        }

        var page = await Audit.Query(month, q["category"].ToString(), q["search"].ToString(), Math.Min(limit, 1000), Ct);
        return Results.Json(page, KernelJsonContext.Default.AuditPage);
    }
}
