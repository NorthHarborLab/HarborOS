namespace MistyBerry.AppSdk;

/// <summary>
/// 本次获准候选, 编号仅在本次请求有效
/// </summary>
/// <param name="Id">不含用户信息的短编号</param>
/// <param name="Label">获准用于判断的最短片段</param>
public sealed record MistyBerryAiCandidate(string Id, string Label);

/// <summary>
/// 在有界候选内作决策或重排, 默认禁止外发与收费
/// </summary>
/// <param name="RequestId">同次尝试保持不变的随机请求号</param>
/// <param name="Capability">decision 或 rerank</param>
/// <param name="Purpose">与管理员授权匹配的用途键</param>
/// <param name="Query">已按用途筛选的查询</param>
/// <param name="Candidates">调用方已核权的候选</param>
/// <param name="Limit">最大返回个数, 决策必须为一</param>
/// <param name="LocalOnly">禁止离机处理</param>
/// <param name="MaximumUsd">允许的单次最高美元费用</param>
/// <param name="TimeoutMs">调用总时限毫秒</param>
/// <param name="LogicalName">可选的逻辑模型限制</param>
public sealed record MistyBerryAiCandidateRequest(Guid RequestId, string Capability, string Purpose, string Query,
    MistyBerryAiCandidate[] Candidates, int Limit = 1, bool LocalOnly = true, decimal MaximumUsd = 0,
    int TimeoutMs = 2000, string? LogicalName = null);

/// <summary>
/// 路由回执仅携带有效编号和脱敏元数据, 不能据此执行候选动作
/// </summary>
/// <param name="Status">成功或固定的拒判及错误类别</param>
/// <param name="Ids">需调用方再次核权的有序子集</param>
/// <param name="InvocationId">实际预算预占编号, 未预占时为空</param>
/// <param name="Model">逻辑模型名</param>
/// <param name="Version">执行渠道版本</param>
/// <param name="PolicyVersion">策略修订号</param>
/// <param name="CostUsd">确认费用, 未知时为空</param>
/// <param name="DurationMs">处理耗时毫秒</param>
/// <param name="Reason">主选跳过或拒绝原因</param>
/// <param name="Location">实际处理位置</param>
public sealed record MistyBerryAiCandidateResult(string Status, string[] Ids, string? InvocationId = null,
    string? Model = null, string? Version = null, long PolicyVersion = 0, decimal? CostUsd = null,
    long DurationMs = 0, string? Reason = null, string? Location = null);
