using System.Text.Json.Serialization;

namespace MistyBerry.Kernel.Contracts;

/// <summary>
/// 描述受控操作状态流水中的单条事件记录
/// </summary>
/// <param name="Status">状态标识</param>
/// <param name="AtMs">状态发生 UTC 毫秒时间戳</param>
/// <param name="Recorded">是否已同步至月度滚动审计库</param>
public sealed record GovernedOperationEventDto(
    string Status,
    long AtMs,
    bool Recorded);

/// <summary>
/// 描述面向桌面统一治理中心的单条审批或受控操作视图
/// </summary>
/// <param name="ConsentId">审批票据唯一标识</param>
/// <param name="OperationId">业务操作号 (普通审批单为空)</param>
/// <param name="ActorAccountId">发起账号标识</param>
/// <param name="RequestedByUsername">发起人用户名</param>
/// <param name="AppId">关联应用标识</param>
/// <param name="AppVersion">绑定应用版本号</param>
/// <param name="BatchId">来源任务批次标识</param>
/// <param name="OperationKind">操作类别代码</param>
/// <param name="Title">审批标题</param>
/// <param name="TargetSummary">目标版本或受控动作摘要</param>
/// <param name="InputDigest">规范化输入参数摘要</param>
/// <param name="CostMicros">预占成本上限 (微单位)</param>
/// <param name="SettledMicros">已核销实际成本 (微单位)</param>
/// <param name="Status">当前状态</param>
/// <param name="Reversible">是否具备受控自动回退能力</param>
/// <param name="RecoveryBoundary">明确披露的恢复与不可逆边界说明</param>
/// <param name="CreatedAtMs">创建 UTC 毫秒时间戳</param>
/// <param name="ExpiresAtMs">过期 UTC 毫秒时间戳</param>
/// <param name="DispatchedAtMs">派发 UTC 毫秒时间戳</param>
/// <param name="DecidedAtMs">人工审批决定 UTC 毫秒时间戳</param>
/// <param name="DecisionByUsername">审批人用户名</param>
/// <param name="DecisionReason">审批说明</param>
/// <param name="Journal">操作状态迁移事件列表</param>
public sealed record GovernedOperationViewDto(
    string ConsentId,
    string? OperationId,
    long ActorAccountId,
    string RequestedByUsername,
    string? AppId,
    string? AppVersion,
    string? BatchId,
    string OperationKind,
    string Title,
    string TargetSummary,
    string InputDigest,
    long CostMicros,
    long? SettledMicros,
    string Status,
    bool Reversible,
    string RecoveryBoundary,
    long CreatedAtMs,
    long ExpiresAtMs,
    long? DispatchedAtMs,
    long? DecidedAtMs,
    string? DecisionByUsername,
    string? DecisionReason,
    IReadOnlyList<GovernedOperationEventDto> Journal);

/// <summary>
/// 描述待人工对账结算的 AI 预占调用记录
/// </summary>
/// <param name="Id">AI 调用记录编号</param>
/// <param name="AccountId">归属账号标识</param>
/// <param name="CallerSource">调用来源标识</param>
/// <param name="ModelLogicalName">逻辑模型名称</param>
/// <param name="Meter">计量类型</param>
/// <param name="ReservedCostDecimal">预占金额十进制字符串</param>
/// <param name="CreatedAtMs">创建 UTC 毫秒时间戳</param>
/// <param name="TaskScope">可选任务范围键</param>
/// <param name="Dispatched">是否已越过派发边界</param>
public sealed record UnconfirmedAiInvocationDto(
    string Id,
    long AccountId,
    string CallerSource,
    string ModelLogicalName,
    string Meter,
    string ReservedCostDecimal,
    long CreatedAtMs,
    string? TaskScope,
    bool Dispatched);

/// <summary>
/// 描述面向桌面用户的账号级持久后台只读委托视图
/// </summary>
/// <param name="Id">委托唯一标识</param>
/// <param name="AccountId">归属账号标识</param>
/// <param name="AppId">被授权应用标识</param>
/// <param name="Scopes">已授予的只读范围代码集合</param>
/// <param name="Generation">授权代次</param>
/// <param name="ExpiresAtMs">到期 UTC 毫秒时间戳</param>
/// <param name="Paused">是否处于暂停状态</param>
/// <param name="RevokedAtMs">撤销 UTC 毫秒时间戳</param>
/// <param name="UpdatedAtMs">最后更新 UTC 毫秒时间戳</param>
public sealed record BackgroundDelegationDto(
    string Id,
    long AccountId,
    string AppId,
    IReadOnlyList<string> Scopes,
    int Generation,
    long ExpiresAtMs,
    bool Paused,
    long? RevokedAtMs,
    long UpdatedAtMs);

/// <summary>
/// 描述创建, 更新或暂停账号级后台只读委托的请求
/// </summary>
/// <param name="Scopes">允许的只读观察范围代码集合</param>
/// <param name="TtlDays">有效期天数 (1 到 90)</param>
/// <param name="Paused">是否暂停后台委托</param>
public sealed record UpsertBackgroundDelegationRequest(
    IReadOnlyList<string> Scopes,
    int TtlDays = 30,
    bool Paused = false);

/// <summary>
/// 描述人工接管未知或补偿失败操作的核销请求
/// </summary>
/// <param name="ResolutionState">人工核定终态 (manual, executed 或 failed)</param>
/// <param name="Reason">核对依据与处理备注</param>
public sealed record ManualTakeoverRequest(
    string ResolutionState,
    string Reason);

/// <summary>
/// 描述统一桌面治理中心的聚合视图响应
/// </summary>
/// <param name="PendingCount">当前待审批条目数</param>
/// <param name="UnresolvedCount">当前结果未知, 补偿失败或待人工接管的条目数</param>
/// <param name="UnconfirmedAiCount">待核销的 AI 预占账单数</param>
/// <param name="Operations">按创建时间倒序排列的审批与受控操作列表</param>
/// <param name="UnconfirmedAiInvocations">待对账的 AI 预占调用列表</param>
/// <param name="TimeLocks">活跃或近期时间锁挑战列表</param>
/// <param name="Delegations">当前账号的后台只读委托列表</param>
public sealed record GovernanceOverviewResponse(
    int PendingCount,
    int UnresolvedCount,
    int UnconfirmedAiCount,
    IReadOnlyList<GovernedOperationViewDto> Operations,
    IReadOnlyList<UnconfirmedAiInvocationDto> UnconfirmedAiInvocations,
    IReadOnlyList<TimeLockSummaryDto> TimeLocks,
    IReadOnlyList<BackgroundDelegationDto> Delegations);

/// <summary>
/// 描述桌面常驻伴生状态快照
/// </summary>
/// <param name="AppId">发布状态的常驻或前台应用标识</param>
/// <param name="Status">伴生胶囊状态枚举值</param>
/// <param name="Summary">可选简短摘要文案</param>
/// <param name="BadgeText">可选徽章短文本</param>
/// <param name="UpdatedAtMs">更新 UTC 毫秒时间戳</param>
public sealed record DesktopCompanionStateDto(
    string AppId,
    string Status,
    string? Summary,
    string? BadgeText,
    long UpdatedAtMs);

/// <summary>
/// 描述浮层内待用户决定的单条伴生提议卡片
/// </summary>
/// <param name="ProposalId">提议唯一标识</param>
/// <param name="AppId">发起应用标识</param>
/// <param name="DedupeKey">防重复打扰去重键</param>
/// <param name="Kind">提议类别</param>
/// <param name="Title">提议标题</param>
/// <param name="Summary">提议摘要</param>
/// <param name="ChoreographyJson">可选空间编排计划 JSON</param>
/// <param name="ActionPayloadJson">可选附加意图载荷 JSON</param>
/// <param name="Status">当前状态</param>
/// <param name="DecisionNote">可选用户决策备注</param>
/// <param name="CreatedAtMs">创建 UTC 毫秒时间戳</param>
/// <param name="ExpiresAtMs">过期 UTC 毫秒时间戳</param>
/// <param name="DecidedAtMs">决策 UTC 毫秒时间戳</param>
public sealed record DesktopCompanionProposalDto(
    string ProposalId,
    string AppId,
    string DedupeKey,
    string Kind,
    string Title,
    string Summary,
    string? ChoreographyJson,
    string? ActionPayloadJson,
    string Status,
    string? DecisionNote,
    long CreatedAtMs,
    long ExpiresAtMs,
    long? DecidedAtMs);

/// <summary>
/// 描述桌面重连时恢复的伴生胶囊与提议流快照
/// </summary>
/// <param name="State">当前账号最新伴生胶囊状态</param>
/// <param name="Proposals">当前有效待处理提议卡列表</param>
/// <param name="PendingApprovalCount">当前账号待审批治理请求数</param>
/// <param name="UnresolvedOperationCount">当前账号未决或待恢复操作数</param>
public sealed record DesktopCompanionSnapshotResponse(
    DesktopCompanionStateDto? State,
    IReadOnlyList<DesktopCompanionProposalDto> Proposals,
    int PendingApprovalCount,
    int UnresolvedOperationCount);

/// <summary>
/// 描述用户在浮层中对伴生提议提交决定的请求
/// </summary>
/// <param name="Decision">决策动作 (accept, reject 或 ground)</param>
/// <param name="Note">可选决策备注</param>
public sealed record DecideCompanionProposalRequest(
    string Decision,
    string? Note = null);

/// <summary>
/// 描述 Shell 上报脱敏在场活跃度聚合心跳的请求
/// </summary>
/// <param name="State">聚合状态 (active, idle 或 locked)</param>
/// <param name="IdleSeconds">空闲秒数</param>
/// <param name="WindowFocused">浏览器桌面窗口是否处于聚焦态</param>
public sealed record UpdateDesktopPresenceRequest(
    string State,
    int IdleSeconds,
    bool WindowFocused);

/// <summary>
/// 描述返回给 Shell 的后台委托列表响应
/// </summary>
/// <param name="Items">委托记录列表</param>
public sealed record BackgroundDelegationListResponse(
    IReadOnlyList<BackgroundDelegationDto> Items);

/// <summary>
/// 描述不可变异议意见只读视图
/// </summary>
/// <param name="Id">审计事件唯一标识</param>
/// <param name="ActorUsername">提出异议的用户名</param>
/// <param name="Target">异议目标标识</param>
/// <param name="Detail">异议摘要与正文详情</param>
/// <param name="CreatedAtMs">记录 UTC 毫秒时间戳</param>
/// <param name="EntryHash">SHA-256 哈希链摘要</param>
public sealed record DissentingOpinionDto(
    string Id,
    string ActorUsername,
    string Target,
    string Detail,
    long CreatedAtMs,
    string EntryHash);

/// <summary>
/// 描述不可变异议意见列表响应
/// </summary>
/// <param name="Items">按时间倒序排列的异议意见列表</param>
public sealed record DissentingOpinionListResponse(
    IReadOnlyList<DissentingOpinionDto> Items);

/// <summary>
/// 描述发起微应用工厂无网沙箱验证构建的请求
/// </summary>
/// <param name="SourcePath">待验证应用源码根目录绝对路径</param>
/// <param name="Reason">可选发起理由</param>
public sealed record ForgeVerifyRequest(
    string SourcePath,
    string? Reason = null);

/// <summary>
/// 描述微应用工厂构建与治理签名安装记录视图
/// </summary>
/// <param name="Id">构建记录唯一标识</param>
/// <param name="AppId">应用标识</param>
/// <param name="Version">目标版本号</param>
/// <param name="SourcePath">源码目录绝对路径</param>
/// <param name="Status">状态 (verified_pending_approval, verify_failed, installed 或 rolled_back)</param>
/// <param name="ConsentTicketId">关联审批票据标识</param>
/// <param name="PackageSha256">沙箱外签名后的安装包 SHA-256 摘要</param>
/// <param name="PreviousVersion">安装前已有版本号 (首次安装为空)</param>
/// <param name="VerificationLog">脱敏截断的沙箱验证日志</param>
/// <param name="ErrorCode">可选错误代码</param>
/// <param name="RequestedByUsername">发起人用户名</param>
/// <param name="CreatedAtMs">创建 UTC 毫秒时间戳</param>
/// <param name="UpdatedAtMs">更新 UTC 毫秒时间戳</param>
public sealed record ForgeBuildDto(
    string Id,
    string AppId,
    string Version,
    string SourcePath,
    string Status,
    string? ConsentTicketId,
    string? PackageSha256,
    string? PreviousVersion,
    string VerificationLog,
    string? ErrorCode,
    string RequestedByUsername,
    long CreatedAtMs,
    long UpdatedAtMs);

/// <summary>
/// 描述微应用工厂构建记录列表响应
/// </summary>
/// <param name="Items">按时间倒序排列的构建记录列表</param>
public sealed record ForgeBuildListResponse(
    IReadOnlyList<ForgeBuildDto> Items);

/// <summary>
/// 描述批准后触发沙箱外签名并安装构建产物的请求
/// </summary>
/// <param name="GrantedCapabilities">可选显式授予能力列表</param>
/// <param name="Reason">可选安装备注</param>
public sealed record ForgeSignInstallRequest(
    string[]? GrantedCapabilities = null,
    string? Reason = null);

/// <summary>
/// 描述回滚已安装的微应用工厂构建产物的请求
/// </summary>
/// <param name="Reason">可选回滚原因</param>
public sealed record ForgeRollbackRequest(
    string? Reason = null);

/// <summary>
/// 为统一治理中心与桌面伴生通道注册源生成 JSON 序列化元数据
/// </summary>
[JsonSerializable(typeof(GovernedOperationEventDto))]
[JsonSerializable(typeof(GovernedOperationEventDto[]))]
[JsonSerializable(typeof(IReadOnlyList<GovernedOperationEventDto>))]
[JsonSerializable(typeof(GovernedOperationViewDto))]
[JsonSerializable(typeof(GovernedOperationViewDto[]))]
[JsonSerializable(typeof(IReadOnlyList<GovernedOperationViewDto>))]
[JsonSerializable(typeof(UnconfirmedAiInvocationDto))]
[JsonSerializable(typeof(UnconfirmedAiInvocationDto[]))]
[JsonSerializable(typeof(IReadOnlyList<UnconfirmedAiInvocationDto>))]
[JsonSerializable(typeof(BackgroundDelegationDto))]
[JsonSerializable(typeof(BackgroundDelegationDto[]))]
[JsonSerializable(typeof(IReadOnlyList<BackgroundDelegationDto>))]
[JsonSerializable(typeof(UpsertBackgroundDelegationRequest))]
[JsonSerializable(typeof(ManualTakeoverRequest))]
[JsonSerializable(typeof(GovernanceOverviewResponse))]
[JsonSerializable(typeof(BackgroundDelegationListResponse))]
[JsonSerializable(typeof(DissentingOpinionDto))]
[JsonSerializable(typeof(DissentingOpinionDto[]))]
[JsonSerializable(typeof(IReadOnlyList<DissentingOpinionDto>))]
[JsonSerializable(typeof(DissentingOpinionListResponse))]
[JsonSerializable(typeof(ForgeVerifyRequest))]
[JsonSerializable(typeof(ForgeBuildDto))]
[JsonSerializable(typeof(ForgeBuildDto[]))]
[JsonSerializable(typeof(IReadOnlyList<ForgeBuildDto>))]
[JsonSerializable(typeof(ForgeBuildListResponse))]
[JsonSerializable(typeof(ForgeSignInstallRequest))]
[JsonSerializable(typeof(ForgeRollbackRequest))]
[JsonSerializable(typeof(DesktopCompanionStateDto))]
[JsonSerializable(typeof(DesktopCompanionProposalDto))]
[JsonSerializable(typeof(DesktopCompanionProposalDto[]))]
[JsonSerializable(typeof(IReadOnlyList<DesktopCompanionProposalDto>))]
[JsonSerializable(typeof(DesktopCompanionSnapshotResponse))]
[JsonSerializable(typeof(DecideCompanionProposalRequest))]
[JsonSerializable(typeof(UpdateDesktopPresenceRequest))]
public sealed partial class KernelJsonContext
{
}
