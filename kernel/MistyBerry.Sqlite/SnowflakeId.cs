using System.Globalization;

namespace MistyBerry.Sqlite;

/// <summary>
/// 按毫秒时间, 工作节点和序列生成进程内递增的正整数标识
/// </summary>
public static class SnowflakeId
{
    /// <summary>
    /// 保存协调节点配置与发号的互斥锁
    /// </summary>
    private static readonly Lock Gate = new();

    /// <summary>
    /// 保存协调世界时 2025 年元旦零点的 Unix 毫秒数
    /// </summary>
    private static readonly long EpochMs = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

    /// <summary>
    /// 记录最近一次发出的标识以处理时钟回拨和序列耗尽
    /// </summary>
    private static long lastId;

    /// <summary>
    /// 保存当前节点的六位编号
    /// </summary>
    private static int currentWorkerId;

    /// <summary>
    /// 获取当前工作节点编号
    /// </summary>
    public static int CurrentWorkerId => Volatile.Read(ref currentWorkerId);

    /// <summary>
    /// 设置后续标识使用的工作节点编号
    /// </summary>
    /// <param name="workerId">范围为 0 到 63 的节点编号</param>
    public static void Configure(int workerId)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(workerId);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(workerId, 63);
        lock (Gate)
        {
            Volatile.Write(ref currentWorkerId, workerId);
        }
    }

    /// <summary>
    /// 生成新标识, 时钟回拨或序列耗尽时推进逻辑时间
    /// </summary>
    /// <returns>严格大于上次发号结果的正整数</returns>
    public static long NewId()
    {
        lock (Gate)
        {
            var elapsed = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - EpochMs;
            var timestamp = Math.Max(elapsed, lastId >> 18);
            var sequence = 0L;
            if (timestamp == (lastId >> 18))
            {
                var previousWorker = (lastId >> 12) & 63;
                if (previousWorker == currentWorkerId)
                {
                    sequence = (lastId & 4095) + 1;
                }

                if (previousWorker > currentWorkerId || sequence == 4096)
                {
                    timestamp++;
                    sequence = 0;
                }
            }

            if (timestamp > (long.MaxValue >> 18))
            {
                throw new OverflowException("雪花标识时间戳超出范围");
            }

            lastId = (timestamp << 18) | ((long)currentWorkerId << 12) | sequence;
            return lastId;
        }
    }

    /// <summary>
    /// 尝试解析仅由半角十进制数字组成的正整数标识
    /// </summary>
    /// <param name="value">待解析文本</param>
    /// <param name="id">解析成功的标识或失败时的零值</param>
    /// <returns>是否得到有效标识</returns>
    public static bool TryParse(string? value, out long id)
    {
        id = 0;
        return !string.IsNullOrEmpty(value)
            && !value.AsSpan().ContainsAnyExceptInRange('0', '9')
            && long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out id)
            && id > 0;
    }

    /// <summary>
    /// 解析正整数标识并在输入格式非法时抛出格式异常
    /// </summary>
    /// <param name="value">待解析文本</param>
    /// <returns>有效的正整数标识</returns>
    public static long Parse(string value) =>
        TryParse(value, out var id) ? id : throw new FormatException("无效的雪花标识");
}
