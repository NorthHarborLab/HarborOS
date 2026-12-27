namespace Harbor.Files.Server;

/// <summary>
/// 按一次性目录委托列出可索引的相对路径和版本
/// </summary>
internal sealed partial class HostLocalFileExecutor
{
    /// <summary>
    /// 仅返回当前可见且指纹未变的小型图片, 不接受请求方提供的文件路径
    /// </summary>
    /// <param name="root">内核核准的目录</param>
    /// <param name="key">文件版本指纹</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>最多四兆字节的图片正文</returns>
    internal byte[] Preview(string root, string key, CancellationToken ct)
    {
        var file = SourceSnapshot(root, ct)["files"]!.AsArray().SingleOrDefault(row => FileIndex.Fingerprint(row!) == key)
            ?? throw Denied();
        var path = Path.Combine(root, file["path"]!.GetValue<string>());
        using var stream = OpenRead(path);
        var size = stream.Length;
        if (size is < 8 or > 4194304 || size != file["size"]!.GetValue<long>() ||
            File.GetLastWriteTimeUtc(stream.SafeFileHandle).Ticks != file["modified"]!.GetValue<long>())
        {
            throw Denied();
        }
        var buffer = new byte[size];
        stream.ReadExactly(buffer);
        var image = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" => buffer.AsSpan().StartsWith((ReadOnlySpan<byte>)[137, 80, 78, 71, 13, 10, 26, 10]),
            ".jpg" or ".jpeg" => buffer.AsSpan().StartsWith((ReadOnlySpan<byte>)[255, 216, 255]),
            ".webp" => buffer.AsSpan().StartsWith("RIFF"u8) && buffer.AsSpan(8).StartsWith("WEBP"u8),
            _ => false
        };
        if (!image || !SourceSnapshot(root, ct)["files"]!.AsArray().Any(row => FileIndex.Fingerprint(row!) == key))
        {
            throw Denied();
        }
        return buffer;
    }

    /// <summary>
    /// 复核媒体可见性与版本, 仅交付可识别的类型和文件名或一兆字节以内的单个分片
    /// </summary>
    /// <param name="root">用户授权的来源</param>
    /// <param name="key">内核核准的文件版本指纹</param>
    /// <param name="part">分片编号或媒体信息请求</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>有限的媒体信息或二进制分片</returns>
    internal IResult MediaPart(string root, string key, string part, CancellationToken ct)
    {
        var file = SourceSnapshot(root, ct)["files"]!.AsArray().SingleOrDefault(row => FileIndex.Fingerprint(row!) == key)
            ?? throw Denied();
        var path = Path.Combine(root, file["path"]!.GetValue<string>());
        using var stream = OpenRead(path);
        var size = stream.Length;
        if (size is < 12 or > 134217728 || size != file["size"]!.GetValue<long>() ||
            File.GetLastWriteTimeUtc(stream.SafeFileHandle).Ticks != file["modified"]!.GetValue<long>())
        {
            throw Denied();
        }
        Span<byte> header = stackalloc byte[12];
        stream.ReadExactly(header);
        var mime = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" when header.StartsWith((ReadOnlySpan<byte>)[137, 80, 78, 71, 13, 10, 26, 10]) => "image/png",
            ".jpg" or ".jpeg" when header.StartsWith((ReadOnlySpan<byte>)[255, 216, 255]) => "image/jpeg",
            ".webp" when header.StartsWith("RIFF"u8) && header[8..].StartsWith("WEBP"u8) => "image/webp",
            ".gif" when header.StartsWith("GIF8"u8) => "image/gif",
            ".webm" when header.StartsWith((ReadOnlySpan<byte>)[26, 69, 223, 163]) => "video/webm",
            ".mp4" or ".m4v" or ".mov" when header[4..].StartsWith("ftyp"u8) => "video/mp4",
            ".avif" when header[4..].StartsWith("ftypavif"u8) => "image/avif",
            _ => throw Denied()
        };
        if (part == "info")
        {
            return FileApi.Json(new JsonObject { ["name"] = Path.GetFileName(path), ["size"] = size, ["type"] = mime });
        }
        const int limit = 1048576;
        if (!uint.TryParse(part, out var index) || index * (long)limit >= size)
        {
            throw Denied();
        }
        stream.Position = index * (long)limit;
        var bytes = new byte[Math.Min(limit, size - stream.Position)];
        stream.ReadExactly(bytes);
        ct.ThrowIfCancellationRequested();
        if (File.GetLastWriteTimeUtc(stream.SafeFileHandle).Ticks != file["modified"]!.GetValue<long>() ||
            !SourceSnapshot(root, ct)["files"]!.AsArray().Any(row => FileIndex.Fingerprint(row!) == key))
        {
            throw Denied();
        }
        return Results.Bytes(bytes, mime);
    }

    /// <summary>
    /// 生成大小受限的完整目录快照, 超限时不交付部分结果
    /// </summary>
    /// <param name="root">用户在桌面授权的根目录</param>
    /// <param name="ct">取消信号</param>
    /// <returns>可见文件列表</returns>
    internal JsonObject SourceSnapshot(string root, CancellationToken ct)
    {
        var files = new JsonArray();
        var result = new JsonObject { ["files"] = files };
        if (IsPrivacyExcluded(root))
        {
            return result;
        }
        root = Check(root, false);
        for (var path = root; ; path = Parent(path))
        {
            if (GitIgnoreMatcher.HasUnconditionalSubtreeExclusion(path))
            {
                return result;
            }
            if (path == _home)
            {
                break;
            }
        }
        var pending = new Stack<(string Directory, GitIgnoreMatcher Matcher)>();
        pending.Push((root, GitIgnoreMatcher.Parse(GitIgnoreMatcher.DefaultIgnoreRulesText)));
        var remaining = 8192;
        var bytes = 6000000;
        while (pending.TryPop(out var item))
        {
            ct.ThrowIfCancellationRequested();
            var rules = item.Matcher.ExtendForDirectory(item.Directory, Path.GetRelativePath(root, item.Directory), true);
            if (rules.IsSubtreeExcluded)
            {
                continue;
            }
            foreach (var child in Children(item.Directory))
            {
                ct.ThrowIfCancellationRequested();
                var relative = Path.GetRelativePath(root, child.Path);
                var directory = child.EntryKind == "directory";
                bytes -= 96 + relative.Length * 6;
                if (--remaining < 0 || bytes < 0)
                {
                    throw new FileFault(413, "source_too_large", "请授权较小的目录");
                }
                if (rules.IsIgnored(relative, directory))
                {
                    continue;
                }
                if (directory)
                {
                    pending.Push((child.Path, rules));
                }
                else if (child.EntryKind == "file")
                {
                    files.Add((JsonNode)new JsonObject
                    {
                        ["path"] = relative,
                        ["size"] = child.SizeBytes,
                        ["modified"] = child.ModifiedAt.UtcTicks
                    });
                }
            }
        }
        return result;
    }
}
