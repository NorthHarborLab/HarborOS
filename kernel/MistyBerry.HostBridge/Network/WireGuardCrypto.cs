using System.Security.Cryptography;

namespace MistyBerry.HostBridge.Network;

/// <summary>
/// 提供纯 C# 零外部依赖的 RFC 7748 X25519 恒定时间标量乘法与 WireGuard Base64 密钥生成推导能力
/// </summary>
public static class WireGuardCrypto
{
    /// <summary>
    /// 定义 WireGuard X25519 私钥, 公钥及预共享对称密钥的原始字节长度常量 32 字节
    /// </summary>
    public const int KeySizeBytes = 32;

    /// <summary>
    /// 定义 32 字节密钥经标准 Base64 编码后的固定字符长度常量 44 字符
    /// </summary>
    public const int Base64KeyLength = 44;

    /// <summary>
    /// 生成全新 X25519 密钥对及随机预共享密钥, 或由传入的已有私钥纯内存推导对应公钥
    /// </summary>
    /// <param name="existingPrivateKeyBase64">可选已有 32 字节 Base64 X25519 私钥</param>
    /// <returns>包含私钥, 推导公钥及全新预共享密钥的 WireGuard 密钥组</returns>
    public static HostWireGuardKeyPair GenerateOrDeriveKeyPair(string? existingPrivateKeyBase64 = null)
    {
        Span<byte> privateBytes = stackalloc byte[KeySizeBytes];
        Span<byte> publicBytes = stackalloc byte[KeySizeBytes];
        Span<byte> pskBytes = stackalloc byte[KeySizeBytes];

        try
        {
            string privateKeyBase64;
            if (!string.IsNullOrWhiteSpace(existingPrivateKeyBase64))
            {
                var trimmed = existingPrivateKeyBase64.Trim();
                if (!TryDecodeKey(trimmed, privateBytes))
                {
                    throw new HostBridgeException(
                        400,
                        "invalid_wireguard_private_key",
                        "WireGuard 私钥必须为合法的 32 字节 Base64 编码字符串");
                }

                privateKeyBase64 = trimmed;
            }
            else
            {
                RandomNumberGenerator.Fill(privateBytes);
                ClampScalar(privateBytes);
                privateKeyBase64 = Convert.ToBase64String(privateBytes);
            }

            ScalarMultBase(publicBytes, privateBytes);
            RandomNumberGenerator.Fill(pskBytes);

            return new HostWireGuardKeyPair(
                PrivateKey: privateKeyBase64,
                PublicKey: Convert.ToBase64String(publicBytes),
                PresharedKey: Convert.ToBase64String(pskBytes));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(privateBytes);
            CryptographicOperations.ZeroMemory(pskBytes);
        }
    }

    /// <summary>
    /// 由给定的 32 字节 Base64 X25519 私钥纯内存推导对应的 Base64 X25519 公钥
    /// </summary>
    /// <param name="privateKeyBase64">32 字节 Base64 X25519 私钥</param>
    /// <returns>32 字节 Base64 X25519 公钥</returns>
    public static string DerivePublicKey(string privateKeyBase64)
    {
        if (string.IsNullOrWhiteSpace(privateKeyBase64))
        {
            throw new HostBridgeException(400, "invalid_wireguard_private_key", "WireGuard 私钥不能为空");
        }

        Span<byte> privateBytes = stackalloc byte[KeySizeBytes];
        Span<byte> publicBytes = stackalloc byte[KeySizeBytes];
        try
        {
            if (!TryDecodeKey(privateKeyBase64.Trim(), privateBytes))
            {
                throw new HostBridgeException(
                    400,
                    "invalid_wireguard_private_key",
                    "WireGuard 私钥必须为合法的 32 字节 Base64 编码字符串");
            }

            ScalarMultBase(publicBytes, privateBytes);
            return Convert.ToBase64String(publicBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(privateBytes);
        }
    }

    /// <summary>
    /// 严格校验字符串是否为标准 44 字符且解码后恰好为 32 字节的 WireGuard Base64 密钥
    /// </summary>
    /// <param name="keyBase64">待校验的 Base64 密钥文本</param>
    /// <returns>满足 WireGuard 32 字节密钥格式时返回 true, 否则返回 false</returns>
    public static bool IsValidBase64Key(string? keyBase64)
    {
        if (string.IsNullOrWhiteSpace(keyBase64))
        {
            return false;
        }

        Span<byte> scratch = stackalloc byte[KeySizeBytes];
        try
        {
            return TryDecodeKey(keyBase64.Trim(), scratch);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(scratch);
        }
    }

    /// <summary>
    /// 执行 RFC 7748 X25519 任意基点标量乘法 X25519(scalar, point)
    /// </summary>
    /// <param name="output">32 字节计算结果输出缓冲区</param>
    /// <param name="scalar">32 字节输入私钥标量</param>
    /// <param name="point">32 字节小端序输入曲线点 u 坐标</param>
    public static void ScalarMult(Span<byte> output, ReadOnlySpan<byte> scalar, ReadOnlySpan<byte> point)
    {
        if (output.Length != KeySizeBytes || scalar.Length != KeySizeBytes || point.Length != KeySizeBytes)
        {
            throw new ArgumentException("X25519 buffers must be exactly 32 bytes");
        }

        Span<byte> z = stackalloc byte[KeySizeBytes];
        scalar.CopyTo(z);
        ClampScalar(z);

        try
        {
            Span<long> x = stackalloc long[16];
            Span<long> a = stackalloc long[16];
            Span<long> b = stackalloc long[16];
            Span<long> c = stackalloc long[16];
            Span<long> d = stackalloc long[16];
            Span<long> a24 = stackalloc long[16];

            Span<long> tmpA = stackalloc long[16];
            Span<long> tmpB = stackalloc long[16];
            Span<long> tmpC = stackalloc long[16];
            Span<long> tmpD = stackalloc long[16];
            Span<long> tmpDA = stackalloc long[16];
            Span<long> tmpCB = stackalloc long[16];
            Span<long> tmpSum = stackalloc long[16];
            Span<long> tmpDiff = stackalloc long[16];
            Span<long> tmpDiffSq = stackalloc long[16];
            Span<long> tmpAA = stackalloc long[16];
            Span<long> tmpBB = stackalloc long[16];
            Span<long> tmpE = stackalloc long[16];
            Span<long> tmpA24E = stackalloc long[16];
            Span<long> tmpInner = stackalloc long[16];

            Unpack25519(x, point);
            a.Clear();
            a[0] = 1;
            x.CopyTo(b);
            c.Clear();
            d.Clear();
            d[0] = 1;

            // Curve25519 常数 a24 = (486662 - 2) / 4 = 121665 = 0x1db41
            a24.Clear();
            a24[0] = 0xdb41;
            a24[1] = 1;

            var prevBit = 0L;
            for (var i = 254; i >= 0; i--)
            {
                var bit = (long)((z[i >> 3] >> (i & 7)) & 1);
                var swap = bit ^ prevBit;
                prevBit = bit;
                ConditionalSwap(a, b, swap);
                ConditionalSwap(c, d, swap);

                FieldAdd(tmpA, a, c);
                FieldSub(tmpB, a, c);
                FieldAdd(tmpC, b, d);
                FieldSub(tmpD, b, d);
                FieldMul(tmpDA, tmpD, tmpA);
                FieldMul(tmpCB, tmpC, tmpB);
                FieldAdd(tmpSum, tmpDA, tmpCB);
                FieldSub(tmpDiff, tmpDA, tmpCB);
                FieldSquare(b, tmpSum);
                FieldSquare(tmpDiffSq, tmpDiff);
                FieldMul(d, x, tmpDiffSq);
                FieldSquare(tmpAA, tmpA);
                FieldSquare(tmpBB, tmpB);
                FieldSub(tmpE, tmpAA, tmpBB);
                FieldMul(a, tmpAA, tmpBB);
                FieldMul(tmpA24E, a24, tmpE);
                FieldAdd(tmpInner, tmpAA, tmpA24E);
                FieldMul(c, tmpE, tmpInner);
            }

            ConditionalSwap(a, b, prevBit);
            ConditionalSwap(c, d, prevBit);

            FieldInvert(c, c);
            FieldMul(a, a, c);
            Pack25519(output, a);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(z);
        }
    }

    /// <summary>
    /// 使用 Curve25519 标准基点 u = 9 计算标量对应的 X25519 公钥
    /// </summary>
    /// <param name="publicKey">32 字节公钥输出缓冲区</param>
    /// <param name="privateKey">32 字节私钥输入缓冲区</param>
    private static void ScalarMultBase(Span<byte> publicKey, ReadOnlySpan<byte> privateKey)
    {
        Span<byte> basePoint = stackalloc byte[KeySizeBytes];
        basePoint.Clear();
        basePoint[0] = 9;
        ScalarMult(publicKey, privateKey, basePoint);
    }

    /// <summary>
    /// 按 RFC 7748 第 5 节规范对 32 字节 X25519 私钥标量执行位掩码钳位
    /// </summary>
    /// <param name="scalar">待原地钳位的 32 字节标量</param>
    private static void ClampScalar(Span<byte> scalar)
    {
        scalar[0] &= 248;
        scalar[31] &= 127;
        scalar[31] |= 64;
    }

    /// <summary>
    /// 校验并将 44 字符标准 Base64 密钥解码至 32 字节目标缓冲区
    /// </summary>
    /// <param name="base64">去空白后的 Base64 文本</param>
    /// <param name="destination">32 字节输出缓冲区</param>
    /// <returns>恰好为合法 32 字节无冗余填充密钥时返回 true</returns>
    private static bool TryDecodeKey(string base64, Span<byte> destination)
    {
        if (base64.Length != Base64KeyLength || base64[^1] != '=' || base64[^2] == '=')
        {
            return false;
        }

        if (!Convert.TryFromBase64String(base64, destination, out var bytesWritten) || bytesWritten != KeySizeBytes)
        {
            return false;
        }

        // 防止非规范末尾填充位绕过严格单射校验
        var canonical = Convert.ToBase64String(destination);
        return string.Equals(canonical, base64, StringComparison.Ordinal);
    }

    /// <summary>
    /// 将 32 字节小端序字节串解包为 16 个 16 位域元素肢并屏蔽最高位第 255 位
    /// </summary>
    /// <param name="limbs">16 个长整型域元素输出肢</param>
    /// <param name="bytes">32 字节小端序输入</param>
    private static void Unpack25519(Span<long> limbs, ReadOnlySpan<byte> bytes)
    {
        for (var i = 0; i < 16; i++)
        {
            limbs[i] = bytes[2 * i] | ((long)bytes[2 * i + 1] << 8);
        }

        limbs[15] &= 0x7fff;
    }

    /// <summary>
    /// 对 16 肢域元素执行一轮进位传播并将溢出第 256 位的部分按模 2^255 - 19 折回乘以 38
    /// </summary>
    /// <param name="limbs">待原地进位规约的 16 肢数组</param>
    private static void Carry25519(Span<long> limbs)
    {
        for (var i = 0; i < 16; i++)
        {
            var carry = limbs[i] >> 16;
            limbs[i] -= carry << 16;
            if (i < 15)
            {
                limbs[i + 1] += carry;
            }
            else
            {
                limbs[0] += 38 * carry;
            }
        }
    }

    /// <summary>
    /// 以无分支恒定时间掩码按条件原地交换两个 16 肢域元素
    /// </summary>
    /// <param name="first">第一个域元素</param>
    /// <param name="second">第二个域元素</param>
    /// <param name="swap">为 1 时交换, 为 0 时保持不变</param>
    private static void ConditionalSwap(Span<long> first, Span<long> second, long swap)
    {
        var mask = ~(swap - 1);
        for (var i = 0; i < 16; i++)
        {
            var diff = mask & (first[i] ^ second[i]);
            first[i] ^= diff;
            second[i] ^= diff;
        }
    }

    /// <summary>
    /// 计算两个 16 肢域元素的逐肢加法
    /// </summary>
    /// <param name="result">加法输出肢</param>
    /// <param name="left">左操作数</param>
    /// <param name="right">右操作数</param>
    private static void FieldAdd(Span<long> result, ReadOnlySpan<long> left, ReadOnlySpan<long> right)
    {
        for (var i = 0; i < 16; i++)
        {
            result[i] = left[i] + right[i];
        }
    }

    /// <summary>
    /// 计算两个 16 肢域元素的逐肢减法
    /// </summary>
    /// <param name="result">减法输出肢</param>
    /// <param name="left">左操作数</param>
    /// <param name="right">右操作数</param>
    private static void FieldSub(Span<long> result, ReadOnlySpan<long> left, ReadOnlySpan<long> right)
    {
        for (var i = 0; i < 16; i++)
        {
            result[i] = left[i] - right[i];
        }
    }

    /// <summary>
    /// 在 GF(2^255 - 19) 有限域上计算两个 16 肢元素的模乘并执行两次进位规约
    /// </summary>
    /// <param name="result">模乘输出肢, 允许与输入重叠</param>
    /// <param name="left">左操作数</param>
    /// <param name="right">右操作数</param>
    private static void FieldMul(Span<long> result, ReadOnlySpan<long> left, ReadOnlySpan<long> right)
    {
        Span<long> product = stackalloc long[31];
        product.Clear();

        for (var i = 0; i < 16; i++)
        {
            var li = left[i];
            for (var j = 0; j < 16; j++)
            {
                product[i + j] += li * right[j];
            }
        }

        for (var i = 0; i < 15; i++)
        {
            product[i] += 38 * product[i + 16];
        }

        for (var i = 0; i < 16; i++)
        {
            result[i] = product[i];
        }

        Carry25519(result);
        Carry25519(result);
    }

    /// <summary>
    /// 在 GF(2^255 - 19) 有限域上计算单个元素的模平方
    /// </summary>
    /// <param name="result">模平方输出肢</param>
    /// <param name="value">待平方的输入元素</param>
    private static void FieldSquare(Span<long> result, ReadOnlySpan<long> value)
    {
        FieldMul(result, value, value);
    }

    /// <summary>
    /// 利用费马小定理计算 input^(2^255 - 21) mod (2^255 - 19) 求得乘法逆元
    /// </summary>
    /// <param name="result">逆元输出肢</param>
    /// <param name="input">待求逆的域元素</param>
    private static void FieldInvert(Span<long> result, ReadOnlySpan<long> input)
    {
        Span<long> original = stackalloc long[16];
        Span<long> acc = stackalloc long[16];
        input.CopyTo(original);
        input.CopyTo(acc);

        for (var i = 253; i >= 0; i--)
        {
            FieldSquare(acc, acc);
            if (i != 2 && i != 4)
            {
                FieldMul(acc, acc, original);
            }
        }

        acc.CopyTo(result);
    }

    /// <summary>
    /// 将 16 肢域元素完全恒定时间规约到 [0, 2^255 - 19) 规范区间并打包为 32 字节小端序字节串
    /// </summary>
    /// <param name="output">32 字节小端序输出</param>
    /// <param name="input">16 肢输入域元素</param>
    private static void Pack25519(Span<byte> output, ReadOnlySpan<long> input)
    {
        Span<long> t = stackalloc long[16];
        Span<long> m = stackalloc long[16];
        input.CopyTo(t);

        Carry25519(t);
        Carry25519(t);
        Carry25519(t);

        for (var pass = 0; pass < 2; pass++)
        {
            m[0] = t[0] - 0xffed;
            for (var i = 1; i < 15; i++)
            {
                m[i] = t[i] - 0xffff - ((m[i - 1] >> 16) & 1);
                m[i - 1] &= 0xffff;
            }

            m[15] = t[15] - 0x7fff - ((m[14] >> 16) & 1);
            m[14] &= 0xffff;
            var borrow = (m[15] >> 16) & 1;
            m[15] &= 0x7fff;
            ConditionalSwap(t, m, 1 - borrow);
        }

        for (var i = 0; i < 16; i++)
        {
            output[2 * i] = (byte)(t[i] & 0xff);
            output[2 * i + 1] = (byte)((t[i] >> 8) & 0xff);
        }
    }
}
