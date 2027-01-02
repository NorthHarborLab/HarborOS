using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using MistyBerry.Sqlite;
using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 验证只写分片的重启恢复, 重放, 账号边界和原件审核
/// </summary>
public sealed class MobileBackupTests
{
    /// <summary>
    /// 构建固定帧, 保持与手机客户端相同的网络字节顺序
    /// </summary>
    /// <param name="content">模拟原件</param>
    /// <param name="offset">分片起点</param>
    /// <param name="id">本地测试会话编号</param>
    /// <returns>单次受限载荷</returns>
    private static byte[] Frame(byte[] content, int offset = 0, byte id = 1)
    {
        var frame = new byte[60 + Math.Min(1048576, content.Length - offset)];
        "HBK1"u8.CopyTo(frame);
        frame[4] = id;
        SHA256.HashData(content).CopyTo(frame, 20);
        BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(52), content.Length);
        BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(56), offset);
        content.AsSpan(offset, frame.Length - 60).CopyTo(frame.AsSpan(60));
        return frame;
    }

    /// <summary>
    /// 在纯色合成样片中插入合法注释形成多分片大原件, 跨重启后只接受正确的末片
    /// </summary>
    /// <returns>分片和审核测试任务</returns>
    [Fact]
    public async Task OrderedChunksSurviveRestartAndProduceOneOwnerOnlyOriginal()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var jpeg = Convert.FromBase64String(
                "/9j/4AAQSkZJRgABAgAAAQABAAD//gAQTGF2YzYyLjExLjEwMAD/2wBDAAgEBAQEBAUFBQUFBQYGBgYGBgYGBgYGBgYHBwcICAgHBwcGBgcHCAgICAkJCQgICAgJCQoKCgwMCwsODg4RERT/xABLAAEBAAAAAAAAAAAAAAAAAAAACAEBAAAAAAAAAAAAAAAAAAAAABABAAAAAAAAAAAAAAAAAAAAABEBAAAAAAAAAAAAAAAAAAAAAP/AABEIACAAIAMBIgACEQADEQD/2gAMAwEAAhEDEQA/AJ/AAAAAAAB//9k=");
            using var buffer = new MemoryStream();
            buffer.Write(jpeg, 0, 2);
            for (var i = 0; i < 144; i++)
            {
                buffer.Write([255, 254, 255, 255]);
                buffer.Write(new byte[65533]);
            }
            buffer.Write(jpeg.AsSpan(2));
            var original = buffer.ToArray();
            var first = Frame(original);
            var last = Frame(original, 9 * 1048576);
            var owner = new JsonObject { ["id"] = "b", ["source"] = "a", ["account"] = 1L, ["backup"] = true, ["expires"] = 4102444800000L };
            var path = Path.Combine(dir.FullName, "photos.db");
            var folders = new JsonArray("a");
            using (var before = new SqliteDatabase(path))
            {
                var initial = new PhotoStore(before);
                await initial.InitializeAsync();
                await before.ExecuteWriteAsync("INSERT INTO sources(id,account,expires) VALUES('a',1,4102444800000)");
                Assert.Equal(409, await initial.ReceiveBackupAsync(owner, last, default));
                Assert.Equal(204, await initial.ReceiveBackupAsync(owner, first, default));
                for (var part = 1; part < 9; part++)
                {
                    Assert.Equal(204, await initial.ReceiveBackupAsync(owner, Frame(original, part * 1048576), default));
                }
                Assert.Empty(await initial.InboxAsync(1, folders, default));
            }
            using var db = new SqliteDatabase(path);
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            Assert.Equal(204, await store.ReceiveBackupAsync(owner, first, default));
            first[^1]++;
            Assert.Equal(422, await store.ReceiveBackupAsync(owner, first, default));
            owner["account"] = 2L;
            Assert.Equal(403, await store.ReceiveBackupAsync(owner, last, default));
            owner["account"] = 1L;
            owner["id"] = "other";
            Assert.Equal(409, await store.ReceiveBackupAsync(owner, last, default));
            owner["id"] = "b";
            Assert.Equal(204, await store.ReceiveBackupAsync(owner, last, default));
            Assert.Equal(204, await store.ReceiveBackupAsync(owner, last, default));
            var accepted = Assert.Single(await store.InboxAsync(1, folders, default))!;
            var id = accepted["id"]!.ToString();
            Assert.Equal(".jpg", accepted["extension"]!.ToString());
            Assert.Equal(original.Length, accepted["size"]!.GetValue<long>());
            Assert.Null(await store.ReviewAsync(2, id, folders, default, true));
            Assert.Null(await store.ReviewAsync(1, id, [], default, true));
            var preview = await store.ReviewAsync(1, id, folders, default);
            Assert.Equal("image/jpeg", GalleryApi.UploadType(preview));
            Assert.True(preview!.Length < 524288);
            Assert.Equal(original, await store.ReviewAsync(1, id, folders, default, true));
            Assert.Equal(1, await store.DiscardAsync(1, id, default));
            Assert.Equal(204, await store.ReceiveBackupAsync(owner, last, default));
            Assert.Empty(await store.InboxAsync(1, folders, default));
            await store.RevokeBackupAsync("b", default);
            Assert.Equal(403, await store.ReceiveBackupAsync(owner, first, default));
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM backup_parts"));
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM backup_chunks"));
        }
        finally
        {
            dir.Delete(true);
        }
    }

    /// <summary>
    /// 手机原件保留独立配额, 过期, 无效格式, 错误摘要及错误权限不能入库
    /// </summary>
    /// <returns>失败路径测试任务</returns>
    [Fact]
    public async Task ReservationsNeverConsumeRegularDropSlots()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(dir.FullName, "photos.db"));
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            await db.ExecuteWriteAsync("INSERT INTO sources(id,account,expires) VALUES('a',1,4102444800000),('c',2,4102444800000)");
            var grant = new JsonObject { ["id"] = "b", ["source"] = "a", ["account"] = 1L, ["expires"] = 4102444800000L };
            var invalid = Frame([1, 2, 3]);
            Assert.Equal(403, await store.ReceiveBackupAsync(grant, invalid, default));
            grant["backup"] = true;
            Assert.Equal(422, await store.ReceiveBackupAsync(grant, [], default));
            Assert.Equal(422, await store.ReceiveBackupAsync(grant, invalid, default));
            invalid[20]++;
            Assert.Equal(422, await store.ReceiveBackupAsync(grant, invalid, default));
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM backup_parts"));
            var large = new byte[67108864];
            var first = Frame(large);
            for (byte i = 1; i <= 7; i++)
            {
                first[4] = i;
                Assert.Equal(204, await store.ReceiveBackupAsync(grant, first, default));
            }
            first[4]++;
            BinaryPrimitives.WriteInt32BigEndian(first.AsSpan(52), large.Length + 1);
            Assert.Equal(422, await store.ReceiveBackupAsync(grant, first, default));
            BinaryPrimitives.WriteInt32BigEndian(first.AsSpan(52), large.Length);
            Assert.Equal(429, await store.ReceiveBackupAsync(grant, first, default));
            Assert.True(await store.ReceiveAsync(grant, [255, 216, 255], default));
            var second = new JsonObject { ["id"] = "d", ["source"] = "c", ["account"] = 2L, ["expires"] = 4102444800000L };
            Assert.True(await store.ReceiveAsync(second, [255, 216, 255], default));
            await db.ExecuteWriteAsync("UPDATE backup_parts SET touched=1");
            Assert.Equal(409, await store.ReceiveBackupAsync(grant, Frame(large, 1048576), default));
            Assert.True(await store.ReceiveAsync(grant, [255, 216, 255], default));
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM backup_chunks"));
            Assert.Equal(204, await store.ReceiveBackupAsync(grant, first, default));
            await db.ExecuteWriteAsync("UPDATE backup_parts SET expires=1");
            await store.ExpireBackupsAsync(default);
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM backup_chunks"));
            Assert.Equal(204, await store.ReceiveBackupAsync(grant, first, default));
            await store.RevokeBackupAsync("b", default);
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM backup_chunks"));
            grant["id"] = "expired";
            grant["expires"] = 1L;
            Assert.Equal(403, await store.ReceiveBackupAsync(grant, first, default));
            Assert.Empty(await store.InboxAsync(1, [], default));
        }
        finally
        {
            dir.Delete(true);
        }
    }

    /// <summary>
    /// 使用合成手机照片和尾部索引短视频核对封面隔离及原件逐字节另存
    /// </summary>
    /// <returns>格式验证和审核任务</returns>
    [Fact]
    public async Task PhoneHeicAndMp4KeepExactBytesBehindReview()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var heic = Convert.FromBase64String(
            "AAAAHGZ0eXBoZWljAAAAAGhlaWNtaWYxbWlhZgAAAWJtZXRhAAAAAAAAAC9oZGxyAAAAAAAAAABwaWN0AAAAAAAAAAAAAAAAUGljdHVyZUhhbmRsZXIAAAAADnBpdG0AAAAAAAEAAAAeaWxvYwAAAABEAAABAAEAAAABAAABhgAAAB0AAAAoaWluZgAAAAAAAQAAABppbmZlAgAAAAABAABodmMxQ29sb3IAAAAA02lwcnAAAAC0aXBjbwAAABRpc3BlAAAAAAAAAFAAAAAoAAAAEHBpeGkAAAAAAwgICAAAAHVodmNDAQFgAAAAkAAAAAAAHvAA/P34+AAADwOgAAEAGEABDAH//wFgAAADAJAAAAMAAAMAHpWYCaEAAQApQgEBAWAAAAMAkAAAAwAAAwAeoCiClllZrkyvAWgIAAADAAgAAAMAyECiAAEABkQBwXPQiQAAABNjb2xybmNseAACAAIAAgAAAAAXaXBtYQAAAAAAAAABAAEEAQKDBAAAACVtZGF0AAAAGSgBrx2A8A4I/+OYP5S8Lmo9OLsrYoYEPrg=");
            var movie = Path.Combine(dir.FullName, "phone.mp4");
            var start = new ProcessStartInfo("ffmpeg") { UseShellExecute = false };
            foreach (var arg in new[] { "-nostdin", "-v", "error", "-f", "lavfi", "-i", "testsrc2=size=64x64:duration=1", "-threads", "1", "-c:v", "mpeg4", movie })
            {
                start.ArgumentList.Add(arg);
            }
            using var process = Process.Start(start)!;
            await process.WaitForExitAsync();
            Assert.Equal(0, process.ExitCode);
            var video = await File.ReadAllBytesAsync(movie);
            using var db = new SqliteDatabase(Path.Combine(dir.FullName, "photos.db"));
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            await db.ExecuteWriteAsync("INSERT INTO sources(id,account,expires) VALUES('a',1,4102444800000)");
            var owner = new JsonObject { ["id"] = "b", ["source"] = "a", ["account"] = 1L, ["backup"] = true, ["expires"] = 4102444800000L };
            var folders = new JsonArray("a");
            byte number = 0;
            foreach (var (bytes, ext) in new[] { (heic, ".heic"), (video, ".mp4") })
            {
                Assert.Throws<InvalidDataException>(() => GalleryApi.UploadType(bytes));
                Assert.Equal(204, await store.ReceiveBackupAsync(owner, Frame(bytes, 0, ++number), default));
                var pending = Assert.Single(await store.InboxAsync(1, folders, default))!;
                Assert.Equal(ext, pending["extension"]!.ToString());
                var id = pending["id"]!.ToString();
                var cover = await store.ReviewAsync(1, id, folders, default);
                Assert.Equal("image/jpeg", GalleryApi.UploadType(cover));
                Assert.Equal(bytes, await store.ReviewAsync(1, id, folders, default, true));
                Assert.Equal(1, await store.DiscardAsync(1, id, default));
            }
        }
        finally
        {
            dir.Delete(true);
        }
    }

    /// <summary>
    /// 撤销请求丢失回执后从内核实时有效列表对账, 不影响其他账号或仍有效的授权
    /// </summary>
    /// <returns>断点持久化, 授权隔离和可重复回收验证任务</returns>
    [Fact]
    public async Task RevocationReconcilesMissingResponseAfterRestart()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(root.FullName, "links.db");
            var id = Guid.NewGuid().ToString("N");
            var active = new JsonArray((JsonNode)new JsonObject { ["id"] = id });
            using (var current = new SqliteDatabase(path))
            {
                var store = new PhotoStore(current);
                await store.InitializeAsync();
                Assert.True(await store.StartRevocationAsync(1, id, active, default));
                await store.ReconcileRevocationsAsync(1, active, default);
                Assert.Equal(0, await current.QueryScalarInt64Async("SELECT count(*) FROM backup_revoked"));
            }
            using var reopened = new SqliteDatabase(path);
            var library = new PhotoStore(reopened);
            await library.InitializeAsync();
            await library.ReconcileRevocationsAsync(2, [], default);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => library.StartRevocationAsync(2, id, [], default));
            Assert.Equal(0, await reopened.QueryScalarInt64Async("SELECT count(*) FROM backup_revoked"));
            await library.ReconcileRevocationsAsync(1, [], default);
            Assert.False(await library.StartRevocationAsync(1, id, [], default));
            await library.ReconcileRevocationsAsync(1, [], default);
            Assert.Equal(1, await reopened.QueryScalarInt64Async("SELECT count(*) FROM backup_revoked"));
            Assert.Equal(1, await reopened.QueryScalarInt64Async("SELECT count(*) FROM link_revocations WHERE completed>0"));
        }
        finally
        {
            root.Delete(true);
        }
    }
}
