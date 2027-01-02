using System.Globalization;

namespace MistyBerry.HostBridge.Disks;

/// <summary>
/// 构建块设备不可变身份快照并在执行写盘前通过已打开文件描述符, diskseq 与 /dev/disk/by-diskseq 阻断盘符漂移竞态
/// </summary>
internal static class HostDiskIdentityVerifier
{
    /// <summary>
    /// 从有向依赖图节点与已知元数据构建块设备不可变身份快照
    /// </summary>
    /// <param name="graph">当前存储有向依赖图</param>
    /// <param name="node">目标图节点</param>
    /// <param name="devRoot">dev 根目录默认 /dev</param>
    /// <param name="partitionTableUuid">可选已探测分区表 PTUUID</param>
    /// <param name="partitionUuid">可选已探测分区 PARTUUID</param>
    /// <param name="existingSignatures">已探测到的文件系统, RAID 或加密签名列表</param>
    /// <param name="model">可选设备型号</param>
    /// <param name="serial">可选硬件序列号</param>
    /// <param name="wwn">可选硬件 WWN</param>
    /// <returns>不可变块设备身份快照</returns>
    public static HostBlockDeviceIdentity BuildIdentity(
        HostStorageDependencyGraph graph,
        StorageGraphNode node,
        string devRoot = "/dev",
        string? partitionTableUuid = null,
        string? partitionUuid = null,
        string[]? existingSignatures = null,
        string? model = null,
        string? serial = null,
        string? wwn = null)
    {
        var parentNode = node.ParentDiskName is not null ? graph.FindNode(node.ParentDiskName) : null;
        var effectiveModel = model ?? ReadNodeHardwareText(node, parentNode, "model");
        var effectiveSerial = serial ?? ReadNodeHardwareText(node, parentNode, "serial");
        var effectiveWwn = wwn ?? ReadNodeHardwareText(node, parentNode, "wwid");
        var byDiskSeqPath = ResolveVerifiedByDiskSeqPath(node, parentNode, devRoot);

        return new HostBlockDeviceIdentity(
            BootId: graph.BootId,
            DevicePath: node.DevicePath,
            CanonicalByDiskSeqPath: byDiskSeqPath,
            Major: node.Major,
            Minor: node.Minor,
            DiskSequence: node.DiskSequence,
            ParentDevicePath: parentNode?.DevicePath,
            ParentMajor: parentNode?.Major,
            ParentMinor: parentNode?.Minor,
            ParentDiskSequence: parentNode?.DiskSequence,
            CapacityBytes: node.CapacityBytes,
            LogicalSectorBytes: node.LogicalSectorBytes,
            PhysicalSectorBytes: node.PhysicalSectorBytes,
            PartitionNumber: node.PartitionNumber,
            PartitionStartBytes: node.PartitionStartBytes,
            PartitionLengthBytes: node.PartitionNumber.HasValue ? node.CapacityBytes : null,
            PartitionTableUuid: partitionTableUuid,
            PartitionUuid: partitionUuid,
            ExistingSignatures: existingSignatures ?? [],
            Model: effectiveModel,
            Serial: effectiveSerial,
            Wwn: effectiveWwn,
            ObservedTopologyVersion: graph.TopologyVersion);
    }

    /// <summary>
    /// 在持有设备互斥锁后现场重新打开并校验目标块设备的内核身份, diskseq, 几何容量及预期签名摘要, 返回安全的外部命令执行路径
    /// </summary>
    /// <param name="graph">加锁后重新扫描的最新存储依赖图</param>
    /// <param name="targetDevicePath">请求目标设备路径</param>
    /// <param name="expectedIdentityDigest">预览阶段签发锁定的身份 SHA256 摘要</param>
    /// <param name="currentSignaturesProvider">按设备路径实时读取现有签名摘要数组的回调</param>
    /// <param name="devRoot">dev 根目录默认 /dev</param>
    /// <param name="requireAvailableState">是否强制要求节点处于 Available 五态</param>
    /// <returns>经核验的当前身份快照与优先绑定 by-diskseq 的安全执行设备路径</returns>
    public static (HostBlockDeviceIdentity VerifiedIdentity, string SafeExecutionPath) VerifyLiveTargetOrThrow(
        HostStorageDependencyGraph graph,
        string targetDevicePath,
        string expectedIdentityDigest,
        Func<string, (string? PtUuid, string? PartUuid, string[] Signatures)> currentSignaturesProvider,
        string devRoot = "/dev",
        bool requireAvailableState = true)
    {
        if (!graph.TopologyComplete)
        {
            throw new HostBridgeException(
                409,
                "disk_topology_incomplete",
                graph.IncompleteReason ?? "存储依赖拓扑不完整, 已拒绝执行高危变更");
        }

        var node = graph.FindNode(targetDevicePath)
                   ?? throw new HostBridgeException(404, "disk_device_not_found", $"未找到目标块设备 {targetDevicePath}");

        if (requireAvailableState && node.ComputedSafetyState != HostDiskSafetyState.Available)
        {
            var errorCode = node.ComputedSafetyState == HostDiskSafetyState.Protected
                ? "disk_system_protected"
                : "disk_device_in_use";
            var detail = node.ComputedReasons.Length > 0
                ? string.Join("; ", node.ComputedReasons)
                : $"设备当前安全状态为 {node.ComputedSafetyState}";
            throw new HostBridgeException(409, errorCode, $"目标设备 {node.DevicePath} 受保护或正在使用中: {detail}");
        }

        if (devRoot == "/dev" && OperatingSystem.IsLinux() && File.Exists(node.DevicePath))
        {
            VerifyLiveKernelDescriptorOrThrow(node, graph);
        }

        var (ptUuid, partUuid, signatures) = currentSignaturesProvider(node.DevicePath);
        var currentIdentity = BuildIdentity(
            graph,
            node,
            devRoot,
            ptUuid,
            partUuid,
            signatures);

        var actualDigest = currentIdentity.ComputeIdentityDigest();
        if (!string.Equals(actualDigest, expectedIdentityDigest, StringComparison.OrdinalIgnoreCase))
        {
            throw new HostBridgeException(
                409,
                "disk_identity_changed",
                $"目标设备 {node.DevicePath} 的内核实例序号、几何容量或磁盘签名在确认期间已发生变化, 请重新刷新预览");
        }

        var safePath = currentIdentity.CanonicalByDiskSeqPath ?? node.DevicePath;
        return (currentIdentity, safePath);
    }

    /// <summary>
    /// 生成要求管理员在前端弹窗手动输入的短确认码, 优先组合设备短名与序列号或身份摘要尾码
    /// </summary>
    /// <param name="identity">目标块设备身份快照</param>
    /// <param name="digest">64 位身份摘要</param>
    /// <returns>简明防误触确认码字符串</returns>
    public static string BuildConfirmationCode(HostBlockDeviceIdentity identity, string digest)
    {
        var shortName = identity.DevicePath.StartsWith("/dev/", StringComparison.Ordinal)
            ? identity.DevicePath["/dev/".Length..]
            : Path.GetFileName(identity.DevicePath);

        if (!string.IsNullOrWhiteSpace(identity.Serial))
        {
            var cleanSerial = new string(identity.Serial.Where(char.IsAsciiLetterOrDigit).ToArray());
            if (cleanSerial.Length >= 4)
            {
                return $"{shortName}:{cleanSerial[^4..].ToUpperInvariant()}";
            }
        }

        var tail = digest.Length >= 4 ? digest[..4].ToUpperInvariant() : "CONF";
        return $"{shortName}:{tail}";
    }

    /// <summary>
    /// 在真实 Linux 宿主机上通过不跟随软链的块设备 FD 验证 S_ISBLK, 主次设备号, 容量与内核 diskseq 未发生瞬间漂移
    /// </summary>
    /// <param name="node">依赖图节点</param>
    /// <param name="graph">依赖图实例</param>
    private static void VerifyLiveKernelDescriptorOrThrow(StorageGraphNode node, HostStorageDependencyGraph graph)
    {
        if (!LinuxBlockDeviceInterop.TryOpenNoFollow(
                node.DevicePath,
                LinuxBlockDeviceInterop.OpenReadOnly | LinuxBlockDeviceInterop.OpenNonBlock,
                out var handle,
                out var errno) || handle is null)
        {
            throw new HostBridgeException(
                409,
                "disk_open_verify_failed",
                $"无法打开目标块设备 {node.DevicePath} 进行身份复核 (errno={errno})");
        }

        using (handle)
        {
            if (!LinuxBlockDeviceInterop.TryStatxHandle(handle, out var statx) || !statx.IsBlockDevice)
            {
                throw new HostBridgeException(409, "disk_not_block_device", $"目标路径 {node.DevicePath} 不是有效的块设备节点");
            }

            if (statx.RdevMajor != node.Major || statx.RdevMinor != node.Minor)
            {
                throw new HostBridgeException(
                    409,
                    "disk_identity_changed",
                    $"块设备 {node.DevicePath} 主次设备号已漂移 ({statx.RdevMajor}:{statx.RdevMinor} != {node.Major}:{node.Minor})");
            }

            if (!LinuxBlockDeviceInterop.TryQueryBlockDeviceGeometry(
                    handle,
                    out var liveBytes,
                    out var liveLogicalSector,
                    out _,
                    out var liveDiskSeq))
            {
                throw new HostBridgeException(409, "disk_geometry_verify_failed", $"无法读取块设备 {node.DevicePath} 的内核几何容量");
            }

            if (node.CapacityBytes > 0 && liveBytes != node.CapacityBytes)
            {
                throw new HostBridgeException(
                    409,
                    "disk_layout_changed",
                    $"块设备 {node.DevicePath} 内核容量已改变 ({liveBytes} != {node.CapacityBytes})");
            }

            if (liveLogicalSector != node.LogicalSectorBytes)
            {
                throw new HostBridgeException(
                    409,
                    "disk_layout_changed",
                    $"块设备 {node.DevicePath} 逻辑扇区大小已改变 ({liveLogicalSector} != {node.LogicalSectorBytes})");
            }

            if (node.DiskSequence > 0 && liveDiskSeq > 0 && liveDiskSeq != node.DiskSequence)
            {
                throw new HostBridgeException(
                    409,
                    "disk_sequence_changed",
                    $"块设备 {node.DevicePath} 内核 diskseq 已变化 ({liveDiskSeq} != {node.DiskSequence}), 疑似发生拔插替换");
            }
        }

        if (node.ParentDiskName is not null)
        {
            var parentNode = graph.FindNode(node.ParentDiskName);
            if (parentNode is not null && File.Exists(parentNode.DevicePath))
            {
                VerifyLiveKernelDescriptorOrThrow(parentNode, graph);
            }
        }
    }

    /// <summary>
    /// 解析并核验 /dev/disk/by-diskseq 不可复用符号链接是否确实指向当前块设备的主次设备号
    /// </summary>
    /// <param name="node">当前节点</param>
    /// <param name="parentNode">可选父整盘节点</param>
    /// <param name="devRoot">dev 根目录</param>
    /// <returns>经验证匹配的 /dev/disk/by-diskseq 路径, 不可用时返回 null</returns>
    private static string? ResolveVerifiedByDiskSeqPath(
        StorageGraphNode node,
        StorageGraphNode? parentNode,
        string devRoot)
    {
        string? candidate = null;
        if (node.PartitionNumber.HasValue && parentNode is { DiskSequence: > 0 })
        {
            candidate = Path.Combine(
                    devRoot,
                    "disk",
                    "by-diskseq",
                    string.Create(CultureInfo.InvariantCulture, $"{parentNode.DiskSequence}-part{node.PartitionNumber.Value}"))
                .Replace('\\', '/');
        }
        else if (node.DiskSequence > 0)
        {
            candidate = Path.Combine(
                    devRoot,
                    "disk",
                    "by-diskseq",
                    node.DiskSequence.ToString(CultureInfo.InvariantCulture))
                .Replace('\\', '/');
        }

        if (candidate is null)
        {
            return null;
        }

        if (devRoot == "/dev" && OperatingSystem.IsLinux())
        {
            if (LinuxBlockDeviceInterop.TryStatxPath(candidate, followSymlinks: true, out var statx)
                && statx.IsBlockDevice
                && statx.RdevMajor == node.Major
                && statx.RdevMinor == node.Minor)
            {
                return candidate;
            }

            return null;
        }

        if (File.Exists(candidate))
        {
            return candidate;
        }

        return null;
    }

    /// <summary>
    /// 从当前节点或父整盘的 sysfs device 子目录读取型号, 序列号或 WWN 文本
    /// </summary>
    /// <param name="node">当前节点</param>
    /// <param name="parentNode">父整盘节点</param>
    /// <param name="attributeName">sysfs device 属性文件名</param>
    /// <returns>修剪后的文本或 null</returns>
    private static string? ReadNodeHardwareText(StorageGraphNode node, StorageGraphNode? parentNode, string attributeName)
    {
        var baseSys = parentNode?.SysPath ?? node.SysPath;
        return HostStorageDependencyGraph.ReadOptionalSingleLine(Path.Combine(baseSys, "device", attributeName));
    }
}
