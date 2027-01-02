using System.Security.Cryptography;
using System.Text.Json;
using MistyBerry.Crypto;
using MistyBerry.HostBridge;
using MistyBerry.HostBridge.Tpm2;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 管理内核主密钥的加载, 可选 TPM 2.0 密封与用途隔离
/// </summary>
internal sealed class MasterKeyProvider
{
    /// <summary>
    /// 持久化 TPM 2.0 密封块的文件名
    /// </summary>
    internal const string TpmSealedFileName = "master.key.tpm.json";

    /// <summary>
    /// 持久化原始主密钥的文件名
    /// </summary>
    internal const string RawKeyFileName = "master.key";

    /// <summary>
    /// 主密钥字节长度
    /// </summary>
    private const int KeySize = 32;

    /// <summary>
    /// TPM RPC 探测与解封超时时间
    /// </summary>
    private static readonly TimeSpan TpmTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// 系统数据库目录
    /// </summary>
    private readonly string _directory;

    /// <summary>
    /// 密钥库专用加密子密钥
    /// </summary>
    internal byte[] Vault { get; }

    /// <summary>
    /// 个人存储密钥
    /// </summary>
    internal byte[] Storage { get; }

    /// <summary>
    /// 动态口令密钥
    /// </summary>
    internal byte[] Totp { get; }

    /// <summary>
    /// 一次性票据密钥
    /// </summary>
    internal byte[] Tickets { get; }

    /// <summary>
    /// 系统在线备份归档 AEAD 加密子密钥
    /// </summary>
    internal byte[] Backup { get; }

    /// <summary>
    /// 当前主密钥来源 (env, tpm2 或 file)
    /// </summary>
    internal string KeySource { get; }

    /// <summary>
    /// 当前启动是否通过硬件 TPM 2.0 解封加载主密钥
    /// </summary>
    internal bool IsTpmSealed { get; }

    /// <summary>
    /// 从环境, 可选 TPM 2.0 密封块或本机受限文件派生子密钥
    /// </summary>
    /// <param name="directory">系统数据库目录</param>
    /// <param name="hostBridge">可选的宿主机特权守护桥接客户端</param>
    internal MasterKeyProvider(string directory, IMistyBerryHostBridge? hostBridge = null)
    {
        _directory = directory;
        var (key, source, tpmSealed) = LoadMasterKey(directory, hostBridge);
        KeySource = source;
        IsTpmSealed = tpmSealed;
        try
        {
            if (key.Length != KeySize)
            {
                throw new CryptographicException("主密钥必须为 32 字节");
            }

            Vault = AesGcmEnvelope.DeriveSubkey(key, "mistyberry.secret-vault.v1");
            Storage = AesGcmEnvelope.DeriveSubkey(key, "mistyberry.desktop-storage.v1");
            Totp = AesGcmEnvelope.DeriveSubkey(key, "mistyberry.totp-secret.v1");
            Tickets = AesGcmEnvelope.DeriveSubkey(key, "mistyberry.tickets.v1");
            Backup = AesGcmEnvelope.DeriveSubkey(key, "mistyberry.system-backup.v1");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>
    /// 在检测到可用 HostAgent 与 TPM 2.0 时将现有主密钥密封保存到磁盘
    /// </summary>
    /// <param name="hostBridge">宿主机特权守护桥接客户端</param>
    /// <param name="ct">异步取消信号</param>
    /// <returns>成功写入 TPM 密封块时返回 true, 不可用时优雅返回 false</returns>
    internal async Task<bool> TrySealToTpmAsync(IMistyBerryHostBridge hostBridge, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(hostBridge);
        if (!hostBridge.IsSocketPresent)
        {
            return false;
        }

        var rawPath = Path.Combine(_directory, RawKeyFileName);
        if (!File.Exists(rawPath))
        {
            return false;
        }

        var key = LoadExistingRawFile(rawPath);
        try
        {
            if (key.Length != KeySize)
            {
                return false;
            }

            return await TrySealBytesToTpmAsync(hostBridge, key, Path.Combine(_directory, TpmSealedFileName), ct);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>
    /// 按环境变量, TPM 2.0 密封块与本地密钥文件优先级加载主密钥
    /// </summary>
    /// <param name="directory">系统数据库目录</param>
    /// <param name="hostBridge">可选的宿主机桥接客户端</param>
    /// <returns>主密钥字节, 来源标签与 TPM 解封标记</returns>
    private static (byte[] Key, string Source, bool IsTpmSealed) LoadMasterKey(
        string directory,
        IMistyBerryHostBridge? hostBridge)
    {
        var value = Environment.GetEnvironmentVariable("MISTYBERRY_MASTER_KEY");
        if (!string.IsNullOrEmpty(value))
        {
            var envKey = value.Length == 64 ? Convert.FromHexString(value) : Base64UrlCodec.Decode(value);
            return (envKey, "env", false);
        }

        var rawPath = Path.Combine(directory, RawKeyFileName);
        var sealedPath = Path.Combine(directory, TpmSealedFileName);

        if (File.Exists(sealedPath))
        {
            if (hostBridge is { IsSocketPresent: true })
            {
                var unsealed = TryUnsealFromTpmSync(hostBridge, sealedPath);
                if (unsealed is { Length: KeySize })
                {
                    return (unsealed, "tpm2", true);
                }

                if (unsealed is not null)
                {
                    CryptographicOperations.ZeroMemory(unsealed);
                }
            }

            if (File.Exists(rawPath))
            {
                return (LoadExistingRawFile(rawPath), "file", false);
            }

            throw new CryptographicException("TPM 2.0 主密钥密封块存在但当前无法解封且缺少降级密钥文件");
        }

        var existed = File.Exists(rawPath);
        var fileKey = LoadFile(rawPath);
        var sealedNow = false;
        if (!existed && hostBridge is { IsSocketPresent: true })
        {
            sealedNow = TrySealBytesToTpmSync(hostBridge, fileKey, sealedPath);
        }

        return (fileKey, sealedNow ? "tpm2" : "file", sealedNow);
    }

    /// <summary>
    /// 同步调用宿主机 TPM 2.0 解封并设置超时边界
    /// </summary>
    /// <param name="hostBridge">宿主机桥接客户端</param>
    /// <param name="sealedPath">TPM 密封块文件路径</param>
    /// <returns>解封出的主密钥字节或空值</returns>
    private static byte[]? TryUnsealFromTpmSync(IMistyBerryHostBridge hostBridge, string sealedPath)
    {
        try
        {
            return Task.Run(() => TryUnsealFromTpmAsync(hostBridge, sealedPath, CancellationToken.None))
                .GetAwaiter()
                .GetResult();
        }
        catch (Exception ex) when (ex is IOException or HostBridgeException or TimeoutException or FormatException or JsonException or CryptographicException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// 同步调用宿主机 TPM 2.0 密封主密钥并设置超时边界
    /// </summary>
    /// <param name="hostBridge">宿主机桥接客户端</param>
    /// <param name="key">待密封的 32 字节主密钥</param>
    /// <param name="sealedPath">TPM 密封块输出路径</param>
    /// <returns>成功时返回 true, 不可用或失败时返回 false</returns>
    private static bool TrySealBytesToTpmSync(IMistyBerryHostBridge hostBridge, byte[] key, string sealedPath)
    {
        try
        {
            return Task.Run(() => TrySealBytesToTpmAsync(hostBridge, key, sealedPath, CancellationToken.None))
                .GetAwaiter()
                .GetResult();
        }
        catch (Exception ex) when (ex is IOException or HostBridgeException or TimeoutException or UnauthorizedAccessException or CryptographicException)
        {
            return false;
        }
    }

    /// <summary>
    /// 通过 HostAgent 的 host.tpm.unseal 原语解封本地密封块
    /// </summary>
    /// <param name="hostBridge">宿主机桥接客户端</param>
    /// <param name="sealedPath">TPM 密封块路径</param>
    /// <param name="ct">异步取消信号</param>
    /// <returns>解封后的 32 字节主密钥或空值</returns>
    private static async Task<byte[]?> TryUnsealFromTpmAsync(
        IMistyBerryHostBridge hostBridge,
        string sealedPath,
        CancellationToken ct)
    {
        EnsureNotSymlink(sealedPath);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TpmTimeout);

        var status = await hostBridge.InvokeAsync(
            "host.tpm.status",
            "{}",
            HostBridgeJsonContext.Default.HostTpmStatusPayload,
            cts.Token);
        if (!status.Available)
        {
            return null;
        }

        var blobJson = await File.ReadAllTextAsync(sealedPath, cts.Token);
        var sealedBlob = JsonSerializer.Deserialize(blobJson, HostBridgeJsonContext.Default.HostTpmSealResult);
        if (sealedBlob is null ||
            string.IsNullOrWhiteSpace(sealedBlob.PrivateBlobBase64) ||
            string.IsNullOrWhiteSpace(sealedBlob.PublicBlobBase64))
        {
            return null;
        }

        var requestJson = JsonSerializer.Serialize(
            new HostTpmUnsealRequest(sealedBlob.PrivateBlobBase64, sealedBlob.PublicBlobBase64),
            HostBridgeJsonContext.Default.HostTpmUnsealRequest);
        var result = await hostBridge.InvokeAsync(
            "host.tpm.unseal",
            requestJson,
            HostBridgeJsonContext.Default.HostTpmUnsealResult,
            cts.Token);
        var plaintext = Convert.FromBase64String(result.PlaintextBase64);
        if (plaintext.Length != KeySize)
        {
            CryptographicOperations.ZeroMemory(plaintext);
            return null;
        }

        return plaintext;
    }

    /// <summary>
    /// 通过 HostAgent 的 host.tpm.seal 原语密封主密钥并原子写入本地文件
    /// </summary>
    /// <param name="hostBridge">宿主机桥接客户端</param>
    /// <param name="key">待密封的 32 字节主密钥</param>
    /// <param name="sealedPath">密封块目标文件路径</param>
    /// <param name="ct">异步取消信号</param>
    /// <returns>成功密封并持久化时返回 true</returns>
    private static async Task<bool> TrySealBytesToTpmAsync(
        IMistyBerryHostBridge hostBridge,
        byte[] key,
        string sealedPath,
        CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TpmTimeout);

        var status = await hostBridge.InvokeAsync(
            "host.tpm.status",
            "{}",
            HostBridgeJsonContext.Default.HostTpmStatusPayload,
            cts.Token);
        if (!status.Available)
        {
            return false;
        }

        var requestJson = JsonSerializer.Serialize(
            new HostTpmSealRequest(Convert.ToBase64String(key)),
            HostBridgeJsonContext.Default.HostTpmSealRequest);
        HostTpmSealResult? sealedResult;
        try
        {
            sealedResult = await hostBridge.InvokeAsync(
                "host.tpm.seal",
                requestJson,
                HostBridgeJsonContext.Default.HostTpmSealResult,
                cts.Token);
        }
        catch (Exception ex) when (ex is IOException or HostBridgeException or TimeoutException)
        {
            return false;
        }

        if (sealedResult is null ||
            string.IsNullOrWhiteSpace(sealedResult.PrivateBlobBase64) ||
            string.IsNullOrWhiteSpace(sealedResult.PublicBlobBase64))
        {
            return false;
        }

        var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(
            sealedResult,
            HostBridgeJsonContext.Default.HostTpmSealResult);
        WriteAtomicFile(sealedPath, jsonBytes, overwrite: true);
        return true;
    }

    /// <summary>
    /// 先同步临时文件再无覆盖发布, 并发启动时读取胜出文件
    /// </summary>
    /// <param name="path">密钥路径</param>
    /// <returns>主密钥字节</returns>
    private static byte[] LoadFile(string path)
    {
        if (!File.Exists(path))
        {
            var bytes = RandomNumberGenerator.GetBytes(KeySize);
            try
            {
                WriteAtomicFile(path, bytes, overwrite: false);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
        }

        return LoadExistingRawFile(path);
    }

    /// <summary>
    /// 校验符号链接与权限后读取已有主密钥文件
    /// </summary>
    /// <param name="path">主密钥文件路径</param>
    /// <returns>主密钥字节</returns>
    private static byte[] LoadExistingRawFile(string path)
    {
        const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        EnsureNotSymlink(path);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, mode);
        }

        return File.ReadAllBytes(path);
    }

    /// <summary>
    /// 原子同步写入受限权限文件 (0600)
    /// </summary>
    /// <param name="path">目标文件路径</param>
    /// <param name="content">写入字节内容</param>
    /// <param name="overwrite">是否允许覆盖已存在文件</param>
    private static void WriteAtomicFile(string path, ReadOnlySpan<byte> content, bool overwrite)
    {
        const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        var temp = path + "." + Path.GetRandomFileName();
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = mode;
        }

        try
        {
            using (var file = new FileStream(temp, options))
            {
                file.Write(content);
                file.Flush(true);
            }

            try
            {
                File.Move(temp, path, overwrite);
            }
            catch (IOException) when (!overwrite && File.Exists(path))
            {
                // 另一实例已完成发布
            }
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    /// <summary>
    /// 拒绝将敏感密钥文件解析为符号链接
    /// </summary>
    /// <param name="path">待检查文件路径</param>
    private static void EnsureNotSymlink(string path)
    {
        if (File.ResolveLinkTarget(path, false) != null)
        {
            throw new IOException("主密钥文件不能为符号链接");
        }
    }
}
