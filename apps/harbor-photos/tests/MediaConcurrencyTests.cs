using System.Text.Json.Nodes;
using MistyBerry.Sqlite;
using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 验证不同账号间的派发公平性以及媒体授权与阶段续期
/// </summary>
public sealed class MediaConcurrencyTests
{
    /// <summary>
    /// 建立每个账号各有一个目录的独立图库, 相同指纹位于不同的来源
    /// </summary>
    /// <param name="db">测试专用空库</param>
    /// <param name="accounts">需准备的账号数</param>
    /// <param name="count">每个目录内的照片数, 默认四张</param>
    /// <returns>已收到目录快照的私库</returns>
    private static async Task<PhotoStore> PrepareAsync(SqliteDatabase db, int accounts, int count = 4)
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
            for (var index = 0; index < count; index++)
            {
                var key = $"{index:D3}";
                files.Add((JsonNode)new JsonObject { ["path"] = key + ".jpg", ["key"] = key, ["modified"] = 1, ["size"] = 12 });
            }
            Assert.True(await store.CompleteAsync(lease, files, 2, default));
        }
        return store;
    }

    /// <summary>
    /// 模拟每个账号已放行六十八张照片, 其中三张处于不同分析阶段, 末尾十二张仍待隐私检查
    /// </summary>
    /// <param name="db">测试专用空库</param>
    /// <param name="accounts">独立维护分派进度的账号数</param>
    /// <param name="limit">每个账号的媒体并发上限</param>
    /// <returns>同时积压隐私检查, 缩略图和后续分析的图库</returns>
    private static async Task<PhotoStore> PrepareBacklogAsync(SqliteDatabase db, int accounts, int limit)
    {
        var store = await PrepareAsync(db, accounts, 80);
        for (var account = 1; account <= accounts; account++)
        {
            await store.SettingsAsync(account, new JsonObject { ["flags"] = 126, ["quota"] = 64, ["concurrency"] = limit }, default);
            await store.ConfigurePrivacyAsync(account, JsonNode.Parse("""{"flags":1,"threshold":55,"words":[]}""")!.AsObject(), default);
        }
        // 在前六十五张未生成缩略图的照片之外, 同时保留只差文字识别的版本和待检版本。
        await db.ExecuteWriteAsync("""
            INSERT INTO privacy_checks SELECT asset_id,1,0,'safe' FROM assets WHERE fingerprint<'068';
            UPDATE renders SET done=CASE a.fingerprint WHEN '000' THEN 1 WHEN '001' THEN 15 WHEN '002' THEN 63 END
              FROM assets a WHERE asset=a.asset_id AND a.fingerprint IN ('000','001','002');
            """);
        return store;
    }

    /// <summary>
    /// 缩略图积压超过原候选窗口时, 四路首批仍须检查隐私并完成接近结束的文字识别
    /// </summary>
    /// <returns>验证混合分派, 版本去重和隐私边界的异步任务</returns>
    [Fact]
    public async Task FourWorkersCoverAllStagesBeyondTheThumbnailBacklog()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
            var store = await PrepareBacklogAsync(db, 1, 4);
            var jobs = await store.NextBatchAsync([], 0, default);
            Assert.Equal(4, jobs.Count);
            Assert.Distinct(jobs.Select(job => (job.Source, job.Key)));
            Assert.Contains(jobs, job => job.Flags == 128);
            Assert.Contains(jobs, job => job.Flags == 1);
            Assert.Contains(jobs, job => job.Flags == 64 && job.Key == "002");
            foreach (var job in jobs)
            {
                Assert.Equal(job.Flags != 128, await store.VisibleAsync(job.Source, job.Key, default));
                Assert.Equal(job, await store.NextAsync(default, job));
            }
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 三个账号各限一路时, 连续三轮必须分别推进隐私, 缩略图和文字识别并减少未完成媒体数
    /// </summary>
    /// <returns>验证账号独立轮换和持久化进度的异步任务</returns>
    [Fact]
    public async Task SingleWorkerRotatesPerAccountAndFinishesMedia()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
            var store = await PrepareBacklogAsync(db, 3, 1);
            long lastAccount = 0;
            for (var round = 0; round < 3; round++)
            {
                var jobs = await store.NextBatchAsync([], lastAccount, default);
                Assert.Equal([1L, 2L, 3L], jobs.Select(job => job.Account).Order());
                foreach (var job in jobs)
                {
                    if (round == 0)
                    {
                        Assert.Equal(128, job.Flags);
                    }
                    if (job.Flags == 128)
                    {
                        await store.SavePrivacyAsync(job, 0, default);
                    }
                    else if (job.Flags == 1)
                    {
                        await store.SaveRenderAsync(job, [1], false, default);
                    }
                    else
                    {
                        Assert.Equal(64, job.Flags);
                        Assert.Equal(1, await store.SaveDetailsAsync(job, new JsonObject { ["ocr"] = "样本" }, default));
                    }
                    lastAccount = job.Account;
                }
            }
            for (var account = 1; account <= 3; account++)
            {
                var state = await store.SettingsAsync(account, null, default);
                Assert.Equal(11, state["privacyPending"]!.GetValue<long>());
                Assert.Equal(4, state["thumbs"]!.GetValue<long>());
                Assert.Equal(1, state["ocr"]!.GetValue<long>());
                Assert.Equal(79, state["pending"]!.GetValue<long>());
            }
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 仅统计可见照片已完成的全部选中用途, 调整选项后重新计算分类和详情, 停用模型后清空语义进度
    /// </summary>
    /// <returns>核验阶段分子, 语义分母和旧检查点隔离的异步任务</returns>
    [Fact]
    public async Task StageCountsRequireAllSelectedFlagsAndVisiblePhotos()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
            var store = await PrepareBacklogAsync(db, 1, 4);
            await store.ConfigureSemanticAsync(1, true, default);
            // 第一张仅完成部分选项, 待检照片和视频即使残留旧标记也不能计入照片分析。
            await db.ExecuteWriteAsync("""
                INSERT INTO assets(source,path,version,fingerprint) VALUES('source1','clip.mp4','1/12','video');
                UPDATE renders SET done=1|2|16 WHERE asset IN (SELECT asset_id FROM assets WHERE fingerprint='000');
                UPDATE renders SET done=127|256 WHERE asset IN (SELECT asset_id FROM assets WHERE fingerprint IN ('079','video'));
                """);
            var generation = await store.SemanticGenerationAsync(1, default);
            var vector = new float[512];
            vector[0] = 1;
            Assert.True(await store.SaveSemanticAsync(new RenderJob(1, "source1", "002", 256, generation!.Value), vector, null, default));
            var state = await store.SettingsAsync(1, null, default);
            Assert.Equal(2, state["classified"]!.GetValue<long>());
            Assert.Equal(1, state["details"]!.GetValue<long>());
            Assert.Equal(68, state["semanticTotal"]!.GetValue<long>());
            Assert.Equal(1, state["semantic"]!.GetValue<long>());
            Assert.Equal(0, state["ocr"]!.GetValue<long>());
            await store.ConfigureSemanticAsync(1, false, default);
            state = await store.SettingsAsync(1, new JsonObject { ["flags"] = 18, ["quota"] = 64 }, default);
            Assert.Equal(3, state["classified"]!.GetValue<long>());
            Assert.Equal(2, state["details"]!.GetValue<long>());
            Assert.Equal(0, state["semanticTotal"]!.GetValue<long>());
            Assert.Equal(0, state["semantic"]!.GetValue<long>());
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 恢复私库时跳过已提交的隐私检查和缩略图, 只续做未提交的工作
    /// </summary>
    /// <returns>关闭旧连接后重新初始化和派发的检查任务</returns>
    [Fact]
    public async Task ReopenAfterPartialCommitOnlyDispatchesRemainingStages()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(root.FullName, "photos.db");
            List<RenderJob> jobs;
            using (var db = new SqliteDatabase(path))
            {
                var store = await PrepareAsync(db, 1);
                await store.SettingsAsync(1, new JsonObject { ["concurrency"] = 4 }, default);
                var options = JsonNode.Parse("""{"flags":1,"threshold":55,"words":[]}""")!.AsObject();
                await store.ConfigurePrivacyAsync(1, options, default);
                jobs = await store.NextBatchAsync([], 0, default);
                Assert.Equal(4, jobs.Count);
                foreach (var job in jobs.Take(3))
                {
                    Assert.Equal(1, await store.SavePrivacyAsync(job, 0, default));
                }
                foreach (var job in jobs.Take(2))
                {
                    var thumb = Assert.IsType<RenderJob>(await store.NextAsync(default, job));
                    Assert.Equal(1, thumb.Flags);
                    Assert.True(await store.SaveRenderAsync(thumb, [1, 2, 3], false, default));
                }
            }
            using var reopened = new SqliteDatabase(path);
            var restored = new PhotoStore(reopened);
            await restored.InitializeAsync();
            var remaining = await restored.NextBatchAsync([], 0, default);
            Assert.Equal(2, remaining.Count);
            Assert.Contains(jobs[3], remaining);
            Assert.Contains(jobs[2] with { Flags = 1, Revision = 0 }, remaining);
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 临时降档不改变用户设置, 不额外领取或作废在途任务, 不绕过手动暂停
    /// </summary>
    /// <returns>受限补位和恢复检查任务</returns>
    [Fact]
    public async Task TemporaryLimitDoesNotReplaceSettingsOrInterruptValidJobs()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
            var store = await PrepareAsync(db, 1);
            await store.SettingsAsync(1, new JsonObject { ["concurrency"] = 4, ["scanConcurrency"] = 2 }, default);
            var batch = await store.NextBatchAsync([], 0, default, 2);
            Assert.Equal(2, batch.Count);
            Assert.Empty(await store.NextBatchAsync(batch, 1, default, 1));
            Assert.Equal(batch[0], await store.NextAsync(default, batch[0]));
            Assert.Equal(2, (await store.NextBatchAsync(batch, 1, default, 4)).Count);
            Assert.Equal((4, 2), await store.ReadConcurrencyAsync(1, default));
            await store.SettingsAsync(1, new JsonObject { ["paused"] = true }, default);
            Assert.Empty(await store.NextBatchAsync([], 0, default, 4));
            Assert.Null(await store.NextAsync(default, batch[0]));
        }
        finally
        {
            root.Delete(true);
        }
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
