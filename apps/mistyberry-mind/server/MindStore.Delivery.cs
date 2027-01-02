using MistyBerry.AppSdk;
using MistyBerry.Sqlite;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 用私库记录已核权的后台投递和决定, 重启复用内核幂等键
/// </summary>
internal sealed partial class MindStore
{
    /// <summary>
    /// 切换委托代次, 仅在实际失效时清除派生引用, 保留用户原创内容
    /// </summary>
    /// <param name="accountId">本地账号</param>
    /// <param name="generation">内核代次, 负数表示委托已拒绝</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>代次同步任务</returns>
    internal Task SyncLeaseAsync(long accountId, int generation, CancellationToken ct)
    {
        return CommitWithFenceAsync(async (tx, token) =>
        {
            var previous = await tx.QueryScalarInt64Async(
                "SELECT lease_generation FROM mind_accounts WHERE account_id=$acc;",
                p => p.AddWithValue("$acc", accountId), token);
            if (previous == generation)
            {
                return 0;
            }
            var revise = false;
            if (previous > 0 || previous == 0 && generation < 0)
            {
                revise = await CheckMemoryFenceAsync(tx, accountId, token);
                await tx.ExecuteAsync("""
                    UPDATE mind_accounts SET auth_generation=auth_generation+1,wake_task=NULL,last_notice_ms=0,last_priority=0 WHERE account_id=$acc;
                    DELETE FROM mind_memories WHERE account_id=$acc AND source_ref IS NOT NULL
                        AND source_ref NOT IN ('manual-crystal','explicit-chat') AND source_ref NOT GLOB 'explicit-chat:*';
                    DELETE FROM mind_memory_evidence WHERE account_id=$acc AND source_ref NOT IN ('manual-crystal','explicit-chat')
                        AND source_ref NOT GLOB 'explicit-chat:*';
                    DELETE FROM mind_memory_versions WHERE account_id=$acc AND source_ref NOT IN ('manual-crystal','explicit-chat')
                        AND source_ref NOT GLOB 'explicit-chat:*';
                    UPDATE mind_memories SET auth_generation=(SELECT auth_generation FROM mind_accounts WHERE account_id=$acc)
                        WHERE account_id=$acc;
                    DELETE FROM mind_sanctuary_notes WHERE account_id=$acc AND source_ref IS NOT NULL;
                    UPDATE mind_sanctuary_notes SET auth_generation=(SELECT auth_generation FROM mind_accounts WHERE account_id=$acc)
                        WHERE account_id=$acc;
                    DELETE FROM mind_delivery WHERE account_id=$acc;
                    DELETE FROM mind_reviews WHERE account_id=$acc;
                    DELETE FROM mind_plans WHERE account_id=$acc;
                    DELETE FROM mind_samples WHERE account_id=$acc;
                    UPDATE mind_turns SET resume_generation=NULL WHERE account_id=$acc;
                    UPDATE mind_event_receipts SET proposal_id=NULL WHERE account_id=$acc;
                    """, p => p.AddWithValue("$acc", accountId), token);
            }
            var changed = await tx.ExecuteAsync("UPDATE mind_accounts SET lease_generation=$gen WHERE account_id=$acc;", p =>
            {
                p.AddWithValue("$acc", accountId);
                p.AddWithValue("$gen", generation);
            }, token);
            if (revise)
            {
                await ReviseMemoryAsync(tx, accountId, token);
            }
            return changed;
        }, ct);
    }

    /// <summary>
    /// 按优先级和到达顺序领取当前窗口的一条提议, 保留源事件的固定投递键
    /// </summary>
    /// <param name="accountId">受托账号</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>源事件和对应的提议请求</returns>
    internal Task<List<(long Id, MistyBerrySdkCompanionProposalRequest Request)>> PendingAsync(long accountId, CancellationToken ct)
    {
        return _db.QueryListAsync("""
            SELECT event_id,signal,title,summary FROM mind_delivery JOIN mind_accounts USING(account_id)
            WHERE account_id=$acc AND status='queued' AND deferred_until<=$now
            AND (last_notice_ms=0 OR last_notice_ms<=$now-60000 OR (priority=5 AND last_priority<5))
            AND (priority=5 OR (quiet_until<=$now AND rest_until<=$now AND
                (last_notice_ms=0 OR last_notice_ms<=$now-60000
                 - CASE WHEN focus_end>$now THEN (900000 >> MIN(14,MAX(0,($now-focus_start)/43200000))) ELSE 0 END
                 - CASE WHEN mood_until>$now AND mood_delta<0 THEN 60000 ELSE 0 END
                 - COALESCE((SELECT MAX(0,-drift_proactivity)*120000 FROM mind_persona_profiles WHERE account_id=$acc),0))))
            AND (queued_at=0 OR queued_at>$now-3600000)
            ORDER BY priority DESC,event_id LIMIT 1;
            """, r => (r.GetInt64(0), new MistyBerrySdkCompanionProposalRequest(
                FormattableString.Invariant($"soma:{r.GetInt64(0)}"),
                r.GetString(1).StartsWith("os.health.", StringComparison.Ordinal) ? "warning" : "proposal",
                r.GetString(2), r.GetString(3), TtlSeconds: 3600)),
            p =>
            {
                p.AddWithValue("$acc", accountId);
                p.AddWithValue("$now", NowMs());
            }, ct);
    }

    /// <summary>
    /// 保存内核投递凭证并同步可能已到达的决定
    /// </summary>
    /// <param name="accountId">受托账号</param>
    /// <param name="eventId">源事件序号</param>
    /// <param name="proposal">内核实际提议</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>持久化任务</returns>
    internal Task ConfirmAsync(long accountId, long eventId, MistyBerrySdkCompanionProposalDto proposal, CancellationToken ct)
    {
        return _db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            await tx.ExecuteAsync("""
                UPDATE mind_accounts SET last_notice_ms=$now,last_priority=(
                    SELECT priority FROM mind_delivery WHERE account_id=$acc AND event_id=$eid)
                WHERE account_id=$acc AND EXISTS(SELECT 1 FROM mind_delivery WHERE account_id=$acc AND event_id=$eid AND status='queued');
                UPDATE mind_delivery SET proposal_id=$pid,status='pending' WHERE account_id=$acc AND event_id=$eid AND status='queued';
                UPDATE mind_event_receipts SET proposal_id=$pid WHERE account_id=$acc AND event_id=$eid;
                """, p =>
            {
                p.AddWithValue("$pid", proposal.ProposalId);
                p.AddWithValue("$now", NowMs());
                p.AddWithValue("$acc", accountId);
                p.AddWithValue("$eid", eventId);
            }, token);
            await ApplyDecisionAsync(tx, accountId, proposal.ProposalId, proposal.Status, token);
            return 0;
        }, ct);
    }

    /// <summary>
    /// 在游标过期时用内核账号快照核对提议, 再从保留窗口恢复
    /// </summary>
    /// <param name="accountId">受托账号</param>
    /// <param name="proposals">当前应用授权可见的提议</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>原子对账任务</returns>
    internal Task RecoverAsync(long accountId, IReadOnlyList<MistyBerrySdkCompanionProposalDto> proposals, CancellationToken ct)
    {
        return _db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            foreach (var proposal in proposals)
            {
                await ApplyDecisionAsync(tx, accountId, proposal.ProposalId, proposal.Status, token);
            }
            return await tx.ExecuteAsync("DELETE FROM mind_soma_cursors WHERE account_id=$acc;",
                p => p.AddWithValue("$acc", accountId), token);
        }, ct);
    }

    /// <summary>
    /// 按内核提议编号查回真实信号和阈值, 只对待决定的本账号提议应用一次反馈
    /// </summary>
    /// <param name="tx">当前写事务</param>
    /// <param name="accountId">受托账号</param>
    /// <param name="proposalId">内核提议编号</param>
    /// <param name="status">内核决定</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>反馈写入任务</returns>
    private async Task ApplyDecisionAsync(SqliteWriteSession tx, long accountId, string proposalId, string status, CancellationToken ct)
    {
        if (status is not ("accepted" or "grounded" or "rejected"))
        {
            return;
        }
        var item = await tx.QuerySingleOrDefaultAsync("""
            SELECT signal,metric FROM mind_delivery WHERE account_id=$acc AND proposal_id=$pid AND status='pending';
            """, r => (Signal: r.GetString(0), Metric: r.GetNullableDouble(1) ?? 1), p =>
        {
            p.AddWithValue("$acc", accountId);
            p.AddWithValue("$pid", proposalId);
        }, ct);
        if (item.Signal is null)
        {
            return;
        }
        await tx.ExecuteAsync("UPDATE mind_delivery SET status=$status WHERE account_id=$acc AND proposal_id=$pid;", p =>
        {
            p.AddWithValue("$acc", accountId);
            p.AddWithValue("$pid", proposalId);
            p.AddWithValue("$status", status);
        }, ct);
        await tx.ExecuteAsync("""
            UPDATE mind_soma_modulators SET current_value=MAX(0,MIN(1.5,current_value+$delta)),updated_at_ms=$now
            WHERE account_id=$a AND modulator_key='SyncResonance';
            """, p =>
        {
            p.AddWithValue("$a", accountId);
            p.AddWithValue("$delta", status == "accepted" ? 0.04 : -0.08);
            p.AddWithValue("$now", NowMs());
        }, ct);
        if (status != "accepted")
        {
            await GroundInTransactionAsync(tx, accountId, MapTopicToModulator(item.Signal), item.Signal,
                item.Metric, status, NowMs(), ct);
        }
    }

    /// <summary>
    /// 仅对排在首位的普通提醒请求可选的本地判断, 不得循环延迟
    /// </summary>
    /// <param name="account">账号</param>
    /// <param name="id">待发事件</param>
    /// <param name="sdk">受托客户端</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>是否推迟到下一窗口</returns>
    internal async Task<bool> DeferAsync(long account, long id, IMistyBerryKernelSdkClient sdk, CancellationToken ct)
    {
        var query = await _db.QuerySingleOrDefaultAsync("""
            SELECT priority || (last_notice_ms>$now-300000) || (current_value<0.25)
            FROM mind_delivery JOIN mind_accounts USING(account_id) JOIN mind_soma_modulators USING(account_id)
            WHERE account_id=$a AND event_id=$id AND status='queued' AND priority BETWEEN 1 AND 3
                AND modulator_key='VitalFlux' AND deferred_until=0 AND wake_task IS NOT NULL;
            """, r => r.GetString(0), p =>
        {
            p.AddWithValue("$a", account);
            p.AddWithValue("$id", id);
            p.AddWithValue("$now", NowMs());
        }, ct);
        if (query is null)
        {
            return false;
        }
        try
        {
            var result = await sdk.RouteCandidatesAsync(new MistyBerryAiCandidateRequest(Guid.NewGuid(), "decision",
                "soma-wake", query, [new("notify", "notify"), new("defer", "defer")], LogicalName: "local.wake",
                LocalOnly: true, MaximumUsd: 0, TimeoutMs: 350), ct);
            if (result is { Status: "success", Location: "local", Model: "local.wake", Ids: ["defer"] })
            {
                await _db.ExecuteWriteAsync("""
                    UPDATE mind_delivery SET deferred_until=$until WHERE account_id=$a AND event_id=$id AND deferred_until=0;
                    """, p =>
                {
                    p.AddWithValue("$a", account);
                    p.AddWithValue("$id", id);
                    p.AddWithValue("$until", NowMs() + 60000);
                }, ct);
                return true;
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is MistyBerrySdkException or IOException or
            HttpRequestException or OperationCanceledException or InvalidOperationException or NotSupportedException)
        {
            // 可选能力不可用时保留本地规则结果。
        }
        return false;
    }

    /// <summary>
    /// 查询用户主动开启的判断任务编号
    /// </summary>
    /// <param name="account">账号</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>当前任务编号或空</returns>
    internal Task<string?> WakeTaskAsync(long account, CancellationToken ct) =>
        _db.QueryScalarStringAsync("SELECT wake_task FROM mind_accounts WHERE account_id=$a",
            p => p.AddWithValue("$a", account), ct);

    /// <summary>
    /// 按授权代次保存或关闭可选的本地提醒判断
    /// </summary>
    /// <param name="account">账号</param>
    /// <param name="generation">本地授权代次</param>
    /// <param name="previous">原始任务号</param>
    /// <param name="task">新的任务号</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>任务是否切换成功</returns>
    internal async Task<bool> SetWakeTaskAsync(long account, int generation, string? previous, string? task, CancellationToken ct) =>
        await _db.ExecuteWriteAsync("""
            UPDATE mind_accounts SET wake_task=$task WHERE account_id=$a AND auth_generation=$gen AND wake_task IS $old;
            """, p =>
        {
            p.AddWithValue("$task", (object?)task ?? DBNull.Value);
            p.AddWithValue("$old", (object?)previous ?? DBNull.Value);
            p.AddWithValue("$a", account);
            p.AddWithValue("$gen", generation);
        }, ct) == 1;
}
