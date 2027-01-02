using MistyBerry.AppSdk;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Packages;
using System.Globalization;
using System.Text.Json;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 提供管理员候选策略维护, 有界试验和只读调用追溯
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 与应用套接字共享渠道注册表及预算并发池
    /// </summary>
    private KernelSdkSocketHost CandidateHost => context.RequestServices.GetRequiredService<KernelSdkSocketHost>();

    /// <summary>
    /// 读取显式授权的渠道与按作用域保存的策略
    /// </summary>
    /// <returns>无密钥的管理快照</returns>
    private async Task<IResult> RoutingSnapshotAsync()
    {
        if (!User.Profile.IsAdmin)
        {
            return Error(403, "forbidden");
        }
        var rows = await Ai.QueryListAsync("SELECT policy_json FROM ai_candidate_policies ORDER BY scope",
            r => JsonSerializer.Deserialize(r.GetString(0), KernelJsonContext.Default.AiCandidatePolicy)!, cancellationToken: Ct);
        return Results.Json(new AiRoutingSnapshot(rows.ToArray(), await CandidateHost.CandidateChannelsAsync(Ct), User.Profile.Id),
            KernelJsonContext.Default.AiRoutingSnapshot);
    }

    /// <summary>
    /// 以作用域和修订号作比较写入, 禁止旧客户端覆盖或自动开通未知渠道
    /// </summary>
    /// <returns>新版本或冲突错误</returns>
    private async Task<IResult> SaveRoutingPolicyAsync()
    {
        if (!User.Profile.IsAdmin || (User.Until ?? 0) <= Now)
        {
            return Error(403, "sudo_elevation_required");
        }
        var policy = await Read(KernelJsonContext.Default.AiCandidatePolicy);
        var catalog = await CandidateHost.CandidateChannelsAsync(Ct);
        var approvals = policy.Online ?? [];
        if (!AiCandidateRouter.Key(policy.AppId) || !MbpkgPackageInstaller.ValidCatalogId(policy.AppId) ||
            !AiCandidateRouter.Key(policy.Purpose) || policy.Capability is not ("decision" or "rerank") ||
            !long.TryParse(policy.AccountId, NumberStyles.None, CultureInfo.InvariantCulture, out var account) ||
            account <= 0 || account.ToString(CultureInfo.InvariantCulture) != policy.AccountId ||
            policy.Revision is < 0 or >= 9007199254740991 || policy.MaximumUsd is < 0 or > 1000 ||
            policy.Priority is not ("order" or "cost" or "speed" or "quality") ||
            policy.Channels is not { Length: > 0 and <= 3 } ||
            policy.Channels.Distinct(StringComparer.Ordinal).Count() != policy.Channels.Length ||
            approvals.Length > 3 || approvals.Any(a => a is null || a.MaximumUsd is < 0 or > 1000 ||
                !policy.Channels.Contains(a.Key) || policy.Enabled && !catalog.Any(c => c.Key == a.Key && c.Protocol is not null)) ||
            approvals.DistinctBy(a => a.Key).Count() != approvals.Length ||
            policy.Channels.Any(k => k is not { Length: > 0 and <= 200 } ||
                policy.Enabled && !catalog.Any(c => c.Key == k && c.Capability == policy.Capability && c.Supports(policy.Purpose) &&
                    (c.Protocol is null || approvals.Any(a => a.Key == k)))))
        {
            return Error();
        }
        var scope = AiCandidateRouter.Scope(policy.AppId, account, policy.Capability, policy.Purpose);
        AuditTarget = scope;
        var updated = policy with { Revision = policy.Revision + 1 };
        var count = await Ai.ExecuteWriteAsync("""
            INSERT INTO ai_candidate_policies(scope,revision,policy_json)
            SELECT $scope,$next,$json WHERE $previous=0 OR EXISTS(
              SELECT 1 FROM ai_candidate_policies WHERE scope=$scope AND revision=$previous)
            ON CONFLICT(scope) DO UPDATE SET revision=$next,policy_json=$json WHERE revision=$previous
            """, p =>
        {
            p.AddWithValue("$scope", scope);
            p.AddWithValue("$previous", policy.Revision);
            p.AddWithValue("$next", updated.Revision);
            p.AddWithValue("$json", JsonSerializer.Serialize(updated, KernelJsonContext.Default.AiCandidatePolicy));
        }, Ct);
        if (count != 1)
        {
            return Error(409, "ai_policy_changed");
        }
        ResolveRealtimeHub()?.PublishTransientInvalidation("ai.usage", null, TimeSpan.FromSeconds(2));
        return Results.Json(updated, KernelJsonContext.Default.AiCandidatePolicy);
    }

    /// <summary>
    /// 试验仅归属当前管理员与试验场, 不允许冒充目标应用或委托任务
    /// </summary>
    /// <returns>与套接字同构的回执</returns>
    private async Task<IResult> TestRoutingAsync()
    {
        if (!User.Profile.IsAdmin)
        {
            return Error(403, "forbidden");
        }
        var request = await Read(MistyBerryAppSdkJsonContext.Default.MistyBerryAiCandidateRequest);
        if (request.Purpose != "playground")
        {
            return Error();
        }
        var preview = context.Request.Query["preview"] == "1";
        var result = await CandidateHost.RouteCandidatesAsync("ai-playground", CurrentAccountId, null, request, true,
            () => Task.FromResult(User.Profile.IsAdmin && (preview || request.LocalOnly && request.MaximumUsd == 0 ||
                (User.Until ?? 0) > Now)), Ct, preview);
        return Results.Json(result, MistyBerryAppSdkJsonContext.Default.MistyBerryAiCandidateResult);
    }

    /// <summary>
    /// 按能力查看最近一百笔路由计量, 不返回请求文本和候选结果
    /// </summary>
    /// <returns>脱敏调用行或拒绝响应</returns>
    private async Task<IResult> RoutingUsageAsync()
    {
        if (!User.Profile.IsAdmin)
        {
            return Error(403, "forbidden");
        }
        var cap = context.Request.Query["capability"].ToString();
        if (cap is not ("" or "decision" or "rerank"))
        {
            return Error();
        }
        var rows = await Ai.QueryListAsync("""
            SELECT CAST(id AS TEXT),caller_source,CAST(account_id AS TEXT),route_purpose,meter,model_logical_name,
                upstream_model,route_location,route_revision,route_attempt,route_reason,status,error_message,
                cost_decimal,duration_ms,route_unit,route_units,created_at_ms,task_scope,route_request
            FROM ai_invocations WHERE route_request IS NOT NULL AND ($cap='' OR meter=$cap)
            ORDER BY created_at_ms DESC,id DESC LIMIT 100
            """, r => new AiRouteUsage(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4),
                r.GetString(5), r.GetString(6), r.GetString(7), r.GetInt64(8), r.GetInt32(9), r.GetNullableString(10),
                r.GetString(11), r.GetNullableString(12), r.GetString(13), r.GetInt64(14), r.GetString(15), r.GetInt32(16),
                r.GetInt64(17), r.GetNullableString(18), r.GetString(19)), p => p.AddWithValue("$cap", cap), Ct);
        return Results.Json(rows.ToArray(), KernelJsonContext.Default.AiRouteUsageArray);
    }
}
