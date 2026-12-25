using System.Text.Json.Serialization;

namespace Harbor.HostBridge;

/// <summary>
/// 描述内核发往宿主机特权守护进程的单次 RPC 请求信封
/// </summary>
/// <param name="RequestId">调用方生成的请求追踪标识</param>
/// <param name="Operation">目标特权操作名称</param>
/// <param name="PayloadJson">可选源生成序列化后的参数 JSON 文本</param>
public sealed record HostRpcRequest(
    string RequestId,
    string Operation,
    string? PayloadJson = null);

/// <summary>
/// 描述宿主机特权守护进程返回的单次 RPC 响应信封
/// </summary>
/// <param name="RequestId">对应的请求追踪标识</param>
/// <param name="Ok">操作是否成功完成</param>
/// <param name="StatusCode">映射的 HTTP 语义状态码</param>
/// <param name="ErrorCode">失败时的稳定错误标识</param>
/// <param name="ErrorMessage">失败时的可读错误原因</param>
/// <param name="ResultJson">成功时可选源生成序列化后的结果 JSON 文本</param>
public sealed record HostRpcResponse(
    string RequestId,
    bool Ok,
    int StatusCode,
    string? ErrorCode = null,
    string? ErrorMessage = null,
    string? ResultJson = null);

/// <summary>
/// 描述宿主机特权守护进程的运行健康与身份状态快照
/// </summary>
/// <param name="Version">守护进程构建版本号</param>
/// <param name="Pid">守护进程操作系统 PID</param>
/// <param name="EffectiveUid">守护进程当前有效 Linux UID</param>
/// <param name="OsDescription">宿主机操作系统内核描述</param>
/// <param name="UptimeMs">守护进程自启动以来的运行毫秒数</param>
public sealed record HostAgentStatus(
    string Version,
    int Pid,
    uint EffectiveUid,
    string OsDescription,
    long UptimeMs);

/// <summary>
/// 表示通过 Linux SO_PEERCRED 读取的 Unix 域套接字对端进程凭据
/// </summary>
/// <param name="Pid">对端进程号</param>
/// <param name="Uid">对端有效用户标识</param>
/// <param name="Gid">对端有效组标识</param>
public readonly record struct UnixPeerCredentials(
    int Pid,
    uint Uid,
    uint Gid);

/// <summary>
/// 为宿主机桥接契约提供 Native AOT 零反射 JSON 序列化元数据上下文
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false)]
[JsonSerializable(typeof(HostRpcRequest))]
[JsonSerializable(typeof(HostRpcResponse))]
[JsonSerializable(typeof(HostAgentStatus))]
[JsonSerializable(typeof(HostProcessSignalPayload))]
[JsonSerializable(typeof(HostServiceQueryPayload))]
[JsonSerializable(typeof(HostServiceEntry))]
[JsonSerializable(typeof(HostServiceEntry[]))]
[JsonSerializable(typeof(HostServiceLogsPayload))]
[JsonSerializable(typeof(HostServiceActionPayload))]
[JsonSerializable(typeof(HostActionResultPayload))]
[JsonSerializable(typeof(HostAptQueryPayload))]
[JsonSerializable(typeof(HostAptPackageEntry))]
[JsonSerializable(typeof(HostAptPackageEntry[]))]
[JsonSerializable(typeof(HostAptSourceEntry))]
[JsonSerializable(typeof(HostAptSourceEntry[]))]
[JsonSerializable(typeof(HostAptActionPayload))]
[JsonSerializable(typeof(HostJournalQueryPayload))]
[JsonSerializable(typeof(HostJournalEntry))]
[JsonSerializable(typeof(HostJournalEntry[]))]
[JsonSerializable(typeof(HostJournalVacuumPayload))]
[JsonSerializable(typeof(HostToolchainEntry))]
[JsonSerializable(typeof(HostToolchainEntry[]))]
[JsonSerializable(typeof(string[]))]
public sealed partial class HostBridgeJsonContext : JsonSerializerContext
{
}
