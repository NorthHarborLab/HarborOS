using System.Text.Json.Serialization;

namespace MistyBerry.Backup.Server;

/// <summary>
/// 服务运行状态
/// </summary>
/// <param name="Status">服务状态</param>
/// <param name="Version">软件版本</param>
internal sealed record RuntimeStatus(
    string Status,
    string Version);

/// <summary>
/// 删除操作结果
/// </summary>
/// <param name="Deleted">是否已删除</param>
/// <param name="Id">对象标识</param>
internal sealed record Deletion(
    bool Deleted,
    string Id);

/// <summary>
/// 创建本地加密备份的参数
/// </summary>
/// <param name="Name">名称</param>
/// <param name="IncludeDatabases">包含数据库</param>
/// <param name="SelectedDatabases">选择的数据库</param>
/// <param name="ExtraPaths">附加路径</param>
/// <param name="ExcludePatterns">排除规则</param>
/// <param name="SymlinkPolicy">链接策略</param>
/// <param name="EncryptionMode">加密模式</param>
/// <param name="Password">用户口令</param>
/// <param name="DestinationKind">存储类型</param>
/// <param name="RetentionKeepLatest">保留份数</param>
/// <param name="Passphrase">兼容口令</param>
/// <param name="IncludeWorkspace">包含工作区</param>
internal sealed record BackupInput(
    string? Name = null,
    bool IncludeDatabases = true,
    string[]? SelectedDatabases = null,
    string[]? ExtraPaths = null,
    string[]? ExcludePatterns = null,
    string SymlinkPolicy = "skip",
    string? EncryptionMode = null,
    string? Password = null,
    string DestinationKind = "local",
    int? RetentionKeepLatest = null,
    string? Passphrase = null,
    bool? IncludeWorkspace = null);

/// <summary>
/// 核验加密归档的口令
/// </summary>
/// <param name="Password">备份口令</param>
/// <param name="Passphrase">兼容口令</param>
internal sealed record VerifyInput(
    string? Password = null,
    string? Passphrase = null);

/// <summary>
/// 已归档的备份元数据
/// </summary>
/// <param name="Id">备份标识</param>
/// <param name="Name">名称</param>
/// <param name="FileName">文件名</param>
/// <param name="SizeBytes">归档大小</param>
/// <param name="Sha256">归档摘要</param>
/// <param name="IncludedDatabases">快照数据库</param>
/// <param name="IncludedPaths">收录路径</param>
/// <param name="EntryCount">条目数</param>
/// <param name="Verified">是否通过验证</param>
/// <param name="CreatedAt">创建时间</param>
/// <param name="CreatedBy">创建账号</param>
/// <param name="EncryptionMode">加密模式</param>
/// <param name="DestinationKind">存储类型</param>
/// <param name="ExcludePatterns">排除规则</param>
/// <param name="PlanId">来源方案</param>
/// <param name="TriggerKind">触发方式</param>
internal sealed record BackupItem(
    string Id,
    string Name,
    string FileName,
    long SizeBytes,
    string Sha256,
    string[] IncludedDatabases,
    string[] IncludedPaths,
    int EntryCount,
    bool Verified,
    DateTimeOffset CreatedAt,
    string CreatedBy,
    string EncryptionMode,
    string DestinationKind,
    string[] ExcludePatterns,
    string? PlanId,
    string TriggerKind);

/// <summary>
/// 备份仓库与可用数据源
/// </summary>
/// <param name="CanManage">允许管理</param>
/// <param name="BackupRootPath">仓库路径</param>
/// <param name="DetectedSqliteDatabases">检测到的数据库</param>
/// <param name="TotalSizeBytes">归档总大小</param>
/// <param name="Items">备份列表</param>
/// <param name="Total">总数</param>
/// <param name="TpmAvailable">硬件可用状态</param>
/// <param name="MaxSourceBytes">源大小上限</param>
/// <param name="PlansCount">方案数量</param>
/// <param name="EnabledPlansCount">启用方案数量</param>
internal sealed record BackupList(
    bool CanManage,
    string BackupRootPath,
    string[] DetectedSqliteDatabases,
    long TotalSizeBytes,
    BackupItem[] Items,
    int Total,
    bool TpmAvailable,
    int MaxSourceBytes,
    int PlansCount,
    int EnabledPlansCount);

/// <summary>
/// 磁盘摘要与归档认证结果
/// </summary>
/// <param name="Id">备份标识</param>
/// <param name="Valid">是否有效</param>
/// <param name="ActualSha256">实际摘要</param>
/// <param name="ExpectedSha256">记录摘要</param>
/// <param name="EntryCount">条目数量</param>
/// <param name="Entries">条目名称</param>
/// <param name="Message">核验说明</param>
internal sealed record Verification(
    string Id,
    bool Valid,
    string ActualSha256,
    string ExpectedSha256,
    int EntryCount,
    string[] Entries,
    string Message);

/// <summary>
/// 归档内部的恢复清单
/// </summary>
/// <param name="Id">归档标识</param>
/// <param name="Name">备份名称</param>
/// <param name="CreatedAtMs">创建时间</param>
/// <param name="EncryptionMode">加密方式</param>
/// <param name="IncludedDatabases">数据库快照</param>
/// <param name="IncludedPaths">来源路径</param>
/// <param name="SkippedFiles">跳过文件数</param>
internal sealed record Metadata(
    string Id,
    string Name,
    long CreatedAtMs,
    string EncryptionMode,
    string[] IncludedDatabases,
    string[] IncludedPaths,
    int SkippedFiles);

/// <summary>
/// 可备份的宿主机文件或目录
/// </summary>
/// <param name="Name">名称</param>
/// <param name="FullPath">完整路径</param>
/// <param name="IsDirectory">是否目录</param>
/// <param name="IsSymlink">是否链接</param>
/// <param name="SizeBytes">文件大小</param>
/// <param name="LastModifiedAt">修改时间</param>
internal sealed record FsEntry(
    string Name,
    string FullPath,
    bool IsDirectory,
    bool IsSymlink,
    long SizeBytes,
    DateTimeOffset LastModifiedAt);

/// <summary>
/// 目录浏览结果
/// </summary>
/// <param name="CurrentPath">当前路径</param>
/// <param name="ParentPath">上级目录</param>
/// <param name="Entries">目录内容</param>
internal sealed record Listing(
    string CurrentPath,
    string? ParentPath,
    FsEntry[] Entries);

/// <summary>
/// 无明文的密钥选项
/// </summary>
/// <param name="Reference">密钥引用</param>
/// <param name="DisplayName">显示名称</param>
/// <param name="Keys">字段名称</param>
/// <param name="UpdatedAt">更新时间</param>
internal sealed record SecretOption(
    string Reference,
    string DisplayName,
    string[] Keys,
    DateTimeOffset UpdatedAt);

/// <summary>
/// 可用备份目标和密钥信息
/// </summary>
/// <param name="BlockDevices">块设备</param>
/// <param name="OssBuckets">对象存储桶</param>
/// <param name="SftpHosts">远程主机</param>
/// <param name="SecretOptions">密钥列表</param>
/// <param name="TpmAvailable">硬件可用状态</param>
/// <param name="TpmDetails">硬件说明</param>
internal sealed record Targets(
    string[] BlockDevices,
    string[] OssBuckets,
    string[] SftpHosts,
    SecretOption[] SecretOptions,
    bool TpmAvailable,
    string TpmDetails);

/// <summary>
/// 可持久化的本地备份方案, 口令仅保存密钥引用
/// </summary>
internal sealed record Plan
{
    /// <summary>
    /// 兼容按秒指定的间隔
    /// </summary>
    public int? IntervalSeconds { get; init; }

    /// <summary>
    /// 兼容创建归档使用的源路径字段
    /// </summary>
    public string[]? ExtraPaths { get; init; }

    /// <summary>
    /// 兼容按份数指定的保留策略
    /// </summary>
    public int? RetentionCount { get; init; }

    /// <summary>
    /// 用于区分不同备份方案的显示名称
    /// </summary>
    public string Name { get; init; } = "";

    /// <summary>
    /// 指示当前备份方案是否启用
    /// </summary>
    public bool Enabled { get; init; } = true;

    /// <summary>
    /// 是否备份数据库
    /// </summary>
    public bool IncludeDatabases { get; init; } = true;

    /// <summary>
    /// 纳入本次备份范围的数据库清单
    /// </summary>
    public string[] SelectedDatabases { get; init; } = [];

    /// <summary>
    /// 除默认来源外还需归档的文件或目录
    /// </summary>
    public string[] CustomPaths { get; init; } = [];

    /// <summary>
    /// 从备份范围中排除路径的匹配规则
    /// </summary>
    public string[] ExcludePatterns { get; init; } = [];

    /// <summary>
    /// 决定归档遇到符号链接时的处理方式
    /// </summary>
    public string SymlinkPolicy { get; init; } = "skip";

    /// <summary>
    /// 选择保存备份归档的存储介质类型
    /// </summary>
    public string DestinationKind { get; init; } = "local";

    /// <summary>
    /// 清理历史归档时需保留的最近备份份数
    /// </summary>
    public int? RetentionKeepLatest { get; init; }

    /// <summary>
    /// 决定归档使用的密钥来源与加密策略
    /// </summary>
    public string EncryptionMode { get; init; } = "host-key";

    /// <summary>
    /// 口令的密钥引用
    /// </summary>
    public string? PasswordSecretReference { get; init; }

    /// <summary>
    /// 启用定时任务
    /// </summary>
    public bool ScheduleEnabled { get; init; } = true;

    /// <summary>
    /// 决定自动备份由哪类事件或时间规则触发
    /// </summary>
    public string ScheduleKind { get; init; } = "interval";

    /// <summary>
    /// 按日历触发备份时使用的 Cron 表达式
    /// </summary>
    public string? CronExpression { get; init; }

    /// <summary>
    /// 按固定间隔触发备份的周期, 单位为分钟
    /// </summary>
    public int IntervalMinutes { get; init; } = 1440;

    /// <summary>
    /// 解释备份日历计划时使用的时区标识
    /// </summary>
    public string TimeZoneId { get; init; } = "UTC";

    /// <summary>
    /// 设备触发开关
    /// </summary>
    public bool DeviceTriggerEnabled { get; init; }

    /// <summary>
    /// 关联备份规则与目标设备的标识
    /// </summary>
    public string? TriggerDeviceId { get; init; }

    /// <summary>
    /// 路径变更触发开关
    /// </summary>
    public bool PathChangeTriggerEnabled { get; init; }

    /// <summary>
    /// 触发备份前等待变更停止的秒数
    /// </summary>
    public int QuietWindowSeconds { get; init; } = 60;

    /// <summary>
    /// 连续触发两次备份之间的最短等待秒数
    /// </summary>
    public int CooldownSeconds { get; init; } = 300;

    /// <summary>
    /// 是否要求设备在线
    /// </summary>
    public bool GuardRequireDeviceOnline { get; init; }

    /// <summary>
    /// 处理器负载上限
    /// </summary>
    public int? GuardMaxCpuPercent { get; init; }

    /// <summary>
    /// 最小空闲空间
    /// </summary>
    public long? GuardMinFreeSpaceMiB { get; init; }

    /// <summary>
    /// 更新方案时用于识别过期修改的修订号
    /// </summary>
    public int? Version { get; init; }

    /// <summary>
    /// 关联备份配置与执行记录的方案标识
    /// </summary>
    public string Id { get; init; } = "";

    /// <summary>
    /// 最初创建备份方案的账号标识
    /// </summary>
    public string CreatedBy { get; init; } = "";

    /// <summary>
    /// 当前记录首次持久化的时间
    /// </summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>
    /// 当前记录最近一次变更的时间
    /// </summary>
    public DateTimeOffset UpdatedAt { get; init; }

    /// <summary>
    /// 最近执行时间
    /// </summary>
    public DateTimeOffset? LastTriggeredAt { get; init; }

    /// <summary>
    /// 最近成功时间
    /// </summary>
    public DateTimeOffset? LastSucceededAt { get; init; }

    /// <summary>
    /// 下次触发时间
    /// </summary>
    public DateTimeOffset? NextRunAt { get; init; }

    /// <summary>
    /// 最近执行状态
    /// </summary>
    public string LastStatus { get; init; } = "idle";

    /// <summary>
    /// 最近错误代码
    /// </summary>
    public string? LastErrorMessage { get; init; }

    /// <summary>
    /// 最近成功的备份标识
    /// </summary>
    public string? LastPackageId { get; init; }

    /// <summary>
    /// 当前备份方案已执行的累计次数
    /// </summary>
    public int RunCount { get; init; }

    /// <summary>
    /// 备份归档在目标存储中的写入路径
    /// </summary>
    public string? TargetPath { get; init; }

    /// <summary>
    /// 用于保存备份归档的目标设备
    /// </summary>
    public string? TargetDeviceId { get; init; }

    /// <summary>
    /// 保存远端备份归档的对象存储桶
    /// </summary>
    public string? OssBucketKey { get; init; }

    /// <summary>
    /// 接收备份归档的目标主机
    /// </summary>
    public string? SftpRemoteHostId { get; init; }
}

/// <summary>
/// 备份服务的编译期序列化契约
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(RuntimeStatus))]
[JsonSerializable(typeof(Deletion))]
[JsonSerializable(typeof(BackupInput))]
[JsonSerializable(typeof(VerifyInput))]
[JsonSerializable(typeof(BackupItem))]
[JsonSerializable(typeof(BackupList))]
[JsonSerializable(typeof(Verification))]
[JsonSerializable(typeof(Metadata))]
[JsonSerializable(typeof(FsEntry))]
[JsonSerializable(typeof(Listing))]
[JsonSerializable(typeof(SecretOption))]
[JsonSerializable(typeof(Targets))]
[JsonSerializable(typeof(Plan))]
[JsonSerializable(typeof(Plan[]))]
[JsonSerializable(typeof(string[]))]
internal sealed partial class BackupJson : JsonSerializerContext;
