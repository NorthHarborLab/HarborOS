using System.Security.Cryptography;
using System.Text;

namespace MistyBerry.Crypto;

/// <summary>
/// 封装带版本和上下文认证的 AES-256-GCM 密文
/// </summary>
public static class AesGcmEnvelope
{
    /// <summary>
    /// 标识当前信封布局的版本
    /// </summary>
    private const byte Version = 0x01;

    /// <summary>
    /// 随机数的字节数
    /// </summary>
    private const int NonceSize = 12;

    /// <summary>
    /// 认证标签的字节数
    /// </summary>
    private const int TagSize = 16;

    /// <summary>
    /// 版本号, 随机数和标签占用的总字节数
    /// </summary>
    private const int HeaderSize = 1 + NonceSize + TagSize;

    /// <summary>
    /// 使用独立随机数加密明文并认证关联数据
    /// </summary>
    /// <param name="key32">三十二字节密钥</param>
    /// <param name="plaintext">待加密的明文</param>
    /// <param name="associatedData">仅参与认证的上下文</param>
    /// <returns>依次包含版本, 随机数, 标签和密文的信封</returns>
    public static byte[] Encrypt(ReadOnlySpan<byte> key32, ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> associatedData = default)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(key32.Length, 32, nameof(key32));
        byte[] envelope = new byte[checked(HeaderSize + plaintext.Length)];
        envelope[0] = Version;
        Span<byte> nonce = envelope.AsSpan(1, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using (var aes = new AesGcm(key32, TagSize))
        {
            aes.Encrypt(nonce, plaintext, envelope.AsSpan(HeaderSize), envelope.AsSpan(1 + NonceSize, TagSize), associatedData);
        }

        return envelope;
    }

    /// <summary>
    /// 校验信封版本和认证标签后返回明文
    /// </summary>
    /// <param name="key32">三十二字节密钥</param>
    /// <param name="envelope">待解密的信封</param>
    /// <param name="associatedData">加密时绑定的上下文</param>
    /// <returns>通过认证的明文</returns>
    public static byte[] Decrypt(ReadOnlySpan<byte> key32, ReadOnlySpan<byte> envelope, ReadOnlySpan<byte> associatedData = default)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(key32.Length, 32, nameof(key32));
        if (envelope.Length < HeaderSize || envelope[0] != Version)
        {
            throw new CryptographicException("Invalid envelope header.");
        }

        byte[] plaintext = new byte[envelope.Length - HeaderSize];
        using (var aes = new AesGcm(key32, TagSize))
        {
            aes.Decrypt(envelope.Slice(1, NonceSize), envelope[HeaderSize..], envelope.Slice(1 + NonceSize, TagSize), plaintext, associatedData);
        }

        return plaintext;
    }

    /// <summary>
    /// 将用途作为 HKDF 的上下文派生独立子密钥
    /// </summary>
    /// <param name="masterKey">主密钥材料</param>
    /// <param name="purpose">区分用途的字符串</param>
    /// <param name="outputBytes">子密钥的字节数</param>
    /// <returns>指定长度的子密钥</returns>
    public static byte[] DeriveSubkey(ReadOnlySpan<byte> masterKey, string purpose, int outputBytes = 32)
    {
        ArgumentOutOfRangeException.ThrowIfZero(masterKey.Length, nameof(masterKey));
        ArgumentException.ThrowIfNullOrEmpty(purpose);
        ArgumentOutOfRangeException.ThrowIfLessThan(outputBytes, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(outputBytes, 255 * 32);
        byte[] result = new byte[outputBytes];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, masterKey, result, salt: default, info: Encoding.UTF8.GetBytes(purpose));
        return result;
    }
}
