using System.Security.Cryptography;
using System.Text.Json;
using Harbor.AppSdk;
using Harbor.Crypto;
using Harbor.HostBridge;
using Harbor.Kernel.Contracts;
using Harbor.Kernel.Packages;
using Harbor.Sqlite;

namespace Harbor.Kernel.Core;

/// <summary>
/// 承载 Harbor Store (.hpkg 软件中心) 签名与 APT 依赖预检, 安装管理, 能力开关, 发布者公钥信任及 /api/apps 按需唤醒 UDS 反向代理网关
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 获取软件包安装器服务
    /// </summary>
    private HpkgPackageInstaller Installer => context.RequestServices.GetRequiredService<HpkgPackageInstaller>();

    /// <summary>
    /// 获取软件包按需唤醒进程监管器
    /// </summary>
    private AppProcessSupervisor Supervisor => context.RequestServices.GetRequiredService<AppProcessSupervisor>();

    /// <summary>
    /// 注册软件中心管理路由与已安装软件包统一 UDS 代理入口
    /// </summary>
    /// <param name="routes">API 路由组</param>
    /// <param name="invoke">请求处理器包装委托</param>
    internal static void MapAppStoreAndGateway(RouteGroupBuilder routes, Func<Func<CoreApi, Task<IResult>>, RequestDelegate> invoke)
    {
        routes.MapPost("/governance/packages/{operation}/{step}", invoke(api => api.WithSudoAccess("app-store",
            () => api.WithPackageChange(api.ApprovedPackageAsync), "governance.package")));
        routes.MapGet("/system/apps/local-repo/index.json", invoke(api => api.WithAccess(null, api.LocalIndex)));
        routes.MapGet("/system/apps/local-repo/{fileName}", invoke(api => api.WithAccess(null, api.LocalFile)));
        routes.MapGet("/system/apps/sources/{sourceId}/icon/{appId}", invoke(api =>
            api.WithAccess("app-store", api.SourceIcon)));
        routes.MapPost("/system/apps/sources", invoke(api => api.WithSudoAccess("app-store", async () =>
            await api.SaveSource(await api.Read(KernelJsonContext.Default.UpsertPackageSourceInput), null), "apps.source.create")));
        routes.MapPut("/system/apps/sources/{sourceId}", invoke(api => api.WithSudoAccess("app-store", async () =>
            await api.SaveSource(await api.Read(KernelJsonContext.Default.UpsertPackageSourceInput), api.SourceId), "apps.source.update")));
        routes.MapDelete("/system/apps/sources/{sourceId}", invoke(api =>
            api.WithSudoAccess("app-store", api.DeleteSource, "apps.source.delete")));
        routes.MapPost("/system/apps/sources/{sourceId}/refresh", invoke(api =>
            api.WithSudoAccess("app-store", api.RefreshSource, "apps.source.refresh")));
        routes.MapPost("/system/apps/download-source", invoke(api => api.WithSudoAccess("app-store", async () =>
            await api.InstallSource(await api.Read(KernelJsonContext.Default.InstallSourcePackageInput), true), "apps.download-source")));
        routes.MapPost("/system/apps/install-source", invoke(api => api.WithSudoAccess("app-store", async () =>
            await api.InstallSource(await api.Read(KernelJsonContext.Default.InstallSourcePackageInput)), "apps.install-source")));
        routes.MapGet("/system/apps/overview", invoke(api =>
            api.WithAccess("app-store", () => api.GetAppStoreOverview())));
        routes.MapPost("/system/apps/preflight", invoke(api =>
            api.WithAccess("app-store", async () =>
            {
                api.AllowLargePackageBody();
                return await api.PreflightUploadedPackage(await api.Read(KernelJsonContext.Default.HpkgPreflightInput));
            })));
        routes.MapPost("/system/apps/install", invoke(api =>
            api.WithSudoAccess("app-store", async () =>
            {
                api.AllowLargePackageBody();
                return await api.InstallUploadedPackage(await api.Read(KernelJsonContext.Default.InstallHpkgUploadInput));
            }, "apps.install")));
        routes.MapPost("/system/apps/install-catalog", invoke(api =>
            api.WithSudoAccess("app-store", async () => await api.InstallCatalogPackage(await api.Read(KernelJsonContext.Default.InstallCatalogHpkgInput)), "apps.install-catalog")));
        routes.MapPut("/system/apps/{appId}", invoke(api =>
            api.WithSudoAccess("app-store", () => api.WithPackageChange(async () =>
                await api.UpdateInstalledApp(await api.Read(KernelJsonContext.Default.UpdateInstalledAppInput))), "apps.update")));
        routes.MapPost("/system/apps/{appId}/runtime", invoke(api =>
            api.WithAccess("app-store", async () => await api.ControlAppRuntime(await api.Read(KernelJsonContext.Default.AppRuntimeActionInput)), "apps.runtime")));
        routes.MapPost("/system/apps/{appId}/rollback-factory", invoke(api =>
            api.WithSudoAccess("app-store", () => api.WithPackageChange(api.RollbackSystemPackage), "apps.rollback-factory")));
        routes.MapDelete("/system/apps/{appId}", invoke(api =>
            api.WithSudoAccess("app-store", () => api.WithPackageChange(api.UninstallPackage), "apps.uninstall")));

        routes.MapPost("/system/apps/publishers", invoke(api =>
            api.WithSudoAccess("app-store", async () => await api.TrustPublisherKey(await api.Read(KernelJsonContext.Default.TrustPublisherInput)), "apps.publisher.trust")));
        routes.MapDelete("/system/apps/publishers/{keyId}", invoke(api =>
            api.WithSudoAccess("app-store", () => api.DeleteTrustedPublisher(), "apps.publisher.remove")));

        routes.MapPost("/system/apps/dev-sessions", invoke(api => api.WithSudoAccess("app-store", api.DevSession, "apps.dev.register")));
        routes.MapDelete("/system/apps/dev-sessions/{appId}", invoke(api => api.WithSudoAccess("app-store", api.DevSession, "apps.dev.remove")));
        routes.MapPost("/system/file-grants", invoke(api => api.WithAccess(null, () => api.HostResult(api.GrantFile))));
        routes.MapPost("/apps/{appId}/_stream-ticket", invoke(api => api.WithAccess(null, api.StreamTicket)));
        routes.Map("/apps/{appId}/_service/{serviceId}/{**subPath}", ProxyInstalledAppServiceAsync);
        routes.Map("/apps/{appId}/_service/{serviceId}", ProxyInstalledAppServiceAsync);
        routes.Map("/apps/{appId}/{**subPath}", ProxyInstalledAppBackendAsync);
        routes.Map("/apps/{appId}", ProxyInstalledAppBackendAsync);
    }

    /// <summary>
    /// 放宽软件包上传接口的单次请求体字节上限以容纳重型前端资源与 Native AOT 二进制
    /// </summary>
    private void AllowLargePackageBody()
    {
        var maxBody = context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
        if (maxBody is { IsReadOnly: false })
        {
            maxBody.MaxRequestBodySize = 360L * 1024 * 1024;
        }
    }

    /// <summary>
    /// 读取路由中的软件标识参数
    /// </summary>
    private string RouteAppId => (context.Request.RouteValues["appId"] as string ?? string.Empty).Trim();

    /// <summary>
    /// 获取软件中心完整视图 (已安装软件 + 运行时状态 + 本地软件源 + APT 依赖满足情况 + 受信任发布者)
    /// </summary>
    /// <returns>软件中心聚合响应</returns>
    private async Task<IResult> GetAppStoreOverview()
    {
        var locale = KernelLocalizer.Locale(context);
        var publishers = await db.QueryListAsync(
            "SELECT key_id, name, public_key_pem, is_builtin, created_at_ms FROM trusted_publishers ORDER BY is_builtin DESC, created_at_ms DESC",
            r => new TrustedPublisherDto(r.GetString(0), r.GetString(1), r.GetString(2), r.GetBoolean(3), r.GetInt64(4)),
            cancellationToken: Ct);

        var pubNameMap = publishers.ToDictionary(p => p.KeyId, p => p.Name, StringComparer.Ordinal);
        var pubPemMap = publishers.ToDictionary(p => p.KeyId, p => p.PublicKeyPem, StringComparer.Ordinal);

        var installedList = await LoadInstalledAppDtosAsync(locale, pubNameMap);
        var installedVerMap = installedList.ToDictionary(a => a.AppId, a => a.ActiveVersion, StringComparer.Ordinal);
        var sources = await LoadSources();
        var builtinLocal = sources.FirstOrDefault(s =>
            s.Source is { Id: "local-default", Enabled: true, Kind: "local", Url: "local://package-repo", IndexKeyId: null });
        if (builtinLocal.Source is { } localSource)
        {
            try
            {
                var (scanned, _) = await Installer.ScanCatalogPackagesAsync(null, null, Ct);
                if (builtinLocal.Index is null ||
                    builtinLocal.Index.Packages.Length != scanned.Packages.Length ||
                    localSource.LastSyncedAtMs != scanned.UpdatedAtMs)
                {
                    if (await CacheIndex(localSource, scanned))
                    {
                        sources = await LoadSources();
                    }
                }
            }
            catch (Exception ex) when (SourceFailure(ex))
            {
                // 内置目录瞬时读取异常时保留已有索引快照
            }
        }

        var catalog = await SourceCatalog(sources, pubPemMap, installedVerMap, locale);

        return Results.Json(
            new AppStoreOverviewResponse(installedList, catalog, publishers.ToArray(), sources.Select(s => s.Source).ToArray()),
            KernelJsonContext.Default.AppStoreOverviewResponse);
    }

    /// <summary>
    /// 对前端上传的 Base64 .hpkg 执行不落盘签名与宿主机 APT 依赖版本预检
    /// </summary>
    /// <param name="input">预检请求体</param>
    /// <returns>预检结果响应</returns>
    private async Task<IResult> PreflightUploadedPackage(HpkgPreflightInput input)
    {
        if (string.IsNullOrWhiteSpace(input.ContentBase64))
        {
            return Error();
        }

        byte[] rawBytes;
        try
        {
            rawBytes = Convert.FromBase64String(input.ContentBase64);
        }
        catch (FormatException)
        {
            return Error();
        }

        try
        {
            using var ms = new MemoryStream(rawBytes, writable: false);
            var preflight = await Installer.PreflightAsync(ms, KernelLocalizer.Locale(context), Ct);
            return Results.Json(preflight, KernelJsonContext.Default.HpkgPreflightResponse);
        }
        catch (HpkgInstallException ex)
        {
            return Error(ex.StatusCode, ex.ErrorCode);
        }
    }

    /// <summary>
    /// 组装全部已安装软件的本地化清单, 授权能力, APT 依赖状态与实时进程监管快照
    /// </summary>
    /// <param name="locale">目标语言</param>
    /// <param name="publisherNames">发布者名称字典</param>
    /// <returns>已安装软件 DTO 数组</returns>
    private async Task<InstalledAppDto[]> LoadInstalledAppDtosAsync(
        string locale,
        IReadOnlyDictionary<string, string>? publisherNames = null)
    {
        var names = publisherNames;
        if (names is null)
        {
            var pubs = await db.QueryListAsync(
                "SELECT key_id, name FROM trusted_publishers",
                r => (Key: r.GetString(0), Name: r.GetString(1)),
                cancellationToken: Ct);
            names = pubs.ToDictionary(x => x.Key, x => x.Name, StringComparer.Ordinal);
        }

        var rows = await db.QueryListAsync(
            """
            SELECT app_id, name, active_version, enabled, has_backend, publisher_key_id, manifest_json, installed_at_ms, updated_at_ms,
                   is_system, factory_version,
                   (SELECT json_group_array(version ORDER BY installed_at_ms DESC) FROM app_versions v WHERE v.app_id = installed_apps.app_id),
                   (SELECT json_group_array(capability ORDER BY capability) FROM app_capability_grants g WHERE g.app_id = installed_apps.app_id)
            FROM installed_apps
            ORDER BY updated_at_ms DESC, app_id ASC
            """,
            r => new
            {
                AppId = r.GetString(0),
                Name = r.GetString(1),
                ActiveVersion = r.GetString(2),
                Enabled = r.GetBoolean(3),
                HasBackend = r.GetBoolean(4),
                PublisherKeyId = r.GetString(5),
                ManifestJson = r.GetString(6),
                InstalledAt = r.GetInt64(7),
                UpdatedAt = r.GetInt64(8),
                IsSystem = r.GetBoolean(9),
                FactoryVersion = r.GetNullableString(10),
                VersionsJson = r.GetString(11),
                GrantsJson = r.GetString(12),
            },
            cancellationToken: Ct);

        var distinctSpecs = new Dictionary<string, HostAptDependencySpec>(StringComparer.Ordinal);
        var parsedRows = new List<(int Index, HarborPackageManifest? Manifest)>(rows.Count);
        for (var idx = 0; idx < rows.Count; idx++)
        {
            var manifest = JsonSerializer.Deserialize(rows[idx].ManifestJson, HarborAppSdkJsonContext.Default.HarborPackageManifest);
            parsedRows.Add((idx, manifest));
            if (manifest?.AptDependencies is not null)
            {
                foreach (var dep in manifest.AptDependencies)
                {
                    if (HostAptDependencyProbe.IsValidSpec(dep.Package, dep.MinVersion))
                    {
                        var key = $"{dep.Package.Trim()}|{dep.MinVersion?.Trim() ?? string.Empty}";
                        distinctSpecs.TryAdd(key, new HostAptDependencySpec(dep.Package.Trim(), dep.MinVersion?.Trim()));
                    }
                }
            }
        }

        var aptLookup = await Installer.BatchCheckSpecsLookupAsync(distinctSpecs.Values.ToArray(), Ct);
        var rowMap = parsedRows.ToDictionary(entry => rows[entry.Index].AppId, entry => (Row: rows[entry.Index], entry.Manifest), StringComparer.Ordinal);
        var useLegacyFallback = !SystemPackageWhitelist.HasBundledSystemHpkgs(options.SystemPackagesDirectory);
        var handledIds = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<InstalledAppDto>(rows.Count + (useLegacyFallback ? 21 : 0));
        var defaultPublisherName = locale == "en-US" ? "HarborOS System" : "HarborOS 系统";

        if (useLegacyFallback)
        {
            foreach (var sysItem in SystemPackageWhitelist.LegacyFallbackItems(locale))
            {
                handledIds.Add(sysItem.Id);
                if (rowMap.TryGetValue(sysItem.Id, out var overlay))
                {
                    var row = overlay.Row;
                    var manifest = overlay.Manifest;
                    var loc = manifest?.Locales?.GetValueOrDefault(locale);
                    var dbVersions = JsonSerializer.Deserialize(row.VersionsJson, KernelJsonContext.Default.StringArray) ?? [row.ActiveVersion];
                    var versions = dbVersions.Append(sysItem.Version).Distinct(StringComparer.Ordinal).ToArray();
                    var grants = JsonSerializer.Deserialize(row.GrantsJson, KernelJsonContext.Default.StringArray) ?? [];
                    var session = row.HasBackend ? Supervisor.GetSessionSnapshot(row.AppId) : null;
                    var state = !row.HasBackend ? "system" : session is not null ? "running" : "stopped";
                    var aptStatuses = HpkgPackageInstaller.ResolveMappedAptStatuses(manifest?.AptDependencies, aptLookup);
                    var pubName = row.PublisherKeyId == "harbor-os"
                        ? defaultPublisherName
                        : names.GetValueOrDefault(row.PublisherKeyId, row.PublisherKeyId);

                    list.Add(new InstalledAppDto(
                        sysItem.Id,
                        loc?.Name ?? manifest?.Name ?? sysItem.Name,
                        loc?.Description ?? manifest?.Description ?? sysItem.Description,
                        row.ActiveVersion,
                        versions,
                        manifest?.Icon ?? sysItem.Icon,
                        sysItem.AlwaysAllowed || row.Enabled,
                        row.HasBackend,
                        state,
                        session?.Pid,
                        session?.ActiveRequests ?? 0,
                        manifest?.Backend?.IdleTimeoutSeconds ?? 300,
                        session?.LastActiveAtMs,
                        row.PublisherKeyId,
                        pubName,
                        manifest?.Capabilities.ToArray() ?? [],
                        grants,
                        aptStatuses,
                        row.InstalledAt,
                        row.UpdatedAt,
                        manifest?.Widgets is { Count: > 0 } ? manifest.Widgets.ToArray() : sysItem.Widgets,
                        manifest?.FileHandlers is { Count: > 0 } ? manifest.FileHandlers.ToArray() : sysItem.FileHandlers,
                        IsSystemPackage: true,
                        CanUninstall: false,
                        FactoryVersion: row.FactoryVersion ?? sysItem.Version));
                }
                else
                {
                    list.Add(new InstalledAppDto(
                        sysItem.Id,
                        sysItem.Name,
                        sysItem.Description,
                        sysItem.Version,
                        [sysItem.Version],
                        sysItem.Icon,
                        Enabled: true,
                        HasBackend: false,
                        RuntimeState: "system",
                        Pid: null,
                        ActiveRequests: 0,
                        IdleTimeoutSeconds: 0,
                        LastActiveAtMs: null,
                        PublisherKeyId: "harbor-os",
                        PublisherName: defaultPublisherName,
                        RequestedCapabilities: [],
                        GrantedCapabilities: [],
                        AptDependencies: [],
                        InstalledAtMs: 0,
                        UpdatedAtMs: 0,
                        Widgets: sysItem.Widgets,
                        FileHandlers: sysItem.FileHandlers,
                        IsSystemPackage: true,
                        CanUninstall: false,
                        FactoryVersion: sysItem.Version));
                }
            }
        }

        foreach (var (idx, manifest) in parsedRows)
        {
            var row = rows[idx];
            if (handledIds.Contains(row.AppId))
            {
                continue;
            }

            var isSystem = row.IsSystem || SystemPackageWhitelist.IsSystemPackage(row.AppId);
            var loc = manifest?.Locales?.GetValueOrDefault(locale);
            var versions = JsonSerializer.Deserialize(row.VersionsJson, KernelJsonContext.Default.StringArray) ?? [row.ActiveVersion];
            var grants = JsonSerializer.Deserialize(row.GrantsJson, KernelJsonContext.Default.StringArray) ?? [];
            var session = row.HasBackend ? Supervisor.GetSessionSnapshot(row.AppId) : null;
            var state = !row.HasBackend ? (isSystem ? "system" : "static") : session is not null ? "running" : "stopped";
            var aptStatuses = HpkgPackageInstaller.ResolveMappedAptStatuses(manifest?.AptDependencies, aptLookup);
            var pubName = row.PublisherKeyId == "harbor-os"
                ? defaultPublisherName
                : names.GetValueOrDefault(row.PublisherKeyId, row.PublisherKeyId);

            list.Add(new InstalledAppDto(
                row.AppId,
                loc?.Name ?? manifest?.Name ?? row.Name,
                loc?.Description ?? manifest?.Description ?? string.Empty,
                row.ActiveVersion,
                versions,
                manifest?.Icon ?? "lucide:box",
                SystemPackageWhitelist.IsCoreRequired(row.AppId) || row.Enabled,
                row.HasBackend,
                state,
                session?.Pid,
                session?.ActiveRequests ?? 0,
                manifest?.Backend?.IdleTimeoutSeconds ?? 300,
                session?.LastActiveAtMs,
                row.PublisherKeyId,
                pubName,
                manifest?.Capabilities.ToArray() ?? [],
                grants,
                aptStatuses,
                row.InstalledAt,
                row.UpdatedAt,
                manifest?.Widgets?.ToArray() ?? [],
                manifest?.FileHandlers?.ToArray() ?? [],
                IsSystemPackage: isSystem,
                CanUninstall: !isSystem,
                FactoryVersion: isSystem ? (row.FactoryVersion ?? row.ActiveVersion) : null));
        }

        return list.ToArray();
    }

    /// <summary>
    /// 接收前端上传的 Base64 .hpkg 归档并完成验签, APT 依赖核验补齐与分流安装
    /// </summary>
    /// <param name="input">上传安装请求</param>
    /// <returns>安装后的软件 DTO</returns>
    private async Task<IResult> InstallUploadedPackage(InstallHpkgUploadInput input)
    {
        if (string.IsNullOrWhiteSpace(input.ContentBase64))
        {
            return Error();
        }

        byte[] rawBytes;
        try
        {
            rawBytes = Convert.FromBase64String(input.ContentBase64);
        }
        catch (FormatException)
        {
            return Error();
        }

        using var ms = new MemoryStream(rawBytes, writable: false);
        return await ExecuteInstallStreamAsync(ms, input.GrantedCapabilities ?? [], input.AutoInstallAptDependencies,
            allowDowngrade: input.AllowDowngrade, expectedUpdatedAtMs: input.ExpectedUpdatedAtMs);
    }

    /// <summary>
    /// 从本地软件源仓库目录一键安装指定的 .hpkg 包文件 (自动检查并按需安装 APT 依赖包)
    /// </summary>
    /// <param name="input">软件源安装请求</param>
    /// <returns>安装后的软件 DTO</returns>
    private async Task<IResult> InstallCatalogPackage(InstallCatalogHpkgInput input)
    {
        if (!HpkgPackageInstaller.ValidPackageName(input.PackageFileName))
        {
            return Error();
        }

        var source = (await LoadSources("local-default")).SingleOrDefault().Source;
        var fullFile = Path.Combine(options.PackagesCatalogDirectory, input.PackageFileName);
        if (source is not { Enabled: true } || !File.Exists(fullFile) || File.ResolveLinkTarget(fullFile, false) != null)
        {
            return Error(404, "not_found");
        }

        await using var fs = File.OpenRead(fullFile);
        if (fs.Length > PackageLimit)
        {
            return Error(413, "hpkg_invalid_package");
        }

        return await ExecuteInstallStreamAsync(fs, input.GrantedCapabilities ?? [], input.AutoInstallAptDependencies,
            allowDowngrade: input.AllowDowngrade, expectedUpdatedAtMs: input.ExpectedUpdatedAtMs);
    }

    /// <summary>
    /// 串行执行安装与宿主依赖变更, 并发请求返回冲突供用户稍后重试
    /// </summary>
    /// <param name="operation">完成权限检查后的软件变更</param>
    /// <returns>变更结果或并发冲突</returns>
    private async Task<IResult> WithPackageChange(Func<Task<IResult>> operation)
    {
        if (!await Installer.ChangeGate.WaitAsync(0, Ct))
        {
            return Error(409, "state_changed");
        }

        try
        {
            return await operation();
        }
        finally
        {
            Installer.ChangeGate.Release();
        }
    }

    /// <summary>
    /// 调用安装器执行归档流验签, APT 依赖满足与解包并返回最新软件详情 DTO
    /// </summary>
    /// <param name="stream">归档读取流</param>
    /// <param name="grants">批准的能力集合</param>
    /// <param name="autoInstallApt">是否自动补齐缺失 APT 依赖</param>
    /// <param name="expected">软件源中的目标包</param>
    /// <param name="allowDowngrade">用户已确认回退</param>
    /// <param name="expectedUpdatedAtMs">批准操作时的安装记录版本</param>
    /// <returns>HTTP 结果</returns>
    private Task<IResult> ExecuteInstallStreamAsync(Stream stream, string[] grants, bool autoInstallApt,
        HarborRepositoryPackageItemDto? expected = null, bool allowDowngrade = false, long? expectedUpdatedAtMs = null) =>
        WithPackageChange(async () =>
    {
        try
        {
            var actorId = SnowflakeId.Parse(User.Profile.Id);
            var (manifest, _, aptLog) = await Installer.InstallAsync(
                stream,
                grants,
                autoInstallApt,
                actorId,
                User.Profile.Username,
                Ct, expected, allowDowngrade, expectedUpdatedAtMs);
            AuditTarget = $"{manifest.Id}@{manifest.Version}";
            var all = await LoadInstalledAppDtosAsync(KernelLocalizer.Locale(context));
            var item = all.First(a => a.AppId == manifest.Id) with { AptInstallLog = aptLog };
            return Results.Json(item, KernelJsonContext.Default.InstalledAppDto, statusCode: StatusCodes.Status201Created);
        }
        catch (HpkgInstallException ex)
        {
            return Error(ex.StatusCode, ex.ErrorCode);
        }
    });

    /// <summary>
    /// 原子更新软件启用状态与授权, 停用提交后等待后台进程退出
    /// </summary>
    /// <param name="input">更新参数</param>
    /// <returns>更新后的软件 DTO</returns>
    private async Task<IResult> UpdateInstalledApp(UpdateInstalledAppInput input)
    {
        var appId = AuditTarget = RouteAppId;
        if (SystemPackageWhitelist.IsCoreRequired(appId) && !input.Enabled)
        {
            return Error(409, "system_package_core_required");
        }

        var manifestJson = await db.QuerySingleOrDefaultAsync(
            "SELECT manifest_json FROM installed_apps WHERE app_id = $id",
            r => r.GetString(0),
            p => p.AddWithValue("$id", appId),
            Ct);
        var now = Now;
        if (manifestJson is null)
        {
            var sysItem = !SystemPackageWhitelist.HasBundledSystemHpkgs(options.SystemPackagesDirectory)
                ? SystemPackageWhitelist.FindLegacyFallback(appId, KernelLocalizer.Locale(context))
                : null;
            if (sysItem is null)
            {
                return Error(404, "not_found");
            }

            var baseline = new HarborPackageManifest(
                SchemaVersion: 1,
                sysItem.Id,
                sysItem.Name,
                sysItem.Description,
                sysItem.Version,
                sysItem.Icon,
                WebEntry: "index.html",
                sysItem.DefaultSize,
                sysItem.MinSize,
                Capabilities: []);
            manifestJson = JsonSerializer.Serialize(baseline, HarborAppSdkJsonContext.Default.HarborPackageManifest);
            await db.ExecuteWriteAsync(
                """
                INSERT INTO installed_apps(
                    app_id, name, active_version, enabled, has_backend, publisher_key_id, manifest_json, installed_at_ms, updated_at_ms, is_system, factory_version)
                VALUES($id, $name, $ver, $en, 0, 'harbor-os', $json, $now, $now, 1, $ver)
                """,
                p =>
                {
                    p.AddWithValue("$id", sysItem.Id);
                    p.AddWithValue("$name", sysItem.Name);
                    p.AddWithValue("$ver", sysItem.Version);
                    p.AddWithValue("$en", input.Enabled ? 1 : 0);
                    p.AddWithValue("$json", manifestJson);
                    p.AddWithValue("$now", now);
                },
                Ct);
            var sysUpdated = (await LoadInstalledAppDtosAsync(KernelLocalizer.Locale(context))).First(a => a.AppId == appId);
            return Results.Json(sysUpdated, KernelJsonContext.Default.InstalledAppDto);
        }

        var manifest = JsonSerializer.Deserialize(manifestJson, HarborAppSdkJsonContext.Default.HarborPackageManifest);
        var allowedSet = (manifest?.Capabilities ?? []).ToHashSet(StringComparer.Ordinal);
        var cleanGrants = (input.GrantedCapabilities ?? [])
            .Where(c => allowedSet.Contains(c))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var actorId = SnowflakeId.Parse(User.Profile.Id);

        await db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            await tx.ExecuteAsync(
                "UPDATE installed_apps SET enabled = $en, updated_at_ms = max(updated_at_ms+1,$now) WHERE app_id = $id",
                p =>
                {
                    p.AddWithValue("$en", input.Enabled ? 1 : 0);
                    p.AddWithValue("$now", now);
                    p.AddWithValue("$id", appId);
                },
                token);

            await tx.ExecuteAsync("DELETE FROM app_capability_grants WHERE app_id = $id", p => p.AddWithValue("$id", appId), token);
            if (!cleanGrants.Contains("service.local-files.sources", StringComparer.Ordinal))
            {
                await tx.ExecuteAsync("DELETE FROM source_grants WHERE app_id=$id", p => p.AddWithValue("$id", appId), token);
            }
            foreach (var cap in cleanGrants)
            {
                await tx.ExecuteAsync(
                    "INSERT INTO app_capability_grants(app_id, capability, approved_by, approved_at_ms) VALUES($id, $cap, $actor, $now)",
                    p =>
                    {
                        p.AddWithValue("$id", appId);
                        p.AddWithValue("$cap", cap);
                        p.AddWithValue("$actor", actorId);
                        p.AddWithValue("$now", now);
                    },
                    token);
            }
        }, Ct);

        if (!input.Enabled)
        {
            // 先提交停用, 让排队唤醒的常驻任务读到禁用状态. 请求断开也必须完成进程清理
            await Supervisor.StopAppAsync(appId, CancellationToken.None);
        }

        var updated = (await LoadInstalledAppDtosAsync(KernelLocalizer.Locale(context))).First(a => a.AppId == appId);
        return Results.Json(updated, KernelJsonContext.Default.InstalledAppDto);
    }

    /// <summary>
    /// 手动唤醒, 停止或重启已安装软件的后端 UDS 子进程
    /// </summary>
    /// <param name="input">进程控制参数</param>
    /// <returns>最新软件运行状态 DTO</returns>
    private async Task<IResult> ControlAppRuntime(AppRuntimeActionInput input)
    {
        var appId = AuditTarget = RouteAppId;
        if (input.Action is not ("wake" or "stop" or "restart"))
        {
            return Error();
        }

        var exists = await db.QueryScalarInt64Async(
            "SELECT EXISTS(SELECT 1 FROM installed_apps WHERE app_id = $id)",
            p => p.AddWithValue("$id", appId),
            Ct);
        if (exists == 0)
        {
            return Error(404, "not_found");
        }

        try
        {
            if (input.Action == "stop")
            {
                await Supervisor.StopAppAsync(appId, Ct);
            }
            else if (input.Action == "restart")
            {
                await Supervisor.StopAppAsync(appId, Ct);
                await Supervisor.EnsureRunningAsync(appId, Ct);
            }
            else
            {
                await Supervisor.EnsureRunningAsync(appId, Ct);
            }
        }
        catch (InvalidOperationException)
        {
            return Error(502, "app_backend_unavailable");
        }

        var dto = (await LoadInstalledAppDtosAsync(KernelLocalizer.Locale(context))).First(a => a.AppId == appId);
        return Results.Json(dto, KernelJsonContext.Default.InstalledAppDto);
    }

    /// <summary>
    /// 卸载指定的已安装软件包
    /// </summary>
    /// <returns>无内容响应</returns>
    private async Task<IResult> UninstallPackage()
    {
        var appId = AuditTarget = RouteAppId;
        try
        {
            var ok = await Installer.UninstallAsync(appId, Ct);
            return ok ? Results.NoContent() : Error(404, "not_found");
        }
        catch (HpkgInstallException ex)
        {
            return Error(ex.StatusCode, ex.ErrorCode);
        }
    }

    /// <summary>
    /// 将已更新的 T0 系统基础软件包回退至出厂基线版本
    /// </summary>
    /// <returns>回退后的软件详情 DTO</returns>
    private async Task<IResult> RollbackSystemPackage()
    {
        var appId = AuditTarget = RouteAppId;
        if (!SystemPackageWhitelist.IsSystemPackage(appId))
        {
            return Error(404, "not_found");
        }

        await Installer.RollbackSystemPackageAsync(appId, Ct);
        var dto = (await LoadInstalledAppDtosAsync(KernelLocalizer.Locale(context)))
            .FirstOrDefault(a => a.AppId == appId);
        return dto is null
            ? Error(404, "not_found")
            : Results.Json(dto, KernelJsonContext.Default.InstalledAppDto);
    }

    /// <summary>
    /// 校验并导入新的受信任发布者 ECDSA P-256 公钥
    /// </summary>
    /// <param name="input">公钥导入参数</param>
    /// <returns>受信任发布者 DTO</returns>
    private async Task<IResult> TrustPublisherKey(TrustPublisherInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Name) || string.IsNullOrWhiteSpace(input.PublicKeyPem))
        {
            return Error();
        }

        string keyId;
        try
        {
            keyId = PackageSigner.ComputeKeyId(input.PublicKeyPem.Trim());
        }
        catch (Exception ex) when (ex is ArgumentException or CryptographicException)
        {
            return Error();
        }

        AuditTarget = keyId;
        var now = Now;
        await db.ExecuteWriteAsync(
            """
            INSERT INTO trusted_publishers(key_id, name, public_key_pem, is_builtin, created_at_ms)
            VALUES($id, $name, $pem, 0, $now)
            ON CONFLICT(key_id) DO UPDATE SET name = excluded.name
            """,
            p =>
            {
                p.AddWithValue("$id", keyId);
                p.AddWithValue("$name", input.Name.Trim());
                p.AddWithValue("$pem", input.PublicKeyPem.Trim());
                p.AddWithValue("$now", now);
            },
            Ct);

        var dto = new TrustedPublisherDto(keyId, input.Name.Trim(), input.PublicKeyPem.Trim(), IsBuiltin: false, now);
        return Results.Json(dto, KernelJsonContext.Default.TrustedPublisherDto, statusCode: StatusCodes.Status201Created);
    }

    /// <summary>
    /// 移除非内置的受信任发布者公钥
    /// </summary>
    /// <returns>无内容响应</returns>
    private async Task<IResult> DeleteTrustedPublisher()
    {
        var keyId = AuditTarget = (context.Request.RouteValues["keyId"] as string ?? string.Empty).Trim();
        var builtin = await db.QuerySingleOrDefaultAsync(
            "SELECT is_builtin FROM trusted_publishers WHERE key_id = $id",
            r => (bool?)r.GetBoolean(0),
            p => p.AddWithValue("$id", keyId),
            Ct);
        if (builtin is null)
        {
            return Error(404, "not_found");
        }

        if (builtin.Value)
        {
            return Error(409, "publisher_builtin_protected");
        }

        await db.ExecuteWriteAsync("DELETE FROM trusted_publishers WHERE key_id = $id", p => p.AddWithValue("$id", keyId), Ct);
        return Results.NoContent();
    }

    /// <summary>
    /// 统一校验应用代理网关请求的三源 Origin 边界与单次 __harbor_ticket 流票据, 杜绝跨源请求回退 Cookie 鉴权
    /// </summary>
    /// <param name="http">当前 HTTP 上下文</param>
    /// <param name="api">当前核心 API 实例</param>
    /// <param name="opts">微内核三源配置</param>
    /// <returns>已拦截或已完成预检时返回 true, 允许继续进入业务鉴权与代理时返回 false</returns>
    private static async Task<bool> TryInterceptAppProxyOriginOrConsumeTicketAsync(
        HttpContext http,
        CoreApi api,
        Configuration.KernelOptions opts)
    {
        if (!KernelApplication.IsAllowedShellOriginRequest(http, opts))
        {
            await api.Error(StatusCodes.Status403Forbidden, "csrf_origin_forbidden").ExecuteAsync(http);
            return true;
        }

        var origins = Gateway.ThreeOriginResolver.BuildDesktopConfig(http, opts, KernelApplication.KernelVersion);
        var hasHost = !string.IsNullOrWhiteSpace(http.Request.Host.Host);
        var rawOrigin = http.Request.Headers.Origin.Count == 1
            ? (http.Request.Headers.Origin[0]?.Trim() ?? string.Empty)
            : string.Empty;
        var isCrossDesktopOrigin = !string.IsNullOrEmpty(rawOrigin) &&
            (((hasHost || !string.IsNullOrWhiteSpace(opts.PublicPackageOrigin)) &&
              KernelApplication.MatchesConfiguredOrigin(rawOrigin, origins.PackageOrigin, requireBareOrigin: true)) ||
             ((hasHost || !string.IsNullOrWhiteSpace(opts.PublicDevPreviewOrigin)) &&
              KernelApplication.MatchesConfiguredOrigin(rawOrigin, origins.DevPreviewOrigin, requireBareOrigin: true)));
        var rawReferer = string.IsNullOrEmpty(rawOrigin) ? http.Request.Headers.Referer.ToString().Trim() : string.Empty;
        var isCrossDesktopReferer = !string.IsNullOrEmpty(rawReferer) &&
            !(hasHost && KernelApplication.MatchesConfiguredOrigin(rawReferer, origins.ShellOrigin, requireBareOrigin: false)) &&
            (((hasHost || !string.IsNullOrWhiteSpace(opts.PublicPackageOrigin)) &&
              KernelApplication.MatchesConfiguredOrigin(rawReferer, origins.PackageOrigin, requireBareOrigin: false)) ||
             ((hasHost || !string.IsNullOrWhiteSpace(opts.PublicDevPreviewOrigin)) &&
              KernelApplication.MatchesConfiguredOrigin(rawReferer, origins.DevPreviewOrigin, requireBareOrigin: false)));

        var isWebSocket = http.WebSockets.IsWebSocketRequest ||
                          string.Equals(http.Request.Headers.Upgrade.ToString(), "websocket", StringComparison.OrdinalIgnoreCase);
        if (isCrossDesktopOrigin && !isWebSocket)
        {
            http.Response.Headers.AccessControlAllowOrigin = rawOrigin;
            http.Response.Headers.Append("Vary", "Origin");
            if (HttpMethods.IsOptions(http.Request.Method))
            {
                http.Response.StatusCode = StatusCodes.Status204NoContent;
                return true;
            }
        }

        var hasTicketQuery = http.Request.Query.ContainsKey("__harbor_ticket");
        if (isCrossDesktopOrigin || isCrossDesktopReferer || hasTicketQuery)
        {
            if (!hasTicketQuery)
            {
                await api.Error(StatusCodes.Status403Forbidden, "csrf_origin_forbidden").ExecuteAsync(http);
                return true;
            }

            if (!KernelApplication.IsAllowedStreamTicketHttpMethod(http))
            {
                await api.Error(StatusCodes.Status405MethodNotAllowed, "method_not_allowed").ExecuteAsync(http);
                return true;
            }

            var expectedPurpose = KernelApplication.BuildAppStreamTicketPurpose(
                api.RouteAppId,
                KernelApplication.ExtractAppProxySubPath(http.Request.Path.Value ?? string.Empty));
            var validTicket = KernelApplication.TryGetSingleStreamTicket(http.Request.Query, out var ticket);
            if (validTicket && IsPlayback(http.Request, ticket, expectedPurpose, api.TokenHash()))
            {
                return false;
            }
            if (!validTicket || !api.Tickets.TryConsumeTicket(ticket, expectedPurpose, out var hash))
            {
                await api.Error(StatusCodes.Status401Unauthorized, "auth_session_required").ExecuteAsync(http);
                return true;
            }

            api.streamSessionHash = hash;
        }

        return false;
    }

    /// <summary>
    /// 验证用户软件访问授权与服务声明后将 :81 跨应用服务请求按前缀重写并转发至目标软件后端 UDS 进程
    /// </summary>
    /// <param name="http">当前 HTTP 上下文</param>
    /// <returns>异步代理任务</returns>
    private static async Task ProxyInstalledAppServiceAsync(HttpContext http)
    {
        var db = http.RequestServices.GetRequiredService<SqliteDatabase>();
        var keys = http.RequestServices.GetRequiredService<MasterKeyProvider>();
        var opts = http.RequestServices.GetRequiredService<Configuration.KernelOptions>();
        var bridge = http.RequestServices.GetRequiredService<IHarborHostBridge>();
        var api = new CoreApi(http, db, keys, opts, bridge);

        if (await TryInterceptAppProxyOriginOrConsumeTicketAsync(http, api, opts))
        {
            return;
        }

        if (await api.Authenticate(null, false) is { } authErr)
        {
            await authErr.ExecuteAsync(http);
            return;
        }

        var appId = api.RouteAppId;
        var serviceId = (http.Request.RouteValues["serviceId"] as string ?? string.Empty).Trim();
        if (!api.User.Profile.IsAdmin &&
            !SystemPackageWhitelist.IsCoreRequired(appId) &&
            !api.User.Profile.GrantedAppIds.Contains(appId))
        {
            await api.Error(403, "app_access_denied").ExecuteAsync(http);
            return;
        }

        HarborPackageManifest? manifest = null;
        var hasBackend = false;
        if (api.Supervisor.DevSessions.TryGetValue(appId, out var dev))
        {
            manifest = dev.Manifest;
            hasBackend = dev.Manifest.Backend is not null || !string.IsNullOrWhiteSpace(dev.BackendSocket);
        }
        else
        {
            var appRow = await db.QuerySingleOrDefaultAsync(
                "SELECT enabled, has_backend, manifest_json FROM installed_apps WHERE app_id = $id",
                r => new { Enabled = r.GetBoolean(0), HasBackend = r.GetBoolean(1), ManifestJson = r.GetString(2) },
                p => p.AddWithValue("$id", appId),
                http.RequestAborted);
            if (appRow is null || !appRow.HasBackend)
            {
                await api.Error(404, "service_not_found").ExecuteAsync(http);
                return;
            }

            if (!appRow.Enabled)
            {
                await api.Error(403, "app_disabled").ExecuteAsync(http);
                return;
            }

            hasBackend = appRow.HasBackend;
            try
            {
                manifest = JsonSerializer.Deserialize(appRow.ManifestJson, HarborAppSdkJsonContext.Default.HarborPackageManifest);
            }
            catch (JsonException)
            {
                manifest = null;
            }
        }

        var service = manifest?.Services?.FirstOrDefault(
            s => s is not null && string.Equals(s.Id, serviceId, StringComparison.Ordinal));
        if (service is null || !hasBackend)
        {
            await api.Error(404, "service_not_found").ExecuteAsync(http);
            return;
        }

        var subPath = http.Request.RouteValues["subPath"] as string ?? string.Empty;
        if (!KernelSdkSocketHost.TryRewriteServicePath(service.PathPrefix, subPath, out var rewrittenPath))
        {
            await api.Error(400, "validation_failed").ExecuteAsync(http);
            return;
        }

        var caller = new HarborCallerIdentity(
            SnowflakeId.Parse(api.User.Profile.Id),
            api.User.Profile.Username,
            api.User.Profile.LinuxUid,
            api.User.Profile.IsAdmin,
            SudoActive: (api.User.Until ?? 0) > Now,
            http.TraceIdentifier);

        try
        {
            if (IsForegroundRequest(http.Request))
            {
                http.RequestServices.GetRequiredService<ITidalExecutionGate>().PrioritizeForeground();
            }
            await api.Supervisor.ProxyHttpAsync(http, appId, rewrittenPath, caller);
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or IOException or System.Net.WebSockets.WebSocketException)
        {
            if (!http.Response.HasStarted)
            {
                await api.Error(502, "app_backend_unavailable").ExecuteAsync(http);
            }
        }
    }

    /// <summary>
    /// 只将经网关鉴权的媒体浏览和用户主动导航视为前台交互, 排除预取和常规轮询
    /// </summary>
    /// <param name="request">已核验目标应用访问权的浏览器请求</param>
    /// <returns>需要抢占后台工作的交互请求</returns>
    internal static bool IsForegroundRequest(HttpRequest request) =>
        HttpMethods.IsGet(request.Method) && !request.Headers.ContainsKey("Sec-Purpose") &&
        !request.Headers.ContainsKey("Purpose") &&
        (request.Headers["Sec-Fetch-Dest"].ToString() is "image" or "audio" or "video" ||
            request.Headers["Sec-Fetch-User"].ToString() == "?1" || request.Headers.Range.Count > 0);

    /// <summary>
    /// 验证用户软件访问授权后按需唤醒 .hpkg 后端进程并将 HTTP 请求经专属 Unix 域套接字转发
    /// </summary>
    /// <param name="http">当前 HTTP 上下文</param>
    /// <returns>异步代理任务</returns>
    private static async Task ProxyInstalledAppBackendAsync(HttpContext http)
    {
        var db = http.RequestServices.GetRequiredService<SqliteDatabase>();
        var keys = http.RequestServices.GetRequiredService<MasterKeyProvider>();
        var opts = http.RequestServices.GetRequiredService<Configuration.KernelOptions>();
        var bridge = http.RequestServices.GetRequiredService<IHarborHostBridge>();
        var api = new CoreApi(http, db, keys, opts, bridge);

        if (await TryInterceptAppProxyOriginOrConsumeTicketAsync(http, api, opts))
        {
            return;
        }
        if (await api.Authenticate(null, false) is { } authErr)
        {
            await authErr.ExecuteAsync(http);
            return;
        }

        var appId = api.RouteAppId;
        if (!api.User.Profile.IsAdmin && !api.User.Profile.GrantedAppIds.Contains(appId))
        {
            await api.Error(403, "app_access_denied").ExecuteAsync(http);
            return;
        }

        var appRow = await db.QuerySingleOrDefaultAsync(
            "SELECT enabled, has_backend FROM installed_apps WHERE app_id = $id",
            r => new { Enabled = r.GetBoolean(0), HasBackend = r.GetBoolean(1) },
            p => p.AddWithValue("$id", appId),
            http.RequestAborted);
        var dev = api.Supervisor.DevSessions.ContainsKey(appId);
        if (!dev && (appRow is null || !appRow.HasBackend))
        {
            await api.Error(404, "not_found").ExecuteAsync(http);
            return;
        }

        if (!dev && appRow?.Enabled != true)
        {
            await api.Error(403, "app_disabled").ExecuteAsync(http);
            return;
        }

        var subPath = http.Request.RouteValues["subPath"] as string ?? string.Empty;
        var caller = new HarborCallerIdentity(
            SnowflakeId.Parse(api.User.Profile.Id),
            api.User.Profile.Username,
            api.User.Profile.LinuxUid,
            api.User.Profile.IsAdmin,
            SudoActive: (api.User.Until ?? 0) > Now,
            http.TraceIdentifier);

        try
        {
            if (IsForegroundRequest(http.Request))
            {
                http.RequestServices.GetRequiredService<ITidalExecutionGate>().PrioritizeForeground();
            }
            await api.Supervisor.ProxyHttpAsync(http, appId, subPath, caller);
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or IOException or System.Net.WebSockets.WebSocketException)
        {
            if (!http.Response.HasStarted)
            {
                await api.Error(502, "app_backend_unavailable").ExecuteAsync(http);
            }
        }
    }
}
