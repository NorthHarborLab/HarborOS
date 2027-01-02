using System.Buffers.Binary;
using System.Diagnostics;
using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 使用本地合成的媒体文件验证受限解码器, 不读取真实照片或访问网络
/// </summary>
public sealed class MediaDecoderTests
{
    /// <summary>
    /// 将自有测试图样编码为单帧文件, 每个样片只在隔离临时目录中存在
    /// </summary>
    /// <param name="pattern">本地生成器及色彩参数</param>
    /// <param name="extension">测试文件扩展名</param>
    /// <param name="encoder">编码参数</param>
    /// <returns>文件内容</returns>
    private static async Task<byte[]> SampleAsync(string pattern, string extension, params string[] encoder)
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName, "sample." + extension);
            var start = new ProcessStartInfo("ffmpeg") { UseShellExecute = false };
            string[] args = ["-nostdin", "-v", "error", "-f", "lavfi", "-i", pattern, "-threads", "1", "-frames:v", "1", .. encoder, path];
            foreach (var arg in args)
            {
                start.ArgumentList.Add(arg);
            }
            using var process = Process.Start(start)!;
            await process.WaitForExitAsync();
            Assert.Equal(0, process.ExitCode);
            return await File.ReadAllBytesAsync(path);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    /// <summary>
    /// 文件后缀与原始格式互换时, 缩略图和双塔模型仍取得一致图像且不扩展允许的媒体类型
    /// </summary>
    /// <param name="extension">真实图像格式</param>
    /// <param name="type">图像的正确类型</param>
    /// <param name="named">扩展名对应的错误类型</param>
    /// <returns>异步验证任务</returns>
    [Theory]
    [InlineData("jpg", "image/jpeg", "image/png")]
    [InlineData("png", "image/png", "image/jpeg")]
    public async Task DecodesNamedCopyByRestrictedImageHeader(string extension, string type, string named)
    {
        var bytes = await SampleAsync("testsrc2=size=80x40", extension);
        var expected = await MediaEngine.FrameAsync(bytes, type, 224, true, default, true);
        Assert.Equal(expected, await MediaEngine.FrameAsync(bytes, named, 224, true, default, true));
        var measured = new PixelCount();
        Assert.NotEmpty(await MediaEngine.FrameAsync(bytes, named, 32, false, default, measure: measured));
        Assert.Equal(3200, measured.Value);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            MediaEngine.FrameAsync(bytes, "application/octet-stream", 32, false, default));
    }

    /// <summary>
    /// 低位深分析输入与缩略图方向一致, 内嵌预览优先选择包含完整扫描的大尺寸版本
    /// </summary>
    /// <returns>格式和方向验证任务</returns>
    [Fact]
    public async Task DecodesHighDepthTiffHeicRotatedJpegAndRawPreview()
    {
        // 用本机编码的八十乘四十纯红画面和标准单项容器合成, 无外部版权素材
        var heic = Convert.FromBase64String(
            "AAAAHGZ0eXBoZWljAAAAAGhlaWNtaWYxbWlhZgAAAWJtZXRhAAAAAAAAAC9oZGxyAAAAAAAAAABwaWN0AAAAAAAAAAAAAAAAUGljdHVyZUhhbmRsZXIAAAAADnBpdG0AAAAAAAEAAAAeaWxvYwAAAABEAAABAAEAAAABAAABhgAAAB0AAAAoaWluZgAAAAAAAQAAABppbmZlAgAAAAABAABodmMxQ29sb3IAAAAA02lwcnAAAAC0aXBjbwAAABRpc3BlAAAAAAAAAFAAAAAoAAAAEHBpeGkAAAAAAwgICAAAAHVodmNDAQFgAAAAkAAAAAAAHvAA/P34+AAADwOgAAEAGEABDAH//wFgAAADAJAAAAMAAAMAHpWYCaEAAQApQgEBAWAAAAMAkAAAAwAAAwAeoCiClllZrkyvAWgIAAADAAgAAAMAyECiAAEABkQBwXPQiQAAABNjb2xybmNseAACAAIAAgAAAAAXaXBtYQAAAAAAAAABAAEEAQKDBAAAACVtZGF0AAAAGSgBrx2A8A4I/+OYP5S8Lmo9OLsrYoYEPrg=");
        var red = await MediaEngine.FrameAsync(heic, "image/heif", 64, true, default);
        Assert.True(red.AsSpan().StartsWith("P6\n64 32\n255\n"u8));
        Assert.True(red[^3] > 230 && red[^2] < 20 && red[^1] < 20);
        var tiff = await SampleAsync("testsrc2=size=80x40,format=rgb48le", "tiff");
        var rgb = await MediaEngine.FrameAsync(tiff, "image/tiff", 64, true, default);
        Assert.Equal(13 + 64 * 32 * 3, rgb.Length);
        var jpeg = await SampleAsync("testsrc2=size=80x40", "jpg");
        var rotation = Convert.FromHexString("FFE1002245786966000049492A0008000000010012010300010000000600000000000000");
        byte[] rotated = [.. jpeg[..2], .. rotation, .. jpeg[2..]];
        var measured = new PixelCount();
        var portrait = await MediaEngine.FrameAsync(rotated, "image/jpeg", 64, true, default, measure: measured);
        Assert.Equal(3200, measured.Value);
        Assert.True(portrait.AsSpan().StartsWith("P6\n32 64\n255\n"u8));
        var small = await SampleAsync("color=green:size=16x16", "jpg");
        byte[] raw = [.. "II*\0"u8, 8, 0, 0, 0, .. small, .. rotated, 255, 216, 255, 0];
        var rawMeasure = new PixelCount();
        Assert.Equal(portrait, await MediaEngine.FrameAsync(raw, "image/x-raw", 64, true, default, measure: rawMeasure));
        Assert.Null(rawMeasure.Value);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            MediaEngine.FrameAsync(raw.AsMemory(0, 20), "image/x-raw", 64, true, default));
    }

    /// <summary>
    /// 同一灰度码值在两种高动态传递函数下均执行色调映射, 交付模型的通道固定为八位
    /// </summary>
    /// <param name="transfer">测试图像的传递函数</param>
    /// <param name="minimum">预期灰度下界</param>
    /// <param name="maximum">预期灰度上界</param>
    /// <returns>动态图像范围验证任务</returns>
    [Theory]
    [InlineData("smpte2084", 180, 220)]
    [InlineData("arib-std-b67", 140, 170)]
    [InlineData("bt709", 115, 135)]
    public async Task AvifUsesDeclaredTransfer(string transfer, int minimum, int maximum)
    {
        var bytes = await SampleAsync("color=gray:size=80x40,format=yuv420p10le," +
            $"setparams=color_primaries=bt2020:color_trc={transfer}:colorspace=bt2020nc", "avif",
            "-c:v", "libaom-av1", "-cpu-used", "8");
        var rgb = await MediaEngine.FrameAsync(bytes, "image/avif", 64, true, default);
        Assert.True(rgb.AsSpan().StartsWith("P6\n64 32\n255\n"u8));
        Assert.InRange((int)rgb[^1], minimum, maximum);
        var measured = new PixelCount();
        var thumb = await MediaEngine.FrameAsync(bytes, "image/avif", 64, false, default, measure: measured);
        Assert.Equal(3200, measured.Value);
        Assert.Equal(255, thumb[0]);
        Assert.Equal(216, thumb[1]);
    }

    /// <summary>
    /// 在真实尾索引影片插入合法空闲块跨越一百二十八兆字节边界, 只需读取受权首尾片
    /// </summary>
    /// <returns>封面及分片验证任务</returns>
    [Fact]
    public async Task MovieAtEndUsesOnlyBoundedAuthorizedTail()
    {
        var video = await SampleAsync("testsrc2=size=80x40", "mp4", "-c:v", "mpeg4");
        var moov = video.AsSpan().IndexOf("moov"u8) - 4;
        Assert.True(moov > video.AsSpan().IndexOf("mdat"u8));
        const int pad = 130 * MediaEngine.Chunk;
        var length = pad + video.Length;
        var head = new byte[MediaEngine.Chunk];
        video.AsSpan(0, moov).CopyTo(head);
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(moov), pad);
        "free"u8.CopyTo(head.AsSpan(moov + 4));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            MediaEngine.FrameAsync(head, "video/mp4", 64, false, default));
        var fetched = new List<long>();
        var measured = new PixelCount();
        var cover = await MediaEngine.MovieCoverAsync(head, length, 64, (index, _) =>
        {
            fetched.Add(index);
            var offset = index * MediaEngine.Chunk;
            var result = new byte[Math.Min(MediaEngine.Chunk, length - offset)];
            if (offset == pad)
            {
                video.AsSpan(moov).CopyTo(result.AsSpan(moov));
            }
            return Task.FromResult(result);
        }, default, measured);
        Assert.Equal(3200, measured.Value);
        Assert.Equal(Enumerable.Range(123, 8).Select(i => (long)i), fetched);
        Assert.True((await MediaEngine.FrameAsync(cover, "image/jpeg", 64, true, default)).AsSpan().StartsWith("P6\n64 32\n255\n"u8));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => MediaEngine.MovieCoverAsync(head, length, 64,
            (_, _) => throw new UnauthorizedAccessException(), default));
        await Assert.ThrowsAsync<InvalidDataException>(() => MediaEngine.MovieCoverAsync(head, length, 64,
            (_, _) => Task.FromResult(Array.Empty<byte>()), default));
    }

    /// <summary>
    /// 常见图片从现有字节读取画幅, 不使用缩小后的缩略图或另行访问来源
    /// </summary>
    /// <param name="extension">生成样片的格式</param>
    /// <param name="type">已知媒体类型</param>
    /// <returns>图片头与实际解码检查</returns>
    [Theory]
    [InlineData("png", "image/png")]
    [InlineData("gif", "image/gif")]
    [InlineData("webp", "image/webp")]
    [InlineData("tiff", "image/tiff")]
    public async Task StillImageReportsOriginalPixelCount(string extension, string type)
    {
        var bytes = await SampleAsync("testsrc2=size=80x40", extension);
        var measured = new PixelCount();
        await MediaEngine.FrameAsync(bytes, type, 32, false, default, measure: measured);
        Assert.Equal(3200, measured.Value);
        var missing = new PixelCount();
        missing.Inspect(bytes.AsSpan(0, 6), type);
        Assert.Null(missing.Value);
        missing.Set(long.MaxValue, long.MaxValue);
        Assert.Null(missing.Value);
    }

    /// <summary>
    /// 将六个合成样本的索引移到像素之后, 验证顺序管道不能回读时仍得到与原图相同的缩略图和分类帧
    /// </summary>
    /// <returns>格式验证和有界回读测试</returns>
    [Fact]
    public async Task AvifWithTrailingMetadataUsesAnonymousSeekableInput()
    {
        var original = await SampleAsync("testsrc2=size=320x180", "avif", "-c:v", "libaom-av1", "-cpu-used", "8");
        var metadata = original.AsSpan().IndexOf("meta"u8) - 4;
        var data = original.AsSpan().IndexOf("mdat"u8) - 4;
        Assert.True(metadata > 0 && data > metadata);
        var encodedOffset = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(encodedOffset, data + 8);
        var offset = original.AsSpan().IndexOf(encodedOffset);
        Assert.InRange(offset, metadata, data - 4);
        BinaryPrimitives.WriteInt32BigEndian(encodedOffset, metadata + 8);
        for (var i = 1; i <= 6; i++)
        {
            var padding = new byte[65536 * i];
            BinaryPrimitives.WriteInt32BigEndian(padding, padding.Length);
            "free"u8.CopyTo(padding.AsSpan(4));
            byte[] tail = [.. original[..metadata], .. original[data..], .. padding,
                .. original[metadata..offset], .. encodedOffset, .. original[(offset + 4)..data]];
            var pixels = i % 2 == 0;
            var edge = 32 * i;
            var measure = new PixelCount();
            var expected = await MediaEngine.FrameAsync(original, "image/avif", edge, pixels, default, i == 6);
            Assert.Equal(expected, await MediaEngine.FrameAsync(tail, "image/avif", edge, pixels, default, i == 6, measure));
            Assert.Equal(320 * 180, measure.Value);
        }
        var invalid = await Assert.ThrowsAsync<InvalidDataException>(() =>
            MediaEngine.FrameAsync(original.AsMemory(0, metadata), "image/avif", 64, true, default));
        Assert.Equal("avif", invalid.Message);
    }
}
