using System.Text.Json.Serialization;

namespace MistyBerry.Kernel.Contracts;

/// <summary>
/// 描述任务级 MCP 能力票据的细粒度资源范围约束
/// </summary>
/// <param name="AllowedTopics">允许访问的事件总线主题模式列表</param>
/// <param name="AllowedPaths">允许访问的工作区相对路径前缀列表</param>
/// <param name="AllowedHosts">允许通过出站密钥代理访问的目标主机白名单</param>
/// <param name="AllowedSecrets">允许在密钥代理中引用的密钥标识前缀或完整名列表</param>
/// <param name="Purpose">单次操作的完整工具名称</param>
/// <param name="ArgumentDigest">按序号递归排序后计算的参数摘要, 不保存实际输入</param>
/// <param name="AllowedMethods">密钥代理明确授权的 HTTP 方法</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record McpTicketScopeConfig(
    IReadOnlyList<string>? AllowedTopics = null,
    IReadOnlyList<string>? AllowedPaths = null,
    IReadOnlyList<string>? AllowedHosts = null,
    IReadOnlyList<string>? AllowedSecrets = null,
    string? Purpose = null,
    string? ArgumentDigest = null,
    IReadOnlyList<string>? AllowedMethods = null);

/// <summary>
/// 描述持久化在运维库中的 AI 预算与并发策略记录
/// </summary>
/// <param name="ScopeKey">策略作用范围键 (如 global, app:xxx 或 account:123)</param>
/// <param name="DailyLimitUsd">每日美元消费上限十进制文本</param>
/// <param name="MaxOutputTokens">单次请求允许的最大输出 Token 上限</param>
/// <param name="MaxConcurrency">最大并发请求数限制</param>
/// <param name="UpdatedAtMs">最后更新 UTC 毫秒时间戳</param>
public sealed record AiBudgetPolicyRecord(
    string ScopeKey,
    string DailyLimitUsd,
    int MaxOutputTokens,
    int MaxConcurrency,
    long UpdatedAtMs);

/// <summary>
/// 描述桌面实时 SSE 推送事件帧契约
/// </summary>
/// <param name="Version">协议版本号 (固定为 1)</param>
/// <param name="EventId">事件唯一标识</param>
/// <param name="Cursor">单调递增十进制游标字符串</param>
/// <param name="Type">事件类型 (data.changed, heartbeat 或 reset)</param>
/// <param name="OccurredAt">ISO-8601 UTC 发生时间</param>
/// <param name="Resource">可选资源或事件主题标识</param>
/// <param name="Resources">可选关联资源列表</param>
public sealed record DesktopSseEventFrame(
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("eventId")] string EventId,
    [property: JsonPropertyName("cursor")] string Cursor,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("occurredAt")] string OccurredAt,
    [property: JsonPropertyName("resource")] string? Resource = null,
    [property: JsonPropertyName("resources")] string[]? Resources = null);

/// <summary>
/// 描述桌面事件版本快照中的单个资源版本
/// </summary>
/// <param name="Resource">资源或事件主题标识</param>
/// <param name="Version">最新事件游标版本字符串</param>
public sealed record DesktopPushVersionDto(
    [property: JsonPropertyName("resource")] string Resource,
    [property: JsonPropertyName("version")] string Version);

/// <summary>
/// 描述桌面事件版本快照响应
/// </summary>
/// <param name="Version">协议版本号 (固定为 1)</param>
/// <param name="Cursor">当前最新游标字符串</param>
/// <param name="Versions">按主题聚合的最新版本列表</param>
/// <param name="Resources">涉及的资源主题集合</param>
public sealed record DesktopPushVersionsResponse(
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("cursor")] string Cursor,
    [property: JsonPropertyName("versions")] DesktopPushVersionDto[] Versions,
    [property: JsonPropertyName("resources")] string[] Resources);

/// <summary>
/// 为事件总线, MCP 能力票据网关与出站密钥代理补充零反射 AOT 序列化元数据
/// </summary>
[JsonSerializable(typeof(McpTicketScopeConfig))]
[JsonSerializable(typeof(AiBudgetPolicyRecord))]
[JsonSerializable(typeof(AiBudgetPolicyRecord[]))]
[JsonSerializable(typeof(DesktopSseEventFrame))]
[JsonSerializable(typeof(DesktopPushVersionDto))]
[JsonSerializable(typeof(DesktopPushVersionDto[]))]
[JsonSerializable(typeof(DesktopPushVersionsResponse))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(IReadOnlyList<string>))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(IReadOnlyDictionary<string, string>))]
[JsonSerializable(typeof(MistyBerry.AppSdk.MistyBerrySdkMcpRpcRequest))]
[JsonSerializable(typeof(MistyBerry.AppSdk.MistyBerrySdkMcpRpcResponse))]
[JsonSerializable(typeof(MistyBerry.AppSdk.MistyBerrySdkMcpRpcError))]
[JsonSerializable(typeof(MistyBerry.AppSdk.MistyBerrySdkMcpToolDescriptor))]
[JsonSerializable(typeof(MistyBerry.AppSdk.MistyBerrySdkMcpToolDescriptor[]))]
[JsonSerializable(typeof(MistyBerry.AppSdk.MistyBerrySdkMcpToolsListResult))]
[JsonSerializable(typeof(MistyBerry.AppSdk.MistyBerrySdkMcpToolContent))]
[JsonSerializable(typeof(MistyBerry.AppSdk.MistyBerrySdkMcpToolContent[]))]
[JsonSerializable(typeof(MistyBerry.AppSdk.MistyBerrySdkMcpToolCallResult))]
[JsonSerializable(typeof(MistyBerry.AppSdk.MistyBerrySdkEvent))]
[JsonSerializable(typeof(MistyBerry.AppSdk.MistyBerrySdkHostPulseResponse))]
[JsonSerializable(typeof(MistyBerry.AppSdk.MistyBerrySdkSecretProxyRequest))]
[JsonSerializable(typeof(MistyBerry.AppSdk.MistyBerrySdkSecretProxyResponse))]
public sealed partial class KernelJsonContext
{
}
