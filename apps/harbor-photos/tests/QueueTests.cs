using System.Text.Json.Nodes;
using MistyBerry.Sqlite;
using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 验证独立写入器竞争, 失败隔离与人工恢复
/// </summary>
public sealed class QueueTests
{
    /// <summary>
    /// 对同一私库模拟两位工作器和持续失败的单个原件
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task LockContentionAndPoisonWorkDoNotLoseOtherItems()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(root.FullName, "photos.db");
            using var db = new SqliteDatabase(path);
            using var second = new SqliteDatabase(path, busyTimeoutMs: 100);
            var store = new PhotoStore(db);
            var other = new PhotoStore(second);
            await store.InitializeAsync();
            var grants = JsonNode.Parse("""[{"id":"a","account":1,"root":"/a","expires":9999999999999}]""")!.AsArray();
            await db.ExecuteInWriteTransactionAsync(async (tx, ct) =>
            {
                await tx.ExecuteAsync("DELETE FROM sources", cancellationToken: ct);
                var failure = await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(
                    () => other.ReconcileAsync(grants, ct, 1, 2));
                Assert.Equal(5, failure.SqliteErrorCode);
                return true;
            });
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM progress"));
            await store.ReconcileAsync(grants, default, 1, 2);
            await store.ReconcileAsync(grants, default, 8, 9);
            await other.ReconcileAsync([], default, 1, 2);
            Assert.Equal(1, await db.QueryScalarInt64Async("SELECT resyncs FROM progress"));
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var claims = await Task.WhenAll(Task.Run(() => other.ClaimAsync(now, default)),
                Task.Run(() => store.ClaimAsync(now, default)));
            var scan = Assert.Single(claims, x => x is not null)!;
            Assert.True(await store.RenewAsync(scan, now + 20000, default));
            Assert.Null(await other.ClaimAsync(now + 31000, default));
            var files = JsonNode.Parse("""[{"path":"x.jpg","modified":3,"size":2},{"path":"y.jpg","modified":4,"size":2}]""")!.AsArray();
            Assert.True(await store.CompleteAsync(scan, files, now + 32000, default));
            Assert.False(await other.RenewAsync(scan, now + 33000, default));
            var space = new FeatureSpace(1, "a", "image", new string('a', 64), 3);
            var index = store.Features;
            Assert.Equal(2, await index.ScheduleAsync(space, default));
            Assert.Equal(0, await other.Features.ScheduleAsync(space, default));
            var poison = (await index.TakeAsync(space, now, default))!;
            Assert.Equal(1, await index.RetryAsync(poison, now, default));
            var good = (await other.Features.TakeAsync(space, now, default))!;
            Assert.NotEqual(good.Id, poison.Id);
            Assert.Equal(1, await other.Features.PutAsync(space, good, [1, 2, 3], default));
            for (var attempt = 1; attempt < 5; attempt++)
            {
                now += 90000;
                var retry = (await index.TakeAsync(space, now, default))!;
                Assert.Equal(poison.Id, retry.Id);
                Assert.Equal(0, await index.RetryAsync(poison, now, default));
                Assert.Equal(1, await index.RetryAsync(retry, now, default));
            }
            Assert.Null(await index.TakeAsync(space, now + 90000, default));
            await store.ChangeAsync("a", 1, false, default);
            var replay = (await index.TakeAsync(space, now, default))!;
            Assert.Equal(poison.Id, replay.Id);
            await store.ReconcileAsync([], default, 9, 10);
            Assert.Equal(0, await index.PutAsync(space, replay, [1, 2, 3], default));
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM model_work"));
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM features"));
        }
        finally
        {
            root.Delete(true);
        }
    }
}
