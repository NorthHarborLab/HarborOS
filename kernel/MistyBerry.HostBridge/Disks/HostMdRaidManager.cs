using System.Globalization;
using System.Text.RegularExpressions;
using static MistyBerry.HostBridge.Disks.DiskExecution;
using Kind = MistyBerry.HostBridge.Disks.HostDiskOperationKind;

namespace MistyBerry.HostBridge.Disks;

/// <summary>
/// 管理单个 MD 阵列及其独立物理故障域
/// </summary>
internal static class HostMdRaidManager
{
    /// <summary>
    /// 固定阵列管理工具路径
    /// </summary>
    private const string Mdadm = "/usr/sbin/mdadm";

    /// <summary>
    /// 拒绝任意路径和已占用的非阵列设备
    /// </summary>
    /// <param name="context">当前设备目录</param>
    /// <param name="path">阵列设备路径</param>
    internal static void ValidateArrayPath(DiskExecution context, string path)
    {
        Require(Regex.IsMatch(Path.GetFileName(path), @"\Amd[0-9]{1,6}\z")
            && path == Path.Combine(context.DevRoot, Path.GetFileName(path)) && new FileInfo(path).LinkTarget is null,
            "raid_invalid_path");
    }

    /// <summary>
    /// 以整盘为单位验证成员和热备盘故障域
    /// </summary>
    /// <param name="context">现场拓扑</param>
    /// <param name="members">已绑定的设备路径</param>
    private static void CheckDomains(DiskExecution context, IEnumerable<string> members)
    {
        var domains = new HashSet<(uint, uint)>();
        var identifiers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in members)
        {
            var node = context.Node(path);
            var disk = node.Kind == "part" ? context.Node(node.ParentDiskName) : node;
            var wwn = HostDiskIdentityVerifier.BuildIdentity(context.Graph, disk, context.DevRoot).Wwn;
            Require(disk.Kind == "disk" && domains.Add((disk.Major, disk.Minor))
                && (string.IsNullOrEmpty(wwn) || identifiers.Add(wwn)), "raid_shared_failure_domain",
                "阵列成员必须位于不同物理磁盘");
            Require(node.ChildPartitions.Count == 0 && node.CapacityBytes > 0 && node.ComputedSafetyState == HostDiskSafetyState.Available,
                "disk_device_in_use");
        }
    }

    /// <summary>
    /// 计算冗余需求和不含元数据开销的容量上界
    /// </summary>
    /// <param name="context">当前拓扑</param>
    /// <param name="plan">成员和级别</param>
    /// <param name="request">提交时额外指定热备</param>
    /// <returns>可用字节估算及容错说明</returns>
    internal static (long Bytes, string Summary) ValidateCreate(DiskExecution context,
        HostDiskOperationPreviewRequest plan, HostDiskOperationSubmitRequest? request)
    {
        var members = plan.SecondaryDevicePaths ?? [];
        var spares = request?.RaidSpareDevices ?? [];
        CheckDomains(context, members);
        Require(spares.Distinct().Count() == spares.Length && spares.All(members.Contains));
        var count = members.Length - spares.Length;
        var level = plan.RaidLevel;
        Require(level switch
        {
            "raid0" => count >= 2 && spares.Length == 0,
            "raid1" => count >= 2,
            "raid5" => count >= 3,
            "raid6" => count >= 4,
            "raid10" => count >= 4 && count % 2 == 0,
            _ => false,
        }, "raid_invalid_level_or_count", "阵列级别或成员数量不符合要求");
        var units = level switch
        {
            "raid1" => 1,
            "raid5" => count - 1,
            "raid6" => count - 2,
            "raid10" => count / 2,
            _ => count,
        };
        var tolerance = level == "raid10" ? "每个镜像组最多损坏一盘" : $"最多容忍 {count - units} 块成员盘失效";
        return (checked(members.Min(p => context.Node(p).CapacityBytes) * units), tolerance);
    }

    /// <summary>
    /// 从阵列详情或成员超级块提取唯一阵列标识
    /// </summary>
    /// <param name="context">命令通道</param>
    /// <param name="path">已核验的设备</param>
    /// <param name="examine">是否检查离线成员</param>
    /// <returns>规范阵列标识</returns>
    private static async Task<string> UuidAsync(DiskExecution context, string path, bool examine = false)
    {
        var output = await context.CommandAsync(Mdadm, [examine ? "--examine" : "--detail", "--export", path]);
        var match = Regex.Match(output, @"(?m)^[ \t]*(?:MD_UUID=|Array UUID[ \t]*:[ \t]*|UUID[ \t]*:[ \t]*)([a-fA-F0-9:]{35})[ \t]*\r?$");
        var uuid = match.Groups[1].Value.ToLowerInvariant();
        Require(Regex.IsMatch(uuid, @"\A[0-9a-f]{8}(:[0-9a-f]{8}){3}\z"), "raid_uuid_missing");
        return uuid;
    }

    /// <summary>
    /// 处理阵列创建, 成员管理和在线维护
    /// </summary>
    /// <param name="context">持锁上下文</param>
    /// <param name="request">阵列请求</param>
    /// <returns>激活的阵列路径</returns>
    internal static async Task<string?> ExecuteAsync(DiskExecution context, HostDiskOperationSubmitRequest request)
    {
        var target = request.TargetDevicePath;
        var members = request.ExpectedSecondaryDigests!.Keys.ToList();
        var kind = request.Kind;
        var writer = new HostStorageConfigurationWriter(context.Locks);
        var conf = Path.Combine(context.EtcRoot, Directory.Exists(Path.Combine(context.EtcRoot, "mdadm"))
            ? "mdadm/mdadm.conf" : "mdadm.conf");
        if (kind == Kind.CreateRaid)
        {
            var path = target;
            if (context.Graph.FindNode(target) is not null)
            {
                members.Insert(0, target);
                path = Path.Combine(context.DevRoot, request.RaidName ?? "");
            }

            ValidateArrayPath(context, path);
            Require(context.Graph.FindNode(path) is null && !File.Exists(path)
                && (request.RaidName is null || request.RaidName == Path.GetFileName(path)));
            var spares = request.RaidSpareDevices ?? [];
            var active = members.Except(spares).ToArray();
            var chunk = request.RaidChunkKib ?? 512;
            Require(chunk is >= 4 and <= 4096 && (chunk & (chunk - 1)) == 0);
            var args = new List<string>
            {
                "--create", path, "--run", "--metadata=1.2", "--level=" + request.RaidLevel,
                "--raid-devices=" + active.Length.ToString(CultureInfo.InvariantCulture),
            };
            if (spares.Length > 0)
            {
                args.Add("--spare-devices=" + spares.Length.ToString(CultureInfo.InvariantCulture));
            }

            if (request.RaidLevel != "raid1")
            {
                args.Add("--chunk=" + chunk.ToString(CultureInfo.InvariantCulture));
            }

            foreach (var member in active.Concat(spares))
            {
                CheckOverwrite(await context.ProbeAsync(member), request.AllowOverwriteExistingSignatures);
                args.Add(context.Paths[member]);
            }

            context.BeforeWrite("md-create", null);
            await context.CommandAsync(Mdadm, [.. args]);
            writer.UpdateManagedMdadmConfOrThrow(conf, path, await UuidAsync(context, path));
            return path;
        }

        if (kind is Kind.EraseRaidSuperblocks or Kind.AssembleRaid)
        {
            return await OfflineAsync(context, request, members);
        }

        var array = context.Node(target);
        Require(array.Kind == "raid");
        var md = Path.Combine(array.SysPath, "md");
        var uuid = await UuidAsync(context, target);
        Require(request.ExpectedRaidUuid is null || uuid.Equals(request.ExpectedRaidUuid, StringComparison.OrdinalIgnoreCase),
            "raid_uuid_mismatch");
        switch (kind)
        {
            case Kind.StopRaid:
                Require(array.ComputedSafetyState == HostDiskSafetyState.Available && array.Holders.Count == 0);
                context.BeforeWrite("md-config-remove", null);
                writer.UpdateManagedMdadmConfOrThrow(conf, null, null, uuid);
                context.BeforeWrite("md-stop", null);
                await context.CommandAsync(Mdadm, ["--stop", target]);
                break;
            case Kind.ScrubRaid:
                var action = Path.Combine(md, "sync_action");
                Require(File.ReadAllText(action).Trim() == "idle" && request.RaidScrubAction is "check" or "repair" or "idle",
                    "raid_sync_busy");
                context.BeforeWrite("md-scrub", null);
                File.WriteAllText(action, request.RaidScrubAction!);
                var observed = File.ReadAllText(action).Trim();
                Require(observed == request.RaidScrubAction || observed == "idle", "raid_scrub_unverified");
                break;
            case Kind.SetRaidSpeed:
                var min = request.RaidSpeedMinKib ?? -1;
                var max = request.RaidSpeedMaxKib ?? -1;
                Require(min > 0 && min <= max && max <= int.MaxValue);
                var minimum = Path.Combine(md, "sync_speed_min");
                var maximum = Path.Combine(md, "sync_speed_max");
                var oldMin = long.Parse(File.ReadAllText(minimum).Split(' ')[0], CultureInfo.InvariantCulture);
                context.BeforeWrite("md-speed", null);
                if (max < oldMin)
                {
                    File.WriteAllText(minimum, min.ToString(CultureInfo.InvariantCulture));
                }

                File.WriteAllText(maximum, max.ToString(CultureInfo.InvariantCulture));
                if (max >= oldMin)
                {
                    File.WriteAllText(minimum, min.ToString(CultureInfo.InvariantCulture));
                }

                Require(long.Parse(File.ReadAllText(minimum).Split(' ')[0], CultureInfo.InvariantCulture) == min
                    && long.Parse(File.ReadAllText(maximum).Split(' ')[0], CultureInfo.InvariantCulture) == max,
                    "raid_speed_unverified");
                break;
            case Kind.GrowRaid:
                var disks = int.Parse(File.ReadAllText(Path.Combine(md, "raid_disks")), CultureInfo.InvariantCulture);
                Require(File.ReadAllText(Path.Combine(md, "sync_action")).Trim() == "idle"
                    && (request.RaidGrowTargetDisks is null || request.RaidGrowTargetDisks > disks));
                context.BeforeWrite("md-grow", null);
                await context.CommandAsync(Mdadm, ["--grow", target, request.RaidGrowTargetDisks is { } n
                    ? "--raid-devices=" + n.ToString(CultureInfo.InvariantCulture) : "--size=max"]);
                break;
            case Kind.ManageRaidMember:
                await ManageAsync(context, request, array, md);
                break;
            default:
                throw new HostBridgeException(409, "raid_invalid_action", "无效的阵列操作");
        }

        return null;
    }

    /// <summary>
    /// 拒绝失去冗余的阵列继续踢出健康盘
    /// </summary>
    /// <param name="context">现场设备和执行通道</param>
    /// <param name="request">成员动作</param>
    /// <param name="array">主阵列</param>
    /// <param name="md">单阵列内核目录</param>
    /// <returns>成员状态变更任务</returns>
    private static async Task ManageAsync(DiskExecution context, HostDiskOperationSubmitRequest request,
        StorageGraphNode array, string md)
    {
        var member = request.RaidMemberDevice ?? "";
        Require(context.Paths.ContainsKey(member) && member != array.DevicePath);
        var name = context.Node(member).Name;
        var action = request.RaidMemberAction;
        var args = new List<string> { "--manage", array.DevicePath };
        if (action is "add-spare" or "add-member" or "replace")
        {
            var added = action == "replace" ? request.RaidReplacementDevice ?? "" : member;
            Require(context.Paths.ContainsKey(added) && added != array.DevicePath);
            CheckDomains(context, [added]);
            var next = context.Node(added);
            Require(!array.Slaves.Select(context.Node).Any(s => (s.ParentDiskName ?? s.Name) == (next.ParentDiskName ?? next.Name)),
                "raid_shared_failure_domain");
            CheckOverwrite(await context.ProbeAsync(added), request.AllowOverwriteExistingSignatures);
            if (action == "replace")
            {
                Require(array.Slaves.Contains(name));
            }

            args.AddRange(["--add", context.Paths[added]]);
            context.BeforeWrite("md-add", null);
            await context.CommandAsync(Mdadm, [.. args]);
            if (action == "replace")
            {
                await context.CommandAsync(Mdadm, ["--manage", array.DevicePath, "--replace", context.Paths[member],
                    "--with", context.Paths[added]]);
            }

            return;
        }

        Require(action is "mark-faulty" or "remove");
        var states = Directory.GetDirectories(md, "dev-*").ToDictionary(
            d => Path.GetFileName(d)[4..],
            d => File.ReadAllText(Path.Combine(d, "state")).Trim().Split(',', StringSplitOptions.TrimEntries));
        Require(states.ContainsKey(name));
        var state = states[name];
        if (state.Contains("in_sync") && !state.Contains("faulty"))
        {
            var healthy = states.Values.Count(s => s.Contains("in_sync") && !s.Contains("faulty"));
            var count = int.Parse(File.ReadAllText(Path.Combine(md, "raid_disks")), CultureInfo.InvariantCulture);
            var minimum = File.ReadAllText(Path.Combine(md, "level")).Trim() switch
            {
                "raid1" when count >= 2 => 1,
                "raid5" when count >= 3 => count - 1,
                "raid6" when count >= 4 => count - 2,
                "raid10" when count >= 4 => count - 1,
                _ => int.MaxValue,
            };
            Require(healthy > minimum && healthy <= count, "raid_last_healthy_member", "冗余不足, 请先添加替换盘");
        }
        else
        {
            Require(action == "remove" && (state.Contains("faulty") || state.Contains("spare")));
        }

        context.BeforeWrite("md-member", null);
        await context.CommandAsync(Mdadm, [.. args, action == "remove" ? "--remove" : "--fail", context.Paths[member]]);
    }

    /// <summary>
    /// 核实全机无同标识活动阵列, 逐一核对离线成员再重组或清除超级块
    /// </summary>
    /// <param name="context">已锁定的设备图</param>
    /// <param name="request">阵列标识及成员摘要</param>
    /// <param name="members">辅助设备集合</param>
    /// <returns>重组阵列路径或空值</returns>
    private static async Task<string?> OfflineAsync(DiskExecution context, HostDiskOperationSubmitRequest request,
        List<string> members)
    {
        var expected = request.ExpectedRaidUuid;
        var target = request.TargetDevicePath;
        var erase = request.Kind == Kind.EraseRaidSuperblocks;
        Require(!string.IsNullOrWhiteSpace(expected));
        if (context.Graph.FindNode(target) is not null)
        {
            Require(erase && context.Node(target).Kind != "raid");
            members.Insert(0, target);
        }

        Require(members.Count > 0);
        foreach (var array in context.Graph.Nodes.Where(n => n.Kind == "raid"))
        {
            Require(!string.Equals(await UuidAsync(context, array.DevicePath), expected, StringComparison.OrdinalIgnoreCase),
                "raid_still_active");
        }

        foreach (var member in members)
        {
            Require(context.Node(member).ComputedSafetyState == HostDiskSafetyState.Available
                && string.Equals(await UuidAsync(context, context.Paths[member], true), expected, StringComparison.OrdinalIgnoreCase),
                "raid_uuid_mismatch");
        }

        if (!erase)
        {
            ValidateArrayPath(context, target);
            context.BeforeWrite("md-assemble", null);
            await context.CommandAsync(Mdadm, ["--assemble", target, "--uuid=" + expected, .. members.Select(m => context.Paths[m])]);
            return target;
        }

        foreach (var member in members)
        {
            var fresh = context with { Graph = context.Scan() };
            Require(fresh.Node(member).ComputedSafetyState == HostDiskSafetyState.Available);
            await fresh.IdentityAsync(member, member == target ? request.ExpectedIdentityDigest : request.ExpectedSecondaryDigests![member]);
            var path = fresh.Paths[member];
            Require(string.Equals(await UuidAsync(fresh, path, true), expected, StringComparison.OrdinalIgnoreCase), "raid_uuid_mismatch");
            context.BeforeWrite("md-zero-superblock", null);
            await context.CommandAsync(Mdadm, ["--zero-superblock", path]);
            Require((await fresh.ProbeAsync(path)).GetValueOrDefault("TYPE") != "linux_raid_member",
                "raid_superblock_unverified");
        }

        return null;
    }
}
