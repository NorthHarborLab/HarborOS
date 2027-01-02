namespace MistyBerry.Photos.Server;

/// <summary>
/// 仅调整新任务的并发上限, 不写账号偏好也不替代内核许可
/// </summary>
/// <param name="clock">可注入测试单调毫秒时钟</param>
internal sealed class MediaSchedule(Func<long>? clock = null)
{
    /// <summary>
    /// 同步前台请求及多个后台任务的续期反馈
    /// </summary>
    private readonly Lock sync = new();

    /// <summary>
    /// 运行时全局媒体上限, 账号自己的配置仍然有效
    /// </summary>
    private int limit = PhotoStore.MaxConcurrency;

    /// <summary>
    /// 同一个短时窗口内的抢占和并发拒绝合并为一次退让
    /// </summary>
    private long? nextDecrease;

    /// <summary>
    /// 持续没有新压力后允许恢复一档并发的时刻
    /// </summary>
    private long nextIncrease;

    /// <summary>
    /// 下次派发可使用的媒体并发数
    /// </summary>
    internal int Limit => Volatile.Read(ref limit);

    /// <summary>
    /// 依据临时退让档位限制媒体或目录的配置值, 始终保留一个需要内核许可的尝试位置
    /// </summary>
    /// <param name="configured">用户当前保存的并发数</param>
    /// <param name="ceiling">本次读取的临时媒体上限</param>
    /// <returns>当前可用的账号额度</returns>
    internal static int Apply(int configured, int ceiling) =>
        Math.Clamp(configured - (PhotoStore.MaxConcurrency - ceiling), 1, PhotoStore.MaxConcurrency);

    /// <summary>
    /// 密集前台访问或拒绝续期时逐档退让, 每两秒稳定运行后恢复一档
    /// </summary>
    /// <param name="available">后台获得许可且续期未明显延迟</param>
    internal void Observe(bool available)
    {
        lock (sync)
        {
            var now = clock?.Invoke() ?? Environment.TickCount64;
            if (!available)
            {
                if (!nextDecrease.HasValue || now >= nextDecrease)
                {
                    Volatile.Write(ref limit, Math.Max(1, limit - 1));
                    nextDecrease = now + 750;
                }
                nextIncrease = now + 2000;
            }
            else if (limit < PhotoStore.MaxConcurrency && now >= nextIncrease)
            {
                Volatile.Write(ref limit, limit + 1);
                nextIncrease = now + 2000;
            }
        }
    }
}
