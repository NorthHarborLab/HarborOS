using System.Text.Json.Nodes;
using MistyBerry.Sqlite;
using MistyBerry.Vector;
using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 验证相册私库的向量精度和可见范围
/// </summary>
public sealed class FeatureTests
{
    /// <summary>
    /// 固定数据对照双精度排序和尾部, 覆盖坏数据与空集合
    /// </summary>
    /// <param name="dimension">维度</param>
    /// <param name="k">候选上限</param>
    [Theory]
    [InlineData(767, 1)]
    [InlineData(767, 20)]
    [InlineData(767, 100)]
    [InlineData(768, 1)]
    [InlineData(768, 20)]
    [InlineData(768, 100)]
    public void ExactRankingMatchesScalar(int dimension, int k)
    {
        var random = new Random(42);
        var input = Enumerable.Range(0, dimension).Select(_ => random.NextSingle() - 0.5f).ToArray();
        var query = new ExactSearch(input, k);
        Assert.Empty(query.Results());
        Assert.False(query.Add("bad", [1]));
        Assert.False(query.Add("zero", new byte[dimension * 4]));
        Assert.Throws<ArgumentException>(() => ExactSearch.Encode([float.NaN]));
        Assert.Throws<ArgumentException>(() => ExactSearch.Encode([0]));
        var reference = new List<Match>();
        for (var i = 0; i < 201; i++)
        {
            var values = Enumerable.Range(0, dimension).Select(_ => random.NextSingle() - 0.5f).ToArray();
            var scalar = ExactSearch.Dot(input, values, false);
            Assert.InRange(Math.Abs(ExactSearch.Dot(input, values) - scalar), 0, 1e-5);
            var score = scalar / Math.Sqrt(ExactSearch.Dot(input, input, false) * ExactSearch.Dot(values, values, false));
            var id = $"sample-{i}";
            reference.Add(new Match(id, score));
            Assert.True(query.Add(id, ExactSearch.Encode(values)));
        }
        var matches = query.Results();
        var ordered = reference.OrderByDescending(row => row.Score).Take(k).ToArray();
        Assert.Equal(ordered.Select(item => item.Id), matches.Select(item => item.Id));
        for (var i = 0; i < k; i++)
        {
            Assert.InRange(Math.Abs(matches[i].Score - ordered[i].Score), 0, 1e-5);
        }
    }

    /// <summary>
    /// 在独立测试库验证模型代次, 缓存, 撤权和融合
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task ActiveModelAndGrantFenceCachedResults()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            await store.ReconcileAsync(JsonNode.Parse("""[{"id":"a","account":1,"expires":9999999999999}]""")!.AsArray(), default);
            var lease = Assert.IsType<ScanLease>(await store.ClaimAsync(1, default));
            await store.CompleteAsync(lease, JsonNode.Parse("""
                [{"path":"z","modified":1,"size":2},{"path":"a","modified":1,"size":2}]
                """)!.AsArray(), 2, default);
            var visible = JsonNode.Parse("""[{"path":"a","modified":1,"size":2}]""")!.AsArray();
            Assert.Single(await store.FindAsync(1, "a", "a", visible, default));
            Assert.Empty(await store.FindAsync(1, "a", "z", visible, default));
            Assert.Empty(await store.FindAsync(2, "a", "a", visible, default));
            visible[0]!["modified"] = 2;
            Assert.Empty(await store.FindAsync(1, "a", "a", visible, default));
            var first = new FeatureSpace(1, "a", "image", new string('a', 64), 3);
            var next = first with { Model = new string('b', 64) };
            var index = store.Features;
            var full = JsonNode.Parse("""[{"path":"z","modified":1,"size":2},{"path":"a","modified":1,"size":2}]""")!.AsArray();
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            Assert.Equal(2, await index.ScheduleAsync(first, default));
            Assert.Equal(0, await index.ScheduleAsync(first, default));
            for (var i = 0; i < 2; i++)
            {
                var job = Assert.IsType<ModelLease>(await index.TakeAsync(first, now, default));
                Assert.Equal(1, await index.PutAsync(first, job, [1, 2, 3], default));
                Assert.Equal(0, await index.PutAsync(first, job, [1, 2, 3], default));
            }
            Assert.Equal(1, await index.ActivateAsync(first, default));
            Assert.Equal(2, await index.ScheduleAsync(next, default));
            var work = Assert.IsType<ModelLease>(await index.TakeAsync(next, now, default));
            Assert.Equal(1, await index.PutAsync(next, work, [3, 2, 1], default));
            Assert.Equal(0, await index.ActivateAsync(next, default));
            var hits = await index.SearchAsync(first, [1, 2, 3], 20, full, default);
            Assert.Equal(["a", "z"], hits.Select(hit => hit.Id));
            Assert.True(index.ResidentBytes > 0);
            var rules = JsonNode.Parse("""{"flags":1,"threshold":55,"words":[]}""")!.AsObject();
            await store.ConfigurePrivacyAsync(1, rules, default);
            Assert.Empty(await index.SearchAsync(first, [1, 2, 3], 20, full, default));
            rules["flags"] = 0;
            await store.ConfigurePrivacyAsync(1, rules, default);
            var entry = new FeatureIndex.Entry("a", "1:2", ExactSearch.Encode([1, 2, 3]));
            Assert.True(entry.Intact);
            entry.Blob[^1] ^= 1;
            Assert.False(entry.Intact);
            Assert.Empty(await index.SearchAsync(first, [1, 2, 3], 1, visible, default));
            var subset = new JsonArray(full[0]!.DeepClone());
            Assert.Equal("z", Assert.Single(await index.SearchAsync(first, [1, 2, 3], 1, subset, default)).Id);
            var fused = await store.FindAsync(1, "a", "no text match", subset, default, (first, [1, 2, 3]));
            Assert.Equal("z", Assert.Single(fused)!.GetValue<string>());
            Assert.Equal(hits, await index.SearchAsync(first, [1, 2, 3], 20, full, default));
            Assert.Equal(hits, await new FeatureIndex(db, 0).SearchAsync(first, [1, 2, 3], 20, full, default));
            Assert.Empty(await index.SearchAsync(first with { Account = 2 }, [1, 2, 3], 20, full, default));
            work = Assert.IsType<ModelLease>(await index.TakeAsync(next, now, default));
            Assert.Equal(1, await index.PutAsync(next, work, [1, 3, 2], default));
            Assert.Equal(1, await index.ActivateAsync(next, default));
            Assert.Empty(await index.SearchAsync(first, [1, 2, 3], 20, full, default));
            Assert.Equal(1, await index.ActivateAsync(first, default));
            Assert.Equal(["z", "a"], FeatureIndex.Fuse(2, ["a", "z", "a"], ["z"]));
            await db.ExecuteWriteAsync("""
                INSERT INTO annotations VALUES('a','a','handmade','tag',1,'corrected');
                DELETE FROM features;
                """);
            Assert.Equal(2, await index.ScheduleAsync(first, default));
            for (var i = 0; i < 2; i++)
            {
                var job = Assert.IsType<ModelLease>(await index.TakeAsync(first, now, default));
                Assert.Equal(1, await index.PutAsync(first, job, [1, 2, 3], default));
            }
            Assert.Equal(1, await db.QueryScalarInt64Async("""
                SELECT count(*) FROM annotations WHERE album='handmade' AND tags='tag' AND favorite=1 AND correction='corrected'
                """));
            await store.ReconcileAsync([], default);
            Assert.Empty(await index.SearchAsync(first, [1, 2, 3], 20, full, default));
            Assert.Equal(0, index.ResidentBytes);
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM features"));
        }
        finally
        {
            root.Delete(true);
        }
    }
}
