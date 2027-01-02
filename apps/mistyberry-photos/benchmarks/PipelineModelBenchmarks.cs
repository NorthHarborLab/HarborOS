using System.Diagnostics;
using System.Text.Json.Nodes;
using MistyBerry.Sqlite;
using Xunit;
using Xunit.Abstractions;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 通过真实导入, 启用, 图文推理和移除接口验证模型生命周期, 不接触个人图片
/// </summary>
/// <param name="output">只包含耗时, 轮次及合成样本对齐度的报告</param>
public sealed class PipelineModelBenchmarks(ITestOutputHelper output)
{
    /// <summary>
    /// 构造与工作器启动自检一致的渐变帧
    /// </summary>
    /// <returns>供本地工作器使用的二进制帧编码</returns>
    private static string Sample()
    {
        var header = "P6\n224 224\n255\n"u8;
        var bytes = new byte[header.Length + 224 * 224 * 3];
        header.CopyTo(bytes);
        for (var i = 0; i < 224 * 224; i++)
        {
            var offset = header.Length + 3 * i;
            bytes[offset] = (byte)(i % 224);
            bytes[offset + 1] = (byte)(i / 224);
            bytes[offset + 2] = i % 224 < 112 ? byte.MaxValue : (byte)0;
        }
        return Convert.ToBase64String(bytes);
    }

    /// <summary>
    /// 每轮从空私库启动, 对同一组图文复用进程后移除模型并拒绝旧代次请求
    /// </summary>
    /// <returns>三次独立冷启动与热推理验证</returns>
    [Fact]
    public async Task MeasureColdWarmAndRemoval()
    {
        var path = Environment.GetEnvironmentVariable("MISTYBERRY_PHOTO_TEST_CLIP") ?? throw new InvalidOperationException();
        Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "ort", "dist", "index.js")));
        var text = new JsonObject { ["query"] = "一张蓝色和绿色的图片" };
        var image = new JsonObject { ["frame"] = Sample() };
        for (var round = 1; round <= 3; round++)
        {
            var root = Directory.CreateTempSubdirectory();
            try
            {
                using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
                var store = new PhotoStore(db);
                await store.InitializeAsync();
                var grants = JsonNode.Parse("""
                    [{"id":"a","account":1,"expires":9999999999999,"derive":true,"preview":true,"media":true}]
                    """)!.AsArray();
                await store.ReconcileAsync(grants, default);
                var files = JsonNode.Parse("""[{"path":"test.jpg","key":"sample","modified":5,"size":12}]""")!.AsArray();
                Assert.True(await store.CompleteAsync(Assert.IsType<ScanLease>(await store.ClaimAsync(1, default)), files, 2, default));
                await store.SaveRenderAsync(Assert.IsType<RenderJob>(await store.NextAsync(default)), [1], false, default);
                using var model = new ClipModel(root.FullName);
                await using var stream = File.OpenRead(path);
                Assert.Equal(ClipModel.Length, stream.Length);
                while (stream.Position < stream.Length)
                {
                    var offset = stream.Position;
                    var chunk = new byte[Math.Min(131072L, stream.Length - offset)];
                    await stream.ReadExactlyAsync(chunk);
                    Assert.Equal(stream.Position, await model.AppendAsync(1, offset, chunk, default));
                }
                Assert.True(model.Installed(1));
                var watch = Stopwatch.StartNew();
                await model.ConfigureAsync(1, store, "enable", default);
                var startup = watch.Elapsed.TotalMilliseconds;
                var job = Assert.IsType<RenderJob>(await store.NextAsync(default));
                Assert.Equal(256, job.Flags);
                watch.Restart();
                var first = await model.RunAsync(store, 1, job.Revision, image, default);
                var firstImage = watch.Elapsed.TotalMilliseconds;
                watch.Restart();
                var second = await model.RunAsync(store, 1, job.Revision, image, default);
                var warmImage = watch.Elapsed.TotalMilliseconds;
                watch.Restart();
                var query = await model.RunAsync(store, 1, job.Revision, text, default);
                var warmText = watch.Elapsed.TotalMilliseconds;
                Assert.Equal(512, first.Vector.Length);
                Assert.Equal(first.Vector, second.Vector);
                var score = first.Vector.Zip(query.Vector, (x, y) => x * y).Sum();
                Assert.InRange(score, 0.34212f, 0.50212f);
                Assert.True(await store.SaveSemanticAsync(job, first.Vector, first.Category, default));
                Assert.Null(await store.NextAsync(default));
                await model.ConfigureAsync(1, store, "remove", default);
                Assert.False(model.Installed(1));
                Assert.Equal(0, model.Offset(1));
                Assert.Null(await store.SemanticGenerationAsync(1, default));
                Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM semantic_images"));
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() => model.RunAsync(store, 1, job.Revision, image, default));
                output.WriteLine($"round={round} startMs={startup:F2} firstImageMs={firstImage:F2} warmImageMs={warmImage:F2} warmTextMs={warmText:F2} cosine={score:F5}");
            }
            finally
            {
                root.Delete(true);
            }
        }
    }
}
