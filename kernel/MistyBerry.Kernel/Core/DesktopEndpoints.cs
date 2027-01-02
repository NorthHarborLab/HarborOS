using System.Text;
using System.Text.Json;
using MistyBerry.AppSdk;
using MistyBerry.Crypto;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Gateway;
using MistyBerry.Kernel.Packages;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 提供本地化软件目录与个人存储
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 注册桌面接口
    /// </summary>
    /// <param name="routes">接口组</param>
    /// <param name="invoke">请求处理器工厂</param>
    private static void MapDesktop(RouteGroupBuilder routes, Func<Func<CoreApi, Task<IResult>>, RequestDelegate> invoke)
    {
        routes.MapGet("/desktop/catalog", invoke(api => api.Desktop()));
        routes.MapGet("/desktop/services", invoke(api => api.DesktopServices()));
        routes.MapGet("/desktop/storage", invoke(api => api.Storage()));
        routes.MapPost("/desktop/storage/mutate", invoke(async api => await api.Mutate(await api.Read(KernelJsonContext.Default.DesktopMutationRequest))));
    }

    /// <summary>
    /// 合并系统入口与启用的软件包并应用授权
    /// </summary>
    /// <returns>当前可见目录</returns>
    private async Task<DesktopCatalogItemDto[]> Catalog()
    {
        var locale = KernelLocalizer.Locale(context);
        var origin = ThreeOriginResolver.BuildDesktopConfig(context, options, KernelApplication.KernelVersion).PackageOrigin;
        var packages = await db.QueryListAsync("""
            SELECT app_id,active_version,enabled,manifest_json,has_backend,is_system FROM installed_apps ORDER BY app_id
            """, row => (
                Id: row.GetString(0),
                Version: row.GetString(1),
                Enabled: row.GetBoolean(2),
                Json: row.GetString(3),
                HasBackend: row.GetBoolean(4),
                IsSystem: row.GetBoolean(5)), cancellationToken: Ct);
        var packageMap = packages.ToDictionary(p => p.Id, StringComparer.Ordinal);
        var handledIds = new HashSet<string>(StringComparer.Ordinal);
        var items = new List<DesktopCatalogItemDto>();
        var useLegacyFallback = !SystemPackageWhitelist.HasBundledSystemMbpkgs(options.SystemPackagesDirectory);

        if (useLegacyFallback)
        {
            foreach (var sysItem in SystemPackageWhitelist.LegacyFallbackItems(locale))
            {
                handledIds.Add(sysItem.Id);
                if (packageMap.TryGetValue(sysItem.Id, out var overlay))
                {
                    if (!overlay.Enabled && !sysItem.AlwaysAllowed)
                    {
                        continue;
                    }

                    MistyBerryPackageManifest? manifest = null;
                    try
                    {
                        manifest = JsonSerializer.Deserialize(overlay.Json, MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest);
                    }
                    catch (JsonException)
                    {
                        manifest = null;
                    }

                    var overlayWebDir = Path.Combine(options.PublicPackagesDirectory, sysItem.Id, overlay.Version);
                    if (manifest is not null &&
                        !string.IsNullOrWhiteSpace(manifest.WebEntry) &&
                        Directory.Exists(overlayWebDir))
                    {
                        var locText = manifest.Locales?.GetValueOrDefault(locale);
                        var entryUrl = $"{origin}/packages/{sysItem.Id}/{overlay.Version}/{manifest.WebEntry.TrimStart('/')}";
                        var widgets = manifest.Widgets is { Count: > 0 }
                            ? NormalizeWidgets(manifest.Widgets, locale)
                            : sysItem.Widgets;
                        var handlers = manifest.FileHandlers is { Count: > 0 }
                            ? manifest.FileHandlers.Select(h => h with { Name = h.Locales?.GetValueOrDefault(locale)?.Name ?? h.Name }).ToArray()
                            : sysItem.FileHandlers;
                        items.Add(sysItem with
                        {
                            Name = locText?.Name ?? manifest.Name,
                            Description = locText?.Description ?? manifest.Description,
                            Icon = string.IsNullOrWhiteSpace(manifest.Icon) ? sysItem.Icon : manifest.Icon,
                            DefaultSize = manifest.DefaultSize,
                            MinSize = manifest.MinSize,
                            Version = overlay.Version,
                            EntryUrl = entryUrl,
                            Widgets = widgets,
                            FileHandlers = handlers,
                            MbpkgBackend = overlay.HasBackend ? true : null,
                            Intents = manifest.Intents is { Count: > 0 } ? NormalizeIntents(manifest.Intents, locale) : sysItem.Intents,
                            Commands = NormalizeCommands(manifest.Commands, locale),
                            Services = NormalizeServices(manifest.Services, locale),
                        });
                        continue;
                    }
                }

                items.Add(sysItem with { EntryUrl = $"{origin}/system-packages/{sysItem.Id}/{sysItem.Version}/index.html" });
            }
        }

        var installedCat = new AppNavigationCategoryDto("packages", locale == "en-US" ? "Installed Apps" : "已安装软件", "Package", 90);
        foreach (var package in packages)
        {
            if (handledIds.Contains(package.Id))
            {
                continue;
            }

            var isSystem = package.IsSystem || SystemPackageWhitelist.IsSystemPackage(package.Id);
            var alwaysAllowed = SystemPackageWhitelist.IsCoreRequired(package.Id);
            if (!package.Enabled && !alwaysAllowed)
            {
                continue;
            }

            MistyBerryPackageManifest? manifest;
            try
            {
                manifest = JsonSerializer.Deserialize(package.Json, MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest);
            }
            catch (JsonException)
            {
                continue;
            }

            if (manifest == null || manifest.Headless || manifest.Backend?.Headless == true ||
                string.IsNullOrWhiteSpace(manifest.WebEntry))
            {
                continue;
            }

            var text = manifest.Locales?.GetValueOrDefault(locale);
            var url = $"{origin}/packages/{package.Id}/{package.Version}/{manifest.WebEntry.TrimStart('/')}";
            // 桌面入口能力与应用后端可同时存在, 不将点分 SDK 能力提升为桌面权限
            var legacyShellCaps = isSystem
                ? manifest.Capabilities.Where(static c => c.Contains('/')).ToArray()
                : [];
            var sysPermissions = legacyShellCaps.Length > 0
                ? new[] { legacyShellCaps[0] }
                : [];
            var sysOptionalPermissions = legacyShellCaps.Length > 1
                ? legacyShellCaps.Skip(1).ToArray()
                : [];
            var dto = new DesktopCatalogItemDto(
                package.Id,
                text?.Name ?? manifest.Name,
                isSystem ? "system" : "package",
                "apps",
                manifest.Icon,
                manifest.DefaultSize,
                manifest.MinSize,
                alwaysAllowed,
                url,
                text?.Description ?? manifest.Description,
                NormalizeWidgets(manifest.Widgets, locale),
                manifest.FileHandlers?.Select(h => h with { Name = h.Locales?.GetValueOrDefault(locale)?.Name ?? h.Name }).ToArray() ?? [],
                true,
                Version: package.Version,
                ProtocolVersion: 1,
                Permissions: sysPermissions,
                OptionalPermissions: sysOptionalPermissions,
                Navigation: new AppNavigationDto(true, 100, [installedCat]),
                MbpkgBackend: isSystem ? (package.HasBackend ? true : null) : package.HasBackend,
                Intents: NormalizeIntents(manifest.Intents, locale),
                Commands: NormalizeCommands(manifest.Commands, locale),
                Services: NormalizeServices(manifest.Services, locale));
            items.Add(isSystem ? SystemPackageWhitelist.ApplySystemPresentation(dto, locale) : dto);
        }

        foreach (var dev in Supervisor.DevSessions.Values)
        {
            var manifest = dev.Manifest;
            var text = manifest.Locales?.GetValueOrDefault(locale);
            items.RemoveAll(item => item.Id == dev.AppId);
            items.Add(new(dev.AppId, text?.Name ?? manifest.Name, "package", "apps", manifest.Icon,
                manifest.DefaultSize, manifest.MinSize, false, PreviewUrl(dev), text?.Description ?? manifest.Description,
                NormalizeWidgets(manifest.Widgets, locale), manifest.FileHandlers?.ToArray() ?? [], true,
                Version: manifest.Version, Navigation: new(true, 100, [installedCat]), MbpkgBackend: manifest.Backend != null,
                Intents: NormalizeIntents(manifest.Intents, locale),
                Commands: NormalizeCommands(manifest.Commands, locale),
                Services: NormalizeServices(manifest.Services, locale)));
        }
        var grants = User.Profile.GrantedAppIds.ToHashSet(StringComparer.Ordinal);
        return items.Where(i => User.Profile.IsAdmin || i.AlwaysAllowed || grants.Contains(i.Id)).ToArray();
    }

    /// <summary>
    /// 规范化小组件清单并补齐缺失的最小与最大网格尺寸约束
    /// </summary>
    /// <param name="widgets">清单小组件列表</param>
    /// <param name="locale">目标语言</param>
    /// <returns>规范化小组件数组</returns>
    private static MistyBerryWidgetDefinition[] NormalizeWidgets(IReadOnlyList<MistyBerryWidgetDefinition>? widgets, string locale)
    {
        if (widgets is null || widgets.Count == 0)
        {
            return [];
        }

        return widgets.Select(w =>
        {
            var min = w.MinSize ?? new MistyBerryWidgetSize(
                Math.Clamp(w.DefaultSize.Columns, 1, 12),
                Math.Clamp(w.DefaultSize.Rows, 1, 12));
            var max = w.MaxSize ?? new MistyBerryWidgetSize(
                Math.Clamp(Math.Max(w.DefaultSize.Columns, 6), w.DefaultSize.Columns, 12),
                Math.Clamp(Math.Max(w.DefaultSize.Rows, 4), w.DefaultSize.Rows, 12));
            return w with
            {
                Name = w.Locales?.GetValueOrDefault(locale)?.Name ?? w.Name,
                MinSize = min,
                MaxSize = max
            };
        }).ToArray();
    }

    /// <summary>
    /// 规范化跨应用意图清单并应用目标语言文案
    /// </summary>
    /// <param name="intents">清单意图列表</param>
    /// <param name="locale">目标语言</param>
    /// <returns>规范化意图数组</returns>
    private static MistyBerryAppIntentDefinition[] NormalizeIntents(IReadOnlyList<MistyBerryAppIntentDefinition>? intents, string locale)
    {
        if (intents is null || intents.Count == 0)
        {
            return [];
        }

        return intents.Select(item =>
        {
            var localized = item.Locales?.GetValueOrDefault(locale);
            return item with
            {
                Name = localized?.Name ?? item.Name,
                Description = localized?.Description ?? item.Description
            };
        }).ToArray();
    }

    /// <summary>
    /// 规范化静态桌面命令清单并应用目标语言标题
    /// </summary>
    /// <param name="commands">清单命令列表</param>
    /// <param name="locale">目标语言</param>
    /// <returns>规范化命令数组</returns>
    private static MistyBerryAppCommandDefinition[] NormalizeCommands(IReadOnlyList<MistyBerryAppCommandDefinition>? commands, string locale)
    {
        if (commands is null || commands.Count == 0)
        {
            return [];
        }

        return commands.Select(item =>
        {
            var localized = item.Locales?.GetValueOrDefault(locale);
            return item with
            {
                Title = localized?.Name ?? item.Title
            };
        }).ToArray();
    }

    /// <summary>
    /// 规范化跨应用服务清单并应用目标语言文案
    /// </summary>
    /// <param name="services">清单服务列表</param>
    /// <param name="locale">目标语言</param>
    /// <returns>规范化服务数组或空值</returns>
    private static MistyBerryAppServiceDefinition[]? NormalizeServices(
        IReadOnlyList<MistyBerryAppServiceDefinition>? services,
        string locale)
    {
        if (services is null || services.Count == 0)
        {
            return null;
        }

        return services.Select(item =>
        {
            var localized = item.Locales?.GetValueOrDefault(locale);
            return item with
            {
                Name = localized?.Name ?? (string.IsNullOrWhiteSpace(item.Name) ? item.Id : item.Name),
                Description = localized?.Description ?? item.Description,
            };
        }).ToArray();
    }

    /// <summary>
    /// 获取当前用户可见软件向内核注册的跨应用服务发现列表
    /// </summary>
    /// <returns>只读服务列表响应</returns>
    private async Task<IResult> DesktopServices()
    {
        if (await Authenticate(null, false) is { } failure)
        {
            return failure;
        }

        var catalog = await Catalog();
        var list = new List<DesktopAppServiceDto>();
        foreach (var item in catalog)
        {
            if (item.Services is not { Length: > 0 })
            {
                continue;
            }

            foreach (var service in item.Services)
            {
                list.Add(new DesktopAppServiceDto(
                    item.Id,
                    service.Id,
                    service.Name,
                    service.Description,
                    KernelSdkSocketHost.ResolveServiceCapability(item.Id, service),
                    item.MbpkgBackend == true));
            }
        }

        return Results.Json(
            new DesktopAppServicesResponse(list.ToArray()),
            KernelJsonContext.Default.DesktopAppServicesResponse);
    }

    /// <summary>
    /// 获取当前桌面目录
    /// </summary>
    /// <returns>可见软件列表</returns>
    private async Task<IResult> Desktop()
    {
        if (await Authenticate(null, false) is { } failure)
        {
            return failure;
        }

        var items = await Catalog();
        return Results.Json(new DesktopCatalogResponse(items, items), DesktopCatalogJsonContext.Default.DesktopCatalogResponse);
    }

    /// <summary>
    /// 构建存储条目的附加认证数据
    /// </summary>
    /// <param name="appId">软件标识</param>
    /// <param name="key">条目键</param>
    /// <returns>认证字节</returns>
    private byte[] StorageAad(string appId, string key) => Encoding.UTF8.GetBytes($"{User.Profile.Id}:{appId}:{key}");

    /// <summary>
    /// 解密当前账号的存储快照
    /// </summary>
    /// <returns>明文条目列表</returns>
    private async Task<IResult> Storage()
    {
        if (await Authenticate(null, false) is { } failure)
        {
            return failure;
        }

        var entries = await db.QueryListAsync("""
            SELECT app_id,entry_key,envelope,revision,updated_at_ms FROM desktop_storage
            WHERE account_id=$id ORDER BY app_id,entry_key
            """, row =>
        {
            var app = row.GetString(0);
            var key = row.GetString(1);
            var bytes = AesGcmEnvelope.Decrypt(keys.Storage, row.GetBytes(2), StorageAad(app, key));
            return new DesktopStorageEntryDto(app, key, Encoding.UTF8.GetString(bytes), row.GetInt64(3), row.GetInt64(4));
        }, p => p.AddWithValue("$id", User.Profile.Id), Ct);
        return Results.Json(new DesktopStorageResponse(entries.ToArray()), KernelJsonContext.Default.DesktopStorageResponse);
    }

    /// <summary>
    /// 批量加密更新或删除个人数据
    /// </summary>
    /// <param name="input">变更集合</param>
    /// <returns>应用数量和时间</returns>
    private Task<IResult> Mutate(DesktopMutationRequest input) => Write(async tx =>
    {
        var mutations = input.Mutations ?? [];
        var clearApps = input.ClearAppIds ?? [];
        if (mutations.Any(m => m == null || string.IsNullOrWhiteSpace(m.AppId) ||
            m.AppId.Contains(':') || string.IsNullOrWhiteSpace(m.Key) ||
            (m.ValueJson != null && Encoding.UTF8.GetByteCount(m.ValueJson) > 256 * 1024)) ||
            clearApps.Any(a => string.IsNullOrWhiteSpace(a) || a.Contains(':')))
        {
            return Error();
        }

        var now = Now;
        var applied = 0;
        if (input.ClearAccount)
        {
            applied += await tx.ExecuteAsync("DELETE FROM desktop_storage WHERE account_id=$id",
                p => p.AddWithValue("$id", User.Profile.Id), Ct);
        }

        foreach (var appId in clearApps.Distinct(StringComparer.Ordinal))
        {
            applied += await tx.ExecuteAsync("DELETE FROM desktop_storage WHERE account_id=$id AND app_id=$app",
                p =>
                {
                    p.AddWithValue("$id", User.Profile.Id);
                    p.AddWithValue("$app", appId);
                }, Ct);
        }

        foreach (var m in mutations)
        {
            await Store(tx, m, now);
            applied += 1;
        }

        return Results.Json(new DesktopMutationResponse(applied, now),
            KernelJsonContext.Default.DesktopMutationResponse);
    });

    /// <summary>
    /// 执行单条存储操作
    /// </summary>
    /// <param name="tx">写事务</param>
    /// <param name="m">条目变更</param>
    /// <param name="now">批次时间戳</param>
    /// <returns>写入任务</returns>
    private Task<int> Store(SqliteWriteSession tx, DesktopMutationDto m, long now)
    {
        const string delete = "DELETE FROM desktop_storage WHERE account_id=$id AND app_id=$app AND entry_key=$key";
        const string upsert = """
            INSERT INTO desktop_storage(account_id,app_id,entry_key,envelope,revision,updated_at_ms)
            VALUES($id,$app,$key,$data,1,$now)
            ON CONFLICT(account_id,app_id,entry_key) DO UPDATE SET
                envelope=$data,revision=revision+1,updated_at_ms=$now
            """;
        return tx.ExecuteAsync(m.ValueJson == null ? delete : upsert, p =>
        {
            p.AddWithValue("$id", User.Profile.Id);
            p.AddWithValue("$app", m.AppId);
            p.AddWithValue("$key", m.Key);
            if (m.ValueJson != null)
            {
                p.AddWithValue("$data", AesGcmEnvelope.Encrypt(keys.Storage,
                    Encoding.UTF8.GetBytes(m.ValueJson), StorageAad(m.AppId, m.Key)));
                p.AddWithValue("$now", now);
            }
        }, Ct);
    }
}
