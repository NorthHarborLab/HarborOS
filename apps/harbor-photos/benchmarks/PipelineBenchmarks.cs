using System.Diagnostics;
using System.Text.Json.Nodes;
using MistyBerry.Sqlite;
using Xunit;
using Xunit.Abstractions;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 在一次性私库中测量双目录真实调度与提交耗时, 媒体和推理结果均为合成夹具
/// </summary>
/// <param name="output">仅输出轮次, 耗时和计数的测试日志</param>
public sealed class PipelineBenchmarks(ITestOutputHelper output)
{
    /// <summary>
    /// 固定四个并发媒体任务与两个目录, 以同一版本清单对照全新私库和已提交缓存
    /// </summary>
    /// <returns>包含三轮独立建库和重启复核的任务</returns>
    [Fact]
    public async Task DispatchAndPageTenThousand()
    {
        for (var round = 1; round <= 3; round++)
        {
            var root = Directory.CreateTempSubdirectory();
            try
            {
                var path = Path.Combine(root.FullName, "photos.db");
                var grants = JsonNode.Parse("""
                    [{"id":"a","account":1,"derive":true,"media":true,"preview":true,"expires":9999999999999},
                    {"id":"b","account":1,"derive":true,"media":true,"preview":true,"expires":9999999999999}]
                    """)!.AsArray();
                using (var db = new SqliteDatabase(path))
                {
                    var store = new PhotoStore(db);
                    await store.InitializeAsync();
                    await store.ReconcileAsync(grants, default);
                    await db.ExecuteWriteAsync("""
                        INSERT INTO processing_limits VALUES(1,4,2);
                        INSERT INTO preferences VALUES(1,0,0,8192);
                        WITH RECURSIVE input(i) AS (SELECT 1 UNION ALL SELECT i+1 FROM input WHERE i<10000)
                        INSERT INTO assets(asset_id,source,path,version,fingerprint) SELECT i,
                          CASE i%2 WHEN 0 THEN 'a' ELSE 'b' END,
                          i||CASE WHEN i%101=0 THEN '.mp4' ELSE '.jpg' END,'621355968000000000/12',printf('%064d',i)
                          FROM input
                        """);
                    var time = Stopwatch.StartNew();
                    var seen = new HashSet<RenderJob>();
                    var pages = ReadPagesAsync(store, grants);
                    while (await store.NextBatchAsync([], 0, default) is { Count: > 0 } jobs)
                    {
                        Assert.InRange(jobs.Count, 1, 4);
                        foreach (var job in jobs)
                        {
                            Assert.Equal(1, job.Flags);
                            Assert.True(seen.Add(job));
                        }
                        await Task.WhenAll(jobs.Select(job => store.SaveRenderAsync(job, [1], false, default)));
                    }
                    var elapsed = time.ElapsedMilliseconds;
                    Assert.Equal(5000, seen.Count(job => job.Source == "a"));
                    Assert.Equal(5000, seen.Count(job => job.Source == "b"));
                    output.WriteLine($"round={round} coldMs={elapsed} pageP95ms={await pages:F2} committed={seen.Count}");
                }
                using var reopened = new SqliteDatabase(path);
                var warm = new PhotoStore(reopened);
                await warm.InitializeAsync();
                var watch = Stopwatch.StartNew();
                for (var i = 0; i < 50; i++)
                {
                    Assert.Empty(await warm.NextBatchAsync([], 0, default));
                }
                var total = watch.ElapsedMilliseconds;
                Assert.Equal(10000, await reopened.QueryScalarInt64Async("SELECT count(*) FROM renders WHERE done=1 AND thumb IS NOT NULL"));
                output.WriteLine($"round={round} warm50PollsMs={total} pageP95ms={await ReadPagesAsync(warm, grants):F2} repeated=0");
            }
            finally
            {
                root.Delete(true);
            }
        }
    }

    /// <summary>
    /// 按真实时间线游标遍历两个目录, 确认没有漏页或跨页重复
    /// </summary>
    /// <param name="store">本轮相册私库</param>
    /// <param name="grants">固定的两条模拟授权</param>
    /// <returns>各页查询耗时的第九十五百分位毫秒数</returns>
    private static async Task<double> ReadPagesAsync(PhotoStore store, JsonArray grants)
    {
        var times = new List<double>();
        var seen = new HashSet<string>();
        string? cursor = null;
        do
        {
            var start = Stopwatch.GetTimestamp();
            var page = await store.PageAsync(1, cursor, grants, default);
            times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            foreach (var row in page.Rows)
            {
                Assert.True(seen.Add(row["key"]!.ToString()));
            }
            cursor = page.Next;
        }
        while (cursor is not null);
        Assert.Equal(10000, seen.Count);
        times.Sort();
        return times[(int)Math.Ceiling(times.Count * 0.95) - 1];
    }
}
