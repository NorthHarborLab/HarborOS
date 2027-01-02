using System.Text.Json.Nodes;
using MistyBerry.Sqlite;
using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 验证独立图文用途在断点, 人工隔离和撤销时的行为
/// </summary>
public sealed class SemanticTests
{
    /// <summary>
    /// 复核模型文件按序接收, 缺失和伪造的模型无法启用, 移除清理断点
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task RequiresApprovedModelAndSequentialParts()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            using var model = new ClipModel(root.FullName);
            await Assert.ThrowsAsync<InvalidDataException>(() => model.ConfigureAsync(1, store, "enable", default));
            var part = new byte[131072];
            await Assert.ThrowsAsync<InvalidDataException>(() => model.AppendAsync(1, 8, part, default));
            Assert.Equal(part.Length, await model.AppendAsync(1, 0, part, default));
            await Assert.ThrowsAsync<InvalidDataException>(() => model.AppendAsync(1, 0, part, default));
            Assert.Equal(0, model.Offset(2));
            Assert.Equal(part.Length, model.Offset(1));
            var offset = ClipModel.Length - ClipModel.Length % part.Length;
            var path = Directory.GetFiles(root.FullName, "*.part").Single();
            using (var stream = File.OpenWrite(path))
            {
                stream.SetLength(part.Length + 7);
            }
            Assert.Equal(part.Length, model.Offset(1));
            await model.AppendAsync(1, part.Length, part, default);
            Assert.Equal(2 * part.Length, new FileInfo(path).Length);
            using (var stream = File.OpenWrite(path))
            {
                stream.SetLength(ClipModel.Length);
            }
            Assert.Equal(offset, model.Offset(1));
            await Assert.ThrowsAsync<InvalidDataException>(() => model.AppendAsync(1, offset, new byte[ClipModel.Length - offset], default));
            Assert.False(model.Installed(1));
            Assert.Equal(0, model.Offset(1));
            await model.AppendAsync(1, 0, part, default);
            await model.ConfigureAsync(1, store, "remove", default);
            Assert.Equal(0, model.Offset(1));
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 交付前移除过期候选, 多路命中只展示一次并保留匹配依据
    /// </summary>
    [Fact]
    public void MergesOnlyAllowedSemanticMatches()
    {
        var images = JsonNode.Parse("""[{"source":"a","key":"1"},{"source":"a","key":"2"},{"source":"b","key":"3"}]""")!.AsArray();
        var text = JsonNode.Parse("""[{"source":"a","key":"2","name":true},{"source":"c","key":"4"}]""")!.AsArray();
        var visible = new HashSet<string> { "a1", "a2", "c4" };
        var both = GalleryApi.MergeSemantic(images, text, visible, true);
        Assert.Equal(3, both.Count);
        Assert.Equal("a2", both[0]!["id"]!.ToString());
        Assert.True(both[0]!["image"]!.GetValue<bool>() && both[0]!["name"]!.GetValue<bool>());
        Assert.Equal("a1", GalleryApi.MergeSemantic(images, [], visible, false)[0]!["id"]!.ToString());
    }

    /// <summary>
    /// 同一媒体必须先完成缩略图, 只有启用用途且原件仍可见时才能发布和查询向量
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task SemanticWorkChecksConsentOwnerAndVisibility()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            var grants = JsonNode.Parse("""[{"id":"a","account":1,"expires":9999999999999,"derive":true,"preview":true,"media":true}]""")!.AsArray();
            await store.ReconcileAsync(grants, default);
            var key = new string('a', 64);
            var files = JsonNode.Parse($$"""[{"path":"test.jpg","key":"{{key}}","modified":5,"size":12}]""")!.AsArray();
            Assert.True(await store.CompleteAsync(Assert.IsType<ScanLease>(await store.ClaimAsync(1, default)), files, 2, default));
            var thumb = Assert.IsType<RenderJob>(await store.NextAsync(default));
            Assert.Equal(1, thumb.Flags);
            await store.SaveRenderAsync(thumb, [1], false, default);
            Assert.Null(await store.NextAsync(default));
            await store.ConfigureSemanticAsync(1, true, default);
            var job = Assert.IsType<RenderJob>(await store.NextAsync(default));
            Assert.Equal(256, job.Flags);
            var options = new JsonObject { ["flags"] = 64, ["quota"] = 128 };
            await store.SettingsAsync(1, options, default);
            Assert.Equal(1, await store.DeferAsync(job, default));
            var ocr = Assert.IsType<RenderJob>(await store.NextAsync(default));
            Assert.Equal(64, ocr.Flags);
            Assert.Equal(1, await store.SaveDetailsAsync(ocr, new JsonObject { ["ocr"] = "" }, default));
            Assert.Null(await store.NextAsync(default));
            Assert.Equal(1, (await store.SettingsAsync(1, null, default))["waiting"]!.GetValue<long>());
            for (var attempt = 1; attempt < 4; attempt++)
            {
                await db.ExecuteWriteAsync("UPDATE semantic_retries SET retry=0");
                Assert.Equal(job, await store.NextAsync(default));
                await store.DeferAsync(job, default);
            }
            Assert.Equal(1, (await store.SettingsAsync(1, null, default))["failed"]!.GetValue<long>());
            Assert.Null(await store.NextAsync(default));
            options["retry"] = true;
            await store.SettingsAsync(1, options, default);
            Assert.Equal(job, await store.NextAsync(default));
            var probe = new float[512];
            probe[0] = 1;
            Assert.False(await store.SaveSemanticAsync(job with { Account = 2 }, probe, 0, default));
            Assert.True(await store.SaveSemanticAsync(job, probe, 0, default));
            Assert.Null(await store.NextAsync(default));
            Assert.Single(await store.SemanticMatchesAsync(1, job.Revision, probe, default));
            Assert.True(Assert.Single(await store.DiscoverAsync(1, "test", default, job.Revision))!["name"]!.GetValue<bool>());
            Assert.Empty(await store.DiscoverAsync(1, "test", default, job.Revision + 1));
            Assert.Empty(await store.SemanticMatchesAsync(2, job.Revision, probe, default));
            Assert.Equal(0, Assert.Single((await store.PageAsync(1, null, grants, default)).Rows)["category"]!.GetValue<int>());
            var items = JsonNode.Parse($$"""[{"source":"a","key":"{{key}}"}]""")!.AsArray();
            await store.DecideAsync(1, items, "manual", default);
            Assert.Empty(await store.SemanticMatchesAsync(1, job.Revision, probe, default));
            Assert.False(await store.SaveSemanticAsync(job, probe, 1, default));
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM semantic_images"));
            await store.DecideAsync(1, items, "ordinary", default);
            Assert.Equal(256, Assert.IsType<RenderJob>(await store.NextAsync(default)).Flags);
            await store.ConfigureSemanticAsync(1, false, default);
            await store.ConfigureSemanticAsync(1, true, default);
            Assert.False(await store.SaveSemanticAsync(job, probe, null, default));
            Assert.Equal(0, await store.DeferAsync(job, default));
            var current = Assert.IsType<RenderJob>(await store.NextAsync(default));
            Assert.True(await store.SaveSemanticAsync(current, probe, null, default));
            await store.ConfigureSemanticAsync(1, false, default);
            Assert.Null(await store.NextAsync(default));
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM semantic_images"));
        }
        finally
        {
            root.Delete(true);
        }
    }
}
