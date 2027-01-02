using System.Buffers.Text;

namespace MistyBerry.Crypto;

/// <summary>
/// 处理无填充的规范 Base64Url 文本
/// </summary>
public static class Base64UrlCodec
{
    /// <summary>
    /// 将二进制数据编码为可用于网址的文本
    /// </summary>
    /// <param name="bytes">待编码的字节</param>
    /// <returns>无填充的编码文本</returns>
    public static string Encode(ReadOnlySpan<byte> bytes) => Base64Url.EncodeToString(bytes);

    /// <summary>
    /// 解码并拒绝填充符, 空白和非零尾部补位
    /// </summary>
    /// <param name="text">待解码的文本</param>
    /// <returns>原始二进制数据</returns>
    public static byte[] Decode(string text)
    {
        if (text is null)
        {
            throw new FormatException("Missing Base64Url text.");
        }

        byte[] bytes = Base64Url.DecodeFromChars(text);
        if (Encode(bytes) != text)
        {
            throw new FormatException("Non-canonical Base64Url text.");
        }

        return bytes;
    }
}
