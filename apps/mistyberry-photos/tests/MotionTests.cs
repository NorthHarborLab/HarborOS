using System.Text.Json.Nodes;
using MistyBerry.Sqlite;
using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 动态照片只能配对同一授权目录下同名且唯一的视频
/// </summary>
public sealed class MotionTests
{
    /// <summary>
    /// 分页后补查时仍排除同名冲突, 跨账号访问, 目录和授权错误
    /// </summary>
    /// <returns>配对约束测试任务</returns>
    [Fact]
    public async Task CompanionsAreUniqueAndRemainWithinTheGrant()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "motion.db"));
            var library = new PhotoStore(db);
            await library.InitializeAsync();
            var sources = JsonNode.Parse("""[{"id":"a","account":1,"media":true,"preview":true,"expires":9999999999999}]""")!.AsArray();
            await library.ReconcileAsync(sources, default);
            var lease = Assert.IsType<ScanLease>(await library.ClaimAsync(1, default));
            var files = JsonNode.Parse("""
                [{"path":"旅行/one.HEIC","modified":3,"size":2,"key":"x"},
                 {"path":"旅行/one.Mov","modified":2,"size":21,"key":"y"},
                 {"path":"旅行/One.mp4","modified":2,"size":3,"key":"z"},
                 {"path":"one.Mov","modified":3,"size":2,"key":"b"}]
                """)!.AsArray();
            Assert.True(await library.CompleteAsync(lease, files, 2, default));
            var pair = await library.MotionAsync(1, "a", "x", default);
            Assert.Equal("y", pair!["key"]!.ToString());
            Assert.Null(await library.MotionAsync(2, "a", "x", default));
            Assert.Null(await library.MotionAsync(1, "a", "y", default));
            await db.ExecuteWriteAsync("UPDATE sources SET media=0");
            Assert.Null(await library.MotionAsync(1, "a", "x", default));
            await db.ExecuteWriteAsync("UPDATE sources SET media=1;UPDATE assets SET path='旅行/one.mp4' WHERE fingerprint='z'");
            Assert.Null(await library.MotionAsync(1, "a", "x", default));
        }
        finally
        {
            root.Delete(true);
        }
    }
}
