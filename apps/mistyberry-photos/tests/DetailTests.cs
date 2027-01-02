using System.Security.Cryptography;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.Sqlite;
using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 验证账号边界, 派生用途, 人工修订与分片恢复
/// </summary>
public sealed class DetailTests
{
    /// <summary>
    /// 验证时间更正优先, 停用时只抹除派生字段, 成员移除后不暴露旧封面
    /// </summary>
    /// <returns>异步验收任务</returns>
    [Fact]
    public async Task MetadataUsesActivePurposesAndCurrentVersions()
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
            var files = JsonNode.Parse("""[{"path":"one.jpg","key":"x","modified":5,"size":9}]""")!.AsArray();
            Assert.True(await store.CompleteAsync(lease, files, 2, default));
            var fields = JsonNode.Parse("""
                {"rating":4,"caption":"落日<&>","corrected":100,"offset":480,"items":[{"source":"a","key":"x"}]}
                """)!.AsObject();
            await Assert.ThrowsAsync<ArgumentException>(() => store.DescribeAsync(2, fields, default));
            Assert.True(await store.DescribeAsync(1, fields, default));
            var opts = new JsonObject { ["flags"] = 112, ["quota"] = 16 };
            await store.SettingsAsync(1, opts, default);
            var thumb = Assert.IsType<RenderJob>(await store.NextAsync(default));
            Assert.Equal(1, thumb.Flags);
            await store.SaveRenderAsync(thumb, [1], false, default);
            var data = Assert.IsType<RenderJob>(await store.NextAsync(default));
            Assert.Equal(48, data.Flags);
            var derived = new JsonObject { ["camera"] = "A1", ["lens"] = "zoom", ["taken"] = 400 };
            Assert.Equal(1, await store.SaveDetailsAsync(data, derived, default));
            var text = Assert.IsType<RenderJob>(await store.NextAsync(default));
            Assert.Equal(64, text.Flags);
            Assert.Equal(1, await store.SaveDetailsAsync(text, new JsonObject { ["ocr"] = "海港" }, default));
            var hits = await store.DiscoverAsync(1, "海港 落日 a1", default);
            Assert.Single(hits);
            Assert.Empty(await store.DiscoverAsync(2, "海港", default));
            var handle = GalleryApi.Remember(1, "agent", hits);
            Assert.Null(GalleryApi.Redeem(2, handle));
            Assert.Equal(hits, GalleryApi.Redeem(1, handle)!.Keys);
            Assert.Null(GalleryApi.Redeem(1, handle));
            var photo = new JsonObject { ["source"] = "a", ["key"] = "x" };
            Assert.Null(await store.SidecarAsync(2, photo, default));
            var xmp = await store.SidecarAsync(1, photo, default);
            Assert.Contains("落日&lt;&amp;&gt;", xmp);
            Assert.DoesNotContain("海港", xmp);
            opts["flags"] = 0;
            await store.SettingsAsync(1, opts, default);
            Assert.Equal(0, await store.SaveDetailsAsync(text, new JsonObject { ["ocr"] = "海港" }, default));
            Assert.Empty(await store.DiscoverAsync(1, "海港", default));
            var edit = JsonNode.Parse("""{"action":"create","name":"旅行","items":[{"source":"a","key":"x"}]}""")!.AsObject();
            Assert.True(await store.EditAsync(1, edit, default));
            var album = Assert.Single(await store.AlbumsAsync(1, default))["id"]!.ToString();
            photo["id"] = album;
            photo["order"] = "rating";
            Assert.Equal(0, await store.AppearanceAsync(2, photo, default));
            Assert.Equal(1, await store.AppearanceAsync(1, photo, default));
            var item = Assert.Single((await store.PageAsync(1, null, grants, default)).Rows);
            Assert.Equal(100, item["taken"]!.GetValue<long>());
            Assert.Equal(4, item["detail"]!["rating"]!.GetValue<int>());
            Assert.Null(item["detail"]!["camera"]);
            Assert.Equal(album, item["covers"]![0]!.ToString());
            edit["action"] = "remove";
            edit["id"] = album;
            await store.EditAsync(1, edit, default);
            Assert.Equal(0, await store.AppearanceAsync(1, photo, default));
            Assert.Empty(Assert.Single((await store.PageAsync(1, null, grants, default)).Rows)["covers"]!.AsArray());
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 验证分片断点, 不同账号的同名内容隔离, 损坏副本拒绝发布
    /// </summary>
    /// <returns>异步验收任务</returns>
    [Fact]
    public async Task ImportResumesOnlyCheckedBytesForOneAccount()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
            using var sdk = new MistyBerryKernelSdkClient(Path.Combine(root.FullName, "unused"), "test");
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            var queue = new ImportQueue(root.FullName, store, sdk);
            var data = new byte[131083];
            data[0] = 255;
            data[1] = 216;
            data[2] = 255;
            Assert.True(ImportQueue.Matches("test.jpg", data));
            Assert.False(ImportQueue.Matches("test.svg", data));
            var digest = Convert.ToHexStringLower(SHA256.HashData(data));
            var req = new JsonObject { ["digest"] = digest, ["size"] = data.Length, ["action"] = "part",
                ["offset"] = 0L, ["data"] = Convert.ToBase64String(data[..131072]) };
            await queue.AppendAsync(1, req, default);
            await Assert.ThrowsAsync<ArgumentException>(() => queue.AppendAsync(1, req, default));
            queue = new ImportQueue(root.FullName, store, sdk);
            req["action"] = "begin";
            Assert.Equal(131072, (await queue.AppendAsync(1, req, default))["offset"]!.GetValue<long>());
            Assert.Equal(0, (await queue.AppendAsync(2, req, default))["offset"]!.GetValue<long>());
            req["action"] = "part";
            req["offset"] = 131072L;
            data[^1] = 1;
            req["data"] = Convert.ToBase64String(data[131072..]);
            await queue.AppendAsync(1, req, default);
            req["action"] = "finish";
            await Assert.ThrowsAsync<InvalidDataException>(() => queue.AppendAsync(1, req, default));
            req["action"] = "begin";
            Assert.Equal(0, (await queue.AppendAsync(1, req, default))["offset"]!.GetValue<long>());
            await store.RememberImportAsync(1, digest, default);
            Assert.True((await queue.AppendAsync(1, req, default))["duplicate"]!.GetValue<bool>());
            Assert.False(await store.ImportedAsync(2, digest, default));
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 在提供隔离样片的环境验证本机 OCR 二进制管道
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task LocalTextRecognitionUsesDecodedPhoto()
    {
        if (Environment.GetEnvironmentVariable("MISTYBERRY_PHOTO_OCR_TEST") is { } sample)
        {
            var data = await MediaEngine.InspectAsync(await File.ReadAllBytesAsync(sample), "image/jpeg", 64, default);
            Assert.Contains("MISTYBERRY", data["ocr"]!.ToString());
            var options = JsonNode.Parse("""{"flags":2,"words":["mistyberry"]}""")!.AsObject();
            using var models = new PhotoModelWorkers();
            var risk = await MediaEngine.DetectFrameAsync(models, 1, await File.ReadAllBytesAsync(sample), "image/jpeg", options, default);
            Assert.Equal(16, risk.Risk & 16);
            Assert.Null(risk.Text);
        }
    }
}
