using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using static MistyBerry.HostBridge.Disks.HostStorageDependencyGraph;

namespace MistyBerry.HostBridge.Disks;

/// <summary>
/// 按一次内核依赖图快照关联分区, 阵列, 挂载与加密卷
/// </summary>
/// <param name="procRoot">进程文件系统根</param>
/// <param name="sysRoot">内核设备树根</param>
/// <param name="devRoot">块设备目录</param>
/// <param name="fstabPath">持久挂载配置</param>
/// <param name="mdadmConfPath">阵列配置</param>
/// <param name="readLuksMetadata">是否读取已识别卷的槽位元数据</param>
public sealed class HostStorageTopologyInspector(
    string procRoot = "/proc",
    string sysRoot = "/sys",
    string devRoot = "/dev",
    string fstabPath = "/etc/fstab",
    string mdadmConfPath = "/etc/mdadm/mdadm.conf",
    bool readLuksMetadata = true)
{
    /// <summary>
    /// 分区对齐单位
    /// </summary>
    private const long MiB = 1024 * 1024;

    /// <summary>
    /// 仅在系统目录中定位受信工具
    /// </summary>
    /// <param name="name">固定工具文件名</param>
    /// <returns>存在的工具绝对路径</returns>
    private static string? Tool(string name) =>
        new[] { "/usr/sbin/", "/usr/bin/", "/sbin/", "/bin/" }.Select(dir => dir + name).FirstOrDefault(File.Exists);

    /// <summary>
    /// 限制元数据探测的运行环境与时间
    /// </summary>
    /// <param name="tool">固定工具名</param>
    /// <param name="args">只读参数</param>
    /// <returns>成功的标准输出或空值</returns>
    private string? Probe(string tool, params string[] args)
    {
        if (procRoot != "/proc" || sysRoot != "/sys" || devRoot != "/dev" || Tool(tool) is not { } executable)
        {
            return null;
        }

        try
        {
            var result = new ProcessHostDiskCommandRunner().RunAsync(executable, args, timeoutMilliseconds: 4000)
                .GetAwaiter().GetResult();
            return result.ExitCode == 0 ? result.StandardOutput : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException
                                   or System.ComponentModel.Win32Exception or HostBridgeException)
        {
            return null;
        }
    }

    /// <summary>
    /// 汇总当前内核视图及受控配置
    /// </summary>
    /// <param name="hostAgentConnected">宿主代理连接状态</param>
    /// <param name="additionalProtectedPaths">额外保护目录</param>
    /// <returns>统一版本的存储快照</returns>
    public HostStorageTopologySnapshot InspectTopology(
        bool hostAgentConnected = false, IEnumerable<string>? additionalProtectedPaths = null)
    {
        var graph = Build(procRoot, sysRoot, devRoot, additionalProtectedPaths);
        var native = OperatingSystem.IsLinux() && Environment.Is64BitProcess;
        var mdstat = ReadOptionalSingleLine(Path.Combine(procRoot, "mdstat"));
        var capabilities = new HostDiskToolCapabilities(hostAgentConnected,
            Tool("sfdisk") != null, Tool("partx") != null, Tool("udevadm") != null, Tool("blkid") != null,
            Tool("wipefs") != null, Tool("findmnt") != null, Tool("mkfs.ext4") != null, Tool("e2fsck") != null,
            Tool("resize2fs") != null, Tool("mkfs.xfs") != null, Tool("xfs_growfs") != null, Tool("mkfs.vfat") != null,
            Tool("mdadm") != null, Tool("cryptsetup") != null, Tool("smartctl") != null, native, native,
            mdstat != null || Directory.Exists(Path.Combine(sysRoot, "module/md_mod")),
            Directory.Exists(Path.Combine(sysRoot, "module/dm_crypt")));
        var managed = HostStorageConfigurationWriter.ReadManagedFstabEntries(fstabPath);
        var managedArrays = HostStorageConfigurationWriter.ReadManagedMdadmArrayUuids(mdadmConfPath);
        var aliases = ReadAliases();
        var nodes = graph.Nodes.Where(n => n.Kind != "loop").OrderBy(n => n.Name, StringComparer.Ordinal).ToArray();
        var snapshots = new Dictionary<string, HostBlockNodeSnapshot>(StringComparer.Ordinal);
        foreach (var node in nodes)
        {
            var fields = aliases.GetValueOrDefault(node.Name) ?? new Dictionary<string, string>();
            var output = node.Kind == "raid" ? null : Probe("blkid", "-p", "-o", "export", node.DevicePath);
            foreach (var line in (output ?? "").Split('\n'))
            {
                var pair = line.Split('=', 2);
                if (pair.Length == 2)
                {
                    fields[pair[0]] = pair[1].TrimEnd('\r');
                }
            }

            snapshots[node.Name] = Describe(graph, node, fields, managed);
        }

        var disks = new List<HostBlockNodeSnapshot>();
        var raids = new List<HostMdRaidArraySnapshot>();
        var volumes = new List<HostLuksVolumeSnapshot>();
        foreach (var node in nodes)
        {
            var snapshot = snapshots[node.Name];
            if (node.Kind == "disk")
            {
                var parts = node.ChildPartitions.Select(name => snapshots[name]).OrderBy(p => p.Identity.PartitionStartBytes).ToArray();
                disks.Add(WithRegions(snapshot, parts));
            }
            else if (node.Kind == "raid")
            {
                raids.Add(ReadArray(node, snapshot, snapshots, mdstat ?? "", managedArrays, graph.TopologyComplete,
                    aliases.GetValueOrDefault(node.Name)?.GetValueOrDefault("MD_UUID")));
            }

            var mapper = nodes.FirstOrDefault(n => n.Kind == "crypt" && n.Slaves.Contains(node.Name) &&
                n.DmUuid?.StartsWith("CRYPT-LUKS", StringComparison.OrdinalIgnoreCase) == true);
            if (snapshot.LuksUuid != null || mapper != null)
            {
                volumes.Add(ReadVolume(snapshot, mapper, mapper == null ? null : snapshots[mapper.Name]));
            }
        }

        return new(hostAgentConnected, graph.TopologyComplete, graph.TopologyVersion, graph.BootId,
            DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture), graph.IncompleteReason, capabilities,
            [.. disks], [.. raids], [.. volumes], managed);
    }

    /// <summary>
    /// 按符号链接目标索引稳定标识和卷标
    /// </summary>
    /// <returns>以内核设备名分组的标识字段</returns>
    private Dictionary<string, Dictionary<string, string>> ReadAliases()
    {
        var index = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var (dir, key) in new[] { ("id", "ID"), ("uuid", "UUID"), ("label", "LABEL"),
                     ("partuuid", "PART_ENTRY_UUID"), ("partlabel", "PART_ENTRY_NAME") })
        {
            var path = Path.Combine(devRoot, "disk", "by-" + dir);
            if (!Directory.Exists(path))
            {
                continue;
            }

            foreach (var link in Directory.GetFiles(path).Order(StringComparer.Ordinal))
            {
                var target = new FileInfo(link).LinkTarget;
                if (target == null)
                {
                    continue;
                }

                var name = Path.GetFileName(target);
                if (!index.TryGetValue(name, out var fields))
                {
                    fields = new(StringComparer.Ordinal);
                    index.Add(name, fields);
                }

                var label = Path.GetFileName(link);
                if (key == "ID")
                {
                    if (label.StartsWith("md-uuid-", StringComparison.Ordinal))
                    {
                        fields["MD_UUID"] = label[8..];
                    }
                    else if (label.StartsWith("wwn-", StringComparison.Ordinal) || label.StartsWith("usb-", StringComparison.Ordinal))
                    {
                        fields[label[..3]] = label;
                    }
                }
                else
                {
                    fields[key] = label.Replace(@"\x20", " ", StringComparison.Ordinal);
                }
            }
        }

        return index;
    }

    /// <summary>
    /// 合并设备标识与内核状态并关联直接挂载
    /// </summary>
    /// <param name="graph">依赖图</param>
    /// <param name="node">当前节点</param>
    /// <param name="fields">设备探测字段</param>
    /// <param name="managed">托管配置</param>
    /// <returns>尚未拼接子分区的节点</returns>
    private HostBlockNodeSnapshot Describe(HostStorageDependencyGraph graph, StorageGraphNode node,
        Dictionary<string, string> fields, HostManagedFstabEntry[] managed)
    {
        var signs = fields.Where(x => x.Key is "TYPE" or "UUID" or "PTTYPE" or "UUID_SUB")
            .Select(x => $"{x.Key}={x.Value}").ToArray();
        var identity = HostDiskIdentityVerifier.BuildIdentity(graph, node, devRoot, fields.GetValueOrDefault("PTUUID"),
            fields.GetValueOrDefault("PART_ENTRY_UUID"), signs);
        var disk = graph.FindNode(node.ParentDiskName) ?? node;
        var uuid = fields.GetValueOrDefault("UUID");
        var fs = fields.GetValueOrDefault("TYPE") ?? node.DirectMounts.FirstOrDefault()?.FileSystemType;
        var holders = node.Holders.Select(graph.FindNode).OfType<StorageGraphNode>().ToArray();
        var crypt = holders.FirstOrDefault(n => n.Kind == "crypt");
        var dm = crypt?.DmUuid?.Split('-', 4);
        var luks = dm is ["CRYPT", "LUKS1" or "LUKS2", var token, ..] && Guid.TryParse(token, out var id)
            ? id.ToString("D") : null;
        if (fs == "crypto_LUKS" || luks != null)
        {
            luks = uuid ?? luks;
            fs = "crypto_LUKS";
        }

        var mounts = node.DirectMounts.Select(m =>
        {
            LinuxBlockDeviceInterop.TryGetMountSpace(m.MountPoint, out var space);
            var entry = managed.FirstOrDefault(e => e.MountPoint == m.MountPoint &&
                (uuid == null || e.FsUuid.Equals(uuid, StringComparison.OrdinalIgnoreCase)));
            return new HostDiskMountUsage(m.MountId, m.MountPoint, m.MountSource, m.FileSystemType,
                m.MountOptions.Contains("ro") || space.IsReadOnly, space.TotalBytes, space.UsedBytes,
                space.AvailableBytes, space.RootFreeBytes, space.TotalBytes > 0 ? 100d * space.UsedBytes / space.TotalBytes : 0,
                space.TotalInodes, space.FreeInodes, m.MountOptions, entry != null, entry?.Options);
        }).ToArray();
        var hardware = disk.SysPath + "/device/";
        int.TryParse(ReadOptionalSingleLine(hardware + "rotation_rate"), out var rpm);
        return new(node.DevicePath, node.Name, node.Kind, identity.ParentDevicePath, identity,
            node.ComputedSafetyState, node.ComputedReasons,
            [.. node.Holders.Select(n => Path.Combine(devRoot, n)).Order(StringComparer.Ordinal)],
            [.. node.Slaves.Select(n => Path.Combine(devRoot, n)).Order(StringComparer.Ordinal)], node.DependentMountPoints,
            disk.Kind == "disk" ? HostNativeSmartReader.DetectProtocol(disk) : disk.Kind,
            disk.Rotational == 1 ? "HDD" : "SSD", identity.Model, ReadOptionalSingleLine(hardware + "vendor"),
            identity.Serial, ReadOptionalSingleLine(hardware + "firmware_rev") ?? ReadOptionalSingleLine(hardware + "rev"),
            identity.Wwn ?? fields.GetValueOrDefault("wwn"), fields.GetValueOrDefault("usb"), rpm,
            node.Removable, node.ReadOnly, node.CapacityBytes, node.CapacityBytes, 0, fields.GetValueOrDefault("PTTYPE"),
            fs, uuid, fields.GetValueOrDefault("LABEL"), fields.GetValueOrDefault("PART_ENTRY_NAME"), false, 0,
            holders.FirstOrDefault(n => n.Kind == "raid")?.DevicePath, luks, node.DmName ?? crypt?.DmName, mounts, [], []);
    }

    /// <summary>
    /// 按半开区间计算对齐空洞和紧邻分区的增长上限
    /// </summary>
    /// <param name="disk">整盘快照</param>
    /// <param name="parts">按起点排序的子分区</param>
    /// <returns>包含可用空间和子节点的快照</returns>
    private static HostBlockNodeSnapshot WithRegions(HostBlockNodeSnapshot disk, HostBlockNodeSnapshot[] parts)
    {
        if ((parts.Length == 0 && (disk.FileSystemType != null || disk.HolderDevices.Length != 0)) ||
            parts.Any(p => p.Identity.PartitionStartBytes == null || p.CapacityBytes <= 0 ||
                           p.Identity.PartitionStartBytes > disk.CapacityBytes - p.CapacityBytes))
        {
            return disk with { Children = parts };
        }

        var regions = new List<HostDiskFreeRegion>();
        long cursor = 0;
        for (var i = 0; i <= parts.Length; i++)
        {
            var end = i == parts.Length ? disk.CapacityBytes : parts[i].Identity.PartitionStartBytes!.Value;
            var start = Math.Max(MiB, cursor);
            if (end - start >= 4 * MiB)
            {
                var aligned = (start + MiB - 1) / MiB * MiB;
                var alignedEnd = end / MiB * MiB;
                if (alignedEnd - aligned >= 4 * MiB)
                {
                    regions.Add(new(start, end - start, end, aligned, alignedEnd - aligned));
                    if (i > 0 && cursor == start && !disk.ReadOnly && !parts[i - 1].ReadOnly &&
                        parts[i - 1].Identity.PartitionStartBytes + parts[i - 1].CapacityBytes == start)
                    {
                        parts[i - 1] = parts[i - 1] with { CanGrowPartition = true, MaxGrowableBytes = alignedEnd - start };
                    }
                }
            }

            if (i < parts.Length)
            {
                cursor = Math.Max(cursor, end + parts[i].CapacityBytes);
            }
        }

        var free = regions.Sum(r => r.LengthBytes);
        return disk with
        {
            Children = parts, FreeRegions = [.. regions], AllocatedBytes = disk.CapacityBytes - free, UnallocatedBytes = free,
        };
    }

    /// <summary>
    /// 提取内核数值并忽略系统默认标记
    /// </summary>
    /// <param name="value">内核文本</param>
    /// <returns>首个整数字段或空值</returns>
    private static long? Number(string? value) =>
        long.TryParse(value?.Split(' ')[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : null;

    /// <summary>
    /// 提取阵列状态行中指定数值
    /// </summary>
    /// <param name="text">单个阵列的状态段</param>
    /// <param name="pattern">含数值捕获组的固定模式</param>
    /// <returns>匹配的数值或空值</returns>
    private static double? Metric(string text, string pattern) =>
        double.TryParse(Regex.Match(text, pattern, RegexOptions.CultureInvariant).Groups[1].Value,
            NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ? value : null;

    /// <summary>
    /// 按近端镜像组中最少的同步副本数估算余量, 未识别布局不承诺可移除成员
    /// </summary>
    /// <param name="disks">配置盘位数</param>
    /// <param name="active">仍提供数据的盘位数</param>
    /// <param name="layout">内核布局字或近端副本标记</param>
    /// <param name="synced">明确处于同步状态的槽号</param>
    /// <returns>任意镜像组均可承受的额外故障数</returns>
    private static int MirrorMargin(int disks, int active, string? layout, HashSet<int> synced)
    {
        var copies = layout switch
        {
            null or "near=2" or "n2" => 2,
            "near=3" or "n3" => 3,
            _ when int.TryParse(layout, out var word) && word >> 8 == 1 => word & 255,
            _ => 0,
        };
        if (copies < 2 || disks < copies || disks % copies != 0)
        {
            return 0;
        }

        if (active == disks)
        {
            return copies - 1;
        }

        if (active != synced.Count || synced.Count < disks / copies)
        {
            return 0;
        }

        var groups = synced.GroupBy(slot => slot / copies).Select(group => group.Count()).ToArray();
        return groups.Length == disks / copies ? groups.Min() - 1 : 0;
    }

    /// <summary>
    /// 从内核阵列目录和状态段计算真实冗余及同步进度
    /// </summary>
    /// <param name="node">内核阵列</param>
    /// <param name="snapshot">阵列通用信息</param>
    /// <param name="snapshots">成员索引</param>
    /// <param name="mdstat">全部阵列状态</param>
    /// <param name="managed">托管阵列标识</param>
    /// <param name="complete">依赖图完整性</param>
    /// <param name="arrayId">设备链接中的阵列标识</param>
    /// <returns>阵列与成员快照</returns>
    private HostMdRaidArraySnapshot ReadArray(StorageGraphNode node, HostBlockNodeSnapshot snapshot,
        Dictionary<string, HostBlockNodeSnapshot> snapshots, string mdstat, HashSet<string> managed, bool complete, string? arrayId)
    {
        var dir = node.SysPath + "/md/";
        var lines = mdstat.Split('\n').SkipWhile(line => line.Split(' ', ':')[0] != node.Name);
        var text = string.Join(' ', lines.Take(1).Concat(lines.Skip(1).TakeWhile(line => line.Length > 0 && char.IsWhiteSpace(line[0]))));
        var level = ReadOptionalSingleLine(dir + "level") ?? Regex.Match(text, @"\braid\d+").Value;
        var layout = ReadOptionalSingleLine(dir + "layout");
        var state = ReadOptionalSingleLine(dir + "array_state") ?? (text.Contains(": active", StringComparison.Ordinal) ? "active" : "unknown");
        var uuid = ReadOptionalSingleLine(dir + "uuid") ??
                   ReadOptionalSingleLine(dir + "array_uuid") ?? arrayId;
        var disks = (int)(Number(ReadOptionalSingleLine(dir + "raid_disks")) ?? (long?)Metric(text, @"\[(\d+)/") ?? 0);
        var degraded = Number(ReadOptionalSingleLine(dir + "degraded"));
        var members = new List<HostMdRaidMemberSnapshot>();
        var synced = new HashSet<int>();
        foreach (var path in Directory.Exists(dir) ? Directory.GetDirectories(dir, "dev-*").Order(StringComparer.Ordinal) : Enumerable.Empty<string>())
        {
            var name = Path.GetFileName(path)[4..];
            var member = snapshots.GetValueOrDefault(name);
            var slot = (int?)Number(ReadOptionalSingleLine(path + "/slot"));
            var flags = ReadOptionalSingleLine(path + "/state") ?? "unknown";
            var tokens = flags.Split(',', StringSplitOptions.TrimEntries);
            var role = tokens.Contains("faulty") ? "faulty" : slot is null or < 0 ? "spare"
                : tokens.Contains("in_sync") ? "active" : "rebuilding";
            if (role == "active" && slot is >= 0 && slot < disks)
            {
                synced.Add(slot.Value);
            }

            members.Add(new(Path.Combine(devRoot, name), slot >= 0 ? slot : null, role, flags,
                ReadOptionalSingleLine(path + "/uuid"), Number(ReadOptionalSingleLine(path + "/events")),
                member?.Identity.DiskSequence ?? 0, member?.CapacityBytes ?? 0, false));
        }

        var reported = (int?)Metric(text, @"\[\d+/(\d+)\]");
        var active = reported ?? (degraded.HasValue ? disks : synced.Count);
        if (degraded.HasValue)
        {
            active = Math.Min(active, Math.Max(0, disks - (int)degraded.Value));
        }

        if (members.Count > 0)
        {
            active = Math.Min(active, synced.Count);
        }

        var margin = level switch
        {
            "raid1" => Math.Max(0, active - 1),
            "raid5" when disks >= 2 => Math.Max(0, active - (disks - 1)),
            "raid6" when disks >= 3 => Math.Max(0, active - (disks - 2)),
            "raid10" => MirrorMargin(disks, active, layout, synced),
            _ => 0,
        };
        var action = ReadOptionalSingleLine(dir + "sync_action") ?? Regex.Match(text, @"\b(recovery|resync|reshape|check|repair)\b").Value;
        if (action.Length == 0)
        {
            action = "idle";
        }

        var progress = Metric(text, @"([\d.]+)%");
        if (progress == null && ReadOptionalSingleLine(dir + "sync_completed")?.Split('/') is [var done, var total] &&
            long.TryParse(done, out var count) && long.TryParse(total, out var length) && length > 0)
        {
            progress = 100d * count / length;
        }

        var speed = (long?)Metric(text, @"speed=\s*(\d+)K/sec") ?? Number(ReadOptionalSingleLine(dir + "sync_speed"));
        var eta = (long?)(Metric(text, @"finish=\s*([\d.]+)min") * 60);
        var failed = members.Count(m => m.Role == "faulty");
        var spares = members.Count(m => m.Role == "spare");
        var stable = complete && !snapshot.ReadOnly && progress == null && action == "idle" && state is "active" or "clean" &&
                     snapshot.SafetyState is not (HostDiskSafetyState.Unknown or HostDiskSafetyState.Protected);
        return new(node.DevicePath, node.Name, uuid, ReadOptionalSingleLine(dir + "metadata_version"), level, layout,
            state, active < disks || degraded > 0, margin, disks, active, Math.Max(active, members.Count - failed), failed, spares,
            Number(ReadOptionalSingleLine(dir + "chunk_size")) ?? 0, node.CapacityBytes, action, progress, speed, eta,
            Number(ReadOptionalSingleLine(dir + "mismatch_cnt")) ?? 0, Number(ReadOptionalSingleLine(dir + "sync_speed_min")),
            Number(ReadOptionalSingleLine(dir + "sync_speed_max")), uuid != null && managed.Contains(uuid),
            snapshot.Identity, snapshot.SafetyState, snapshot.ProtectionReasons,
            [.. members.Select(m => m with
            {
                CanSafelyFaultOrRemove = stable && (m.Role is "faulty" or "spare" || m.Role == "active" && margin > 0 && m.SlotIndex >= 0 && m.SlotIndex < disks),
            })], snapshot.Mounts);
    }

    /// <summary>
    /// 关联加密容器与活动映射并仅保留公开的槽位摘要
    /// </summary>
    /// <param name="backing">底层设备</param>
    /// <param name="mapper">活动映射节点</param>
    /// <param name="inner">解锁后的卷信息</param>
    /// <returns>不含密钥材料的加密卷快照</returns>
    private HostLuksVolumeSnapshot ReadVolume(HostBlockNodeSnapshot backing, StorageGraphNode? mapper, HostBlockNodeSnapshot? inner)
    {
        var uuid = backing.LuksUuid ?? backing.FileSystemUuid ?? "";
        var version = mapper?.DmUuid?.StartsWith("CRYPT-LUKS1-", StringComparison.OrdinalIgnoreCase) == true ? 1
            : mapper?.DmUuid?.StartsWith("CRYPT-LUKS2-", StringComparison.OrdinalIgnoreCase) == true ? 2 : 0;
        var sector = backing.Identity.LogicalSectorBytes;
        string[] cipher = [];
        HostLuksKeySlotSummary[] slots = [];
        if (readLuksMetadata && version != 1 &&
            Probe("cryptsetup", "luksDump", "--dump-json-metadata", backing.DevicePath) is { } json)
        {
            try
            {
                using (var doc = JsonDocument.Parse(json))
                {
                    var root = doc.RootElement;
                    slots = ParseSlots(root);
                    version = 2;
                    if (root.TryGetProperty("segments", out var segments) && segments.TryGetProperty("0", out var segment))
                    {
                        if (segment.TryGetProperty("encryption", out var encryption))
                        {
                            cipher = encryption.GetString()?.Split('-', 2) ?? [];
                        }

                        if (segment.TryGetProperty("sector_size", out var size) && size.TryGetInt32(out var bytes))
                        {
                            sector = bytes;
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException)
            {
                slots = [];
            }
        }

        var matches = mapper != null && backing.HolderDevices.Contains(mapper.DevicePath) &&
                      Guid.TryParse(uuid, out var id) && mapper.DmUuid?.StartsWith($"CRYPT-LUKS{version}-{id:N}-",
                          StringComparison.OrdinalIgnoreCase) == true;
        return new(backing.DevicePath, backing.Identity, uuid, version, cipher.FirstOrDefault(), cipher.ElementAtOrDefault(1),
            sector, mapper != null, mapper?.DmName, mapper?.DmName is { } name ? Path.Combine(devRoot, "mapper", name) : null,
            matches, slots.Count(s => s.BoundToDataSegment), slots, inner?.FileSystemType, inner?.FileSystemUuid,
            inner?.Mounts ?? [], backing.SafetyState, backing.ProtectionReasons);
    }

    /// <summary>
    /// 通过摘要的段引用区分已绑定与未绑定的 LUKS2 槽位
    /// </summary>
    /// <param name="root">元数据根对象</param>
    /// <returns>按槽号排序的公开摘要</returns>
    internal static HostLuksKeySlotSummary[] ParseSlots(JsonElement root)
    {
        var bound = new HashSet<string>(StringComparer.Ordinal);
        foreach (var digest in root.GetProperty("digests").EnumerateObject())
        {
            if (digest.Value.GetProperty("segments").GetArrayLength() == 0)
            {
                continue;
            }

            foreach (var key in digest.Value.GetProperty("keyslots").EnumerateArray())
            {
                if (key.GetString() is { } index)
                {
                    bound.Add(index);
                }
            }
        }

        var slots = new List<HostLuksKeySlotSummary>();
        foreach (var entry in root.GetProperty("keyslots").EnumerateObject())
        {
            if (!int.TryParse(entry.Name, out var index) || !entry.Value.TryGetProperty("kdf", out var kdf))
            {
                continue;
            }

            var active = bound.Contains(entry.Name);
            slots.Add(new(index, active ? "active" : "unbound", active, kdf.GetProperty("type").GetString() ?? "",
                kdf.TryGetProperty("memory", out var memory) ? Number(memory.ToString()) : null,
                kdf.TryGetProperty("iterations", out var cost) || kdf.TryGetProperty("time", out cost) ? Number(cost.ToString()) : null,
                kdf.TryGetProperty("cpus", out var cpus) ? (int?)Number(cpus.ToString()) : null));
        }

        return [.. slots.OrderBy(slot => slot.SlotIndex)];
    }
}
