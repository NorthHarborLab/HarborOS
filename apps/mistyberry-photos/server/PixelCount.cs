using System.Buffers.Binary;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 只复用本次正常解码已经读取的头信息, 不将缩略图或相机内嵌预览的面积当作原图面积
/// </summary>
internal sealed class PixelCount
{
    /// <summary>
    /// 解码前原图或影片单帧的像素总量, 不随旋转发生变化
    /// </summary>
    internal long? Value { get; private set; }

    /// <summary>
    /// 超出解码上限或尺寸缺失时保留未知状态
    /// </summary>
    /// <param name="width">图像宽度</param>
    /// <param name="height">图像高度</param>
    internal void Set(long width, long height)
    {
        Value = width is > 0 and <= 120000000 && height is > 0 and <= 120000000 && width * height <= 120000000
            ? width * height : null;
    }

    /// <summary>
    /// 从已经解码的静态图像头取尺寸, 不解析压缩数据或 EXIF 中的缩略图
    /// </summary>
    /// <param name="data">本次解码已在内存中的原件</param>
    /// <param name="type">文件服务核验的媒体类型</param>
    internal void Inspect(ReadOnlySpan<byte> data, string type)
    {
        if (type == "image/png" && data.Length >= 24 && data.Slice(12, 4).SequenceEqual("IHDR"u8))
        {
            Set(BinaryPrimitives.ReadUInt32BigEndian(data[16..]), BinaryPrimitives.ReadUInt32BigEndian(data[20..]));
        }
        else if (type == "image/gif" && data.Length >= 10)
        {
            Set(BinaryPrimitives.ReadUInt16LittleEndian(data[6..]), BinaryPrimitives.ReadUInt16LittleEndian(data[8..]));
        }
        else if (type == "image/webp" && data.Length >= 30)
        {
            var kind = data.Slice(12, 4);
            if (kind.SequenceEqual("VP8X"u8))
            {
                Set(1 + (BinaryPrimitives.ReadUInt32LittleEndian(data[23..]) >> 8),
                    1 + (BinaryPrimitives.ReadUInt32LittleEndian(data[26..]) >> 8));
            }
            else if (kind.SequenceEqual("VP8L"u8) && data[20] == 47)
            {
                var dimensions = BinaryPrimitives.ReadUInt32LittleEndian(data[21..]);
                Set((dimensions & 16383) + 1, ((dimensions >> 14) & 16383) + 1);
            }
            else if (kind.SequenceEqual("VP8 "u8))
            {
                Set(BinaryPrimitives.ReadUInt16LittleEndian(data[26..]) & 16383,
                    BinaryPrimitives.ReadUInt16LittleEndian(data[28..]) & 16383);
            }
        }
        else if (type == "image/jpeg" && data is [255, 216, ..])
        {
            for (var i = 2; i <= data.Length - 4 && data[i] == 255;)
            {
                var length = BinaryPrimitives.ReadUInt16BigEndian(data[(i + 2)..]);
                var marker = data[i + 1];
                if (length < 2 || length > data.Length - i - 2 || marker is 0xda or 0xd9)
                {
                    break;
                }
                if (marker is 0xc0 or 0xc1 or 0xc2 && length >= 8)
                {
                    Set(BinaryPrimitives.ReadUInt16BigEndian(data[(i + 7)..]), BinaryPrimitives.ReadUInt16BigEndian(data[(i + 5)..]));
                    break;
                }
                i += length + 2;
            }
        }
        else if (type == "image/tiff" && data.Length >= 10)
        {
            var little = data.StartsWith("II*\0"u8);
            if (!little && !data.StartsWith("MM\0*"u8))
            {
                return;
            }
            var start = UInt(data[4..], little);
            if (start < 8 || start > data.Length - 2)
            {
                return;
            }
            var entries = data[(int)start..];
            var count = Math.Min((int)Short(entries, little), (entries.Length - 2) / 12);
            long width = 0;
            long height = 0;
            for (var i = 0; i < count; i++)
            {
                var field = entries[(2 + i * 12)..];
                var tag = Short(field, little);
                if (tag is not (256 or 257) || UInt(field[4..], little) != 1)
                {
                    continue;
                }
                var value = Short(field[2..], little) switch
                {
                    3 => Short(field[8..], little), 4 => UInt(field[8..], little), _ => 0u
                };
                if (tag == 256)
                {
                    width = value;
                }
                else
                {
                    height = value;
                }
            }
            Set(width, height);
        }
    }

    /// <summary>
    /// 按 TIFF 头声明的字节序读取短字段
    /// </summary>
    /// <param name="data">至少两个字节的字段</param>
    /// <param name="little">是否为小端字节序</param>
    /// <returns>无符号短整数</returns>
    private static ushort Short(ReadOnlySpan<byte> data, bool little) =>
        little ? BinaryPrimitives.ReadUInt16LittleEndian(data) : BinaryPrimitives.ReadUInt16BigEndian(data);

    /// <summary>
    /// 按 TIFF 头声明的字节序读取偏移量或长字段
    /// </summary>
    /// <param name="data">至少四个字节的字段</param>
    /// <param name="little">是否为小端字节序</param>
    /// <returns>无符号整数</returns>
    private static uint UInt(ReadOnlySpan<byte> data, bool little) =>
        little ? BinaryPrimitives.ReadUInt32LittleEndian(data) : BinaryPrimitives.ReadUInt32BigEndian(data);
}
