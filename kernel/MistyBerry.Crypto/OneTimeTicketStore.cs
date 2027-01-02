using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace MistyBerry.Crypto;

/// <summary>
/// 在同一实例内签发并原子核销绑定用途的一次性加密票据
/// </summary>
public sealed class OneTimeTicketStore
{
    /// <summary>
    /// 随机票据标识占用的字节数
    /// </summary>
    private const int IdSize = 16;

    /// <summary>
    /// 标识和大端过期时间之后的载荷起始位置
    /// </summary>
    private const int PayloadOffset = IdSize + sizeof(long);

    /// <summary>
    /// 拒绝无效字符以保持不同用途的编码唯一
    /// </summary>
    private static readonly UTF8Encoding Utf8 = new(false, true);

    /// <summary>
    /// 票据信封专用密钥
    /// </summary>
    private readonly byte[] _key;

    /// <summary>
    /// 记录尚未核销的票据标识及其过期毫秒时间戳
    /// </summary>
    private readonly ConcurrentDictionary<string, long> _pending = new(StringComparer.Ordinal);

    /// <summary>
    /// 控制过期记录扫描频率的下次清理时间
    /// </summary>
    private long _nextCleanup = long.MinValue;

    /// <summary>
    /// 使用主密钥初始化独立的票据存储
    /// </summary>
    /// <param name="masterKey32">三十二字节主密钥</param>
    public OneTimeTicketStore(ReadOnlySpan<byte> masterKey32)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(masterKey32.Length, 32, nameof(masterKey32));
        _key = AesGcmEnvelope.DeriveSubkey(masterKey32, "MistyBerry.Crypto.OneTimeTicketStore.v1");
    }

    /// <summary>
    /// 加密载荷并登记一次性票据标识
    /// </summary>
    /// <param name="purpose">绑定到认证标签的用途</param>
    /// <param name="payload">待传递的文本</param>
    /// <param name="ttl">票据有效时长</param>
    /// <param name="nowUtc">签发时刻, 默认使用当前时间</param>
    /// <returns>可用于网址的票据文本</returns>
    public string IssueTicket(string purpose, string payload, TimeSpan ttl, DateTimeOffset? nowUtc = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(purpose);
        ArgumentOutOfRangeException.ThrowIfLessThan(ttl, TimeSpan.FromMilliseconds(1));
        DateTimeOffset now = nowUtc ?? DateTimeOffset.UtcNow;
        long expires = now.Add(ttl).ToUnixTimeMilliseconds();
        Cleanup(now.ToUnixTimeMilliseconds());
        byte[] frame = new byte[checked(PayloadOffset + Utf8.GetByteCount(payload))];
        try
        {
            RandomNumberGenerator.Fill(frame.AsSpan(0, IdSize));
            BinaryPrimitives.WriteInt64BigEndian(frame.AsSpan(IdSize), expires);
            Utf8.GetBytes(payload, frame.AsSpan(PayloadOffset));
            string ticket = Base64UrlCodec.Encode(AesGcmEnvelope.Encrypt(_key, frame, Utf8.GetBytes(purpose)));
            if (!_pending.TryAdd(Base64UrlCodec.Encode(frame.AsSpan(0, IdSize)), expires))
            {
                throw new CryptographicException("Duplicate ticket identifier.");
            }

            return ticket;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(frame);
        }
    }

    /// <summary>
    /// 验证用途和有效期后原子移除票据标识
    /// </summary>
    /// <param name="ticket">待核销的票据</param>
    /// <param name="expectedPurpose">调用方要求的用途</param>
    /// <param name="payload">核销成功时返回的载荷, 失败时为空字符串</param>
    /// <param name="nowUtc">核销时刻, 默认使用当前时间</param>
    /// <returns>票据有效且本次核销成功时返回真</returns>
    public bool TryConsumeTicket(string ticket, string expectedPurpose, out string payload, DateTimeOffset? nowUtc = null)
    {
        payload = string.Empty;
        if (string.IsNullOrEmpty(expectedPurpose))
        {
            return false;
        }

        long now = (nowUtc ?? DateTimeOffset.UtcNow).ToUnixTimeMilliseconds();
        Cleanup(now);
        byte[] frame;
        try
        {
            frame = AesGcmEnvelope.Decrypt(_key, Base64UrlCodec.Decode(ticket), Utf8.GetBytes(expectedPurpose));
        }
        catch (Exception error) when (error is FormatException or CryptographicException or EncoderFallbackException)
        {
            return false;
        }

        try
        {
            if (frame.Length < PayloadOffset)
            {
                return false;
            }

            long expires = BinaryPrimitives.ReadInt64BigEndian(frame.AsSpan(IdSize));
            string id = Base64UrlCodec.Encode(frame.AsSpan(0, IdSize));
            if (expires <= now || !_pending.TryRemove(new KeyValuePair<string, long>(id, expires)))
            {
                return false;
            }

            payload = Utf8.GetString(frame.AsSpan(PayloadOffset));
            return true;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(frame);
        }
    }

    /// <summary>
    /// 每分钟至多由一个调用方扫描未核销的过期票据
    /// </summary>
    /// <param name="now">当前毫秒时间戳</param>
    private void Cleanup(long now)
    {
        long next = Volatile.Read(ref _nextCleanup);
        if (now < next || Interlocked.CompareExchange(ref _nextCleanup, now + 60_000, next) != next)
        {
            return;
        }

        foreach (var entry in _pending)
        {
            if (entry.Value <= now)
            {
                _pending.TryRemove(entry);
            }
        }
    }
}
