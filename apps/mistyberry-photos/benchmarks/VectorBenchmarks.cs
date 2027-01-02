using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using MistyBerry.Sqlite;
using MistyBerry.Vector;
using Xunit;
using Xunit.Abstractions;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 在隔离相册中测量从授权候选到精确排名的开销
/// </summary>
/// <param name="output">测试日志</param>
public sealed class VectorBenchmarks(ITestOutputHelper output)
{
    /// <summary>
    /// 生成固定夹具并比较三种缓存预算
    /// </summary>
    /// <param name="count">候选数量</param>
    /// <returns>异步基准任务</returns>
    [Theory]
    [InlineData(400)]
    [InlineData(10000)]
    [InlineData(100000)]
    public async Task MeasureAuthorizedTopTwenty(int count)
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(folder.FullName, "photos.db"));
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            await store.ReconcileAsync(JsonNode.Parse("""[{"id":"g","account":1,"expires":9999999999999}]""")!.AsArray(), default);
            var space = new FeatureSpace(1, "g", "image", new string('a', 64), 768);
            var random = new Random(42);
            var input = Enumerable.Range(0, space.Dimension).Select(_ => random.NextSingle() - 0.5f).ToArray();
            var reference = new List<Match>();
            var visible = new JsonArray();
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var vector = new float[space.Dimension];
            for (var start = 0; start < count; start += 256)
            {
                await db.ExecuteInWriteTransactionAsync(async (tx, token) =>
                {
                    for (var i = start; i < Math.Min(start + 256, count); i++)
                    {
                        var path = $"{i:D6}.jpg";
                        visible.Add((JsonNode)new JsonObject { ["path"] = path, ["modified"] = 1, ["size"] = 2 });
                        for (var j = 0; j < vector.Length; j++)
                        {
                            vector[j] = random.NextSingle() - 0.5f;
                        }
                        var blob = ExactSearch.Encode(vector);
                        digest.AppendData(blob);
                        var score = ExactSearch.Dot(input, vector, false) /
                            Math.Sqrt(ExactSearch.Dot(input, input, false) * ExactSearch.Dot(vector, vector, false));
                        reference.Add(new Match(path, score));
                        await tx.ExecuteAsync("""
                            INSERT INTO assets(source,path,version) VALUES('g',$path,'1/2');
                            INSERT INTO features(source,path,version,kind,model,dimension,data)
                              VALUES('g',$path,'1/2','image',$model,768,$data);
                            """, p =>
                        {
                            p.AddWithValue("$path", path);
                            p.AddWithValue("$model", space.Model);
                            p.AddWithValue("$data", blob);
                        }, token);
                    }
                });
            }
            Assert.Equal(1, await store.Features.ActivateAsync(space, default));
            var expected = reference.OrderByDescending(hit => hit.Score).ThenBy(hit => hit.Id, StringComparer.Ordinal).Take(20).ToArray();
            output.WriteLine($"rows={count} seed=42 dim=768 k=20 sha256={Convert.ToHexStringLower(digest.GetHashAndReset())}");
            foreach (var capacity in new[] { 0, 60 * 1024 * 1024, 2 * 1024 * 1024 })
            {
                var index = new FeatureIndex(db, capacity);
                var elapsed = new List<double>();
                var allocations = new List<long>();
                var first = 0d;
                var io = ReadBytes();
                for (var sample = -3; sample < 30; sample++)
                {
                    if (capacity == 2 * 1024 * 1024)
                    {
                        index.Clear();
                    }
                    var before = GC.GetTotalAllocatedBytes(true);
                    var start = Stopwatch.GetTimestamp();
                    var results = await index.SearchAsync(space, input, 20, visible, default);
                    var ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    var bytes = GC.GetTotalAllocatedBytes(true) - before;
                    if (sample == -3)
                    {
                        first = ms;
                    }
                    if (sample >= 0)
                    {
                        elapsed.Add(ms);
                        allocations.Add(bytes);
                    }
                    Assert.Equal(expected.Select(hit => hit.Id), results.Select(hit => hit.Id));
                    for (var i = 0; i < expected.Length; i++)
                    {
                        Assert.InRange(Math.Abs(results[i].Score - expected[i].Score), 0, 1e-5);
                    }
                    Assert.InRange(index.ResidentBytes, 0, capacity);
                }
                elapsed.Sort();
                allocations.Sort();
                if (count == 100000 && capacity == 60 * 1024 * 1024)
                {
                    Assert.InRange(elapsed[28], 0, 300);
                    Assert.InRange(allocations[28], 0L, 16L * 1024 * 1024);
                }
                using var process = Process.GetCurrentProcess();
                output.WriteLine($"rows={count} pool={capacity} resident={index.ResidentBytes} hits={index.Hits} first={first:F2} " +
                    $"p50={elapsed[14]:F2} p95={elapsed[28]:F2} allocP95={allocations[28]} " +
                    $"peakRSS={process.PeakWorkingSet64} readBytes={ReadBytes() - io}");
            }
        }
        finally
        {
            folder.Delete(true);
        }
    }

    /// <summary>
    /// 读取 Linux 测试进程的物理读取总量
    /// </summary>
    /// <returns>物理读取字节数</returns>
    private static long ReadBytes() => long.Parse(File.ReadLines("/proc/self/io")
        .First(line => line.StartsWith("read_bytes:", StringComparison.Ordinal)).Split(' ')[1],
        System.Globalization.CultureInfo.InvariantCulture);
}
