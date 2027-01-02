using System.Text.Json.Nodes;
using MistyBerry.Sqlite;
using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 检验目录代次, 节点身份和文件版本共同约束人工整理的迁移范围
/// </summary>
public sealed class SourceMergeTests
{
    /// <summary>
    /// 创建文件服务清单中的一个测试版本
    /// </summary>
    /// <param name="name">文件相对路径</param>
    /// <param name="key">版本指纹</param>
    /// <param name="identity">物理节点标识</param>
    /// <returns>仅含一个版本的清单</returns>
    private static JsonArray FileRow(string name, string key, string identity) =>
        [new JsonObject { ["path"] = name, ["key"] = key, ["size"] = 42, ["modified"] = 7, ["identity"] = identity }];

    /// <summary>
    /// 确认改名和跨根移动保留人工相册及标注, 覆盖同名项则不继承
    /// </summary>
    /// <returns>异步检查任务</returns>
    [Fact]
    public async Task RebindsUniqueMovesButNeverSamePathReplacements()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(dir.FullName, "photos.db"));
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            await store.ReconcileAsync(JsonNode.Parse("""
                [{"id":"a","account":1,"expires":9999999999999},{"id":"b","account":1,"expires":9999999999999}]
                """)!.AsArray(), default);
            var first = Assert.IsType<ScanLease>(await store.ClaimAsync(1, default));
            var second = Assert.Single(await store.ClaimPeersAsync(first, 1, default));
            Assert.True(await store.CommitScansAsync([
                new(first, FileRow("old.jpg", "k1", "node"), "c1", null, "root"),
                new(second, [], "c2", null, "root2")
            ], 2, default));
            await db.ExecuteWriteAsync("""
                INSERT INTO annotations(source,path,tags,favorite) VALUES('a','old.jpg','["旅行"]',1);
                INSERT INTO albums(id,account,name) VALUES('book',1,'家庭');
                INSERT INTO album_items SELECT 'book',asset_id FROM assets;
                INSERT INTO features(source,path,version,kind,model,dimension,data)
                    SELECT source,path,version,'image','model',1,zeroblob(4) FROM assets;
                """);
            var same = Assert.IsType<ScanLease>(await store.ClaimAsync(70000, default));
            Assert.True(await store.CompleteAsync(same, FileRow("new.jpg", "k2", "node"), 70001, default, "c3", ["k1"]));
            Assert.Equal(1, await db.QueryScalarInt64Async("SELECT count(*) FROM annotations WHERE path='new.jpg' AND favorite=1"));
            Assert.Equal(1, await db.QueryScalarInt64Async("SELECT count(*) FROM path_search WHERE path_search MATCH 'new'"));
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM path_search WHERE path_search MATCH 'old'"));
            var dest = Assert.IsType<ScanLease>(await store.ClaimAsync(70001, default));
            var old = Assert.Single(await store.ClaimPeersAsync(dest, 70001, default));
            Assert.True(await store.CommitScansAsync([
                new(dest, FileRow("gallery/final.jpg", "k3", "node"), "c4", [], "root2"),
                new(old, [], "c5", ["k2"], "root")
            ], 70002, default));
            Assert.Equal(1, await db.QueryScalarInt64Async("SELECT count(*) FROM features WHERE source='b' AND path='gallery/final.jpg'"));
            Assert.Equal(1, await db.QueryScalarInt64Async("SELECT count(*) FROM album_items JOIN assets ON asset_id=asset WHERE source='b'"));
            Assert.Equal(1, await db.QueryScalarInt64Async("SELECT count(*) FROM annotations WHERE source='b' AND favorite=1"));
            await store.ChangeAsync("b", 1, false, default);
            var over = Assert.IsType<ScanLease>(await store.ClaimAsync(70003, default));
            Assert.True(await store.CompleteAsync(over, FileRow("gallery/final.jpg", "replacement", "other"), 70004, default));
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM album_items"));
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM annotations"));
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM features"));
        }
        finally
        {
            dir.Delete(true);
        }
    }

    /// <summary>
    /// 同授权续签后必须重新核验指纹, 离线或卷替换不误删, 撤销后重授不恢复旧许可
    /// </summary>
    /// <returns>异步检查任务</returns>
    [Fact]
    public async Task RenewalIsQuarantinedUntilVerification()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(dir.FullName, "photos.db"));
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            var grants = JsonNode.Parse("""[{"id":"old","lineage":"old","root":"/photos","account":1,"expires":9999999999999}]""")!.AsArray();
            await store.ReconcileAsync(grants, default);
            var lease = Assert.IsType<ScanLease>(await store.ClaimAsync(1, default));
            var files = FileRow("a.jpg", "k1", "node");
            Assert.True(await store.CommitScansAsync([new(lease, files, "c1", null, "drive")], 2, default));
            await db.ExecuteWriteAsync("INSERT INTO annotations(source,path,favorite) VALUES('old','a.jpg',1)");
            var offline = Assert.IsType<ScanLease>(await store.ClaimAsync(70001, default));
            Assert.False(await store.CommitScansAsync([new(offline, [], "c2", null, "mountpoint")], 70002, default));
            Assert.Equal(1, await db.QueryScalarInt64Async("SELECT count(*) FROM assets"));
            await store.FailAsync(offline, 70003, default);
            grants[0]!["id"] = "new";
            await store.ReconcileAsync(grants, default);
            Assert.Null(await store.PreviewKeyAsync("old", 1, "a.jpg", default));
            Assert.Null(await store.PreviewKeyAsync("new", 1, "a.jpg", default));
            var renewed = Assert.IsType<ScanLease>(await store.ClaimAsync(70004, default));
            Assert.Equal("drive", renewed.Volume);
            Assert.Equal(0, (await store.StatusAsync(1, grants, default))[0]!["count"]!.GetValue<long>());
            Assert.False(await store.CommitScansAsync([new(renewed, [], "c3", null, "mountpoint")], 70005, default));
            Assert.True(await store.CommitScansAsync([new(renewed, files, "c4", null, "drive")], 70006, default));
            Assert.Equal(1, (await store.StatusAsync(1, grants, default))[0]!["count"]!.GetValue<long>());
            Assert.Equal("k1", await store.PreviewKeyAsync("new", 1, "a.jpg", default));
            Assert.Equal(1, await db.QueryScalarInt64Async("SELECT count(*) FROM annotations WHERE source='new' AND favorite=1"));
            grants[0]!["id"] = "other";
            grants[0]!["lineage"] = "other";
            await store.ReconcileAsync(grants, default);
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM assets"));
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM annotations"));
        }
        finally
        {
            dir.Delete(true);
        }
    }

    /// <summary>
    /// 旧版图库升级后在首扫前续签仍按旧完成时间核验, 保留未变化的相册成员并剔除同名新版本
    /// </summary>
    /// <returns>异步迁移测试</returns>
    [Fact]
    public async Task LegacyClockSurvivesRenewalBeforeInitialScan()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(folder.FullName, "legacy.db"));
            var migrations = SqliteEmbeddedMigrations.LoadFromAssembly(typeof(PhotoStore).Assembly, "MistyBerry.Photos.Server.Migrations.");
            await db.ApplyMigrationsAsync(migrations.Take(4).ToArray());
            await db.ExecuteWriteAsync("""
                INSERT INTO sources(id,account,expires,completed) VALUES('old',1,9999999999999,1000);
                INSERT INTO assets(source,path,version,fingerprint) VALUES
                    ('old','original.jpg','7/42','old1'),('old','replaced.jpg','7/42','old2');
                INSERT INTO albums(id,account,name) VALUES('book',1,'家人');
                INSERT INTO album_items SELECT 'book',asset_id FROM assets;
                """);
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            var grants = JsonNode.Parse("""[{"id":"fresh","lineage":"old","root":"/photos","account":1,"expires":9999999999999}]""")!.AsArray();
            await store.ReconcileAsync(grants, default);
            var lease = Assert.IsType<ScanLease>(await store.ClaimAsync(1500, default));
            var files = FileRow("original.jpg", "current1", "stable");
            files[0]!["changed"] = "999/0/0";
            var replacement = FileRow("replaced.jpg", "current2", "new")[0]!.DeepClone();
            replacement["changed"] = "1001/0/0";
            files.Add(replacement);
            Assert.True(await store.CompleteAsync(lease, files, 1501, default));
            Assert.Equal(2, await db.QueryScalarInt64Async("SELECT count(*) FROM assets WHERE source='fresh'"));
            Assert.Equal(1, await db.QueryScalarInt64Async("SELECT count(*) FROM album_items"));
            Assert.Equal(1, await db.QueryScalarInt64Async("""
                SELECT count(*) FROM album_items JOIN assets ON asset=asset_id WHERE fingerprint='current1'
                """));
        }
        finally
        {
            folder.Delete(true);
        }
    }
}
