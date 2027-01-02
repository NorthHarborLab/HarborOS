using System.Text.Json.Nodes;
using MistyBerry.Sqlite;
using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 验证相册引用和人物归类的账号及原件边界
/// </summary>
public sealed class GalleryTests
{
    /// <summary>
    /// 验证同人命名传播, 手动相册成员和原件可见性相互独立
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task AlbumsAndPeopleFollowVisibleVersions()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            await store.ReconcileAsync(JsonNode.Parse("""[{"id":"a","account":1,"expires":9999999999999}]""")!.AsArray(), default);
            var files = JsonNode.Parse("""
                [{"path":"one.jpg","modified":3,"size":2,"key":"x"},{"path":"two.png","modified":4,"size":2,"key":"y"}]
                """)!.AsArray();
            var lease = Assert.IsType<ScanLease>(await store.ClaimAsync(1, default));
            Assert.True(await store.CompleteAsync(lease, files, 2, default));
            var album = JsonNode.Parse("""{"action":"create","name":"旅行","items":[{"source":"a","key":"x"}]}""")!.AsObject();
            Assert.True(await store.EditAsync(1, album, default));
            var id = Assert.Single(await store.AlbumsAsync(1, default))["id"]!.ToString();
            Assert.Empty(await store.AlbumsAsync(2, default));
            album["id"] = id;
            album["action"] = "remove";
            await Assert.ThrowsAsync<ArgumentException>(() => store.EditAsync(2, album, default));
            Assert.True(await store.EditAsync(1, album, default));
            album["action"] = "add";
            Assert.True(await store.EditAsync(1, album, default));
            album["action"] = "create";
            album["name"] = "收藏";
            Assert.True(await store.EditAsync(1, album, default));
            var both = await store.GalleryAsync(1, "a", files, default);
            Assert.Equal(2, both.Single(i => i["key"]!.ToString() == "x")["albums"]!.AsArray().Count);
            album["action"] = "delete";
            Assert.True(await store.EditAsync(1, album, default));
            foreach (var key in new[] { "x", "y" })
            {
                var vector = new JsonArray();
                for (var i = 0; i < 128; i++)
                {
                    vector.Add((JsonNode)JsonValue.Create(key == "x" ? 0.1f : 0.11f));
                }
                var data = new JsonObject
                {
                    ["source"] = "a", ["key"] = key, ["faces"] = new JsonArray((JsonNode)new JsonObject
                    {
                        ["descriptor"] = vector, ["quality"] = 80, ["review"] = false, ["crop"] = new JsonArray(0d, 0d, 0.5d, 0.5d)
                    }),
                    ["scene"] = "sky", ["place"] = "31.2°N 121.5°E"
                };
                Assert.False(await store.AnalyzeAsync(2, data, default));
                Assert.True(await store.AnalyzeAsync(1, data, default));
                Assert.True(await store.AnalyzeAsync(1, data, default));
            }
            Assert.Equal(2, await db.QueryScalarInt64Async("SELECT count(*) FROM face_matches"));
            Assert.Empty(await store.GalleryAsync(2, "a", files, default));
            var items = await store.GalleryAsync(1, "a", files, default);
            Assert.Equal(2, items.Count);
            Assert.Single(items.Single(i => i["key"]!.ToString() == "x")["albums"]!.AsArray());
            var edit = new JsonObject
            {
                ["action"] = "person", ["id"] = items[0]["people"]![0]!["id"]!.ToString(), ["name"] = "阿青"
            };
            Assert.False(await store.EditAsync(2, edit, default));
            Assert.True(await store.EditAsync(1, edit, default));
            Assert.All(await store.GalleryAsync(1, "a", files, default),
                item => Assert.Equal("阿青", item["people"]![0]!["name"]!.ToString()));
            var fix = JsonNode.Parse("""{"action":"split","items":[{"source":"a","key":"x"}]}""")!.AsObject();
            fix["id"] = edit["id"]!.ToString();
            Assert.True(await store.OrganizeAsync(1, fix, default));
            var split = await store.GalleryAsync(1, "a", files, default);
            fix["target"] = split.Single(i => i["key"]!.ToString() == "x")["people"]![0]!["id"]!.ToString();
            Assert.NotEqual(fix["target"]!.ToString(), fix["id"]!.ToString());
            fix["action"] = "merge";
            Assert.False(await store.OrganizeAsync(2, fix, default));
            Assert.True(await store.OrganizeAsync(1, fix, default));
            Assert.Equal(1, await db.QueryScalarInt64Async("SELECT count(*) FROM people"));
            fix["id"] = fix["target"]!.ToString();
            fix.Remove("target");
            fix["action"] = "ignore";
            Assert.True(await store.OrganizeAsync(1, fix, default));
            Assert.Equal(1, await db.QueryScalarInt64Async("SELECT count(*) FROM face_matches"));
            files[1]!["size"] = 9;
            Assert.Single(await store.GalleryAsync(1, "a", files, default));
            Assert.True(await store.EditAsync(1, new JsonObject { ["action"] = "clear" }, default));
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM face_matches"));
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM media_labels"));
            Assert.Equal(2, await db.QueryScalarInt64Async("SELECT count(*) FROM assets"));
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 同时间戳的跨目录万项分页无遗漏, 后台进度与收藏在重开后可恢复
    /// </summary>
    /// <returns>异步验收任务</returns>
    [Fact]
    public async Task TimelineAndRenderCheckpointsSurviveRestart()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(root.FullName, "photos.db");
            var grants = JsonNode.Parse("""
                [{"id":"a","account":1,"expires":9999999999999,"derive":true},
                 {"id":"b","account":1,"expires":9999999999999,"derive":true}]
                """)!.AsArray();
            var settings = new JsonObject { ["quota"] = 16, ["flags"] = 0, ["paused"] = true };
            RenderJob job;
            using (var db = new SqliteDatabase(path))
            {
                var store = new PhotoStore(db);
                await store.InitializeAsync();
                await store.ReconcileAsync(grants, default);
                var files = new JsonArray();
                for (var i = 0; i < 5000; i++)
                {
                    files.Add((JsonNode)new JsonObject
                    {
                        ["path"] = $"{i}.jpg", ["key"] = $"{i:x64}", ["modified"] = DateTime.UnixEpoch.Ticks, ["size"] = 999
                    });
                }
                for (var n = 0; n < 2; n++)
                {
                    var lease = Assert.IsType<ScanLease>(await store.ClaimAsync(1, default));
                    Assert.True(await store.CompleteAsync(lease, files, 2, default));
                }
                var edit = new JsonObject
                {
                    ["action"] = "favorite", ["value"] = true, ["name"] = "旅行",
                    ["items"] = new JsonArray((JsonNode)new JsonObject { ["source"] = "b", ["key"] = $"{4999:x64}" })
                };
                Assert.False(await store.OrganizeAsync(2, edit, default));
                Assert.True(await store.OrganizeAsync(1, edit, default));
                edit["action"] = "tag";
                Assert.True(await store.OrganizeAsync(1, edit, default));
                job = Assert.IsType<RenderJob>(await store.NextAsync(default));
                await store.SaveRenderAsync(job, [1, 2], false, default);
                var paused = await store.SettingsAsync(1, settings, default);
                Assert.Equal(9999, paused["pending"]!.GetValue<long>());
                Assert.Null(await store.NextAsync(default));
            }
            using var reopened = new SqliteDatabase(path);
            var library = new PhotoStore(reopened);
            await library.InitializeAsync();
            Assert.Null(await library.NextAsync(default));
            Assert.Equal(new byte[] { 1, 2 }, await library.CachedAsync(job, false, default));
            settings["paused"] = false;
            await library.SettingsAsync(1, settings, default);
            Assert.NotEqual(job, await library.NextAsync(default));
            var seen = new HashSet<string>();
            string? cursor = null;
            var liked = 0;
            do
            {
                var page = await library.PageAsync(1, cursor, grants, default);
                Assert.Equal(200, page.Rows.Count);
                foreach (var item in page.Rows)
                {
                    Assert.True(seen.Add(item["source"]!.ToString() + item["key"]!.ToString()));
                    if (item["favorite"]!.GetValue<bool>())
                    {
                        liked++;
                        Assert.Equal("旅行", item["tags"]![0]!.ToString());
                    }
                }
                cursor = page.Next;
            } while (cursor is not null);
            Assert.Equal(10000, seen.Count);
            Assert.Equal(1, liked);
            var second = Assert.IsType<RenderJob>(await library.NextAsync(default));
            await library.SaveRenderAsync(job with { Flags = 0 }, new byte[10 * 1048576], true, default);
            await library.SaveRenderAsync(second, new byte[8 * 1048576], false, default);
            var usage = await library.SettingsAsync(1, null, default);
            Assert.InRange(usage["bytes"]!.GetValue<long>(), 1, 16 * 1048576);
            Assert.Equal(usage["bytes"]!.GetValue<long>(), await reopened.QueryScalarInt64Async("""
                SELECT sum(coalesce(length(thumb),0)+coalesce(length(preview),0)) FROM renders
                """));
            settings["flags"] = 14;
            await library.SettingsAsync(1, settings, default);
            Assert.True(await library.AnalyzeAsync(1, new JsonObject
            {
                ["source"] = job.Source, ["key"] = job.Key, ["scene"] = "sky", ["place"] = "31°N"
            }, default, 6));
            settings["flags"] = 2;
            await library.SettingsAsync(1, settings, default);
            Assert.Equal(1, await reopened.QueryScalarInt64Async("SELECT count(*) FROM media_labels WHERE place IS NULL AND scene='sky'"));
            await library.ReconcileAsync([], default);
            Assert.Null(await library.CachedAsync(job, false, default));
            Assert.Equal(0, await reopened.QueryScalarInt64Async("SELECT sum(bytes) FROM render_usage"));
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 视频支持尾段拖动和跨分片区间, 拒绝越界及多段请求
    /// </summary>
    [Fact]
    public void VideoRangesSupportLargeOffsets()
    {
        const long size = 5000000000;
        Assert.Equal((size - 2, size - 1), MediaEngine.Range("bytes=-2", size));
        Assert.Equal((size - 3, size - 1), MediaEngine.Range("bytes=4999999997-", size));
        Assert.Equal((1048575L, 1048577L), MediaEngine.Range("bytes=1048575-1048577", size));
        Assert.Null(MediaEngine.Range("bytes=5000000000-", size));
        Assert.Null(MediaEngine.Range("bytes=5-7,9-12", size));
    }
}
