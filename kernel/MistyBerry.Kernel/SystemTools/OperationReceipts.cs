using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.SystemTools;

/// <summary>
/// 表示无法由待执行方重新解释的申请参数
/// </summary>
/// <param name="Actor">前台账号</param>
/// <param name="App">申请应用</param>
/// <param name="Version">已安装版本</param>
/// <param name="Batch">来源任务标识</param>
/// <param name="Id">客户端持久操作号</param>
/// <param name="Kind">有明确执行语义的操作</param>
/// <param name="Target">目标版本或不含查询的代理地址</param>
/// <param name="Input">规范参数摘要</param>
/// <param name="Cost">最高允许费用, 单位为百万分之一</param>
/// <param name="Ttl">授权有效秒数</param>
internal sealed record OperationIntent(long Actor, string App, string Version, string Batch, string Id, string Kind,
    string Target, string Input, long Cost, int Ttl)
{
    /// <summary>
    /// 校验申请并构造顺序固定的审批摘要
    /// </summary>
    /// <returns>绑定所有执行要素的摘要</returns>
    internal string Digest()
    {
        if (Actor <= 0 || App.Length is 0 or > 80 || Version.Length is 0 or > 128 || Batch.Length is 0 or > 128 ||
            Id.Length != 32 || !Id.All(char.IsAsciiHexDigitLower) || Input.Length != 64 || !Input.All(char.IsAsciiHexDigitLower) ||
            Target.Length is 0 or > 2048 || Target.Any(char.IsControl) || Ttl is < 30 or > 3600 || Cost is < 0 or > 1000000000 ||
            Kind is not ("proxy.write" or "package.install" or "package.upgrade" or "files.move" or "files.delete" or
                "media.writeback" or "media.share" or "model.install" or "index.switch" or "service.configure" or "ai.paid" or
                "browser.sensitive") ||
            (Kind != "ai.paid" && Cost != 0))
        {
            throw new ArgumentException();
        }
        if (Kind == "proxy.write")
        {
            var pair = Target.Split(' ', 2);
            if (pair.Length != 2 || pair[0] is not ("PUT" or "POST" or "PATCH" or "DELETE") ||
                !Uri.TryCreate(pair[1], UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
                uri.UserInfo.Length != 0 || uri.GetLeftPart(UriPartial.Path) != pair[1])
            {
                throw new ArgumentException();
            }
        }
        var fields = new JsonArray("governance/v1", Actor, App, Version, Batch, Id, Kind, Target, Input, Cost, Ttl);
        return "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(fields.ToJsonString())));
    }
}

/// <summary>
/// 在现有人工审批记录上绑定持久化操作号与可恢复执行凭证
/// </summary>
internal sealed partial class GovernanceService
{
    /// <summary>
    /// 对同一账号和应用的同一操作只生成一份人工审批申请
    /// </summary>
    /// <param name="intent">已验证的申请</param>
    /// <param name="ct">取消信号</param>
    /// <returns>人工审批编号</returns>
    internal async Task<long> RequestOperationAsync(OperationIntent intent, CancellationToken ct)
    {
        var digest = intent.Digest();
        var now = _utcNow().ToUnixTimeMilliseconds();
        var ticket = await coreDb.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var current = await tx.QuerySingleOrDefaultAsync("""
                SELECT o.ticket,t.operation_digest FROM governed_operations o JOIN governance_consent_tickets t ON t.id=o.ticket
                WHERE o.actor=$actor AND o.app=$app AND o.operation_id=$id
                """, r => new { Ticket = r.GetInt64(0), Digest = r.GetString(1) }, p =>
            {
                p.AddWithValue("$actor", intent.Actor);
                p.AddWithValue("$app", intent.App);
                p.AddWithValue("$id", intent.Id);
            }, token);
            if (current is not null)
            {
                return current.Digest == digest ? current.Ticket : throw new UnauthorizedAccessException();
            }
            var id = SnowflakeId.NewId();
            var created = await tx.ExecuteAsync("""
                INSERT INTO governance_consent_tickets(id,operation_kind,operation_digest,title,reason,requested_by_account_id,
                    requested_by_username,status,created_at_ms,expires_at_ms)
                SELECT $ticket,$kind,$digest,$title,$reason,a.id,a.username,'pending',$now,$expires
                FROM accounts a JOIN installed_apps i ON i.app_id=$app
                WHERE a.id=$actor AND a.status='active' AND i.enabled=1 AND i.active_version=$version
                AND (a.is_admin OR EXISTS(SELECT 1 FROM user_app_grants WHERE app_id=$app AND account_id=a.id))
                """, p =>
            {
                p.AddWithValue("$ticket", id);
                p.AddWithValue("$actor", intent.Actor);
                p.AddWithValue("$app", intent.App);
                p.AddWithValue("$version", intent.Version);
                p.AddWithValue("$kind", intent.Kind);
                p.AddWithValue("$digest", digest);
                p.AddWithValue("$title", $"{intent.App} {intent.Version} · {intent.Kind}");
                p.AddWithValue("$reason", $"{intent.Target} · 费用上限 {intent.Cost} 微单位 · {intent.Input} · {intent.Id}");
                p.AddWithValue("$now", now);
                p.AddWithValue("$expires", now + 1000L * intent.Ttl);
            }, token);
            if (created != 1)
            {
                throw new UnauthorizedAccessException();
            }
            await tx.ExecuteAsync("""
                INSERT INTO governed_operations(ticket,actor,app,version,operation_id,batch,target_version,input_digest,cost_micros,ttl)
                VALUES($ticket,$actor,$app,$version,$id,$batch,$target,$input,$cost,$ttl)
                """, p =>
            {
                p.AddWithValue("$ticket", id);
                p.AddWithValue("$actor", intent.Actor);
                p.AddWithValue("$app", intent.App);
                p.AddWithValue("$version", intent.Version);
                p.AddWithValue("$id", intent.Id);
                p.AddWithValue("$batch", intent.Batch);
                p.AddWithValue("$target", intent.Target);
                p.AddWithValue("$input", intent.Input);
                p.AddWithValue("$cost", intent.Cost);
                p.AddWithValue("$ttl", intent.Ttl);
            }, token);
            return id;
        }, ct);
        await FlushOperationsAsync(ct);
        return ticket;
    }

    /// <summary>
    /// 从本账号和应用绑定的审批单读取不可替换的原始请求
    /// </summary>
    /// <param name="actor">账号</param>
    /// <param name="app">调用应用</param>
    /// <param name="id">操作号</param>
    /// <param name="ct">取消信号</param>
    /// <returns>申请内容</returns>
    internal async Task<OperationIntent> FindOperationAsync(long actor, string app, string id, CancellationToken ct) =>
        await coreDb.QuerySingleOrDefaultAsync("""
            SELECT o.version,o.batch,t.operation_kind,o.target_version,o.input_digest,o.cost_micros,o.ttl
            FROM governed_operations o JOIN governance_consent_tickets t ON t.id=o.ticket
            WHERE o.actor=$actor AND o.app=$app AND o.operation_id=$id
            """, r => new OperationIntent(actor, app, r.GetString(0), r.GetString(1), id, r.GetString(2),
                r.GetString(3), r.GetString(4), r.GetInt64(5), r.GetInt32(6)), p =>
        {
            p.AddWithValue("$actor", actor);
            p.AddWithValue("$app", app);
            p.AddWithValue("$id", id);
        }, ct) ?? throw new UnauthorizedAccessException();

    /// <summary>
    /// 使用不可重放的审批条件认领, 外发前再次核实能力
    /// </summary>
    /// <param name="intent">当前实际执行参数</param>
    /// <param name="ct">取消信号</param>
    /// <returns>认领成功的审批号</returns>
    internal async Task<long> ClaimOperationAsync(OperationIntent intent, CancellationToken ct)
    {
        var digest = intent.Digest();
        var ticket = await coreDb.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var now = _utcNow().ToUnixTimeMilliseconds();
            var id = await tx.QuerySingleOrDefaultAsync("""
                SELECT t.id FROM governance_consent_tickets t JOIN governed_operations o ON o.ticket=t.id
                JOIN accounts a ON a.id=o.actor JOIN installed_apps i ON i.app_id=o.app
                WHERE t.operation_digest=$digest AND t.status='approved' AND t.expires_at_ms>$now AND o.dispatched_at IS NULL
                  AND a.status='active' AND i.enabled=1 AND i.active_version=o.version
                  AND (a.is_admin OR EXISTS(SELECT 1 FROM user_app_grants WHERE app_id=o.app AND account_id=a.id))
                  AND (t.operation_kind!='proxy.write' OR (SELECT count(DISTINCT capability) FROM app_capability_grants
                    WHERE app_id=o.app AND capability IN ('mcp.write','secrets.proxy'))=2)
                """, r => r.GetInt64(0), p =>
            {
                p.AddWithValue("$digest", digest);
                p.AddWithValue("$now", now);
            }, token);
            if (id == 0)
            {
                throw new UnauthorizedAccessException();
            }
            await tx.ExecuteAsync("""
                UPDATE governed_operations SET dispatched_at=$now WHERE ticket=$id;
                UPDATE governance_consent_tickets SET status='executing' WHERE id=$id AND status='approved';
                """, p =>
            {
                p.AddWithValue("$now", now);
                p.AddWithValue("$id", id);
            }, token);
            return id;
        }, ct);
        return ticket;
    }

    /// <summary>
    /// 在状态和费用上应用原子条件, 未知结果只能核对不能重发
    /// </summary>
    /// <param name="ticket">已核验的内部审批编号</param>
    /// <param name="from">操作前状态</param>
    /// <param name="to">目标状态</param>
    /// <param name="settled">已核实的费用</param>
    /// <param name="ct">取消信号</param>
    /// <returns>本次是否成功变更</returns>
    internal async Task<bool> AdvanceOperationAsync(long ticket, string from, string to, long? settled, CancellationToken ct)
    {
        if ((from, to) is not (("executing", "executed" or "failed" or "unknown") or
            ("unknown", "manual" or "executed" or "failed") or ("manual", "executed" or "failed") or
            ("executed", "compensating") or ("compensating", "reverted" or "compensation_failed") or
            ("compensation_failed", "manual" or "reverted")) ||
            settled is < 0 || (settled.HasValue && to != "executed"))
        {
            throw new ArgumentException();
        }
        var updated = await coreDb.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var changed = await tx.ExecuteAsync("""
                UPDATE governance_consent_tickets SET status=$to
                WHERE id=$ticket AND status=$from AND EXISTS(SELECT 1 FROM governed_operations o WHERE o.ticket=$ticket
                AND ($amount IS NULL OR (o.settled_micros IS NULL AND $amount<=o.cost_micros))
                AND ($to!='executed' OR operation_kind!='ai.paid' OR $amount IS NOT NULL)
                AND ($to!='compensating' OR operation_kind NOT IN ('proxy.write','ai.paid')))
                """, p =>
            {
                p.AddWithValue("$ticket", ticket);
                p.AddWithValue("$from", from);
                p.AddWithValue("$to", to);
                p.AddWithValue("$amount", (object?)settled ?? DBNull.Value);
            }, token);
            if (changed == 1 && settled.HasValue)
            {
                await tx.ExecuteAsync("UPDATE governed_operations SET settled_micros=$amount WHERE ticket=$ticket", p =>
                {
                    p.AddWithValue("$amount", settled.Value);
                    p.AddWithValue("$ticket", ticket);
                }, token);
            }
            return changed == 1;
        }, ct);
        await FlushOperationsAsync(ct);
        return updated;
    }

    /// <summary>
    /// 已失联的外发操作只能由管理员凭外部回执核对, 不再产生网络调用
    /// </summary>
    /// <param name="ticket">原审批编号</param>
    /// <param name="reviewer">已提权且在场的管理员</param>
    /// <param name="proof">经人工核对的独立回执摘要</param>
    /// <param name="executed">是否确认操作已经发生</param>
    /// <param name="ct">取消信号</param>
    /// <returns>是否首次成功核对</returns>
    internal async Task<bool> ResolveProxyAsync(long ticket, long reviewer, string proof, bool executed, CancellationToken ct)
    {
        if (proof.Length != 64 || !proof.All(char.IsAsciiHexDigitLower))
        {
            throw new ArgumentException();
        }
        var resolved = await coreDb.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var inserted = await tx.ExecuteAsync("""
                INSERT OR IGNORE INTO operation_resolutions(ticket,reviewer,proof_digest,decided_at_ms)
                SELECT o.ticket,a.id,$proof,$now FROM governed_operations o
                JOIN governance_consent_tickets t ON t.id=o.ticket JOIN accounts a ON a.id=$admin
                WHERE o.ticket=$ticket AND o.dispatched_at IS NOT NULL AND t.operation_kind='proxy.write'
                  AND a.is_admin=1 AND a.status='active' AND (t.status='unknown' OR
                    (t.status='executing' AND t.expires_at_ms<=$now))
                """, p =>
            {
                p.AddWithValue("$ticket", ticket);
                p.AddWithValue("$admin", reviewer);
                p.AddWithValue("$proof", proof);
                p.AddWithValue("$now", _utcNow().ToUnixTimeMilliseconds());
            }, token);
            if (inserted != 1)
            {
                return false;
            }
            await tx.ExecuteAsync("UPDATE governance_consent_tickets SET status=$state WHERE id=$ticket", p =>
            {
                p.AddWithValue("$state", executed ? "executed" : "failed");
                p.AddWithValue("$ticket", ticket);
            }, token);
            return true;
        }, ct);
        await FlushOperationsAsync(ct);
        return resolved;
    }

    /// <summary>
    /// 过期只改变未执行的授权, 已派发任务转入对账且不重新进入队列
    /// </summary>
    /// <param name="actor">所属账号</param>
    /// <param name="app">申请应用</param>
    /// <param name="id">业务操作号</param>
    /// <param name="journal">包含状态变迁</param>
    /// <param name="ct">取消信号</param>
    /// <returns>不含请求正文或目标地址的最小回执</returns>
    internal async Task<JsonObject> OperationReceiptAsync(long actor, string app, string id, bool journal, CancellationToken ct)
    {
        var intent = await FindOperationAsync(actor, app, id, ct);
        var digest = intent.Digest();
        await coreDb.ExecuteWriteAsync("""
            UPDATE governance_consent_tickets SET status=CASE status WHEN 'executing' THEN 'unknown' ELSE 'expired' END
            WHERE operation_digest=$digest AND status IN ('pending','approved','executing') AND expires_at_ms<=$now
            AND id IN (SELECT ticket FROM governed_operations)
            """, p =>
        {
            p.AddWithValue("$digest", digest);
            p.AddWithValue("$now", _utcNow().ToUnixTimeMilliseconds());
        }, ct);
        await FlushOperationsAsync(ct);
        var receipt = await coreDb.QuerySingleOrDefaultAsync("""
            SELECT t.id,t.status,t.expires_at_ms,o.settled_micros,o.dispatched_at
            FROM governance_consent_tickets t JOIN governed_operations o ON o.ticket=t.id
            WHERE t.operation_digest=$digest AND o.actor=$actor AND o.app=$app AND o.operation_id=$id
            """, r => new JsonObject
        {
            ["operationId"] = id, ["consentId"] = r.GetInt64(0).ToString(CultureInfo.InvariantCulture),
            ["operationKind"] = intent.Kind, ["status"] = r.GetString(1), ["expiresAtMs"] = r.GetInt64(2),
            ["costMicros"] = intent.Cost, ["settledMicros"] = r.IsNull(3) ? null : r.GetInt64(3),
            ["dispatchedAtMs"] = r.IsNull(4) ? null : r.GetInt64(4)
        }, p =>
        {
            p.AddWithValue("$digest", digest);
            p.AddWithValue("$actor", actor);
            p.AddWithValue("$app", app);
            p.AddWithValue("$id", id);
        }, ct) ?? throw new UnauthorizedAccessException();
        if (journal)
        {
            var changes = await coreDb.QueryListAsync("""
                SELECT state,at_ms,recorded FROM operation_journal WHERE ticket=$ticket ORDER BY seq LIMIT 64
                """, r => new JsonObject
            {
                ["status"] = r.GetString(0), ["atMs"] = r.GetInt64(1), ["recorded"] = r.GetBoolean(2)
            }, p => p.AddWithValue("$ticket", SnowflakeId.Parse(receipt["consentId"]!.ToString())), ct);
            receipt["events"] = new JsonArray([.. changes]);
        }
        return receipt;
    }

    /// <summary>
    /// 串行补记未送达审计库的状态事件, 中断后使用稳定序号核对
    /// </summary>
    private static readonly SemaphoreSlim JournalGate = new(1, 1);

    /// <summary>
    /// 将本地状态日志限量同步到滚动审计库
    /// </summary>
    /// <param name="ct">取消信号</param>
    /// <returns>同步任务</returns>
    internal async Task FlushOperationsAsync(CancellationToken ct)
    {
        await JournalGate.WaitAsync(ct);
        try
        {
            var pending = await coreDb.QueryListAsync("""
                SELECT j.seq,o.actor,o.app,o.operation_id,t.operation_kind,j.state,j.ticket,
                    (SELECT reviewer FROM operation_resolutions WHERE ticket=j.ticket AND j.state IN ('executed','failed'))
                FROM operation_journal j
                JOIN governed_operations o ON o.ticket=j.ticket JOIN governance_consent_tickets t ON t.id=o.ticket
                WHERE j.recorded=0 ORDER BY j.seq LIMIT 64
                """, r => (Sequence: r.GetInt64(0), Actor: r.GetInt64(1), App: r.GetString(2), Id: r.GetString(3),
                Kind: r.GetString(4), State: r.GetString(5), Ticket: r.GetInt64(6), Reviewer: r.IsNull(7) ? 0 : r.GetInt64(7)), null, ct);
            foreach (var row in pending)
            {
                await auditStore.RecordAsync("governance", "operation." + row.State, "app:" + row.App, row.Actor, row.Id,
                    row.State, $"event={row.Sequence} ticket={row.Ticket} kind={row.Kind} reviewer={row.Reviewer}", "local", ct: ct);
                await coreDb.ExecuteWriteAsync("UPDATE operation_journal SET recorded=1 WHERE seq=$seq",
                    p => p.AddWithValue("$seq", row.Sequence), ct);
            }
        }
        finally
        {
            JournalGate.Release();
        }
    }
}
