using System.Text.Json.Nodes;
using MistyBerry.Sqlite;
using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 受控定位只交付有效引用, 账号变更或撤回资源后不会交付历史内容
/// </summary>
public sealed class MediaToolTests
{
    /// <summary>
    /// 时间范围遵守半开区间, 版本和手工相册只在同账号有效
    /// </summary>
    /// <returns>隔离私库内的查询与消费测试任务</returns>
    [Fact]
    public async Task TimelineAndAlbumLookupRecheckCurrentOwnership()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "tools.db"));
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            await db.ExecuteWriteAsync("""
                INSERT INTO sources(id,account,expires) VALUES('a',1,9999999999999),('b',2,9999999999999),('c',1,1);
                INSERT INTO assets(source,path,version,fingerprint) VALUES('a','private.png','1/2','x'),
                  ('a','other.png','1/2','y'),('b','outside.jpg','1/2','z'),('c','expired.png','1/2','e');
                UPDATE assets SET stamp=CASE WHEN fingerprint='y' THEN 200 ELSE 100 END;
                """);
            var items = await store.TimelineKeysAsync(1, 100, 200, default);
            Assert.Equal("x", Assert.Single(items)!["key"]!.ToString());
            Assert.DoesNotContain("private", items.ToJsonString());
            Assert.Equal("z", Assert.Single(await store.TimelineKeysAsync(2, 100, 200, default))!["key"]!.ToString());
            await Assert.ThrowsAsync<ArgumentException>(() => store.TimelineKeysAsync(1, 0, long.MaxValue, default));
            var handle = GalleryApi.Remember(1, "agent", items, null, 100, 200);
            Assert.Null(GalleryApi.Redeem(2, handle));
            var selection = Assert.IsType<GalleryApi.SearchResult>(GalleryApi.Redeem(1, handle));
            Assert.Null(GalleryApi.Redeem(1, handle));
            await db.ExecuteWriteAsync("UPDATE assets SET fingerprint=NULL WHERE fingerprint='x'");
            Assert.Empty(await store.TimelineKeysAsync(1, selection.From, selection.To, default));
            Assert.True(await store.EditAsync(1, new JsonObject { ["action"] = "create", ["name"] = "示例" }, default));
            var album = Assert.Single(await store.AlbumsAsync(1, default))["id"]!.ToString();
            Assert.True(await store.HasManualAlbumAsync(1, album, default));
            Assert.False(await store.HasManualAlbumAsync(2, album, default));
            var open = GalleryApi.Remember(1, "agent", [], album);
            Assert.True(await store.EditAsync(1, new JsonObject { ["action"] = "delete", ["id"] = album }, default));
            Assert.False(await store.HasManualAlbumAsync(1, GalleryApi.Redeem(1, open)!.Album!, default));
            var list = GalleryApi.Remember(1, "agent", [], "");
            Assert.Equal("", GalleryApi.Redeem(1, list)!.Album);
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 各模型工具只导出相应字段, 不接受非目录模型或不相关账号信息
    /// </summary>
    [Fact]
    public void ModelToolsMinimizeReturnedInformation()
    {
        var catalog = JsonNode.Parse("""
            {"models":[{"id":"tiny","available":true,"enabled":false,"installed":true,"source":"private",
                         "status":"verified","capabilities":["face.detect"]}]}
            """)!.AsObject();
        Assert.Equal("""{"models":[{"id":"tiny"}]}""", GalleryApi.ModelSummary(catalog, "models.list", null).ToJsonString());
        var state = GalleryApi.ModelSummary(catalog, "models.status", "tiny");
        Assert.False(state["models"]![0]!["enabled"]!.GetValue<bool>());
        Assert.DoesNotContain("private", state.ToJsonString());
        var capabilities = GalleryApi.ModelSummary(catalog, "models.capabilities", null).ToJsonString();
        Assert.Contains("face.detect", capabilities);
        Assert.DoesNotContain("enabled", capabilities);
        Assert.Throws<ArgumentException>(() => GalleryApi.ModelSummary(catalog, "models.status", "clip"));
        Assert.Throws<ArgumentException>(() => GalleryApi.ModelSummary(catalog, "models.install", null));
    }
}
