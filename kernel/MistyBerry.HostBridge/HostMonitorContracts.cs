namespace MistyBerry.HostBridge;

/// <summary>
/// 表示宿主机资源与进程快照采样的筛选, 排序与返回上限参数
/// </summary>
/// <param name="Search">按进程名, 命令行, 用户名, 服务单元或 PID 匹配的可选过滤关键字</param>
/// <param name="User">按所属 Linux 用户名或数字 UID 精确过滤的可选条件</param>
/// <param name="State">按进程运行状态过滤的可选条件, 支持 all, running, sleeping, stopped, zombie 或单字母状态码</param>
/// <param name="SortBy">进程列表排序字段, 支持 cpu, memory, disk, pid, name 或 threads</param>
/// <param name="SortOrder">排序方向 asc 或 desc</param>
/// <param name="Limit">返回进程行数上限, 默认 300</param>
/// <param name="CallerPid">发起调用的内核进程 PID, 用于跨进程合并防自杀保护名单</param>
/// <param name="SummaryOnly">仅采集硬件指标, 跳过进程扫描</param>
/// <param name="Streaming">同一推送采样周期中允许复用整机计数器</param>
/// <param name="IncludeSensors">仅摘要模式下是否同时读取温度与显卡传感器</param>
public sealed record HostMonitorSnapshotQuery(
    string? Search = null,
    string? User = null,
    string? State = null,
    string? SortBy = null,
    string? SortOrder = null,
    int Limit = 300,
    int? CallerPid = null,
    bool SummaryOnly = false,
    bool Streaming = false,
    bool IncludeSensors = false);

/// <summary>
/// 表示从宿主机 Linux /proc 与 /sys 原生采样得到的全景硬件指标, 用户汇总与进程任务快照
/// </summary>
/// <param name="SampledAtUtc">本次快照采样的 UTC 时间戳 ISO 字符串</param>
/// <param name="HostAgentConnected">特权守护进程当前是否已连接</param>
/// <param name="ProtectedPids">禁止终止的核心系统与 MistyBerry 守护进程 PID 升序列表</param>
/// <param name="Cpu">整机与全部逻辑核心的 CPU 利用率与负载指标</param>
/// <param name="Memory">物理内存与 Swap 交换分区组成指标</param>
/// <param name="Disks">物理块设备实时读写吞吐, 活动时间百分比与挂载分区列表</param>
/// <param name="Networks">网络接口实时上下行速率, 地址与累计包计数列表</param>
/// <param name="Users">按宿主机 Linux 用户维度聚合的活跃进程资源汇总列表</param>
/// <param name="Processes">按当前筛选与排序规则截取后的进程列表</param>
/// <param name="TotalProcesses">命中当前筛选条件的进程总数</param>
/// <param name="Sensors">可用温度和图形设备读数, 宿主机无对应传感器时为 null</param>
public sealed record HostResourceSnapshot(
    string SampledAtUtc,
    bool HostAgentConnected,
    IReadOnlyList<int> ProtectedPids,
    HostCpuMetrics Cpu,
    HostMemoryMetrics Memory,
    IReadOnlyList<HostDiskMetrics> Disks,
    IReadOnlyList<HostNetworkMetrics> Networks,
    IReadOnlyList<HostUserResourceSummary> Users,
    IReadOnlyList<HostProcessSummary> Processes,
    int TotalProcesses,
    HostSensorMetrics? Sensors = null);

/// <summary>
/// 表示宿主机 CPU 型号, 拓扑, 整机及每逻辑核利用率与内核调度统计指标
/// </summary>
/// <param name="ModelName">处理器型号名称</param>
/// <param name="Architecture">处理器架构标识如 x86_64 或 aarch64</param>
/// <param name="PhysicalCores">物理核心数量</param>
/// <param name="LogicalProcessors">逻辑处理器总数量</param>
/// <param name="UtilizationPercent">整机总体 CPU 利用率百分比 0 至 100</param>
/// <param name="CurrentMhz">当前逻辑核心平均运行频率 MHz</param>
/// <param name="LoadAvg1">最近 1 分钟系统平均负载</param>
/// <param name="LoadAvg5">最近 5 分钟系统平均负载</param>
/// <param name="LoadAvg15">最近 15 分钟系统平均负载</param>
/// <param name="UptimeSeconds">宿主机连续运行秒数</param>
/// <param name="ProcessCount">整机当前进程总数</param>
/// <param name="RunningCount">当前处于运行态的进程数</param>
/// <param name="ThreadCount">整机全部进程线程总数</param>
/// <param name="ContextSwitchesPerSec">每秒内核上下文切换次数</param>
/// <param name="InterruptsPerSec">每秒硬件中断总次数</param>
/// <param name="Cores">按逻辑处理器序号排列的单核利用率与频率列表</param>
public sealed record HostCpuMetrics(
    string ModelName,
    string Architecture,
    int PhysicalCores,
    int LogicalProcessors,
    double UtilizationPercent,
    double CurrentMhz,
    double LoadAvg1,
    double LoadAvg5,
    double LoadAvg15,
    double UptimeSeconds,
    int ProcessCount,
    int RunningCount,
    int ThreadCount,
    double ContextSwitchesPerSec,
    double InterruptsPerSec,
    IReadOnlyList<HostCpuCoreMetrics> Cores);

/// <summary>
/// 表示单个逻辑处理器的实时利用率与运行频率
/// </summary>
/// <param name="Index">从 0 开始的逻辑核序号</param>
/// <param name="UtilizationPercent">该逻辑核实时 CPU 利用率百分比 0 至 100</param>
/// <param name="Mhz">该逻辑核当前运行频率 MHz</param>
public sealed record HostCpuCoreMetrics(
    int Index,
    double UtilizationPercent,
    double Mhz);

/// <summary>
/// 表示从 /proc/meminfo 解析的宿主机物理内存与 Swap 组成指标
/// </summary>
/// <param name="TotalBytes">物理总内存字节数</param>
/// <param name="UsedBytes">已使用内存字节数, 口径为 TotalBytes 减 AvailableBytes</param>
/// <param name="AvailableBytes">无需触发抖动即可分配的可用内存字节数</param>
/// <param name="FreeBytes">完全空闲的物理页内存字节数</param>
/// <param name="BuffersBytes">块设备缓冲区 Buffers 占用字节数</param>
/// <param name="CachedBytes">页缓存 Cached 与可回收内核 Slab SReclaimable 合计字节数</param>
/// <param name="SharedBytes">tmpfs 与共享内存 Shmem 占用字节数</param>
/// <param name="UtilizationPercent">物理内存使用率百分比 0 至 100</param>
/// <param name="SwapTotalBytes">Swap 交换空间总字节数</param>
/// <param name="SwapUsedBytes">已使用 Swap 交换空间字节数</param>
/// <param name="SwapFreeBytes">空闲 Swap 交换空间字节数</param>
public sealed record HostMemoryMetrics(
    long TotalBytes,
    long UsedBytes,
    long AvailableBytes,
    long FreeBytes,
    long BuffersBytes,
    long CachedBytes,
    long SharedBytes,
    double UtilizationPercent,
    long SwapTotalBytes,
    long SwapUsedBytes,
    long SwapFreeBytes);

/// <summary>
/// 表示宿主机单块物理磁盘的硬件元数据, 实时 I/O 吞吐速率, 活动时间百分比与关联挂载分区
/// </summary>
/// <param name="Name">内核块设备短名称如 nvme0n1 或 sda</param>
/// <param name="Model">磁盘硬件型号描述</param>
/// <param name="IsRotational">是否为机械旋转介质磁盘</param>
/// <param name="SizeBytes">块设备总字节容量</param>
/// <param name="ReadBytesPerSec">每秒读取字节速率</param>
/// <param name="WriteBytesPerSec">每秒写入字节速率</param>
/// <param name="ReadsPerSec">每秒完成读 I/O 次数</param>
/// <param name="WritesPerSec">每秒完成写 I/O 次数</param>
/// <param name="ActivePercent">基于 io_ticks 差分计算的设备繁忙活动时间百分比 0 至 100</param>
/// <param name="Mounts">归属于该物理磁盘的已挂载文件系统容量列表</param>
public sealed record HostDiskMetrics(
    string Name,
    string Model,
    bool IsRotational,
    long SizeBytes,
    double ReadBytesPerSec,
    double WriteBytesPerSec,
    double ReadsPerSec,
    double WritesPerSec,
    double ActivePercent,
    IReadOnlyList<HostDiskMountMetrics> Mounts);

/// <summary>
/// 表示物理磁盘上单个已挂载文件系统分区的空间占用快照
/// </summary>
/// <param name="Device">挂载源设备路径如 /dev/nvme0n1p2</param>
/// <param name="MountPoint">挂载目录路径如 / 或 /boot</param>
/// <param name="FileSystem">文件系统类型如 ext4, xfs 或 vfat</param>
/// <param name="TotalBytes">分区总字节容量</param>
/// <param name="UsedBytes">分区已用字节容量</param>
/// <param name="AvailableBytes">非特权用户可用空闲字节容量</param>
/// <param name="UtilizationPercent">分区空间使用率百分比 0 至 100</param>
public sealed record HostDiskMountMetrics(
    string Device,
    string MountPoint,
    string FileSystem,
    long TotalBytes,
    long UsedBytes,
    long AvailableBytes,
    double UtilizationPercent);

/// <summary>
/// 表示宿主机单张网络适配器的链路状态, IP 地址, 实时上下行吞吐与累计收发统计
/// </summary>
/// <param name="Name">网卡接口名如 enp42s0, wg99, docker0 或 lo</param>
/// <param name="IsUp">网卡当前是否处于活动启用状态</param>
/// <param name="IsLoopback">是否为本地回环网卡</param>
/// <param name="MacAddress">链路层硬件 MAC 地址, 无硬件地址时为空字符串</param>
/// <param name="Ipv4Addresses">绑定的单播 IPv4 地址列表</param>
/// <param name="Ipv6Addresses">绑定的单播 IPv6 地址列表</param>
/// <param name="SpeedMbps">协商链路速率 Mbps, 虚拟网卡未知时为 0</param>
/// <param name="Mtu">最大传输单元字节数</param>
/// <param name="RxBytesPerSec">每秒接收字节速率</param>
/// <param name="TxBytesPerSec">每秒发送字节速率</param>
/// <param name="RxTotalBytes">累计接收总字节数</param>
/// <param name="TxTotalBytes">累计发送总字节数</param>
/// <param name="RxPackets">累计接收数据包总数</param>
/// <param name="TxPackets">累计发送数据包总数</param>
/// <param name="IsPhysical">网卡具有内核关联的硬件设备且不是回环接口</param>
public sealed record HostNetworkMetrics(
    string Name,
    bool IsUp,
    bool IsLoopback,
    string MacAddress,
    IReadOnlyList<string> Ipv4Addresses,
    IReadOnlyList<string> Ipv6Addresses,
    long SpeedMbps,
    int Mtu,
    double RxBytesPerSec,
    double TxBytesPerSec,
    long RxTotalBytes,
    long TxTotalBytes,
    long RxPackets,
    long TxPackets,
    bool IsPhysical = false)
{
    /// <summary>
    /// 接口未关联真实硬件或属于虚拟网络设备
    /// </summary>
    public bool IsVirtual => !IsPhysical;
}

/// <summary>
/// 汇总可读取的温度通道及图形设备
/// </summary>
/// <param name="Temperatures">内核可用的温度通道</param>
/// <param name="Gpus">按 DRM 卡编号识别的图形设备</param>
public sealed record HostSensorMetrics(HostTemperature[] Temperatures, HostGpuMetrics[] Gpus);

/// <summary>
/// 标识单个温度通道及其瞬时读数
/// </summary>
/// <param name="Id">内核设备与通道组合标识</param>
/// <param name="Label">芯片及测温点名称</param>
/// <param name="Celsius">摄氏温度</param>
public sealed record HostTemperature(string Id, string Label, double Celsius);

/// <summary>
/// 提供图形设备驱动公开的实时指标, 缺失读数保留为空
/// </summary>
/// <param name="Id">DRM 主设备名</param>
/// <param name="Name">显卡厂商和设备型号或硬件编号</param>
/// <param name="Vendor">显卡厂商名称</param>
/// <param name="Device">设备硬件编号</param>
/// <param name="Driver">内核驱动名</param>
/// <param name="UtilizationPercent">设备忙碌时间百分比</param>
/// <param name="MemoryUsedBytes">已用显存字节数</param>
/// <param name="MemoryTotalBytes">显存总字节数</param>
/// <param name="TemperatureCelsius">显卡传感器摄氏温度</param>
public sealed record HostGpuMetrics(
    string Id,
    string Name,
    string Vendor,
    string Device,
    string Driver,
    double? UtilizationPercent,
    long? MemoryUsedBytes,
    long? MemoryTotalBytes,
    double? TemperatureCelsius);

/// <summary>
/// 表示按宿主机 Linux 用户维度聚合的活跃进程, 线程, CPU 与常驻内存统计
/// </summary>
/// <param name="Username">Linux 用户名, 未登记时回退数字 UID 字符串</param>
/// <param name="Uid">Linux 数字用户标识</param>
/// <param name="ProcessCount">该用户名下的活跃进程总数</param>
/// <param name="ThreadCount">该用户名下全部进程的线程合计数</param>
/// <param name="CpuPercent">该用户名下全部进程占整机 CPU 的百分比合计</param>
/// <param name="MemoryRssBytes">该用户名下全部进程的常驻内存 RSS 字节合计</param>
/// <param name="MemoryPercent">该用户名下常驻内存占整机物理总内存的百分比</param>
public sealed record HostUserResourceSummary(
    string Username,
    int Uid,
    int ProcessCount,
    int ThreadCount,
    double CpuPercent,
    long MemoryRssBytes,
    double MemoryPercent);

/// <summary>
/// 表示宿主机任务表中单个进程的实时资源消耗, 归属身份与保护状态摘要
/// </summary>
/// <param name="Pid">进程数字标识 PID</param>
/// <param name="Ppid">父进程数字标识 PPID</param>
/// <param name="Name">进程短名称 comm</param>
/// <param name="State">规范化进程状态如 running, sleeping, disk-sleep, stopped, zombie 或 idle</param>
/// <param name="Username">所属 Linux 用户名</param>
/// <param name="Uid">所属 Linux 数字 UID</param>
/// <param name="CpuPercent">与 MistyBerry Resources 口径一致的整机归一化 CPU 占用百分比 0 至 100</param>
/// <param name="MemoryRssBytes">进程常驻物理内存集 RSS 字节数</param>
/// <param name="MemoryPercent">进程常驻物理内存占整机总内存百分比 0 至 100</param>
/// <param name="MemorySharedBytes">共享常驻内存字节数</param>
/// <param name="MemoryVmsBytes">进程虚拟地址空间大小 VMS 字节数</param>
/// <param name="DiskReadBytesPerSec">进程每秒磁盘读取字节速率, 无权限读取 /proc/pid/io 时为 null</param>
/// <param name="DiskWriteBytesPerSec">进程每秒磁盘写入字节速率, 无权限读取 /proc/pid/io 时为 null</param>
/// <param name="Threads">进程内活动线程数</param>
/// <param name="Nice">Linux 调度谦让度 nice 值 -20 至 19</param>
/// <param name="StartTimeUtc">进程启动时间 UTC ISO 字符串</param>
/// <param name="CpuTimeSeconds">进程累计消耗的用户态加内核态 CPU 总秒数</param>
/// <param name="UnitName">从 cgroup 提取的关联 systemd 服务单元名如 nginx.service, 未匹配时为 null</param>
/// <param name="CommandLine">最多 4096 字节的启动命令行, 内核线程回退带方括号进程名</param>
/// <param name="StartTimeTicks">进程启动时的系统时钟滴答数</param>
/// <param name="IsProtected">是否命中核心系统进程或 MistyBerry 守护进程防自杀保护名单</param>
public sealed record HostProcessSummary(
    int Pid,
    int Ppid,
    string Name,
    string State,
    string Username,
    int Uid,
    double CpuPercent,
    long MemoryRssBytes,
    double MemoryPercent,
    long MemoryVmsBytes,
    long MemorySharedBytes,
    double? DiskReadBytesPerSec,
    double? DiskWriteBytesPerSec,
    int Threads,
    int Nice,
    string? StartTimeUtc,
    double CpuTimeSeconds,
    string? UnitName,
    string CommandLine,
    ulong StartTimeTicks,
    bool IsProtected);

/// <summary>
/// 表示单个宿主机进程的完整诊断详情, 扁平包含任务表全部字段及可执行路径, 工作目录与句柄统计
/// </summary>
/// <param name="Pid">进程数字标识 PID</param>
/// <param name="Ppid">父进程数字标识 PPID</param>
/// <param name="Name">进程短名称 comm</param>
/// <param name="State">规范化进程状态</param>
/// <param name="Username">所属 Linux 用户名</param>
/// <param name="Uid">所属 Linux 数字 UID</param>
/// <param name="CpuPercent">整机归一化 CPU 占用百分比 0 至 100</param>
/// <param name="MemoryRssBytes">常驻物理内存 RSS 字节数</param>
/// <param name="MemoryPercent">常驻内存占整机总内存百分比</param>
/// <param name="MemoryVmsBytes">虚拟内存大小 VMS 字节数</param>
/// <param name="MemorySharedBytes">共享内存页字节数</param>
/// <param name="DiskReadBytesPerSec">每秒磁盘读取字节速率</param>
/// <param name="DiskWriteBytesPerSec">每秒磁盘写入字节速率</param>
/// <param name="DiskReadTotalBytes">累计磁盘读取总字节数, 无权限时为 null</param>
/// <param name="DiskWriteTotalBytes">累计磁盘写入总字节数, 无权限时为 null</param>
/// <param name="Threads">进程活动线程数</param>
/// <param name="Nice">进程调度 nice 值</param>
/// <param name="StartTimeUtc">进程启动时间 UTC ISO 字符串</param>
/// <param name="CpuTimeSeconds">累计消耗 CPU 总秒数</param>
/// <param name="UnitName">关联的 systemd 服务单元名</param>
/// <param name="CommandLine">最多 4096 字节的启动命令行</param>
/// <param name="ExecutablePath">解析 /proc/pid/exe 得到的可执行文件绝对路径, 无权限或内核线程为 null</param>
/// <param name="Cwd">解析 /proc/pid/cwd 得到的当前工作目录绝对路径, 无权限时为 null</param>
/// <param name="OpenFileDescriptors">当前打开的文件描述符 FD 数量, 无权限时为 null</param>
/// <param name="StartTimeTicks">进程启动时的系统时钟滴答数</param>
/// <param name="IsProtected">是否受核心防自杀黑名单保护</param>
public sealed record HostProcessDetail(
    int Pid,
    int Ppid,
    string Name,
    string State,
    string Username,
    int Uid,
    double CpuPercent,
    long MemoryRssBytes,
    double MemoryPercent,
    long MemoryVmsBytes,
    long MemorySharedBytes,
    double? DiskReadBytesPerSec,
    double? DiskWriteBytesPerSec,
    long? DiskReadTotalBytes,
    long? DiskWriteTotalBytes,
    int Threads,
    int Nice,
    string? StartTimeUtc,
    double CpuTimeSeconds,
    string? UnitName,
    string CommandLine,
    string? ExecutablePath,
    string? Cwd,
    int? OpenFileDescriptors,
    ulong StartTimeTicks,
    bool IsProtected);

/// <summary>
/// 查询指定进程的诊断信息
/// </summary>
/// <param name="Pid">目标进程号</param>
/// <param name="CallerPid">调用端进程号</param>
public sealed record HostProcessDetailQuery(int Pid, int? CallerPid = null);

/// <summary>
/// 调整进程优先级时传递内核已验证的操作身份
/// </summary>
/// <param name="Pid">目标进程号</param>
/// <param name="Nice">新调度值</param>
/// <param name="ActorUid">登录用户编号</param>
/// <param name="Sudo">内核是否已核验短时提权</param>
/// <param name="CallerPid">调用端进程号</param>
public sealed record HostProcessPriorityPayload(int Pid, int Nice, int ActorUid = -1, bool Sudo = false, int? CallerPid = null);

/// <summary>
/// 表示调整宿主机进程 nice 调度优先级操作的结果
/// </summary>
/// <param name="Pid">目标进程 PID</param>
/// <param name="Nice">生效的新 nice 调度值</param>
/// <param name="Ok">系统调用是否执行成功</param>
public sealed record HostProcessPriorityResult(
    int Pid,
    int Nice,
    bool Ok);
