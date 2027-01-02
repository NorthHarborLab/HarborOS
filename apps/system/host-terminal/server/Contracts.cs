using System.Text.Json.Serialization;

namespace MistyBerry.Terminal.Server;

/// <summary>
/// 供桌面探测终端后端可用性的状态快照
/// </summary>
/// <param name="State">当前状态</param>
/// <param name="Version">应用版本</param>
internal sealed record Status(
    string State,
    string Version);

/// <summary>
/// 远程连接表单
/// </summary>
/// <param name="Name">主机名称</param>
/// <param name="Host">主机地址</param>
/// <param name="Username">登录名</param>
/// <param name="AuthType">认证方式</param>
/// <param name="Port">端口</param>
/// <param name="GroupName">分组</param>
/// <param name="SecretReference">凭据引用</param>
/// <param name="PassphraseSecretReference">私钥口令引用</param>
/// <param name="DefaultCwd">初始目录</param>
/// <param name="DefaultShell">默认解释器</param>
/// <param name="PinnedFingerprint">信任指纹</param>
/// <param name="Description">备注</param>
/// <param name="Tags">分组及标签</param>
/// <param name="Version">预期版本</param>
internal sealed record ProfileInput(
    string Name,
    string Host,
    string Username,
    string AuthType,
    int? Port,
    string? GroupName,
    string? SecretReference,
    string? PassphraseSecretReference,
    string? DefaultCwd,
    string? DefaultShell,
    string? PinnedFingerprint,
    string? Description,
    string[]? Tags,
    long? Version);

/// <summary>
/// 仅含凭据引用的远程主机档案
/// </summary>
/// <param name="Id">档案标识</param>
/// <param name="Name">主机名称</param>
/// <param name="GroupName">所属分组</param>
/// <param name="Host">主机地址</param>
/// <param name="Port">端口</param>
/// <param name="Username">登录名</param>
/// <param name="AuthType">认证方式</param>
/// <param name="SecretReference">凭据引用</param>
/// <param name="PassphraseSecretReference">口令引用</param>
/// <param name="DefaultCwd">初始目录</param>
/// <param name="DefaultShell">解释器</param>
/// <param name="PinnedFingerprint">绑定指纹</param>
/// <param name="Description">备注</param>
/// <param name="Tags">标签</param>
/// <param name="UpdatedAtMs">修改时间戳</param>
/// <param name="Version">乐观锁版本</param>
/// <param name="CreatedAt">创建时间</param>
/// <param name="UpdatedAt">更新时间</param>
/// <param name="LastProbedAt">探测时间</param>
/// <param name="LastProbeStatus">探测状态</param>
/// <param name="LastOsSummary">远程标识</param>
internal sealed record Profile(
    string Id,
    string Name,
    string GroupName,
    string Host,
    int Port,
    string Username,
    string AuthType,
    string SecretReference,
    string? PassphraseSecretReference,
    string? DefaultCwd,
    string? DefaultShell,
    string? PinnedFingerprint,
    string? Description,
    string[] Tags,
    long UpdatedAtMs,
    long Version,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? LastProbedAt,
    string? LastProbeStatus,
    string? LastOsSummary);

/// <summary>
/// 桌面终端主机目录
/// </summary>
/// <param name="Items">主机列表</param>
/// <param name="Total">总数</param>
/// <param name="LocalUsername">本机账号</param>
/// <param name="LocalHomePath">本机家目录</param>
/// <param name="AllowSudo">提权入口可用</param>
/// <param name="SudoElevated">已提权</param>
/// <param name="HostAgentConnected">代理状态</param>
/// <param name="CanConnect">允许连接</param>
/// <param name="CanManageRemote">允许管理</param>
internal sealed record HostList(
    Profile[] Items,
    int Total,
    string LocalUsername,
    string LocalHomePath,
    bool AllowSudo,
    bool SudoElevated,
    bool HostAgentConnected = true,
    bool CanConnect = true,
    bool CanManageRemote = true);

/// <summary>
/// 向调用方报告目标条目是否已经删除
/// </summary>
/// <param name="Deleted">删除成功标志</param>
internal sealed record DeleteResult(
    bool Deleted);

/// <summary>
/// 用于选择远程登录凭据的密钥引用
/// </summary>
/// <param name="Reference">引用键</param>
/// <param name="Label">显示名称</param>
internal sealed record SecretOption(
    string Reference,
    string Label);

/// <summary>
/// 主机信任确认
/// </summary>
/// <param name="TrustFingerprint">确认的指纹</param>
internal sealed record Trust(
    string? TrustFingerprint);

/// <summary>
/// 远程协议与主机密钥探测结果
/// </summary>
/// <param name="Reachable">协议可达</param>
/// <param name="TrustedHostKey">已信任公钥</param>
/// <param name="ServerFingerprint">当前指纹</param>
/// <param name="PinnedFingerprint">固定指纹</param>
/// <param name="HostKeyAlgorithm">主机公钥算法</param>
/// <param name="LatencyMs">握手耗时</param>
/// <param name="ErrorCode">异常代码</param>
/// <param name="Message">协议横幅</param>
/// <param name="Authenticated">是否完成登录</param>
/// <param name="OsPrettyName">操作系统</param>
/// <param name="KernelVersion">内核版本</param>
/// <param name="Architecture">处理器架构</param>
/// <param name="UptimeSummary">运行时间</param>
/// <param name="LoadAverage">平均负载</param>
internal sealed record ProbeResult(
    bool Reachable,
    bool TrustedHostKey,
    string? ServerFingerprint,
    string? PinnedFingerprint,
    string? HostKeyAlgorithm,
    long LatencyMs,
    string? ErrorCode,
    string Message,
    bool Authenticated = false,
    string? OsPrettyName = null,
    string? KernelVersion = null,
    string? Architecture = null,
    string? UptimeSummary = null,
    string? LoadAverage = null);

/// <summary>
/// 单次终端请求
/// </summary>
/// <param name="TargetKind">目标类型</param>
/// <param name="RemoteHostId">档案标识</param>
/// <param name="Sudo">请求提权</param>
/// <param name="Cwd">初始路径</param>
/// <param name="Shell">解释器</param>
/// <param name="Cols">列数</param>
/// <param name="Rows">行数</param>
/// <param name="TrustFingerprint">信任指纹</param>
internal sealed record LaunchInput(
    string TargetKind,
    string? RemoteHostId,
    bool? Sudo,
    string? Cwd,
    string? Shell,
    int? Cols,
    int? Rows,
    string? TrustFingerprint);

/// <summary>
/// 终端连接票据
/// </summary>
/// <param name="Ticket">随机值</param>
/// <param name="WsPath">套接字路径</param>
/// <param name="Title">会话标题</param>
/// <param name="TargetKind">目标类型</param>
/// <param name="ExpiresAt">失效时间</param>
internal sealed record TerminalTicket(
    string Ticket,
    string WsPath,
    string Title,
    string TargetKind,
    DateTimeOffset ExpiresAt);

/// <summary>
/// 终端双向文本消息
/// </summary>
/// <param name="Type">消息类型</param>
/// <param name="Data">终端数据</param>
/// <param name="Cols">列数</param>
/// <param name="Rows">行数</param>
/// <param name="Shell">解释器</param>
/// <param name="Title">会话标题</param>
/// <param name="ExitCode">退出码</param>
/// <param name="Timestamp">客户端时间戳</param>
/// <param name="Code">异常代码</param>
/// <param name="Message">异常消息</param>
internal sealed record TerminalWsFrame(
    string Type,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Data = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Cols = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Rows = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Shell = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Title = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ExitCode = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? Timestamp = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Code = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Message = null);

/// <summary>
/// 文件变更参数
/// </summary>
/// <param name="Path">目标路径</param>
/// <param name="Recursive">允许递归</param>
/// <param name="PermissionsOctal">八进制权限</param>
/// <param name="Content">文本内容</param>
/// <param name="ExpectedEtag">原内容摘要</param>
internal sealed record FileInput(
    string Path,
    bool Recursive = false,
    string? PermissionsOctal = null,
    string? Content = null,
    string? ExpectedEtag = null);

/// <summary>
/// 文件改名参数
/// </summary>
/// <param name="FromPath">源路径</param>
/// <param name="ToPath">新路径</param>
/// <param name="Overwrite">允许替换</param>
internal sealed record RenameInput(
    string FromPath,
    string ToPath,
    bool Overwrite = false);

/// <summary>
/// 文件操作结果
/// </summary>
/// <param name="Path">目标路径</param>
/// <param name="Deleted">已删除</param>
/// <param name="PermissionsOctal">八进制权限</param>
internal sealed record FileResult(
    string Path,
    bool Deleted = false,
    string? PermissionsOctal = null);

/// <summary>
/// 文本及版本信息
/// </summary>
/// <param name="Path">文件路径</param>
/// <param name="Content">文本内容</param>
/// <param name="Etag">内容摘要</param>
/// <param name="SizeBytes">字节数</param>
/// <param name="IsBinary">二进制标志</param>
/// <param name="IsTooLarge">超过上限</param>
internal sealed record TextFile(
    string Path,
    string Content,
    string Etag,
    long SizeBytes,
    bool IsBinary = false,
    bool IsTooLarge = false);

/// <summary>
/// 描述 SFTP 传输所连接的远程主机
/// </summary>
/// <param name="Id">主机标识</param>
/// <param name="Name">主机名称</param>
/// <param name="Host">主机地址</param>
/// <param name="Port">服务端口</param>
/// <param name="Username">登录账号</param>
/// <param name="AuthType">认证方式</param>
/// <param name="DefaultCwd">初始目录</param>
/// <param name="PinnedFingerprint">绑定指纹</param>
/// <param name="HasPinnedFingerprint">已绑定指纹</param>
internal sealed record SftpHost(
    string Id,
    string Name,
    string Host,
    int Port,
    string Username,
    string AuthType,
    string? DefaultCwd,
    string? PinnedFingerprint,
    bool HasPinnedFingerprint);

/// <summary>
/// 文件传输目录
/// </summary>
/// <param name="Items">主机集合</param>
/// <param name="LocalHomePath">本地根目录</param>
/// <param name="CanWrite">允许修改</param>
/// <param name="CanTransfer">允许传输</param>
internal sealed record SftpHosts(
    SftpHost[] Items,
    string LocalHomePath,
    bool CanWrite = true,
    bool CanTransfer = true);

/// <summary>
/// 表示终端文件浏览器中的单个文件或目录
/// </summary>
/// <param name="Name">文件名</param>
/// <param name="FullPath">绝对路径</param>
/// <param name="Kind">文件类型</param>
/// <param name="SizeBytes">文件字节数</param>
/// <param name="PermissionsOctal">八进制权限</param>
/// <param name="PermissionsSymbolic">字符权限</param>
/// <param name="OwnerUid">所属用户</param>
/// <param name="GroupGid">所属组</param>
/// <param name="UpdatedAt">修改时间</param>
/// <param name="IsSymlink">是否为链接</param>
internal sealed record Entry(
    string Name,
    string FullPath,
    string Kind,
    long SizeBytes,
    string PermissionsOctal,
    string PermissionsSymbolic,
    int? OwnerUid,
    int? GroupGid,
    DateTimeOffset? UpdatedAt,
    bool IsSymlink);

/// <summary>
/// 返回当前路径下可浏览的文件与子目录
/// </summary>
/// <param name="HostId">主机标识</param>
/// <param name="CurrentPath">当前目录</param>
/// <param name="ParentPath">上级目录</param>
/// <param name="Items">目录项</param>
internal sealed record Entries(
    string HostId,
    string CurrentPath,
    string? ParentPath,
    Entry[] Items);

/// <summary>
/// 本地快捷目录
/// </summary>
/// <param name="Id">目录标识</param>
/// <param name="Name">目录名称</param>
/// <param name="Path">本地路径</param>
/// <param name="Icon">图标</param>
internal sealed record Place(
    string Id,
    string Name,
    string Path,
    string Icon);

/// <summary>
/// 提供终端文件传输可选择的本地位置
/// </summary>
/// <param name="HostName">主机名</param>
/// <param name="OperatingSystem">操作系统</param>
/// <param name="HomePath">家目录</param>
/// <param name="SupportsUnixMode">支持文件权限</param>
/// <param name="BlockedReadPaths">不可读目录</param>
/// <param name="BlockedWritePaths">不可写目录</param>
/// <param name="Places">快捷目录</param>
/// <param name="Mounts">挂载点</param>
internal sealed record LocalPlaces(
    string HostName,
    string OperatingSystem,
    string HomePath,
    bool SupportsUnixMode,
    string[] BlockedReadPaths,
    string[] BlockedWritePaths,
    Place[] Places,
    string[] Mounts);

/// <summary>
/// 本机面板文件信息
/// </summary>
/// <param name="Path">完整路径</param>
/// <param name="ParentPath">父目录</param>
/// <param name="Name">文件名</param>
/// <param name="Extension">扩展名</param>
/// <param name="EntryKind">文件类型</param>
/// <param name="SizeBytes">文件长度</param>
/// <param name="UnixMode">权限位</param>
/// <param name="ModeText">字符权限</param>
/// <param name="ModeOctal">八进制权限</param>
/// <param name="IsHidden">隐藏文件</param>
/// <param name="ModifiedAt">修改时间</param>
/// <param name="IsReadOnly">只读标志</param>
/// <param name="Writable">可写标志</param>
/// <param name="SymlinkTarget">链接目标</param>
/// <param name="OwnerName">所有者</param>
/// <param name="GroupName">所属组</param>
/// <param name="ContentType">内容类型</param>
/// <param name="SizeIndexed">已统计大小</param>
/// <param name="RecursiveFileCount">文件数量</param>
/// <param name="RecursiveDirectoryCount">目录数量</param>
internal sealed record LocalEntry(
    string Path,
    string ParentPath,
    string Name,
    string Extension,
    string EntryKind,
    long SizeBytes,
    int? UnixMode,
    string ModeText,
    string ModeOctal,
    bool IsHidden,
    DateTimeOffset? ModifiedAt,
    bool IsReadOnly,
    bool Writable,
    string? SymlinkTarget = null,
    string OwnerName = "",
    string GroupName = "",
    string ContentType = "",
    bool SizeIndexed = false,
    int RecursiveFileCount = 0,
    int RecursiveDirectoryCount = 0);

/// <summary>
/// 本地目录分页
/// </summary>
/// <param name="CurrentPath">当前目录</param>
/// <param name="ParentPath">父目录</param>
/// <param name="Items">本页内容</param>
/// <param name="Total">总数</param>
/// <param name="Page">页码</param>
/// <param name="PageSize">页大小</param>
/// <param name="Breadcrumbs">路径导航</param>
/// <param name="Writable">可写标志</param>
/// <param name="BlockedReason">拒绝原因</param>
/// <param name="Indexed">已索引</param>
internal sealed record LocalList(
    string CurrentPath,
    string? ParentPath,
    LocalEntry[] Items,
    int Total,
    int Page,
    int PageSize,
    Crumb[] Breadcrumbs,
    bool Writable = true,
    string? BlockedReason = null,
    bool Indexed = false);

/// <summary>
/// 用于面包屑导航的单级路径与名称
/// </summary>
/// <param name="Name">名称</param>
/// <param name="Path">路径</param>
internal sealed record Crumb(
    string Name,
    string Path);

/// <summary>
/// 传输任务参数
/// </summary>
/// <param name="HostId">主机标识</param>
/// <param name="Direction">传输方向</param>
/// <param name="LocalPath">本地路径</param>
/// <param name="RemotePath">远程路径</param>
/// <param name="Overwrite">允许覆盖</param>
/// <param name="Resume">断点续传</param>
internal sealed record TransferInput(
    string HostId,
    string Direction,
    string LocalPath,
    string RemotePath,
    bool Overwrite = false,
    bool Resume = false);

/// <summary>
/// 传输任务快照
/// </summary>
/// <param name="Id">任务标识</param>
/// <param name="HostId">主机标识</param>
/// <param name="HostName">主机名称</param>
/// <param name="Direction">传输方向</param>
/// <param name="LocalPath">本地路径</param>
/// <param name="RemotePath">远程路径</param>
/// <param name="Status">任务状态</param>
/// <param name="CreatedAt">创建时间</param>
/// <param name="UpdatedAt">更新时间</param>
/// <param name="TotalBytes">总字节数</param>
/// <param name="TransferredBytes">已传输字节</param>
/// <param name="FilesTotal">文件总数</param>
/// <param name="FilesCompleted">已完成文件数</param>
/// <param name="SpeedBytesPerSec">每秒字节数</param>
/// <param name="ResumedFromBytes">续传起点</param>
/// <param name="Error">错误信息</param>
internal sealed record Transfer(
    string Id,
    string HostId,
    string HostName,
    string Direction,
    string LocalPath,
    string RemotePath,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    long TotalBytes = 0,
    long TransferredBytes = 0,
    int FilesTotal = 1,
    int FilesCompleted = 0,
    long SpeedBytesPerSec = 0,
    long ResumedFromBytes = 0,
    string? Error = null);

/// <summary>
/// 列出文件传输任务及其执行状态
/// </summary>
/// <param name="Items">任务列表</param>
internal sealed record Transfers(
    Transfer[] Items);

/// <summary>
/// 编译时生成全部终端协议的序列化元数据
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Status))]
[JsonSerializable(typeof(ProfileInput))]
[JsonSerializable(typeof(Profile))]
[JsonSerializable(typeof(HostList))]
[JsonSerializable(typeof(DeleteResult))]
[JsonSerializable(typeof(SecretOption))]
[JsonSerializable(typeof(Trust))]
[JsonSerializable(typeof(ProbeResult))]
[JsonSerializable(typeof(LaunchInput))]
[JsonSerializable(typeof(TerminalTicket))]
[JsonSerializable(typeof(TerminalWsFrame))]
[JsonSerializable(typeof(FileInput))]
[JsonSerializable(typeof(RenameInput))]
[JsonSerializable(typeof(FileResult))]
[JsonSerializable(typeof(TextFile))]
[JsonSerializable(typeof(SftpHost))]
[JsonSerializable(typeof(SftpHosts))]
[JsonSerializable(typeof(Entry))]
[JsonSerializable(typeof(Entries))]
[JsonSerializable(typeof(Place))]
[JsonSerializable(typeof(LocalPlaces))]
[JsonSerializable(typeof(LocalEntry))]
[JsonSerializable(typeof(LocalList))]
[JsonSerializable(typeof(Crumb))]
[JsonSerializable(typeof(TransferInput))]
[JsonSerializable(typeof(Transfer))]
[JsonSerializable(typeof(Transfers))]
[JsonSerializable(typeof(SecretOption[]))]
[JsonSerializable(typeof(string[]))]
internal partial class TerminalJson : JsonSerializerContext;
