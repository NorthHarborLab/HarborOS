using System.Buffers.Binary;

namespace MistyBerry.Board.Server;

/// <summary>
/// 表示通过魔数核验的图片二进制真实媒体类型与像素尺寸元数据
/// </summary>
/// <param name="MimeType">经魔数确认的标准 MIME 类型</param>
/// <param name="DefaultExtension">与真实格式匹配的安全默认扩展名</param>
/// <param name="Width">从文件头提取的像素宽度, 无法解析时为空</param>
/// <param name="Height">从文件头提取的像素高度, 无法解析时为空</param>
internal readonly record struct VerifiedImageMetadata(
    string MimeType,
    string DefaultExtension,
    int? Width,
    int? Height);

/// <summary>
/// 对任务上传的图片原始字节执行零信任魔数核验与头部像素宽高解析, 拦截伪装 SVG 或 HTML
/// </summary>
internal static class BoardImageInspector
{
    /// <summary>
    /// 单张任务图片允许的最大字节数上限 (8 MiB)
    /// </summary>
    public const int MaxImageBytes = 8 * 1024 * 1024;

    /// <summary>
    /// 单个任务允许附加的最大图片数量上限
    /// </summary>
    public const int MaxImagesPerTask = 12;

    /// <summary>
    /// 从请求流按硬上限读取原始图片字节, 超出 8 MiB 立即中止并抛出异常
    /// </summary>
    /// <param name="body">HTTP 请求体字节流</param>
    /// <param name="cancellationToken">请求取消令牌</param>
    /// <returns>完整图片原始字节数组</returns>
    public static async Task<byte[]> ReadBoundedBytesAsync(Stream body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        using var ms = new MemoryStream(capacity: 32768);
        var buffer = new byte[16384];
        var total = 0;
        while (true)
        {
            var read = await body.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
            if (total > MaxImageBytes)
            {
                throw new BoardApiException(
                    StatusCodes.Status413PayloadTooLarge,
                    "image_too_large",
                    "图片大小不能超过 8 MiB",
                    "Image payload must not exceed 8 MiB");
            }

            ms.Write(buffer, 0, read);
        }

        if (total == 0)
        {
            throw new BoardApiException(
                StatusCodes.Status400BadRequest,
                "invalid_image_format",
                "图片内容为空或格式不受支持, 仅允许 PNG, JPEG, GIF 或 WebP",
                "Empty or unsupported image payload; only PNG, JPEG, GIF, and WebP are allowed");
        }

        return ms.ToArray();
    }

    /// <summary>
    /// 核验原始图片字节的前导魔数并提取宽高, 拒绝 SVG, HTML, 空字节及未识别二进制
    /// </summary>
    /// <param name="bytes">待检查的原始图片字节视图</param>
    /// <returns>确认安全的媒体类型与尺寸信息</returns>
    public static VerifiedImageMetadata InspectAndVerify(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            throw InvalidFormat();
        }

        if (bytes.Length > MaxImageBytes)
        {
            throw new BoardApiException(
                StatusCodes.Status413PayloadTooLarge,
                "image_too_large",
                "图片大小不能超过 8 MiB",
                "Image payload must not exceed 8 MiB");
        }

        if (TryInspectPng(bytes, out var pngMeta))
        {
            return pngMeta;
        }

        if (TryInspectJpeg(bytes, out var jpegMeta))
        {
            return jpegMeta;
        }

        if (TryInspectGif(bytes, out var gifMeta))
        {
            return gifMeta;
        }

        if (TryInspectWebp(bytes, out var webpMeta))
        {
            return webpMeta;
        }

        throw InvalidFormat();
    }

    /// <summary>
    /// 构造统一的非法图片格式业务异常
    /// </summary>
    /// <returns>400 invalid_image_format 异常实例</returns>
    private static BoardApiException InvalidFormat() =>
        new(
            StatusCodes.Status400BadRequest,
            "invalid_image_format",
            "图片魔数校验未通过, 仅允许真实的 PNG, JPEG, GIF 或 WebP 二进制图片",
            "Image magic-byte verification failed; only genuine PNG, JPEG, GIF, or WebP images are permitted");

    /// <summary>
    /// 检查 PNG 8 字节签名与 IHDR 块并读取大端序宽高
    /// </summary>
    /// <param name="bytes">原始字节</param>
    /// <param name="metadata">解析成功时输出元数据</param>
    /// <returns>命中合法 PNG 时返回 true</returns>
    private static bool TryInspectPng(ReadOnlySpan<byte> bytes, out VerifiedImageMetadata metadata)
    {
        ReadOnlySpan<byte> signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (bytes.Length >= 24 &&
            bytes[..8].SequenceEqual(signature) &&
            bytes.Slice(12, 4).SequenceEqual("IHDR"u8))
        {
            var width = BinaryPrimitives.ReadInt32BigEndian(bytes.Slice(16, 4));
            var height = BinaryPrimitives.ReadInt32BigEndian(bytes.Slice(20, 4));
            if (width <= 0 || height <= 0)
            {
                metadata = default;
                return false;
            }

            metadata = new VerifiedImageMetadata("image/png", ".png", width, height);
            return true;
        }

        metadata = default;
        return false;
    }

    /// <summary>
    /// 检查 JPEG SOI 魔数 FF D8 FF 并扫描帧头 SOF 标记提取像素宽高
    /// </summary>
    /// <param name="bytes">原始字节</param>
    /// <param name="metadata">解析成功时输出元数据</param>
    /// <returns>命中合法 JPEG 时返回 true</returns>
    private static bool TryInspectJpeg(ReadOnlySpan<byte> bytes, out VerifiedImageMetadata metadata)
    {
        if (bytes.Length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8 || bytes[2] != 0xFF)
        {
            metadata = default;
            return false;
        }

        int? width = null;
        int? height = null;
        var offset = 2;
        while (offset + 4 <= bytes.Length)
        {
            if (bytes[offset] != 0xFF)
            {
                offset++;
                continue;
            }

            while (offset < bytes.Length && bytes[offset] == 0xFF)
            {
                offset++;
            }

            if (offset >= bytes.Length)
            {
                break;
            }

            var marker = bytes[offset++];
            if (marker is 0xD8 or 0xD9 or 0x01 || marker is >= 0xD0 and <= 0xD7)
            {
                continue;
            }

            if (offset + 2 > bytes.Length)
            {
                break;
            }

            var segmentLength = BinaryPrimitives.ReadUInt16BigEndian(bytes.Slice(offset, 2));
            if (segmentLength < 2 || offset + segmentLength > bytes.Length)
            {
                break;
            }

            var isSof = marker is >= 0xC0 and <= 0xCF && marker is not (0xC4 or 0xC8 or 0xCC);
            if (isSof && segmentLength >= 7)
            {
                var h = BinaryPrimitives.ReadUInt16BigEndian(bytes.Slice(offset + 3, 2));
                var w = BinaryPrimitives.ReadUInt16BigEndian(bytes.Slice(offset + 5, 2));
                if (w > 0 && h > 0)
                {
                    width = w;
                    height = h;
                }

                break;
            }

            offset += segmentLength;
        }

        metadata = new VerifiedImageMetadata("image/jpeg", ".jpg", width, height);
        return true;
    }

    /// <summary>
    /// 检查 GIF87a 或 GIF89a 签名并提取小端序逻辑画布宽高
    /// </summary>
    /// <param name="bytes">原始字节</param>
    /// <param name="metadata">解析成功时输出元数据</param>
    /// <returns>命中合法 GIF 时返回 true</returns>
    private static bool TryInspectGif(ReadOnlySpan<byte> bytes, out VerifiedImageMetadata metadata)
    {
        if (bytes.Length >= 10 &&
            (bytes[..6].SequenceEqual("GIF87a"u8) || bytes[..6].SequenceEqual("GIF89a"u8)))
        {
            var width = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(6, 2));
            var height = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(8, 2));
            if (width <= 0 || height <= 0)
            {
                metadata = default;
                return false;
            }

            metadata = new VerifiedImageMetadata("image/gif", ".gif", width, height);
            return true;
        }

        metadata = default;
        return false;
    }

    /// <summary>
    /// 检查 RIFF WEBP 容器签名并从 VP8, VP8L 或 VP8X 子块提取像素宽高
    /// </summary>
    /// <param name="bytes">原始字节</param>
    /// <param name="metadata">解析成功时输出元数据</param>
    /// <returns>命中合法 WebP 时返回 true</returns>
    private static bool TryInspectWebp(ReadOnlySpan<byte> bytes, out VerifiedImageMetadata metadata)
    {
        if (bytes.Length < 16 ||
            !bytes[..4].SequenceEqual("RIFF"u8) ||
            !bytes.Slice(8, 4).SequenceEqual("WEBP"u8))
        {
            metadata = default;
            return false;
        }

        int? width = null;
        int? height = null;
        var chunkFourCc = bytes.Slice(12, 4);
        if (chunkFourCc.SequenceEqual("VP8 "u8) && bytes.Length >= 30 &&
            bytes[23] == 0x9D && bytes[24] == 0x01 && bytes[25] == 0x2A)
        {
            var w = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(26, 2)) & 0x3FFF;
            var h = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(28, 2)) & 0x3FFF;
            if (w > 0 && h > 0)
            {
                width = w;
                height = h;
            }
        }
        else if (chunkFourCc.SequenceEqual("VP8L"u8) && bytes.Length >= 25 && bytes[20] == 0x2F)
        {
            var packed = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(21, 4));
            var w = (int)(packed & 0x3FFF) + 1;
            var h = (int)((packed >> 14) & 0x3FFF) + 1;
            if (w > 0 && h > 0)
            {
                width = w;
                height = h;
            }
        }
        else if (chunkFourCc.SequenceEqual("VP8X"u8) && bytes.Length >= 30)
        {
            var w = (bytes[24] | (bytes[25] << 8) | (bytes[26] << 16)) + 1;
            var h = (bytes[27] | (bytes[28] << 8) | (bytes[29] << 16)) + 1;
            if (w > 0 && h > 0)
            {
                width = w;
                height = h;
            }
        }

        metadata = new VerifiedImageMetadata("image/webp", ".webp", width, height);
        return true;
    }

    /// <summary>
    /// 清洗外部传入的图片原始文件名, 剥离路径分隔符与控制字符并保证非空安全后缀
    /// </summary>
    /// <param name="rawFileName">查询参数中的原始文件名</param>
    /// <param name="defaultExtension">验证通过的默认扩展名</param>
    /// <returns>清洗后的安全显示文件名</returns>
    public static string SanitizeFileName(string? rawFileName, string defaultExtension)
    {
        var candidate = Path.GetFileName((rawFileName ?? string.Empty).Trim());
        var cleaned = new string(candidate.Where(static c => !char.IsControl(c) && c is not ('/' or '\\' or '\0')).ToArray()).Trim();
        if (string.IsNullOrWhiteSpace(cleaned) || cleaned is "." or "..")
        {
            return "attachment" + defaultExtension;
        }

        if (cleaned.Length > 140)
        {
            cleaned = cleaned[..140];
        }

        return Path.HasExtension(cleaned) ? cleaned : cleaned + defaultExtension;
    }
}
