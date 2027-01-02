namespace MistyBerry.HostBridge.Disks;

/// <summary>
/// 表示宿主机存储管理所需的内核特性与系统命令行工具逐项可用性快照
/// </summary>
/// <param name="HostAgentConnected">是否已连接 root 特权守护进程</param>
/// <param name="SfdiskAvailable">是否检测到可用的 sfdisk 分区工具</param>
/// <param name="PartxAvailable">是否检测到可用的 partx 内核分区通知工具</param>
/// <param name="UdevadmAvailable">是否检测到可用的 udevadm 事件同步工具</param>
/// <param name="BlkidAvailable">是否检测到可用的 blkid 签名探测工具</param>
/// <param name="WipefsAvailable">是否检测到可用的 wipefs 签名清除工具</param>
/// <param name="FindmntAvailable">是否检测到可用的 findmnt 挂载与 fstab 校验工具</param>
/// <param name="MkfsExt4Available">是否支持创建 ext4 文件系统</param>
/// <param name="E2fsckAvailable">是否支持只读检查离线 ext4 文件系统</param>
/// <param name="Resize2fsAvailable">是否支持扩容 ext4 文件系统</param>
/// <param name="MkfsXfsAvailable">是否支持创建 XFS 文件系统</param>
/// <param name="XfsGrowfsAvailable">是否支持在线扩容 XFS 文件系统</param>
/// <param name="MkfsVfatAvailable">是否支持创建 VFAT 文件系统</param>
/// <param name="MdadmAvailable">是否已安装 mdadm 软阵列管理工具</param>
/// <param name="CryptsetupAvailable">是否已安装 cryptsetup LUKS2 加密管理工具</param>
/// <param name="SmartctlFallbackAvailable">是否存在可选的 smartctl 命令行工具</param>
/// <param name="NvmeIoctlSupported">当前平台是否支持原生 NVMe Admin ioctl 采集</param>
/// <param name="SgIoSupported">当前平台是否支持原生 SCSI Generic SG_IO SAT 采集</param>
/// <param name="MdKernelSupported">内核是否具备 MD 软阵列状态接口</param>
/// <param name="DmCryptKernelSupported">内核是否具备 device-mapper 映射能力</param>
public sealed record HostDiskToolCapabilities(
    bool HostAgentConnected,
    bool SfdiskAvailable,
    bool PartxAvailable,
    bool UdevadmAvailable,
    bool BlkidAvailable,
    bool WipefsAvailable,
    bool FindmntAvailable,
    bool MkfsExt4Available,
    bool E2fsckAvailable,
    bool Resize2fsAvailable,
    bool MkfsXfsAvailable,
    bool XfsGrowfsAvailable,
    bool MkfsVfatAvailable,
    bool MdadmAvailable,
    bool CryptsetupAvailable,
    bool SmartctlFallbackAvailable,
    bool NvmeIoctlSupported,
    bool SgIoSupported,
    bool MdKernelSupported,
    bool DmCryptKernelSupported);

/// <summary>
/// 表示物理磁盘上尚未分配给任何分区的连续空闲字节区间
/// </summary>
/// <param name="StartBytes">空闲区间起始字节偏移</param>
/// <param name="LengthBytes">空闲区间原始字节长度</param>
/// <param name="EndExclusiveBytes">空闲区间结束排他字节偏移</param>
/// <param name="AlignedStartBytes">按 1MiB 及设备最优 I/O 边界对齐后的推荐起始字节偏移</param>
/// <param name="AlignedLengthBytes">对齐后可用于新建分区的有效字节长度</param>
public sealed record HostDiskFreeRegion(
    long StartBytes,
    long LengthBytes,
    long EndExclusiveBytes,
    long AlignedStartBytes,
    long AlignedLengthBytes);

/// <summary>
/// 表示单个已挂载文件系统的精确容量, 剩余可用空间, Inode 使用率与持久化状态
/// </summary>
/// <param name="MountId">Linux mountinfo 挂载节点标识</param>
/// <param name="MountPoint">规范挂载目录路径</param>
/// <param name="MountSource">挂载源设备路径</param>
/// <param name="FileSystemType">文件系统类型如 ext4 或 xfs</param>
/// <param name="IsReadOnly">当前是否以只读模式挂载</param>
/// <param name="TotalBytes">文件系统总字节数</param>
/// <param name="UsedBytes">已使用字节数</param>
/// <param name="AvailableBytes">非特权普通进程剩余可用字节数 f_bavail</param>
/// <param name="RootFreeBytes">包含 root 保留块在内的总空闲字节数 f_bfree</param>
/// <param name="UsagePercent">容量使用百分比 0 至 100</param>
/// <param name="TotalInodes">总 Inode 节点数量</param>
/// <param name="FreeInodes">剩余可用 Inode 节点数量</param>
/// <param name="MountOptions">当前活动挂载参数列表</param>
/// <param name="IsManagedFstab">是否由 MistyBerry 受控 fstab 区块托管</param>
/// <param name="ManagedFstabOptions">受控 fstab 中登记的选项摘要</param>
public sealed record HostDiskMountUsage(
    int MountId,
    string MountPoint,
    string MountSource,
    string FileSystemType,
    bool IsReadOnly,
    long TotalBytes,
    long UsedBytes,
    long AvailableBytes,
    long RootFreeBytes,
    double UsagePercent,
    long TotalInodes,
    long FreeInodes,
    string[] MountOptions,
    bool IsManagedFstab,
    string? ManagedFstabOptions);

/// <summary>
/// 表示 /etc/fstab 中 MistyBerry 专属托管区块内维护的单条持久化挂载配置
/// </summary>
/// <param name="FsUuid">目标文件系统稳定 UUID</param>
/// <param name="MountPoint">受控挂载目录绝对路径</param>
/// <param name="FileSystemType">文件系统类型如 ext4, xfs, vfat</param>
/// <param name="Options">经白名单生成的挂载选项字符串</param>
/// <param name="Dump">dump 备份标记固定为 0</param>
/// <param name="Pass">fsck 启动检查顺序值</param>
public sealed record HostManagedFstabEntry(
    string FsUuid,
    string MountPoint,
    string FileSystemType,
    string Options,
    int Dump,
    int Pass);

/// <summary>
/// 表示块设备拓扑中的物理盘, 分区, RAID 虚拟盘, LUKS 加密映射层或只读 LVM 节点快照
/// </summary>
/// <param name="DevicePath">设备绝对路径如 /dev/nvme0n1</param>
/// <param name="Name">内核块设备短名如 nvme0n1</param>
/// <param name="Kind">节点类型 disk, part, raid, crypt, lvm, dm 或 loop</param>
/// <param name="ParentDevicePath">直接父整盘路径, 顶层设备为 null</param>
/// <param name="Identity">设备不可变身份快照</param>
/// <param name="SafetyState">五态安全分类结果</param>
/// <param name="ProtectionReasons">处于受保护或占用状态的具体中文原因列表</param>
/// <param name="HolderDevices">直接上层持有者设备短名列表</param>
/// <param name="SlaveDevices">直接底层从属设备短名列表</param>
/// <param name="DependentMountPoints">整条依赖链关联的全部活动挂载点列表</param>
/// <param name="Protocol">传输协议 NVMe, SATA, SAS, USB, Virtual 或 Unknown</param>
/// <param name="MediaKind">介质类别 SSD, HDD, Virtual 或 Unknown</param>
/// <param name="Model">设备型号</param>
/// <param name="Vendor">设备厂商</param>
/// <param name="Serial">硬件序列号</param>
/// <param name="Firmware">固件版本</param>
/// <param name="Wwn">硬件 WWN 标识</param>
/// <param name="UsbId">USB VID:PID:Serial 标识</param>
/// <param name="RotationalRpm">机械旋转标志或转速, SSD 为 0</param>
/// <param name="Removable">是否为可移动设备</param>
/// <param name="ReadOnly">内核块设备是否标记为只读</param>
/// <param name="CapacityBytes">总容量字节数</param>
/// <param name="AllocatedBytes">已划分给子分区的字节总数</param>
/// <param name="UnallocatedBytes">未分配空闲字节总数</param>
/// <param name="PartitionTableType">分区表格式如 gpt 或 dos</param>
/// <param name="FileSystemType">当前直接承载的文件系统或容器签名类型</param>
/// <param name="FileSystemUuid">文件系统或容器 UUID</param>
/// <param name="Label">文件系统卷标 LABEL</param>
/// <param name="PartLabel">GPT 分区名称 PARTLABEL</param>
/// <param name="CanGrowPartition">分区右侧是否紧邻可用连续空闲空间支持无损扩容</param>
/// <param name="MaxGrowableBytes">该分区可向尾部扩展的最大字节增量</param>
/// <param name="RaidArrayPath">若作为 MD RAID 成员则指向所属阵列设备路径</param>
/// <param name="LuksUuid">若为 LUKS2 加密容器则记录其头部 UUID</param>
/// <param name="MapperName">若已解锁映射则记录 /dev/mapper 名称</param>
/// <param name="Mounts">直接挂载在该节点上的文件系统容量详情列表</param>
/// <param name="FreeRegions">整盘上满足最小可用阈值的未分配空闲区间列表</param>
/// <param name="Children">物理盘下的分区子项列表</param>
public sealed record HostBlockNodeSnapshot(
    string DevicePath,
    string Name,
    string Kind,
    string? ParentDevicePath,
    HostBlockDeviceIdentity Identity,
    HostDiskSafetyState SafetyState,
    string[] ProtectionReasons,
    string[] HolderDevices,
    string[] SlaveDevices,
    string[] DependentMountPoints,
    string Protocol,
    string MediaKind,
    string? Model,
    string? Vendor,
    string? Serial,
    string? Firmware,
    string? Wwn,
    string? UsbId,
    int RotationalRpm,
    bool Removable,
    bool ReadOnly,
    long CapacityBytes,
    long AllocatedBytes,
    long UnallocatedBytes,
    string? PartitionTableType,
    string? FileSystemType,
    string? FileSystemUuid,
    string? Label,
    string? PartLabel,
    bool CanGrowPartition,
    long MaxGrowableBytes,
    string? RaidArrayPath,
    string? LuksUuid,
    string? MapperName,
    HostDiskMountUsage[] Mounts,
    HostDiskFreeRegion[] FreeRegions,
    HostBlockNodeSnapshot[] Children);

/// <summary>
/// 表示 Linux MD 软阵列中单个成员盘槽位的实时状态快照
/// </summary>
/// <param name="DevicePath">成员块设备路径如 /dev/sdb1</param>
/// <param name="SlotIndex">阵列角色槽位索引, 热备或故障脱离槽位为 null</param>
/// <param name="Role">成员角色 active, spare, faulty, replacement 或 journal</param>
/// <param name="StateText">sysfs 原始状态词如 in_sync, spare, faulty</param>
/// <param name="MemberUuid">成员超级块记录的设备 UUID</param>
/// <param name="Events">成员超级块事件计数</param>
/// <param name="DiskSequence">成员块设备当前内核 diskseq</param>
/// <param name="CapacityBytes">成员设备容量字节数</param>
/// <param name="CanSafelyFaultOrRemove">结合当前阵列冗余余量是否允许安全标故或移除</param>
public sealed record HostMdRaidMemberSnapshot(
    string DevicePath,
    int? SlotIndex,
    string Role,
    string StateText,
    string? MemberUuid,
    long? Events,
    ulong DiskSequence,
    long CapacityBytes,
    bool CanSafelyFaultOrRemove);

/// <summary>
/// 表示 Linux 内核 MD 软阵列的完整运行状态, 降级诊断与重建校验进度快照
/// </summary>
/// <param name="DevicePath">阵列块设备路径如 /dev/md0</param>
/// <param name="Name">阵列短名如 md0 或自定义 md 名称</param>
/// <param name="ArrayUuid">MD 阵列全局 UUID</param>
/// <param name="MetadataVersion">超级块元数据版本如 1.2</param>
/// <param name="Level">RAID 级别如 raid0, raid1, raid5, raid6, raid10</param>
/// <param name="Layout">阵列数据布局描述如 near=2</param>
/// <param name="ArrayState">内核 array_state 如 clean, active, read-auto, inactive</param>
/// <param name="IsDegraded">阵列是否处于降级缺盘状态</param>
/// <param name="RedundancyMargin">在不丢数据前提下当前还可额外容忍损坏的成员盘数量</param>
/// <param name="RaidDisks">阵列配置的额定数据/校验成员盘总数</param>
/// <param name="ActiveDisks">当前在线正常同步的成员盘数量</param>
/// <param name="WorkingDisks">当前活动加备用的总工作盘数量</param>
/// <param name="FailedDisks">当前已故障成员盘数量</param>
/// <param name="SpareDisks">当前可用热备盘数量</param>
/// <param name="ChunkBytes">条带块大小字节数</param>
/// <param name="CapacityBytes">阵列可用总字节容量</param>
/// <param name="SyncAction">当前后台动作 idle, check, repair, resync, recover 或 reshape</param>
/// <param name="SyncCompletedPercent">当前同步或重建完成百分比, 空闲时为 null</param>
/// <param name="SyncSpeedKibPerSec">当前同步实时速率 KiB/s, 空闲时为 null</param>
/// <param name="SyncEtaSeconds">预计剩余秒数, 空闲时为 null</param>
/// <param name="MismatchCount">最近一致性巡检发现的奇偶不一致扇区块数 mismatch_cnt</param>
/// <param name="SyncSpeedMinKib">本阵列最低保障同步限速 KiB/s</param>
/// <param name="SyncSpeedMaxKib">本阵列最高同步限速 KiB/s</param>
/// <param name="IsManagedConfig">是否已登记在 mdadm.conf 受控托管区</param>
/// <param name="Identity">阵列自身块设备身份快照</param>
/// <param name="SafetyState">阵列安全状态分类</param>
/// <param name="ProtectionReasons">占用或系统保护原因列表</param>
/// <param name="Members">阵列所有成员盘与热备/故障盘列表</param>
/// <param name="Mounts">阵列直接承载的文件系统挂载容量列表</param>
public sealed record HostMdRaidArraySnapshot(
    string DevicePath,
    string Name,
    string? ArrayUuid,
    string? MetadataVersion,
    string Level,
    string? Layout,
    string ArrayState,
    bool IsDegraded,
    int RedundancyMargin,
    int RaidDisks,
    int ActiveDisks,
    int WorkingDisks,
    int FailedDisks,
    int SpareDisks,
    long ChunkBytes,
    long CapacityBytes,
    string SyncAction,
    double? SyncCompletedPercent,
    long? SyncSpeedKibPerSec,
    long? SyncEtaSeconds,
    long MismatchCount,
    long? SyncSpeedMinKib,
    long? SyncSpeedMaxKib,
    bool IsManagedConfig,
    HostBlockDeviceIdentity Identity,
    HostDiskSafetyState SafetyState,
    string[] ProtectionReasons,
    HostMdRaidMemberSnapshot[] Members,
    HostDiskMountUsage[] Mounts);

/// <summary>
/// 表示 LUKS2 加密头中单个密钥槽的非敏感算法与内存成本摘要
/// </summary>
/// <param name="SlotIndex">密钥槽编号 0 至 31</param>
/// <param name="State">槽位状态 active, inactive 或 unbound</param>
/// <param name="BoundToDataSegment">是否绑定至当前有效的数据解密 segment</param>
/// <param name="KdfType">密钥派生函数如 argon2id 或 pbkdf2</param>
/// <param name="KdfMemoryKib">Argon2 内存消耗 KiB, 非内存硬算法为 null</param>
/// <param name="KdfIterationsOrTime">时间成本或迭代次数参数</param>
/// <param name="KdfParallel">并行线程度</param>
public sealed record HostLuksKeySlotSummary(
    int SlotIndex,
    string State,
    bool BoundToDataSegment,
    string KdfType,
    long? KdfMemoryKib,
    long? KdfIterationsOrTime,
    int? KdfParallel);

/// <summary>
/// 表示宿主机已识别的 LUKS 加密块设备及其映射状态快照
/// </summary>
/// <param name="BackingDevicePath">底层承载 LUKS 头的块设备路径如 /dev/sdb1 或 /dev/md0</param>
/// <param name="BackingIdentity">底层块设备身份快照</param>
/// <param name="LuksUuid">LUKS Header 全局 UUID</param>
/// <param name="Version">LUKS 版本号 1 或 2</param>
/// <param name="Cipher">对称加密算法如 aes</param>
/// <param name="CipherMode">加密模式如 xts-plain64</param>
/// <param name="SectorSize">加密扇区字节大小 512 或 4096</param>
/// <param name="IsUnlocked">当前是否已解锁打开 dm-crypt 映射</param>
/// <param name="ActiveMapperName">当前打开的 /dev/mapper 节点名</param>
/// <param name="ActiveMapperPath">当前打开的映射块设备完整路径</param>
/// <param name="ActiveHolderMatches">已打开 mapper 的真实底层 slave 是否与当前设备一致</param>
/// <param name="UsableKeySlotCount">绑定到有效数据段的可用 active 密钥槽数量</param>
/// <param name="KeySlots">已占用的密钥槽非敏感元数据列表</param>
/// <param name="InnerFileSystemType">解锁后内部承载的文件系统类型</param>
/// <param name="InnerFileSystemUuid">解锁后内部承载的文件系统 UUID</param>
/// <param name="Mounts">解锁后映射设备上的活动挂载列表</param>
/// <param name="SafetyState">安全状态分类</param>
/// <param name="ProtectionReasons">占用或系统保护原因列表</param>
public sealed record HostLuksVolumeSnapshot(
    string BackingDevicePath,
    HostBlockDeviceIdentity BackingIdentity,
    string LuksUuid,
    int Version,
    string? Cipher,
    string? CipherMode,
    int SectorSize,
    bool IsUnlocked,
    string? ActiveMapperName,
    string? ActiveMapperPath,
    bool ActiveHolderMatches,
    int UsableKeySlotCount,
    HostLuksKeySlotSummary[] KeySlots,
    string? InnerFileSystemType,
    string? InnerFileSystemUuid,
    HostDiskMountUsage[] Mounts,
    HostDiskSafetyState SafetyState,
    string[] ProtectionReasons);

/// <summary>
/// 表示全机存储拓扑, 容量剩余, 软阵列, 加密卷与受控持久化挂载的一致性全景快照
/// </summary>
/// <param name="HostAgentConnected">是否经由 root 特权守护进程完成采集</param>
/// <param name="TopologyComplete">全机依赖图是否完整无错误</param>
/// <param name="TopologyVersion">本次拓扑结构的确定性版本摘要</param>
/// <param name="BootId">宿主机当前内核启动周期标识</param>
/// <param name="SampledAt">UTC ISO-8601 采样时间戳</param>
/// <param name="IncompleteReason">当拓扑不完整时记录的具体原因</param>
/// <param name="Capabilities">内核与命令行工具能力矩阵</param>
/// <param name="Disks">物理磁盘及嵌套分区列表</param>
/// <param name="RaidArrays">内核 MD 软阵列列表</param>
/// <param name="LuksVolumes">已识别 LUKS 加密卷列表</param>
/// <param name="ManagedMounts">受控 fstab 托管条目列表</param>
public sealed record HostStorageTopologySnapshot(
    bool HostAgentConnected,
    bool TopologyComplete,
    string TopologyVersion,
    string BootId,
    string SampledAt,
    string? IncompleteReason,
    HostDiskToolCapabilities Capabilities,
    HostBlockNodeSnapshot[] Disks,
    HostMdRaidArraySnapshot[] RaidArrays,
    HostLuksVolumeSnapshot[] LuksVolumes,
    HostManagedFstabEntry[] ManagedMounts);

/// <summary>
/// 表示 SMART 健康采集的状态枚举, 明确区分通过, 失败, 休眠跳过与协议不支持
/// </summary>
public enum HostSmartAssessmentStatus
{
    /// <summary>
    /// 未知或尚未采样
    /// </summary>
    Unknown = 0,

    /// <summary>
    /// 硬件明确返回 SMART 健康评估通过
    /// </summary>
    Passed = 1,

    /// <summary>
    /// 硬件明确报告即将故障或关键指标越过故障阈值
    /// </summary>
    Failed = 2,

    /// <summary>
    /// 设备协议或桥接芯片不支持原生 SMART 采集如 SAS 或受限虚拟盘
    /// </summary>
    Unsupported = 3,

    /// <summary>
    /// 磁盘当前处于低功耗休眠待机状态且采样策略配置为不唤醒跳过
    /// </summary>
    SkippedSleeping = 4,

    /// <summary>
    /// 底层 ioctl 或隔离工作器在限定时间内超时触发熔断保护
    /// </summary>
    TimedOut = 5,

    /// <summary>
    /// 返回报文校验和失配或长度异常无法采信
    /// </summary>
    InvalidData = 6,

    /// <summary>
    /// 特权守护进程离线或设备节点无法打开
    /// </summary>
    Unavailable = 7,
}

/// <summary>
/// 表示 SMART 探测对待休眠机械硬盘的电源唤醒策略
/// </summary>
public enum HostSmartPowerPolicy
{
    /// <summary>
    /// 定时巡检默认策略: 检测到设备处于休眠或待机状态时直接跳过避免频繁启停
    /// </summary>
    SkipSleeping = 0,

    /// <summary>
    /// 手动单盘查询策略: 允许唤醒处于待机状态的物理硬盘读取实时 SMART
    /// </summary>
    AllowWake = 1,
}

/// <summary>
/// 表示从 ATA 30 槽位表或 NVMe 健康日志提取的单条原始 SMART 属性记录
/// </summary>
/// <param name="AttributeId">ATA 属性数字编号 1 至 255, NVMe 属性为 null</param>
/// <param name="Key">稳定属性键名, ATA 为数字字符串如 5, NVMe 为标准字段名如 percentage_used</param>
/// <param name="FlagsHex">ATA 状态标志十六进制字符串如 0x0033</param>
/// <param name="CurrentValue">ATA 归一化当前值 1 至 253</param>
/// <param name="WorstValue">ATA 历史最差归一化值</param>
/// <param name="Threshold">ATA 厂商故障阈值</param>
/// <param name="RawValueDecimalString">原始计数值的精确十进制字符串, 支持 NVMe 128 位无符号整数不溢出</param>
/// <param name="RawBytesHex">原始字节序列的小端十六进制表示供排障核验</param>
/// <param name="PreFail">ATA Flags bit0 是否标记为故障预警型 Pre-fail 属性</param>
public sealed record HostSmartRawAttribute(
    int? AttributeId,
    string Key,
    string? FlagsHex,
    int? CurrentValue,
    int? WorstValue,
    int? Threshold,
    string RawValueDecimalString,
    string RawBytesHex,
    bool PreFail);

/// <summary>
/// 表示单块物理磁盘经原生 ioctl 或受控工作器采集的原始 SMART 硬件报告
/// </summary>
/// <param name="DevicePath">采集时的物理磁盘路径如 /dev/nvme0n1 或 /dev/sda</param>
/// <param name="HardwareKey">用于锚定物理资产的稳定硬件指纹, 无法唯一定位时为空</param>
/// <param name="HardwareKeyReliable">硬件指纹是否具备跨盘唯一可信度, 排除空序列号或重复桥接号</param>
/// <param name="Protocol">采集协议 NVMe, ATA, SAS 或 USB</param>
/// <param name="MediaKind">介质类别 SSD, HDD 或 Unknown</param>
/// <param name="Assessment">明确区分通过, 失败, 休眠与不支持的评估结果</param>
/// <param name="StatusMessage">人类可读的采集状态说明或失败原因</param>
/// <param name="Vendor">设备厂商名称</param>
/// <param name="Model">精确硬件型号</param>
/// <param name="Serial">硬件序列号</param>
/// <param name="Firmware">固件版本</param>
/// <param name="Wwn">硬件 WWN</param>
/// <param name="CapacityBytes">设备字节容量</param>
/// <param name="TemperatureCelsius">当前摄氏温度, 未知时为 null</param>
/// <param name="AvailableSparePercent">可用备用块百分比, 未知时为 null</param>
/// <param name="AvailableSpareThresholdPercent">备用块告警阈值百分比, 未知时为 null</param>
/// <param name="LifeUsedPercent">寿命已用百分比, 允许超过 100, 未知时为 null</param>
/// <param name="PowerOnHours">累计通电小时数, 未知时为 null</param>
/// <param name="PowerCycleCount">通电启停次数, 未知时为 null</param>
/// <param name="UnsafeShutdownCount">不安全断电关机次数, 未知时为 null</param>
/// <param name="ReallocatedSectors">重映射坏扇区计数, 未知时为 null</param>
/// <param name="PendingSectors">当前待映射不稳定扇区计数, 未知时为 null</param>
/// <param name="UncorrectableErrors">无法校正读写错误计数, 未知时为 null</param>
/// <param name="MediaErrorsDecimal">NVMe 128 位媒体与数据完整性错误精确十进制字符串</param>
/// <param name="ErrorLogCountDecimal">NVMe 错误日志条目数精确十进制字符串</param>
/// <param name="DataUnitsReadBytesDecimal">累计读取总字节数精确十进制字符串</param>
/// <param name="DataUnitsWrittenBytesDecimal">累计写入总字节数精确十进制字符串</param>
/// <param name="CriticalWarningBits">NVMe critical_warning 原始位掩码</param>
/// <param name="SelfTestStatus">最近一次 SMART 自检状态摘要</param>
/// <param name="SelfTestRemainingPercent">自检进行中时的剩余百分比</param>
/// <param name="SampledAt">UTC ISO-8601 采样时间戳</param>
/// <param name="UsedFallbackSmartctl">本次是否通过可选 smartctl 回退获得</param>
/// <param name="Attributes">原始 SMART 属性明细数组</param>
public sealed record HostSmartDeviceReport(
    string DevicePath,
    string? HardwareKey,
    bool HardwareKeyReliable,
    string Protocol,
    string MediaKind,
    HostSmartAssessmentStatus Assessment,
    string StatusMessage,
    string? Vendor,
    string? Model,
    string? Serial,
    string? Firmware,
    string? Wwn,
    long CapacityBytes,
    int? TemperatureCelsius,
    int? AvailableSparePercent,
    int? AvailableSpareThresholdPercent,
    int? LifeUsedPercent,
    long? PowerOnHours,
    long? PowerCycleCount,
    long? UnsafeShutdownCount,
    long? ReallocatedSectors,
    long? PendingSectors,
    long? UncorrectableErrors,
    string? MediaErrorsDecimal,
    string? ErrorLogCountDecimal,
    string? DataUnitsReadBytesDecimal,
    string? DataUnitsWrittenBytesDecimal,
    int? CriticalWarningBits,
    string? SelfTestStatus,
    int? SelfTestRemainingPercent,
    string SampledAt,
    bool UsedFallbackSmartctl,
    HostSmartRawAttribute[] Attributes);

/// <summary>
/// 表示发起物理磁盘 SMART 查询或硬件自检的请求参数
/// </summary>
/// <param name="DevicePath">可选单盘路径, 为空时扫描全机物理盘</param>
/// <param name="PowerPolicy">休眠盘唤醒策略</param>
public sealed record HostSmartReadRequest(
    string? DevicePath = null,
    HostSmartPowerPolicy PowerPolicy = HostSmartPowerPolicy.SkipSleeping);

/// <summary>
/// 表示在物理磁盘上触发非破坏性 SMART 自检或中止当前自检的请求参数
/// </summary>
/// <param name="DevicePath">目标物理盘路径如 /dev/nvme0n1 或 /dev/sda</param>
/// <param name="Mode">自检模式 short, extended 或 abort</param>
public sealed record HostSmartSelfTestRequest(
    string DevicePath,
    string Mode);
