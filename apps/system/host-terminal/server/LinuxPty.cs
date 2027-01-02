using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace MistyBerry.Terminal.Server;

/// <summary>
/// Linux 非阻塞主终端, 子进程负责建立控制会话
/// </summary>
internal sealed partial class LinuxPty : IDisposable
{
    /// <summary>
    /// 所有权绑定到会话的主设备
    /// </summary>
    private readonly SafeFileHandle master;

    /// <summary>
    /// 供子进程打开的伪终端从设备路径
    /// </summary>
    private readonly string slave;

    /// <summary>
    /// 获取主设备描述符
    /// </summary>
    private int Fd => (int)master.DangerousGetHandle();

    /// <summary>
    /// 创建主从设备并指定窗口尺寸
    /// </summary>
    /// <param name="cols">列数</param>
    /// <param name="rows">行数</param>
    internal unsafe LinuxPty(int cols, int rows)
    {
        master = new SafeFileHandle(posix_openpt(2 | 0x100 | 0x800 | 0x80000), true);
        try
        {
            byte* name = stackalloc byte[256];
            if (master.IsInvalid || grantpt(Fd) != 0 || unlockpt(Fd) != 0 || ptsname_r(Fd, name, 256) != 0)
            {
                throw new IOException();
            }
            slave = Marshal.PtrToStringUTF8((nint)name)!;
            Resize(cols, rows);
        }
        catch
        {
            master.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 调整内核窗口大小
    /// </summary>
    /// <param name="cols">列数</param>
    /// <param name="rows">行数</param>
    internal void Resize(int cols, int rows)
    {
        var size = (ulong)(rows | cols << 16);
        if (ioctl(Fd, 0x5414, ref size) != 0)
        {
            throw new IOException();
        }
    }

    /// <summary>
    /// 仅在规范输入且关闭回显时允许注入口令
    /// </summary>
    /// <returns>是否处于安全输入状态</returns>
    internal unsafe bool PromptMode()
    {
        byte* settings = stackalloc byte[128];
        return tcgetattr(Fd, settings) == 0 && (((uint*)settings)[3] & 10) == 2;
    }

    /// <summary>
    /// 尝试读取一批输出
    /// </summary>
    /// <param name="data">接收缓冲区</param>
    /// <returns>实际读取长度, 暂无数据返回零</returns>
    internal unsafe int Read(byte[] data)
    {
        fixed (byte* ptr = data)
        {
            var count = (int)read(Fd, ptr, (nuint)data.Length);
            if (count < 0 && Marshal.GetLastPInvokeError() is not (4 or 5 or 11))
            {
                throw new IOException();
            }
            return Math.Max(0, count);
        }
    }

    /// <summary>
    /// 写入非阻塞主设备
    /// </summary>
    /// <param name="data">未发送部分</param>
    /// <returns>本次写入长度</returns>
    private unsafe int WritePart(ReadOnlySpan<byte> data)
    {
        fixed (byte* ptr = data)
        {
            var count = (int)write(Fd, ptr, (nuint)data.Length);
            if (count < 0 && Marshal.GetLastPInvokeError() is not (4 or 11))
            {
                throw new IOException();
            }
            return Math.Max(0, count);
        }
    }

    /// <summary>
    /// 处理短写和主设备背压
    /// </summary>
    /// <param name="data">输入字节</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>写入任务</returns>
    internal async Task Write(byte[] data, CancellationToken ct)
    {
        var offset = 0;
        while (offset < data.Length)
        {
            ct.ThrowIfCancellationRequested();
            var n = WritePart(data.AsSpan(offset));
            if (n == 0)
            {
                await Task.Delay(10, ct);
            }
            offset += n;
        }
    }

    /// <summary>
    /// 准备隔离的子进程环境, 不传递内核实例令牌
    /// </summary>
    /// <param name="file">可执行文件</param>
    /// <returns>启动参数</returns>
    internal static ProcessStartInfo Clean(string file)
    {
        var info = new ProcessStartInfo(file) { UseShellExecute = false };
        info.Environment.Clear();
        info.Environment["PATH"] = "/usr/bin:/bin";
        info.Environment["TERM"] = "xterm-256color";
        info.Environment["LC_ALL"] = "C.UTF-8";
        info.Environment["SSH_ASKPASS_REQUIRE"] = "never";
        return info;
    }

    /// <summary>
    /// 启动独立工作进程, 批处理保留输入输出管道
    /// </summary>
    /// <param name="batch">是否使用文件传输</param>
    /// <param name="arguments">命令参数</param>
    /// <returns>子进程句柄</returns>
    internal Process Start(bool batch, IEnumerable<string> arguments)
    {
        var info = Clean(Environment.ProcessPath!);
        if (Path.GetFileName(info.FileName) == "dotnet")
        {
            info.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "mistyberry-terminal-server.dll"));
        }
        info.RedirectStandardInput = batch;
        info.RedirectStandardOutput = batch;
        info.ArgumentList.Add("--pty");
        info.ArgumentList.Add(slave);
        info.ArgumentList.Add(batch ? "/usr/bin/sftp" : "/usr/bin/ssh");
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }
        return Process.Start(info) ?? throw new IOException();
    }

    /// <summary>
    /// 在新会话中打开从终端并执行固定程序
    /// </summary>
    /// <param name="args">设备与命令参数</param>
    internal static unsafe void Exec(string[] args)
    {
        if (args.Length < 3 || !args[1].StartsWith("/dev/pts/", StringComparison.Ordinal) ||
            args[2] is not ("/usr/bin/ssh" or "/usr/bin/sftp") || setsid() < 0)
        {
            throw new IOException();
        }
        using var tty = new SafeFileHandle(open(args[1], 2 | 0x80000), true);
        for (var i = args[2] == "/usr/bin/sftp" ? 2 : 0; i < 3; i++)
        {
            if (tty.IsInvalid || dup2((int)tty.DangerousGetHandle(), i) < 0)
            {
                throw new IOException();
            }
        }
        var vector = new nint[args.Length - 1];
        try
        {
            for (var i = 2; i < args.Length; i++)
            {
                vector[i - 2] = Marshal.StringToCoTaskMemUTF8(args[i]);
            }
            fixed (nint* ptr = vector)
            {
                execv(args[2], ptr);
            }
            throw new IOException();
        }
        finally
        {
            foreach (var p in vector)
            {
                Marshal.FreeCoTaskMem(p);
            }
        }
    }

    /// <summary>
    /// 创建权限为 0600 的内存文件并清除暂存区
    /// </summary>
    /// <param name="name">内存文件名</param>
    /// <param name="data">待清除数据</param>
    /// <returns>匿名文件句柄</returns>
    internal static SafeFileHandle MemoryFile(string name, byte[] data)
    {
        var handle = new SafeFileHandle(memfd_create(name, 0), true);
        try
        {
            if (handle.IsInvalid || fcntl((int)handle.DangerousGetHandle(), 2, 1) < 0)
            {
                throw new IOException();
            }
            File.SetUnixFileMode(handle, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            RandomAccess.Write(handle, data, 0);
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(data);
        }
    }

    /// <summary>
    /// 子进程会关闭继承的描述符, 将本进程的 /proc/self/fd 路径固定到父进程
    /// </summary>
    /// <param name="file">匿名文件</param>
    /// <returns>子进程可重新打开的路径</returns>
    internal static string PathOf(SafeFileHandle file) => $"/proc/{Environment.ProcessId}/fd/{file.DangerousGetHandle()}";

    /// <summary>
    /// 释放伪终端主设备的文件描述符
    /// </summary>
    public void Dispose() => master.Dispose();

    /// <summary>
    /// 分配伪终端主设备并返回文件描述符
    /// </summary>
    /// <param name="flags">打开标志</param>
    /// <returns>系统调用结果</returns>
    [LibraryImport("libc", SetLastError = true)]
    private static partial int posix_openpt(int flags);

    /// <summary>
    /// 为当前进程配置伪终端从设备访问权限
    /// </summary>
    /// <param name="fd">设备描述符</param>
    /// <returns>系统调用结果</returns>
    [LibraryImport("libc", SetLastError = true)]
    private static partial int grantpt(int fd);

    /// <summary>
    /// 允许子进程打开已分配的伪终端从设备
    /// </summary>
    /// <param name="fd">设备描述符</param>
    /// <returns>系统调用结果</returns>
    [LibraryImport("libc", SetLastError = true)]
    private static partial int unlockpt(int fd);

    /// <summary>
    /// 查询设备路径
    /// </summary>
    /// <param name="fd">描述符</param>
    /// <param name="path">路径缓冲区</param>
    /// <param name="size">缓冲区容量</param>
    /// <returns>系统调用结果</returns>
    [LibraryImport("libc", SetLastError = true)]
    private static unsafe partial int ptsname_r(int fd, byte* path, nuint size);

    /// <summary>
    /// 控制窗口大小
    /// </summary>
    /// <param name="fd">描述符</param>
    /// <param name="request">请求码</param>
    /// <param name="value">窗口大小</param>
    /// <returns>系统调用结果</returns>
    [LibraryImport("libc", SetLastError = true)]
    private static partial int ioctl(int fd, ulong request, ref ulong value);

    /// <summary>
    /// 读取终端当前输入输出控制参数
    /// </summary>
    /// <param name="fd">描述符</param>
    /// <param name="settings">终端属性</param>
    /// <returns>系统调用结果</returns>
    [LibraryImport("libc", SetLastError = true)]
    private static unsafe partial int tcgetattr(int fd, byte* settings);

    /// <summary>
    /// 读取终端数据
    /// </summary>
    /// <param name="fd">描述符</param>
    /// <param name="data">接收区</param>
    /// <param name="length">容量</param>
    /// <returns>系统调用结果</returns>
    [LibraryImport("libc", SetLastError = true)]
    private static unsafe partial nint read(int fd, byte* data, nuint length);

    /// <summary>
    /// 写入终端数据
    /// </summary>
    /// <param name="fd">描述符</param>
    /// <param name="data">发送区</param>
    /// <param name="length">字节数</param>
    /// <returns>系统调用结果</returns>
    [LibraryImport("libc", SetLastError = true)]
    private static unsafe partial nint write(int fd, byte* data, nuint length);

    /// <summary>
    /// 创建新进程会话
    /// </summary>
    /// <returns>系统调用结果</returns>
    [LibraryImport("libc", SetLastError = true)]
    private static partial int setsid();

    /// <summary>
    /// 打开控制终端
    /// </summary>
    /// <param name="path">设备路径</param>
    /// <param name="flags">打开标志</param>
    /// <returns>系统调用结果</returns>
    [LibraryImport("libc", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int open(string path, int flags);

    /// <summary>
    /// 将终端描述符复制到指定标准流描述符
    /// </summary>
    /// <param name="fd">描述符</param>
    /// <param name="target">标准流编号</param>
    /// <returns>系统调用结果</returns>
    [LibraryImport("libc", SetLastError = true)]
    private static partial int dup2(int fd, int target);

    /// <summary>
    /// 替换进程映像
    /// </summary>
    /// <param name="path">命令路径</param>
    /// <param name="argv">参数向量</param>
    /// <returns>系统调用结果</returns>
    [LibraryImport("libc", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static unsafe partial int execv(string path, nint* argv);

    /// <summary>
    /// 创建匿名内存文件
    /// </summary>
    /// <param name="name">逻辑名</param>
    /// <param name="flags">创建标志</param>
    /// <returns>系统调用结果</returns>
    [LibraryImport("libc", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int memfd_create(string name, uint flags);

    /// <summary>
    /// 设置描述符标志
    /// </summary>
    /// <param name="fd">描述符</param>
    /// <param name="op">操作</param>
    /// <param name="value">标志值</param>
    /// <returns>系统调用结果</returns>
    [LibraryImport("libc", SetLastError = true)]
    private static partial int fcntl(int fd, int op, int value);

    /// <summary>
    /// 读取当前有效用户标识
    /// </summary>
    /// <returns>用户标识</returns>
    [LibraryImport("libc", SetLastError = true)]
    internal static partial uint geteuid();
}
