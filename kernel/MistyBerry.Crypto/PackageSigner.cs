using System.Security.Cryptography;

namespace MistyBerry.Crypto;

/// <summary>
/// 使用 P-256 密钥生成和校验软件包分离签名
/// </summary>
public static class PackageSigner
{
    /// <summary>
    /// 生成软件包签名密钥对
    /// </summary>
    /// <returns>公钥和未加密的私钥文本</returns>
    public static (string PublicKeyPem, string PrivateKeyPem) GenerateKeyPair()
    {
        using (var key = ECDsa.Create(ECCurve.NamedCurves.nistP256))
        {
            return (key.ExportSubjectPublicKeyInfoPem(), key.ExportPkcs8PrivateKeyPem());
        }
    }

    /// <summary>
    /// 对规范公钥结构计算短指纹
    /// </summary>
    /// <param name="publicKeyPem">签名公钥文本</param>
    /// <returns>摘要前八字节的小写十六进制表示</returns>
    public static string ComputeKeyId(string publicKeyPem)
    {
        using (var key = ECDsa.Create())
        {
            ImportKey(key, publicKeyPem);
            byte[] digest = SHA256.HashData(key.ExportSubjectPublicKeyInfo());
            return Convert.ToHexStringLower(digest.AsSpan(0, 8));
        }
    }

    /// <summary>
    /// 对原始软件包数据计算分离签名
    /// </summary>
    /// <param name="data">待签名数据</param>
    /// <param name="privateKeyPem">签名私钥文本</param>
    /// <returns>采用 Base64Url 编码的 DER 签名</returns>
    public static string SignDetached(ReadOnlySpan<byte> data, string privateKeyPem)
    {
        using (var key = ECDsa.Create())
        {
            ImportKey(key, privateKeyPem);
            return Base64UrlCodec.Encode(key.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));
        }
    }

    /// <summary>
    /// 校验软件包内容与分离签名是否匹配
    /// </summary>
    /// <param name="data">待验证数据</param>
    /// <param name="base64UrlSignature">签名文本</param>
    /// <param name="publicKeyPem">可信公钥文本</param>
    /// <returns>签名有效时返回真</returns>
    public static bool VerifyDetached(ReadOnlySpan<byte> data, string base64UrlSignature, string publicKeyPem)
    {
        try
        {
            byte[] signature = Base64UrlCodec.Decode(base64UrlSignature);
            using (var key = ECDsa.Create())
            {
                ImportKey(key, publicKeyPem);
                return key.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
            }
        }
        catch (Exception error) when (error is FormatException or ArgumentException or CryptographicException)
        {
            return false;
        }
    }

    /// <summary>
    /// 导入密钥并核对命名曲线标识
    /// </summary>
    /// <param name="key">接收密钥的算法实例</param>
    /// <param name="pem">待导入的密钥文本</param>
    private static void ImportKey(ECDsa key, string pem)
    {
        key.ImportFromPem(pem);
        if (key.ExportParameters(false).Curve.Oid.Value != ECCurve.NamedCurves.nistP256.Oid.Value)
        {
            throw new CryptographicException("Expected a P-256 key.");
        }
    }

    /// <summary>
    /// 为软件源的原始索引字节添加独立的签名用途前缀
    /// </summary>
    /// <param name="index">索引文件原始字节</param>
    /// <returns>用于签名或验签的数据</returns>
    public static byte[] RepositoryPayload(ReadOnlySpan<byte> index) => [.. "MistyBerry.Repository.v1\n"u8, .. index];
}
