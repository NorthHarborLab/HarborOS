using System.Text;
using MistyBerry.Sqlite;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 基于隔离的原生安装包验证语义模型和单项元数据写入
/// </summary>
public sealed partial class M3PackageRuntimeTests
{
    /// <summary>
    /// 实际导入离线模型或按显式测试开关从固定源下载, 等待后台结果并验证用途关闭, 另在单独副本上执行原件写回
    /// </summary>
    /// <param name="photos">只读相册私库</param>
    /// <param name="folder">测试来源目录</param>
    /// <param name="source">当前目录授权编号</param>
    /// <param name="name">已经完成缩略图的测试图片名</param>
    /// <param name="fixture">原件样本字节</param>
    /// <returns>异步验证任务</returns>
    private async Task VerifySemanticAndWritebackAsync(SqliteDatabase photos, string folder, string source, string name, byte[] fixture)
    {
        const string api = "apps/mistyberry-photos/";
        var model = Environment.GetEnvironmentVariable("MISTYBERRY_PHOTO_TEST_CLIP");
        var download = Environment.GetEnvironmentVariable("MISTYBERRY_PHOTO_TEST_CLIP_DOWNLOAD") == "1";
        if (download || !string.IsNullOrEmpty(model))
        {
            const string route = api + "semantic";
            var state = await SendJsonAsync(route, """{"action":"status"}""");
            Assert.False(state.GetProperty("enabled").GetBoolean());
            if (download)
            {
                long offset = 0;
                do
                {
                    var receipt = await SendJsonAsync(route, $$"""{"action":"download","offset":{{offset}}}""");
                    Assert.False(receipt.GetProperty("enabled").GetBoolean());
                    Assert.True(receipt.GetProperty("error").ValueKind == System.Text.Json.JsonValueKind.Null,
                        $"Download at {offset} failed: {receipt.GetProperty("error")}");
                    var next = receipt.GetProperty("offset").GetInt64();
                    if (receipt.GetProperty("installed").GetBoolean())
                    {
                        Assert.Equal(0, next);
                        break;
                    }
                    Assert.InRange(next, offset + 1, 190951943);
                    Assert.Equal(0, next % 131072);
                    if (offset == 0)
                    {
                        var paused = await SendJsonAsync(route, """{"action":"status"}""");
                        Assert.Equal(next, paused.GetProperty("offset").GetInt64());
                        var stale = await SendJsonAsync(route, """{"action":"download","offset":0}""");
                        Assert.Equal("conflict", stale.GetProperty("error").GetString());
                    }
                    offset = next;
                }
                while (true);
            }
            else
            {
                await using var input = File.OpenRead(model!);
                Assert.Equal(190951944, input.Length);
                var buffer = new byte[131072];
                while (input.Position < input.Length)
                {
                    var offset = input.Position;
                    var count = (int)Math.Min(input.Length - offset, buffer.Length);
                    await input.ReadExactlyAsync(buffer.AsMemory(0, count));
                    var response = await SendJsonAsync(route,
                        $$"""{"action":"part","offset":{{offset}},"data":"{{Convert.ToBase64String(buffer, 0, count)}}"}""");
                    Assert.Equal(input.Position, response.GetProperty("offset").GetInt64());
                }
            }
            var enabled = await SendJsonAsync(route, """{"action":"enable"}""");
            Assert.True(enabled.GetProperty("enabled").GetBoolean());
            // 另一个旧窗口此时清除下载断点, 不得删除已发布模型或停用分析
            var kept = await SendJsonAsync(route, """{"action":"discard"}""");
            Assert.True(kept.GetProperty("installed").GetBoolean());
            Assert.True(kept.GetProperty("enabled").GetBoolean());
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(75));
            while (await photos.QueryScalarInt64Async("SELECT count(*) FROM semantic_images") == 0)
            {
                await Task.Delay(500, stop.Token);
            }
            var matches = await SendJsonAsync(route, """{"action":"search","query":"一张深色的图片"}""");
            Assert.True(matches.EnumerateArray().First().GetProperty("image").GetBoolean());
            var combined = await SendJsonAsync(route, $$"""{"action":"search","query":"{{name}}","blend":true}""");
            Assert.True(combined.EnumerateArray().First().GetProperty("name").GetBoolean());
            var ticket = kept.GetProperty("index").GetProperty("ticket").GetString();
            var rebuilding = await SendJsonAsync(route, $$"""{"action":"rebuild","ticket":"{{ticket}}"}""");
            Assert.Equal("building", rebuilding.GetProperty("index").GetProperty("phase").GetString());
            var current = await SendJsonAsync(route, """{"action":"search","query":"一张深色的图片"}""");
            Assert.True(current.EnumerateArray().First().GetProperty("image").GetBoolean());
            // 前台 HTTP 请求会让后台任务让位, 只读轮询私库, 追平后再从前台独立复核覆盖与代次。
            var nextTicket = rebuilding.GetProperty("index").GetProperty("ticket").GetString()!;
            long coverage;
            do
            {
                coverage = await photos.QueryScalarInt64Async("""
                    SELECT CASE WHEN count(*)=count(i.asset) THEN count(i.asset) ELSE 0 END
                    FROM semantic_writers w JOIN semantic_settings o ON o.account=w.owner AND o.building_generation=w.generation
                    LEFT JOIN semantic_vectors i ON i.owner=w.owner AND i.asset=w.asset AND i.slot=w.slot
                    WHERE CAST(w.generation AS TEXT)=$ticket
                    """, p => p.AddWithValue("$ticket", nextTicket));
                if (coverage == 0)
                {
                    await Task.Delay(500, stop.Token);
                }
            }
            while (coverage == 0);
            var index = (await SendJsonAsync(route, """{"action":"status"}""")).GetProperty("index");
            Assert.Equal("building", index.GetProperty("phase").GetString());
            Assert.Equal(nextTicket, index.GetProperty("ticket").GetString());
            Assert.Equal(coverage, index.GetProperty("total").GetInt64());
            Assert.Equal(coverage, index.GetProperty("ready").GetInt64());
            // 重启夹具的 copy.png 采用 JPEG 原始字节, 也必须正常解析并进入新代。
            Assert.Equal(0, index.GetProperty("unreadable").GetInt64());
            Assert.Equal(await photos.QueryScalarInt64Async("SELECT count(*) FROM assets WHERE source=$id AND NOT video",
                p => p.AddWithValue("$id", source)), coverage);
            Assert.NotEqual(ticket, nextTicket);
            var switched = await SendJsonAsync(route, $$"""{"action":"activate","ticket":"{{nextTicket}}"}""");
            Assert.Equal("backup", switched.GetProperty("index").GetProperty("phase").GetString());
            var rollbackTicket = switched.GetProperty("index").GetProperty("ticket").GetString();
            var reverted = await SendJsonAsync(route, $$"""{"action":"rollback","ticket":"{{rollbackTicket}}"}""");
            Assert.Equal("active", reverted.GetProperty("index").GetProperty("phase").GetString());
            var restored = await SendJsonAsync(route, """{"action":"search","query":"一张深色的图片"}""");
            Assert.True(restored.EnumerateArray().First().GetProperty("image").GetBoolean());
            var disabled = await SendJsonAsync(route, """{"action":"remove"}""");
            Assert.False(disabled.GetProperty("installed").GetBoolean());
            Assert.Equal(0, await photos.QueryScalarInt64Async("SELECT count(*) FROM semantic_images"));
            using var denied = await SendRawAsync(route, """{"action":"search","query":"测试"}""", 403);
        }
        if (Environment.GetEnvironmentVariable("MISTYBERRY_PHOTO_TEST_WRITEBACK") == "1")
        {
            var path = Path.Combine(folder, "writeback.jpg");
            await File.WriteAllBytesAsync(path, fixture);
            using var refresh = await SendRawAsync(api + "sources/" + source, "{}", 204);
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(65));
            string? key;
            while ((key = await photos.QueryScalarStringAsync("SELECT fingerprint FROM assets WHERE path='writeback.jpg'")) is null)
            {
                await Task.Delay(500, stop.Token);
            }
            var grant = await SendJsonAsync("system/file-grants", $$"""{"appId":"mistyberry-photos","path":"{{path}}","isDirectory":false,"writable":true}""");
            var token = grant.GetProperty("grantToken").GetString();
            using var changes = await SendRawAsync(api + "details",
                $$"""{"items":[{"source":"{{source}}","key":"{{key}}"}],"rating":5,"caption":"海边"}""", 204);
            var body = $$"""{"action":"writeback","confirmed":true,"source":"{{source}}","key":"{{key}}","grantToken":"{{token}}"}""";
            var result = await SendJsonAsync(api + "imports", body);
            Assert.NotEqual(key, result.GetProperty("key").GetString());
            var backup = result.GetProperty("backup").GetString()!;
            Assert.Equal(backup, Path.GetFileName(backup));
            Assert.Equal(fixture, await File.ReadAllBytesAsync(Path.Combine(folder, backup)));
            Assert.Contains("海边", Encoding.UTF8.GetString(await File.ReadAllBytesAsync(path)));
            Assert.Equal(fixture, await File.ReadAllBytesAsync(Path.Combine(folder, name)));
        }
    }
}
