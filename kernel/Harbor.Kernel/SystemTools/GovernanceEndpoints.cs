using System.Security.Cryptography;
using System.Text.Json;
using Harbor.HostBridge;
using Harbor.Kernel.Configuration;
using Harbor.Kernel.Contracts;
using Harbor.Kernel.SystemTools;
using Harbor.Sqlite;

namespace Harbor.Kernel.Core;

/// <summary>
/// 暴露治理时间锁, 审批票据与审计链完整性核验接口
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 独立映射治理相关 HTTP 端点供 KernelApplication 单行挂载
    /// </summary>
    /// <param name="app">应用实例</param>
    /// <param name="db">核心数据库</param>
    /// <param name="keys">用途密钥</param>
    /// <param name="options">内核配置</param>
    /// <param name="hostBridge">宿主机特权守护桥接客户端</param>
    internal static void MapGovernance(
        WebApplication app,
        SqliteDatabase db,
        MasterKeyProvider keys,
        KernelOptions options,
        IHarborHostBridge hostBridge)
    {
        var routes = app.MapGroup("/api/governance");
        routes.MapPost("/timelocks", Invoke(api =>
            api.WithAccess(null, async () => await api.CreateTimeLock(await api.Read(KernelJsonContext.Default.CreateTimeLockRequest)))));
        routes.MapPost("/timelocks/consume", Invoke(api =>
            api.WithAccess(null, async () => await api.ConsumeTimeLock(await api.Read(KernelJsonContext.Default.ConsumeTimeLockRequest)))));
        routes.MapGet("/timelocks", Invoke(api =>
            api.WithAccess(null, () => api.ListTimeLocks())));
        routes.MapPost("/timelocks/{id}/cancel", Invoke(api =>
            api.WithAccess(null, () => api.CancelTimeLock())));

        routes.MapPost("/services/{operation}/{step}", Invoke(api =>
            api.WithSudoAccess("harbor-services", () => api.HostResult(api.ApprovedServiceAsync), "governance.service")));
        routes.MapPost("/exports", Invoke(api => api.WithAccess(null, () => api.ApprovedExportAsync(false))));
        routes.MapPost("/consents/{id}/export/rollback", Invoke(api => api.WithAccess(null, () => api.ApprovedExportAsync(true, true))));
        routes.MapPost("/consents/{id}/export", Invoke(api => api.WithAccess(null, () => api.ApprovedExportAsync(true))));
        routes.MapPost("/consents", Invoke(api =>
            api.WithAccess(null, async () => await api.CreateConsentTicket(await api.Read(KernelJsonContext.Default.CreateConsentTicketRequest)))));
        routes.MapGet("/consents", Invoke(api =>
            api.WithAccess(null, () => api.ListConsentTickets())));
        routes.MapGet("/consents/{id}", Invoke(api =>
            api.WithAccess(null, () => api.GetConsentTicket())));
        routes.MapPost("/consents/{id}/proxy-resolution", Invoke(api =>
            api.WithSudoAccess("system-audit", api.ResolveProxyAsync, "governance.proxy.resolved")));
        routes.MapPost("/consents/{id}/cancel", Invoke(api =>
            api.WithAccess(null, () => api.CancelConsentAsync(), "governance.consent.cancelled")));
        routes.MapPost("/consents/{id}/approve", Invoke(api =>
            api.WithAccess(null, async () => await api.DecideConsentTicket(true, await api.Read(KernelJsonContext.Default.DecideConsentTicketRequest)))));
        routes.MapPost("/consents/{id}/reject", Invoke(api =>
            api.WithAccess(null, async () => await api.DecideConsentTicket(false, await api.Read(KernelJsonContext.Default.DecideConsentTicketRequest)))));

        routes.MapGet("/audit/verify", Invoke(api =>
            api.WithAccess("system-audit", () => api.VerifyAuditChain())));
        routes.MapPost("/audit/dissent", Invoke(api =>
            api.WithAccess(null, async () => await api.RecordDissent(await api.Read(KernelJsonContext.Default.RecordDissentRequest)))));

        RequestDelegate Invoke(Func<CoreApi, Task<IResult>> handler) => async http =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var api = new CoreApi(http, db, keys, options, hostBridge);
            IResult result;
            try
            {
                result = await handler(api);
            }
            catch (JsonException)
            {
                result = api.Error();
            }
            catch (ArgumentException)
            {
                result = api.Error();
            }
            catch (CryptographicException)
            {
                result = api.Error(500, "decryption_failed");
            }

            await result.ExecuteAsync(http);
        };
    }

    /// <summary>
    /// 创建治理服务实例 (优先从 DI 解析, 否则按请求上下文即时构建)
    /// </summary>
    /// <returns>治理服务实例</returns>
    private GovernanceService Governance =>
        context.RequestServices.GetService<GovernanceService>() ??
        new GovernanceService(db, Audit);

    /// <summary>
    /// 当前客户端 IP 文本
    /// </summary>
    private string ClientIp => context.Connection.RemoteIpAddress?.ToString() ?? string.Empty;

    /// <summary>
    /// 构造治理域本地化错误响应
    /// </summary>
    /// <param name="status">HTTP 状态码</param>
    /// <param name="code">稳定机器错误码</param>
    /// <returns>错误响应</returns>
    private IResult GovernanceError(int status, string code)
    {
        var (zh, en) = code switch
        {
            "timelock_cooling_off" => ("操作尚在时间锁冷静期内, 请等待倒计时结束", "Operation is still in the time-lock cooling-off window."),
            "timelock_clock_reset" => ("检测到系统重启或单调时钟回退, 请重新发起时间锁挑战", "System restart or monotonic clock reset detected; issue a new challenge."),
            "timelock_invalid_token" => ("时间锁挑战令牌无效", "Invalid time-lock challenge token."),
            "timelock_digest_mismatch" => ("操作摘要与时间锁挑战绑定值不匹配", "Operation digest does not match the time-lock challenge."),
            "timelock_expired" => ("时间锁挑战令牌已过期", "Time-lock challenge token has expired."),
            "timelock_not_active" => ("时间锁挑战已被核销或取消", "Time-lock challenge is no longer active."),
            "break_glass_denied" => ("当前请求不满足应急旁路放行条件", "Emergency break-glass predicate denied this override."),
            "consent_expired" => ("审批票据已过期", "Consent ticket has expired."),
            "consent_already_decided" => ("审批票据已处理, 不可重复变更", "Consent ticket has already been decided."),
            _ => ("请求参数无效", "Invalid request parameters.")
        };
        if (code is "not_found" or "auth_admin_required" or "validation_failed")
        {
            return Error(status, code);
        }

        var message = KernelLocalizer.Locale(context) == "en-US" ? en : zh;
        return Results.Json(
            new KernelErrorResponse(code, message),
            KernelJsonContext.Default.KernelErrorResponse,
            statusCode: status);
    }

    /// <summary>
    /// 发起新的治理时间锁冷却挑战
    /// </summary>
    /// <param name="request">创建请求</param>
    /// <returns>包含一次性令牌的响应</returns>
    private async Task<IResult> CreateTimeLock(CreateTimeLockRequest request)
    {
        var challenge = await Governance.CreateTimeLockAsync(
            request,
            SnowflakeId.Parse(User.Profile.Id),
            User.Profile.Username,
            ClientIp,
            Ct);
        return Results.Json(challenge, KernelJsonContext.Default.TimeLockChallengeDto, statusCode: 201);
    }

    /// <summary>
    /// 核销时间锁挑战令牌
    /// </summary>
    /// <param name="request">核销请求</param>
    /// <returns>核销结果响应</returns>
    private async Task<IResult> ConsumeTimeLock(ConsumeTimeLockRequest request)
    {
        var hasSudo = (User.Until ?? 0) > Now;
        var result = await Governance.ConsumeTimeLockAsync(
            request,
            SnowflakeId.Parse(User.Profile.Id),
            User.Profile.Username,
            User.Profile.IsAdmin,
            hasSudo,
            ClientIp,
            Ct);
        var statusCode = result.Allowed
            ? 200
            : result.ErrorCode is "timelock_cooling_off" or "timelock_clock_reset" or "timelock_expired" or "timelock_not_active"
                ? 409
                : 403;
        return Results.Json(result, KernelJsonContext.Default.TimeLockConsumeResult, statusCode: statusCode);
    }

    /// <summary>
    /// 列出近期治理时间锁挑战摘要
    /// </summary>
    /// <returns>列表响应</returns>
    private async Task<IResult> ListTimeLocks()
    {
        long? ownerFilter = User.Profile.IsAdmin ? null : SnowflakeId.Parse(User.Profile.Id);
        var items = await Governance.ListTimeLocksAsync(Number("limit", 100, 500), Ct, ownerFilter);
        return Results.Json(new TimeLockListResponse(items), KernelJsonContext.Default.TimeLockListResponse);
    }

    /// <summary>
    /// 取消处于冷静期中的时间锁挑战
    /// </summary>
    /// <returns>取消响应</returns>
    private async Task<IResult> CancelTimeLock()
    {
        var cancelled = await Governance.CancelTimeLockAsync(
            TargetId,
            SnowflakeId.Parse(User.Profile.Id),
            User.Profile.Username,
            ClientIp,
            Ct,
            isAdmin: User.Profile.IsAdmin);
        return cancelled ? Results.NoContent() : GovernanceError(404, "not_found");
    }

    /// <summary>
    /// 创建持久化审批票据
    /// </summary>
    /// <param name="request">创建请求</param>
    /// <returns>审批票据响应</returns>
    private async Task<IResult> CreateConsentTicket(CreateConsentTicketRequest request)
    {
        if (request.OperationKind?.Trim() == "export.create")
        {
            return Error();
        }
        var ticket = await Governance.CreateConsentTicketAsync(
            request,
            SnowflakeId.Parse(User.Profile.Id),
            User.Profile.Username,
            ClientIp,
            Ct);
        return Results.Json(ticket, KernelJsonContext.Default.ConsentTicketDto, statusCode: 201);
    }

    /// <summary>
    /// 为显式在场的用户生成或执行只创建新文件的隔离导出
    /// </summary>
    /// <param name="execute">是否核销已批准的请求</param>
    /// <returns>审批票据或执行回执</returns>
    /// <param name="rollback">仅撤回已完成的原始结果</param>
    private async Task<IResult> ApprovedExportAsync(bool execute, bool rollback = false)
    {
        var input = await Read(ExportJson.Default.ApprovedExport);
        if (!input.Valid)
        {
            return Error();
        }
        var actor = SnowflakeId.Parse(User.Profile.Id);
        if (!execute)
        {
            var ticket = await Governance.CreateConsentTicketAsync(
                new CreateConsentTicketRequest("export.create", input.Digest(actor),
                    $"{input.AppId} / {input.TaskId} / {input.Name}.txt", input.Version, 600),
                actor, User.Profile.Username, ClientIp, Ct);
            return Results.Json(ticket, KernelJsonContext.Default.ConsentTicketDto, statusCode: 201);
        }
        if ((User.Until ?? 0) <= Now)
        {
            return Error(403, "sudo_elevation_required");
        }
        var folder = Path.Combine(options.DataDirectory, "approved-exports");
        var ticketId = SnowflakeId.Parse(TargetId);
        var accepted = rollback
            ? await Governance.RollbackExportAsync(ticketId, actor, input, folder, Ct)
            : await Governance.ExecuteExportAsync(ticketId, actor, input, folder, Ct);
        return accepted ? Results.NoContent() : GovernanceError(409, "consent_already_decided");
    }

    /// <summary>
    /// 申请人在执行认领前撤销待处理或已批准的操作
    /// </summary>
    /// <returns>取消回执</returns>
    private async Task<IResult> CancelConsentAsync()
    {
        var changed = await db.ExecuteWriteAsync("""
            UPDATE governance_consent_tickets SET status='cancelled'
            WHERE id=$id AND requested_by_account_id=$actor AND status IN ('pending','approved')
            """, p =>
        {
            p.AddWithValue("$id", TargetId);
            p.AddWithValue("$actor", User.Profile.Id);
        }, Ct);
        return changed == 1 ? Results.NoContent() : GovernanceError(409, "consent_already_decided");
    }

    /// <summary>
    /// 列出审批票据
    /// </summary>
    /// <returns>审批票据列表响应</returns>
    private async Task<IResult> ListConsentTickets()
    {
        long? ownerFilter = User.Profile.IsAdmin ? null : SnowflakeId.Parse(User.Profile.Id);
        var items = await Governance.ListConsentTicketsAsync(Query("status"), Number("limit", 100, 500), Ct, ownerFilter);
        return Results.Json(new ConsentTicketListResponse(items), KernelJsonContext.Default.ConsentTicketListResponse);
    }

    /// <summary>
    /// 获取单个审批票据详情
    /// </summary>
    /// <returns>票据详情响应</returns>
    private async Task<IResult> GetConsentTicket()
    {
        long? requiredOwner = User.Profile.IsAdmin ? null : SnowflakeId.Parse(User.Profile.Id);
        var ticket = await Governance.GetConsentTicketAsync(TargetId, Ct, requiredOwner);
        return ticket is null
            ? Error(404, "not_found")
            : Results.Json(ticket, KernelJsonContext.Default.ConsentTicketDto);
    }

    /// <summary>
    /// 人工核对结果未知的代理写请求并绑定外部凭证摘要
    /// </summary>
    /// <returns>单次对账结果</returns>
    private async Task<IResult> ResolveProxyAsync()
    {
        if (!User.Profile.IsAdmin)
        {
            return Error(403, "auth_admin_required");
        }
        var input = await Read(KernelJsonContext.Default.JsonObject);
        if (input["executed"] is not System.Text.Json.Nodes.JsonValue flag || !flag.TryGetValue<bool>(out var executed))
        {
            return Error();
        }
        var resolved = await Governance.ResolveProxyAsync(SnowflakeId.Parse(TargetId), SnowflakeId.Parse(User.Profile.Id),
            input["proofDigest"]?.ToString() ?? "", executed, Ct);
        return resolved ? Results.NoContent() : GovernanceError(409, "operation_not_unknown");
    }

    /// <summary>
    /// 管理员审批或拒绝待处理票据
    /// </summary>
    /// <param name="approve">是否批准</param>
    /// <param name="request">审批说明</param>
    /// <returns>更新后的票据响应</returns>
    private async Task<IResult> DecideConsentTicket(bool approve, DecideConsentTicketRequest request)
    {
        if (!User.Profile.IsAdmin)
        {
            return Error(403, "auth_admin_required");
        }

        var (ticket, errorCode) = await Governance.DecideConsentTicketAsync(
            TargetId,
            approve,
            request,
            SnowflakeId.Parse(User.Profile.Id),
            User.Profile.Username,
            ClientIp,
            Ct);
        if (errorCode is not null)
        {
            var status = errorCode switch
            {
                "not_found" => 404,
                "validation_failed" => 400,
                _ => 409
            };
            return GovernanceError(status, errorCode);
        }

        return Results.Json(ticket!, KernelJsonContext.Default.ConsentTicketDto);
    }

    /// <summary>
    /// 核验指定月份审计库的 SHA-256 哈希链完整性
    /// </summary>
    /// <returns>校验报告响应</returns>
    private async Task<IResult> VerifyAuditChain()
    {
        var month = Query("month");
        if (string.IsNullOrWhiteSpace(month))
        {
            month = RollingAuditStore.Month(DateTimeOffset.UtcNow);
        }

        var result = await Audit.VerifyChainAsync(month, Ct);
        return Results.Json(result, KernelJsonContext.Default.AuditChainVerificationResult);
    }

    /// <summary>
    /// 写入一条不可变异议意见审计记录
    /// </summary>
    /// <param name="request">异议记录请求</param>
    /// <returns>写入结果响应</returns>
    private async Task<IResult> RecordDissent(RecordDissentRequest request)
    {
        var auditEventId = await Governance.RecordDissentingOpinionAsync(
            request,
            SnowflakeId.Parse(User.Profile.Id),
            User.Profile.Username,
            ClientIp,
            Ct);
        return Results.Json(
            new RecordDissentResponse(auditEventId, RollingAuditStore.EntryKindDissentingOpinion),
            KernelJsonContext.Default.RecordDissentResponse,
            statusCode: 201);
    }
}
