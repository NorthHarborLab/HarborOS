using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 模拟受控的媒体分片服务, 校验备份摘要仅覆盖同一授权下的完整原件
/// </summary>
public sealed class BackupHashTests
{
    /// <summary>
    /// 隔离测试中由当前账号持有的目录代次
    /// </summary>
    private const string Source = "0123456789abcdef0123456789abcdef";

    /// <summary>
    /// 测试专用的原件版本, 不是内容摘要
    /// </summary>
    private static readonly string Key = new('a', 64);

    /// <summary>
    /// 返回只允许前台读取原件的有效来源
    /// </summary>
    /// <param name="ct">停止信号</param>
    /// <returns>测试授权清单</returns>
    private static Task<JsonArray> GrantsAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult<JsonArray>([new JsonObject
        {
            ["id"] = Source, ["account"] = 1L, ["expires"] = long.MaxValue, ["media"] = true, ["preview"] = true
        }]);
    }

    /// <summary>
    /// 构造含预期长度或媒体正文的单次应答
    /// </summary>
    /// <param name="size">模拟原件的字节数</param>
    /// <param name="chunk">分片正文, 为空则返回原件信息</param>
    /// <returns>可由被测逻辑释放的响应</returns>
    private static Task<HttpResponseMessage> ReplyAsync(long size, byte[]? chunk = null)
    {
        var reply = new HttpResponseMessage();
        if (chunk is null)
        {
            reply.Content = new StringContent($$"""{"name":"test.mp4","size":{{size}},"type":"video/mp4"}""",
                Encoding.UTF8, "application/json");
        }
        else
        {
            reply.Content = new ByteArrayContent(chunk);
            reply.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("video/mp4");
        }
        return Task.FromResult(reply);
    }

    /// <summary>
    /// 在整片边界及末片不足一兆字节时, 均固定版本按顺序计算同一份小写摘要
    /// </summary>
    /// <param name="tail">最后一片的字节数, 为零时只有完整片</param>
    /// <returns>异步测试任务</returns>
    [Theory]
    [InlineData(0)]
    [InlineData(17)]
    public async Task UsesExactVersionThroughFinalRecheck(int tail)
    {
        var bytes = new byte[MediaEngine.Chunk + tail];
        new Random(42).NextBytes(bytes);
        var paths = new List<string>();
        var prefix = $"media/{Source}/{Key}-";
        var hashes = await GalleryApi.BackupHashAsync(1, Source, Key, GrantsAsync, (path, _) =>
        {
            paths.Add(path);
            return path == prefix + "info" ? ReplyAsync(bytes.Length)
                : ReplyAsync(bytes.Length, path == prefix + "0" ? bytes[..MediaEngine.Chunk] : bytes[MediaEngine.Chunk..]);
        }, default);
        Assert.Equal(2, hashes.Count);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), hashes["digest"]!.GetValue<string>());
        Assert.Equal(bytes.Length, hashes["size"]!.GetValue<long>());
        Assert.Equal(tail == 0 ? new[] { prefix + "info", prefix + "0", prefix + "info" }
            : new[] { prefix + "info", prefix + "0", prefix + "1", prefix + "info" }, paths);
    }

    /// <summary>
    /// 即使响应头声称长度正确, 收到不足或超出预期的正文也不能交付摘要
    /// </summary>
    /// <param name="length">故意错配的响应长度</param>
    /// <returns>异步测试任务</returns>
    [Theory]
    [InlineData(15)]
    [InlineData(17)]
    public async Task RejectsWrongChunkLength(int length)
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => GalleryApi.BackupHashAsync(1, Source, Key, GrantsAsync,
            async (path, _) =>
            {
                if (path.EndsWith("-info", StringComparison.Ordinal))
                {
                    return await ReplyAsync(16);
                }
                var reply = await ReplyAsync(16, new byte[length]);
                reply.Content.Headers.ContentLength = 16;
                return reply;
            }, default));
    }

    /// <summary>
    /// 未登录, 跨账号, 路径注入和缺少大视频许可均应在读取正文前拒绝
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task RequiresCurrentOwnerAndMediaPermission()
    {
        foreach (var account in new long[] { 0, 2 })
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => GalleryApi.BackupHashAsync(account, Source, Key,
                GrantsAsync, (_, _) => throw new InvalidOperationException(), default));
        }
        await Assert.ThrowsAsync<ArgumentException>(() => GalleryApi.BackupHashAsync(1, "../private", Key, GrantsAsync,
            (_, _) => throw new InvalidOperationException(), default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => GalleryApi.BackupHashAsync(1, Source, Key, GrantsAsync,
            (path, _) => path.EndsWith("-info", StringComparison.Ordinal) ? ReplyAsync(129L * MediaEngine.Chunk)
                : throw new InvalidOperationException(), default));
    }

    /// <summary>
    /// 最后一片返回后撤权或原件版本已经失效, 必须销毁暂存摘要
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task RejectsRevocationAndChangedMetadataAfterLastChunk()
    {
        var checks = 0;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => GalleryApi.BackupHashAsync(1, Source, Key,
            ct => ++checks == 1 ? GrantsAsync(ct) : Task.FromResult(new JsonArray()),
            (path, _) => ReplyAsync(16, path.EndsWith("-info", StringComparison.Ordinal) ? null : new byte[16]), default));
        Assert.Equal(2, checks);
        var info = 0;
        await Assert.ThrowsAsync<InvalidDataException>(() => GalleryApi.BackupHashAsync(1, Source, Key, GrantsAsync,
            (path, _) => path.EndsWith("-info", StringComparison.Ordinal) ? ReplyAsync(++info == 1 ? 16 : 17)
                : ReplyAsync(16, new byte[16]), default));
        Assert.Equal(2, info);
    }
}
