using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using MistyBerry.Sqlite;
using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 用合成 JPEG 和临时相册验证写回及索引一致性
/// </summary>
public sealed class WritebackTests
{
    /// <summary>
    /// 本地合成的十六像素见方单色 JPEG
    /// </summary>
    private static readonly byte[] Original = Convert.FromBase64String(
        "/9j/4AAQSkZJRgABAgAAAQABAAD//gAQTGF2YzYyLjExLjEwMAD/2wBDAAgEBAQEBAUFBQUFBQYGBgYGBgYGBgYGBgYHBwcICAgHBwcGBgcHCAgICAkJCQgICAgJCQoKCgwMCwsODg4RERT/xABMAAEBAAAAAAAAAAAAAAAAAAAABwEBAQAAAAAAAAAAAAAAAAAABQcQAQAAAAAAAAAAAAAAAAAAAAARAQAAAAAAAAAAAAAAAAAAAAD/wAARCAAQABADASIAAhEAAxEA/9oADAMBAAIRAxEAPwCOAL+Kf//Z");

    /// <summary>
    /// 通过构造单个应用段验证未知字段及 EXIF 字节保留
    /// </summary>
    /// <param name="payload">应用数据段内容</param>
    /// <returns>包含标记和长度的完整应用段</returns>
    private static byte[] Segment(string payload)
    {
        byte[] data = [255, 225, 0, 0, .. Encoding.UTF8.GetBytes(payload)];
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(2), (ushort)(data.Length - 2));
        return data;
    }

    /// <summary>
    /// 验证原始扫描和 EXIF 原样保留, 多语言说明, 关键词和未知属性按需合并
    /// </summary>
    [Fact]
    public void MergeRetainsExifScanAndExistingXmp()
    {
        var exif = Segment("Exif\0\0II*\0");
        var xmp = Segment("http://ns.adobe.com/xap/1.0/\0" + """
            <x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
            <rdf:Description xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:xmp="http://ns.adobe.com/xap/1.0/"
             xmlns:other="urn:test" xmp:Rating="2" other:Keep="原样">
            <dc:description><rdf:Alt><rdf:li xml:lang="en">English</rdf:li></rdf:Alt></dc:description>
            <dc:subject><rdf:Bag><rdf:li>旧标签</rdf:li></rdf:Bag></dc:subject>
            </rdf:Description></rdf:RDF></x:xmpmeta>
            """);
        byte[] image = [.. Original[..20], .. exif, .. xmp, .. Original[20..]];
        var patch = Assert.IsType<JsonObject>(JpegWriteback.Patch(image, 4, "落日<&>", ["旅行", "旧标签"], DateTimeOffset.UnixEpoch));
        var offset = patch["offset"]!.GetValue<int>();
        var remove = patch["remove"]!.GetValue<int>();
        Assert.Equal(20 + exif.Length, offset);
        Assert.Equal(xmp.Length, remove);
        var insert = Convert.FromBase64String(patch["insert"]!.ToString());
        byte[] result = [.. image[..offset], .. insert, .. image[(offset + remove)..]];
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(image)), patch["before"]!.ToString());
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(result)), patch["after"]!.ToString());
        Assert.Equal(exif, result[20..offset]);
        Assert.Equal(Original[20..], result[(offset + insert.Length)..]);
        var text = Encoding.UTF8.GetString(insert);
        Assert.Contains("xmp:Rating=\"4\"", text);
        Assert.Contains("other:Keep=\"原样\"", text);
        Assert.Contains("English", text);
        Assert.Contains("落日&lt;&amp;&gt;", text);
        Assert.Contains("1970-01-01", text);
        Assert.Contains("旅行", text);
        Assert.Equal(2, text.Split("旧标签").Length);
        Assert.Null(JpegWriteback.Patch(result, 4, "落日<&>", ["旅行"], DateTimeOffset.UnixEpoch));
        Assert.Null(JpegWriteback.Patch(result, 0, "", [], null));
    }

    /// <summary>
    /// 拒绝重复, 扩展, 实体引用和超过 JPEG 段长的数据包, 破损和非 JPEG 格式不得写回
    /// </summary>
    [Fact]
    public void UnsupportedOrBrokenMetadataIsNeverPatched()
    {
        var unsafeXml = Segment("http://ns.adobe.com/xap/1.0/\0<!DOCTYPE x [<!ENTITY a 'test'>]><x>&a;</x>");
        var extended = Segment("http://ns.adobe.com/xmp/extension/\0data");
        var two = Segment("http://ns.adobe.com/xap/1.0/\0<x/>");
        foreach (var broken in new byte[][]
        {
            [137, 80, 78, 71], Original[..^1], [.. Original, 1],
            [.. Original[..20], .. unsafeXml, .. Original[20..]], [.. Original[..20], .. extended, .. Original[20..]],
            [.. Original[..20], .. two, .. two, .. Original[20..]], [255, 216, 255, 225, 255, 255, 255, 217]
        })
        {
            Assert.Throws<InvalidDataException>(() => JpegWriteback.Patch(broken, 5, "", [], null));
        }
        Assert.Throws<InvalidDataException>(() => JpegWriteback.Patch(Original, 0, new string('大', 30000), [], null));
    }

    /// <summary>
    /// 隔离和封存期间拒绝提交, 成功后旧扫描失效而手工相册和评分得以保留
    /// </summary>
    /// <returns>私库对账验收任务</returns>
    [Fact]
    public async Task OnlyVisibleOwnedVersionCanCommitAndReconcile()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            var grants = JsonNode.Parse("""[{"id":"a","account":1,"expires":9999999999999,"derive":true,"preview":true,"media":true}]""")!.AsArray();
            await store.ReconcileAsync(grants, default);
            var lease = Assert.IsType<ScanLease>(await store.ClaimAsync(1, default));
            var files = new JsonArray(new JsonObject { ["path"] = "one.jpg", ["key"] = "x", ["modified"] = 5, ["size"] = Original.Length });
            Assert.True(await store.CompleteAsync(lease, files, 2, default));
            await db.ExecuteWriteAsync("""
                INSERT INTO albums(id,account,name) VALUES('book',1,'家庭');
                INSERT INTO album_items SELECT 'book',asset_id FROM assets;
                INSERT INTO photo_details(asset,rating,caption) SELECT asset_id,5,'黄昏' FROM assets;
                INSERT INTO features(source,path,version,kind,model,dimension,data)
                    SELECT source,path,version,'image','model',1,zeroblob(4) FROM assets;
                """);
            var old = Assert.IsType<ScanLease>(await store.ClaimAsync(70000, default));
            Func<JsonObject, CancellationToken, Task<JsonObject>> fail = (_, _) => throw new InvalidOperationException();
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.CommitWritebackAsync(2, "a", "x", Original, fail, default));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.CommitWritebackAsync(1, "a", "stale", Original, fail, default));
            await db.ExecuteWriteAsync("INSERT INTO privacy_checks SELECT asset_id,1,2,'manual' FROM assets");
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.CommitWritebackAsync(1, "a", "x", Original, fail, default));
            await db.ExecuteWriteAsync("DELETE FROM privacy_checks; INSERT INTO sealed_versions VALUES(1,'x',NULL,'old')");
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.CommitWritebackAsync(1, "a", "x", Original, fail, default));
            await db.ExecuteWriteAsync("DELETE FROM sealed_versions");
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.CommitWritebackAsync(1, "a", "x", Original, fail, default));
            Assert.True(await store.VisibleAsync("a", "x", default));
            var key = new string('e', 64);
            var updated = new JsonObject
            {
                ["path"] = "one.jpg", ["key"] = key, ["modified"] = 6L, ["backup"] = "sample.bak", ["identity"] = "node"
            };
            Task<int>? pending = null;
            var result = await store.CommitWritebackAsync(1, "a", "x", Original, async (patch, stop) =>
            {
                Assert.Equal(0, patch["remove"]!.GetValue<int>());
                // 文件服务调用期间普通写事务不能被阻塞, 但旧版本的隔离决定必须等候最终提交
                await db.ExecuteWriteAsync("UPDATE albums SET name='旅行' WHERE id='book'", null, stop);
                pending = store.DecideAsync(1, new JsonArray(new JsonObject { ["source"] = "a", ["key"] = "x" }), "manual", default);
                Assert.False(pending.IsCompleted);
                updated["size"] = Original.LongLength + Convert.FromBase64String(patch["insert"]!.ToString()).Length;
                return updated;
            }, default);
            Assert.Equal(0, await pending!);
            Assert.Equal(key, result["key"]!.ToString());
            Assert.False(await store.CompleteAsync(old, files, 70001, default));
            Assert.False(await store.VisibleAsync("a", "x", default));
            var fresh = Assert.IsType<ScanLease>(await store.ClaimAsync(70002, default));
            Assert.True(await store.CompleteAsync(fresh, new JsonArray(updated), 70003, default));
            Assert.True(await store.VisibleAsync("a", key, default));
            Assert.Equal(1, await db.QueryScalarInt64Async("""
                SELECT count(*) FROM assets a JOIN album_items i ON i.asset=a.asset_id JOIN photo_details d ON d.asset=a.asset_id
                JOIN features f ON f.source=a.source AND f.path=a.path AND f.version=a.version WHERE d.rating=5 AND i.album='book'
                """));
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 从合成写回记录构造真实文件服务的单段变更, 同时检查交换前后两个摘要
    /// </summary>
    /// <param name="image">当前原件字节</param>
    /// <param name="patch">写回或恢复指令</param>
    /// <returns>变更后的 JPEG</returns>
    private static byte[] ApplyPatch(byte[] image, JsonObject patch)
    {
        var offset = patch["offset"]!.GetValue<int>();
        var remove = patch["remove"]!.GetValue<int>();
        var insert = Convert.FromBase64String(patch["insert"]!.ToString());
        Assert.InRange(insert.Length, 1, 65537);
        Assert.InRange(remove, 0, 65537);
        byte[] result = [.. image[..offset], .. insert, .. image[(offset + remove)..]];
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(image)), patch["before"]!.ToString());
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(result)), patch["after"]!.ToString());
        return result;
    }

    /// <summary>
    /// 隔离库重启后只能将当前确认的版本恢复成原件, 内容或账号变化时拒绝, 成功后不能重复替换
    /// </summary>
    /// <param name="existing">初始文件是否已有 XMP 片段</param>
    /// <returns>反向更新验证任务</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RestoreRequiresMatchingVersionAndOriginalBytes(bool existing)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var initial = existing ? ApplyPatch(Original, JpegWriteback.Patch(Original, 1, "旧说明", [], null)!) : Original;
            var path = Path.Combine(root.FullName, "photos.db");
            var key = new string('a', 64);
            var restored = new string('b', 64);
            byte[] updated = [];
            using (var db = new SqliteDatabase(path))
            {
                var store = new PhotoStore(db);
                await store.InitializeAsync();
                await db.ExecuteWriteAsync("""
                    INSERT INTO sources(id,account,expires,preview,media) VALUES('a',1,9999999999999,1,1);
                    INSERT INTO assets(source,path,version,fingerprint) VALUES('a','one.jpg','4/'||$size,'original');
                    INSERT INTO photo_details(asset,rating,caption) SELECT asset_id,5,'新说明' FROM assets;
                    """, p => p.AddWithValue("$size", initial.Length));
                await store.CommitWritebackAsync(1, "a", "original", initial, (patch, _) =>
                {
                    updated = ApplyPatch(initial, patch);
                    return Task.FromResult(new JsonObject
                    {
                        ["path"] = "one.jpg", ["key"] = key, ["modified"] = 6L, ["size"] = updated.LongLength,
                        ["backup"] = "original.bak"
                    });
                }, default);
            }
            using var reopened = new SqliteDatabase(path);
            var library = new PhotoStore(reopened);
            await library.InitializeAsync();
            Assert.Empty(await library.WritebackStatusAsync(2, "a", key, default));
            var status = await library.WritebackStatusAsync(1, "a", key, default);
            Assert.Equal("written", status["phase"]!.ToString());
            Assert.DoesNotContain("旧说明", status.ToJsonString());
            var segment = Convert.ToBase64String(initial, status["start"]!.GetValue<int>(), status["removed"]!.GetValue<int>());
            var undo = new JsonObject { ["operation"] = status["operation"]!.ToString(), ["segment"] = segment };
            Func<JsonObject, CancellationToken, Task<JsonObject>> fail = (_, _) => throw new InvalidOperationException();
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => library.CommitWritebackAsync(2, "a", key, updated, fail, default, undo));
            updated[3] ^= 1;
            await Assert.ThrowsAsync<InvalidDataException>(() => library.CommitWritebackAsync(1, "a", key, updated, fail, default, undo));
            updated[3] ^= 1;
            undo["segment"] = Convert.ToBase64String(new byte[Math.Max(1, status["removed"]!.GetValue<int>())]);
            await Assert.ThrowsAsync<InvalidDataException>(() => library.CommitWritebackAsync(1, "a", key, updated, fail, default, undo));
            undo["segment"] = segment;
            await Assert.ThrowsAsync<InvalidOperationException>(() => library.CommitWritebackAsync(1, "a", key, updated, fail, default, undo));
            Assert.Equal("restoring", (await library.WritebackStatusAsync(1, "a", key, default))["phase"]!.ToString());
            await library.CommitWritebackAsync(1, "a", key, updated, (patch, _) =>
            {
                var actual = ApplyPatch(updated, patch);
                Assert.Equal(initial, actual);
                return Task.FromResult(new JsonObject
                {
                    ["path"] = "one.jpg", ["key"] = restored, ["modified"] = 7L, ["size"] = actual.LongLength,
                    ["backup"] = "updated.bak"
                });
            }, default, undo);
            Assert.Equal("restored", (await library.WritebackStatusAsync(1, "a", restored, default))["phase"]!.ToString());
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => library.CommitWritebackAsync(1, "a", key, updated, fail, default, undo));
            Assert.Equal(1, await reopened.QueryScalarInt64Async("SELECT count(*) FROM photo_details WHERE rating=5"));
        }
        finally
        {
            root.Delete(true);
        }
    }
}
