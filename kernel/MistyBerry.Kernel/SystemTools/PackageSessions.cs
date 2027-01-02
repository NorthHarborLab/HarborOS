using MistyBerry.AppSdk;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Gateway;
using MistyBerry.Kernel.Packages;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 处理应用的临时授权与开发会话
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 仅由单次流票据解密得到的登录会话摘要
    /// </summary>
    private string? streamSessionHash;

    /// <summary>
    /// 生成绑定应用和当前登录会话的短时凭据
    /// </summary>
    /// <returns>接口响应</returns>
    private async Task<IResult> StreamTicket()
    {
        var app = RouteAppId;
        if (!User.Profile.IsAdmin && !User.Profile.GrantedAppIds.Contains(app))
        {
            return Error(403, "app_access_denied");
        }
        if (!Supervisor.DevSessions.ContainsKey(app) && await db.QueryScalarInt64Async(
            "SELECT count(*) FROM installed_apps WHERE app_id=$id AND enabled=1 AND has_backend=1",
            p => p.AddWithValue("$id", app), Ct) == 0)
        {
            return Error(404, "not_found");
        }
        var hasBody = context.Request.ContentLength > 0 || context.Request.Headers.ContainsKey("Transfer-Encoding");
        var input = hasBody ? await Read(KernelJsonContext.Default.JsonObject) : new();
        var path = input["path"]?.ToString() ?? "/";
        if (path.Contains("..") || path.IndexOfAny(['?', '#', '\\', '%']) >= 0)
        {
            return Error();
        }
        var normalizedSubPath = KernelApplication.NormalizeAppStreamSubPath(path);
        var purpose = KernelApplication.BuildAppStreamTicketPurpose(app, normalizedSubPath);
        var playback = normalizedSubPath.StartsWith("/_playback/", StringComparison.Ordinal);
        var ticket = playback ? IssuePlayback(purpose, TokenHash()) :
            Tickets.IssueTicket(purpose, TokenHash(), TimeSpan.FromSeconds(60));
        var query = QueryString.Create("__mistyberry_ticket", ticket);
        if (input["query"] is System.Text.Json.Nodes.JsonObject args)
        {
            foreach (var pair in args.Where(pair => !pair.Key.Equals("__mistyberry_ticket", StringComparison.OrdinalIgnoreCase)))
            {
                query = query.Add(pair.Key, pair.Value?.ToString() ?? "");
            }
        }
        var origin = ThreeOriginResolver.BuildDesktopConfig(context, options, KernelApplication.KernelVersion).ShellOrigin.TrimEnd('/');
        var relativeSubPath = string.Equals(normalizedSubPath, "/", StringComparison.Ordinal)
            ? string.Empty
            : normalizedSubPath[1..];
        var url = $"{origin}/api/apps/{app}/{relativeSubPath}{query}";
        return Json(new() { ["ticket"] = ticket, ["directUrl"] = url, ["wsUrl"] = "ws" + url[4..],
            ["expiresInSeconds"] = playback ? 1800 : 60, ["expiresAtMs"] = Now + (playback ? 1800000 : 60000) });
    }

    /// <summary>
    /// 生成基于当前主机的预览引导地址
    /// </summary>
    /// <param name="dev">开发预览会话</param>
    /// <returns>处理结果</returns>
    private string PreviewUrl(MistyBerryDevSessionRequest dev)
    {
        var ticket = Tickets.IssueTicket(KernelApplication.DevPreviewTicketPurpose, $"port={dev.FrontendPort}", TimeSpan.FromSeconds(60));
        var origin = ThreeOriginResolver.BuildDesktopConfig(context, options, KernelApplication.KernelVersion).DevPreviewOrigin.TrimEnd('/');
        return $"{origin}/_mistyberry/preview/bootstrap?ticket={Uri.EscapeDataString(ticket)}&redirect=%2F";
    }

    /// <summary>
    /// 注册或撤销本地开发预览
    /// </summary>
    /// <returns>接口响应</returns>
    private async Task<IResult> DevSession()
    {
        if (!User.Profile.IsAdmin)
        {
            return Error(403, "auth_admin_required");
        }
        if (HttpMethods.IsDelete(context.Request.Method))
        {
            Supervisor.DevSessions.TryRemove(RouteAppId, out _);
            return Results.NoContent();
        }
        var json = MistyBerryAppSdkJsonContext.Default;
        var dev = await Read(json.MistyBerryDevSessionRequest);
        if (dev.AppId is not { Length: > 0 and <= 100 } || dev.AppId != dev.Manifest?.Id ||
            dev.AppId.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-') || SystemPackageWhitelist.IsSystemPackage(dev.AppId) ||
            !Path.IsPathFullyQualified(dev.BackendSocket ?? "") || dev.FrontendPort is < 1024 or > 65535 ||
            dev.FrontendPort == options.ShellPort || dev.FrontendPort == options.PackagePort || dev.FrontendPort == options.DevPreviewPort)
        {
            return Error();
        }
        Supervisor.DevSessions[dev.AppId] = dev;
        return Results.Json(new MistyBerryDevSessionResponse(dev.AppId, PreviewUrl(dev)), json.MistyBerryDevSessionResponse);
    }

    /// <summary>
    /// 从已校验的文件元数据创建选择器授权
    /// </summary>
    /// <returns>接口响应</returns>
    private async Task<IResult> GrantFile()
    {
        var body = await Read(KernelJsonContext.Default.JsonObject);
        var app = body["appId"]?.ToString();
        var path = (body["targetPath"] ?? body["path"])?.ToString();
        if (string.IsNullOrEmpty(app) || string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path) ||
            (!User.Profile.IsAdmin && !User.Profile.GrantedAppIds.Contains(app)))
        {
            return Error(403, "app_access_denied");
        }
        var writable = (body["writable"] ?? body["canWrite"])?.ToString() == "true";
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var newFile = false;
        HostFileEntryItem entry;
        try
        {
            entry = (await FileOp(new() { Operation = HostFileOperationKind.Properties, Path = path })).Properties!.Entry;
        }
        catch (HostBridgeException ex) when (ex.StatusCode == 404 && writable && path != AccountHome)
        {
            var parent = (await FileOp(new() { Operation = HostFileOperationKind.Properties, Path = Path.GetDirectoryName(path) })).Properties!.Entry;
            if (parent.EntryKind != "directory" || !parent.Writable)
            {
                return Error(403, "path_forbidden");
            }
            newFile = true;
            entry = parent with { Name = Path.GetFileName(path), Path = path, SizeBytes = 0, EntryKind = "file" };
        }
        if (entry.EntryKind == "symlink" || writable && (!entry.Writable || ProtectedDatabase(path)))
        {
            return Error(403, "path_forbidden");
        }
        if (body["backgroundIndex"]?.ToString() == "true")
        {
            if (writable || entry.EntryKind != "directory" || User.Profile.LinuxUid is null ||
                !User.Profile.IsAdmin && !User.Profile.GrantedAppIds.Contains("local-files") ||
                !entry.Path.StartsWith(AccountHome.TrimEnd('/') + "/", StringComparison.Ordinal) && entry.Path != AccountHome)
            {
                return Error(403, "path_forbidden");
            }
            var id = Guid.NewGuid().ToString("N");
            var until = Now + (long)TimeSpan.FromDays(30).TotalMilliseconds;
            var changed = await db.ExecuteWriteAsync("""
                INSERT INTO source_grants(id,account_id,linux_uid,app_id,root,expires_at_ms,allow_preview,allow_media,derive,large_video,allow_publish)
                SELECT $id,$account,$uid,$app,$root,$until,$preview,$media,$derive,$large,$publish FROM installed_apps i
                JOIN app_capability_grants c ON c.app_id=i.app_id AND c.capability='service.local-files.sources'
                WHERE i.app_id=$app AND i.enabled=1 AND EXISTS
                    (SELECT 1 FROM installed_apps WHERE app_id='local-files' AND enabled=1)
                ON CONFLICT(account_id,app_id,root) DO UPDATE SET
                    id=excluded.id,linux_uid=excluded.linux_uid,expires_at_ms=excluded.expires_at_ms,allow_preview=excluded.allow_preview,
                    allow_media=excluded.allow_media,derive=excluded.derive,large_video=excluded.large_video,allow_publish=excluded.allow_publish
                """, p =>
            {
                p.AddWithValue("$id", id);
                p.AddWithValue("$account", User.Profile.Id);
                p.AddWithValue("$uid", ActorUid);
                p.AddWithValue("$app", app);
                p.AddWithValue("$root", entry.Path);
                p.AddWithValue("$until", until);
                var preview = body["preview"]?.GetValue<bool>() == true;
                p.AddWithValue("$preview", preview);
                var media = preview && body["media"]?.GetValue<bool>() == true;
                p.AddWithValue("$media", media);
                p.AddWithValue("$derive", media && body["derive"]?.GetValue<bool>() == true);
                p.AddWithValue("$publish", media && body["derive"]?.GetValue<bool>() == true &&
                    body["allowPublish"]?.GetValue<bool>() == true && ExternalTransfers.Origin(options) is not null);
                p.AddWithValue("$large", media && body["largeVideo"]?.GetValue<bool>() == true);
            }, Ct);
            if (changed != 1)
            {
                return Error(403, "app_access_denied");
            }
            AuditTarget = $"{app}/{id}";
            await context.RequestServices.GetRequiredService<KernelEventBus>().PublishInternalAsync(
                "kernel", "os.sources.changed", $$"""{"id":"{{id}}","version":1,"action":"granted"}""",
                long.Parse(User.Profile.Id, System.Globalization.CultureInfo.InvariantCulture), Ct);
            return await Audited(Json(new()
            {
                ["path"] = entry.Path,
                ["grantToken"] = id,
                ["name"] = entry.Name,
                ["isDirectory"] = true,
                ["canWrite"] = false,
                ["sizeBytes"] = entry.SizeBytes,
                ["expiresAtMs"] = until
            }), "sources.grant");
        }
        var expires = Now + 3600000;
        var token = context.RequestServices.GetRequiredService<FileGrantStore>().Issue(new(app, User.Profile.Id, ActorUid,
            AccountHome, entry.Path, entry.EntryKind == "directory", writable, expires, newFile));
        return Json(new() { ["path"] = entry.Path, ["token"] = token, ["grantToken"] = token, ["name"] = entry.Name, ["isDirectory"] = entry.EntryKind == "directory",
            ["canWrite"] = writable, ["sizeBytes"] = entry.SizeBytes, ["expiresAtMs"] = expires });
    }
}
