namespace MistyBerry.AppSdk;

/// <summary>
/// 仅允许用户提交有界的内联图片, 不允许服务端按地址下载
/// </summary>
/// <param name="MimeType">明确声明的图片格式</param>
/// <param name="Data">无前缀的标准 Base64 正文</param>
public sealed record MistyBerrySdkAiImage(string MimeType, string Data)
{
    /// <summary>
    /// 复核数量, 总长度和媒体签名, 禁止将外部链接作为图片传递
    /// </summary>
    /// <param name="images">单轮全部图片</param>
    /// <returns>是否满足图片输入契约</returns>
    public static bool Valid(IReadOnlyList<MistyBerrySdkAiImage> images)
    {
        if (images.Count > 4)
        {
            return false;
        }
        var remaining = 4 * 1024 * 1024;
        foreach (var image in images)
        {
            if (image?.Data is not { Length: > 0 } data || data.Length > remaining ||
                data.Any(char.IsWhiteSpace) || !System.Buffers.Text.Base64.IsValid(data))
            {
                return false;
            }
            remaining -= data.Length;
            var header = Convert.FromBase64String(data[..Math.Min(24, data.Length)]);
            var valid = image.MimeType switch
            {
                "image/png" => header is [137, 80, 78, 71, 13, 10, 26, 10, ..],
                "image/jpeg" => header is [255, 216, 255, ..],
                "image/webp" => header.Length >= 12 && header.AsSpan(0, 4).SequenceEqual("RIFF"u8) &&
                    header.AsSpan(8, 4).SequenceEqual("WEBP"u8),
                _ => false
            };
            if (!valid)
            {
                return false;
            }
        }
        return true;
    }
}
