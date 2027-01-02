using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using UglyToad.PdfPig;

namespace MistyBerry.Agent.Server;

/// <summary>
/// 限量读取用户选择的文档片段, 不解包到磁盘, 不执行公式和外部引用
/// </summary>
internal sealed partial class Agent
{
    /// <summary>
    /// 提供工作区原件的分片摘要, 下载时重新校验所选分片
    /// </summary>
    /// <param name="workspace">已核对的工作区</param>
    /// <param name="operation">检查或读取分片</param>
    /// <param name="args">相对路径和预期版本</param>
    /// <returns>文件信息或经过核对的分片</returns>
    private async Task<JsonObject> WorkspaceTransfer(MistyBerrySdkSharedWorkspace workspace, string operation, JsonArray args)
    {
        var path = Relative(args[1]!.GetValue<string>());
        var file = await sdk.ReadSharedWorkspaceFileAsync(workspace.Id, path, ct);
        var bytes = file.IsBinary ? Convert.FromBase64String(file.Content) : Encoding.UTF8.GetBytes(file.Content);
        var digest = Digest(bytes);
        Check(file.SizeBytes == bytes.Length && string.Equals(digest, file.Etag, StringComparison.OrdinalIgnoreCase));
        if (operation == "downloadWorkspacePart")
        {
            var index = args[2]!.GetValue<int>();
            Check(index >= 0 && bytes.Length > 0 && index <= (bytes.Length - 1) / PartSize);
            var part = bytes.AsSpan(index * PartSize, Math.Min(PartSize, bytes.Length - index * PartSize));
            var hash = Digest(part);
            Check(hash == args[3]!.ToString());
            return new JsonObject { ["index"] = index, ["content"] = Convert.ToBase64String(part), ["sha256"] = hash };
        }
        Check(args.Count < 3 || args[2] is null || args[2]!.ToString() == file.Etag);
        var hashes = new JsonArray();
        for (var start = 0; start < bytes.Length; start += PartSize)
        {
            hashes.Add((JsonNode)Digest(bytes.AsSpan(start, Math.Min(PartSize, bytes.Length - start))));
        }
        return new JsonObject
        {
            ["relativePath"] = path, ["size"] = bytes.Length, ["sha256"] = digest, ["partSize"] = PartSize, ["hashes"] = hashes
        };
    }

    /// <summary>
    /// 在内存中检查压缩目录的路径, 重复项和解压预算
    /// </summary>
    /// <param name="zip">只读压缩包</param>
    /// <returns>可读取的文件名</returns>
    private static string[] Entries(ZipArchive zip)
    {
        var entries = new HashSet<string>(StringComparer.Ordinal);
        long total = 0;
        if (zip.Entries.Count > 1024)
        {
            throw new ArgumentException();
        }
        foreach (var entry in zip.Entries.Where(item => item.Name.Length > 0))
        {
            var path = Relative(entry.FullName);
            if (path.Length > 512 || path.Contains('\\') || path.Any(char.IsControl) || !entries.Add(path) ||
                entry.Length > 4194304 || (total += entry.Length) > 16777216)
            {
                throw new ArgumentException();
            }
        }
        return entries.ToArray();
    }

    /// <summary>
    /// 按中央目录限制流长度并拒绝声明不符的文件
    /// </summary>
    /// <param name="zip">已检查的压缩包</param>
    /// <param name="path">精确文件名</param>
    /// <returns>单个文件的原始字节</returns>
    private static byte[] EntryBytes(ZipArchive zip, string path)
    {
        var entry = zip.GetEntry(Relative(path)) ?? throw new ArgumentException();
        if (entry.Length > 4194304)
        {
            throw new ArgumentException();
        }
        using var stream = entry.Open();
        var bytes = new byte[entry.Length];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() >= 0)
        {
            throw new ArgumentException();
        }
        return bytes;
    }

    /// <summary>
    /// 禁止 DTD 和外部资源解析, 仅读取指定的 OpenXML 部件
    /// </summary>
    /// <param name="zip">已检查的文档</param>
    /// <param name="path">部件名称</param>
    /// <returns>部件内容</returns>
    private static XDocument PartXml(ZipArchive zip, string path)
    {
        using var stream = new MemoryStream(EntryBytes(zip, path));
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 4194304
        });
        return XDocument.Load(reader);
    }

    /// <summary>
    /// 提取正文中的段落和表格文本, 排除批注, 属性和外部关系
    /// </summary>
    /// <param name="zip">已检查的文字文档</param>
    /// <returns>按正文顺序排列的段落</returns>
    private static string[] Paragraphs(ZipArchive zip) =>
        PartXml(zip, "word/document.xml").Descendants().Where(node => node.Name.LocalName == "p")
            .Select(p => string.Concat(p.Descendants().Where(n => n.Name.LocalName == "t").Select(n => n.Value)).ReplaceLineEndings(" ")).ToArray();

    /// <summary>
    /// 只列出内部且可见的工作表
    /// </summary>
    /// <param name="zip">工作簿</param>
    /// <returns>工作表名到内部部件的映射</returns>
    private static Dictionary<string, string> Sheets(ZipArchive zip)
    {
        var links = PartXml(zip, "xl/_rels/workbook.xml.rels").Descendants().Where(n => n.Name.LocalName == "Relationship" &&
            n.Attribute("TargetMode")?.Value != "External").ToDictionary(n => n.Attribute("Id")!.Value, n => n.Attribute("Target")!.Value);
        var result = new Dictionary<string, string>();
        foreach (var sheet in PartXml(zip, "xl/workbook.xml").Descendants().Where(n => n.Name.LocalName == "sheet" &&
            n.Attribute("state")?.Value is null or "visible"))
        {
            var id = sheet.Attributes().First(a => a.Name.LocalName == "id").Value;
            if (links.TryGetValue(id, out var link))
            {
                var path = link.StartsWith('/') ? link[1..] : "xl/" + link;
                if (path.StartsWith("xl/worksheets/", StringComparison.Ordinal))
                {
                    result.Add(sheet.Attribute("name")!.Value, Relative(path));
                }
            }
        }
        return result;
    }

    /// <summary>
    /// 返回适用于选区界面的页数, 段落数或可见部件清单
    /// </summary>
    /// <param name="bytes">原件内容</param>
    /// <param name="path">原始文件名</param>
    /// <returns>不包含文档正文的索引</returns>
    private static JsonObject DocumentIndex(byte[] bytes, string path)
    {
        var type = Path.GetExtension(path).ToLowerInvariant();
        if (type == ".pdf")
        {
            using var pdf = PdfDocument.Open(bytes);
            return new JsonObject { ["kind"] = "pdf", ["sections"] = new JsonArray(), ["count"] = pdf.NumberOfPages };
        }
        using var source = new MemoryStream(bytes);
        using var zip = new ZipArchive(source, ZipArchiveMode.Read);
        var names = Entries(zip);
        var kind = type switch { ".xlsx" => "sheet", ".docx" => "word", ".zip" => "archive", _ => throw new ArgumentException() };
        var sections = kind switch { "sheet" => Sheets(zip).Keys.ToArray(), "word" => [], _ => names };
        var count = kind == "word" ? Paragraphs(zip).Length : sections.Length;
        return new JsonObject { ["kind"] = kind, ["sections"] = Strings(sections), ["count"] = count };
    }

    /// <summary>
    /// 解析工作表单元格坐标并限制到规范范围
    /// </summary>
    /// <param name="value">单元格坐标</param>
    /// <returns>行和列的一基编号</returns>
    private static (int Row, int Column) Cell(string value)
    {
        var col = 0;
        var i = 0;
        while (i < value.Length && i < 3 && value[i] is >= 'A' and <= 'Z')
        {
            col = col * 26 + value[i++] - 'A' + 1;
        }
        if (col is 0 or > 16384 || !int.TryParse(value.AsSpan(i), out var row) || row is <= 0 or > 1048576)
        {
            throw new ArgumentException();
        }
        return (row, col);
    }

    /// <summary>
    /// 读取可见范围内的已有值, 跳过隐藏的行列及公式本身
    /// </summary>
    /// <param name="zip">已核对的工作簿</param>
    /// <param name="name">可见工作表名</param>
    /// <param name="range">选定的矩形或单元格</param>
    /// <returns>单元格地址和值</returns>
    private static string SheetRange(ZipArchive zip, string name, string range)
    {
        var bounds = range.Split(':');
        var (top, left) = Cell(bounds[0]);
        var (bottom, right) = Cell(bounds[^1]);
        if (bounds.Length > 2 || bottom - top is < 0 or >= 200 || right - left is < 0 or >= 50 ||
            (bottom - top + 1) * (right - left + 1) > 1000)
        {
            throw new ArgumentException();
        }
        var sheet = PartXml(zip, Sheets(zip)[name]);
        var hidden = new HashSet<int>();
        foreach (var column in sheet.Descendants().Where(e => e.Name.LocalName == "col" && e.Attribute("hidden")?.Value is "1" or "true"))
        {
            var min = Math.Max(left, (int?)column.Attribute("min") ?? left);
            var max = Math.Min(right, (int?)column.Attribute("max") ?? right);
            for (var c = min; c <= max; c++)
            {
                hidden.Add(c);
            }
        }
        var strings = zip.GetEntry("xl/sharedStrings.xml") is null ? [] :
            PartXml(zip, "xl/sharedStrings.xml").Descendants().Where(n => n.Name.LocalName == "si").Select(n => n.Value).ToArray();
        var result = new StringBuilder();
        foreach (var cell in sheet.Descendants().Where(e => e.Name.LocalName == "c" && e.Parent?.Attribute("hidden")?.Value is not ("1" or "true")))
        {
            var address = cell.Attribute("r")?.Value ?? throw new ArgumentException();
            var (row, col) = Cell(address);
            if (row < top || row > bottom || col < left || col > right || hidden.Contains(col))
            {
                continue;
            }
            var value = cell.Elements().FirstOrDefault(e => e.Name.LocalName is "v" or "is")?.Value ?? "";
            if (cell.Attribute("t")?.Value == "s")
            {
                value = int.TryParse(value, out var index) && (uint)index < strings.Length ? strings[index] : throw new ArgumentException();
            }
            result.Append(address).Append('\t').AppendLine(value);
            if (result.Length > 16000)
            {
                throw new ArgumentException();
            }
        }
        return result.ToString().TrimEnd();
    }

    /// <summary>
    /// 根据索引复核选择范围并提取有界的文档文本
    /// </summary>
    /// <param name="bytes">完整附件</param>
    /// <param name="path">原始文件名</param>
    /// <param name="target">用户确认的范围</param>
    /// <param name="reference">生成的规范化引用</param>
    /// <param name="count">来源总行数或页数</param>
    /// <returns>可发送的原始文本片段</returns>
    private static string DocumentExcerpt(byte[] bytes, string path, JsonNode target, JsonObject reference, out int count)
    {
        var index = DocumentIndex(bytes, path);
        var kind = target.Need("kind");
        Check(index.Need("kind") == kind);
        count = index.Num("count");
        if (kind == "pdf")
        {
            var first = target.Num("startLine");
            var last = target.Num("endLine");
            if (first < 1 || last > count || last < first || last - first >= 10)
            {
                throw new ArgumentException();
            }
            reference["startLine"] = first;
            reference["endLine"] = last;
            using var pdf = PdfDocument.Open(bytes);
            var text = string.Join('\n', Enumerable.Range(first, last - first + 1).Select(i => pdf.GetPage(i).Text));
            return text.Length is > 0 and <= 16000 ? text : throw new ArgumentException();
        }
        using var source = new MemoryStream(bytes);
        using var zip = new ZipArchive(source, ZipArchiveMode.Read);
        if (kind == "word")
        {
            return SelectLines(string.Join('\n', Paragraphs(zip)), target, reference, out count);
        }
        var section = target.Need("section");
        Check(index["sections"]!.AsArray().Any(entry => entry!.ToString() == section));
        reference["section"] = section;
        if (kind == "sheet")
        {
            var cells = target.Need("cells");
            reference["cells"] = cells;
            var data = SheetRange(zip, section, cells);
            return data.Length > 0 ? data : throw new ArgumentException();
        }
        var entry = EntryBytes(zip, section);
        return SelectLines(new UTF8Encoding(false, true).GetString(entry), target, reference, out count);
    }
}
