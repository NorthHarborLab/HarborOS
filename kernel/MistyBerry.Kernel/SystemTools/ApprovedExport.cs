using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MistyBerry.Kernel.SystemTools;

/// <summary>
/// 绑定一次隔离导出的全部输入, 仅允许创建新文件
/// </summary>
/// <param name="AppId">申请应用</param>
/// <param name="Version">申请时的软件版本</param>
/// <param name="TaskId">任务编号</param>
/// <param name="Name">目标文件名</param>
/// <param name="Content">待导出文本</param>
internal sealed record ApprovedExport(string AppId, string Version, string TaskId, string Name, string Content)
{
    /// <summary>
    /// 判断导出是否适用于隔离目录
    /// </summary>
    internal bool Valid => AppId is { Length: > 0 and <= 80 } && AppId.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') &&
        TaskId is { Length: > 0 and <= 80 } && TaskId.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') &&
        Name is { Length: > 0 and <= 80 } && Name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') &&
        Version is { Length: > 0 and <= 64 } && !Version.Any(char.IsControl) && Content is { Length: <= 65536 };

    /// <summary>
    /// 以固定字段顺序绑定账号, 动作, 空目标版本及全部参数
    /// </summary>
    /// <param name="account">发起账号</param>
    /// <returns>审批用参数摘要</returns>
    internal string Digest(long account)
    {
        var json = JsonSerializer.Serialize(this, ExportJson.Default.ApprovedExport);
        var bytes = Encoding.UTF8.GetBytes(FormattableString.Invariant($"export.create/v1/{account}/absent/{json}"));
        return "sha256:" + Convert.ToHexStringLower(SHA256.HashData(bytes));
    }
}

/// <summary>
/// 生成导出契约的固定序列化元数据
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ApprovedExport))]
internal sealed partial class ExportJson : JsonSerializerContext;

/// <summary>
/// 对只创建新文件的受限操作进行审批核销
/// </summary>
internal sealed partial class GovernanceService
{
    /// <summary>
    /// 原子认领审批并只写入内核专属导出目录, 重试仅核对已存在的结果
    /// </summary>
    /// <param name="ticket">审批编号</param>
    /// <param name="actor">当前用户编号</param>
    /// <param name="input">完整操作参数</param>
    /// <param name="directory">隔离目录</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>本次是否完成核销</returns>
    /// <param name="authorizeCost">供受控计费执行器在认领后进行唯一预占与结算</param>
    internal async Task<bool> ExecuteExportAsync(long ticket, long actor, ApprovedExport input, string directory, CancellationToken ct,
        Func<CancellationToken, Task<bool>>? authorizeCost = null)
    {
        if (!input.Valid)
        {
            return false;
        }
        var digest = input.Digest(actor);
        var claim = await coreDb.QuerySingleOrDefaultAsync("""
            SELECT status FROM governance_consent_tickets WHERE id=$id AND operation_digest=$digest
              AND requested_by_account_id=$actor AND operation_kind='export.create'
              AND ((status='approved' AND expires_at_ms>$now) OR
                   (status='executing' AND EXISTS(SELECT 1 FROM export_receipts WHERE ticket=$id AND rolled_back=0)))
            """, r => r.GetString(0), p =>
        {
            p.AddWithValue("$id", ticket);
            p.AddWithValue("$digest", digest);
            p.AddWithValue("$actor", actor);
            p.AddWithValue("$now", _utcNow().ToUnixTimeMilliseconds());
        }, ct);
        if (claim is null)
        {
            return false;
        }

        var folder = Path.Combine(directory, actor.ToString(CultureInfo.InvariantCulture), input.AppId);
        var target = Path.Combine(folder, input.Name + ".txt");
        if (claim == "approved")
        {
            if (File.Exists(target))
            {
                return false;
            }
            var changed = await coreDb.ExecuteInWriteTransactionAsync(async (tx, token) =>
            {
                var reserved = await tx.ExecuteAsync("""
                    INSERT OR IGNORE INTO export_receipts(ticket,account_id,app_id,task_id,target)
                    VALUES($id,$actor,$app,$task,$target)
                    """, p =>
                {
                    p.AddWithValue("$id", ticket);
                    p.AddWithValue("$actor", actor);
                    p.AddWithValue("$app", input.AppId);
                    p.AddWithValue("$task", input.TaskId);
                    p.AddWithValue("$target", input.Name);
                }, token);
                if (reserved == 0)
                {
                    return 0;
                }
                var claimed = await tx.ExecuteAsync("""
                    UPDATE governance_consent_tickets SET status='executing'
                    WHERE id=$id AND status='approved' AND operation_digest=$digest AND expires_at_ms>$now
                      AND EXISTS(SELECT 1 FROM installed_apps i JOIN app_capability_grants g ON g.app_id=i.app_id
                        JOIN accounts a ON a.id=$actor AND a.status='active'
                        WHERE i.app_id=$app AND i.active_version=$version AND i.enabled=1 AND g.capability='workspace.rw'
                          AND (a.is_admin=1 OR EXISTS(SELECT 1 FROM user_app_grants WHERE account_id=a.id AND app_id=i.app_id)))
                    """, p =>
                {
                    p.AddWithValue("$id", ticket);
                    p.AddWithValue("$digest", digest);
                    p.AddWithValue("$actor", actor);
                    p.AddWithValue("$now", _utcNow().ToUnixTimeMilliseconds());
                    p.AddWithValue("$app", input.AppId);
                    p.AddWithValue("$version", input.Version);
                }, token);
                if (claimed == 0)
                {
                    await tx.ExecuteAsync("DELETE FROM export_receipts WHERE ticket=$id",
                        p => p.AddWithValue("$id", ticket), token);
                }
                return claimed;
            }, ct);
            if (changed == 0)
            {
                return false;
            }
            if (authorizeCost is not null && !await authorizeCost(ct))
            {
                return false;
            }
            Directory.CreateDirectory(folder);
            var temp = Path.Combine(folder, $".{ticket}.pending");
            try
            {
                await File.WriteAllBytesAsync(temp, Encoding.UTF8.GetBytes(input.Content), ct);
                if (await coreDb.QueryScalarInt64Async("""
                    SELECT COUNT(*) FROM governance_consent_tickets t JOIN export_receipts r ON r.ticket=t.id
                    JOIN installed_apps i ON i.app_id=r.app_id JOIN accounts a ON a.id=r.account_id
                    WHERE t.id=$id AND t.status='executing' AND t.expires_at_ms>$now AND a.status='active'
                      AND i.enabled=1 AND i.active_version=$version
                      AND EXISTS(SELECT 1 FROM app_capability_grants WHERE app_id=i.app_id AND capability='workspace.rw')
                      AND (a.is_admin=1 OR EXISTS(SELECT 1 FROM user_app_grants WHERE account_id=a.id AND app_id=i.app_id))
                    """, p =>
                {
                    p.AddWithValue("$id", ticket);
                    p.AddWithValue("$now", _utcNow().ToUnixTimeMilliseconds());
                    p.AddWithValue("$version", input.Version);
                }, ct) != 1)
                {
                    return false;
                }
                File.Move(temp, target, overwrite: false);
            }
            catch (IOException)
            {
                return false;
            }
            finally
            {
                File.Delete(temp);
            }
        }
        else
        {
            // 过期后只允许比对已认领结果, 不再调用计费委托或写入文件
            var info = new FileInfo(target);
            var expected = Encoding.UTF8.GetBytes(input.Content);
            if (!info.Exists || info.LinkTarget is not null || info.Length != expected.Length ||
                !(await File.ReadAllBytesAsync(target, ct)).AsSpan().SequenceEqual(expected))
            {
                return false;
            }
        }

        var recorded = await coreDb.ExecuteWriteAsync("""
            UPDATE governance_consent_tickets SET status='executed' WHERE id=$id AND status='executing'
            """, p => p.AddWithValue("$id", ticket), CancellationToken.None);
        if (recorded == 1)
        {
            await auditStore.RecordAsync("governance", "governance.export.executed", input.AppId, actor,
                ticket.ToString(CultureInfo.InvariantCulture), "success", digest, "local", ct: CancellationToken.None);
        }
        return recorded == 1;
    }
}
