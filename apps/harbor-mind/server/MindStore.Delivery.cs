using Harbor.AppSdk;
using Harbor.Sqlite;

namespace Harbor.Mind.Server;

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
        return _db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var previous = await tx.QueryScalarInt64Async(
                "SELECT lease_generation FROM mind_accounts WHERE account_id=$acc;",
                p => p.AddWithValue("$acc", accountId), token);
            if (previous == generation)
            {
                return 0;
            }
            if (previous > 0 || previous == 0 && generation < 0)
            {
                await tx.ExecuteAsync("""
                    UPDATE mind_accounts SET auth_generation=auth_generation+1 WHERE account_id=$acc;
                    DELETE FROM mind_memories WHERE account_id=$acc AND source_ref IS NOT NULL
                        AND source_ref NOT IN ('manual-crystal','explicit-chat');
                    UPDATE mind_memories SET auth_generation=(SELECT auth_generation FROM mind_accounts WHERE account_id=$acc)
                        WHERE account_id=$acc;
                    DELETE FROM mind_sanctuary_notes WHERE account_id=$acc AND source_ref IS NOT NULL;
                    UPDATE mind_sanctuary_notes SET auth_generation=(SELECT auth_generation FROM mind_accounts WHERE account_id=$acc)
                        WHERE account_id=$acc;
                    DELETE FROM mind_delivery WHERE account_id=$acc;
                    UPDATE mind_event_receipts SET proposal_id=NULL WHERE account_id=$acc;
                    """, p => p.AddWithValue("$acc", accountId), token);
            }
            return await tx.ExecuteAsync("UPDATE mind_accounts SET lease_generation=$gen WHERE account_id=$acc;", p =>
            {
                p.AddWithValue("$acc", accountId);
                p.AddWithValue("$gen", generation);
            }, token);
        }, ct);
    }

    /// <summary>
    /// 读取待发送的最早一批提议, 保留源事件的固定投递键
    /// </summary>
    /// <param name="accountId">受托账号</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>源事件和对应的提议请求</returns>
    internal Task<List<(long Id, HarborSdkCompanionProposalRequest Request)>> PendingAsync(long accountId, CancellationToken ct)
    {
        return _db.QueryListAsync("""
            SELECT event_id,signal,title,summary FROM mind_delivery
            WHERE account_id=$acc AND status='queued' ORDER BY event_id LIMIT 32;
            """, r => (r.GetInt64(0), new HarborSdkCompanionProposalRequest(
                FormattableString.Invariant($"soma:{r.GetInt64(0)}"),
                r.GetString(1).StartsWith("os.health.", StringComparison.Ordinal) ? "warning" : "proposal",
                r.GetString(2), r.GetString(3), TtlSeconds: 3600)),
            p => p.AddWithValue("$acc", accountId), ct);
    }

    /// <summary>
    /// 保存内核投递凭证并同步可能已到达的决定
    /// </summary>
    /// <param name="accountId">受托账号</param>
    /// <param name="eventId">源事件序号</param>
    /// <param name="proposal">内核实际提议</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>持久化任务</returns>
    internal Task ConfirmAsync(long accountId, long eventId, HarborSdkCompanionProposalDto proposal, CancellationToken ct)
    {
        return _db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            await tx.ExecuteAsync("""
                UPDATE mind_delivery SET proposal_id=$pid,status='pending' WHERE account_id=$acc AND event_id=$eid AND status='queued';
                UPDATE mind_event_receipts SET proposal_id=$pid WHERE account_id=$acc AND event_id=$eid;
                """, p =>
            {
                p.AddWithValue("$pid", proposal.ProposalId);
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
    internal Task RecoverAsync(long accountId, IReadOnlyList<HarborSdkCompanionProposalDto> proposals, CancellationToken ct)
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
        if (status != "accepted")
        {
            await GroundInTransactionAsync(tx, accountId, MapTopicToModulator(item.Signal), item.Signal,
                item.Metric, status, NowMs(), ct);
        }
    }
}
