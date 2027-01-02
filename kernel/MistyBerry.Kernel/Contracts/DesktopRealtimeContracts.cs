using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace MistyBerry.Kernel.Contracts;

/// <summary>
/// 描述桌面实时监控订阅中的进程筛选与排序参数
/// </summary>
/// <param name="Search">可选进程筛选关键词</param>
/// <param name="User">可选用户名或 UID 过滤条件</param>
/// <param name="State">可选进程状态过滤条件</param>
/// <param name="SortBy">可选排序字段</param>
/// <param name="SortOrder">可选排序方向</param>
/// <param name="Limit">可选进程返回条数上限</param>
/// <param name="SummaryOnly">是否仅采集整机硬件摘要</param>
public sealed record DesktopMonitorSubscriptionQuery(
    [property: JsonPropertyName("search")] string? Search = null,
    [property: JsonPropertyName("user")] string? User = null,
    [property: JsonPropertyName("state")] string? State = null,
    [property: JsonPropertyName("sortBy")] string? SortBy = null,
    [property: JsonPropertyName("sortOrder")] string? SortOrder = null,
    [property: JsonPropertyName("limit")] int? Limit = null,
    [property: JsonPropertyName("summaryOnly")] bool? SummaryOnly = null);

/// <summary>
/// 描述单个桌面 SSE 连接上的宿主机监控订阅配置
/// </summary>
/// <param name="Interval">采样周期毫秒数 (0 表示暂停, 仅允许 0, 1000, 2000, 5000)</param>
/// <param name="Query">为空时表示仅订阅小组件摘要, 非空时表示订阅完整进程快照</param>
public sealed record DesktopMonitorSubscriptionPayload(
    [property: JsonPropertyName("interval")] int Interval,
    [property: JsonPropertyName("query")] DesktopMonitorSubscriptionQuery? Query = null);

/// <summary>
/// 描述动态更新已建立桌面 SSE 连接订阅配置的请求体
/// </summary>
/// <param name="StreamId">服务端通过响应头下发的活跃流标识</param>
/// <param name="Monitor">新的监控订阅参数, 为空时取消监控推送</param>
public sealed record DesktopStreamSubscriptionUpdateRequest(
    [property: JsonPropertyName("streamId")] string StreamId,
    [property: JsonPropertyName("monitor")] DesktopMonitorSubscriptionPayload? Monitor = null);

/// <summary>
/// 描述监控状态变更的轻量 SSE 帧载荷
/// </summary>
/// <param name="Kind">固定为 status</param>
/// <param name="State">状态值 (paused, disconnected, unavailable, forbidden)</param>
public sealed record DesktopMonitorStatusFrame(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("state")] string State);

/// <summary>
/// 描述监控采样数据的 SSE 帧载荷
/// </summary>
/// <param name="Kind">数据帧类型 (summary 或 snapshot)</param>
/// <param name="Sample">标准化后的宿主机监控 JSON 对象</param>
public sealed record DesktopMonitorSampleFrame(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("sample")] JsonObject Sample);

/// <summary>
/// 描述桌面瞬态失效通知 SSE 帧 (不落盘 os_event_log, 不干扰持久化游标)
/// </summary>
/// <param name="Version">协议版本号, 固定为 1</param>
/// <param name="EventId">单调递增瞬态事件标识</param>
/// <param name="Resource">失效资源或应用主题标识 (如 ai.usage, app.mistyberry-agent.changed)</param>
/// <param name="OccurredAt">ISO-8601 UTC 发生时间</param>
public sealed record DesktopTransientInvalidationFrame(
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("eventId")] string EventId,
    [property: JsonPropertyName("resource")] string Resource,
    [property: JsonPropertyName("occurredAt")] string OccurredAt);

/// <summary>
/// 描述桌面站内信按应用聚合的未读角标条目
/// </summary>
/// <param name="AppId">消息来源应用或模块标识</param>
/// <param name="UnreadCount">该来源当前未读数量</param>
public sealed record DesktopNotificationModuleCountDto(
    [property: JsonPropertyName("appId")] string AppId,
    [property: JsonPropertyName("unreadCount")] int UnreadCount);

/// <summary>
/// 描述桌面站内信汇总快照
/// </summary>
/// <param name="Cursor">单调递增十进制游标字符串</param>
/// <param name="InboxUnreadCount">收件箱总未读数量</param>
/// <param name="Modules">按来源分组的未读数量列表</param>
public sealed record DesktopNotificationSummaryDto(
    [property: JsonPropertyName("cursor")] string Cursor,
    [property: JsonPropertyName("inboxUnreadCount")] int InboxUnreadCount,
    [property: JsonPropertyName("modules")] DesktopNotificationModuleCountDto[] Modules);

/// <summary>
/// 描述通过 SSE 推送的单条桌面站内信对象
/// </summary>
/// <param name="Id">站内信雪花标识</param>
/// <param name="AppId">来源模块标识</param>
/// <param name="Type">通知类型 (system 或 module)</param>
/// <param name="Title">通知标题</param>
/// <param name="Body">通知正文</param>
/// <param name="Reference">可选业务关联标识</param>
/// <param name="ShowToast">是否弹出轻量提示</param>
/// <param name="ShowInInbox">是否展示在收件箱</param>
/// <param name="CountsTowardBadge">是否计入未读角标</param>
/// <param name="CreatedAt">ISO-8601 UTC 创建时间</param>
/// <param name="ExpiresAt">可选过期时间</param>
/// <param name="ReadAt">已读时间, 未读时为空</param>
public sealed record DesktopNotificationItemDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("appId")] string AppId,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("body")] string Body,
    [property: JsonPropertyName("reference")] string? Reference,
    [property: JsonPropertyName("showToast")] bool ShowToast,
    [property: JsonPropertyName("showInInbox")] bool ShowInInbox,
    [property: JsonPropertyName("countsTowardBadge")] bool CountsTowardBadge,
    [property: JsonPropertyName("createdAt")] string CreatedAt,
    [property: JsonPropertyName("expiresAt")] string? ExpiresAt,
    [property: JsonPropertyName("readAt")] string? ReadAt);

/// <summary>
/// 描述通过统一 SSE 通道下发的桌面站内信实时事件
/// </summary>
/// <param name="ProtocolVersion">协议版本号, 固定为 1</param>
/// <param name="EventId">单调递增通知事件标识</param>
/// <param name="Type">事件类型 (notification.created, notifications.read, reset, heartbeat)</param>
/// <param name="AppId">关联来源应用标识</param>
/// <param name="Cursor">通知流单调游标</param>
/// <param name="Summary">最新收件箱未读汇总</param>
/// <param name="Notification">新建通知时的单条消息详情</param>
public sealed record DesktopNotificationSseEventDto(
    [property: JsonPropertyName("protocolVersion")] int ProtocolVersion,
    [property: JsonPropertyName("eventId")] string EventId,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("appId")] string? AppId,
    [property: JsonPropertyName("cursor")] string Cursor,
    [property: JsonPropertyName("summary")] DesktopNotificationSummaryDto Summary,
    [property: JsonPropertyName("notification")] DesktopNotificationItemDto? Notification);

/// <summary>
/// 为桌面实时监控, 站内信与瞬态失效推送契约注册 Native AOT 零反射序列化元数据
/// </summary>
[JsonSerializable(typeof(DesktopMonitorSubscriptionQuery))]
[JsonSerializable(typeof(DesktopMonitorSubscriptionPayload))]
[JsonSerializable(typeof(DesktopStreamSubscriptionUpdateRequest))]
[JsonSerializable(typeof(DesktopMonitorStatusFrame))]
[JsonSerializable(typeof(DesktopMonitorSampleFrame))]
[JsonSerializable(typeof(DesktopTransientInvalidationFrame))]
[JsonSerializable(typeof(DesktopNotificationModuleCountDto))]
[JsonSerializable(typeof(DesktopNotificationModuleCountDto[]))]
[JsonSerializable(typeof(DesktopNotificationSummaryDto))]
[JsonSerializable(typeof(DesktopNotificationItemDto))]
[JsonSerializable(typeof(DesktopNotificationSseEventDto))]
public sealed partial class KernelJsonContext;
