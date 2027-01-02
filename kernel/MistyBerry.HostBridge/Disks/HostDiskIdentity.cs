using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace MistyBerry.HostBridge.Disks;

/// <summary>
/// 表示宿主机块设备在完整存储依赖图中的五态安全分类结果
/// </summary>
public enum HostDiskSafetyState
{
    /// <summary>
    /// 拓扑采集不完整或元数据解析异常, 必须失败关闭拒绝写操作
    /// </summary>
    Unknown = 0,

    /// <summary>
    /// 承载宿主机根卷, 引导卷, 活动交换区或 MistyBerry 核心数据目录, 严禁破坏
    /// </summary>
    Protected = 1,

    /// <summary>
    /// 当前存在活动挂载, 上层映射, 阵列成员, Loop 后端或容器层占用
    /// </summary>
    InUse = 2,

    /// <summary>
    /// 已被持久配置或正在执行的异步存储作业锁定保留
    /// </summary>
    Reserved = 3,

    /// <summary>
    /// 完整拓扑已确认无任何活动占用与系统保护依赖, 允许进入写操作预检
    /// </summary>
    Available = 4,
}

/// <summary>
/// 表示用于阻断盘符漂移与 TOCTOU 竞态的块设备实例不可变身份快照
/// </summary>
/// <param name="BootId">当前内核启动周期唯一标识</param>
/// <param name="DevicePath">观测到的规范块设备路径如 /dev/sdb1</param>
/// <param name="CanonicalByDiskSeqPath">优先传给外部工具的不可复用 /dev/disk/by-diskseq 路径</param>
/// <param name="Major">块设备主设备号</param>
/// <param name="Minor">块设备次设备号</param>
/// <param name="DiskSequence">内核单调递增且拔盘不复用的 diskseq 序号</param>
/// <param name="ParentDevicePath">所属整盘设备路径, 整盘自身为空</param>
/// <param name="ParentMajor">所属整盘主设备号</param>
/// <param name="ParentMinor">所属整盘次设备号</param>
/// <param name="ParentDiskSequence">所属整盘内核 diskseq 序号</param>
/// <param name="CapacityBytes">精确字节容量</param>
/// <param name="LogicalSectorBytes">逻辑扇区字节大小如 512 或 4096</param>
/// <param name="PhysicalSectorBytes">物理扇区字节大小如 512 或 4096</param>
/// <param name="PartitionNumber">分区编号, 非分区为 null</param>
/// <param name="PartitionStartBytes">分区起始字节偏移, 非分区为 null</param>
/// <param name="PartitionLengthBytes">分区字节长度, 非分区为 null</param>
/// <param name="PartitionTableUuid">分区表全局标识 PTUUID</param>
/// <param name="PartitionUuid">分区唯一标识 PARTUUID</param>
/// <param name="ExistingSignatures">当前已检测到的文件系统, RAID 或 LUKS 签名摘要数组</param>
/// <param name="Model">硬件型号</param>
/// <param name="Serial">硬件序列号</param>
/// <param name="Wwn">全球唯一名称标识 WWN</param>
/// <param name="ObservedTopologyVersion">生成该快照时的拓扑摘要版本</param>
public sealed record HostBlockDeviceIdentity(
    string BootId,
    string DevicePath,
    string? CanonicalByDiskSeqPath,
    uint Major,
    uint Minor,
    ulong DiskSequence,
    string? ParentDevicePath,
    uint? ParentMajor,
    uint? ParentMinor,
    ulong? ParentDiskSequence,
    long CapacityBytes,
    int LogicalSectorBytes,
    int PhysicalSectorBytes,
    int? PartitionNumber,
    long? PartitionStartBytes,
    long? PartitionLengthBytes,
    string? PartitionTableUuid,
    string? PartitionUuid,
    string[] ExistingSignatures,
    string? Model,
    string? Serial,
    string? Wwn,
    string ObservedTopologyVersion)
{
    /// <summary>
    /// 计算绑定设备内核实例, 几何布局与现有签名状态的确定性 SHA256 十六进制摘要
    /// </summary>
    /// <returns>64 位大写十六进制身份摘要字符串</returns>
    public string ComputeIdentityDigest()
    {
        var sb = new StringBuilder(512);
        sb.Append("MISTYBERRY-DISK-ID-V1|");
        sb.Append(BootId).Append('|');
        sb.Append(DevicePath).Append('|');
        sb.Append(Major.ToString(CultureInfo.InvariantCulture)).Append(':');
        sb.Append(Minor.ToString(CultureInfo.InvariantCulture)).Append('|');
        sb.Append(DiskSequence.ToString(CultureInfo.InvariantCulture)).Append('|');
        sb.Append(ParentDevicePath ?? string.Empty).Append('|');
        sb.Append(ParentMajor?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append(':');
        sb.Append(ParentMinor?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append('|');
        sb.Append(ParentDiskSequence?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append('|');
        sb.Append(CapacityBytes.ToString(CultureInfo.InvariantCulture)).Append('|');
        sb.Append(LogicalSectorBytes.ToString(CultureInfo.InvariantCulture)).Append('|');
        sb.Append(PhysicalSectorBytes.ToString(CultureInfo.InvariantCulture)).Append('|');
        sb.Append(PartitionNumber?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append('|');
        sb.Append(PartitionStartBytes?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append('|');
        sb.Append(PartitionLengthBytes?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append('|');
        sb.Append(PartitionTableUuid ?? string.Empty).Append('|');
        sb.Append(PartitionUuid ?? string.Empty).Append('|');
        sb.Append(Model ?? string.Empty).Append('|');
        sb.Append(Serial ?? string.Empty).Append('|');
        sb.Append(Wwn ?? string.Empty).Append('|');

        if (ExistingSignatures is { Length: > 0 })
        {
            var sorted = ExistingSignatures
                .Where(static s => !string.IsNullOrWhiteSpace(s))
                .OrderBy(static s => s, StringComparer.Ordinal);
            foreach (var sig in sorted)
            {
                sb.Append(sig).Append(',');
            }
        }

        var utf8 = Encoding.UTF8.GetBytes(sb.ToString());
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(utf8, hash);
        return Convert.ToHexString(hash);
    }
}
