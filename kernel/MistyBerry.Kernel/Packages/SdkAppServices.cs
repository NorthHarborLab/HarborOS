using System.Net.WebSockets;
using System.Text.Json;
using MistyBerry.AppSdk;
using MistyBerry.Kernel.Core;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 提供跨应用服务注册发现与受能力授权约束的透明 HTTP, SSE 及 WebSocket 转发端点
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 绑定跨应用服务发现与透明代理端点
    /// </summary>
    /// <param name="routes">内核 SDK 路由组</param>
    private void MapAppServices(RouteGroupBuilder routes)
    {
        routes.MapGet("/services", Handle(null, ListAppServicesAsync));
        routes.Map("/services/{targetAppId}/{serviceId}/{**subPath}", Handle(null, ProxyAppServiceAsync));
        routes.Map("/services/{targetAppId}/{serviceId}", Handle(null, ProxyAppServiceAsync));
    }

    /// <summary>
    /// 计算跨应用服务条目所需的有效能力标识
    /// </summary>
    /// <param name="appId">提供服务的软件标识</param>
    /// <param name="service">服务清单定义</param>
    /// <returns>能力名称</returns>
    internal static string ResolveServiceCapability(string appId, MistyBerryAppServiceDefinition service) =>
        string.IsNullOrWhiteSpace(service.RequiredCapability)
            ? $"service.{appId}.{service.Id}"
            : service.RequiredCapability.Trim();

    /// <summary>
    /// 校验并将服务前缀与调用子路径安全拼接为目标软件后端相对路径
    /// </summary>
    /// <param name="pathPrefix">清单声明的服务前缀路径</param>
    /// <param name="subPath">调用方附加的相对子路径</param>
    /// <param name="rewrittenPath">拼接后的目标后端相对路径</param>
    /// <returns>路径安全且拼接成功时返回真</returns>
    internal static bool TryRewriteServicePath(string? pathPrefix, string? subPath, out string rewrittenPath)
    {
        rewrittenPath = string.Empty;
        if (string.IsNullOrWhiteSpace(pathPrefix) ||
            !pathPrefix.StartsWith('/') ||
            pathPrefix.StartsWith("//", StringComparison.Ordinal) ||
            pathPrefix.IndexOfAny(['\\', '?', '#', '\0']) >= 0 ||
            pathPrefix.Any(char.IsControl))
        {
            return false;
        }

        var prefixSegments = pathPrefix.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (prefixSegments.Any(static s => s is "." or ".."))
        {
            return false;
        }

        var rawSub = subPath ?? string.Empty;
        if (rawSub.IndexOfAny(['\\', '\0']) >= 0 || rawSub.Any(char.IsControl))
        {
            return false;
        }

        var subSegments = rawSub.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (subSegments.Any(static s => s is "." or ".."))
        {
            return false;
        }

        var combined = new List<string>(prefixSegments.Length + subSegments.Length);
        combined.AddRange(prefixSegments);
        combined.AddRange(subSegments);
        rewrittenPath = string.Join('/', combined);
        return true;
    }

    /// <summary>
    /// 文件库发现与调用共用的受控能力
    /// </summary>
    private const string LibraryCapability = "service.files.libraries";

    /// <summary>
    /// 核验正式文件管理的在途用户及双方软件授权, 排除开发会话与非前台调用
    /// </summary>
    /// <param name="ctx">当前服务请求</param>
    /// <param name="app">已认证的调用方</param>
    /// <returns>可见提供者及账号的显示语言</returns>
    private async Task<Dictionary<string, string>> LibraryScopeAsync(HttpContext ctx, string app)
    {
        if (app != "local-files" || supervisor.DevSessions.ContainsKey(app) ||
            ctx.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken) ||
            supervisor.ResolveCaller(app, ctx.Request.Headers) is not { AccountId: > 0 } user)
        {
            return [];
        }
        var providers = await coreDb.QueryListAsync("""
            SELECT p.app_id,a.preferred_locale FROM installed_apps p
            JOIN accounts a ON a.id=$account AND a.status='active'
            JOIN installed_apps f ON f.app_id=$app AND f.enabled=1
            JOIN app_capability_grants c ON c.app_id=f.app_id AND c.capability=$cap
            WHERE p.enabled=1 AND p.has_backend=1 AND p.app_id!=f.app_id
              AND (a.is_admin=1 OR (
                EXISTS(SELECT 1 FROM user_app_grants WHERE account_id=a.id AND app_id=f.app_id)
                AND EXISTS(SELECT 1 FROM user_app_grants WHERE account_id=a.id AND app_id=p.app_id)))
            """, r => (App: r.GetString(0), Locale: r.GetString(1)), p =>
        {
            p.AddWithValue("$account", user.AccountId);
            p.AddWithValue("$app", app);
            p.AddWithValue("$cap", LibraryCapability);
        }, ctx.RequestAborted);
        return providers.Where(item => !supervisor.DevSessions.ContainsKey(item.App))
            .ToDictionary(item => item.App, item => item.Locale, StringComparer.Ordinal);
    }

    /// <summary>
    /// 列出已启用的服务清单, 文件库只向具有实时访问权的前台文件管理公开
    /// </summary>
    /// <param name="ctx">HTTP 请求上下文</param>
    /// <param name="identity">调用软件身份</param>
    /// <returns>服务发现列表响应</returns>
    private async Task<IResult> ListAppServicesAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var scope = await LibraryScopeAsync(ctx, identity.AppId);
        var ct = ctx.RequestAborted;
        var locale = KernelLocalizer.Locale(ctx);
        var rows = await coreDb.QueryListAsync(
            """
            SELECT app_id, has_backend, manifest_json
            FROM installed_apps
            WHERE enabled = 1
            ORDER BY app_id ASC
            """,
            r => (AppId: r.GetString(0), HasBackend: r.GetBoolean(1), ManifestJson: r.GetString(2)),
            cancellationToken: ct).ConfigureAwait(false);

        var items = new List<MistyBerrySdkAppServiceInfo>();
        var devIds = supervisor.DevSessions.Keys.ToHashSet(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (devIds.Contains(row.AppId))
            {
                continue;
            }

            AppendServicesFromManifestJson(items, row.AppId, row.HasBackend, row.ManifestJson, scope.GetValueOrDefault(row.AppId, locale));
        }

        foreach (var dev in supervisor.DevSessions.Values.OrderBy(static d => d.AppId, StringComparer.Ordinal))
        {
            AppendServicesFromManifest(items, dev.AppId, dev.Manifest.Backend is not null, dev.Manifest, locale);
        }

        items.RemoveAll(item => item.RequiredCapability == LibraryCapability && !scope.ContainsKey(item.AppId));
        return Results.Json(
            new MistyBerrySdkAppServiceListResponse(items.ToArray()),
            Sdk.MistyBerrySdkAppServiceListResponse);
    }

    /// <summary>
    /// 校验目标服务声明与调用方能力授权后按需唤醒目标软件并透明转发 HTTP, JSON, SSE 或 WebSocket 请求
    /// </summary>
    /// <param name="ctx">HTTP 请求上下文</param>
    /// <param name="identity">调用软件身份</param>
    /// <returns>代理完成结果</returns>
    private async Task<IResult> ProxyAppServiceAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var ct = ctx.RequestAborted;
        var targetAppId = (ctx.Request.RouteValues["targetAppId"] as string ?? string.Empty).Trim();
        var serviceId = (ctx.Request.RouteValues["serviceId"] as string ?? string.Empty).Trim();
        var subPath = ctx.Request.RouteValues["subPath"] as string ?? string.Empty;

        if (!IsValidRouteIdentifier(targetAppId) || !IsValidRouteIdentifier(serviceId))
        {
            return Error(ctx, 400, "invalid_request");
        }

        MistyBerryPackageManifest? targetManifest = null;
        var hasBackend = false;
        if (supervisor.DevSessions.TryGetValue(targetAppId, out var dev))
        {
            targetManifest = dev.Manifest;
            hasBackend = dev.Manifest.Backend is not null || !string.IsNullOrWhiteSpace(dev.BackendSocket);
        }
        else
        {
            var row = await coreDb.QuerySingleOrDefaultAsync(
                """
                SELECT enabled, has_backend, manifest_json
                FROM installed_apps
                WHERE app_id = $id
                """,
                r => new { Enabled = r.GetBoolean(0), HasBackend = r.GetBoolean(1), ManifestJson = r.GetString(2) },
                p => p.AddWithValue("$id", targetAppId),
                ct).ConfigureAwait(false);
            if (row is null || !row.Enabled)
            {
                return Error(ctx, 404, "service_not_found");
            }

            hasBackend = row.HasBackend;
            try
            {
                targetManifest = JsonSerializer.Deserialize(row.ManifestJson, Sdk.MistyBerryPackageManifest);
            }
            catch (JsonException)
            {
                targetManifest = null;
            }
        }

        var service = targetManifest?.Services?.FirstOrDefault(
            s => s is not null && string.Equals(s.Id, serviceId, StringComparison.Ordinal));
        if (service is null || !hasBackend)
        {
            return Error(ctx, 404, "service_not_found");
        }

        if (!TryRewriteServicePath(service.PathPrefix, subPath, out var rewrittenPath))
        {
            return Error(ctx, 400, "invalid_request");
        }

        var requiredCapability = ResolveServiceCapability(targetAppId, service);
        if (!await HasCapabilityAsync(identity.AppId, requiredCapability, ct).ConfigureAwait(false))
        {
            await auditStore.RecordAsync(
                "sdk",
                "capability_denied",
                $"app:{identity.AppId}",
                null,
                requiredCapability,
                "denied",
                ctx.Request.Path,
                "unix",
                ct: ct).ConfigureAwait(false);
            return Error(ctx, 403, "capability_denied");
        }

        var upstreamCaller = supervisor.Caller(identity.AppId, ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId]);
        if (targetAppId == "local-files" && serviceId == "discovery")
        {
            if (ctx.Features.Get<SourceScope>() is null || upstreamCaller is null ||
                requiredCapability != "service.local-files.discovery" || subPath != "query")
            {
                return Error(ctx, 403, "app_access_denied");
            }
            upstreamCaller = upstreamCaller with { SudoActive = false, IsAdmin = false };
        }
        if (serviceId == "media-search")
        {
            if (ctx.Features.Get<MediaRequest>() is not { } binding || upstreamCaller?.AccountId != binding.Account ||
                requiredCapability != "service.mistyberry-photos.media-search" || targetAppId != "mistyberry-photos" ||
                subPath != binding.Route || subPath is not ("search" or "query") || !HttpMethods.IsPost(ctx.Request.Method) ||
                ctx.Request.QueryString.HasValue || ctx.WebSockets.IsWebSocketRequest)
            {
                return Error(ctx, 403, "app_access_denied");
            }
            upstreamCaller = upstreamCaller with { SudoActive = false, IsAdmin = false };
        }
        if (targetAppId == "mistyberry-agent" && serviceId == "tasks")
        {
            var dispatchCaller = supervisor.ResolveCaller(identity.AppId, ctx.Request.Headers);
            if (ctx.Features.Get<AgentTaskDispatchBinding>() is not { } binding ||
                dispatchCaller?.AccountId != binding.Account ||
                requiredCapability != "service.mistyberry-agent.tasks" ||
                !string.Equals(ctx.Request.Method, binding.Method, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(subPath, binding.SubPath, StringComparison.Ordinal) ||
                ctx.Request.QueryString.HasValue ||
                ctx.WebSockets.IsWebSocketRequest)
            {
                return Error(ctx, 403, "app_access_denied");
            }

            upstreamCaller = dispatchCaller with { SudoActive = false, IsAdmin = false };
        }
        if ((targetAppId == "mistyberry-board" && serviceId == "board-mcp") ||
            requiredCapability == "service.mistyberry-board.board-mcp")
        {
            var dispatchCaller = supervisor.ResolveCaller(identity.AppId, ctx.Request.Headers);
            if (targetAppId != "mistyberry-board" ||
                serviceId != "board-mcp" ||
                requiredCapability != "service.mistyberry-board.board-mcp" ||
                ctx.Features.Get<BoardMcpDispatchBinding>() is not { } binding ||
                dispatchCaller?.AccountId != binding.Account ||
                !string.Equals(ctx.Request.Method, binding.Method, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(subPath, binding.SubPath, StringComparison.Ordinal) ||
                ctx.Request.QueryString.HasValue ||
                ctx.WebSockets.IsWebSocketRequest)
            {
                return Error(ctx, 403, "app_access_denied");
            }

            upstreamCaller = dispatchCaller with { SudoActive = false, IsAdmin = false };
        }
        if (upstreamCaller is { AccountId: > 0 } &&
            (serviceId == "media-search" || targetAppId == "local-files" && serviceId == "discovery"))
        {
            // 经过绑定验证的主动检索与浏览优先, 不将定时状态查询或后台服务当作前台输入。
            tidalGate.PrioritizeForeground();
            await ReportPressureAsync(true, "foreground", ct);
        }
        if (requiredCapability == LibraryCapability)
        {
            if (upstreamCaller is null || !HttpMethods.IsGet(ctx.Request.Method) || ctx.WebSockets.IsWebSocketRequest ||
                ctx.Request.QueryString.HasValue || subPath != "roots" || !serviceId.StartsWith("library-", StringComparison.Ordinal) ||
                !(await LibraryScopeAsync(ctx, identity.AppId)).ContainsKey(targetAppId))
            {
                return Error(ctx, 403, "app_access_denied");
            }
            upstreamCaller = upstreamCaller with { SudoActive = false, IsAdmin = false };
        }
        if (targetAppId == "local-files" && serviceId == "sources")
        {
            return await SourceGrantAsync(ctx, identity.AppId, upstreamCaller, subPath);
        }
        var caller = upstreamCaller is not null
            ? upstreamCaller with { TraceId = ctx.TraceIdentifier }
            : new MistyBerryCallerIdentity(0, $"app:{identity.AppId}", null, false, false, ctx.TraceIdentifier);

        try
        {
            await supervisor.ProxyHttpAsync(ctx, targetAppId, rewrittenPath, caller).ConfigureAwait(false);
            return Results.Empty;
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or IOException or WebSocketException)
        {
            if (!ctx.Response.HasStarted)
            {
                return Error(ctx, 502, "app_backend_unavailable");
            }

            return Results.Empty;
        }
    }

    /// <summary>
    /// 从清单 JSON 文本解析并将跨应用服务定义追加至目标集合
    /// </summary>
    /// <param name="target">输出服务列表</param>
    /// <param name="appId">软件标识</param>
    /// <param name="hasBackend">是否包含后端</param>
    /// <param name="manifestJson">清单 JSON 文本</param>
    /// <param name="locale">目标语言标识</param>
    private static void AppendServicesFromManifestJson(
        List<MistyBerrySdkAppServiceInfo> target,
        string appId,
        bool hasBackend,
        string manifestJson,
        string locale)
    {
        MistyBerryPackageManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize(manifestJson, Sdk.MistyBerryPackageManifest);
        }
        catch (JsonException)
        {
            return;
        }

        if (manifest is not null)
        {
            AppendServicesFromManifest(target, appId, hasBackend, manifest, locale);
        }
    }

    /// <summary>
    /// 将清单对象中的跨应用服务定义本地化后追加至目标集合
    /// </summary>
    /// <param name="target">输出服务列表</param>
    /// <param name="appId">软件标识</param>
    /// <param name="hasBackend">是否包含后端</param>
    /// <param name="manifest">软件清单</param>
    /// <param name="locale">目标语言标识</param>
    private static void AppendServicesFromManifest(
        List<MistyBerrySdkAppServiceInfo> target,
        string appId,
        bool hasBackend,
        MistyBerryPackageManifest manifest,
        string locale)
    {
        if (manifest.Services is not { Count: > 0 })
        {
            return;
        }

        foreach (var service in manifest.Services)
        {
            if (service is null || string.IsNullOrWhiteSpace(service.Id))
            {
                continue;
            }

            var localized = service.Locales?.GetValueOrDefault(locale);
            var name = localized?.Name ?? (string.IsNullOrWhiteSpace(service.Name) ? service.Id : service.Name);
            var description = localized?.Description ?? service.Description;
            target.Add(new MistyBerrySdkAppServiceInfo(
                appId,
                service.Id,
                name,
                description,
                ResolveServiceCapability(appId, service),
                hasBackend));
        }
    }

    /// <summary>
    /// 校验跨应用路由中的应用或服务标识安全性
    /// </summary>
    /// <param name="value">路由段文本</param>
    /// <returns>合法时返回真</returns>
    private static bool IsValidRouteIdentifier(string value) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Length <= 64 &&
        value is not ("." or "..") &&
        value.All(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}
