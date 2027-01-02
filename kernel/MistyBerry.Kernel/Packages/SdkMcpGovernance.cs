using System.Text.Json;
using MistyBerry.AppSdk;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.SystemTools;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 绑定仅由前台应用调用的申请和查询, 不提供自动批准能力
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 请求和查阅当前应用的操作, 只交付脱敏回执
    /// </summary>
    /// <param name="ctx">在途调用请求</param>
    /// <param name="identity">已核验的运行中应用</param>
    /// <param name="call">一次性工具票据上下文</param>
    /// <param name="ct">取消信号</param>
    /// <returns>状态或审计摘要</returns>
    private async Task<string> McpGovernanceAsync(HttpContext ctx, MistyBerrySdkContextResponse identity, McpToolCall call, CancellationToken ct)
    {
        if (call.Account <= 0 || supervisor.ResolveCaller(identity.AppId, ctx.Request.Headers)?.AccountId != call.Account ||
            call.Name is not ("approvals.request" or "approvals.status" or "operations.receipt" or "audit.query"))
        {
            throw new UnauthorizedAccessException();
        }
        var service = new GovernanceService(coreDb, auditStore);
        var args = call.Arguments;
        var id = args["operationId"]!.ToString();
        if (call.Name == "approvals.request")
        {
            var request = new OperationIntent(call.Account, identity.AppId, identity.Version, call.BatchId, id,
                args["operationKind"]!.ToString(), args["targetVersion"]!.ToString(), args["inputDigest"]!.ToString(),
                args["costMicros"]!.GetValue<long>(), args["ttlSeconds"]!.GetValue<int>());
            await service.RequestOperationAsync(request, ct);
        }
        var result = await service.OperationReceiptAsync(call.Account, identity.AppId, id, call.Name == "audit.query", ct);
        return result.ToJsonString();
    }

    /// <summary>
    /// 将代理写调用绑定到单次批准的目标, 请求摘要和执行账号
    /// </summary>
    /// <param name="ctx">当前前台请求</param>
    /// <param name="identity">已认证应用身份</param>
    /// <param name="call">已核验的操作</param>
    /// <param name="execute">绑定密钥代理的委托</param>
    /// <param name="ct">取消信号</param>
    /// <returns>代理响应</returns>
    private async Task<string> McpProxyWriteAsync(HttpContext ctx, MistyBerrySdkContextResponse identity, McpToolCall call,
        Func<CancellationToken, Task<string>> execute, CancellationToken ct)
    {
        if (call.Account <= 0 || supervisor.ResolveCaller(identity.AppId, ctx.Request.Headers)?.AccountId != call.Account)
        {
            throw new UnauthorizedAccessException();
        }
        return await DispatchApprovedProxyAsync(new GovernanceService(coreDb, auditStore), identity, call, execute, ct);
    }

    /// <summary>
    /// 比对摘要, 在调用前核销人工授权并区分最终成功与异步受理
    /// </summary>
    /// <param name="service">治理服务</param>
    /// <param name="identity">经核实的应用身份</param>
    /// <param name="call">单次工具调用</param>
    /// <param name="execute">凭据与目标再次核准后的实际发送方法</param>
    /// <param name="ct">撤销信号</param>
    /// <returns>代理响应</returns>
    internal static async Task<string> DispatchApprovedProxyAsync(GovernanceService service, MistyBerrySdkContextResponse identity,
        McpToolCall call, Func<CancellationToken, Task<string>> execute, CancellationToken ct)
    {
        var args = call.Arguments.DeepClone().AsObject();
        var id = args["operationId"]?.ToString() ?? throw new UnauthorizedAccessException();
        args.Remove("operationId");
        var target = new Uri(args["url"]!.ToString(), UriKind.Absolute);
        if (target.UserInfo.Length > 0 || target.Fragment.Length > 0 || call.Account <= 0 || call.Name != "secrets.proxy")
        {
            throw new UnauthorizedAccessException();
        }
        var approved = await service.FindOperationAsync(call.Account, identity.AppId, id, ct);
        var actual = approved with
        {
            Kind = "proxy.write", Version = identity.Version, Batch = call.BatchId, Input = McpArgumentDigest.Compute(args),
            Cost = 0, Target = args["method"]!.ToString().ToUpperInvariant() + " " + target.GetLeftPart(UriPartial.Path)
        };
        var ticket = await service.ClaimOperationAsync(actual, ct);
        string result;
        int status;
        try
        {
            result = await execute(ct);
            status = JsonSerializer.Deserialize(result, KernelJsonContext.Default.MistyBerrySdkSecretProxyResponse)?.StatusCode ?? 0;
        }
        catch
        {
            await service.AdvanceOperationAsync(ticket, "executing", "unknown", null, CancellationToken.None);
            throw;
        }
        var outcome = status is >= 200 and < 300 and not 202 ? "executed" : "unknown";
        if (!await service.AdvanceOperationAsync(ticket, "executing", outcome, null, CancellationToken.None))
        {
            throw new UnauthorizedAccessException();
        }
        return result;
    }
}
