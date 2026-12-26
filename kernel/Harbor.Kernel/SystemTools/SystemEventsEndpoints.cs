using System.Text.Json;
using Harbor.HostBridge;
using Harbor.Kernel.Configuration;
using Harbor.Kernel.Contracts;
using Harbor.Kernel.Packages;
using Harbor.Sqlite;

namespace Harbor.Kernel.Core;

/// <summary>
/// 暴露基于持久化内核事件总线的桌面实时 SSE 推送与版本快照端点
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 默认 SSE 心跳间隔
    /// </summary>
    private static readonly TimeSpan DesktopSseHeartbeatInterval = TimeSpan.FromSeconds(20);

    /// <summary>
    /// 挂载桌面与系统实时事件推送端点
    /// </summary>
    /// <param name="app">应用实例</param>
    /// <param name="db">核心数据库</param>
    /// <param name="keys">用途密钥</param>
    /// <param name="options">内核配置</param>
    /// <param name="hostBridge">宿主机特权守护桥接客户端</param>
    internal static void MapSystemEvents(
        WebApplication app,
        SqliteDatabase db,
        MasterKeyProvider keys,
        KernelOptions options,
        IHarborHostBridge hostBridge)
    {
        app.MapGet("/api/system/events/stream", Invoke(api => api.StreamDesktopEventsAsync()));
        app.MapGet("/api/desktop/events/stream", Invoke(api => api.StreamDesktopEventsAsync()));
        app.MapGet("/api/desktop/events/versions", Invoke(api => api.GetDesktopEventVersionsAsync()));

        RequestDelegate Invoke(Func<CoreApi, Task> handler) => async http =>
        {
            var api = new CoreApi(http, db, keys, options, hostBridge);
            await handler(api).ConfigureAwait(false);
        };
    }

    /// <summary>
    /// 解析共享的持久化内核事件总线实例
    /// </summary>
    /// <returns>内核事件总线或空值</returns>
    private KernelEventBus? ResolveEventBus() =>
        context.RequestServices.GetService<KernelEventBus>() ??
        context.RequestServices.GetService<KernelSdkSocketHost>()?.EventBus;

    /// <summary>
    /// 分页回放指定游标之后的全部持久化事件, 避免单页截断丢事件
    /// </summary>
    /// <param name="eventBus">事件总线实例</param>
    /// <param name="afterSequence">起始已确认游标</param>
    /// <param name="callerAccountId">可选调用方账号过滤标识 (非管理员传入自身账号 ID)</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>回放后的最新游标与会话是否仍有效</returns>
    private async Task<(long Sequence, bool SessionValid)> ReplayDesktopEventsAsync(
        KernelEventBus eventBus,
        long afterSequence,
        long? callerAccountId,
        CancellationToken ct)
    {
        const int pageSize = 100;
        var current = afterSequence;
        var activeAccountFilter = callerAccountId;
        while (!ct.IsCancellationRequested)
        {
            var page = await eventBus.PollAsync("*", current, pageSize, ct, activeAccountFilter).ConfigureAwait(false);
            if (page.Items.Count == 0)
            {
                break;
            }

            foreach (var evt in page.Items)
            {
                if (evt.Id <= current)
                {
                    continue;
                }

                current = evt.Id;
                await WriteDesktopEventFrameAsync(
                    new DesktopSseEventFrame(
                        1,
                        $"evt-{evt.Id}",
                        evt.Id.ToString(),
                        "data.changed",
                        DateTimeOffset.FromUnixTimeMilliseconds(evt.CreatedAtMs).ToString("O"),
                        Resource: evt.Topic),
                    ct).ConfigureAwait(false);
            }

            if (page.Items.Count < pageSize)
            {
                break;
            }

            // 长分页回放期间每页复核会话有效性并刷新管理员降权状态
            if (await Authenticate(null, admin: false).ConfigureAwait(false) is not null)
            {
                return (current, false);
            }

            activeAccountFilter = User.Profile.IsAdmin ? null : SnowflakeId.Parse(User.Profile.Id);
        }

        return (current, true);
    }

    /// <summary>
    /// 按已登录会话推送持久化事件流 (不透传跨账号原始载荷, 并定期复核会话有效性)
    /// </summary>
    /// <returns>异步流式响应任务</returns>
    private async Task StreamDesktopEventsAsync()
    {
        var denied = await Authenticate(null, admin: false).ConfigureAwait(false);
        if (denied is not null)
        {
            await denied.ExecuteAsync(context).ConfigureAwait(false);
            return;
        }

        var eventBus = ResolveEventBus();
        if (eventBus is null)
        {
            await Error(503, "event_bus_unavailable").ExecuteAsync(context).ConfigureAwait(false);
            return;
        }

        var ct = context.RequestAborted;
        var cursorText = context.Request.Query["cursor"].ToString();
        long.TryParse(cursorText, out var lastSequence);
        if (lastSequence < 0)
        {
            lastSequence = 0;
        }

        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = "text/event-stream; charset=utf-8";
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["X-Accel-Buffering"] = "no";

        long? callerAccountId = User.Profile.IsAdmin ? null : SnowflakeId.Parse(User.Profile.Id);
        // 先建立实时订阅再分页回放历史游标, 避免切换窗口丢失事件
        using var subscription = eventBus.Subscribe("*", capacity: 512);
        try
        {
            if (lastSequence > 0)
            {
                var replayed = await ReplayDesktopEventsAsync(eventBus, lastSequence, callerAccountId, ct).ConfigureAwait(false);
                lastSequence = replayed.Sequence;
                if (!replayed.SessionValid)
                {
                    await WriteDesktopEventFrameAsync(
                        new DesktopSseEventFrame(1, $"revoked-{lastSequence}", lastSequence.ToString(), "session.revoked", DateTimeOffset.UtcNow.ToString("O")),
                        ct).ConfigureAwait(false);
                    return;
                }
            }
            else
            {
                var opsDb = context.RequestServices.GetKeyedService<SqliteDatabase>("Ops");
                if (opsDb is not null)
                {
                    lastSequence = callerAccountId.HasValue
                        ? await opsDb.QueryScalarInt64Async(
                            "SELECT coalesce(max(sequence), 0) FROM os_event_log WHERE account_id = 0 OR account_id = $accountId;",
                            p => p.AddWithValue("$accountId", callerAccountId.Value),
                            cancellationToken: ct).ConfigureAwait(false)
                        : await opsDb.QueryScalarInt64Async(
                            "SELECT coalesce(max(sequence), 0) FROM os_event_log;",
                            cancellationToken: ct).ConfigureAwait(false);
                }

                await WriteDesktopEventFrameAsync(
                    new DesktopSseEventFrame(
                        1,
                        $"hb-{lastSequence}",
                        lastSequence.ToString(),
                        "heartbeat",
                        DateTimeOffset.UtcNow.ToString("O")),
                    ct).ConfigureAwait(false);
            }

            while (!ct.IsCancellationRequested)
            {
                using var heartbeatCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                heartbeatCts.CancelAfter(DesktopSseHeartbeatInterval);
                try
                {
                    var hasItem = await subscription.Reader.WaitToReadAsync(heartbeatCts.Token).ConfigureAwait(false);
                    if (!hasItem)
                    {
                        break;
                    }

                    // 先清空当前通道信号再回放持久化日志, 确保回放期间新写入的事件仍会触发下次唤醒
                    while (subscription.Reader.TryRead(out _))
                    {
                    }

                    // 实时事件到达前复核会话是否已被吊销或管理员已被降权
                    if (await Authenticate(null, admin: false).ConfigureAwait(false) is not null)
                    {
                        await WriteDesktopEventFrameAsync(
                            new DesktopSseEventFrame(
                                1,
                                $"revoked-{lastSequence}",
                                lastSequence.ToString(),
                                "session.revoked",
                                DateTimeOffset.UtcNow.ToString("O")),
                            ct).ConfigureAwait(false);
                        break;
                    }

                    callerAccountId = User.Profile.IsAdmin ? null : SnowflakeId.Parse(User.Profile.Id);
                    var replayed = await ReplayDesktopEventsAsync(eventBus, lastSequence, callerAccountId, ct).ConfigureAwait(false);
                    lastSequence = replayed.Sequence;
                    if (!replayed.SessionValid)
                    {
                        await WriteDesktopEventFrameAsync(
                            new DesktopSseEventFrame(
                                1,
                                $"revoked-{lastSequence}",
                                lastSequence.ToString(),
                                "session.revoked",
                                DateTimeOffset.UtcNow.ToString("O")),
                            ct).ConfigureAwait(false);
                        break;
                    }
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    if (await Authenticate(null, admin: false).ConfigureAwait(false) is not null)
                    {
                        await WriteDesktopEventFrameAsync(
                            new DesktopSseEventFrame(
                                1,
                                $"revoked-{lastSequence}",
                                lastSequence.ToString(),
                                "session.revoked",
                                DateTimeOffset.UtcNow.ToString("O")),
                            ct).ConfigureAwait(false);
                        break;
                    }

                    callerAccountId = User.Profile.IsAdmin ? null : SnowflakeId.Parse(User.Profile.Id);
                    // 心跳同时兜底补齐任何极端并发下未及时唤醒的持久化事件
                    var replayed = await ReplayDesktopEventsAsync(eventBus, lastSequence, callerAccountId, ct).ConfigureAwait(false);
                    lastSequence = replayed.Sequence;
                    if (!replayed.SessionValid)
                    {
                        await WriteDesktopEventFrameAsync(
                            new DesktopSseEventFrame(
                                1,
                                $"revoked-{lastSequence}",
                                lastSequence.ToString(),
                                "session.revoked",
                                DateTimeOffset.UtcNow.ToString("O")),
                            ct).ConfigureAwait(false);
                        break;
                    }

                    await WriteDesktopEventFrameAsync(
                        new DesktopSseEventFrame(
                            1,
                            $"hb-{lastSequence}-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}",
                            lastSequence.ToString(),
                            "heartbeat",
                            DateTimeOffset.UtcNow.ToString("O")),
                        ct).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // 客户端主动断开连接属于正常生命周期结束
        }
    }

    /// <summary>
    /// 返回基于持久化事件日志的最新游标与按主题聚合的版本快照 (非管理员仅返回系统公共主题)
    /// </summary>
    /// <returns>异步响应任务</returns>
    private async Task GetDesktopEventVersionsAsync()
    {
        context.Response.Headers.CacheControl = "no-store";
        var denied = await Authenticate(null, admin: false).ConfigureAwait(false);
        if (denied is not null)
        {
            await denied.ExecuteAsync(context).ConfigureAwait(false);
            return;
        }

        var opsDb = context.RequestServices.GetKeyedService<SqliteDatabase>("Ops");
        if (opsDb is null)
        {
            await Results.Json(
                new DesktopPushVersionsResponse(1, "0", [], []),
                KernelJsonContext.Default.DesktopPushVersionsResponse).ExecuteAsync(context).ConfigureAwait(false);
            return;
        }

        var rows = User.Profile.IsAdmin
            ? await opsDb.QueryListAsync("""
                SELECT topic, max(sequence)
                FROM os_event_log
                GROUP BY topic
                ORDER BY max(sequence) DESC
                LIMIT 128;
                """,
                row => new DesktopPushVersionDto(row.GetString(0), row.GetInt64(1).ToString()),
                cancellationToken: context.RequestAborted).ConfigureAwait(false)
            : await opsDb.QueryListAsync("""
                SELECT topic, max(sequence)
                FROM os_event_log
                WHERE account_id = 0 OR account_id = $accountId
                GROUP BY topic
                ORDER BY max(sequence) DESC
                LIMIT 128;
                """,
                row => new DesktopPushVersionDto(row.GetString(0), row.GetInt64(1).ToString()),
                p => p.AddWithValue("$accountId", SnowflakeId.Parse(User.Profile.Id)),
                cancellationToken: context.RequestAborted).ConfigureAwait(false);

        var maxSeq = rows.Count > 0 ? rows.Max(static x => long.Parse(x.Version)) : 0L;
        var response = new DesktopPushVersionsResponse(
            1,
            maxSeq.ToString(),
            rows.ToArray(),
            rows.Select(static x => x.Resource).Distinct(StringComparer.Ordinal).ToArray());

        await Results.Json(response, KernelJsonContext.Default.DesktopPushVersionsResponse)
            .ExecuteAsync(context)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// 将单条桌面事件帧编码为标准 SSE 文本块并立即刷新到客户端
    /// </summary>
    /// <param name="frame">待发送的事件帧</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步写入任务</returns>
    private async Task WriteDesktopEventFrameAsync(DesktopSseEventFrame frame, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(frame, KernelJsonContext.Default.DesktopSseEventFrame);
        await context.Response.WriteAsync($"id: {frame.Cursor}\ndata: {json}\n\n", ct).ConfigureAwait(false);
        await context.Response.Body.FlushAsync(ct).ConfigureAwait(false);
    }
}
