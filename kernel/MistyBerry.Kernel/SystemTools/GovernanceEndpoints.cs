using System.Security.Cryptography;
using System.Text.Json;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Configuration;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.SystemTools;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.Core;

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
        IMistyBerryHostBridge hostBridge)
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
            api.WithSudoAccess("mistyberry-services", () => api.HostResult(api.ApprovedServiceAsync), "governance.service")));
        routes.MapPost("/exports", Invoke(api => api.WithAccess(null, () => api.ApprovedExportAsync(false))));
        routes.MapPost("/consents/{id}/export/rollback", Invoke(api => api.WithAccess(null, () => api.ApprovedExportAsync(true, true))));
        routes.MapPost("/consents/{id}/export", Invoke(api => api.WithAccess(null, () => api.ApprovedExportAsync(true))));
        routes.MapPost("/consents", Invoke(api =>
            api.WithAccess(null, async () => await api.CreateConsentTicket(await api.Read(KernelJsonContext.Default.CreateConsentTicketRequest)))));
        routes.MapGet("/consents", Invoke(api =>
            api.WithAccess(null, () => api.ListConsentTickets())));
        routes.MapGet("/overview", Invoke(api =>
            api.WithAccess(null, () => api.GetGovernanceOverviewAsync())));
        routes.MapGet("/consents/{id}", Invoke(api =>
            api.WithAccess(null, () => api.GetConsentTicket())));
        routes.MapPost("/consents/{id}/proxy-resolution", Invoke(api =>
            api.WithSudoAccess("system-audit", api.ResolveProxyAsync, "governance.proxy.resolved")));
        routes.MapPost("/consents/{id}/manual-takeover", Invoke(api =>
            api.WithAccess(null, async () =>
                await api.ManualTakeoverAsync(await api.Read(KernelJsonContext.Default.ManualTakeoverRequest)), "governance.manual_takeover")));
        routes.MapPost("/consents/{id}/cancel", Invoke(api =>
            api.WithAccess(null, () => api.CancelConsentAsync(), "governance.consent.cancelled")));
        routes.MapPost("/consents/{id}/approve", Invoke(api =>
            api.WithAccess(null, async () => await api.DecideConsentTicket(true, await api.Read(KernelJsonContext.Default.DecideConsentTicketRequest)))));
        routes.MapPost("/consents/{id}/reject", Invoke(api =>
            api.WithAccess(null, async () => await api.DecideConsentTicket(false, await api.Read(KernelJsonContext.Default.DecideConsentTicketRequest)))));

        routes.MapGet("/audit/verify", Invoke(api =>
            api.WithAccess("system-audit", () => api.VerifyAuditChain())));
        routes.MapGet("/audit/dissent", Invoke(api =>
            api.WithAccess(null, () => api.ListDissents())));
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
        new GovernanceService(db, Audit, breakGlassPredicate: GovernanceService.EvaluateUlyssesBreakGlass);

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
        if (changed == 1)
        {
            await EmitGovernanceUpdatedAsync(SnowflakeId.Parse(User.Profile.Id), "cancelled", Ct).ConfigureAwait(false);
            return Results.NoContent();
        }
        return GovernanceError(409, "consent_already_decided");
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
    /// 聚合返回当前账号或管理员全局的待批操作, 未决核对项, 恢复边界, 未确认 AI 账单, 时间锁及后台委托
    /// </summary>
    /// <returns>统一桌面治理中心总览响应</returns>
    private async Task<IResult> GetGovernanceOverviewAsync()
    {
        var accountId = SnowflakeId.Parse(User.Profile.Id);
        var isAdmin = User.Profile.IsAdmin;
        var now = Now;

        // 读取总览前先推进已过期状态, 确保桌面显示的待批与未知结果准确
        await db.ExecuteWriteAsync("""
            UPDATE governance_consent_tickets
            SET status = CASE status WHEN 'executing' THEN 'unknown' ELSE 'expired' END
            WHERE status IN ('pending', 'approved', 'executing')
              AND expires_at_ms <= $now
              AND id IN (SELECT ticket FROM governed_operations);
            """, p => p.AddWithValue("$now", now), Ct).ConfigureAwait(false);
        await db.ExecuteWriteAsync("""
            UPDATE governance_consent_tickets
            SET status = 'expired'
            WHERE status = 'pending'
              AND expires_at_ms <= $now
              AND id NOT IN (SELECT ticket FROM governed_operations);
            """, p => p.AddWithValue("$now", now), Ct).ConfigureAwait(false);

        var rows = await db.QueryListAsync(
            isAdmin
                ? """
                  SELECT t.id, o.operation_id, t.requested_by_account_id, t.requested_by_username,
                         o.app, o.version, o.batch, t.operation_kind, t.title, t.reason,
                         COALESCE(o.target_version, t.reason), COALESCE(o.input_digest, t.operation_digest),
                         COALESCE(o.cost_micros, 0), o.settled_micros, t.status,
                         t.created_at_ms, t.expires_at_ms, o.dispatched_at, t.decided_at_ms,
                         t.decision_by_username, t.decision_reason
                  FROM governance_consent_tickets t
                  LEFT JOIN governed_operations o ON o.ticket = t.id
                  ORDER BY t.created_at_ms DESC
                  LIMIT 150;
                  """
                : """
                  SELECT t.id, o.operation_id, t.requested_by_account_id, t.requested_by_username,
                         o.app, o.version, o.batch, t.operation_kind, t.title, t.reason,
                         COALESCE(o.target_version, t.reason), COALESCE(o.input_digest, t.operation_digest),
                         COALESCE(o.cost_micros, 0), o.settled_micros, t.status,
                         t.created_at_ms, t.expires_at_ms, o.dispatched_at, t.decided_at_ms,
                         t.decision_by_username, t.decision_reason
                  FROM governance_consent_tickets t
                  LEFT JOIN governed_operations o ON o.ticket = t.id
                  WHERE t.requested_by_account_id = $actor
                  ORDER BY t.created_at_ms DESC
                  LIMIT 150;
                  """,
            r => new
            {
                ConsentId = r.GetInt64(0),
                OperationId = r.GetNullableString(1),
                ActorId = r.GetInt64(2),
                ActorName = r.GetString(3),
                AppId = r.GetNullableString(4),
                AppVersion = r.GetNullableString(5),
                BatchId = r.GetNullableString(6),
                Kind = r.GetString(7),
                Title = r.GetString(8),
                Target = r.GetString(10),
                Digest = r.GetString(11),
                Cost = r.GetInt64(12),
                Settled = r.GetNullableInt64(13),
                Status = r.GetString(14),
                Created = r.GetInt64(15),
                Expires = r.GetInt64(16),
                Dispatched = r.GetNullableInt64(17),
                Decided = r.GetNullableInt64(18),
                DecidedBy = r.GetNullableString(19),
                DecidedReason = r.GetNullableString(20)
            },
            isAdmin ? null : p => p.AddWithValue("$actor", accountId),
            Ct).ConfigureAwait(false);

        var operations = new List<GovernedOperationViewDto>(rows.Count);
        foreach (var row in rows)
        {
            var journal = row.OperationId is null
                ? []
                : await db.QueryListAsync("""
                    SELECT state, at_ms, recorded FROM operation_journal
                    WHERE ticket = $ticket ORDER BY seq ASC LIMIT 32;
                    """,
                    j => new GovernedOperationEventDto(j.GetString(0), j.GetInt64(1), j.GetBoolean(2)),
                    p => p.AddWithValue("$ticket", row.ConsentId),
                    Ct).ConfigureAwait(false);
            var (reversible, boundary) = DescribeRecoveryBoundary(row.Kind, KernelLocalizer.Locale(context) == "en-US");
            operations.Add(new GovernedOperationViewDto(
                row.ConsentId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                row.OperationId,
                row.ActorId,
                row.ActorName,
                row.AppId,
                row.AppVersion,
                row.BatchId,
                row.Kind,
                row.Title,
                row.Target,
                row.Digest,
                row.Cost,
                row.Settled,
                row.Status,
                reversible,
                boundary,
                row.Created,
                row.Expires,
                row.Dispatched,
                row.Decided,
                row.DecidedBy,
                row.DecidedReason,
                journal));
        }

        var unconfirmedAi = new List<UnconfirmedAiInvocationDto>();
        var aiDb = context.RequestServices.GetKeyedService<SqliteDatabase>("Ai");
        if (aiDb is not null)
        {
            unconfirmedAi = await aiDb.QueryListAsync(
                isAdmin
                    ? """
                      SELECT id, account_id, caller_source, model_logical_name, meter, cost_decimal, created_at_ms, task_scope, dispatched
                      FROM ai_invocations
                      WHERE status = 'unconfirmed'
                      ORDER BY created_at_ms DESC
                      LIMIT 100;
                      """
                    : """
                      SELECT id, account_id, caller_source, model_logical_name, meter, cost_decimal, created_at_ms, task_scope, dispatched
                      FROM ai_invocations
                      WHERE status = 'unconfirmed' AND account_id = $actor
                      ORDER BY created_at_ms DESC
                      LIMIT 100;
                      """,
                r => new UnconfirmedAiInvocationDto(
                    r.GetInt64(0).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    r.GetInt64(1),
                    r.GetString(2),
                    r.GetString(3),
                    r.GetString(4),
                    r.GetString(5),
                    r.GetInt64(6),
                    r.GetNullableString(7),
                    r.GetBoolean(8)),
                isAdmin ? null : p => p.AddWithValue("$actor", accountId),
                Ct).ConfigureAwait(false);
        }

        var timeLocks = await Governance.ListTimeLocksAsync(50, Ct, isAdmin ? null : accountId).ConfigureAwait(false);
        var delegations = await db.QueryListAsync("""
            SELECT id, account_id, app_id, scope_csv, generation, expires_at_ms, paused, revoked_at_ms, updated_at_ms
            FROM background_app_delegations
            WHERE account_id = $actor AND revoked_at_ms IS NULL
            ORDER BY updated_at_ms DESC;
            """,
            MapBackgroundDelegationRow,
            p => p.AddWithValue("$actor", accountId),
            Ct).ConfigureAwait(false);

        var pendingCount = operations.Count(o => o.Status == "pending" && o.ExpiresAtMs > now);
        var unresolvedCount = operations.Count(o => o.Status is "unknown" or "compensation_failed" or "manual");
        return Results.Json(
            new GovernanceOverviewResponse(
                pendingCount,
                unresolvedCount,
                unconfirmedAi.Count,
                operations,
                unconfirmedAi,
                timeLocks,
                delegations),
            KernelJsonContext.Default.GovernanceOverviewResponse);
    }

    /// <summary>
    /// 按操作类别返回是否可自动回退及恢复边界说明
    /// </summary>
    /// <param name="kind">受控操作类别</param>
    /// <param name="english">是否返回英文说明</param>
    /// <returns>是否可回退与边界描述元组</returns>
    private static (bool Reversible, string Boundary) DescribeRecoveryBoundary(string kind, bool english) => kind switch
    {
        "package.install" or "package.upgrade" => (true,
            english ? "Reversible via app version and private SQLite snapshot if untouched." : "若程序与私库未被后续修改, 可回退原版本与配套私库快照"),
        "service.configure" => (true,
            english ? "Reversible for boot enable/disable toggle when unit digest matches." : "单元摘要未变化时可恢复原自启状态, 不启停当前进程"),
        "export.create" => (true,
            english ? "Reversible by quarantining unchanged exported file." : "文件摘要未篡改时可撤回至隔离区"),
        "files.move" or "files.delete" => (true,
            english ? "Handled by Local Files on same filesystem or trash recovery." : "由文件管理按同卷逆序恢复或从回收站找回"),
        "media.writeback" => (true,
            english ? "Requires matching JPEG original and backup verification inside Photos." : "需在相册核对原件与备份摘要后单段恢复"),
        "media.share" => (false,
            english ? "Revocation blocks future access; already downloaded copies cannot be recalled." : "可撤销后续访问, 已下载副本不可收回"),
        "proxy.write" => (false,
            english ? "External side effect; unknown outcome requires SHA-256 proof reconciliation, never blind retry." : "外部写入不可自动撤回, 未知结果须凭凭证摘要对账, 禁止盲重试"),
        "ai.paid" => (false,
            english ? "Dispatched provider charges are reconciled once and cannot be refunded automatically." : "已派发费用仅单次对账, 不承诺撤销实际费用"),
        "model.install" or "index.switch" => (true,
            english ? "Remove staged model or roll back to previously verified index generation." : "可移除新制品或回退至已验证的旧代索引"),
        _ => (false,
            english ? "Manual inspection required before any recovery." : "需人工核验目标状态后再决定后续处理")
    };

    /// <summary>
    /// 允许本人或提权管理员对未知, 补偿失败或待人工处理操作登记人工接管与核销结论, 绝不重放副作用
    /// </summary>
    /// <param name="request">人工接管请求</param>
    /// <returns>更新后的结果或冲突响应</returns>
    private async Task<IResult> ManualTakeoverAsync(ManualTakeoverRequest request)
    {
        var nextState = (request.ResolutionState ?? string.Empty).Trim().ToLowerInvariant();
        if (nextState is not ("manual" or "executed" or "failed") ||
            string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Length > 400)
        {
            return Error();
        }

        var actor = SnowflakeId.Parse(User.Profile.Id);
        var ticketId = SnowflakeId.Parse(TargetId);
        var row = await db.QuerySingleOrDefaultAsync("""
            SELECT t.status, t.requested_by_account_id, o.app, o.operation_id
            FROM governance_consent_tickets t
            JOIN governed_operations o ON o.ticket = t.id
            WHERE t.id = $id;
            """,
            r => (Status: r.GetString(0), OwnerId: r.GetInt64(1), App: r.GetString(2), OpId: r.GetString(3)),
            p => p.AddWithValue("$id", ticketId),
            Ct).ConfigureAwait(false);
        if (row.Status is null)
        {
            return Error(404, "not_found");
        }

        if (!User.Profile.IsAdmin && row.OwnerId != actor)
        {
            return Error(403, "auth_admin_required");
        }

        if (nextState is "executed" or "failed" && !User.Profile.IsAdmin)
        {
            return Error(403, "auth_admin_required");
        }

        var current = row.Status;
        if (current is not ("unknown" or "compensation_failed" or "manual") || current == nextState)
        {
            return GovernanceError(409, "consent_already_decided");
        }

        var advanced = await Governance.AdvanceOperationAsync(ticketId, current, nextState, null, Ct).ConfigureAwait(false);
        if (!advanced)
        {
            return GovernanceError(409, "consent_already_decided");
        }

        await db.ExecuteWriteAsync(
            "UPDATE governance_consent_tickets SET decision_by_username = $by, decision_reason = $reason, decided_at_ms = $now WHERE id = $id;",
            p =>
            {
                p.AddWithValue("$by", User.Profile.Username);
                p.AddWithValue("$reason", request.Reason.Trim());
                p.AddWithValue("$now", Now);
                p.AddWithValue("$id", ticketId);
            }, Ct).ConfigureAwait(false);

        await Audit.RecordAsync(
            "governance",
            "governance.manual_takeover",
            User.Profile.Username,
            actor,
            row.OpId,
            "success",
            $"{current}->{nextState}:{request.Reason.Trim()}",
            ClientIp,
            ct: Ct).ConfigureAwait(false);

        await EmitGovernanceUpdatedAsync(row.OwnerId, "manual_takeover", Ct).ConfigureAwait(false);
        return Results.NoContent();
    }

    /// <summary>
    /// 向事件总线广播脱敏治理状态变更事件以刷新桌面待批角标
    /// </summary>
    /// <param name="accountId">目标账号编号</param>
    /// <param name="action">事件动作标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>发布任务</returns>
    private async Task EmitGovernanceUpdatedAsync(long accountId, string action, CancellationToken ct)
    {
        var eventBus = ResolveEventBus();
        if (eventBus is not null)
        {
            await eventBus.PublishInternalAsync(
                "kernel",
                "os.governance.updated",
                $$"""{"action":"{{action}}"}""",
                accountId,
                ct).ConfigureAwait(false);
        }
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

        var ownerAccount = await db.QueryScalarInt64Async(
            "SELECT requested_by_account_id FROM governance_consent_tickets WHERE id = $id;",
            p => p.AddWithValue("$id", SnowflakeId.Parse(TargetId)),
            Ct).ConfigureAwait(false);
        await EmitGovernanceUpdatedAsync(ownerAccount, approve ? "approved" : "rejected", Ct).ConfigureAwait(false);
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
    /// 只读查询近期不可变异议意见审计记录
    /// </summary>
    /// <returns>异议意见列表响应</returns>
    private async Task<IResult> ListDissents()
    {
        var items = await Audit.QueryByEntryKindAsync(
            RollingAuditStore.EntryKindDissentingOpinion,
            Number("limit", 50, 200),
            Ct);
        return Results.Json(
            new DissentingOpinionListResponse(items),
            KernelJsonContext.Default.DissentingOpinionListResponse);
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
