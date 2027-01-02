using System.Security.Cryptography;
using System.Text;

namespace MistyBerry.Files.Server;

/// <summary>
/// 按一次性目录委托列出可索引的相对路径和版本
/// </summary>
internal sealed partial class HostLocalFileExecutor
{
    /// <summary>
    /// 不可变的通用过滤规则, 目录规则仅在本次请求中追加
    /// </summary>
    private static readonly GitIgnoreMatcher DefaultSourceRules = GitIgnoreMatcher.Parse(GitIgnoreMatcher.DefaultIgnoreRulesText);

    /// <summary>
    /// 按规范根路径保存有限的指纹定位表, 不缓存任何可见性判断或媒体正文
    /// </summary>
    private static readonly Dictionary<string, Dictionary<string, string>> Locations = new(StringComparer.Ordinal);

    /// <summary>
    /// 以设备, 节点号和创建时刻标识物理对象, 不暴露原始设备号或额外读取文件正文
    /// </summary>
    /// <param name="stat">固定对象的真实元数据</param>
    /// <returns>当前对象的标识, 文件系统不支持创建时间时为空</returns>
    private static string? PhysicalId(LinuxFileNode.Metadata stat) =>
        (stat.Mask & 0x900) == 0x900
            ? Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
                $"{stat.DeviceMajor}/{stat.DeviceMinor}/{stat.Inode}/{stat.Birth}/{stat.BirthNanos}")))
            : null;

    /// <summary>
    /// 构造版本指纹的输入, 保留纳秒级元数据以区分同名同大小的连续覆盖
    /// </summary>
    /// <param name="relative">已通过过滤的相对路径</param>
    /// <param name="stat">已固定的文件信息</param>
    /// <returns>目录清单记录</returns>
    private static JsonObject MetadataRow(string relative, LinuxFileNode.Metadata stat) => new()
    {
        ["path"] = relative, ["size"] = stat.Size,
        ["modified"] = DateTimeOffset.FromUnixTimeSeconds(stat.Modified).UtcTicks + stat.ModifiedNanos / 100,
        ["identity"] = PhysicalId(stat), ["changed"] = $"{stat.Changed * 1000 + stat.ChangedNanos / 1000000}/{stat.ChangedNanos}/{stat.ModifiedNanos}"
    };

    /// <summary>
    /// 根据文件描述符重新核对版本, 只从核验通过的同一节点打开原件
    /// </summary>
    /// <param name="path">已核验的真实文件路径</param>
    /// <param name="relative">委托目录内的相对路径</param>
    /// <param name="key">请求版本指纹</param>
    /// <returns>绑定原节点的可读流</returns>
    private static FileStream OpenVersion(string path, string relative, string key)
    {
        using var node = new LinuxFileNode(path);
        if (!node.Regular || node.Stat.Links != 1 || FileIndex.Fingerprint(MetadataRow(relative, node.Stat)) != key)
        {
            throw Denied();
        }
        return File.OpenRead(node.Reference);
    }

    /// <summary>
    /// 定位后沿目录逐段复核排除规则并用固定描述符核对版本, 禁止信任旧快照
    /// </summary>
    /// <param name="root">委托目录</param>
    /// <param name="key">版本指纹</param>
    /// <param name="ct">请求取消令牌</param>
    /// <param name="ruleCache">限同一分页请求复用的目录过滤规则</param>
    /// <returns>当前仍可见的版本或空</returns>
    internal JsonObject? ResolveVersion(string root, string key, CancellationToken ct,
        Dictionary<string, GitIgnoreMatcher>? ruleCache = null)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            root = Check(root, false);
            Dictionary<string, string>? map;
            lock (Locations)
            {
                Locations.TryGetValue(root, out map);
            }
            if (map is null)
            {
                SourceSnapshot(root, ct);
                lock (Locations)
                {
                    Locations.TryGetValue(root, out map);
                }
            }
            if (map is null || !map.TryGetValue(key, out var relative))
            {
                return null;
            }
            for (var path = root; ; path = Parent(path))
            {
                if (GitIgnoreMatcher.HasUnconditionalSubtreeExclusion(path))
                {
                    return null;
                }
                if (path == _home)
                {
                    break;
                }
            }
            var full = Check(Path.Combine(root, relative), false);
            using var node = new LinuxFileNode(full);
            if (!node.Regular || node.Stat.Links != 1 || LinuxFileNode.Access(node.Reference, 4) != 0)
            {
                return null;
            }
            var rules = DefaultSourceRules;
            var current = root;
            foreach (var name in relative.Split('/'))
            {
                if (ruleCache is null || !ruleCache.TryGetValue(current, out var cached))
                {
                    rules = rules.ExtendForDirectory(current, Path.GetRelativePath(root, current), true);
                    ruleCache?.TryAdd(current, rules);
                }
                else
                {
                    rules = cached;
                }
                current = Check(Path.Combine(current, name), false);
                if (name.StartsWith('.') || rules.IsSubtreeExcluded ||
                    rules.IsIgnored(Path.GetRelativePath(root, current), current != full))
                {
                    return null;
                }
            }
            var row = MetadataRow(relative, node.Stat);
            return FileIndex.Fingerprint(row) == key ? row : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileFault)
        {
            return null;
        }
    }

    /// <summary>
    /// 仅返回当前可见且指纹未变的小型图片, 不接受请求方提供的文件路径
    /// </summary>
    /// <param name="root">内核核准的目录</param>
    /// <param name="key">文件版本指纹</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>最多四兆字节的图片正文</returns>
    internal byte[] Preview(string root, string key, CancellationToken ct)
    {
        var file = ResolveVersion(root, key, ct)
            ?? throw Denied();
        var path = Path.Combine(root, file["path"]!.GetValue<string>());
        using var stream = OpenVersion(path, file["path"]!.GetValue<string>(), key);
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
        if (!image || ResolveVersion(root, key, ct) is null)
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
    /// <param name="extended">是否获准读取超过上限的视频</param>
    /// <returns>有限的媒体信息或二进制分片</returns>
    internal IResult MediaPart(string root, string key, string part, CancellationToken ct, bool extended = false)
    {
        var file = ResolveVersion(root, key, ct)
            ?? throw Denied();
        var path = Path.Combine(root, file["path"]!.GetValue<string>());
        using var stream = OpenVersion(path, file["path"]!.GetValue<string>(), key);
        var size = stream.Length;
        if (size < 12 || size > 134217728 && !extended || size != file["size"]!.GetValue<long>() ||
            File.GetLastWriteTimeUtc(stream.SafeFileHandle).Ticks != file["modified"]!.GetValue<long>())
        {
            throw Denied();
        }
        Span<byte> header = stackalloc byte[12];
        stream.ReadExactly(header);
        var mime = Path.GetExtension(path).ToLowerInvariant() switch
        {
            // 仅对这两种已授权的位图按文件头纠正扩展名, 信息与分片返回相同类型。
            ".png" or ".jpg" or ".jpeg" when header.StartsWith((ReadOnlySpan<byte>)[137, 80, 78, 71, 13, 10, 26, 10]) => "image/png",
            ".png" or ".jpg" or ".jpeg" when header.StartsWith((ReadOnlySpan<byte>)[255, 216, 255]) => "image/jpeg",
            ".webp" when header.StartsWith("RIFF"u8) && header[8..].StartsWith("WEBP"u8) => "image/webp",
            ".gif" when header.StartsWith("GIF8"u8) => "image/gif",
            ".webm" when header.StartsWith((ReadOnlySpan<byte>)[26, 69, 223, 163]) => "video/webm",
            ".mp4" or ".m4v" or ".mov" when header[4..].StartsWith("ftyp"u8) => "video/mp4",
            ".avif" when header[4..].StartsWith("ftypavif"u8) || header[4..].StartsWith("ftypavis"u8) => "image/avif",
            ".heif" or ".heic" when header[4..].StartsWith("ftyp"u8) &&
                (header[8..].StartsWith("hei"u8) || header[8..].StartsWith("hev"u8) ||
                 header[8..].StartsWith("mif1"u8) || header[8..].StartsWith("msf1"u8)) => "image/heif",
            ".tiff" or ".tif" or ".dng" or ".nef" or ".arw" or ".cr2" when
                header.StartsWith((ReadOnlySpan<byte>)[73, 73, 42, 0]) ||
                header.StartsWith((ReadOnlySpan<byte>)[77, 77, 0, 42]) => "image/tiff",
            ".avi" when header.StartsWith("RIFF"u8) && header[8..].StartsWith("AVI "u8) => "video/x-msvideo",
            ".mkv" when header.StartsWith((ReadOnlySpan<byte>)[26, 69, 223, 163]) => "video/x-matroska",
            _ => throw Denied()
        };
        if (size > 134217728 && !mime.StartsWith("video/", StringComparison.Ordinal))
        {
            throw Denied();
        }
        if (part == "info")
        {
            if (ResolveVersion(root, key, ct) is null)
            {
                throw Denied();
            }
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
            ResolveVersion(root, key, ct) is null)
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
        using var pinned = PinDirectory(root);
        result["volume"] = PhysicalId(pinned.Stat);
        // 授权树遍历和网络响应独立限额, 禁止在达到上限时发布残缺快照
        var remaining = 262144;
        var bytes = 96 * 1024 * 1024;
        while (pending.TryPop(out var item))
        {
            ct.ThrowIfCancellationRequested();
            var rules = item.Matcher.ExtendForDirectory(item.Directory, Path.GetRelativePath(root, item.Directory), true);
            if (rules.IsSubtreeExcluded)
            {
                continue;
            }
            foreach (var path in ChildPaths(item.Directory))
            {
                ct.ThrowIfCancellationRequested();
                if (Path.GetFileName(path).StartsWith('.') || PrivatePath(path) || IsPrivacyExcluded(path))
                {
                    continue;
                }
                using var child = new LinuxFileNode(path);
                var relative = Path.GetRelativePath(root, path);
                var directory = child.Directory;
                bytes -= 320 + relative.Length * 6;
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
                    pending.Push((path, rules));
                }
                else if (child.Regular && child.Stat.Links == 1 && LinuxFileNode.Access(child.Reference, 4) == 0)
                {
                    files.Add((JsonNode)MetadataRow(relative, child.Stat));
                }
            }
        }
        using var current = PinDirectory(root);
        if (PhysicalId(current.Stat) != PhysicalId(pinned.Stat))
        {
            throw new IOException("目录挂载已变化");
        }
        var map = files.ToDictionary(row => FileIndex.Fingerprint(row!), row => row!["path"]!.ToString(), StringComparer.Ordinal);
        lock (Locations)
        {
            Locations.Remove(root);
            while (Locations.Count >= 64 || Locations.Values.Sum(m => m.Count) + map.Count > 524288)
            {
                Locations.Remove(Locations.Keys.First());
            }
            Locations[root] = map;
        }
        return result;
    }
}
