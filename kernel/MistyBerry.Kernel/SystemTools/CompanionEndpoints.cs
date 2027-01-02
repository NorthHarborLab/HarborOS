using System.Text.Json;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Configuration;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 暴露桌面伴生胶囊恢复, 提议卡片决策, 活跃度心跳与账号级后台只读委托管理接口
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 挂载桌面伴生桥接与后台只读委托管理端点
    /// </summary>
    /// <param name="app">应用实例</param>
    /// <param name="db">核心数据库</param>
    /// <param name="keys">主密钥提供器</param>
    /// <param name="options">内核配置</param>
    /// <param name="hostBridge">宿主机特权桥接</param>
    internal static void MapCompanionAndDelegations(
        WebApplication app,
        SqliteDatabase db,
        MasterKeyProvider keys,
        KernelOptions options,
        IMistyBerryHostBridge hostBridge)
    {
        app.MapGet("/api/desktop/companion/snapshot", Invoke(api =>
            api.WithAccess(null, api.GetDesktopCompanionSnapshotAsync)));
        app.MapPost("/api/desktop/companion/proposals/{id}/decide", Invoke(api =>
            api.WithAccess(null, async () =>
                await api.DecideCompanionProposalAsync(await api.Read(KernelJsonContext.Default.DecideCompanionProposalRequest)))));
        app.MapPost("/api/desktop/presence", Invoke(api =>
            api.WithAccess(null, async () =>
                await api.UpdateDesktopPresenceAsync(await api.Read(KernelJsonContext.Default.UpdateDesktopPresenceRequest)))));

        app.MapGet("/api/governance/delegations", Invoke(api =>
            api.WithAccess(null, api.ListBackgroundDelegationsAsync)));
        app.MapPut("/api/governance/delegations/{appId}", Invoke(api =>
            api.WithAccess(null, async () =>
                await api.UpsertBackgroundDelegationAsync(await api.Read(KernelJsonContext.Default.UpsertBackgroundDelegationRequest)))));
        app.MapDelete("/api/governance/delegations/{appId}", Invoke(api =>
            api.WithAccess(null, api.RevokeBackgroundDelegationAsync)));

        RequestDelegate Invoke(Func<CoreApi, Task<IResult>> handler) => async http =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var api = new CoreApi(http, db, keys, options, hostBridge);
            IResult result;
            try
            {
                result = await handler(api).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                result = api.Error();
            }
            catch (ArgumentException)
            {
                result = api.Error();
            }

            await result.ExecuteAsync(http).ConfigureAwait(false);
        };
    }

    /// <summary>
    /// 返回当前账号的常驻伴生胶囊状态, 待决定提议列表以及审批/未决角标计数
    /// </summary>
    /// <returns>桌面伴生快照响应</returns>
    private async Task<IResult> GetDesktopCompanionSnapshotAsync()
    {
        var accountId = SnowflakeId.Parse(User.Profile.Id);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var opsDb = context.RequestServices.GetKeyedService<SqliteDatabase>("Ops");
        DesktopCompanionStateDto? state = null;
        DesktopCompanionProposalDto[] proposals = [];
        if (opsDb is not null)
        {
            await opsDb.ExecuteWriteAsync("""
                UPDATE companion_proposals SET status = 'expired'
                WHERE account_id = $account AND status = 'pending' AND expires_at_ms <= $now;
                """, p =>
            {
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$now", now);
            }, Ct).ConfigureAwait(false);

            state = await opsDb.QuerySingleOrDefaultAsync("""
                SELECT app_id, status, summary, badge_text, updated_at_ms
                FROM companion_states WHERE account_id = $account;
                """,
                r => new DesktopCompanionStateDto(
                    r.GetString(0),
                    r.GetString(1),
                    r.GetNullableString(2),
                    r.GetNullableString(3),
                    r.GetInt64(4)),
                p => p.AddWithValue("$account", accountId),
                Ct).ConfigureAwait(false);

            proposals = (await opsDb.QueryListAsync("""
                SELECT proposal_id, app_id, dedupe_key, kind, title, summary, choreography_json, action_payload_json,
                       status, decision_note, created_at_ms, expires_at_ms, decided_at_ms
                FROM companion_proposals
                WHERE account_id = $account AND status = 'pending' AND expires_at_ms > $now
                ORDER BY created_at_ms DESC
                LIMIT 32;
                """,
                r => new DesktopCompanionProposalDto(
                    r.GetString(0),
                    r.GetString(1),
                    r.GetString(2),
                    r.GetString(3),
                    r.GetString(4),
                    r.GetString(5),
                    r.GetNullableString(6),
                    r.GetNullableString(7),
                    r.GetString(8),
                    r.GetNullableString(9),
                    r.GetInt64(10),
                    r.GetInt64(11),
                    r.GetNullableInt64(12)),
                p =>
                {
                    p.AddWithValue("$account", accountId);
                    p.AddWithValue("$now", now);
                },
                Ct).ConfigureAwait(false)).ToArray();
        }

        var (pendingApprovals, unresolvedOps) = await CountGovernanceBadgesAsync(accountId, User.Profile.IsAdmin, now, Ct)
            .ConfigureAwait(false);
        return Results.Json(
            new DesktopCompanionSnapshotResponse(state, proposals, pendingApprovals, unresolvedOps),
            KernelJsonContext.Default.DesktopCompanionSnapshotResponse);
    }

    /// <summary>
    /// 统计当前可见的待审批与未决/补偿失败操作数量
    /// </summary>
    /// <param name="accountId">当前账号编号</param>
    /// <param name="isAdmin">是否为管理员</param>
    /// <param name="now">当前毫秒时间戳</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>待批数与未决数元组</returns>
    private async Task<(int Pending, int Unresolved)> CountGovernanceBadgesAsync(
        long accountId,
        bool isAdmin,
        long now,
        CancellationToken ct)
    {
        var pending = isAdmin
            ? (int)await db.QueryScalarInt64Async(
                "SELECT count(*) FROM governance_consent_tickets WHERE status = 'pending' AND expires_at_ms > $now;",
                p => p.AddWithValue("$now", now),
                ct).ConfigureAwait(false)
            : (int)await db.QueryScalarInt64Async(
                "SELECT count(*) FROM governance_consent_tickets WHERE requested_by_account_id = $account AND status = 'pending' AND expires_at_ms > $now;",
                p =>
                {
                    p.AddWithValue("$account", accountId);
                    p.AddWithValue("$now", now);
                },
                ct).ConfigureAwait(false);

        var unresolved = isAdmin
            ? (int)await db.QueryScalarInt64Async(
                "SELECT count(*) FROM governance_consent_tickets WHERE status IN ('unknown', 'compensation_failed', 'manual');",
                cancellationToken: ct).ConfigureAwait(false)
            : (int)await db.QueryScalarInt64Async(
                "SELECT count(*) FROM governance_consent_tickets WHERE requested_by_account_id = $account AND status IN ('unknown', 'compensation_failed', 'manual');",
                p => p.AddWithValue("$account", accountId),
                ct).ConfigureAwait(false);

        return (pending, unresolved);
    }

    /// <summary>
    /// 记录用户对伴生提议卡片的接受, 拒绝或接地去皮决定并发射回执事件
    /// </summary>
    /// <param name="request">提议决策请求</param>
    /// <returns>更新后的提议记录</returns>
    private async Task<IResult> DecideCompanionProposalAsync(DecideCompanionProposalRequest request)
    {
        var decision = (request.Decision ?? string.Empty).Trim().ToLowerInvariant();
        var nextStatus = decision switch
        {
            "accept" => "accepted",
            "reject" => "rejected",
            "ground" => "grounded",
            _ => null
        };
        if (nextStatus is null || request.Note is { Length: > 240 })
        {
            return Error();
        }

        var opsDb = context.RequestServices.GetKeyedService<SqliteDatabase>("Ops");
        if (opsDb is null)
        {
            return Error(503, "ops_unavailable");
        }

        var accountId = SnowflakeId.Parse(User.Profile.Id);
        // 伴生提议使用 cmp_ 前缀的字符串编号, 不能按用户雪花编号解析
        var proposalId = context.Request.RouteValues["id"] as string;
        if (string.IsNullOrWhiteSpace(proposalId) || proposalId.Length > 128)
        {
            return Error(404, "not_found");
        }
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var updated = await opsDb.ExecuteWriteAsync("""
            UPDATE companion_proposals
            SET status = $status, decision_note = $note, decided_at_ms = $now
            WHERE proposal_id = $id AND account_id = $account AND status = 'pending' AND expires_at_ms > $now;
            """, p =>
        {
            p.AddWithValue("$status", nextStatus);
            p.AddWithValue("$note", (object?)request.Note?.Trim() ?? DBNull.Value);
            p.AddWithValue("$now", now);
            p.AddWithValue("$id", proposalId);
            p.AddWithValue("$account", accountId);
        }, Ct).ConfigureAwait(false);

        var row = await opsDb.QuerySingleOrDefaultAsync("""
            SELECT proposal_id, app_id, dedupe_key, kind, title, summary, choreography_json, action_payload_json,
                   status, decision_note, created_at_ms, expires_at_ms, decided_at_ms
            FROM companion_proposals
            WHERE proposal_id = $id AND account_id = $account;
            """,
            r => new DesktopCompanionProposalDto(
                r.GetString(0),
                r.GetString(1),
                r.GetString(2),
                r.GetString(3),
                r.GetString(4),
                r.GetString(5),
                r.GetNullableString(6),
                r.GetNullableString(7),
                r.GetString(8),
                r.GetNullableString(9),
                r.GetInt64(10),
                r.GetInt64(11),
                r.GetNullableInt64(12)),
            p =>
            {
                p.AddWithValue("$id", proposalId);
                p.AddWithValue("$account", accountId);
            },
            Ct).ConfigureAwait(false);

        if (row is null)
        {
            return Error(404, "not_found");
        }

        if (updated == 1)
        {
            var eventBus = ResolveEventBus();
            if (eventBus is not null)
            {
                await eventBus.PublishInternalAsync(
                    "kernel",
                    "os.companion.decided",
                    $$"""{"proposalId":"{{row.ProposalId}}","appId":"{{row.AppId}}","decision":"{{nextStatus}}"}""",
                    accountId,
                    Ct).ConfigureAwait(false);
            }
        }

        return Results.Json(row, KernelJsonContext.Default.DesktopCompanionProposalDto);
    }

    /// <summary>
    /// 持久化浏览器上报的脱敏在场活跃度聚合心跳
    /// </summary>
    /// <param name="request">活跃度心跳请求</param>
    /// <returns>204 无内容响应</returns>
    private async Task<IResult> UpdateDesktopPresenceAsync(UpdateDesktopPresenceRequest request)
    {
        var state = (request.State ?? string.Empty).Trim().ToLowerInvariant();
        if (state is not ("active" or "idle" or "locked") || request.IdleSeconds < 0)
        {
            return Error();
        }

        var opsDb = context.RequestServices.GetKeyedService<SqliteDatabase>("Ops");
        if (opsDb is null)
        {
            return Results.NoContent();
        }

        var accountId = SnowflakeId.Parse(User.Profile.Id);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        await opsDb.ExecuteWriteAsync("""
            INSERT INTO account_presence_states(account_id, state, idle_seconds, window_focused, updated_at_ms)
            VALUES($account, $state, $idle, $focused, $now)
            ON CONFLICT(account_id) DO UPDATE SET
                state = $state,
                idle_seconds = $idle,
                window_focused = $focused,
                updated_at_ms = $now;
            """, p =>
        {
            p.AddWithValue("$account", accountId);
            p.AddWithValue("$state", state);
            p.AddWithValue("$idle", Math.Min(request.IdleSeconds, 86400 * 30));
            p.AddWithValue("$focused", request.WindowFocused ? 1 : 0);
            p.AddWithValue("$now", now);
        }, Ct).ConfigureAwait(false);
        return Results.NoContent();
    }

    /// <summary>
    /// 列出当前账号的后台只读观察委托列表
    /// </summary>
    /// <returns>委托列表响应</returns>
    private async Task<IResult> ListBackgroundDelegationsAsync()
    {
        var accountId = SnowflakeId.Parse(User.Profile.Id);
        var items = await db.QueryListAsync("""
            SELECT id, account_id, app_id, scope_csv, generation, expires_at_ms, paused, revoked_at_ms, updated_at_ms
            FROM background_app_delegations
            WHERE account_id = $account AND revoked_at_ms IS NULL
            ORDER BY updated_at_ms DESC;
            """,
            MapBackgroundDelegationRow,
            p => p.AddWithValue("$account", accountId),
            Ct).ConfigureAwait(false);

        return Results.Json(
            new BackgroundDelegationListResponse(items),
            KernelJsonContext.Default.BackgroundDelegationListResponse);
    }

    /// <summary>
    /// 授予, 续期或暂停指定应用的后台只读委托并在暂停时吊销关联票据
    /// </summary>
    /// <param name="request">委托更新请求</param>
    /// <returns>更新后的委托快照</returns>
    private async Task<IResult> UpsertBackgroundDelegationAsync(UpsertBackgroundDelegationRequest request)
    {
        var appId = RouteAppId;
        if (string.IsNullOrWhiteSpace(appId) || appId.Length > 100 || request.TtlDays is < 1 or > 90 ||
            request.Scopes is null || request.Scopes.Count == 0 || request.Scopes.Count > 16)
        {
            return Error();
        }

        var sanitizedScopes = request.Scopes
            .Select(s => s?.Trim() ?? string.Empty)
            .Where(s => s.Length is > 0 and <= 64 && s.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-' or '_'))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (sanitizedScopes.Length == 0)
        {
            return Error();
        }

        var accountId = SnowflakeId.Parse(User.Profile.Id);
        var installed = await db.QuerySingleOrDefaultAsync("""
            SELECT 1 FROM installed_apps i
            WHERE i.app_id = $app AND i.enabled = 1
              AND ($isAdmin = 1 OR EXISTS(
                  SELECT 1 FROM user_app_grants g WHERE g.account_id = $account AND g.app_id = $app));
            """,
            r => r.GetBoolean(0),
            p =>
            {
                p.AddWithValue("$app", appId);
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$isAdmin", User.Profile.IsAdmin ? 1 : 0);
            },
            Ct).ConfigureAwait(false);
        if (!installed)
        {
            return Error(404, "not_found");
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var expiresAtMs = now + request.TtlDays * 86_400_000L;
        var scopeCsv = string.Join(',', sanitizedScopes);
        var newId = "bgd_" + Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(12));

        await db.ExecuteWriteAsync("""
            INSERT INTO background_app_delegations(
                id, account_id, app_id, scope_csv, generation, expires_at_ms, paused, revoked_at_ms, created_at_ms, updated_at_ms)
            VALUES($id, $account, $app, $scopes, 1, $expires, $paused, NULL, $now, $now)
            ON CONFLICT(account_id, app_id) DO UPDATE SET
                scope_csv = $scopes,
                generation = generation + 1,
                expires_at_ms = $expires,
                paused = $paused,
                revoked_at_ms = NULL,
                updated_at_ms = $now;
            """, p =>
        {
            p.AddWithValue("$id", newId);
            p.AddWithValue("$account", accountId);
            p.AddWithValue("$app", appId);
            p.AddWithValue("$scopes", scopeCsv);
            p.AddWithValue("$expires", expiresAtMs);
            p.AddWithValue("$paused", request.Paused ? 1 : 0);
            p.AddWithValue("$now", now);
        }, Ct).ConfigureAwait(false);

        if (request.Paused)
        {
            await RevokeAppAccountBackgroundStateAsync(appId, accountId, Ct).ConfigureAwait(false);
        }

        await EmitDelegationChangedAsync(appId, accountId, request.Paused ? "paused" : "active", Ct).ConfigureAwait(false);
        var dto = await db.QuerySingleOrDefaultAsync("""
            SELECT id, account_id, app_id, scope_csv, generation, expires_at_ms, paused, revoked_at_ms, updated_at_ms
            FROM background_app_delegations
            WHERE account_id = $account AND app_id = $app;
            """,
            MapBackgroundDelegationRow,
            p =>
            {
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$app", appId);
            },
            Ct).ConfigureAwait(false);

        return Results.Json(dto!, KernelJsonContext.Default.BackgroundDelegationDto);
    }

    /// <summary>
    /// 立即撤销指定应用的后台只读委托并吊销关联的受托令牌与 MCP 票据
    /// </summary>
    /// <returns>204 无内容响应</returns>
    private async Task<IResult> RevokeBackgroundDelegationAsync()
    {
        var appId = RouteAppId;
        var accountId = SnowflakeId.Parse(User.Profile.Id);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        await db.ExecuteWriteAsync("""
            UPDATE background_app_delegations
            SET paused = 1, revoked_at_ms = $now, generation = generation + 1, updated_at_ms = $now
            WHERE account_id = $account AND app_id = $app AND revoked_at_ms IS NULL;
            """, p =>
        {
            p.AddWithValue("$account", accountId);
            p.AddWithValue("$app", appId);
            p.AddWithValue("$now", now);
        }, Ct).ConfigureAwait(false);

        await RevokeAppAccountBackgroundStateAsync(appId, accountId, Ct).ConfigureAwait(false);
        await EmitDelegationChangedAsync(appId, accountId, "revoked", Ct).ConfigureAwait(false);
        return Results.NoContent();
    }

    /// <summary>
    /// 吊销某应用在某账号下持有的全部 MCP 票据与在途委托
    /// </summary>
    /// <param name="appId">应用标识</param>
    /// <param name="accountId">归属账号编号</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步清理任务</returns>
    private async Task RevokeAppAccountBackgroundStateAsync(string appId, long accountId, CancellationToken ct)
    {
        var opsDb = context.RequestServices.GetKeyedService<SqliteDatabase>("Ops");
        if (opsDb is not null)
        {
            await opsDb.ExecuteWriteAsync("""
                UPDATE mcp_capability_tickets
                SET revoked = 1
                WHERE revoked = 0 AND account_id = $account AND (app_id = $app OR issuer_app_id = $app);
                """, p =>
            {
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$app", appId);
            }, ct).ConfigureAwait(false);
        }

        await Audit.RecordAsync(
            "delegation",
            "background.revoked",
            User.Profile.Username,
            accountId,
            appId,
            "success",
            "tickets_revoked",
            ClientIp,
            ct: ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 向内核事件总线发射脱敏委托变更事件
    /// </summary>
    /// <param name="appId">受影响应用标识</param>
    /// <param name="accountId">归属账号编号</param>
    /// <param name="state">新状态标签</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步发布任务</returns>
    private async Task EmitDelegationChangedAsync(string appId, long accountId, string state, CancellationToken ct)
    {
        var eventBus = ResolveEventBus();
        if (eventBus is not null)
        {
            await eventBus.PublishInternalAsync(
                "kernel",
                "os.delegations.changed",
                $$"""{"appId":"{{appId}}","state":"{{state}}"}""",
                accountId,
                ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 将数据库行映射为后台委托 DTO
    /// </summary>
    /// <param name="row">数据库查询行</param>
    /// <returns>后台委托视图</returns>
    private static BackgroundDelegationDto MapBackgroundDelegationRow(SqliteRow row) => new(
        row.GetString(0),
        row.GetInt64(1),
        row.GetString(2),
        row.GetString(3).Split(',', StringSplitOptions.RemoveEmptyEntries),
        row.GetInt32(4),
        row.GetInt64(5),
        row.GetBoolean(6),
        row.GetNullableInt64(7),
        row.GetInt64(8));
}
