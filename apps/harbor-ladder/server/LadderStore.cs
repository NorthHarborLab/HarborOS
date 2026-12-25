using Microsoft.Data.Sqlite;
using System.Globalization;
using System.Text.Json;

namespace Harbor.Ladder.Server;

/// <summary>
/// 在私有 SQLite 数据库中管理分流策略草稿与自动刷新调度配置
/// </summary>
internal sealed class LadderStore
{
    /// <summary>
    /// 数据库连接字符串
    /// </summary>
    private readonly string _connectionString;

    /// <summary>
    /// 进程内串行写锁
    /// </summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>
    /// 初始化私有 SQLite 数据库并确保表结构存在
    /// </summary>
    /// <param name="dataDir">私有数据目录路径</param>
    public LadderStore(string dataDir)
    {
        Directory.CreateDirectory(dataDir);
        var dbPath = Path.Combine(dataDir, "ladder.db");
        _connectionString = $"Data Source=\"{dbPath.Replace("\"", "\"\"", StringComparison.Ordinal)}\";Pooling=True";
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode=WAL;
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
            """;
        cmd.ExecuteNonQuery();
    }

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
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT version, payload_json FROM ladder_profile WHERE id = 1";
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            return DefaultProfile();
        }

        var version = reader.GetInt32(0);
        var json = reader.GetString(1);
        var doc = JsonSerializer.Deserialize(json, LadderJsonContext.Default.LadderProfileDocument) ?? DefaultProfile();
        return doc with { Version = version };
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
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var conn = new SqliteConnection(_connectionString);
            await conn.OpenAsync(ct).ConfigureAwait(false);
            var currentVersion = 0;
            await using (var checkCmd = conn.CreateCommand())
            {
                checkCmd.CommandText = "SELECT version FROM ladder_profile WHERE id = 1";
                var obj = await checkCmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                if (obj is long lv)
                {
                    currentVersion = (int)lv;
                }
            }

            if (currentVersion != expectedVersion)
            {
                throw new InvalidOperationException("ladder_conflict");
            }

            var updated = nextProfile with { Version = currentVersion + 1 };
            var serialized = JsonSerializer.Serialize(updated, LadderJsonContext.Default.LadderProfileDocument);
            await using var saveCmd = conn.CreateCommand();
            saveCmd.CommandText = """
                INSERT INTO ladder_profile(id, version, payload_json, updated_at_ms)
                VALUES(1, $v, $json, $now)
                ON CONFLICT(id) DO UPDATE SET version=$v, payload_json=$json, updated_at_ms=$now
                """;
            saveCmd.Parameters.AddWithValue("$v", updated.Version);
            saveCmd.Parameters.AddWithValue("$json", serialized);
            saveCmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            await saveCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            return updated;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 读取订阅与规则集自动刷新调度配置
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>调度配置 DTO</returns>
    public async Task<LadderRefreshScheduleDto> ReadScheduleAsync(CancellationToken ct)
    {
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT auto_enabled, schedule_kind, interval_seconds, cron_expression, time_zone_id, revision, updated_at_utc
            FROM ladder_schedule WHERE id = 1
            """;
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            return new LadderRefreshScheduleDto(false, "interval", 3600, null, "Asia/Shanghai", "0", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        }

        return new LadderRefreshScheduleDto(
            reader.GetBoolean(0),
            reader.GetString(1),
            reader.GetInt32(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.GetString(4),
            reader.GetInt64(5).ToString(CultureInfo.InvariantCulture),
            reader.GetString(6));
    }

    /// <summary>
    /// 保存自动刷新调度配置并递增修订号
    /// </summary>
    /// <param name="input">更新载荷</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>保存后的调度配置</returns>
    public async Task<LadderRefreshScheduleDto> SaveScheduleAsync(LadderRefreshScheduleUpdateRequest input, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var current = await ReadScheduleAsync(ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(input.Revision) && input.Revision.Trim() != current.Revision)
            {
                throw new InvalidOperationException("ladder_schedule_conflict");
            }

            var nextRev = long.TryParse(current.Revision, out var parsedRev) ? parsedRev + 1 : 1;
            var now = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            await using var conn = new SqliteConnection(_connectionString);
            await conn.OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO ladder_schedule(id, auto_enabled, schedule_kind, interval_seconds, cron_expression, time_zone_id, revision, updated_at_utc)
                VALUES(1, $enabled, $kind, $interval, $cron, $tz, $rev, $now)
                ON CONFLICT(id) DO UPDATE SET
                    auto_enabled=$enabled, schedule_kind=$kind, interval_seconds=$interval,
                    cron_expression=$cron, time_zone_id=$tz, revision=$rev, updated_at_utc=$now
                """;
            cmd.Parameters.AddWithValue("$enabled", input.AutoRefreshEnabled ? 1 : 0);
            cmd.Parameters.AddWithValue("$kind", input.ScheduleKind);
            cmd.Parameters.AddWithValue("$interval", input.IntervalSeconds);
            cmd.Parameters.AddWithValue("$cron", (object?)input.CronExpression ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$tz", input.TimeZoneId);
            cmd.Parameters.AddWithValue("$rev", nextRev);
            cmd.Parameters.AddWithValue("$now", now);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            return new LadderRefreshScheduleDto(
                input.AutoRefreshEnabled,
                input.ScheduleKind,
                input.IntervalSeconds,
                input.CronExpression,
                input.TimeZoneId,
                nextRev.ToString(CultureInfo.InvariantCulture),
                now,
                Synced: true);
        }
        finally
        {
            _gate.Release();
        }
    }
}
