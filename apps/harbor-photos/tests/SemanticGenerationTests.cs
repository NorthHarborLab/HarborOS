using System.Text.Json.Nodes;
using MistyBerry.Sqlite;
using MistyBerry.Vector;
using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 用隔离私库核对真实调度器的图文索引代次和各路授权排名
/// </summary>
public sealed class SemanticGenerationTests
{
    /// <summary>
    /// 创建分属不同账号的两份有效授权, 不读取宿主机图库
    /// </summary>
    /// <param name="db">测试私库</param>
    /// <returns>开启图文用途的相册实例</returns>
    private static async Task<PhotoStore> CreateAsync(SqliteDatabase db)
    {
        var store = new PhotoStore(db);
        await store.InitializeAsync(false);
        await store.ReconcileAsync(JsonNode.Parse("""
            [{"id":"a","account":1,"expires":9999999999999,"derive":true,"preview":true,"media":true},
             {"id":"b","account":2,"expires":9999999999999,"derive":true,"preview":true,"media":true}]
            """)!.AsArray(), default);
        await store.ConfigureSemanticAsync(1, true, default);
        await store.ConfigureSemanticAsync(2, true, default);
        return store;
    }

    /// <summary>
    /// 验证旧版已授权索引经过迁移中断仍可读, 回退原有分类后能重建及释放旧代
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task MigratesOriginalVectorsAtomicallyAndKeepsOneAfterCleanup()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
            var migrations = SqliteEmbeddedMigrations.LoadFromAssembly(typeof(PhotoStore).Assembly, "MistyBerry.Photos.Server.Migrations.");
            var previous = migrations.Where(m => m.Version <= 17).ToArray();
            var update = migrations.Single(m => m.Version == 18);
            await db.ApplyMigrationsAsync(previous);
            var vector = new float[512];
            vector[4] = 1;
            await db.ExecuteWriteAsync("""
                INSERT INTO sources(id,account,expires,derive,media,preview) VALUES('a',1,9999999999999,1,1,1);
                INSERT INTO assets(source,path,version,fingerprint) VALUES('a','1.jpg','1/1',printf('%064x',1));
                INSERT INTO semantic_settings VALUES(1,13,$model);
                INSERT INTO semantic_images VALUES(1,1,$feature,7);
                UPDATE renders SET done=257;
                """, p =>
            {
                p.AddWithValue("$model", ClipModel.Model);
                p.AddWithValue("$feature", ExactSearch.Encode(vector));
            });
            var interrupted = update with { Sql = update.Sql + "\nINSERT INTO missing_table VALUES(1);" };
            await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() =>
                db.ApplyMigrationsAsync([.. previous, interrupted]));
            Assert.Equal(17, await db.QueryScalarInt64Async("SELECT max(version) FROM _schema_migrations"));
            Assert.Equal(7, await db.QueryScalarInt64Async("SELECT category FROM semantic_images"));
            var store = new PhotoStore(db);
            await store.InitializeAsync(false);
            Assert.Single(await store.SemanticMatchesAsync(1, 13, vector, default));
            Assert.Null(await store.NextAsync(default));
            foreach (var action in new[] { "rollback", "dropBackup" })
            {
                var state = (await store.SemanticStateAsync(1, default))!;
                Assert.True(await store.ChangeSemanticAsync(1, "rebuild", state["ticket"]!.ToString(), default));
                var job = Assert.IsType<RenderJob>(await store.NextAsync(default));
                Assert.True(await store.SaveSemanticAsync(job, vector, 2, default));
                Assert.True(await store.ChangeSemanticAsync(1, "activate", job.Revision.ToString(), default));
                Assert.Equal(2, await db.QueryScalarInt64Async("SELECT category FROM semantic_images"));
                var backup = (await store.SemanticStateAsync(1, default))!;
                Assert.True(await store.ChangeSemanticAsync(1, action, backup["ticket"]!.ToString(), default));
                Assert.Equal(action == "rollback" ? 7 : 2, await db.QueryScalarInt64Async("SELECT category FROM semantic_images"));
                Assert.Equal(1, await db.QueryScalarInt64Async("SELECT count(*) FROM semantic_vectors"));
                Assert.Null(await store.NextAsync(default));
            }
            var current = (await store.SemanticStateAsync(1, default))!;
            Assert.True(await store.ChangeSemanticAsync(1, "rebuild", current["ticket"]!.ToString(), default));
            var inFlight = Assert.IsType<RenderJob>(await store.NextAsync(default));
            await store.ReconcileAsync([], default);
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM semantic_vectors"));
            Assert.False(await store.SaveSemanticAsync(inFlight, vector, 2, default));
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 核对后台阶段追平, 旧窗口拒绝, 隔离双删与回退缺项续算
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task RebuildResumesRechecksCoverageAndRollsBack()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(root.FullName, "photos.db");
            var vector = new float[512];
            vector[0] = 1;
            string ticket;
            long original;
            using (var first = new SqliteDatabase(path))
            {
                var active = await CreateAsync(first);
                await first.ExecuteWriteAsync("""
                    INSERT INTO assets(source,path,version,fingerprint) VALUES('a','1.jpg','1/1',printf('%064x',1));
                    UPDATE renders SET done=1;
                    INSERT INTO annotations(source,path,favorite) VALUES('a','1.jpg',1);
                    """);
                var job = Assert.IsType<RenderJob>(await active.NextAsync(default));
                original = job.Revision;
                Assert.True(await active.SaveSemanticAsync(job, vector, 1, default));
                var state = (await active.SemanticStateAsync(1, default))!;
                var old = state["ticket"]!.ToString();
                Assert.False(await active.ChangeSemanticAsync(2, "rebuild", old, default));
                Assert.True(await active.ChangeSemanticAsync(1, "rebuild", old, default));
                Assert.False(await active.SaveSemanticAsync(job, vector, 3, default));
                var pending = Assert.IsType<RenderJob>(await active.NextAsync(default));
                Assert.NotEqual(original, pending.Revision);
                ticket = (await active.SemanticStateAsync(1, default))!["ticket"]!.ToString();
                Assert.False(await active.ChangeSemanticAsync(1, "activate", ticket, default));
                Assert.True(await active.SaveSemanticAsync(pending, vector, 2, default));
                Assert.Equal(1, await first.QueryScalarInt64Async("SELECT category FROM semantic_images"));
                Assert.Single(await active.SemanticMatchesAsync(1, original, vector, default));
                Assert.Empty(await active.SemanticMatchesAsync(1, pending.Revision, vector, default));
            }
            using var db = new SqliteDatabase(path);
            var store = new PhotoStore(db);
            await store.InitializeAsync(false);
            Assert.Null(await store.NextAsync(default));
            await db.ExecuteWriteAsync("""
                INSERT INTO assets(source,path,version,fingerprint) VALUES('a','2.jpg','1/1',printf('%064x',2));
                UPDATE renders SET done=1 WHERE asset=2;
                """);
            Assert.False(await store.ChangeSemanticAsync(1, "activate", ticket, default));
            var extra = Assert.IsType<RenderJob>(await store.NextAsync(default));
            Assert.True(await store.SaveSemanticAsync(extra, vector, 2, default));
            Assert.True(await store.ChangeSemanticAsync(1, "activate", ticket, default));
            Assert.Equal(2, await db.QueryScalarInt64Async("SELECT count(*) FROM semantic_images WHERE category=2"));
            Assert.Empty(await store.SemanticMatchesAsync(1, original, vector, default));
            var items = JsonNode.Parse($$"""[{"source":"a","key":"{{1:x64}}"}]""")!.AsArray();
            await store.DecideAsync(1, items, "manual", default);
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM semantic_vectors WHERE asset=1"));
            var backup = (await store.SemanticStateAsync(1, default))!;
            Assert.Equal("backup", backup["phase"]!.ToString());
            Assert.True(await store.ChangeSemanticAsync(1, "rollback", backup["ticket"]!.ToString(), default));
            var rollback = await store.SemanticGenerationAsync(1, default);
            Assert.True(await store.ChangeSemanticAsync(1, "rollback", backup["ticket"]!.ToString(), default));
            Assert.Equal(rollback, await store.SemanticGenerationAsync(1, default));
            Assert.False(await store.ChangeSemanticAsync(1, "activate", ticket, default));
            Assert.Equal(1, await db.QueryScalarInt64Async("SELECT count(*) FROM semantic_transitions WHERE action='rollback'"));
            Assert.False(await store.SaveSemanticAsync(extra, vector, 2, default));
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM semantic_images"));
            Assert.Equal(1, await db.QueryScalarInt64Async("SELECT favorite FROM annotations"));
            var again = Assert.IsType<RenderJob>(await store.NextAsync(default));
            Assert.Equal(extra.Key, again.Key);
            Assert.True(await store.SaveSemanticAsync(again, vector, 1, default));
            var current = (await store.SemanticStateAsync(1, default))!;
            Assert.True(await store.ChangeSemanticAsync(1, "rebuild", current["ticket"]!.ToString(), default));
            var rebuild = Assert.IsType<RenderJob>(await store.NextAsync(default));
            Assert.True(await store.SaveSemanticAsync(rebuild, vector, 3, default));
            Assert.Equal(2, await db.QueryScalarInt64Async("SELECT count(*) FROM semantic_vectors"));
            await db.ExecuteWriteAsync("UPDATE sources SET derive=0 WHERE id='a'");
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM semantic_vectors"));
            Assert.False(await store.SaveSemanticAsync(rebuild, vector, 3, default));
            Assert.False(await store.ChangeSemanticAsync(1, "activate", rebuild.Revision.ToString(), default));
            Assert.True(await store.ChangeSemanticAsync(1, "cancelRebuild", rebuild.Revision.ToString(), default));
            await db.ExecuteWriteAsync("UPDATE sources SET derive=1 WHERE id='a'");
            Assert.NotNull(await store.NextAsync(default));
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 混合源中的坏视频不能进入图文覆盖, 旧槽和失败重试均不能伪装成新槽已追平
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task RebuildTracksActualNewSlotWithBrokenVideoAndTransientPhotoFailure()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
            var store = await CreateAsync(db);
            await store.SettingsAsync(1, new JsonObject { ["flags"] = 2, ["quota"] = 64 }, default);
            await db.ExecuteWriteAsync("""
                INSERT INTO assets(source,path,version,fingerprint) VALUES
                    ('a','山.jpg','1/1',printf('%064x',1)),('a','movie.mp4','1/1',printf('%064x',2));
                UPDATE renders SET done=3 WHERE asset=1;
                UPDATE renders SET failures=4 WHERE asset=2;
                """);
            var vector = new float[512];
            vector[0] = 1;
            var first = Assert.IsType<RenderJob>(await store.NextAsync(default));
            Assert.True(await store.SaveSemanticAsync(first, vector, 1, default));
            var old = (await store.SemanticStateAsync(1, default))!;
            Assert.True(await store.ChangeSemanticAsync(1, "rebuild", old["ticket"]!.ToString(), default));
            var pending = Assert.IsType<RenderJob>(await store.NextAsync(default));
            Assert.Equal(256, pending.Flags);
            Assert.Equal(first.Key, pending.Key);
            Assert.Equal(1, await store.DeferAsync(pending, default));
            Assert.Null(await store.NextAsync(default));
            var waiting = (await store.SemanticStateAsync(1, default))!;
            Assert.Equal(1, waiting["total"]!.GetValue<long>());
            Assert.Equal(0, waiting["ready"]!.GetValue<long>());
            Assert.Single(await store.SemanticMatchesAsync(1, first.Revision, vector, default));
            var ticket = waiting["ticket"]!.ToString();
            Assert.False(await store.ChangeSemanticAsync(1, "activate", ticket, default));
            await db.ExecuteWriteAsync("UPDATE semantic_retries SET retry=0");
            Assert.Equal(pending, await store.NextAsync(default));
            Assert.True(await store.SaveSemanticAsync(pending, vector, 3, default));
            await db.ExecuteWriteAsync("""
                INSERT INTO assets(source,path,version,fingerprint) VALUES('a','broken.jpg','1/1',printf('%064x',3));
                INSERT INTO photo_details(asset,failure) VALUES(3,'decode');
                UPDATE renders SET failures=3 WHERE asset=3;
                """);
            Assert.False(await store.ChangeSemanticAsync(1, "activate", ticket, default));
            await db.ExecuteWriteAsync("UPDATE renders SET failures=4 WHERE asset=3; UPDATE photo_details SET failure='storage' WHERE asset=3;");
            Assert.False(await store.ChangeSemanticAsync(1, "activate", ticket, default));
            await db.ExecuteWriteAsync("UPDATE photo_details SET failure='decode' WHERE asset=3");
            var ready = (await store.SemanticStateAsync(1, default))!;
            Assert.Equal(1, ready["total"]!.GetValue<long>());
            Assert.Equal(1, ready["ready"]!.GetValue<long>());
            Assert.Equal(1, ready["unreadable"]!.GetValue<long>());
            Assert.Equal(1, (await store.SettingsAsync(1, null, default))["semanticTotal"]!.GetValue<long>());
            Assert.True(await store.ChangeSemanticAsync(1, "activate", ticket, default));
            Assert.Equal(3, await db.QueryScalarInt64Async("SELECT category FROM semantic_images"));
            Assert.Equal(4, await db.QueryScalarInt64Async("SELECT failures FROM renders WHERE asset=2"));
            await store.SettingsAsync(1, new JsonObject { ["flags"] = 2, ["quota"] = 64, ["retry"] = true }, default);
            var retried = (await store.SemanticStateAsync(1, default))!;
            Assert.Equal(2, retried["total"]!.GetValue<long>());
            Assert.Equal(0, retried["unreadable"]!.GetValue<long>());
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 两个账号各有一百五十个高分版本失效, 纯画面及融合均须与授权全集排序相同
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task RecoversEachRankingAfterOverOneHundredStaleVersions()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
            var store = await CreateAsync(db);
            var vector = new float[512];
            vector[0] = 1;
            var lower = new float[512];
            lower[1] = 1;
            await db.ExecuteWriteAsync("""
                WITH RECURSIVE seq(n) AS (SELECT 1 UNION ALL SELECT n+1 FROM seq WHERE n<380)
                INSERT INTO assets(source,path,version,fingerprint)
                SELECT id,'海/'||CASE WHEN n%2=0 THEN '海' ELSE '山' END||n||'.jpg','1/1',printf('%064x',n)
                FROM sources,seq ORDER BY id,n;
                INSERT INTO semantic_vectors(asset,owner,slot,feature,category)
                SELECT asset,owner,0,CASE WHEN fingerprint>printf('%064x',230) THEN $top ELSE $low END,NULL FROM semantic_assets;
                """, p =>
            {
                p.AddWithValue("$top", ExactSearch.Encode(vector));
                p.AddWithValue("$low", ExactSearch.Encode(lower));
            });
            foreach (var account in new[] { 1, 2 })
            {
                var source = account == 1 ? "a" : "b";
                var all = Enumerable.Range(1, 230).Select(n => source + n.ToString("x64")).ToArray();
                var allowed = all.ToHashSet();
                var names = all.Where((_, i) => i % 2 == 1).Reverse().ToArray();
                var generation = (await store.SemanticGenerationAsync(account, default))!.Value;
                foreach (var blend in new[] { false, true })
                {
                    var hits = await GalleryApi.RankSemanticAsync(store, account, generation, vector, "海", blend,
                        ["a", "b"], (page, _) =>
                        {
                            Assert.InRange(page.Count, 1, 100);
                            Assert.All(page, row => Assert.Equal(source, row!["source"]!.ToString()));
                            return Task.FromResult(new JsonArray([.. page
                                .Where(row => allowed.Contains(source + row!["key"]!.ToString())).Select(row => row!.DeepClone())]));
                        }, default);
                    var expected = blend ? FeatureIndex.Fuse(20, names, all.Reverse(), all) : all.Take(48);
                    Assert.Equal(expected, hits.Select(hit => hit!["id"]!.ToString()));
                }
            }
        }
        finally
        {
            root.Delete(true);
        }
    }
}
