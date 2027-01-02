using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.Sqlite;
using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 以合成授权和进度验证分页核权, 诊断边界和阶段提交
/// </summary>
public sealed class PhotoPipelineTests
{
    /// <summary>
    /// 在一万项中让四页首次核权过载, 重试原游标后仍应读到两个目录的每个版本
    /// </summary>
    /// <returns>核对五十页标识集合和请求次数的任务</returns>
    [Fact]
    public async Task FourBusyPagesDoNotDropEightHundredItems()
    {
        var seen = new HashSet<(string Source, int Key)>();
        var retries = 0;
        for (var page = 0; page < 50; page++)
        {
            var source = page % 2 == 0 ? "a" : "b";
            var rows = Enumerable.Range(page / 2 * 200, 200)
                .Select(key => new JsonObject { ["source"] = source, ["key"] = key }).ToList();
            var attempts = 0;
            var (visible, count) = await GalleryApi.CheckPageAsync(rows, (id, keys, _) =>
            {
                Assert.Equal(source, id);
                Assert.Equal(200, keys.Count);
                if (++attempts == 1 && page is 2 or 13 or 32 or 49)
                {
                    throw new MistyBerrySdkException(429, "busy", "busy");
                }
                return Task.FromResult(keys);
            }, default);
            retries += count;
            foreach (var item in visible)
            {
                Assert.True(seen.Add((item!["source"]!.ToString(), item["key"]!.GetValue<int>())));
            }
        }
        Assert.Equal(4, retries);
        Assert.Equal(5000, seen.Count(item => item.Source == "a"));
        Assert.Equal(5000, seen.Count(item => item.Source == "b"));
    }

    /// <summary>
    /// 持续过载不得前移页面, 授权拒绝与取消不重试, 某目录不可见的同名版本不能被其他目录放行
    /// </summary>
    /// <returns>错误传播和授权隔离检查</returns>
    [Fact]
    public async Task DeniedVersionsAndUnavailableChecksStayDistinct()
    {
        List<JsonObject> rows =
        [
            new JsonObject { ["source"] = "a", ["key"] = "same" },
            new JsonObject { ["source"] = "b", ["key"] = "same" }
        ];
        var calls = 0;
        var failure = await Assert.ThrowsAsync<MistyBerrySdkException>(() => GalleryApi.CheckPageAsync(rows, (id, keys, _) =>
        {
            calls++;
            return id == "a" ? Task.FromResult(keys) : throw new MistyBerrySdkException(503, "busy", "busy");
        }, default));
        Assert.Equal(503, failure.StatusCode);
        Assert.Equal(4, calls);
        await Assert.ThrowsAsync<MistyBerrySdkException>(() => GalleryApi.CheckPageAsync(rows, (_, _, _) =>
        {
            calls++;
            throw new MistyBerrySdkException(403, "denied", "denied");
        }, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            GalleryApi.CheckPageAsync(rows, (_, keys, _) =>
            {
                calls++;
                return Task.FromResult(keys);
            }, new CancellationToken(true)));
        Assert.Equal(5, calls);
        var page = await GalleryApi.CheckPageAsync(rows, (id, keys, _) =>
            Task.FromResult(id == "b" ? keys : new JsonArray()), default);
        Assert.Equal("b", Assert.Single(page.Items)!["source"]!.ToString());
        Assert.Equal(0, page.Retries);
    }

    /// <summary>
    /// 六组诊断使用独立异步作用域, 暂停轮询不重复计数, 账号间不泄露版本或指标
    /// </summary>
    /// <returns>并发计时与快照隔离测试</returns>
    [Fact]
    public async Task MetricsAreAccountAndStageScoped()
    {
        var metrics = new MediaMetrics();
        var stages = new[] { "privacy", "thumbnail", "classification", "details", "semantic", "ocr" };
        await Task.WhenAll(new[] { 128, 1, 14, 48, 256, 64 }.Select(async flags =>
        {
            using var task = metrics.Begin(new RenderJob(1, "private-source", "private-key", flags), Environment.TickCount64 - 1);
            using (MediaMetrics.Time("decodeMs"))
            {
                await Task.Yield();
            }
            MediaMetrics.Commit(flags != 256);
        }));
        MediaMetrics.Commit(true);
        metrics.Gate(false);
        metrics.Gate(false);
        var snapshot = metrics.Snapshot(1, true);
        Assert.True(snapshot["permitPause"]!["active"]!.GetValue<bool>());
        foreach (var stage in stages)
        {
            var entry = snapshot[stage]!;
            Assert.Equal(1, entry["attempts"]!.GetValue<double>());
            Assert.Equal(1, entry[stage == "semantic" ? "rejected" : "committed"]!.GetValue<double>());
            Assert.True(entry["queueMs"]!.GetValue<double>() >= 1);
            Assert.True(entry["decodeMs"]!.GetValue<double>() >= 0);
        }
        Assert.DoesNotContain("private-", snapshot.ToJsonString());
        snapshot.Clear();
        metrics.Gate(true);
        var other = metrics.Snapshot(2, false);
        Assert.Null(other["ocr"]);
        Assert.Equal(0, other["manualPause"]!["count"]!.GetValue<long>());
        Assert.True(metrics.Snapshot(1, true)["manualPause"]!["active"]!.GetValue<bool>());
        var resumed = metrics.Snapshot(1, false);
        Assert.Equal(1, resumed["manualPause"]!["count"]!.GetValue<long>());
        Assert.Equal(1, resumed["permitPause"]!["count"]!.GetValue<long>());
        Assert.False(resumed["permitPause"]!["active"]!.GetValue<bool>());
        Assert.False(resumed["manualPause"]!["active"]!.GetValue<bool>());
        Assert.NotNull(resumed["ocr"]);
    }

    /// <summary>
    /// 前台已经写入缩略图时, 迟到的后台结果不能覆盖缓存或记为第二次提交
    /// </summary>
    /// <returns>真实私库可见性与进度检查</returns>
    [Fact]
    public async Task PreviewCanWinWithoutDoubleCommit()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            var grants = JsonNode.Parse("""[{"id":"a","account":1,"expires":9999999999999,"derive":true}]""")!.AsArray();
            await store.ReconcileAsync(grants, default);
            var lease = Assert.IsType<ScanLease>(await store.ClaimAsync(1, default));
            var files = JsonNode.Parse("""[{"path":"sample.jpg","key":"x","modified":1,"size":12}]""")!.AsArray();
            Assert.True(await store.CompleteAsync(lease, files, 2, default));
            var job = Assert.IsType<RenderJob>(await store.NextAsync(default));
            Assert.True(await store.SaveRenderAsync(job with { Flags = 0 }, [1], false, default));
            Assert.False(await store.SaveRenderAsync(job, [2], false, default));
            Assert.Null(await store.NextAsync(default));
            Assert.Equal(new byte[] { 1 }, await store.CachedAsync(job, false, default));
            var state = await store.SettingsAsync(1, null, default);
            Assert.Equal(1, state["complete"]!.GetValue<long>());
            Assert.Equal(0, state["pending"]!.GetValue<long>());
        }
        finally
        {
            root.Delete(true);
        }
    }
}
