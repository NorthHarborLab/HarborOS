using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;

namespace MistyBerry.Crypto;

/// <summary>
/// 实现基于三十秒时间步的六位动态口令
/// </summary>
public static class TotpVerifier
{
    /// <summary>
    /// 按五位整数顺序排列的标准 Base32 字母表
    /// </summary>
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    /// <summary>
    /// 生成随机密钥并按高位优先编码为无填充文本
    /// </summary>
    /// <param name="byteLength">随机密钥的字节数</param>
    /// <returns>可导入验证器的 Base32 密钥</returns>
    public static string GenerateSecretBase32(int byteLength = 20)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(byteLength);
        char[] output = new char[checked((int)((byteLength * 8L + 4) / 5))];
        int buffer = 0;
        int bits = 0;
        int index = 0;
        foreach (byte value in RandomNumberGenerator.GetBytes(byteLength))
        {
            buffer = (buffer << 8) | value;
            bits += 8;
            while (bits >= 5)
            {
                bits -= 5;
                output[index++] = Alphabet[(buffer >> bits) & 31];
            }
        }

        if (bits > 0)
        {
            output[index] = Alphabet[(buffer << (5 - bits)) & 31];
        }

        return new string(output);
    }

    /// <summary>
    /// 计算指定时刻所在时间步的动态口令
    /// </summary>
    /// <param name="base32Secret">共享密钥文本</param>
    /// <param name="timestampUtc">计算口令的时刻</param>
    /// <returns>保留前导零的六位数字</returns>
    public static string ComputeCode(string base32Secret, DateTimeOffset timestampUtc) =>
        ComputeStep(DecodeSecret(base32Secret), timestampUtc.ToUnixTimeSeconds() / 30);

    /// <summary>
    /// 在指定时间漂移范围内校验动态口令
    /// </summary>
    /// <param name="base32Secret">共享密钥文本</param>
    /// <param name="code">待校验的六位数字</param>
    /// <param name="timestampUtc">校验时刻</param>
    /// <param name="allowedDriftSteps">前后各允许偏移的时间步数</param>
    /// <returns>窗口内存在匹配口令时返回真</returns>
    public static bool VerifyCode(string base32Secret, string code, DateTimeOffset timestampUtc, int allowedDriftSteps = 1)
    {
        if (code is not { Length: 6 } || allowedDriftSteps < 0 || timestampUtc < DateTimeOffset.UnixEpoch)
        {
            return false;
        }

        byte[] secret;
        try
        {
            secret = DecodeSecret(base32Secret);
        }
        catch (FormatException)
        {
            return false;
        }

        long step = timestampUtc.ToUnixTimeSeconds() / 30;
        for (long candidate = Math.Max(0, step - allowedDriftSteps); candidate <= step + allowedDriftSteps; candidate++)
        {
            if (ComputeStep(secret, candidate) == code)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 对大端计数器计算消息认证码并按末字节偏移动态截断
    /// </summary>
    /// <param name="secret">原始密钥</param>
    /// <param name="step">时间步计数器</param>
    /// <returns>截断后的六位口令</returns>
    private static string ComputeStep(ReadOnlySpan<byte> secret, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        Span<byte> digest = stackalloc byte[20];
        HMACSHA1.HashData(secret, counter, digest);
        int offset = digest[^1] & 15;
        int value = BinaryPrimitives.ReadInt32BigEndian(digest[offset..]) & int.MaxValue;
        return (value % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 解码带或不带标准填充的密钥并检查剩余位
    /// </summary>
    /// <param name="text">标准 Base32 文本</param>
    /// <returns>解码后的密钥字节</returns>
    private static byte[] DecodeSecret(string text)
    {
        ReadOnlySpan<char> symbols = text.AsSpan().TrimEnd('=');
        if (symbols.IsEmpty || symbols.Length % 8 is 1 or 3 or 6 ||
            (symbols.Length != text.Length && (text.Length % 8 != 0 || text.Length - symbols.Length > 6)))
        {
            throw new FormatException("Invalid Base32 length.");
        }

        byte[] bytes = new byte[symbols.Length * 5L / 8];
        int buffer = 0;
        int bits = 0;
        int index = 0;
        foreach (char symbol in symbols)
        {
            int value = Alphabet.IndexOf(char.ToUpperInvariant(symbol));
            if (value < 0 || !char.IsAscii(symbol))
            {
                throw new FormatException("Invalid Base32 character.");
            }

            buffer = (buffer << 5) | value;
            bits += 5;
            if (bits >= 8)
            {
                bits -= 8;
                bytes[index++] = (byte)(buffer >> bits);
            }
        }

        if ((buffer & ((1 << bits) - 1)) != 0)
        {
            throw new FormatException("Invalid Base32 tail.");
        }

        return bytes;
    }
}
