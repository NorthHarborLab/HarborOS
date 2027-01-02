using System.Globalization;
using System.Security.Cryptography;

namespace MistyBerry.Crypto;

/// <summary>
/// 生成和验证带随机盐的 PBKDF2 口令记录
/// </summary>
public static class PasswordHasher
{
    /// <summary>
    /// 使用随机盐和指定迭代次数派生口令摘要
    /// </summary>
    /// <param name="password">用户口令</param>
    /// <param name="iterations">派生迭代次数</param>
    /// <returns>包含算法, 迭代次数, 盐和摘要的记录</returns>
    public static string HashPassword(string password, int iterations = 210_000)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, 32);
        return $"$pbkdf2-sha256$i={iterations.ToString(CultureInfo.InvariantCulture)}${Base64UrlCodec.Encode(salt)}${Base64UrlCodec.Encode(hash)}";
    }

    /// <summary>
    /// 按记录参数重新派生摘要并以固定时间比较
    /// </summary>
    /// <param name="password">待验证的口令</param>
    /// <param name="encodedHash">已存储的口令记录</param>
    /// <returns>记录格式正确且口令匹配时返回真</returns>
    public static bool VerifyPassword(string password, string encodedHash)
    {
        if (password is null || string.IsNullOrEmpty(encodedHash))
        {
            return false;
        }

        string[] fields = encodedHash.Split('$', 6);
        if (fields.Length != 5 || fields[0].Length != 0 || fields[1] != "pbkdf2-sha256" ||
            !fields[2].StartsWith("i=", StringComparison.Ordinal) ||
            !int.TryParse(fields[2].AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out int iterations) ||
            iterations <= 0 || fields[3].Length != 22 || fields[4].Length != 43)
        {
            return false;
        }

        try
        {
            byte[] salt = Base64UrlCodec.Decode(fields[3]);
            byte[] expected = Base64UrlCodec.Decode(fields[4]);
            Span<byte> actual = stackalloc byte[32];
            Rfc2898DeriveBytes.Pbkdf2(password, salt, actual, iterations, HashAlgorithmName.SHA256);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
