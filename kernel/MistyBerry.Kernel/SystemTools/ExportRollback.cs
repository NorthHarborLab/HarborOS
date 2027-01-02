using System.Globalization;
using System.Text;

namespace MistyBerry.Kernel.SystemTools;

/// <summary>
/// 对隔离文本导出进行可对账的补偿
/// </summary>
internal sealed partial class GovernanceService
{
    /// <summary>
    /// 核准原始票据和内容后将未修改的文件移至隔离回收区
    /// </summary>
    /// <param name="ticket">原始审批号</param>
    /// <param name="actor">发起账号</param>
    /// <param name="input">原始导出参数</param>
    /// <param name="directory">隔离目录</param>
    /// <param name="ct">取消信号</param>
    /// <returns>是否成功撤回</returns>
    internal async Task<bool> RollbackExportAsync(long ticket, long actor, ApprovedExport input, string directory, CancellationToken ct)
    {
        if (!input.Valid)
        {
            return false;
        }
        var digest = input.Digest(actor);
        var changed = await coreDb.ExecuteWriteAsync("""
            UPDATE governance_consent_tickets SET status='reverting'
            WHERE id=$id AND requested_by_account_id=$actor AND operation_kind='export.create'
              AND operation_digest=$digest AND status IN ('executed','reverting') AND EXISTS(
                SELECT 1 FROM export_receipts r JOIN installed_apps i ON i.app_id=r.app_id
                JOIN accounts a ON a.id=r.account_id
                WHERE r.ticket=$id AND r.rolled_back=0 AND i.active_version=$version AND i.enabled=1
                AND a.status='active' AND (a.is_admin=1 OR EXISTS(
                  SELECT 1 FROM user_app_grants WHERE account_id=$actor AND app_id=i.app_id))
                AND EXISTS(SELECT 1 FROM app_capability_grants WHERE app_id=i.app_id AND capability='workspace.rw'))
            """, p =>
        {
            p.AddWithValue("$id", ticket);
            p.AddWithValue("$actor", actor);
            p.AddWithValue("$digest", digest);
            p.AddWithValue("$version", input.Version);
        }, ct);
        if (changed == 0)
        {
            return false;
        }
        var folder = Path.Combine(directory, actor.ToString(CultureInfo.InvariantCulture), input.AppId);
        var target = Path.Combine(folder, input.Name + ".txt");
        var quarantine = Path.Combine(folder, $".{ticket}.reverted");
        try
        {
            var existing = File.Exists(quarantine) ? quarantine : target;
            var expected = Encoding.UTF8.GetBytes(input.Content);
            var info = new FileInfo(existing);
            if (!info.Exists || info.LinkTarget is not null || info.Length != expected.Length ||
                !(await File.ReadAllBytesAsync(existing, ct)).AsSpan().SequenceEqual(expected))
            {
                return false;
            }
            if (existing == target)
            {
                File.Move(target, quarantine, overwrite: false);
            }
            if (File.Exists(target))
            {
                return false;
            }
        }
        catch (IOException)
        {
            return false;
        }
        var done = await coreDb.ExecuteWriteAsync("""
            UPDATE governance_consent_tickets SET status='rolled_back' WHERE id=$id AND status='reverting';
            UPDATE export_receipts SET rolled_back=1 WHERE ticket=$id AND rolled_back=0;
            """, p => p.AddWithValue("$id", ticket), CancellationToken.None);
        if (done != 2)
        {
            return false;
        }
        await auditStore.RecordAsync("governance", "governance.export.rolled_back", input.AppId, actor,
            ticket.ToString(CultureInfo.InvariantCulture), "success", digest, "local", ct: CancellationToken.None);
        return true;
    }
}
