using System.Globalization;
using System.Text.Json;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Configuration;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Packages;
using MistyBerry.Kernel.SystemTools;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 暴露基于持久化内核事件总线与内存实时广播中心的桌面统一 SSE 推送, 动态订阅与版本快照端点
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 默认 SSE 心跳间隔
    /// </summary>
    private static readonly TimeSpan DesktopSseHeartbeatInterval = TimeSpan.FromSeconds(20);

    /// <summary>
    /// 高频监控流推送期间的最小会话与权限复核周期 (避免每秒重复查库同时保证 5 秒内感知撤权)
    /// </summary>
    private const long RealtimeAuthCheckIntervalMs = 5_000;

    /// <summary>
    /// 声明当前内核 SSE 统一通道支持的实时能力集合
    /// </summary>
    private const string DesktopStreamCapabilitiesHeader = "monitor,notification,invalidation";

    /// <summary>
    /// 挂载桌面与系统实时事件推送及动态订阅端点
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
        IMistyBerryHostBridge hostBridge)
    {
        app.MapGet("/api/system/events/stream", Invoke(api => api.StreamDesktopEventsAsync()));
        app.MapGet("/api/desktop/events/stream", Invoke(api => api.StreamDesktopEventsAsync()));
        app.MapGet("/api/desktop/events/versions", Invoke(api => api.GetDesktopEventVersionsAsync()));
        app.MapPost("/api/desktop/events/subscription", Invoke(api => api.UpdateDesktopStreamSubscriptionAsync()));
        app.MapPost("/api/system/events/subscription", Invoke(api => api.UpdateDesktopStreamSubscriptionAsync()));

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
    /// 解析共享的内存桌面实时广播中心实例
    /// </summary>
    /// <returns>内存广播中心或空值</returns>
    private DesktopRealtimeHub? ResolveRealtimeHub() =>
        context.RequestServices.GetService<DesktopRealtimeHub>();

    /// <summary>
    /// 判断当前已登录账号是否具备宿主机资源监控访问权限
    /// </summary>
    /// <returns>拥有访问权限时返回 true</returns>
    private bool CanReadHostMonitor() =>
        User.Profile.IsAdmin || MatchesAppGrant("mistyberry-resources", User.Profile.GrantedAppIds);

    /// <summary>
    /// 在不断开 SSE 长连接的情况下原位更新指定连接的监控订阅参数
    /// </summary>
    /// <returns>异步响应任务</returns>
    private async Task UpdateDesktopStreamSubscriptionAsync()
    {
        context.Response.Headers.CacheControl = "no-store";
        var denied = await Authenticate(null, admin: false).ConfigureAwait(false);
        if (denied is not null)
        {
            await denied.ExecuteAsync(context).ConfigureAwait(false);
            return;
        }

        var hub = ResolveRealtimeHub();
        if (hub is null)
        {
            await Error(503, "realtime_hub_unavailable").ExecuteAsync(context).ConfigureAwait(false);
            return;
        }

        DesktopStreamSubscriptionUpdateRequest? input;
        try
        {
            input = await JsonSerializer.DeserializeAsync(
                context.Request.Body,
                KernelJsonContext.Default.DesktopStreamSubscriptionUpdateRequest,
                context.RequestAborted).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            await Error(400, "invalid_request").ExecuteAsync(context).ConfigureAwait(false);
            return;
        }

        if (input is null || string.IsNullOrWhiteSpace(input.StreamId))
        {
            await Error(400, "invalid_request").ExecuteAsync(context).ConfigureAwait(false);
            return;
        }

        if (input.Monitor is not null && DesktopRealtimeHub.NormalizeMonitorSubscription(input.Monitor) is null)
        {
            await Error(400, "invalid_monitor_subscription").ExecuteAsync(context).ConfigureAwait(false);
            return;
        }

        var accountId = SnowflakeId.Parse(User.Profile.Id);
        var updated = hub.TryUpdateMonitorSubscription(
            input.StreamId.Trim(),
            accountId,
            input.Monitor,
            CanReadHostMonitor(),
            User.Profile.AllowSudo,
            Elevated);
        if (!updated)
        {
            await Error(404, "stream_not_found").ExecuteAsync(context).ConfigureAwait(false);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status204NoContent;
    }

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
                        evt.Id.ToString(CultureInfo.InvariantCulture),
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
    /// 按已登录会话推送统一 SSE 流, 多路复用持久化事件, 内存监控遥测, 站内信更新与瞬态失效通知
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

        // Kestrel 先等待在途请求结束, 桌面仍打开时不能只等待客户端主动断开
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted,
            context.RequestServices.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping);
        var ct = lifetime.Token;
        var cursorText = context.Request.Query["cursor"].ToString();
        long.TryParse(cursorText, out var lastSequence);
        if (lastSequence < 0)
        {
            lastSequence = 0;
        }

        var accountId = SnowflakeId.Parse(User.Profile.Id);
        long? callerAccountId = User.Profile.IsAdmin ? null : accountId;
        var realtimeHub = ResolveRealtimeHub();
        var initialMonitor = DesktopRealtimeHub.TryParseMonitorHeader(context.Request.Headers["X-Desktop-Monitor"].ToString());

        // 先建立实时订阅与内存流注册, 再写出响应头和历史游标回放, 避免窗口期丢失事件
        using var subscription = eventBus.Subscribe("*", capacity: 512);
        using var realtimeHandle = realtimeHub?.RegisterStream(
            accountId,
            User.Profile.IsAdmin,
            CanReadHostMonitor(),
            User.Profile.AllowSudo,
            Elevated,
            initialMonitor);

        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = "text/event-stream; charset=utf-8";
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["X-Accel-Buffering"] = "no";
        if (realtimeHandle is not null)
        {
            context.Response.Headers["X-MistyBerry-Stream-Id"] = realtimeHandle.StreamId;
            context.Response.Headers["X-MistyBerry-Stream-Capabilities"] = DesktopStreamCapabilitiesHeader;
        }

        CancellationTokenSource? heartbeatCts = null;
        try
        {
            if (lastSequence > 0)
            {
                var replayed = await ReplayDesktopEventsAsync(eventBus, lastSequence, callerAccountId, ct).ConfigureAwait(false);
                lastSequence = replayed.Sequence;
                if (!replayed.SessionValid)
                {
                    await WriteDesktopEventFrameAsync(
                        new DesktopSseEventFrame(1, $"revoked-{lastSequence}", lastSequence.ToString(CultureInfo.InvariantCulture), "session.revoked", DateTimeOffset.UtcNow.ToString("O")),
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
                        lastSequence.ToString(CultureInfo.InvariantCulture),
                        "heartbeat",
                        DateTimeOffset.UtcNow.ToString("O")),
                    ct).ConfigureAwait(false);
            }

            if (realtimeHub is not null)
            {
                await WriteNotificationEventAsync(realtimeHub, "heartbeat", null, ct).ConfigureAwait(false);
            }

            var lastAuthCheckMs = Environment.TickCount64;
            Task<bool>? busWait = null;
            Task<bool>? hubWait = null;
            Task? heartbeatDelay = null;
            var hubClosed = realtimeHandle is null;

            while (!ct.IsCancellationRequested)
            {
                busWait ??= subscription.Reader.WaitToReadAsync(ct).AsTask();
                if (!hubClosed && realtimeHandle is not null)
                {
                    hubWait ??= realtimeHandle.Reader.WaitToReadAsync(ct).AsTask();
                }

                if (heartbeatDelay is null)
                {
                    heartbeatCts?.Dispose();
                    heartbeatCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    heartbeatDelay = Task.Delay(DesktopSseHeartbeatInterval, heartbeatCts.Token);
                }

                var completed = hubWait is not null
                    ? await Task.WhenAny(busWait, hubWait, heartbeatDelay).ConfigureAwait(false)
                    : await Task.WhenAny(busWait, heartbeatDelay).ConfigureAwait(false);

                if (completed == hubWait && realtimeHandle is not null)
                {
                    hubWait = null;
                    var hasHubItem = await ((Task<bool>)completed).ConfigureAwait(false);
                    if (!hasHubItem)
                    {
                        hubClosed = true;
                        continue;
                    }

                    // 高频实时帧周期性复核会话与权限, 确保撤权与停用快速生效
                    var nowMs = Environment.TickCount64;
                    if (nowMs - lastAuthCheckMs >= RealtimeAuthCheckIntervalMs)
                    {
                        lastAuthCheckMs = nowMs;
                        if (await Authenticate(null, admin: false).ConfigureAwait(false) is not null)
                        {
                            await WriteDesktopEventFrameAsync(
                                new DesktopSseEventFrame(
                                    1,
                                    $"revoked-{lastSequence}",
                                    lastSequence.ToString(CultureInfo.InvariantCulture),
                                    "session.revoked",
                                    DateTimeOffset.UtcNow.ToString("O")),
                                ct).ConfigureAwait(false);
                            break;
                        }

                        callerAccountId = User.Profile.IsAdmin ? null : SnowflakeId.Parse(User.Profile.Id);
                        realtimeHub?.UpdateStreamAccess(
                            realtimeHandle.StreamId,
                            User.Profile.IsAdmin,
                            CanReadHostMonitor(),
                            User.Profile.AllowSudo,
                            Elevated);
                    }

                    var revoked = false;
                    while (realtimeHandle.Reader.TryRead(out var signal))
                    {
                        if (signal.Kind == DesktopRealtimeSignalKind.Monitor && signal.PayloadJson is not null)
                        {
                            await WriteNamedSseFrameAsync("monitor", signal.PayloadJson, ct).ConfigureAwait(false);
                        }
                        else if (signal.Kind == DesktopRealtimeSignalKind.Invalidation && signal.PayloadJson is not null)
                        {
                            await WriteNamedSseFrameAsync("invalidate", signal.PayloadJson, ct).ConfigureAwait(false);
                        }
                        else if (signal.Kind == DesktopRealtimeSignalKind.Notification && realtimeHub is not null)
                        {
                            lastAuthCheckMs = Environment.TickCount64;
                            if (await Authenticate(null, admin: false).ConfigureAwait(false) is not null)
                            {
                                await WriteDesktopEventFrameAsync(
                                    new DesktopSseEventFrame(
                                        1,
                                        $"revoked-{lastSequence}",
                                        lastSequence.ToString(CultureInfo.InvariantCulture),
                                        "session.revoked",
                                        DateTimeOffset.UtcNow.ToString("O")),
                                    ct).ConfigureAwait(false);
                                revoked = true;
                                break;
                            }

                            callerAccountId = User.Profile.IsAdmin ? null : SnowflakeId.Parse(User.Profile.Id);
                            realtimeHub.UpdateStreamAccess(
                                realtimeHandle.StreamId,
                                User.Profile.IsAdmin,
                                CanReadHostMonitor(),
                                User.Profile.AllowSudo,
                                Elevated);
                            await WriteNotificationEventAsync(
                                realtimeHub,
                                signal.NotificationEventType ?? "reset",
                                signal.CreatedInboxMessage,
                                ct).ConfigureAwait(false);
                        }
                    }

                    if (revoked)
                    {
                        break;
                    }

                    continue;
                }

                if (completed == busWait)
                {
                    busWait = null;
                    var hasItem = await ((Task<bool>)completed).ConfigureAwait(false);
                    if (!hasItem)
                    {
                        break;
                    }

                    // 先清空当前通道信号再回放持久化日志, 确保回放期间新写入的事件仍会触发下次唤醒
                    while (subscription.Reader.TryRead(out _))
                    {
                    }

                    lastAuthCheckMs = Environment.TickCount64;
                    if (await Authenticate(null, admin: false).ConfigureAwait(false) is not null)
                    {
                        await WriteDesktopEventFrameAsync(
                            new DesktopSseEventFrame(
                                1,
                                $"revoked-{lastSequence}",
                                lastSequence.ToString(CultureInfo.InvariantCulture),
                                "session.revoked",
                                DateTimeOffset.UtcNow.ToString("O")),
                            ct).ConfigureAwait(false);
                        break;
                    }

                    callerAccountId = User.Profile.IsAdmin ? null : SnowflakeId.Parse(User.Profile.Id);
                    if (realtimeHandle is not null)
                    {
                        realtimeHub?.UpdateStreamAccess(
                            realtimeHandle.StreamId,
                            User.Profile.IsAdmin,
                            CanReadHostMonitor(),
                            User.Profile.AllowSudo,
                            Elevated);
                    }

                    var replayed = await ReplayDesktopEventsAsync(eventBus, lastSequence, callerAccountId, ct).ConfigureAwait(false);
                    lastSequence = replayed.Sequence;
                    if (!replayed.SessionValid)
                    {
                        await WriteDesktopEventFrameAsync(
                            new DesktopSseEventFrame(
                                1,
                                $"revoked-{lastSequence}",
                                lastSequence.ToString(CultureInfo.InvariantCulture),
                                "session.revoked",
                                DateTimeOffset.UtcNow.ToString("O")),
                            ct).ConfigureAwait(false);
                        break;
                    }

                    continue;
                }

                // 心跳周期到达: 复核会话与权限, 兜底补齐持久化事件并输出心跳帧
                heartbeatDelay = null;
                heartbeatCts?.Dispose();
                heartbeatCts = null;

                lastAuthCheckMs = Environment.TickCount64;
                if (await Authenticate(null, admin: false).ConfigureAwait(false) is not null)
                {
                    await WriteDesktopEventFrameAsync(
                        new DesktopSseEventFrame(
                            1,
                            $"revoked-{lastSequence}",
                            lastSequence.ToString(CultureInfo.InvariantCulture),
                            "session.revoked",
                            DateTimeOffset.UtcNow.ToString("O")),
                        ct).ConfigureAwait(false);
                    break;
                }

                callerAccountId = User.Profile.IsAdmin ? null : SnowflakeId.Parse(User.Profile.Id);
                if (realtimeHandle is not null)
                {
                    realtimeHub?.UpdateStreamAccess(
                        realtimeHandle.StreamId,
                        User.Profile.IsAdmin,
                        CanReadHostMonitor(),
                        User.Profile.AllowSudo,
                        Elevated);
                }

                var missed = await ReplayDesktopEventsAsync(eventBus, lastSequence, callerAccountId, ct).ConfigureAwait(false);
                lastSequence = missed.Sequence;
                if (!missed.SessionValid)
                {
                    await WriteDesktopEventFrameAsync(
                        new DesktopSseEventFrame(
                            1,
                            $"revoked-{lastSequence}",
                            lastSequence.ToString(CultureInfo.InvariantCulture),
                            "session.revoked",
                            DateTimeOffset.UtcNow.ToString("O")),
                        ct).ConfigureAwait(false);
                    break;
                }

                await WriteDesktopEventFrameAsync(
                    new DesktopSseEventFrame(
                        1,
                        $"hb-{lastSequence}-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}",
                        lastSequence.ToString(CultureInfo.InvariantCulture),
                        "heartbeat",
                        DateTimeOffset.UtcNow.ToString("O")),
                    ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // 客户端主动断开连接属于正常生命周期结束
        }
        finally
        {
            heartbeatCts?.Dispose();
        }
    }

    /// <summary>
    /// 查询当前账号的站内信未读汇总并写出 event: notification 帧
    /// </summary>
    /// <param name="realtimeHub">实时广播中心</param>
    /// <param name="eventType">通知事件类型</param>
    /// <param name="created">可选新建消息对象</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步写入任务</returns>
    private async Task WriteNotificationEventAsync(
        DesktopRealtimeHub realtimeHub,
        string eventType,
        InboxMessageDto? created,
        CancellationToken ct)
    {
        var opsDb = context.RequestServices.GetKeyedService<SqliteDatabase>("Ops");
        if (opsDb is null)
        {
            return;
        }

        var moduleCounts = await opsDb.QueryListAsync("""
            WITH visible AS (
              SELECT m.source, (m.is_read OR r.message_id IS NOT NULL) AS seen
              FROM inbox_messages m LEFT JOIN inbox_receipts r ON m.id=r.message_id AND r.account_id=$account
              WHERE m.account_id IS NULL OR m.account_id=$account
            )
            SELECT coalesce(nullif(source, ''), 'system') AS app_id, count(*)
            FROM visible
            WHERE seen = 0
            GROUP BY app_id
            ORDER BY app_id ASC;
            """,
            row => new DesktopNotificationModuleCountDto(row.GetString(0), row.GetInt32(1)),
            p => p.AddWithValue("$account", User.Profile.Id),
            cancellationToken: ct).ConfigureAwait(false);

        var totalUnread = 0;
        foreach (var item in moduleCounts)
        {
            totalUnread += item.UnreadCount;
        }

        var cursor = realtimeHub.NextNotificationCursor();
        var summary = new DesktopNotificationSummaryDto(cursor, totalUnread, moduleCounts.ToArray());
        DesktopNotificationItemDto? notification = null;
        string? appId = null;
        if (created is not null)
        {
            var source = string.IsNullOrWhiteSpace(created.Source) ? "system" : created.Source;
            var createdAt = DateTimeOffset.FromUnixTimeMilliseconds(created.CreatedAtMs > 0
                ? created.CreatedAtMs
                : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()).ToString("O");
            appId = source;
            notification = new DesktopNotificationItemDto(
                created.Id,
                source,
                source == "system" ? "system" : "module",
                created.Title,
                created.Body,
                null,
                true,
                true,
                !created.IsRead,
                createdAt,
                null,
                created.IsRead ? createdAt : null);
        }

        var payload = new DesktopNotificationSseEventDto(
            1,
            $"ntf-{cursor}",
            eventType,
            appId,
            cursor,
            summary,
            notification);
        var json = JsonSerializer.Serialize(payload, KernelJsonContext.Default.DesktopNotificationSseEventDto);
        await WriteNamedSseFrameAsync("notification", json, ct).ConfigureAwait(false);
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
                row => new DesktopPushVersionDto(row.GetString(0), row.GetInt64(1).ToString(CultureInfo.InvariantCulture)),
                cancellationToken: context.RequestAborted).ConfigureAwait(false)
            : await opsDb.QueryListAsync("""
                SELECT topic, max(sequence)
                FROM os_event_log
                WHERE account_id = 0 OR account_id = $accountId
                GROUP BY topic
                ORDER BY max(sequence) DESC
                LIMIT 128;
                """,
                row => new DesktopPushVersionDto(row.GetString(0), row.GetInt64(1).ToString(CultureInfo.InvariantCulture)),
                p => p.AddWithValue("$accountId", SnowflakeId.Parse(User.Profile.Id)),
                cancellationToken: context.RequestAborted).ConfigureAwait(false);

        var maxSeq = rows.Count > 0 ? rows.Max(static x => long.Parse(x.Version, CultureInfo.InvariantCulture)) : 0L;
        var response = new DesktopPushVersionsResponse(
            1,
            maxSeq.ToString(CultureInfo.InvariantCulture),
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

    /// <summary>
    /// 将命名事件 (monitor, notification, invalidate) 编码为标准 SSE 文本块并立即刷新到客户端
    /// </summary>
    /// <param name="eventName">SSE 命名事件类型</param>
    /// <param name="payloadJson">已序列化的单行 JSON 文本</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步写入任务</returns>
    private async Task WriteNamedSseFrameAsync(string eventName, string payloadJson, CancellationToken ct)
    {
        await context.Response.WriteAsync($"event: {eventName}\ndata: {payloadJson}\n\n", ct).ConfigureAwait(false);
        await context.Response.Body.FlushAsync(ct).ConfigureAwait(false);
    }
}
