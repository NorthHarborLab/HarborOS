using MistyBerry.AppSdk;
using MistyBerry.Kernel.Contracts;
using System.Globalization;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 适配器只消费获准输入, 本地进程池独占账号分区键, 不得向工作器传递该键
/// </summary>
/// <param name="Query">任务片段</param>
/// <param name="Candidates">候选编号和标签</param>
/// <param name="Limit">返回上限</param>
/// <param name="LocalAccount">仅本地进程池可用的分区键, 其他渠道为零</param>
internal sealed record CandidateInput(string Query, MistyBerryAiCandidate[] Candidates, int Limit, long LocalAccount = 0);

/// <summary>
/// 可信适配器的有限回执, 不允许回传自由文本或工具动作
/// </summary>
/// <param name="Ids">有序候选子集</param>
/// <param name="Abstained">拒判标志</param>
/// <param name="CostUsd">已确认的实际费用</param>
/// <param name="Scores">可选的已校准分数</param>
/// <param name="PromptTokens">经核对的输入用量, 非令牌计价为零</param>
/// <param name="CompletionTokens">经核对的输出用量, 非令牌计价为零</param>
internal sealed record CandidateReceipt(string[] Ids, bool Abstained, decimal CostUsd, double[]? Scores = null,
    int PromptTokens = 0, int CompletionTokens = 0);

/// <summary>
/// 每个实例只负责一个固定版本的渠道, 禁止内部选路和重试
/// </summary>
internal interface IAiCandidateAdapter
{
    /// <summary>
    /// 不含密钥的受信渠道描述
    /// </summary>
    AiCandidateChannel Channel { get; }

    /// <summary>
    /// 派发前的本地可用性检查, 不得调用外部服务
    /// </summary>
    bool Available { get; }

    /// <summary>
    /// 提供派发前的固定故障原因, 不允许暴露渠道响应原文
    /// </summary>
    /// <returns>渠道可用时返回空引用</returns>
    string? UnavailableReason() => Available ? null : "unavailable";

    /// <summary>
    /// 执行一次已获准的候选判断
    /// </summary>
    /// <param name="input">最小化任务</param>
    /// <param name="ct">途中过期或撤销信号</param>
    /// <returns>有界回执, 未知结果抛出异常</returns>
    Task<CandidateReceipt> InvokeAsync(CandidateInput input, CancellationToken ct);
}

/// <summary>
/// 显式启用的本地精确匹配规则, 不使用模型或虚构分数
/// </summary>
/// <param name="capability">决策或重排</param>
internal sealed class ExactCandidateRule(string capability) : IAiCandidateAdapter
{
    /// <summary>
    /// 规则与真实模型使用独立名称, 不允许升级时隐式选中
    /// </summary>
    public AiCandidateChannel Channel { get; } = new("local.exact", "1", capability, "local", 0, "call");

    /// <summary>
    /// 纯规则无外部依赖
    /// </summary>
    public bool Available => true;

    /// <summary>
    /// 决策只接受唯一完全匹配, 重排仅返回匹配项
    /// </summary>
    /// <param name="input">已核权标签</param>
    /// <param name="ct">取消信号</param>
    /// <returns>确定性子集或拒判</returns>
    public Task<CandidateReceipt> InvokeAsync(CandidateInput input, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var ids = input.Candidates.Where(c => string.Equals(c.Label, input.Query, StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Id).ToArray();
        var abstain = Channel.Capability == "decision" && ids.Length != 1;
        return Task.FromResult(new CandidateReceipt(abstain ? [] : ids.Take(input.Limit).ToArray(), abstain, 0));
    }
}

/// <summary>
/// 在已核权渠道中按稳定顺序选择一个, 选择过程不调用任何模型
/// </summary>
internal static class AiCandidateRouter
{
    /// <summary>
    /// 构造库内独立的授权范围键
    /// </summary>
    /// <param name="app">应用标识</param>
    /// <param name="account">账号</param>
    /// <param name="cap">能力</param>
    /// <param name="purpose">用途</param>
    /// <returns>无歧义的策略标识</returns>
    internal static string Scope(string app, long account, string cap, string purpose) =>
        string.Create(CultureInfo.InvariantCulture, $"{app}/{account}/{cap}/{purpose}");

    /// <summary>
    /// 检查短标识符, 避免将任意文本写入账本
    /// </summary>
    /// <param name="value">待验标识</param>
    /// <returns>是否为有限标识</returns>
    internal static bool Key(string? value) => value is { Length: > 0 and <= 80 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');

    /// <summary>
    /// 在任何路由或费用处理前排除无效输入
    /// </summary>
    /// <param name="r">解码后的请求</param>
    /// <returns>输入是否符合契约</returns>
    internal static bool Valid(MistyBerryAiCandidateRequest r) =>
        r.RequestId != Guid.Empty && r.Capability is "decision" or "rerank" && Key(r.Purpose) &&
        r.Query is { Length: > 0 and <= 2048 } && !string.IsNullOrWhiteSpace(r.Query) &&
        r.TimeoutMs is >= 50 and <= 30000 && r.MaximumUsd is >= 0 and <= 1000 &&
        (r.LogicalName is null || Key(r.LogicalName)) && r.Limit is >= 1 and <= 32 &&
        (r.Capability != "decision" || r.Limit == 1) && r.Candidates is { Length: <= 32 } &&
        r.Candidates.All(c => c is not null && Key(c.Id) && c.Label is { Length: > 0 and <= 512 }) &&
        r.Candidates.DistinctBy(c => c.Id).Count() == r.Candidates.Length;

    /// <summary>
    /// 按计价单位计算本次预占上界
    /// </summary>
    /// <param name="channel">受信渠道</param>
    /// <param name="r">已验证输入</param>
    /// <returns>最高费用</returns>
    internal static decimal Ceiling(AiCandidateChannel channel, MistyBerryAiCandidateRequest r) =>
        channel.PriceUsd * (channel.Unit == "candidate" ? r.Candidates.Length : 1);

    /// <summary>
    /// 验证返回编号和成本, 不采纳未知候选及无效分数
    /// </summary>
    /// <param name="r">原请求</param>
    /// <param name="reply">适配器回执</param>
    /// <param name="ceiling">本次费用上限</param>
    /// <returns>回执是否可采纳</returns>
    internal static bool Accept(MistyBerryAiCandidateRequest r, CandidateReceipt reply, decimal ceiling) =>
        reply.Ids is not null && reply.Ids.Length <= r.Limit && reply.CostUsd >= 0 && reply.CostUsd <= ceiling &&
        (reply.Abstained ? reply.Ids.Length == 0 : r.Capability != "decision" || reply.Ids.Length == 1) &&
        reply.Ids.Distinct(StringComparer.Ordinal).Count() == reply.Ids.Length &&
        reply.Ids.All(id => r.Candidates.Any(c => c.Id == id)) &&
        (reply.Scores is null || reply.Scores.Length == reply.Ids.Length &&
            reply.Scores.All(s => double.IsFinite(s) && s is >= 0 and <= 1));

    /// <summary>
    /// 过滤未授权位置和费用, 对缺少可比实测数据的渠道保留配置顺序
    /// </summary>
    /// <param name="policy">当前有效策略</param>
    /// <param name="request">请求限制</param>
    /// <param name="adapters">已注册渠道</param>
    /// <param name="pressure">本机是否在退让</param>
    /// <returns>选中渠道和优先项跳过原因</returns>
    internal static (IAiCandidateAdapter? Adapter, string? Reason) Select(AiCandidatePolicy policy,
        MistyBerryAiCandidateRequest request, IReadOnlyDictionary<string, IAiCandidateAdapter> adapters, bool pressure)
    {
        var eligible = new List<IAiCandidateAdapter>();
        string? reason = null;
        foreach (var key in policy.Channels)
        {
            if (!adapters.TryGetValue(key, out var a) || a.Channel.Capability != request.Capability)
            {
                reason ??= "capability";
                continue;
            }
            var c = a.Channel;
            if (request.LogicalName is not null && request.LogicalName != c.Model)
            {
                reason ??= "logical_name";
                continue;
            }
            if (c.Location == "online" && (request.LocalOnly || !policy.AllowRemote))
            {
                reason ??= "local_only";
                continue;
            }
            if (Ceiling(c, request) > Math.Min(policy.MaximumUsd, request.MaximumUsd))
            {
                reason ??= "price_limit";
                continue;
            }
            var issue = !c.Supports(request.Purpose) ? "unsupported_purpose" :
                c.LatencyMs > request.TimeoutMs ? "deadline" :
                pressure && c.Location == "local" ? "pressure" : a.UnavailableReason();
            if (issue is not null)
            {
                reason ??= issue;
                continue;
            }
            if (c.PriceUsd > 0 && (eligible.Count == 0 || eligible[0].Channel.Key != policy.Channels[0]) &&
                key != policy.Channels[0] && request.LogicalName is null)
            {
                reason = "paid_fallback";
                continue;
            }
            eligible.Add(a);
        }
        var selected = policy.Priority switch
        {
            "cost" => eligible.MinBy(a => Ceiling(a.Channel, request)),
            "speed" when eligible.All(a => a.Channel.LatencyMs.HasValue) => eligible.MinBy(a => a.Channel.LatencyMs),
            "quality" when eligible.All(a => a.Channel.Quality.HasValue) => eligible.MaxBy(a => a.Channel.Quality),
            _ => eligible.FirstOrDefault()
        };
        if (selected is null)
        {
            return (null, reason ?? "unavailable");
        }
        if (selected.Channel.Key == policy.Channels[0])
        {
            return (selected, null);
        }
        return (selected, selected == eligible[0] ? reason : policy.Priority);
    }
}
