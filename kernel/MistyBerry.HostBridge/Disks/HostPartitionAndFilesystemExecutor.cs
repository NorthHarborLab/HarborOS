using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using static MistyBerry.HostBridge.Disks.DiskExecution;
using Kind = MistyBerry.HostBridge.Disks.HostDiskOperationKind;

namespace MistyBerry.HostBridge.Disks;

/// <summary>
/// 执行受控挂载, 文件系统维护和带内核复核的分区变更
/// </summary>
internal static class HostPartitionAndFilesystemExecutor
{
    /// <summary>
    /// 校验托管挂载点的完整路径和每级目录
    /// </summary>
    /// <param name="point">绝对挂载路径</param>
    internal static void ValidateMount(string? point)
    {
        Require(Regex.IsMatch(point ?? "", @"\A/mnt/mistyberry/[a-z0-9][a-z0-9_-]{0,46}[a-z0-9]\z"),
            "disk_invalid_mount_point", "必须使用受控挂载目录");
        for (var dir = new DirectoryInfo(point!); dir is not null; dir = dir.Parent)
        {
            Require(dir.LinkTarget is null, "disk_mount_symlink", "挂载路径不得包含符号链接");
        }
    }

    /// <summary>
    /// 在写入前验证文件系统类型和签名并路由操作
    /// </summary>
    /// <param name="context">持锁上下文</param>
    /// <param name="request">已核验请求</param>
    /// <returns>新建路径或空值</returns>
    internal static async Task<string?> ExecuteAsync(DiskExecution context, HostDiskOperationSubmitRequest request)
    {
        var node = context.Node(request.TargetDevicePath);
        var path = context.Paths[node.DevicePath];
        var fields = await context.ProbeAsync(path);
        var type = fields.GetValueOrDefault("TYPE");
        switch (request.Kind)
        {
            case Kind.Mount:
            case Kind.Unmount:
            case Kind.SyncFstab:
                return await MountAsync(context, request, node, fields);
            case Kind.CheckFilesystem:
                Require(node.ComputedSafetyState == HostDiskSafetyState.Available && node.ChildPartitions.Count == 0
                    && type == "ext4" && request.FileSystemType is null or "ext4");
                await context.CommandAsync("/usr/sbin/e2fsck", ["-n", path]);
                return null;
            case Kind.EraseSignatures:
                Require(request.AllowOverwriteExistingSignatures && node.ChildPartitions.Count == 0);
                context.BeforeWrite("erase-signatures", null);
                await context.CommandAsync("/usr/sbin/wipefs", ["--all", path]);
                CheckOverwrite(await context.ProbeAsync(path), false);
                return null;
            case Kind.FormatFilesystem:
                Require(node.ChildPartitions.Count == 0);
                CheckOverwrite(fields, request.AllowOverwriteExistingSignatures);
                var fs = request.FileSystemType;
                Require(fs is "ext4" or "xfs" or "vfat");
                var args = new List<string>();
                if (request.AllowOverwriteExistingSignatures && fs != "vfat")
                {
                    args.Add(fs == "ext4" ? "-F" : "-f");
                }

                if (request.VolumeLabel is { } label)
                {
                    Require(Regex.IsMatch(label, @"\A[a-zA-Z0-9_][a-zA-Z0-9_-]*\z")
                        && label.Length <= (fs == "ext4" ? 16 : fs == "xfs" ? 12 : 11));
                    args.AddRange([fs == "vfat" ? "-n" : "-L", label]);
                }

                args.Add(path);
                context.BeforeWrite("mkfs", null);
                await context.CommandAsync("/usr/sbin/mkfs." + fs, [.. args]);
                Require((await context.ProbeAsync(path)).GetValueOrDefault("TYPE") == fs, "disk_format_unverified");
                return null;
            default:
                return await PartitionAsync(context, request, node, fields);
        }
    }

    /// <summary>
    /// 仅处理与目标设备匹配的挂载和托管配置
    /// </summary>
    /// <param name="context">持锁上下文</param>
    /// <param name="request">挂载选项</param>
    /// <param name="node">目标节点</param>
    /// <param name="fields">现场文件系统信息</param>
    /// <returns>新挂载路径</returns>
    private static async Task<string?> MountAsync(DiskExecution context, HostDiskOperationSubmitRequest request,
        StorageGraphNode node, Dictionary<string, string> fields)
    {
        var point = request.MountPoint!;
        ValidateMount(point);
        var options = request.MountOptions ?? new HostDiskMountOptionFlags();
        var type = fields.GetValueOrDefault("TYPE") ?? "";
        var uuid = fields.GetValueOrDefault("UUID") ?? "";
        var unmount = request.Kind == Kind.Unmount;
        var persist = request.PersistFstab || request.Kind == Kind.SyncFstab;
        var remove = unmount || !request.PersistFstab;
        var fstab = Path.Combine(context.EtcRoot, "fstab");
        Require(!context.Graph.AllMounts.Any(m => m.MountPoint == point
            && (request.Kind == Kind.Mount || m.Major != node.Major || m.Minor != node.Minor)));
        if (!unmount && (request.Kind == Kind.Mount || !remove))
        {
            Require(type is "ext4" or "xfs" or "vfat" && (request.FileSystemType is null || request.FileSystemType == type));
        }

        if (persist)
        {
            Require(Regex.IsMatch(uuid, @"\A[0-9a-fA-F-]{4,64}\z"));
            Require(!HostStorageConfigurationWriter.ReadManagedFstabEntries(fstab)
                .Any(entry => entry.MountPoint == point && !entry.FsUuid.Equals(uuid, StringComparison.OrdinalIgnoreCase)));
        }

        if (unmount)
        {
            Require(node.DirectMounts.Any(m => m.MountPoint == point));
            context.BeforeWrite("unmount", null);
            await context.CommandAsync("/usr/bin/umount", ["--", point], code: "disk_mount_busy");
        }
        else if (request.Kind == Kind.Mount)
        {
            context.BeforeWrite("mount", null);
            Directory.CreateDirectory(point);
            ValidateMount(point);
            Require(!Directory.EnumerateFileSystemEntries(point).Any());
            await context.CommandAsync("/usr/bin/mount",
                ["-t", type, "-o", options.ToOptionString(false), context.Paths[node.DevicePath], point]);
        }

        if (persist)
        {
            context.BeforeWrite("fstab", null);
            new HostStorageConfigurationWriter(context.Locks).UpdateManagedFstabOrThrow(fstab,
                remove ? null : new(uuid, point, type, options.ToOptionString(true), 0, type == "ext4" ? 2 : 0),
                removeMountPoint: remove ? point : null);
        }

        return request.Kind == Kind.Mount ? point : null;
    }

    /// <summary>
    /// 用字节计算连续空间, 转换为逻辑扇区后预演和提交
    /// </summary>
    /// <param name="context">持锁上下文</param>
    /// <param name="request">分区计划</param>
    /// <param name="node">整盘或目标分区</param>
    /// <param name="fields">现场签名</param>
    /// <returns>新分区设备路径</returns>
    private static async Task<string?> PartitionAsync(DiskExecution context, HostDiskOperationSubmitRequest request,
        StorageGraphNode node, Dictionary<string, string> fields)
    {
        const string tool = "/usr/sbin/sfdisk";
        var kind = request.Kind;
        var resize = kind == Kind.ResizePartition;
        var onPart = resize || kind == Kind.DeletePartition;
        var disk = onPart ? context.Node(node.ParentDiskName) : node;
        Require(disk.Kind == "disk" && !disk.ReadOnly && disk.Holders.Count == 0
            && disk.ComputedSafetyState != HostDiskSafetyState.Protected && node.Holders.Count == 0);
        var diskPath = context.Paths[node.DevicePath];
        if (onPart)
        {
            Require(node.PartitionNumber is > 0 && node.PartitionStartBytes is > 0);
            var parent = HostDiskIdentityVerifier.BuildIdentity(context.Graph, disk, context.DevRoot);
            diskPath = HostDiskIdentityVerifier.VerifyLiveTargetOrThrow(context.Graph, disk.DevicePath,
                parent.ComputeIdentityDigest(), _ => (null, null, []), context.DevRoot, false).SafeExecutionPath;
        }

        var sector = disk.LogicalSectorBytes;
        var args = new List<string> { "--lock=yes", "--wipe=never", "--wipe-partitions=never" };
        var fs = fields.GetValueOrDefault("TYPE");
        var script = "";
        long start = 0;
        long? size = request.PartitionSizeBytes;
        if (kind == Kind.InitPartitionTable)
        {
            Require(disk.ChildPartitions.Count == 0 && request.PartitionTableType is "gpt" or "mbr");
            CheckOverwrite(fields, request.AllowOverwriteExistingSignatures);
            script = request.PartitionTableType == "gpt" ? "label: gpt\n" : "label: dos\n";
        }
        else if (kind == Kind.DeletePartition)
        {
            args.AddRange(["--delete", diskPath, node.PartitionNumber!.Value.ToString(CultureInfo.InvariantCulture)]);
        }
        else
        {
            Require(resize || kind == Kind.CreatePartition);
            checked
            {
                start = resize ? node.PartitionStartBytes!.Value : request.PartitionStartBytes ?? 0;
                Require(start > 0 && start % sector == 0 && (resize || start % 1048576 == 0));
                var end = disk.CapacityBytes;
                foreach (var name in disk.ChildPartitions)
                {
                    var sibling = context.Node(name);
                    if (sibling == node)
                    {
                        continue;
                    }

                    var offset = sibling.PartitionStartBytes ?? -1;
                    Require(offset >= 0 && sibling.CapacityBytes > 0 && (offset > start || offset + sibling.CapacityBytes <= start));
                    if (offset > start)
                    {
                        end = Math.Min(end, offset);
                    }
                }

                var old = resize ? node.CapacityBytes : 0;
                Require(end > start + old && (size is null || size.Value > old && size.Value % sector == 0 && start + size.Value <= end));
            }

            script = FormattableString.Invariant($"start={start / sector}, size=")
                + (size is null ? "+" : (size.Value / sector).ToString(CultureInfo.InvariantCulture));
            if (resize)
            {
                Require((request.PartitionStartBytes is null || request.PartitionStartBytes == start)
                    && fs is "ext4" or "xfs" && (request.FileSystemType is null || request.FileSystemType == fs)
                    && node.PeerFilesystemDevices.Count == 0 && disk.DirectInUseReasons.Count == 0);
                if (fs == "xfs" || node.ComputedSafetyState != HostDiskSafetyState.Available)
                {
                    ValidateMount(request.MountPoint);
                    Require(node.DirectMounts.Any(m => m.MountPoint == request.MountPoint && m.FileSystemType == fs
                        && !m.MountOptions.Contains("ro")));
                }

                args.AddRange(["-N", node.PartitionNumber!.Value.ToString(CultureInfo.InvariantCulture)]);
            }
            else
            {
                Require(fields.GetValueOrDefault("PTTYPE") is "gpt" or "dos");
                args.Add("--append");
                script += request.PartitionTypeRole switch
                {
                    null or "filesystem" => ", type=L",
                    "raid" => ", type=R",
                    "luks" when fields["PTTYPE"] == "gpt" => ", type=CA7D7CCB-63ED-4C53-861C-1742536059CC",
                    "luks" => ", type=83",
                    _ => throw new HostBridgeException(409, "disk_partition_role", "分区用途无效"),
                };
                if (request.PartitionLabel is { } label)
                {
                    Require(fields["PTTYPE"] == "gpt" && Regex.IsMatch(label, @"\A[a-zA-Z0-9_-]{1,36}\z"));
                    script += ", name=" + label;
                }
            }

            script += "\n";
        }

        if (kind != Kind.DeletePartition)
        {
            args.Add(diskPath);
        }

        var input = Encoding.UTF8.GetBytes(script);
        await context.CommandAsync(tool, ["--no-act", .. args], input);
        var dump = await context.Runner.RunAsync(tool, ["--dump", diskPath]);
        var blank = kind == Kind.InitPartitionTable && !fields.ContainsKey("PTTYPE") && dump.ExitCode == 1
            && dump.StandardError.Contains("does not contain a recognized partition table", StringComparison.Ordinal);
        Require(blank || dump.ExitCode == 0 && !string.IsNullOrWhiteSpace(dump.StandardOutput), "disk_partition_backup_failed");
        context.BeforeWrite("sfdisk", blank ? "no-partition-table" : dump.StandardOutput);
        await context.CommandAsync(tool, [.. args], input);
        await context.CommandAsync("/usr/bin/partx", ["-u", diskPath]);
        await context.CommandAsync("/usr/bin/udevadm", ["settle"]);
        var current = context.Scan();
        Require(current.TopologyComplete && current.FindNode(disk.Name)?.DiskSequence == disk.DiskSequence);
        if (kind == Kind.InitPartitionTable)
        {
            var expected = request.PartitionTableType == "gpt" ? "gpt" : "dos";
            Require((await context.ProbeAsync(diskPath)).GetValueOrDefault("PTTYPE") == expected,
                "disk_partition_table_unverified");
        }

        if (kind == Kind.CreatePartition)
        {
            var created = current.Nodes.Single(n => n.ParentDiskName == disk.Name && n.PartitionStartBytes == start);
            Require(!disk.ChildPartitions.Contains(created.Name) && (size is null || size == created.CapacityBytes));
            return created.DevicePath;
        }

        if (resize)
        {
            var grown = current.FindNode(node.DevicePath);
            Require(grown is not null && grown.CapacityBytes > node.CapacityBytes && grown.PartitionStartBytes == start
                && grown.Major == node.Major && grown.Minor == node.Minor && grown.Holders.Count == 0
                && (size is null || grown.CapacityBytes == size), "disk_partition_size_not_updated");
            var refreshed = context with { Graph = current };
            var identity = await refreshed.IdentityAsync(node.DevicePath);
            var before = identity with { CapacityBytes = node.CapacityBytes, PartitionLengthBytes = node.CapacityBytes };
            Require(before.ComputeIdentityDigest().Equals(request.ExpectedIdentityDigest, StringComparison.OrdinalIgnoreCase)
                && grown!.ComputedSafetyState is HostDiskSafetyState.Available or HostDiskSafetyState.InUse,
                "disk_identity_changed");
            await refreshed.IdentityAsync(node.DevicePath, identity.ComputeIdentityDigest());
            if (fs == "xfs")
            {
                ValidateMount(request.MountPoint);
                Require(grown!.DirectMounts.Any(m => m.MountPoint == request.MountPoint && m.FileSystemType == fs)
                    && !current.AllMounts.Any(m => m.MountPoint == request.MountPoint
                        && (m.Major != grown.Major || m.Minor != grown.Minor)));
                context.BeforeWrite("xfs-grow", null);
                await context.CommandAsync("/usr/sbin/xfs_growfs", [request.MountPoint!]);
            }
            else
            {
                context.BeforeWrite("ext4-grow", null);
                await context.CommandAsync("/usr/sbin/resize2fs", [context.Paths[node.DevicePath]]);
            }
        }

        return null;
    }
}
