using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.SystemTools;

/// <summary>
/// 描述月度审计 SHA-256 哈希链完整性校验结果
/// </summary>
/// <param name="Month">校验月份键</param>
/// <param name="IsValid">哈希链是否完整无篡改</param>
/// <param name="TotalCount">总记录数</param>
/// <param name="VerifiedCount">已校验通过的哈希链记录数</param>
/// <param name="LegacyUnchainedCount">迁移前历史未加链记录数</param>
/// <param name="HeadHash">当前链头哈希值</param>
/// <param name="BrokenAtEventId">首个损坏记录标识</param>
/// <param name="Error">错误代码说明</param>
public sealed record AuditChainVerificationResult(
    string Month,
    bool IsValid,
    int TotalCount,
    int VerifiedCount,
    int LegacyUnchainedCount,
    string? HeadHash,
    string? BrokenAtEventId,
    string? Error);

/// <summary>
/// 按事件世界时月份管理防篡改哈希链审计文件
/// </summary>
/// <param name="directory">系统数据库目录</param>
public sealed class RollingAuditStore(string directory) : IDisposable
{
    /// <summary>
    /// 哈希链创世前置摘要 (64 个零)
    /// </summary>
    internal const string GenesisHash = "0000000000000000000000000000000000000000000000000000000000000000";

    /// <summary>
    /// 常规审计事件类型标识
    /// </summary>
    internal const string EntryKindAudit = "audit";

    /// <summary>
    /// 不可变异议意见记录类型标识
    /// </summary>
    internal const string EntryKindDissentingOpinion = "dissenting_opinion";

    /// <summary>
    /// 不可变公约覆盖/应急放行记录类型标识
    /// </summary>
    internal const string EntryKindPactOverride = "pact_override";

    /// <summary>
    /// 允许写入的审计条目类型集合
    /// </summary>
    private static readonly HashSet<string> AllowedEntryKinds = new(StringComparer.Ordinal)
    {
        EntryKindAudit,
        EntryKindDissentingOpinion,
        EntryKindPactOverride
    };

    /// <summary>
    /// 已迁移的月份库
    /// </summary>
    private readonly Dictionary<string, SqliteDatabase> databases = new();

    /// <summary>
    /// 串行初始化月份库
    /// </summary>
    private readonly SemaphoreSlim gate = new(1);

    /// <summary>
    /// 格式化世界时月份
    /// </summary>
    /// <param name="time">事件时间</param>
    /// <returns>月份键</returns>
    internal static string Month(DateTimeOffset time) => time.UtcDateTime.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    /// <summary>
    /// 校验月份格式
    /// </summary>
    /// <param name="month">月份键</param>
    /// <returns>是否有效</returns>
    internal static bool Valid(string month) =>
        DateTime.TryParseExact(month, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    /// <summary>
    /// 计算单条审计记录的防篡改 SHA-256 链式摘要
    /// </summary>
    /// <param name="prevHash">前驱条目哈希</param>
    /// <param name="id">事件标识</param>
    /// <param name="category">分类</param>
    /// <param name="action">动作</param>
    /// <param name="actorAccountId">操作者账号标识</param>
    /// <param name="actorUsername">操作人名称</param>
    /// <param name="target">目标资源</param>
    /// <param name="outcome">执行结果</param>
    /// <param name="detail">事件详情</param>
    /// <param name="clientIp">来源地址</param>
    /// <param name="createdAtMs">创建毫秒时间戳</param>
    /// <param name="entryKind">记录类型</param>
    /// <returns>小写十六进制 SHA-256 摘要</returns>
    internal static string ComputeEntryHash(
        string prevHash,
        long id,
        string category,
        string action,
        long? actorAccountId,
        string actorUsername,
        string target,
        string outcome,
        string detail,
        string clientIp,
        long createdAtMs,
        string entryKind)
    {
        var sb = new StringBuilder(256);
        AppendField(sb, prevHash);
        sb.Append(id.ToString(CultureInfo.InvariantCulture)).Append('\n');
        AppendField(sb, category);
        AppendField(sb, action);
        AppendField(sb, actorAccountId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty);
        AppendField(sb, actorUsername);
        AppendField(sb, target);
        AppendField(sb, outcome);
        AppendField(sb, detail);
        AppendField(sb, clientIp);
        sb.Append(createdAtMs.ToString(CultureInfo.InvariantCulture)).Append('\n');
        AppendField(sb, entryKind);
        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    /// <summary>
    /// 列出已存在月份和本月
    /// </summary>
    /// <returns>月份倒序列表</returns>
    internal string[] Months() => Directory.EnumerateFiles(directory, "os_audit_*.db")
        .Select(path => Path.GetFileNameWithoutExtension(path)[9..].Replace('_', '-'))
        .Where(Valid).Append(Month(DateTimeOffset.UtcNow)).Distinct().OrderDescending(StringComparer.Ordinal).ToArray();

    /// <summary>
    /// 初始化并缓存月库, 自动执行防篡改哈希链增量迁移
    /// </summary>
    /// <param name="month">月份键</param>
    /// <param name="ct">取消信号</param>
    /// <returns>月度数据库</returns>
    private async Task<SqliteDatabase> Open(string month, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (databases.TryGetValue(month, out var existing))
            {
                return existing;
            }

            var database = new SqliteDatabase(Path.Combine(directory, $"os_audit_{month.Replace('-', '_')}.db"));
            try
            {
                await database.ApplyMigrationsAsync(
                [
                    new SqliteMigration(1, "audit_events", """
                        CREATE TABLE audit_events (id INTEGER PRIMARY KEY, category TEXT NOT NULL, action TEXT NOT NULL,
                            actor_account_id INTEGER NULL, actor_username TEXT NOT NULL, target TEXT NOT NULL,
                            outcome TEXT NOT NULL, detail TEXT NOT NULL, client_ip TEXT NOT NULL, created_at_ms INTEGER NOT NULL);
                        CREATE INDEX ix_audit_events_created ON audit_events(created_at_ms DESC);
                        """),
                    new SqliteMigration(2, "audit_hash_chain", """
                        ALTER TABLE audit_events ADD COLUMN prev_hash TEXT NOT NULL DEFAULT '';
                        ALTER TABLE audit_events ADD COLUMN entry_hash TEXT NOT NULL DEFAULT '';
                        ALTER TABLE audit_events ADD COLUMN entry_kind TEXT NOT NULL DEFAULT 'audit';
                        CREATE INDEX ix_audit_events_kind ON audit_events(entry_kind, created_at_ms DESC);
                        CREATE TRIGGER trg_audit_immutable_update
                        BEFORE UPDATE ON audit_events
                        WHEN OLD.entry_kind IN ('dissenting_opinion', 'pact_override')
                        BEGIN
                            SELECT RAISE(ABORT, 'immutable_audit_entry');
                        END;
                        CREATE TRIGGER trg_audit_immutable_delete
                        BEFORE DELETE ON audit_events
                        WHEN OLD.entry_kind IN ('dissenting_opinion', 'pact_override')
                        BEGIN
                            SELECT RAISE(ABORT, 'immutable_audit_entry');
                        END;
                        """)
                ], ct);
                databases.Add(month, database);
                return database;
            }
            catch
            {
                database.Dispose();
                throw;
            }
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// 追加常规哈希链审计事件
    /// </summary>
    /// <param name="category">分类</param>
    /// <param name="action">动作</param>
    /// <param name="actorUsername">操作人</param>
    /// <param name="actorAccountId">账号标识</param>
    /// <param name="target">目标</param>
    /// <param name="outcome">结果</param>
    /// <param name="detail">详情</param>
    /// <param name="clientIp">来源地址</param>
    /// <param name="timestampUtc">事件时间</param>
    /// <param name="ct">取消信号</param>
    /// <returns>写入任务</returns>
    public async Task RecordAsync(
        string category,
        string action,
        string actorUsername,
        long? actorAccountId,
        string target,
        string outcome,
        string detail,
        string clientIp,
        DateTimeOffset? timestampUtc = null,
        CancellationToken ct = default)
    {
        _ = await RecordTypedAsync(
            category,
            action,
            actorUsername,
            actorAccountId,
            target,
            outcome,
            detail,
            clientIp,
            EntryKindAudit,
            timestampUtc,
            ct);
    }

    /// <summary>
    /// 追加指定条目类型的防篡改哈希链审计记录并返回事件标识
    /// </summary>
    /// <param name="category">分类</param>
    /// <param name="action">动作</param>
    /// <param name="actorUsername">操作人</param>
    /// <param name="actorAccountId">账号标识</param>
    /// <param name="target">目标</param>
    /// <param name="outcome">结果</param>
    /// <param name="detail">详情</param>
    /// <param name="clientIp">来源地址</param>
    /// <param name="entryKind">记录类型 (audit, dissenting_opinion 或 pact_override)</param>
    /// <param name="timestampUtc">事件时间</param>
    /// <param name="ct">取消信号</param>
    /// <returns>已写入审计事件的十进制标识</returns>
    public async Task<string> RecordTypedAsync(
        string category,
        string action,
        string actorUsername,
        long? actorAccountId,
        string target,
        string outcome,
        string detail,
        string clientIp,
        string entryKind,
        DateTimeOffset? timestampUtc = null,
        CancellationToken ct = default)
    {
        if (!AllowedEntryKinds.Contains(entryKind))
        {
            throw new ArgumentException($"Unsupported audit entry kind: {entryKind}", nameof(entryKind));
        }

        var time = timestampUtc ?? DateTimeOffset.UtcNow;
        var createdAtMs = time.ToUnixTimeMilliseconds();
        var database = await Open(Month(time), ct);

        var id = await database.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var latestRow = await tx.QuerySingleOrDefaultAsync(
                "SELECT id, entry_hash FROM audit_events ORDER BY rowid DESC LIMIT 1",
                r => new AuditChainTip(r.GetInt64(0), r.GetString(1)),
                cancellationToken: token);
            // 事务内分配严格递增 ID, 防止并发写入反序破坏 rowid 哈希链
            var allocatedId = SnowflakeId.NewId();
            if (latestRow is not null && allocatedId <= latestRow.Id)
            {
                allocatedId = latestRow.Id + 1;
            }

            var prevHash = latestRow is null || string.IsNullOrEmpty(latestRow.Hash)
                ? GenesisHash
                : latestRow.Hash;
            var entryHash = ComputeEntryHash(
                prevHash,
                allocatedId,
                category,
                action,
                actorAccountId,
                actorUsername,
                target,
                outcome,
                detail,
                clientIp,
                createdAtMs,
                entryKind);

            await tx.ExecuteAsync("""
                INSERT INTO audit_events(
                    id,category,action,actor_account_id,actor_username,target,outcome,detail,client_ip,created_at_ms,prev_hash,entry_hash,entry_kind)
                VALUES($id,$category,$action,$actor,$name,$target,$outcome,$detail,$ip,$time,$prevHash,$entryHash,$entryKind)
                """, p =>
            {
                p.AddWithValue("$id", allocatedId);
                p.AddWithValue("$category", category);
                p.AddWithValue("$action", action);
                p.AddWithValue("$actor", (object?)actorAccountId ?? DBNull.Value);
                p.AddWithValue("$name", actorUsername);
                p.AddWithValue("$target", target);
                p.AddWithValue("$outcome", outcome);
                p.AddWithValue("$detail", detail);
                p.AddWithValue("$ip", clientIp);
                p.AddWithValue("$time", createdAtMs);
                p.AddWithValue("$prevHash", prevHash);
                p.AddWithValue("$entryHash", entryHash);
                p.AddWithValue("$entryKind", entryKind);
            }, token);
            return allocatedId;
        }, ct);

        return id.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 校验指定月份审计库的 SHA-256 哈希链完整性
    /// </summary>
    /// <param name="yearMonth">目标月份 (yyyy-MM)</param>
    /// <param name="ct">取消信号</param>
    /// <returns>哈希链完整性校验报告</returns>
    public async Task<AuditChainVerificationResult> VerifyChainAsync(string yearMonth, CancellationToken ct = default)
    {
        if (!Valid(yearMonth))
        {
            return new AuditChainVerificationResult(yearMonth, false, 0, 0, 0, null, null, "invalid_month");
        }

        var path = Path.Combine(directory, $"os_audit_{yearMonth.Replace('-', '_')}.db");
        if (!File.Exists(path))
        {
            return new AuditChainVerificationResult(yearMonth, true, 0, 0, 0, null, null, null);
        }

        var database = await Open(yearMonth, ct);
        var rows = await database.QueryListAsync("""
            SELECT id,category,action,actor_account_id,actor_username,target,outcome,detail,client_ip,created_at_ms,prev_hash,entry_hash,entry_kind
            FROM audit_events
            ORDER BY rowid ASC
            """, r => new ChainRow(
            r.GetInt64(0),
            r.GetString(1),
            r.GetString(2),
            r.GetNullableInt64(3),
            r.GetString(4),
            r.GetString(5),
            r.GetString(6),
            r.GetString(7),
            r.GetString(8),
            r.GetInt64(9),
            r.GetString(10),
            r.GetString(11),
            r.GetString(12)), cancellationToken: ct);

        var expectedPrevHash = GenesisHash;
        var chainStarted = false;
        var verifiedCount = 0;
        var legacyCount = 0;
        string? headHash = null;

        foreach (var row in rows)
        {
            var eventId = row.Id.ToString(CultureInfo.InvariantCulture);
            if (!chainStarted && row.PrevHash.Length == 0 && row.EntryHash.Length == 0)
            {
                legacyCount++;
                continue;
            }

            chainStarted = true;
            if (row.EntryHash.Length == 0)
            {
                return new AuditChainVerificationResult(yearMonth, false, rows.Count, verifiedCount, legacyCount, headHash, eventId, "missing_entry_hash");
            }

            if (!FixedTimeEqualsHex(row.PrevHash, expectedPrevHash))
            {
                return new AuditChainVerificationResult(yearMonth, false, rows.Count, verifiedCount, legacyCount, headHash, eventId, "prev_hash_mismatch");
            }

            var recomputed = ComputeEntryHash(
                row.PrevHash,
                row.Id,
                row.Category,
                row.Action,
                row.ActorAccountId,
                row.ActorUsername,
                row.Target,
                row.Outcome,
                row.Detail,
                row.ClientIp,
                row.CreatedAtMs,
                row.EntryKind);

            if (!FixedTimeEqualsHex(row.EntryHash, recomputed))
            {
                return new AuditChainVerificationResult(yearMonth, false, rows.Count, verifiedCount, legacyCount, headHash, eventId, "entry_hash_mismatch");
            }

            expectedPrevHash = row.EntryHash;
            headHash = row.EntryHash;
            verifiedCount++;
        }

        return new AuditChainVerificationResult(yearMonth, true, rows.Count, verifiedCount, legacyCount, headHash, null, null);
    }

    /// <summary>
    /// 查询单月事件
    /// </summary>
    /// <param name="month">月份</param>
    /// <param name="category">分类</param>
    /// <param name="search">关键词</param>
    /// <param name="limit">条数</param>
    /// <param name="ct">取消信号</param>
    /// <param name="kind">可选的人员或系统审计范围</param>
    /// <returns>事件列表</returns>
    internal async Task<AuditPage> Query(string month, string category, string search, int limit, CancellationToken ct, string? kind = null)
    {
        if (!Months().Contains(month))
        {
            return new([], month);
        }

        var database = await Open(month, ct);
        var items = await database.QueryListAsync("""
            SELECT id,category,action,actor_username,target,outcome,detail,client_ip,created_at_ms FROM audit_events
            WHERE ($category='' OR category=$category)
            AND ($kind IS NULL OR ($kind='person')=(actor_account_id IS NOT NULL))
            AND instr(lower(concat_ws(' ',category,action,actor_username,target,outcome,detail,client_ip)),lower($search))>0
            ORDER BY created_at_ms DESC,id DESC LIMIT $limit
            """, r => new AuditEventDto(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
                r.GetString(4), r.GetString(5), r.GetString(6), r.GetString(7), r.GetInt64(8)), p =>
        {
            p.AddWithValue("$category", category);
            p.AddWithValue("$kind", (object?)kind ?? DBNull.Value);
            p.AddWithValue("$search", search);
            p.AddWithValue("$limit", limit);
        }, ct);
        return new(items.ToArray(), month);
    }

    /// <summary>
    /// 跨近期月度审计库按记录类型倒序只读查询不可变条目 (如异议意见)
    /// </summary>
    /// <param name="entryKind">记录类型标识</param>
    /// <param name="limit">最大返回条数 (上限 200)</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>按时间倒序排列的条目列表</returns>
    internal async Task<DissentingOpinionDto[]> QueryByEntryKindAsync(
        string entryKind,
        int limit = 50,
        CancellationToken ct = default)
    {
        if (!AllowedEntryKinds.Contains(entryKind))
        {
            throw new ArgumentException($"Unsupported audit entry kind: {entryKind}", nameof(entryKind));
        }

        var remaining = Math.Clamp(limit, 1, 200);
        var collected = new List<DissentingOpinionDto>(Math.Min(remaining, 64));
        foreach (var month in Months())
        {
            if (remaining <= 0)
            {
                break;
            }

            var path = Path.Combine(directory, $"os_audit_{month.Replace('-', '_')}.db");
            if (!File.Exists(path))
            {
                continue;
            }

            var database = await Open(month, ct);
            var rows = await database.QueryListAsync("""
                SELECT id,actor_username,target,detail,created_at_ms,entry_hash
                FROM audit_events
                WHERE entry_kind=$kind
                ORDER BY created_at_ms DESC,id DESC
                LIMIT $limit
                """, r => new DissentingOpinionDto(
                r.GetString(0),
                r.GetString(1),
                r.GetString(2),
                r.GetString(3),
                r.GetInt64(4),
                r.GetString(5)), p =>
            {
                p.AddWithValue("$kind", entryKind);
                p.AddWithValue("$limit", remaining);
            }, ct);
            collected.AddRange(rows);
            remaining -= rows.Count;
        }

        return collected.ToArray();
    }

    /// <summary>
    /// 通过写门控对当前活跃月度审计库执行在线一致性快照备份
    /// </summary>
    /// <param name="destinationPath">快照目标文件完整路径</param>
    /// <param name="ct">异步取消信号</param>
    /// <returns>异步备份任务</returns>
    internal async Task SnapshotActiveMonthAsync(string destinationPath, CancellationToken ct = default)
    {
        var active = await Open(Month(DateTimeOffset.UtcNow), ct);
        await active.VacuumIntoAsync(destinationPath, ct);
    }

    /// <summary>
    /// 释放缓存的所有月库
    /// </summary>
    public void Dispose()
    {
        foreach (var database in databases.Values)
        {
            database.Dispose();
        }

        databases.Clear();
        gate.Dispose();
    }

    /// <summary>
    /// 以字节长度前缀追加规范文本字段, 防止分隔符碰撞
    /// </summary>
    /// <param name="builder">目标字符串构建器</param>
    /// <param name="value">字段内容</param>
    private static void AppendField(StringBuilder builder, string value)
    {
        var byteLength = Encoding.UTF8.GetByteCount(value);
        builder.Append(byteLength.ToString(CultureInfo.InvariantCulture))
            .Append(':')
            .Append(value)
            .Append('\n');
    }

    /// <summary>
    /// 常数时间比较两个十六进制摘要字符串
    /// </summary>
    /// <param name="left">左侧摘要</param>
    /// <param name="right">右侧摘要</param>
    /// <returns>相等时返回 true</returns>
    private static bool FixedTimeEqualsHex(string left, string right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(left.ToLowerInvariant()),
            Encoding.ASCII.GetBytes(right.ToLowerInvariant()));
    }

    /// <summary>
    /// 内部链式校验行投影
    /// </summary>
    /// <param name="Id">事件标识</param>
    /// <param name="Category">分类</param>
    /// <param name="Action">动作</param>
    /// <param name="ActorAccountId">操作者账号标识</param>
    /// <param name="ActorUsername">操作人名称</param>
    /// <param name="Target">目标资源</param>
    /// <param name="Outcome">结果</param>
    /// <param name="Detail">详情</param>
    /// <param name="ClientIp">来源地址</param>
    /// <param name="CreatedAtMs">创建毫秒时间戳</param>
    /// <param name="PrevHash">前驱哈希</param>
    /// <param name="EntryHash">当前哈希</param>
    /// <param name="EntryKind">记录类型</param>
    private sealed record ChainRow(
        long Id,
        string Category,
        string Action,
        long? ActorAccountId,
        string ActorUsername,
        string Target,
        string Outcome,
        string Detail,
        string ClientIp,
        long CreatedAtMs,
        string PrevHash,
        string EntryHash,
        string EntryKind);

    /// <summary>
    /// 审计哈希链最新节点快照
    /// </summary>
    /// <param name="Id">最新审计记录标识</param>
    /// <param name="Hash">最新条目 SHA-256 哈希</param>
    private sealed record AuditChainTip(
        long Id,
        string Hash);
}
