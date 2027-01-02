using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 只允许在完整的单张 JPEG 中插入或合并一个标准 XMP 段
/// </summary>
internal static class JpegWriteback
{
    /// <summary>
    /// 标准 XMP 数据包的 APP1 标识
    /// </summary>
    private static ReadOnlySpan<byte> Signature => "http://ns.adobe.com/xap/1.0/\0"u8;

    /// <summary>
    /// 描述属性和集合的资源描述框架命名空间
    /// </summary>
    private static readonly XNamespace Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";

    /// <summary>
    /// 说明和关键词的标准命名空间
    /// </summary>
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";

    /// <summary>
    /// 评分和拍摄时间的标准命名空间
    /// </summary>
    private static readonly XNamespace Xmp = "http://ns.adobe.com/xap/1.0/";

    /// <summary>
    /// 按段长和扫描转义定位元数据, 拒绝多图偏移表, 签名容器和破损的扫描
    /// </summary>
    /// <param name="image">已核验范围的完整 JPEG 原件</param>
    /// <returns>待替换段的偏移和长度, 无已有段时长度为零</returns>
    private static (int Offset, int Remove) Locate(ReadOnlySpan<byte> image)
    {
        if (image is not [255, 216, 255, .., 255, 217])
        {
            throw new InvalidDataException();
        }
        var offset = 2;
        var remove = 0;
        var frame = false;
        var scan = false;
        var entropy = false;
        for (var i = 2; i < image.Length;)
        {
            if (image[i++] != 255)
            {
                if (!entropy)
                {
                    throw new InvalidDataException();
                }
                continue;
            }
            while (i < image.Length && image[i] == 255)
            {
                i++;
            }
            if (i >= image.Length)
            {
                throw new InvalidDataException();
            }
            var start = i - 1;
            var marker = image[i++];
            if (entropy && marker is 0 or >= 0xd0 and <= 0xd7)
            {
                continue;
            }
            entropy = false;
            if (marker == 0xd9 && i == image.Length && scan)
            {
                return (offset, remove);
            }
            if (marker is < 0xc0 or >= 0xd0 and <= 0xd9 or 0xeb || i + 2 > image.Length)
            {
                throw new InvalidDataException();
            }
            var length = BinaryPrimitives.ReadUInt16BigEndian(image[i..]);
            if (length < 2 || length > image.Length - i)
            {
                throw new InvalidDataException();
            }
            var data = image.Slice(i + 2, length - 2);
            i += length;
            if (marker is 0xc0 or 0xc1 or 0xc2)
            {
                if (frame || data.Length < 9 || data.Length != 6 + data[5] * 3 ||
                    BinaryPrimitives.ReadUInt16BigEndian(data[1..]) == 0 || BinaryPrimitives.ReadUInt16BigEndian(data[3..]) == 0)
                {
                    throw new InvalidDataException();
                }
                frame = true;
            }
            if (marker == 0xda)
            {
                if (!frame || data.Length < 6 || data.Length != 4 + data[0] * 2)
                {
                    throw new InvalidDataException();
                }
                scan = entropy = true;
            }
            if (marker == 0xe2 && data.StartsWith("MPF\0"u8) ||
                marker == 0xe1 && (scan || data.StartsWith("http://ns.adobe.com/xmp/extension/"u8)))
            {
                throw new InvalidDataException();
            }
            if (marker == 0xe1 && data.StartsWith(Signature))
            {
                if (remove != 0 || data.Length == Signature.Length)
                {
                    throw new InvalidDataException();
                }
                offset = start;
                remove = i - start;
            }
            else if (remove == 0 && marker is 0xe0 or 0xe1 && !scan)
            {
                offset = i;
            }
        }
        throw new InvalidDataException();
    }

    /// <summary>
    /// 禁用外部实体并检查元数据嵌套深度, 保留未知字段和语言版本
    /// </summary>
    /// <param name="packet">已有的标准数据包, 新建时为空</param>
    /// <returns>可编辑的受限元数据文档</returns>
    private static XDocument Parse(ReadOnlySpan<byte> packet)
    {
        if (packet.IsEmpty)
        {
            return XDocument.Parse("""
                <x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
                <rdf:Description rdf:about="" xmlns:xmp="http://ns.adobe.com/xap/1.0/" xmlns:dc="http://purl.org/dc/elements/1.1/"/>
                </rdf:RDF></x:xmpmeta>
                """);
        }
        try
        {
            var xml = new UTF8Encoding(false, true).GetString(packet).TrimStart('\ufeff');
            using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 65535
            });
            var doc = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
            if (doc.Descendants().Any(e => e.Ancestors().Take(49).Count() > 48 ||
                e.Name.LocalName == "HasExtendedXMP" || e.Attributes().Any(a => a.Name.LocalName == "HasExtendedXMP")) ||
                doc.Nodes().OfType<XProcessingInstruction>().Any(p => p.Target == "xpacket" &&
                    (p.Data.Contains("end=\"r\"", StringComparison.Ordinal) || p.Data.Contains("end='r'", StringComparison.Ordinal))))
            {
                throw new InvalidDataException();
            }
            return doc;
        }
        catch (Exception ex) when (ex is XmlException or DecoderFallbackException)
        {
            throw new InvalidDataException("不支持此元数据包", ex);
        }
    }

    /// <summary>
    /// 写入唯一的标量或集合, 已有说明只更新默认语言, 标签按原顺序追加去重
    /// </summary>
    /// <param name="descriptions">主资源的全部描述</param>
    /// <param name="name">待写入属性的完整名称</param>
    /// <param name="values">非空的已保存值</param>
    private static void Merge(XElement[] descriptions, XName name, string[] values)
    {
        if (values.Length == 0)
        {
            return;
        }
        var attributes = descriptions.Attributes(name).ToArray();
        var fields = descriptions.Elements(name).ToArray();
        if (attributes.Length + fields.Length > 1)
        {
            throw new InvalidDataException();
        }
        if (attributes.Length == 1)
        {
            if (name == Dc + "subject")
            {
                throw new InvalidDataException();
            }
            attributes[0].Value = values[0];
            return;
        }
        var field = fields.FirstOrDefault() ?? new XElement(name);
        if (field.Parent is null)
        {
            descriptions[0].Add(field);
        }
        if (name.Namespace == Xmp || name == Dc + "description" && fields.Length == 1 && !field.HasElements)
        {
            if (field.HasElements || field.HasAttributes)
            {
                throw new InvalidDataException();
            }
            field.Value = values[0];
            return;
        }
        var keywords = name == Dc + "subject";
        var collection = Rdf + (keywords ? "Bag" : "Alt");
        if (fields.Length == 0)
        {
            field.Add(new XElement(collection));
        }
        if (field.Elements().Count() != 1 || field.Element(collection) is not { } list ||
            list.Elements().Any(e => e.Name != Rdf + "li" || e.HasElements))
        {
            throw new InvalidDataException();
        }
        if (keywords)
        {
            foreach (var value in values.Except(list.Elements().Select(e => e.Value), StringComparer.Ordinal))
            {
                list.Add(new XElement(Rdf + "li", value));
            }
            return;
        }
        var lang = XNamespace.Xml + "lang";
        var defaults = list.Elements().Where(e => (string?)e.Attribute(lang) == "x-default").ToArray();
        if (defaults.Length > 1)
        {
            throw new InvalidDataException();
        }
        if (defaults.Length == 0)
        {
            list.AddFirst(new XElement(Rdf + "li", new XAttribute(lang, "x-default"), values[0]));
        }
        else
        {
            defaults[0].Value = values[0];
        }
    }

    /// <summary>
    /// 生成单段变更和原件前后全文摘要, 不重编码像素或改写其他段
    /// </summary>
    /// <param name="image">已核验版本的原始字节</param>
    /// <param name="rating">已保存的星级, 未评分时保留旧值</param>
    /// <param name="caption">用户填写的说明</param>
    /// <param name="tags">用户设置的标签</param>
    /// <param name="corrected">用户明确更正后的拍摄时刻</param>
    /// <returns>受限区间和摘要, 没有实际变更时返回空</returns>
    internal static JsonObject? Patch(ReadOnlySpan<byte> image, int rating, string caption, string[] tags, DateTimeOffset? corrected)
    {
        var (offset, remove) = Locate(image);
        var doc = Parse(remove == 0 ? [] : image.Slice(offset, remove)[(4 + Signature.Length)..]);
        var roots = doc.Descendants(Rdf + "RDF").ToArray();
        if (roots.Length != 1 || roots[0].Parent is { } parent && parent.Name != XName.Get("xmpmeta", "adobe:ns:meta/"))
        {
            throw new InvalidDataException();
        }
        var descriptions = roots[0].Elements(Rdf + "Description").Where(e => string.IsNullOrEmpty((string?)e.Attribute(Rdf + "about"))).ToArray();
        if (descriptions.Length == 0)
        {
            throw new InvalidDataException();
        }
        var original = doc.ToString(SaveOptions.DisableFormatting);
        Merge(descriptions, Xmp + "Rating", rating > 0 ? [rating.ToString(System.Globalization.CultureInfo.InvariantCulture)] : []);
        Merge(descriptions, Xmp + "CreateDate", corrected.HasValue ? [corrected.Value.ToString("O")] : []);
        Merge(descriptions, Dc + "description", string.IsNullOrWhiteSpace(caption) ? [] : [caption]);
        Merge(descriptions, Dc + "subject", tags);
        var updated = doc.ToString(SaveOptions.DisableFormatting);
        if (updated == original)
        {
            return null;
        }
        var packet = Encoding.UTF8.GetBytes(updated);
        var length = 2 + Signature.Length + packet.Length;
        if (length > ushort.MaxValue || image.Length - remove + length + 2 > 128 * MediaEngine.Chunk)
        {
            throw new InvalidDataException();
        }
        var segment = new byte[length + 2];
        segment[0] = 255;
        segment[1] = 225;
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(2), (ushort)length);
        Signature.CopyTo(segment.AsSpan(4));
        packet.CopyTo(segment.AsSpan(4 + Signature.Length));
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(image[..offset]);
        hash.AppendData(segment);
        hash.AppendData(image[(offset + remove)..]);
        return new JsonObject
        {
            ["offset"] = offset, ["remove"] = remove, ["insert"] = Convert.ToBase64String(segment),
            ["before"] = Convert.ToHexStringLower(SHA256.HashData(image)), ["after"] = Convert.ToHexStringLower(hash.GetHashAndReset())
        };
    }
}
