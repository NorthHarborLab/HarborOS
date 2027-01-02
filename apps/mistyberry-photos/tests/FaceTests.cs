using System.Text.Json.Nodes;
using MistyBerry.Sqlite;
using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 验证逐脸编辑, 恢复和隐私隔离, 仅使用合成观测
/// </summary>
public sealed class FaceTests
{
    /// <summary>
    /// 加入两张照片和两个同名手工标记, 验证合并后框可区分且撤销能跨重启
    /// </summary>
    /// <returns>本地临时相册测试任务</returns>
    [Fact]
    public async Task SamePhotoCanKeepBothFacesAndUndoAfterReopen()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(root.FullName, "faces.db");
            string first, second, face;
            var undo = new JsonObject { ["action"] = "undo" };
            var grants = Sources();
            using (var db = new SqliteDatabase(path))
            {
                var store = new PhotoStore(db);
                await PrepareAsync(store);
                foreach (var offset in new[] { 0d, 0.5d })
                {
                    var draw = new JsonObject
                    {
                        ["name"] = "林", ["action"] = "draw", ["crop"] = new JsonArray(offset, 0d, 0.5d, 0.5d),
                        ["source"] = "a", ["key"] = "x"
                    };
                    Assert.False(await store.OrganizeAsync(2, draw, default));
                    Assert.True(await store.OrganizeAsync(1, draw, default));
                }
                var marks = await MarksAsync(store);
                first = marks[0]!["id"]!.ToString();
                second = marks[1]!["id"]!.ToString();
                face = marks[0]!["face"]!.ToString();
                Assert.NotEqual(first, second);
                var edit = new JsonObject
                {
                    ["action"] = "profile", ["id"] = first, ["face"] = face,
                    ["name"] = "林", ["alias"] = "小林", ["target"] = second
                };
                Assert.True(await store.OrganizeAsync(1, edit, default));
                edit["action"] = "cover";
                Assert.True(await store.OrganizeAsync(1, edit, default));
                edit["action"] = "reject";
                Assert.True(await store.OrganizeAsync(1, edit, default));
                edit["action"] = "merge";
                Assert.False(await store.OrganizeAsync(1, edit, default));
                edit["override"] = true;
                Assert.False(await store.OrganizeAsync(2, edit, default));
                Assert.True(await store.OrganizeAsync(1, edit, default));
                var merged = await MarksAsync(store);
                Assert.Equal(2, merged.Select(m => m!["face"]!.ToString()).Distinct().Count());
                Assert.All(merged, m => Assert.Equal(second, m!["id"]!.ToString()));
            }
            using var reopened = new SqliteDatabase(path);
            var library = new PhotoStore(reopened);
            await library.InitializeAsync();
            Assert.False(await library.OrganizeAsync(2, undo, default));
            Assert.True(await library.OrganizeAsync(1, undo, default));
            Assert.False(await library.OrganizeAsync(1, undo, default));
            var mark = (await MarksAsync(library)).Single(m => m!["face"]!.ToString() == face)!;
            Assert.Equal(first, mark["id"]!.ToString());
            Assert.Equal("小林", mark["alias"]!.ToString());
            Assert.Equal(1, mark["cover"]!.GetValue<int>());
            Assert.False(await library.OrganizeAsync(1, new JsonObject
            {
                ["id"] = first, ["action"] = "merge", ["target"] = second
            }, default));
            var change = new JsonObject { ["action"] = "move", ["face"] = face, ["id"] = first, ["target"] = second };
            Assert.True(await library.OrganizeAsync(1, change, default));
            change["id"] = second;
            change["action"] = "split";
            Assert.True(await library.OrganizeAsync(1, change, default));
            Assert.Equal(2, (await MarksAsync(library)).Select(x => x!["id"]!.ToString()).Distinct().Count());
            Assert.True(await library.OrganizeAsync(1, undo, default));
            Assert.Equal(1, await reopened.QueryScalarInt64Async("SELECT count(*) FROM people"));
            change["action"] = "dismiss";
            Assert.True(await library.OrganizeAsync(1, change, default));
            Assert.Single(await MarksAsync(library));
            Assert.Equal(2, (await MarksAsync(library, true)).Count);
            change["action"] = "restore";
            Assert.True(await library.OrganizeAsync(1, change, default));
            change["action"] = "hide";
            Assert.True(await library.OrganizeAsync(1, change, default));
            Assert.Empty(await MarksAsync(library));
            Assert.Empty((await library.PageAsync(2, null, grants, default, true)).Rows);
            change["action"] = "show";
            Assert.True(await library.OrganizeAsync(1, change, default));
            Assert.Equal(2, (await MarksAsync(library)).Count);
            await library.ReconcileAsync([], default);
            Assert.Equal(0, await reopened.QueryScalarInt64Async("SELECT count(*) FROM face_undo"));
            Assert.Equal(0, await reopened.QueryScalarInt64Async("SELECT count(*) FROM people"));
            Assert.False(await library.OrganizeAsync(1, undo, default));
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 校验不可信检测只生成复核建议, 关闭用途后拒绝后台回写
    /// </summary>
    /// <returns>模拟相同描述向量的异步测试</returns>
    [Fact]
    public async Task CandidateReviewAndRevocationAreIsolated()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
            var store = new PhotoStore(db);
            await PrepareAsync(store);
            await store.SettingsAsync(1, new JsonObject { ["flags"] = 8, ["quota"] = 32 }, default);
            var vector = new JsonArray();
            for (var i = 0; i < 128; i++)
            {
                vector.Add((JsonNode)JsonValue.Create(0.012f));
            }
            var detection = new JsonObject { ["crop"] = new JsonArray(0d, 0d, 0.3d, 0.5d), ["descriptor"] = vector, ["quality"] = 80, ["review"] = false };
            var input = new JsonObject { ["faces"] = new JsonArray((JsonNode)detection), ["source"] = "a", ["key"] = "x" };
            Assert.True(await store.AnalyzeAsync(1, input, default, 8));
            input["key"] = "y";
            detection["review"] = true;
            Assert.True(await store.AnalyzeAsync(1, input, default, 8));
            Assert.Equal(2, await db.QueryScalarInt64Async("SELECT count(*) FROM people"));
            var rows = (await store.PageAsync(1, null, Sources(), default, true)).Rows;
            Assert.Equal(rows[1]["people"]![0]!["id"]!.ToString(), rows[0]["people"]![0]!["suggestion"]!.ToString());
            Assert.DoesNotContain("descriptor", rows[0].ToJsonString());
            Assert.Equal("review", rows[0]["people"]![0]!["publication"]!.ToString());
            Assert.All((await store.PageAsync(1, null, Sources(), default)).Rows,
                item => Assert.Empty(item["people"]!.AsArray()));
            var edit = new JsonObject
            {
                ["action"] = "crop", ["crop"] = new JsonArray(0.8d, 0.1d, 0.3d, 0.2d),
                ["face"] = rows[0]["people"]![0]!["face"]!.ToString(), ["id"] = rows[0]["people"]![0]!["id"]!.ToString()
            };
            await Assert.ThrowsAsync<ArgumentException>(() => store.OrganizeAsync(1, edit, default));
            edit["crop"] = new JsonArray(0.6d, 0.1d, 0.3d, 0.2d);
            Assert.True(await store.OrganizeAsync(1, edit, default));
            await store.SettingsAsync(1, new JsonObject { ["flags"] = 0, ["quota"] = 32 }, default);
            Assert.False(await store.AnalyzeAsync(1, input, default, 8));
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM face_undo"));
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM face_matches"));
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 从旧版同照同人主键升级后保留旧名和描述, 重启和补检都不会重复创建
    /// </summary>
    /// <returns>迁移测试任务</returns>
    [Fact]
    public async Task LegacyLabelsMigrateExactlyOnce()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "old.db"));
            var migrations = SqliteEmbeddedMigrations.LoadFromAssembly(typeof(PhotoStore).Assembly, "MistyBerry.Photos.Server.Migrations.");
            await db.ApplyMigrationsAsync(migrations.Take(4).ToArray());
            await db.ExecuteWriteAsync("""
                INSERT INTO sources(id,account,expires) VALUES('a',1,9999999999999);
                INSERT INTO assets(source,path,version,fingerprint) VALUES('a','one.jpg','3/2','x');
                INSERT INTO people VALUES('p',1,'陈');
                INSERT INTO face_matches VALUES(1,'p','old',zeroblob(512),'[0,0,0.4,0.4]');
                INSERT INTO media_labels(asset,faces_scanned) VALUES(1,1);
                """);
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            var first = Assert.Single(await MarksAsync(store))!;
            Assert.Equal("陈", first["name"]!.ToString());
            await store.InitializeAsync();
            var vector = new JsonArray();
            for (var i = 0; i < 128; i++)
            {
                vector.Add((JsonNode)JsonValue.Create(0.012f));
            }
            var detection = new JsonObject { ["crop"] = new JsonArray(0d, 0d, 0.4d, 0.4d), ["descriptor"] = vector };
            var input = new JsonObject
            {
                ["faces"] = new JsonArray((JsonNode)detection), ["source"] = "a", ["key"] = "x", ["recheck"] = true
            };
            Assert.True(await store.AnalyzeAsync(1, input, default));
            Assert.Equal(first["face"]!.ToString(), Assert.Single(await MarksAsync(store))!["face"]!.ToString());
            detection["crop"] = new JsonArray(0.5d, 0.5d, 0.4d, 0.4d);
            Assert.True(await store.AnalyzeAsync(1, input, default));
            Assert.Single(await MarksAsync(store));
            Assert.Equal(2, (await MarksAsync(store, true)).Count);
            Assert.Equal(1, await db.QueryScalarInt64Async("SELECT count(*) FROM face_matches WHERE model='old'"));
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 地名限授权账号可读, 关闭后台定位后移除个人别名
    /// </summary>
    /// <returns>本地地名测试任务</returns>
    [Fact]
    public async Task LocalPlaceNamesFollowLocationConsent()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "places.db"));
            var library = new PhotoStore(db);
            await PrepareAsync(library);
            await library.SettingsAsync(1, new JsonObject { ["flags"] = 4, ["quota"] = 32 }, default);
            var data = new JsonObject { ["source"] = "a", ["key"] = "x", ["place"] = "31.2°N 121.5°E" };
            Assert.True(await library.AnalyzeAsync(1, data, default, 4));
            var input = JsonNode.Parse("""{"places":[{"place":"31.2°N 121.5°E","name":"上海"}]}""")!.AsObject();
            Assert.False(await library.NamePlacesAsync(2, input, default));
            Assert.True(await library.NamePlacesAsync(1, input, default));
            var gallery = await library.PageAsync(1, null, Sources(), default);
            Assert.Equal("上海", gallery.Rows.Single(i => i["key"]!.ToString() == "x")["placeName"]!.ToString());
            await library.SettingsAsync(1, new JsonObject { ["flags"] = 0, ["quota"] = 32 }, default);
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM place_names"));
            Assert.False(await library.NamePlacesAsync(1, input, default));
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 标注样本近邻仅在同账号内排序, 清除后拒绝写回旧批次
    /// </summary>
    /// <returns>样本检索与隐私隔离测试任务</returns>
    [Fact]
    public async Task ExampleVectorsAreRankedAndErasedPerAccount()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "examples.db"));
            var library = new PhotoStore(db);
            await PrepareAsync(library);
            var items = JsonNode.Parse("""[{"source":"a","key":"x"},{"source":"a","key":"y"}]""")!.AsArray();
            for (var j = 0; j < items.Count; j++)
            {
                var vector = new JsonArray();
                for (var i = 0; i < 256; i++)
                {
                    vector.Add((JsonNode)JsonValue.Create(i == j ? 255 : 0));
                }
                items[j]!["vector"] = vector;
            }
            var generation = await library.BeginExamplesAsync(1, false, default);
            Assert.False(await library.SaveExamplesAsync(2, generation, items, default));
            Assert.True(await library.SaveExamplesAsync(1, generation, items, default));
            var samples = new JsonArray(items[1]!.DeepClone());
            var hits = await library.RankExamplesAsync(1, items, samples, null, default);
            Assert.Equal(2, hits.Count);
            Assert.Equal("ay", hits[0]!["id"]!.ToString());
            Assert.Equal(1d, hits[0]!["score"]!.GetValue<double>());
            Assert.Equal(0d, hits[1]!["score"]!.GetValue<double>());
            var probe = items[0]!["vector"]!.AsArray();
            Assert.Equal("ax", (await library.RankExamplesAsync(1, items, [], probe, default))[0]!["id"]!.ToString());
            Assert.Empty(await library.RankExamplesAsync(2, items, samples, probe, default));
            await library.BeginExamplesAsync(1, true, default);
            Assert.False(await library.SaveExamplesAsync(1, generation, items, default));
            Assert.Empty(await library.RankExamplesAsync(1, items, samples, probe, default));
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 检测器升级与回退跨代拒写且保留人工决定, 同一用户的前后台统一核验
    /// </summary>
    /// <returns>切换与过时结果隔离测试任务</returns>
    [Fact]
    public async Task DetectorRollbackRetainsCorrectionsAndRejectsPendingWrites()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "models.db"));
            var library = new PhotoStore(db);
            await PrepareAsync(library);
            Assert.Equal("tiny", (await library.FaceModelAsync(1, default))["detector"]!.ToString());
            Assert.True(await library.OrganizeAsync(1, new JsonObject
            {
                ["action"] = "draw", ["source"] = "a", ["key"] = "x", ["name"] = "林",
                ["crop"] = new JsonArray(0d, 0d, 0.3d, 0.5d)
            }, default));
            Assert.False(await library.SelectDetectorAsync(1, "external", 0, default));
            Assert.True(await library.SelectDetectorAsync(1, "ssd", 0, default));
            Assert.False(await library.SelectDetectorAsync(1, "tiny", 0, default));
            Assert.Equal("tiny", (await library.FaceModelAsync(2, default))["detector"]!.ToString());
            Assert.Equal("ssd", (await library.FaceModelAsync(1, default))["detector"]!.ToString());
            var analysis = new JsonObject { ["source"] = "a", ["key"] = "y", ["faces"] = new JsonArray() };
            Assert.False(await library.AnalyzeAsync(1, analysis, default));
            analysis["detector"] = "ssd";
            analysis["revision"] = 1L;
            Assert.True(await library.AnalyzeAsync(1, analysis, default));
            Assert.True(await library.SelectDetectorAsync(1, "tiny", 1, default));
            Assert.Equal("林", Assert.Single(await MarksAsync(library))!["name"]!.ToString());
            Assert.False(await library.AnalyzeAsync(1, analysis, default));
            analysis["detector"] = "tiny";
            Assert.False(await library.AnalyzeAsync(1, analysis, default));
            analysis["revision"] = 2L;
            Assert.True(await library.AnalyzeAsync(1, analysis, default));
            await library.SettingsAsync(1, new JsonObject { ["flags"] = 8, ["quota"] = 16 }, default);
            await library.SettingsAsync(1, new JsonObject { ["flags"] = 0, ["quota"] = 16 }, default);
            Assert.False(await library.AnalyzeAsync(1, analysis, default));
            Assert.Equal(3, (await library.FaceModelAsync(1, default))["revision"]!.GetValue<long>());
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 构建仅允许测试账号访问的来源
    /// </summary>
    /// <returns>未过期的模拟授权</returns>
    private static JsonArray Sources() =>
        JsonNode.Parse("""[{"id":"a","account":1,"derive":true,"media":true,"preview":true,"expires":9999999999999}]""")!.AsArray();

    /// <summary>
    /// 写入两个有效版本并完成首次扫描
    /// </summary>
    /// <param name="store">临时相册</param>
    /// <returns>扫描任务</returns>
    private static async Task PrepareAsync(PhotoStore store)
    {
        await store.InitializeAsync();
        await store.ReconcileAsync(Sources(), default);
        var lease = Assert.IsType<ScanLease>(await store.ClaimAsync(1, default));
        var files = JsonNode.Parse("""
            [{"path":"one.jpg","modified":3,"size":2,"key":"x"},{"path":"two.png","modified":100000,"size":2,"key":"y"}]
            """)!.AsArray();
        Assert.True(await store.CompleteAsync(lease, files, 2, default));
    }

    /// <summary>
    /// 读取第一张照片的逐脸标记
    /// </summary>
    /// <param name="store">临时相册</param>
    /// <param name="review">是否打开本人复核界面</param>
    /// <returns>标记清单</returns>
    private static async Task<JsonArray> MarksAsync(PhotoStore store, bool review = false) =>
        (await store.PageAsync(1, null, Sources(), default, review)).Rows.Single(x => x["key"]!.ToString() == "x")["people"]!.AsArray();

    /// <summary>
    /// 只有独立照片的可靠重复观测或人工决定能进入普通列表, 重算不重置其他模型位
    /// </summary>
    /// <returns>跨照片匹配, 重启续跑及重算授权测试任务</returns>
    [Fact]
    public async Task PublicationRequiresRepeatAndRescanRetainsManualEdits()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(root.FullName, "people.db");
            var input = JsonNode.Parse("""{"source":"a","key":"x","faces":[{"crop":[0.2,0.2,0.4,0.4],"quality":72,"review":false}]}""")!.AsObject();
            input["faces"]![0]!["descriptor"] = JsonNode.Parse("[" + string.Join(',', Enumerable.Repeat("0.125", 128)) + "]");
            using (var db = new SqliteDatabase(path))
            {
                var store = new PhotoStore(db);
                await PrepareAsync(store);
                Assert.False(await store.RebuildFacesAsync(1, 0, default));
                await store.SettingsAsync(1, new JsonObject { ["flags"] = 8, ["quota"] = 32 }, default);
                Assert.True(await store.AnalyzeAsync(1, input, default, 8));
                Assert.Empty(await MarksAsync(store));
                Assert.Equal("single", Assert.Single(await MarksAsync(store, true))!["publication"]!.ToString());
                input["key"] = "y";
                Assert.True(await store.AnalyzeAsync(1, input, default, 8));
                Assert.Equal("person", Assert.Single(await MarksAsync(store))!["publication"]!.ToString());
                await db.ExecuteWriteAsync("UPDATE assets SET fingerprint=NULL WHERE path='two.png'");
                Assert.Empty(await MarksAsync(store));
                await db.ExecuteWriteAsync("UPDATE assets SET fingerprint='y' WHERE path='two.png'; UPDATE renders SET done=done|1;");
                Assert.True(await store.OrganizeAsync(1, JsonNode.Parse("""
                    {"action":"draw","source":"a","key":"x","name":"林","crop":[0,0,0.1,0.1]}
                    """)!.AsObject(), default));
                var manual = (await MarksAsync(store)).Single(x => x!["name"]?.ToString() == "林")!;
                var profile = new JsonObject
                {
                    ["action"] = "profile", ["name"] = "林", ["alias"] = "小林", ["id"] = manual["id"]!.ToString()
                };
                Assert.True(await store.OrganizeAsync(1, profile, default));
                Assert.False(await store.RebuildFacesAsync(2, 0, default));
                Assert.True(await store.RebuildFacesAsync(1, 0, default));
                Assert.False(await store.RebuildFacesAsync(1, 0, default));
                Assert.Equal("小林", Assert.Single(await MarksAsync(store))!["alias"]!.ToString());
                Assert.Equal(2, await db.QueryScalarInt64Async("SELECT count(*) FROM renders WHERE done=1"));
                Assert.False(await store.AnalyzeAsync(1, input, default, 8));
                input["revision"] = 1L;
                input["faces"] = new JsonArray();
                Assert.True(await store.AnalyzeAsync(1, input, default, 8));
            }
            using var reopened = new SqliteDatabase(path);
            var library = new PhotoStore(reopened);
            await library.InitializeAsync();
            Assert.Equal(1, await reopened.QueryScalarInt64Async("SELECT count(*) FROM renders WHERE done=9"));
            input["key"] = "x";
            Assert.True(await library.AnalyzeAsync(1, input, default, 8));
            Assert.Equal(1, await reopened.QueryScalarInt64Async("SELECT count(*) FROM face_matches"));
            Assert.Equal("小林", Assert.Single(await MarksAsync(library))!["alias"]!.ToString());
            Assert.True(await library.OrganizeAsync(1, new JsonObject { ["action"] = "undo" }, default));
            Assert.Equal("林", Assert.Single(await MarksAsync(library))!["name"]!.ToString());
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 旧版无人工决定的框先隔离再重算, 迁移不破坏名称, 别名, 封面, 剔除及其他完成位
    /// </summary>
    /// <returns>从上一版真实结构迁移的测试任务</returns>
    [Fact]
    public async Task PublicationUpgradeQuarantinesOnlyDisposableObservations()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "old.db"));
            var migrations = SqliteEmbeddedMigrations.LoadFromAssembly(typeof(PhotoStore).Assembly, "MistyBerry.Photos.Server.Migrations.");
            await db.ApplyMigrationsAsync(migrations.Take(18).ToArray());
            await db.ExecuteWriteAsync("""
                INSERT INTO sources(id,account,expires,derive) VALUES('a',1,9999999999999,1);
                INSERT INTO assets(source,path,version,fingerprint) VALUES('a','one.jpg','3/2','x');
                INSERT INTO people(id,account,name,alias,cover,hidden) VALUES
                  ('a1',1,NULL,NULL,NULL,0),('a2',1,'林','小林','f2',0),('a3',1,NULL,NULL,NULL,1),
                  ('a4',1,NULL,NULL,NULL,0),('a5',1,NULL,NULL,NULL,0),('a6',1,NULL,NULL,NULL,0);
                INSERT INTO face_matches(face,asset,person,model,crop,confirmed,ignored)
                  SELECT 'f'||substr(id,2),1,id,'old','[0,0,0.5,0.5]',id='a4',id='a5' FROM people;
                INSERT INTO face_exclusions VALUES('a5','a6');
                INSERT INTO media_labels(asset,faces_scanned) VALUES(1,1);
                UPDATE renders SET done=15;
                """);
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            Assert.Equal(1, await db.QueryScalarInt64Async("SELECT count(*) FROM replaceable_faces"));
            Assert.Equal(1, await db.QueryScalarInt64Async("SELECT count(*) FROM face_matches WHERE review=1"));
            Assert.Equal(7, await db.QueryScalarInt64Async("SELECT done FROM renders"));
            Assert.True(await store.AnalyzeAsync(1, JsonNode.Parse("""{"source":"a","key":"x","faces":[]}""")!.AsObject(), default));
            Assert.Equal(5, await db.QueryScalarInt64Async("SELECT count(*) FROM face_matches"));
            Assert.Equal(1, await db.QueryScalarInt64Async("SELECT count(*) FROM face_exclusions"));
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM people WHERE id='a1'"));
            var profile = (await MarksAsync(store)).Single(x => x!["id"]!.ToString() == "a2")!;
            Assert.Equal("小林", profile["alias"]!.ToString());
            Assert.Equal(1, profile["cover"]!.GetValue<int>());
        }
        finally
        {
            root.Delete(true);
        }
    }
}
