using System.Text.Json;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Packages;
using MistyBerry.Kernel.SystemTools;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel;

/// <summary>
/// MistyBerry Native AOT 微内核可执行程序启动入口
/// </summary>
public static class Program
{
    /// <summary>
    /// 初始化核心 SQLite 数据库并启动三源监听微内核服务或执行受控维护升级
    /// </summary>
    /// <param name="args">命令行参数</param>
    /// <returns>进程退出码</returns>
    public static async Task<int> Main(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--version")
            {
                Console.WriteLine(KernelApplication.KernelVersion);
                return 0;
            }

            if (args[i] == "--upgrade-installed-package")
            {
                if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]))
                {
                    Console.Error.WriteLine("Missing package path for --upgrade-installed-package");
                    return 2;
                }

                return await RunMaintenanceUpgradeAsync(args[i + 1], args).ConfigureAwait(false);
            }
        }

        await using var app = await KernelApplication.BuildInitializedAsync(args).ConfigureAwait(false);
        await app.RunAsync().ConfigureAwait(false);
        return 0;
    }

    /// <summary>
    /// 在不监听端口的情况下对已安装且权限未扩大的应用执行官方验签升级并刷新本地源缓存
    /// </summary>
    /// <param name="packagePath">待安装的已签名 .mbpkg 路径</param>
    /// <param name="args">原始启动参数</param>
    /// <returns>退出码 (0 成功, 2 参数或未安装, 3 存在新增能力需人工审批)</returns>
    private static async Task<int> RunMaintenanceUpgradeAsync(string packagePath, string[] args)
    {
        var fullPath = Path.GetFullPath(packagePath);
        if (!MbpkgPackageInstaller.ValidPackageName(Path.GetFileName(fullPath)) ||
            !File.Exists(fullPath) || File.ResolveLinkTarget(fullPath, false) is not null)
        {
            Console.Error.WriteLine($"Package archive not found or symlink rejected: {fullPath}");
            return 2;
        }

        await using (var app = await KernelApplication.BuildInitializedAsync(args, bindKestrelPorts: false).ConfigureAwait(false))
        {
            var db = app.Services.GetRequiredService<SqliteDatabase>();
            var installer = app.Services.GetRequiredService<MbpkgPackageInstaller>();
            var audit = app.Services.GetRequiredService<RollingAuditStore>();
            var (exitCode, message) = await ExecuteMaintenanceUpgradeAsync(db, installer, audit, fullPath, CancellationToken.None).ConfigureAwait(false);
            if (exitCode == 0)
            {
                Console.WriteLine(message);
            }
            else
            {
                Console.Error.WriteLine(message);
            }

            return exitCode;
        }
    }

    /// <summary>
    /// 核验已安装应用与既有能力授权集合, 仅在无新增能力时执行正式安装与内置源缓存刷新
    /// </summary>
    /// <param name="db">核心数据库</param>
    /// <param name="installer">软件包安装器</param>
    /// <param name="audit">防篡改审计存储</param>
    /// <param name="fullPath">已校验非符号链接的 .mbpkg 绝对路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>退出码与结果消息</returns>
    internal static async Task<(int ExitCode, string Message)> ExecuteMaintenanceUpgradeAsync(
        SqliteDatabase db,
        MbpkgPackageInstaller installer,
        RollingAuditStore audit,
        string fullPath,
        CancellationToken ct = default)
    {
        string appId;
        string targetVersion;
        string[] declaredCaps;
        await using (var inspectStream = File.OpenRead(fullPath))
        {
            var (_, _, manifest) = MbpkgPackageInstaller.ParseAndVerifyArchiveStructure(inspectStream);
            appId = manifest.Id;
            targetVersion = manifest.Version;
            declaredCaps = manifest.Capabilities.ToArray();
        }

        var currentVersion = await db.QuerySingleOrDefaultAsync(
            "SELECT active_version FROM installed_apps WHERE app_id = $id",
            r => r.GetString(0),
            p => p.AddWithValue("$id", appId),
            ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(currentVersion))
        {
            return (2, $"App '{appId}' is not currently installed; refusing maintenance upgrade.");
        }

        var existingGrants = (await db.QueryListAsync(
            "SELECT capability FROM app_capability_grants WHERE app_id = $id ORDER BY capability",
            r => r.GetString(0),
            p => p.AddWithValue("$id", appId),
            ct).ConfigureAwait(false)).ToArray();
        var grantSet = existingGrants.ToHashSet(StringComparer.Ordinal);
        var addedCaps = declaredCaps.Where(cap => !grantSet.Contains(cap)).Order(StringComparer.Ordinal).ToArray();
        if (addedCaps.Length > 0)
        {
            return (3, $"Package '{appId}@{targetVersion}' requests new capabilities ({string.Join(", ", addedCaps)}); manual approval in App Store is required.");
        }

        var admin = await db.QuerySingleOrDefaultAsync(
            "SELECT id, username FROM accounts WHERE is_admin = 1 AND status = 'active' ORDER BY id ASC LIMIT 1",
            r => (Id: r.GetInt64(0), Username: r.GetString(1)),
            cancellationToken: ct).ConfigureAwait(false);
        var actorId = admin.Id > 0 ? admin.Id : 0L;
        var actorUsername = !string.IsNullOrWhiteSpace(admin.Username) ? admin.Username : "host-maintenance";

        await using (var installStream = File.OpenRead(fullPath))
        {
            await installer.InstallAsync(
                installStream,
                existingGrants,
                autoInstallAptDependencies: false,
                actorId,
                actorUsername,
                ct,
                allowDowngrade: false).ConfigureAwait(false);
        }

        var (scanned, _) = await installer.ScanCatalogPackagesAsync(null, null, ct, force: true).ConfigureAwait(false);
        var indexJson = JsonSerializer.Serialize(scanned, KernelJsonContext.Default.MistyBerryRepositoryIndexDto);
        var now = scanned.UpdatedAtMs;
        await db.ExecuteWriteAsync(
            """
            UPDATE package_sources
            SET cached_index_json = $json,
                last_synced_at_ms = $now,
                last_error = NULL,
                updated_at_ms = max(updated_at_ms + 1, $now)
            WHERE id = 'local-default' AND is_builtin = 1
            """,
            p =>
            {
                p.AddWithValue("$json", indexJson);
                p.AddWithValue("$now", now);
            },
            ct).ConfigureAwait(false);

        await audit.RecordAsync(
            "apps",
            "apps.cli.upgrade",
            actorUsername,
            actorId > 0 ? actorId : null,
            $"{appId}@{targetVersion}",
            "success",
            $"from={currentVersion};grants={existingGrants.Length};repoPackages={scanned.Packages.Length}",
            "local",
            timestampUtc: null,
            ct: ct).ConfigureAwait(false);

        return (0, $"Upgraded {appId}: {currentVersion} -> {targetVersion} (grants preserved: {existingGrants.Length}, repo packages synced: {scanned.Packages.Length})");
    }
}
