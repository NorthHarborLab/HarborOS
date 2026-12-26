using System.Text.Json.Serialization;

namespace Harbor.Kernel.Contracts;

/// <summary>
/// 描述任务级 MCP 能力票据的细粒度资源范围约束
/// </summary>
/// <param name="AllowedTopics">允许访问的事件总线主题模式列表</param>
/// <param name="AllowedPaths">允许访问的工作区相对路径前缀列表</param>
/// <param name="AllowedHosts">允许通过出站密钥代理访问的目标主机白名单</param>
/// <param name="AllowedSecrets">允许在密钥代理中引用的密钥标识前缀或完整名列表</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record McpTicketScopeConfig(
    IReadOnlyList<string>? AllowedTopics = null,
    IReadOnlyList<string>? AllowedPaths = null,
    IReadOnlyList<string>? AllowedHosts = null,
    IReadOnlyList<string>? AllowedSecrets = null);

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
/// 为事件总线, MCP 能力票据网关与出站密钥代理补充零反射 AOT 序列化元数据
/// </summary>
[JsonSerializable(typeof(McpTicketScopeConfig))]
[JsonSerializable(typeof(AiBudgetPolicyRecord))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(IReadOnlyList<string>))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(IReadOnlyDictionary<string, string>))]
[JsonSerializable(typeof(Harbor.AppSdk.HarborSdkMcpRpcRequest))]
[JsonSerializable(typeof(Harbor.AppSdk.HarborSdkMcpRpcResponse))]
[JsonSerializable(typeof(Harbor.AppSdk.HarborSdkMcpRpcError))]
[JsonSerializable(typeof(Harbor.AppSdk.HarborSdkMcpToolDescriptor))]
[JsonSerializable(typeof(Harbor.AppSdk.HarborSdkMcpToolDescriptor[]))]
[JsonSerializable(typeof(Harbor.AppSdk.HarborSdkMcpToolsListResult))]
[JsonSerializable(typeof(Harbor.AppSdk.HarborSdkMcpToolContent))]
[JsonSerializable(typeof(Harbor.AppSdk.HarborSdkMcpToolContent[]))]
[JsonSerializable(typeof(Harbor.AppSdk.HarborSdkMcpToolCallResult))]
[JsonSerializable(typeof(Harbor.AppSdk.HarborSdkEvent))]
[JsonSerializable(typeof(Harbor.AppSdk.HarborSdkHostPulseResponse))]
[JsonSerializable(typeof(Harbor.AppSdk.HarborSdkSecretProxyRequest))]
[JsonSerializable(typeof(Harbor.AppSdk.HarborSdkSecretProxyResponse))]
public sealed partial class KernelJsonContext
{
}
