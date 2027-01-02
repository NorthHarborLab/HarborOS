using MistyBerry.AppSdk;
using MistyBerry.Sqlite;
using System.Security.Cryptography;
using System.Text.Json;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 提供账号级持久后台只读委托令牌签发, 无窗口伴生状态与提议卡片流及聚合活跃度读取端点
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 限制单个账号同时保持待处理状态的伴生提议上限
    /// </summary>
    private const int MaxPendingProposalsPerAccount = 64;

    /// <summary>
    /// 允许出现在伴生胶囊状态中的固定枚举值
    /// </summary>
    private static readonly HashSet<string> ValidCompanionStatuses = new(StringComparer.Ordinal)
    {
        "idle", "listening", "thinking", "working", "attention", "quiet"
    };

    /// <summary>
    /// 允许出现在伴生提议卡片中的固定类别值
    /// </summary>
    private static readonly HashSet<string> ValidProposalKinds = new(StringComparer.Ordinal)
    {
        "proposal", "discovery", "warning", "choreography"
    };

    /// <summary>
    /// 挂载伴生通道, 后台只读委托租赁与单层受限 MCP 子委托端点
    /// </summary>
    /// <param name="routes">受实例令牌保护的 SDK 路由组</param>
    private void MapCompanionAndDelegation(RouteGroupBuilder routes)
    {
        routes.MapPost("/delegations/lease", Handle("delegation.background", LeaseBackgroundDelegationAsync));
        routes.MapPost("/tickets/subdelegate", Handle("mcp.tickets", SubdelegateMcpTicketAsync));
        routes.MapPut("/companion/state", Handle("companion.manage", SetCompanionStateAsync));
        routes.MapGet("/companion/state", Handle("companion.manage", GetCompanionStateAsync));
        routes.MapPost("/companion/proposals", Handle("companion.manage", SubmitCompanionProposalAsync));
        routes.MapGet("/companion/proposals", Handle("companion.manage", ListCompanionProposalsAsync));
        routes.MapGet("/companion/proposals/{proposalId}", Handle("companion.manage", GetCompanionProposalAsync));
        routes.MapGet("/desktop/presence", Handle("presence.read", GetDesktopPresenceAsync));
    }

    /// <summary>
    /// 校验指定应用在指定账号下是否持有有效且未暂停未撤销的后台只读委托
    /// </summary>
    /// <param name="appId">调用应用标识</param>
    /// <param name="accountId">目标授权账号标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>有效委托编号与代次, 无效时返回空值</returns>
    internal async Task<(string Id, int Generation)?> FindActiveBackgroundDelegationAsync(
        string appId,
        long accountId,
        CancellationToken ct)
    {
        if (accountId <= 0 || string.IsNullOrWhiteSpace(appId))
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return await coreDb.QuerySingleOrDefaultAsync("""
            SELECT d.id, d.generation
            FROM background_app_delegations d
            JOIN accounts a ON a.id = d.account_id
            JOIN installed_apps i ON i.app_id = d.app_id
            WHERE d.app_id = $app
              AND d.account_id = $account
              AND d.paused = 0
              AND d.revoked_at_ms IS NULL
              AND d.expires_at_ms > $now
              AND a.status = 'active'
              AND i.enabled = 1
              AND (a.is_admin = 1 OR EXISTS(
                  SELECT 1 FROM user_app_grants g WHERE g.account_id = a.id AND g.app_id = d.app_id))
            """,
            r => ((string Id, int Generation)?)(r.GetString(0), r.GetInt32(1)),
            p =>
            {
                p.AddWithValue("$app", appId);
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$now", now);
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 按用户显式授予的后台只读委托签发最长 300 秒且剥离 Sudo 的账号绑定任务令牌
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>签发的委托令牌或 403 拒绝响应</returns>
    private async Task<IResult> LeaseBackgroundDelegationAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var input = await Input(ctx, Sdk.MistyBerrySdkBackgroundDelegationLeaseRequest).ConfigureAwait(false);
        if (input.AccountId <= 0 || string.IsNullOrWhiteSpace(input.TaskId) || input.TaskId.Length > 100 ||
            input.TaskId.Any(ch => !char.IsAsciiLetterOrDigit(ch) && ch is not ('-' or '_' or '.' or ':')))
        {
            return Error(ctx, 400, "invalid_request");
        }

        var delegation = await FindActiveBackgroundDelegationAsync(identity.AppId, input.AccountId, ctx.RequestAborted)
            .ConfigureAwait(false);
        if (delegation is null)
        {
            return Error(ctx, 403, "delegation_denied");
        }

        var account = await coreDb.QuerySingleOrDefaultAsync(
            "SELECT username, is_admin, linux_uid FROM accounts WHERE id = $id AND status = 'active'",
            r => (Username: r.GetString(0), IsAdmin: r.GetBoolean(1), LinuxUid: r.IsNull(2) ? (uint?)null : (uint)r.GetInt64(2)),
            p => p.AddWithValue("$id", input.AccountId),
            ctx.RequestAborted).ConfigureAwait(false);
        if (account.Username is null)
        {
            return Error(ctx, 403, "delegation_denied");
        }

        var ttlSeconds = Math.Clamp(input.TtlSeconds, 5, 300);
        var token = "hbg_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
        var taskScope = $"task:{identity.AppId}:{input.TaskId.Trim()}";
        var caller = new MistyBerryCallerIdentity(
            input.AccountId,
            account.Username,
            account.LinuxUid,
            account.IsAdmin,
            SudoActive: false,
            token);
        supervisor.RegisterDelegatedCaller(identity.AppId, token, caller, TimeSpan.FromSeconds(ttlSeconds), taskScope);
        var expiresAtMs = DateTimeOffset.UtcNow.AddSeconds(ttlSeconds).ToUnixTimeMilliseconds();
        await auditStore.RecordAsync(
            "delegation",
            "background.lease",
            $"app:{identity.AppId}",
            input.AccountId,
            input.TaskId.Trim(),
            "success",
            $"gen={delegation.Value.Generation};ttl={ttlSeconds}",
            "unix",
            ct: ctx.RequestAborted).ConfigureAwait(false);
        return Results.Json(
            new MistyBerrySdkBackgroundDelegationLeaseResponse(token, input.AccountId, delegation.Value.Generation, expiresAtMs),
            Sdk.MistyBerrySdkBackgroundDelegationLeaseResponse);
    }

    /// <summary>
    /// 校验父票据, 目标应用访问权及能力交集后签发单层受限 MCP 子委托票据
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">持有父票据的发起应用身份</param>
    /// <returns>子票据签发响应或 403/400 错误</returns>
    private async Task<IResult> SubdelegateMcpTicketAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var input = await ReadMcpAsync(ctx, Sdk.MistyBerrySdkMcpSubdelegateRequest).ConfigureAwait(false);
        var caller = supervisor.ResolveCaller(identity.AppId, ctx.Request.Headers);
        if (caller is null || caller.AccountId <= 0)
        {
            return Error(ctx, 403, "access_denied");
        }

        var targetAppId = input.TargetAppId?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(targetAppId) || string.Equals(targetAppId, identity.AppId, StringComparison.Ordinal))
        {
            return Error(ctx, 400, "invalid_request");
        }

        var target = await coreDb.QuerySingleOrDefaultAsync("""
            SELECT i.active_version
            FROM installed_apps i
            JOIN accounts a ON a.id = $account AND a.status = 'active'
            WHERE i.app_id = $target
              AND i.enabled = 1
              AND EXISTS(SELECT 1 FROM app_capability_grants g WHERE g.app_id = $target AND g.capability = 'mcp.tickets')
              AND EXISTS(SELECT 1 FROM app_capability_grants g WHERE g.app_id = $target AND g.capability = 'mcp.invoke')
              AND (a.is_admin = 1 OR EXISTS(
                  SELECT 1 FROM user_app_grants u WHERE u.account_id = a.id AND u.app_id = i.app_id));
            """,
            r => r.GetString(0),
            p =>
            {
                p.AddWithValue("$target", targetAppId);
                p.AddWithValue("$account", caller.AccountId);
            },
            ctx.RequestAborted).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(target))
        {
            return Error(ctx, 403, "access_denied");
        }

        var (response, errorCode) = await mcpTickets.SubdelegateTicketAsync(
            identity.AppId,
            caller.AccountId,
            McpBinding(ctx, identity),
            target,
            input,
            ctx.RequestAborted).ConfigureAwait(false);
        if (response is null)
        {
            var status = errorCode is "invalid_request" ? 400 : 403;
            return Error(ctx, status, errorCode ?? "ticket_invalid");
        }

        await auditStore.RecordAsync(
            "mcp",
            "ticket.subdelegate",
            $"app:{identity.AppId}",
            caller.AccountId,
            response.TicketId,
            "success",
            $"target={targetAppId};tools={response.AllowedTools.Count};max={response.MaxCalls}",
            "unix",
            ct: ctx.RequestAborted).ConfigureAwait(false);
        return Results.Json(response, Sdk.MistyBerrySdkMcpTicketIssueResponse, statusCode: 201);
    }

    /// <summary>
    /// 校验伴生通道请求的调用者账号并在后台委托模式下实时复核持久授权
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>核验通过的账号编号, 无效时返回零</returns>
    private async Task<long> ResolveAuthorizedCompanionAccountAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var headers = ctx.Request.Headers;
        var caller = supervisor.ResolveCaller(identity.AppId, headers);
        if (caller is null || caller.AccountId <= 0)
        {
            return 0;
        }

        var capability = ctx.Request.Path.Value?.EndsWith("/presence", StringComparison.Ordinal) == true
            ? "presence.read"
            : "companion.manage";
        if (!await CanUseScopedSdkAsync(ctx, identity.AppId, caller.AccountId, capability).ConfigureAwait(false))
        {
            return 0;
        }

        if (headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken))
        {
            var delegation = await FindActiveBackgroundDelegationAsync(identity.AppId, caller.AccountId, ctx.RequestAborted)
                .ConfigureAwait(false);
            if (delegation is null)
            {
                return 0;
            }
        }

        return caller.AccountId;
    }

    /// <summary>
    /// 持久化更新当前账号的常驻任务栏伴生胶囊状态并广播刷新事件
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>已保存的状态快照</returns>
    private async Task<IResult> SetCompanionStateAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var accountId = await ResolveAuthorizedCompanionAccountAsync(ctx, identity).ConfigureAwait(false);
        if (accountId <= 0)
        {
            return Error(ctx, 403, "access_denied");
        }

        var input = await Input(ctx, Sdk.MistyBerrySdkCompanionStateRequest).ConfigureAwait(false);
        var status = (input.Status ?? string.Empty).Trim().ToLowerInvariant();
        if (!ValidCompanionStatuses.Contains(status) ||
            input.Summary is { Length: > 160 } ||
            input.BadgeText is { Length: > 24 })
        {
            return Error(ctx, 400, "invalid_request");
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        await opsDb.ExecuteWriteAsync("""
            INSERT INTO companion_states(account_id, app_id, status, summary, badge_text, updated_at_ms)
            VALUES($account, $app, $status, $summary, $badge, $now)
            ON CONFLICT(account_id) DO UPDATE SET
                app_id = $app,
                status = $status,
                summary = $summary,
                badge_text = $badge,
                updated_at_ms = $now;
            """, p =>
        {
            p.AddWithValue("$account", accountId);
            p.AddWithValue("$app", identity.AppId);
            p.AddWithValue("$status", status);
            p.AddWithValue("$summary", (object?)input.Summary?.Trim() ?? DBNull.Value);
            p.AddWithValue("$badge", (object?)input.BadgeText?.Trim() ?? DBNull.Value);
            p.AddWithValue("$now", now);
        }, ctx.RequestAborted).ConfigureAwait(false);

        await bus.PublishInternalAsync(
            "kernel",
            "os.companion.updated",
            $$"""{"appId":"{{identity.AppId}}","status":"{{status}}"}""",
            accountId,
            ctx.RequestAborted).ConfigureAwait(false);

        return Results.Json(
            new MistyBerrySdkCompanionStateResponse(identity.AppId, status, input.Summary?.Trim(), input.BadgeText?.Trim(), now),
            Sdk.MistyBerrySdkCompanionStateResponse);
    }

    /// <summary>
    /// 读取当前账号最新的常驻伴生胶囊状态
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>伴生胶囊状态或 404</returns>
    private async Task<IResult> GetCompanionStateAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var accountId = await ResolveAuthorizedCompanionAccountAsync(ctx, identity).ConfigureAwait(false);
        if (accountId <= 0)
        {
            return Error(ctx, 403, "access_denied");
        }

        var state = await opsDb.QuerySingleOrDefaultAsync("""
            SELECT app_id, status, summary, badge_text, updated_at_ms
            FROM companion_states
            WHERE account_id = $account;
            """,
            r => new MistyBerrySdkCompanionStateResponse(
                r.GetString(0),
                r.GetString(1),
                r.GetNullableString(2),
                r.GetNullableString(3),
                r.GetInt64(4)),
            p => p.AddWithValue("$account", accountId),
            ctx.RequestAborted).ConfigureAwait(false);

        return state is null
            ? Error(ctx, 404, "not_found")
            : Results.Json(state, Sdk.MistyBerrySdkCompanionStateResponse);
    }

    /// <summary>
    /// 幂等投递桌面浮层伴生提议卡片, 若同去重键已被拒绝或接地去皮则不再重复打扰
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>新建或既有的提议记录</returns>
    private async Task<IResult> SubmitCompanionProposalAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var accountId = await ResolveAuthorizedCompanionAccountAsync(ctx, identity).ConfigureAwait(false);
        if (accountId <= 0)
        {
            return Error(ctx, 403, "access_denied");
        }

        var input = await Input(ctx, Sdk.MistyBerrySdkCompanionProposalRequest).ConfigureAwait(false);
        var dedupeKey = input.DedupeKey?.Trim() ?? string.Empty;
        var kind = (input.Kind ?? string.Empty).Trim().ToLowerInvariant();
        if (dedupeKey.Length is 0 or > 128 ||
            !ValidProposalKinds.Contains(kind) ||
            string.IsNullOrWhiteSpace(input.Title) || input.Title.Length > 120 ||
            string.IsNullOrWhiteSpace(input.Summary) || input.Summary.Length > 600 ||
            input.ChoreographyJson is { Length: > 16384 } ||
            input.ActionPayloadJson is { Length: > 16384 })
        {
            return Error(ctx, 400, "invalid_request");
        }

        if (!string.IsNullOrWhiteSpace(input.ChoreographyJson))
        {
            try
            {
                using var _ = JsonDocument.Parse(input.ChoreographyJson);
            }
            catch (JsonException)
            {
                return Error(ctx, 400, "invalid_request");
            }
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var ttl = Math.Clamp(input.TtlSeconds, 30, 86400 * 7);
        var existing = await opsDb.QuerySingleOrDefaultAsync("""
            SELECT proposal_id, app_id, dedupe_key, kind, title, summary, choreography_json, action_payload_json,
                   status, decision_note, created_at_ms, expires_at_ms, decided_at_ms
            FROM companion_proposals
            WHERE account_id = $account AND app_id = $app AND dedupe_key = $dedupe;
            """,
            MapSdkProposalRow,
            p =>
            {
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$app", identity.AppId);
                p.AddWithValue("$dedupe", dedupeKey);
            },
            ctx.RequestAborted).ConfigureAwait(false);

        // 相同去重键已存在时直接回传既有状态 (被 rejected 或 grounded 后禁止重复打扰)
        if (existing is not null)
        {
            return Results.Json(existing, Sdk.MistyBerrySdkCompanionProposalDto);
        }

        var pendingCount = await opsDb.QueryScalarInt64Async("""
            SELECT count(*) FROM companion_proposals
            WHERE account_id = $account AND status = 'pending' AND expires_at_ms > $now;
            """,
            p =>
            {
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$now", now);
            },
            ctx.RequestAborted).ConfigureAwait(false);
        if (pendingCount >= MaxPendingProposalsPerAccount)
        {
            return Error(ctx, 429, "companion_proposal_limit_reached");
        }

        var proposalId = "cmp_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12));
        var expiresAtMs = now + ttl * 1000L;
        await opsDb.ExecuteWriteAsync("""
            INSERT OR IGNORE INTO companion_proposals(
                proposal_id, account_id, app_id, dedupe_key, kind, title, summary,
                choreography_json, action_payload_json, status, created_at_ms, expires_at_ms)
            VALUES($id, $account, $app, $dedupe, $kind, $title, $summary,
                   $choreo, $payload, 'pending', $now, $expires);
            """, p =>
        {
            p.AddWithValue("$id", proposalId);
            p.AddWithValue("$account", accountId);
            p.AddWithValue("$app", identity.AppId);
            p.AddWithValue("$dedupe", dedupeKey);
            p.AddWithValue("$kind", kind);
            p.AddWithValue("$title", input.Title.Trim());
            p.AddWithValue("$summary", input.Summary.Trim());
            p.AddWithValue("$choreo", (object?)input.ChoreographyJson ?? DBNull.Value);
            p.AddWithValue("$payload", (object?)input.ActionPayloadJson ?? DBNull.Value);
            p.AddWithValue("$now", now);
            p.AddWithValue("$expires", expiresAtMs);
        }, ctx.RequestAborted).ConfigureAwait(false);

        var created = await opsDb.QuerySingleOrDefaultAsync("""
            SELECT proposal_id, app_id, dedupe_key, kind, title, summary, choreography_json, action_payload_json,
                   status, decision_note, created_at_ms, expires_at_ms, decided_at_ms
            FROM companion_proposals
            WHERE account_id = $account AND app_id = $app AND dedupe_key = $dedupe;
            """,
            MapSdkProposalRow,
            p =>
            {
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$app", identity.AppId);
                p.AddWithValue("$dedupe", dedupeKey);
            },
            ctx.RequestAborted).ConfigureAwait(false);

        if (created is not null && created.ProposalId == proposalId)
        {
            await bus.PublishInternalAsync(
                "kernel",
                "os.companion.updated",
                $$"""{"appId":"{{identity.AppId}}","proposalId":"{{proposalId}}","kind":"{{kind}}"}""",
                accountId,
                ctx.RequestAborted).ConfigureAwait(false);
        }

        return Results.Json(created!, Sdk.MistyBerrySdkCompanionProposalDto, statusCode: created?.ProposalId == proposalId ? 201 : 200);
    }

    /// <summary>
    /// 列出当前应用在当前账号下的伴生提议与用户决策回执
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>提议列表响应</returns>
    private async Task<IResult> ListCompanionProposalsAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var accountId = await ResolveAuthorizedCompanionAccountAsync(ctx, identity).ConfigureAwait(false);
        if (accountId <= 0)
        {
            return Error(ctx, 403, "access_denied");
        }

        var items = await opsDb.QueryListAsync("""
            SELECT proposal_id, app_id, dedupe_key, kind, title, summary, choreography_json, action_payload_json,
                   status, decision_note, created_at_ms, expires_at_ms, decided_at_ms
            FROM companion_proposals
            WHERE account_id = $account AND app_id = $app
            ORDER BY created_at_ms DESC
            LIMIT 100;
            """,
            MapSdkProposalRow,
            p =>
            {
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$app", identity.AppId);
            },
            ctx.RequestAborted).ConfigureAwait(false);

        return Results.Json(new MistyBerrySdkCompanionProposalListResponse(items), Sdk.MistyBerrySdkCompanionProposalListResponse);
    }

    /// <summary>
    /// 查询单条伴生提议及用户的最新决策回执
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>提议记录或 404</returns>
    private async Task<IResult> GetCompanionProposalAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var accountId = await ResolveAuthorizedCompanionAccountAsync(ctx, identity).ConfigureAwait(false);
        if (accountId <= 0)
        {
            return Error(ctx, 403, "access_denied");
        }

        var proposalId = ctx.Request.RouteValues["proposalId"]?.ToString() ?? string.Empty;
        var item = await opsDb.QuerySingleOrDefaultAsync("""
            SELECT proposal_id, app_id, dedupe_key, kind, title, summary, choreography_json, action_payload_json,
                   status, decision_note, created_at_ms, expires_at_ms, decided_at_ms
            FROM companion_proposals
            WHERE proposal_id = $id AND account_id = $account AND app_id = $app;
            """,
            MapSdkProposalRow,
            p =>
            {
                p.AddWithValue("$id", proposalId);
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$app", identity.AppId);
            },
            ctx.RequestAborted).ConfigureAwait(false);

        return item is null
            ? Error(ctx, 404, "not_found")
            : Results.Json(item, Sdk.MistyBerrySdkCompanionProposalDto);
    }

    /// <summary>
    /// 读取当前账号脱敏后的桌面聚合活跃度快照
    /// </summary>
    /// <param name="ctx">HTTP 上下文</param>
    /// <param name="identity">调用应用身份</param>
    /// <returns>脱敏活跃度快照</returns>
    private async Task<IResult> GetDesktopPresenceAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var accountId = await ResolveAuthorizedCompanionAccountAsync(ctx, identity).ConfigureAwait(false);
        if (accountId <= 0)
        {
            return Error(ctx, 403, "access_denied");
        }

        var snapshot = await opsDb.QuerySingleOrDefaultAsync("""
            SELECT state, idle_seconds, window_focused, updated_at_ms
            FROM account_presence_states
            WHERE account_id = $account;
            """,
            r => new MistyBerrySdkPresenceSnapshot(
                r.GetString(0),
                r.GetInt32(1),
                r.GetBoolean(2),
                r.GetInt64(3)),
            p => p.AddWithValue("$account", accountId),
            ctx.RequestAborted).ConfigureAwait(false);

        return Results.Json(
            snapshot ?? new MistyBerrySdkPresenceSnapshot("idle", 0, false, 0),
            Sdk.MistyBerrySdkPresenceSnapshot);
    }

    /// <summary>
    /// 将数据库行映射为 SDK 伴生提议契约
    /// </summary>
    /// <param name="row">数据库查询行</param>
    /// <returns>提议 DTO</returns>
    private static MistyBerrySdkCompanionProposalDto MapSdkProposalRow(SqliteRow row) => new(
        row.GetString(0),
        row.GetString(1),
        row.GetString(2),
        row.GetString(3),
        row.GetString(4),
        row.GetString(5),
        row.GetNullableString(6),
        row.GetNullableString(7),
        row.GetString(8),
        row.GetNullableString(9),
        row.GetInt64(10),
        row.GetInt64(11),
        row.GetNullableInt64(12));
}
