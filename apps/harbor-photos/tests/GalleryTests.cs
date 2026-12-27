using System.Text.Json.Nodes;
using Harbor.Sqlite;
using Xunit;

namespace Harbor.Photos.Server.Tests;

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
                        ["descriptor"] = vector, ["crop"] = new JsonArray(0d, 0d, 0.5d, 0.5d)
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
}
