using System.Collections.Concurrent;
using System.Threading.Channels;

namespace MistyBerry.Board.Server;

/// <summary>
/// 协调内核关机钩子与宿主停机信号, 确保后台提醒循环与活动 SSE 流即时退出
/// </summary>
internal sealed class BoardShutdownCoordinator : IDisposable
{
    /// <summary>
    /// 进程级优雅停机取消信号源
    /// </summary>
    private readonly CancellationTokenSource _cts = new();

    /// <summary>
    /// 获取表示收到关机钩子或宿主正在停止的取消令牌
    /// </summary>
    public CancellationToken Token => _cts.Token;

    /// <summary>
    /// 触发全局优雅停机信号, 多次调用保持幂等
    /// </summary>
    public void SignalShutdown()
    {
        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>
    /// 释放底层取消信号源
    /// </summary>
    public void Dispose()
    {
        _cts.Dispose();
    }
}

/// <summary>
/// 按在途账号隔离管理个人白板 SSE 实时订阅通道并广播工作空间状态变更
/// </summary>
internal sealed class BoardEventHub
{
    /// <summary>
    /// 表示单个活动 SSE 连接的过滤条件与有界队列句柄
    /// </summary>
    /// <param name="AccountId">订阅所属认证账号标识</param>
    /// <param name="WorkspaceId">可选按工作空间过滤的标识</param>
    /// <param name="Channel">有界异步消息通道</param>
    private sealed record Subscriber(
        long AccountId,
        string? WorkspaceId,
        Channel<BoardUpdatedEventDto> Channel);

    /// <summary>
    /// 递增订阅编号计数器
    /// </summary>
    private long _nextSubscriberId;

    /// <summary>
    /// 当前进程内全部在线 SSE 订阅表
    /// </summary>
    private readonly ConcurrentDictionary<long, Subscriber> _subscribers = new();

    /// <summary>
    /// 注册绑定到指定账号与可选工作空间的有界 SSE 订阅通道
    /// </summary>
    /// <param name="accountId">已认证账号标识</param>
    /// <param name="workspaceId">可选工作空间过滤标识</param>
    /// <returns>订阅读取器与注销释放句柄元组</returns>
    public (ChannelReader<BoardUpdatedEventDto> Reader, IDisposable Subscription) Subscribe(
        long accountId,
        string? workspaceId)
    {
        var normalizedWorkspace = string.IsNullOrWhiteSpace(workspaceId) ? null : workspaceId.Trim();
        var channel = Channel.CreateBounded<BoardUpdatedEventDto>(new BoundedChannelOptions(64)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });
        var id = Interlocked.Increment(ref _nextSubscriberId);
        _subscribers[id] = new Subscriber(accountId, normalizedWorkspace, channel);
        return (channel.Reader, new Unsubscriber(this, id));
    }

    /// <summary>
    /// 向同一账号下的匹配在线订阅者非阻塞推送白板变更通知
    /// </summary>
    /// <param name="accountId">变更归属的账号标识</param>
    /// <param name="payload">白板变更事件载荷</param>
    public void Publish(long accountId, BoardUpdatedEventDto payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        foreach (var entry in _subscribers.Values)
        {
            if (entry.AccountId != accountId)
            {
                continue;
            }

            if (entry.WorkspaceId is not null &&
                !string.IsNullOrEmpty(payload.WorkspaceId) &&
                !string.Equals(entry.WorkspaceId, payload.WorkspaceId, StringComparison.Ordinal))
            {
                continue;
            }

            entry.Channel.Writer.TryWrite(payload);
        }
    }

    /// <summary>
    /// 关闭全部在线订阅通道以配合进程优雅关闭
    /// </summary>
    public void CompleteAll()
    {
        foreach (var key in _subscribers.Keys)
        {
            if (_subscribers.TryRemove(key, out var sub))
            {
                sub.Channel.Writer.TryComplete();
            }
        }
    }

    /// <summary>
    /// 移除指定编号的订阅者并完成其消息通道
    /// </summary>
    /// <param name="id">订阅编号</param>
    private void Remove(long id)
    {
        if (_subscribers.TryRemove(id, out var sub))
        {
            sub.Channel.Writer.TryComplete();
        }
    }

    /// <summary>
    /// 在 SSE 请求结束时自动注销订阅的释放器
    /// </summary>
    /// <param name="hub">所属事件中心</param>
    /// <param name="id">订阅编号</param>
    private sealed class Unsubscriber(BoardEventHub hub, long id) : IDisposable
    {
        /// <summary>
        /// 从事件中心移除当前订阅
        /// </summary>
        public void Dispose()
        {
            hub.Remove(id);
        }
    }
}
