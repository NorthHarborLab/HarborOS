using System.Text;
using MistyBerry.Sqlite;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 将可见记忆, 来源和一跳关系限定在同一账号的有效代次与版本内
/// </summary>
internal sealed partial class MindStore
{
    /// <summary>
    /// 共用当前版本的投影, 两个方向的关系都要核验对端的版本和有效期
    /// </summary>
    private const string MemoryProjection = """
        SELECT m.memory_id,m.kind,m.title,m.content,m.source_ref,m.sensitivity,m.locked,m.version,
               m.expires_at_ms,m.updated_at_ms,m.project_id,m.status,m.purpose,
               (SELECT count(*) FROM mind_memory_evidence e
                WHERE e.account_id=m.account_id AND e.memory_id=m.memory_id AND e.version=m.version),
               (SELECT group_concat(r.memory_id) FROM mind_memory_edges e JOIN mind_memories r
                ON r.account_id=e.account_id AND (
                    (e.origin=m.memory_id AND e.origin_version=m.version AND r.memory_id=e.target AND r.version=e.target_version)
                 OR (e.target=m.memory_id AND e.target_version=m.version AND r.memory_id=e.origin AND r.version=e.origin_version))
                WHERE e.account_id=m.account_id AND r.status='active' AND r.project_id=m.project_id
                  AND r.auth_generation=m.auth_generation AND r.sensitivity=m.sensitivity AND r.purpose=m.purpose
                  AND (r.expires_at_ms IS NULL OR r.expires_at_ms>$now)),
               m.conflict_with,m.created_at_ms
        FROM mind_memories m
        JOIN mind_accounts a ON m.account_id=a.account_id AND m.auth_generation=a.auth_generation
        WHERE m.account_id=$acc AND m.status<>'archived' AND (m.expires_at_ms IS NULL OR m.expires_at_ms>$now)
            AND (m.conflict_with IS NULL OR EXISTS(
                SELECT 1 FROM mind_memories c WHERE c.account_id=m.account_id AND c.auth_generation=m.auth_generation
                  AND c.memory_id=m.conflict_with AND c.status='active' AND (c.expires_at_ms IS NULL OR c.expires_at_ms>$now)))
        """;

    /// <summary>
    /// 外部取消可中断水位落盘之前的工作, 写完水位后必须允许 SQLite 完成提交
    /// </summary>
    /// <typeparam name="T">事务回执类型</typeparam>
    /// <param name="action">以水位持久化结束的事务体</param>
    /// <param name="ct">请求取消令牌</param>
    /// <returns>数据库提交后的回执</returns>
    private Task<T> CommitWithFenceAsync<T>(Func<SqliteWriteSession, CancellationToken, Task<T>> action, CancellationToken ct) =>
        _db.ExecuteInWriteTransactionAsync((tx, _) =>
        {
            ct.ThrowIfCancellationRequested();
            return action(tx, ct);
        }, CancellationToken.None);

    /// <summary>
    /// 获取当前账号独立于数据库快照的核对文件路径, 不含用户输入的文件名
    /// </summary>
    /// <param name="accountId">已校验账号</param>
    /// <returns>私库同目录的账号水位文件</returns>
    private string MemoryFencePath(long accountId) =>
        FormattableString.Invariant($"{_db.FilePath}.{accountId}.checkpoint");

    /// <summary>
    /// 在写队列内核对私库水位, 旧库恢复或文件缺失均禁止使用历史状态
    /// </summary>
    /// <param name="tx">调用方持有的数据库事务</param>
    /// <param name="accountId">账号编号</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>数据库与独立水位一致时为真</returns>
    internal async Task<bool> CheckMemoryFenceAsync(SqliteWriteSession tx, long accountId, CancellationToken ct)
    {
        var checkpoint = await tx.QueryScalarStringAsync(
            "SELECT memory_checkpoint FROM mind_accounts WHERE account_id=$a;",
            p => p.AddWithValue("$a", accountId), ct);
        try
        {
            var current = File.ReadAllText(MemoryFencePath(accountId));
            return checkpoint is { Length: > 0 } && checkpoint == current;
        }
        catch (FileNotFoundException)
        {
            return checkpoint == "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// 作为事务最后一步先持久化随机水位再提交数据库, 中断造成的不一致必须人工核对
    /// </summary>
    /// <param name="tx">已核对旧水位的写事务</param>
    /// <param name="accountId">受影响账号</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>水位写入任务</returns>
    internal async Task AdvanceMemoryFenceAsync(SqliteWriteSession tx, long accountId, CancellationToken ct)
    {
        var checkpoint = NewId("checkpoint");
        var path = MemoryFencePath(accountId);
        var temp = $"{path}.new";
        if (await tx.ExecuteAsync("UPDATE mind_accounts SET memory_checkpoint=$c WHERE account_id=$a;", p =>
        {
            p.AddWithValue("$a", accountId);
            p.AddWithValue("$c", checkpoint);
        }, ct) != 1)
        {
            throw StaleMemory();
        }
        ct.ThrowIfCancellationRequested();
        using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.Write(Encoding.UTF8.GetBytes(checkpoint));
            file.Flush(true);
        }
        File.Move(temp, path, true);
    }

    /// <summary>
    /// 仅推进当前账号记忆修订并更新恢复水位, 使所有旧代次的异步建议失效
    /// </summary>
    /// <param name="tx">已经核验水位的事务</param>
    /// <param name="accountId">账号编号</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>提交前的版本推进任务</returns>
    private async Task ReviseMemoryAsync(SqliteWriteSession tx, long accountId, CancellationToken ct)
    {
        await tx.ExecuteAsync("UPDATE mind_accounts SET memory_revision=memory_revision+1 WHERE account_id=$a;",
            p => p.AddWithValue("$a", accountId), ct);
        await AdvanceMemoryFenceAsync(tx, accountId, ct);
    }

    /// <summary>
    /// 在推理前读取记忆修订, 每次变更和撤权均递增
    /// </summary>
    /// <param name="accountId">已初始化账号</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>记忆修订号, 无法对账时返回负值</returns>
    internal Task<long> MemoryRevisionAsync(long accountId, CancellationToken ct) =>
        _db.ExecuteInWriteTransactionAsync(async (tx, token) =>
            await CheckMemoryFenceAsync(tx, accountId, token)
                ? await tx.QueryScalarInt64Async("SELECT memory_revision FROM mind_accounts WHERE account_id=$a;",
                    p => p.AddWithValue("$a", accountId), token)
                : -1L, ct);

    /// <summary>
    /// 列出可手动管理的现行和待确认条目, 旧快照或过期条目不可见
    /// </summary>
    /// <param name="accountId">账号编号</param>
    /// <param name="prefersEnglish">首次创建账号时的语言偏好</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>当前账号的未过期条目</returns>
    public async Task<MindMemoryItemDto[]> ListMemoriesAsync(long accountId, bool prefersEnglish, CancellationToken ct = default)
    {
        await EnsureAccountInitializedAsync(accountId, prefersEnglish, ct);
        return await _db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            if (!await CheckMemoryFenceAsync(tx, accountId, token))
            {
                return Array.Empty<MindMemoryItemDto>();
            }
            return (await ReadMemoriesAsync(tx, accountId, NowMs(), token)).ToArray();
        }, ct);
    }

    /// <summary>
    /// 用一致的读取时刻装配有界的记忆列表与关系
    /// </summary>
    /// <param name="tx">当前数据库事务</param>
    /// <param name="accountId">账号编号</param>
    /// <param name="now">当前时间戳, 单位毫秒</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>按锁定和最近编辑排序的记忆集合</returns>
    private static Task<List<MindMemoryItemDto>> ReadMemoriesAsync(SqliteWriteSession tx, long accountId, long now, CancellationToken ct) =>
        tx.QueryListAsync(MemoryProjection + " ORDER BY m.locked DESC,m.updated_at_ms DESC,m.rowid DESC LIMIT $limit;",
            static r => new MindMemoryItemDto(
                r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetNullableString(4),
                r.GetString(5), r.GetInt32(6) != 0, r.GetInt32(7), r.GetNullableInt64(8), r.GetInt64(9),
                r.GetString(10), r.GetString(11), r.GetString(12), r.GetInt32(13),
                r.GetNullableString(14)?.Split(',') ?? [], r.GetNullableString(15), r.GetInt64(16)),
            p =>
            {
                p.AddWithValue("$acc", accountId);
                p.AddWithValue("$now", now);
                p.AddWithValue("$limit", MaxMemoriesPerAccount);
            }, ct);

    /// <summary>
    /// 构造统一并发失效错误, 提醒先重读目标记录
    /// </summary>
    /// <returns>带双语错误的冲突异常</returns>
    private static MindApiException StaleMemory() =>
        new(409, "memory_conflict", "记忆已变化或受锁定保护, 请刷新后重试", "Memory changed or is locked. Refresh and retry.");

    /// <summary>
    /// 拒绝无法核对的数据库对记忆进行变更
    /// </summary>
    /// <returns>带双语错误的恢复异常</returns>
    private static MindApiException RestoreMismatch() =>
        new(409, "memory_restore_mismatch", "请核对记忆库与最新恢复水位", "Verify the memory database against its latest checkpoint.");

    /// <summary>
    /// 删除现行记录及其冲突, 双向关系, 证据和派生随笔, 重复删除不计成功
    /// </summary>
    /// <param name="accountId">请求账号</param>
    /// <param name="memoryId">待遗忘的记忆标识</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="expectedVersion">可选的已读版本, 传入时禁止删除并发纠正的新版本</param>
    /// <returns>确实删除了该账号记录时为真</returns>
    public Task<bool> ForgetMemoryAsync(long accountId, string memoryId, CancellationToken ct = default, int? expectedVersion = null) =>
        CommitWithFenceAsync(async (tx, token) =>
        {
            if (await tx.QueryScalarInt64Async("SELECT count(*) FROM mind_memories WHERE account_id=$a AND memory_id=$id;", p =>
            {
                p.AddWithValue("$a", accountId);
                p.AddWithValue("$id", memoryId);
            }, token) == 0)
            {
                return false;
            }
            if (!await CheckMemoryFenceAsync(tx, accountId, token))
            {
                throw RestoreMismatch();
            }
            var removed = await tx.ExecuteAsync("""
                DELETE FROM mind_memories WHERE memory_id=$id AND account_id=$a AND ($version IS NULL OR version=$version);
                """,
                p =>
                {
                    p.AddWithValue("$a", accountId);
                    p.AddWithValue("$id", memoryId);
                    p.AddWithValue("$version", (object?)expectedVersion ?? DBNull.Value);
                }, token);
            if (removed > 0)
            {
                await ReviseMemoryAsync(tx, accountId, token);
            }
            return removed > 0;
        }, ct);
}
