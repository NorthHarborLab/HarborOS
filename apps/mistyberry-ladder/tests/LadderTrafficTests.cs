using System.Text.Json;
using Xunit;

namespace MistyBerry.Ladder.Server.Tests;

/// <summary>
/// 在隔离目录中核对采集器向后兼容性, 速率边界和提供给桌面的最小信息
/// </summary>
public sealed class LadderTrafficTests
{
    /// <summary>
    /// 两侧边界可见, 过期和未来读数被裁剪, 过长或不可信的批次整体丢弃
    /// </summary>
    [Fact]
    public void HourIncludesEndpointsAndRejectsBrokenSamples()
    {
        long[][] full = Enumerable.Range(0, 3601).Select(i => new long[] { 1000L + i * 1000L, 10, i }).ToArray();
        Assert.Same(full, LadderTrafficHistory.Window(full, 3_601_000, 3601));
        Assert.Equal(full[1..], LadderTrafficHistory.Window(full, 3_601_001, 3601));
        Assert.Equal(full[..^1], LadderTrafficHistory.Window(full, 3_600_999, 3601));
        Assert.Empty(LadderTrafficHistory.Window(full, 7_201_001, 3601)!);
        Assert.Null(LadderTrafficHistory.Window(full, 3_601_000, 8));
        Assert.Null(LadderTrafficHistory.Window([[2, 1, 0], [1, 0, 0]], 5, 8));
        Assert.Null(LadderTrafficHistory.Window([[2, 1, 0], [2, 0, 0]], 5, 8));
        Assert.Null(LadderTrafficHistory.Window([[1, 2]], 5, 8));
        Assert.Null(LadderTrafficHistory.Window([[1, 2, 3, 4]], 5, 8));
        Assert.Null(LadderTrafficHistory.Window([[1, 2, -1]], 5, 8));
        Assert.Null(LadderTrafficHistory.Window([[1, 9_007_199_254_740_992, 0]], 5, 8));
    }

    /// <summary>
    /// 缺少采集器时允许窗口回退, 损坏或超限时选择检查点, 有效空快照不会复活旧点
    /// </summary>
    [Fact]
    public void HistoryPrefersValidLiveSnapshotAndFallsBackToDisk()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var live = root.CreateSubdirectory("live").FullName;
            string[] paths = [live, root.FullName];
            var file = Path.Combine(live, "rates.json");
            var missing = LadderTrafficHistory.Read(paths);
            Assert.Null(missing.Rates);
            Assert.Contains("\"rates\":null", JsonSerializer.Serialize(missing, LadderTrafficJson.Default.LadderTrafficHistory));
            var at = missing.Now - 5000;
            File.WriteAllText(Path.Combine(root.FullName, "rates.json"), $"[[{at},123,45]]");
            foreach (var invalid in new[] { "{", "[null]", "[[1,2,-3]]", new string(' ', 224 * 1024) + "[]" })
            {
                File.WriteAllText(file, invalid);
                var response = LadderTrafficHistory.Read(paths);
                Assert.Equal(new long[] { at, 123, 45 }, Assert.Single(response.Rates!));
                Assert.Equal($"{{\"now\":{response.Now},\"rates\":[[{at},123,45]]}}",
                    JsonSerializer.Serialize(response, LadderTrafficJson.Default.LadderTrafficHistory));
            }

            File.WriteAllText(file, "[]");
            Assert.Empty(LadderTrafficHistory.Read(paths).Rates!);
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 新旧累计文件都保留统计, 只公开有效尾部样本和服务器时钟, 过滤内部进程标识
    /// </summary>
    [Fact]
    public void SnapshotKeepsCountersAndOmitsPrivateFields()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(root.FullName, "totals.json");
            var at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 1500;
            var prefix = $$"""
                {"zone":"Asia/Shanghai","since":123,"updated":{{at}},"reading":{"generation":"private"},
                "day":{"download":1,"upload":2},"month":{"download":3,"upload":4},"total":{"download":5,"upload":6},"now":1
                """;
            File.WriteAllText(file, prefix + "}");
            var old = LadderTraffic.Read([root.FullName]);
            Assert.NotNull(old);
            Assert.Null(old.Rates);
            Assert.True(old.Now >= at);
            File.WriteAllText(file, prefix + $",\"rates\":[[{at},34,56]]}}");
            var latest = LadderTraffic.Read([root.FullName]);
            Assert.NotNull(latest);
            Assert.Equal(old.Total, latest.Total);
            Assert.Equal(new long[] { at, 34, 56 }, Assert.Single(latest.Rates!));
            var json = JsonSerializer.Serialize(latest, LadderTrafficJson.Default.LadderTraffic);
            Assert.DoesNotContain("private", json);
            Assert.DoesNotContain("reading", json);
            File.WriteAllText(file, prefix + ",\"rates\":[[1,-1,2]]}");
            var damaged = LadderTraffic.Read([root.FullName]);
            Assert.NotNull(damaged);
            Assert.Null(damaged.Rates);
            Assert.Equal(old.Total, damaged.Total);
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 校验节点与应用累计流量快照的实时优先读取, 检查点回退及损坏过滤
    /// </summary>
    [Fact]
    public void UsageReadsNodeAndAppCountersWithCheckpointFallback()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var live = root.CreateSubdirectory("live").FullName;
            string[] paths = [live, root.FullName];
            Assert.Null(LadderTrafficUsage.Read(paths));
            Assert.Empty(LadderTrafficUsage.MeteredNodeIds(paths));

            var diskFile = Path.Combine(root.FullName, "usage.json");
            File.WriteAllText(diskFile, """
                {
                  "updated": 1700000001000,
                  "nodes": {
                    "d4b7a0cd8a0848a3a6d013d2bd5b55ac": { "download": 4096, "upload": 1024 },
                    "idle-node": { "download": 0, "upload": 0 }
                  },
                  "apps": {
                    "/usr/bin/codex": { "download": 2048, "upload": 512 },
                    "": { "download": 2048, "upload": 512 }
                  }
                }
                """);
            var liveFile = Path.Combine(live, "usage.json");
            foreach (var invalid in new[]
                     {
                         "{",
                         """{"updated":0,"nodes":{},"apps":{}}""",
                         """{"updated":1,"nodes":{"":{"download":1,"upload":0}},"apps":{}}""",
                         """{"updated":1,"nodes":{"a":{"download":-1,"upload":0}},"apps":{}}"""
                     })
            {
                File.WriteAllText(liveFile, invalid);
                var fallback = LadderTrafficUsage.Read(paths);
                Assert.NotNull(fallback);
                Assert.Equal(4096, fallback.Nodes["d4b7a0cd8a0848a3a6d013d2bd5b55ac"].Download);
                Assert.Equal(512, fallback.Apps["/usr/bin/codex"].Upload);
                Assert.Equal(2048, fallback.Apps[""].Download);
            }

            var metered = LadderTrafficUsage.MeteredNodeIds(paths);
            Assert.Contains("d4b7a0cd8a0848a3a6d013d2bd5b55ac", metered);
            Assert.DoesNotContain("idle-node", metered);
        }
        finally
        {
            root.Delete(true);
        }
    }
}
