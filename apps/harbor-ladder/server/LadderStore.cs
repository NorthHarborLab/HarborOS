using Harbor.Sqlite;
using System.Globalization;
using System.Text.Json;

namespace Harbor.Ladder.Server;

/// <summary>
/// 在私有 SQLite 数据库中管理分流策略草稿与自动刷新调度配置
/// </summary>
internal sealed class LadderStore : IDisposable
{
    /// <summary>
    /// 本应用实例持有的私库, 在宿主退出时释放串行写门控
    /// </summary>
    private readonly SqliteDatabase _database;

    /// <summary>
    /// 将存储实例绑定至应用私有数据目录, 不持有跨请求的数据库连接
    /// </summary>
    /// <param name="dataDir">由宿主分配的私有数据目录</param>
    public LadderStore(string dataDir)
    {
        _database = new SqliteDatabase(Path.Combine(dataDir, "ladder.db"));
    }

    /// <summary>
    /// 在首次接收请求前以单个事务补齐两张表, 重启时保留现有数据
    /// </summary>
    /// <param name="ct">取消初始化时回滚建表事务</param>
    /// <returns>建表事务完成任务</returns>
    public Task InitializeAsync(CancellationToken ct) =>
        _database.ExecuteWriteAsync("""
            CREATE TABLE IF NOT EXISTS ladder_profile (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                version INTEGER NOT NULL,
                payload_json TEXT NOT NULL,
                updated_at_ms INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS ladder_schedule (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                auto_enabled INTEGER NOT NULL,
                schedule_kind TEXT NOT NULL,
                interval_seconds INTEGER NOT NULL,
                cron_expression TEXT NULL,
                time_zone_id TEXT NOT NULL,
                revision INTEGER NOT NULL,
                updated_at_utc TEXT NOT NULL
            );
            """, cancellationToken: ct);

    /// <summary>
    /// 服务停止后释放此实例的私库门控
    /// </summary>
    public void Dispose() => _database.Dispose();

    /// <summary>
    /// 创建默认的关闭接管分流档案
    /// </summary>
    /// <returns>默认配置文档</returns>
    public static LadderProfileDocument DefaultProfile() =>
        new(
            Version: 0,
            Nodes: [],
            Subscriptions: [],
            Policy: new LadderPolicyDto(
                new LadderSettingsDto(false, true, true, true, 17890, "DIRECT", "1.1.1.1", []),
                [],
                [],
                [],
                [],
                new LadderDnsPolicyDto(["1.1.1.1", "223.5.5.5"], ["223.5.5.5"], []),
                Schema: 2),
            Sources: new Dictionary<string, string>(StringComparer.Ordinal));

    /// <summary>
    /// 读取最新分流配置档案
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>配置文档</returns>
    public async Task<LadderProfileDocument> ReadProfileAsync(CancellationToken ct)
    {
        return await _database.QuerySingleOrDefaultAsync(
            "SELECT version, payload_json FROM ladder_profile WHERE id = 1",
            row =>
            {
                var doc = JsonSerializer.Deserialize(row.GetString(1), LadderJsonContext.Default.LadderProfileDocument)
                    ?? DefaultProfile();
                return doc with { Version = row.GetInt32(0) };
            }, cancellationToken: ct).ConfigureAwait(false) ?? DefaultProfile();
    }

    /// <summary>
    /// 按乐观版本号原子保存新配置版本
    /// </summary>
    /// <param name="expectedVersion">调用方期望的原版本号</param>
    /// <param name="nextProfile">待保存的新配置文档</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>保存后的文档 (包含递增版本号)</returns>
    public async Task<LadderProfileDocument> SaveProfileAsync(int expectedVersion, LadderProfileDocument nextProfile, CancellationToken ct)
    {
        return await _database.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var currentVersion = checked((int)await tx.QueryScalarInt64Async(
                "SELECT coalesce((SELECT version FROM ladder_profile WHERE id=1), 0)",
                cancellationToken: token).ConfigureAwait(false));
            if (currentVersion != expectedVersion)
            {
                throw new InvalidOperationException("ladder_conflict");
            }

            var updated = nextProfile with { Version = checked(currentVersion + 1) };
            var serialized = JsonSerializer.Serialize(updated, LadderJsonContext.Default.LadderProfileDocument);
            await tx.ExecuteAsync("""
                INSERT INTO ladder_profile(id, version, payload_json, updated_at_ms)
                VALUES(1, $v, $json, $now)
                ON CONFLICT(id) DO UPDATE SET version=$v, payload_json=$json, updated_at_ms=$now
                """, parameters =>
            {
                parameters.AddWithValue("$v", updated.Version);
                parameters.AddWithValue("$json", serialized);
                parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            }, token).ConfigureAwait(false);
            return updated;
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 读取订阅与规则集自动刷新调度配置
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>调度配置 DTO</returns>
    public async Task<LadderRefreshScheduleDto> ReadScheduleAsync(CancellationToken ct)
    {
        return await _database.QuerySingleOrDefaultAsync("""
            SELECT auto_enabled, schedule_kind, interval_seconds, cron_expression, time_zone_id, revision, updated_at_utc
            FROM ladder_schedule WHERE id = 1
            """, row => new LadderRefreshScheduleDto(
                row.GetBoolean(0), row.GetString(1), row.GetInt32(2), row.GetNullableString(3),
                row.GetString(4), row.GetInt64(5).ToString(CultureInfo.InvariantCulture), row.GetString(6)),
            cancellationToken: ct).ConfigureAwait(false)
            ?? new LadderRefreshScheduleDto(false, "interval", 3600, null, "Asia/Shanghai", "0",
                DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// 在立即写事务中核对修订号并保存调度, 冲突或取消时回滚
    /// </summary>
    /// <param name="input">更新载荷</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>保存后的调度配置</returns>
    public async Task<LadderRefreshScheduleDto> SaveScheduleAsync(LadderRefreshScheduleUpdateRequest input, CancellationToken ct)
    {
        return await _database.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var revision = await tx.QueryScalarInt64Async(
                "SELECT coalesce((SELECT revision FROM ladder_schedule WHERE id=1), 0)",
                cancellationToken: token).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(input.Revision) &&
                input.Revision.Trim() != revision.ToString(CultureInfo.InvariantCulture))
            {
                throw new InvalidOperationException("ladder_schedule_conflict");
            }

            var nextRev = checked(revision + 1);
            var now = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            await tx.ExecuteAsync("""
                INSERT INTO ladder_schedule(id, auto_enabled, schedule_kind, interval_seconds, cron_expression, time_zone_id, revision, updated_at_utc)
                VALUES(1, $enabled, $kind, $interval, $cron, $tz, $rev, $now)
                ON CONFLICT(id) DO UPDATE SET
                    auto_enabled=$enabled, schedule_kind=$kind, interval_seconds=$interval,
                    cron_expression=$cron, time_zone_id=$tz, revision=$rev, updated_at_utc=$now
                """, parameters =>
            {
                parameters.AddWithValue("$enabled", input.AutoRefreshEnabled ? 1 : 0);
                parameters.AddWithValue("$kind", input.ScheduleKind);
                parameters.AddWithValue("$interval", input.IntervalSeconds);
                parameters.AddWithValue("$cron", (object?)input.CronExpression ?? DBNull.Value);
                parameters.AddWithValue("$tz", input.TimeZoneId);
                parameters.AddWithValue("$rev", nextRev);
                parameters.AddWithValue("$now", now);
            }, token).ConfigureAwait(false);
            return new LadderRefreshScheduleDto(
                input.AutoRefreshEnabled,
                input.ScheduleKind,
                input.IntervalSeconds,
                input.CronExpression,
                input.TimeZoneId,
                nextRev.ToString(CultureInfo.InvariantCulture),
                now,
                Synced: true);
        }, ct).ConfigureAwait(false);
    }
}
