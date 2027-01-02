namespace MistyBerry.HostBridge;

/// <summary>
/// 描述发往宿主机守护进程的进程信号请求载荷
/// </summary>
/// <param name="Pid">目标操作系统进程号</param>
/// <param name="Signal">信号名称 (SIGTERM 或 SIGKILL)</param>
public sealed record HostProcessSignalPayload(
    int Pid,
    string Signal);

/// <summary>
/// 描述宿主机 systemd 单元列表查询请求载荷
/// </summary>
/// <param name="Search">可选单元名或描述关键字</param>
/// <param name="ActiveState">可选激活状态筛选</param>
public sealed record HostServiceQueryPayload(
    string? Search = null,
    string? ActiveState = null);

/// <summary>
/// 描述单个宿主机 systemd 服务单元状态快照
/// </summary>
/// <param name="Unit">完整单元名称 (如 ssh.service)</param>
/// <param name="LoadState">单元加载状态</param>
/// <param name="ActiveState">当前激活状态</param>
/// <param name="SubState">运行子状态</param>
/// <param name="Description">服务说明文本</param>
/// <param name="EnabledState">开机自启配置状态</param>
/// <param name="MainPid">当前主进程 PID</param>
/// <param name="MemoryCurrentBytes">当前 cgroup 或进程常驻内存字节数</param>
/// <param name="CpuUsageNanoseconds">累计 CPU 纳秒数</param>
/// <param name="CpuUsagePercent">实时差分计算得到的 CPU 使用率百分比</param>
/// <param name="ActiveSince">服务本次进入活跃状态的 UTC ISO8601 时间戳</param>
public sealed record HostServiceEntry(
    string Unit,
    string LoadState,
    string ActiveState,
    string SubState,
    string Description,
    string EnabledState,
    int MainPid = 0,
    long? MemoryCurrentBytes = null,
    long? CpuUsageNanoseconds = null,
    double? CpuUsagePercent = null,
    string? ActiveSince = null);

/// <summary>
/// 描述宿主机 systemd 单元详情读取请求载荷
/// </summary>
/// <param name="Unit">目标单元名称</param>
public sealed record HostServiceDetailPayload(
    string Unit);

/// <summary>
/// 描述单个宿主机 systemd 服务单元详情与 Unit 配置文件正文
/// </summary>
/// <param name="Service">服务运行状态与实时资源指标</param>
/// <param name="FragmentPath">Unit 文件路径</param>
/// <param name="ExecMainStatus">主进程最近退出码</param>
/// <param name="CpuTimeMs">累计 CPU 毫秒数</param>
/// <param name="UnitFileContent">Unit 配置文件正文</param>
public sealed record HostServiceDetailEntry(
    HostServiceEntry Service,
    string? FragmentPath,
    int? ExecMainStatus,
    long? CpuTimeMs,
    string UnitFileContent);

/// <summary>
/// 描述宿主机 systemd 单元日志读取请求载荷
/// </summary>
/// <param name="Unit">目标单元名称</param>
/// <param name="Lines">读取尾部行数上限</param>
public sealed record HostServiceLogsPayload(
    string Unit,
    int Lines = 120);

/// <summary>
/// 描述宿主机 systemd 单元状态变更请求载荷
/// </summary>
/// <param name="Unit">目标单元名称</param>
/// <param name="Action">执行动作 (start, stop, restart, reload, enable, disable, daemon-reload)</param>
public sealed record HostServiceActionPayload(
    string Unit,
    string Action);

/// <summary>
/// 描述宿主机命令执行结果载荷
/// </summary>
/// <param name="Ok">命令退出码是否为零</param>
/// <param name="Target">操作目标标识</param>
/// <param name="Action">执行的动作名称</param>
/// <param name="ExitCode">子进程退出码</param>
/// <param name="Output">合并标准输出与错误文本</param>
/// <param name="DurationMs">命令执行毫秒耗时</param>
public sealed record HostActionResultPayload(
    bool Ok,
    string Target,
    string Action,
    int ExitCode,
    string Output,
    long DurationMs);

/// <summary>
/// 描述宿主机 APT 软件包查询请求载荷
/// </summary>
/// <param name="Filter">查询范围 (installed 或 upgradable)</param>
/// <param name="Search">包名搜索词</param>
/// <param name="Limit">返回最大条数</param>
public sealed record HostAptQueryPayload(
    string Filter = "installed",
    string? Search = null,
    int Limit = 200);

/// <summary>
/// 描述单个 Debian 或 Ubuntu 软件包状态条目
/// </summary>
/// <param name="Name">软件包名称</param>
/// <param name="Version">当前已安装版本</param>
/// <param name="CandidateVersion">仓库候选更新版本</param>
/// <param name="Architecture">目标 CPU 架构</param>
/// <param name="Status">安装状态标识</param>
/// <param name="Summary">简短软件包说明</param>
/// <param name="Upgradable">是否存在可用升级</param>
public sealed record HostAptPackageEntry(
    string Name,
    string Version,
    string CandidateVersion,
    string Architecture,
    string Status,
    string Summary,
    bool Upgradable);

/// <summary>
/// 描述宿主机单条 APT 软件源配置行
/// </summary>
/// <param name="FilePath">所属源配置文件路径</param>
/// <param name="Entry">有效软件源配置文本</param>
public sealed record HostAptSourceEntry(
    string FilePath,
    string Entry);

/// <summary>
/// 描述宿主机非交互 APT 变更请求载荷
/// </summary>
/// <param name="Action">动作类型 (update, install, remove, upgrade)</param>
/// <param name="PackageName">目标软件包名 (update 与 upgrade 时可为空)</param>
public sealed record HostAptActionPayload(
    string Action,
    string? PackageName = null);

/// <summary>
/// 描述单个待核验或自动安装的宿主机 APT 依赖包规格
/// </summary>
/// <param name="Package">Debian 软件包名称</param>
/// <param name="MinVersion">可选最低版本要求</param>
public sealed record HostAptDependencySpec(
    string Package,
    string? MinVersion = null);

/// <summary>
/// 描述单个宿主机 APT 依赖包的当前安装状态与版本满足结果
/// </summary>
/// <param name="Package">Debian 软件包名称</param>
/// <param name="MinVersion">要求的最低版本</param>
/// <param name="Installed">宿主机当前是否处于已安装状态</param>
/// <param name="InstalledVersion">宿主机当前已安装版本</param>
/// <param name="Satisfied">是否已满足安装与最低版本要求</param>
public sealed record HostAptDependencyStatus(
    string Package,
    string? MinVersion,
    bool Installed,
    string? InstalledVersion,
    bool Satisfied);

/// <summary>
/// 描述宿主机批量检查并自动通过 APT 安装缺失或低版本依赖包的执行结果
/// </summary>
/// <param name="AllSatisfied">执行完成后全部依赖及版本要求是否均已满足</param>
/// <param name="InstalledOrUpgradedPackages">本次触发 apt-get 安装或升级的包名列表</param>
/// <param name="Statuses">执行后的逐项依赖状态清单</param>
/// <param name="ExitCode">底层 apt-get 退出码 (无需安装时为零)</param>
/// <param name="Output">合并的 apt-get update/install 终端输出日志</param>
/// <param name="DurationMs">总耗时毫秒数</param>
public sealed record HostAptSatisfyPayload(
    bool AllSatisfied,
    string[] InstalledOrUpgradedPackages,
    HostAptDependencyStatus[] Statuses,
    int ExitCode,
    string Output,
    long DurationMs);

/// <summary>
/// 描述宿主机 journald 系统日志查询请求载荷
/// </summary>
/// <param name="Unit">可选服务单元名筛选</param>
/// <param name="Priority">可选最高日志级别 (err, warning, info 等)</param>
/// <param name="Search">可选消息关键字筛选</param>
/// <param name="Lines">返回尾部行数上限</param>
public sealed record HostJournalQueryPayload(
    string? Unit = null,
    string? Priority = null,
    string? Search = null,
    int Lines = 200);

/// <summary>
/// 描述单条宿主机 journald 日志记录
/// </summary>
/// <param name="TimestampMs">日志 UTC 毫秒时间戳</param>
/// <param name="Unit">产生日志的单元或标识</param>
/// <param name="Priority">日志严重级别文本</param>
/// <param name="Pid">产生日志的进程号</param>
/// <param name="Message">日志正文</param>
public sealed record HostJournalEntry(
    long TimestampMs,
    string Unit,
    string Priority,
    int Pid,
    string Message);

/// <summary>
/// 描述宿主机 journald 磁盘空间回收请求载荷
/// </summary>
/// <param name="MaxSizeMb">回收后保留的最大日志容量 (MB)</param>
public sealed record HostJournalVacuumPayload(
    int MaxSizeMb);

/// <summary>
/// 描述宿主机单项开发与运维工具链探测结果
/// </summary>
/// <param name="Name">工具命令名称</param>
/// <param name="Category">所属功能分组</param>
/// <param name="Installed">宿主机是否已安装</param>
/// <param name="BinaryPath">解析出的可执行文件绝对路径</param>
/// <param name="Version">探测到的单行版本摘要</param>
public sealed record HostToolchainEntry(
    string Name,
    string Category,
    bool Installed,
    string BinaryPath,
    string Version);
