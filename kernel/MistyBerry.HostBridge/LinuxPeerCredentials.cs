using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace MistyBerry.HostBridge;

/// <summary>
/// 提供 Linux Unix 域套接字对端进程 UID/GID/PID 内核凭据读取能力
/// </summary>
public static partial class LinuxPeerCredentials
{
    /// <summary>
    /// Linux 套接字级选项层级常量 SOL_SOCKET
    /// </summary>
    private const int SolSocket = 1;

    /// <summary>
    /// Linux 获取对端凭据选项常量 SO_PEERCRED
    /// </summary>
    private const int SoPeerCred = 17;

    /// <summary>
    /// 获取当前进程的有效 Linux UID
    /// </summary>
    /// <returns>Linux 有效用户标识, 非 Linux 平台返回 0</returns>
    public static uint GetCurrentEffectiveUid()
    {
        if (!OperatingSystem.IsLinux())
        {
            return 0;
        }

        return GetEuidNative();
    }

    /// <summary>
    /// 从已连接的 Unix 域套接字读取内核核实的对端进程凭据
    /// </summary>
    /// <param name="socket">已建立连接的 Unix 域套接字</param>
    /// <returns>内核填充的 PID, UID 与 GID 结构</returns>
    public static unsafe UnixPeerCredentials ReadFromSocket(Socket socket)
    {
        ArgumentNullException.ThrowIfNull(socket);
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException("SO_PEERCRED 仅支持 Linux 平台");
        }

        var cred = default(NativeUCred);
        var len = sizeof(NativeUCred);
        var handle = (int)socket.SafeHandle.DangerousGetHandle();
        var rc = GetSockOptNative(handle, SolSocket, SoPeerCred, &cred, &len);
        if (rc != 0 || len != sizeof(NativeUCred))
        {
            var err = Marshal.GetLastPInvokeError();
            throw new HostBridgeException(
                500,
                "peer_cred_read_failed",
                $"读取 Unix Socket 对端 SO_PEERCRED 失败 (errno={err})");
        }

        return new UnixPeerCredentials(cred.Pid, cred.Uid, cred.Gid);
    }

    /// <summary>
    /// 对应 Linux ucred C 结构体布局
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeUCred
    {
        /// <summary>
        /// 对端进程 PID
        /// </summary>
        public int Pid;

        /// <summary>
        /// 对端有效 UID
        /// </summary>
        public uint Uid;

        /// <summary>
        /// 对端有效 GID
        /// </summary>
        public uint Gid;
    }

    /// <summary>
    /// 调用 libc geteuid 获取当前进程有效 UID
    /// </summary>
    /// <returns>无符号 32 位有效用户 ID</returns>
    [LibraryImport("libc", EntryPoint = "geteuid")]
    private static partial uint GetEuidNative();

    /// <summary>
    /// 调用 libc getsockopt 读取内核套接字选项
    /// </summary>
    /// <param name="sockfd">套接字文件描述符</param>
    /// <param name="level">协议层级</param>
    /// <param name="optname">选项编号</param>
    /// <param name="optval">输出结构指针</param>
    /// <param name="optlen">输入输出长度指针</param>
    /// <returns>成功返回 0, 失败返回 -1</returns>
    [LibraryImport("libc", EntryPoint = "getsockopt", SetLastError = true)]
    private static unsafe partial int GetSockOptNative(
        int sockfd,
        int level,
        int optname,
        NativeUCred* optval,
        int* optlen);
}
