using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MistyBerry.HostBridge.Disks;

/// <summary>
/// 表示通过 Linux statx 读取的扩展块设备或文件节点身份结构
/// </summary>
/// <param name="Mode">原始文件类型与权限位 stx_mode</param>
/// <param name="Nlink">硬链接计数 stx_nlink</param>
/// <param name="Uid">所有者 UID</param>
/// <param name="Gid">所属组 GID</param>
/// <param name="Inode">文件系统 Inode 编号</param>
/// <param name="SizeBytes">普通文件字节长度</param>
/// <param name="DevMajor">承载该节点的文件系统主设备号 stx_dev_major</param>
/// <param name="DevMinor">承载该节点的文件系统次设备号 stx_dev_minor</param>
/// <param name="RdevMajor">块设备或字符设备自身主设备号 stx_rdev_major</param>
/// <param name="RdevMinor">块设备或字符设备自身次设备号 stx_rdev_minor</param>
internal readonly record struct BlockNodeStatxInfo(
    ushort Mode,
    uint Nlink,
    uint Uid,
    uint Gid,
    ulong Inode,
    ulong SizeBytes,
    uint DevMajor,
    uint DevMinor,
    uint RdevMajor,
    uint RdevMinor)
{
    /// <summary>
    /// 获取当前节点是否为 Linux 块设备类型 S_IFBLK
    /// </summary>
    public bool IsBlockDevice => (Mode & 0xf000) == 0x6000;

    /// <summary>
    /// 获取当前节点是否为普通文件类型 S_IFREG
    /// </summary>
    public bool IsRegularFile => (Mode & 0xf000) == 0x8000;

    /// <summary>
    /// 获取当前节点是否为目录类型 S_IFDIR
    /// </summary>
    public bool IsDirectory => (Mode & 0xf000) == 0x4000;

    /// <summary>
    /// 获取当前节点是否为符号链接类型 S_IFLNK
    /// </summary>
    public bool IsSymlink => (Mode & 0xf000) == 0xa000;
}

/// <summary>
/// 表示通过 Linux statvfs 系统调用获取的挂载点空间与 Inode 精确指标
/// </summary>
/// <param name="TotalBytes">文件系统总字节容量</param>
/// <param name="RootFreeBytes">含 root 保留块的总空闲字节数</param>
/// <param name="AvailableBytes">非特权用户实际剩余可用字节数</param>
/// <param name="UsedBytes">已占用字节容量</param>
/// <param name="TotalInodes">总 Inode 数量</param>
/// <param name="FreeInodes">剩余可用 Inode 数量</param>
/// <param name="IsReadOnly">内核挂载标志是否包含 ST_RDONLY</param>
internal readonly record struct PosixMountSpaceInfo(
    long TotalBytes,
    long RootFreeBytes,
    long AvailableBytes,
    long UsedBytes,
    long TotalInodes,
    long FreeInodes,
    bool IsReadOnly);

/// <summary>
/// 封装 Linux 块设备几何 ioctl, diskseq 查询, Loop 后端查询, statvfs, tmpfs 校验, flock 与 fsync 原生系统调用
/// </summary>
internal static class LinuxBlockDeviceInterop
{
    /// <summary>
    /// 定义 Linux tmpfs 内存文件系统幻数常量 TMPFS_MAGIC
    /// </summary>
    public const long TmpFsMagic = 0x01021994L;

    /// <summary>
    /// 定义只读打开标志 O_RDONLY
    /// </summary>
    public const int OpenReadOnly = 0;

    /// <summary>
    /// 定义读写打开标志 O_RDWR
    /// </summary>
    public const int OpenReadWrite = 2;

    /// <summary>
    /// 定义创建文件标志 O_CREAT
    /// </summary>
    public const int OpenCreate = 0x40;

    /// <summary>
    /// 定义独占创建或块设备独占打开标志 O_EXCL
    /// </summary>
    public const int OpenExclusive = 0x80;

    /// <summary>
    /// 定义非阻塞打开标志 O_NONBLOCK
    /// </summary>
    public const int OpenNonBlock = 0x800;

    /// <summary>
    /// 定义子进程执行时自动关闭描述符标志 O_CLOEXEC
    /// </summary>
    public const int OpenCloseOnExec = 0x80000;

    /// <summary>
    /// 定义目录打开断言标志 O_DIRECTORY
    /// </summary>
    public static int OpenDirectory => RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? 0x4000 : 0x10000;

    /// <summary>
    /// 定义禁止跟随符号链接标志 O_NOFOLLOW
    /// </summary>
    public static int OpenNoFollow => RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? 0x8000 : 0x20000;

    /// <summary>
    /// 定义读取块设备逻辑扇区字节大小的 ioctl 命令码 BLKSSZGET
    /// </summary>
    public const ulong IoctlBlkSszGet = 0x1268UL;

    /// <summary>
    /// 定义读取块设备物理扇区字节大小的 ioctl 命令码 BLKPBSZGET
    /// </summary>
    public const ulong IoctlBlkPbszGet = 0x127BUL;

    /// <summary>
    /// 定义读取块设备 64 位精确字节容量的 ioctl 命令码 BLKGETSIZE64
    /// </summary>
    public const ulong IoctlBlkGetSize64 = 0x80081272UL;

    /// <summary>
    /// 定义读取内核单调递增块设备实例序号的 ioctl 命令码 BLKGETDISKSEQ
    /// </summary>
    public const ulong IoctlBlkGetDiskSeq = 0x80081280UL;

    /// <summary>
    /// 定义读取 Loop 虚拟块设备后端文件与设备号的 ioctl 命令码 LOOP_GET_STATUS64
    /// </summary>
    public const ulong IoctlLoopGetStatus64 = 0x4C05UL;

    /// <summary>
    /// 定义排他加锁与非阻塞组合标志 LOCK_EX | LOCK_NB
    /// </summary>
    private const int FlockExclusiveNonBlocking = 2 | 4;

    /// <summary>
    /// 定义释放文件锁标志 LOCK_UN
    /// </summary>
    private const int FlockUnlock = 8;

    /// <summary>
    /// 定义当前工作目录常量 AT_FDCWD
    /// </summary>
    private const int AtFdCwd = -100;

    /// <summary>
    /// 定义不跟随符号链接的 statx 标志 AT_SYMLINK_NOFOLLOW
    /// </summary>
    private const int AtSymlinkNofollow = 0x100;

    /// <summary>
    /// 定义对已打开文件描述符自身执行 statx 的标志 AT_EMPTY_PATH
    /// </summary>
    private const int AtEmptyPath = 0x1000;

    /// <summary>
    /// 定义请求基础 statx 元数据字段的掩码 STATX_BASIC_STATS
    /// </summary>
    private const uint StatxBasicStats = 0x000007ffU;

    /// <summary>
    /// 定义 statvfs 只读挂载标志位 ST_RDONLY
    /// </summary>
    private const ulong StatvfsReadOnlyBit = 1UL;

    /// <summary>
    /// 以不跟随符号链接且带 O_CLOEXEC 的安全方式打开块设备或目录文件描述符
    /// </summary>
    /// <param name="path">规范化绝对路径</param>
    /// <param name="extraFlags">附加打开标志如 OpenNonBlock 或 OpenDirectory</param>
    /// <param name="handle">成功时输出的安全文件句柄</param>
    /// <param name="errno">失败时输出的内核 errno</param>
    /// <returns>成功打开时返回 true, 否则返回 false</returns>
    public static bool TryOpenNoFollow(string path, int extraFlags, out SafeFileHandle? handle, out int errno)
    {
        handle = null;
        errno = 0;
        if (!OperatingSystem.IsLinux() || string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            var flags = OpenCloseOnExec | OpenNoFollow | extraFlags;
            var fd = NativeOpenAt(AtFdCwd, path, flags, 0);
            if (fd < 0)
            {
                errno = Marshal.GetLastPInvokeError();
                return false;
            }

            handle = new SafeFileHandle(fd, ownsHandle: true);
            return true;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
    }

    /// <summary>
    /// 在已固定的目录描述符下以 O_CREAT | O_EXCL | O_NOFOLLOW 独占创建受保护普通文件
    /// </summary>
    /// <param name="dirFd">已打开并验证的父目录文件描述符</param>
    /// <param name="fileName">不含斜杠的单段文件名</param>
    /// <param name="unixMode">九位权限模式如 0600 或 0644</param>
    /// <param name="handle">成功时输出的可写文件句柄</param>
    /// <param name="errno">失败时输出的内核 errno</param>
    /// <returns>创建成功返回 true, 否则返回 false</returns>
    public static bool TryCreateExclusiveInDirectory(
        SafeFileHandle dirFd,
        string fileName,
        int unixMode,
        out SafeFileHandle? handle,
        out int errno)
    {
        handle = null;
        errno = 0;
        if (!OperatingSystem.IsLinux()
            || dirFd.IsInvalid
            || string.IsNullOrWhiteSpace(fileName)
            || fileName.Contains('/', StringComparison.Ordinal)
            || fileName is "." or "..")
        {
            return false;
        }

        try
        {
            var flags = OpenReadWrite | OpenCreate | OpenExclusive | OpenCloseOnExec | OpenNoFollow;
            var fd = NativeOpenAt(dirFd.DangerousGetHandle().ToInt32(), fileName, flags, (uint)(unixMode & 0x1ff));
            if (fd < 0)
            {
                errno = Marshal.GetLastPInvokeError();
                return false;
            }

            handle = new SafeFileHandle(fd, ownsHandle: true);
            return true;
        }
        finally
        {
            GC.KeepAlive(dirFd);
        }
    }

    /// <summary>
    /// 对指定路径执行 Linux statx 查询以获取主次设备号, Inode, 链接数与类型位
    /// </summary>
    /// <param name="path">目标绝对路径</param>
    /// <param name="followSymlinks">是否跟随符号链接</param>
    /// <param name="info">成功时输出的状态结构</param>
    /// <returns>成功获取返回 true, 否则返回 false</returns>
    public static bool TryStatxPath(string path, bool followSymlinks, out BlockNodeStatxInfo info)
    {
        info = default;
        if (!OperatingSystem.IsLinux() || string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            var flags = followSymlinks ? 0 : AtSymlinkNofollow;
            if (NativeStatx(AtFdCwd, path, flags, StatxBasicStats, out var raw) != 0)
            {
                return false;
            }

            info = ToStatxInfo(in raw);
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>
    /// 对已打开的文件描述符自身执行 AT_EMPTY_PATH statx 查询以彻底避免路径重解析竞态
    /// </summary>
    /// <param name="handle">已打开的文件或块设备句柄</param>
    /// <param name="info">成功时输出的状态结构</param>
    /// <returns>成功获取返回 true, 否则返回 false</returns>
    public static bool TryStatxHandle(SafeFileHandle handle, out BlockNodeStatxInfo info)
    {
        info = default;
        if (!OperatingSystem.IsLinux() || handle.IsInvalid)
        {
            return false;
        }

        try
        {
            var rc = NativeStatx(handle.DangerousGetHandle().ToInt32(), string.Empty, AtEmptyPath, StatxBasicStats, out var raw);
            if (rc != 0)
            {
                return false;
            }

            info = ToStatxInfo(in raw);
            return true;
        }
        finally
        {
            GC.KeepAlive(handle);
        }
    }

    /// <summary>
    /// 通过已打开的块设备文件描述符读取 64 位精确字节容量, 逻辑扇区, 物理扇区与内核 diskseq
    /// </summary>
    /// <param name="handle">已验证为块设备的文件句柄</param>
    /// <param name="sizeBytes">输出精确字节容量</param>
    /// <param name="logicalSectorBytes">输出逻辑扇区字节大小</param>
    /// <param name="physicalSectorBytes">输出物理扇区字节大小</param>
    /// <param name="diskSequence">输出内核 diskseq, 分区节点若内核未直接返回则为 0</param>
    /// <returns>容量与扇区读取成功时返回 true</returns>
    public static bool TryQueryBlockDeviceGeometry(
        SafeFileHandle handle,
        out long sizeBytes,
        out int logicalSectorBytes,
        out int physicalSectorBytes,
        out ulong diskSequence)
    {
        sizeBytes = 0;
        logicalSectorBytes = 512;
        physicalSectorBytes = 512;
        diskSequence = 0;
        if (!OperatingSystem.IsLinux() || handle.IsInvalid)
        {
            return false;
        }

        try
        {
            var fd = handle.DangerousGetHandle().ToInt32();
            if (NativeIoctlUInt64(fd, IoctlBlkGetSize64, out var rawSize) != 0 || rawSize > long.MaxValue)
            {
                return false;
            }

            sizeBytes = (long)rawSize;
            if (NativeIoctlInt32(fd, IoctlBlkSszGet, out var lsz) == 0 && lsz >= 512)
            {
                logicalSectorBytes = lsz;
            }

            if (NativeIoctlUInt32(fd, IoctlBlkPbszGet, out var psz) == 0 && psz >= (uint)logicalSectorBytes && psz <= int.MaxValue)
            {
                physicalSectorBytes = (int)psz;
            }
            else
            {
                physicalSectorBytes = logicalSectorBytes;
            }

            if (NativeIoctlUInt64(fd, IoctlBlkGetDiskSeq, out var seq) == 0)
            {
                diskSequence = seq;
            }

            return true;
        }
        finally
        {
            GC.KeepAlive(handle);
        }
    }

    /// <summary>
    /// 通过 LOOP_GET_STATUS64 查询 Loop 设备的后端文件所在块设备主次号与 Inode
    /// </summary>
    /// <param name="loopDevicePath">Loop 设备路径如 /dev/loop0</param>
    /// <param name="backingMajor">输出后端文件所在主设备号</param>
    /// <param name="backingMinor">输出后端文件所在次设备号</param>
    /// <param name="backingInode">输出后端文件 Inode</param>
    /// <returns>Loop 设备已绑定后端文件时返回 true</returns>
    public static unsafe bool TryGetLoopBackingDevice(
        string loopDevicePath,
        out uint backingMajor,
        out uint backingMinor,
        out ulong backingInode)
    {
        backingMajor = 0;
        backingMinor = 0;
        backingInode = 0;
        if (!TryOpenNoFollow(loopDevicePath, OpenReadOnly | OpenNonBlock, out var handle, out _) || handle is null)
        {
            return false;
        }

        using (handle)
        {
            Span<byte> buffer = stackalloc byte[232];
            buffer.Clear();
            int rc;
            fixed (byte* ptr = buffer)
            {
                rc = NativeIoctlPointer(handle.DangerousGetHandle().ToInt32(), IoctlLoopGetStatus64, (IntPtr)ptr);
            }

            if (rc != 0)
            {
                return false;
            }

            var loDevice = BitConverter.ToUInt64(buffer[..8]);
            var loInode = BitConverter.ToUInt64(buffer.Slice(8, 8));
            if (loDevice == 0 && loInode == 0)
            {
                return false;
            }

            DecodeLinuxDevT(loDevice, out backingMajor, out backingMinor);
            backingInode = loInode;
            return true;
        }
    }

    /// <summary>
    /// 调用 libc statvfs 精确读取挂载目录的字节总容量, 用户可用剩余容量与 Inode 使用量
    /// </summary>
    /// <param name="mountPoint">已挂载的目录路径</param>
    /// <param name="space">成功时输出的空间快照</param>
    /// <returns>成功获取且总块数大于 0 时返回 true</returns>
    public static bool TryGetMountSpace(string mountPoint, out PosixMountSpaceInfo space)
    {
        space = default;
        if (string.IsNullOrWhiteSpace(mountPoint))
        {
            return false;
        }

        if (OperatingSystem.IsLinux())
        {
            try
            {
                if (NativeStatVfs(mountPoint, out var raw) == 0 && raw.Blocks > 0)
                {
                    var unit = raw.FrSize > 0 ? raw.FrSize : raw.BSize;
                    if (unit > 0)
                    {
                        var total = SaturatingMultiply(raw.Blocks, unit);
                        var rootFree = SaturatingMultiply(raw.BFree, unit);
                        var avail = SaturatingMultiply(raw.BAvail, unit);
                        var used = total > rootFree ? total - rootFree : 0L;
                        var totalInodes = raw.Files <= (ulong)long.MaxValue ? (long)raw.Files : long.MaxValue;
                        var freeInodes = raw.FAvail <= (ulong)long.MaxValue ? (long)raw.FAvail : long.MaxValue;
                        var isRo = (raw.Flag & StatvfsReadOnlyBit) != 0;
                        space = new PosixMountSpaceInfo(total, rootFree, avail, used, totalInodes, freeInodes, isRo);
                        return true;
                    }
                }
            }
            catch (DllNotFoundException)
            {
            }
        }

        try
        {
            var drive = new DriveInfo(mountPoint);
            if (!drive.IsReady || drive.TotalSize <= 0)
            {
                return false;
            }

            var total = drive.TotalSize;
            var rootFree = Math.Clamp(drive.TotalFreeSpace, 0L, total);
            var avail = Math.Clamp(drive.AvailableFreeSpace, 0L, total);
            var used = Math.Max(0L, total - rootFree);
            space = new PosixMountSpaceInfo(total, rootFree, avail, used, 0L, 0L, false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>
    /// 调用 Linux statfs 核验指定敏感临时目录是否确实挂载于内存 tmpfs 文件系统之上
    /// </summary>
    /// <param name="path">待核验的已存在目录路径</param>
    /// <returns>确认底层文件系统魔数等于 TMPFS_MAGIC 时返回 true</returns>
    public static unsafe bool IsTmpFsPath(string path)
    {
        if (!OperatingSystem.IsLinux() || string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        Span<byte> statfsBuffer = stackalloc byte[128];
        statfsBuffer.Clear();
        fixed (byte* ptr = statfsBuffer)
        {
            if (NativeStatFs(path, (IntPtr)ptr) != 0)
            {
                return false;
            }
        }

        var magic = BitConverter.ToInt64(statfsBuffer[..8]);
        return magic == TmpFsMagic;
    }

    /// <summary>
    /// 对已打开的锁文件句柄申请非阻塞排他 flock 锁
    /// </summary>
    /// <param name="lockHandle">锁文件安全句柄</param>
    /// <returns>获得排他锁返回 true, 已被其他进程持有时返回 false</returns>
    public static bool TryAcquireExclusiveFlock(SafeFileHandle lockHandle)
    {
        if (!OperatingSystem.IsLinux() || lockHandle.IsInvalid)
        {
            return !lockHandle.IsInvalid;
        }

        try
        {
            return NativeFlock(lockHandle.DangerousGetHandle().ToInt32(), FlockExclusiveNonBlocking) == 0;
        }
        finally
        {
            GC.KeepAlive(lockHandle);
        }
    }

    /// <summary>
    /// 释放已持有的 flock 文件锁
    /// </summary>
    /// <param name="lockHandle">锁文件安全句柄</param>
    public static void ReleaseFlock(SafeFileHandle lockHandle)
    {
        if (!OperatingSystem.IsLinux() || lockHandle.IsInvalid)
        {
            return;
        }

        try
        {
            _ = NativeFlock(lockHandle.DangerousGetHandle().ToInt32(), FlockUnlock);
        }
        finally
        {
            GC.KeepAlive(lockHandle);
        }
    }

    /// <summary>
    /// 调用 POSIX fsync 将文件或目录描述符的数据与元数据刷入持久存储介质
    /// </summary>
    /// <param name="handle">已打开的文件或父目录句柄</param>
    /// <returns>落盘成功返回 true</returns>
    public static bool TryFsync(SafeFileHandle handle)
    {
        if (!OperatingSystem.IsLinux() || handle.IsInvalid)
        {
            return !handle.IsInvalid;
        }

        try
        {
            return NativeFsync(handle.DangerousGetHandle().ToInt32()) == 0;
        }
        finally
        {
            GC.KeepAlive(handle);
        }
    }

    /// <summary>
    /// 在同文件系统内调用 POSIX rename 原子替换目标配置文件
    /// </summary>
    /// <param name="tempPath">已 fsync 的同目录临时文件路径</param>
    /// <param name="destinationPath">目标配置文件路径</param>
    /// <param name="errno">失败时输出的 errno</param>
    /// <returns>原子替换成功返回 true</returns>
    public static bool TryAtomicRename(string tempPath, string destinationPath, out int errno)
    {
        errno = 0;
        if (!OperatingSystem.IsLinux())
        {
            try
            {
                File.Move(tempPath, destinationPath, overwrite: true);
                return true;
            }
            catch (IOException)
            {
                errno = 5;
                return false;
            }
        }

        if (NativeRename(tempPath, destinationPath) == 0)
        {
            return true;
        }

        errno = Marshal.GetLastPInvokeError();
        return false;
    }

    /// <summary>
    /// 按 Linux glibc dev_t 64 位编码规范解出主设备号与次设备号
    /// </summary>
    /// <param name="dev">64 位 dev_t 数值</param>
    /// <param name="major">输出主设备号</param>
    /// <param name="minor">输出次设备号</param>
    public static void DecodeLinuxDevT(ulong dev, out uint major, out uint minor)
    {
        major = (uint)(((dev >> 8) & 0xfffUL) | ((dev >> 32) & ~0xfffUL));
        minor = (uint)((dev & 0xffUL) | ((dev >> 12) & ~0xffUL));
    }

    /// <summary>
    /// 执行无符号 64 位乘法并在超出有符号 64 位上限时饱和截断防止算术溢出
    /// </summary>
    /// <param name="blocks">块计数</param>
    /// <param name="blockSize">单块字节数</param>
    /// <returns>非负有符号 64 位字节总数</returns>
    private static long SaturatingMultiply(ulong blocks, ulong blockSize)
    {
        if (blocks == 0 || blockSize == 0)
        {
            return 0L;
        }

        var product = (UInt128)blocks * blockSize;
        return product > (ulong)long.MaxValue ? long.MaxValue : (long)product;
    }

    /// <summary>
    /// 将底层原生 statx 结构体转换为托管只读值类型
    /// </summary>
    /// <param name="raw">内核填充的原生 statx 结构</param>
    /// <returns>托管扩展状态结构</returns>
    private static BlockNodeStatxInfo ToStatxInfo(in StatxNative raw) =>
        new(
            raw.StxMode,
            raw.StxNlink,
            raw.StxUid,
            raw.StxGid,
            raw.StxIno,
            raw.StxSize,
            raw.StxDevMajor,
            raw.StxDevMinor,
            raw.StxRdevMajor,
            raw.StxRdevMinor);

    /// <summary>
    /// 调用 libc openat 打开或创建指定节点
    /// </summary>
    /// <param name="dirFd">目录描述符或 AT_FDCWD</param>
    /// <param name="path">路径字符串</param>
    /// <param name="flags">打开标志位</param>
    /// <param name="mode">创建文件时的权限位</param>
    /// <returns>非负描述符或 -1</returns>
    [DllImport("libc.so.6", EntryPoint = "openat", SetLastError = true, ExactSpelling = true)]
    private static extern int NativeOpenAt(
        int dirFd,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        int flags,
        uint mode);

    /// <summary>
    /// 调用 libc statx 读取文件或块设备详细元数据
    /// </summary>
    /// <param name="dirFd">目录描述符或 AT_FDCWD</param>
    /// <param name="pathname">路径字符串</param>
    /// <param name="flags">查询标志位</param>
    /// <param name="mask">请求字段掩码</param>
    /// <param name="statxBuf">输出原生结构体</param>
    /// <returns>成功返回 0, 失败返回 -1</returns>
    [DllImport("libc.so.6", EntryPoint = "statx", SetLastError = true, ExactSpelling = true)]
    private static extern int NativeStatx(
        int dirFd,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string pathname,
        int flags,
        uint mask,
        out StatxNative statxBuf);

    /// <summary>
    /// 调用 libc statvfs 查询已挂载文件系统的块容量与 Inode 指标
    /// </summary>
    /// <param name="path">挂载路径</param>
    /// <param name="buf">输出 112 字节 statvfs 结构体</param>
    /// <returns>成功返回 0, 失败返回 -1</returns>
    [DllImport("libc.so.6", EntryPoint = "statvfs", SetLastError = true, ExactSpelling = true)]
    private static extern int NativeStatVfs(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        out StatVfsNative buf);

    /// <summary>
    /// 调用 libc statfs 查询挂载点文件系统魔数如 TMPFS_MAGIC
    /// </summary>
    /// <param name="path">目标路径</param>
    /// <param name="buf">指向至少 120 字节缓冲区的指针</param>
    /// <returns>成功返回 0, 失败返回 -1</returns>
    [DllImport("libc.so.6", EntryPoint = "statfs", SetLastError = true, ExactSpelling = true)]
    private static extern int NativeStatFs(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string path,
        IntPtr buf);

    /// <summary>
    /// 调用输出 64 位无符号整数的 Linux ioctl
    /// </summary>
    /// <param name="fd">块设备文件描述符</param>
    /// <param name="request">ioctl 请求编号</param>
    /// <param name="value">输出 64 位无符号整数</param>
    /// <returns>成功返回 0, 失败返回 -1</returns>
    [DllImport("libc.so.6", EntryPoint = "ioctl", SetLastError = true, ExactSpelling = true)]
    private static extern int NativeIoctlUInt64(int fd, ulong request, out ulong value);

    /// <summary>
    /// 调用输出 32 位有符号整数的 Linux ioctl
    /// </summary>
    /// <param name="fd">块设备文件描述符</param>
    /// <param name="request">ioctl 请求编号</param>
    /// <param name="value">输出 32 位有符号整数</param>
    /// <returns>成功返回 0, 失败返回 -1</returns>
    [DllImport("libc.so.6", EntryPoint = "ioctl", SetLastError = true, ExactSpelling = true)]
    private static extern int NativeIoctlInt32(int fd, ulong request, out int value);

    /// <summary>
    /// 调用输出 32 位无符号整数的 Linux ioctl
    /// </summary>
    /// <param name="fd">块设备文件描述符</param>
    /// <param name="request">ioctl 请求编号</param>
    /// <param name="value">输出 32 位无符号整数</param>
    /// <returns>成功返回 0, 失败返回 -1</returns>
    [DllImport("libc.so.6", EntryPoint = "ioctl", SetLastError = true, ExactSpelling = true)]
    private static extern int NativeIoctlUInt32(int fd, ulong request, out uint value);

    /// <summary>
    /// 调用传入缓冲区指针的通用 Linux ioctl
    /// </summary>
    /// <param name="fd">设备文件描述符</param>
    /// <param name="request">ioctl 请求编号</param>
    /// <param name="argp">结构缓冲区指针</param>
    /// <returns>内核状态码</returns>
    [DllImport("libc.so.6", EntryPoint = "ioctl", SetLastError = true, ExactSpelling = true)]
    internal static extern int NativeIoctlPointer(int fd, ulong request, IntPtr argp);

    /// <summary>
    /// 调用 libc flock 执行跨进程文件描述符协作锁操作
    /// </summary>
    /// <param name="fd">锁文件描述符</param>
    /// <param name="operation">锁操作标志</param>
    /// <returns>成功返回 0, 失败返回 -1</returns>
    [DllImport("libc.so.6", EntryPoint = "flock", SetLastError = true, ExactSpelling = true)]
    private static extern int NativeFlock(int fd, int operation);

    /// <summary>
    /// 调用 libc fsync 将描述符缓冲强制刷盘
    /// </summary>
    /// <param name="fd">文件或目录描述符</param>
    /// <returns>成功返回 0, 失败返回 -1</returns>
    [DllImport("libc.so.6", EntryPoint = "fsync", SetLastError = true, ExactSpelling = true)]
    private static extern int NativeFsync(int fd);

    /// <summary>
    /// 调用 libc rename 在同一挂载点内原子重命名文件
    /// </summary>
    /// <param name="oldPath">源文件路径</param>
    /// <param name="newPath">目标文件路径</param>
    /// <returns>成功返回 0, 失败返回 -1</returns>
    [DllImport("libc.so.6", EntryPoint = "rename", SetLastError = true, ExactSpelling = true)]
    private static extern int NativeRename(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string oldPath,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string newPath);

    /// <summary>
    /// 对应 Linux 64 位 ABI 112 字节 struct statvfs 布局
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct StatVfsNative
    {
        /// <summary>
        /// 文件系统块字节大小 f_bsize
        /// </summary>
        public ulong BSize;

        /// <summary>
        /// 基础片段字节大小 f_frsize
        /// </summary>
        public ulong FrSize;

        /// <summary>
        /// 以 f_frsize 为单位的总数据块数 f_blocks
        /// </summary>
        public ulong Blocks;

        /// <summary>
        /// 总空闲数据块数 f_bfree
        /// </summary>
        public ulong BFree;

        /// <summary>
        /// 非特权用户可用空闲数据块数 f_bavail
        /// </summary>
        public ulong BAvail;

        /// <summary>
        /// 总 Inode 数量 f_files
        /// </summary>
        public ulong Files;

        /// <summary>
        /// 总空闲 Inode 数量 f_ffree
        /// </summary>
        public ulong FFree;

        /// <summary>
        /// 非特权用户可用空闲 Inode 数量 f_favail
        /// </summary>
        public ulong FAvail;

        /// <summary>
        /// 文件系统标识 f_fsid
        /// </summary>
        public ulong FsId;

        /// <summary>
        /// 挂载选项标志位 f_flag
        /// </summary>
        public ulong Flag;

        /// <summary>
        /// 最大文件名长度 f_namemax
        /// </summary>
        public ulong NameMax;

        /// <summary>
        /// 尾部保留字 0
        /// </summary>
        public int Spare0;

        /// <summary>
        /// 尾部保留字 1
        /// </summary>
        public int Spare1;

        /// <summary>
        /// 尾部保留字 2
        /// </summary>
        public int Spare2;

        /// <summary>
        /// 尾部保留字 3
        /// </summary>
        public int Spare3;

        /// <summary>
        /// 尾部保留字 4
        /// </summary>
        public int Spare4;

        /// <summary>
        /// 尾部保留字 5
        /// </summary>
        public int Spare5;
    }

    /// <summary>
    /// 对应 Linux 内核 256 字节 struct statx 结构体布局
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct StatxNative
    {
        /// <summary>
        /// 已填充有效字段位掩码
        /// </summary>
        public uint StxMask;

        /// <summary>
        /// 文件系统最优 I/O 块大小
        /// </summary>
        public uint StxBlksize;

        /// <summary>
        /// 扩展文件属性标志
        /// </summary>
        public ulong StxAttributes;

        /// <summary>
        /// 指向当前块设备节点的硬链接总数
        /// </summary>
        public uint StxNlink;

        /// <summary>
        /// 所有者 UID
        /// </summary>
        public uint StxUid;

        /// <summary>
        /// 所属组 GID
        /// </summary>
        public uint StxGid;

        /// <summary>
        /// 文件类型与九位权限模式
        /// </summary>
        public ushort StxMode;

        /// <summary>
        /// 对齐填充字段
        /// </summary>
        private ushort _spare0;

        /// <summary>
        /// Inode 编号
        /// </summary>
        public ulong StxIno;

        /// <summary>
        /// 由系统文件状态结构返回的字节长度
        /// </summary>
        public ulong StxSize;

        /// <summary>
        /// 已分配 512B 块数量
        /// </summary>
        public ulong StxBlocks;

        /// <summary>
        /// 支持的属性掩码
        /// </summary>
        public ulong StxAttributesMask;

        /// <summary>
        /// 最近访问时间秒与纳秒
        /// </summary>
        private fixed byte _atime[16];

        /// <summary>
        /// 创建时间秒与纳秒
        /// </summary>
        private fixed byte _btime[16];

        /// <summary>
        /// 状态更改时间秒与纳秒
        /// </summary>
        private fixed byte _ctime[16];

        /// <summary>
        /// 内容修改时间秒与纳秒
        /// </summary>
        private fixed byte _mtime[16];

        /// <summary>
        /// 特殊设备自身主设备号
        /// </summary>
        public uint StxRdevMajor;

        /// <summary>
        /// 特殊设备自身次设备号
        /// </summary>
        public uint StxRdevMinor;

        /// <summary>
        /// 所在文件系统主设备号
        /// </summary>
        public uint StxDevMajor;

        /// <summary>
        /// 所在文件系统次设备号
        /// </summary>
        public uint StxDevMinor;

        /// <summary>
        /// 挂载标识与尾部保留区
        /// </summary>
        private fixed ulong _tailSpare[14];
    }
}
