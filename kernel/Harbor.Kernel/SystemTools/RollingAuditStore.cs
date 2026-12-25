using System.Globalization;
using Harbor.Sqlite;
using Harbor.Kernel.Contracts;

namespace Harbor.Kernel.SystemTools;

/// <summary>
/// 按事件世界时月份管理审计文件
/// </summary>
/// <param name="directory">系统数据库目录</param>
public sealed class RollingAuditStore(string directory) : IDisposable
{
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
    /// 列出已存在月份和本月
    /// </summary>
    /// <returns>月份倒序列表</returns>
    internal string[] Months() => Directory.EnumerateFiles(directory, "os_audit_*.db")
        .Select(path => Path.GetFileNameWithoutExtension(path)[9..].Replace('_', '-'))
        .Where(Valid).Append(Month(DateTimeOffset.UtcNow)).Distinct().OrderDescending(StringComparer.Ordinal).ToArray();

    /// <summary>
    /// 初始化并缓存月库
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
                await database.ApplyMigrationsAsync([new SqliteMigration(1, "audit_events", """
                    CREATE TABLE audit_events (id INTEGER PRIMARY KEY, category TEXT NOT NULL, action TEXT NOT NULL,
                        actor_account_id INTEGER NULL, actor_username TEXT NOT NULL, target TEXT NOT NULL,
                        outcome TEXT NOT NULL, detail TEXT NOT NULL, client_ip TEXT NOT NULL, created_at_ms INTEGER NOT NULL);
                    CREATE INDEX ix_audit_events_created ON audit_events(created_at_ms DESC);
                    """)], ct);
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
    /// 追加审计事件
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
    public async Task RecordAsync(string category, string action, string actorUsername, long? actorAccountId,
        string target, string outcome, string detail, string clientIp, DateTimeOffset? timestampUtc = null, CancellationToken ct = default)
    {
        var time = timestampUtc ?? DateTimeOffset.UtcNow;
        var database = await Open(Month(time), ct);
        await database.ExecuteWriteAsync("""
            INSERT INTO audit_events VALUES($id,$category,$action,$actor,$name,$target,$outcome,$detail,$ip,$time)
            """, p =>
        {
            p.AddWithValue("$id", SnowflakeId.NewId());
            p.AddWithValue("$category", category);
            p.AddWithValue("$action", action);
            p.AddWithValue("$actor", (object?)actorAccountId ?? DBNull.Value);
            p.AddWithValue("$name", actorUsername);
            p.AddWithValue("$target", target);
            p.AddWithValue("$outcome", outcome);
            p.AddWithValue("$detail", detail);
            p.AddWithValue("$ip", clientIp);
            p.AddWithValue("$time", time.ToUnixTimeMilliseconds());
        }, ct);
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
}
