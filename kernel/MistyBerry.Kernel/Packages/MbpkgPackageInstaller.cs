using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MistyBerry.AppSdk;
using MistyBerry.Crypto;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Configuration;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Core;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 表示软件包安装或验签过程中检测到的带机器码异常
/// </summary>
public sealed class MbpkgInstallException : Exception
{
    /// <summary>
    /// 初始化软件包安装异常
    /// </summary>
    /// <param name="statusCode">HTTP 语义状态码</param>
    /// <param name="errorCode">稳定机器错误码</param>
    /// <param name="message">诊断说明</param>
    public MbpkgInstallException(int statusCode, string errorCode, string message)
        : base(message)
    {
        StatusCode = statusCode;
        ErrorCode = errorCode;
    }

    /// <summary>
    /// 获取映射的 HTTP 状态码
    /// </summary>
    public int StatusCode { get; }

    /// <summary>
    /// 获取稳定机器错误码
    /// </summary>
    public string ErrorCode { get; }
}

/// <summary>
/// 负责 .mbpkg 全栈软件包的 ECDSA P-256 验签, 宿主机 APT 依赖及版本核验/自动安装, 前后端物理分流解包与卸载清理
/// </summary>
public sealed partial class MbpkgPackageInstaller
{
    /// <summary>
    /// 保护同一内核中的安装, 回退和应用授权修改
    /// </summary>
    internal SemaphoreSlim ChangeGate { get; } = new(1, 1);

    /// <summary>
    /// 单个归档允许的最大成员数
    /// </summary>
    private const int MaxEntryCount = 5000;

    /// <summary>
    /// 单文件最大解压字节上限 (96 MiB)
    /// </summary>
    private const long MaxSingleFileBytes = 96L * 1024 * 1024;

    /// <summary>
    /// 整个归档最大解压总字节上限 (256 MiB)
    /// </summary>
    private const long MaxTotalBytes = 256L * 1024 * 1024;

    /// <summary>
    /// 应用 ID 正则模式
    /// </summary>
    private static readonly Regex AppIdRegex = CreateAppIdRegex();

    /// <summary>
    /// 微内核目录配置
    /// </summary>
    private readonly KernelOptions _options;

    /// <summary>
    /// 核心数据库实例
    /// </summary>
    private readonly SqliteDatabase _coreDb;

    /// <summary>
    /// 运维数据库实例 (记录 APT 依赖自动安装历史)
    /// </summary>
    private readonly SqliteDatabase _opsDb;

    /// <summary>
    /// 进程按需唤醒监管器
    /// </summary>
    private readonly AppProcessSupervisor _supervisor;

    /// <summary>
    /// 宿主机特权守护桥接客户端
    /// </summary>
    private readonly IMistyBerryHostBridge _hostBridge;

    /// <summary>
    /// 初始化 .mbpkg 软件包安装器
    /// </summary>
    /// <param name="options">微内核配置</param>
    /// <param name="coreDb">核心数据库</param>
    /// <param name="opsDb">运维数据库</param>
    /// <param name="supervisor">软件后端进程监管器</param>
    /// <param name="hostBridge">宿主机特权守护桥接客户端</param>
    public MbpkgPackageInstaller(
        KernelOptions options,
        SqliteDatabase coreDb,
        [FromKeyedServices("Ops")] SqliteDatabase opsDb,
        AppProcessSupervisor supervisor,
        IMistyBerryHostBridge hostBridge)
    {
        _options = options;
        _coreDb = coreDb;
        _opsDb = opsDb;
        _supervisor = supervisor;
        _hostBridge = hostBridge;
    }

    /// <summary>
    /// 检查清单声明的宿主机 APT 软件包及最低版本依赖状态
    /// </summary>
    /// <param name="dependencies">清单 APT 依赖列表</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>逐项依赖满足状态数组</returns>
    public async Task<HostAptDependencyStatus[]> CheckAptDependenciesAsync(
        IReadOnlyList<MistyBerryAptDependency>? dependencies,
        CancellationToken ct = default)
    {
        if (dependencies is null || dependencies.Count == 0)
        {
            return [];
        }

        var specs = dependencies
            .Select(d => new HostAptDependencySpec(d.Package, d.MinVersion))
            .ToArray();

        foreach (var spec in specs)
        {
            if (!HostAptDependencyProbe.IsValidSpec(spec.Package, spec.MinVersion))
            {
                throw new MbpkgInstallException(400, "mbpkg_invalid_package", $"Invalid APT dependency spec: {spec.Package}");
            }
        }

        if (_hostBridge.IsSocketPresent)
        {
            try
            {
                var payload = JsonSerializer.Serialize(specs, HostBridgeJsonContext.Default.HostAptDependencySpecArray);
                return await _hostBridge.InvokeAsync(
                    "host.apt.check-deps",
                    payload,
                    HostBridgeJsonContext.Default.HostAptDependencyStatusArray,
                    ct);
            }
            catch (HostBridgeException)
            {
            }
        }

        return HostAptDependencyProbe.CheckDependencies(specs);
    }

    /// <summary>
    /// 对上传的 .mbpkg 归档流执行不落盘预检, 返回签名可信度, 能力清单及宿主机 APT 依赖版本核验结果
    /// </summary>
    /// <param name="mbpkgStream">可读的 .mbpkg 流</param>
    /// <param name="locale">请求语言标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>预检结果响应</returns>
    public async Task<MbpkgPreflightResponse> PreflightAsync(
        Stream mbpkgStream,
        string locale,
        CancellationToken ct = default)
    {
        var (_, sigDoc, manifest) = ParseAndVerifyArchiveStructure(mbpkgStream);

        var trustedPem = await _coreDb.QuerySingleOrDefaultAsync(
            "SELECT public_key_pem FROM trusted_publishers WHERE key_id = $id",
            r => r.GetString(0),
            p => p.AddWithValue("$id", sigDoc.KeyId),
            ct);

        var signatureTrusted = !string.IsNullOrWhiteSpace(trustedPem) &&
                               string.Equals(PackageSigner.ComputeKeyId(trustedPem), sigDoc.KeyId, StringComparison.Ordinal) &&
                               PackageSigner.VerifyDetached(BuildCanonicalDigestPayload(sigDoc.Files), sigDoc.Signature, trustedPem);

        var isSystem = SystemPackageWhitelist.IsSystemPackage(manifest.Id);
        var dbRow = await _coreDb.QuerySingleOrDefaultAsync(
            "SELECT active_version, factory_version FROM installed_apps WHERE app_id = $id",
            r => (ActiveVersion: r.GetString(0), FactoryVersion: r.GetNullableString(1)),
            p => p.AddWithValue("$id", manifest.Id),
            ct);
        var factoryVersion = isSystem ? ResolveFactoryVersion(manifest.Id, dbRow.FactoryVersion) : null;
        if (isSystem &&
            factoryVersion is not null &&
            HostAptDependencyProbe.CompareDebianVersionPure(manifest.Version, factoryVersion) < 0)
        {
            throw new MbpkgInstallException(
                409,
                "system_package_downgrade_forbidden",
                $"Base package '{manifest.Id}' version '{manifest.Version}' is older than factory version '{factoryVersion}'");
        }

        var aptStatuses = await CheckAptDependenciesAsync(manifest.AptDependencies, ct);
        var localized = manifest.Locales?.GetValueOrDefault(locale);

        return new MbpkgPreflightResponse(
            manifest.Id,
            localized?.Name ?? manifest.Name,
            localized?.Description ?? manifest.Description,
            manifest.Version,
            sigDoc.KeyId,
            signatureTrusted,
            manifest.Capabilities.ToArray(),
            aptStatuses,
            AllAptSatisfied: aptStatuses.All(s => s.Satisfied),
            IsSystemPackage: isSystem,
            InstalledVersion: dbRow.ActiveVersion ?? factoryVersion);
    }

    /// <summary>
    /// 验证软件包文件名是否为独立路径段
    /// </summary>
    /// <param name="name">仓库文件名</param>
    /// <returns>文件名是否安全</returns>
    internal static bool ValidPackageName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.EndsWith(".mbpkg", StringComparison.OrdinalIgnoreCase) &&
        name.IndexOfAny(['/', '\\', ':', '\0']) < 0 && !name.Contains("..", StringComparison.Ordinal);

    /// <summary>
    /// 进程内复用内置目录的已验签快照, 不接受外部 JSON 声明的信任状态
    /// </summary>
    /// <param name="Files">归档路径, 长度和修改时间</param>
    /// <param name="Publishers">扫描时信任的密钥标识及公钥内容</param>
    /// <param name="Index">从实际归档生成的索引</param>
    /// <param name="Trusted">已经验签的文件名</param>
    private sealed record CatalogSnapshot((string Path, long Size, long Modified)[] Files, KeyValuePair<string, string>[] Publishers,
        MistyBerryRepositoryIndexDto Index, HashSet<string> Trusted);

    /// <summary>
    /// 当前内置仓库快照, 完整生成后整体替换
    /// </summary>
    private CatalogSnapshot? _catalogSnapshot;

    /// <summary>
    /// 仅串行化内置仓库的快照构建, 等待者入锁后重新检查目录与信任集合
    /// </summary>
    private readonly SemaphoreSlim _catalogGate = new(1, 1);

    /// <summary>
    /// 校验索引的软件标识与清单使用相同的字符集和长度
    /// </summary>
    /// <param name="id">索引声明的应用标识</param>
    /// <returns>是否为合法的应用标识</returns>
    internal static bool ValidCatalogId(string? id) => id != null && !id.Contains('\n') && AppIdRegex.IsMatch(id);

    /// <summary>
    /// 扫描本地软件包并原子更新内置仓库索引, 安装时始终独立验证实际文件
    /// </summary>
    /// <param name="directory">自定义仓库目录或空值</param>
    /// <param name="publishers">受信任的发布者密钥</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="force">显式刷新时跳过进程内缓存</param>
    /// <returns>仓库索引和已验签的文件名</returns>
    internal async Task<(MistyBerryRepositoryIndexDto Index, HashSet<string> Trusted)> ScanCatalogPackagesAsync(
        string? directory, IReadOnlyDictionary<string, string>? publishers, CancellationToken ct, bool force = false)
    {
        if (directory != null)
        {
            return await BuildCatalogAsync(directory, publishers, ct, force);
        }

        await _catalogGate.WaitAsync(ct);
        try
        {
            return await BuildCatalogAsync(null, publishers, ct, force);
        }
        finally
        {
            _catalogGate.Release();
        }
    }

    /// <summary>
    /// 有界并发核验独立归档, 按原始文件名顺序发布完整快照
    /// </summary>
    /// <param name="directory">外部路径或已持有扫描锁的内置目录</param>
    /// <param name="publishers">受信任的发布者及其公钥</param>
    /// <param name="ct">取消时不发布部分结果</param>
    /// <param name="force">是否强制重新核验所有文件</param>
    /// <returns>已核验的索引和可信文件集合</returns>
    private async Task<(MistyBerryRepositoryIndexDto Index, HashSet<string> Trusted)> BuildCatalogAsync(
        string? directory, IReadOnlyDictionary<string, string>? publishers, CancellationToken ct, bool force)
    {
        var root = directory ?? _options.PackagesCatalogDirectory;
        if (directory == null)
        {
            Directory.CreateDirectory(root);
            publishers ??= (await _coreDb.QueryListAsync("SELECT key_id,public_key_pem FROM trusted_publishers",
                r => (Id: r.GetString(0), Pem: r.GetString(1)), cancellationToken: ct)).ToDictionary(p => p.Id, p => p.Pem);
        }

        var files = new DirectoryInfo(root).EnumerateFiles("*.mbpkg")
            .Where(f => f.LinkTarget == null && ValidPackageName(f.Name))
            .OrderBy(f => f.Name, StringComparer.Ordinal)
            .Select(f => (Path: f.FullName, Size: f.Length, Modified: f.LastWriteTimeUtc.Ticks)).ToArray();
        var keys = publishers?.OrderBy(pair => pair.Key, StringComparer.Ordinal).ToArray() ?? [];
        if (directory == null && !force && _catalogSnapshot is { } saved && files.SequenceEqual(saved.Files)
            && keys.SequenceEqual(saved.Publishers) && File.Exists(Path.Combine(root, "index.json")))
        {
            return (saved.Index, saved.Trusted);
        }

        var items = new MistyBerryRepositoryPackageItemDto?[files.Length];
        var verified = new bool[files.Length];
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Min(3, Environment.ProcessorCount), CancellationToken = ct };
        await Parallel.ForEachAsync(Enumerable.Range(0, files.Length), options, async (i, token) =>
        {
            var path = files[i].Path;
            var name = Path.GetFileName(path);
            try
            {
                if (!ValidPackageName(name) || File.ResolveLinkTarget(path, false) != null)
                {
                    return;
                }

                await using var file = File.OpenRead(path);
                if (file.Length > MaxTotalBytes)
                {
                    return;
                }

                var (_, sig, manifest, _) = VerifyArchive(file, false, token);
                file.Position = 0;
                var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, token));
                if (publishers != null && publishers.TryGetValue(sig.KeyId, out var pem) &&
                    PackageSigner.VerifyDetached(BuildCanonicalDigestPayload(sig.Files), sig.Signature, pem))
                {
                    verified[i] = true;
                }

                var iconUrl = directory == null && ValidCatalogId(manifest.Id) &&
                    File.Exists(Path.Combine(_options.WebRootDirectory, "store-icons", manifest.Id + ".svg"))
                    ? "/store-icons/" + manifest.Id + ".svg" : null;
                items[i] = new(manifest.Id, manifest.Name, manifest.Description, manifest.Version, manifest.Icon,
                    manifest.Backend != null, name, Uri.EscapeDataString(name), file.Length, hash, sig.KeyId,
                    manifest.Capabilities.ToArray(), manifest.AptDependencies?.ToArray() ?? [],
                    manifest.Widgets?.ToArray() ?? [], manifest.FileHandlers?.ToArray() ?? [], manifest.Locales, "apps", iconUrl);
            }
            catch (Exception ex) when (ex is MbpkgInstallException or IOException or InvalidDataException or
                UnauthorizedAccessException or FormatException or CryptographicException)
            {
                // 单个损坏的归档不应阻断其他软件包的同步
            }
        });
        ct.ThrowIfCancellationRequested();
        var packages = items.OfType<MistyBerryRepositoryPackageItemDto>().ToArray();
        var trusted = items.Where((item, i) => item != null && verified[i])
            .Select(item => item!.FileName).ToHashSet(StringComparer.Ordinal);
        var index = new MistyBerryRepositoryIndexDto(1, "MistyBerry", "", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), packages);
        if (directory == null)
        {
            var temp = Path.Combine(root, Path.GetRandomFileName());
            try
            {
                await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    await JsonSerializer.SerializeAsync(output, index, KernelJsonContext.Default.MistyBerryRepositoryIndexDto, ct);
                }

                ct.ThrowIfCancellationRequested();
                File.Move(temp, Path.Combine(root, "index.json"), true);
                _catalogSnapshot = new CatalogSnapshot(files, keys, index, trusted);
            }
            finally
            {
                File.Delete(temp);
            }
        }

        return (index, trusted);
    }

    /// <summary>
    /// 批量去重检查一组 APT 依赖规格并返回查找字典
    /// </summary>
    /// <param name="specs">去重后的依赖规格数组</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>以 Package|MinVersion 为键的状态字典</returns>
    public async Task<Dictionary<string, HostAptDependencyStatus>> BatchCheckSpecsLookupAsync(
        HostAptDependencySpec[] specs,
        CancellationToken ct = default)
    {
        var map = new Dictionary<string, HostAptDependencyStatus>(StringComparer.Ordinal);
        if (specs.Length == 0)
        {
            return map;
        }

        HostAptDependencyStatus[] statuses;
        if (_hostBridge.IsSocketPresent)
        {
            try
            {
                var payload = JsonSerializer.Serialize(specs, HostBridgeJsonContext.Default.HostAptDependencySpecArray);
                statuses = await _hostBridge.InvokeAsync(
                    "host.apt.check-deps",
                    payload,
                    HostBridgeJsonContext.Default.HostAptDependencyStatusArray,
                    ct);
            }
            catch (HostBridgeException)
            {
                statuses = HostAptDependencyProbe.CheckDependencies(specs);
            }
        }
        else
        {
            statuses = HostAptDependencyProbe.CheckDependencies(specs);
        }

        foreach (var item in statuses)
        {
            map[$"{item.Package}|{item.MinVersion ?? string.Empty}"] = item;
        }

        return map;
    }

    /// <summary>
    /// 从批量探测字典映射单个应用清单对应的 APT 状态数组
    /// </summary>
    /// <param name="deps">清单依赖集合</param>
    /// <param name="lookup">探测字典</param>
    /// <returns>应用对应的依赖状态数组</returns>
    public static HostAptDependencyStatus[] ResolveMappedAptStatuses(
        IReadOnlyList<MistyBerryAptDependency>? deps,
        IReadOnlyDictionary<string, HostAptDependencyStatus> lookup)
    {
        if (deps is null || deps.Count == 0)
        {
            return [];
        }

        var list = new List<HostAptDependencyStatus>(deps.Count);
        foreach (var dep in deps)
        {
            var pkg = dep.Package.Trim();
            var min = string.IsNullOrWhiteSpace(dep.MinVersion) ? null : dep.MinVersion.Trim();
            var key = $"{pkg}|{min ?? string.Empty}";
            if (lookup.TryGetValue(key, out var found))
            {
                list.Add(found);
            }
            else
            {
                list.Add(new HostAptDependencyStatus(pkg, min, Installed: false, InstalledVersion: null, Satisfied: false));
            }
        }

        return list.ToArray();
    }

    /// <summary>
    /// 按主版本及先行标识逐段比较版本, 未知格式保守要求确认
    /// </summary>
    /// <param name="candidate">选中的候选版本</param>
    /// <param name="active">当前版本</param>
    /// <returns>是否需要明确确认回退</returns>
    internal static bool IsOlderPackage(string candidate, string active)
    {
        var left = candidate.Trim().TrimStart('v', 'V').Split('+')[0].Split('-', 2);
        var right = active.Trim().TrimStart('v', 'V').Split('+')[0].Split('-', 2);
        if (!Version.TryParse(left[0], out var a) || !Version.TryParse(right[0], out var b))
        {
            return candidate != active;
        }

        if (a != b || left.Length != right.Length)
        {
            return a < b || a == b && left.Length > right.Length;
        }

        if (left.Length == 1)
        {
            return false;
        }

        var x = left[1].Split('.');
        var y = right[1].Split('.');
        for (var i = 0; i < Math.Min(x.Length, y.Length); i++)
        {
            if (x[i] != y[i])
            {
                var numericX = x[i].All(char.IsAsciiDigit);
                var numericY = y[i].All(char.IsAsciiDigit);
                if (numericX != numericY)
                {
                    return numericX;
                }

                return numericX && x[i].Length != y[i].Length
                    ? x[i].Length < y[i].Length : string.CompareOrdinal(x[i], y[i]) < 0;
            }
        }

        return x.Length < y.Length;
    }

    /// <summary>
    /// 验签并核验或自动通过 APT 安装系统依赖包后, 将前端与后端物理分流落盘并更新数据库元数据与能力授权
    /// </summary>
    /// <param name="mbpkgStream">可读的 .mbpkg 归档流</param>
    /// <param name="grantedCapabilities">管理员批准授予的能力集合</param>
    /// <param name="autoInstallAptDependencies">存在未满足 APT 依赖时是否自动触发 APT 安装升级</param>
    /// <param name="actorAccountId">执行安装的管理员账号雪花 ID</param>
    /// <param name="actorUsername">执行安装的管理员用户名</param>
    /// <param name="expected">软件源选定的元数据</param>
    /// <param name="allowDowngrade">管理员已针对选定版本确认降级</param>
    /// <param name="expectedUpdatedAtMs">批准时安装记录的版本</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>安装成功的软件清单, 发布者指纹与可选 APT 终端日志</returns>
    public Task<(MistyBerryPackageManifest Manifest, string PublisherKeyId, string? AptInstallLog)> InstallAsync(
        Stream mbpkgStream,
        string[] grantedCapabilities,
        bool autoInstallAptDependencies,
        long actorAccountId,
        string actorUsername,
        CancellationToken ct = default,
        MistyBerryRepositoryPackageItemDto? expected = null,
        bool allowDowngrade = false,
        long? expectedUpdatedAtMs = null) =>
        InstallCoreAsync(mbpkgStream, grantedCapabilities, autoInstallAptDependencies, actorAccountId, actorUsername,
            null, ct, expected, allowDowngrade, expectedUpdatedAtMs);

    /// <summary>
    /// 验签并核验或自动通过 APT 安装系统依赖包后, 将前端与后端物理分流落盘并更新数据库元数据与能力授权
    /// </summary>
    /// <param name="mbpkgStream">可读的 .mbpkg 归档流</param>
    /// <param name="grantedCapabilities">管理员批准授予的能力集合</param>
    /// <param name="autoInstallAptDependencies">存在未满足 APT 依赖时是否自动触发 APT 安装升级</param>
    /// <param name="actorAccountId">执行安装的管理员账号雪花 ID</param>
    /// <param name="actorUsername">执行安装的管理员用户名</param>
    /// <param name="expected">软件源选定的元数据</param>
    /// <param name="allowDowngrade">管理员已针对选定版本确认降级</param>
    /// <param name="expectedUpdatedAtMs">批准时安装记录的版本</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="change">已认领并持有应用停机锁的审批变更</param>
    /// <returns>安装成功的软件清单, 发布者指纹与可选 APT 终端日志</returns>
    private async Task<(MistyBerryPackageManifest Manifest, string PublisherKeyId, string? AptInstallLog)> InstallCoreAsync(
        Stream mbpkgStream,
        string[] grantedCapabilities,
        bool autoInstallAptDependencies,
        long actorAccountId,
        string actorUsername,
        ApprovedChange? change,
        CancellationToken ct,
        MistyBerryRepositoryPackageItemDto? expected = null,
        bool allowDowngrade = false,
        long? expectedUpdatedAtMs = null)
    {
        var (entries, sigDoc, manifest, isHeadless) = ParseAndVerifyArchiveStructureWithMetadata(mbpkgStream);
        if (expected != null && (manifest.Id != expected.AppId || manifest.Version != expected.Version ||
            sigDoc.KeyId != expected.PublisherKeyId ||
            !manifest.Capabilities.ToHashSet(StringComparer.Ordinal).SetEquals(expected.Capabilities) ||
            !(manifest.AptDependencies ?? []).ToHashSet().SetEquals(expected.AptDependencies)))
        {
            throw new MbpkgInstallException(400, "mbpkg_invalid_package", "Repository metadata mismatch");
        }

        var trustedPem = await _coreDb.QuerySingleOrDefaultAsync(
            "SELECT public_key_pem FROM trusted_publishers WHERE key_id = $id",
            r => r.GetString(0),
            p => p.AddWithValue("$id", sigDoc.KeyId),
            ct);
        if (string.IsNullOrWhiteSpace(trustedPem))
        {
            throw new MbpkgInstallException(403, "mbpkg_untrusted_publisher", $"Untrusted publisher keyId: {sigDoc.KeyId}");
        }

        if (!string.Equals(PackageSigner.ComputeKeyId(trustedPem), sigDoc.KeyId, StringComparison.Ordinal) ||
            !PackageSigner.VerifyDetached(BuildCanonicalDigestPayload(sigDoc.Files), sigDoc.Signature, trustedPem))
        {
            throw new MbpkgInstallException(400, "mbpkg_invalid_package", "Cryptographic signature verification failed");
        }

        var isSystem = SystemPackageWhitelist.IsSystemPackage(manifest.Id);
        var existing = await _coreDb.QuerySingleOrDefaultAsync(
            "SELECT factory_version,active_version,publisher_key_id,updated_at_ms,is_system FROM installed_apps WHERE app_id = $id",
            r => (Factory: r.GetNullableString(0), Active: r.GetString(1), Publisher: r.GetString(2), Revision: r.GetInt64(3), System: r.GetBoolean(4)),
            p => p.AddWithValue("$id", manifest.Id),
            ct);
        // 私有运行时的首次身份来自工厂包, 不能通过普通应用抢注
        if (manifest.Id == AppProcessSupervisor.RuntimeId && !existing.System &&
            (existing.Active is not null || !MatchesRuntimeBaseline(sigDoc.KeyId, trustedPem)))
        {
            throw new MbpkgInstallException(403, "ai_runtime_seed_required", "Install the trusted system seed first");
        }
        if (expectedUpdatedAtMs.HasValue && expectedUpdatedAtMs != existing.Revision)
        {
            throw new MbpkgInstallException(409, "state_changed", "Review current version and permissions");
        }

        if (existing.Active != null)
        {
            if (existing.Publisher != sigDoc.KeyId)
            {
                throw new MbpkgInstallException(409, "mbpkg_untrusted_publisher", "Publisher change requires explicit removal");
            }

            if (!allowDowngrade && IsOlderPackage(manifest.Version, existing.Active))
            {
                throw new MbpkgInstallException(409, "mbpkg_downgrade_confirmation_required", "Confirm rollback first");
            }
        }

        var factoryVersion = isSystem ? ResolveFactoryVersion(manifest.Id, existing.Factory) : null;
        if (isSystem &&
            factoryVersion is not null &&
            HostAptDependencyProbe.CompareDebianVersionPure(manifest.Version, factoryVersion) < 0)
        {
            throw new MbpkgInstallException(
                409,
                "system_package_downgrade_forbidden",
                $"Base package '{manifest.Id}' version '{manifest.Version}' is older than factory version '{factoryVersion}'");
        }

        string? aptInstallLog = null;
        if (manifest.AptDependencies is { Count: > 0 })
        {
            var aptStatuses = await CheckAptDependenciesAsync(manifest.AptDependencies, ct);
            if (aptStatuses.Any(s => !s.Satisfied))
            {
                if (!autoInstallAptDependencies)
                {
                    throw new MbpkgInstallException(
                        StatusCodes.Status424FailedDependency,
                        "mbpkg_apt_dependency_unsatisfied",
                        "Required APT dependencies or minimum versions are unsatisfied");
                }

                if (!_hostBridge.IsSocketPresent)
                {
                    throw new MbpkgInstallException(
                        StatusCodes.Status503ServiceUnavailable,
                        "host_bridge_unavailable",
                        "HostAgent privilege daemon is required to auto-install APT dependencies");
                }

                var specs = manifest.AptDependencies
                    .Select(d => new HostAptDependencySpec(d.Package.Trim(), string.IsNullOrWhiteSpace(d.MinVersion) ? null : d.MinVersion.Trim()))
                    .ToArray();
                var payloadJson = JsonSerializer.Serialize(specs, HostBridgeJsonContext.Default.HostAptDependencySpecArray);

                HostAptSatisfyPayload satisfy;
                try
                {
                    satisfy = await _hostBridge.InvokeAsync(
                        "host.apt.satisfy-deps",
                        payloadJson,
                        HostBridgeJsonContext.Default.HostAptSatisfyPayload,
                        ct);
                }
                catch (HostBridgeException ex)
                {
                    throw new MbpkgInstallException(
                        StatusCodes.Status424FailedDependency,
                        "mbpkg_apt_dependency_unsatisfied",
                        ex.Message);
                }

                var logId = SnowflakeId.NewId().ToString(CultureInfo.InvariantCulture);
                var logNow = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                await _opsDb.ExecuteWriteAsync(
                    """
                    INSERT INTO apt_operation_logs(
                        id, action, package_name, actor_username, exit_code, status, output_text, duration_ms, created_at_ms)
                    VALUES($id, $action, $pkg, $actor, $exit, $status, $out, $dur, $now)
                    """,
                    p =>
                    {
                        p.AddWithValue("$id", logId);
                        p.AddWithValue("$action", $"mbpkg-deps:{manifest.Id}");
                        p.AddWithValue("$pkg", string.Join(',', satisfy.InstalledOrUpgradedPackages));
                        p.AddWithValue("$actor", actorUsername);
                        p.AddWithValue("$exit", satisfy.ExitCode);
                        p.AddWithValue("$status", satisfy.AllSatisfied ? "success" : "failed");
                        p.AddWithValue("$out", satisfy.Output);
                        p.AddWithValue("$dur", satisfy.DurationMs);
                        p.AddWithValue("$now", logNow);
                    },
                    ct);

                if (!satisfy.AllSatisfied)
                {
                    throw new MbpkgInstallException(
                        StatusCodes.Status424FailedDependency,
                        "mbpkg_apt_dependency_unsatisfied",
                        satisfy.Output);
                }

                aptInstallLog = satisfy.Output;
            }
        }

        var upgrade = await _coreDb.QueryScalarInt64Async("SELECT count(*) FROM installed_apps WHERE app_id=$id",
            p => p.AddWithValue("$id", manifest.Id), ct) != 0;
        using var pause = _supervisor.PauseDaemon(manifest.Id);
        if (change == null)
        {
            await _supervisor.StopAppAsync(manifest.Id, ct);
        }
        else
        {
            await ConfirmPackageAsync(change, manifest.Id, sigDoc.KeyId, ct);
            await PreparePackageAsync(change, manifest.Id, manifest.Version, ct);
        }

        var publicWebDir = Path.GetFullPath(Path.Combine(_options.PublicPackagesDirectory, manifest.Id, manifest.Version));
        var privateServerDir = manifest.Backend is not null
            ? Path.GetFullPath(Path.Combine(_options.PrivateAppsDirectory, manifest.Id, manifest.Version))
            : null;

        ExtractEntriesAtomically(entries, manifest, publicWebDir, privateServerDir);

        if (change != null)
        {
            var code = await PackageCodeAsync(manifest.Id, manifest.Version, ct);
            await _coreDb.ExecuteWriteAsync("UPDATE package_recovery SET active_code=$code WHERE ticket=$ticket AND activated=0", p =>
            {
                p.AddWithValue("$ticket", change.Ticket);
                p.AddWithValue("$code", code);
            }, ct);
        }
        var manifestCanonicalJson = SerializeCanonicalManifest(manifest, isHeadless);
        var requestedSet = manifest.Capabilities.ToHashSet(StringComparer.Ordinal);
        var cleanGrants = (grantedCapabilities ?? [])
            .Where(c => !string.IsNullOrWhiteSpace(c) && requestedSet.Contains(c))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        await _coreDb.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            if (change != null && await tx.QueryScalarInt64Async("""
                SELECT EXISTS(SELECT 1 FROM source_grants WHERE app_id=$app)
                    OR EXISTS(SELECT 1 FROM source_collections WHERE app_id=$app)
                    OR COALESCE((SELECT updated_at_ms FROM installed_apps WHERE app_id=$app),0)<>$revision
                """, p =>
                {
                    p.AddWithValue("$app", manifest.Id);
                    p.AddWithValue("$revision", change.Revision);
                }, token) != 0)
            {
                throw new UnauthorizedAccessException();
            }
            await tx.ExecuteAsync(
                """
                INSERT INTO installed_apps(
                    app_id, name, active_version, enabled, has_backend, publisher_key_id, manifest_json, installed_at_ms, updated_at_ms, is_system, factory_version)
                VALUES($id, $name, $ver, 1, $backend, $pub, $json, $now, $now, $isSystem, $factoryVer)
                ON CONFLICT(app_id) DO UPDATE SET
                    name = excluded.name,
                    active_version = excluded.active_version,
                    enabled = 1,
                    has_backend = excluded.has_backend,
                    publisher_key_id = excluded.publisher_key_id,
                    manifest_json = excluded.manifest_json,
                    updated_at_ms = max(installed_apps.updated_at_ms+1,excluded.updated_at_ms),
                    is_system = CASE WHEN installed_apps.is_system = 1 OR excluded.is_system = 1 THEN 1 ELSE 0 END,
                    factory_version = COALESCE(installed_apps.factory_version, excluded.factory_version)
                """,
                p =>
                {
                    p.AddWithValue("$id", manifest.Id);
                    p.AddWithValue("$name", manifest.Name);
                    p.AddWithValue("$ver", manifest.Version);
                    p.AddWithValue("$backend", manifest.Backend is not null ? 1 : 0);
                    p.AddWithValue("$pub", sigDoc.KeyId);
                    p.AddWithValue("$json", manifestCanonicalJson);
                    p.AddWithValue("$now", now);
                    p.AddWithValue("$isSystem", isSystem ? 1 : 0);
                    p.AddWithValue("$factoryVer", (object?)(factoryVersion ?? (isSystem ? manifest.Version : null)) ?? DBNull.Value);
                },
                token);

            await tx.ExecuteAsync(
                """
                INSERT INTO app_versions(app_id, version, public_web_dir, private_server_dir, manifest_json, installed_at_ms)
                VALUES($id, $ver, $web, $srv, $json, $now)
                ON CONFLICT(app_id, version) DO UPDATE SET
                    public_web_dir = excluded.public_web_dir,
                    private_server_dir = excluded.private_server_dir,
                    manifest_json = excluded.manifest_json,
                    installed_at_ms = excluded.installed_at_ms
                """,
                p =>
                {
                    p.AddWithValue("$id", manifest.Id);
                    p.AddWithValue("$ver", manifest.Version);
                    p.AddWithValue("$web", publicWebDir);
                    p.AddWithValue("$srv", (object?)privateServerDir ?? DBNull.Value);
                    p.AddWithValue("$json", manifestCanonicalJson);
                    p.AddWithValue("$now", now);
                },
                token);

            await tx.ExecuteAsync(
                "DELETE FROM app_capability_grants WHERE app_id = $id",
                p => p.AddWithValue("$id", manifest.Id),
                token);

            if (!cleanGrants.Contains("service.local-files.sources", StringComparer.Ordinal))
            {
                await tx.ExecuteAsync("DELETE FROM source_grants WHERE app_id=$id", p => p.AddWithValue("$id", manifest.Id), token);
            }
            foreach (var cap in cleanGrants)
            {
                await tx.ExecuteAsync(
                    """
                    INSERT INTO app_capability_grants(app_id, capability, approved_by, approved_at_ms)
                    VALUES($id, $cap, $actor, $now)
                    """,
                    p =>
                    {
                        p.AddWithValue("$id", manifest.Id);
                        p.AddWithValue("$cap", cap);
                        p.AddWithValue("$actor", actorAccountId);
                        p.AddWithValue("$now", now);
                    },
                    token);
            }
            if (change != null)
            {
                await RecordPackageAsync(tx, change, manifest.Id, token);
            }
        }, ct);

        var hooks = manifest.Backend?.Hooks;
        await _supervisor.HookAsync(manifest.Id, upgrade ? hooks?.OnUpgradePath : hooks?.OnInstallPath, ct);
        return (manifest, sigDoc.KeyId, aptInstallLog);
    }

    /// <summary>
    /// 在微内核初始化或出厂回退阶段自动安装白名单内的受信任系统 .mbpkg 并授予其清单声明的全部能力
    /// </summary>
    /// <param name="mbpkgStream">可读的系统 .mbpkg 归档流</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="checkAptDependencies">是否在安装前强制核验宿主机 APT 依赖并拒绝缺失依赖的种子包</param>
    /// <returns>安装后的软件清单与发布者指纹</returns>
    public async Task<(MistyBerryPackageManifest Manifest, string PublisherKeyId)> InstallSystemSeedAsync(
        Stream mbpkgStream,
        CancellationToken ct = default,
        bool checkAptDependencies = false)
    {
        var (entries, sigDoc, manifest, isHeadless) = ParseAndVerifyArchiveStructureWithMetadata(mbpkgStream);
        if (!SystemPackageWhitelist.IsSystemPackage(manifest.Id))
        {
            throw new MbpkgInstallException(403, "mbpkg_invalid_package", $"App '{manifest.Id}' is not in SystemPackageWhitelist");
        }

        var trustedPem = await _coreDb.QuerySingleOrDefaultAsync(
            "SELECT public_key_pem FROM trusted_publishers WHERE key_id = $id",
            r => r.GetString(0),
            p => p.AddWithValue("$id", sigDoc.KeyId),
            ct);
        if (string.IsNullOrWhiteSpace(trustedPem) ||
            !string.Equals(PackageSigner.ComputeKeyId(trustedPem), sigDoc.KeyId, StringComparison.Ordinal) ||
            !PackageSigner.VerifyDetached(BuildCanonicalDigestPayload(sigDoc.Files), sigDoc.Signature, trustedPem))
        {
            throw new MbpkgInstallException(403, "mbpkg_untrusted_publisher", $"Untrusted system package publisher keyId: {sigDoc.KeyId}");
        }

        if (checkAptDependencies && manifest.AptDependencies is { Count: > 0 })
        {
            var aptStatuses = await CheckAptDependenciesAsync(manifest.AptDependencies, ct);
            if (aptStatuses.Any(s => !s.Satisfied))
            {
                throw new MbpkgInstallException(
                    StatusCodes.Status424FailedDependency,
                    "mbpkg_apt_dependency_unsatisfied",
                    "Required host APT dependencies for system seed package are unsatisfied");
            }
        }

        var upgrade = await _coreDb.QueryScalarInt64Async("SELECT count(*) FROM installed_apps WHERE app_id=$id",
            p => p.AddWithValue("$id", manifest.Id), ct) != 0;
        using var pause = _supervisor.PauseDaemon(manifest.Id);
        await _supervisor.StopAppAsync(manifest.Id, ct);

        var publicWebDir = Path.GetFullPath(Path.Combine(_options.PublicPackagesDirectory, manifest.Id, manifest.Version));
        var privateServerDir = manifest.Backend is not null
            ? Path.GetFullPath(Path.Combine(_options.PrivateAppsDirectory, manifest.Id, manifest.Version))
            : null;

        ExtractEntriesAtomically(entries, manifest, publicWebDir, privateServerDir);

        var manifestCanonicalJson = SerializeCanonicalManifest(manifest, isHeadless);
        var cleanGrants = manifest.Capabilities
            .Where(static c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        await _coreDb.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            await tx.ExecuteAsync(
                """
                INSERT INTO installed_apps(
                    app_id, name, active_version, enabled, has_backend, publisher_key_id, manifest_json, installed_at_ms, updated_at_ms, is_system, factory_version)
                VALUES($id, $name, $ver, 1, $backend, $pub, $json, $now, $now, 1, $ver)
                ON CONFLICT(app_id) DO UPDATE SET
                    name = excluded.name,
                    active_version = excluded.active_version,
                    enabled = 1,
                    has_backend = excluded.has_backend,
                    publisher_key_id = excluded.publisher_key_id,
                    manifest_json = excluded.manifest_json,
                    updated_at_ms = excluded.updated_at_ms,
                    is_system = 1,
                    factory_version = excluded.factory_version
                """,
                p =>
                {
                    p.AddWithValue("$id", manifest.Id);
                    p.AddWithValue("$name", manifest.Name);
                    p.AddWithValue("$ver", manifest.Version);
                    p.AddWithValue("$backend", manifest.Backend is not null ? 1 : 0);
                    p.AddWithValue("$pub", sigDoc.KeyId);
                    p.AddWithValue("$json", manifestCanonicalJson);
                    p.AddWithValue("$now", now);
                },
                token);

            await tx.ExecuteAsync(
                """
                INSERT INTO app_versions(app_id, version, public_web_dir, private_server_dir, manifest_json, installed_at_ms)
                VALUES($id, $ver, $web, $srv, $json, $now)
                ON CONFLICT(app_id, version) DO UPDATE SET
                    public_web_dir = excluded.public_web_dir,
                    private_server_dir = excluded.private_server_dir,
                    manifest_json = excluded.manifest_json,
                    installed_at_ms = excluded.installed_at_ms
                """,
                p =>
                {
                    p.AddWithValue("$id", manifest.Id);
                    p.AddWithValue("$ver", manifest.Version);
                    p.AddWithValue("$web", publicWebDir);
                    p.AddWithValue("$srv", (object?)privateServerDir ?? DBNull.Value);
                    p.AddWithValue("$json", manifestCanonicalJson);
                    p.AddWithValue("$now", now);
                },
                token);

            await tx.ExecuteAsync(
                "DELETE FROM app_capability_grants WHERE app_id = $id",
                p => p.AddWithValue("$id", manifest.Id),
                token);

            if (!cleanGrants.Contains("service.local-files.sources", StringComparer.Ordinal))
            {
                await tx.ExecuteAsync("DELETE FROM source_grants WHERE app_id=$id", p => p.AddWithValue("$id", manifest.Id), token);
            }
            foreach (var cap in cleanGrants)
            {
                await tx.ExecuteAsync(
                    """
                    INSERT INTO app_capability_grants(app_id, capability, approved_by, approved_at_ms)
                    VALUES($id, $cap, 0, $now)
                    """,
                    p =>
                    {
                        p.AddWithValue("$id", manifest.Id);
                        p.AddWithValue("$cap", cap);
                        p.AddWithValue("$now", now);
                    },
                    token);
            }
        }, ct);

        var hooks = manifest.Backend?.Hooks;
        await _supervisor.HookAsync(manifest.Id, upgrade ? hooks?.OnUpgradePath : hooks?.OnInstallPath, ct);
        return (manifest, sigDoc.KeyId);
    }

    /// <summary>
    /// 首次手动安装必须与本机受保护的出厂归档使用同一受信签名者
    /// </summary>
    /// <param name="publisher">候选包签名者标识</param>
    /// <param name="pem">已验证的候选发布者公钥</param>
    /// <returns>工厂归档通过完整性及同源签名检查时为真</returns>
    private bool MatchesRuntimeBaseline(string publisher, string pem)
    {
        if (!SystemPackageSeeder.TryFindBundledSystemPackage(_options.SystemPackagesDirectory,
            AppProcessSupervisor.RuntimeId, out var path, out _) || path is null)
        {
            return false;
        }
        using var file = File.OpenRead(path);
        var (_, signature, baseline) = ParseAndVerifyArchiveStructure(file);
        return baseline.Id == AppProcessSupervisor.RuntimeId && signature.KeyId == publisher &&
            PackageSigner.VerifyDetached(BuildCanonicalDigestPayload(signature.Files), signature.Signature, pem);
    }

    /// <summary>
    /// 解析受保护系统软件包的出厂基线版本 (依次检查预置 .mbpkg, 数据库记录与无预置包时的最小回退目录)
    /// </summary>
    /// <param name="appId">系统应用标识</param>
    /// <param name="storedFactoryVersion">数据库已记录的出厂基线版本</param>
    /// <returns>解析到的出厂基线版本或空值</returns>
    private string? ResolveFactoryVersion(string appId, string? storedFactoryVersion)
    {
        if (SystemPackageSeeder.TryFindBundledSystemPackage(_options.SystemPackagesDirectory, appId, out _, out var bundled) &&
            bundled is not null)
        {
            return bundled.Version;
        }

        if (!string.IsNullOrWhiteSpace(storedFactoryVersion))
        {
            return storedFactoryVersion;
        }

        if (!SystemPackageWhitelist.HasBundledSystemMbpkgs(_options.SystemPackagesDirectory))
        {
            return SystemPackageWhitelist.FindLegacyFallback(appId)?.Version;
        }

        return null;
    }

    /// <summary>
    /// 停止运行中的软件后端并彻底卸载软件数据库记录与前后端资产目录
    /// </summary>
    /// <param name="appId">目标应用标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>存在并成功卸载时返回真</returns>
    public async Task<bool> UninstallAsync(string appId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(appId) || !AppIdRegex.IsMatch(appId))
        {
            return false;
        }

        if (SystemPackageWhitelist.IsSystemPackage(appId))
        {
            throw new MbpkgInstallException(
                StatusCodes.Status409Conflict,
                "system_package_uninstall_forbidden",
                $"System package '{appId}' cannot be uninstalled");
        }

        using var pause = _supervisor.PauseDaemon(appId);
        var hook = await _coreDb.QueryScalarStringAsync(
            "SELECT json_extract(manifest_json,'$.backend.hooks.onUninstallPath') FROM installed_apps WHERE app_id=$id AND enabled=1",
            p => p.AddWithValue("$id", appId), ct);
        await _supervisor.HookAsync(appId, hook, ct);
        await _supervisor.StopAppAsync(appId, ct);

        var deleted = await _coreDb.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            if (await tx.QueryScalarInt64Async("SELECT EXISTS(SELECT 1 FROM installed_apps WHERE app_id=$id)",
                p => p.AddWithValue("$id", appId), token) == 0)
            {
                return 0;
            }

            await tx.ExecuteAsync("DELETE FROM desktop_storage WHERE app_id = $id", p => p.AddWithValue("$id", appId), token);
            await tx.ExecuteAsync("DELETE FROM user_app_grants WHERE app_id = $id", p => p.AddWithValue("$id", appId), token);
            return await tx.ExecuteAsync("DELETE FROM installed_apps WHERE app_id = $id", p => p.AddWithValue("$id", appId), token);
        }, ct);

        if (deleted == 0)
        {
            return false;
        }

        var pubDir = Path.GetFullPath(Path.Combine(_options.PublicPackagesDirectory, appId));
        var privDir = Path.GetFullPath(Path.Combine(_options.PrivateAppsDirectory, appId));
        if (Directory.Exists(pubDir))
        {
            Directory.Delete(pubDir, recursive: true);
        }

        if (Directory.Exists(privDir))
        {
            Directory.Delete(privDir, recursive: true);
        }

        return true;
    }

    /// <summary>
    /// 将已更新的受保护系统软件包回退至系统预置 .mbpkg 基线版本, 保留用户授权与桌面存储
    /// </summary>
    /// <param name="appId">系统基础软件包标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>存在更新覆盖记录并成功回退时返回真</returns>
    public async Task<bool> RollbackSystemPackageAsync(string appId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(appId) || !AppIdRegex.IsMatch(appId) || !SystemPackageWhitelist.IsSystemPackage(appId))
        {
            return false;
        }

        if (appId == AppProcessSupervisor.RuntimeId)
        {
            // 先验证工厂包再取得停机锁, 缺失或损坏时保留正在服务的版本
            if (!SystemPackageSeeder.TryFindBundledSystemPackage(_options.SystemPackagesDirectory, appId, out var path, out _) ||
                string.IsNullOrWhiteSpace(path))
            {
                throw new MbpkgInstallException(409, "ai_runtime_seed_required", "Factory package unavailable");
            }
            await using var seed = File.OpenRead(path);
            await InstallSystemSeedAsync(seed, ct);
            return true;
        }

        await _supervisor.StopAppAsync(appId, ct);

        if (SystemPackageSeeder.TryFindBundledSystemPackage(_options.SystemPackagesDirectory, appId, out var bundledPath, out _) &&
            !string.IsNullOrWhiteSpace(bundledPath))
        {
            var bundledPubDir = Path.GetFullPath(Path.Combine(_options.PublicPackagesDirectory, appId));
            var bundledPrivDir = Path.GetFullPath(Path.Combine(_options.PrivateAppsDirectory, appId));
            if (Directory.Exists(bundledPubDir))
            {
                Directory.Delete(bundledPubDir, recursive: true);
            }

            if (Directory.Exists(bundledPrivDir))
            {
                Directory.Delete(bundledPrivDir, recursive: true);
            }

            await _coreDb.ExecuteWriteAsync(
                "DELETE FROM app_versions WHERE app_id = $id",
                p => p.AddWithValue("$id", appId),
                ct);

            await using var fs = File.OpenRead(bundledPath);
            await InstallSystemSeedAsync(fs, ct);
            return true;
        }

        var deleted = await _coreDb.ExecuteWriteAsync(
            "DELETE FROM installed_apps WHERE app_id = $id",
            p => p.AddWithValue("$id", appId),
            ct);

        var pubDir = Path.GetFullPath(Path.Combine(_options.PublicPackagesDirectory, appId));
        var privDir = Path.GetFullPath(Path.Combine(_options.PrivateAppsDirectory, appId));
        if (Directory.Exists(pubDir))
        {
            Directory.Delete(pubDir, recursive: true);
        }

        if (Directory.Exists(privDir))
        {
            Directory.Delete(privDir, recursive: true);
        }

        return deleted > 0;
    }

    /// <summary>
    /// 解压并核验归档结构, 单文件哈希清单及 manifest 字段合法性
    /// </summary>
    /// <param name="mbpkgStream">归档流</param>
    /// <returns>条目字典, 签名对象与清单对象元组</returns>
    internal static (SortedDictionary<string, byte[]> Entries, MistyBerryPackageSignature Sig, MistyBerryPackageManifest Manifest)
        ParseAndVerifyArchiveStructure(Stream mbpkgStream)
    {
        var (entries, sig, manifest, _) = ParseAndVerifyArchiveStructureWithMetadata(mbpkgStream);
        return (entries, sig, manifest);
    }

    /// <summary>
    /// 解压并核验归档结构, 同时识别清单中声明的无头后台服务标记
    /// </summary>
    /// <param name="mbpkgStream">归档流</param>
    /// <returns>条目字典, 签名对象, 清单对象与无头服务标记元组</returns>
    internal static (SortedDictionary<string, byte[]> Entries, MistyBerryPackageSignature Sig, MistyBerryPackageManifest Manifest, bool IsHeadless)
        ParseAndVerifyArchiveStructureWithMetadata(Stream mbpkgStream) =>
        VerifyArchive(mbpkgStream, true, CancellationToken.None);

    /// <summary>
    /// 安装和目录扫描共用路径, 长度, 摘要及清单校验, 扫描只保留两个元数据文件
    /// </summary>
    /// <param name="mbpkgStream">归档输入流</param>
    /// <param name="extract">安装时保留完整文件内容</param>
    /// <param name="ct">目录扫描取消信号</param>
    /// <returns>保留的文件, 签名, 清单与无头标记</returns>
    private static (SortedDictionary<string, byte[]>, MistyBerryPackageSignature, MistyBerryPackageManifest, bool)
        VerifyArchive(Stream mbpkgStream, bool extract, CancellationToken ct)
    {
        var digests = new Dictionary<string, (long Length, string Hash)>(StringComparer.Ordinal);
        SortedDictionary<string, byte[]> entries;
        MistyBerryPackageSignature sigDoc;
        MistyBerryPackageManifest manifest;
        bool isHeadless;

        try
        {
            using var archive = new ZipArchive(mbpkgStream, ZipArchiveMode.Read, leaveOpen: true);
            if (archive.Entries.Count == 0 || archive.Entries.Count > MaxEntryCount + 1)
            {
                throw new MbpkgInstallException(400, "mbpkg_invalid_package", "Invalid entry count");
            }

            entries = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
            long totalBytes = 0;

            var buffer = extract ? null : new byte[64 * 1024];
            foreach (var entry in archive.Entries)
            {
                ct.ThrowIfCancellationRequested();
                ValidateEntryPath(entry.FullName);
                if (entry.Length < 0 || entry.Length > MaxSingleFileBytes || digests.ContainsKey(entry.FullName) ||
                    (totalBytes += entry.Length) > MaxTotalBytes)
                {
                    throw new MbpkgInstallException(400, "mbpkg_invalid_package", $"Invalid entry: {entry.FullName}");
                }

                using var es = entry.Open();
                byte[] hash;
                if (extract || entry.FullName is "signature.json" or "manifest.json")
                {
                    var bytes = new byte[entry.Length];
                    es.ReadExactly(bytes);
                    entries.Add(entry.FullName, bytes);
                    hash = SHA256.HashData(bytes);
                }
                else
                {
                    using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    for (var remaining = entry.Length; remaining > 0;)
                    {
                        ct.ThrowIfCancellationRequested();
                        var chunk = buffer.AsSpan(0, (int)Math.Min(remaining, buffer!.Length));
                        es.ReadExactly(chunk);
                        hasher.AppendData(chunk);
                        remaining -= chunk.Length;
                    }

                    hash = hasher.GetHashAndReset();
                }

                if (es.ReadByte() != -1)
                {
                    throw new InvalidDataException("Unexpected entry length");
                }

                digests.Add(entry.FullName, (entry.Length, Convert.ToHexStringLower(hash)));
            }

            if (!entries.TryGetValue("signature.json", out var sigBytes) ||
                !entries.TryGetValue("manifest.json", out var manifestBytes))
            {
                throw new MbpkgInstallException(400, "mbpkg_invalid_package", "Missing manifest.json or signature.json");
            }

            sigDoc = JsonSerializer.Deserialize(sigBytes, MistyBerryAppSdkJsonContext.Default.MistyBerryPackageSignature)
                     ?? throw new MbpkgInstallException(400, "mbpkg_invalid_package", "Malformed signature.json");
            manifest = JsonSerializer.Deserialize(manifestBytes, MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest)
                       ?? throw new MbpkgInstallException(400, "mbpkg_invalid_package", "Malformed manifest.json");
            isHeadless = ReadHeadlessFlag(manifestBytes);
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or JsonException)
        {
            throw new MbpkgInstallException(400, "mbpkg_invalid_package", ex.Message);
        }

        if (!string.Equals(sigDoc.Algorithm, "ecdsa-p256-sha256", StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(sigDoc.KeyId) || string.IsNullOrWhiteSpace(sigDoc.Signature) ||
            sigDoc.Files == null || sigDoc.Files.Count != digests.Count - 1)
        {
            throw new MbpkgInstallException(400, "mbpkg_invalid_package", "Signature metadata mismatch");
        }

        var covered = new HashSet<string>(StringComparer.Ordinal);
        foreach (var digest in sigDoc.Files)
        {
            if (digest == null || string.IsNullOrEmpty(digest.Path) || digest.Path == "signature.json" ||
                !covered.Add(digest.Path) || !digests.TryGetValue(digest.Path, out var actual) ||
                actual.Length != digest.SizeBytes ||
                !string.Equals(actual.Hash, digest.Sha256, StringComparison.Ordinal))
            {
                throw new MbpkgInstallException(400, "mbpkg_invalid_package", $"Digest mismatch: {digest?.Path}");
            }
        }

        ValidateManifest(manifest, digests, isHeadless);
        return (entries, sigDoc, manifest, isHeadless);
    }

    /// <summary>
    /// 检查小组件尺寸和入口以及文件处理器的匹配范围
    /// </summary>
    /// <param name="widgets">小组件列表</param>
    /// <param name="handlers">文件处理器列表</param>
    /// <param name="entries">安装时归档内容</param>
    /// <returns>扩展定义是否合法</returns>
    internal static bool ValidExtensions(IReadOnlyList<MistyBerryWidgetDefinition>? widgets,
        IReadOnlyList<MistyBerryFileHandlerDefinition>? handlers, IReadOnlyDictionary<string, (long Length, string Hash)>? entries = null)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var widget in widgets ?? [])
        {
            if (widget == null || string.IsNullOrWhiteSpace(widget.Id) || !AppIdRegex.IsMatch(widget.Id) ||
                !ids.Add(widget.Id) || string.IsNullOrWhiteSpace(widget.Name) || widget.DefaultSize == null ||
                widget.Popover is { Width: <= 0 } or { Height: <= 0 })
            {
                return false;
            }

            var min = widget.MinSize ?? new MistyBerryWidgetSize(1, 1);
            var max = widget.MaxSize ?? new MistyBerryWidgetSize(12, 12);
            var size = widget.DefaultSize;
            if (min.Columns < 1 || min.Rows < 1 || max.Columns > 12 || max.Rows > 12 ||
                size.Columns < min.Columns || size.Columns > max.Columns || size.Rows < min.Rows || size.Rows > max.Rows)
            {
                return false;
            }

            if (widget.Entry is { } entry && (string.IsNullOrWhiteSpace(entry) || entry.Contains('\\') ||
                entry.Contains(':') || entry.StartsWith("//", StringComparison.Ordinal) ||
                entry.TrimStart('/').Split('/').Any(s => s is "" or "." or "..") ||
                (entries != null && !entries.ContainsKey("web/" + entry.TrimStart('/')))))
            {
                return false;
            }
        }

        ids.Clear();
        foreach (var handler in handlers ?? [])
        {
            if (handler == null || string.IsNullOrWhiteSpace(handler.Id) || !AppIdRegex.IsMatch(handler.Id) ||
                !ids.Add(handler.Id) || string.IsNullOrWhiteSpace(handler.Name) ||
                (!handler.SupportsDirectories && handler.Extensions is not { Count: > 0 }) ||
                handler.Extensions?.Any(e => e != "*" && (string.IsNullOrWhiteSpace(e) || e.Length < 2 ||
                    !e.StartsWith('.') || e.Contains('/') || e.Contains('\\') || e.Any(char.IsWhiteSpace))) == true)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 校验清单字段, 前端入口存在性, 无头后台服务约束与 APT 依赖规格合法性
    /// </summary>
    /// <param name="manifest">清单实例</param>
    /// <param name="entries">归档条目集合</param>
    /// <param name="isHeadless">是否声明为 headless 无界面后台服务包</param>
    private static void ValidateManifest(
        MistyBerryPackageManifest manifest,
        IReadOnlyDictionary<string, (long Length, string Hash)> entries,
        bool isHeadless = false)
    {
        if (manifest.SchemaVersion != 1 || manifest.Version == "." ||
            manifest.Capabilities == null ||
            !ValidExtensions(manifest.Widgets, manifest.FileHandlers, entries) ||
            string.IsNullOrWhiteSpace(manifest.Id) ||
            !AppIdRegex.IsMatch(manifest.Id) ||
            string.IsNullOrWhiteSpace(manifest.Name) ||
            string.IsNullOrWhiteSpace(manifest.Version) ||
            manifest.Version.Contains("..", StringComparison.Ordinal) ||
            manifest.Version.IndexOfAny(['/', '\\']) >= 0)
        {
            throw new MbpkgInstallException(400, "mbpkg_invalid_package", "Invalid manifest metadata");
        }

        if (manifest.Id == AppProcessSupervisor.RuntimeId &&
            (!isHeadless || manifest.Backend is not { Entrypoint: "mistyberry-ai-runtime", Lifecycle: "daemon", Headless: true } ||
             !string.IsNullOrEmpty(manifest.WebEntry) || manifest.Capabilities.Count > 0 || manifest.Services is { Count: > 0 } ||
             manifest.AptDependencies is { Count: > 0 }))
        {
            throw new MbpkgInstallException(400, "mbpkg_invalid_package", "Invalid AI runtime backend or privileges");
        }

        if (isHeadless)
        {
            if (manifest.Backend is null)
            {
                throw new MbpkgInstallException(400, "mbpkg_invalid_package", "Headless package must declare a backend");
            }

            if (manifest.DefaultSize is not null &&
                (manifest.DefaultSize.Width < 240 || manifest.DefaultSize.Height < 180))
            {
                throw new MbpkgInstallException(400, "mbpkg_invalid_package", "Invalid defaultSize");
            }

            if (manifest.MinSize is not null &&
                (manifest.MinSize.Width < 200 || manifest.MinSize.Height < 150))
            {
                throw new MbpkgInstallException(400, "mbpkg_invalid_package", "Invalid minSize");
            }

            if (!string.IsNullOrWhiteSpace(manifest.WebEntry))
            {
                var optionalWebEntry = "web/" + manifest.WebEntry.TrimStart('/');
                if (!entries.ContainsKey(optionalWebEntry))
                {
                    throw new MbpkgInstallException(400, "mbpkg_invalid_package", $"Missing webEntry {optionalWebEntry}");
                }
            }
        }
        else
        {
            if (manifest.DefaultSize == null ||
                manifest.MinSize == null ||
                string.IsNullOrWhiteSpace(manifest.WebEntry) ||
                manifest.DefaultSize.Width < 240 ||
                manifest.DefaultSize.Height < 180 ||
                manifest.MinSize.Width < 200 ||
                manifest.MinSize.Height < 150)
            {
                throw new MbpkgInstallException(400, "mbpkg_invalid_package", "Invalid manifest metadata");
            }

            var webEntry = "web/" + manifest.WebEntry.TrimStart('/');
            if (!entries.ContainsKey(webEntry))
            {
                throw new MbpkgInstallException(400, "mbpkg_invalid_package", $"Missing webEntry {webEntry}");
            }
        }

        if (manifest.Backend is not null)
        {
            var ep = manifest.Backend.Entrypoint;
            if (!entries.TryGetValue("server/linux-x64/" + ep, out var binary) || binary.Length == 0)
            {
                throw new MbpkgInstallException(400, "mbpkg_invalid_package", "Missing backend executable");
            }
            if (string.IsNullOrWhiteSpace(ep) || ep.Contains('/', StringComparison.Ordinal) || ep.Contains('\\', StringComparison.Ordinal))
            {
                throw new MbpkgInstallException(400, "mbpkg_invalid_package", "Invalid backend entrypoint");
            }
        }

        if (manifest.Services is not null)
        {
            var serviceIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var service in manifest.Services)
            {
                if (service is null ||
                    string.IsNullOrWhiteSpace(service.Id) ||
                    !AppIdRegex.IsMatch(service.Id) ||
                    !serviceIds.Add(service.Id) ||
                    !KernelSdkSocketHost.TryRewriteServicePath(service.PathPrefix, null, out _))
                {
                    throw new MbpkgInstallException(400, "mbpkg_invalid_package", $"Invalid services entry: '{service?.Id}'");
                }
            }
        }

        if (manifest.AptDependencies is not null)
        {
            foreach (var dep in manifest.AptDependencies)
            {
                if (dep is null || !HostAptDependencyProbe.IsValidSpec(dep.Package, dep.MinVersion))
                {
                    throw new MbpkgInstallException(400, "mbpkg_invalid_package", $"Invalid aptDependencies entry: '{dep?.Package}'");
                }
            }
        }
    }

    /// <summary>
    /// 校验归档相对路径不包含目录穿越段
    /// </summary>
    /// <param name="entryPath">条目路径</param>
    private static void ValidateEntryPath(string entryPath)
    {
        if (string.IsNullOrWhiteSpace(entryPath) ||
            entryPath.StartsWith('/') ||
            entryPath.EndsWith('/') ||
            entryPath.Contains('\\', StringComparison.Ordinal))
        {
            throw new MbpkgInstallException(400, "mbpkg_invalid_package", $"Invalid path: {entryPath}");
        }

        foreach (var seg in entryPath.Split('/'))
        {
            if (seg.Length == 0 || seg is "." or "..")
            {
                throw new MbpkgInstallException(400, "mbpkg_invalid_package", $"Path traversal segment in {entryPath}");
            }
        }
    }

    /// <summary>
    /// 安全写入物理分流文件并按需设置可执行位
    /// </summary>
    /// <param name="baseRoot">目标隔离根目录</param>
    /// <param name="relativePath">相对路径</param>
    /// <param name="content">文件字节</param>
    /// <param name="executable">是否赋予可执行权限</param>
    private static void WriteExtractedFile(string baseRoot, string relativePath, byte[] content, bool executable)
    {
        var rootWithSep = baseRoot.EndsWith(Path.DirectorySeparatorChar) ? baseRoot : baseRoot + Path.DirectorySeparatorChar;
        var fullTarget = Path.GetFullPath(Path.Combine(baseRoot, relativePath));
        if (!fullTarget.StartsWith(rootWithSep, StringComparison.Ordinal))
        {
            throw new MbpkgInstallException(400, "mbpkg_invalid_package", "Target path escaped root");
        }

        var dir = Path.GetDirectoryName(fullTarget);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllBytes(fullTarget, content);
        if (OperatingSystem.IsLinux())
        {
            var mode = executable
                ? UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                  UnixFileMode.GroupRead | UnixFileMode.GroupExecute
                : UnixFileMode.UserRead | UnixFileMode.UserWrite |
                  UnixFileMode.GroupRead | UnixFileMode.OtherRead;
            File.SetUnixFileMode(fullTarget, mode);
        }
    }

    /// <summary>
    /// 构造与打包器完全一致的规范化文件摘要负载供 ECDSA 验签
    /// </summary>
    /// <param name="digests">文件摘要列表</param>
    /// <returns>UTF-8 签名原文</returns>
    internal static byte[] BuildCanonicalDigestPayload(IReadOnlyList<MistyBerryPackageFileDigest> digests)
    {
        var sb = new StringBuilder();
        sb.Append("mistyberry-mbpkg-v1\n");
        foreach (var item in digests.OrderBy(d => d.Path, StringComparer.Ordinal))
        {
            sb.Append(item.Path)
                .Append('\t')
                .Append(item.SizeBytes)
                .Append('\t')
                .Append(item.Sha256)
                .Append('\n');
        }

        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    /// <summary>
    /// 从原始 manifest.json 字节中解析根级或 backend 下的 headless 布尔声明
    /// </summary>
    /// <param name="manifestBytes">manifest.json UTF-8 字节</param>
    /// <returns>声明为无头后台服务时返回 true</returns>
    private static bool ReadHeadlessFlag(byte[] manifestBytes)
    {
        using var doc = JsonDocument.Parse(manifestBytes);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (root.TryGetProperty("headless", out var rootHeadless) && rootHeadless.ValueKind == JsonValueKind.True)
        {
            return true;
        }

        if (root.TryGetProperty("backend", out var backendEl) &&
            backendEl.ValueKind == JsonValueKind.Object &&
            backendEl.TryGetProperty("headless", out var backendHeadless) &&
            backendHeadless.ValueKind == JsonValueKind.True)
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// 序列化规范化清单 JSON 并确保 headless 标记在持久化记录中完整保留
    /// </summary>
    /// <param name="manifest">清单对象</param>
    /// <param name="isHeadless">是否为无头后台服务</param>
    /// <returns>规范化 JSON 字符串</returns>
    private static string SerializeCanonicalManifest(MistyBerryPackageManifest manifest, bool isHeadless)
    {
        var normalized = isHeadless && !manifest.Headless
            ? manifest with { Headless = true }
            : manifest;
        return JsonSerializer.Serialize(normalized, MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest);
    }

    /// <summary>
    /// 将软件包全部条目先解包至同级暂存目录, 校验无误后再原子切换覆盖目标安装目录并在异常时自动回滚
    /// </summary>
    /// <param name="entries">归档内全部成员字节映射</param>
    /// <param name="manifest">已验签清单对象</param>
    /// <param name="publicWebDir">目标公开前端目录</param>
    /// <param name="privateServerDir">可选目标私有后端目录</param>
    private static void ExtractEntriesAtomically(
        SortedDictionary<string, byte[]> entries,
        MistyBerryPackageManifest manifest,
        string publicWebDir,
        string? privateServerDir)
    {
        var suffix = Guid.NewGuid().ToString("N");
        var publicParent = Path.GetDirectoryName(publicWebDir)!;
        Directory.CreateDirectory(publicParent);
        var publicStaging = Path.Combine(publicParent, $".staging-{Path.GetFileName(publicWebDir)}-{suffix}");
        var publicBackup = Path.Combine(publicParent, $".backup-{Path.GetFileName(publicWebDir)}-{suffix}");

        string? privateStaging = null;
        string? privateBackup = null;
        if (privateServerDir is not null)
        {
            var privateParent = Path.GetDirectoryName(privateServerDir)!;
            Directory.CreateDirectory(privateParent);
            privateStaging = Path.Combine(privateParent, $".staging-{Path.GetFileName(privateServerDir)}-{suffix}");
            privateBackup = Path.Combine(privateParent, $".backup-{Path.GetFileName(privateServerDir)}-{suffix}");
        }

        var publicSwapped = false;
        var privateSwapped = false;
        try
        {
            Directory.CreateDirectory(publicStaging);
            if (privateStaging is not null)
            {
                Directory.CreateDirectory(privateStaging);
            }

            foreach (var (entryPath, content) in entries)
            {
                if (entryPath is "manifest.json" or "signature.json")
                {
                    continue;
                }

                if (entryPath.StartsWith("web/", StringComparison.Ordinal))
                {
                    WriteExtractedFile(publicStaging, entryPath["web/".Length..], content, executable: false);
                }
                else if (entryPath.StartsWith("server/", StringComparison.Ordinal) && privateStaging is not null)
                {
                    var rel = entryPath["server/".Length..];
                    var isExec = manifest.Backend is not null &&
                                 (string.Equals(rel, manifest.Backend.Entrypoint, StringComparison.Ordinal) ||
                                  rel.EndsWith("/" + manifest.Backend.Entrypoint, StringComparison.Ordinal));
                    WriteExtractedFile(privateStaging, rel, content, executable: isExec);
                }
                else
                {
                    throw new MbpkgInstallException(400, "mbpkg_invalid_package", $"Unexpected entry prefix: {entryPath}");
                }
            }

            if (Directory.Exists(publicWebDir))
            {
                Directory.Move(publicWebDir, publicBackup);
            }

            Directory.Move(publicStaging, publicWebDir);
            publicSwapped = true;

            if (privateServerDir is not null && privateStaging is not null && privateBackup is not null)
            {
                if (Directory.Exists(privateServerDir))
                {
                    Directory.Move(privateServerDir, privateBackup);
                }

                Directory.Move(privateStaging, privateServerDir);
                privateSwapped = true;
            }

            SafeDeleteDirectory(publicBackup);
            if (privateBackup is not null)
            {
                SafeDeleteDirectory(privateBackup);
            }
        }
        catch
        {
            if (privateSwapped && privateServerDir is not null && privateBackup is not null)
            {
                SafeDeleteDirectory(privateServerDir);
                if (Directory.Exists(privateBackup))
                {
                    Directory.Move(privateBackup, privateServerDir);
                }
            }

            if (publicSwapped)
            {
                SafeDeleteDirectory(publicWebDir);
                if (Directory.Exists(publicBackup))
                {
                    Directory.Move(publicBackup, publicWebDir);
                }
            }

            SafeDeleteDirectory(publicStaging);
            if (privateStaging is not null)
            {
                SafeDeleteDirectory(privateStaging);
            }

            throw;
        }
    }

    /// <summary>
    /// 尽力递归删除临时或备份目录并忽略不存在错误
    /// </summary>
    /// <param name="directoryPath">待删除目录路径</param>
    private static void SafeDeleteDirectory(string directoryPath)
    {
        if (!Directory.Exists(directoryPath))
        {
            return;
        }

        try
        {
            Directory.Delete(directoryPath, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// 编译期生成合法应用标识正则
    /// </summary>
    /// <returns>正则表达式</returns>
    [GeneratedRegex("^[a-z][a-z0-9-]{1,47}$", RegexOptions.CultureInvariant)]
    private static partial Regex CreateAppIdRegex();
}
