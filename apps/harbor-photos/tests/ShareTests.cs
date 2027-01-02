using System.Text.Json.Nodes;
using MistyBerry.Sqlite;
using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 验证讨论与精确版本授权绑定, 不向无权发布者或其他共享公开评论
/// </summary>
public sealed class ShareTests
{
    /// <summary>
    /// 验证参与者分工, 撤权及单项与动态共享的清理隔离
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task ReviewPermissionsAndRevocationAreScopedToTheSharedItem()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(dir.FullName, "photos.db"));
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            await store.InitializeAsync();
            var recipient = new JsonObject { ["id"] = "a", ["sent"] = false, ["role"] = "viewer", ["policy"] = "p" };
            var owner = new JsonObject { ["id"] = "a", ["sent"] = true, ["role"] = "viewer", ["policy"] = "p" };
            var note = new JsonObject { ["text"] = "  我的评论 " };
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.NotesAsync(recipient, 1, note, default));
            recipient["role"] = "commenter";
            var created = Assert.Single(await store.NotesAsync(recipient, 1, note, default));
            Assert.True(created!["mine"]!.GetValue<bool>());
            Assert.Equal("我的评论", created["text"]!.GetValue<string>());
            Assert.False((await store.NotesAsync(owner, 2, null, default))[0]!["mine"]!.GetValue<bool>());
            var delete = new JsonObject { ["delete"] = created["id"]!.ToString() };
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.NotesAsync(recipient, 3, delete, default));
            Assert.Empty(await store.NotesAsync(owner, 2, delete, default));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                store.NotesAsync(recipient, 1, new JsonObject { ["text"] = new string('a', 501) }, default));
            await store.NotesAsync(recipient, 1, note, default);
            var independent = new JsonObject { ["id"] = "b", ["sent"] = true, ["role"] = "viewer" };
            Assert.Empty(await store.NotesAsync(independent, 2, null, default));
            await store.NotesAsync(independent, 2, note, default);
            Assert.Equal(1, await store.ForgetNotesAsync("p", default));
            Assert.Empty(await store.NotesAsync(owner, 2, null, default));
            Assert.Single(await store.NotesAsync(independent, 2, null, default));
            Assert.Equal(1, await store.ForgetNotesAsync("b", default));
        }
        finally
        {
            dir.Delete(true);
        }
    }

    /// <summary>
    /// 验证只写来件经过格式检查并保持账号隔离, 失效目录和逾期链接均不得收件
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task InboxRequiresCurrentSourceAndOwner()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(dir.FullName, "photos.db"));
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            await db.ExecuteWriteAsync("INSERT INTO sources(id,account,expires) VALUES('a',1,4102444800000)");
            var grant = new JsonObject { ["id"] = "b", ["account"] = 1L, ["source"] = "a", ["expires"] = 4102444800000L };
            var bytes = new byte[] { 255, 216, 255, 11 };
            Assert.Equal("image/jpeg", GalleryApi.UploadType(bytes));
            Assert.Equal("image/webp", GalleryApi.UploadType("RIFF1234WEBP"u8));
            Assert.Equal("image/png", GalleryApi.UploadType([137, 80, 78, 71, 13, 10, 26, 10]));
            Assert.Throws<InvalidDataException>(() => GalleryApi.UploadType("html"u8));
            Assert.True(await store.ReceiveAsync(grant, bytes, default));
            var sources = new JsonArray("a");
            var pending = Assert.Single(await store.InboxAsync(1, sources, default));
            var id = pending!["id"]!.ToString();
            Assert.Null(await store.ReviewAsync(2, id, sources, default));
            Assert.Null(await store.ReviewAsync(1, id, new JsonArray(), default));
            Assert.Empty(await store.InboxAsync(2, sources, default));
            Assert.Equal(0, await store.DiscardAsync(2, id, default));
            Assert.Equal(bytes, await store.ReviewAsync(1, id, sources, default));
            Assert.Equal(1, await store.DiscardAsync(1, id, default));
            grant["expires"] = 1L;
            Assert.False(await store.ReceiveAsync(grant, bytes, default));
            grant["expires"] = 4102444800000L;
            for (var index = 0; index < 100; index++)
            {
                Assert.True(await store.ReceiveAsync(grant, bytes, default));
            }
            Assert.False(await store.ReceiveAsync(grant, bytes, default));
            await db.ExecuteWriteAsync("DELETE FROM sources WHERE id='a'");
            Assert.Empty(await store.InboxAsync(1, sources, default));
            Assert.False(await store.ReceiveAsync(grant, bytes, default));
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM transfer_inbox"));
        }
        finally
        {
            dir.Delete(true);
        }
    }

    /// <summary>
    /// 核对日期时区, 用户标签与识别结果在共享时的组合筛选
    /// </summary>
    [Fact]
    public void LiveAlbumChecksCurrentMetadataAndCalendar()
    {
        var photo = JsonNode.Parse("""
            {"path":"Trips/A.JPG","scene":"sky","modified":1704042000000,"tags":["旅行"],"favorite":true,
              "placeName":"上海","people":[{"name":"张三","alias":"小张","publication":"person"}],
              "detail":{"camera":"My Camera","lens":"50mm","rating":4,"ocr":"Paris","caption":"冬日"}}
            """)!.AsObject();
        Assert.True(new SharedRule("""★ tag:旅行 camera:"my camera" lens:50 person:小张 -person:王五 scene:蓝天 rating:4""", "UTC").Matches(photo));
        Assert.True(new SharedRule("folder:trips type:photo place:上海 ocr:paris 冬日 -!failed", "UTC").Matches(photo));
        Assert.True(new SharedRule("from:2024-01-01 to:2024-01-01", "Asia/Shanghai").Matches(photo));
        Assert.False(new SharedRule("from:2024-01-01", "UTC").Matches(photo));
        Assert.False(new SharedRule("-person:张三", "UTC").Matches(photo));
        Assert.False(new SharedRule("type:video", "UTC").Matches(photo));
        Assert.False(new SharedRule("rating:5", "UTC").Matches(photo));
        Assert.False(new SharedRule("", "UTC").Matches(photo));
        foreach (var state in new[] { "single", "review", "ignored", "hidden" })
        {
            photo["people"]![0]!["publication"] = state;
            Assert.False(new SharedRule("person:小张", "UTC").Matches(photo));
        }
    }
}
