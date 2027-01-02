namespace MistyBerry.AppSdk;

/// <summary>
/// 描述常驻后台或前台应用更新桌面任务栏伴生胶囊状态的请求
/// </summary>
/// <param name="Status">状态枚举 (idle, listening, thinking, working, attention 或 quiet)</param>
/// <param name="Summary">可选简短脱敏摘要</param>
/// <param name="BadgeText">可选短徽章文本</param>
public sealed record MistyBerrySdkCompanionStateRequest(
    string Status,
    string? Summary = null,
    string? BadgeText = null);

/// <summary>
/// 描述桌面伴生胶囊状态的回执与当前快照
/// </summary>
/// <param name="AppId">发布应用标识</param>
/// <param name="Status">状态枚举值</param>
/// <param name="Summary">简短脱敏摘要</param>
/// <param name="BadgeText">短徽章文本</param>
/// <param name="UpdatedAtMs">更新 UTC 毫秒时间戳</param>
public sealed record MistyBerrySdkCompanionStateResponse(
    string AppId,
    string Status,
    string? Summary,
    string? BadgeText,
    long UpdatedAtMs);

/// <summary>
/// 描述应用向桌面浮层提交低打扰伴生提议卡片的请求
/// </summary>
/// <param name="DedupeKey">防重复打扰去重键 (拒绝或接地去皮后同键不再弹窗)</param>
/// <param name="Kind">提议类型 (proposal, discovery, warning 或 choreography)</param>
/// <param name="Title">提议标题</param>
/// <param name="Summary">提议正文摘要</param>
/// <param name="TtlSeconds">提议有效秒数 (默认 3600)</param>
/// <param name="ChoreographyJson">可选桌面空间编排计划 JSON</param>
/// <param name="ActionPayloadJson">可选附加意图参数 JSON</param>
public sealed record MistyBerrySdkCompanionProposalRequest(
    string DedupeKey,
    string Kind,
    string Title,
    string Summary,
    int TtlSeconds = 3600,
    string? ChoreographyJson = null,
    string? ActionPayloadJson = null);

/// <summary>
/// 描述桌面伴生提议卡片及用户决策回执快照
/// </summary>
/// <param name="ProposalId">提议唯一标识</param>
/// <param name="AppId">发起应用标识</param>
/// <param name="DedupeKey">去重键</param>
/// <param name="Kind">提议类型</param>
/// <param name="Title">提议标题</param>
/// <param name="Summary">提议摘要</param>
/// <param name="ChoreographyJson">可选空间编排计划 JSON</param>
/// <param name="ActionPayloadJson">可选附加意图参数 JSON</param>
/// <param name="Status">状态 (pending, accepted, rejected, grounded, expired 或 cancelled)</param>
/// <param name="DecisionNote">用户决策备注</param>
/// <param name="CreatedAtMs">创建 UTC 毫秒时间戳</param>
/// <param name="ExpiresAtMs">过期 UTC 毫秒时间戳</param>
/// <param name="DecidedAtMs">决策 UTC 毫秒时间戳</param>
public sealed record MistyBerrySdkCompanionProposalDto(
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
/// 描述应用查询当前账号伴生提议列表的响应
/// </summary>
/// <param name="Items">提议记录列表</param>
public sealed record MistyBerrySdkCompanionProposalListResponse(
    IReadOnlyList<MistyBerrySdkCompanionProposalDto> Items);

/// <summary>
/// 描述桌面聚合在场活跃度快照 (严禁包含按键内容或窗口正文)
/// </summary>
/// <param name="State">聚合状态 (active, idle 或 locked)</param>
/// <param name="IdleSeconds">空闲秒数</param>
/// <param name="WindowFocused">桌面窗口是否聚焦</param>
/// <param name="UpdatedAtMs">最后更新 UTC 毫秒时间戳</param>
public sealed record MistyBerrySdkPresenceSnapshot(
    string State,
    int IdleSeconds,
    bool WindowFocused,
    long UpdatedAtMs);

/// <summary>
/// 描述常驻应用按持久授权申请短时后台只读委托令牌的请求
/// </summary>
/// <param name="AccountId">目标授权账号标识</param>
/// <param name="TaskId">业务任务标识</param>
/// <param name="Purpose">本次只读任务用途</param>
/// <param name="TtlSeconds">令牌有效秒数 (5 到 300)</param>
public sealed record MistyBerrySdkBackgroundDelegationLeaseRequest(
    long AccountId,
    string TaskId,
    string Purpose,
    int TtlSeconds = 300);

/// <summary>
/// 描述内核签发的账号级短时后台委托令牌响应
/// </summary>
/// <param name="DelegatedTaskToken">用于请求头 X-MistyBerry-Delegated-Task-Token 的受限令牌</param>
/// <param name="AccountId">绑定的授权账号标识</param>
/// <param name="Generation">对应的授权代次</param>
/// <param name="ExpiresAtMs">过期 UTC 毫秒时间戳</param>
public sealed record MistyBerrySdkBackgroundDelegationLeaseResponse(
    string DelegatedTaskToken,
    long AccountId,
    int Generation,
    long ExpiresAtMs);

/// <summary>
/// 描述将父级 MCP 票据单层受限子委托给目标工兵应用的请求
/// </summary>
/// <param name="ParentSignedToken">由当前应用持有的父级签名票据</param>
/// <param name="TargetAppId">接收子票据的目标应用标识</param>
/// <param name="AllowedTools">必须为父票据子集的工具列表</param>
/// <param name="ScopeJson">不得超出父票据范围的 JSON 约束</param>
/// <param name="MaxCalls">不超过父票据剩余额度的最大调用次数</param>
/// <param name="TtlSeconds">不超过父票据剩余有效期的秒数</param>
public sealed record MistyBerrySdkMcpSubdelegateRequest(
    string ParentSignedToken,
    string TargetAppId,
    IReadOnlyList<string> AllowedTools,
    string ScopeJson = "{}",
    int MaxCalls = 4,
    int TtlSeconds = 120);

/// <summary>
/// 描述单个 AI 预算作用域在当日 UTC 窗口内的限额, 已用额度与在途并发摘要
/// </summary>
/// <param name="ScopeKey">策略作用范围键 (global, app:{id} 或 account:{id})</param>
/// <param name="DailyLimitUsd">每日消费限额十进制字符串</param>
/// <param name="SpentTodayUsd">当日已消费, 预占与待核对总额十进制字符串</param>
/// <param name="RemainingUsd">当日剩余可用额度十进制字符串</param>
/// <param name="MaxOutputTokens">单次最大输出 Token 上限</param>
/// <param name="MaxConcurrency">最大并发请求数</param>
/// <param name="ActiveConcurrency">当前在途并发请求数</param>
public sealed record MistyBerrySdkAiBudgetScopeSummary(
    string ScopeKey,
    string DailyLimitUsd,
    string SpentTodayUsd,
    string RemainingUsd,
    int MaxOutputTokens,
    int MaxConcurrency,
    int ActiveConcurrency);

/// <summary>
/// 描述本机单个订阅制 AI CLI 引擎的非阻塞配额缓存快照
/// </summary>
/// <param name="Engine">引擎标识 (agy 或 codex)</param>
/// <param name="Available">可执行文件是否探测可用</param>
/// <param name="LoginRequired">是否需要人工重新登录</param>
/// <param name="AccountType">可选账号订阅等级摘要</param>
/// <param name="Quotas">配额窗口明细集合</param>
public sealed record MistyBerrySdkAiCliQuotaEntry(
    string Engine,
    bool Available,
    bool LoginRequired,
    string? AccountType,
    IReadOnlyList<MistyBerrySdkAiCliQuotaWindow> Quotas);

/// <summary>
/// 描述面向 System Pulse 的 AI 预算使用量与本机 CLI 配额只读汇总响应
/// </summary>
/// <param name="CollectedAtMs">采样 UTC 毫秒时间戳</param>
/// <param name="GlobalSpentTodayUsd">全局当日已消费与预占总额十进制字符串</param>
/// <param name="UnconfirmedCount">待人工核对结算的 AI 调用条数</param>
/// <param name="Policies">命中的预算策略作用域摘要列表</param>
/// <param name="CliQuotas">本机 CLI 引擎配额缓存摘要列表</param>
public sealed record MistyBerrySdkAiBudgetSummaryResponse(
    long CollectedAtMs,
    string GlobalSpentTodayUsd,
    int UnconfirmedCount,
    IReadOnlyList<MistyBerrySdkAiBudgetScopeSummary> Policies,
    IReadOnlyList<MistyBerrySdkAiCliQuotaEntry> CliQuotas);
