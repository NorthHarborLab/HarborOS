using System.Security.Cryptography;
using MistyBerry.Crypto;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证内核加密原语和一次性票据的互操作性与拒绝路径
/// </summary>
public sealed class CryptoTests
{
    /// <summary>
    /// 校验网址安全字母表, 空输入和非规范尾部
    /// </summary>
    [Fact]
    public void Base64UrlRequiresCanonicalText()
    {
        byte[] bytes = [0xfb, 0xff];
        Assert.Equal("-_8", Base64UrlCodec.Encode(bytes));
        Assert.Equal(bytes, Base64UrlCodec.Decode("-_8"));
        Assert.Empty(Base64UrlCodec.Decode(string.Empty));
        foreach (string invalid in new[] { "+/8", "-_8=", "-_9", "A", "a b", "!" })
        {
            Assert.Throws<FormatException>(() => Base64UrlCodec.Decode(invalid));
        }
    }

    /// <summary>
    /// 验证随机数更新, 信封布局及上下文和密文的完整性
    /// </summary>
    [Fact]
    public void EnvelopeAuthenticatesDataAndContext()
    {
        byte[] key = RandomNumberGenerator.GetBytes(32);
        byte[] data = "密文测试"u8.ToArray();
        byte[] envelope = AesGcmEnvelope.Encrypt(key, data, "first"u8);
        Assert.Equal(1, envelope[0]);
        Assert.Equal(29 + data.Length, envelope.Length);
        Assert.NotEqual(envelope, AesGcmEnvelope.Encrypt(key, data, "first"u8));
        Assert.Equal(data, AesGcmEnvelope.Decrypt(key, envelope, "first"u8));
        Assert.Empty(AesGcmEnvelope.Decrypt(key, AesGcmEnvelope.Encrypt(key, [])));
        Assert.ThrowsAny<CryptographicException>(() => AesGcmEnvelope.Decrypt(key, envelope, "second"u8));
        foreach (int index in new[] { 0, 1, 13, 29 })
        {
            byte[] altered = envelope.ToArray();
            altered[index] ^= 1;
            Assert.ThrowsAny<CryptographicException>(() => AesGcmEnvelope.Decrypt(key, altered, "first"u8));
        }

        Assert.ThrowsAny<ArgumentException>(() => AesGcmEnvelope.Encrypt(new byte[16], data));
    }

    /// <summary>
    /// 验证相同用途稳定派生且不同用途隔离
    /// </summary>
    [Fact]
    public void SubkeysDependOnPurpose()
    {
        byte[] key = RandomNumberGenerator.GetBytes(32);
        byte[] derived = AesGcmEnvelope.DeriveSubkey(key, "storage");
        Assert.Equal(32, derived.Length);
        Assert.Equal(derived, AesGcmEnvelope.DeriveSubkey(key, "storage"));
        Assert.NotEqual(derived, AesGcmEnvelope.DeriveSubkey(key, "session"));
        Assert.Equal(48, AesGcmEnvelope.DeriveSubkey(key, "storage", 48).Length);
    }

    /// <summary>
    /// 验证口令记录格式, 独立随机盐和错误输入拒绝
    /// </summary>
    [Fact]
    public void PasswordRecordsUseRandomSaltAndStoredIterations()
    {
        string hash = PasswordHasher.HashPassword("口令");
        Assert.StartsWith("$pbkdf2-sha256$i=210000$", hash);
        Assert.NotEqual(hash, PasswordHasher.HashPassword("口令"));
        Assert.True(PasswordHasher.VerifyPassword("口令", hash));
        Assert.True(PasswordHasher.VerifyPassword("口令", PasswordHasher.HashPassword("口令", 1000)));
        Assert.False(PasswordHasher.VerifyPassword("错误", hash));
        Assert.False(PasswordHasher.VerifyPassword("口令", hash[..^1]));
        Assert.False(PasswordHasher.VerifyPassword("口令", hash.Replace("i=210000", "i=0", StringComparison.Ordinal)));
        Assert.False(PasswordHasher.VerifyPassword("口令", hash[..^1] + "!"));
    }

    /// <summary>
    /// 使用标准时间向量的末六位验证动态截断和漂移边界
    /// </summary>
    [Fact]
    public void TotpMatchesRfc6238AndLimitsDrift()
    {
        string secret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";
        DateTimeOffset now = DateTimeOffset.FromUnixTimeSeconds(59);
        Assert.Equal("287082", TotpVerifier.ComputeCode(secret, now));
        Assert.Equal("081804", TotpVerifier.ComputeCode(secret, DateTimeOffset.FromUnixTimeSeconds(1111111109)));
        Assert.True(TotpVerifier.VerifyCode(secret, "287082", now.AddSeconds(30)));
        Assert.False(TotpVerifier.VerifyCode(secret, "287082", now.AddSeconds(30), 0));
        Assert.False(TotpVerifier.VerifyCode(secret, "287082", now.AddSeconds(60)));
        Assert.False(TotpVerifier.VerifyCode("!!!", "287082", now));
        Assert.False(TotpVerifier.VerifyCode(secret, "28708", now));
        string generated = TotpVerifier.GenerateSecretBase32(17);
        Assert.Matches("^[A-Z2-7]{28}$", generated);
        Assert.True(TotpVerifier.VerifyCode(generated + "====", TotpVerifier.ComputeCode(generated, now), now, 0));
    }

    /// <summary>
    /// 验证伪造和跨用途请求不会消耗原票据且成功后无法重放
    /// </summary>
    [Fact]
    public void TicketRejectsTamperingWrongPurposeAndReplay()
    {
        var store = new OneTimeTicketStore(RandomNumberGenerator.GetBytes(32));
        DateTimeOffset now = DateTimeOffset.UnixEpoch;
        string ticket = store.IssueTicket("preview", "用户信息", TimeSpan.FromMinutes(1), now);
        byte[] altered = Base64UrlCodec.Decode(ticket);
        altered[^1] ^= 1;
        Assert.False(store.TryConsumeTicket(Base64UrlCodec.Encode(altered), "preview", out _, now));
        Assert.False(store.TryConsumeTicket("!", "preview", out _, now));
        Assert.False(store.TryConsumeTicket(ticket, "login", out string rejected, now));
        Assert.Empty(rejected);
        Assert.True(store.TryConsumeTicket(ticket, "preview", out string payload, now));
        Assert.Equal("用户信息", payload);
        Assert.False(store.TryConsumeTicket(ticket, "preview", out _, now));
    }

    /// <summary>
    /// 验证到期毫秒即拒绝票据并隐藏载荷
    /// </summary>
    [Fact]
    public void TicketExpiresAtDeadline()
    {
        var store = new OneTimeTicketStore(RandomNumberGenerator.GetBytes(32));
        DateTimeOffset now = DateTimeOffset.UnixEpoch;
        string ticket = store.IssueTicket("preview", "data", TimeSpan.FromSeconds(1), now);
        Assert.False(store.TryConsumeTicket(ticket, "preview", out string payload, now.AddSeconds(1)));
        Assert.Empty(payload);
    }

    /// <summary>
    /// 验证同一票据在并发核销时仅有一个成功者
    /// </summary>
    [Fact]
    public void TicketHasOneConcurrentWinner()
    {
        var store = new OneTimeTicketStore(RandomNumberGenerator.GetBytes(32));
        string ticket = store.IssueTicket("preview", "data", TimeSpan.FromMinutes(1));
        int successes = 0;
        Parallel.For(0, 32, index =>
        {
            if (store.TryConsumeTicket(ticket, "preview", out _))
            {
                Interlocked.Increment(ref successes);
            }
        });
        Assert.Equal(1, successes);
    }

    /// <summary>
    /// 验证公钥指纹和分离签名并拒绝不同密钥, 内容或签名
    /// </summary>
    [Fact]
    public void PackageSignatureBindsKeyAndContents()
    {
        var pair = PackageSigner.GenerateKeyPair();
        using (var key = ECDsa.Create())
        {
            key.ImportFromPem(pair.PublicKeyPem);
            string digest = Convert.ToHexStringLower(SHA256.HashData(key.ExportSubjectPublicKeyInfo()));
            Assert.Equal(digest[..16], PackageSigner.ComputeKeyId(pair.PublicKeyPem));
        }

        string signature = PackageSigner.SignDetached("package"u8, pair.PrivateKeyPem);
        Assert.True(PackageSigner.VerifyDetached("package"u8, signature, pair.PublicKeyPem));
        Assert.False(PackageSigner.VerifyDetached("altered"u8, signature, pair.PublicKeyPem));
        Assert.False(PackageSigner.VerifyDetached("package"u8, signature, PackageSigner.GenerateKeyPair().PublicKeyPem));
        byte[] altered = Base64UrlCodec.Decode(signature);
        altered[^1] ^= 1;
        Assert.False(PackageSigner.VerifyDetached("package"u8, Base64UrlCodec.Encode(altered), pair.PublicKeyPem));
        Assert.False(PackageSigner.VerifyDetached("package"u8, "!", pair.PublicKeyPem));
    }
}
