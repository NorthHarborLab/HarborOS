using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 以 Linux 目录描述符固定桥接子目录, 防止沙箱通过替换链接访问宿主文件
/// </summary>
internal static partial class BridgeFiles
{
    /// <summary>
    /// 打开时拒绝跟随末级链接, 禁止子进程继承并避免阻塞于命名管道
    /// </summary>
    private const int SafeOpen = 0x20000 | 0x80000 | 0x800;

    /// <summary>
    /// 相对已固定的父目录独占创建新目录
    /// </summary>
    /// <param name="parent">上传根目录描述符</param>
    /// <param name="name">服务端随机编号</param>
    /// <param name="mode">目录访问权限</param>
    /// <returns>成功时返回零</returns>
    [LibraryImport("libc", EntryPoint = "mkdirat", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int MakeDirectory(int parent, string name, int mode);

    /// <summary>
    /// 每个选择使用不同的上传子目录, 保留原文件名并拒绝已存在或被替换的链接
    /// </summary>
    /// <param name="folder">不可变上传根目录句柄</param>
    /// <param name="key">当前服务生成的随机目录编号</param>
    /// <returns>新目录的固定句柄</returns>
    internal static SafeFileHandle NewUploadDirectory(SafeFileHandle folder, string key)
    {
        var parent = (int)folder.DangerousGetHandle();
        var fd = key.Length == 32 && key.All(char.IsAsciiHexDigitLower) && MakeDirectory(parent, key, 0x1E8) == 0
            ? OpenAt(parent, key, SafeOpen | 0x10000, 0) : -1;
        if (fd < 0)
        {
            throw new BrowserApiException(409, "upload_conflict", "无法建立上传目录", "Cannot create upload folder");
        }
        return new SafeFileHandle(fd, ownsHandle: true);
    }

    /// <summary>
    /// Linux statx 结构中的基础元数据, 固定布局不依赖运行时反射封送
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct Metadata
    {
        /// <summary>
        /// 硬链接计数, 仅接受单一名称的文件
        /// </summary>
        [FieldOffset(16)]
        public uint Links;

        /// <summary>
        /// 文件类型与访问权限位
        /// </summary>
        [FieldOffset(28)]
        public ushort Mode;

        /// <summary>
        /// 文件字节数, 在分配缓冲区前复核
        /// </summary>
        [FieldOffset(40)]
        public long Size;
    }

    /// <summary>
    /// 由目录句柄与单段名称原子打开目标, 避免先检查路径后跟随链接
    /// </summary>
    /// <param name="directory">已固定的目录描述符或当前目录常量</param>
    /// <param name="name">相对文件名或桥接目录绝对路径</param>
    /// <param name="flags">打开方式与安全约束</param>
    /// <param name="mode">新建文件的访问位</param>
    /// <returns>文件描述符, 失败时返回负值</returns>
    [LibraryImport("libc", EntryPoint = "openat", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int OpenAt(int directory, string name, int flags, int mode);

    /// <summary>
    /// 检查已打开文件自身的类型, 不通过可变名称再次解析
    /// </summary>
    /// <param name="file">文件描述符</param>
    /// <param name="path">空路径指向描述符自身</param>
    /// <param name="flags">查询描述符的标志</param>
    /// <param name="mask">请求的基础属性集合</param>
    /// <param name="data">内核返回的元数据</param>
    /// <returns>系统调用结果, 零代表成功</returns>
    [LibraryImport("libc", EntryPoint = "statx", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Stat(int file, string path, int flags, uint mask, out Metadata data);

    /// <summary>
    /// 仅打开真实子目录, 拒绝被替换成链接的上传区或检疫区
    /// </summary>
    /// <param name="bridge">宿主机分配的单元目录</param>
    /// <param name="child">固定的桥接子目录名</param>
    /// <returns>由调用方释放的目录句柄</returns>
    public static SafeFileHandle OpenDirectory(string bridge, string child)
    {
        var fd = OpenAt(-100, Path.Combine(bridge, child), SafeOpen | 0x10000, 0);
        if (fd < 0)
        {
            throw new BrowserApiException(409, "bridge_unavailable", "桥接目录已不可用", "Bridge directory is unavailable");
        }
        return new SafeFileHandle(fd, ownsHandle: true);
    }

    /// <summary>
    /// 在已固定目录内独占创建新文件, 不覆盖沙箱预置的任何文件
    /// </summary>
    /// <param name="folder">已验证的上传目录</param>
    /// <param name="name">清洗后的单段文件名</param>
    /// <returns>仅允许写入的新文件流</returns>
    public static FileStream CreateUpload(SafeFileHandle folder, string name)
    {
        var fd = OpenAt((int)folder.DangerousGetHandle(), name, SafeOpen | 0x01 | 0x40 | 0x80, 0x1A0);
        if (fd < 0)
        {
            throw new BrowserApiException(409, "upload_conflict", "无法创建同名上传文件", "Cannot create upload file");
        }
        return new FileStream(new SafeFileHandle(fd, ownsHandle: true), FileAccess.Write);
    }

    /// <summary>
    /// 仅打开无链接普通文件, 按已打开句柄核验属性并拒绝设备或管道
    /// </summary>
    /// <param name="folder">固定的检疫区目录</param>
    /// <param name="name">直接枚举得到的文件名</param>
    /// <returns>可读取的文件流, 其他类型或失效条目返回空</returns>
    public static FileStream? OpenDownload(SafeFileHandle folder, string name)
    {
        var fd = OpenAt((int)folder.DangerousGetHandle(), name, SafeOpen, 0);
        if (fd < 0)
        {
            return null;
        }

        var handle = new SafeFileHandle(fd, ownsHandle: true);
        if (Stat(fd, "", 0x1000, 0x7ff, out var meta) != 0 ||
            (meta.Mode & 0xf000) != 0x8000 || meta.Links != 1 || meta.Size < 0)
        {
            handle.Dispose();
            return null;
        }
        return new FileStream(handle, FileAccess.Read);
    }
}
