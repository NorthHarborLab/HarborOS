using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace MistyBerry.HostBridge.Disks;

/// <summary>
/// 表示依赖图中解析出的单条 Linux mountinfo 挂载记录
/// </summary>
/// <param name="MountId">内核挂载节点唯一编号</param>
/// <param name="ParentMountId">父挂载节点编号</param>
/// <param name="Major">挂载底层块设备主设备号</param>
/// <param name="Minor">挂载底层块设备次设备号</param>
/// <param name="Root">挂载子根路径</param>
/// <param name="MountPoint">解码后的挂载目标路径</param>
/// <param name="MountOptions">VFS 层挂载选项数组</param>
/// <param name="FileSystemType">文件系统类型名</param>
/// <param name="MountSource">挂载源描述</param>
/// <param name="SuperOptions">超级块选项原始字符串</param>
internal sealed record ParsedMountInfoEntry(
    int MountId,
    int ParentMountId,
    uint Major,
    uint Minor,
    string Root,
    string MountPoint,
    string[] MountOptions,
    string FileSystemType,
    string MountSource,
    string SuperOptions);

/// <summary>
/// 表示单个内核块设备节点在完整有向依赖图中的内部拓扑与五态安全分类结果
/// </summary>
internal sealed class StorageGraphNode
{
    /// <summary>
    /// 获取内核块设备短名称如 nvme0n1, nvme0n1p3, md0, dm-0 或 loop0
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// 获取设备完整路径如 /dev/nvme0n1
    /// </summary>
    public required string DevicePath { get; init; }

    /// <summary>
    /// 获取节点语义类型 disk, part, raid, crypt, lvm, dm 或 loop
    /// </summary>
    public required string Kind { get; set; }

    /// <summary>
    /// 获取在 sysfs 中的目录绝对路径
    /// </summary>
    public required string SysPath { get; init; }

    /// <summary>
    /// 获取块设备主设备号
    /// </summary>
    public uint Major { get; init; }

    /// <summary>
    /// 获取块设备次设备号
    /// </summary>
    public uint Minor { get; init; }

    /// <summary>
    /// 获取内核单调递增的 diskseq 实例编号
    /// </summary>
    public ulong DiskSequence { get; init; }

    /// <summary>
    /// 获取精确字节容量
    /// </summary>
    public long CapacityBytes { get; init; }

    /// <summary>
    /// 获取逻辑扇区字节大小
    /// </summary>
    public int LogicalSectorBytes { get; init; } = 512;

    /// <summary>
    /// 获取物理扇区字节大小
    /// </summary>
    public int PhysicalSectorBytes { get; init; } = 512;

    /// <summary>
    /// 获取分区编号, 非分区为 null
    /// </summary>
    public int? PartitionNumber { get; init; }

    /// <summary>
    /// 获取分区起始字节偏移, 非分区为 null
    /// </summary>
    public long? PartitionStartBytes { get; init; }

    /// <summary>
    /// 获取是否为只读块设备
    /// </summary>
    public bool ReadOnly { get; init; }

    /// <summary>
    /// 获取是否为可移动介质
    /// </summary>
    public bool Removable { get; init; }

    /// <summary>
    /// 获取机械旋转标记
    /// </summary>
    public int Rotational { get; init; }

    /// <summary>
    /// 获取若为分区时指向的直接父整盘短名
    /// </summary>
    public string? ParentDiskName { get; set; }

    /// <summary>
    /// 获取若为 dm 映射设备时的映射名称如 mistyberry_crypt_data
    /// </summary>
    public string? DmName { get; init; }

    /// <summary>
    /// 获取若为 dm 映射设备时的内核 DM UUID 如 CRYPT-LUKS2-... 或 LVM-...
    /// </summary>
    public string? DmUuid { get; init; }

    /// <summary>
    /// 获取物理整盘包含的直接子分区短名集合
    /// </summary>
    public HashSet<string> ChildPartitions { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// 获取直接持有当前块设备的上层设备短名集合如 md0, dm-0 或 loop0
    /// </summary>
    public HashSet<string> Holders { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// 获取当前块设备直接依赖的底层从属设备短名集合
    /// </summary>
    public HashSet<string> Slaves { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// 获取同属一个多设备文件系统如 Btrfs 的关联伙伴设备短名集合
    /// </summary>
    public HashSet<string> PeerFilesystemDevices { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// 获取直接挂载在当前设备上的所有跨命名空间挂载记录
    /// </summary>
    public List<ParsedMountInfoEntry> DirectMounts { get; } = [];

    /// <summary>
    /// 获取当前节点自身直接命中的系统保护原因集合
    /// </summary>
    public HashSet<string> DirectProtectedReasons { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// 获取当前节点自身直接命中的活动占用原因集合
    /// </summary>
    public HashSet<string> DirectInUseReasons { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// 获取经完整依赖闭包传递计算后的五态安全分类
    /// </summary>
    public HostDiskSafetyState ComputedSafetyState { get; set; } = HostDiskSafetyState.Unknown;

    /// <summary>
    /// 获取经完整依赖闭包汇总后的中文保护或占用原因数组
    /// </summary>
    public string[] ComputedReasons { get; set; } = [];

    /// <summary>
    /// 获取经完整依赖闭包汇总后的关联活动挂载点数组
    /// </summary>
    public string[] DependentMountPoints { get; set; } = [];
}

/// <summary>
/// 构建覆盖整盘/分区双向边, dm/md/lvm 映射, 跨命名空间 mountinfo, swapfile, loop 后端, OverlayFS 与 Btrfs 的有向存储依赖图
/// </summary>
internal sealed class HostStorageDependencyGraph
{
    /// <summary>
    /// 标准 sysfs 块大小单位 512 字节
    /// </summary>
    private const long SysfsSectorUnitBytes = 512L;

    /// <summary>
    /// 始终不可削减的宿主机核心受保护路径集合
    /// </summary>
    private static readonly string[] BuiltInProtectedPaths =
    [
        "/",
        "/boot",
        "/boot/efi",
        "/etc",
        "/usr",
        "/var",
        "/opt/mistyberry",
        "/var/lib/mistyberry",
        "/var/lib/docker",
        "/var/lib/containers",
    ];

    /// <summary>
    /// 按设备短名索引的图节点字典
    /// </summary>
    private readonly Dictionary<string, StorageGraphNode> _nodesByName;

    /// <summary>
    /// 按设备完整路径索引的图节点字典
    /// </summary>
    private readonly Dictionary<string, StorageGraphNode> _nodesByPath;

    /// <summary>
    /// 按主次设备号键索引的图节点字典
    /// </summary>
    private readonly Dictionary<(uint Major, uint Minor), StorageGraphNode> _nodesByDevNumber;

    /// <summary>
    /// 初始化构建完成的存储有向依赖图实例
    /// </summary>
    /// <param name="bootId">当前内核 boot_id</param>
    /// <param name="topologyComplete">拓扑扫描是否完整无错</param>
    /// <param name="incompleteReason">不完整时的原因描述</param>
    /// <param name="topologyVersion">确定性拓扑摘要版本</param>
    /// <param name="nodesByName">按名称索引的节点表</param>
    /// <param name="allMounts">去重后的全量挂载记录列表</param>
    private HostStorageDependencyGraph(
        string bootId,
        bool topologyComplete,
        string? incompleteReason,
        string topologyVersion,
        Dictionary<string, StorageGraphNode> nodesByName,
        IReadOnlyList<ParsedMountInfoEntry> allMounts)
    {
        BootId = bootId;
        TopologyComplete = topologyComplete;
        IncompleteReason = incompleteReason;
        TopologyVersion = topologyVersion;
        _nodesByName = nodesByName;
        AllMounts = allMounts;
        _nodesByPath = new Dictionary<string, StorageGraphNode>(nodesByName.Count, StringComparer.Ordinal);
        _nodesByDevNumber = new Dictionary<(uint Major, uint Minor), StorageGraphNode>(nodesByName.Count);

        foreach (var node in nodesByName.Values)
        {
            _nodesByPath[node.DevicePath] = node;
            if (!string.IsNullOrWhiteSpace(node.DmName))
            {
                _nodesByPath[$"/dev/mapper/{node.DmName}"] = node;
            }

            if (node.Major > 0)
            {
                _nodesByDevNumber[(node.Major, node.Minor)] = node;
            }
        }
    }

    /// <summary>
    /// 获取当前内核启动周期标识
    /// </summary>
    public string BootId { get; }

    /// <summary>
    /// 获取拓扑图是否完整无读取缺失, 为 false 时所有写操作必须失败关闭
    /// </summary>
    public bool TopologyComplete { get; }

    /// <summary>
    /// 获取拓扑采集不完整时的具体故障说明
    /// </summary>
    public string? IncompleteReason { get; }

    /// <summary>
    /// 获取当前拓扑结构的确定性 SHA256 短版本摘要
    /// </summary>
    public string TopologyVersion { get; }

    /// <summary>
    /// 获取去重后的全机活动挂载记录集合
    /// </summary>
    public IReadOnlyList<ParsedMountInfoEntry> AllMounts { get; }

    /// <summary>
    /// 获取图中识别到的全部块设备节点集合
    /// </summary>
    public IReadOnlyCollection<StorageGraphNode> Nodes => _nodesByName.Values;

    /// <summary>
    /// 按设备路径或内核短名称查找图节点
    /// </summary>
    /// <param name="pathOrName">块设备路径如 /dev/sdb1, /dev/mapper/xxx 或短名 sdb1</param>
    /// <returns>匹配的图节点, 未找到时返回 null</returns>
    public StorageGraphNode? FindNode(string? pathOrName)
    {
        if (string.IsNullOrWhiteSpace(pathOrName))
        {
            return null;
        }

        var trimmed = pathOrName.Trim();
        if (_nodesByPath.TryGetValue(trimmed, out var byPath))
        {
            return byPath;
        }

        if (_nodesByName.TryGetValue(trimmed, out var byName))
        {
            return byName;
        }

        if (trimmed.StartsWith("/dev/", StringComparison.Ordinal))
        {
            var shortName = trimmed["/dev/".Length..];
            if (_nodesByName.TryGetValue(shortName, out var byShort))
            {
                return byShort;
            }
        }

        return null;
    }

    /// <summary>
    /// 按块设备主次设备号查找图节点
    /// </summary>
    /// <param name="major">主设备号</param>
    /// <param name="minor">次设备号</param>
    /// <returns>匹配的图节点或 null</returns>
    public StorageGraphNode? FindNodeByDeviceNumber(uint major, uint minor) =>
        _nodesByDevNumber.GetValueOrDefault((major, minor));

    /// <summary>
    /// 计算对一组目标设备执行写操作时必须一并加锁的全部祖先, 父整盘, 子分区, 持有者与伙伴设备规范键集合
    /// </summary>
    /// <param name="targetPathsOrNames">本次操作涉及的一个或多个设备路径</param>
    /// <returns>按字典序排列的去重锁资源键数组</returns>
    public string[] GetLockClosureKeys(IEnumerable<string> targetPathsOrNames)
    {
        var visitedNodes = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<StorageGraphNode>();
        var rawFallbackKeys = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var raw in targetPathsOrNames)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var node = FindNode(raw);
            if (node is not null)
            {
                if (visitedNodes.Add(node.Name))
                {
                    queue.Enqueue(node);
                }
            }
            else
            {
                rawFallbackKeys.Add(SanitizeLockKey(raw));
            }
        }

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            EnqueueIfUnvisited(current.ParentDiskName, visitedNodes, queue);
            foreach (var child in current.ChildPartitions)
            {
                EnqueueIfUnvisited(child, visitedNodes, queue);
            }

            foreach (var holder in current.Holders)
            {
                EnqueueIfUnvisited(holder, visitedNodes, queue);
            }

            foreach (var slave in current.Slaves)
            {
                EnqueueIfUnvisited(slave, visitedNodes, queue);
            }

            foreach (var peer in current.PeerFilesystemDevices)
            {
                EnqueueIfUnvisited(peer, visitedNodes, queue);
            }
        }

        foreach (var nodeName in visitedNodes)
        {
            var node = _nodesByName[nodeName];
            var key = node.DiskSequence > 0
                ? $"dev-{node.Major}-{node.Minor}-seq-{node.DiskSequence}"
                : $"dev-{node.Major}-{node.Minor}-{SanitizeLockKey(node.Name)}";
            rawFallbackKeys.Add(key);
        }

        return [.. rawFallbackKeys];
    }

    /// <summary>
    /// 获取受指定设备破坏或卸载动作波及的全部上下游块设备路径与挂载点集合
    /// </summary>
    /// <param name="targetPathOrName">目标设备路径或短名</param>
    /// <returns>受影响设备路径数组与挂载点数组元组</returns>
    public (string[] AffectedDevices, string[] AffectedMounts) GetImpactedUpperSubtree(string targetPathOrName)
    {
        var start = FindNode(targetPathOrName);
        if (start is null)
        {
            return ([], []);
        }

        var devices = new SortedSet<string>(StringComparer.Ordinal);
        var mounts = new SortedSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<StorageGraphNode>();
        visited.Add(start.Name);
        queue.Enqueue(start);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            devices.Add(current.DevicePath);
            foreach (var mount in current.DirectMounts)
            {
                mounts.Add(mount.MountPoint);
            }

            foreach (var child in current.ChildPartitions)
            {
                EnqueueIfUnvisited(child, visited, queue);
            }

            foreach (var holder in current.Holders)
            {
                EnqueueIfUnvisited(holder, visited, queue);
            }

            foreach (var peer in current.PeerFilesystemDevices)
            {
                EnqueueIfUnvisited(peer, visited, queue);
            }
        }

        return ([.. devices], [.. mounts]);
    }

    /// <summary>
    /// 从指定虚拟文件系统根目录完整扫描并构建有向存储依赖图, 任何核心读取异常均保持失败关闭
    /// </summary>
    /// <param name="procRoot">proc 根目录默认 /proc</param>
    /// <param name="sysRoot">sys 根目录默认 /sys</param>
    /// <param name="devRoot">dev 根目录默认 /dev</param>
    /// <param name="additionalProtectedPaths">宿主业务追加的受保护数据目录列表</param>
    /// <returns>构建完成的不可变有向依赖图快照</returns>
    public static HostStorageDependencyGraph Build(
        string procRoot = "/proc",
        string sysRoot = "/sys",
        string devRoot = "/dev",
        IEnumerable<string>? additionalProtectedPaths = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(procRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(sysRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(devRoot);

        var bootId = ReadOptionalSingleLine(Path.Combine(procRoot, "sys", "kernel", "random", "boot_id")) ?? "unknown-boot";
        var sysBlockDir = Path.Combine(sysRoot, "block");
        var sysClassBlockDir = Path.Combine(sysRoot, "class", "block");
        var nodesByName = new Dictionary<string, StorageGraphNode>(StringComparer.Ordinal);

        if (!Directory.Exists(sysBlockDir))
        {
            return new HostStorageDependencyGraph(
                bootId,
                topologyComplete: false,
                incompleteReason: $"未找到 sysfs 块设备目录 {sysBlockDir}",
                topologyVersion: "incomplete",
                nodesByName,
                []);
        }

        var topologyComplete = true;
        string? incompleteReason = null;

        try
        {
            var topDirs = Directory.GetDirectories(sysBlockDir);
            Array.Sort(topDirs, StringComparer.Ordinal);
            foreach (var diskDir in topDirs)
            {
                var diskName = Path.GetFileName(diskDir);
                if (string.IsNullOrWhiteSpace(diskName)
                    || diskName.StartsWith("ram", StringComparison.Ordinal)
                    || diskName.StartsWith("zram", StringComparison.Ordinal))
                {
                    continue;
                }

                var topNode = ReadBlockNode(diskDir, diskName, parentDiskName: null, devRoot);
                if (topNode is null)
                {
                    topologyComplete = false;
                    incompleteReason ??= $"无法解析块设备元数据: {diskName}";
                    continue;
                }

                nodesByName[diskName] = topNode;

                foreach (var subDir in EnumeratePartitionDirectories(diskDir, diskName))
                {
                    var partName = Path.GetFileName(subDir);
                    var partNode = ReadBlockNode(subDir, partName, diskName, devRoot);
                    if (partNode is null)
                    {
                        topologyComplete = false;
                        incompleteReason ??= $"无法解析分区元数据: {partName}";
                        continue;
                    }

                    nodesByName[partName] = partNode;
                    topNode.ChildPartitions.Add(partName);
                }
            }

            if (Directory.Exists(sysClassBlockDir))
            {
                foreach (var classEntry in Directory.GetDirectories(sysClassBlockDir))
                {
                    var entryName = Path.GetFileName(classEntry);
                    if (string.IsNullOrWhiteSpace(entryName)
                        || nodesByName.ContainsKey(entryName)
                        || entryName.StartsWith("ram", StringComparison.Ordinal)
                        || entryName.StartsWith("zram", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var parentName = TryResolveParentDiskFromClassEntry(classEntry, nodesByName);
                    var extraNode = ReadBlockNode(classEntry, entryName, parentName, devRoot);
                    if (extraNode is not null)
                    {
                        nodesByName[entryName] = extraNode;
                        if (parentName is not null && nodesByName.TryGetValue(parentName, out var parentNode))
                        {
                            parentNode.ChildPartitions.Add(entryName);
                        }
                    }
                }
            }

            WireHoldersAndSlaves(nodesByName);
            WireBtrfsMultiDevicePeers(sysRoot, nodesByName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new HostStorageDependencyGraph(
                bootId,
                topologyComplete: false,
                incompleteReason: $"读取 sysfs 存储依赖异常: {ex.Message}",
                topologyVersion: "incomplete",
                nodesByName,
                []);
        }

        var (mountsOk, mountsError, allMounts) = ReadAllNamespaceMountInfos(procRoot);
        if (!mountsOk)
        {
            topologyComplete = false;
            incompleteReason ??= mountsError;
        }

        var nodesByDev = new Dictionary<(uint Major, uint Minor), StorageGraphNode>();
        var nodesByPath = new Dictionary<string, StorageGraphNode>(StringComparer.Ordinal);
        foreach (var node in nodesByName.Values)
        {
            nodesByPath[node.DevicePath] = node;
            if (!string.IsNullOrWhiteSpace(node.DmName))
            {
                nodesByPath[$"/dev/mapper/{node.DmName}"] = node;
            }

            if (node.Major > 0)
            {
                nodesByDev[(node.Major, node.Minor)] = node;
            }
        }

        var protectedSet = BuildProtectedPathSet(additionalProtectedPaths);
        BindMountsAndOverlays(allMounts, nodesByDev, nodesByPath, protectedSet, devRoot == "/dev");
        var swapsOk = BindActiveSwaps(procRoot, allMounts, nodesByDev, nodesByPath, devRoot == "/dev");
        if (!swapsOk)
        {
            topologyComplete = false;
            incompleteReason ??= "解析 /proc/swaps 交换空间依赖失败";
        }

        BindLoopBackingFiles(nodesByName, allMounts, nodesByDev, devRoot == "/dev");
        BindExplicitProtectedDirectories(protectedSet, allMounts, nodesByDev, devRoot == "/dev");

        ComputeSafetyStates(nodesByName, topologyComplete, incompleteReason);
        var version = ComputeTopologyDigest(bootId, topologyComplete, nodesByName, allMounts);

        return new HostStorageDependencyGraph(
            bootId,
            topologyComplete,
            incompleteReason,
            version,
            nodesByName,
            allMounts);
    }

    /// <summary>
    /// 若给定节点名尚未访问则加入遍历队列
    /// </summary>
    /// <param name="nodeName">待入队节点短名</param>
    /// <param name="visited">已访问集合</param>
    /// <param name="queue">广度优先队列</param>
    private void EnqueueIfUnvisited(string? nodeName, HashSet<string> visited, Queue<StorageGraphNode> queue)
    {
        if (!string.IsNullOrWhiteSpace(nodeName)
            && _nodesByName.TryGetValue(nodeName, out var next)
            && visited.Add(next.Name))
        {
            queue.Enqueue(next);
        }
    }

    /// <summary>
    /// 读取单个 sysfs 块设备目录的设备号, 容量, 扇区, diskseq 与类型分类
    /// </summary>
    /// <param name="sysDir">sysfs 节点目录</param>
    /// <param name="name">内核短名</param>
    /// <param name="parentDiskName">可选父整盘短名</param>
    /// <param name="devRoot">dev 根目录</param>
    /// <returns>构建的节点对象, 关键 dev 号缺失时返回 null</returns>
    private static StorageGraphNode? ReadBlockNode(
        string sysDir,
        string name,
        string? parentDiskName,
        string devRoot)
    {
        var devText = ReadOptionalSingleLine(Path.Combine(sysDir, "dev"));
        if (!TryParseMajorMinor(devText, out var major, out var minor))
        {
            return null;
        }

        var rawSectors = ParseOptionalInt64(ReadOptionalSingleLine(Path.Combine(sysDir, "size"))) ?? 0L;
        var capacityBytes = rawSectors > 0 && rawSectors <= long.MaxValue / SysfsSectorUnitBytes
            ? rawSectors * SysfsSectorUnitBytes
            : 0L;

        var queueDir = parentDiskName is not null
            ? Path.Combine(Path.GetDirectoryName(sysDir) ?? sysDir, "queue")
            : Path.Combine(sysDir, "queue");
        var logicalSector = (int)Math.Clamp(
            ParseOptionalInt64(ReadOptionalSingleLine(Path.Combine(queueDir, "logical_block_size"))) ?? 512L,
            512L,
            65536L);
        var physicalSector = (int)Math.Clamp(
            ParseOptionalInt64(ReadOptionalSingleLine(Path.Combine(queueDir, "physical_block_size"))) ?? logicalSector,
            logicalSector,
            1048576L);

        var diskSeq = ParseOptionalUInt64(ReadOptionalSingleLine(Path.Combine(sysDir, "diskseq"))) ?? 0UL;
        var partNum = (int?)ParseOptionalInt64(ReadOptionalSingleLine(Path.Combine(sysDir, "partition")));
        var startSectors = ParseOptionalInt64(ReadOptionalSingleLine(Path.Combine(sysDir, "start")));
        long? partStartBytes = partNum.HasValue && startSectors.HasValue && startSectors.Value >= 0
            ? checked(startSectors.Value * SysfsSectorUnitBytes)
            : null;

        var dmName = ReadOptionalSingleLine(Path.Combine(sysDir, "dm", "name"));
        var dmUuid = ReadOptionalSingleLine(Path.Combine(sysDir, "dm", "uuid"));
        var kind = ClassifyNodeKind(sysDir, name, parentDiskName, partNum, dmUuid);
        var devPath = Path.Combine(devRoot, name).Replace('\\', '/');

        if (diskSeq == 0 && devRoot == "/dev" && OperatingSystem.IsLinux())
        {
            if (LinuxBlockDeviceInterop.TryOpenNoFollow(
                    devPath,
                    LinuxBlockDeviceInterop.OpenReadOnly | LinuxBlockDeviceInterop.OpenNonBlock,
                    out var handle,
                    out _) && handle is not null)
            {
                using (handle)
                {
                    if (LinuxBlockDeviceInterop.TryQueryBlockDeviceGeometry(handle, out var ioctlBytes, out _, out _, out var ioctlSeq))
                    {
                        if (ioctlSeq > 0)
                        {
                            diskSeq = ioctlSeq;
                        }

                        if (capacityBytes == 0 && ioctlBytes > 0)
                        {
                            capacityBytes = ioctlBytes;
                        }
                    }
                }
            }
        }

        return new StorageGraphNode
        {
            Name = name,
            DevicePath = devPath,
            Kind = kind,
            SysPath = sysDir,
            Major = major,
            Minor = minor,
            DiskSequence = diskSeq,
            CapacityBytes = capacityBytes,
            LogicalSectorBytes = logicalSector,
            PhysicalSectorBytes = physicalSector,
            PartitionNumber = partNum,
            PartitionStartBytes = partStartBytes,
            ReadOnly = ReadOptionalSingleLine(Path.Combine(sysDir, "ro")) == "1",
            Removable = ReadOptionalSingleLine(Path.Combine(sysDir, "removable")) == "1",
            Rotational = ReadOptionalSingleLine(Path.Combine(queueDir, "rotational")) == "1" ? 1 : 0,
            ParentDiskName = parentDiskName,
            DmName = dmName,
            DmUuid = dmUuid,
        };
    }

    /// <summary>
    /// 识别块设备节点的领域类型
    /// </summary>
    /// <param name="sysDir">sysfs 路径</param>
    /// <param name="name">设备短名</param>
    /// <param name="parentDiskName">父整盘名称</param>
    /// <param name="partNumber">分区号</param>
    /// <param name="dmUuid">设备映射器标识 (Device Mapper UUID)</param>
    /// <returns>类型标签字符串</returns>
    private static string ClassifyNodeKind(
        string sysDir,
        string name,
        string? parentDiskName,
        int? partNumber,
        string? dmUuid)
    {
        if (parentDiskName is not null || partNumber.HasValue)
        {
            return "part";
        }

        if (name.StartsWith("loop", StringComparison.Ordinal))
        {
            return "loop";
        }

        if (name.StartsWith("md", StringComparison.Ordinal) || Directory.Exists(Path.Combine(sysDir, "md")))
        {
            return "raid";
        }

        if (name.StartsWith("dm-", StringComparison.Ordinal) || Directory.Exists(Path.Combine(sysDir, "dm")))
        {
            if (!string.IsNullOrWhiteSpace(dmUuid))
            {
                if (dmUuid.StartsWith("CRYPT-", StringComparison.OrdinalIgnoreCase))
                {
                    return "crypt";
                }

                if (dmUuid.StartsWith("LVM-", StringComparison.OrdinalIgnoreCase))
                {
                    return "lvm";
                }
            }

            return "dm";
        }

        return "disk";
    }

    /// <summary>
    /// 枚举物理盘 sysfs 目录下的全部直接子分区目录
    /// </summary>
    /// <param name="diskDir">整盘 sysfs 目录</param>
    /// <param name="diskName">整盘短名</param>
    /// <returns>按目录名排序的分区路径列表</returns>
    private static List<string> EnumeratePartitionDirectories(string diskDir, string diskName)
    {
        var result = new List<string>();
        foreach (var subDir in Directory.GetDirectories(diskDir))
        {
            var subName = Path.GetFileName(subDir);
            if (string.IsNullOrWhiteSpace(subName))
            {
                continue;
            }

            if (File.Exists(Path.Combine(subDir, "partition"))
                || (subName.StartsWith(diskName, StringComparison.Ordinal) && File.Exists(Path.Combine(subDir, "dev"))))
            {
                result.Add(subDir);
            }
        }

        result.Sort(StringComparer.Ordinal);
        return result;
    }

    /// <summary>
    /// 从 /sys/class/block 符号链接目标反查分区所属的父整盘短名
    /// </summary>
    /// <param name="classEntry">class/block 条目路径</param>
    /// <param name="nodesByName">已加载的顶层设备字典</param>
    /// <returns>父整盘短名或 null</returns>
    private static string? TryResolveParentDiskFromClassEntry(
        string classEntry,
        Dictionary<string, StorageGraphNode> nodesByName)
    {
        if (!File.Exists(Path.Combine(classEntry, "partition")))
        {
            return null;
        }

        try
        {
            var target = Directory.ResolveLinkTarget(classEntry, returnFinalTarget: true);
            var parentDirName = target is null ? null : Path.GetFileName(Path.GetDirectoryName(target.FullName));
            if (!string.IsNullOrWhiteSpace(parentDirName) && nodesByName.ContainsKey(parentDirName))
            {
                return parentDirName;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return null;
    }

    /// <summary>
    /// 双向连接所有块设备 sysfs holders 与 slaves 引用边
    /// </summary>
    /// <param name="nodesByName">图节点集合</param>
    private static void WireHoldersAndSlaves(Dictionary<string, StorageGraphNode> nodesByName)
    {
        foreach (var node in nodesByName.Values)
        {
            var holdersDir = Path.Combine(node.SysPath, "holders");
            if (Directory.Exists(holdersDir))
            {
                foreach (var entry in Directory.EnumerateFileSystemEntries(holdersDir))
                {
                    var holderName = Path.GetFileName(entry);
                    if (!string.IsNullOrWhiteSpace(holderName))
                    {
                        node.Holders.Add(holderName);
                        if (nodesByName.TryGetValue(holderName, out var holderNode))
                        {
                            holderNode.Slaves.Add(node.Name);
                        }
                    }
                }
            }

            var slavesDir = Path.Combine(node.SysPath, "slaves");
            if (Directory.Exists(slavesDir))
            {
                foreach (var entry in Directory.EnumerateFileSystemEntries(slavesDir))
                {
                    var slaveName = Path.GetFileName(entry);
                    if (!string.IsNullOrWhiteSpace(slaveName))
                    {
                        node.Slaves.Add(slaveName);
                        if (nodesByName.TryGetValue(slaveName, out var slaveNode))
                        {
                            slaveNode.Holders.Add(node.Name);
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// 解析 /sys/fs/btrfs/*/devices 下的多设备文件系统同伴关系以防副成员盘被误判为空闲
    /// </summary>
    /// <param name="sysRoot">sys 根目录</param>
    /// <param name="nodesByName">图节点集合</param>
    private static void WireBtrfsMultiDevicePeers(string sysRoot, Dictionary<string, StorageGraphNode> nodesByName)
    {
        var btrfsRoot = Path.Combine(sysRoot, "fs", "btrfs");
        if (!Directory.Exists(btrfsRoot))
        {
            return;
        }

        foreach (var fsDir in Directory.EnumerateDirectories(btrfsRoot))
        {
            var devicesDir = Path.Combine(fsDir, "devices");
            if (!Directory.Exists(devicesDir))
            {
                continue;
            }

            var members = Directory.EnumerateFileSystemEntries(devicesDir)
                .Select(Path.GetFileName)
                .Where(static n => !string.IsNullOrWhiteSpace(n))
                .Select(static n => n!)
                .ToArray();

            if (members.Length <= 1)
            {
                continue;
            }

            foreach (var left in members)
            {
                if (!nodesByName.TryGetValue(left, out var leftNode))
                {
                    continue;
                }

                foreach (var right in members)
                {
                    if (!string.Equals(left, right, StringComparison.Ordinal) && nodesByName.ContainsKey(right))
                    {
                        leftNode.PeerFilesystemDevices.Add(right);
                    }
                }
            }
        }
    }

    /// <summary>
    /// 去重扫描 /proc/self/mountinfo 及可见进程独立 Mount Namespace 的挂载记录, 测试夹具仅提供 /proc/mounts 时兼容解析
    /// </summary>
    /// <param name="procRoot">proc 根目录</param>
    /// <returns>是否完整成功, 错误原因与合并挂载列表</returns>
    private static (bool Complete, string? Error, List<ParsedMountInfoEntry> Mounts) ReadAllNamespaceMountInfos(string procRoot)
    {
        var mounts = new List<ParsedMountInfoEntry>();
        var seenMountKeys = new HashSet<string>(StringComparer.Ordinal);
        var selfMountInfo = Path.Combine(procRoot, "self", "mountinfo");
        var legacyMounts = Path.Combine(procRoot, "mounts");

        if (File.Exists(selfMountInfo))
        {
            if (!TryParseMountInfoFile(selfMountInfo, mounts, seenMountKeys))
            {
                return (false, $"解析 {selfMountInfo} 失败", mounts);
            }

            var seenNamespaces = new HashSet<string>(StringComparer.Ordinal);
            var selfNs = TryReadNamespaceToken(Path.Combine(procRoot, "self", "ns", "mnt"));
            if (selfNs is not null)
            {
                seenNamespaces.Add(selfNs);
            }

            try
            {
                foreach (var dir in Directory.EnumerateDirectories(procRoot))
                {
                    var pidText = Path.GetFileName(dir);
                    if (string.IsNullOrEmpty(pidText) || !char.IsAsciiDigit(pidText[0]) || !int.TryParse(pidText, out _))
                    {
                        continue;
                    }

                    var nsPath = Path.Combine(dir, "ns", "mnt");
                    var nsToken = TryReadNamespaceToken(nsPath);
                    if (nsToken is not null && !seenNamespaces.Add(nsToken))
                    {
                        continue;
                    }

                    var pidMountInfo = Path.Combine(dir, "mountinfo");
                    if (File.Exists(pidMountInfo))
                    {
                        _ = TryParseMountInfoFile(pidMountInfo, mounts, seenMountKeys);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }

            return (true, null, mounts);
        }

        if (File.Exists(legacyMounts))
        {
            if (!TryParseLegacyProcMountsFile(legacyMounts, mounts, seenMountKeys))
            {
                return (false, $"解析 {legacyMounts} 失败", mounts);
            }

            return (true, null, mounts);
        }

        return (false, "未找到 /proc/self/mountinfo 或 /proc/mounts", mounts);
    }

    /// <summary>
    /// 读取进程 mount namespace 标识链接目标用于跨进程去重
    /// </summary>
    /// <param name="nsLinkPath">ns/mnt 符号链接路径</param>
    /// <returns>命名空间链接目标文本或 null</returns>
    private static string? TryReadNamespaceToken(string nsLinkPath)
    {
        try
        {
            var target = File.ResolveLinkTarget(nsLinkPath, returnFinalTarget: false);
            return target?.Name ?? target?.FullName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// 解析单个 Linux mountinfo 文件并将未见过的挂载项追加到结果列表
    /// </summary>
    /// <param name="filePath">mountinfo 文件路径</param>
    /// <param name="output">挂载累加列表</param>
    /// <param name="seenKeys">去重键集合</param>
    /// <returns>文件读取解析正常时返回 true</returns>
    private static bool TryParseMountInfoFile(
        string filePath,
        List<ParsedMountInfoEntry> output,
        HashSet<string> seenKeys)
    {
        string[] lines;
        try
        {
            lines = File.ReadAllLines(filePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        foreach (var rawLine in lines)
        {
            if (string.IsNullOrWhiteSpace(rawLine))
            {
                continue;
            }

            var sepIndex = rawLine.IndexOf(" - ", StringComparison.Ordinal);
            if (sepIndex <= 0)
            {
                continue;
            }

            var leftParts = rawLine[..sepIndex].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var rightParts = rawLine[(sepIndex + 3)..].Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            if (leftParts.Length < 6 || rightParts.Length < 2)
            {
                continue;
            }

            if (!int.TryParse(leftParts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var mountId)
                || !int.TryParse(leftParts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parentId)
                || !TryParseMajorMinor(leftParts[2], out var major, out var minor))
            {
                continue;
            }

            var root = UnescapeMountOctal(leftParts[3]);
            var mountPoint = UnescapeMountOctal(leftParts[4]);
            var mountOpts = leftParts[5].Split(',', StringSplitOptions.RemoveEmptyEntries);
            var fsType = UnescapeMountOctal(rightParts[0]);
            var mountSource = UnescapeMountOctal(rightParts[1]);
            var superOpts = rightParts.Length >= 3 ? rightParts[2] : string.Empty;

            var dedupKey = $"{major}:{minor}|{mountPoint}|{fsType}|{mountSource}|{root}";
            if (seenKeys.Add(dedupKey))
            {
                output.Add(new ParsedMountInfoEntry(
                    mountId,
                    parentId,
                    major,
                    minor,
                    root,
                    mountPoint,
                    mountOpts,
                    fsType,
                    mountSource,
                    superOpts));
            }
        }

        return true;
    }

    /// <summary>
    /// 兼容解析测试夹具中的 /proc/mounts 格式记录
    /// </summary>
    /// <param name="filePath">/proc/mounts 路径</param>
    /// <param name="output">挂载累加列表</param>
    /// <param name="seenKeys">去重键集合</param>
    /// <returns>读取成功返回 true</returns>
    private static bool TryParseLegacyProcMountsFile(
        string filePath,
        List<ParsedMountInfoEntry> output,
        HashSet<string> seenKeys)
    {
        string[] lines;
        try
        {
            lines = File.ReadAllLines(filePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        var nextId = 1;
        foreach (var rawLine in lines)
        {
            if (string.IsNullOrWhiteSpace(rawLine))
            {
                continue;
            }

            var parts = rawLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 4)
            {
                continue;
            }

            var source = UnescapeMountOctal(parts[0]);
            var mountPoint = UnescapeMountOctal(parts[1]);
            var fsType = UnescapeMountOctal(parts[2]);
            var opts = parts[3].Split(',', StringSplitOptions.RemoveEmptyEntries);
            var dedupKey = $"0:0|{mountPoint}|{fsType}|{source}|/";
            if (seenKeys.Add(dedupKey))
            {
                output.Add(new ParsedMountInfoEntry(
                    nextId++,
                    0,
                    0,
                    0,
                    "/",
                    mountPoint,
                    opts,
                    fsType,
                    source,
                    parts[3]));
            }
        }

        return true;
    }

    /// <summary>
    /// 将所有挂载记录与 OverlayFS 底层目录映射到对应块设备节点并标记保护或占用原因
    /// </summary>
    /// <param name="mounts">全量挂载记录</param>
    /// <param name="nodesByDev">按设备号索引字典</param>
    /// <param name="nodesByPath">按路径索引字典</param>
    /// <param name="protectedPaths">受保护核心路径集</param>
    /// <param name="allowLiveStatx">是否允许对真实宿主机路径执行 statx 反查</param>
    private static void BindMountsAndOverlays(
        List<ParsedMountInfoEntry> mounts,
        Dictionary<(uint Major, uint Minor), StorageGraphNode> nodesByDev,
        Dictionary<string, StorageGraphNode> nodesByPath,
        HashSet<string> protectedPaths,
        bool allowLiveStatx)
    {
        foreach (var mount in mounts)
        {
            var owner = ResolveBackingNodeForMount(mount, nodesByDev, nodesByPath);
            if (owner is not null)
            {
                owner.DirectMounts.Add(mount);
                if (IsMountPointSystemProtected(mount.MountPoint, protectedPaths))
                {
                    owner.DirectProtectedReasons.Add($"承载宿主机关键挂载目录 {mount.MountPoint}");
                }
                else
                {
                    owner.DirectInUseReasons.Add($"已挂载至 {mount.MountPoint}");
                }
            }

            if (string.Equals(mount.FileSystemType, "overlay", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(mount.SuperOptions))
            {
                foreach (var opt in mount.SuperOptions.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    string? rawDirs = null;
                    if (opt.StartsWith("lowerdir=", StringComparison.Ordinal))
                    {
                        rawDirs = opt["lowerdir=".Length..];
                    }
                    else if (opt.StartsWith("upperdir=", StringComparison.Ordinal))
                    {
                        rawDirs = opt["upperdir=".Length..];
                    }
                    else if (opt.StartsWith("workdir=", StringComparison.Ordinal))
                    {
                        rawDirs = opt["workdir=".Length..];
                    }

                    if (string.IsNullOrWhiteSpace(rawDirs))
                    {
                        continue;
                    }

                    foreach (var singleDir in rawDirs.Split(':', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var overlayPath = UnescapeMountOctal(singleDir);
                        var backing = ResolveNodeOwningFilesystemPath(overlayPath, mounts, nodesByDev, nodesByPath, allowLiveStatx);
                        if (backing is not null)
                        {
                            if (IsMountPointSystemProtected(overlayPath, protectedPaths)
                                || overlayPath.Contains("/docker/", StringComparison.Ordinal)
                                || overlayPath.Contains("/containers/", StringComparison.Ordinal))
                            {
                                backing.DirectProtectedReasons.Add($"承载容器或系统 OverlayFS 层 {overlayPath}");
                            }
                            else
                            {
                                backing.DirectInUseReasons.Add($"承载活动 OverlayFS 层 {overlayPath}");
                            }
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// 解析 /proc/swaps 并将活动交换分区与交换文件 swapfile 所在底层设备全部纳入系统保护
    /// </summary>
    /// <param name="procRoot">proc 根目录</param>
    /// <param name="mounts">挂载表</param>
    /// <param name="nodesByDev">设备号字典</param>
    /// <param name="nodesByPath">设备路径字典</param>
    /// <param name="allowLiveStatx">是否允许真实 statx 查询</param>
    /// <returns>文件不存在或解析无误时返回 true</returns>
    private static bool BindActiveSwaps(
        string procRoot,
        List<ParsedMountInfoEntry> mounts,
        Dictionary<(uint Major, uint Minor), StorageGraphNode> nodesByDev,
        Dictionary<string, StorageGraphNode> nodesByPath,
        bool allowLiveStatx)
    {
        var swapsPath = Path.Combine(procRoot, "swaps");
        if (!File.Exists(swapsPath))
        {
            return true;
        }

        string[] lines;
        try
        {
            lines = File.ReadAllLines(swapsPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (string.IsNullOrEmpty(line))
            {
                continue;
            }

            var cols = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (cols.Length < 2)
            {
                continue;
            }

            var target = UnescapeMountOctal(cols[0]);
            if (nodesByPath.TryGetValue(target, out var swapPartNode))
            {
                swapPartNode.DirectProtectedReasons.Add($"活动系统交换分区 {target}");
                continue;
            }

            var backingNode = ResolveNodeOwningFilesystemPath(target, mounts, nodesByDev, nodesByPath, allowLiveStatx);
            if (backingNode is not null)
            {
                backingNode.DirectProtectedReasons.Add($"承载活动系统交换文件 {target}");
            }
        }

        return true;
    }

    /// <summary>
    /// 解析所有 loop* 虚拟块设备的 backing_file 与 LOOP_GET_STATUS64 后端块设备边
    /// </summary>
    /// <param name="nodesByName">节点字典</param>
    /// <param name="mounts">挂载列表</param>
    /// <param name="nodesByDev">设备号字典</param>
    /// <param name="allowLiveIoctl">是否允许在真实宿主机调用 LOOP_GET_STATUS64</param>
    private static void BindLoopBackingFiles(
        Dictionary<string, StorageGraphNode> nodesByName,
        List<ParsedMountInfoEntry> mounts,
        Dictionary<(uint Major, uint Minor), StorageGraphNode> nodesByDev,
        bool allowLiveIoctl)
    {
        var nodesByPath = nodesByName.Values.ToDictionary(static n => n.DevicePath, StringComparer.Ordinal);
        foreach (var loopNode in nodesByName.Values.Where(static n => n.Kind == "loop"))
        {
            StorageGraphNode? backingNode = null;
            if (allowLiveIoctl
                && LinuxBlockDeviceInterop.TryGetLoopBackingDevice(
                    loopNode.DevicePath,
                    out var bMajor,
                    out var bMinor,
                    out _))
            {
                nodesByDev.TryGetValue((bMajor, bMinor), out backingNode);
            }

            var backingFile = ReadOptionalSingleLine(Path.Combine(loopNode.SysPath, "loop", "backing_file"));
            if (backingNode is null && !string.IsNullOrWhiteSpace(backingFile))
            {
                var cleanPath = backingFile.EndsWith(" (deleted)", StringComparison.Ordinal)
                    ? backingFile[..^" (deleted)".Length]
                    : backingFile;
                backingNode = ResolveNodeOwningFilesystemPath(cleanPath, mounts, nodesByDev, nodesByPath, allowLiveIoctl);
            }

            if (backingNode is not null && !string.Equals(backingNode.Name, loopNode.Name, StringComparison.Ordinal))
            {
                backingNode.Holders.Add(loopNode.Name);
                loopNode.Slaves.Add(backingNode.Name);
                var desc = string.IsNullOrWhiteSpace(backingFile) ? loopNode.DevicePath : $"{loopNode.DevicePath} ({backingFile})";
                backingNode.DirectInUseReasons.Add($"承载活动 Loop 设备后端镜像 {desc}");
            }
        }
    }

    /// <summary>
    /// 将所有受保护核心系统及 MistyBerry 数据目录按最深挂载前缀与真实 st_dev 绑定到对应块设备
    /// </summary>
    /// <param name="protectedPaths">受保护路径集</param>
    /// <param name="mounts">挂载列表</param>
    /// <param name="nodesByDev">设备号字典</param>
    /// <param name="allowLiveStatx">是否允许执行真实 statx</param>
    private static void BindExplicitProtectedDirectories(
        HashSet<string> protectedPaths,
        List<ParsedMountInfoEntry> mounts,
        Dictionary<(uint Major, uint Minor), StorageGraphNode> nodesByDev,
        bool allowLiveStatx)
    {
        var nodesByPath = nodesByDev.Values
            .GroupBy(static n => n.DevicePath, StringComparer.Ordinal)
            .ToDictionary(static g => g.Key, static g => g.First(), StringComparer.Ordinal);

        foreach (var protectedDir in protectedPaths)
        {
            var owner = ResolveNodeOwningFilesystemPath(protectedDir, mounts, nodesByDev, nodesByPath, allowLiveStatx);
            if (owner is not null)
            {
                owner.DirectProtectedReasons.Add($"承载受保护目录 {protectedDir}");
            }
        }
    }

    /// <summary>
    /// 在完整图上沿上行持有闭包与直接父盘占用传递计算每个节点的五态安全状态
    /// </summary>
    /// <param name="nodesByName">全部节点字典</param>
    /// <param name="topologyComplete">拓扑是否完整</param>
    /// <param name="incompleteReason">不完整原因</param>
    private static void ComputeSafetyStates(
        Dictionary<string, StorageGraphNode> nodesByName,
        bool topologyComplete,
        string? incompleteReason)
    {
        foreach (var node in nodesByName.Values)
        {
            if (!topologyComplete)
            {
                node.ComputedSafetyState = HostDiskSafetyState.Unknown;
                node.ComputedReasons = [incompleteReason ?? "存储依赖拓扑采集不完整, 已失败关闭"];
                continue;
            }

            var protectedReasons = new SortedSet<string>(StringComparer.Ordinal);
            var inUseReasons = new SortedSet<string>(StringComparer.Ordinal);
            var dependentMounts = new SortedSet<string>(StringComparer.Ordinal);

            var visited = new HashSet<string>(StringComparer.Ordinal) { node.Name };
            var queue = new Queue<StorageGraphNode>();
            queue.Enqueue(node);

            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                foreach (var reason in current.DirectProtectedReasons)
                {
                    protectedReasons.Add(reason);
                }

                foreach (var reason in current.DirectInUseReasons)
                {
                    inUseReasons.Add(reason);
                }

                foreach (var m in current.DirectMounts)
                {
                    dependentMounts.Add(m.MountPoint);
                }

                foreach (var childName in current.ChildPartitions)
                {
                    if (nodesByName.TryGetValue(childName, out var child) && visited.Add(child.Name))
                    {
                        queue.Enqueue(child);
                    }
                }

                foreach (var holderName in current.Holders)
                {
                    if (nodesByName.TryGetValue(holderName, out var holder))
                    {
                        inUseReasons.Add($"被上层块设备 {holder.DevicePath} ({holder.Kind}) 占用");
                        if (visited.Add(holder.Name))
                        {
                            queue.Enqueue(holder);
                        }
                    }
                    else
                    {
                        protectedReasons.Add($"存在未解析的上层持有设备 {holderName}");
                    }
                }

                foreach (var peerName in current.PeerFilesystemDevices)
                {
                    if (nodesByName.TryGetValue(peerName, out var peer))
                    {
                        inUseReasons.Add($"属于多设备文件系统共享组 ({peer.DevicePath})");
                        if (visited.Add(peer.Name))
                        {
                            queue.Enqueue(peer);
                        }
                    }
                }
            }

            if (node.ParentDiskName is not null && nodesByName.TryGetValue(node.ParentDiskName, out var parentDisk))
            {
                foreach (var pReason in parentDisk.DirectProtectedReasons)
                {
                    protectedReasons.Add($"父整盘直接受保护: {pReason}");
                }

                foreach (var pUse in parentDisk.DirectInUseReasons)
                {
                    inUseReasons.Add($"父整盘直接占用: {pUse}");
                }

                if (parentDisk.Holders.Count > 0)
                {
                    inUseReasons.Add($"父整盘 {parentDisk.DevicePath} 直接被上层映射持有");
                }
            }

            node.DependentMountPoints = [.. dependentMounts];
            if (protectedReasons.Count > 0)
            {
                node.ComputedSafetyState = HostDiskSafetyState.Protected;
                node.ComputedReasons = [.. protectedReasons, .. inUseReasons];
            }
            else if (inUseReasons.Count > 0)
            {
                node.ComputedSafetyState = HostDiskSafetyState.InUse;
                node.ComputedReasons = [.. inUseReasons];
            }
            else
            {
                node.ComputedSafetyState = HostDiskSafetyState.Available;
                node.ComputedReasons = [];
            }
        }
    }

    /// <summary>
    /// 定位单条挂载记录对应的图块设备节点
    /// </summary>
    /// <param name="mount">挂载记录</param>
    /// <param name="nodesByDev">设备号索引</param>
    /// <param name="nodesByPath">设备路径索引</param>
    /// <returns>匹配的图节点或 null</returns>
    private static StorageGraphNode? ResolveBackingNodeForMount(
        ParsedMountInfoEntry mount,
        Dictionary<(uint Major, uint Minor), StorageGraphNode> nodesByDev,
        Dictionary<string, StorageGraphNode> nodesByPath)
    {
        if (mount.Major > 0 && nodesByDev.TryGetValue((mount.Major, mount.Minor), out var byDev))
        {
            return byDev;
        }

        if (!string.IsNullOrWhiteSpace(mount.MountSource) && nodesByPath.TryGetValue(mount.MountSource, out var byPath))
        {
            return byPath;
        }

        return null;
    }

    /// <summary>
    /// 通过真实 statx 设备号或挂载表最深路径前缀反查任意宿主机文件或目录所属的底层块设备节点
    /// </summary>
    /// <param name="targetPath">文件或目录绝对路径</param>
    /// <param name="mounts">挂载列表</param>
    /// <param name="nodesByDev">设备号索引</param>
    /// <param name="nodesByPath">设备路径索引</param>
    /// <param name="allowLiveStatx">是否允许调用真实 statx</param>
    /// <returns>承载该路径的块设备节点或 null</returns>
    private static StorageGraphNode? ResolveNodeOwningFilesystemPath(
        string targetPath,
        List<ParsedMountInfoEntry> mounts,
        Dictionary<(uint Major, uint Minor), StorageGraphNode> nodesByDev,
        Dictionary<string, StorageGraphNode> nodesByPath,
        bool allowLiveStatx)
    {
        if (string.IsNullOrWhiteSpace(targetPath) || !targetPath.StartsWith('/'))
        {
            return null;
        }

        var normalized = NormalizeUnixPath(targetPath);
        if (allowLiveStatx
            && LinuxBlockDeviceInterop.TryStatxPath(normalized, followSymlinks: true, out var statx)
            && statx.DevMajor > 0
            && nodesByDev.TryGetValue((statx.DevMajor, statx.DevMinor), out var directNode))
        {
            return directNode;
        }

        ParsedMountInfoEntry? bestMount = null;
        var bestLength = -1;
        foreach (var mount in mounts)
        {
            var mp = NormalizeUnixPath(mount.MountPoint);
            var isMatch = mp == "/"
                          || string.Equals(normalized, mp, StringComparison.Ordinal)
                          || normalized.StartsWith(mp + "/", StringComparison.Ordinal);
            if (!isMatch)
            {
                continue;
            }

            var owner = ResolveBackingNodeForMount(mount, nodesByDev, nodesByPath);
            if (owner is not null && mp.Length >= bestLength)
            {
                bestLength = mp.Length;
                bestMount = mount;
            }
        }

        return bestMount is null ? null : ResolveBackingNodeForMount(bestMount, nodesByDev, nodesByPath);
    }

    /// <summary>
    /// 判断某个挂载点自身或其父子关系是否覆盖宿主机受保护核心路径
    /// </summary>
    /// <param name="mountPoint">挂载点路径</param>
    /// <param name="protectedPaths">受保护核心路径集合</param>
    /// <returns>命中保护范围时返回 true</returns>
    private static bool IsMountPointSystemProtected(string mountPoint, HashSet<string> protectedPaths)
    {
        var normalized = NormalizeUnixPath(mountPoint);
        if (protectedPaths.Contains(normalized))
        {
            return true;
        }

        foreach (var protectedPath in protectedPaths)
        {
            if (protectedPath == "/")
            {
                continue;
            }

            if (normalized.StartsWith(protectedPath + "/", StringComparison.Ordinal)
                || protectedPath.StartsWith(normalized + "/", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 合并不可削减的内置系统保护路径与外部传入的宿主数据目录
    /// </summary>
    /// <param name="additional">附加保护目录</param>
    /// <returns>规范化保护路径集合</returns>
    private static HashSet<string> BuildProtectedPathSet(IEnumerable<string>? additional)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var builtIn in BuiltInProtectedPaths)
        {
            set.Add(NormalizeUnixPath(builtIn));
        }

        if (additional is not null)
        {
            foreach (var extra in additional)
            {
                if (!string.IsNullOrWhiteSpace(extra) && extra.Trim().StartsWith('/'))
                {
                    set.Add(NormalizeUnixPath(extra));
                }
            }
        }

        return set;
    }

    /// <summary>
    /// 计算拓扑全图节点, 设备序号与挂载关系的确定性短哈希版本
    /// </summary>
    /// <param name="bootId">内核启动 ID</param>
    /// <param name="complete">是否完整</param>
    /// <param name="nodesByName">节点表</param>
    /// <param name="mounts">挂载表</param>
    /// <returns>16 位大写十六进制拓扑版本号</returns>
    private static string ComputeTopologyDigest(
        string bootId,
        bool complete,
        Dictionary<string, StorageGraphNode> nodesByName,
        List<ParsedMountInfoEntry> mounts)
    {
        if (!complete)
        {
            return "incomplete";
        }

        var sb = new StringBuilder(1024);
        sb.Append(bootId).Append('|');
        foreach (var node in nodesByName.Values.OrderBy(static n => n.Name, StringComparer.Ordinal))
        {
            sb.Append(node.Name).Append(':')
                .Append(node.Major).Append(':')
                .Append(node.Minor).Append(':')
                .Append(node.DiskSequence).Append(':')
                .Append(node.CapacityBytes).Append(':')
                .Append((int)node.ComputedSafetyState).Append(';');
        }

        foreach (var m in mounts.OrderBy(static x => x.MountPoint, StringComparer.Ordinal).ThenBy(static x => x.MountSource, StringComparer.Ordinal))
        {
            sb.Append(m.Major).Append(':').Append(m.Minor).Append('@').Append(m.MountPoint).Append(';');
        }

        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()), hash);
        return Convert.ToHexString(hash[..8]);
    }

    /// <summary>
    /// 规范化 Unix 绝对路径并去除尾部多余斜杠
    /// </summary>
    /// <param name="path">输入路径</param>
    /// <returns>规范路径字符串</returns>
    internal static string NormalizeUnixPath(string path)
    {
        var trimmed = path.Trim().Replace('\\', '/');
        while (trimmed.Contains("//", StringComparison.Ordinal))
        {
            trimmed = trimmed.Replace("//", "/", StringComparison.Ordinal);
        }

        return trimmed.Length > 1 ? trimmed.TrimEnd('/') : "/";
    }

    /// <summary>
    /// 将任意标识转换为仅含安全文件名字符的锁键
    /// </summary>
    /// <param name="raw">原始路径或名称</param>
    /// <returns>安全文件名片段</returns>
    private static string SanitizeLockKey(string raw)
    {
        var chars = raw.Trim().Select(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray();
        return new string(chars);
    }

    /// <summary>
    /// 解码 Linux mountinfo 与 swaps 中的八进制转义字符如 \040 空格
    /// </summary>
    /// <param name="escaped">可能包含八进制转义的原始字段</param>
    /// <returns>还原后的字符串</returns>
    internal static string UnescapeMountOctal(string escaped)
    {
        if (!escaped.Contains('\\', StringComparison.Ordinal))
        {
            return escaped;
        }

        var sb = new StringBuilder(escaped.Length);
        for (var i = 0; i < escaped.Length; i++)
        {
            if (escaped[i] == '\\'
                && i + 3 < escaped.Length
                && escaped[i + 1] is >= '0' and <= '3'
                && escaped[i + 2] is >= '0' and <= '7'
                && escaped[i + 3] is >= '0' and <= '7')
            {
                var value = ((escaped[i + 1] - '0') * 64) + ((escaped[i + 2] - '0') * 8) + (escaped[i + 3] - '0');
                sb.Append((char)value);
                i += 3;
            }
            else
            {
                sb.Append(escaped[i]);
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// 解析 major:minor 格式的设备号文本
    /// </summary>
    /// <param name="raw">原始 major:minor 文本</param>
    /// <param name="major">输出主设备号</param>
    /// <param name="minor">输出次设备号</param>
    /// <returns>解析成功返回 true</returns>
    internal static bool TryParseMajorMinor(string? raw, out uint major, out uint minor)
    {
        major = 0;
        minor = 0;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var colon = raw.IndexOf(':');
        if (colon <= 0 || colon >= raw.Length - 1)
        {
            return false;
        }

        return uint.TryParse(raw.AsSpan(0, colon), NumberStyles.None, CultureInfo.InvariantCulture, out major)
               && uint.TryParse(raw.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out minor);
    }

    /// <summary>
    /// 安全读取单行 sysfs 或 proc 文本文件并修剪首尾空白
    /// </summary>
    /// <param name="path">文件路径</param>
    /// <returns>非空文本或 null</returns>
    internal static string? ReadOptionalSingleLine(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var text = File.ReadAllText(path).Trim();
            return string.IsNullOrEmpty(text) ? null : text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// 解析可选 64 位有符号整数文本
    /// </summary>
    /// <param name="raw">原始数字字符串</param>
    /// <returns>解析值或 null</returns>
    private static long? ParseOptionalInt64(string? raw) =>
        long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    /// <summary>
    /// 解析可选 64 位无符号整数文本
    /// </summary>
    /// <param name="raw">原始数字字符串</param>
    /// <returns>解析值或 null</returns>
    private static ulong? ParseOptionalUInt64(string? raw) =>
        ulong.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : null;
}
