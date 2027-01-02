using System.Security.Cryptography;
using MistyBerry.AppSdk;
using MistyBerry.Crypto;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Configuration;
using MistyBerry.Kernel.Core;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 描述微内核启动时自动扫描并安装系统 .mbpkg 的执行统计结果
/// </summary>
/// <param name="InstalledCount">首次自动安装的系统包数量</param>
/// <param name="UpgradedCount">随系统出厂版本升级的系统包数量</param>
/// <param name="SkippedCount">已是最新基线而跳过的系统包数量</param>
/// <param name="RejectedFiles">因不在白名单或验签失败被拒绝的归档文件名集合</param>
public sealed record SystemPackageSeedResult(
    int InstalledCount,
    int UpgradedCount,
    int SkippedCount,
    IReadOnlyList<string> RejectedFiles);

/// <summary>
/// 在内核初始化阶段扫描系统软件包目录并自动安装受白名单保护且已通过签名的系统 .mbpkg
/// </summary>
public sealed class SystemPackageSeeder
{
    /// <summary>
    /// 微内核目录配置
    /// </summary>
    private readonly KernelOptions _options;

    /// <summary>
    /// 核心数据库实例
    /// </summary>
    private readonly SqliteDatabase _coreDb;

    /// <summary>
    /// 软件包安装器
    /// </summary>
    private readonly MbpkgPackageInstaller _installer;

    /// <summary>
    /// 记录系统软件包初始化和更新失败的原因
    /// </summary>
    private readonly ILogger<SystemPackageSeeder> _logger;

    /// <summary>
    /// 初始化系统软件包自动播种服务
    /// </summary>
    /// <param name="options">微内核配置</param>
    /// <param name="coreDb">核心数据库</param>
    /// <param name="installer">软件包安装器</param>
    /// <param name="logger">日志记录器</param>
    public SystemPackageSeeder(
        KernelOptions options,
        SqliteDatabase coreDb,
        MbpkgPackageInstaller installer,
        ILogger<SystemPackageSeeder> logger)
    {
        _options = options;
        _coreDb = coreDb;
        _installer = installer;
        _logger = logger;
    }

    /// <summary>
    /// 幂等补齐 installed_apps 表的系统包标识与出厂版本基线列
    /// </summary>
    /// <param name="coreDb">核心数据库实例</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步初始化任务</returns>
    public static async Task EnsureSchemaAsync(SqliteDatabase coreDb, CancellationToken ct = default)
    {
        var columns = await coreDb.QueryListAsync(
            "PRAGMA table_info(installed_apps)",
            r => r.GetString(1),
            cancellationToken: ct).ConfigureAwait(false);
        var set = columns.ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (!set.Contains("is_system"))
        {
            await coreDb.ExecuteWriteAsync(
                "ALTER TABLE installed_apps ADD COLUMN is_system INTEGER NOT NULL DEFAULT 0",
                cancellationToken: ct).ConfigureAwait(false);
        }

        if (!set.Contains("factory_version"))
        {
            await coreDb.ExecuteWriteAsync(
                "ALTER TABLE installed_apps ADD COLUMN factory_version TEXT NULL",
                cancellationToken: ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 在系统软件包目录中查找指定系统应用标识对应的最高版本合法 .mbpkg 归档
    /// </summary>
    /// <param name="systemPackagesDirectory">系统软件包目录路径</param>
    /// <param name="appId">目标系统应用标识</param>
    /// <param name="filePath">匹配到的 .mbpkg 文件绝对路径</param>
    /// <param name="manifest">解析后的软件包清单</param>
    /// <returns>找到合法匹配归档时返回真</returns>
    public static bool TryFindBundledSystemPackage(
        string? systemPackagesDirectory,
        string appId,
        out string? filePath,
        out MistyBerryPackageManifest? manifest)
    {
        filePath = null;
        manifest = null;
        if (string.IsNullOrWhiteSpace(systemPackagesDirectory) ||
            !SystemPackageWhitelist.IsSystemPackage(appId) ||
            !Directory.Exists(systemPackagesDirectory))
        {
            return false;
        }

        string? bestPath = null;
        MistyBerryPackageManifest? bestManifest = null;
        IEnumerable<string> paths = Directory.EnumerateFiles(systemPackagesDirectory, "*.mbpkg").Order(StringComparer.Ordinal);
        var manual = Path.Combine(systemPackagesDirectory, "manual");
        var baseline = Path.Combine(manual, "ai-runtime.mbpkg");
        if (appId == AppProcessSupervisor.RuntimeId && Directory.Exists(manual) &&
            new DirectoryInfo(manual).LinkTarget is null && File.Exists(baseline))
        {
            // 手动激活的工厂归档只用于身份检查和出厂回退, 不参与启动播种
            paths = paths.Append(baseline);
        }
        foreach (var path in paths)
        {
            var name = Path.GetFileName(path);
            if (!MbpkgPackageInstaller.ValidPackageName(name) || File.ResolveLinkTarget(path, false) is not null)
            {
                continue;
            }

            try
            {
                using var fs = File.OpenRead(path);
                var (_, _, parsed) = MbpkgPackageInstaller.ParseAndVerifyArchiveStructure(fs);
                if (!string.Equals(parsed.Id, appId, StringComparison.Ordinal))
                {
                    continue;
                }

                if (bestManifest is null ||
                    HostAptDependencyProbe.CompareDebianVersionPure(parsed.Version, bestManifest.Version) > 0)
                {
                    bestPath = path;
                    bestManifest = parsed;
                }
            }
            catch (Exception ex) when (ex is MbpkgInstallException or IOException or InvalidDataException or UnauthorizedAccessException)
            {
                // 跳过损坏的归档继续扫描其余候选文件
            }
        }

        filePath = bestPath;
        manifest = bestManifest;
        return bestPath is not null && bestManifest is not null;
    }

    /// <summary>
    /// 扫描系统软件包目录中的 *.mbpkg 归档并为白名单内的可信系统包执行首次安装或出厂版本升级
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>自动播种统计结果</returns>
    public async Task<SystemPackageSeedResult> SeedAsync(CancellationToken ct = default)
    {
        await EnsureSchemaAsync(_coreDb, ct).ConfigureAwait(false);
        var root = _options.SystemPackagesDirectory;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            return new SystemPackageSeedResult(0, 0, 0, []);
        }

        var publishers = (await _coreDb.QueryListAsync(
            "SELECT key_id, public_key_pem FROM trusted_publishers",
            r => (KeyId: r.GetString(0), Pem: r.GetString(1)),
            cancellationToken: ct).ConfigureAwait(false))
            .ToDictionary(static x => x.KeyId, static x => x.Pem, StringComparer.Ordinal);

        var candidates = new Dictionary<string, (string Path, MistyBerryPackageManifest Manifest)>(StringComparer.Ordinal);
        var rejected = new List<string>();

        foreach (var path in Directory.EnumerateFiles(root, "*.mbpkg").Order(StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            var fileName = Path.GetFileName(path);
            if (!MbpkgPackageInstaller.ValidPackageName(fileName) || File.ResolveLinkTarget(path, false) is not null)
            {
                rejected.Add(fileName);
                continue;
            }

            try
            {
                await using var fs = File.OpenRead(path);
                var (_, sig, manifest) = MbpkgPackageInstaller.ParseAndVerifyArchiveStructure(fs);
                if (!SystemPackageWhitelist.IsSystemPackage(manifest.Id))
                {
                    _logger.LogWarning("Rejected non-whitelisted system package archive {FileName} ({AppId})", fileName, manifest.Id);
                    rejected.Add(fileName);
                    continue;
                }

                if (!publishers.TryGetValue(sig.KeyId, out var pem) ||
                    !string.Equals(PackageSigner.ComputeKeyId(pem), sig.KeyId, StringComparison.Ordinal) ||
                    !PackageSigner.VerifyDetached(MbpkgPackageInstaller.BuildCanonicalDigestPayload(sig.Files), sig.Signature, pem))
                {
                    _logger.LogWarning("Rejected untrusted or invalid signature system package archive {FileName} ({AppId})", fileName, manifest.Id);
                    rejected.Add(fileName);
                    continue;
                }

                if (!candidates.TryGetValue(manifest.Id, out var existing) ||
                    HostAptDependencyProbe.CompareDebianVersionPure(manifest.Version, existing.Manifest.Version) > 0)
                {
                    candidates[manifest.Id] = (path, manifest);
                }
            }
            catch (Exception ex) when (ex is MbpkgInstallException or IOException or InvalidDataException or UnauthorizedAccessException or CryptographicException or FormatException)
            {
                _logger.LogWarning(ex, "Rejected malformed system package archive {FileName}", fileName);
                rejected.Add(fileName);
            }
        }

        var installedCount = 0;
        var upgradedCount = 0;
        var skippedCount = 0;

        foreach (var (_, (path, manifest)) in candidates.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            var existing = await _coreDb.QuerySingleOrDefaultAsync(
                "SELECT active_version, factory_version, is_system FROM installed_apps WHERE app_id = $id",
                r => new
                {
                    ActiveVersion = r.GetString(0),
                    FactoryVersion = r.GetNullableString(1),
                    IsSystem = r.GetBoolean(2),
                },
                p => p.AddWithValue("$id", manifest.Id),
                ct).ConfigureAwait(false);

            if (existing is null)
            {
                await using var fs = File.OpenRead(path);
                await _installer.InstallSystemSeedAsync(fs, ct).ConfigureAwait(false);
                installedCount++;
                continue;
            }

            // 禁止将旧版本系统中同名的普通软件直接提升为受信运行时
            if (manifest.Id == AppProcessSupervisor.RuntimeId && !existing.IsSystem)
            {
                rejected.Add(Path.GetFileName(path));
                _logger.LogWarning("Reserved AI runtime id already used by a non-system package");
                continue;
            }

            var factoryNewer = string.IsNullOrWhiteSpace(existing.FactoryVersion) ||
                               HostAptDependencyProbe.CompareDebianVersionPure(manifest.Version, existing.FactoryVersion) > 0;
            var activeNewer = HostAptDependencyProbe.CompareDebianVersionPure(manifest.Version, existing.ActiveVersion) > 0;

            if (activeNewer)
            {
                await using var fs = File.OpenRead(path);
                await _installer.InstallSystemSeedAsync(fs, ct).ConfigureAwait(false);
                upgradedCount++;
            }
            else if (factoryNewer || !existing.IsSystem)
            {
                await _coreDb.ExecuteWriteAsync(
                    "UPDATE installed_apps SET is_system = 1, factory_version = $ver WHERE app_id = $id",
                    p =>
                    {
                        p.AddWithValue("$ver", manifest.Version);
                        p.AddWithValue("$id", manifest.Id);
                    },
                    ct).ConfigureAwait(false);
                skippedCount++;
            }
            else
            {
                skippedCount++;
            }
        }

        return new SystemPackageSeedResult(installedCount, upgradedCount, skippedCount, rejected);
    }
}
