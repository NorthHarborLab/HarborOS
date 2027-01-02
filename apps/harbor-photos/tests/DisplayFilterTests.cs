using System.Text.Json.Nodes;
using MistyBerry.Sqlite;
using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 验证浏览筛选规则与普通可见版本的边界
/// </summary>
public sealed class DisplayFilterTests
{
    /// <summary>
    /// 阈值按账号持久化, 参数无效时不覆盖此前配置
    /// </summary>
    /// <returns>隔离数据库验证任务</returns>
    [Fact]
    public async Task PersonalRangesAreValidatedAndRestored()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(folder.FullName, "photos.db"));
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            var ranges = JsonNode.Parse("""{"minPixels":30000,"maxPixels":0,"minKiB":2,"maxKiB":900}""")!.AsObject();
            Assert.True(JsonNode.DeepEquals(ranges, await store.DisplayFilterAsync(1, ranges, default)));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.DisplayFilterAsync(0, ranges, default));
            var invalid = ranges.DeepClone().AsObject();
            invalid["maxPixels"] = 29999;
            await Assert.ThrowsAsync<ArgumentException>(() => store.DisplayFilterAsync(1, invalid, default));
            invalid["maxPixels"] = 0;
            invalid["minKiB"] = -1;
            await Assert.ThrowsAsync<ArgumentException>(() => store.DisplayFilterAsync(1, invalid, default));
            invalid["minKiB"] = "1";
            await Assert.ThrowsAsync<ArgumentException>(() => store.DisplayFilterAsync(1, invalid, default));
            var opened = new PhotoStore(db);
            Assert.True(JsonNode.DeepEquals(ranges, await opened.DisplayFilterAsync(1, null, default)));
            var fresh = await opened.DisplayFilterAsync(2, null, default);
            Assert.All(fresh, pair => Assert.Equal(0, pair.Value!.GetValue<int>()));
            Assert.True(JsonNode.DeepEquals(fresh, await opened.DisplayFilterAsync(1, fresh, default)));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    /// <summary>
    /// 仅当前可见并有原件权限的版本可返回像素数, 未知尺寸不额外产生队列和原件读取
    /// </summary>
    /// <returns>权限和版本验证任务</returns>
    [Fact]
    public async Task DimensionsFollowTheCurrentOrdinaryPageOnly()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(folder.FullName, "photos.db"));
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            var grants = JsonNode.Parse("""[{"id":"a","account":1,"expires":9999999999999,"media":true,"preview":true}]""")!.AsArray();
            await store.ReconcileAsync(grants, default);
            var lease = Assert.IsType<ScanLease>(await store.ClaimAsync(1, default));
            var files = JsonNode.Parse("""[{"path":"one.jpg","key":"x","modified":5,"size":77}]""")!.AsArray();
            Assert.True(await store.CompleteAsync(lease, files, 2, default));
            var job = new RenderJob(1, "a", "x", 0);
            await store.SaveRenderAsync(job, [1], false, default);
            Assert.Null(Assert.Single((await store.PageAsync(1, null, grants, default)).Rows)["pixels"]);
            Assert.Null(await store.NextAsync(default));
            await store.SaveRenderAsync(job, [2], true, default, 890);
            await store.SaveRenderAsync(job with { Account = 2 }, [2], true, default, 700);
            await store.SaveRenderAsync(job with { Key = "stale" }, [2], true, default, 800);
            var rules = JsonNode.Parse("""{"minPixels":1000,"maxPixels":0,"minKiB":20,"maxKiB":0}""")!.AsObject();
            await store.DisplayFilterAsync(1, rules, default);
            var row = Assert.Single((await store.PageAsync(1, null, grants, default)).Rows);
            Assert.Equal(890, row["pixels"]!.GetValue<long>());
            Assert.Equal(77, row["size"]!.GetValue<long>());
            Assert.Null(Assert.Single((await store.PageAsync(1, null, grants, default, fingerprint: "x")).Rows)["pixels"]);
            Assert.Empty((await store.PageAsync(1, null, [], default)).Rows);
            Assert.Empty((await store.PageAsync(2, null, grants, default)).Rows);
            var limited = grants.DeepClone().AsArray();
            limited[0]!["media"] = false;
            Assert.Null(Assert.Single((await store.PageAsync(1, null, limited, default)).Rows)["pixels"]);
            await db.ExecuteWriteAsync("UPDATE sources SET media=0");
            Assert.Null(Assert.Single((await store.PageAsync(1, null, grants, default)).Rows)["pixels"]);
            await db.ExecuteWriteAsync("UPDATE sources SET media=1; INSERT INTO privacy_checks SELECT asset_id,1,2,'manual' FROM assets");
            Assert.Empty((await store.PageAsync(1, null, grants, default)).Rows);
        }
        finally
        {
            folder.Delete(true);
        }
    }
}
