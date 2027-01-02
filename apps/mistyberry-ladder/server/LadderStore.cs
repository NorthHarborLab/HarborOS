using MistyBerry.Sqlite;
using System.Globalization;
using System.Text.Json;

namespace MistyBerry.Ladder.Server;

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
            CREATE TABLE IF NOT EXISTS ladder_refresh_state (
                id INTEGER PRIMARY KEY CHECK (id=1),
                revision INTEGER NOT NULL,
                next_run TEXT NULL,
                last_run TEXT NULL,
                status TEXT NULL,
                succeeded INTEGER NOT NULL DEFAULT 0,
                failed INTEGER NOT NULL DEFAULT 0,
                last_success TEXT NULL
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
    /// <param name="onlyChecked">仅更新检查时间和报告时保持已发布的策略版本</param>
    /// <returns>保存后的文档及其当前版本</returns>
    public Task<LadderProfileDocument> SaveProfileAsync(int expectedVersion, LadderProfileDocument nextProfile, CancellationToken ct, bool onlyChecked = false)
    {
        return WriteProfileAsync(expectedVersion, current =>
        {
            // 巡检下载期间可并发编辑别名, 即使版本未变化也必须保留事务内读到的最新值
            var aliases = current.Nodes.ToDictionary(node => (node.Subscription, node.Id), node => node.Alias);
            return nextProfile with
            {
                Nodes = nextProfile.Nodes.Select(node => aliases.TryGetValue((node.Subscription, node.Id), out var alias)
                    ? node with { Alias = alias } : node).ToArray()
            };
        }, onlyChecked, ct);
    }

    /// <summary>
    /// 仅将独立更新器已成功启动的版本写入最新档案, 与订阅和别名变更串行
    /// </summary>
    /// <param name="version">下载前草稿版本</param>
    /// <param name="previous">更新前绑定的地理库</param>
    /// <param name="next">已激活的新地理库</param>
    /// <param name="ct">取消信号</param>
    /// <returns>包含新版本的档案</returns>
    internal Task<LadderProfileDocument> ActivateGeoAsync(int version, LadderGeoRelease previous, LadderGeoRelease next, CancellationToken ct) =>
        WriteProfileAsync(version, current => current.Geo == previous
            ? current with { Geo = next }
            : throw new InvalidOperationException("ladder_conflict"), false, ct);

    /// <summary>
    /// 在同一写事务内核对旧别名并更新显示名称, 不修改订阅原名或已发布的网络策略版本
    /// </summary>
    /// <param name="input">含预期版本和旧值的别名编辑</param>
    /// <param name="ct">写入前取消时回滚事务</param>
    /// <returns>包含新别名和最新草稿的文档</returns>
    internal Task<LadderProfileDocument> SetAliasAsync(LadderNodeAliasRequest input, CancellationToken ct)
    {
        if (!Guid.TryParseExact(input.Id, "N", out _) || input.Alias is not { Length: <= 80 } ||
            input.Alias.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029' or >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069'))
        {
            throw new ArgumentException("无效的节点别名");
        }

        var alias = input.Alias.Trim();
        return WriteProfileAsync(input.Version, current =>
        {
            var node = current.Nodes.SingleOrDefault(n => n.Id == input.Id);
            if (node == null || (node.Alias ?? "") != (input.PreviousAlias ?? ""))
            {
                throw new InvalidOperationException("ladder_conflict");
            }

            return current with
            {
                Nodes = current.Nodes.Select(n => n.Id == input.Id ? n with { Alias = alias.Length > 0 ? alias : null } : n).ToArray()
            };
        }, true, ct);
    }

    /// <summary>
    /// 在私有写事务中检查草稿版本并按最新数据合并变更, 关闭版本递增仅用于展示元数据
    /// </summary>
    /// <param name="expectedVersion">调用方期望的网络策略版本</param>
    /// <param name="change">基于事务内读取的文档构造待持久化结果</param>
    /// <param name="metadataOnly">仅更新显示名称或检查记录时保持版本</param>
    /// <param name="ct">取消时回滚此次写入</param>
    /// <returns>事务提交的最新文档</returns>
    private Task<LadderProfileDocument> WriteProfileAsync(int expectedVersion,
        Func<LadderProfileDocument, LadderProfileDocument> change, bool metadataOnly, CancellationToken ct)
    {
        return _database.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var current = await tx.QuerySingleOrDefaultAsync("SELECT version, payload_json FROM ladder_profile WHERE id=1",
                row => (JsonSerializer.Deserialize(row.GetString(1), LadderJsonContext.Default.LadderProfileDocument)
                    ?? DefaultProfile()) with { Version = row.GetInt32(0) }, cancellationToken: token).ConfigureAwait(false)
                ?? DefaultProfile();
            var currentVersion = current.Version;
            if (currentVersion != expectedVersion)
            {
                throw new InvalidOperationException("ladder_conflict");
            }

            var updated = change(current) with { Version = metadataOnly ? currentVersion : checked(currentVersion + 1) };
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
        }, ct);
    }

    /// <summary>
    /// 读取订阅与规则集自动刷新调度配置
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>调度配置 DTO</returns>
    public async Task<LadderRefreshScheduleDto> ReadScheduleAsync(CancellationToken ct)
    {
        return await _database.QuerySingleOrDefaultAsync("""
            SELECT auto_enabled, schedule_kind, interval_seconds, cron_expression, time_zone_id, s.revision, updated_at_utc,
                   r.next_run, r.last_run, r.status, coalesce(r.succeeded,0), coalesce(r.failed,0), r.last_success
            FROM ladder_schedule s LEFT JOIN ladder_refresh_state r ON r.revision=s.revision WHERE s.id = 1
            """, row => new LadderRefreshScheduleDto(
                row.GetBoolean(0), row.GetString(1), row.GetInt32(2), row.GetNullableString(3),
                row.GetString(4), row.GetInt64(5).ToString(CultureInfo.InvariantCulture), row.GetString(6),
                NextRunAt: row.GetNullableString(7), LastRunAt: row.GetNullableString(8), LastStatus: row.GetNullableString(9),
                Succeeded: row.GetInt32(10), Failed: row.GetInt32(11), LastSucceededAt: row.GetNullableString(12)),
            cancellationToken: ct).ConfigureAwait(false)
            ?? new LadderRefreshScheduleDto(false, "interval", 300, null, "Asia/Shanghai", "0",
                DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// 在立即写事务中核对修订号并保存调度, 冲突或取消时回滚
    /// </summary>
    /// <param name="input">更新载荷</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="first">内核确认的首个计划检查时刻</param>
    /// <returns>保存后的调度配置</returns>
    public async Task<LadderRefreshScheduleDto> SaveScheduleAsync(LadderRefreshScheduleUpdateRequest input, CancellationToken ct, DateTimeOffset? first = null)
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
            await tx.ExecuteAsync("""
                INSERT INTO ladder_refresh_state(id,revision,next_run) VALUES(1,$rev,$next)
                ON CONFLICT(id) DO UPDATE SET revision=$rev,next_run=$next
                """, parameters =>
            {
                parameters.AddWithValue("$rev", nextRev);
                parameters.AddWithValue("$next", (object?)first?.ToString("O", CultureInfo.InvariantCulture) ?? DBNull.Value);
            }, token).ConfigureAwait(false);
            return new LadderRefreshScheduleDto(
                input.AutoRefreshEnabled,
                input.ScheduleKind,
                input.IntervalSeconds,
                input.CronExpression,
                input.TimeZoneId,
                nextRev.ToString(CultureInfo.InvariantCulture),
                now,
                Synced: true, NextRunAt: first?.ToString("O", CultureInfo.InvariantCulture));
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 记录实际巡检结果, 旧回调不得覆盖更新后的计划
    /// </summary>
    /// <param name="plan">当前计划版本</param>
    /// <param name="now">实际检查时刻</param>
    /// <param name="next">下次计划时刻</param>
    /// <param name="status">不含地址或异常文本的结果标识</param>
    /// <param name="succeeded">成功项目数</param>
    /// <param name="failed">失败项目数</param>
    /// <param name="ct">写入取消信号</param>
    /// <returns>保存结果的任务</returns>
    internal Task RecordRefreshAsync(LadderRefreshScheduleDto plan, DateTimeOffset now, DateTimeOffset next,
        string status, int succeeded, int failed, CancellationToken ct) =>
        _database.ExecuteWriteAsync("""
            UPDATE ladder_refresh_state SET next_run=$next,last_run=$now,status=$status,succeeded=$ok,failed=$failed,
                last_success=CASE WHEN $ok>0 THEN $now ELSE last_success END
            WHERE id=1 AND revision=$rev
            """, p =>
        {
            p.AddWithValue("$rev", plan.Revision);
            p.AddWithValue("$next", next.ToString("O", CultureInfo.InvariantCulture));
            p.AddWithValue("$now", now.ToString("O", CultureInfo.InvariantCulture));
            p.AddWithValue("$status", status);
            p.AddWithValue("$ok", succeeded);
            p.AddWithValue("$failed", failed);
        }, ct);
}
