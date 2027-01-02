using System.Runtime.InteropServices;

namespace MistyBerry.HostBridge;

/// <summary>
/// 提供基于 Linux libc getpgid/kill 的亚毫秒级进程组冻结, 恢复与急停系统调用封装
/// </summary>
public static partial class LinuxProcessControl
{
    /// <summary>
    /// 读取指定进程所属进程组编号 (PGID)
    /// </summary>
    /// <param name="pid">目标进程号</param>
    /// <returns>进程组编号, 失败时返回 -1</returns>
    public static int GetProcessGroupId(int pid) =>
        OperatingSystem.IsLinux() ? PosixGetPgid(pid) : -1;

    /// <summary>
    /// 向单个进程或整个进程组 (-pgid) 直接投递 POSIX 信号并返回 errno
    /// </summary>
    /// <param name="targetPidOrNegPgid">正数为目标进程号, 负数为目标进程组号</param>
    /// <param name="signalNumber">POSIX 信号编号 (如 9, 18, 19)</param>
    /// <param name="errno">失败时的系统错误码</param>
    /// <returns>投递成功返回 true</returns>
    public static bool TrySendSignal(int targetPidOrNegPgid, int signalNumber, out int errno)
    {
        if (!OperatingSystem.IsLinux())
        {
            errno = 38;
            return false;
        }

        if (PosixKill(targetPidOrNegPgid, signalNumber) == 0)
        {
            errno = 0;
            return true;
        }

        errno = Marshal.GetLastPInvokeError();
        return false;
    }

    /// <summary>
    /// 获取最后一次本地进程组系统调用失败的系统错误码
    /// </summary>
    /// <returns>POSIX errno 值</returns>
    public static int GetLastError() => Marshal.GetLastPInvokeError();

    /// <summary>
    /// 调用 Linux libc getpgid 系统调用读取指定进程所属进程组 ID
    /// </summary>
    /// <param name="pid">目标进程号</param>
    /// <returns>进程组号, 失败时返回 -1</returns>
    [LibraryImport("libc", EntryPoint = "getpgid", SetLastError = true)]
    private static partial int PosixGetPgid(int pid);

    /// <summary>
    /// 调用 Linux libc chown 系统调用修改路径属主与属组
    /// </summary>
    /// <param name="path">目标绝对路径</param>
    /// <param name="uid">目标用户 UID</param>
    /// <param name="gid">目标用户组 GID</param>
    /// <returns>成功返回 0, 失败返回 -1</returns>
    public static int Chown(string path, int uid, int gid) =>
        OperatingSystem.IsLinux() ? PosixChown(path, checked((uint)uid), checked((uint)gid)) : -1;

    /// <summary>
    /// 调用 Linux libc kill 系统调用向单进程或进程组 (-pgid) 投递信号
    /// </summary>
    /// <param name="pid">正数为单进程号, 负数为目标进程组号</param>
    /// <param name="sig">POSIX 信号编号</param>
    /// <returns>成功返回 0, 失败返回 -1</returns>
    [LibraryImport("libc", EntryPoint = "kill", SetLastError = true)]
    private static partial int PosixKill(int pid, int sig);

    /// <summary>
    /// 调用 Linux libc chown 系统调用变更文件或目录的 UID/GID
    /// </summary>
    /// <param name="path">目标路径</param>
    /// <param name="owner">目标 UID</param>
    /// <param name="group">目标 GID</param>
    /// <returns>成功返回 0, 失败返回 -1</returns>
    [LibraryImport("libc", EntryPoint = "chown", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int PosixChown(string path, uint owner, uint group);
}

/// <summary>
/// 记录套接字与持有进程的对应关系
/// </summary>
/// <param name="Inode">套接字索引节点号</param>
/// <param name="Pid">进程号</param>
/// <param name="ProcessName">进程名称</param>
/// <param name="Cwd">可读取的工作目录</param>
public sealed record HostSocketInodeEntry(ulong Inode, int Pid, string ProcessName, string? Cwd);

/// <summary>
/// 描述基于 Bubblewrap 的无污染只读隔离沙箱运行规格
/// </summary>
/// <param name="Enabled">是否启用 Bubblewrap 沙箱隔离</param>
/// <param name="DisableNetwork">是否通过 --unshare-net 彻底阻断出网访问</param>
/// <param name="AllowedNetworkEndpoints">启用受控出网时的目标地址白名单声明</param>
/// <param name="ReadOnlyBinds">允许以只读方式挂载进入沙箱的宿主机绝对路径列表</param>
/// <param name="MountEmptyReadOnlyWorkdir">是否将空白临时目录以只读方式挂载为工作区</param>
/// <param name="IsolateTempHome">是否为会话创建独立临时 HOME 目录并在退出后自动清理</param>
/// <param name="WorkdirMountPath">沙箱内工作区挂载绝对路径 (默认 /workspace)</param>
/// <param name="ExplicitEnvironment">显式透传进入清空后沙箱环境的键值映射</param>
public sealed record HostCleanroomSpec(
    bool Enabled = true,
    bool DisableNetwork = true,
    string[]? AllowedNetworkEndpoints = null,
    string[]? ReadOnlyBinds = null,
    bool MountEmptyReadOnlyWorkdir = true,
    bool IsolateTempHome = true,
    string? WorkdirMountPath = "/workspace",
    Dictionary<string, string>? ExplicitEnvironment = null);

/// <summary>
/// 描述基于 cgroup v2 作用域施加给宿主机子进程的资源硬配额规格
/// </summary>
/// <param name="MemoryHighMb">可选内存软上限 (MB, 触发内存回收节流)</param>
/// <param name="MemoryMaxMb">可选内存硬上限 (MB, 超过触发 OOM 终止)</param>
/// <param name="CpuQuotaPercent">可选 CPU 配额百分比 (如 50 表示 0.5 核, 200 表示 2 核)</param>
/// <param name="TasksMax">可选最大线程与子进程数量上限</param>
/// <param name="NiceLevel">可选进程调度 nice 优先级 (-20 至 19)</param>
public sealed record HostCgroupQuotaSpec(
    int? MemoryHighMb = null,
    int? MemoryMaxMb = null,
    int? CpuQuotaPercent = null,
    int? TasksMax = null,
    int? NiceLevel = null);

/// <summary>
/// 描述宿主机进程或进程组即时冻结, 恢复与急停控制请求载荷
/// </summary>
/// <param name="Pid">目标操作系统进程号</param>
/// <param name="Action">控制动作 (freeze, resume 或 kill-group)</param>
/// <param name="UseProcessGroup">是否优先向整个进程组 (-pgid) 广播信号</param>
public sealed record HostProcessControlPayload(
    int Pid,
    string Action,
    bool UseProcessGroup = true);

/// <summary>
/// 返回宿主机进程或进程组即时控制操作结果
/// </summary>
/// <param name="Ok">信号投递是否成功</param>
/// <param name="TargetPid">请求的目标进程号</param>
/// <param name="TargetPgid">实际投递信号的进程组号 (非组投递时与 TargetPid 相同)</param>
/// <param name="Action">执行的控制动作名称</param>
/// <param name="SignalNumber">投递的 POSIX 信号编号</param>
/// <param name="Message">可选诊断说明</param>
public sealed record HostProcessControlResult(
    bool Ok,
    int TargetPid,
    int TargetPgid,
    string Action,
    int SignalNumber,
    string? Message = null);

/// <summary>
/// 指定内核已授权的外部程序及其独立参数
/// </summary>
/// <param name="Executable">程序绝对路径</param>
/// <param name="Arguments">独立参数列表</param>
/// <param name="WorkingDirectory">工作目录</param>
/// <param name="TimeoutSeconds">最长执行秒数</param>
/// <param name="Uid">可选目标用户</param>
/// <param name="Gid">可选目标组</param>
/// <param name="Cleanroom">可选 Bubblewrap 无污染隔离沙箱规格</param>
/// <param name="CgroupQuota">可选 cgroup v2 资源配额规格</param>
public sealed record HostSdkExecPayload(string Executable, string[] Arguments, string WorkingDirectory = "/",
    int TimeoutSeconds = 30, int? Uid = null, int? Gid = null,
    HostCleanroomSpec? Cleanroom = null, HostCgroupQuotaSpec? CgroupQuota = null);

/// <summary>
/// 返回受字节上限约束的程序执行结果
/// </summary>
/// <param name="ExitCode">退出码, 超时时为 124</param>
/// <param name="Stdout">标准输出</param>
/// <param name="Stderr">标准错误</param>
/// <param name="TimedOut">是否超时</param>
/// <param name="Truncated">输出是否截断</param>
public sealed record HostSdkExecResult(int ExitCode, string Stdout, string Stderr, bool TimedOut, bool Truncated);

/// <summary>
/// 转发至本机容器守护进程的请求
/// </summary>
/// <param name="Method">请求方法</param>
/// <param name="Path">包含查询串的绝对路径</param>
/// <param name="Body">可选请求正文</param>
public sealed record HostDockerProxyPayload(string Method, string Path, string? Body = null);

/// <summary>
/// 本机容器守护进程响应
/// </summary>
/// <param name="StatusCode">原始状态码</param>
/// <param name="ContentType">内容类型</param>
/// <param name="Body">响应正文</param>
public sealed record HostDockerProxyResult(int StatusCode, string? ContentType, string Body);
