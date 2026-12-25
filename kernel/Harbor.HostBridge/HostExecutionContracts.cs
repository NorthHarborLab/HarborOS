namespace Harbor.HostBridge;

/// <summary>
/// 记录套接字与持有进程的对应关系
/// </summary>
/// <param name="Inode">套接字索引节点号</param>
/// <param name="Pid">进程号</param>
/// <param name="ProcessName">进程名称</param>
/// <param name="Cwd">可读取的工作目录</param>
public sealed record HostSocketInodeEntry(ulong Inode, int Pid, string ProcessName, string? Cwd);

/// <summary>
/// 指定内核已授权的外部程序及其独立参数
/// </summary>
/// <param name="Executable">程序绝对路径</param>
/// <param name="Arguments">独立参数列表</param>
/// <param name="WorkingDirectory">工作目录</param>
/// <param name="TimeoutSeconds">最长执行秒数</param>
/// <param name="Uid">可选目标用户</param>
/// <param name="Gid">可选目标组</param>
public sealed record HostSdkExecPayload(string Executable, string[] Arguments, string WorkingDirectory = "/",
    int TimeoutSeconds = 30, int? Uid = null, int? Gid = null);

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
