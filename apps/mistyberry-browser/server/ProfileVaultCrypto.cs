using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using MistyBerry.AppSdk;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 使用内核密钥库托管的主密钥与账号级 HKDF 派生密钥对浏览器个人会话仓执行 AES-256-GCM 认证加密封存与解封
/// </summary>
public static class ProfileVaultCrypto
{
    /// <summary>
    /// 存放在 MistyBerry.Kernel SecretVault 中的会话仓主密钥键名
    /// </summary>
    public const string SecretVaultMasterKeyName = "mistyberry-browser-vault-master-key-v1";

    /// <summary>
    /// 封存文件固定 4 字节魔数头 ("HBV1")
    /// </summary>
    private static readonly byte[] VaultMagic = "HBV1"u8.ToArray();

    /// <summary>
    /// AES-256-GCM 随机 Nonce 字节长度 (96-bit)
    /// </summary>
    private const int NonceSizeBytes = 12;

    /// <summary>
    /// AES-256-GCM 认证标签字节长度 (128-bit)
    /// </summary>
    private const int TagSizeBytes = 16;

    /// <summary>
    /// 单个会话仓未压缩归档允许封存的最大字节总量 (128 MiB), 防止缓存膨胀耗尽内存
    /// </summary>
    private const long MaxUncompressedVaultBytes = 128L * 1024 * 1024;

    /// <summary>
    /// 封存浏览器配置目录时跳过的瞬态缓存与进程单实例锁目录或文件集合
    /// </summary>
    private static readonly HashSet<string> ExcludedTopEntries = new(StringComparer.OrdinalIgnoreCase)
    {
        "SingletonLock",
        "SingletonSocket",
        "SingletonCookie",
        "RunningChromeVersion",
        "BrowserMetrics",
        "Crashpad",
        "GrShaderCache",
        "GraphiteDawnCache",
        "ShaderCache",
    };

    /// <summary>
    /// 封存 Default 子配置目录时跳过的大体积瞬态缓存子目录集合
    /// </summary>
    private static readonly HashSet<string> ExcludedSubDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "Cache",
        "Code Cache",
        "GPUCache",
        "DawnWebGPUCache",
        "DawnGraphiteCache",
        "Service Worker",
        "blob_storage",
    };

    /// <summary>
    /// 从内核密钥库读取 256 位主密钥, 仅首次封存允许创建, 已有无效密钥不得覆盖
    /// </summary>
    /// <param name="sdk">内核 SDK 客户端</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <param name="allowCreate">没有历史密文且密钥确实不存在时允许初始化</param>
    /// <returns>长度为 32 字节的主密钥副本</returns>
    /// <exception cref="BrowserApiException">主密钥缺失或无法解码时拒绝恢复会话仓</exception>
    public static async Task<byte[]> GetOrCreateMasterKeyAsync(
        IMistyBerryKernelSdkClient sdk,
        CancellationToken cancellationToken = default,
        bool allowCreate = true)
    {
        ArgumentNullException.ThrowIfNull(sdk);
        try
        {
            var existing = await sdk.GetSecretAsync(SecretVaultMasterKeyName, cancellationToken).ConfigureAwait(false);
            var decoded = new byte[32];
            if (Convert.TryFromBase64String(existing.Plaintext, decoded, out var written) && written == decoded.Length)
            {
                return decoded;
            }
            CryptographicOperations.ZeroMemory(decoded);
            throw new BrowserApiException(503, "vault_key_invalid", "会话仓主密钥无效", "Invalid profile vault key");
        }
        catch (MistyBerrySdkException ex) when (ex.StatusCode == 404)
        {
            if (!allowCreate)
            {
                throw new BrowserApiException(503, "vault_key_missing", "缺少会话仓主密钥", "Profile vault key is missing");
            }
        }

        var generated = RandomNumberGenerator.GetBytes(32);
        try
        {
            await sdk.PutSecretAsync(SecretVaultMasterKeyName,
                new MistyBerrySdkSecretPutRequest(Name: "MistyBerry Browser profile vault", Plaintext: Convert.ToBase64String(generated)),
                cancellationToken).ConfigureAwait(false);
            return generated;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(generated);
            throw;
        }
    }

    /// <summary>
    /// 将沙箱退出后的浏览器个人仓目录打包压缩并按 (accountId, profileId) 绑定 AAD 加密写入目标封存文件
    /// </summary>
    /// <param name="sourceProfileDirectory">待封存的浏览器用户数据目录</param>
    /// <param name="destinationVaultFile">输出的加密封存文件路径</param>
    /// <param name="masterKey">长度为 32 字节的主密钥</param>
    /// <param name="accountId">拥有该会话仓的 OS 账号标识</param>
    /// <param name="profileId">会话仓唯一标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>封存完成任务</returns>
    public static async Task SealDirectoryToFileAsync(
        string sourceProfileDirectory,
        string destinationVaultFile,
        ReadOnlyMemory<byte> masterKey,
        long accountId,
        string profileId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceProfileDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationVaultFile);
        ArgumentException.ThrowIfNullOrWhiteSpace(profileId);
        ValidateKeyAndAccount(masterKey.Span, accountId);

        var fullSource = Path.GetFullPath(sourceProfileDirectory);
        if (!Directory.Exists(fullSource) || new DirectoryInfo(fullSource).LinkTarget is not null)
        {
            throw new InvalidDataException("会话仓根目录不可用或已被替换");
        }

        byte[] compressedArchive;
        using (var rawCompressed = new MemoryStream())
        {
            await using (var gzip = new GZipStream(rawCompressed, CompressionLevel.Fastest, leaveOpen: true))
            {
                await WriteDirectoryArchiveAsync(fullSource, gzip, cancellationToken).ConfigureAwait(false);
            }

            compressedArchive = rawCompressed.ToArray();
        }

        var subkey = DeriveScopedKey(masterKey.Span, accountId, profileId);
        var aad = BuildAssociatedData(accountId, profileId);
        var nonce = RandomNumberGenerator.GetBytes(NonceSizeBytes);
        var tag = new byte[TagSizeBytes];
        var ciphertext = new byte[compressedArchive.Length];

        try
        {
            using var aes = new AesGcm(subkey, TagSizeBytes);
            aes.Encrypt(nonce, compressedArchive, ciphertext, tag, aad);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(subkey);
            CryptographicOperations.ZeroMemory(compressedArchive);
        }

        var fullDest = Path.GetFullPath(destinationVaultFile);
        var destDir = Path.GetDirectoryName(fullDest);
        if (!string.IsNullOrEmpty(destDir))
        {
            Directory.CreateDirectory(destDir);
        }

        var tempFile = fullDest + ".tmp-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
        await using (var outStream = new FileStream(tempFile, FileMode.CreateNew, FileAccess.Write, FileShare.None, 32768, useAsync: true))
        {
            await outStream.WriteAsync(VaultMagic, cancellationToken).ConfigureAwait(false);
            await outStream.WriteAsync(nonce, cancellationToken).ConfigureAwait(false);
            await outStream.WriteAsync(tag, cancellationToken).ConfigureAwait(false);
            await outStream.WriteAsync(ciphertext, cancellationToken).ConfigureAwait(false);
            await outStream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(tempFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        File.Move(tempFile, fullDest, overwrite: true);
    }

    /// <summary>
    /// 验证账号与会话仓身份绑定标签后解密封存文件并安全解包至沙箱挂载目录
    /// </summary>
    /// <param name="sourceVaultFile">加密封存文件路径</param>
    /// <param name="targetProfileDirectory">沙箱桥接目录内的浏览器配置目标路径</param>
    /// <param name="masterKey">长度为 32 字节的主密钥</param>
    /// <param name="accountId">当前在途 OS 账号标识 (跨账号解封将触发 GCM 认证失败)</param>
    /// <param name="profileId">目标会话仓标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>解封完成任务</returns>
    public static async Task UnsealFileToDirectoryAsync(
        string sourceVaultFile,
        string targetProfileDirectory,
        ReadOnlyMemory<byte> masterKey,
        long accountId,
        string profileId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceVaultFile);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetProfileDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(profileId);
        ValidateKeyAndAccount(masterKey.Span, accountId);

        var fullVault = Path.GetFullPath(sourceVaultFile);
        var rawBytes = await File.ReadAllBytesAsync(fullVault, cancellationToken).ConfigureAwait(false);
        var headerLen = VaultMagic.Length + NonceSizeBytes + TagSizeBytes;
        if (rawBytes.Length < headerLen ||
            !rawBytes.AsSpan(0, VaultMagic.Length).SequenceEqual(VaultMagic))
        {
            throw new InvalidDataException("加密会话仓归档格式头无效");
        }

        var nonce = rawBytes.AsSpan(VaultMagic.Length, NonceSizeBytes).ToArray();
        var tag = rawBytes.AsSpan(VaultMagic.Length + NonceSizeBytes, TagSizeBytes).ToArray();
        var ciphertext = rawBytes.AsSpan(headerLen).ToArray();
        var plaintext = new byte[ciphertext.Length];

        var subkey = DeriveScopedKey(masterKey.Span, accountId, profileId);
        var aad = BuildAssociatedData(accountId, profileId);
        try
        {
            using var aes = new AesGcm(subkey, TagSizeBytes);
            aes.Decrypt(nonce, ciphertext, tag, plaintext, aad);

            var fullTarget = Path.GetFullPath(targetProfileDirectory);
            Directory.CreateDirectory(fullTarget);
            using var compressedStream = new MemoryStream(plaintext, writable: false);
            await using var gzip = new GZipStream(compressedStream, CompressionMode.Decompress);
            await ExtractDirectoryArchiveAsync(gzip, fullTarget, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(subkey);
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    /// <summary>
    /// 校验主密钥长度与正数账号 ID
    /// </summary>
    /// <param name="masterKey">主密钥字节切片</param>
    /// <param name="accountId">账号 ID</param>
    private static void ValidateKeyAndAccount(ReadOnlySpan<byte> masterKey, long accountId)
    {
        if (masterKey.Length != 32)
        {
            throw new ArgumentException("会话仓主密钥必须为 32 字节 (256 位)", nameof(masterKey));
        }

        if (accountId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(accountId), "会话仓绑定账号 ID 必须大于零");
        }
    }

    /// <summary>
    /// 使用 HKDF-SHA256 从主密钥派生严格绑定单一账号与单一会话仓的 32 字节子密钥
    /// </summary>
    /// <param name="masterKey">主密钥</param>
    /// <param name="accountId">账号 ID</param>
    /// <param name="profileId">会话仓标识</param>
    /// <returns>派生的 32 字节 AES-256 子密钥</returns>
    private static byte[] DeriveScopedKey(ReadOnlySpan<byte> masterKey, long accountId, string profileId)
    {
        var salt = Encoding.UTF8.GetBytes(profileId);
        var info = Encoding.UTF8.GetBytes($"mistyberry-browser-vault-key-v1:{accountId}");
        var derived = new byte[32];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, masterKey, derived, salt, info);
        return derived;
    }

    /// <summary>
    /// 构造绑定版本号, 账号 ID 与会话仓标识的 AES-GCM 附加认证数据
    /// </summary>
    /// <param name="accountId">账号 ID</param>
    /// <param name="profileId">会话仓标识</param>
    /// <returns>UTF-8 编码的 AAD 字节数组</returns>
    private static byte[] BuildAssociatedData(long accountId, string profileId) =>
        Encoding.UTF8.GetBytes($"mistyberry-browser-vault-aad|v1|{accountId}|{profileId}");

    /// <summary>
    /// 递归遍历浏览器配置目录并将非缓存普通文件写入确定性二进制流
    /// </summary>
    /// <param name="rootDir">源配置根目录</param>
    /// <param name="output">压缩输出流</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>写入完成任务</returns>
    private static async Task WriteDirectoryArchiveAsync(
        string rootDir,
        Stream output,
        CancellationToken cancellationToken)
    {
        var files = new List<(string RelPath, string FullPath)>();
        CollectSafeFilesRecursive(rootDir, rootDir, isTopLevel: true, files);
        files.Sort(static (a, b) => string.CompareOrdinal(a.RelPath, b.RelPath));

        var countBuf = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(countBuf, files.Count);
        await output.WriteAsync(countBuf, cancellationToken).ConfigureAwait(false);

        long totalBytes = 0;
        var lenBuf = new byte[8];
        foreach (var (relPath, fullPath) in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var content = await File.ReadAllBytesAsync(fullPath, cancellationToken).ConfigureAwait(false);
            totalBytes += content.Length;
            if (totalBytes > MaxUncompressedVaultBytes)
            {
                throw new InvalidOperationException("会话仓持久化数据超出 128 MiB 安全封存配额");
            }

            var pathBytes = Encoding.UTF8.GetBytes(relPath);
            BinaryPrimitives.WriteInt32LittleEndian(countBuf, pathBytes.Length);
            await output.WriteAsync(countBuf, cancellationToken).ConfigureAwait(false);
            await output.WriteAsync(pathBytes, cancellationToken).ConfigureAwait(false);

            BinaryPrimitives.WriteInt64LittleEndian(lenBuf, content.Length);
            await output.WriteAsync(lenBuf, cancellationToken).ConfigureAwait(false);
            await output.WriteAsync(content, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 递归收集配置目录内非符号链接的普通文件并跳过瞬态锁与大体积缓存目录
    /// </summary>
    /// <param name="rootDir">配置根目录</param>
    /// <param name="currentDir">当前扫描子目录</param>
    /// <param name="isTopLevel">是否处于顶层目录</param>
    /// <param name="collected">收集到的相对路径与绝对路径对</param>
    private static void CollectSafeFilesRecursive(
        string rootDir,
        string currentDir,
        bool isTopLevel,
        List<(string RelPath, string FullPath)> collected)
    {
        foreach (var subDir in Directory.EnumerateDirectories(currentDir))
        {
            var dirInfo = new DirectoryInfo(subDir);
            if (dirInfo.LinkTarget is not null)
            {
                continue;
            }

            if (isTopLevel && ExcludedTopEntries.Contains(dirInfo.Name))
            {
                continue;
            }

            if (ExcludedSubDirectories.Contains(dirInfo.Name))
            {
                continue;
            }

            CollectSafeFilesRecursive(rootDir, subDir, isTopLevel: false, collected);
        }

        foreach (var file in Directory.EnumerateFiles(currentDir))
        {
            var info = new FileInfo(file);
            if (info.LinkTarget is not null)
            {
                continue;
            }

            if (isTopLevel && ExcludedTopEntries.Contains(info.Name))
            {
                continue;
            }

            var rel = Path.GetRelativePath(rootDir, file).Replace('\\', '/');
            collected.Add((rel, file));
        }
    }

    /// <summary>
    /// 从解密后的归档流校验路径穿越边界并逐个还原文件至目标目录
    /// </summary>
    /// <param name="input">解压输入流</param>
    /// <param name="targetRoot">目标配置根目录</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>解包完成任务</returns>
    private static async Task ExtractDirectoryArchiveAsync(
        Stream input,
        string targetRoot,
        CancellationToken cancellationToken)
    {
        var fullRoot = Path.GetFullPath(targetRoot);
        var rootPrefix = fullRoot.EndsWith(Path.DirectorySeparatorChar)
            ? fullRoot
            : fullRoot + Path.DirectorySeparatorChar;

        var intBuf = new byte[4];
        var longBuf = new byte[8];
        await ReadExactAsync(input, intBuf, cancellationToken).ConfigureAwait(false);
        var entryCount = BinaryPrimitives.ReadInt32LittleEndian(intBuf);
        if (entryCount is < 0 or > 20000)
        {
            throw new InvalidDataException("加密会话仓内文件条目数量异常");
        }

        long totalBytes = 0;
        for (var i = 0; i < entryCount; i++)
        {
            await ReadExactAsync(input, intBuf, cancellationToken).ConfigureAwait(false);
            var pathLen = BinaryPrimitives.ReadInt32LittleEndian(intBuf);
            if (pathLen is <= 0 or > 2048)
            {
                throw new InvalidDataException("归档成员相对路径长度越界");
            }

            var pathBytes = new byte[pathLen];
            await ReadExactAsync(input, pathBytes, cancellationToken).ConfigureAwait(false);
            var relPath = Encoding.UTF8.GetString(pathBytes);
            if (relPath.StartsWith('/') ||
                relPath.Contains('\\', StringComparison.Ordinal) ||
                relPath.Contains('\0', StringComparison.Ordinal) ||
                relPath.Split('/').Any(static seg => seg is "" or "." or ".."))
            {
                throw new InvalidDataException($"拒绝不安全的归档成员路径: {relPath}");
            }

            var destPath = Path.GetFullPath(Path.Combine(fullRoot, relPath));
            if (!destPath.StartsWith(rootPrefix, StringComparison.Ordinal))
            {
                throw new InvalidDataException("拒绝越出配置根目录的归档路径");
            }

            await ReadExactAsync(input, longBuf, cancellationToken).ConfigureAwait(false);
            var contentLen = BinaryPrimitives.ReadInt64LittleEndian(longBuf);
            if (contentLen < 0 || contentLen > MaxUncompressedVaultBytes)
            {
                throw new InvalidDataException("单个归档文件长度超出安全上限");
            }

            totalBytes += contentLen;
            if (totalBytes > MaxUncompressedVaultBytes)
            {
                throw new InvalidDataException("会话仓解封总字节数超出 128 MiB 上限");
            }

            var content = new byte[(int)contentLen];
            await ReadExactAsync(input, content, cancellationToken).ConfigureAwait(false);

            var parentDir = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }

            await File.WriteAllBytesAsync(destPath, content, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 从流中精确填满指定缓冲区, 提前遇到 EOF 时抛出数据损坏异常
    /// </summary>
    /// <param name="stream">输入流</param>
    /// <param name="buffer">待填满的目标缓冲区</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>读取完成任务</returns>
    private static async Task ReadExactAsync(Stream stream, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer[offset..], cancellationToken).ConfigureAwait(false);
            if (read <= 0)
            {
                throw new InvalidDataException("加密归档流意外提前结束");
            }

            offset += read;
        }
    }
}
