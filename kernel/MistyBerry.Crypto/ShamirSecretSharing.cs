using System.Security.Cryptography;

namespace MistyBerry.Crypto;

/// <summary>
/// 表示 Shamir 门限秘密分享生成的单个分片
/// </summary>
/// <param name="Index">分片索引, 取值范围 1 到 255</param>
/// <param name="Data">分片字节载荷</param>
/// <param name="Checksum">分片索引与载荷的 SHA-256 小写十六进制摘要</param>
public sealed record ShamirShare(
    byte Index,
    byte[] Data,
    string Checksum);

/// <summary>
/// 提供基于 GF(256) 的零依赖 Shamir k-of-n 秘密拆分与校验重构
/// </summary>
public static class ShamirSecretSharing
{
    /// <summary>
    /// 嵌入式秘密完整性校验摘要字节数
    /// </summary>
    private const int DigestSize = 32;

    /// <summary>
    /// GF(256) 不可约多项式系数 (x^8 + x^4 + x^3 + x + 1)
    /// </summary>
    private const int IrreduciblePolynomial = 0x11B;

    /// <summary>
    /// 计算单个分片的 SHA-256 校验摘要
    /// </summary>
    /// <param name="index">分片索引</param>
    /// <param name="data">分片载荷字节</param>
    /// <returns>小写十六进制 SHA-256 摘要</returns>
    public static string ComputeShareChecksum(byte index, ReadOnlySpan<byte> data)
    {
        var buffer = new byte[1 + data.Length];
        buffer[0] = index;
        data.CopyTo(buffer.AsSpan(1));
        return Convert.ToHexStringLower(SHA256.HashData(buffer));
    }

    /// <summary>
    /// 将秘密按 k-of-n 门限拆分为带完整性校验的 Shamir 分片
    /// </summary>
    /// <param name="secret">待拆分的原始秘密字节</param>
    /// <param name="threshold">重构所需的最小门限数 k</param>
    /// <param name="shareCount">生成的总分片数 n</param>
    /// <returns>长度为 shareCount 的分片数组</returns>
    public static ShamirShare[] Split(ReadOnlySpan<byte> secret, int threshold, int shareCount)
    {
        ArgumentOutOfRangeException.ThrowIfZero(secret.Length, nameof(secret));
        ArgumentOutOfRangeException.ThrowIfLessThan(threshold, 2, nameof(threshold));
        ArgumentOutOfRangeException.ThrowIfLessThan(shareCount, threshold, nameof(shareCount));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(shareCount, 255, nameof(shareCount));

        var payloadLength = checked(secret.Length + DigestSize);
        var payload = new byte[payloadLength];
        var shares = new byte[shareCount][];
        var coefficients = new byte[threshold];
        for (var i = 0; i < shareCount; i++)
        {
            shares[i] = new byte[payloadLength];
        }

        try
        {
            secret.CopyTo(payload);
            SHA256.HashData(secret, payload.AsSpan(secret.Length, DigestSize));

            for (var byteIndex = 0; byteIndex < payloadLength; byteIndex++)
            {
                coefficients[0] = payload[byteIndex];
                RandomNumberGenerator.Fill(coefficients.AsSpan(1));

                for (var shareIndex = 0; shareIndex < shareCount; shareIndex++)
                {
                    var x = (byte)(shareIndex + 1);
                    shares[shareIndex][byteIndex] = EvaluatePolynomial(coefficients, x);
                }
            }

            var result = new ShamirShare[shareCount];
            for (var shareIndex = 0; shareIndex < shareCount; shareIndex++)
            {
                var id = (byte)(shareIndex + 1);
                result[shareIndex] = new ShamirShare(
                    id,
                    shares[shareIndex],
                    ComputeShareChecksum(id, shares[shareIndex]));
            }

            return result;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payload);
            CryptographicOperations.ZeroMemory(coefficients);
        }
    }

    /// <summary>
    /// 通过 Lagrange 插值重构秘密并验证分片与秘密 SHA-256 校验和
    /// </summary>
    /// <param name="shares">至少两个索引互不相同的有效分片</param>
    /// <returns>通过 SHA-256 完整性校验的原始秘密字节</returns>
    public static byte[] Combine(IReadOnlyList<ShamirShare> shares)
    {
        ArgumentNullException.ThrowIfNull(shares);
        if (shares.Count < 2)
        {
            throw new CryptographicException("At least two shares are required to reconstruct the secret.");
        }

        var payloadLength = shares[0].Data?.Length ?? 0;
        if (payloadLength <= DigestSize)
        {
            throw new CryptographicException("Share payload is too short.");
        }

        var seenIndices = new HashSet<byte>(shares.Count);
        for (var i = 0; i < shares.Count; i++)
        {
            var share = shares[i];
            if (share is null || share.Index == 0)
            {
                throw new CryptographicException("Share index must be between 1 and 255.");
            }

            if (!seenIndices.Add(share.Index))
            {
                throw new CryptographicException("Duplicate share index detected.");
            }

            if (share.Data is null || share.Data.Length != payloadLength)
            {
                throw new CryptographicException("All shares must have identical payload lengths.");
            }

            if (string.IsNullOrEmpty(share.Checksum))
            {
                throw new CryptographicException("Share checksum is required.");
            }

            var expectedChecksum = ComputeShareChecksum(share.Index, share.Data);
            if (!CryptographicOperations.FixedTimeEquals(
                    System.Text.Encoding.ASCII.GetBytes(expectedChecksum),
                    System.Text.Encoding.ASCII.GetBytes(share.Checksum.ToLowerInvariant())))
            {
                throw new CryptographicException("Share checksum verification failed.");
            }
        }

        var payload = new byte[payloadLength];
        var actualDigest = new byte[DigestSize];
        var basis = ComputeLagrangeBasisAtZero(shares);
        try
        {
            for (var byteIndex = 0; byteIndex < payloadLength; byteIndex++)
            {
                byte value = 0;
                for (var i = 0; i < shares.Count; i++)
                {
                    value ^= GfMultiply(shares[i].Data[byteIndex], basis[i]);
                }

                payload[byteIndex] = value;
            }

            var secretLength = payloadLength - DigestSize;
            var secretSpan = payload.AsSpan(0, secretLength);
            var embeddedDigest = payload.AsSpan(secretLength, DigestSize);
            SHA256.HashData(secretSpan, actualDigest);
            if (!CryptographicOperations.FixedTimeEquals(actualDigest, embeddedDigest))
            {
                throw new CryptographicException("Reconstructed secret failed SHA-256 integrity verification.");
            }

            var secret = new byte[secretLength];
            secretSpan.CopyTo(secret);
            return secret;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(payload);
            CryptographicOperations.ZeroMemory(actualDigest);
            CryptographicOperations.ZeroMemory(basis);
        }
    }

    /// <summary>
    /// 使用 Horner 方法在 GF(256) 上求多项式值
    /// </summary>
    /// <param name="coefficients">从常数项到最高次项的系数</param>
    /// <param name="x">求值点</param>
    /// <returns>多项式在 x 处的结果</returns>
    private static byte EvaluatePolynomial(ReadOnlySpan<byte> coefficients, byte x)
    {
        byte result = 0;
        for (var i = coefficients.Length - 1; i >= 0; i--)
        {
            result = (byte)(GfMultiply(result, x) ^ coefficients[i]);
        }

        return result;
    }

    /// <summary>
    /// 计算 Lagrange 基函数在 x=0 处的权重
    /// </summary>
    /// <param name="shares">输入分片列表</param>
    /// <returns>各分片对应的 Lagrange 权重</returns>
    private static byte[] ComputeLagrangeBasisAtZero(IReadOnlyList<ShamirShare> shares)
    {
        var weights = new byte[shares.Count];
        for (var i = 0; i < shares.Count; i++)
        {
            byte numerator = 1;
            byte denominator = 1;
            var xi = shares[i].Index;
            for (var j = 0; j < shares.Count; j++)
            {
                if (i == j)
                {
                    continue;
                }

                var xj = shares[j].Index;
                numerator = GfMultiply(numerator, xj);
                denominator = GfMultiply(denominator, (byte)(xj ^ xi));
            }

            weights[i] = GfMultiply(numerator, GfInverse(denominator));
        }

        return weights;
    }

    /// <summary>
    /// 在 GF(256) 上执行无查表常数循环乘法
    /// </summary>
    /// <param name="left">左操作数</param>
    /// <param name="right">右操作数</param>
    /// <returns>有限域乘积</returns>
    private static byte GfMultiply(byte left, byte right)
    {
        int a = left;
        int b = right;
        int product = 0;
        for (var bit = 0; bit < 8; bit++)
        {
            var mask = -(b & 1);
            product ^= a & mask;
            b >>= 1;
            a <<= 1;
            var carry = -(a >> 8);
            a ^= IrreduciblePolynomial & carry;
        }

        return (byte)product;
    }

    /// <summary>
    /// 使用费马小定理在 GF(256) 上计算乘法逆元
    /// </summary>
    /// <param name="value">非零域元素</param>
    /// <returns>乘法逆元</returns>
    private static byte GfInverse(byte value)
    {
        if (value == 0)
        {
            throw new CryptographicException("Cannot invert zero in GF(256).");
        }

        // In GF(256), a^(254) = a^(-1) for all non-zero elements.
        byte result = 1;
        byte power = value;
        var exponent = 254;
        for (var bit = 0; bit < 8; bit++)
        {
            if ((exponent & 1) != 0)
            {
                result = GfMultiply(result, power);
            }

            power = GfMultiply(power, power);
            exponent >>= 1;
        }

        return result;
    }
}
