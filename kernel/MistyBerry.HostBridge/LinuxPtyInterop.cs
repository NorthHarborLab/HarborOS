using System.Runtime.InteropServices;
using System.Text;

namespace MistyBerry.HostBridge;

/// <summary>
/// 表示已分配并解锁的 Linux 伪终端主端文件描述符与从端设备节点路径
/// </summary>
/// <param name="MasterFd">伪终端主端文件描述符</param>
/// <param name="SlavePath">伪终端从端设备路径如 /dev/pts/3</param>
internal readonly record struct AllocatedLinuxPty(int MasterFd, string SlavePath);

/// <summary>
/// 封装 Linux libc.so.6 的伪终端分配, 窗口尺寸 ioctl, 会话控制终端绑定, 身份切换与进程组信号
/// </summary>
internal static class LinuxPtyInterop
{
    /// <summary>
    /// 定义读写打开标志 O_RDWR
    /// </summary>
    public const int OpenReadWrite = 0x0002;

    /// <summary>
    /// 定义不自动成为控制终端的打开标志 O_NOCTTY
    /// </summary>
    public const int OpenNoControllingTty = 0x0100;

    /// <summary>
    /// 定义 execve 时自动关闭描述符的标志 O_CLOEXEC
    /// </summary>
    public const int OpenCloseOnExec = 0x80000;

    /// <summary>
    /// 定义读取终端窗口行列尺寸的 ioctl 请求号 TIOCGWINSZ
    /// </summary>
    private const ulong IoctlTiocgwinsz = 0x5413UL;

    /// <summary>
    /// 定义动态调整终端窗口行列尺寸并触发 SIGWINCH 的 ioctl 请求号 TIOCSWINSZ
    /// </summary>
    private const ulong IoctlTiocswinsz = 0x5414UL;

    /// <summary>
    /// 定义将当前终端设为会话控制终端的 ioctl 请求号 TIOCSCTTY
    /// </summary>
    private const ulong IoctlTiocsctty = 0x540EUL;

    /// <summary>
    /// 定义 Linux 内核读伪终端主端在从端全部关闭后返回的输入输出错误码 EIO
    /// </summary>
    public const int ErrnoEio = 5;

    /// <summary>
    /// 定义系统调用被信号中断的错误码 EINTR
    /// </summary>
    public const int ErrnoEintr = 4;

    /// <summary>
    /// 定义匿名内存文件描述符 execve 自动关闭标志 MFD_CLOEXEC
    /// </summary>
    private const uint MemFdCloseOnExec = 0x0001U;

    /// <summary>
    /// 定义终端本地回显控制位 ECHO
    /// </summary>
    private const uint TermiosEchoBit = 0x0008U;

    /// <summary>
    /// 定义进程可访问 /proc/pid/fd 属性控制项 PR_SET_DUMPABLE
    /// </summary>
    private const int PrSetDumpable = 4;

    /// <summary>
    /// 分配并初始化一对全新的 Linux 伪终端主端描述符与从端路径并写入初始行列尺寸
    /// </summary>
    /// <param name="cols">初始终端列宽</param>
    /// <param name="rows">初始终端行数</param>
    /// <returns>包含主端描述符与从端路径的结构</returns>
    public static unsafe AllocatedLinuxPty OpenMasterPty(int cols, int rows)
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException("POSIX pseudo-terminal allocation is only supported on Linux");
        }

        var masterFd = NativePosixOpenPt(OpenReadWrite | OpenNoControllingTty | OpenCloseOnExec);
        if (masterFd < 0)
        {
            var errno = Marshal.GetLastPInvokeError();
            throw new HostBridgeException(500, "pty_openpt_failed", $"posix_openpt failed with errno {errno}");
        }

        try
        {
            if (NativeGrantPt(masterFd) != 0)
            {
                var errno = Marshal.GetLastPInvokeError();
                throw new HostBridgeException(500, "pty_grantpt_failed", $"grantpt failed with errno {errno}");
            }

            if (NativeUnlockPt(masterFd) != 0)
            {
                var errno = Marshal.GetLastPInvokeError();
                throw new HostBridgeException(500, "pty_unlockpt_failed", $"unlockpt failed with errno {errno}");
            }

            Span<byte> nameBuffer = stackalloc byte[256];
            int ptsRc;
            fixed (byte* ptr = nameBuffer)
            {
                ptsRc = NativePtsNameR(masterFd, ptr, (nuint)nameBuffer.Length);
            }

            if (ptsRc != 0)
            {
                throw new HostBridgeException(500, "pty_ptsname_failed", $"ptsname_r failed with code {ptsRc}");
            }

            var nulIndex = nameBuffer.IndexOf((byte)0);
            var slavePath = Encoding.UTF8.GetString(nulIndex >= 0 ? nameBuffer[..nulIndex] : nameBuffer);
            if (string.IsNullOrWhiteSpace(slavePath))
            {
                throw new HostBridgeException(500, "pty_ptsname_empty", "ptsname_r returned an empty slave device path");
            }

            SetWindowSize(masterFd, cols, rows);
            return new AllocatedLinuxPty(masterFd, slavePath);
        }
        catch
        {
            _ = NativeClose(masterFd);
            throw;
        }
    }

    /// <summary>
    /// 通过 TIOCSWINSZ 动态设置伪终端窗口行列尺寸以触发前台进程组 SIGWINCH 信号
    /// </summary>
    /// <param name="fd">伪终端主端或从端文件描述符</param>
    /// <param name="cols">目标列数, 自动约束在 10 至 1000 之间</param>
    /// <param name="rows">目标行数, 自动约束在 2 至 500 之间</param>
    public static void SetWindowSize(int fd, int cols, int rows)
    {
        if (!OperatingSystem.IsLinux() || fd < 0)
        {
            return;
        }

        var clampedCols = (ushort)Math.Clamp(cols <= 0 ? 120 : cols, 10, 1000);
        var clampedRows = (ushort)Math.Clamp(rows <= 0 ? 32 : rows, 2, 500);
        var winSize = new WinSizeNative
        {
            WsRow = clampedRows,
            WsCol = clampedCols,
            WsXPixel = 0,
            WsYPixel = 0,
        };

        if (NativeIoctlWinSize(fd, IoctlTiocswinsz, ref winSize) != 0)
        {
            var errno = Marshal.GetLastPInvokeError();
            throw new HostBridgeException(500, "pty_resize_failed", $"ioctl(TIOCSWINSZ) failed with errno {errno}");
        }
    }

    /// <summary>
    /// 通过 TIOCGWINSZ 读取伪终端当前生效的行列尺寸
    /// </summary>
    /// <param name="fd">伪终端主端或从端文件描述符</param>
    /// <param name="cols">输出列宽</param>
    /// <param name="rows">输出行数</param>
    /// <returns>读取成功时返回 true, 否则返回 false</returns>
    public static bool TryGetWindowSize(int fd, out int cols, out int rows)
    {
        cols = 0;
        rows = 0;
        if (!OperatingSystem.IsLinux() || fd < 0)
        {
            return false;
        }

        var winSize = default(WinSizeNative);
        if (NativeIoctlWinSize(fd, IoctlTiocgwinsz, ref winSize) != 0)
        {
            return false;
        }

        cols = winSize.WsCol;
        rows = winSize.WsRow;
        return true;
    }

    /// <summary>
    /// 在工作子进程中脱离原控制终端建立新会话并将指定伪终端从端绑定为标准输入, 输出, 错误及控制终端
    /// </summary>
    /// <param name="slavePath">从端设备路径如 /dev/pts/N</param>
    public static void AttachCurrentProcessToSlaveControllingTty(string slavePath)
    {
        if (NativeSetSid() < 0)
        {
            throw new IOException("无法建立终端会话");
        }

        var slaveFd = NativeOpen(slavePath, OpenReadWrite, 0);
        if (slaveFd < 0)
        {
            var errno = Marshal.GetLastPInvokeError();
            throw new HostBridgeException(500, "pty_slave_open_failed", $"open({slavePath}) failed with errno {errno}");
        }

        try
        {
            if (NativeIoctlInt(slaveFd, IoctlTiocsctty, 0) != 0)
            {
                var errno = Marshal.GetLastPInvokeError();
                throw new HostBridgeException(500, "pty_tiocsctty_failed", $"ioctl(TIOCSCTTY) failed with errno {errno}");
            }

            if (NativeDup2(slaveFd, 0) < 0 || NativeDup2(slaveFd, 1) < 0 || NativeDup2(slaveFd, 2) < 0)
            {
                var errno = Marshal.GetLastPInvokeError();
                throw new HostBridgeException(500, "pty_dup2_failed", $"dup2 to standard streams failed with errno {errno}");
            }
        }
        finally
        {
            if (slaveFd > 2)
            {
                _ = NativeClose(slaveFd);
            }
        }
    }

    /// <summary>
    /// 从原生文件描述符执行单次阻塞读取并在遇到从端全部关闭导致的 EIO 时优雅返回 0 表示 EOF
    /// </summary>
    /// <param name="fd">可读文件描述符</param>
    /// <param name="destination">目标内存切片</param>
    /// <returns>实际读取的字节数, 0 表示对端已关闭</returns>
    public static unsafe int ReadFd(int fd, Span<byte> destination)
    {
        if (destination.IsEmpty)
        {
            return 0;
        }

        while (true)
        {
            nint rc;
            fixed (byte* ptr = destination)
            {
                rc = NativeRead(fd, ptr, (nuint)destination.Length);
            }

            if (rc >= 0)
            {
                return (int)rc;
            }

            var errno = Marshal.GetLastPInvokeError();
            if (errno == ErrnoEintr)
            {
                continue;
            }

            if (errno == ErrnoEio)
            {
                return 0;
            }

            throw new IOException($"POSIX read(fd={fd}) failed with errno {errno}");
        }
    }

    /// <summary>
    /// 向原生文件描述符循环完整写入指定字节切片并自动重试信号中断 EINTR
    /// </summary>
    /// <param name="fd">可写文件描述符</param>
    /// <param name="source">待写入的字节切片</param>
    public static unsafe void WriteAllFd(int fd, ReadOnlySpan<byte> source)
    {
        var offset = 0;
        while (offset < source.Length)
        {
            var slice = source[offset..];
            nint written;
            fixed (byte* ptr = slice)
            {
                written = NativeWrite(fd, ptr, (nuint)slice.Length);
            }

            if (written > 0)
            {
                offset += (int)written;
                continue;
            }

            var errno = Marshal.GetLastPInvokeError();
            if (written < 0 && errno == ErrnoEintr)
            {
                continue;
            }

            throw new IOException($"POSIX write(fd={fd}) failed with errno {errno}");
        }
    }

    /// <summary>
    /// 安全关闭大于等于 0 的原生文件描述符
    /// </summary>
    /// <param name="fd">待关闭描述符</param>
    public static void SafeCloseFd(int fd)
    {
        if (fd >= 0 && OperatingSystem.IsLinux())
        {
            _ = NativeClose(fd);
        }
    }

    /// <summary>
    /// 检查指定伪终端描述符是否关闭了本地回显位 ECHO
    /// </summary>
    /// <param name="fd">伪终端主端或从端描述符</param>
    /// <returns>处于无回显提示态时返回 true</returns>
    public static bool IsEchoDisabled(int fd)
    {
        if (!OperatingSystem.IsLinux() || fd < 0)
        {
            return false;
        }

        if (NativeTcGetAttr(fd, out var termios) != 0)
        {
            return false;
        }

        return (termios.CLfLag & TermiosEchoBit) == 0;
    }

    /// <summary>
    /// 在内核匿名 RAM 页创建 0600 权限的内存文件描述符并写入敏感材料
    /// </summary>
    /// <param name="logicalName">仅供内核识别的短名称</param>
    /// <param name="content">待写入字节切片</param>
    /// <returns>已定位到起始位置的 memfd 文件描述符</returns>
    public static int CreateSecretMemFd(string logicalName, ReadOnlySpan<byte> content)
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException("memfd_create is only supported on Linux");
        }

        var fd = NativeMemFdCreate(logicalName, MemFdCloseOnExec);
        if (fd < 0)
        {
            var errno = Marshal.GetLastPInvokeError();
            throw new HostBridgeException(500, "memfd_create_failed", $"memfd_create failed with errno {errno}");
        }

        try
        {
            if (NativeFChmod(fd, 0x180U) != 0)
            {
                var errno = Marshal.GetLastPInvokeError();
                throw new HostBridgeException(500, "memfd_chmod_failed", $"fchmod(0600) failed with errno {errno}");
            }

            WriteAllFd(fd, content);
            _ = NativeLSeek(fd, 0, 0);
            return fd;
        }
        catch
        {
            _ = NativeClose(fd);
            throw;
        }
    }

    /// <summary>
    /// 向指定进程组发送 POSIX 信号如 SIGHUP 1
    /// </summary>
    /// <param name="processGroupId">目标进程组 PGID</param>
    /// <param name="signal">POSIX 信号编号</param>
    public static void SendSignalToProcessGroup(int processGroupId, int signal)
    {
        if (OperatingSystem.IsLinux() && processGroupId > 1)
        {
            _ = NativeKill(-processGroupId, signal);
        }
    }

    /// <summary>
    /// 调用 libc posix_openpt 打开伪终端多路复用主设备
    /// </summary>
    /// <param name="flags">打开标志位</param>
    /// <returns>主端文件描述符或 -1</returns>
    [DllImport("libc.so.6", EntryPoint = "posix_openpt", SetLastError = true, ExactSpelling = true)]
    private static extern int NativePosixOpenPt(int flags);

    /// <summary>
    /// 调用 libc grantpt 修正伪终端从端节点所有权与权限
    /// </summary>
    /// <param name="fd">主端描述符</param>
    /// <returns>成功返回 0, 失败返回 -1</returns>
    [DllImport("libc.so.6", EntryPoint = "grantpt", SetLastError = true, ExactSpelling = true)]
    private static extern int NativeGrantPt(int fd);

    /// <summary>
    /// 调用 libc unlockpt 解锁伪终端从端以允许打开
    /// </summary>
    /// <param name="fd">主端描述符</param>
    /// <returns>成功返回 0, 失败返回 -1</returns>
    [DllImport("libc.so.6", EntryPoint = "unlockpt", SetLastError = true, ExactSpelling = true)]
    private static extern int NativeUnlockPt(int fd);

    /// <summary>
    /// 调用线程安全的 libc ptsname_r 读取从端设备节点路径
    /// </summary>
    /// <param name="fd">主端描述符</param>
    /// <param name="buf">输出路径缓冲区指针</param>
    /// <param name="buflen">缓冲区字节容量</param>
    /// <returns>成功返回 0, 失败返回错误码</returns>
    [DllImport("libc.so.6", EntryPoint = "ptsname_r", ExactSpelling = true)]
    private static extern unsafe int NativePtsNameR(int fd, byte* buf, nuint buflen);

    /// <summary>
    /// 调用 libc ioctl 读写终端窗口尺寸结构
    /// </summary>
    /// <param name="fd">终端描述符</param>
    /// <param name="request">TIOCSWINSZ 或 TIOCGWINSZ</param>
    /// <param name="winsize">窗口尺寸结构引用</param>
    /// <returns>成功返回 0, 失败返回 -1</returns>
    [DllImport("libc.so.6", EntryPoint = "ioctl", SetLastError = true, ExactSpelling = true)]
    private static extern int NativeIoctlWinSize(int fd, ulong request, ref WinSizeNative winsize);

    /// <summary>
    /// 调用带整型参数的 libc ioctl 如 TIOCSCTTY
    /// </summary>
    /// <param name="fd">终端描述符</param>
    /// <param name="request">请求号</param>
    /// <param name="arg">整型参数</param>
    /// <returns>成功返回 0, 失败返回 -1</returns>
    [DllImport("libc.so.6", EntryPoint = "ioctl", SetLastError = true, ExactSpelling = true)]
    private static extern int NativeIoctlInt(int fd, ulong request, int arg);

    /// <summary>
    /// 调用 libc setsid 建立新会话并脱离父控制终端
    /// </summary>
    /// <returns>新建会话 SID 或 -1</returns>
    [DllImport("libc.so.6", EntryPoint = "setsid", SetLastError = true, ExactSpelling = true)]
    private static extern int NativeSetSid();

    /// <summary>
    /// 调用 libc dup2 原子覆盖目标文件描述符编号
    /// </summary>
    /// <param name="oldfd">源描述符</param>
    /// <param name="newfd">目标描述符</param>
    /// <returns>目标描述符或 -1</returns>
    [DllImport("libc.so.6", EntryPoint = "dup2", SetLastError = true, ExactSpelling = true)]
    private static extern int NativeDup2(int oldfd, int newfd);

    /// <summary>
    /// 调用 libc open 打开设备或文件节点
    /// </summary>
    /// <param name="pathname">UTF8 路径</param>
    /// <param name="flags">打开标志位</param>
    /// <param name="mode">权限模式</param>
    /// <returns>文件描述符或 -1</returns>
    [DllImport("libc.so.6", EntryPoint = "open", SetLastError = true, ExactSpelling = true)]
    private static extern int NativeOpen(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string pathname,
        int flags,
        uint mode);

    /// <summary>
    /// 调用 libc close 关闭文件描述符
    /// </summary>
    /// <param name="fd">文件描述符</param>
    /// <returns>成功返回 0, 失败返回 -1</returns>
    [DllImport("libc.so.6", EntryPoint = "close", SetLastError = true, ExactSpelling = true)]
    private static extern int NativeClose(int fd);

    /// <summary>
    /// 调用 libc read 从文件描述符读取字节
    /// </summary>
    /// <param name="fd">文件描述符</param>
    /// <param name="buf">目标内存指针</param>
    /// <param name="count">最大读取字节数</param>
    /// <returns>读取字节数或 -1</returns>
    [DllImport("libc.so.6", EntryPoint = "read", SetLastError = true, ExactSpelling = true)]
    private static extern unsafe nint NativeRead(int fd, byte* buf, nuint count);

    /// <summary>
    /// 调用 libc write 向文件描述符写入字节
    /// </summary>
    /// <param name="fd">文件描述符</param>
    /// <param name="buf">源内存指针</param>
    /// <param name="count">写入字节数</param>
    /// <returns>实际写入字节数或 -1</returns>
    [DllImport("libc.so.6", EntryPoint = "write", SetLastError = true, ExactSpelling = true)]
    private static extern unsafe nint NativeWrite(int fd, byte* buf, nuint count);


    /// <summary>
    /// 调用 libc kill 向进程或进程组投递信号
    /// </summary>
    /// <param name="pid">目标 PID 或负值 PGID</param>
    /// <param name="sig">信号编号</param>
    /// <returns>成功返回 0, 失败返回 -1</returns>
    [DllImport("libc.so.6", EntryPoint = "kill", SetLastError = true, ExactSpelling = true)]
    private static extern int NativeKill(int pid, int sig);

    /// <summary>
    /// 调用 libc memfd_create 创建匿名内存文件描述符
    /// </summary>
    /// <param name="name">内核调试名称</param>
    /// <param name="flags">创建标志位</param>
    /// <returns>文件描述符或 -1</returns>
    [DllImport("libc.so.6", EntryPoint = "memfd_create", SetLastError = true, ExactSpelling = true)]
    private static extern int NativeMemFdCreate(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        uint flags);

    /// <summary>
    /// 调用 libc fchmod 设置文件描述符权限位
    /// </summary>
    /// <param name="fd">文件描述符</param>
    /// <param name="mode">八进制权限位</param>
    /// <returns>成功返回 0, 失败返回 -1</returns>
    [DllImport("libc.so.6", EntryPoint = "fchmod", SetLastError = true, ExactSpelling = true)]
    private static extern int NativeFChmod(int fd, uint mode);

    /// <summary>
    /// 调用 libc lseek 重置文件描述符读写偏移量
    /// </summary>
    /// <param name="fd">文件描述符</param>
    /// <param name="offset">目标偏移</param>
    /// <param name="whence">基准位置</param>
    /// <returns>新偏移量或 -1</returns>
    [DllImport("libc.so.6", EntryPoint = "lseek", SetLastError = true, ExactSpelling = true)]
    private static extern long NativeLSeek(int fd, long offset, int whence);

    /// <summary>
    /// 调用 libc tcgetattr 读取终端行规程属性
    /// </summary>
    /// <param name="fd">终端描述符</param>
    /// <param name="termiosP">输出 termios 结构</param>
    /// <returns>成功返回 0, 失败返回 -1</returns>
    [DllImport("libc.so.6", EntryPoint = "tcgetattr", SetLastError = true, ExactSpelling = true)]
    private static extern int NativeTcGetAttr(int fd, out TermiosNative termiosP);

    /// <summary>
    /// 调用 libc prctl 设置当前进程 dumpable 等内核属性
    /// </summary>
    /// <param name="option">控制项编号</param>
    /// <param name="arg2">参数二</param>
    /// <param name="arg3">参数三</param>
    /// <param name="arg4">参数四</param>
    /// <param name="arg5">参数五</param>
    /// <returns>成功返回 0, 失败返回 -1</returns>
    [DllImport("libc.so.6", EntryPoint = "prctl", SetLastError = true, ExactSpelling = true)]
    private static extern int NativePrCtl(int option, ulong arg2, ulong arg3, ulong arg4, ulong arg5);

    /// <summary>
    /// 表示 Linux glibc struct termios 固定 60 字节布局结构
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct TermiosNative
    {
        /// <summary>
        /// 保存输入模式标志 c_iflag
        /// </summary>
        public uint CIfLag;

        /// <summary>
        /// 保存输出模式标志 c_oflag
        /// </summary>
        public uint COfLag;

        /// <summary>
        /// 保存控制模式标志 c_cflag
        /// </summary>
        public uint CCfLag;

        /// <summary>
        /// 保存本地行规程标志 c_lflag
        /// </summary>
        public uint CLfLag;

        /// <summary>
        /// 保存行规程编号 c_line
        /// </summary>
        public byte CLine;

        /// <summary>
        /// 保存控制字符表 c_cc[32]
        /// </summary>
        public fixed byte CCc[32];

        /// <summary>
        /// 保存输入波特率 c_ispeed
        /// </summary>
        public uint CIspeed;

        /// <summary>
        /// 保存输出波特率 c_ospeed
        /// </summary>
        public uint COspeed;
    }

    /// <summary>
    /// 表示 Linux 内核 struct winsize 固定 8 字节布局结构
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct WinSizeNative
    {
        /// <summary>
        /// 保存字符行数
        /// </summary>
        public ushort WsRow;

        /// <summary>
        /// 保存字符列数
        /// </summary>
        public ushort WsCol;

        /// <summary>
        /// 保存水平像素宽度
        /// </summary>
        public ushort WsXPixel;

        /// <summary>
        /// 保存垂直像素高度
        /// </summary>
        public ushort WsYPixel;
    }

    /// <summary>
    /// 设置工作进程的附加组
    /// </summary>
    /// <param name="count">附加组数</param>
    /// <param name="groups">组编号数组</param>
    /// <returns>成功时返回零</returns>
    [DllImport("libc", EntryPoint = "setgroups")]
    private static extern unsafe int SetGroups(nuint count, int* groups);

    /// <summary>
    /// 设置真实, 有效及保存的组编号
    /// </summary>
    /// <param name="real">真实组</param>
    /// <param name="effective">有效组</param>
    /// <param name="saved">保存组</param>
    /// <returns>成功时返回零</returns>
    [DllImport("libc", EntryPoint = "setresgid")]
    private static extern int SetGid(int real, int effective, int saved);

    /// <summary>
    /// 设置真实, 有效及保存的用户编号
    /// </summary>
    /// <param name="real">真实用户</param>
    /// <param name="effective">有效用户</param>
    /// <param name="saved">保存用户</param>
    /// <returns>成功时返回零</returns>
    [DllImport("libc", EntryPoint = "setresuid")]
    private static extern int SetUid(int real, int effective, int saved);

    /// <summary>
    /// 在独立工作进程中按账户数据库不可逆地切换用户
    /// </summary>
    /// <param name="user">目标系统账户</param>
    internal static unsafe void DropPrivileges(HostLinuxUserRecord user)
    {
        var uid = user.Uid;
        var gid = user.Gid;
        var groups = user.SupplementaryGids.ToArray();
        fixed (int* ptr = groups)
        {
            if (SetGroups((nuint)groups.Length, ptr) != 0 || SetGid(gid, gid, gid) != 0 ||
                SetUid(uid, uid, uid) != 0 || LinuxPeerCredentials.GetCurrentEffectiveUid() != uid)
            {
                throw new UnauthorizedAccessException("终端身份切换失败");
            }
        }

        _ = NativePrCtl(PrSetDumpable, 1, 0, 0, 0);
    }

    /// <summary>
    /// 使用指定参数执行终端程序并替换当前进程
    /// </summary>
    /// <param name="path">绝对路径</param>
    /// <param name="arguments">以空指针结尾的参数向量</param>
    /// <returns>失败时返回负数</returns>
    [DllImport("libc", EntryPoint = "execv")]
    private static extern unsafe int Exec(byte* path, nint* arguments);

    /// <summary>
    /// 在独立会话首进程中直接运行登录程序
    /// </summary>
    /// <param name="args">程序路径与参数</param>
    internal static unsafe void Execute(string[] args)
    {
        var argv = new nint[args.Length + 1];
        try
        {
            for (var i = 0; i < args.Length; i++)
            {
                argv[i] = Marshal.StringToCoTaskMemUTF8(args[i]);
            }
            fixed (nint* ptr = argv)
            {
                Exec((byte*)ptr[0], ptr);
            }
            throw new IOException("终端程序启动失败");
        }
        finally
        {
            foreach (var arg in argv)
            {
                Marshal.FreeCoTaskMem(arg);
            }
        }
    }
}
