using MistyBerry.HostBridge;
using MistyBerry.Kernel.SystemTools;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 对已激活的软件核验版本和配套数据, 只回退未被再次编辑的目标
/// </summary>
public sealed partial class MbpkgPackageInstaller
{
    /// <summary>
    /// 依据与激活同事务提交的凭证对账, 不重新投递未知结果
    /// </summary>
    /// <param name="service">治理服务</param>
    /// <param name="ticket">已核对当前账号与软件中心的审批号</param>
    /// <param name="status">原有收据状态</param>
    /// <param name="undo">是否显式请求补偿</param>
    /// <param name="ct">取消信号</param>
    /// <returns>核验或恢复任务</returns>
    internal async Task ReconcilePackageAsync(GovernanceService service, long ticket, string status, bool undo, CancellationToken ct)
    {
        var row = await _coreDb.QuerySingleOrDefaultAsync("""
            SELECT app_id,active_version,revision,previous_version,previous_grants,previous_code,active_code,data_digest,reverted,activated
            FROM package_recovery WHERE ticket=$ticket
            """, r => new
        {
            App = r.GetString(0), Active = r.GetString(1), Revision = r.GetInt64(2), Prior = r.GetNullableString(3),
            Grants = r.GetString(4), PreviousCode = r.GetString(5), ActiveCode = r.GetString(6), Data = r.GetString(7),
            Reverted = r.GetBoolean(8), Activated = r.GetBoolean(9)
        }, p => p.AddWithValue("$ticket", ticket), ct);
        if (!undo)
        {
            // 核对和执行持有同一变更锁。锁已移交且无激活记录即未提交版本切换。
            if (status is "executing" or "unknown")
            {
                if (row is { Activated: false })
                {
                    if (status == "executing")
                    {
                        await service.AdvanceOperationAsync(ticket, status, "unknown", null, ct);
                    }
                    var clean = await RecoverStagingAsync(ticket, row.App, row.Active, row.ActiveCode, row.Revision, ct);
                    await service.AdvanceOperationAsync(ticket, "unknown", clean ? "failed" : "manual", null, ct);
                }
                else
                {
                    await service.AdvanceOperationAsync(ticket, status, row == null ? "failed" : "executed", null, ct);
                }
            }
            else if (status is "compensating" or "compensation_failed")
            {
                if (row?.Reverted == true)
                {
                    await service.AdvanceOperationAsync(ticket, status, "reverted", null, ct);
                }
                else
                {
                    await RequireManualAsync(service, ticket, status);
                }
            }
            return;
        }
        if (status == "reverted" && row?.Reverted == true)
        {
            return;
        }
        if (row == null || !row.Activated || row.Reverted || !ValidCatalogId(row.App) || !ValidPackageVersion(row.Active) ||
            row.Prior != null && !ValidPackageVersion(row.Prior) ||
            !await service.AdvanceOperationAsync(ticket, "executed", "compensating", null, ct))
        {
            throw new UnauthorizedAccessException();
        }
        var committed = false;
        try
        {
            using var hold = await _supervisor.HoldStoppedAsync(row.App, ct);
            var current = Path.Combine(_options.AppDataRootDirectory, row.App);
            var backup = BackupPath(ticket);
            if (row.ActiveCode != await PackageCodeAsync(row.App, row.Active, ct) ||
                row.Prior != null && row.PreviousCode != await PackageCodeAsync(row.App, row.Prior, ct) ||
                row.Data != await PackageSnapshot.DigestAsync(backup, null, ct) ||
                row.Data != await PackageSnapshot.DigestAsync(current, null, ct))
            {
                throw new UnauthorizedAccessException();
            }
            await _coreDb.ExecuteInWriteTransactionAsync(async (tx, token) =>
            {
                var changed = await tx.ExecuteAsync("""
                    UPDATE package_recovery SET reverted=1 WHERE ticket=$ticket AND reverted=0
                    AND EXISTS(SELECT 1 FROM installed_apps i JOIN trusted_publishers k ON k.key_id=i.publisher_key_id
                      WHERE i.app_id=$app AND i.updated_at_ms=$revision AND i.active_version=$active AND i.is_system=0 AND i.enabled=1)
                    AND EXISTS(SELECT 1 FROM governed_operations o JOIN accounts a ON a.id=o.actor
                      JOIN installed_apps s ON s.app_id=o.app AND s.active_version=o.version
                      JOIN governance_consent_tickets t ON t.id=o.ticket
                      WHERE o.ticket=$ticket AND a.status='active' AND a.is_admin=1 AND s.enabled=1 AND t.status='compensating')
                    AND NOT EXISTS(SELECT 1 FROM source_grants WHERE app_id=$app)
                    AND NOT EXISTS(SELECT 1 FROM source_collections WHERE app_id=$app)
                    AND (previous_version IS NOT NULL OR (
                      NOT EXISTS(SELECT 1 FROM user_app_grants WHERE app_id=$app)
                      AND NOT EXISTS(SELECT 1 FROM desktop_storage WHERE app_id=$app)))
                    """, p =>
                {
                    p.AddWithValue("$ticket", ticket);
                    p.AddWithValue("$app", row.App);
                    p.AddWithValue("$revision", row.Revision);
                    p.AddWithValue("$active", row.Active);
                }, token);
                if (changed != 1)
                {
                    throw new UnauthorizedAccessException();
                }
                if (row.Prior == null)
                {
                    await tx.ExecuteAsync("DELETE FROM installed_apps WHERE app_id=$app", p => p.AddWithValue("$app", row.App), token);
                }
                else
                {
                    var restored = await tx.ExecuteAsync("""
                        UPDATE installed_apps SET name=v.manifest_json->>'name',manifest_json=v.manifest_json,
                            active_version=v.version,has_backend=v.private_server_dir IS NOT NULL,
                            updated_at_ms=max(updated_at_ms+1,CAST(unixepoch('subsec')*1000 AS INTEGER))
                        FROM app_versions v WHERE installed_apps.app_id=$app AND v.app_id=$app AND v.version=$prior
                          AND v.manifest_json->>'id'=$app AND v.manifest_json->>'version'=$prior
                        """, p =>
                    {
                        p.AddWithValue("$app", row.App);
                        p.AddWithValue("$prior", row.Prior);
                    }, token);
                    if (restored != 1)
                    {
                        throw new UnauthorizedAccessException();
                    }
                    await tx.ExecuteAsync("""
                        DELETE FROM app_versions WHERE app_id=$app AND version=$active;
                        DELETE FROM app_capability_grants WHERE app_id=$app;
                        INSERT INTO app_capability_grants(app_id,capability,approved_by,approved_at_ms)
                        SELECT $app,value->>0,value->>1,value->>2 FROM json_each($grants)
                        """, p =>
                    {
                        p.AddWithValue("$app", row.App);
                        p.AddWithValue("$active", row.Active);
                        p.AddWithValue("$grants", row.Grants);
                    }, token);
                }

                // 只有两棵树已验证为一致时才允许交换, 即使提交中断也不丢失任何用户变更。
                if (row.Data != "-")
                {
                    PackageSnapshot.Exchange(current, backup);
                }
            }, ct);
            committed = true;
            QuarantineCode(ticket, row.App, row.Active);
        }
        finally
        {
            if (committed)
            {
                await service.AdvanceOperationAsync(ticket, "compensating", "reverted", null, CancellationToken.None);
            }
            else
            {
                await RequireManualAsync(service, ticket, "compensating");
            }
        }
    }

    /// <summary>
    /// 只隔离未激活且内容仍与解包后相同的版本, 保留原活动程序不变
    /// </summary>
    /// <param name="ticket">审批号</param>
    /// <param name="app">软件标识</param>
    /// <param name="version">未生效的版本</param>
    /// <param name="expected">解包完成后的摘要</param>
    /// <param name="revision">原安装记录时间戳</param>
    /// <param name="ct">取消信号</param>
    /// <returns>未遗留待核验的新程序时为真</returns>
    private async Task<bool> RecoverStagingAsync(long ticket, string app, string version, string expected, long revision, CancellationToken ct)
    {
        if (!ValidCatalogId(app) || !ValidPackageVersion(version) ||
            await _coreDb.QueryScalarInt64Async("""
                SELECT EXISTS(SELECT 1 FROM app_versions WHERE app_id=$app AND version=$version)
                    OR COALESCE((SELECT updated_at_ms FROM installed_apps WHERE app_id=$app),0)<>$revision
                """, p =>
            {
                p.AddWithValue("$app", app);
                p.AddWithValue("$version", version);
                p.AddWithValue("$revision", revision);
            }, ct) != 0)
        {
            return false;
        }
        try
        {
            var actual = await PackageCodeAsync(app, version, ct);
            if (actual == "-:-")
            {
                return true;
            }
            if (actual != expected)
            {
                return false;
            }
            QuarantineCode(ticket, app, version);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HostBridgeException)
        {
            return false;
        }
    }

    /// <summary>
    /// 已退出活动版本的程序只能移入原操作恢复目录, 不递归删除
    /// </summary>
    /// <param name="ticket">审批号</param>
    /// <param name="app">软件标识</param>
    /// <param name="version">待隔离版本</param>
    private void QuarantineCode(long ticket, string app, string version)
    {
        var root = Path.GetDirectoryName(BackupPath(ticket))!;
        foreach (var (parent, name) in new[] { (_options.PublicPackagesDirectory, "web"), (_options.PrivateAppsDirectory, "server") })
        {
            var path = Path.Combine(parent, app, version);
            if (Directory.Exists(path))
            {
                Directory.Move(path, Path.Combine(root, name));
            }
        }
    }

    /// <summary>
    /// 保留补偿失败事件, 转交人工处理并停止自动重试
    /// </summary>
    /// <param name="service">治理服务</param>
    /// <param name="ticket">审批号</param>
    /// <param name="status">当前恢复状态</param>
    /// <returns>记录任务</returns>
    private static async Task RequireManualAsync(GovernanceService service, long ticket, string status)
    {
        if (status == "compensating")
        {
            await service.AdvanceOperationAsync(ticket, status, "compensation_failed", null, CancellationToken.None);
        }
        await service.AdvanceOperationAsync(ticket, "compensation_failed", "manual", null, CancellationToken.None);
    }
}
