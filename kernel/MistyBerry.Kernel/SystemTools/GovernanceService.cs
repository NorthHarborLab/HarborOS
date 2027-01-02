using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MistyBerry.Crypto;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.SystemTools;

/// <summary>
/// 定义治理时间锁的受保护时间窗与冷静期配置
/// </summary>
/// <param name="DefaultCoolingOffSeconds">默认单调时钟冷静期秒数</param>
/// <param name="DefaultChallengeExpirySeconds">默认挑战令牌有效期秒数</param>
/// <param name="ProtectedWindowStartHourUtc">受保护时间窗起始 UTC 小时 (0-23), 为空表示不限制</param>
/// <param name="ProtectedWindowEndHourUtc">受保护时间窗结束 UTC 小时 (0-23), 为空表示不限制</param>
public sealed record GovernancePolicyOptions(
    int DefaultCoolingOffSeconds = GovernanceService.DefaultCoolingOffSeconds,
    int DefaultChallengeExpirySeconds = 900,
    int? ProtectedWindowStartHourUtc = null,
    int? ProtectedWindowEndHourUtc = null);

/// <summary>
/// 描述申请应急旁路 (Break-Glass) 放行时的上下文
/// </summary>
/// <param name="TimeLockId">时间锁挑战标识</param>
/// <param name="OperationKind">操作类别</param>
/// <param name="OperationDigest">操作摘要</param>
/// <param name="ActorAccountId">操作人账号标识</param>
/// <param name="ActorUsername">操作人用户名</param>
/// <param name="IsAdmin">是否为管理员</param>
/// <param name="HasActiveSudo">是否处于有效 Sudo 提权会话</param>
/// <param name="BreakGlassReason">应急旁路理由</param>
/// <param name="BreakGlassCode">可选应急授权码</param>
public sealed record GovernanceBreakGlassContext(
    string TimeLockId,
    string OperationKind,
    string OperationDigest,
    long ActorAccountId,
    string ActorUsername,
    bool IsAdmin,
    bool HasActiveSudo,
    string? BreakGlassReason,
    string? BreakGlassCode);

/// <summary>
/// 提供服务端强制执行的时间锁冷静期与持久化审批票据治理原语
/// </summary>
/// <param name="coreDb">核心数据库</param>
/// <param name="auditStore">防篡改月度审计存储</param>
/// <param name="policy">可选治理策略配置</param>
/// <param name="monotonicClockMs">可选单调毫秒时钟提供器</param>
/// <param name="utcClock">可选 UTC 时钟提供器</param>
/// <param name="breakGlassPredicate">可选应急旁路授权判定函数</param>
internal sealed partial class GovernanceService(
    SqliteDatabase coreDb,
    RollingAuditStore auditStore,
    GovernancePolicyOptions? policy = null,
    Func<long>? monotonicClockMs = null,
    Func<DateTimeOffset>? utcClock = null,
    Func<GovernanceBreakGlassContext, bool>? breakGlassPredicate = null)
{
    /// <summary>
    /// 默认时间锁冷静期秒数 (180 秒)
    /// </summary>
    internal const int DefaultCoolingOffSeconds = 180;

    /// <summary>
    /// 治理策略配置实例
    /// </summary>
    private readonly GovernancePolicyOptions _policy = policy ?? new GovernancePolicyOptions();

    /// <summary>
    /// 单调毫秒时钟函数
    /// </summary>
    private readonly Func<long> _monotonicNowMs = monotonicClockMs ?? (() => Environment.TickCount64);

    /// <summary>
    /// 当前 UTC 时钟函数
    /// </summary>
    private readonly Func<DateTimeOffset> _utcNow = utcClock ?? (() => DateTimeOffset.UtcNow);

    /// <summary>
    /// 应急旁路判定回调
    /// </summary>
    private readonly Func<GovernanceBreakGlassContext, bool> _breakGlassPredicate = breakGlassPredicate ?? (_ => false);

    /// <summary>
    /// 评估生产环境 Ulysses 时间锁应急旁路 (Break-Glass) 条件, 拒绝敷衍理由或缺失新鲜 Sudo 的绕过请求
    /// </summary>
    /// <param name="context">应急旁路核验上下文</param>
    /// <returns>满足管理员, 有效 Sudo, 实质理由 (>=40 字符且去重 >=10) 与精确确认码时返回 true</returns>
    internal static bool EvaluateUlyssesBreakGlass(GovernanceBreakGlassContext context)
    {
        if (context is null || !context.IsAdmin || !context.HasActiveSudo)
        {
            return false;
        }

        var expectedCode = $"BREAK-GLASS:{context.TimeLockId}";
        if (!string.Equals(context.BreakGlassCode?.Trim(), expectedCode, StringComparison.Ordinal))
        {
            return false;
        }

        var reason = context.BreakGlassReason?.Trim() ?? string.Empty;
        if (reason.Length < 40)
        {
            return false;
        }

        var distinctChars = new HashSet<int>();
        foreach (var rune in reason.EnumerateRunes())
        {
            if (!Rune.IsWhiteSpace(rune))
            {
                distinctChars.Add(rune.Value);
            }
        }

        return distinctChars.Count >= 10;
    }

    /// <summary>
    /// 判断指定 UTC 时间是否位于配置的受保护时间窗内
    /// </summary>
    /// <param name="utcTime">待检测 UTC 时间</param>
    /// <returns>是否处于受保护时间窗以及时间窗标签</returns>
    internal (bool Active, string? Label) EvaluateProtectedWindow(DateTimeOffset utcTime)
    {
        if (_policy.ProtectedWindowStartHourUtc is not { } start ||
            _policy.ProtectedWindowEndHourUtc is not { } end)
        {
            return (false, null);
        }

        var hour = utcTime.UtcDateTime.Hour;
        var label = $"{start:D2}:00-{end:D2}:00Z";
        var active = start <= end
            ? hour >= start && hour < end
            : hour >= start || hour < end;
        return (active, label);
    }

    /// <summary>
    /// 创建绑定操作摘要与单调时钟冷静期的时间锁挑战令牌
    /// </summary>
    /// <param name="request">时间锁创建请求</param>
    /// <param name="actorAccountId">申请人账号标识</param>
    /// <param name="actorUsername">申请人用户名</param>
    /// <param name="clientIp">请求来源 IP</param>
    /// <param name="ct">异步取消信号</param>
    /// <returns>包含明文一次性令牌的挑战响应</returns>
    internal async Task<TimeLockChallengeDto> CreateTimeLockAsync(
        CreateTimeLockRequest request,
        long actorAccountId,
        string actorUsername,
        string clientIp,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.OperationKind) ||
            string.IsNullOrWhiteSpace(request.OperationDigest) ||
            string.IsNullOrWhiteSpace(request.Reason))
        {
            throw new ArgumentException("OperationKind, OperationDigest, and Reason are required.");
        }

        var coolingOff = request.CoolingOffSeconds ?? _policy.DefaultCoolingOffSeconds;
        if (coolingOff < _policy.DefaultCoolingOffSeconds)
        {
            coolingOff = _policy.DefaultCoolingOffSeconds;
        }

        var expiresIn = Math.Max(request.ExpiresInSeconds ?? _policy.DefaultChallengeExpirySeconds, coolingOff + 60);
        var nowUtc = _utcNow();
        var nowMs = nowUtc.ToUnixTimeMilliseconds();
        var expiresAtMs = nowMs + (expiresIn * 1000L);
        var nowMonotonic = _monotonicNowMs();
        var unlockMonotonic = checked(nowMonotonic + (coolingOff * 1000L));
        var (windowActive, windowLabel) = EvaluateProtectedWindow(nowUtc);

        var id = SnowflakeId.NewId();
        var idText = id.ToString(CultureInfo.InvariantCulture);
        var token = Base64UrlCodec.Encode(RandomNumberGenerator.GetBytes(32));
        var tokenHash = HashToken(token);

        var auditEventId = await auditStore.RecordTypedAsync(
            "governance",
            "governance.timelock.created",
            actorUsername,
            actorAccountId,
            idText,
            "success",
            $"kind={request.OperationKind.Trim()};digest={request.OperationDigest.Trim()};coolingOff={coolingOff}s;protectedWindow={windowActive}",
            clientIp,
            RollingAuditStore.EntryKindAudit,
            nowUtc,
            ct);

        await coreDb.ExecuteWriteAsync("""
            INSERT INTO governance_timelocks(
                id,challenge_token_hash,operation_kind,operation_digest,requested_by_account_id,requested_by_username,
                reason,cooling_off_seconds,protected_window_active,protected_window_label,
                created_at_monotonic_ms,unlock_at_monotonic_ms,created_at_ms,expires_at_ms,status,break_glass_used,audit_event_id)
            VALUES($id,$tokenHash,$kind,$digest,$actorId,$actorName,$reason,$coolingOff,$windowActive,$windowLabel,
                $createdMono,$unlockMono,$createdMs,$expiresMs,'cooling_off',0,$auditId)
            """, p =>
        {
            p.AddWithValue("$id", id);
            p.AddWithValue("$tokenHash", tokenHash);
            p.AddWithValue("$kind", request.OperationKind.Trim());
            p.AddWithValue("$digest", request.OperationDigest.Trim());
            p.AddWithValue("$actorId", actorAccountId);
            p.AddWithValue("$actorName", actorUsername);
            p.AddWithValue("$reason", request.Reason.Trim());
            p.AddWithValue("$coolingOff", coolingOff);
            p.AddWithValue("$windowActive", windowActive ? 1 : 0);
            p.AddWithValue("$windowLabel", (object?)windowLabel ?? DBNull.Value);
            p.AddWithValue("$createdMono", nowMonotonic);
            p.AddWithValue("$unlockMono", unlockMonotonic);
            p.AddWithValue("$createdMs", nowMs);
            p.AddWithValue("$expiresMs", expiresAtMs);
            p.AddWithValue("$auditId", auditEventId);
        }, ct);

        return new TimeLockChallengeDto(
            idText,
            token,
            request.OperationKind.Trim(),
            request.OperationDigest.Trim(),
            coolingOff,
            windowActive,
            windowLabel,
            "cooling_off",
            nowMs,
            expiresAtMs,
            unlockMonotonic);
    }

    /// <summary>
    /// 校验单调时钟冷静期或应急旁路并一次性核销时间锁挑战令牌
    /// </summary>
    /// <param name="request">核销请求</param>
    /// <param name="actorAccountId">执行人账号标识</param>
    /// <param name="actorUsername">执行人用户名</param>
    /// <param name="isAdmin">是否为管理员</param>
    /// <param name="hasActiveSudo">是否处于有效 Sudo 会话</param>
    /// <param name="clientIp">来源 IP</param>
    /// <param name="ct">异步取消信号</param>
    /// <returns>核销判定结果</returns>
    internal async Task<TimeLockConsumeResult> ConsumeTimeLockAsync(
        ConsumeTimeLockRequest request,
        long actorAccountId,
        string actorUsername,
        bool isAdmin,
        bool hasActiveSudo,
        string clientIp,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.ChallengeToken) || string.IsNullOrWhiteSpace(request.OperationDigest))
        {
            return new TimeLockConsumeResult(null, false, false, 0, "rejected", "timelock_invalid_token", null);
        }

        var tokenHash = HashToken(request.ChallengeToken.Trim());
        var nowUtc = _utcNow();
        var nowMs = nowUtc.ToUnixTimeMilliseconds();
        var nowMonotonic = _monotonicNowMs();

        var record = await coreDb.QuerySingleOrDefaultAsync("""
            SELECT id,operation_kind,operation_digest,created_at_monotonic_ms,unlock_at_monotonic_ms,expires_at_ms,status,requested_by_account_id
            FROM governance_timelocks
            WHERE challenge_token_hash=$hash
            """, r => new TimeLockRow(
            r.GetInt64(0),
            r.GetString(1),
            r.GetString(2),
            r.GetInt64(3),
            r.GetInt64(4),
            r.GetInt64(5),
            r.GetString(6),
            r.GetInt64(7)), p => p.AddWithValue("$hash", tokenHash), ct);

        if (record is null)
        {
            return new TimeLockConsumeResult(null, false, false, 0, "rejected", "timelock_invalid_token", null);
        }

        var idText = record.Id.ToString(CultureInfo.InvariantCulture);
        if (!isAdmin && record.RequestedByAccountId != actorAccountId)
        {
            return new TimeLockConsumeResult(idText, false, false, 0, record.Status, "timelock_owner_required", null);
        }

        if (record.Status != "cooling_off")
        {
            return new TimeLockConsumeResult(idText, false, false, 0, record.Status, "timelock_not_active", null);
        }

        if (nowMs >= record.ExpiresAtMs)
        {
            await coreDb.ExecuteWriteAsync(
                "UPDATE governance_timelocks SET status='expired' WHERE id=$id AND status='cooling_off'",
                p => p.AddWithValue("$id", record.Id),
                ct);
            return new TimeLockConsumeResult(idText, false, false, 0, "expired", "timelock_expired", null);
        }

        if (!FixedTimeEqualsText(record.OperationDigest, request.OperationDigest.Trim()))
        {
            await auditStore.RecordTypedAsync(
                "governance",
                "governance.timelock.digest_mismatch",
                actorUsername,
                actorAccountId,
                idText,
                "failed",
                $"kind={record.OperationKind}",
                clientIp,
                RollingAuditStore.EntryKindAudit,
                nowUtc,
                ct);
            return new TimeLockConsumeResult(idText, false, false, 0, "cooling_off", "timelock_digest_mismatch", null);
        }

        // 若单调时钟小于创建时间 (例如内核重启), 则视为未满足冷静期并强制拒绝
        var clockRegressed = nowMonotonic < record.CreatedAtMonotonicMs;
        var remainingMs = clockRegressed
            ? Math.Max(1000L, record.UnlockAtMonotonicMs - record.CreatedAtMonotonicMs)
            : Math.Max(0L, record.UnlockAtMonotonicMs - nowMonotonic);

        var breakGlassAllowed = false;
        if (request.BreakGlass && remainingMs > 0)
        {
            var bgContext = new GovernanceBreakGlassContext(
                idText,
                record.OperationKind,
                record.OperationDigest,
                actorAccountId,
                actorUsername,
                isAdmin,
                hasActiveSudo,
                request.BreakGlassReason,
                request.BreakGlassCode);
            breakGlassAllowed = _breakGlassPredicate(bgContext);
            if (!breakGlassAllowed)
            {
                var deniedAuditId = await auditStore.RecordTypedAsync(
                    "governance",
                    "governance.timelock.break_glass_denied",
                    actorUsername,
                    actorAccountId,
                    idText,
                    "failed",
                    $"kind={record.OperationKind};reason={request.BreakGlassReason ?? string.Empty}",
                    clientIp,
                    RollingAuditStore.EntryKindAudit,
                    nowUtc,
                    ct);
                return new TimeLockConsumeResult(
                    idText,
                    false,
                    false,
                    (int)Math.Ceiling(remainingMs / 1000.0),
                    "cooling_off",
                    "break_glass_denied",
                    deniedAuditId);
            }
        }
        else if (remainingMs > 0)
        {
            return new TimeLockConsumeResult(
                idText,
                false,
                false,
                (int)Math.Ceiling(remainingMs / 1000.0),
                "cooling_off",
                clockRegressed ? "timelock_clock_reset" : "timelock_cooling_off",
                null);
        }

        var entryKind = breakGlassAllowed
            ? RollingAuditStore.EntryKindPactOverride
            : RollingAuditStore.EntryKindAudit;
        var action = breakGlassAllowed
            ? "governance.timelock.break_glass_override"
            : "governance.timelock.consumed";
        var auditDetail = breakGlassAllowed
            ? $"kind={record.OperationKind};digest={record.OperationDigest};breakGlassReason={request.BreakGlassReason ?? string.Empty}"
            : $"kind={record.OperationKind};digest={record.OperationDigest}";

        var consumed = await coreDb.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var updated = await tx.ExecuteAsync("""
                UPDATE governance_timelocks
                SET status='consumed', break_glass_used=$breakGlass, executed_at_ms=$now
                WHERE id=$id AND status='cooling_off'
                """, p =>
            {
                p.AddWithValue("$id", record.Id);
                p.AddWithValue("$breakGlass", breakGlassAllowed ? 1 : 0);
                p.AddWithValue("$now", nowMs);
            }, token);
            return updated == 1;
        }, ct);

        if (!consumed)
        {
            return new TimeLockConsumeResult(idText, false, false, 0, "consumed", "timelock_not_active", null);
        }

        var auditEventId = await auditStore.RecordTypedAsync(
            "governance",
            action,
            actorUsername,
            actorAccountId,
            idText,
            "success",
            auditDetail,
            clientIp,
            entryKind,
            nowUtc,
            ct);

        await coreDb.ExecuteWriteAsync(
            "UPDATE governance_timelocks SET audit_event_id=$auditId WHERE id=$id",
            p =>
            {
                p.AddWithValue("$auditId", auditEventId);
                p.AddWithValue("$id", record.Id);
            },
            ct);

        return new TimeLockConsumeResult(idText, true, breakGlassAllowed, 0, "consumed", null, auditEventId);
    }

    /// <summary>
    /// 取消处于冷静期中的时间锁挑战
    /// </summary>
    /// <param name="idText">挑战标识</param>
    /// <param name="actorAccountId">操作人账号标识</param>
    /// <param name="actorUsername">操作人用户名</param>
    /// <param name="clientIp">来源 IP</param>
    /// <param name="ct">异步取消信号</param>
    /// <param name="isAdmin">当前操作人是否为管理员</param>
    /// <returns>成功取消返回 true, 否则返回 false</returns>
    internal async Task<bool> CancelTimeLockAsync(
        string idText,
        long actorAccountId,
        string actorUsername,
        string clientIp,
        CancellationToken ct = default,
        bool isAdmin = false)
    {
        if (!long.TryParse(idText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
        {
            return false;
        }

        var nowUtc = _utcNow();
        var updated = await coreDb.ExecuteWriteAsync("""
            UPDATE governance_timelocks
            SET status='cancelled', cancelled_at_ms=$now
            WHERE id=$id AND status='cooling_off' AND ($isAdmin=1 OR requested_by_account_id=$actor)
            """, p =>
        {
            p.AddWithValue("$id", id);
            p.AddWithValue("$now", nowUtc.ToUnixTimeMilliseconds());
            p.AddWithValue("$isAdmin", isAdmin ? 1 : 0);
            p.AddWithValue("$actor", actorAccountId);
        }, ct);

        if (updated == 0)
        {
            return false;
        }

        await auditStore.RecordTypedAsync(
            "governance",
            "governance.timelock.cancelled",
            actorUsername,
            actorAccountId,
            idText,
            "success",
            string.Empty,
            clientIp,
            RollingAuditStore.EntryKindAudit,
            nowUtc,
            ct);
        return true;
    }

    /// <summary>
    /// 列出近期治理时间锁挑战摘要
    /// </summary>
    /// <param name="limit">最大返回条数</param>
    /// <param name="ct">异步取消信号</param>
    /// <param name="ownerAccountId">可选申请人账号过滤标识 (非管理员传入自身账号 ID)</param>
    /// <returns>时间锁摘要数组</returns>
    internal async Task<TimeLockSummaryDto[]> ListTimeLocksAsync(
        int limit = 100,
        CancellationToken ct = default,
        long? ownerAccountId = null)
    {
        var items = await coreDb.QueryListAsync("""
            SELECT id,operation_kind,operation_digest,requested_by_username,reason,cooling_off_seconds,
                   protected_window_active,status,break_glass_used,audit_event_id,
                   created_at_ms,expires_at_ms,executed_at_ms,cancelled_at_ms
            FROM governance_timelocks
            WHERE ($owner IS NULL OR requested_by_account_id=$owner)
            ORDER BY created_at_ms DESC, id DESC
            LIMIT $limit
            """, r => new TimeLockSummaryDto(
            r.GetString(0),
            r.GetString(1),
            r.GetString(2),
            r.GetString(3),
            r.GetString(4),
            (int)r.GetInt64(5),
            r.GetBoolean(6),
            r.GetString(7),
            r.GetBoolean(8),
            r.GetNullableString(9),
            r.GetInt64(10),
            r.GetInt64(11),
            r.GetNullableInt64(12),
            r.GetNullableInt64(13)), p =>
        {
            p.AddWithValue("$owner", (object?)ownerAccountId ?? DBNull.Value);
            p.AddWithValue("$limit", Math.Clamp(limit, 1, 500));
        }, ct);
        return items.ToArray();
    }

    /// <summary>
    /// 创建持久化待审批 Consent Ticket 并绑定创建审计事件
    /// </summary>
    /// <param name="request">创建请求</param>
    /// <param name="actorAccountId">申请人账号标识</param>
    /// <param name="actorUsername">申请人用户名</param>
    /// <param name="clientIp">来源 IP</param>
    /// <param name="ct">异步取消信号</param>
    /// <returns>新创建的审批票据</returns>
    internal async Task<ConsentTicketDto> CreateConsentTicketAsync(
        CreateConsentTicketRequest request,
        long actorAccountId,
        string actorUsername,
        string clientIp,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.OperationKind) ||
            string.IsNullOrWhiteSpace(request.OperationDigest) ||
            string.IsNullOrWhiteSpace(request.Title) ||
            string.IsNullOrWhiteSpace(request.Reason))
        {
            throw new ArgumentException("OperationKind, OperationDigest, Title, and Reason are required.");
        }

        var expiresIn = Math.Clamp(request.ExpiresInSeconds ?? 3600, 60, 7 * 24 * 3600);
        var nowUtc = _utcNow();
        var nowMs = nowUtc.ToUnixTimeMilliseconds();
        var expiresAtMs = nowMs + (expiresIn * 1000L);
        var id = SnowflakeId.NewId();
        var idText = id.ToString(CultureInfo.InvariantCulture);

        var auditEventId = await auditStore.RecordTypedAsync(
            "governance",
            "governance.consent.created",
            actorUsername,
            actorAccountId,
            idText,
            "success",
            $"kind={request.OperationKind.Trim()};digest={request.OperationDigest.Trim()};title={request.Title.Trim()}",
            clientIp,
            RollingAuditStore.EntryKindAudit,
            nowUtc,
            ct);

        await coreDb.ExecuteWriteAsync("""
            INSERT INTO governance_consent_tickets(
                id,operation_kind,operation_digest,title,reason,requested_by_account_id,requested_by_username,
                status,audit_event_id,created_at_ms,expires_at_ms)
            VALUES($id,$kind,$digest,$title,$reason,$actorId,$actorName,'pending',$auditId,$createdMs,$expiresMs)
            """, p =>
        {
            p.AddWithValue("$id", id);
            p.AddWithValue("$kind", request.OperationKind.Trim());
            p.AddWithValue("$digest", request.OperationDigest.Trim());
            p.AddWithValue("$title", request.Title.Trim());
            p.AddWithValue("$reason", request.Reason.Trim());
            p.AddWithValue("$actorId", actorAccountId);
            p.AddWithValue("$actorName", actorUsername);
            p.AddWithValue("$auditId", auditEventId);
            p.AddWithValue("$createdMs", nowMs);
            p.AddWithValue("$expiresMs", expiresAtMs);
        }, ct);

        return new ConsentTicketDto(
            idText,
            request.OperationKind.Trim(),
            request.OperationDigest.Trim(),
            request.Title.Trim(),
            request.Reason.Trim(),
            actorUsername,
            "pending",
            null,
            null,
            auditEventId,
            nowMs,
            expiresAtMs,
            null);
    }

    /// <summary>
    /// 审批或拒绝待处理 Consent Ticket, 强制校验过期与单次状态迁移并写入审计链
    /// </summary>
    /// <param name="ticketId">票据标识</param>
    /// <param name="approve">为 true 表示批准, 为 false 表示拒绝</param>
    /// <param name="request">决定说明</param>
    /// <param name="deciderAccountId">审批人账号标识</param>
    /// <param name="deciderUsername">审批人用户名</param>
    /// <param name="clientIp">来源 IP</param>
    /// <param name="ct">异步取消信号</param>
    /// <returns>状态结果与错误码</returns>
    internal async Task<(ConsentTicketDto? Ticket, string? ErrorCode)> DecideConsentTicketAsync(
        string ticketId,
        bool approve,
        DecideConsentTicketRequest request,
        long deciderAccountId,
        string deciderUsername,
        string clientIp,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!long.TryParse(ticketId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
        {
            return (null, "not_found");
        }

        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            return (null, "validation_failed");
        }

        var nowUtc = _utcNow();
        var nowMs = nowUtc.ToUnixTimeMilliseconds();
        var targetStatus = approve ? "approved" : "rejected";

        var preCheck = await coreDb.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var current = await tx.QuerySingleOrDefaultAsync(
                SelectConsentSql + " WHERE id=$id",
                MapConsentTicket,
                p => p.AddWithValue("$id", id),
                token);
            if (current is null)
            {
                return (Ticket: (ConsentTicketDto?)null, Error: (string?)"not_found");
            }

            if (current.Status != "pending")
            {
                return (Ticket: current, Error: "consent_already_decided");
            }

            if (nowMs >= current.ExpiresAtMs)
            {
                await tx.ExecuteAsync(
                    "UPDATE governance_consent_tickets SET status='expired' WHERE id=$id AND status='pending'",
                    p => p.AddWithValue("$id", id),
                    token);
                return (Ticket: current with { Status = "expired" }, Error: "consent_expired");
            }

            await tx.ExecuteAsync("""
                UPDATE governance_consent_tickets
                SET status=$status, decision_by_account_id=$deciderId, decision_by_username=$deciderName,
                    decision_reason=$reason, decided_at_ms=$now
                WHERE id=$id AND status='pending'
                """, p =>
            {
                p.AddWithValue("$id", id);
                p.AddWithValue("$status", targetStatus);
                p.AddWithValue("$deciderId", deciderAccountId);
                p.AddWithValue("$deciderName", deciderUsername);
                p.AddWithValue("$reason", request.Reason.Trim());
                p.AddWithValue("$now", nowMs);
            }, token);

            return (Ticket: current, Error: null);
        }, ct);

        if (preCheck.Error is not null)
        {
            return (preCheck.Ticket, preCheck.Error);
        }

        var entryKind = request.RecordDissent
            ? RollingAuditStore.EntryKindDissentingOpinion
            : RollingAuditStore.EntryKindAudit;
        var auditEventId = await auditStore.RecordTypedAsync(
            "governance",
            approve ? "governance.consent.approved" : "governance.consent.rejected",
            deciderUsername,
            deciderAccountId,
            ticketId,
            approve ? "success" : "rejected",
            $"kind={preCheck.Ticket!.OperationKind};digest={preCheck.Ticket.OperationDigest};reason={request.Reason.Trim()}",
            clientIp,
            entryKind,
            nowUtc,
            ct);

        await coreDb.ExecuteWriteAsync(
            "UPDATE governance_consent_tickets SET audit_event_id=$auditId WHERE id=$id",
            p =>
            {
                p.AddWithValue("$auditId", auditEventId);
                p.AddWithValue("$id", id);
            },
            ct);

        var updated = preCheck.Ticket with
        {
            Status = targetStatus,
            DecisionByUsername = deciderUsername,
            DecisionReason = request.Reason.Trim(),
            AuditEventId = auditEventId,
            DecidedAtMs = nowMs
        };
        return (updated, null);
    }

    /// <summary>
    /// 按标识读取单个审批票据并动态修正已过期待处理状态
    /// </summary>
    /// <param name="ticketId">票据标识</param>
    /// <param name="ct">异步取消信号</param>
    /// <param name="requiredOwnerAccountId">非管理员读取时必须匹配的申请人账号标识</param>
    /// <returns>票据详情或空值</returns>
    internal async Task<ConsentTicketDto?> GetConsentTicketAsync(
        string ticketId,
        CancellationToken ct = default,
        long? requiredOwnerAccountId = null)
    {
        if (!long.TryParse(ticketId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
        {
            return null;
        }

        var ticket = await coreDb.QuerySingleOrDefaultAsync(
            SelectConsentSql + " WHERE id=$id AND ($owner IS NULL OR requested_by_account_id=$owner)",
            MapConsentTicket,
            p =>
            {
                p.AddWithValue("$id", id);
                p.AddWithValue("$owner", (object?)requiredOwnerAccountId ?? DBNull.Value);
            },
            ct);
        if (ticket is null)
        {
            return null;
        }

        var nowMs = _utcNow().ToUnixTimeMilliseconds();
        if (ticket.Status == "pending" && nowMs >= ticket.ExpiresAtMs)
        {
            await coreDb.ExecuteWriteAsync(
                "UPDATE governance_consent_tickets SET status='expired' WHERE id=$id AND status='pending'",
                p => p.AddWithValue("$id", id),
                ct);
            return ticket with { Status = "expired" };
        }

        return ticket;
    }

    /// <summary>
    /// 列出审批票据列表
    /// </summary>
    /// <param name="statusFilter">可选状态过滤</param>
    /// <param name="limit">最大返回条数</param>
    /// <param name="ct">异步取消信号</param>
    /// <param name="ownerAccountId">可选申请人账号过滤标识 (非管理员传入自身账号 ID)</param>
    /// <returns>审批票据数组</returns>
    internal async Task<ConsentTicketDto[]> ListConsentTicketsAsync(
        string? statusFilter = null,
        int limit = 100,
        CancellationToken ct = default,
        long? ownerAccountId = null)
    {
        var nowMs = _utcNow().ToUnixTimeMilliseconds();
        var normalizedFilter = string.IsNullOrWhiteSpace(statusFilter) ? null : statusFilter.Trim();
        var items = await coreDb.QueryListAsync(
            SelectConsentSql + """

                WHERE ($owner IS NULL OR requested_by_account_id=$owner)
                  AND (
                    $status IS NULL
                    OR ($status='pending' AND status='pending' AND expires_at_ms>$now)
                    OR ($status='expired' AND (status='expired' OR (status='pending' AND expires_at_ms<=$now)))
                    OR ($status NOT IN ('pending','expired') AND status=$status)
                  )
                ORDER BY created_at_ms DESC, id DESC
                LIMIT $limit
                """,
            MapConsentTicket,
            p =>
            {
                p.AddWithValue("$owner", (object?)ownerAccountId ?? DBNull.Value);
                p.AddWithValue("$status", (object?)normalizedFilter ?? DBNull.Value);
                p.AddWithValue("$now", nowMs);
                p.AddWithValue("$limit", Math.Clamp(limit, 1, 500));
            },
            ct);

        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].Status == "pending" && nowMs >= items[i].ExpiresAtMs)
            {
                items[i] = items[i] with { Status = "expired" };
            }
        }

        return items.ToArray();
    }

    /// <summary>
    /// 记录不可变的异议意见审计条目
    /// </summary>
    /// <param name="request">异议记录请求</param>
    /// <param name="actorAccountId">作者账号标识</param>
    /// <param name="actorUsername">作者用户名</param>
    /// <param name="clientIp">来源 IP</param>
    /// <param name="ct">异步取消信号</param>
    /// <returns>审计事件标识</returns>
    internal async Task<string> RecordDissentingOpinionAsync(
        RecordDissentRequest request,
        long actorAccountId,
        string actorUsername,
        string clientIp,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Target) ||
            string.IsNullOrWhiteSpace(request.Summary) ||
            string.IsNullOrWhiteSpace(request.Detail))
        {
            throw new ArgumentException("Target, Summary, and Detail are required.");
        }

        return await auditStore.RecordTypedAsync(
            "governance",
            "governance.dissent.recorded",
            actorUsername,
            actorAccountId,
            request.Target.Trim(),
            "recorded",
            $"{request.Summary.Trim()}: {request.Detail.Trim()}",
            clientIp,
            RollingAuditStore.EntryKindDissentingOpinion,
            _utcNow(),
            ct);
    }

    /// <summary>
    /// 审批票据基础查询 SQL
    /// </summary>
    private const string SelectConsentSql = """
        SELECT id,operation_kind,operation_digest,title,reason,requested_by_username,
               status,decision_by_username,decision_reason,audit_event_id,created_at_ms,expires_at_ms,decided_at_ms
        FROM governance_consent_tickets
        """;

    /// <summary>
    /// 将数据库行映射为审批票据契约
    /// </summary>
    /// <param name="row">数据库行</param>
    /// <returns>审批票据记录</returns>
    private static ConsentTicketDto MapConsentTicket(SqliteRow row) => new(
        row.GetString(0),
        row.GetString(1),
        row.GetString(2),
        row.GetString(3),
        row.GetString(4),
        row.GetString(5),
        row.GetString(6),
        row.GetNullableString(7),
        row.GetNullableString(8),
        row.GetNullableString(9),
        row.GetInt64(10),
        row.GetInt64(11),
        row.GetNullableInt64(12));

    /// <summary>
    /// 计算挑战令牌 SHA-256 小写十六进制摘要
    /// </summary>
    /// <param name="token">原始挑战令牌</param>
    /// <returns>SHA-256 小写十六进制摘要</returns>
    private static string HashToken(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>
    /// 常数时间比较两个 UTF-8 文本值
    /// </summary>
    /// <param name="left">左侧文本</param>
    /// <param name="right">右侧文本</param>
    /// <returns>相等时返回 true</returns>
    private static bool FixedTimeEqualsText(string left, string right)
    {
        var leftBytes = Encoding.UTF8.GetBytes(left);
        var rightBytes = Encoding.UTF8.GetBytes(right);
        return leftBytes.Length == rightBytes.Length &&
            CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
    }

    /// <summary>
    /// 内部时间锁查询投影
    /// </summary>
    /// <param name="Id">挑战标识</param>
    /// <param name="OperationKind">操作类别</param>
    /// <param name="OperationDigest">操作摘要</param>
    /// <param name="CreatedAtMonotonicMs">创建时单调毫秒时钟</param>
    /// <param name="UnlockAtMonotonicMs">解锁单调毫秒时钟</param>
    /// <param name="ExpiresAtMs">过期 UTC 毫秒时间戳</param>
    /// <param name="Status">当前状态</param>
    /// <param name="RequestedByAccountId">申请人账号标识</param>
    private sealed record TimeLockRow(
        long Id,
        string OperationKind,
        string OperationDigest,
        long CreatedAtMonotonicMs,
        long UnlockAtMonotonicMs,
        long ExpiresAtMs,
        string Status,
        long RequestedByAccountId);
}
