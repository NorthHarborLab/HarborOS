using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.Sqlite;
using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 验证按账号保存的并发上限, 旧库迁移与同账号多目录调度
/// </summary>
public sealed class ProcessingLimitTests
{
    /// <summary>
    /// 旧库迁移中断回滚后可恢复, 改动一个并发数或仅暂停时保留其他选项和旧版写入能力
    /// </summary>
    /// <returns>异步迁移及重开检查任务</returns>
    [Fact]
    public async Task LimitsSurviveUpgradePartialUpdatesAndRestart()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(root.FullName, "photos.db");
            using (var db = new SqliteDatabase(path))
            {
                var migrations = SqliteEmbeddedMigrations.LoadFromAssembly(typeof(PhotoStore).Assembly, "MistyBerry.Photos.Server.Migrations.");
                var previous = migrations.Where(m => m.Version <= 16).ToArray();
                await db.ApplyMigrationsAsync(previous);
                await db.ExecuteWriteAsync("INSERT INTO preferences VALUES(1,1,64,8192)");
                var next = migrations.Single(m => m.Version == 17);
                var interrupted = next with { Sql = next.Sql + "\nINSERT INTO missing_table VALUES(1);" };
                await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() =>
                    db.ApplyMigrationsAsync([.. previous, interrupted]));
                Assert.Equal(16, await db.QueryScalarInt64Async("SELECT max(version) FROM _schema_migrations"));
                Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM sqlite_schema WHERE name='processing_limits'"));

                var store = new PhotoStore(db);
                await store.InitializeAsync();
                var initial = await store.SettingsAsync(1, null, default);
                Assert.Equal(2, initial["concurrency"]!.GetValue<long>());
                Assert.Equal(2, initial["scanConcurrency"]!.GetValue<long>());
                Assert.True(initial["paused"]!.GetValue<bool>());
                Assert.Equal(8192, initial["quota"]!.GetValue<long>());
                Assert.Equal(64, initial["flags"]!.GetValue<long>());
                await store.SettingsAsync(1, JsonNode.Parse("""{"flags":64,"quota":8192,"concurrency":4,"scanConcurrency":1}""")!.AsObject(), default);
                Assert.Equal((4, 1), await store.ReadConcurrencyAsync(1, default));
                Assert.Equal((2, 2), await store.ReadConcurrencyAsync(2, default));
                await store.SettingsAsync(1, new JsonObject { ["paused"] = false }, default);
                await store.SettingsAsync(1, new JsonObject { ["flags"] = 64, ["quota"] = 1024 }, default);
                Assert.Equal((4, 1), await store.ReadConcurrencyAsync(1, default));
                await store.SettingsAsync(1, new JsonObject { ["scanConcurrency"] = 3 }, default);
                await store.SettingsAsync(2, new JsonObject { ["concurrency"] = 1 }, default);
                await db.ExecuteWriteAsync("INSERT INTO preferences VALUES(2,1,0,64)");
            }
            using var reopened = new SqliteDatabase(path);
            var restored = new PhotoStore(reopened);
            await restored.InitializeAsync();
            Assert.Equal((4, 3), await restored.ReadConcurrencyAsync(1, default));
            Assert.Equal((1, 2), await restored.ReadConcurrencyAsync(2, default));
            var state = await restored.SettingsAsync(1, null, default);
            Assert.False(state["paused"]!.GetValue<bool>());
            Assert.Equal(1024, state["quota"]!.GetValue<long>());
            Assert.Equal(64, state["flags"]!.GetValue<long>());
            Assert.Equal(4, state["concurrency"]!.GetValue<long>());
            Assert.Equal(3, state["scanConcurrency"]!.GetValue<long>());
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 非整数或越界的任一并发数使整个请求失败, 不允许顺带覆盖原配置
    /// </summary>
    /// <returns>拒绝路径检查任务</returns>
    [Fact]
    public async Task MalformedLimitsDoNotChangeOtherOptions()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            foreach (var key in new[] { "concurrency", "scanConcurrency" })
            {
                foreach (var raw in new[] { "null", "-1", "0", "5", "2.5", "2147483648", "true", "\"2\"", "[]", "{}" })
                {
                    var request = new JsonObject { ["flags"] = 64, ["quota"] = 16, ["concurrency"] = 4, ["scanConcurrency"] = 4 };
                    request[key] = JsonNode.Parse(raw);
                    await Assert.ThrowsAsync<ArgumentException>(() => store.SettingsAsync(1, request, default));
                }
            }
            Assert.Equal((2, 2), await store.ReadConcurrencyAsync(1, default));
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM preferences"));
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 读取器达到设定并发数方可放行, 不允许超发或因乱序完成改变合并顺序
    /// </summary>
    /// <param name="limit">单批并行读取目录的上限</param>
    /// <returns>异步限流验证任务</returns>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DirectoryReadersRespectLimit(int limit)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
            var store = new PhotoStore(db);
            var leases = Enumerable.Range(1, 8).Select(n => new ScanLease($"root{n}", 1, 1, "start")).ToArray();
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var active = 0;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var scans = await PhotoWorker.ReadBatchAsync(store, leases, limit, async (lease, ct) =>
            {
                var count = Interlocked.Increment(ref active);
                Assert.InRange(count, 1, limit);
                if (count == limit)
                {
                    ready.TrySetResult();
                }
                await ready.Task.WaitAsync(ct);
                Interlocked.Decrement(ref active);
                return new ScanResult(lease, [], "done", [], null);
            }, timeout.Token);
            Assert.Equal(leases, scans.Select(scan => scan.Lease));
            Assert.Equal(0, active);
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 仅预取同账号已到期的目录, 单个来源离线不丢弃同批其他结果, 限流和取消不提交部分进度
    /// </summary>
    /// <returns>租约和失败状态检查任务</returns>
    [Fact]
    public async Task DuePeersRespectOwnersLeasesAndBackoff()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await db.ExecuteWriteAsync("""
                INSERT INTO sources(id,account,expires,due,failures,lease) VALUES
                    ('a',1,$end,0,0,0), ('b',1,$end,0,0,0), ('c',1,$end,$end,0,0),
                    ('d',1,$end,$end,1,0), ('e',1,$end,0,0,$end), ('f',2,$end,0,0,0), ('g',1,1,0,0,0);
                """, p => p.AddWithValue("$end", now + 60000));
            var primary = Assert.IsType<ScanLease>(await store.ClaimAsync(now, default));
            var peer = Assert.Single(await store.ClaimPeersAsync(primary, now, default, 3));
            Assert.Equal("b", peer.Id);
            var scans = await PhotoWorker.ReadBatchAsync(store, [primary, peer], 2, (lease, _) =>
                lease == primary ? throw new IOException() : Task.FromResult(new ScanResult(lease, [], "done", [], null)), default);
            Assert.Equal(peer, Assert.Single(scans).Lease);
            Assert.Equal(1, await db.QueryScalarInt64Async("SELECT failures FROM sources WHERE id='a'"));
            var remaining = Assert.Single(await store.ClaimPeersAsync(primary, now, default));
            Assert.Equal("c", remaining.Id);
            await Assert.ThrowsAsync<MistyBerrySdkException>(() => PhotoWorker.ReadBatchAsync(store, [peer, remaining], 2,
                (_, _) => throw new MistyBerrySdkException(429, "busy", "busy"), default));
            using var stop = new CancellationTokenSource();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PhotoWorker.ReadBatchAsync(store, [peer, remaining], 2,
                (lease, _) =>
                {
                    stop.Cancel();
                    return Task.FromResult(new ScanResult(lease, [], "cancelled", [], null));
                }, stop.Token));
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM sources WHERE cursor<>'start'"));
            Assert.True(await store.CommitScansAsync(scans, now, default));
            Assert.Equal(1, await db.QueryScalarInt64Async("SELECT count(*) FROM sources WHERE id='b' AND cursor='done' AND failures=0"));
        }
        finally
        {
            root.Delete(true);
        }
    }
}
