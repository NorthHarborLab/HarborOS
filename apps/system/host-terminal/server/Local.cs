using MistyBerry.AppSdk;

namespace MistyBerry.Terminal.Server;

/// <summary>
/// 限定在本机用户家目录或独立账号工作区的文件访问
/// </summary>
internal sealed class Local
{
    /// <summary>
    /// 文件面板可浏览的根目录
    /// </summary>
    internal string Root { get; }

    /// <summary>
    /// 根据账号身份选择根目录, 不借用服务进程的家目录
    /// </summary>
    /// <param name="caller">桌面身份</param>
    /// <param name="directory">私有目录</param>
    internal Local(MistyBerryCallerIdentity caller, string directory)
    {
        Root = caller.LinuxUid is > 0 && caller.LinuxUid == LinuxPty.geteuid()
            ? Home(caller, directory) : Workspace(caller, directory);
    }

    /// <summary>
    /// 创建用户工作区
    /// </summary>
    /// <param name="caller">桌面身份</param>
    /// <param name="directory">私有目录</param>
    /// <returns>工作区路径</returns>
    private static string Workspace(MistyBerryCallerIdentity caller, string directory) =>
        Directory.CreateDirectory(Path.GetFullPath(Path.Join(directory, "workspace", caller.AccountId.ToString())),
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute).FullName;

    /// <summary>
    /// 按网关绑定的用户标识定位家目录
    /// </summary>
    /// <param name="caller">桌面身份</param>
    /// <param name="directory">私有目录</param>
    /// <returns>家目录</returns>
    internal static string Home(MistyBerryCallerIdentity caller, string directory)
    {
        if (caller.LinuxUid is > 0 && File.Exists("/etc/passwd"))
        {
            foreach (var line in File.ReadLines("/etc/passwd"))
            {
                var fields = line.Split(':');
                if (fields.Length >= 7 && fields[2] == caller.LinuxUid.ToString() &&
                    fields[5].StartsWith('/') && fields[5] != "/" && Directory.Exists(fields[5]))
                {
                    return Path.GetFullPath(fields[5]);
                }
            }
        }
        return Workspace(caller, directory);
    }

    /// <summary>
    /// 按路径组件判断边界
    /// </summary>
    /// <param name="root">根目录</param>
    /// <param name="path">规范路径</param>
    /// <returns>是否在目录内</returns>
    internal static bool Within(string root, string path) =>
        path == root || path.StartsWith(root + "/", StringComparison.Ordinal);

    /// <summary>
    /// 校验路径并拒绝穿过符号链接
    /// </summary>
    /// <param name="path">文件路径</param>
    /// <param name="allowRoot">允许列举根目录</param>
    /// <returns>安全路径</returns>
    internal string Resolve(string? path, bool allowRoot = false)
    {
        if (allowRoot && path is null or "" or "/" or "~")
        {
            return Root;
        }
        if (string.IsNullOrWhiteSpace(path) || path.Any(char.IsControl))
        {
            throw new ArgumentException();
        }
        if (path.StartsWith("~/", StringComparison.Ordinal))
        {
            path = path[2..];
        }
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path, Root));
        if (!Within(Root, full) || !allowRoot && full == Root)
        {
            throw new UnauthorizedAccessException();
        }
        for (var part = full; part != Root; part = Path.GetDirectoryName(part)!)
        {
            if (new FileInfo(part).LinkTarget != null)
            {
                throw new UnauthorizedAccessException();
            }
        }
        return full;
    }

    /// <summary>
    /// 将文件权限转换为八进制
    /// </summary>
    /// <param name="mode">权限位</param>
    /// <returns>权限文本</returns>
    internal static string Octal(int mode) => Convert.ToString(mode & 4095, 8).PadLeft(3, '0');

    /// <summary>
    /// 读取本地文件信息并跳过链接目标
    /// </summary>
    /// <param name="item">目录项</param>
    /// <returns>文件摘要</returns>
    internal static Entry Describe(FileSystemInfo item)
    {
        var link = item.LinkTarget != null;
        var dir = item is DirectoryInfo;
        var mode = link ? 511 : (int)item.UnixFileMode;
        var symbols = (link ? "l" : dir ? "d" : "-") + new string("rwxrwxrwx"
            .Select((c, i) => (mode & (256 >> i)) != 0 ? c : '-').ToArray());
        return new(item.Name, item.FullName, link ? "symlink" : dir ? "directory" : "file",
            !link && item is FileInfo file ? file.Length : 0, Octal(mode), symbols,
            null, null, item.LastWriteTimeUtc, link);
    }

    /// <summary>
    /// 获取本地目录内容
    /// </summary>
    /// <param name="hostId">本机标识</param>
    /// <param name="path">目录路径</param>
    /// <returns>文件集合</returns>
    internal Entries List(string hostId, string? path)
    {
        var full = Resolve(path, true);
        var entries = new DirectoryInfo(full).EnumerateFileSystemInfos().Select(Describe)
            .OrderByDescending(e => e.Kind == "directory").ThenBy(e => e.Name).ToArray();
        return new(hostId, full, full == Root ? null : Path.GetDirectoryName(full), entries);
    }

    /// <summary>
    /// 转换为本地面板分页格式
    /// </summary>
    /// <param name="query">检索条件</param>
    /// <returns>本地面板响应</returns>
    internal LocalList Page(IQueryCollection query)
    {
        var listing = List("local", query["path"]);
        var page = int.TryParse(query["page"], out var p) ? Math.Clamp(p, 1, 1000000) : 1;
        var size = int.TryParse(query["pageSize"], out var s) ? Math.Clamp(s, 1, 2000) : 200;
        var hidden = bool.TryParse(query["showHidden"], out var h) && h;
        var search = query["search"].ToString();
        var rows = listing.Items.Where(e => (hidden || !e.Name.StartsWith('.')) &&
            e.Name.Contains(search, StringComparison.OrdinalIgnoreCase)).ToArray();
        IEnumerable<Entry> sorted = query["sortBy"].ToString() switch
        {
            "size" => rows.OrderBy(e => e.SizeBytes),
            "modifiedAt" => rows.OrderBy(e => e.UpdatedAt),
            "kind" => rows.OrderBy(e => e.Kind),
            _ => rows
        };
        if (query["sortOrder"] == "desc")
        {
            sorted = sorted.Reverse();
        }
        var items = sorted.Skip((page - 1) * size).Take(size).Select(e => new LocalEntry(e.FullPath,
            listing.CurrentPath, e.Name, Path.GetExtension(e.Name), e.Kind, e.SizeBytes,
            Convert.ToInt32(e.PermissionsOctal, 8), e.PermissionsSymbolic, e.PermissionsOctal,
            e.Name.StartsWith('.'), e.UpdatedAt, e.IsSymlink, !e.IsSymlink)).ToArray();
        var crumbs = new Stack<Crumb>();
        for (var path = listing.CurrentPath; path != null && Within(Root, path); path = Path.GetDirectoryName(path))
        {
            crumbs.Push(new(Path.GetFileName(path), path));
        }
        return new(listing.CurrentPath, listing.ParentPath, items, rows.Length, page, size, crumbs.ToArray());
    }
}
