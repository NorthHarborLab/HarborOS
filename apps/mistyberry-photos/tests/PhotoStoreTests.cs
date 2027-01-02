using System.Text.Json.Nodes;
using MistyBerry.Sqlite;
using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 验证目录任务跨重启恢复和授权清理
/// </summary>
public sealed class PhotoStoreTests
{
    /// <summary>
    /// 对照完整分词, 短词匹配与关闭分词后的快照恢复
    /// </summary>
    /// <returns>异步验收任务</returns>
    [Fact]
    public async Task SearchFallsBackAndRebuildsAfterSnapshot()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            Assert.True(store.FullText);
            await store.ReconcileAsync(JsonNode.Parse("""[{"id":"a","account":1,"expires":9999999999999}]""")!.AsArray(), default);
            var files = JsonNode.Parse("""[{"path":"相册/登山照\"片.jpg","modified":3,"size":2}]""")!.AsArray();
            var lease = Assert.IsType<ScanLease>(await store.ClaimAsync(1, default));
            Assert.True(await store.CompleteAsync(lease, files, 2, default));
            Assert.Single(await store.FindAsync(1, "a", "登山照", files, default));
            Assert.Single(await store.FindAsync(1, "a", "照\"片", files, default));
            Assert.Single(await store.FindAsync(1, "a", "山", files, default));
            Assert.Empty(await store.FindAsync(1, "a", "山 OR jpg", files, default));
            var path = Path.Combine(root.FullName, "snapshot.db");
            await db.VacuumIntoAsync(path);
            using var copy = new SqliteDatabase(path);
            var restored = new PhotoStore(copy);
            await restored.InitializeAsync(false);
            Assert.False(restored.FullText);
            Assert.Single(await restored.FindAsync(1, "a", "登山照", files, default));
            var next = Assert.IsType<ScanLease>(await restored.ClaimAsync(70000, default));
            files[0]!["path"] = "新的照片.jpg";
            Assert.True(await restored.CompleteAsync(next, files, 70001, default));
            await restored.InitializeAsync();
            Assert.Single(await restored.FindAsync(1, "a", "新的照片", files, default));
            await restored.ChangeAsync("a", 1, true, default);
            Assert.Equal(0, await copy.QueryScalarInt64Async("SELECT count(*) FROM path_search WHERE path_search MATCH '新的照片'"));
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 复现租约抢占, 重放, 跨账号与撤权并发
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task RestartAndRevokeFenceOldWorkers()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(root.FullName, "photos.db");
            var grants = JsonNode.Parse("""[{"id":"a","account":1,"root":"/a","expires":999999}]""")!.AsArray();
            var files = JsonNode.Parse("""[{"path":"x.jpg","modified":3,"size":2,"key":"version"}]""")!.AsArray();
            ScanLease old;
            using (var first = new SqliteDatabase(path))
            {
                var original = new PhotoStore(first);
                await original.InitializeAsync();
                await original.ReconcileAsync(grants, default);
                old = Assert.IsType<ScanLease>(await original.ClaimAsync(1, default));
                Assert.Null(await original.ClaimAsync(2, default));
            }
            using var db = new SqliteDatabase(path);
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            var next = Assert.IsType<ScanLease>(await store.ClaimAsync(31000, default));
            Assert.False(await store.CompleteAsync(old, files, 31001, default));
            Assert.True(await store.CompleteAsync(next, files, 31001, default));
            Assert.False(await store.CompleteAsync(next, files, 31002, default));
            Assert.Empty(await store.StatusAsync(2, grants, default));
            Assert.Equal(1, (await store.StatusAsync(1, grants, default))[0]!["count"]!.GetValue<long>());
            await store.ChangeAsync("a", 2, true, default);
            var last = Assert.IsType<ScanLease>(await store.ClaimAsync(95000, default));
            await store.ReconcileAsync([], default);
            Assert.False(await store.CompleteAsync(last, files, 95001, default));
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM assets"));
            Assert.Equal(1, await db.QueryScalarInt64Async("SELECT count(*) FROM cleanup"));
            await store.ReconcileAsync(grants, default);
            Assert.Null(await store.ClaimAsync(96000, default));
        }
        finally
        {
            root.Delete(true);
        }
    }
}
