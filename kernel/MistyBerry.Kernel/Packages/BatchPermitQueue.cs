using MistyBerry.HostBridge;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 在串行采样前按已认证应用轮转, 同一应用内先进先出, 不占用媒体任务本身的执行时间
/// </summary>
internal sealed class BatchPermitQueue
{
    /// <summary>
    /// 保护等待队列和采样所有者, 采样期间释放
    /// </summary>
    private readonly Lock sync = new();

    /// <summary>
    /// 正在采样的应用标识, 空闲时为空
    /// </summary>
    private string? current;

    /// <summary>
    /// 除当前应用外每个等待应用只在轮转表中出现一次
    /// </summary>
    private readonly Queue<string> order = new();

    /// <summary>
    /// 各应用排队中的微批申请, 包含正在采样应用的后续申请
    /// </summary>
    private readonly Dictionary<string, Queue<TaskCompletionSource>> queues = new(StringComparer.Ordinal);

    /// <summary>
    /// 等待本应用的采样机会, 队列饱和时退让给下一批, 在途取消不会阻塞后续调用
    /// </summary>
    /// <param name="app">内核确认的应用标识</param>
    /// <param name="gate">共享的硬件门控</param>
    /// <param name="ct">申请取消信号</param>
    /// <returns>门控样本或表示队列饱和的空值</returns>
    internal async Task<TidalGateSample?> SampleAsync(string app, ITidalExecutionGate gate, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        TaskCompletionSource? waiter = null;
        lock (sync)
        {
            if (!queues.TryGetValue(app, out var bucket))
            {
                if (queues.Count >= 64)
                {
                    return null;
                }
                bucket = new Queue<TaskCompletionSource>();
                queues.Add(app, bucket);
                if (current != null)
                {
                    order.Enqueue(app);
                }
            }
            if (current == null)
            {
                current = app;
            }
            else
            {
                if (bucket.Count >= 16)
                {
                    return null;
                }
                waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                bucket.Enqueue(waiter);
            }
        }
        if (waiter != null)
        {
            using var registration = ct.Register(() => waiter.TrySetCanceled(ct));
            await waiter.Task;
        }
        try
        {
            ct.ThrowIfCancellationRequested();
            return gate.SampleNow();
        }
        finally
        {
            Advance(app);
        }
    }

    /// <summary>
    /// 把仍有申请的应用放到队尾, 跳过已经取消的申请
    /// </summary>
    /// <param name="app">刚刚结束采样的应用标识</param>
    private void Advance(string app)
    {
        lock (sync)
        {
            if (queues[app].Count > 0)
            {
                order.Enqueue(app);
            }
            else
            {
                queues.Remove(app);
            }
            while (order.TryDequeue(out var next))
            {
                while (queues[next].TryDequeue(out var waiter))
                {
                    if (waiter.TrySetResult())
                    {
                        current = next;
                        return;
                    }
                }
                queues.Remove(next);
            }
            current = null;
        }
    }
}
