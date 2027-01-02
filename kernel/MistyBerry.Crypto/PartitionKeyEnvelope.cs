using System.Security.Cryptography;
using System.Text;

namespace MistyBerry.Crypto;

/// <summary>
/// 管理按分区隔离的随机数据密钥及主密钥信封封装, 支持单分区不可逆加密销毁
/// </summary>
public static class PartitionKeyEnvelope
{
    /// <summary>
    /// 分区数据加密密钥字节长度
    /// </summary>
    public const int KeySize = 32;

    /// <summary>
    /// 生成全新的随机 32 字节分区数据加密密钥 (DEK)
    /// </summary>
    /// <returns>32 字节随机分区密钥</returns>
    public static byte[] CreatePartitionKey() => RandomNumberGenerator.GetBytes(KeySize);

    /// <summary>
    /// 使用主密钥 (KEK) 将分区 DEK 封装为绑定分区标识和版本的 AEAD 信封
    /// </summary>
    /// <param name="masterKek32">32 字节主密钥</param>
    /// <param name="partitionId">分区唯一标识</param>
    /// <param name="partitionDek32">32 字节分区数据密钥</param>
    /// <param name="keyVersion">密钥版本号</param>
    /// <returns>可持久化的已封装分区密钥信封</returns>
    public static byte[] Wrap(
        ReadOnlySpan<byte> masterKek32,
        string partitionId,
        ReadOnlySpan<byte> partitionDek32,
        int keyVersion = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(masterKek32.Length, KeySize, nameof(masterKek32));
        ArgumentOutOfRangeException.ThrowIfNotEqual(partitionDek32.Length, KeySize, nameof(partitionDek32));
        ArgumentException.ThrowIfNullOrWhiteSpace(partitionId);
        ArgumentOutOfRangeException.ThrowIfLessThan(keyVersion, 1, nameof(keyVersion));

        var aad = BuildWrapAad(partitionId, keyVersion);
        return AesGcmEnvelope.Encrypt(masterKek32, partitionDek32, aad);
    }

    /// <summary>
    /// 使用主密钥 (KEK) 解封并验证绑定分区标识和版本的分区 DEK
    /// </summary>
    /// <param name="masterKek32">32 字节主密钥</param>
    /// <param name="partitionId">分区唯一标识</param>
    /// <param name="wrappedDek">已封装的分区密钥信封</param>
    /// <param name="keyVersion">密钥版本号</param>
    /// <returns>解封后的 32 字节分区 DEK</returns>
    public static byte[] Unwrap(
        ReadOnlySpan<byte> masterKek32,
        string partitionId,
        ReadOnlySpan<byte> wrappedDek,
        int keyVersion = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(masterKek32.Length, KeySize, nameof(masterKek32));
        ArgumentException.ThrowIfNullOrWhiteSpace(partitionId);
        ArgumentOutOfRangeException.ThrowIfLessThan(keyVersion, 1, nameof(keyVersion));

        if (wrappedDek.IsEmpty)
        {
            throw new CryptographicException("Partition key has been shredded or is missing.");
        }

        var aad = BuildWrapAad(partitionId, keyVersion);
        var dek = AesGcmEnvelope.Decrypt(masterKek32, wrappedDek, aad);
        if (dek.Length != KeySize)
        {
            CryptographicOperations.ZeroMemory(dek);
            throw new CryptographicException("Unwrapped partition key has an invalid length.");
        }

        return dek;
    }

    /// <summary>
    /// 解封分区 DEK 后加密分区明文数据并在退出前擦除内存中的明文 DEK
    /// </summary>
    /// <param name="masterKek32">32 字节主密钥</param>
    /// <param name="partitionId">分区唯一标识</param>
    /// <param name="wrappedDek">已封装的分区密钥信封</param>
    /// <param name="plaintext">待加密的明文数据</param>
    /// <param name="associatedData">可选的附加认证上下文</param>
    /// <param name="keyVersion">密钥版本号</param>
    /// <returns>使用分区 DEK 加密的 AEAD 信封</returns>
    public static byte[] Encrypt(
        ReadOnlySpan<byte> masterKek32,
        string partitionId,
        ReadOnlySpan<byte> wrappedDek,
        ReadOnlySpan<byte> plaintext,
        ReadOnlySpan<byte> associatedData = default,
        int keyVersion = 1)
    {
        var dek = Unwrap(masterKek32, partitionId, wrappedDek, keyVersion);
        try
        {
            var dataAad = BuildDataAad(partitionId, keyVersion, associatedData);
            return AesGcmEnvelope.Encrypt(dek, plaintext, dataAad);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dek);
        }
    }

    /// <summary>
    /// 解封分区 DEK 后解密并验证分区密文数据, 若密钥已销毁则永久拒绝解密
    /// </summary>
    /// <param name="masterKek32">32 字节主密钥</param>
    /// <param name="partitionId">分区唯一标识</param>
    /// <param name="wrappedDek">已封装的分区密钥信封</param>
    /// <param name="ciphertext">待解密的密文信封</param>
    /// <param name="associatedData">可选的附加认证上下文</param>
    /// <param name="keyVersion">密钥版本号</param>
    /// <returns>通过认证的明文数据</returns>
    public static byte[] Decrypt(
        ReadOnlySpan<byte> masterKek32,
        string partitionId,
        ReadOnlySpan<byte> wrappedDek,
        ReadOnlySpan<byte> ciphertext,
        ReadOnlySpan<byte> associatedData = default,
        int keyVersion = 1)
    {
        var dek = Unwrap(masterKek32, partitionId, wrappedDek, keyVersion);
        try
        {
            var dataAad = BuildDataAad(partitionId, keyVersion, associatedData);
            return AesGcmEnvelope.Decrypt(dek, ciphertext, dataAad);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(dek);
        }
    }

    /// <summary>
    /// 构造封装分区 DEK 时使用的附加认证数据
    /// </summary>
    /// <param name="partitionId">分区唯一标识</param>
    /// <param name="keyVersion">密钥版本号</param>
    /// <returns>UTF-8 编码的附加认证字节</returns>
    private static byte[] BuildWrapAad(string partitionId, int keyVersion) =>
        Encoding.UTF8.GetBytes($"mistyberry.partition-dek.v{keyVersion}:{partitionId}");

    /// <summary>
    /// 构造加解密分区数据时使用的附加认证数据
    /// </summary>
    /// <param name="partitionId">分区唯一标识</param>
    /// <param name="keyVersion">密钥版本号</param>
    /// <param name="associatedData">调用方提供的附加认证数据</param>
    /// <returns>组合后的附加认证字节</returns>
    private static byte[] BuildDataAad(string partitionId, int keyVersion, ReadOnlySpan<byte> associatedData)
    {
        var prefix = Encoding.UTF8.GetBytes($"mistyberry.partition-data.v{keyVersion}:{partitionId}:");
        var combined = new byte[prefix.Length + associatedData.Length];
        prefix.CopyTo(combined);
        associatedData.CopyTo(combined.AsSpan(prefix.Length));
        return combined;
    }
}
