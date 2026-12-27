using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using static Harbor.Files.Server.HostFileOperationKind;

namespace Harbor.Files.Server;

/// <summary>
/// 在单次请求的主目录边界内执行宿主机文件操作
/// </summary>
internal sealed partial class HostLocalFileExecutor
{
    /// <summary>
    /// 串行化同一代理内的摘要比较与提交
    /// </summary>
    private static readonly Lock WriteGate = new();

    /// <summary>
    /// 当前请求上下文生效的物理隐私盲区路径列表
    /// </summary>
    internal static readonly AsyncLocal<string[]?> ActivePrivacyExclusions = new();

    /// <summary>
    /// 判断目标路径是否命中当前索引或请求上下文中的隐私盲区
    /// </summary>
    /// <param name="path">已规范化的绝对路径</param>
    /// <returns>命中盲区时返回真</returns>
    private bool IsPrivacyExcluded(string path) =>
        (_index != null && _index.IsPrivacyExcluded(path)) ||
        FileIndex.IsPathExcluded(path, ActivePrivacyExclusions.Value);

    /// <summary>
    /// 判断规范化路径是否处于当前执行器允许的主目录边界内
    /// </summary>
    /// <param name="path">已规范化的绝对路径</param>
    /// <returns>在边界内时返回真</returns>
    internal bool IsWithinBoundary(string path) =>
        _request.Sudo || Within(_home, path);

    /// <summary>
    /// 禁止写入的内核目录
    /// </summary>
    private static readonly string[] Blocked = ["/proc", "/sys", "/dev"];

    /// <summary>
    /// 包含已验证身份的操作上下文
    /// </summary>
    private readonly HostFileOperationRequest _request;

    /// <summary>
    /// 用户主目录绝对路径
    /// </summary>
    private readonly string _home;

    /// <summary>
    /// 本次操作的账户和组名称映射
    /// </summary>
    private readonly (IReadOnlyDictionary<int, string> Users, IReadOnlyDictionary<int, string> Groups) _names;

    /// <summary>
    /// 建立本次请求的路径和身份边界
    /// </summary>
    /// <param name="request">内核已验证的文件请求</param>
    /// <param name="index">可选目录统计索引</param>
    /// <param name="english">是否显示英文位置名</param>
    public HostLocalFileExecutor(HostFileOperationRequest request, FileIndex? index = null, bool english = false)
    {
        _request = request;
        _index = index;
        _english = english;
        var home = request.HomeDirectory;
        if (string.IsNullOrWhiteSpace(home) || !Path.IsPathFullyQualified(home))
        {
            throw Denied();
        }
        _home = Path.TrimEndingDirectorySeparator(Path.GetFullPath(home));
        if (!request.Sudo && (_home == "/" || Protected(_home)))
        {
            throw Denied();
        }
        _names = LinuxAccounts.Names.Value;
    }

    /// <summary>
    /// 按请求类型执行操作并统一返回结构化结果
    /// </summary>
    /// <param name="ct">取消信号</param>
    /// <returns>操作结果</returns>
    public HostFileOperationResponse Execute(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var op = _request.Operation;
        var result = new HostFileOperationResponse { Operation = op };
        var raw = _request.Path ?? (op is List or Tree ? _home : op == CreateDirectory ? _request.TargetDirectory : null);
        var path = Check(raw, false, op is Places or Copy or Move or Delete);
        switch (op)
        {
            case Places:
                return result with { Places = GetPlaces() };
            case List:
                return result with { List = GetList(path) };
            case Tree:
                return result with { Tree = Children(path).Where(x => x.EntryKind == "directory")
                    .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(x => new HostFileTreeNodeItem(x.Name, x.Path, HasChildren(x.Path), x.IsHidden, false, x.Writable))
                    .ToArray() };
            case Properties:
                var entry = Entry(path);
                return result with { Properties = new(entry, entry.AccessedAt, entry.Writable ? null : "read_only",
                    true, entry.EntryKind == "directory" ? ChildPaths(path).Count() : 0) };
            case CalculateSize:
                var items = Walk(path, true, ct);
                long size = 0;
                int files = 0, dirs = 0, skipped = 0;
                foreach (var item in items)
                {
                    if (item.EntryKind == "directory")
                    {
                        dirs += item.Path == path ? 0 : 1;
                    }
                    else if (item.EntryKind == "file")
                    {
                        files++;
                        size += item.SizeBytes;
                    }
                    else
                    {
                        skipped++;
                    }
                }
                return result with { Size = new(path, size, files, dirs, skipped, DateTimeOffset.UtcNow) };
            case ReadContent:
                return Read(path, result);
        }

        lock (WriteGate)
        {
            ct.ThrowIfCancellationRequested();
            switch (op)
            {
                case WriteContent:
                    return Write(Check(path, true), result);
                case CreateDirectory:
                    var created = Child(path, _request.Name);
                    MakeDirectory(created);
                    return result with { Entry = Entry(created) };
                case Rename:
                    var renamed = Child(Parent(path), _request.Name);
                    EnsureNoPrivacyExcludedDescendants(path, ct);
                    ValidateMutation(path, ct);
                    MoveEntry(Check(path, true), renamed, false);
                    return result with { Entry = Entry(renamed) };
                case Copy:
                case Move:
                case Delete:
                    return Transfer(result, ct);
                case SetPermissions:
                    if (_request.UnixMode is < 0 or > 511 || _request.UnixMode == null && _request.ReadOnly == null)
                    {
                        throw Invalid();
                    }
                    if (_request.Recursive)
                    {
                        ValidateMutation(path, ct);
                    }
                    var updated = 0;
                    foreach (var item in Walk(Check(path, true), _request.Recursive, ct))
                    {
                        using var node = new LinuxFileNode(Check(item.Path, true));
                        if (!node.Directory && (!node.Regular || node.Stat.Links != 1))
                        {
                            throw Denied();
                        }
                        var mode = node.Stat.Mode & 511;
                        var requested = _request.UnixMode ?? (_request.ReadOnly == true ? mode & ~0x92 : mode | 0x80);
                        if (LinuxFileNode.Chmod(node.Reference, requested) != 0)
                        {
                            throw Denied();
                        }
                        updated++;
                    }
                    return result with { SetPermissions = new(path, updated, Entry(path)) };
                default:
                    throw Invalid();
            }
        }
    }

    /// <summary>
    /// 返回参数错误
    /// </summary>
    /// <returns>结构化异常</returns>
    private static FileFault Invalid() => new(400, "file_invalid", "文件操作参数无效");

    /// <summary>
    /// 返回权限错误
    /// </summary>
    /// <returns>结构化异常</returns>
    private static FileFault Denied() => new(403, "file_path_denied", "禁止此路径或文件类型");

    /// <summary>
    /// 判断目标是否为受保护的内核路径
    /// </summary>
    /// <param name="path">绝对路径</param>
    /// <returns>是否禁止写入</returns>
    private static bool Protected(string path) =>
        Blocked.Any(prefix => path == prefix || path.StartsWith(prefix + "/", StringComparison.Ordinal));

    /// <summary>
    /// 按完整目录段校验规范化路径, 不允许将主目录自身移走
    /// </summary>
    /// <param name="raw">原始路径</param>
    /// <param name="write">是否修改对象</param>
    /// <param name="optional">是否允许省略</param>
    /// <returns>安全的绝对路径</returns>
    internal string Check(string? raw, bool write, bool optional = false)
    {
        if (raw == null && optional)
        {
            return _home;
        }
        if (string.IsNullOrWhiteSpace(raw) || raw.Contains('\0') || !Path.IsPathFullyQualified(raw))
        {
            throw Invalid();
        }
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(raw));
        if (!_request.Sudo && !Within(_home, path))
        {
            throw new FileFault(403, "local-file-outside-home", "访问超出主目录");
        }
        if (IsPrivacyExcluded(path))
        {
            throw new FileFault(403, "file_privacy_excluded", "路径已被隐私盲区排除");
        }
        if (PrivatePath(path) || write && (path == "/" || Protected(path) || path == _home ||
            Database(path) || Within(path, Program.DataDirectory)))
        {
            throw Denied();
        }
        return path;
    }

    /// <summary>
    /// 检查单段名称并生成写入目标
    /// </summary>
    /// <param name="directory">所在目录</param>
    /// <param name="name">子项名称</param>
    /// <returns>完整目标路径</returns>
    private string Child(string directory, string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.Contains('/'))
        {
            throw Invalid();
        }
        return Check(Path.Combine(directory, name), true);
    }

    /// <summary>
    /// 计算目录边界内的上级路径
    /// </summary>
    /// <param name="path">当前路径</param>
    /// <returns>上级或边界自身</returns>
    private string Parent(string path) =>
        !_request.Sudo && path == _home ? path : Path.GetDirectoryName(path) ?? "/";

    /// <summary>
    /// 固定真实目录并拒绝符号链接
    /// </summary>
    /// <param name="path">已校验目录路径</param>
    /// <returns>持有目录引用的节点</returns>
    internal static LinuxFileNode PinDirectory(string path)
    {
        var node = new LinuxFileNode(path);
        if (node.Directory)
        {
            return node;
        }
        node.Dispose();
        throw Denied();
    }

    /// <summary>
    /// 构造用户常用目录及真实挂载点
    /// </summary>
    /// <returns>常用位置集合</returns>
    private HostFilePlacesResult GetPlaces()
    {
        using var home = PinDirectory(_home);
        var places = new List<HostFilePlaceItem> { new("home", (_english ? "Home" : "主目录"), _home, "home") };
        foreach (var (name, label) in new[] { ("Desktop", "桌面"), ("Documents", "文档"), ("Downloads", "下载"), ("Pictures", "图片") })
        {
            using var localized = Existing(Path.Combine(_home, label));
            var dir = localized is { Directory: true } ? label : name;
            var key = name.ToLowerInvariant();
            places.Add(new(key, _english ? name : label, Path.Combine(_home, dir), key));
        }
        var mounts = Mounts();
        if (_request.Sudo)
        {
            places.Add(new("root", _english ? "Root" : "根目录", "/", "drive"));
        }
        return new(Environment.MachineName, RuntimeInformation.OSDescription, _home, true, [], [.. Blocked],
            places.ToArray(), mounts.ToArray());
    }

    /// <summary>
    /// 读取条目自身的权限, 所有者及链接信息
    /// </summary>
    /// <param name="path">规范路径</param>
    /// <returns>条目元数据</returns>
    internal HostFileEntryItem Entry(string path)
    {
        using var node = new LinuxFileNode(Check(path, false));
        var stat = node.Stat;
        var mode = stat.Mode & 0xfff;
        var name = path == "/" ? "/" : Path.GetFileName(path);
        var extension = Path.GetExtension(path).ToLowerInvariant();
        var kind = node.Directory ? "directory" : node.Link ? "symlink" : node.Regular ? "file" : "special";
        var writable = !Database(path) && !Protected(path) && (node.Directory || node.Regular && stat.Links == 1)
            && LinuxFileNode.Access(node.Reference, node.Directory ? 3 : 2) == 0;
        return new(path, Parent(path), name, extension, kind, node.Directory ? 0 : stat.Size,
            mode, FormatUnixMode(mode, node.Directory, node.Link), Convert.ToString(mode, 8).PadLeft(4, '0'),
            stat.Uid, stat.Gid, _names.Users.GetValueOrDefault(stat.Uid, stat.Uid.ToString()),
            _names.Groups.GetValueOrDefault(stat.Gid, stat.Gid.ToString()), name.StartsWith('.'), (mode & 0x92) == 0,
            writable, node.Link ? node.ReadLink() : null,
            node.Directory ? "inode/directory" : HostFileLanguageDetector.ResolveMimeType(extension),
            DateTimeOffset.FromUnixTimeSeconds(stat.Modified).AddTicks(stat.ModifiedNanos / 100), DateTimeOffset.FromUnixTimeSeconds(stat.Access));
    }

    /// <summary>
    /// 通过固定描述符枚举子项, 不跟随链接
    /// </summary>
    /// <param name="path">目录路径</param>
    /// <returns>直接子项路径</returns>
    internal static IEnumerable<string> ChildPaths(string path)
    {
        using var node = PinDirectory(path);
        foreach (var child in Directory.EnumerateFileSystemEntries(node.Reference))
        {
            yield return Path.Combine(path, Path.GetFileName(child));
        }
    }

    /// <summary>
    /// 按隐藏项设置列出可见条目
    /// </summary>
    /// <param name="path">目录路径</param>
    /// <returns>可见子项</returns>
    internal IEnumerable<HostFileEntryItem> Children(string path) =>
        ChildPaths(Check(path, false)).Where(p => !PrivatePath(p) && !IsPrivacyExcluded(p) &&
            (_request.ShowHidden || !Path.GetFileName(p).StartsWith('.')))
            .Select(Entry).Where(x => x.EntryKind != "special");

    /// <summary>
    /// 懒加载检查可见子目录
    /// </summary>
    /// <param name="path">目录路径</param>
    /// <returns>是否含子目录</returns>
    private bool HasChildren(string path)
    {
        try
        {
            return Children(path).Any(item => item.EntryKind == "directory");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or FileFault or IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// 过滤排序并生成受目录边界限制的面包屑
    /// </summary>
    /// <param name="path">当前目录</param>
    /// <returns>分页列表</returns>
    private HostFileListResult GetList(string path)
    {
        var crumbs = new Stack<HostFileBreadcrumbItem>();
        var current = path;
        while (true)
        {
            var parent = Parent(current);
            crumbs.Push(new(current == _home ? (_english ? "Home" : "主目录") : current == "/" ? "/" : Path.GetFileName(current), current));
            if (current == parent)
            {
                break;
            }
            current = parent;
        }
        var items = SortedEntries(path);
        var page = Math.Max(1, _request.Page);
        var count = Math.Clamp(_request.PageSize, 1, 1000);
        var writable = Entry(path).Writable;
        return new(path, path == Parent(path) ? null : Parent(path), writable, writable ? null : "read_only",
            crumbs.ToArray(), items.Skip((int)Math.Min(items.Length, (long)(page - 1) * count)).Take(count).ToArray(),
            items.Length, page, count);
    }

    /// <summary>
    /// 在分页和桶筛选前按完整目录排序
    /// </summary>
    /// <param name="path">目标目录</param>
    /// <returns>已排序条目</returns>
    internal HostFileEntryItem[] SortedEntries(string path)
    {
        var items = Children(path).Where(x => x.Name.Contains(_request.Search ?? "", StringComparison.OrdinalIgnoreCase)).ToArray();
        _index?.Enrich(items);
        var sorted = items.OrderByDescending(x => x.EntryKind == "directory");
        var desc = _request.SortOrder == "desc";
        sorted = _request.SortBy switch
        {
            "size" or "sizeBytes" => (desc ? sorted.ThenByDescending(x => x.SizeBytes) : sorted.ThenBy(x => x.SizeBytes))
                .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase),
            "modified" or "modifiedAt" => (desc ? sorted.ThenByDescending(x => x.ModifiedAt.Ticks) : sorted.ThenBy(x => x.ModifiedAt.Ticks))
                .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase),
            "kind" or "type" => (desc
                    ? sorted.ThenByDescending(x => x.Extension.TrimStart('.'), StringComparer.OrdinalIgnoreCase)
                    : sorted.ThenBy(x => x.Extension.TrimStart('.'), StringComparer.OrdinalIgnoreCase))
                .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase),
            _ => desc
                ? sorted.ThenByDescending(x => x.Name, StringComparer.OrdinalIgnoreCase)
                : sorted.ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
        };
        return sorted.ToArray();
    }

    /// <summary>
    /// 将数字九位 POSIX 权限转换为十字符权限显示串
    /// </summary>
    /// <param name="mode">九位权限整数</param>
    /// <param name="isDirectory">是否为目录</param>
    /// <param name="isSymlink">是否为符号链接</param>
    /// <returns>十字符权限文本如 -rw-r--r--</returns>
    public static string FormatUnixMode(int mode, bool isDirectory, bool isSymlink)
    {
        var prefix = isSymlink ? 'l' : isDirectory ? 'd' : '-';
        Span<char> chars = stackalloc char[10];
        chars[0] = prefix;
        chars[1] = (mode & 0x100) != 0 ? 'r' : '-';
        chars[2] = (mode & 0x080) != 0 ? 'w' : '-';
        chars[3] = (mode & 0x040) != 0 ? 'x' : '-';
        chars[4] = (mode & 0x020) != 0 ? 'r' : '-';
        chars[5] = (mode & 0x010) != 0 ? 'w' : '-';
        chars[6] = (mode & 0x008) != 0 ? 'x' : '-';
        chars[7] = (mode & 0x004) != 0 ? 'r' : '-';
        chars[8] = (mode & 0x002) != 0 ? 'w' : '-';
        chars[9] = (mode & 0x001) != 0 ? 'x' : '-';
        if ((mode & 0x800) != 0)
        {
            chars[3] = chars[3] == 'x' ? 's' : 'S';
        }
        if ((mode & 0x400) != 0)
        {
            chars[6] = chars[6] == 'x' ? 's' : 'S';
        }
        if ((mode & 0x200) != 0)
        {
            chars[9] = chars[9] == 'x' ? 't' : 'T';
        }
        return new string(chars);
    }

    /// <summary>
    /// 执行有界文本预览
    /// </summary>
    /// <param name="path">源路径</param>
    /// <param name="result">响应信封</param>
    /// <returns>文本预览结果</returns>
    private HostFileOperationResponse Read(string path, HostFileOperationResponse result)
    {
        using var node = new LinuxFileNode(path);
        if (!node.Regular || !_request.Sudo && node.Stat.Links > 1)
        {
            throw Denied();
        }
        var item = Entry(path);
        using var stream = File.OpenRead(node.Reference);
        var length = stream.Length;
        var limit = Math.Clamp(_request.MaxPreviewBytes ?? 524288, 1, 1024 * 1024);
        var bytes = new byte[Math.Min(length, Math.Max(limit, 8192))];
        stream.ReadExactly(bytes);
        var truncated = length > limit;
        var header = bytes.AsSpan(0, Math.Min(bytes.Length, 8192));
        var binary = header.ContainsAnyInRange((byte)0, (byte)8) || header.ContainsAnyInRange((byte)14, (byte)31);
        var preview = bytes.AsSpan(0, Math.Min(bytes.Length, limit));
        var bom = preview.StartsWith(Encoding.UTF8.Preamble);
        string? text = null;
        if (!binary)
        {
            try
            {
                var decoder = new UTF8Encoding(false, true).GetDecoder();
                var chars = new char[preview.Length];
                var size = decoder.GetChars(bom ? preview[3..] : preview, chars, !truncated);
                text = new string(chars, 0, size);
            }
            catch (DecoderFallbackException)
            {
                binary = true;
            }
        }
        var language = HostFileLanguageDetector.DetectLanguage(item.Name, item.Extension, text?.Split('\n', 2)[0]);
        var hash = truncated ? null : Convert.ToHexStringLower(SHA256.HashData(bytes));
        return result with { Content = new(path, item.Name, item.Extension, language, length, truncated, binary,
            !binary && !truncated && item.Writable, item.Writable, bom, item.UnixMode, item.ModeOctal, item.OwnerName,
            item.GroupName, item.ModifiedAt, hash, text) };
    }

    /// <summary>
    /// 查询可能尚未创建的目标, 仅忽略不存在错误
    /// </summary>
    /// <param name="path">目标路径</param>
    /// <returns>已固定的目标或空值</returns>
    internal static LinuxFileNode? Existing(string path)
    {
        try
        {
            return new LinuxFileNode(path);
        }
        catch (FileFault ex) when (ex.StatusCode == 404)
        {
            return null;
        }
    }

    /// <summary>
    /// 独占创建文件并在代理代写时保留用户身份
    /// </summary>
    /// <param name="path">已固定父目录下的路径</param>
    /// <param name="owner">原文件或父目录</param>
    /// <returns>打开的文件流</returns>
    private FileStream Create(string path, LinuxFileNode owner)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (OperatingSystem.IsLinux())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }
        var stream = new FileStream(path, options);
        if (EffectiveUid() == 0 && (!owner.Directory || !_request.Sudo)
            && LinuxFileNode.Chown(stream.SafeFileHandle, owner.Stat.Uid, owner.Stat.Gid) != 0)
        {
            stream.Dispose();
            File.Delete(path);
            throw Denied();
        }
        return stream;
    }

    /// <summary>
    /// 执行偏移分块写入或校验摘要后以同目录临时文件原子替换
    /// </summary>
    /// <param name="path">目标文件</param>
    /// <param name="result">响应信封</param>
    /// <returns>写入后的文件元数据</returns>
    private HostFileOperationResponse Write(string path, HostFileOperationResponse result)
    {
        using var directory = PinDirectory(Parent(path));
        var target = Path.Combine(directory.Reference, Path.GetFileName(path));
        using var previous = Existing(path);
        if (previous != null && (!previous.Regular || previous.Stat.Links != 1))
        {
            throw Denied();
        }
        var bytes = Encoding.UTF8.GetBytes(_request.Content ?? throw Invalid());
        if (_request.PreserveUtf8Bom)
        {
            bytes = [.. Encoding.UTF8.Preamble, .. bytes];
        }
        if (_request.ExpectedSha256 is { } expected)
        {
            using var original = previous == null ? null : File.OpenRead(previous.Reference);
            if (original == null || !Convert.ToHexStringLower(SHA256.HashData(original)).Equals(expected, StringComparison.OrdinalIgnoreCase))
            {
                throw new FileFault(409, "file_changed", "文件内容已变更");
            }
        }
        var temp = Path.Combine(directory.Reference, ".harbor-" + Guid.NewGuid().ToString("N"));
        using var output = Create(temp, previous ?? directory);
        try
        {
            output.Write(bytes);
            output.Flush(true);
            if (previous != null && OperatingSystem.IsLinux())
            {
                File.SetUnixFileMode(output.SafeFileHandle, (UnixFileMode)(previous.Stat.Mode & 511));
            }
            RenamePinned(temp, target, previous != null);
        }
        finally
        {
            File.Delete(temp);
        }
        var item = Entry(path);
        return result with { WriteContent = new(path, bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes)),
            item.ModeOctal, item.OwnerName, item.GroupName, item.ModifiedAt, item) };
    }

    /// <summary>
    /// 在重命名, 移动或删除前拒绝包含隐私盲区后代的目录操作
    /// </summary>
    /// <param name="path">待修改路径</param>
    /// <param name="ct">取消信号</param>
    private void EnsureNoPrivacyExcludedDescendants(string path, CancellationToken ct)
    {
        if (IsPrivacyExcluded(path))
        {
            throw new FileFault(403, "file_privacy_excluded", "路径已被隐私盲区排除");
        }

        if (_index != null)
        {
            var stack = new Stack<string>();
            stack.Push(path);
            while (stack.TryPop(out var current))
            {
                ct.ThrowIfCancellationRequested();
                using var node = Existing(current);
                if (node is not { Directory: true })
                {
                    continue;
                }
                foreach (var child in ChildPaths(current))
                {
                    if (IsPrivacyExcluded(child))
                    {
                        throw new FileFault(403, "file_privacy_excluded", "路径包含已被隐私盲区排除的子项");
                    }
                    stack.Push(child);
                }
            }
            return;
        }

        var active = ActivePrivacyExclusions.Value;
        if (active is null || active.Length == 0)
        {
            return;
        }
        var prefix = path.TrimEnd('/') + "/";
        for (var i = 0; i < active.Length; i++)
        {
            var zone = active[i];
            if (zone == path || zone.StartsWith(prefix, StringComparison.Ordinal))
            {
                throw new FileFault(403, "file_privacy_excluded", "路径包含已被隐私盲区排除的子项");
            }
        }
    }

    /// <summary>
    /// 先处理子项再处理目录自身, 始终跳过链接目标
    /// </summary>
    /// <param name="path">起始路径</param>
    /// <param name="recursive">是否递归</param>
    /// <param name="ct">取消信号</param>
    /// <returns>深度优先的条目</returns>
    private IEnumerable<HostFileEntryItem> Walk(string path, bool recursive, CancellationToken ct)
    {
        var stack = new Stack<(string Path, bool Visited)>();
        stack.Push((path, false));
        while (stack.TryPop(out var next))
        {
            ct.ThrowIfCancellationRequested();
            if (IsPrivacyExcluded(next.Path))
            {
                continue;
            }
            var item = Entry(next.Path);
            if (recursive && !next.Visited && item.EntryKind == "directory")
            {
                stack.Push((next.Path, true));
                foreach (var child in ChildPaths(next.Path))
                {
                    stack.Push((child, false));
                }
            }
            else
            {
                yield return item;
            }
        }
    }

    /// <summary>
    /// 在真实父目录下创建新目录
    /// </summary>
    /// <param name="path">新目录路径</param>
    internal void EnsureFolder(string path)
    {
        try
        {
            MakeDirectory(Check(path, true));
        }
        catch (FileFault e) when (e.StatusCode == 409)
        {
            using var existing = PinDirectory(path);
        }
    }

    /// <summary>
    /// 原子创建目录并设置属主
    /// </summary>
    /// <param name="path">规范目录路径</param>
    internal void MakeDirectory(string path)
    {
        using var parent = PinDirectory(Parent(path));
        if (LinuxFileNode.Mkdir(Path.Combine(parent.Reference, Path.GetFileName(path)), 493) != 0)
        {
            throw new FileFault(409, "file_create_failed", "同名条目已存在或无法创建目录");
        }
        if (!_request.Sudo && EffectiveUid() == 0)
        {
            using var created = PinDirectory(path);
            if (!created.SetDirectoryOwner(parent.Stat.Uid, parent.Stat.Gid))
            {
                throw Denied();
            }
        }
    }

    /// <summary>
    /// 在固定的目录间重命名
    /// </summary>
    /// <param name="source">源路径</param>
    /// <param name="target">目标路径</param>
    /// <param name="overwrite">是否允许原子替换</param>
    private static void RenamePinned(string source, string target, bool overwrite)
    {
        if (LinuxFileNode.Rename(-100, source, -100, target, overwrite ? 0u : 1u) != 0)
        {
            throw Marshal.GetLastPInvokeError() switch
            {
                17 => new FileFault(409, "file_exists", "目标已存在"),
                18 => new FileFault(409, "file_cross_device", "无法跨设备重命名"),
                _ => Denied()
            };
        }
    }

    /// <summary>
    /// 不跟随符号链接地移动单个对象
    /// </summary>
    /// <param name="source">源路径</param>
    /// <param name="target">目标路径</param>
    /// <param name="overwrite">允许覆盖普通文件</param>
    private void MoveEntry(string source, string target, bool overwrite)
    {
        using var from = PinDirectory(Parent(source));
        using var to = PinDirectory(Parent(target));
        RenamePinned(Path.Combine(from.Reference, Path.GetFileName(source)),
            Path.Combine(to.Reference, Path.GetFileName(target)), overwrite);
    }

    /// <summary>
    /// 对每一级目标重新执行边界校验并复制普通文件
    /// </summary>
    /// <param name="source">源路径</param>
    /// <param name="target">目标路径</param>
    /// <param name="ct">取消信号</param>
    private void CopyEntry(string source, string target, CancellationToken ct)
    {
        var pending = new Stack<(string From, string To)>();
        pending.Push((source, target));
        while (pending.TryPop(out var pair))
        {
            ct.ThrowIfCancellationRequested();
            using var node = new LinuxFileNode(Check(pair.From, false));
            Check(pair.To, true);
            if (node.Directory)
            {
                MakeDirectory(pair.To);
                foreach (var child in ChildPaths(pair.From))
                {
                    pending.Push((child, Child(pair.To, Path.GetFileName(child))));
                }
            }
            else if (node.Regular && (_request.Sudo || node.Stat.Links == 1))
            {
                using var parent = PinDirectory(Parent(pair.To));
                using var input = File.OpenRead(node.Reference);
                using var output = Create(Path.Combine(parent.Reference, Path.GetFileName(pair.To)), parent);
                input.CopyTo(output);
            }
            else
            {
                throw Denied();
            }
        }
    }

    /// <summary>
    /// 按后序逐个移除目录项, 不递归解析链接
    /// </summary>
    /// <param name="path">待删除路径</param>
    /// <param name="ct">取消信号</param>
    private void Remove(string path, CancellationToken ct)
    {
        foreach (var item in Walk(path, true, ct))
        {
            Check(item.Path, true);
            using var parent = PinDirectory(item.ParentPath);
            var pinned = Path.Combine(parent.Reference, item.Name);
            if (item.EntryKind == "directory")
            {
                Directory.Delete(pinned, false);
            }
            else
            {
                File.Delete(pinned);
            }
        }
    }

    /// <summary>
    /// 执行批量删除, 复制或移动, 拒绝向自身子树复制
    /// </summary>
    /// <param name="result">响应信封</param>
    /// <param name="ct">取消信号</param>
    /// <returns>受影响的目标</returns>
    private HostFileOperationResponse Transfer(HostFileOperationResponse result, CancellationToken ct)
    {
        var op = _request.Operation;
        var sources = _request.Paths ?? [_request.Path ?? throw Invalid()];
        if (sources.Length == 0)
        {
            throw Invalid();
        }
        var paths = sources.Select(p => Check(p, op != Copy)).ToArray();
        if (op != Copy)
        {
            foreach (var source in paths)
            {
                EnsureNoPrivacyExcludedDescendants(source, ct);
                ValidateMutation(source, ct);
            }
        }
        var targets = new List<string>();
        foreach (var path in paths)
        {
            if (op == Delete)
            {
                Remove(path, ct);
                continue;
            }
            var directory = Check(_request.TargetDirectory, false);
            var target = Child(directory, Path.GetFileName(path));
            if (_request.ConflictPolicy == "rename")
            {
                target = VacantName(target, Entry(path).EntryKind == "directory");
            }
            if (target == path || target.StartsWith(path + "/", StringComparison.Ordinal))
            {
                throw Invalid();
            }
            using var existing = Existing(target);
            if (existing != null)
            {
                if (_request.ConflictPolicy == "skip")
                {
                    continue;
                }
                if (_request.ConflictPolicy != "overwrite" || !existing.Regular)
                {
                    throw new FileFault(409, "file_exists", "目标已存在");
                }
            }
            var copied = op == Copy;
            if (op == Move)
            {
                try
                {
                    MoveEntry(path, target, existing != null);
                }
                catch (FileFault ex) when (ex.ErrorCode == "file_cross_device")
                {
                    copied = true;
                }
            }
            if (copied)
            {
                if (existing == null)
                {
                    CopyEntry(path, target, ct);
                }
                else
                {
                    var temp = Child(directory, ".harbor-" + Guid.NewGuid().ToString("N"));
                    CopyEntry(path, temp, ct);
                    MoveEntry(temp, target, true);
                }
                if (op == Move)
                {
                    Remove(path, ct);
                }
            }
            targets.Add(target);
        }
        return op == Delete ? result with { Delete = new(paths.Length) }
            : result with { Transfer = new(targets.Count, targets.ToArray()) };
    }
}
