namespace MistyBerry.HostBridge.Disks;

/// <summary>
/// 定义必须经过 HostDiskOperationCoordinator 统一安全编排的存储写操作类型
/// </summary>
public enum HostDiskOperationKind
{
    /// <summary>
    /// 将已有文件系统挂载到受控目录并可选登记持久化 fstab
    /// </summary>
    Mount = 1,

    /// <summary>
    /// 安全卸载活动挂载点并可选移除持久化 fstab 条目
    /// </summary>
    Unmount = 2,

    /// <summary>
    /// 单独更新或移除 /etc/fstab 中的受控托管条目
    /// </summary>
    SyncFstab = 3,

    /// <summary>
    /// 在确认无占用的整块空闲磁盘上初始化 GPT 或 MBR 分区表
    /// </summary>
    InitPartitionTable = 10,

    /// <summary>
    /// 在物理磁盘已对齐的连续未分配空间内新建分区
    /// </summary>
    CreatePartition = 11,

    /// <summary>
    /// 向分区尾部连续未分配空间无损扩容分区并联动扩展文件系统
    /// </summary>
    ResizePartition = 12,

    /// <summary>
    /// 删除确认无任何挂载或上层映射占用的分区
    /// </summary>
    DeletePartition = 13,

    /// <summary>
    /// 在空白或已显式确认覆写签名的块设备上创建文件系统
    /// </summary>
    FormatFilesystem = 20,

    /// <summary>
    /// 对已完全卸载的 ext4 文件系统执行只读非破坏性一致性检查
    /// </summary>
    CheckFilesystem = 21,

    /// <summary>
    /// 显式擦除目标空闲块设备上的旧文件系统或阵列签名
    /// </summary>
    EraseSignatures = 22,

    /// <summary>
    /// 使用多块独立故障域空闲块设备创建 MD 软阵列并登记托管配置
    /// </summary>
    CreateRaid = 30,

    /// <summary>
    /// 向 MD 阵列添加热备/替换盘, 或在冗余安全前提下标记故障并移除失效成员
    /// </summary>
    ManageRaidMember = 31,

    /// <summary>
    /// 扩展 MD 阵列成员盘数量或可用设备容量
    /// </summary>
    GrowRaid = 32,

    /// <summary>
    /// 触发或停止 MD 阵列一致性只读校验 check 或奇偶修复 repair
    /// </summary>
    ScrubRaid = 33,

    /// <summary>
    /// 调整单个 MD 阵列的后台同步最低与最高速率限制
    /// </summary>
    SetRaidSpeed = 34,

    /// <summary>
    /// 扫描离线磁盘上的 MD 超级块重组激活未运行阵列
    /// </summary>
    AssembleRaid = 35,

    /// <summary>
    /// 停用已无任何上层挂载或加密映射的 MD 软阵列并移除托管配置
    /// </summary>
    StopRaid = 36,

    /// <summary>
    /// 对已停用阵列的经身份复核成员盘擦除 MD 超级块
    /// </summary>
    EraseRaidSuperblocks = 37,

    /// <summary>
    /// 在受控 PBKDF 内存预算下将目标块设备初始化为 LUKS2 加密容器
    /// </summary>
    LuksFormat = 40,

    /// <summary>
    /// 验证口令并解锁打开 LUKS 加密块设备至 /dev/mapper/mistyberry_crypt_*
    /// </summary>
    LuksOpen = 41,

    /// <summary>
    /// 在确认内部文件系统已卸载后关闭锁定 LUKS 加密映射
    /// </summary>
    LuksClose = 42,

    /// <summary>
    /// 通过双独立管道验证旧口令并新增 LUKS2 密钥槽后现场验真
    /// </summary>
    LuksAddKeySlot = 43,

    /// <summary>
    /// 先现场验证另一保留密钥槽可解锁后再吊销指定编号的旧密钥槽
    /// </summary>
    LuksRemoveKeySlot = 44,
}

/// <summary>
/// 表示高危存储变更操作在跨超时, 断线与守护进程重启生命周期中的精确状态
/// </summary>
public enum HostDiskOperationState
{
    /// <summary>
    /// 已生成操作请求尚未开始写盘
    /// </summary>
    Requested = 0,

    /// <summary>
    /// 守护进程已获取设备闭包锁并正在执行底层步骤
    /// </summary>
    Executing = 1,

    /// <summary>
    /// 底层变更与执行后内核真实状态复核全部成功
    /// </summary>
    Succeeded = 2,

    /// <summary>
    /// 在跨过不可逆写盘边界之前因预检, 锁冲突或身份漂移安全中止, 磁盘数据未改动
    /// </summary>
    FailedBeforeWrite = 3,

    /// <summary>
    /// 多步操作已完成前置步骤但后续步骤中止如分区已扩大但内核未刷新边界, 需人工核查恢复
    /// </summary>
    PartiallyApplied = 4,

    /// <summary>
    /// 跨过不可逆边界后发生通信超时或工作器异常终止且尚未完成对账, 严禁盲目自动重试
    /// </summary>
    OutcomeUnknown = 5,

    /// <summary>
    /// 对账确认底层处于半完成状态需要管理员介入恢复
    /// </summary>
    RequiresRecovery = 6,

    /// <summary>
    /// 权限或防自杀护栏直接拒绝该操作
    /// </summary>
    Rejected = 7,
}

/// <summary>
/// 表示结构化安全挂载选项白名单配置, 服务端始终强制附加 nodev 与 nosuid
/// </summary>
/// <param name="ReadOnly">是否以只读 ro 模式挂载</param>
/// <param name="NoExec">是否附加 noexec 禁止在数据盘上直接执行二进制程序</param>
/// <param name="NoAtime">是否附加 noatime 减少访问时间戳写放大</param>
/// <param name="RelAtime">是否附加 relatime 相对访问时间更新</param>
public sealed record HostDiskMountOptionFlags(
    bool ReadOnly = false,
    bool NoExec = false,
    bool NoAtime = true,
    bool RelAtime = false)
{
    /// <summary>
    /// 将结构化安全标志转换为用于 mount 命令与 /etc/fstab 的逗号分隔选项字符串
    /// </summary>
    /// <param name="forFstab">为 true 时追加 nofail 与有限设备等待超时</param>
    /// <returns>不含任何危险指令的规范挂载选项字符串</returns>
    public string ToOptionString(bool forFstab)
    {
        var list = new List<string>(8)
        {
            ReadOnly ? "ro" : "rw",
            "nodev",
            "nosuid",
        };
        if (NoExec)
        {
            list.Add("noexec");
        }

        if (NoAtime)
        {
            list.Add("noatime");
        }
        else if (RelAtime)
        {
            list.Add("relatime");
        }

        if (forFstab)
        {
            list.Add("nofail");
            list.Add("x-systemd.device-timeout=15s");
        }

        return string.Join(',', list);
    }
}

/// <summary>
/// 表示两阶段高危存储操作的第一阶段预检与确认计划签发请求
/// </summary>
/// <param name="Kind">拟执行的操作类型</param>
/// <param name="TargetDevicePath">主目标设备路径如 /dev/sdb 或 /dev/md0</param>
/// <param name="SecondaryDevicePaths">附加目标成员盘路径列表如创建 RAID 时的成员集合</param>
/// <param name="MountPoint">挂载或扩容关联的目标挂载目录</param>
/// <param name="FileSystemType">格式化或挂载关联的文件系统类型 ext4, xfs, vfat</param>
/// <param name="AllowOverwriteExistingSignatures">用户是否显式要求覆写目标已存在的旧签名</param>
/// <param name="RaidLevel">创建阵列时的级别如 raid1, raid5, raid10</param>
/// <param name="TargetKeySlot">删除密钥槽时指定的目标槽编号</param>
/// <param name="SurvivorKeySlot">删除密钥槽时指定用于存活验真的保留槽编号</param>
public sealed record HostDiskOperationPreviewRequest(
    HostDiskOperationKind Kind,
    string TargetDevicePath,
    string[]? SecondaryDevicePaths = null,
    string? MountPoint = null,
    string? FileSystemType = null,
    bool AllowOverwriteExistingSignatures = false,
    string? RaidLevel = null,
    int? TargetKeySlot = null,
    int? SurvivorKeySlot = null);

/// <summary>
/// 表示两阶段高危存储操作的后端权威预检评估结果与绑定确认码
/// </summary>
/// <param name="CanExecute">预检是否允许继续进入确认提交</param>
/// <param name="Kind">预检对应的操作类型</param>
/// <param name="TargetDevicePath">主目标设备规范路径</param>
/// <param name="TargetIdentity">主目标设备完整身份快照</param>
/// <param name="TargetIdentityDigest">主目标设备身份 SHA256 摘要</param>
/// <param name="SecondaryIdentityDigests">附加成员设备路径到身份摘要的有序映射</param>
/// <param name="TopologyVersion">生成预览时的全机拓扑版本</param>
/// <param name="SafetyState">目标设备链综合安全状态</param>
/// <param name="IsDestructive">该操作是否会不可逆擦除或改写磁盘数据</param>
/// <param name="ConfirmationCode">要求用户在弹窗内精确键入的绑定确认码如 sdb:A9F2</param>
/// <param name="PlanDigest">绑定操作类型, 目标摘要与关键参数的计划校验摘要</param>
/// <param name="ExpiresAtUtc">该预览计划自动失效的 UTC 时间 ISO-8601</param>
/// <param name="EstimatedUsableBytes">创建分区或 RAID 时的预计可用字节容量</param>
/// <param name="FaultToleranceSummary">创建或变更 RAID 时的真实容错能力中文说明</param>
/// <param name="BlockingReasons">阻止执行的硬拦截中文原因列表</param>
/// <param name="Warnings">需要向管理员醒目展示的不可逆后果与风险提示列表</param>
/// <param name="AffectedDevices">受本次操作影响的全部上下游设备路径列表</param>
/// <param name="AffectedMounts">受影响的活动挂载点列表</param>
public sealed record HostDiskOperationPreviewResult(
    bool CanExecute,
    HostDiskOperationKind Kind,
    string TargetDevicePath,
    HostBlockDeviceIdentity? TargetIdentity,
    string TargetIdentityDigest,
    Dictionary<string, string> SecondaryIdentityDigests,
    string TopologyVersion,
    HostDiskSafetyState SafetyState,
    bool IsDestructive,
    string ConfirmationCode,
    string PlanDigest,
    string ExpiresAtUtc,
    long? EstimatedUsableBytes,
    string? FaultToleranceSummary,
    string[] BlockingReasons,
    string[] Warnings,
    string[] AffectedDevices,
    string[] AffectedMounts);

/// <summary>
/// 表示提交至特权守护进程执行经过预览绑定的存储变更命令参数
/// </summary>
/// <param name="OperationId">全局唯一雪花操作标识</param>
/// <param name="IdempotencyKey">客户端或编排层幂等键</param>
/// <param name="Kind">执行的操作类型</param>
/// <param name="TargetDevicePath">主目标设备路径</param>
/// <param name="ExpectedIdentityDigest">预览阶段锁定的主目标身份 SHA256 摘要</param>
/// <param name="ExpectedSecondaryDigests">附加成员设备路径到预期身份摘要的映射</param>
/// <param name="ExpectedTopologyVersion">预览阶段观测的拓扑版本</param>
/// <param name="ConfirmationCode">用户实际键入的确认码</param>
/// <param name="AllowOverwriteExistingSignatures">是否已显式授权擦除既有签名</param>
/// <param name="PartitionTableType">初始化分区表类型 gpt 或 mbr</param>
/// <param name="PartitionStartBytes">新建分区起始字节偏移</param>
/// <param name="PartitionSizeBytes">新建或扩容后的目标分区字节大小, null 表示占满连续空闲区</param>
/// <param name="PartitionLabel">可选 GPT 分区名称</param>
/// <param name="PartitionTypeRole">分区用途角色 filesystem, raid 或 luks</param>
/// <param name="FileSystemType">格式化或挂载文件系统类型 ext4, xfs, vfat</param>
/// <param name="VolumeLabel">格式化文件系统卷标</param>
/// <param name="MountPoint">受控挂载目录路径如 /mnt/mistyberry/data01</param>
/// <param name="PersistFstab">是否同步写入或移除 /etc/fstab 托管条目</param>
/// <param name="MountOptions">结构化挂载安全选项</param>
/// <param name="RaidName">新建阵列名称如 md0</param>
/// <param name="RaidLevel">新建阵列级别 raid0, raid1, raid5, raid6, raid10</param>
/// <param name="RaidChunkKib">阵列条带大小 KiB 默认 512</param>
/// <param name="RaidSpareDevices">新建阵列时同时指定的初始热备盘路径列表</param>
/// <param name="RaidMemberAction">成员管理动作 add-spare, add-member, mark-faulty, remove, replace</param>
/// <param name="RaidMemberDevice">成员管理操作针对的设备路径</param>
/// <param name="RaidReplacementDevice">换盘重建时新加入的替换设备路径</param>
/// <param name="RaidGrowTargetDisks">扩容阵列后的目标活跃成员盘总数</param>
/// <param name="RaidScrubAction">一致性巡检动作 check, repair 或 idle</param>
/// <param name="RaidSpeedMinKib">单阵列最低同步速率 KiB/s</param>
/// <param name="RaidSpeedMaxKib">单阵列最高同步速率 KiB/s</param>
/// <param name="ExpectedRaidUuid">操作阵列或擦除超级块时要求匹配的 MD Array UUID</param>
/// <param name="LuksMapperName">解锁加密卷的目标映射名 mistyberry_crypt_*</param>
/// <param name="ExpectedLuksUuid">操作已有加密卷时要求匹配的 LUKS Header UUID</param>
/// <param name="LuksPassphrase">仅在 IPC 内存帧瞬时传递的当前或解锁口令, 严禁写入持久日志</param>
/// <param name="LuksNewPassphrase">新增密钥槽时仅在内存传递的新口令, 严禁写入持久日志</param>
/// <param name="LuksTargetKeySlot">删除密钥槽时指定的目标槽号</param>
/// <param name="LuksVerifiedSurvivorSlot">删除密钥槽时用于现场存活验证的保留槽号</param>
public sealed record HostDiskOperationSubmitRequest(
    long OperationId,
    string IdempotencyKey,
    HostDiskOperationKind Kind,
    string TargetDevicePath,
    string ExpectedIdentityDigest,
    Dictionary<string, string>? ExpectedSecondaryDigests = null,
    string? ExpectedTopologyVersion = null,
    string? ConfirmationCode = null,
    bool AllowOverwriteExistingSignatures = false,
    string? PartitionTableType = null,
    long? PartitionStartBytes = null,
    long? PartitionSizeBytes = null,
    string? PartitionLabel = null,
    string? PartitionTypeRole = null,
    string? FileSystemType = null,
    string? VolumeLabel = null,
    string? MountPoint = null,
    bool PersistFstab = false,
    HostDiskMountOptionFlags? MountOptions = null,
    string? RaidName = null,
    string? RaidLevel = null,
    int? RaidChunkKib = null,
    string[]? RaidSpareDevices = null,
    string? RaidMemberAction = null,
    string? RaidMemberDevice = null,
    string? RaidReplacementDevice = null,
    int? RaidGrowTargetDisks = null,
    string? RaidScrubAction = null,
    long? RaidSpeedMinKib = null,
    long? RaidSpeedMaxKib = null,
    string? ExpectedRaidUuid = null,
    string? LuksMapperName = null,
    string? ExpectedLuksUuid = null,
    string? LuksPassphrase = null,
    string? LuksNewPassphrase = null,
    int? LuksTargetKeySlot = null,
    int? LuksVerifiedSurvivorSlot = null);

/// <summary>
/// 表示守护进程在 /var/lib/mistyberry/host-agent/disk-ops 下经 fsync 持久维护的不含任何秘密的操作日志记录
/// </summary>
/// <param name="OperationId">全局唯一雪花操作标识</param>
/// <param name="IdempotencyKey">操作幂等键</param>
/// <param name="Kind">操作类型</param>
/// <param name="State">当前状态机位置</param>
/// <param name="TargetDevicePath">主目标设备路径</param>
/// <param name="TargetIdentityDigest">锁定的目标身份摘要</param>
/// <param name="IrreversibleBoundaryCrossed">是否已经开始不可逆磁盘写入</param>
/// <param name="CurrentStep">当前执行步骤标识</param>
/// <param name="WorkerPid">关联工作子进程 PID</param>
/// <param name="WorkerStartTimeTicks">工作子进程 /proc/pid/stat 启动时刻防 PID 复用误判</param>
/// <param name="CreatedDeviceOrPath">新建产出的分区, 阵列或挂载路径</param>
/// <param name="BackupMetadata">操作前保存的分区表 dump 或旧配置摘要供人工恢复</param>
/// <param name="ErrorCode">失败时的稳定错误码</param>
/// <param name="Message">脱敏后的执行结果或恢复指引</param>
/// <param name="StartedAtUtc">开始时间 ISO-8601</param>
/// <param name="UpdatedAtUtc">最后更新时间 ISO-8601</param>
public sealed record HostDiskOperationJournalRecord(
    long OperationId,
    string IdempotencyKey,
    HostDiskOperationKind Kind,
    HostDiskOperationState State,
    string TargetDevicePath,
    string TargetIdentityDigest,
    bool IrreversibleBoundaryCrossed,
    string CurrentStep,
    int? WorkerPid,
    long? WorkerStartTimeTicks,
    string? CreatedDeviceOrPath,
    string? BackupMetadata,
    string? ErrorCode,
    string Message,
    string StartedAtUtc,
    string UpdatedAtUtc);

/// <summary>
/// 表示存储变更执行或断线对账查询返回的统一结果契约
/// </summary>
/// <param name="OperationId">全局唯一雪花操作标识</param>
/// <param name="State">操作当前或最终状态</param>
/// <param name="IrreversibleBoundaryCrossed">是否已跨越不可逆写入点</param>
/// <param name="CreatedDeviceOrPath">操作产出的新设备路径或挂载路径</param>
/// <param name="ErrorCode">失败或拒绝时的错误码</param>
/// <param name="Message">面向管理员的中文结果或恢复说明</param>
/// <param name="StartedAtUtc">启动时间戳</param>
/// <param name="UpdatedAtUtc">最后更新时间戳</param>
public sealed record HostDiskOperationExecutionResult(
    long OperationId,
    HostDiskOperationState State,
    bool IrreversibleBoundaryCrossed,
    string? CreatedDeviceOrPath,
    string? ErrorCode,
    string Message,
    string StartedAtUtc,
    string UpdatedAtUtc);

/// <summary>
/// 表示在 tmpfs 受控目录中准备或分块读取 LUKS2 Header 备份文件的请求
/// </summary>
/// <param name="Action">子操作 prepare, read-chunk 或 cleanup</param>
/// <param name="BackupHandleId">prepare 返回的随机备份会话句柄</param>
/// <param name="DevicePath">prepare 阶段的目标加密块设备路径</param>
/// <param name="ExpectedIdentityDigest">prepare 阶段锁定的块设备身份摘要</param>
/// <param name="ExpectedLuksUuid">prepare 阶段要求核对的 LUKS UUID</param>
/// <param name="Offset">read-chunk 阶段读取起始字节偏移</param>
/// <param name="MaxBytes">read-chunk 阶段单次最大读取字节数上限 262144</param>
public sealed record HostLuksHeaderBackupRequest(
    string Action,
    string? BackupHandleId = null,
    string? DevicePath = null,
    string? ExpectedIdentityDigest = null,
    string? ExpectedLuksUuid = null,
    long Offset = 0,
    int MaxBytes = 262144);

/// <summary>
/// 表示 LUKS2 Header 备份准备或单次有界二进制分块读取的响应
/// </summary>
/// <param name="BackupHandleId">备份会话句柄标识</param>
/// <param name="TotalBytes">头备份文件总字节长度</param>
/// <param name="Offset">当前分块起始字节偏移</param>
/// <param name="ChunkBytes">当前分块字节数组</param>
/// <param name="EndOfFile">是否已读到文件末尾</param>
public sealed record HostLuksHeaderBackupResult(
    string BackupHandleId,
    long TotalBytes,
    long Offset,
    byte[] ChunkBytes,
    bool EndOfFile);
