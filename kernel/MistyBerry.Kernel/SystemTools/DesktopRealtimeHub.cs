using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Contracts;

namespace MistyBerry.Kernel.SystemTools;

/// <summary>
/// 描述内核内存实时推送中心投递给单个桌面 SSE 连接的消息类型
/// </summary>
internal enum DesktopRealtimeSignalKind
{
    /// <summary>
    /// 宿主机实时监控帧 (event: monitor)
    /// </summary>
    Monitor,

    /// <summary>
    /// 站内信变更唤醒信号 (由连接按自身账号组装 event: notification)
    /// </summary>
    Notification,

    /// <summary>
    /// 低开销瞬态资源失效帧 (event: invalidate)
    /// </summary>
    Invalidation,
}

/// <summary>
/// 表示推送到单条桌面 SSE 连接通道中的内存消息项
/// </summary>
/// <param name="Kind">消息类别</param>
/// <param name="PayloadJson">预序列化 JSON 载荷 (Monitor 与 Invalidation 使用)</param>
/// <param name="NotificationEventType">站内信事件类型 (Notification 使用)</param>
/// <param name="CreatedInboxMessage">新建站内信原始记录 (可选)</param>
internal sealed record DesktopRealtimeSignal(
    DesktopRealtimeSignalKind Kind,
    string? PayloadJson = null,
    string? NotificationEventType = null,
    InboxMessageDto? CreatedInboxMessage = null);

/// <summary>
/// 承载按需启停的宿主机监控纯内存多播, 站内信实时唤醒与节流瞬态失效广播, 不产生任何 SQLite 写放大
/// </summary>
internal sealed class DesktopRealtimeHub : IDisposable
{
    /// <summary>
    /// 允许的监控采样周期毫秒数集合
    /// </summary>
    private static readonly int[] AllowedMonitorIntervals = [1000, 2000, 5000];

    /// <summary>
    /// 单次监控采样调用超时上限, 避免异常宿主机调用阻塞全部订阅者
    /// </summary>
    private static readonly TimeSpan SampleTimeout = TimeSpan.FromSeconds(8);

    /// <summary>
    /// 宿主机特权守护桥接客户端
    /// </summary>
    private readonly IMistyBerryHostBridge hostBridge;

    /// <summary>
    /// 宿主机资源采样本地回退服务
    /// </summary>
    private readonly HostResourceMonitor monitorService;

    /// <summary>
    /// 日志记录器
    /// </summary>
    private readonly ILogger<DesktopRealtimeHub> logger;

    /// <summary>
    /// 当前活跃的桌面 SSE 连接注册表
    /// </summary>
    private readonly ConcurrentDictionary<string, StreamRegistration> streams = new(StringComparer.Ordinal);

    /// <summary>
    /// 瞬态失效事件节流合并状态表 (按资源与目标账号分组)
    /// </summary>
    private readonly ConcurrentDictionary<CoalesceKey, CoalesceState> coalesceStates = new();

    /// <summary>
    /// 唤醒按需监控采样循环的信号量
    /// </summary>
    private readonly SemaphoreSlim monitorWake = new(0, int.MaxValue);

    /// <summary>
    /// 保护监控采样后台循环启停的互斥锁
    /// </summary>
    private readonly Lock monitorLoopLock = new();

    /// <summary>
    /// 宿主释放时的统一取消源
    /// </summary>
    private readonly CancellationTokenSource disposeCts = new();

    /// <summary>
    /// 瞬态失效事件单调递增序号
    /// </summary>
    private long transientSequence;

    /// <summary>
    /// 站内信事件单调递增序号
    /// </summary>
    private long notificationSequence;

    /// <summary>
    /// 当前正在运行的按需监控采样后台任务
    /// </summary>
    private Task? monitorLoopTask;

    /// <summary>
    /// 标记释放状态防止重复释放
    /// </summary>
    private int disposed;

    /// <summary>
    /// 使用宿主机桥接与本地采样回退服务初始化桌面实时广播中心
    /// </summary>
    /// <param name="hostBridge">宿主机特权桥接客户端</param>
    /// <param name="monitorService">本地资源采样服务</param>
    /// <param name="logger">日志记录器</param>
    internal DesktopRealtimeHub(
        IMistyBerryHostBridge hostBridge,
        HostResourceMonitor monitorService,
        ILogger<DesktopRealtimeHub> logger)
    {
        this.hostBridge = hostBridge;
        this.monitorService = monitorService;
        this.logger = logger;
    }

    /// <summary>
    /// 获取当前活跃的桌面 SSE 连接数量 (仅供观测与测试验证)
    /// </summary>
    internal int ActiveStreamCount => streams.Count;

    /// <summary>
    /// 获取当前存在有效监控订阅的桌面连接数量 (仅供观测与测试验证)
    /// </summary>
    internal int ActiveMonitorSubscriberCount
    {
        get
        {
            var count = 0;
            foreach (var reg in streams.Values)
            {
                if (reg.HasActiveMonitorSubscription)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>
    /// 分配下一个单调递增的站内信游标序号
    /// </summary>
    /// <returns>十进制字符串游标</returns>
    internal string NextNotificationCursor() =>
        Interlocked.Increment(ref notificationSequence).ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// 尝试从 Base64 编码的 X-Desktop-Monitor 请求头解析监控订阅配置
    /// </summary>
    /// <param name="rawHeader">Base64 文本请求头</param>
    /// <returns>解析且校验通过的订阅配置, 无效时返回空值</returns>
    internal static DesktopMonitorSubscriptionPayload? TryParseMonitorHeader(string? rawHeader)
    {
        if (string.IsNullOrWhiteSpace(rawHeader) || rawHeader.Length > 4096)
        {
            return null;
        }

        try
        {
            var bytes = Convert.FromBase64String(rawHeader.Trim());
            if (bytes.Length == 0 || bytes.Length > 4096)
            {
                return null;
            }

            var parsed = JsonSerializer.Deserialize(bytes, KernelJsonContext.Default.DesktopMonitorSubscriptionPayload);
            return NormalizeMonitorSubscription(parsed);
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// 规范化并校验监控订阅周期与查询上限
    /// </summary>
    /// <param name="input">原始监控订阅请求</param>
    /// <returns>校验通过的订阅对象或空值</returns>
    internal static DesktopMonitorSubscriptionPayload? NormalizeMonitorSubscription(DesktopMonitorSubscriptionPayload? input)
    {
        if (input is null)
        {
            return null;
        }

        if (input.Interval != 0 && Array.IndexOf(AllowedMonitorIntervals, input.Interval) < 0)
        {
            return null;
        }

        DesktopMonitorSubscriptionQuery? normalizedQuery = null;
        if (input.Query is { } q)
        {
            var limit = q.Limit.HasValue ? Math.Clamp(q.Limit.Value, 1, 2000) : 300;
            normalizedQuery = new DesktopMonitorSubscriptionQuery(
                string.IsNullOrWhiteSpace(q.Search) ? null : q.Search.Trim(),
                string.IsNullOrWhiteSpace(q.User) ? null : q.User.Trim(),
                string.IsNullOrWhiteSpace(q.State) ? null : q.State.Trim(),
                string.IsNullOrWhiteSpace(q.SortBy) ? null : q.SortBy.Trim(),
                string.IsNullOrWhiteSpace(q.SortOrder) ? null : q.SortOrder.Trim(),
                limit,
                q.SummaryOnly);
        }

        return new DesktopMonitorSubscriptionPayload(input.Interval, normalizedQuery);
    }

    /// <summary>
    /// 为新建立的桌面 SSE 连接注册实时通道并按需启动共享监控采样循环
    /// </summary>
    /// <param name="accountId">已认证账号雪花 ID</param>
    /// <param name="isAdmin">当前是否管理员</param>
    /// <param name="canReadMonitor">当前是否拥有宿主机资源监控访问授权</param>
    /// <param name="allowSudo">账号是否允许 Sudo 提权</param>
    /// <param name="sudoElevated">当前会话是否处于 Sudo 提权态</param>
    /// <param name="initialMonitor">可选初始监控订阅配置</param>
    /// <returns>可释放的连接注册句柄</returns>
    internal StreamHandle RegisterStream(
        long accountId,
        bool isAdmin,
        bool canReadMonitor,
        bool allowSudo,
        bool sudoElevated,
        DesktopMonitorSubscriptionPayload? initialMonitor)
    {
        var streamId = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var normalizedMonitor = NormalizeMonitorSubscription(initialMonitor);
        var reg = new StreamRegistration(
            streamId,
            accountId,
            isAdmin,
            canReadMonitor,
            allowSudo,
            sudoElevated,
            normalizedMonitor);
        streams[streamId] = reg;

        if (normalizedMonitor is not null)
        {
            ApplyInitialMonitorState(reg, normalizedMonitor);
        }

        return new StreamHandle(streamId, reg.Channel.Reader, () => UnregisterStream(streamId));
    }

    /// <summary>
    /// 在长连接会话复核期间同步更新账号权限与 Sudo 状态, 若失去监控权限则立即下发 forbidden 帧
    /// </summary>
    /// <param name="streamId">目标流标识</param>
    /// <param name="isAdmin">最新管理员状态</param>
    /// <param name="canReadMonitor">最新资源监控访问权限</param>
    /// <param name="allowSudo">最新 Sudo 允许状态</param>
    /// <param name="sudoElevated">最新 Sudo 短时提权状态</param>
    internal void UpdateStreamAccess(
        string streamId,
        bool isAdmin,
        bool canReadMonitor,
        bool allowSudo,
        bool sudoElevated)
    {
        if (!streams.TryGetValue(streamId, out var reg))
        {
            return;
        }

        var revokedMonitor = reg.UpdateAccess(isAdmin, canReadMonitor, allowSudo, sudoElevated);
        if (revokedMonitor)
        {
            reg.TryWrite(new DesktopRealtimeSignal(
                DesktopRealtimeSignalKind.Monitor,
                SerializeStatusFrame("forbidden")));
        }
    }

    /// <summary>
    /// 在不断开现有 SSE 连接的前提下原位更新指定连接的监控订阅配置
    /// </summary>
    /// <param name="streamId">目标活跃流标识</param>
    /// <param name="accountId">调用方已认证账号标识 (必须与流归属账号一致)</param>
    /// <param name="monitor">新的监控订阅参数, 为空表示取消订阅</param>
    /// <param name="canReadMonitor">最新核验的资源监控权限</param>
    /// <param name="allowSudo">最新 Sudo 允许状态</param>
    /// <param name="sudoElevated">最新 Sudo 短时提权状态</param>
    /// <returns>匹配且更新成功返回 true, 流不存在或跨账号越权返回 false</returns>
    internal bool TryUpdateMonitorSubscription(
        string streamId,
        long accountId,
        DesktopMonitorSubscriptionPayload? monitor,
        bool canReadMonitor,
        bool allowSudo,
        bool sudoElevated)
    {
        if (string.IsNullOrWhiteSpace(streamId) || !streams.TryGetValue(streamId, out var reg) || reg.AccountId != accountId)
        {
            return false;
        }

        reg.UpdateAccess(reg.IsAdmin, canReadMonitor, allowSudo, sudoElevated);
        var normalized = NormalizeMonitorSubscription(monitor);
        reg.SetMonitor(normalized);
        if (normalized is not null)
        {
            ApplyInitialMonitorState(reg, normalized);
        }

        return true;
    }

    /// <summary>
    /// 广播站内信变更唤醒信号给匹配的在线桌面连接 (不落盘额外事件日志)
    /// </summary>
    /// <param name="targetAccountId">目标账号标识, 为空表示全员公共公告</param>
    /// <param name="eventType">事件类型 (notification.created, notifications.read, reset)</param>
    /// <param name="createdMessage">新建站内信时的消息主体 (可选)</param>
    internal void NotifyInboxChanged(
        long? targetAccountId,
        string eventType,
        InboxMessageDto? createdMessage = null)
    {
        if (Volatile.Read(ref disposed) != 0 || streams.IsEmpty)
        {
            return;
        }

        var signal = new DesktopRealtimeSignal(
            DesktopRealtimeSignalKind.Notification,
            NotificationEventType: eventType,
            CreatedInboxMessage: createdMessage);
        foreach (var reg in streams.Values)
        {
            if (targetAccountId is null || reg.AccountId == targetAccountId.Value)
            {
                reg.TryWrite(signal);
            }
        }
    }

    /// <summary>
    /// 以首沿即发加尾沿合并策略广播低开销瞬态资源失效事件 (用于 ai.usage 与 app.* 代理变更)
    /// </summary>
    /// <param name="resource">失效资源标识</param>
    /// <param name="targetAccountId">目标账号标识, 为空表示广播给全部在线账号</param>
    /// <param name="coalesceWindow">可选节流合并窗口, 为空或非正数时立即发送</param>
    internal void PublishTransientInvalidation(
        string resource,
        long? targetAccountId = null,
        TimeSpan? coalesceWindow = null)
    {
        if (Volatile.Read(ref disposed) != 0 || string.IsNullOrWhiteSpace(resource) || streams.IsEmpty)
        {
            return;
        }

        var normalizedResource = resource.Trim();
        var windowMs = coalesceWindow.HasValue ? (long)coalesceWindow.Value.TotalMilliseconds : 0L;
        if (windowMs <= 0)
        {
            EmitTransientInvalidationNow(normalizedResource, targetAccountId);
            return;
        }

        var key = new CoalesceKey(normalizedResource, targetAccountId ?? 0L);
        var state = coalesceStates.GetOrAdd(key, static _ => new CoalesceState());
        var nowMs = Environment.TickCount64;
        long delayMs = 0;
        var emitImmediately = false;
        var scheduleTrailing = false;
        lock (state.Sync)
        {
            var elapsed = nowMs - state.LastEmittedTickMs;
            if (state.LastEmittedTickMs == 0 || elapsed >= windowMs)
            {
                state.LastEmittedTickMs = nowMs;
                state.PendingTrailing = false;
                emitImmediately = true;
            }
            else if (!state.TrailingScheduled)
            {
                state.PendingTrailing = true;
                state.TrailingScheduled = true;
                delayMs = Math.Max(25L, windowMs - elapsed);
                scheduleTrailing = true;
            }
            else
            {
                state.PendingTrailing = true;
            }
        }

        if (emitImmediately)
        {
            EmitTransientInvalidationNow(normalizedResource, targetAccountId);
            return;
        }

        if (scheduleTrailing)
        {
            _ = FlushTrailingInvalidationAsync(key, state, targetAccountId, delayMs);
        }
    }

    /// <summary>
    /// 延迟执行尾沿合并失效推送, 确保突发写操作结束后前端仍能收到最终一致信号
    /// </summary>
    /// <param name="key">节流分组键</param>
    /// <param name="state">节流状态对象</param>
    /// <param name="targetAccountId">目标账号标识</param>
    /// <param name="delayMs">等待毫秒数</param>
    /// <returns>异步任务</returns>
    private async Task FlushTrailingInvalidationAsync(
        CoalesceKey key,
        CoalesceState state,
        long? targetAccountId,
        long delayMs)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(delayMs), disposeCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        var shouldEmit = false;
        lock (state.Sync)
        {
            state.TrailingScheduled = false;
            if (state.PendingTrailing)
            {
                state.PendingTrailing = false;
                state.LastEmittedTickMs = Environment.TickCount64;
                shouldEmit = true;
            }
        }

        if (shouldEmit)
        {
            EmitTransientInvalidationNow(key.Resource, targetAccountId);
        }
    }

    /// <summary>
    /// 立即向匹配的活跃 SSE 连接写入瞬态失效帧
    /// </summary>
    /// <param name="resource">失效资源标识</param>
    /// <param name="targetAccountId">目标账号标识</param>
    private void EmitTransientInvalidationNow(string resource, long? targetAccountId)
    {
        if (Volatile.Read(ref disposed) != 0 || streams.IsEmpty)
        {
            return;
        }

        var seq = Interlocked.Increment(ref transientSequence);
        var frame = new DesktopTransientInvalidationFrame(
            1,
            $"live-{seq.ToString(CultureInfo.InvariantCulture)}",
            resource,
            DateTimeOffset.UtcNow.ToString("O"));
        var json = JsonSerializer.Serialize(frame, KernelJsonContext.Default.DesktopTransientInvalidationFrame);
        var signal = new DesktopRealtimeSignal(DesktopRealtimeSignalKind.Invalidation, PayloadJson: json);
        foreach (var reg in streams.Values)
        {
            if (targetAccountId is null || reg.AccountId == targetAccountId.Value)
            {
                reg.TryWrite(signal);
            }
        }
    }

    /// <summary>
    /// 根据监控订阅状态立即下发 paused 或 forbidden 状态帧, 或唤醒后台共享采样循环
    /// </summary>
    /// <param name="reg">连接注册对象</param>
    /// <param name="monitor">已校验的监控订阅配置</param>
    private void ApplyInitialMonitorState(StreamRegistration reg, DesktopMonitorSubscriptionPayload monitor)
    {
        if (monitor.Interval == 0)
        {
            reg.TryWrite(new DesktopRealtimeSignal(
                DesktopRealtimeSignalKind.Monitor,
                SerializeStatusFrame("paused")));
            return;
        }

        if (!reg.CanReadMonitor)
        {
            reg.TryWrite(new DesktopRealtimeSignal(
                DesktopRealtimeSignalKind.Monitor,
                SerializeStatusFrame("forbidden")));
            return;
        }

        EnsureMonitorLoopStarted();
        SignalMonitorWake();
    }

    /// <summary>
    /// 注销已断开的桌面 SSE 连接并关闭其专属通道
    /// </summary>
    /// <param name="streamId">待注销流标识</param>
    private void UnregisterStream(string streamId)
    {
        if (streams.TryRemove(streamId, out var reg))
        {
            reg.Channel.Writer.TryComplete();
            SignalMonitorWake();
        }
    }

    /// <summary>
    /// 按需启动共享宿主机监控采样后台循环, 无订阅者时自动退出
    /// </summary>
    private void EnsureMonitorLoopStarted()
    {
        if (Volatile.Read(ref disposed) != 0)
        {
            return;
        }

        lock (monitorLoopLock)
        {
            if (monitorLoopTask is not null && !monitorLoopTask.IsCompleted)
            {
                return;
            }

            monitorLoopTask = Task.Run(() => RunMonitorLoopAsync(disposeCts.Token));
        }
    }

    /// <summary>
    /// 唤醒正在等待下一采样周期的监控循环
    /// </summary>
    private void SignalMonitorWake()
    {
        try
        {
            monitorWake.Release();
        }
        catch (ObjectDisposedException)
        {
            // 释放阶段忽略唤醒
        }
        catch (SemaphoreFullException)
        {
            // 已存在待处理唤醒信号
        }
    }

    /// <summary>
    /// 按所有活跃订阅者的需求执行共享采样并将结果扇出到对应连接, 全部退订后自动停止
    /// </summary>
    /// <param name="ct">宿主释放取消令牌</param>
    /// <returns>后台循环任务</returns>
    private async Task RunMonitorLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            // 排空冗余唤醒计数, 防止高频订阅变更导致空转
            while (monitorWake.CurrentCount > 0 && monitorWake.Wait(0))
            {
            }

            var nowMs = Environment.TickCount64;
            var dueSummary = new List<StreamRegistration>();
            var dueDetailed = new List<(StreamRegistration Reg, DesktopMonitorSubscriptionPayload Sub)>();
            var minWaitMs = long.MaxValue;
            var anyActive = false;

            foreach (var reg in streams.Values)
            {
                var (sub, canRead, nextDueMs) = reg.ReadMonitorSchedule();
                if (sub is null || sub.Interval <= 0 || !canRead)
                {
                    continue;
                }

                anyActive = true;
                var remaining = nextDueMs - nowMs;
                if (remaining <= 0)
                {
                    if (sub.Query is null || sub.Query.SummaryOnly == true)
                    {
                        dueSummary.Add(reg);
                    }
                    else
                    {
                        dueDetailed.Add((reg, sub));
                    }
                }
                else if (remaining < minWaitMs)
                {
                    minWaitMs = remaining;
                }
            }

            if (!anyActive)
            {
                // 无监控订阅者时立即退出循环, 空闲零开销
                break;
            }

            try
            {
                if (dueSummary.Count > 0)
                {
                    await SampleAndBroadcastSummaryAsync(dueSummary, ct).ConfigureAwait(false);
                }

                if (dueDetailed.Count > 0)
                {
                    await SampleAndBroadcastDetailedAsync(dueDetailed, ct).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogDebug(ex, "Desktop realtime monitor broadcast tick skipped");
            }

            // 重新计算下一次最近唤醒等待时间
            var afterMs = Environment.TickCount64;
            minWaitMs = long.MaxValue;
            var stillActive = false;
            foreach (var reg in streams.Values)
            {
                var (sub, canRead, nextDueMs) = reg.ReadMonitorSchedule();
                if (sub is null || sub.Interval <= 0 || !canRead)
                {
                    continue;
                }

                stillActive = true;
                var remaining = nextDueMs - afterMs;
                if (remaining < minWaitMs)
                {
                    minWaitMs = remaining;
                }
            }

            if (!stillActive)
            {
                break;
            }

            var waitMs = (int)Math.Clamp(minWaitMs, 100L, 5000L);
            try
            {
                await monitorWake.WaitAsync(waitMs, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
        }
    }

    /// <summary>
    /// 采集一次整机摘要并广播给所有本轮到期的仅摘要订阅者 (多小组件和多标签页共享一次采样)
    /// </summary>
    /// <param name="subscribers">本轮到期的摘要订阅连接列表</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步任务</returns>
    private async Task SampleAndBroadcastSummaryAsync(List<StreamRegistration> subscribers, CancellationToken ct)
    {
        var query = new HostMonitorSnapshotQuery(
            Limit: 1,
            CallerPid: Environment.ProcessId,
            SummaryOnly: true,
            Streaming: true);
        var (snapshot, connected) = await TrySampleSnapshotAsync(query, ct).ConfigureAwait(false);
        var completedAt = Environment.TickCount64;

        if (snapshot is null)
        {
            var unavailableJson = SerializeStatusFrame("unavailable");
            var signal = new DesktopRealtimeSignal(DesktopRealtimeSignalKind.Monitor, unavailableJson);
            foreach (var reg in subscribers)
            {
                reg.AdvanceMonitorDue(completedAt);
                reg.TryWrite(signal);
            }

            return;
        }

        var sampleNode = BuildNormalizedMonitorNode(snapshot, connected, allowSudo: false, sudoElevated: false, summaryOnly: true);
        var frameJson = JsonSerializer.Serialize(
            new DesktopMonitorSampleFrame("summary", sampleNode),
            KernelJsonContext.Default.DesktopMonitorSampleFrame);
        var frameSignal = new DesktopRealtimeSignal(DesktopRealtimeSignalKind.Monitor, frameJson);
        foreach (var reg in subscribers)
        {
            reg.AdvanceMonitorDue(completedAt);
            reg.TryWrite(frameSignal);
        }
    }

    /// <summary>
    /// 为本轮到期的完整快照订阅者采集带筛选排序的进程快照并按个人 Sudo 状态推送
    /// </summary>
    /// <param name="subscribers">本轮到期的完整快照订阅列表</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步任务</returns>
    private async Task SampleAndBroadcastDetailedAsync(
        List<(StreamRegistration Reg, DesktopMonitorSubscriptionPayload Sub)> subscribers,
        CancellationToken ct)
    {
        foreach (var (reg, sub) in subscribers)
        {
            if (ct.IsCancellationRequested)
            {
                break;
            }

            var q = sub.Query;
            var query = new HostMonitorSnapshotQuery(
                Search: q?.Search,
                User: q?.User,
                State: q?.State,
                SortBy: q?.SortBy,
                SortOrder: q?.SortOrder,
                Limit: q?.Limit ?? 300,
                CallerPid: Environment.ProcessId,
                SummaryOnly: false,
                Streaming: true);
            var (snapshot, connected) = await TrySampleSnapshotAsync(query, ct).ConfigureAwait(false);
            var completedAt = Environment.TickCount64;
            reg.AdvanceMonitorDue(completedAt);

            if (snapshot is null)
            {
                reg.TryWrite(new DesktopRealtimeSignal(
                    DesktopRealtimeSignalKind.Monitor,
                    SerializeStatusFrame("unavailable")));
                continue;
            }

            var (allowSudo, sudoElevated) = reg.ReadSudoState();
            var sampleNode = BuildNormalizedMonitorNode(snapshot, connected, allowSudo, sudoElevated, summaryOnly: false);
            var frameJson = JsonSerializer.Serialize(
                new DesktopMonitorSampleFrame("snapshot", sampleNode),
                KernelJsonContext.Default.DesktopMonitorSampleFrame);
            reg.TryWrite(new DesktopRealtimeSignal(DesktopRealtimeSignalKind.Monitor, frameJson));
        }
    }

    /// <summary>
    /// 优先通过特权守护桥接采集宿主机资源快照, 不可用时平滑回退至本地采样器
    /// </summary>
    /// <param name="query">采样筛选参数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>快照对象与特权守护进程连接状态</returns>
    private async Task<(HostResourceSnapshot? Snapshot, bool HostAgentConnected)> TrySampleSnapshotAsync(
        HostMonitorSnapshotQuery query,
        CancellationToken ct)
    {
        using var sampleCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        sampleCts.CancelAfter(SampleTimeout);
        var token = sampleCts.Token;
        var json = HostBridgeJsonContext.Default;
        var connected = hostBridge.IsSocketPresent;
        HostResourceSnapshot? snapshot = null;

        if (connected)
        {
            try
            {
                var payload = JsonSerializer.Serialize(query, json.HostMonitorSnapshotQuery);
                snapshot = await hostBridge.InvokeAsync(
                    "host.monitor.snapshot",
                    payload,
                    json.HostResourceSnapshot,
                    token).ConfigureAwait(false);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is System.Net.Sockets.SocketException or
                IOException or HostBridgeException or OperationCanceledException)
            {
                connected = false;
            }
        }

        if (snapshot is null)
        {
            try
            {
                snapshot = await monitorService.GetSnapshotAsync(query, false, token).ConfigureAwait(false);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogDebug(ex, "Desktop realtime monitor sampling failed");
                return (null, false);
            }
        }

        return (snapshot, connected);
    }

    /// <summary>
    /// 将宿主机快照序列化并规范化字段名以匹配前端解析契约 (loadAvg1m/5m/15m 与 memoryBytes)
    /// </summary>
    /// <param name="snapshot">原始宿主机快照</param>
    /// <param name="hostAgentConnected">守护进程是否已连接</param>
    /// <param name="allowSudo">是否允许 Sudo</param>
    /// <param name="sudoElevated">当前是否处于 Sudo 提权态</param>
    /// <param name="summaryOnly">是否精简为仅摘要载荷</param>
    /// <returns>标准化 JSON 对象</returns>
    internal static JsonObject BuildNormalizedMonitorNode(
        HostResourceSnapshot snapshot,
        bool hostAgentConnected,
        bool allowSudo,
        bool sudoElevated,
        bool summaryOnly)
    {
        var node = JsonSerializer.SerializeToNode(snapshot, HostBridgeJsonContext.Default.HostResourceSnapshot)!.AsObject();
        node["hostAgentConnected"] = hostAgentConnected;

        if (node["cpu"] is JsonObject cpu)
        {
            if (cpu["loadAvg1m"] is null && cpu["loadAvg1"] is not null)
            {
                cpu["loadAvg1m"] = cpu["loadAvg1"]!.DeepClone();
            }

            if (cpu["loadAvg5m"] is null && cpu["loadAvg5"] is not null)
            {
                cpu["loadAvg5m"] = cpu["loadAvg5"]!.DeepClone();
            }

            if (cpu["loadAvg15m"] is null && cpu["loadAvg15"] is not null)
            {
                cpu["loadAvg15m"] = cpu["loadAvg15"]!.DeepClone();
            }
        }

        if (summaryOnly)
        {
            var summary = new JsonObject
            {
                ["sampledAtUtc"] = node["sampledAtUtc"]?.DeepClone(),
                ["hostAgentConnected"] = hostAgentConnected,
                ["cpu"] = node["cpu"]?.DeepClone(),
                ["memory"] = node["memory"]?.DeepClone(),
                ["disks"] = node["disks"]?.DeepClone(),
                ["networks"] = node["networks"]?.DeepClone(),
            };
            return summary;
        }

        if (node["users"] is JsonArray users)
        {
            foreach (var entry in users)
            {
                if (entry is JsonObject userObj && userObj["memoryBytes"] is null && userObj["memoryRssBytes"] is not null)
                {
                    userObj["memoryBytes"] = userObj["memoryRssBytes"]!.DeepClone();
                }
            }
        }

        node["allowSudo"] = allowSudo;
        node["sudoElevated"] = sudoElevated;
        node["canManage"] = true;
        return node;
    }

    /// <summary>
    /// 序列化监控状态变更帧
    /// </summary>
    /// <param name="state">状态名</param>
    /// <returns>JSON 文本</returns>
    private static string SerializeStatusFrame(string state) =>
        JsonSerializer.Serialize(
            new DesktopMonitorStatusFrame("status", state),
            KernelJsonContext.Default.DesktopMonitorStatusFrame);

    /// <summary>
    /// 停止按需采样循环并释放内部同步原语
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        disposeCts.Cancel();
        foreach (var pair in streams)
        {
            if (streams.TryRemove(pair.Key, out var reg))
            {
                reg.Channel.Writer.TryComplete();
            }
        }

        monitorWake.Dispose();
        disposeCts.Dispose();
    }

    /// <summary>
    /// 标识按资源与目标账号分组的瞬态失效节流键
    /// </summary>
    /// <param name="Resource">失效资源名</param>
    /// <param name="AccountId">目标账号标识 (0 表示全员)</param>
    private readonly record struct CoalesceKey(string Resource, long AccountId);

    /// <summary>
    /// 保存单个资源分组的节流合并时间与尾沿调度标记
    /// </summary>
    private sealed class CoalesceState
    {
        /// <summary>
        /// 保护节流时间与尾沿状态的互斥锁
        /// </summary>
        internal readonly Lock Sync = new();

        /// <summary>
        /// 上一次发送瞬态失效事件时的单调时钟毫秒数
        /// </summary>
        internal long LastEmittedTickMs;

        /// <summary>
        /// 窗口期内是否累计了待发送的尾沿事件
        /// </summary>
        internal bool PendingTrailing;

        /// <summary>
        /// 是否已调度尾沿延迟刷新任务
        /// </summary>
        internal bool TrailingScheduled;
    }

    /// <summary>
    /// 表示一条已注册的活跃桌面 SSE 连接句柄
    /// </summary>
    /// <param name="streamId">服务端分配的连接唯一标识</param>
    /// <param name="reader">实时消息只读通道</param>
    /// <param name="dispose">释放注册的回调</param>
    internal sealed class StreamHandle(string streamId, ChannelReader<DesktopRealtimeSignal> reader, Action dispose) : IDisposable
    {
        /// <summary>
        /// 防止重复注销的状态位
        /// </summary>
        private int closed;

        /// <summary>
        /// 获取连接唯一标识
        /// </summary>
        internal string StreamId => streamId;

        /// <summary>
        /// 获取实时消息通道读取器
        /// </summary>
        internal ChannelReader<DesktopRealtimeSignal> Reader => reader;

        /// <summary>
        /// 注销连接并释放通道
        /// </summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref closed, 1) == 0)
            {
                dispose();
            }
        }
    }

    /// <summary>
    /// 维护单条活跃桌面 SSE 连接的权限快照, 监控订阅计划与有界发送通道
    /// </summary>
    private sealed class StreamRegistration
    {
        /// <summary>
        /// 保护可变权限与监控订阅字段的互斥锁
        /// </summary>
        private readonly Lock sync = new();

        /// <summary>
        /// 当前是否管理员
        /// </summary>
        private bool isAdmin;

        /// <summary>
        /// 当前是否允许读取宿主机资源监控
        /// </summary>
        private bool canReadMonitor;

        /// <summary>
        /// 当前账号是否允许 Sudo
        /// </summary>
        private bool allowSudo;

        /// <summary>
        /// 当前会话是否处于 Sudo 短时提权态
        /// </summary>
        private bool sudoElevated;

        /// <summary>
        /// 当前监控订阅配置
        /// </summary>
        private DesktopMonitorSubscriptionPayload? monitor;

        /// <summary>
        /// 下次监控采样到期单调时钟毫秒数
        /// </summary>
        private long nextMonitorDueMs;

        /// <summary>
        /// 初始化活跃连接注册记录
        /// </summary>
        /// <param name="streamId">连接唯一标识</param>
        /// <param name="accountId">归属账号标识</param>
        /// <param name="isAdmin">是否管理员</param>
        /// <param name="canReadMonitor">是否拥有监控读取权限</param>
        /// <param name="allowSudo">是否允许 Sudo</param>
        /// <param name="sudoElevated">当前是否已提权</param>
        /// <param name="initialMonitor">可选初始监控订阅</param>
        internal StreamRegistration(
            string streamId,
            long accountId,
            bool isAdmin,
            bool canReadMonitor,
            bool allowSudo,
            bool sudoElevated,
            DesktopMonitorSubscriptionPayload? initialMonitor)
        {
            StreamId = streamId;
            AccountId = accountId;
            this.isAdmin = isAdmin;
            this.canReadMonitor = canReadMonitor;
            this.allowSudo = allowSudo;
            this.sudoElevated = sudoElevated;
            monitor = initialMonitor;
            nextMonitorDueMs = 0;
            Channel = System.Threading.Channels.Channel.CreateBounded<DesktopRealtimeSignal>(
                new BoundedChannelOptions(64)
                {
                    SingleReader = true,
                    SingleWriter = false,
                    FullMode = BoundedChannelFullMode.DropOldest,
                });
        }

        /// <summary>
        /// 获取连接唯一标识
        /// </summary>
        internal string StreamId { get; }

        /// <summary>
        /// 获取连接归属账号标识
        /// </summary>
        internal long AccountId { get; }

        /// <summary>
        /// 获取连接专属有界消息通道
        /// </summary>
        internal Channel<DesktopRealtimeSignal> Channel { get; }

        /// <summary>
        /// 获取当前管理员标记
        /// </summary>
        internal bool IsAdmin
        {
            get
            {
                lock (sync)
                {
                    return isAdmin;
                }
            }
        }

        /// <summary>
        /// 获取当前监控读取授权标记
        /// </summary>
        internal bool CanReadMonitor
        {
            get
            {
                lock (sync)
                {
                    return canReadMonitor;
                }
            }
        }

        /// <summary>
        /// 判断连接当前是否处于活跃且已授权的监控订阅状态
        /// </summary>
        internal bool HasActiveMonitorSubscription
        {
            get
            {
                lock (sync)
                {
                    return canReadMonitor && monitor is { Interval: > 0 };
                }
            }
        }

        /// <summary>
        /// 同步连接权限与 Sudo 快照, 当存在活跃监控订阅且权限刚被撤销时返回 true
        /// </summary>
        /// <param name="nextIsAdmin">最新管理员标记</param>
        /// <param name="nextCanReadMonitor">最新监控权限标记</param>
        /// <param name="nextAllowSudo">最新 Sudo 允许标记</param>
        /// <param name="nextSudoElevated">最新 Sudo 提权标记</param>
        /// <returns>是否发生了监控授权撤销</returns>
        internal bool UpdateAccess(bool nextIsAdmin, bool nextCanReadMonitor, bool nextAllowSudo, bool nextSudoElevated)
        {
            lock (sync)
            {
                var wasAllowedWithSub = canReadMonitor && monitor is { Interval: > 0 };
                isAdmin = nextIsAdmin;
                canReadMonitor = nextCanReadMonitor;
                allowSudo = nextAllowSudo;
                sudoElevated = nextSudoElevated;
                return wasAllowedWithSub && !nextCanReadMonitor;
            }
        }

        /// <summary>
        /// 更新监控订阅配置并将下次到期时间重置为立即采样
        /// </summary>
        /// <param name="nextMonitor">新的监控订阅配置</param>
        internal void SetMonitor(DesktopMonitorSubscriptionPayload? nextMonitor)
        {
            lock (sync)
            {
                monitor = nextMonitor;
                nextMonitorDueMs = 0;
            }
        }

        /// <summary>
        /// 原子读取监控调度所需的订阅配置, 授权状态与下次到期时间
        /// </summary>
        /// <returns>订阅配置, 授权状态与到期时钟元组</returns>
        internal (DesktopMonitorSubscriptionPayload? Monitor, bool CanReadMonitor, long NextDueMs) ReadMonitorSchedule()
        {
            lock (sync)
            {
                return (monitor, canReadMonitor, nextMonitorDueMs);
            }
        }

        /// <summary>
        /// 按固定目标节拍推进本次采样后的下一次到期时钟, 避免采样耗时累积导致周期漂移
        /// </summary>
        /// <param name="completedTickMs">本次采样完成时的单调时钟毫秒数</param>
        internal void AdvanceMonitorDue(long completedTickMs)
        {
            lock (sync)
            {
                if (monitor is { Interval: > 0 })
                {
                    var baseline = nextMonitorDueMs > 0 ? nextMonitorDueMs : completedTickMs;
                    var next = baseline + monitor.Interval;
                    if (next <= completedTickMs)
                    {
                        var missedSteps = ((completedTickMs - baseline) / monitor.Interval) + 1;
                        next = baseline + (missedSteps * monitor.Interval);
                    }

                    nextMonitorDueMs = next;
                }
            }
        }

        /// <summary>
        /// 读取当前连接的 Sudo 状态快照
        /// </summary>
        /// <returns>是否允许 Sudo 与当前是否已提权元组</returns>
        internal (bool AllowSudo, bool SudoElevated) ReadSudoState()
        {
            lock (sync)
            {
                return (allowSudo, sudoElevated);
            }
        }

        /// <summary>
        /// 非阻塞写入一条实时信号到连接通道
        /// </summary>
        /// <param name="signal">待投递信号</param>
        internal void TryWrite(DesktopRealtimeSignal signal) => Channel.Writer.TryWrite(signal);
    }
}
