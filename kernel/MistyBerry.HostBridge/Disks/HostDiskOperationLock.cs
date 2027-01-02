using Microsoft.Win32.SafeHandles;

namespace MistyBerry.HostBridge.Disks;

/// <summary>
/// 管理跨进程块设备依赖闭包与全局存储变更的 POSIX flock 文件锁集合
/// </summary>
internal sealed class HostDiskOperationLock : IDisposable
{
    /// <summary>
    /// 全局写盘串行化主锁文件名
    /// </summary>
    private const string GlobalMutationLockFileName = "__global_disk_mutation.lock";

    /// <summary>
    /// 按获取顺序保存已持有的锁文件句柄
    /// </summary>
    private readonly List<SafeFileHandle> _heldHandles;

    /// <summary>
    /// 标记当前锁集合是否已释放
    /// </summary>
    private bool _disposed;

    /// <summary>
    /// 使用已获取的有序文件句柄列表初始化锁租约实例
    /// </summary>
    /// <param name="heldHandles">已加排他锁的文件句柄列表</param>
    private HostDiskOperationLock(List<SafeFileHandle> heldHandles)
    {
        _heldHandles = heldHandles;
    }

    /// <summary>
    /// 在受保护锁目录中按确定性字典序对全局写盘锁及全部关联块设备闭包键申请非阻塞排他锁
    /// </summary>
    /// <param name="lockDirectory">root 专属锁目录默认 /run/mistyberry/locks/disks</param>
    /// <param name="closureResourceKeys">来自存储依赖图的受影响设备规范键集合</param>
    /// <param name="includeGlobalMutationLock">是否一并获取全局写盘串行主锁</param>
    /// <returns>成功获取的全部文件锁租约句柄</returns>
    public static HostDiskOperationLock AcquireOrThrow(
        string lockDirectory,
        IEnumerable<string> closureResourceKeys,
        bool includeGlobalMutationLock = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(lockDirectory);
        EnsureSecureDirectory(lockDirectory);

        var orderedNames = new List<string>(16);
        if (includeGlobalMutationLock)
        {
            orderedNames.Add(GlobalMutationLockFileName);
        }

        var sortedResourceFiles = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var rawKey in closureResourceKeys)
        {
            if (string.IsNullOrWhiteSpace(rawKey))
            {
                continue;
            }

            var safeKey = SanitizeFileName(rawKey) + ".lock";
            if (!string.Equals(safeKey, GlobalMutationLockFileName, StringComparison.Ordinal))
            {
                sortedResourceFiles.Add(safeKey);
            }
        }

        orderedNames.AddRange(sortedResourceFiles);

        var acquired = new List<SafeFileHandle>(orderedNames.Count);
        try
        {
            foreach (var fileName in orderedNames)
            {
                var fullPath = Path.Combine(lockDirectory, fileName);
                var handle = OpenLockFileNoFollow(fullPath);
                if (!LinuxBlockDeviceInterop.TryAcquireExclusiveFlock(handle))
                {
                    handle.Dispose();
                    throw new HostBridgeException(
                        409,
                        "disk_operation_locked",
                        $"目标磁盘或关联存储链路当前正在执行另一项变更操作 ({fileName}), 请等待当前操作完成");
                }

                acquired.Add(handle);
            }

            return new HostDiskOperationLock(acquired);
        }
        catch
        {
            ReleaseHandlesReverse(acquired);
            throw;
        }
    }

    /// <summary>
    /// 按逆序释放持有的全部 flock 排他锁并关闭文件描述符
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ReleaseHandlesReverse(_heldHandles);
    }

    /// <summary>
    /// 确保锁目录存在且在 Linux 下不跟随软链并收紧权限为 0700
    /// </summary>
    /// <param name="directoryPath">锁目录路径</param>
    internal static void EnsureSecureDirectory(string directoryPath)
    {
        if (OperatingSystem.IsLinux()
            && LinuxBlockDeviceInterop.TryStatxPath(directoryPath, followSymlinks: false, out var existing))
        {
            if (existing.IsSymlink || !existing.IsDirectory)
            {
                throw new HostBridgeException(500, "disk_lock_dir_unsafe", $"存储安全目录 {directoryPath} 类型异常或包含符号链接");
            }
        }
        else
        {
            Directory.CreateDirectory(directoryPath);
        }

        if (OperatingSystem.IsLinux())
        {
            try
            {
                File.SetUnixFileMode(
                    directoryPath,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>
    /// 以不跟随符号链接方式打开或创建单个锁文件描述符
    /// </summary>
    /// <param name="lockFilePath">锁文件绝对路径</param>
    /// <returns>打开的安全文件句柄</returns>
    private static SafeFileHandle OpenLockFileNoFollow(string lockFilePath)
    {
        if (OperatingSystem.IsLinux())
        {
            if (LinuxBlockDeviceInterop.TryStatxPath(lockFilePath, followSymlinks: false, out var stat) && stat.IsSymlink)
            {
                throw new HostBridgeException(500, "disk_lock_symlink_rejected", $"拒绝打开符号链接锁文件 {lockFilePath}");
            }

            var flags = LinuxBlockDeviceInterop.OpenReadWrite | LinuxBlockDeviceInterop.OpenCreate;
            if (LinuxBlockDeviceInterop.TryOpenNoFollow(lockFilePath, flags, out var linuxHandle, out var errno)
                && linuxHandle is not null)
            {
                try
                {
                    File.SetUnixFileMode(lockFilePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }
                catch (IOException)
                {
                }

                return linuxHandle;
            }

            throw new HostBridgeException(500, "disk_lock_open_failed", $"无法打开存储锁文件 {lockFilePath} (errno={errno})");
        }

        var stream = new FileStream(lockFilePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);
        return stream.SafeFileHandle;
    }

    /// <summary>
    /// 按获取逆序解锁并释放文件句柄列表
    /// </summary>
    /// <param name="handles">已获取的句柄列表</param>
    private static void ReleaseHandlesReverse(List<SafeFileHandle> handles)
    {
        for (var i = handles.Count - 1; i >= 0; i--)
        {
            var handle = handles[i];
            try
            {
                LinuxBlockDeviceInterop.ReleaseFlock(handle);
            }
            finally
            {
                handle.Dispose();
            }
        }

        handles.Clear();
    }

    /// <summary>
    /// 清洗锁键为安全单段文件名
    /// </summary>
    /// <param name="raw">原始锁键</param>
    /// <returns>安全文件名主体</returns>
    private static string SanitizeFileName(string raw)
    {
        var chars = raw.Trim()
            .Select(static ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.' ? ch : '_')
            .ToArray();
        return chars.Length == 0 ? "unnamed" : new string(chars);
    }
}
