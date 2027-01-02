using MistyBerry.HostBridge;

namespace MistyBerry.Kernel.Contracts;

/// <summary>
/// 描述受控工作区中的单个文件或目录条目
/// </summary>
/// <param name="Name">文件或目录名称</param>
/// <param name="RelativePath">相对于工作区根的规范化路径</param>
/// <param name="IsDirectory">是否为目录</param>
/// <param name="SizeBytes">文件字节大小 (目录为零)</param>
/// <param name="ModifiedAtMs">最后修改 UTC 毫秒时间戳</param>
/// <param name="Extension">小写文件扩展名</param>
public sealed record FileEntryDto(
    string Name,
    string RelativePath,
    bool IsDirectory,
    long SizeBytes,
    long ModifiedAtMs,
    string Extension);

/// <summary>
/// 描述受控工作区目录列表响应
/// </summary>
/// <param name="CurrentPath">当前所在相对路径</param>
/// <param name="RootPath">宿主机受控工作区物理根目录</param>
/// <param name="Items">子目录与文件列表</param>
public sealed record FileListResponse(
    string CurrentPath,
    string RootPath,
    FileEntryDto[] Items);

/// <summary>
/// 描述文本文件读取结果
/// </summary>
/// <param name="RelativePath">相对路径</param>
/// <param name="Content">UTF-8 文本内容</param>
/// <param name="SizeBytes">字节大小</param>
/// <param name="ModifiedAtMs">最后修改 UTC 毫秒时间戳</param>
public sealed record FileTextDto(
    string RelativePath,
    string Content,
    long SizeBytes,
    long ModifiedAtMs);

/// <summary>
/// 描述保存文本文件请求
/// </summary>
/// <param name="RelativePath">目标相对路径</param>
/// <param name="Content">要写入的 UTF-8 文本内容</param>
public sealed record SaveFileTextInput(
    string RelativePath,
    string Content);

/// <summary>
/// 描述新建目录请求
/// </summary>
/// <param name="RelativePath">要创建的目录相对路径</param>
public sealed record CreateDirectoryInput(
    string RelativePath);

/// <summary>
/// 描述重命名文件或目录请求
/// </summary>
/// <param name="SourcePath">源相对路径</param>
/// <param name="TargetName">同级新名称</param>
public sealed record RenameFileInput(
    string SourcePath,
    string TargetName);

/// <summary>
/// 描述 Base64 小文件上传请求
/// </summary>
/// <param name="DirectoryPath">目标目录相对路径</param>
/// <param name="FileName">上传文件名</param>
/// <param name="ContentBase64">文件内容 Base64 编码</param>
public sealed record UploadFileBase64Input(
    string DirectoryPath,
    string FileName,
    string ContentBase64);

/// <summary>
/// 描述创建或解压 ZIP 归档请求
/// </summary>
/// <param name="SourcePath">源路径 (压缩时为目标文件或目录, 解压时为 .zip 文件)</param>
/// <param name="TargetPath">输出路径 (压缩时为输出 .zip 路径, 解压时为目标目录)</param>
public sealed record ZipOperationInput(
    string SourcePath,
    string TargetPath);

/// <summary>
/// 描述已配置的对象存储桶逻辑挂载项
/// </summary>
/// <param name="Id">记录雪花标识</param>
/// <param name="Name">逻辑挂载显示名</param>
/// <param name="Provider">对象存储协议类型 (s3, r2, minio, oss)</param>
/// <param name="Endpoint">服务端点 URL</param>
/// <param name="BucketName">远端物理存储桶名</param>
/// <param name="Region">区域标识</param>
/// <param name="AccessKeyId">访问密钥 ID</param>
/// <param name="SecretKeyRef">关联密钥库引用键</param>
/// <param name="Prefix">逻辑路径前缀</param>
/// <param name="Enabled">是否启用挂载</param>
/// <param name="UpdatedAtMs">最后更新时间戳</param>
public sealed record StorageBucketDto(
    string Id,
    string Name,
    string Provider,
    string Endpoint,
    string BucketName,
    string Region,
    string AccessKeyId,
    string? SecretKeyRef,
    string Prefix,
    bool Enabled,
    long UpdatedAtMs);

/// <summary>
/// 描述新增或编辑对象存储桶挂载参数
/// </summary>
/// <param name="Name">逻辑挂载显示名</param>
/// <param name="Provider">对象存储协议类型</param>
/// <param name="Endpoint">服务端点 URL</param>
/// <param name="BucketName">远端物理存储桶名</param>
/// <param name="Region">区域标识</param>
/// <param name="AccessKeyId">访问密钥 ID</param>
/// <param name="SecretKeyRef">关联密钥库引用键</param>
/// <param name="Prefix">逻辑路径前缀</param>
/// <param name="Enabled">是否启用挂载</param>
public sealed record StorageBucketInput(
    string Name,
    string Provider,
    string Endpoint,
    string BucketName,
    string Region,
    string AccessKeyId,
    string? SecretKeyRef,
    string Prefix,
    bool Enabled);

/// <summary>
/// 描述对象存储桶挂载集合响应
/// </summary>
/// <param name="Items">对象存储桶列表</param>
public sealed record StorageBucketList(
    StorageBucketDto[] Items);

/// <summary>
/// 描述宿主机单个文件系统挂载点容量快照
/// </summary>
/// <param name="MountPoint">挂载路径</param>
/// <param name="DriveFormat">文件系统格式</param>
/// <param name="TotalBytes">总容量字节数</param>
/// <param name="UsedBytes">已用字节数</param>
/// <param name="AvailableBytes">可用字节数</param>
public sealed record HostMountUsageDto(
    string MountPoint,
    string DriveFormat,
    long TotalBytes,
    long UsedBytes,
    long AvailableBytes);

/// <summary>
/// 描述宿主机网卡吞吐速率快照
/// </summary>
/// <param name="Name">网卡接口名</param>
/// <param name="RxBytes">累计接收字节数</param>
/// <param name="TxBytes">累计发送字节数</param>
/// <param name="RxBytesPerSec">每秒接收字节速率</param>
/// <param name="TxBytesPerSec">每秒发送字节速率</param>
public sealed record HostNetThroughputDto(
    string Name,
    long RxBytes,
    long TxBytes,
    long RxBytesPerSec,
    long TxBytesPerSec);

/// <summary>
/// 描述宿主机硬件温度传感器读数
/// </summary>
/// <param name="Zone">传感器区域标识</param>
/// <param name="Label">传感器类型标签</param>
/// <param name="Celsius">当前摄氏温度</param>
public sealed record HostThermalSensorDto(
    string Zone,
    string Label,
    double Celsius);

/// <summary>
/// 描述宿主机单个活跃进程资源占用摘要
/// </summary>
/// <param name="Pid">进程 PID</param>
/// <param name="Name">进程短名称</param>
/// <param name="State">Linux 进程状态字符</param>
/// <param name="RssBytes">常驻物理内存字节数</param>
/// <param name="CpuPercent">采样窗口 CPU 占用百分比</param>
/// <param name="Command">命令行摘要</param>
/// <param name="IsProtected">是否受内核保护禁止终止</param>
public sealed record HostProcessItemDto(
    int Pid,
    string Name,
    string State,
    long RssBytes,
    double CpuPercent,
    string Command,
    bool IsProtected);

/// <summary>
/// 描述宿主机实时 CPU, 内存, 挂载点, 网卡, 温度与进程综合监控快照
/// </summary>
/// <param name="Hostname">宿主机名</param>
/// <param name="OsDescription">操作系统与内核描述</param>
/// <param name="UptimeSeconds">系统已运行秒数</param>
/// <param name="LogicalCores">逻辑 CPU 核心数</param>
/// <param name="CpuPercent">整体 CPU 使用率百分比</param>
/// <param name="Load1">1 分钟平均负载</param>
/// <param name="Load5">5 分钟平均负载</param>
/// <param name="Load15">15 分钟平均负载</param>
/// <param name="MemTotalBytes">物理内存总字节数</param>
/// <param name="MemUsedBytes">已用物理内存字节数</param>
/// <param name="MemAvailableBytes">可用物理内存字节数</param>
/// <param name="SwapTotalBytes">交换分区总字节数</param>
/// <param name="SwapUsedBytes">已用交换分区字节数</param>
/// <param name="Mounts">挂载点容量列表</param>
/// <param name="Interfaces">网卡吞吐列表</param>
/// <param name="Sensors">硬件温度传感器列表</param>
/// <param name="Processes">按资源排序的进程列表</param>
/// <param name="CollectedAtMs">采样 UTC 毫秒时间戳</param>
public sealed record HostResourcesSnapshotDto(
    string Hostname,
    string OsDescription,
    long UptimeSeconds,
    int LogicalCores,
    double CpuPercent,
    double Load1,
    double Load5,
    double Load15,
    long MemTotalBytes,
    long MemUsedBytes,
    long MemAvailableBytes,
    long SwapTotalBytes,
    long SwapUsedBytes,
    HostMountUsageDto[] Mounts,
    HostNetThroughputDto[] Interfaces,
    HostThermalSensorDto[] Sensors,
    HostProcessItemDto[] Processes,
    long CollectedAtMs);

/// <summary>
/// 描述向进程发送终止信号请求
/// </summary>
/// <param name="Signal">信号名 (SIGTERM 或 SIGKILL)</param>
public sealed record ProcessSignalInput(
    string Signal);

/// <summary>
/// 描述宿主机 systemd 服务列表响应
/// </summary>
/// <param name="Items">服务单元列表</param>
/// <param name="AgentConnected">是否经特权 HostAgent 采集</param>
/// <param name="TotalMemoryBytes">全部活跃服务占用内存字节汇总</param>
public sealed record HostServiceListResponse(
    HostServiceEntry[] Items,
    bool AgentConnected,
    long TotalMemoryBytes = 0);

/// <summary>
/// 描述宿主机服务单元尾部日志响应
/// </summary>
/// <param name="Unit">服务单元名</param>
/// <param name="Lines">日志行数组</param>
/// <param name="CollectedAtMs">采集时间戳</param>
public sealed record HostUnitLogsResponse(
    string Unit,
    string[] Lines,
    long CollectedAtMs);

/// <summary>
/// 描述宿主机 systemd 服务控制请求
/// </summary>
/// <param name="Action">控制动作 (start, stop, restart, enable, disable)</param>
public sealed record HostServiceActionInput(
    string Action);

/// <summary>
/// 描述宿主机 APT 软件包列表响应
/// </summary>
/// <param name="Items">软件包列表</param>
public sealed record AptPackageListResponse(
    HostAptPackageEntry[] Items);

/// <summary>
/// 描述宿主机 APT 软件源列表响应
/// </summary>
/// <param name="Items">软件源配置行列表</param>
public sealed record AptSourceListResponse(
    HostAptSourceEntry[] Items);

/// <summary>
/// 描述宿主机 APT 执行历史记录 DTO
/// </summary>
/// <param name="Id">记录标识</param>
/// <param name="Action">执行的动作</param>
/// <param name="PackageName">目标包名</param>
/// <param name="ActorUsername">执行管理员</param>
/// <param name="ExitCode">退出码</param>
/// <param name="Status">状态 (success 或 failed)</param>
/// <param name="OutputText">输出文本</param>
/// <param name="DurationMs">耗时毫秒数</param>
/// <param name="CreatedAtMs">执行时间戳</param>
public sealed record AptOperationLogDto(
    string Id,
    string Action,
    string PackageName,
    string ActorUsername,
    int ExitCode,
    string Status,
    string OutputText,
    long DurationMs,
    long CreatedAtMs);

/// <summary>
/// 描述宿主机 APT 执行历史列表响应
/// </summary>
/// <param name="Items">执行历史列表</param>
public sealed record AptOperationLogListResponse(
    AptOperationLogDto[] Items);

/// <summary>
/// 描述宿主机 journald 系统日志查询响应
/// </summary>
/// <param name="Entries">日志记录列表</param>
/// <param name="CollectedAtMs">查询时间戳</param>
public sealed record SystemJournalResponse(
    HostJournalEntry[] Entries,
    long CollectedAtMs);

/// <summary>
/// 描述宿主机开发运维工具链巡检响应
/// </summary>
/// <param name="Items">15 项工具探测结果</param>
/// <param name="OsDescription">系统发行版</param>
/// <param name="KernelVersion">内核版本</param>
/// <param name="Architecture">处理器架构</param>
/// <param name="AptSources">软件源列表</param>
public sealed record ToolchainInspectionResponse(
    HostToolchainEntry[] Items,
    string OsDescription,
    string KernelVersion,
    string Architecture,
    HostAptSourceEntry[] AptSources);

/// <summary>
/// 描述宿主机网卡 IP 地址与链路状态摘要
/// </summary>
/// <param name="Name">网卡名称</param>
/// <param name="Status">链路状态</param>
/// <param name="MacAddress">硬件 MAC 地址</param>
/// <param name="Addresses">绑定的 IPv4 与 IPv6 地址列表</param>
/// <param name="IsLoopback">是否为回环接口</param>
public sealed record NetworkInterfaceAddressDto(
    string Name,
    string Status,
    string MacAddress,
    string[] Addresses,
    bool IsLoopback);

/// <summary>
/// 描述宿主机单个 TCP 或 UDP 监听端口及所属进程快照
/// </summary>
/// <param name="Protocol">传输协议 (tcp, tcp6, udp, udp6)</param>
/// <param name="LocalAddress">绑定地址文本</param>
/// <param name="Port">监听端口号</param>
/// <param name="State">套接字状态名称</param>
/// <param name="Pid">所属进程 PID (无权限读取时为 null)</param>
/// <param name="ProcessName">所属进程名</param>
/// <param name="IsLoopback">是否仅绑定本地回环</param>
/// <param name="Cwd">监听进程工作目录</param>
public sealed record ListeningPortDto(
    string Protocol,
    string LocalAddress,
    int Port,
    string State,
    int? Pid,
    string ProcessName,
    bool IsLoopback,
    string? Cwd = null);

/// <summary>
/// 描述宿主机网络接口与监听端口综合快照响应
/// </summary>
/// <param name="Interfaces">网络接口列表</param>
/// <param name="ListeningPorts">监听端口列表</param>
/// <param name="DevPreviewOrigin">当前连接对应的 :83 开发预览源 Origin</param>
/// <param name="CollectedAtMs">采集时间戳</param>
public sealed record HostNetworkSnapshotDto(
    NetworkInterfaceAddressDto[] Interfaces,
    ListeningPortDto[] ListeningPorts,
    string DevPreviewOrigin,
    long CollectedAtMs);

/// <summary>
/// 描述签发 :83 本地开发预览单次引导票据请求
/// </summary>
/// <param name="Port">宿主机本地回环目标端口 (1024..65535)</param>
/// <param name="RedirectPath">兑换票据后自动跳转的相对路径</param>
public sealed record DevPreviewTicketInput(
    int Port,
    string? RedirectPath = "/");

/// <summary>
/// 描述已签发的 :83 本地开发预览单次票据响应
/// </summary>
/// <param name="Port">代理的目标本地端口</param>
/// <param name="Ticket">60 秒单次加密票据</param>
/// <param name="PreviewOrigin">动态对齐当前访问 IP 的 :83 Origin</param>
/// <param name="BootstrapUrl">可直接打开完成 Cookie 兑换与跳转的引导 URL</param>
/// <param name="ExpiresInSeconds">票据有效秒数</param>
public sealed record DevPreviewTicketDto(
    int Port,
    string Ticket,
    string PreviewOrigin,
    string BootstrapUrl,
    int ExpiresInSeconds);
