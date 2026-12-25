using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Harbor.AppSdk;
using Harbor.Crypto;
using Harbor.Kernel.Configuration;
using Harbor.Kernel.Contracts;
using Harbor.Kernel.Core;
using Harbor.Sqlite;

namespace Harbor.Kernel.Packages;

/// <summary>
/// 表示软件包安装或验签过程中检测到的带机器码异常
/// </summary>
public sealed class HpkgInstallException : Exception
{
    /// <summary>
    /// 初始化软件包安装异常
    /// </summary>
    /// <param name="statusCode">HTTP 语义状态码</param>
    /// <param name="errorCode">稳定机器错误码</param>
    /// <param name="message">诊断说明</param>
    public HpkgInstallException(int statusCode, string errorCode, string message)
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
/// 负责 .hpkg 全栈软件包的 ECDSA P-256 验签, 离线仓库扫描, 前后端物理隔离分流解包与卸载清理
/// </summary>
public sealed partial class HpkgPackageInstaller
{
    /// <summary>
    /// 单个归档允许的最大成员数
    /// </summary>
    private const int MaxEntryCount = 2000;

    /// <summary>
    /// 单文件最大解压字节上限 (32 MiB)
    /// </summary>
    private const long MaxSingleFileBytes = 32L * 1024 * 1024;

    /// <summary>
    /// 整个归档最大解压总字节上限 (64 MiB)
    /// </summary>
    private const long MaxTotalBytes = 64L * 1024 * 1024;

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
    /// 进程按需唤醒监管器
    /// </summary>
    private readonly AppProcessSupervisor _supervisor;

    /// <summary>
    /// 初始化 .hpkg 软件包安装器
    /// </summary>
    /// <param name="options">微内核配置</param>
    /// <param name="coreDb">核心数据库</param>
    /// <param name="supervisor">软件后端进程监管器</param>
    public HpkgPackageInstaller(
        KernelOptions options,
        SqliteDatabase coreDb,
        AppProcessSupervisor supervisor)
    {
        _options = options;
        _coreDb = coreDb;
        _supervisor = supervisor;
    }

    /// <summary>
    /// 扫描本地软件仓库目录中的 .hpkg 文件并解析摘要元数据与签名可信状态
    /// </summary>
    /// <param name="trustedPublishers">当前受信任公钥字典 (KeyId -> PEM)</param>
    /// <param name="installedVersions">当前已安装激活版本字典 (AppId -> Version)</param>
    /// <param name="locale">当前请求语言标识</param>
    /// <returns>软件源包列表</returns>
    public StoreCatalogPackageDto[] ScanCatalogPackages(
        IReadOnlyDictionary<string, string> trustedPublishers,
        IReadOnlyDictionary<string, string> installedVersions,
        string locale)
    {
        Directory.CreateDirectory(_options.PackagesCatalogDirectory);
        var list = new List<StoreCatalogPackageDto>();

        foreach (var filePath in Directory.EnumerateFiles(_options.PackagesCatalogDirectory, "*.hpkg"))
        {
            try
            {
                using var fs = File.OpenRead(filePath);
                using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
                var manifestEntry = zip.GetEntry("manifest.json");
                var sigEntry = zip.GetEntry("signature.json");
                if (manifestEntry is null || sigEntry is null)
                {
                    continue;
                }

                HarborPackageManifest? manifest;
                using (var ms = manifestEntry.Open())
                {
                    manifest = JsonSerializer.Deserialize(ms, HarborAppSdkJsonContext.Default.HarborPackageManifest);
                }

                HarborPackageSignature? sig;
                using (var ss = sigEntry.Open())
                {
                    sig = JsonSerializer.Deserialize(ss, HarborAppSdkJsonContext.Default.HarborPackageSignature);
                }

                if (manifest is null || sig is null)
                {
                    continue;
                }

                var trusted = trustedPublishers.TryGetValue(sig.KeyId, out var pem) &&
                              PackageSigner.VerifyDetached(BuildCanonicalDigestPayload(sig.Files), sig.Signature, pem);
                var localized = manifest.Locales?.GetValueOrDefault(locale);
                installedVersions.TryGetValue(manifest.Id, out var currentVer);

                list.Add(new StoreCatalogPackageDto(
                    Path.GetFileName(filePath),
                    manifest.Id,
                    localized?.Name ?? manifest.Name,
                    localized?.Description ?? manifest.Description,
                    manifest.Version,
                    manifest.Icon,
                    HasBackend: manifest.Backend is not null,
                    sig.KeyId,
                    trusted,
                    manifest.Capabilities.ToArray(),
                    currentVer));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException)
            {
            }
        }

        return list
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(p => p.Version, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// 验签并安装或升级 .hpkg 软件包, 将前端与后端物理分流落盘并更新数据库元数据与能力授权
    /// </summary>
    /// <param name="hpkgStream">可读的 .hpkg 归档流</param>
    /// <param name="grantedCapabilities">管理员批准授予的能力集合</param>
    /// <param name="actorAccountId">执行安装的管理员账号雪花 ID</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>安装成功的软件清单与发布者指纹元组</returns>
    public async Task<(HarborPackageManifest Manifest, string PublisherKeyId)> InstallAsync(
        Stream hpkgStream,
        string[] grantedCapabilities,
        long actorAccountId,
        CancellationToken ct = default)
    {
        SortedDictionary<string, byte[]> entries;
        HarborPackageSignature sigDoc;
        HarborPackageManifest manifest;

        try
        {
            using var archive = new ZipArchive(hpkgStream, ZipArchiveMode.Read, leaveOpen: true);
            if (archive.Entries.Count == 0 || archive.Entries.Count > MaxEntryCount + 1)
            {
                throw new HpkgInstallException(400, "hpkg_invalid_package", "Invalid entry count");
            }

            entries = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
            long totalBytes = 0;

            foreach (var entry in archive.Entries)
            {
                ValidateEntryPath(entry.FullName);
                if (entry.Length < 0 || entry.Length > MaxSingleFileBytes || entries.ContainsKey(entry.FullName))
                {
                    throw new HpkgInstallException(400, "hpkg_invalid_package", $"Invalid entry: {entry.FullName}");
                }

                using var es = entry.Open();
                var bytes = ReadBounded(es, MaxSingleFileBytes);
                totalBytes += bytes.LongLength;
                if (totalBytes > MaxTotalBytes)
                {
                    throw new HpkgInstallException(400, "hpkg_invalid_package", "Archive exceeds 64 MiB limit");
                }

                entries[entry.FullName] = bytes;
            }

            if (!entries.TryGetValue("signature.json", out var sigBytes) ||
                !entries.TryGetValue("manifest.json", out var manifestBytes))
            {
                throw new HpkgInstallException(400, "hpkg_invalid_package", "Missing manifest.json or signature.json");
            }

            sigDoc = JsonSerializer.Deserialize(sigBytes, HarborAppSdkJsonContext.Default.HarborPackageSignature)
                     ?? throw new HpkgInstallException(400, "hpkg_invalid_package", "Malformed signature.json");
            manifest = JsonSerializer.Deserialize(manifestBytes, HarborAppSdkJsonContext.Default.HarborPackageManifest)
                       ?? throw new HpkgInstallException(400, "hpkg_invalid_package", "Malformed manifest.json");
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException)
        {
            throw new HpkgInstallException(400, "hpkg_invalid_package", ex.Message);
        }

        if (!string.Equals(sigDoc.Algorithm, "ecdsa-p256-sha256", StringComparison.Ordinal))
        {
            throw new HpkgInstallException(400, "hpkg_invalid_package", "Unsupported signature algorithm");
        }

        var trustedPem = await _coreDb.QuerySingleOrDefaultAsync(
            "SELECT public_key_pem FROM trusted_publishers WHERE key_id = $id",
            r => r.GetString(0),
            p => p.AddWithValue("$id", sigDoc.KeyId),
            ct);
        if (string.IsNullOrWhiteSpace(trustedPem))
        {
            throw new HpkgInstallException(403, "hpkg_untrusted_publisher", $"Untrusted publisher keyId: {sigDoc.KeyId}");
        }

        if (!string.Equals(PackageSigner.ComputeKeyId(trustedPem), sigDoc.KeyId, StringComparison.Ordinal) ||
            !PackageSigner.VerifyDetached(BuildCanonicalDigestPayload(sigDoc.Files), sigDoc.Signature, trustedPem))
        {
            throw new HpkgInstallException(400, "hpkg_invalid_package", "Cryptographic signature verification failed");
        }

        if (sigDoc.Files.Count != entries.Count - 1)
        {
            throw new HpkgInstallException(400, "hpkg_invalid_package", "Unsigned extra files detected");
        }

        foreach (var digest in sigDoc.Files)
        {
            if (!entries.TryGetValue(digest.Path, out var actual) ||
                actual.LongLength != digest.SizeBytes ||
                !string.Equals(Convert.ToHexStringLower(SHA256.HashData(actual)), digest.Sha256, StringComparison.Ordinal))
            {
                throw new HpkgInstallException(400, "hpkg_invalid_package", $"Digest mismatch: {digest.Path}");
            }
        }

        ValidateManifest(manifest, entries);

        var reservedSystemIds = SystemAppCatalog.Items("zh-CN").Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        if (reservedSystemIds.Contains(manifest.Id))
        {
            throw new HpkgInstallException(409, "hpkg_system_id_reserved", $"App ID '{manifest.Id}' is reserved");
        }

        await _supervisor.StopAppAsync(manifest.Id, ct);

        var publicWebDir = Path.GetFullPath(Path.Combine(_options.PublicPackagesDirectory, manifest.Id, manifest.Version));
        var privateServerDir = manifest.Backend is not null
            ? Path.GetFullPath(Path.Combine(_options.PrivateAppsDirectory, manifest.Id, manifest.Version))
            : null;

        if (Directory.Exists(publicWebDir))
        {
            Directory.Delete(publicWebDir, recursive: true);
        }

        Directory.CreateDirectory(publicWebDir);
        if (privateServerDir is not null)
        {
            if (Directory.Exists(privateServerDir))
            {
                Directory.Delete(privateServerDir, recursive: true);
            }

            Directory.CreateDirectory(privateServerDir);
        }

        foreach (var (entryPath, content) in entries)
        {
            if (entryPath is "manifest.json" or "signature.json")
            {
                continue;
            }

            if (entryPath.StartsWith("web/", StringComparison.Ordinal))
            {
                WriteExtractedFile(publicWebDir, entryPath["web/".Length..], content, executable: false);
            }
            else if (entryPath.StartsWith("server/", StringComparison.Ordinal) && privateServerDir is not null)
            {
                var rel = entryPath["server/".Length..];
                var isExec = manifest.Backend is not null &&
                             (string.Equals(rel, manifest.Backend.Entrypoint, StringComparison.Ordinal) ||
                              rel.EndsWith("/" + manifest.Backend.Entrypoint, StringComparison.Ordinal));
                WriteExtractedFile(privateServerDir, rel, content, executable: isExec);
            }
            else
            {
                throw new HpkgInstallException(400, "hpkg_invalid_package", $"Unexpected entry prefix: {entryPath}");
            }
        }

        var manifestCanonicalJson = JsonSerializer.Serialize(manifest, HarborAppSdkJsonContext.Default.HarborPackageManifest);
        var requestedSet = manifest.Capabilities.ToHashSet(StringComparer.Ordinal);
        var cleanGrants = (grantedCapabilities ?? [])
            .Where(c => !string.IsNullOrWhiteSpace(c) && requestedSet.Contains(c))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        await _coreDb.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            await tx.ExecuteAsync(
                """
                INSERT INTO installed_apps(
                    app_id, name, active_version, enabled, has_backend, publisher_key_id, manifest_json, installed_at_ms, updated_at_ms)
                VALUES($id, $name, $ver, 1, $backend, $pub, $json, $now, $now)
                ON CONFLICT(app_id) DO UPDATE SET
                    name = excluded.name,
                    active_version = excluded.active_version,
                    enabled = 1,
                    has_backend = excluded.has_backend,
                    publisher_key_id = excluded.publisher_key_id,
                    manifest_json = excluded.manifest_json,
                    updated_at_ms = excluded.updated_at_ms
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
        }, ct);

        return (manifest, sigDoc.KeyId);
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

        await _supervisor.StopAppAsync(appId, ct);

        var deleted = await _coreDb.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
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
    /// 校验清单字段与前端入口存在性
    /// </summary>
    /// <param name="manifest">清单实例</param>
    /// <param name="entries">归档条目集合</param>
    private static void ValidateManifest(HarborPackageManifest manifest, SortedDictionary<string, byte[]> entries)
    {
        if (manifest.SchemaVersion != 1 ||
            string.IsNullOrWhiteSpace(manifest.Id) ||
            !AppIdRegex.IsMatch(manifest.Id) ||
            string.IsNullOrWhiteSpace(manifest.Name) ||
            string.IsNullOrWhiteSpace(manifest.Version) ||
            manifest.Version.Contains("..", StringComparison.Ordinal) ||
            manifest.Version.IndexOfAny(['/', '\\']) >= 0 ||
            manifest.DefaultSize.Width < 240 ||
            manifest.DefaultSize.Height < 180 ||
            manifest.MinSize.Width < 200 ||
            manifest.MinSize.Height < 150)
        {
            throw new HpkgInstallException(400, "hpkg_invalid_package", "Invalid manifest metadata");
        }

        var webEntry = "web/" + manifest.WebEntry.TrimStart('/');
        if (!entries.ContainsKey(webEntry))
        {
            throw new HpkgInstallException(400, "hpkg_invalid_package", $"Missing webEntry {webEntry}");
        }

        if (manifest.Backend is not null)
        {
            var ep = manifest.Backend.Entrypoint;
            if (string.IsNullOrWhiteSpace(ep) || ep.Contains('/', StringComparison.Ordinal) || ep.Contains('\\', StringComparison.Ordinal))
            {
                throw new HpkgInstallException(400, "hpkg_invalid_package", "Invalid backend entrypoint");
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
            throw new HpkgInstallException(400, "hpkg_invalid_package", $"Invalid path: {entryPath}");
        }

        foreach (var seg in entryPath.Split('/'))
        {
            if (seg.Length == 0 || seg is "." or "..")
            {
                throw new HpkgInstallException(400, "hpkg_invalid_package", $"Path traversal segment in {entryPath}");
            }
        }
    }

    /// <summary>
    /// 按字节上限安全读取压缩流
    /// </summary>
    /// <param name="stream">输入流</param>
    /// <param name="maxBytes">最大字节数</param>
    /// <returns>字节数组</returns>
    private static byte[] ReadBounded(Stream stream, long maxBytes)
    {
        using var ms = new MemoryStream();
        var buf = new byte[16 * 1024];
        long total = 0;
        while (true)
        {
            var read = stream.Read(buf, 0, buf.Length);
            if (read <= 0)
            {
                break;
            }

            total += read;
            if (total > maxBytes)
            {
                throw new HpkgInstallException(400, "hpkg_invalid_package", "File exceeds 32 MiB limit");
            }

            ms.Write(buf, 0, read);
        }

        return ms.ToArray();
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
            throw new HpkgInstallException(400, "hpkg_invalid_package", "Target path escaped root");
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
    private static byte[] BuildCanonicalDigestPayload(IReadOnlyList<HarborPackageFileDigest> digests)
    {
        var sb = new StringBuilder();
        sb.Append("harbor-hpkg-v1\n");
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
    /// 编译期生成合法应用标识正则
    /// </summary>
    /// <returns>正则表达式</returns>
    [GeneratedRegex("^[a-z][a-z0-9-]{1,47}$", RegexOptions.CultureInvariant)]
    private static partial Regex CreateAppIdRegex();
}
