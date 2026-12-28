using System.Text.Json.Nodes;
using Harbor.Sqlite;
using Xunit;

namespace Harbor.Photos.Server.Tests;

/// <summary>
/// 验证不同账号间的派发公平性以及媒体授权与阶段续期
/// </summary>
public sealed class MediaConcurrencyTests
{
    /// <summary>
    /// 建立每个账号都有四张照片的独立图库, 相同指纹位于不同的来源
    /// </summary>
    /// <param name="db">测试专用空库</param>
    /// <param name="accounts">需准备的账号数</param>
    /// <returns>已收到目录快照的私库</returns>
    private static async Task<PhotoStore> PrepareAsync(SqliteDatabase db, int accounts)
    {
        var store = new PhotoStore(db);
        await store.InitializeAsync();
        var grants = new JsonArray();
        for (var i = 1; i <= accounts; i++)
        {
            grants.Add((JsonNode)new JsonObject
            {
                ["id"] = $"source{i}", ["account"] = i, ["expires"] = 9999999999999L,
                ["derive"] = true, ["media"] = true, ["preview"] = true
            });
        }
        await store.ReconcileAsync(grants, default);
        for (var i = 1; i <= accounts; i++)
        {
            var lease = Assert.IsType<ScanLease>(await store.ClaimAsync(1, default));
            var files = new JsonArray();
            foreach (var key in new[] { "a", "b", "c", "d" })
            {
                files.Add((JsonNode)new JsonObject { ["path"] = key + ".jpg", ["key"] = key, ["modified"] = 1, ["size"] = 12 });
            }
            Assert.True(await store.CompleteAsync(lease, files, 2, default));
        }
        return store;
    }

    /// <summary>
    /// 账号轮流获得空位, 升降档按剩余额度补位, 满载时不得多取文件
    /// </summary>
    /// <returns>多账号并发检查任务</returns>
    [Fact]
    public async Task AccountAndProcessLimitsApplyAcrossRefills()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
            var store = await PrepareAsync(db, 2);
            var batch = await store.NextBatchAsync([], 0, default);
            Assert.Equal([1L, 1L, 2L, 2L], batch.Select(j => j.Account));
            Assert.Equal(4, batch.Distinct().Count());
            Assert.Empty(await store.NextBatchAsync(batch, 2, default));
            await store.SettingsAsync(1, new JsonObject { ["concurrency"] = 4 }, default);
            await store.SettingsAsync(2, new JsonObject { ["concurrency"] = 4 }, default);
            batch = await store.NextBatchAsync([], 1, default);
            Assert.Equal(4, batch.Count);
            Assert.All(batch, j => Assert.Equal(2, j.Account));
            var next = Assert.Single(await store.NextBatchAsync(batch.Take(3).ToArray(), 2, default));
            Assert.Equal(1, next.Account);
            await store.SettingsAsync(1, new JsonObject { ["paused"] = true }, default);
            await store.SettingsAsync(2, new JsonObject { ["concurrency"] = 1 }, default);
            Assert.Empty(await store.NextBatchAsync(batch.Take(2).ToArray(), 2, default));
            Assert.Null(await store.NextAsync(default, next));
            Assert.Equal(batch[1], await store.NextAsync(default, batch[1]));
            await store.SettingsAsync(2, new JsonObject { ["concurrency"] = 3 }, default);
            Assert.Equal(batch[2], Assert.Single(await store.NextBatchAsync(batch.Take(2).ToArray(), 2, default)));
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 隐私检查乱序完成后只能领取已放行的缩略图, 过时的代次和已撤销的授权不能续期
    /// </summary>
    /// <returns>同一来源不同阶段的异步续期检查</returns>
    [Fact]
    public async Task RunningVersionsRenewIndependentlyAndNeverOverlapStages()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
            var store = await PrepareAsync(db, 1);
            var options = JsonNode.Parse("""{"flags":1,"threshold":55,"words":[]}""")!.AsObject();
            await store.ConfigurePrivacyAsync(1, options, default);
            var jobs = await store.NextBatchAsync([], 0, default);
            Assert.Equal(2, jobs.Count);
            Assert.All(jobs, job => Assert.Equal(128, job.Flags));
            Assert.Equal(jobs[1], await store.NextAsync(default, jobs[1]));
            await store.SavePrivacyAsync(jobs[1], 0, default);
            Assert.Equal(jobs[0], await store.NextAsync(default, jobs[0]));
            var thumb = Assert.Single(await store.NextBatchAsync([jobs[0]], 1, default));
            Assert.Equal(1, thumb.Flags);
            Assert.Equal(jobs[1].Key, thumb.Key);
            await store.SettingsAsync(1, new JsonObject { ["concurrency"] = 4 }, default);
            var rest = await store.NextBatchAsync(jobs, 1, default);
            Assert.Equal(2, rest.Count);
            Assert.All(rest, j => Assert.DoesNotContain(j.Key, jobs.Select(b => b.Key)));
            await store.ConfigurePrivacyAsync(1, options, default);
            Assert.NotEqual(jobs[0], await store.NextAsync(default, jobs[0]));
            Assert.NotEqual(thumb, await store.NextAsync(default, thumb));
            await store.SaveRenderAsync(thumb, [1, 2, 3], false, default);
            Assert.Null(await store.CachedAsync(thumb, false, default));
            await store.SettingsAsync(1, new JsonObject { ["flags"] = 66, ["quota"] = 64 }, default);
            var late = new JsonObject { ["source"] = thumb.Source, ["key"] = thumb.Key, ["scene"] = "sky" };
            Assert.False(await store.AnalyzeAsync(1, late, default, 2));
            Assert.Equal(0, await store.SaveDetailsAsync(thumb with { Flags = 64 }, new JsonObject { ["ocr"] = "late" }, default));
            await store.SavePrivacyAsync(jobs[0], 0, default);
            Assert.False(await store.VisibleAsync(jobs[0].Source, jobs[0].Key, default));
            await store.ReconcileAsync([], default);
            Assert.Null(await store.NextAsync(default, jobs[0]));
            Assert.Empty(await store.NextBatchAsync([], 1, default));
        }
        finally
        {
            root.Delete(true);
        }
    }
}
