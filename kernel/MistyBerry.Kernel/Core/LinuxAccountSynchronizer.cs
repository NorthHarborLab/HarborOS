using System.Text.Json;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 将宿主机可登录 Linux 用户与用户组同步到核心数据库并执行首个超级管理员选举
/// </summary>
internal static class LinuxAccountSynchronizer
{
    /// <summary>
    /// 通过特权守护进程或本机 passwd 读取宿主机 Linux 用户列表
    /// </summary>
    /// <param name="hostBridge">宿主机桥接客户端</param>
    /// <param name="includeSystemAccounts">是否包含不可交互登录的系统账户</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>宿主机 Linux 用户记录数组</returns>
    internal static async Task<HostLinuxUserRecord[]> FetchHostUsersAsync(
        IMistyBerryHostBridge hostBridge,
        bool includeSystemAccounts,
        CancellationToken ct)
    {
        if (hostBridge.IsSocketPresent)
        {
            var payload = JsonSerializer.Serialize(
                new HostLinuxUsersQueryPayload(includeSystemAccounts),
                HostBridgeJsonContext.Default.HostLinuxUsersQueryPayload);
            return await hostBridge.InvokeAsync(
                "host.users.list",
                payload,
                HostBridgeJsonContext.Default.HostLinuxUserRecordArray,
                ct).ConfigureAwait(false);
        }

        return new LinuxPasswdReader().ReadUsers(includeSystemAccounts).ToArray();
    }

    /// <summary>
    /// 全量同步宿主机可登录 Linux 用户至 accounts 表并确保至少存在一名活跃 Linux 管理员
    /// </summary>
    /// <param name="db">核心 SQLite 数据库</param>
    /// <param name="hostBridge">宿主机桥接客户端</param>
    /// <param name="preferredAdmin">可选优先选举的管理员用户名</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>同步统计摘要</returns>
    internal static async Task<LinuxUserSyncResponse> SyncAllAsync(
        SqliteDatabase db,
        IMistyBerryHostBridge hostBridge,
        string? preferredAdmin,
        CancellationToken ct)
    {
        var all = await FetchHostUsersAsync(hostBridge, includeSystemAccounts: false, ct).ConfigureAwait(false);
        var eligible = all
            .Where(static u => u.IsLoginCapable && LinuxPasswdReader.IsLoginCapableAccount(u.Uid, u.Shell))
            .OrderBy(static u => u.Uid)
            .ThenBy(static u => u.Username, StringComparer.Ordinal)
            .ToArray();

        return await SyncRecordsAsync(db, eligible, preferredAdmin, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 在登录校验前按用户名增量同步单个宿主机可登录 Linux 用户
    /// </summary>
    /// <param name="db">核心 SQLite 数据库</param>
    /// <param name="hostBridge">宿主机桥接客户端</param>
    /// <param name="username">登录名</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>是否同步了匹配用户</returns>
    internal static async Task<bool> SyncSingleForLoginAsync(
        SqliteDatabase db,
        IMistyBerryHostBridge hostBridge,
        string? username,
        CancellationToken ct)
    {
        var trimmed = username?.Trim();
        if (!LinuxPasswdReader.IsValidLinuxUsername(trimmed))
        {
            return false;
        }

        var all = await FetchHostUsersAsync(hostBridge, includeSystemAccounts: false, ct).ConfigureAwait(false);
        var record = all.FirstOrDefault(u =>
            u.IsLoginCapable
            && LinuxPasswdReader.IsLoginCapableAccount(u.Uid, u.Shell)
            && string.Equals(u.Username, trimmed, StringComparison.Ordinal));
        if (record is null)
        {
            return false;
        }

        await SyncRecordsAsync(db, [record], preferredAdmin: null, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// 合并主组与附加组并序列化为 JSON 数组
    /// </summary>
    /// <param name="record">宿主机用户记录</param>
    /// <returns>用户组名称 JSON 字符串</returns>
    internal static string SerializeGroups(HostLinuxUserRecord record)
    {
        var groups = new List<string>();
        if (!string.IsNullOrWhiteSpace(record.PrimaryGroup))
        {
            groups.Add(record.PrimaryGroup.Trim());
        }

        foreach (var extra in record.SupplementaryGroups)
        {
            if (!string.IsNullOrWhiteSpace(extra) && !groups.Contains(extra.Trim(), StringComparer.Ordinal))
            {
                groups.Add(extra.Trim());
            }
        }

        var json = JsonSerializer.Serialize(groups.ToArray(), KernelJsonContext.Default.StringArray);
        return json.Length <= 2048 ? json : "[]";
    }

    /// <summary>
    /// 提取 GECOS 首段姓名作为初始显示名称
    /// </summary>
    /// <param name="gecos">原始 GECOS 字段</param>
    /// <param name="fallback">缺省回退用户名</param>
    /// <returns>显示名称</returns>
    internal static string ExtractDisplayName(string? gecos, string fallback)
    {
        if (string.IsNullOrWhiteSpace(gecos))
        {
            return fallback;
        }

        var comma = gecos.IndexOf(',', StringComparison.Ordinal);
        var segment = (comma >= 0 ? gecos[..comma] : gecos).Trim();
        return string.IsNullOrWhiteSpace(segment) ? fallback : segment;
    }

    /// <summary>
    /// 在写事务内合并指定用户记录并在缺失管理员时执行选举
    /// </summary>
    /// <param name="db">核心 SQLite 数据库</param>
    /// <param name="records">待同步用户记录集合</param>
    /// <param name="preferredAdmin">可选优先管理员用户名</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>同步统计摘要</returns>
    private static async Task<LinuxUserSyncResponse> SyncRecordsAsync(
        SqliteDatabase db,
        IReadOnlyList<HostLinuxUserRecord> records,
        string? preferredAdmin,
        CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var created = 0;
        var updated = 0;
        string? electedAdmin = null;

        await db.ExecuteInWriteTransactionAsync(async (tx, _) =>
        {
            var syncedRows = new List<(long Id, HostLinuxUserRecord Record, bool IsAdmin, bool AllowSudo, string Status)>();

            foreach (var record in records)
            {
                var groupsJson = SerializeGroups(record);
                var hasSudoGroup = record.Uid == 0
                    || record.SupplementaryGroups.Any(static g => string.Equals(g, "sudo", StringComparison.Ordinal) || string.Equals(g, "wheel", StringComparison.Ordinal));
                var gecosName = ExtractDisplayName(record.Gecos, record.Username);
                var home = string.IsNullOrWhiteSpace(record.HomeDirectory) ? "/" : record.HomeDirectory.Trim();
                var shell = string.IsNullOrWhiteSpace(record.Shell) ? "/bin/bash" : record.Shell.Trim();

                var match = await tx.QuerySingleOrDefaultAsync(
                    "SELECT id, display_name, is_admin, allow_sudo, status FROM accounts WHERE linux_uid=$uid",
                    row => (
                        Id: row.GetInt64(0),
                        DisplayName: row.GetString(1),
                        IsAdmin: row.GetBoolean(2),
                        AllowSudo: row.GetBoolean(3),
                        Status: row.GetString(4)),
                    p => p.AddWithValue("$uid", record.Uid),
                    ct).ConfigureAwait(false);
                if (match.Id == 0)
                {
                    match = await tx.QuerySingleOrDefaultAsync(
                        "SELECT id, display_name, is_admin, allow_sudo, status FROM accounts WHERE username=$username",
                        row => (
                            Id: row.GetInt64(0),
                            DisplayName: row.GetString(1),
                            IsAdmin: row.GetBoolean(2),
                            AllowSudo: row.GetBoolean(3),
                            Status: row.GetString(4)),
                        p => p.AddWithValue("$username", record.Username),
                        ct).ConfigureAwait(false);
                }

                if (match.Id == 0)
                {
                    var newId = SnowflakeId.NewId();
                    var status = record.IsLocked ? "disabled" : "active";
                    await tx.ExecuteAsync("""
                        INSERT INTO accounts(id,username,display_name,password_hash,linux_uid,linux_gid,home_directory,login_shell,linux_groups_json,is_admin,allow_sudo,status,created_at_ms,updated_at_ms,preferred_locale,time_zone_id)
                        VALUES($id,$username,$display,'',$uid,$gid,$home,$shell,$groups,0,$sudo,$status,$now,$now,'zh-CN','Asia/Shanghai')
                        """, p =>
                    {
                        p.AddWithValue("$id", newId);
                        p.AddWithValue("$username", record.Username);
                        p.AddWithValue("$display", gecosName);
                        p.AddWithValue("$uid", record.Uid);
                        p.AddWithValue("$gid", record.Gid);
                        p.AddWithValue("$home", home);
                        p.AddWithValue("$shell", shell);
                        p.AddWithValue("$groups", groupsJson);
                        p.AddWithValue("$sudo", hasSudoGroup);
                        p.AddWithValue("$status", status);
                        p.AddWithValue("$now", now);
                    }, ct).ConfigureAwait(false);
                    created++;
                    syncedRows.Add((newId, record, false, hasSudoGroup, status));
                }
                else
                {
                    var display = string.IsNullOrWhiteSpace(match.DisplayName) ? gecosName : match.DisplayName;
                    var status = record.IsLocked ? "disabled" : match.Status;
                    await tx.ExecuteAsync("""
                        UPDATE accounts SET username=$username,display_name=$display,password_hash='',
                            linux_uid=$uid,linux_gid=$gid,home_directory=$home,login_shell=$shell,
                            linux_groups_json=$groups,status=$status,updated_at_ms=$now
                        WHERE id=$id
                        """, p =>
                    {
                        p.AddWithValue("$id", match.Id);
                        p.AddWithValue("$username", record.Username);
                        p.AddWithValue("$display", display);
                        p.AddWithValue("$uid", record.Uid);
                        p.AddWithValue("$gid", record.Gid);
                        p.AddWithValue("$home", home);
                        p.AddWithValue("$shell", shell);
                        p.AddWithValue("$groups", groupsJson);
                        p.AddWithValue("$status", status);
                        p.AddWithValue("$now", now);
                    }, ct).ConfigureAwait(false);
                    updated++;
                    syncedRows.Add((match.Id, record, match.IsAdmin, match.AllowSudo, status));
                }
            }

            var activeAdminCount = await tx.QueryScalarInt64Async(
                "SELECT COUNT(*) FROM accounts WHERE linux_uid IS NOT NULL AND is_admin=1 AND status='active'",
                cancellationToken: ct).ConfigureAwait(false);
            if (activeAdminCount == 0 && syncedRows.Count > 0)
            {
                var chosen = PickFirstAdmin(syncedRows, preferredAdmin);
                await tx.ExecuteAsync(
                    "UPDATE accounts SET is_admin=1,allow_sudo=1,status='active',updated_at_ms=$now WHERE id=$id",
                    p =>
                    {
                        p.AddWithValue("$now", now);
                        p.AddWithValue("$id", chosen.Id);
                    }, ct).ConfigureAwait(false);
                electedAdmin = chosen.Record.Username;
            }

            return 0;
        }, ct).ConfigureAwait(false);

        return new LinuxUserSyncResponse(records.Count, created, updated, electedAdmin);
    }

    /// <summary>
    /// 按优先配置, 当前进程非 root 用户, 含 sudo 组普通用户, 最小 UID 普通用户顺序选举首个管理员
    /// </summary>
    /// <param name="candidates">已同步的宿主机用户候选列表</param>
    /// <param name="preferredAdmin">可选配置指定的管理员用户名</param>
    /// <returns>选中的候选用户项</returns>
    private static (long Id, HostLinuxUserRecord Record, bool IsAdmin, bool AllowSudo, string Status) PickFirstAdmin(
        IReadOnlyList<(long Id, HostLinuxUserRecord Record, bool IsAdmin, bool AllowSudo, string Status)> candidates,
        string? preferredAdmin)
    {
        if (!string.IsNullOrWhiteSpace(preferredAdmin))
        {
            var preferred = candidates.FirstOrDefault(c =>
                string.Equals(c.Record.Username, preferredAdmin.Trim(), StringComparison.Ordinal));
            if (preferred.Id != 0)
            {
                return preferred;
            }
        }

        var currentUid = LinuxPeerCredentials.GetCurrentEffectiveUid();
        if (currentUid > 0)
        {
            var processMatch = candidates.FirstOrDefault(c => c.Record.Uid == (int)currentUid);
            if (processMatch.Id != 0)
            {
                return processMatch;
            }
        }

        var sudoUser = candidates.FirstOrDefault(c =>
            c.Record.Uid >= 1000
            && !c.Record.IsLocked
            && c.Record.SupplementaryGroups.Any(static g => string.Equals(g, "sudo", StringComparison.Ordinal) || string.Equals(g, "wheel", StringComparison.Ordinal)));
        if (sudoUser.Id != 0)
        {
            return sudoUser;
        }

        var normalUnlocked = candidates.FirstOrDefault(c => c.Record.Uid >= 1000 && !c.Record.IsLocked);
        if (normalUnlocked.Id != 0)
        {
            return normalUnlocked;
        }

        var normalAny = candidates.FirstOrDefault(c => c.Record.Uid >= 1000);
        if (normalAny.Id != 0)
        {
            return normalAny;
        }

        return candidates[0];
    }
}
