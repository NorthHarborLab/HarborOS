using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MistyBerry.Files.Server;

/// <summary>
/// 通过 openat2 禁止路径中的链接跳转, 使用固定描述符访问已核验对象
/// </summary>
internal sealed class LinuxFileNode : IDisposable
{
    /// <summary>
    /// 描述符生命周期
    /// </summary>
    private readonly SafeFileHandle _handle;

    /// <summary>
    /// 固定对象在本进程中的访问路径
    /// </summary>
    internal string Reference => $"/proc/self/fd/{_handle.DangerousGetHandle()}";

    /// <summary>
    /// 描述符对应的元数据
    /// </summary>
    internal readonly Metadata Stat;

    /// <summary>
    /// 是否为真实目录
    /// </summary>
    internal bool Directory => (Stat.Mode & 0xf000) == 0x4000;

    /// <summary>
    /// 是否为普通文件
    /// </summary>
    internal bool Regular => (Stat.Mode & 0xf000) == 0x8000;

    /// <summary>
    /// 是否为链接本身
    /// </summary>
    internal bool Link => (Stat.Mode & 0xf000) == 0xa000;

    /// <summary>
    /// 固定绝对路径指向的节点, 最后一段链接仅允许读取链接元数据
    /// </summary>
    /// <param name="path">已完成边界检查的绝对路径</param>
    internal unsafe LinuxFileNode(string path)
    {
        // SYS_openat2, O_PATH | O_CLOEXEC | O_NOFOLLOW, RESOLVE_NO_SYMLINKS
        ulong* options = stackalloc ulong[] { 0x2a0000, 0, 4 };
        var fd = Open(437, -100, path, options, 24);
        if (fd < 0)
        {
            throw Marshal.GetLastPInvokeError() switch
            {
                2 => new FileFault(404, "file_missing", "文件不存在"),
                38 => new FileFault(503, "openat2_required", "当前内核不支持安全路径解析"),
                _ => new FileFault(403, "file_path_denied", "无法安全访问路径")
            };
        }
        _handle = new SafeFileHandle(fd, true);
        if (Statx(fd, "", 0x1000, 0xfff, out Stat) != 0)
        {
            Dispose();
            throw new IOException("无法读取文件属性");
        }
    }

    /// <summary>
    /// 获取固定链接自身的文本, 不解析目标
    /// </summary>
    /// <returns>链接文本</returns>
    internal unsafe string ReadLink()
    {
        Span<byte> bytes = stackalloc byte[4096];
        fixed (byte* ptr = bytes)
        {
            var count = ReadLinkAt(_handle, "", ptr, bytes.Length);
            return count < 0 ? "" : System.Text.Encoding.UTF8.GetString(bytes[..(int)count]);
        }
    }

    /// <summary>
    /// 释放固定的节点引用
    /// </summary>
    public void Dispose() => _handle.Dispose();

    /// <summary>
    /// 兼容 Linux statx 固定布局的基础字段
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    internal struct Metadata
    {
        /// <summary>
        /// 内核实际返回的元数据掩码
        /// </summary>
        [FieldOffset(0)]
        internal uint Mask;

        /// <summary>
        /// 指向当前文件节点的硬链接数量
        /// </summary>
        [FieldOffset(16)]
        internal uint Links;

        /// <summary>
        /// 文件所有者的 Linux 用户标识
        /// </summary>
        [FieldOffset(20)]
        internal int Uid;

        /// <summary>
        /// 文件所属组的 Linux 组标识
        /// </summary>
        [FieldOffset(24)]
        internal int Gid;

        /// <summary>
        /// 类型及权限位
        /// </summary>
        [FieldOffset(28)]
        internal ushort Mode;

        /// <summary>
        /// 挂载设备内的文件节点标识
        /// </summary>
        [FieldOffset(32)]
        internal ulong Inode;

        /// <summary>
        /// 文件字节长度
        /// </summary>
        [FieldOffset(40)]
        internal long Size;

        /// <summary>
        /// 文件最近访问时间的 Unix 秒数部分
        /// </summary>
        [FieldOffset(64)]
        internal long Access;

        /// <summary>
        /// 文件创建时间的秒数部分
        /// </summary>
        [FieldOffset(80)]
        internal long Birth;

        /// <summary>
        /// 文件创建时间的纳秒部分
        /// </summary>
        [FieldOffset(88)]
        internal uint BirthNanos;

        /// <summary>
        /// 文件节点最近变更时间的秒数部分
        /// </summary>
        [FieldOffset(96)]
        internal long Changed;

        /// <summary>
        /// 文件节点最近变更时间的纳秒部分
        /// </summary>
        [FieldOffset(104)]
        internal uint ChangedNanos;

        /// <summary>
        /// 文件内容最近修改时间的 Unix 秒数部分
        /// </summary>
        [FieldOffset(112)]
        internal long Modified;

        /// <summary>
        /// 修改时间的纳秒部分
        /// </summary>
        [FieldOffset(120)]
        internal uint ModifiedNanos;

        /// <summary>
        /// 文件所在设备的主编号
        /// </summary>
        [FieldOffset(136)]
        internal uint DeviceMajor;

        /// <summary>
        /// 文件所在设备的次编号
        /// </summary>
        [FieldOffset(140)]
        internal uint DeviceMinor;
    }

    /// <summary>
    /// 调用内核安全路径解析入口
    /// </summary>
    /// <param name="number">系统调用号</param>
    /// <param name="dir">基目录</param>
    /// <param name="path">文件路径</param>
    /// <param name="options">打开参数</param>
    /// <param name="size">参数长度</param>
    /// <returns>描述符或负数</returns>
    [DllImport("libc", EntryPoint = "syscall", SetLastError = true)]
    private static extern unsafe int Open(long number, int dir, string path, ulong* options, nuint size);

    /// <summary>
    /// 按描述符读取文件元数据
    /// </summary>
    /// <param name="dir">文件描述符</param>
    /// <param name="path">相对路径</param>
    /// <param name="flags">查询标志</param>
    /// <param name="mask">所需字段</param>
    /// <param name="stat">输出结构</param>
    /// <returns>成功时返回零</returns>
    [DllImport("libc", EntryPoint = "statx")]
    private static extern int Statx(int dir, string path, int flags, uint mask, out Metadata stat);

    /// <summary>
    /// 读取符号链接原始内容
    /// </summary>
    /// <param name="fd">链接描述符</param>
    /// <param name="path">空路径</param>
    /// <param name="buffer">接收区</param>
    /// <param name="size">缓冲区长度</param>
    /// <returns>读取长度</returns>
    [DllImport("libc", EntryPoint = "readlinkat")]
    private static extern unsafe nint ReadLinkAt(SafeFileHandle fd, string path, byte* buffer, int size);

    /// <summary>
    /// 检查当前用户的访问权限
    /// </summary>
    /// <param name="path">固定路径</param>
    /// <param name="mode">所需权限</param>
    /// <returns>允许时返回零</returns>
    [DllImport("libc", EntryPoint = "access")]
    internal static extern int Access(string path, int mode);

    /// <summary>
    /// 创建单级目录
    /// </summary>
    /// <param name="path">固定父目录下的路径</param>
    /// <param name="mode">权限位</param>
    /// <returns>成功时返回零</returns>
    [DllImport("libc", EntryPoint = "mkdir", SetLastError = true)]
    internal static extern int Mkdir(string path, int mode);

    /// <summary>
    /// 原子重命名且默认禁止覆盖
    /// </summary>
    /// <param name="from">源基目录</param>
    /// <param name="source">源路径</param>
    /// <param name="to">目标基目录</param>
    /// <param name="target">目标路径</param>
    /// <param name="flags">重命名标志</param>
    /// <returns>成功时返回零</returns>
    [DllImport("libc", EntryPoint = "renameat2", SetLastError = true)]
    internal static extern int Rename(int from, string source, int to, string target, uint flags);

    /// <summary>
    /// 设置固定对象权限
    /// </summary>
    /// <param name="path">固定路径</param>
    /// <param name="mode">权限位</param>
    /// <returns>成功时返回零</returns>
    [DllImport("libc", EntryPoint = "chmod")]
    internal static extern int Chmod(string path, int mode);

    /// <summary>
    /// 将新目录交还给普通用户
    /// </summary>
    /// <param name="uid">用户编号</param>
    /// <param name="gid">组编号</param>
    /// <returns>是否成功</returns>
    internal bool SetDirectoryOwner(int uid, int gid) =>
        Directory && ChownAt(_handle, "", uid, gid, 0x1000) == 0;

    /// <summary>
    /// 对固定的目录描述符设置所属身份
    /// </summary>
    /// <param name="handle">目录描述符</param>
    /// <param name="path">空路径</param>
    /// <param name="uid">用户编号</param>
    /// <param name="gid">组编号</param>
    /// <param name="flags">空路径访问标志</param>
    /// <returns>成功时返回零</returns>
    [DllImport("libc", EntryPoint = "fchownat")]
    private static extern int ChownAt(SafeFileHandle handle, string path, int uid, int gid, int flags);

    /// <summary>
    /// 为新文件保留原所有者
    /// </summary>
    /// <param name="handle">新文件描述符</param>
    /// <param name="uid">用户编号</param>
    /// <param name="gid">组编号</param>
    /// <returns>成功时返回零</returns>
    [DllImport("libc", EntryPoint = "fchown")]
    internal static extern int Chown(SafeFileHandle handle, int uid, int gid);
}
