using System.Text.Json.Serialization;
using MistyBerry.Kernel.SystemTools;

namespace MistyBerry.Kernel.Contracts;

/// <summary>
/// 发起治理时间锁冷却挑战的请求
/// </summary>
/// <param name="OperationKind">高危操作类别</param>
/// <param name="OperationDigest">操作载荷 SHA-256 摘要</param>
/// <param name="Reason">操作原因说明</param>
/// <param name="CoolingOffSeconds">可选冷静期秒数, 默认 180 秒</param>
/// <param name="ExpiresInSeconds">可选挑战有效期秒数, 默认 900 秒</param>
public sealed record CreateTimeLockRequest(
    string OperationKind,
    string OperationDigest,
    string Reason,
    int? CoolingOffSeconds = null,
    int? ExpiresInSeconds = null);

/// <summary>
/// 描述治理时间锁冷却挑战响应
/// </summary>
/// <param name="Id">挑战标识</param>
/// <param name="ChallengeToken">一次性冷却挑战令牌</param>
/// <param name="OperationKind">高危操作类别</param>
/// <param name="OperationDigest">绑定的操作摘要</param>
/// <param name="CoolingOffSeconds">冷静期秒数</param>
/// <param name="ProtectedWindowActive">创建时是否处于受保护时间窗</param>
/// <param name="ProtectedWindowLabel">受保护时间窗标签</param>
/// <param name="Status">当前状态</param>
/// <param name="CreatedAtMs">创建 UTC 毫秒时间戳</param>
/// <param name="ExpiresAtMs">过期 UTC 毫秒时间戳</param>
/// <param name="UnlockAtMonotonicMs">单调时钟解锁毫秒数</param>
public sealed record TimeLockChallengeDto(
    string Id,
    string ChallengeToken,
    string OperationKind,
    string OperationDigest,
    int CoolingOffSeconds,
    bool ProtectedWindowActive,
    string? ProtectedWindowLabel,
    string Status,
    long CreatedAtMs,
    long ExpiresAtMs,
    long UnlockAtMonotonicMs);

/// <summary>
/// 描述不包含明文令牌的时间锁列表条目
/// </summary>
/// <param name="Id">挑战标识</param>
/// <param name="OperationKind">高危操作类别</param>
/// <param name="OperationDigest">绑定的操作摘要</param>
/// <param name="RequestedByUsername">申请人用户名</param>
/// <param name="Reason">申请原因</param>
/// <param name="CoolingOffSeconds">冷静期秒数</param>
/// <param name="ProtectedWindowActive">是否处于受保护时间窗</param>
/// <param name="Status">当前状态</param>
/// <param name="BreakGlassUsed">是否使用应急旁路放行</param>
/// <param name="AuditEventId">关联审计事件标识</param>
/// <param name="CreatedAtMs">创建 UTC 毫秒时间戳</param>
/// <param name="ExpiresAtMs">过期 UTC 毫秒时间戳</param>
/// <param name="ExecutedAtMs">核销 UTC 毫秒时间戳</param>
/// <param name="CancelledAtMs">取消 UTC 毫秒时间戳</param>
public sealed record TimeLockSummaryDto(
    string Id,
    string OperationKind,
    string OperationDigest,
    string RequestedByUsername,
    string Reason,
    int CoolingOffSeconds,
    bool ProtectedWindowActive,
    string Status,
    bool BreakGlassUsed,
    string? AuditEventId,
    long CreatedAtMs,
    long ExpiresAtMs,
    long? ExecutedAtMs,
    long? CancelledAtMs);

/// <summary>
/// 治理时间锁列表响应
/// </summary>
/// <param name="Items">挑战摘要集合</param>
public sealed record TimeLockListResponse(
    TimeLockSummaryDto[] Items);

/// <summary>
/// 核销治理时间锁冷却挑战的请求
/// </summary>
/// <param name="ChallengeToken">一次性冷却挑战令牌</param>
/// <param name="OperationDigest">待执行操作的 SHA-256 摘要</param>
/// <param name="BreakGlass">是否申请应急旁路提前放行</param>
/// <param name="BreakGlassReason">应急旁路理由</param>
/// <param name="BreakGlassCode">可选应急旁路口令或工单码</param>
public sealed record ConsumeTimeLockRequest(
    string ChallengeToken,
    string OperationDigest,
    bool BreakGlass = false,
    string? BreakGlassReason = null,
    string? BreakGlassCode = null);

/// <summary>
/// 描述治理时间锁核销结果
/// </summary>
/// <param name="Id">挑战标识</param>
/// <param name="Allowed">是否允许继续执行操作</param>
/// <param name="BreakGlassUsed">是否经应急旁路放行</param>
/// <param name="RemainingSeconds">尚未完成的冷静期剩余秒数</param>
/// <param name="Status">核销后状态</param>
/// <param name="ErrorCode">被拒绝时的稳定错误码</param>
/// <param name="AuditEventId">关联审计事件标识</param>
public sealed record TimeLockConsumeResult(
    string? Id,
    bool Allowed,
    bool BreakGlassUsed,
    int RemainingSeconds,
    string Status,
    string? ErrorCode,
    string? AuditEventId);

/// <summary>
/// 创建持久化审批票据的请求
/// </summary>
/// <param name="OperationKind">操作类别</param>
/// <param name="OperationDigest">操作摘要</param>
/// <param name="Title">审批标题</param>
/// <param name="Reason">申请理由</param>
/// <param name="ExpiresInSeconds">可选有效期秒数, 默认 3600 秒</param>
public sealed record CreateConsentTicketRequest(
    string OperationKind,
    string OperationDigest,
    string Title,
    string Reason,
    int? ExpiresInSeconds = null);

/// <summary>
/// 审批或拒绝票据的请求
/// </summary>
/// <param name="Reason">审批决定说明</param>
/// <param name="RecordDissent">是否同步写入不可变异议记录</param>
public sealed record DecideConsentTicketRequest(
    string Reason,
    bool RecordDissent = false);

/// <summary>
/// 描述持久化 OS 审批票据记录
/// </summary>
/// <param name="Id">票据标识</param>
/// <param name="OperationKind">操作类别</param>
/// <param name="OperationDigest">绑定的操作摘要</param>
/// <param name="Title">审批标题</param>
/// <param name="Reason">申请理由</param>
/// <param name="RequestedByUsername">申请人用户名</param>
/// <param name="Status">票据状态 (pending, approved, rejected 或 expired)</param>
/// <param name="DecisionByUsername">审批人用户名</param>
/// <param name="DecisionReason">审批理由</param>
/// <param name="AuditEventId">绑定审计事件标识</param>
/// <param name="CreatedAtMs">创建 UTC 毫秒时间戳</param>
/// <param name="ExpiresAtMs">过期 UTC 毫秒时间戳</param>
/// <param name="DecidedAtMs">决定 UTC 毫秒时间戳</param>
public sealed record ConsentTicketDto(
    string Id,
    string OperationKind,
    string OperationDigest,
    string Title,
    string Reason,
    string RequestedByUsername,
    string Status,
    string? DecisionByUsername,
    string? DecisionReason,
    string? AuditEventId,
    long CreatedAtMs,
    long ExpiresAtMs,
    long? DecidedAtMs);

/// <summary>
/// 审批票据列表响应
/// </summary>
/// <param name="Items">票据列表</param>
public sealed record ConsentTicketListResponse(
    ConsentTicketDto[] Items);

/// <summary>
/// 写入不可变异议意见审计记录的请求
/// </summary>
/// <param name="Target">异议关联的目标对象标识</param>
/// <param name="Summary">异议摘要标题</param>
/// <param name="Detail">完整异议意见正文</param>
public sealed record RecordDissentRequest(
    string Target,
    string Summary,
    string Detail);

/// <summary>
/// 不可变异议意见写入结果
/// </summary>
/// <param name="AuditEventId">已写入的审计事件标识</param>
/// <param name="EntryKind">固定条目类型 dissenting_opinion</param>
public sealed record RecordDissentResponse(
    string AuditEventId,
    string EntryKind);

/// <summary>
/// 扩展 KernelJsonContext 以支持治理时间锁与审批票据契约的零反射源生成序列化
/// </summary>
[JsonSerializable(typeof(CreateTimeLockRequest))]
[JsonSerializable(typeof(TimeLockChallengeDto))]
[JsonSerializable(typeof(TimeLockSummaryDto))]
[JsonSerializable(typeof(TimeLockSummaryDto[]))]
[JsonSerializable(typeof(TimeLockListResponse))]
[JsonSerializable(typeof(ConsumeTimeLockRequest))]
[JsonSerializable(typeof(TimeLockConsumeResult))]
[JsonSerializable(typeof(CreateConsentTicketRequest))]
[JsonSerializable(typeof(DecideConsentTicketRequest))]
[JsonSerializable(typeof(ConsentTicketDto))]
[JsonSerializable(typeof(ConsentTicketDto[]))]
[JsonSerializable(typeof(ConsentTicketListResponse))]
[JsonSerializable(typeof(RecordDissentRequest))]
[JsonSerializable(typeof(RecordDissentResponse))]
[JsonSerializable(typeof(AuditChainVerificationResult))]
public sealed partial class KernelJsonContext
{
}
