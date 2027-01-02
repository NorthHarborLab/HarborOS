using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using MistyBerry.AppSdk;
using MistyBerry.Kernel.Contracts;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 绑定已核权的请求与唯一预算预占, 不记录候选正文
/// </summary>
/// <param name="Request">请求去重号</param>
/// <param name="Revision">策略版本</param>
/// <param name="Location">执行位置</param>
/// <param name="Reason">主选跳过原因</param>
/// <param name="Purpose">授权用途</param>
/// <param name="Attempt">配置中的渠道序号</param>
/// <param name="Unit">计量单位</param>
/// <param name="Units">计量数量</param>
/// <param name="Playground">仅由受控的桌面试验入口置位</param>
/// <param name="FreeLocal">无需付费的本地操作</param>
internal sealed record CandidateReservation(string Request, long Revision, string Location, string? Reason, string Purpose,
    int Attempt, string Unit, int Units, bool Playground, bool FreeLocal);

/// <summary>
/// 受限候选调用与预占结算, 所有入口共享同一策略快照和并发门控
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 禁止适配器在同一调用链内再次请求路由
    /// </summary>
    private static readonly AsyncLocal<bool> RoutingActive = new();

    /// <summary>
    /// 服务启动时建立的版本化静态渠道目录
    /// </summary>
    private readonly IReadOnlyDictionary<string, IAiCandidateAdapter> candidateAdapters = CreateAdapters([]);

    /// <summary>
    /// 只向管理端提供无密钥的只读描述
    /// </summary>
    /// <param name="ct">查询取消信号</param>
    /// <returns>本地渠道和待明确确认的线上候选, 枚举不会外发</returns>
    internal async Task<AiCandidateChannel[]> CandidateChannelsAsync(CancellationToken ct) =>
        [.. candidateAdapters.Values.Select(a => a.Channel), .. (await OnlineTargetsAsync(ct)).Select(t => t.Channel)];

    /// <summary>
    /// 建立可信渠道表, 重复版本或非法计价拒绝启动
    /// </summary>
    /// <param name="extras">由宿主显式注册的版本化适配器</param>
    /// <returns>按授权键索引的渠道</returns>
    private static Dictionary<string, IAiCandidateAdapter> CreateAdapters(IEnumerable<IAiCandidateAdapter> extras)
    {
        IAiCandidateAdapter[] rules = [new ExactCandidateRule("decision"), new ExactCandidateRule("rerank"), new LexicalReranker(), new WakeDecision()];
        var result = rules.Concat(extras).ToDictionary(a => a.Channel.Key, StringComparer.Ordinal);
        foreach (var a in result.Values)
        {
            var c = a.Channel;
            if (!AiCandidateRouter.Key(c.Model) || !AiCandidateRouter.Key(c.Version) ||
                c.Location is not ("local" or "online") || c.Capability is not ("decision" or "rerank") ||
                c.PriceUsd is < 0 or > 1000 || c.Unit is not ("call" or "candidate") ||
                c.Location == "local" && c.PriceUsd != 0 || c.Quality is < 0 or > 1 || c.LatencyMs < 0)
            {
                throw new InvalidOperationException("invalid_candidate_adapter");
            }
        }
        return result;
    }

    /// <summary>
    /// 按完整授权范围读取单条当前策略
    /// </summary>
    /// <param name="scope">账号应用用途及能力组合键</param>
    /// <param name="ct">调用期限</param>
    /// <returns>无配置时返回空</returns>
    internal async Task<AiCandidatePolicy?> CandidatePolicyAsync(string scope, CancellationToken ct)
    {
        var json = await aiDb.QuerySingleOrDefaultAsync("SELECT policy_json FROM ai_candidate_policies WHERE scope=$scope",
            r => r.GetString(0), p => p.AddWithValue("$scope", scope), ct);
        return json is null ? null : JsonSerializer.Deserialize(json, KernelJsonContext.Default.AiCandidatePolicy);
    }

    /// <summary>
    /// 从套接字绑定的在途身份或显式任务受理最小化候选
    /// </summary>
    /// <param name="ctx">已认证的套接字请求</param>
    /// <param name="identity">已启动的软件实例</param>
    /// <returns>只包含候选编号和调用回执的结果</returns>
    private async Task<IResult> CandidatesAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var app = identity.AppId;
        var account = supervisor.ResolveAttributionAccountId(app, ctx.Request.Headers);
        var task = supervisor.BillingTask(app, ctx.Request.Headers);
        if (account <= 0 || task is null && ctx.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken) ||
            !await CanUseScopedSdkAsync(ctx, app, account, "ai.invoke"))
        {
            return Error(ctx, 403, "forbidden");
        }
        var request = await Input(ctx, Sdk.MistyBerryAiCandidateRequest);
        var result = await RouteCandidatesAsync(app, account, task, request, false,
            () => supervisor.BillingTask(app, ctx.Request.Headers) == task
                ? CanUseScopedSdkAsync(ctx, app, account, "ai.invoke") : Task.FromResult(false), ctx.RequestAborted);
        return Results.Json(result, Sdk.MistyBerryAiCandidateResult);
    }

    /// <summary>
    /// 统一处理试验场及软件的有界请求, 仅在派发前选路
    /// </summary>
    /// <param name="app">受信来源</param>
    /// <param name="account">在途账号</param>
    /// <param name="task">已核权的委托计费范围</param>
    /// <param name="request">候选请求</param>
    /// <param name="playground">是否为已鉴权试验入口</param>
    /// <param name="authorized">重新检验调用方授权</param>
    /// <param name="ct">调用取消信号</param>
    /// <param name="preview">仅解释选路且不派发</param>
    /// <returns>脱敏回执或固定的失败类别</returns>
    internal async Task<MistyBerryAiCandidateResult> RouteCandidatesAsync(string app, long account, string? task,
        MistyBerryAiCandidateRequest request, bool playground, Func<Task<bool>> authorized, CancellationToken ct, bool preview = false)
    {
        if (RoutingActive.Value || account <= 0 || playground && app != "ai-playground" || !await authorized())
        {
            return new("forbidden", []);
        }
        if (!AiCandidateRouter.Valid(request))
        {
            return new("invalid_request", []);
        }
        if (request.Candidates.Length == 0)
        {
            return new("empty", []);
        }
        RoutingActive.Value = true;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(request.TimeoutMs);
        var token = deadline.Token;
        var clock = Stopwatch.StartNew();
        try
        {
            var scope = AiCandidateRouter.Scope(app, account, request.Capability, request.Purpose);
            var policy = await CandidatePolicyAsync(scope, token);
            if (policy is not { Enabled: true } || task is not null && !policy.AllowTasks)
            {
                return new("no_route", [], Reason: "policy");
            }
            var adapters = candidateAdapters;
            if (request.Capability == "decision" && policy.Online is { Length: > 0 } approvals)
            {
                var scoped = new Dictionary<string, IAiCandidateAdapter>(candidateAdapters, StringComparer.Ordinal);
                foreach (var target in await OnlineTargetsAsync(token))
                {
                    if (approvals.FirstOrDefault(a => a.Key == target.Channel.Key) is { } approved)
                    {
                        scoped.Add(approved.Key, new OnlineDecisionAdapter(target, approved.MaximumUsd, externalHttp, secretVault, supervisor));
                    }
                }
                adapters = scoped;
            }
            var (adapter, reason) = AiCandidateRouter.Select(policy, request, adapters, tidalGate.SampleNow().Inhibited);
            if (adapter is null)
            {
                return new("no_route", [], PolicyVersion: policy.Revision, Reason: reason);
            }
            if (adapter is CpuDecisionAdapter && !preview &&
                await permitQueue.SampleAsync(app, tidalGate, token) is not { Inhibited: false })
            {
                return new("no_route", [], PolicyVersion: policy.Revision, Reason: "pressure");
            }
            var channel = adapter.Channel;
            var ceiling = AiCandidateRouter.Ceiling(channel, request);
            if (preview)
            {
                return new("preview", [], Model: channel.Model, Version: channel.Version, PolicyVersion: policy.Revision,
                    CostUsd: ceiling, DurationMs: clock.ElapsedMilliseconds, Reason: reason ?? policy.Priority, Location: channel.Location);
            }
            var route = new CandidateReservation(request.RequestId.ToString("N"), policy.Revision, channel.Location, reason,
                request.Purpose, Array.IndexOf(policy.Channels, channel.Key) + 1, channel.Unit,
                channel.Unit == "call" ? 1 : request.Candidates.Length, playground, channel.Location == "local" && ceiling == 0);
            var gate = await EvaluateAndEnterAiBudgetAsync(app, account, token, new AiCharge(channel.Model,
                channel.Version, request.Capability, 0, "0", "0", task, ceiling, route));
            if (!gate.Allowed)
            {
                return new(gate.ErrorCode ?? "denied", [], PolicyVersion: policy.Revision);
            }
            var input = new CandidateInput(request.Query, request.Candidates, request.Limit,
                adapter is CpuDecisionAdapter ? account : 0);
            return await DispatchCandidateAsync(gate, scope, route, adapter, request, input, ceiling, authorized, clock, token);
        }
        catch (OperationCanceledException)
        {
            return new(ct.IsCancellationRequested ? "cancelled" : "timeout", []);
        }
        finally
        {
            RoutingActive.Value = false;
        }
    }

    /// <summary>
    /// 只派发一次, 失联保留未确认费用, 撤权后禁止交付
    /// </summary>
    /// <param name="gate">预占凭据</param>
    /// <param name="scope">权限范围</param>
    /// <param name="route">已记账的路由</param>
    /// <param name="adapter">唯一适配器</param>
    /// <param name="request">候选任务</param>
    /// <param name="input">按渠道隔离账号后的执行输入</param>
    /// <param name="ceiling">最高费用</param>
    /// <param name="authorized">调用方实时核权</param>
    /// <param name="clock">本次计时器</param>
    /// <param name="ct">截止信号</param>
    /// <returns>不包含任意错误正文的调用结果</returns>
    private async Task<MistyBerryAiCandidateResult> DispatchCandidateAsync(AiBudgetGateResult gate, string scope,
        CandidateReservation route, IAiCandidateAdapter adapter, MistyBerryAiCandidateRequest request, CandidateInput input, decimal ceiling,
        Func<Task<bool>> authorized, Stopwatch clock, CancellationToken ct)
    {
        var id = gate.InvocationId!.Value;
        var result = new MistyBerryAiCandidateResult("revoked", [], id.ToString(CultureInfo.InvariantCulture),
            adapter.Channel.Model, adapter.Channel.Version, route.Revision, Reason: route.Reason, Location: route.Location);
        string? failure = "ai_revoked";
        try
        {
            if (adapter.UnavailableReason() is { } problem)
            {
                failure = "ai_" + problem;
                return result with { Status = "no_route", Reason = problem };
            }
            if (adapter.Channel.Location == "local" && tidalGate.SampleNow().Inhibited)
            {
                failure = "ai_pressure";
                return result with { Status = "no_route", Reason = "pressure" };
            }
            using var prepared = adapter is OnlineDecisionAdapter online
                ? await online.PrepareAsync(input, gate.MaxOutputTokens, ct) : null;
            if (!await authorized() ||
                adapter is OnlineDecisionAdapter remote && !(await OnlineTargetsAsync(ct)).Contains(remote.Target) ||
                gate.Revalidate is null || !await gate.Revalidate(ct) ||
                (await CandidatePolicyAsync(scope, ct))?.Revision != route.Revision)
            {
                return result;
            }
            await MarkDispatchedAsync(gate, ct, scope, route.Revision, (adapter as OnlineDecisionAdapter)?.Target);
            var pending = adapter.InvokeAsync(input, ct);
            var receipt = adapter is CpuDecisionAdapter ? await pending : await pending.WaitAsync(ct);
            ct.ThrowIfCancellationRequested();
            if (!AiCandidateRouter.Accept(request, receipt, ceiling))
            {
                failure = "ai_invalid_response";
                return result with { Status = "invalid_response", DurationMs = clock.ElapsedMilliseconds };
            }
            var status = receipt.Abstained ? "abstained" : "success";
            var settled = await aiDb.ExecuteWriteAsync("""
                UPDATE ai_invocations SET status='success',cost_decimal=$cost,duration_ms=$ms,error_message=$error,
                  prompt_tokens=$prompt,completion_tokens=$completion
                WHERE id=$id AND dispatched=1 AND status='reserved'
                """, p =>
            {
                p.AddWithValue("$id", id);
                p.AddWithValue("$prompt", receipt.PromptTokens);
                p.AddWithValue("$completion", receipt.CompletionTokens);
                p.AddWithValue("$cost", receipt.CostUsd.ToString(CultureInfo.InvariantCulture));
                p.AddWithValue("$ms", clock.ElapsedMilliseconds);
                p.AddWithValue("$error", receipt.Abstained ? "ai_abstained" : DBNull.Value);
            }, CancellationToken.None);
            failure = null;
            if (settled != 1)
            {
                return result with { Status = "unconfirmed" };
            }
            if (!await authorized() || adapter is CpuDecisionAdapter && !adapter.Available ||
                adapter is OnlineDecisionAdapter sent && !(await OnlineTargetsAsync(CancellationToken.None)).Contains(sent.Target) ||
                (await CandidatePolicyAsync(scope, CancellationToken.None))?.Revision != route.Revision ||
                ct.IsCancellationRequested)
            {
                var rejected = ct.IsCancellationRequested ? "expired" : "revoked";
                await aiDb.ExecuteWriteAsync("UPDATE ai_invocations SET error_message=$reason WHERE id=$id AND status='success'",
                    p =>
                    {
                        p.AddWithValue("$id", id);
                        p.AddWithValue("$reason", "ai_" + rejected);
                    }, CancellationToken.None);
                return result with { Status = rejected, CostUsd = receipt.CostUsd, DurationMs = clock.ElapsedMilliseconds };
            }
            return result with { Status = status, Ids = receipt.Ids, CostUsd = receipt.CostUsd, DurationMs = clock.ElapsedMilliseconds };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (adapter is OnlineDecisionAdapter && !gate.Dispatched && ex is InvalidDataException)
            {
                failure = "ai_online_config";
                return result with { Status = "no_route", Reason = "online_config", DurationMs = clock.ElapsedMilliseconds };
            }
            if (adapter is CpuDecisionAdapter && gate.Dispatched && failure is not null)
            {
                var reason = ex switch
                {
                    MistyBerry.Inference.InferenceResourceLimitException => "pressure",
                    OperationCanceledException => "timeout",
                    _ => "cpu_worker_failed"
                };
                failure = "ai_" + reason;
                // 固定本地模型无外部费用, 取消后仍保留原编号去重, 不遗留待对账的预占
                await aiDb.ExecuteWriteAsync("""
                    UPDATE ai_invocations SET status='cancelled',cost_decimal='0',error_message=$error,duration_ms=$ms
                    WHERE id=$id AND status='reserved'
                    """, p =>
                {
                    p.AddWithValue("$error", failure);
                    p.AddWithValue("$ms", clock.ElapsedMilliseconds);
                    p.AddWithValue("$id", id);
                }, CancellationToken.None);
                return result with { Status = reason, Reason = reason, CostUsd = 0, DurationMs = clock.ElapsedMilliseconds };
            }
            failure = AiFailureCode(ex, false);
            return result with { Status = gate.Dispatched ? "unconfirmed" : "cancelled", Reason = failure, DurationMs = clock.ElapsedMilliseconds };
        }
        finally
        {
            await FinishAiBudgetAsync(gate, failure, clock.ElapsedMilliseconds);
        }
    }
}
