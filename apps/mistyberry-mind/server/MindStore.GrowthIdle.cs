using System.Diagnostics;
using System.Globalization;
using MistyBerry.AppSdk;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 按当前委托和项目预算安排一次离线整理或故障演练
/// </summary>
internal sealed partial class MindStore
{
    /// <summary>
    /// 只允许消费用户已授权的批次, 先落预算再启动独立进程
    /// </summary>
    /// <param name="account">委托账号</param>
    /// <param name="client">仅持当前委托的客户端</param>
    /// <param name="lease">有效的受托令牌</param>
    /// <param name="ct">后台取消</param>
    /// <returns>本轮整理任务</returns>
    internal async Task GrowthIdleAsync(long account, IMistyBerryKernelSdkClient client, string lease, CancellationToken ct)
    {
        var generation = await _db.QueryScalarInt64Async("""
            SELECT coalesce(max(lease_generation),0) FROM mind_accounts WHERE account_id=$a
            AND (focus_end>$now OR EXISTS(SELECT 1 FROM mind_growth_scopes WHERE account_id=$a AND allowance>0));
            """, p =>
        {
            p.AddWithValue("$a", account);
            p.AddWithValue("$now", NowMs());
        }, ct);
        if (generation <= 0 || string.IsNullOrEmpty(lease))
        {
            return;
        }
        var presence = await client.GetDesktopPresenceAsync(lease, ct);
        if (NowMs() - presence.UpdatedAtMs is < 0 or > 90000)
        {
            return;
        }
        var idle = presence.State is "idle" or "locked" && presence.IdleSeconds >= 120;
        var pulse = idle ? await client.GetHostPulseAsync(ct) : null;
        var job = await CommitWithFenceAsync(async (tx, token) =>
        {
            var now = NowMs();
            if (!await CheckMemoryFenceAsync(tx, account, token) || now - presence.UpdatedAtMs is < 0 or > 90000)
            {
                return null;
            }
            var session = new GrowthSession(tx, account, "", now, token);
            if (await session.ScalarAsync("SELECT lease_generation FROM mind_accounts WHERE account_id=$a;") != generation)
            {
                return null;
            }
            await session.RunAsync("""
                UPDATE mind_accounts SET rest_until=MIN(focus_end,$until) WHERE account_id=$a AND focus_end>$now;
                """, ("$until", idle ? now + 90000 : 0));
            if (pulse is null || pulse.CpuUsagePercent is not (>= 0 and < 40) ||
                pulse.MemoryAvailableBytes < 268435456 || pulse.MaxThermalC > 70)
            {
                return null;
            }
            var project = await tx.QuerySingleOrDefaultAsync("""
                SELECT project_id FROM mind_growth_scopes WHERE account_id=$a AND allowance>0 AND last_run<=$now-60000
                AND (day<$now/86400000 OR (day=$now/86400000 AND used<MIN(allowance,MAX(1,(allowance+1)/2+credits))))
                ORDER BY last_run,project_id LIMIT 1;
                """, r => r.GetString(0), p =>
            {
                p.AddWithValue("$a", account);
                p.AddWithValue("$now", now);
            }, token);
            if (project is null)
            {
                return null;
            }
            session = new GrowthSession(tx, account, project, now, token);
            await session.RunAsync("UPDATE mind_growth_scopes SET last_run=$now WHERE account_id=$a AND project_id=$p;");
            var pending = await tx.QuerySingleOrDefaultAsync("""
                SELECT g.replay_id,g.scenario,r.samples,r.deadline_ms FROM mind_gym g
                JOIN mind_replays r USING(account_id,project_id,replay_id)
                JOIN mind_replay_sources s USING(account_id,project_id,memory_id)
                JOIN mind_memories m ON m.account_id=s.account_id AND m.memory_id=s.memory_id
                WHERE g.account_id=$a AND g.project_id=$p AND g.state='queued' AND m.locked=0
                    AND r.generation=s.auth_generation AND r.memory_version=s.version
                    AND (s.expires_at_ms IS NULL OR s.expires_at_ms>$now)
                ORDER BY g.updated_ms LIMIT 1;
                """, r => new GymJob(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt32(3), now),
                p =>
                {
                    p.AddWithValue("$a", account);
                    p.AddWithValue("$p", project);
                    p.AddWithValue("$now", now);
                }, token);
            if (pending is not null)
            {
                await session.RunAsync("UPDATE mind_gym SET state='running',updated_ms=$now WHERE account_id=$a AND replay_id=$id;",
                    ("$id", pending.Id));
            }
            else if (!await session.OrganizeAsync())
            {
                return null;
            }
            await session.RunAsync("""
                UPDATE mind_growth_scopes SET used=CASE WHEN day=$now/86400000 THEN used+1 ELSE 1 END,day=$now/86400000
                WHERE account_id=$a AND project_id=$p;
                UPDATE mind_accounts SET growth_rev=growth_rev+1 WHERE account_id=$a;
                """);
            await AdvanceMemoryFenceAsync(tx, account, token);
            return pending;
        }, ct);
        if (job is null)
        {
            return;
        }
        var result = await job.RunAsync(ct);
        await CommitWithFenceAsync(async (tx, token) =>
        {
            var session = new GrowthSession(tx, account, "", NowMs(), token);
            if (!await CheckMemoryFenceAsync(tx, account, token))
            {
                return 0;
            }
            return await session.RunAsync("""
                UPDATE mind_gym SET state=$result,updated_ms=$now WHERE account_id=$a AND replay_id=$id
                 AND state='running' AND updated_ms=$start AND EXISTS(
                  SELECT 1 FROM mind_growth_scopes WHERE account_id=$a AND project_id=mind_gym.project_id AND allowance>0);
                """, ("$result", result), ("$id", job.Id), ("$start", job.Start));
        }, ct);
    }
}

/// <summary>
/// 从检查点选择一条当前允许整理的资料, 所有建议都只保留动态引用
/// </summary>
internal sealed partial class GrowthSession
{
    /// <summary>
    /// 每批仅生成一条分类建议, 不覆盖用户事实或直接写入召回
    /// </summary>
    /// <returns>是否产生新建议</returns>
    internal async Task<bool> OrganizeAsync()
    {
        var id = MindStore.NewId("digest");
        var added = await RunAsync("""
            INSERT INTO mind_library(id,account_id,project_id,kind,title,body,source,source_version,created_ms)
            SELECT $id,$a,$p,'digest',CASE
                WHEN m.kind='preference' AND m.updated_at_ms<$now-2592000000 THEN 'aging'
                WHEN instr(m.content,'?') OR instr(m.content,'？') THEN 'question'
                WHEN m.purpose='journal' AND (instr(m.content,'故障') OR instr(lower(m.content),'incident')) THEN 'incident'
                ELSE 'fragment' END,'',m.memory_id,m.version,$now
            FROM mind_memories m JOIN mind_growth_scopes g USING(account_id,project_id)
            JOIN mind_accounts a USING(account_id)
            WHERE m.account_id=$a AND m.project_id=$p AND m.auth_generation=a.auth_generation AND m.locked=0
                AND m.dismissed_version IS NOT m.version AND m.status='active' AND m.sensitivity='normal' AND m.expires_at_ms IS NULL AND m.purpose IN ('chat','journal')
                AND NOT EXISTS(SELECT 1 FROM mind_library WHERE account_id=$a AND kind='digest' AND source=m.memory_id)
                AND NOT EXISTS(SELECT 1 FROM mind_memories WHERE conflict_with=m.memory_id AND account_id=$a)
                AND (SELECT count(*) FROM mind_library WHERE account_id=$a)<128
            ORDER BY m.rowid<=g.cursor,m.rowid LIMIT 1;
            """, ("$id", id));
        if (added != 1)
        {
            return false;
        }
        await RunAsync("""
            UPDATE mind_growth_scopes SET cursor=(SELECT m.rowid FROM mind_memories m JOIN mind_library l
             ON l.source=m.memory_id WHERE l.id=$id AND l.account_id=$a) WHERE account_id=$a AND project_id=$p;
            """, ("$id", id));
        return true;
    }
}

/// <summary>
/// 固定离线回归程序只接受通过上限校验的耗时数字与故障枚举
/// </summary>
/// <param name="Id">复盘编号</param>
/// <param name="Scenario">故障分类</param>
/// <param name="Samples">逗号分隔的批准样本</param>
/// <param name="Deadline">实测期限</param>
/// <param name="Start">领取时间</param>
internal sealed record GymJob(string Id, string Scenario, string Samples, int Deadline, long Start)
{
    /// <summary>
    /// 在临时文件系统中重放耗时, 验证超时和预算中断或实际数据库争锁后的回滚
    /// </summary>
    /// <param name="ct">服务取消</param>
    /// <returns>通过, 回归失败或隔离不可用</returns>
    internal async Task<string> RunAsync(CancellationToken ct)
    {
        const string script = """
            import sys,sqlite3,resource
            resource.setrlimit(resource.RLIMIT_CPU,(1,1))
            resource.setrlimit(resource.RLIMIT_AS,(67108864,67108864))
            mode,deadline,*samples=sys.argv[1:]
            db=sqlite3.connect('check.db',timeout=0)
            db.execute('create table events(ms integer)')
            db.executemany('insert into events values(?)',[(int(x),) for x in samples])
            db.commit()
            original=db.execute('select sum(ms) from events').fetchone()[0]
            db.execute('begin immediate')
            db.execute('delete from events')
            if mode=='lock':
                other=sqlite3.connect('check.db',timeout=0)
                try:
                    other.execute('begin immediate')
                    sys.exit(10)
                except sqlite3.OperationalError as e:
                    if e.sqlite_errorcode!=sqlite3.SQLITE_BUSY: sys.exit(10)
            else:
                remaining=int(deadline) if mode=='timeout' else original-1
                for item in samples:
                    if int(item)>remaining: break
                    remaining-=int(item)
                    db.execute('insert into events values(?)',(int(item),))
                else: sys.exit(11)
            db.rollback()
            if db.execute('select sum(ms) from events').fetchone()[0]!=original: sys.exit(10)
            """;
        var info = new ProcessStartInfo("/usr/bin/bwrap") { UseShellExecute = false, RedirectStandardError = true };
        info.Environment.Clear();
        foreach (var part in new[] { "--unshare-all", "--die-with-parent", "--new-session", "--cap-drop", "ALL",
            "--ro-bind", "/usr", "/usr", "--symlink", "usr/lib", "/lib", "--symlink", "usr/lib64", "/lib64",
            "--dev", "/dev", "--tmpfs", "/tmp", "--chdir", "/tmp", "--", "/usr/bin/python3", "-I", "-S", "-c", script, Scenario,
            Deadline.ToString(CultureInfo.InvariantCulture) })
        {
            info.ArgumentList.Add(part);
        }
        foreach (var sample in MindCompanionReplay.ParseSamples(Samples))
        {
            info.ArgumentList.Add(sample.ToString(CultureInfo.InvariantCulture));
        }
        using var child = new Process { StartInfo = info };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            child.Start();
            try
            {
                await child.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                child.Kill(entireProcessTree: true);
                ct.ThrowIfCancellationRequested();
                return "unavailable";
            }
            return child.ExitCode switch { 0 => "passed", 10 => "failed", 11 => "notReproduced", _ => "unavailable" };
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return "unavailable";
        }
    }
}
