using System.Security.Cryptography;
using System.Text;
using MistyBerry.AppSdk;

namespace MistyBerry.Network.Server;

/// <summary>
/// 基于内核 SecretVault 托管根密钥为 WireGuard 私钥与预共享密钥提供 AES-256-GCM 信封加密保护
/// </summary>
internal sealed class EnvelopeVault : IDisposable
{
    /// <summary>
    /// 内核 SecretVault 中存储本服务专属 256-bit 根密钥的引用键名
    /// </summary>
    private const string MasterSecretKey = "host-network.envelope-master-key";

    /// <summary>
    /// 信封密文版本前缀, 便于未来算法平滑演进
    /// </summary>
    private const string EnvelopePrefix = "v1:";

    /// <summary>
    /// AES-256-GCM 随机 Nonce 字节长度
    /// </summary>
    private const int NonceSizeBytes = 12;

    /// <summary>
    /// AES-256-GCM 认证标签字节长度
    /// </summary>
    private const int TagSizeBytes = 16;

    /// <summary>
    /// AES-256 对称根密钥字节长度
    /// </summary>
    private const int RootKeySizeBytes = 32;

    /// <summary>
    /// 内核系统能力 SDK 客户端, 用于在 SecretVault 读取或初始化专属根密钥
    /// </summary>
    private readonly IMistyBerryKernelSdkClient _sdk;

    /// <summary>
    /// 串行化首次向内核 SecretVault 读取或创建根密钥的并发锁
    /// </summary>
    private readonly SemaphoreSlim _keyLock = new(1, 1);

    /// <summary>
    /// 进程生命周期内缓存在内存中的 32 字节根密钥, 释放时清零
    /// </summary>
    private byte[]? _cachedMasterKey;

    /// <summary>
    /// 标记当前信封加密器是否已释放
    /// </summary>
    private bool _disposed;

    /// <summary>
    /// 使用内核 SDK 客户端初始化信封加密器
    /// </summary>
    /// <param name="sdk">已注入实例身份的内核 SDK 客户端</param>
    public EnvelopeVault(IMistyBerryKernelSdkClient sdk)
    {
        ArgumentNullException.ThrowIfNull(sdk);
        _sdk = sdk;
    }

    /// <summary>
    /// 使用绑定记录上下文的 AES-256-GCM 信封加密敏感密钥明文
    /// </summary>
    /// <param name="plaintext">待加密的 Base64 私钥或预共享密钥明文</param>
    /// <param name="aadContext">绑定目标表记录与字段用途的附加认证数据</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>编码为 v1:Base64(nonce||tag||ciphertext) 的密文信封字符串</returns>
    public async Task<string> EncryptAsync(string plaintext, string aadContext, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(plaintext);
        ArgumentException.ThrowIfNullOrWhiteSpace(aadContext);

        var masterKey = await GetOrCreateMasterKeyAsync(ct).ConfigureAwait(false);
        var plainBytes = Encoding.UTF8.GetBytes(plaintext);
        var aadBytes = Encoding.UTF8.GetBytes(aadContext);
        var packed = new byte[NonceSizeBytes + TagSizeBytes + plainBytes.Length];
        var nonce = packed.AsSpan(0, NonceSizeBytes);
        var tag = packed.AsSpan(NonceSizeBytes, TagSizeBytes);
        var cipher = packed.AsSpan(NonceSizeBytes + TagSizeBytes, plainBytes.Length);

        try
        {
            RandomNumberGenerator.Fill(nonce);
            using var aes = new AesGcm(masterKey, TagSizeBytes);
            aes.Encrypt(nonce, plainBytes, cipher, tag, aadBytes);
            return EnvelopePrefix + Convert.ToBase64String(packed);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plainBytes);
        }
    }

    /// <summary>
    /// 校验附加认证数据并解密存储在私库中的 AES-256-GCM 密钥信封
    /// </summary>
    /// <param name="envelope">私库保存的 v1:Base64 信封密文</param>
    /// <param name="aadContext">加密时绑定的相同记录与字段附加认证数据</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>解密还原的原始密钥明文</returns>
    public async Task<string> DecryptAsync(string envelope, string aadContext, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(envelope);
        ArgumentException.ThrowIfNullOrWhiteSpace(aadContext);

        if (!envelope.StartsWith(EnvelopePrefix, StringComparison.Ordinal))
        {
            throw new CryptographicException("不支持的密钥信封版本格式");
        }

        byte[] packed;
        try
        {
            packed = Convert.FromBase64String(envelope[EnvelopePrefix.Length..]);
        }
        catch (FormatException ex)
        {
            throw new CryptographicException("密钥信封 Base64 编码损坏", ex);
        }

        if (packed.Length <= NonceSizeBytes + TagSizeBytes)
        {
            throw new CryptographicException("密钥信封载荷长度无效");
        }

        var masterKey = await GetOrCreateMasterKeyAsync(ct).ConfigureAwait(false);
        var aadBytes = Encoding.UTF8.GetBytes(aadContext);
        var cipherLength = packed.Length - NonceSizeBytes - TagSizeBytes;
        var plainBytes = new byte[cipherLength];

        try
        {
            var nonce = packed.AsSpan(0, NonceSizeBytes);
            var tag = packed.AsSpan(NonceSizeBytes, TagSizeBytes);
            var cipher = packed.AsSpan(NonceSizeBytes + TagSizeBytes, cipherLength);
            using var aes = new AesGcm(masterKey, TagSizeBytes);
            aes.Decrypt(nonce, cipher, tag, plainBytes, aadBytes);
            return Encoding.UTF8.GetString(plainBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plainBytes);
        }
    }

    /// <summary>
    /// 从内核 SecretVault 加载专属 256-bit 根密钥, 首次启动不存在时原子生成并写入 SecretVault
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>缓存在进程内存中的 32 字节对称根密钥</returns>
    private async Task<byte[]> GetOrCreateMasterKeyAsync(CancellationToken ct)
    {
        if (_cachedMasterKey is { Length: RootKeySizeBytes } fast)
        {
            return fast;
        }

        await _keyLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_cachedMasterKey is { Length: RootKeySizeBytes } existing)
            {
                return existing;
            }

            try
            {
                var secret = await _sdk.GetSecretAsync(MasterSecretKey, ct).ConfigureAwait(false);
                var decoded = DecodeMasterKey(secret.Plaintext);
                _cachedMasterKey = decoded;
                return decoded;
            }
            catch (MistyBerrySdkException ex) when (ex.StatusCode == StatusCodes.Status404NotFound)
            {
                // 首次启动尚未初始化专属根密钥, 生成随机 256-bit 密钥并存入 SecretVault
            }

            var generated = RandomNumberGenerator.GetBytes(RootKeySizeBytes);
            var encoded = Convert.ToBase64String(generated);
            await _sdk.PutSecretAsync(
                MasterSecretKey,
                new MistyBerrySdkSecretPutRequest(
                    "Host Network WireGuard Root Key",
                    encoded,
                    "system",
                    "AES-256-GCM envelope root key for host-network WireGuard private keys"),
                ct).ConfigureAwait(false);

            _cachedMasterKey = generated;
            return generated;
        }
        finally
        {
            _keyLock.Release();
        }
    }

    /// <summary>
    /// 解码并校验从 SecretVault 读取的 Base64 根密钥长度
    /// </summary>
    /// <param name="rawBase64">SecretVault 返回的明文编码串</param>
    /// <returns>32 字节根密钥数组</returns>
    private static byte[] DecodeMasterKey(string rawBase64)
    {
        if (string.IsNullOrWhiteSpace(rawBase64))
        {
            throw new CryptographicException("SecretVault 中的网卡管理根密钥为空");
        }

        var bytes = Convert.FromBase64String(rawBase64.Trim());
        if (bytes.Length != RootKeySizeBytes)
        {
            CryptographicOperations.ZeroMemory(bytes);
            throw new CryptographicException("SecretVault 中的网卡管理根密钥长度不是 256 位");
        }

        return bytes;
    }

    /// <summary>
    /// 清零内存缓存的根密钥并释放并发锁
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_cachedMasterKey is not null)
        {
            CryptographicOperations.ZeroMemory(_cachedMasterKey);
            _cachedMasterKey = null;
        }

        _keyLock.Dispose();
    }
}
