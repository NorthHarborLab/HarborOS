using Harbor.AppSdk;
using System.Collections.Concurrent;

namespace Harbor.Kernel.Packages;

/// <summary>
/// 按主题保存有界事件历史
/// </summary>
internal sealed class KernelEventBus
{
    /// <summary>
    /// 每个主题独立串行化读写
    /// </summary>
    private readonly ConcurrentDictionary<string, Queue<HarborSdkEvent>> topics = new();

    /// <summary>
    /// 跨主题单调递增的游标
    /// </summary>
    private long sequence;

    /// <summary>
    /// 追加消息并淘汰最早的事件
    /// </summary>
    /// <param name="appId">软件标识</param>
    /// <param name="input">请求内容</param>
    /// <returns>处理结果</returns>
    internal long Publish(string appId, HarborSdkEventPublishRequest input)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(input.Topic);
        var queue = topics.GetOrAdd(input.Topic, _ => new());
        lock (queue)
        {
            var id = Interlocked.Increment(ref sequence);
            queue.Enqueue(new(id, input.Topic, input.PayloadJson, appId, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
            if (queue.Count > 512)
            {
                queue.Dequeue();
            }
            return id;
        }
    }

    /// <summary>
    /// 返回指定游标之后的有序消息副本
    /// </summary>
    /// <param name="topic">事件主题</param>
    /// <param name="afterId">已读取的事件序号</param>
    /// <param name="limit">返回条数上限</param>
    /// <returns>处理结果</returns>
    internal HarborSdkEventPollResponse Poll(string topic, long afterId, int limit)
    {
        if (!topics.TryGetValue(topic, out var queue))
        {
            return new([]);
        }
        lock (queue)
        {
            return new(queue.Where(item => item.Id > afterId).Take(Math.Clamp(limit, 1, 512)).ToArray());
        }
    }
}
