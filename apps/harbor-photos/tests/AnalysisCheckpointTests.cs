using System.Text.Json.Nodes;
using MistyBerry.Sqlite;
using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 验证后台分析结果和对应完成位只在同一版本的一次事务中生效
/// </summary>
public sealed class AnalysisCheckpointTests
{
    /// <summary>
    /// 准备一个已生成缩略图的授权版本, 不读取真实媒体
    /// </summary>
    /// <param name="db">测试独占的空私库</param>
    /// <param name="flags">需要开启的分析用途</param>
    /// <returns>包含单一待处理版本的相册</returns>
    private static async Task<PhotoStore> PrepareAsync(SqliteDatabase db, int flags)
    {
        var store = new PhotoStore(db);
        await store.InitializeAsync();
        var grants = JsonNode.Parse("""[{"id":"a","account":1,"expires":9999999999999,"derive":true}]""")!.AsArray();
        await store.ReconcileAsync(grants, default);
        var lease = Assert.IsType<ScanLease>(await store.ClaimAsync(1, default));
        var files = JsonNode.Parse("""[{"path":"one.jpg","key":"x","modified":1,"size":8}]""")!.AsArray();
        Assert.True(await store.CompleteAsync(lease, files, 2, default));
        await store.SettingsAsync(1, new JsonObject { ["flags"] = flags, ["quota"] = 16 }, default);
        var thumb = Assert.IsType<RenderJob>(await store.NextAsync(default));
        Assert.Equal(1, thumb.Flags);
        await store.SaveRenderAsync(thumb, [1], false, default);
        return store;
    }

    /// <summary>
    /// 在更新完成位时中断写入, 确认未提交的分类和文字等结果全部回滚且重启后仍可重试
    /// </summary>
    /// <param name="flags">单次后台分析的用途位</param>
    /// <returns>模拟提交失败和重启的异步任务</returns>
    [Theory]
    [InlineData(14)]
    [InlineData(48)]
    [InlineData(64)]
    public async Task InterruptedCheckpointRollsBackAndCanResume(int flags)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(root.FullName, "photos.db");
            RenderJob job;
            using (var db = new SqliteDatabase(path))
            {
                var store = await PrepareAsync(db, flags);
                job = Assert.IsType<RenderJob>(await store.NextAsync(default));
                Assert.Equal(flags, job.Flags);
                await db.ExecuteWriteAsync("""
                    CREATE TRIGGER interrupt_checkpoint BEFORE UPDATE OF done ON renders
                    BEGIN SELECT RAISE(ABORT,'checkpoint'); END;
                    """);
                var error = await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() => SaveAsync(store, job));
                Assert.Contains("checkpoint", error.Message);
                Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM media_labels"));
                Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM photo_details"));
                Assert.Equal(1, await db.QueryScalarInt64Async("SELECT done FROM renders"));
                await db.ExecuteWriteAsync("DROP TRIGGER interrupt_checkpoint");
            }
            using var reopened = new SqliteDatabase(path);
            var resumed = new PhotoStore(reopened);
            await resumed.InitializeAsync();
            Assert.Equal(job, await resumed.NextAsync(default));
            await resumed.DeferAsync(job, default);
            await reopened.ExecuteWriteAsync("UPDATE renders SET retry=0");
            Assert.True(await SaveAsync(resumed, job));
            Assert.Null(await resumed.NextAsync(default));
            Assert.Equal(1 | flags, await reopened.QueryScalarInt64Async("SELECT done FROM renders WHERE failures=0 AND retry=0"));
            Assert.Equal(0, await reopened.QueryScalarInt64Async("SELECT count(*) FROM photo_details WHERE failure IS NOT NULL"));
            Assert.False(await SaveAsync(resumed, job));
            Assert.Equal(0, (await resumed.SettingsAsync(1, null, default))["pending"]!.GetValue<long>());
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 按当前任务阶段提交模拟的本机推理结果, 不另行设置完成位
    /// </summary>
    /// <param name="store">待验证的相册私库</param>
    /// <param name="job">当前待处理版本和用途</param>
    /// <returns>是否被结果事务接收</returns>
    private static async Task<bool> SaveAsync(PhotoStore store, RenderJob job)
    {
        if (job.Flags == 14)
        {
            var input = new JsonObject
            {
                ["source"] = job.Source, ["key"] = job.Key, ["scene"] = "sky", ["faces"] = new JsonArray()
            };
            return await store.AnalyzeAsync(job.Account, input, default, job.Flags);
        }
        var details = job.Flags == 64 ? new JsonObject { ["ocr"] = "文字" } : new JsonObject { ["camera"] = "A1" };
        return await store.SaveDetailsAsync(job, details, default) == 1;
    }

    /// <summary>
    /// 暂停和版本变更后拒绝后台提交, 前台分类不误清失败或推进分析队列
    /// </summary>
    /// <returns>验证权限和前台操作边界的异步任务</returns>
    [Fact]
    public async Task StaleResultsAndManualLabelsNeverAdvanceTheQueue()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
            var store = await PrepareAsync(db, 78);
            var job = Assert.IsType<RenderJob>(await store.NextAsync(default));
            Assert.Equal(14, job.Flags);
            var text = job with { Flags = 64 };
            Assert.False(await SaveAsync(store, job with { Account = 2 }));
            Assert.False(await SaveAsync(store, text with { Key = "stale" }));
            await Assert.ThrowsAsync<ArgumentException>(() => store.SaveRenderAsync(text, [1], false, default));
            await store.DeferAsync(job, default);
            await store.SettingsAsync(1, new JsonObject { ["paused"] = true }, default);
            Assert.False(await SaveAsync(store, job));
            Assert.False(await SaveAsync(store, text));
            var manual = new JsonObject { ["source"] = job.Source, ["key"] = job.Key, ["scene"] = "night" };
            Assert.True(await store.AnalyzeAsync(1, manual, default));
            Assert.Equal(1, await db.QueryScalarInt64Async("SELECT done FROM renders WHERE failures=1 AND retry>0"));
            Assert.Equal(1, await db.QueryScalarInt64Async("SELECT count(*) FROM photo_details WHERE failure='decode' AND recognized IS NULL"));
            Assert.Equal(1, await db.QueryScalarInt64Async("SELECT count(*) FROM media_labels WHERE scene='night'"));
        }
        finally
        {
            root.Delete(true);
        }
    }
}
