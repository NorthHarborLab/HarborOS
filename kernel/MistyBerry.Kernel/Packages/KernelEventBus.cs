using System.Collections.Concurrent;
using System.Threading.Channels;
using MistyBerry.AppSdk;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 提供支持 SQLite 持久化回放, 主题 ACL 与实时通道推送的内核事件总线
/// </summary>
internal sealed class KernelEventBus
{
    /// <summary>
    /// 内存回退模式保留的最大事件条数
    /// </summary>
    private const int MemoryRetentionLimit = 4096;

    /// <summary>
    /// 可选运维数据库实例 (为空时回退至进程内有界队列)
    /// </summary>
    private readonly SqliteDatabase? opsDb;

    /// <summary>
    /// 保护内存回退模式事件集合的互斥锁
    /// </summary>
    private readonly Lock memoryLock = new();

    /// <summary>
    /// 内存回退模式下的按序事件列表
    /// </summary>
    private readonly List<(MistyBerrySdkEvent Item, long Account)> memoryEvents = [];

    /// <summary>
    /// 活跃实时订阅通道注册表
    /// </summary>
    private readonly ConcurrentDictionary<long, SubscriptionEntry> subscriptions = new();

    /// <summary>
    /// 内存回退模式下单调递增的事件序号
    /// </summary>
    private long memorySequence;

    /// <summary>
    /// 订阅注册单调递增标识
    /// </summary>
    private long subscriptionSequence;

    /// <summary>
    /// 初始化内核事件总线并可选绑定 SQLite 持久化存储
    /// </summary>
    /// <param name="opsDb">可选运维数据库连接</param>
    internal KernelEventBus(SqliteDatabase? opsDb = null)
    {
        this.opsDb = opsDb;
    }

    /// <summary>
    /// 表示一条可释放的实时事件订阅通道句柄
    /// </summary>
    /// <param name="reader">只读事件通道</param>
    /// <param name="unsubscribe">释放订阅的回调</param>
    internal sealed class EventSubscription(ChannelReader<MistyBerrySdkEvent> reader, Action unsubscribe) : IDisposable
    {
        /// <summary>
        /// 标记订阅是否已释放
        /// </summary>
        private int disposed;

        /// <summary>
        /// 获取实时事件通道读取器
        /// </summary>
        internal ChannelReader<MistyBerrySdkEvent> Reader => reader;

        /// <summary>
        /// 注销订阅并关闭底层通道
        /// </summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) == 0)
            {
                unsubscribe();
            }
        }
    }

    /// <summary>
    /// 保存单个活跃订阅的主题模式与有界通道
    /// </summary>
    /// <param name="TopicPattern">订阅的主题或通配前缀</param>
    /// <param name="Channel">推送事件的有界通道</param>
    private sealed record SubscriptionEntry(string TopicPattern, Channel<MistyBerrySdkEvent> Channel);

    /// <summary>
    /// 判断主题是否属于仅供内核内部发射器使用的保留命名空间
    /// </summary>
    /// <param name="topic">待校验事件主题</param>
    /// <returns>命中 os.* 或 os 保留主题时返回 true</returns>
    internal static bool IsKernelReservedTopic(string topic)
    {
        var trimmed = topic.Trim();
        return string.Equals(trimmed, "os", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("os.", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 判断事件主题是否匹配订阅模式 (支持精确匹配, * 全局匹配与 prefix.* 前缀通配)
    /// </summary>
    /// <param name="pattern">订阅主题模式</param>
    /// <param name="topic">实际事件主题</param>
    /// <returns>匹配成功时返回 true</returns>
    internal static bool MatchesTopic(string? pattern, string topic)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return true;
        }

        var trimmed = pattern.Trim();
        if (trimmed == "*")
        {
            return true;
        }

        if (trimmed.EndsWith('*'))
        {
            var prefix = trimmed[..^1];
            return topic.StartsWith(prefix, StringComparison.Ordinal);
        }

        return string.Equals(trimmed, topic, StringComparison.Ordinal);
    }

    /// <summary>
    /// 注册实时事件通道订阅以消除轮询延迟
    /// </summary>
    /// <param name="topicPattern">订阅的主题或通配前缀</param>
    /// <param name="capacity">通道有界容量</param>
    /// <returns>可释放的订阅句柄</returns>
    internal EventSubscription Subscribe(string topicPattern, int capacity = 256)
    {
        var normalized = string.IsNullOrWhiteSpace(topicPattern) ? "*" : topicPattern.Trim();
        var channel = Channel.CreateBounded<MistyBerrySdkEvent>(new BoundedChannelOptions(Math.Clamp(capacity, 16, 4096))
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropOldest,
        });
        var id = Interlocked.Increment(ref subscriptionSequence);
        subscriptions[id] = new SubscriptionEntry(normalized, channel);
        return new EventSubscription(channel.Reader, () =>
        {
            if (subscriptions.TryRemove(id, out var entry))
            {
                entry.Channel.Writer.TryComplete();
            }
        });
    }

    /// <summary>
    /// 以同步兼容签名发布应用事件并校验主题访问控制
    /// </summary>
    /// <param name="appId">发布软件标识</param>
    /// <param name="input">事件发布请求</param>
    /// <returns>系统分配的单调事件序号</returns>
    internal long Publish(string appId, MistyBerrySdkEventPublishRequest input) =>
        PublishAsync(appId, input, accountId: 0, isKernelInternal: false, CancellationToken.None).GetAwaiter().GetResult();

    /// <summary>
    /// 以内核内部特权身份发布受保护的系统事件 (允许 os.* 主题)
    /// </summary>
    /// <param name="source">内核发射器来源标识</param>
    /// <param name="topic">系统事件主题</param>
    /// <param name="payloadJson">JSON 格式事件载荷</param>
    /// <param name="accountId">可选关联账号标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>系统分配的单调事件序号</returns>
    internal Task<long> PublishInternalAsync(
        string source,
        string topic,
        string payloadJson,
        long accountId = 0,
        CancellationToken ct = default) =>
        PublishAsync(source, new MistyBerrySdkEventPublishRequest(topic, payloadJson), accountId, isKernelInternal: true, ct);

    /// <summary>
    /// 持久化发布事件并实时广播至全部匹配的通道订阅者
    /// </summary>
    /// <param name="appId">发布者标识</param>
    /// <param name="input">事件发布请求</param>
    /// <param name="accountId">可选触发账号标识</param>
    /// <param name="isKernelInternal">是否为内核内部发射器</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="operationId">MCP 发布操作号, 其他事件为空</param>
    /// <param name="digest">与操作号匹配的完整输入摘要</param>
    /// <returns>系统分配的单调事件序号</returns>
    internal async Task<long> PublishAsync(
        string appId,
        MistyBerrySdkEventPublishRequest input,
        long accountId = 0,
        bool isKernelInternal = false,
        CancellationToken ct = default, string? operationId = null, string? digest = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appId);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrWhiteSpace(input.Topic);

        var topic = input.Topic.Trim();
        if (topic.Contains('*'))
        {
            throw new ArgumentException("Published event topic cannot contain wildcards", nameof(input));
        }

        if (!isKernelInternal && IsKernelReservedTopic(topic))
        {
            throw new UnauthorizedAccessException("Topic prefix os.* is reserved for kernel internal emitters");
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        MistyBerrySdkEvent created;
        if (opsDb is not null)
        {
            var id = await opsDb.ExecuteInWriteTransactionAsync(async (session, token) =>
            {
                if (operationId != null)
                {
                    var prior = await session.QuerySingleOrDefaultAsync("""
                        SELECT digest,sequence FROM mcp_published_events
                        WHERE app_id=$app AND account_id=$account AND operation_id=$op
                        """, row => (Digest: row.GetString(0), Id: row.GetInt64(1)), p =>
                    {
                        p.AddWithValue("$app", appId);
                        p.AddWithValue("$account", accountId);
                        p.AddWithValue("$op", operationId);
                    }, token);
                    if (prior.Id > 0)
                    {
                        return prior.Digest == digest ? -prior.Id : throw new UnauthorizedAccessException();
                    }
                }
                await session.ExecuteAsync("""
                    INSERT INTO os_event_log(topic, publisher_app_id, account_id, payload_json, created_at_ms)
                    VALUES($topic, $app, $account, $payload, $now);
                    """, p =>
                {
                    p.AddWithValue("$topic", topic);
                    p.AddWithValue("$app", appId);
                    p.AddWithValue("$account", accountId);
                    p.AddWithValue("$payload", input.PayloadJson);
                    p.AddWithValue("$now", now);
                }, token).ConfigureAwait(false);
                var sequence = await session.QueryScalarInt64Async("SELECT last_insert_rowid();", cancellationToken: token);
                if (operationId != null)
                {
                    await session.ExecuteAsync("""
                        INSERT INTO mcp_published_events(app_id,account_id,operation_id,digest,sequence)
                        VALUES($app,$account,$op,$digest,$seq)
                        """, p =>
                    {
                        p.AddWithValue("$app", appId);
                        p.AddWithValue("$account", accountId);
                        p.AddWithValue("$op", operationId);
                        p.AddWithValue("$digest", digest ?? throw new ArgumentException(nameof(digest)));
                        p.AddWithValue("$seq", sequence);
                    }, token);
                }
                await session.ExecuteAsync("DELETE FROM os_event_log WHERE sequence <= $before",
                    p => p.AddWithValue("$before", sequence - 65536), token);
                return sequence;
            }, ct).ConfigureAwait(false);
            if (id < 0)
            {
                // 已发布的操作返回旧序号, 不向实时订阅者再次广播
                return -id;
            }
            created = new MistyBerrySdkEvent(id, topic, input.PayloadJson, appId, now);
        }
        else
        {
            lock (memoryLock)
            {
                var id = Interlocked.Increment(ref memorySequence);
                created = new MistyBerrySdkEvent(id, topic, input.PayloadJson, appId, now);
                memoryEvents.Add((created, accountId));
                if (memoryEvents.Count > MemoryRetentionLimit)
                {
                    memoryEvents.RemoveRange(0, memoryEvents.Count - MemoryRetentionLimit);
                }
            }
        }

        Broadcast(created);
        return created.Id;
    }

    /// <summary>
    /// 以同步兼容签名按主题或通配前缀拉取指定游标之后的事件
    /// </summary>
    /// <param name="topic">主题名称或通配模式</param>
    /// <param name="afterId">已读取的事件序号</param>
    /// <param name="limit">返回条数上限</param>
    /// <returns>按序号升序排列的事件响应</returns>
    internal MistyBerrySdkEventPollResponse Poll(string topic, long afterId, int limit) =>
        PollAsync(topic, afterId, limit, CancellationToken.None).GetAwaiter().GetResult();

    /// <summary>
    /// 从持久化事件日志或内存队列按游标与通配模式回放有序事件
    /// </summary>
    /// <param name="topic">主题名称或通配模式 (如 os.* 或 *)</param>
    /// <param name="afterId">已读取的事件序号</param>
    /// <param name="limit">返回条数上限</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="callerAccountId">可选调用方账号过滤标识 (传入时仅返回公共与本账号事件)</param>
    /// <returns>按序号升序排列的事件响应</returns>
    internal async Task<MistyBerrySdkEventPollResponse> PollAsync(
        string topic,
        long afterId,
        int limit,
        CancellationToken ct = default,
        long? callerAccountId = null)
    {
        var clamped = Math.Clamp(limit, 1, 512);
        var pattern = string.IsNullOrWhiteSpace(topic) ? "*" : topic.Trim();

        if (opsDb is not null)
        {
            List<MistyBerrySdkEvent> rows;
            var accountFilter = callerAccountId.HasValue
                ? " AND (account_id = 0 OR account_id = $account)"
                : string.Empty;
            if (pattern == "*")
            {
                rows = await opsDb.QueryListAsync($"""
                    SELECT sequence, topic, payload_json, publisher_app_id, created_at_ms
                    FROM os_event_log
                    WHERE sequence > $after{accountFilter}
                    ORDER BY sequence ASC
                    LIMIT $limit;
                    """, MapEventRow, p =>
                {
                    p.AddWithValue("$after", afterId);
                    if (callerAccountId.HasValue)
                    {
                        p.AddWithValue("$account", callerAccountId.Value);
                    }

                    p.AddWithValue("$limit", clamped);
                }, ct).ConfigureAwait(false);
            }
            else if (pattern.EndsWith('*'))
            {
                var prefix = pattern[..^1];
                rows = await opsDb.QueryListAsync($"""
                    SELECT sequence, topic, payload_json, publisher_app_id, created_at_ms
                    FROM os_event_log
                    WHERE sequence > $after AND substr(topic, 1, length($prefix)) = $prefix{accountFilter}
                    ORDER BY sequence ASC
                    LIMIT $limit;
                    """, MapEventRow, p =>
                {
                    p.AddWithValue("$after", afterId);
                    p.AddWithValue("$prefix", prefix);
                    if (callerAccountId.HasValue)
                    {
                        p.AddWithValue("$account", callerAccountId.Value);
                    }

                    p.AddWithValue("$limit", clamped);
                }, ct).ConfigureAwait(false);
            }
            else
            {
                rows = await opsDb.QueryListAsync($"""
                    SELECT sequence, topic, payload_json, publisher_app_id, created_at_ms
                    FROM os_event_log
                    WHERE topic = $topic AND sequence > $after{accountFilter}
                    ORDER BY sequence ASC
                    LIMIT $limit;
                    """, MapEventRow, p =>
                {
                    p.AddWithValue("$topic", pattern);
                    p.AddWithValue("$after", afterId);
                    if (callerAccountId.HasValue)
                    {
                        p.AddWithValue("$account", callerAccountId.Value);
                    }

                    p.AddWithValue("$limit", clamped);
                }, ct).ConfigureAwait(false);
            }

            return new MistyBerrySdkEventPollResponse(rows);
        }

        lock (memoryLock)
        {
            var matched = memoryEvents
                .Where(row => !callerAccountId.HasValue || row.Account == 0 || row.Account == callerAccountId)
                .Select(row => row.Item)
                .Where(item => item.Id > afterId && MatchesTopic(pattern, item.Topic))
                .Take(clamped)
                .ToArray();
            return new MistyBerrySdkEventPollResponse(matched);
        }
    }

    /// <summary>
    /// 向所有匹配主题模式的实时订阅通道推送新事件
    /// </summary>
    /// <param name="evt">已持久化的事件对象</param>
    private void Broadcast(MistyBerrySdkEvent evt)
    {
        foreach (var pair in subscriptions)
        {
            if (MatchesTopic(pair.Value.TopicPattern, evt.Topic))
            {
                pair.Value.Channel.Writer.TryWrite(evt);
            }
        }
    }

    /// <summary>
    /// 将数据库事件日志行映射为标准 SDK 事件契约
    /// </summary>
    /// <param name="row">数据库查询行</param>
    /// <returns>事件契约对象</returns>
    private static MistyBerrySdkEvent MapEventRow(SqliteRow row) =>
        new(row.GetInt64(0), row.GetString(1), row.GetString(2), row.GetString(3), row.GetInt64(4));
}
