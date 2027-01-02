namespace MistyBerry.HostBridge;

/// <summary>
/// 描述宿主机流式子进程启动参数与目标执行身份
/// </summary>
/// <param name="Uid">目标 Linux 用户标识 (为 0 时必须显式传入 Sudo=true)</param>
/// <param name="Sudo">调用会话是否已完成短时 Sudo 提权确认</param>
/// <param name="WorkingDirectory">子进程工作目录绝对路径</param>
/// <param name="Executable">可执行程序名称或绝对路径</param>
/// <param name="Arguments">独立参数数组 (严禁经由 Shell 拼接)</param>
/// <param name="Environment">受白名单筛选的可选环境变量映射</param>
/// <param name="Cleanroom">可选 Bubblewrap 无污染沙箱隔离规格</param>
/// <param name="CgroupQuota">可选 cgroup v2 资源硬配额规格</param>
public sealed record HostProcessStreamStartPayload(
    int Uid,
    bool Sudo,
    string WorkingDirectory,
    string Executable,
    string[] Arguments,
    Dictionary<string, string>? Environment = null,
    HostCleanroomSpec? Cleanroom = null,
    HostCgroupQuotaSpec? CgroupQuota = null);

/// <summary>
/// 描述宿主机流式子进程与内核之间的双向传输帧
/// </summary>
/// <param name="Kind">帧类型 (stdout, stderr, stdin, eof, signal 或 exit)</param>
/// <param name="Data">文本或 Base64 编码的负载数据</param>
/// <param name="ExitCode">进程退出码 (仅 exit 帧携带)</param>
/// <param name="Signal">目标或终止信号编号 (仅 signal 帧携带)</param>
/// <param name="IsBase64">负载数据是否采用 Base64 二进制编码</param>
public sealed record HostProcessStreamFrame(
    string Kind,
    string? Data = null,
    int? ExitCode = null,
    int? Signal = null,
    bool IsBase64 = false);
