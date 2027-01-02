using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MistyBerry.AppSdk;
using MistyBerry.Crypto;

namespace MistyBerry.Packager;

/// <summary>
/// 提供 .mbpkg 全栈软件安装包的构建签名, 归档边界安全校验与前后端物理分流解包能力
/// </summary>
public static partial class MbpkgArchiveBuilder
{
    /// <summary>
    /// 单个 .mbpkg 归档允许的最大成员文件总数
    /// </summary>
    public const int MaxEntryCount = 5000;

    /// <summary>
    /// .mbpkg 解压后总字节上限 (256 MiB)
    /// </summary>
    public const long MaxTotalUncompressedBytes = 256L * 1024 * 1024;

    /// <summary>
    /// 单个成员文件允许的最大解压字节上限 (96 MiB, 容纳 Native AOT 单文件二进制与前端静态资源)
    /// </summary>
    public const long MaxSingleFileBytes = 96L * 1024 * 1024;

    /// <summary>
    /// 清单与签名算法固定标识
    /// </summary>
    public const string SignatureAlgorithm = "ecdsa-p256-sha256";

    /// <summary>
    /// 归档内清单文件固定路径
    /// </summary>
    public const string ManifestEntryPath = "manifest.json";

    /// <summary>
    /// 归档内签名文件固定路径
    /// </summary>
    public const string SignatureEntryPath = "signature.json";

    /// <summary>
    /// 校验合法应用 ID 的编译期源生成正则表达式
    /// </summary>
    private static readonly Regex AppIdPattern = CreateAppIdRegex();

    /// <summary>
    /// 校验合法 Debian APT 依赖包名的编译期源生成正则表达式
    /// </summary>
    private static readonly Regex AptPackagePattern = CreateAptPackageRegex();

    /// <summary>
    /// 校验合法 Debian APT 最低版本号的编译期源生成正则表达式
    /// </summary>
    private static readonly Regex AptVersionPattern = CreateAptVersionRegex();

    /// <summary>
    /// 将输入源目录中的 manifest.json 及清单声明的前后端文件 打包并签名为标准 .mbpkg 归档流
    /// </summary>
    /// <param name="sourceDirectory">包含 manifest.json 及清单声明的前后端文件 的打包源根目录</param>
    /// <param name="outputStream">可写的目标 .mbpkg 输出流</param>
    /// <param name="privateKeyPem">发布者 ECDSA P-256 私钥 PEM</param>
    /// <param name="publicKeyPem">配套发布者公钥 PEM (用于计算 KeyId 并回验)</param>
    /// <returns>经过校验并写入归档的安装包清单</returns>
    public static MistyBerryPackageManifest PackDirectory(
        string sourceDirectory,
        Stream outputStream,
        string privateKeyPem,
        string publicKeyPem)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDirectory);
        ArgumentNullException.ThrowIfNull(outputStream);
        ArgumentException.ThrowIfNullOrWhiteSpace(privateKeyPem);
        ArgumentException.ThrowIfNullOrWhiteSpace(publicKeyPem);

        var rootDir = Path.GetFullPath(sourceDirectory);
        var manifestFile = Path.Combine(rootDir, ManifestEntryPath);
        if (!File.Exists(manifestFile))
        {
            throw new InvalidOperationException($"打包源目录缺少 {ManifestEntryPath}: {rootDir}");
        }

        var manifestBytes = File.ReadAllBytes(manifestFile);
        var manifest = JsonSerializer.Deserialize(manifestBytes, MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest)
                       ?? throw new InvalidOperationException("manifest.json 解析结果为空");
        ValidateManifest(manifest);

        var candidateFiles = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            [ManifestEntryPath] = JsonSerializer.SerializeToUtf8Bytes(
                manifest,
                MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest),
        };

        if (!string.IsNullOrWhiteSpace(manifest.WebEntry))
        {
            CollectSubdirectoryFiles(rootDir, "web", candidateFiles);
        }
        if (Directory.Exists(Path.Combine(rootDir, "server")))
        {
            CollectSubdirectoryFiles(rootDir, "server", candidateFiles);
        }

        ValidateEntrypoints(manifest, candidateFiles);
        if (candidateFiles.Count > MaxEntryCount)
        {
            throw new InvalidOperationException($"归档文件数量超出上限 {MaxEntryCount}: {candidateFiles.Count}");
        }

        long totalBytes = 0;
        var digests = new List<MistyBerryPackageFileDigest>(candidateFiles.Count);
        foreach (var (entryPath, bytes) in candidateFiles)
        {
            if (bytes.Length > MaxSingleFileBytes)
            {
                throw new InvalidOperationException($"单文件大小超出上限 ({entryPath}: {bytes.Length} 字节)");
            }

            totalBytes += bytes.Length;
            if (totalBytes > MaxTotalUncompressedBytes)
            {
                throw new InvalidOperationException($"归档总解压体积超出上限 {MaxTotalUncompressedBytes} 字节");
            }

            var sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
            digests.Add(new MistyBerryPackageFileDigest(entryPath, bytes.Length, sha256));
        }

        var canonicalPayload = BuildCanonicalDigestPayload(digests);
        var signatureText = PackageSigner.SignDetached(canonicalPayload, privateKeyPem);
        if (!PackageSigner.VerifyDetached(canonicalPayload, signatureText, publicKeyPem))
        {
            throw new InvalidOperationException("发布者公私钥对不匹配，签名自检失败");
        }

        var signatureDoc = new MistyBerryPackageSignature(
            KeyId: PackageSigner.ComputeKeyId(publicKeyPem),
            Algorithm: SignatureAlgorithm,
            Files: digests,
            Signature: signatureText);
        var signatureBytes = JsonSerializer.SerializeToUtf8Bytes(
            signatureDoc,
            MistyBerryAppSdkJsonContext.Default.MistyBerryPackageSignature);

        using (var archive = new ZipArchive(outputStream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (entryPath, bytes) in candidateFiles)
            {
                WriteZipEntry(archive, entryPath, bytes);
            }

            WriteZipEntry(archive, SignatureEntryPath, signatureBytes);
        }

        return manifest;
    }

    /// <summary>
    /// 校验 .mbpkg 归档的完整性, 路径安全与发布者签名, 并将前端静态资源与后端私有可执行文件物理分流解包
    /// </summary>
    /// <param name="mbpkgStream">可读的 .mbpkg 归档输入流</param>
    /// <param name="trustedPublicKeyPem">受信任发布者公钥 PEM</param>
    /// <param name="publicWebOutputDir">供 :82 暴露的纯前端静态资产输出目录</param>
    /// <param name="privateServerOutputDir">供内核受控唤醒的私有后端二进制输出目录 (不可被 :82 访问)</param>
    /// <returns>验签与写后回读全部通过的应用清单</returns>
    public static MistyBerryPackageManifest VerifyAndExtractSplit(
        Stream mbpkgStream,
        string trustedPublicKeyPem,
        string publicWebOutputDir,
        string privateServerOutputDir)
    {
        ArgumentNullException.ThrowIfNull(mbpkgStream);
        ArgumentException.ThrowIfNullOrWhiteSpace(trustedPublicKeyPem);
        ArgumentException.ThrowIfNullOrWhiteSpace(publicWebOutputDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(privateServerOutputDir);

        using var archive = new ZipArchive(mbpkgStream, ZipArchiveMode.Read, leaveOpen: true);
        if (archive.Entries.Count == 0 || archive.Entries.Count > MaxEntryCount + 1)
        {
            throw new InvalidOperationException($".mbpkg 条目数量非法: {archive.Entries.Count}");
        }

        var entries = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        long totalBytes = 0;

        foreach (var entry in archive.Entries)
        {
            ValidateArchiveEntryPath(entry.FullName);
            if (entry.Length < 0 || entry.Length > MaxSingleFileBytes)
            {
                throw new InvalidOperationException($"条目声明大小越界: {entry.FullName}");
            }

            if (entries.ContainsKey(entry.FullName))
            {
                throw new InvalidOperationException($"拒绝重复的归档路径: {entry.FullName}");
            }

            using var entryStream = entry.Open();
            var bytes = ReadBoundedBytes(entryStream, MaxSingleFileBytes, entry.FullName);
            totalBytes += bytes.Length;
            if (totalBytes > MaxTotalUncompressedBytes)
            {
                throw new InvalidOperationException(".mbpkg 实际解压总字节数超过 64 MiB 安全上限");
            }

            entries[entry.FullName] = bytes;
        }

        if (!entries.TryGetValue(SignatureEntryPath, out var sigBytes))
        {
            throw new InvalidOperationException(".mbpkg 缺少 signature.json，拒绝未签名软件包");
        }

        if (!entries.TryGetValue(ManifestEntryPath, out var manifestBytes))
        {
            throw new InvalidOperationException(".mbpkg 缺少 manifest.json");
        }

        var sigDoc = JsonSerializer.Deserialize(sigBytes, MistyBerryAppSdkJsonContext.Default.MistyBerryPackageSignature)
                     ?? throw new InvalidOperationException("signature.json 反序列化失败");
        if (!string.Equals(sigDoc.Algorithm, SignatureAlgorithm, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"不支持的签名算法: {sigDoc.Algorithm}");
        }

        var expectedKeyId = PackageSigner.ComputeKeyId(trustedPublicKeyPem);
        if (!string.Equals(sigDoc.KeyId, expectedKeyId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"发布者密钥指纹不匹配: 包声明 {sigDoc.KeyId}, 期望 {expectedKeyId}");
        }

        var canonicalPayload = BuildCanonicalDigestPayload(sigDoc.Files);
        if (!PackageSigner.VerifyDetached(canonicalPayload, sigDoc.Signature, trustedPublicKeyPem))
        {
            throw new InvalidOperationException(".mbpkg 数字签名验证失败，归档可能已被篡改");
        }

        if (sigDoc.Files.Count != entries.Count - 1)
        {
            throw new InvalidOperationException(".mbpkg 存在未纳入签名保护的额外文件条目");
        }

        foreach (var digest in sigDoc.Files)
        {
            if (!entries.TryGetValue(digest.Path, out var actualBytes))
            {
                throw new InvalidOperationException($"签名清单引用的文件缺失: {digest.Path}");
            }

            var actualSha = Convert.ToHexStringLower(SHA256.HashData(actualBytes));
            if (actualBytes.Length != digest.SizeBytes ||
                !string.Equals(actualSha, digest.Sha256, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"文件摘要校验不匹配: {digest.Path}");
            }
        }

        var manifest = JsonSerializer.Deserialize(manifestBytes, MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest)
                       ?? throw new InvalidOperationException("manifest.json 反序列化失败");
        ValidateManifest(manifest);

        ValidateEntrypoints(manifest, entries);

        var fullWebOut = Path.GetFullPath(publicWebOutputDir);
        var fullServerOut = Path.GetFullPath(privateServerOutputDir);
        if (fullWebOut.StartsWith(EnsureTrailingSeparator(fullServerOut), StringComparison.Ordinal) ||
            fullServerOut.StartsWith(EnsureTrailingSeparator(fullWebOut), StringComparison.Ordinal) ||
            string.Equals(fullWebOut, fullServerOut, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("公开前端资产目录与私有后端运行目录必须物理隔离，禁止重叠");
        }

        Directory.CreateDirectory(fullWebOut);
        Directory.CreateDirectory(fullServerOut);
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(
                fullServerOut,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute);
        }

        foreach (var (entryPath, content) in entries)
        {
            if (string.Equals(entryPath, ManifestEntryPath, StringComparison.Ordinal) ||
                string.Equals(entryPath, SignatureEntryPath, StringComparison.Ordinal))
            {
                continue;
            }

            if (entryPath.StartsWith("web/", StringComparison.Ordinal))
            {
                var rel = entryPath["web/".Length..];
                WriteVerifiedFile(fullWebOut, rel, content, executable: false);
            }
            else if (entryPath.StartsWith("server/", StringComparison.Ordinal))
            {
                var rel = entryPath["server/".Length..];
                var isEntrypoint = manifest.Backend is not null &&
                                   rel.EndsWith("/" + manifest.Backend.Entrypoint, StringComparison.Ordinal);
                WriteVerifiedFile(fullServerOut, rel, content, executable: isEntrypoint);
            }
            else
            {
                throw new InvalidOperationException($"拒绝未分类的归档顶层路径: {entryPath}");
            }
        }

        return manifest;
    }

    /// <summary>
    /// 签名前及验签后检查归档中实际存在的非空入口, 防止仅凭目录或清单判定可运行
    /// </summary>
    /// <param name="manifest">已校验的清单</param>
    /// <param name="entries">按规范路径索引的文件</param>
    private static void ValidateEntrypoints(MistyBerryPackageManifest manifest, IReadOnlyDictionary<string, byte[]> entries)
    {
        if (!string.IsNullOrWhiteSpace(manifest.WebEntry) &&
            !entries.ContainsKey("web/" + manifest.WebEntry))
        {
            throw new InvalidOperationException($"缺少声明的前端入口: {manifest.WebEntry}");
        }

        if (manifest.Backend is { } backend &&
            (!entries.TryGetValue("server/linux-x64/" + backend.Entrypoint, out var executable) || executable.Length == 0))
        {
            throw new InvalidOperationException($"缺少有效的后端入口: {backend.Entrypoint}");
        }
    }

    /// <summary>
    /// 校验应用清单各必填字段与路径格式合法性
    /// </summary>
    /// <param name="manifest">待检查清单对象</param>
    public static void ValidateManifest(MistyBerryPackageManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (manifest.SchemaVersion != 1)
        {
            throw new InvalidOperationException($"不支持的 manifest schemaVersion: {manifest.SchemaVersion}");
        }

        if (string.IsNullOrWhiteSpace(manifest.Id) || !AppIdPattern.IsMatch(manifest.Id))
        {
            throw new InvalidOperationException($"应用 ID 格式非法: '{manifest.Id}'");
        }

        if (string.IsNullOrWhiteSpace(manifest.Name) || string.IsNullOrWhiteSpace(manifest.Version))
        {
            throw new InvalidOperationException("应用名称与版本号不能为空");
        }

        var headless = manifest.Headless || manifest.Backend?.Headless == true;
        if (headless && manifest.Backend is null)
        {
            throw new InvalidOperationException("无界面包必须声明后端");
        }

        if (!headless && (string.IsNullOrWhiteSpace(manifest.WebEntry) ||
            manifest.DefaultSize is null || manifest.MinSize is null))
        {
            throw new InvalidOperationException("桌面应用必须声明前端入口和窗口尺寸");
        }

        if (!string.IsNullOrWhiteSpace(manifest.WebEntry))
        {
            ValidateArchiveEntryPath("web/" + manifest.WebEntry);
        }

        if (manifest.DefaultSize is { Width: < 240 } or { Height: < 180 } ||
            manifest.MinSize is { Width: < 200 } or { Height: < 150 })
        {
            throw new InvalidOperationException("窗口尺寸约束超出合理下限");
        }

        if (manifest.Backend is not null)
        {
            if (manifest.Backend.Lifecycle is not ("on-demand" or "daemon"))
            {
                throw new InvalidOperationException($"后端生命周期模式非法: {manifest.Backend.Lifecycle}");
            }

            if (string.IsNullOrWhiteSpace(manifest.Backend.Entrypoint) ||
                manifest.Backend.Entrypoint.Contains('/', StringComparison.Ordinal) ||
                manifest.Backend.Entrypoint.Contains('\\', StringComparison.Ordinal) ||
                manifest.Backend.Entrypoint.Contains("..", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"后端可执行入口文件名非法: {manifest.Backend.Entrypoint}");
            }
        }

        if (manifest.AptDependencies is not null)
        {
            foreach (var dep in manifest.AptDependencies)
            {
                if (dep is null || string.IsNullOrWhiteSpace(dep.Package) || !AptPackagePattern.IsMatch(dep.Package))
                {
                    throw new InvalidOperationException($"APT 依赖包名格式非法: '{dep?.Package}'");
                }

                if (!string.IsNullOrWhiteSpace(dep.MinVersion) && !AptVersionPattern.IsMatch(dep.MinVersion))
                {
                    throw new InvalidOperationException($"APT 依赖最低版本号格式非法: '{dep.Package}' -> '{dep.MinVersion}'");
                }
            }
        }

        if (manifest.Widgets is not null)
        {
            var widgetIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var widget in manifest.Widgets)
            {
                if (widget is null || string.IsNullOrWhiteSpace(widget.Id) || !AppIdPattern.IsMatch(widget.Id))
                {
                    throw new InvalidOperationException($"小组件 ID 格式非法: '{widget?.Id}'");
                }

                if (!widgetIds.Add(widget.Id))
                {
                    throw new InvalidOperationException($"小组件 ID 重复: '{widget.Id}'");
                }

                if (string.IsNullOrWhiteSpace(widget.Name))
                {
                    throw new InvalidOperationException($"小组件名称不能为空: '{widget.Id}'");
                }

                ValidateWidgetSize(widget.DefaultSize, widget.Id, "defaultSize");
                if (widget.MinSize is not null)
                {
                    ValidateWidgetSize(widget.MinSize, widget.Id, "minSize");
                }

                if (widget.MaxSize is not null)
                {
                    ValidateWidgetSize(widget.MaxSize, widget.Id, "maxSize");
                }

                if (!string.IsNullOrWhiteSpace(widget.Entry))
                {
                    ValidateArchiveEntryPath("web/" + widget.Entry.TrimStart('/'));
                }
            }
        }

        if (manifest.FileHandlers is not null)
        {
            var handlerIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var handler in manifest.FileHandlers)
            {
                if (handler is null || string.IsNullOrWhiteSpace(handler.Id) || !AppIdPattern.IsMatch(handler.Id))
                {
                    throw new InvalidOperationException($"文件处理器 ID 格式非法: '{handler?.Id}'");
                }

                if (!handlerIds.Add(handler.Id))
                {
                    throw new InvalidOperationException($"文件处理器 ID 重复: '{handler.Id}'");
                }

                if (string.IsNullOrWhiteSpace(handler.Name))
                {
                    throw new InvalidOperationException($"文件处理器名称不能为空: '{handler.Id}'");
                }

                var hasExt = handler.Extensions is { Count: > 0 };
                if (!hasExt && !handler.SupportsDirectories)
                {
                    throw new InvalidOperationException($"文件处理器至少需声明 extensions 或 supportsDirectories: '{handler.Id}'");
                }

                if (handler.Extensions is not null)
                {
                    foreach (var ext in handler.Extensions)
                    {
                        if (string.IsNullOrWhiteSpace(ext) ||
                            (ext != "*" && (!ext.StartsWith('.') || ext.Length < 2 || ext.Contains('/', StringComparison.Ordinal))))
                        {
                            throw new InvalidOperationException($"文件扩展名格式非法: '{ext}'");
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// 校验桌面小组件网格尺寸是否在合法范围 1..12 内
    /// </summary>
    /// <param name="size">待校验网格尺寸</param>
    /// <param name="widgetId">所属小组件标识</param>
    /// <param name="fieldName">字段名称</param>
    private static void ValidateWidgetSize(MistyBerryWidgetSize size, string widgetId, string fieldName)
    {
        if (size.Columns < 1 || size.Columns > 12 || size.Rows < 1 || size.Rows > 12)
        {
            throw new InvalidOperationException($"小组件 '{widgetId}' 的 {fieldName} 越界 (要求 1..12)");
        }
    }

    /// <summary>
    /// 收集指定子目录下的全部普通文件并拒绝任何符号链接
    /// </summary>
    /// <param name="rootDir">打包源根目录</param>
    /// <param name="subDirName">子目录名 (web 或 server)</param>
    /// <param name="target">收集后的归档路径至内容字典</param>
    private static void CollectSubdirectoryFiles(
        string rootDir,
        string subDirName,
        SortedDictionary<string, byte[]> target)
    {
        var subRoot = Path.Combine(rootDir, subDirName);
        if (!Directory.Exists(subRoot))
        {
            throw new InvalidOperationException($"缺少必需子目录: {subDirName}");
        }

        foreach (var file in Directory.EnumerateFiles(subRoot, "*", SearchOption.AllDirectories))
        {
            var info = new FileInfo(file);
            if (info.LinkTarget is not null)
            {
                throw new InvalidOperationException($"严禁在 .mbpkg 打包源中包含符号链接: {file}");
            }

            var rel = Path.GetRelativePath(rootDir, file).Replace('\\', '/');
            ValidateArchiveEntryPath(rel);
            target[rel] = File.ReadAllBytes(file);
        }
    }

    /// <summary>
    /// 校验归档内部路径不包含父目录跳转, 反斜杠, 空段或绝对前缀
    /// </summary>
    /// <param name="entryPath">归档条目路径</param>
    private static void ValidateArchiveEntryPath(string entryPath)
    {
        if (string.IsNullOrWhiteSpace(entryPath) ||
            entryPath.StartsWith('/') ||
            entryPath.EndsWith('/') ||
            entryPath.Contains('\\', StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"归档路径格式非法: '{entryPath}'");
        }

        var segments = entryPath.Split('/');
        foreach (var seg in segments)
        {
            if (seg.Length == 0 || seg is "." or "..")
            {
                throw new InvalidOperationException($"归档路径包含越界段: '{entryPath}'");
            }
        }
    }

    /// <summary>
    /// 构造确定性排序的文件摘要文本供 ECDSA 签名与验签使用
    /// </summary>
    /// <param name="digests">文件摘要列表</param>
    /// <returns>规范化 UTF-8 字节数组</returns>
    private static byte[] BuildCanonicalDigestPayload(IReadOnlyList<MistyBerryPackageFileDigest> digests)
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
    /// 向 ZIP 归档写入单个确定性时间戳的文件条目
    /// </summary>
    /// <param name="archive">目标 ZIP 归档</param>
    /// <param name="entryPath">归档相对路径</param>
    /// <param name="content">文件字节内容</param>
    private static void WriteZipEntry(ZipArchive archive, string entryPath, byte[] content)
    {
        var entry = archive.CreateEntry(entryPath, CompressionLevel.Optimal);
        entry.LastWriteTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        using var stream = entry.Open();
        stream.Write(content);
    }

    /// <summary>
    /// 按单文件字节上限安全读取压缩条目流防止 ZIP 炸弹欺骗
    /// </summary>
    /// <param name="stream">条目解压流</param>
    /// <param name="maxBytes">最大允许字节数</param>
    /// <param name="entryName">条目名用于错误提示</param>
    /// <returns>实际读取的完整字节数组</returns>
    private static byte[] ReadBoundedBytes(Stream stream, long maxBytes, string entryName)
    {
        using var ms = new MemoryStream();
        Span<byte> buffer = stackalloc byte[8192];
        long total = 0;
        while (true)
        {
            var read = stream.Read(buffer);
            if (read == 0)
            {
                break;
            }

            total += read;
            if (total > maxBytes)
            {
                throw new InvalidOperationException($"归档条目解压实际大小超过上限 ({entryName})");
            }

            ms.Write(buffer[..read]);
        }

        return ms.ToArray();
    }

    /// <summary>
    /// 在受控输出根目录下原子写入文件并立即回读核对 SHA-256 完整性
    /// </summary>
    /// <param name="baseDir">已规范化的目标输出根目录</param>
    /// <param name="relativePath">目标相对路径</param>
    /// <param name="expectedBytes">期望字节内容</param>
    /// <param name="executable">是否赋予宿主可执行权限位</param>
    private static void WriteVerifiedFile(
        string baseDir,
        string relativePath,
        byte[] expectedBytes,
        bool executable)
    {
        var targetPath = Path.GetFullPath(Path.Combine(baseDir, relativePath));
        var prefix = EnsureTrailingSeparator(baseDir);
        if (!targetPath.StartsWith(prefix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"解包目标路径越出受控根目录: {relativePath}");
        }

        var parent = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
        }

        var tempPath = targetPath + ".tmp." + Guid.NewGuid().ToString("N");
        File.WriteAllBytes(tempPath, expectedBytes);
        if (OperatingSystem.IsLinux())
        {
            var mode = executable
                ? UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                  UnixFileMode.GroupRead | UnixFileMode.GroupExecute
                : UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead;
            File.SetUnixFileMode(tempPath, mode);
        }

        File.Move(tempPath, targetPath, overwrite: true);
        var readBack = File.ReadAllBytes(targetPath);
        if (readBack.Length != expectedBytes.Length ||
            !CryptographicOperations.FixedTimeEquals(
                SHA256.HashData(readBack),
                SHA256.HashData(expectedBytes)))
        {
            File.Delete(targetPath);
            throw new InvalidOperationException($"解包文件写后回读校验失败: {relativePath}");
        }
    }

    /// <summary>
    /// 确保目录路径末尾带有当前平台路径分隔符以防前缀碰撞绕过
    /// </summary>
    /// <param name="path">原始完整目录路径</param>
    /// <returns>带末尾分隔符的目录路径</returns>
    private static string EnsureTrailingSeparator(string path) =>
        path.EndsWith(Path.DirectorySeparatorChar)
            ? path
            : path + Path.DirectorySeparatorChar;

    /// <summary>
    /// 生成编译期应用 ID 校验正则表达式
    /// </summary>
    /// <returns>编译期生成的正则实例</returns>
    [GeneratedRegex("^[a-z][a-z0-9-]{1,47}$", RegexOptions.CultureInvariant)]
    private static partial Regex CreateAppIdRegex();

    /// <summary>
    /// 生成编译期 Debian 软件包名校验正则表达式
    /// </summary>
    /// <returns>编译期生成的正则实例</returns>
    [GeneratedRegex("^[a-z0-9][a-z0-9+.-]{1,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex CreateAptPackageRegex();

    /// <summary>
    /// 生成编译期 Debian 版本号校验正则表达式
    /// </summary>
    /// <returns>编译期生成的正则实例</returns>
    [GeneratedRegex("^[0-9][0-9A-Za-z.+:~-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex CreateAptVersionRegex();
}
