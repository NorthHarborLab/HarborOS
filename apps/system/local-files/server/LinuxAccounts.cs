using MistyBerry.AppSdk;
using System.Runtime.InteropServices;

namespace MistyBerry.Files.Server;

/// <summary>
/// 从本机账号文件解析用户主目录和属主名称
/// </summary>
internal static class LinuxAccounts
{
    /// <summary>
    /// 进程内共享只读用户和组名称映射
    /// </summary>
    internal static readonly Lazy<(IReadOnlyDictionary<int, string>, IReadOnlyDictionary<int, string>)> Names =
        new(() => (Map("/etc/passwd"), Map("/etc/group")));

    /// <summary>
    /// 读取用户或组记录
    /// </summary>
    /// <param name="path">账号文件路径</param>
    /// <returns>有效记录</returns>
    private static IEnumerable<string[]> Rows(string path)
    {
        try
        {
            return File.ReadAllLines(path).Select(line => line.Split(':')).Where(row => row.Length >= 4);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// 按数字标识映射名称
    /// </summary>
    /// <param name="path">账号文件路径</param>
    /// <returns>名称字典</returns>
    private static Dictionary<int, string> Map(string path)
    {
        var result = new Dictionary<int, string>();
        foreach (var row in Rows(path))
        {
            if (int.TryParse(row[2], out var id))
            {
                result.TryAdd(id, row[0]);
            }
        }
        return result;
    }

    /// <summary>
    /// 优先匹配绑定的用户编号, 然后按登录名查找
    /// </summary>
    /// <param name="caller">网关注入的调用身份</param>
    /// <returns>规范主目录</returns>
    internal static string Home(MistyBerryCallerIdentity caller)
    {
        var users = Rows("/etc/passwd").Where(r => r.Length >= 7 && Path.IsPathFullyQualified(r[5])).ToArray();
        var row = users.FirstOrDefault(r => uint.TryParse(r[2], out var uid) && uid == caller.LinuxUid)
            ?? users.FirstOrDefault(r => r[0] == caller.Username);
        var path = row?[5] ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!Path.IsPathFullyQualified(path) || Path.GetFullPath(path) == "/")
        {
            throw new UnauthorizedAccessException();
        }
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }
}

/// <summary>
/// 扩展文件执行器的安全流操作和挂载点查询
/// </summary>
internal sealed partial class HostLocalFileExecutor
{
    /// <summary>
    /// 列表分页前使用的递归大小索引
    /// </summary>
    private readonly FileIndex? _index;

    /// <summary>
    /// 位置名称是否使用英文
    /// </summary>
    private readonly bool _english;

    /// <summary>
    /// 读取当前进程有效用户编号
    /// </summary>
    /// <returns>用户编号</returns>
    [DllImport("libc", EntryPoint = "geteuid")]
    private static extern uint EffectiveUid();

    /// <summary>
    /// 按完整路径分量判定目录边界
    /// </summary>
    /// <param name="root">边界目录</param>
    /// <param name="path">规范路径</param>
    /// <returns>是否位于边界内</returns>
    internal static bool Within(string root, string path) =>
        root == path || path.StartsWith(root.TrimEnd('/') + "/", StringComparison.Ordinal);

    /// <summary>
    /// 隔离私有索引和暂存文件, 桶仅允许经独立边界访问
    /// </summary>
    /// <param name="path">规范路径</param>
    /// <returns>是否应隔离</returns>
    private bool PrivatePath(string path) =>
        Within(Program.DataDirectory, path) && !Within(Program.BucketDirectory, _home);

    /// <summary>
    /// 识别数据库及相关日志文件
    /// </summary>
    /// <param name="path">规范路径</param>
    /// <returns>是否禁止修改</returns>
    internal static bool Database(string path)
    {
        var name = Path.GetFileName(path).ToLowerInvariant();
        foreach (var suffix in new[] { "-wal", "-shm", "-journal" })
        {
            if (name.EndsWith(suffix, StringComparison.Ordinal))
            {
                name = name[..^suffix.Length];
                break;
            }
        }
        return Path.GetExtension(name) is ".db" or ".sqlite" or ".sqlite3";
    }

    /// <summary>
    /// 在移动或删除前检查整个子树以免绕过数据库保护
    /// </summary>
    /// <param name="path">修改路径</param>
    /// <param name="ct">取消信号</param>
    internal void ValidateMutation(string path, CancellationToken ct)
    {
        foreach (var entry in Walk(Check(path, true), true, ct))
        {
            Check(entry.Path, true);
        }
    }

    /// <summary>
    /// 根据桌面副本命名规则保留扩展名
    /// </summary>
    /// <param name="target">冲突路径</param>
    /// <param name="directory">是否为目录</param>
    /// <returns>未占用的目标</returns>
    internal string VacantName(string target, bool directory)
    {
        var ext = directory ? "" : Path.GetExtension(target);
        var next = target;
        for (var n = 1; n <= 500; n++)
        {
            using var node = Existing(next);
            if (node == null)
            {
                return next;
            }
            next = Check(target[..^ext.Length] + (n == 1 ? " (副本)" : $" (副本 {n})") + ext, true);
        }
        throw new FileFault(409, "file_exists", "没有可用的副本名称");
    }

    /// <summary>
    /// 通过固定文件描述符打开普通文件
    /// </summary>
    /// <param name="path">绝对路径</param>
    /// <returns>由调用者释放的只读流</returns>
    internal FileStream OpenRead(string path)
    {
        using var node = new LinuxFileNode(Check(path, false));
        if (!node.Regular || node.Stat.Links != 1)
        {
            throw Denied();
        }
        return File.OpenRead(node.Reference);
    }

    /// <summary>
    /// 固定父目录并原子提交完整数据
    /// </summary>
    /// <param name="target">目标路径</param>
    /// <param name="input">输入流</param>
    /// <param name="overwrite">是否覆盖</param>
    /// <param name="ct">取消信号</param>
    /// <returns>提交任务</returns>
    internal async Task Commit(string target, Stream input, bool overwrite, CancellationToken ct)
    {
        using var parent = PinDirectory(Parent(Check(target, true)));
        using var existing = Existing(target);
        if (existing != null && (!overwrite || !existing.Regular || existing.Stat.Links != 1))
        {
            throw new FileFault(409, "file_exists", "目标已存在");
        }
        var temp = Path.Combine(parent.Reference, ".mistyberry-" + Guid.NewGuid().ToString("N"));
        await using var output = Create(temp, existing ?? parent);
        try
        {
            await input.CopyToAsync(output, ct);
            await output.FlushAsync(ct);
            ct.ThrowIfCancellationRequested();
            RenamePinned(temp, Path.Combine(parent.Reference, Path.GetFileName(target)), overwrite);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    /// <summary>
    /// 解码挂载表中的八进制转义
    /// </summary>
    /// <param name="value">挂载字段</param>
    /// <returns>解码后路径</returns>
    private static string Unescape(string value) =>
        value.Replace("\\040", " ").Replace("\\011", "\t").Replace("\\012", "\n").Replace("\\134", "\\");

    /// <summary>
    /// 将设备标签与挂载表关联, 保留根文件系统信息
    /// </summary>
    /// <returns>挂载容量与卷名</returns>
    private static List<HostFileMountItem> Mounts()
    {
        var labels = new Dictionary<string, string>();
        var result = new List<HostFileMountItem>();
        try
        {
            const string folder = "/dev/disk/by-label";
            if (Directory.Exists(folder))
            {
                foreach (var link in Directory.EnumerateFileSystemEntries(folder))
                {
                    if (File.ResolveLinkTarget(link, true) is { } device)
                    {
                        labels[device.FullName] = Path.GetFileName(link).Replace("\\x20", " ");
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 设备目录不可读时保留挂载表中的设备名
        }
        foreach (var line in File.ReadLines("/proc/mounts"))
        {
            var f = line.Split(' ');
            if (f.Length < 3 || f[1] != "/" && (!f[0].StartsWith("/dev/") || f[0].StartsWith("/dev/loop")))
            {
                continue;
            }
            var mount = Unescape(f[1]);
            try
            {
                if (!Directory.Exists(mount))
                {
                    continue;
                }
                var drive = new DriveInfo(mount);
                var name = Unescape(f[0]);
                result.Add(new(labels.GetValueOrDefault(name, name), mount, f[2], drive.TotalSize,
                    drive.AvailableFreeSpace, drive.TotalSize - drive.TotalFreeSpace));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 挂载可能在查询期间消失
            }
        }
        return result;
    }
}
