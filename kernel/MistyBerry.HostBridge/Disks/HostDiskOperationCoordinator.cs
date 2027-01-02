using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Kind = MistyBerry.HostBridge.Disks.HostDiskOperationKind;
using State = MistyBerry.HostBridge.Disks.HostDiskOperationState;

namespace MistyBerry.HostBridge.Disks;

/// <summary>
/// 封装受限工具输出, 禁止直接记入操作日志
/// </summary>
/// <param name="ExitCode">工具退出状态</param>
/// <param name="StandardOutput">有界标准输出</param>
/// <param name="StandardError">有界诊断输出</param>
internal sealed record DiskCliInvocationResult(int ExitCode, string StandardOutput, string StandardError);

/// <summary>
/// 隔离固定路径的存储工具调用
/// </summary>
internal interface IHostDiskCommandRunner
{
    /// <summary>
    /// 以精确字节输入执行工具
    /// </summary>
    /// <param name="executable">固定绝对路径</param>
    /// <param name="arguments">独立参数列表</param>
    /// <param name="stdinBytes">原始输入</param>
    /// <param name="timeoutMilliseconds">总时限毫秒数</param>
    /// <returns>进程退出结果</returns>
    Task<DiskCliInvocationResult> RunAsync(string executable, IReadOnlyList<string> arguments,
        ReadOnlyMemory<byte> stdinBytes = default, int timeoutMilliseconds = 120000);
}

/// <summary>
/// 通过独立管道运行存储工具并限制输出占用
/// </summary>
internal sealed class ProcessHostDiskCommandRunner : IHostDiskCommandRunner
{
    /// <summary>
    /// 在清理后的环境中执行命令并在超时后终止进程树
    /// </summary>
    /// <param name="executable">工具绝对路径</param>
    /// <param name="arguments">未拼接的参数</param>
    /// <param name="stdinBytes">不追加换行的输入</param>
    /// <param name="timeoutMilliseconds">进程时限毫秒数</param>
    /// <returns>有界进程结果</returns>
    public async Task<DiskCliInvocationResult> RunAsync(string executable, IReadOnlyList<string> arguments,
        ReadOnlyMemory<byte> stdinBytes = default, int timeoutMilliseconds = 120000)
    {
        if (!Path.IsPathFullyQualified(executable))
        {
            throw new ArgumentException("必须指定工具绝对路径", nameof(executable));
        }

        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
        };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        HostEnvironmentSanitizer.Sanitize(info, new Dictionary<string, string>
        {
            ["LC_ALL"] = "C.UTF-8",
            ["PATH"] = "/usr/sbin:/usr/bin:/sbin:/bin",
        });
        using (var timeout = new CancellationTokenSource(timeoutMilliseconds))
        {
            using (var process = Process.Start(info) ?? throw new IOException())
            {
                var token = timeout.Token;
                var output = DrainAsync(process.StandardOutput, token);
                var error = DrainAsync(process.StandardError, token);
                try
                {
                    using (var input = process.StandardInput)
                    {
                        await input.BaseStream.WriteAsync(stdinBytes, token);
                    }

                    await Task.WhenAll(output, error, process.WaitForExitAsync(token)).WaitAsync(token);
                    return new(process.ExitCode, await output, await error);
                }
                catch
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                        await process.WaitForExitAsync();
                    }

                    throw;
                }
            }
        }
    }

    /// <summary>
    /// 持续排空管道并拒绝解析截断的输出
    /// </summary>
    /// <param name="reader">进程输出流</param>
    /// <param name="token">超时信号</param>
    /// <returns>完整且未超过上限的文本</returns>
    private static async Task<string> DrainAsync(StreamReader reader, CancellationToken token)
    {
        const int limit = 1048576;
        var buffer = new char[4096];
        var text = new StringBuilder();
        var overflow = false;
        while (await reader.ReadAsync(buffer.AsMemory(), token) is > 0 and var count)
        {
            overflow |= text.Length + count > limit;
            if (!overflow)
            {
                text.Append(buffer, 0, count);
            }
        }

        return overflow ? throw new InvalidDataException() : text.ToString();
    }
}

/// <summary>
/// 提供单次变更的现场快照, 复扫入口和写前日志屏障
/// </summary>
/// <param name="Graph">加锁后依赖图</param>
/// <param name="Scan">重新读取内核拓扑</param>
/// <param name="Runner">受限命令通道</param>
/// <param name="BeforeWrite">持久化步骤与可选布局备份</param>
/// <param name="DevRoot">设备根目录</param>
/// <param name="ProcRoot">进程信息目录</param>
/// <param name="RunRoot">内存工作目录</param>
/// <param name="EtcRoot">系统配置目录</param>
/// <param name="Locks">闭包锁目录</param>
internal sealed record DiskExecution(
    HostStorageDependencyGraph Graph, Func<HostStorageDependencyGraph> Scan, IHostDiskCommandRunner Runner,
    Action<string, string?> BeforeWrite, string DevRoot, string ProcRoot, string RunRoot, string EtcRoot, string Locks)
{
    /// <summary>
    /// 已经通过现场身份核验的执行路径
    /// </summary>
    internal Dictionary<string, string> Paths { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// 只接受拓扑中确实存在的设备
    /// </summary>
    /// <param name="path">设备名或路径</param>
    /// <returns>已解析节点</returns>
    internal StorageGraphNode Node(string? path) =>
        Graph.FindNode(path) ?? throw new HostBridgeException(404, "disk_device_not_found", "未找到目标设备");

    /// <summary>
    /// 统一拒绝不确定的存储状态
    /// </summary>
    /// <param name="allowed">安全条件</param>
    /// <param name="code">稳定的错误标识</param>
    /// <param name="message">无敏感内容的提示</param>
    internal static void Require(bool allowed, string code = "disk_invalid_request", string message = "存储操作参数或设备状态不符合要求")
    {
        if (!allowed)
        {
            throw new HostBridgeException(409, code, message);
        }
    }

    /// <summary>
    /// 执行必须成功的命令, 不传播工具原始诊断
    /// </summary>
    /// <param name="file">固定工具路径</param>
    /// <param name="args">独立参数</param>
    /// <param name="input">可选字节输入</param>
    /// <param name="code">失败代码</param>
    /// <returns>命令标准输出</returns>
    internal async Task<string> CommandAsync(string file, string[] args, ReadOnlyMemory<byte> input = default,
        string code = "disk_command_failed")
    {
        var result = await Runner.RunAsync(file, args, input, 600000);
        Require(result.ExitCode == 0, code, code == "disk_mount_busy" ? "卸载失败, 请先释放挂载占用" : "存储工具执行失败");
        return result.StandardOutput;
    }

    /// <summary>
    /// 低层探测当前设备签名并区分空白介质与探测异常
    /// </summary>
    /// <param name="path">受控设备路径</param>
    /// <returns>格式及身份属性</returns>
    internal async Task<Dictionary<string, string>> ProbeAsync(string path)
    {
        var result = await Runner.RunAsync("/usr/sbin/blkid", ["-p", "-o", "export", path]);
        if (result.ExitCode == 2 && string.IsNullOrWhiteSpace(result.StandardError))
        {
            return [];
        }

        Require(result.ExitCode == 0, "disk_signature_probe_failed", "设备签名不明确或无法读取");
        return result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('=', 2)).Where(pair => pair.Length == 2)
            .ToDictionary(pair => pair[0], pair => pair[1].TrimEnd('\r'), StringComparer.Ordinal);
    }

    /// <summary>
    /// 从实时签名生成预览身份或核验已确认摘要
    /// </summary>
    /// <param name="path">目标路径</param>
    /// <param name="expected">提交阶段必需的摘要</param>
    /// <returns>现场身份</returns>
    internal async Task<HostBlockDeviceIdentity> IdentityAsync(string path, string? expected = null)
    {
        var node = Node(path);
        Require(path == node.DevicePath && (DevRoot != "/dev" || File.Exists(path)), "disk_identity_changed");
        var fields = await ProbeAsync(path);
        var pt = fields.GetValueOrDefault("PTUUID");
        var part = fields.GetValueOrDefault("PART_ENTRY_UUID");
        var signs = fields.Where(x => x.Key is "TYPE" or "UUID" or "PTTYPE" or "UUID_SUB")
            .Select(x => $"{x.Key}={x.Value}").ToArray();
        if (expected is null)
        {
            return HostDiskIdentityVerifier.BuildIdentity(Graph, node, DevRoot, pt, part, signs);
        }

        var verified = HostDiskIdentityVerifier.VerifyLiveTargetOrThrow(Graph, path, expected,
            _ => (pt, part, signs), DevRoot, requireAvailableState: false);
        Paths[path] = verified.SafeExecutionPath;
        return verified.VerifiedIdentity;
    }

    /// <summary>
    /// 拒绝未明确授权覆盖的旧签名
    /// </summary>
    /// <param name="fields">实时探测属性</param>
    /// <param name="overwrite">是否经过覆写确认</param>
    internal static void CheckOverwrite(Dictionary<string, string> fields, bool overwrite)
    {
        Require(overwrite || !fields.Keys.Any(k => k is "TYPE" or "PTTYPE" or "UUID" or "USAGE" or "PTUUID"),
            "disk_existing_signature_detected", "目标已有存储签名, 需要显式确认覆盖");
    }
}

/// <summary>
/// 串联设备身份, 依赖闭包锁, 写前日志和变更后对账
/// </summary>
public sealed class HostDiskOperationCoordinator
{
    /// <summary>
    /// 受限工具执行通道
    /// </summary>
    private readonly IHostDiskCommandRunner _runner;

    /// <summary>
    /// 隔离测试根目录, 生产使用系统根
    /// </summary>
    private readonly string _root;

    /// <summary>
    /// 操作持久记录与进程存活对账服务
    /// </summary>
    private readonly HostDiskOperationJournal _journal;

    /// <summary>
    /// 使用宿主真实设备和系统工具建立协调器
    /// </summary>
    public HostDiskOperationCoordinator() : this(new ProcessHostDiskCommandRunner(), "/")
    {
    }

    /// <summary>
    /// 注入隔离的命令和文件系统根供安全测试
    /// </summary>
    /// <param name="runner">工具执行器</param>
    /// <param name="root">含 proc 和 sys 的根目录</param>
    internal HostDiskOperationCoordinator(IHostDiskCommandRunner runner, string root)
    {
        _runner = runner;
        _root = root;
        _journal = new(Path.Combine(root, "var/lib/mistyberry/host-agent/disk-ops"), Path.Combine(root, "proc"));
    }

    /// <summary>
    /// 每次独立扫描全部设备链
    /// </summary>
    /// <returns>当前内核依赖图</returns>
    private HostStorageDependencyGraph Scan() =>
        HostStorageDependencyGraph.Build(Path.Combine(_root, "proc"), Path.Combine(_root, "sys"), Path.Combine(_root, "dev"));

    /// <summary>
    /// 构造只在本次请求范围使用的上下文
    /// </summary>
    /// <param name="barrier">写入前持久化回调</param>
    /// <returns>携带新快照的执行上下文</returns>
    private DiskExecution Context(Action<string, string?>? barrier = null) =>
        new(Scan(), Scan, _runner, barrier ?? ((_, _) => throw new InvalidOperationException()),
            Path.Combine(_root, "dev"), Path.Combine(_root, "proc"), Path.Combine(_root, "run/mistyberry"),
            Path.Combine(_root, "etc"), Path.Combine(_root, "run/mistyberry/locks/disks"));

    /// <summary>
    /// 生成现场身份和影响范围, 安全拦截时不给出确认码
    /// </summary>
    /// <param name="request">不含口令的计划参数</param>
    /// <returns>预览结果及拦截原因</returns>
    public async Task<HostDiskOperationPreviewResult> PreviewAsync(HostDiskOperationPreviewRequest request)
    {
        var context = Context();
        try
        {
            return await PlanAsync(context, request, null);
        }
        catch (HostBridgeException error)
        {
            return new(false, request.Kind, request.TargetDevicePath, null, "", [], context.Graph.TopologyVersion,
                context.Graph.FindNode(request.TargetDevicePath)?.ComputedSafetyState ?? HostDiskSafetyState.Unknown,
                true, "", "", DateTimeOffset.UtcNow.ToString("O"), null, null, [error.Message], [], [], []);
        }
    }

    /// <summary>
    /// 核对主次目标和预览一致性, 离线阵列按成员集合绑定
    /// </summary>
    /// <param name="context">当前设备快照</param>
    /// <param name="plan">共用预检参数</param>
    /// <param name="submit">锁内复验时的提交内容</param>
    /// <returns>可执行计划</returns>
    private static async Task<HostDiskOperationPreviewResult> PlanAsync(DiskExecution context,
        HostDiskOperationPreviewRequest plan, HostDiskOperationSubmitRequest? submit)
    {
        var graph = context.Graph;
        var kind = plan.Kind;
        DiskExecution.Require(graph.TopologyComplete && Enum.IsDefined(kind), "disk_topology_incomplete");
        DiskExecution.Require(submit?.ExpectedTopologyVersion is null || submit.ExpectedTopologyVersion == graph.TopologyVersion,
            "disk_topology_changed", "存储拓扑已变化, 请刷新预览");
        var target = plan.TargetDevicePath;
        var keys = plan.SecondaryDevicePaths ?? [];
        var offline = (kind is Kind.CreateRaid or Kind.AssembleRaid or Kind.EraseRaidSuperblocks) && graph.FindNode(target) is null;
        var digests = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in keys.Order(StringComparer.Ordinal))
        {
            DiskExecution.Require(path != target && !digests.ContainsKey(path), "raid_duplicate_device");
            var expected = submit?.ExpectedSecondaryDigests?.GetValueOrDefault(path);
            DiskExecution.Require(submit is null || !string.IsNullOrWhiteSpace(expected), "disk_identity_changed");
            var member = context.Node(path);
            DiskExecution.Require(!member.ReadOnly && (member.ComputedSafetyState == HostDiskSafetyState.Available
                || kind == Kind.ManageRaidMember && member.ComputedSafetyState == HostDiskSafetyState.InUse),
                "disk_device_in_use");
            digests.Add(path, (await context.IdentityAsync(path, expected)).ComputeIdentityDigest());
        }

        HostBlockDeviceIdentity? identity = null;
        string digest;
        var safety = HostDiskSafetyState.Available;
        if (offline)
        {
            HostMdRaidManager.ValidateArrayPath(context, target);
            DiskExecution.Require(keys.Length > 0 && !File.Exists(target));
            digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                $"{graph.BootId}|{target}|{string.Join('|', digests.Values)}")));
            DiskExecution.Require(submit is null || submit.ExpectedIdentityDigest == digest, "disk_identity_changed");
        }
        else
        {
            var node = context.Node(target);
            safety = node.ComputedSafetyState;
            var allowBusy = kind is Kind.Unmount or Kind.SyncFstab or Kind.LuksClose or Kind.LuksAddKeySlot
                or Kind.LuksRemoveKeySlot or Kind.ManageRaidMember or Kind.GrowRaid or Kind.SetRaidSpeed
                or Kind.ScrubRaid or Kind.ResizePartition;
            DiskExecution.Require(!node.ReadOnly && (safety == HostDiskSafetyState.Available
                || allowBusy && safety == HostDiskSafetyState.InUse), "disk_device_in_use", "设备受保护或正在使用");
            DiskExecution.Require(submit is null || !string.IsNullOrWhiteSpace(submit.ExpectedIdentityDigest));
            identity = await context.IdentityAsync(target, submit?.ExpectedIdentityDigest);
            digest = identity.ComputeIdentityDigest();
            if (kind is Kind.FormatFilesystem or Kind.LuksFormat or Kind.InitPartitionTable)
            {
                DiskExecution.Require(node.ChildPartitions.Count == 0, "disk_has_partitions", "目标仍含分区");
                DiskExecution.CheckOverwrite(await context.ProbeAsync(target), plan.AllowOverwriteExistingSignatures);
            }

            if (kind is Kind.CheckFilesystem or Kind.ResizePartition)
            {
                var type = (await context.ProbeAsync(target)).GetValueOrDefault("TYPE");
                DiskExecution.Require(type == "ext4" || kind == Kind.ResizePartition && type == "xfs",
                    "disk_unsupported_filesystem", "文件系统不支持该操作");
                DiskExecution.Require(plan.FileSystemType is null || plan.FileSystemType == type);
                if (kind == Kind.ResizePartition)
                {
                    DiskExecution.Require(node.PartitionNumber is > 0 && node.Holders.Count == 0
                        && context.Node(node.ParentDiskName).Kind == "disk", "disk_resize_unsafe");
                    if (type == "xfs" || safety == HostDiskSafetyState.InUse)
                    {
                        HostPartitionAndFilesystemExecutor.ValidateMount(plan.MountPoint);
                        DiskExecution.Require(node.DirectMounts.Any(m => m.MountPoint == plan.MountPoint && m.FileSystemType == type));
                    }
                }
            }
        }

        long? bytes = null;
        string? tolerance = null;
        if (kind == Kind.CreateRaid)
        {
            (bytes, tolerance) = HostMdRaidManager.ValidateCreate(context, offline ? plan
                : plan with { SecondaryDevicePaths = [target, .. keys] }, submit);
        }

        if (kind is Kind.Mount or Kind.Unmount or Kind.SyncFstab)
        {
            HostPartitionAndFilesystemExecutor.ValidateMount(plan.MountPoint);
            DiskExecution.Require(kind != Kind.Unmount || context.Node(target).DirectMounts.Any(m => m.MountPoint == plan.MountPoint));
            DiskExecution.Require(kind != Kind.Mount || !graph.AllMounts.Any(m => m.MountPoint == plan.MountPoint));
        }

        if (kind is Kind.FormatFilesystem or Kind.Mount or Kind.SyncFstab)
        {
            DiskExecution.Require(plan.FileSystemType is null or "ext4" or "xfs" or "vfat", "disk_unsupported_filesystem");
        }

        var code = identity is null ? $"{Path.GetFileName(target)}:{digest[..4]}"
            : HostDiskIdentityVerifier.BuildConfirmationCode(identity, digest);
        DiskExecution.Require(submit is null || submit.ConfirmationCode == code, "disk_confirmation_mismatch", "设备确认码不匹配");
        var affected = keys.Append(target).Select(graph.GetImpactedUpperSubtree).ToArray();
        var planBytes = JsonSerializer.SerializeToUtf8Bytes(plan with { SecondaryDevicePaths = [.. digests.Keys] },
            HostBridgeJsonContext.GetRequiredTypeInfo<HostDiskOperationPreviewRequest>());
        var hash = Convert.ToHexString(SHA256.HashData((byte[])[.. planBytes,
            .. Encoding.UTF8.GetBytes(digest + graph.TopologyVersion + string.Concat(digests.Values))]));
        var destructive = kind is Kind.InitPartitionTable or Kind.DeletePartition or Kind.FormatFilesystem
            or Kind.EraseSignatures or Kind.CreateRaid or Kind.EraseRaidSuperblocks or Kind.LuksFormat or Kind.LuksRemoveKeySlot;
        return new(true, kind, target, identity, digest, digests, graph.TopologyVersion, safety, destructive,
            code, hash, DateTimeOffset.UtcNow.AddMinutes(5).ToString("O"), bytes, tolerance, [],
            destructive ? ["操作可能导致数据永久丢失"] : [],
            [.. affected.SelectMany(x => x.AffectedDevices).Append(target).Distinct()],
            [.. affected.SelectMany(x => x.AffectedMounts).Distinct()]);
    }

    /// <summary>
    /// 优先对账既有操作, 避免跨请求重复写盘
    /// </summary>
    /// <param name="request">已确认的操作参数</param>
    /// <returns>历史记录或空值</returns>
    private HostDiskOperationJournalRecord? Existing(HostDiskOperationSubmitRequest request) =>
        _journal.GetAndReconcile(request.OperationId) ?? _journal.FindByIdempotencyKey(request.IdempotencyKey);

    /// <summary>
    /// 在闭包锁内重新验证身份后执行一次变更
    /// </summary>
    /// <param name="request">包含身份和确认码的提交</param>
    /// <returns>持久化执行结果</returns>
    public async Task<HostDiskOperationExecutionResult> SubmitAsync(HostDiskOperationSubmitRequest request)
    {
        DiskExecution.Require(request.OperationId > 0 && !string.IsNullOrWhiteSpace(request.IdempotencyKey)
            && request.IdempotencyKey.Length <= 256);
        if (Existing(request) is { } prior)
        {
            return HostDiskOperationJournal.ToExecutionResult(prior);
        }

        request = request with
        {
            ExpectedSecondaryDigests = new(request.ExpectedSecondaryDigests ?? [], StringComparer.Ordinal),
            RaidSpareDevices = request.RaidSpareDevices?.ToArray(),
        };
        var plan = new HostDiskOperationPreviewRequest(request.Kind, request.TargetDevicePath,
            [.. request.ExpectedSecondaryDigests!.Keys], request.MountPoint, request.FileSystemType,
            request.AllowOverwriteExistingSignatures, request.RaidLevel, request.LuksTargetKeySlot, request.LuksVerifiedSurvivorSlot);
        var initial = Context();
        var targets = request.ExpectedSecondaryDigests.Keys.Append(request.TargetDevicePath).ToArray();
        var closure = initial.Graph.GetLockClosureKeys(targets);
        using (HostDiskOperationLock.AcquireOrThrow(initial.Locks, closure))
        {
            if (Existing(request) is { } duplicate)
            {
                return HostDiskOperationJournal.ToExecutionResult(duplicate);
            }

            var now = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            var record = new HostDiskOperationJournalRecord(request.OperationId, request.IdempotencyKey.Trim(),
                request.Kind, State.Executing, request.TargetDevicePath, request.ExpectedIdentityDigest, false,
                "verify", Environment.ProcessId, HostDiskOperationJournal.TryReadProcessStartTimeTicks(Environment.ProcessId, initial.ProcRoot),
                null, null, null, "复核存储变更", now, now);
            var context = Context((step, backup) =>
            {
                var next = record with
                {
                    CurrentStep = step,
                    BackupMetadata = backup ?? record.BackupMetadata,
                    IrreversibleBoundaryCrossed = true,
                    UpdatedAtUtc = DateTimeOffset.UtcNow.ToString("O"),
                };
                _journal.WriteAndFsyncOrThrow(next);
                record = next;
            });
            try
            {
                DiskExecution.Require(closure.SequenceEqual(context.Graph.GetLockClosureKeys(targets)), "disk_topology_changed");
                await PlanAsync(context, plan, request);
                _journal.WriteAndFsyncOrThrow(record);
                var created = request.Kind switch
                {
                    >= Kind.CreateRaid and <= Kind.EraseRaidSuperblocks => await HostMdRaidManager.ExecuteAsync(context, request),
                    >= Kind.LuksFormat => await HostLuksExecutor.ExecuteAsync(context, request),
                    _ => await HostPartitionAndFilesystemExecutor.ExecuteAsync(context, request),
                };
                var after = Scan();
                DiskExecution.Require(after.TopologyComplete && after.BootId == context.Graph.BootId, "disk_rescan_failed");
                VerifyResult(after, request, created);
                var original = context.Graph.FindNode(request.TargetDevicePath);
                if (original is not null && after.FindNode(request.TargetDevicePath) is { } live)
                {
                    DiskExecution.Require(live.DiskSequence == original.DiskSequence
                        && live.Major == original.Major && live.Minor == original.Minor, "disk_identity_changed");
                }

                record = record with { State = State.Succeeded, CreatedDeviceOrPath = created, CurrentStep = "verified", Message = "操作已完成" };
            }
            catch (Exception error)
            {
                var code = (error as HostBridgeException)?.ErrorCode ?? "disk_operation_failed";
                var state = !record.IrreversibleBoundaryCrossed ? State.FailedBeforeWrite
                    : error is OperationCanceledException or TimeoutException ? State.OutcomeUnknown : State.PartiallyApplied;
                record = record with
                {
                    State = state,
                    ErrorCode = code,
                    Message = code switch
                    {
                        "disk_mount_busy" => "卸载失败, 请先释放挂载占用",
                        "disk_existing_signature_detected" => "已有存储签名, 需要明确授权覆盖",
                        "luks_last_usable_slot" => "必须保留另一有效密钥槽",
                        "luks_pbkdf_memory_exceeded" => "密钥派生所需内存超过当前预算",
                        _ => record.IrreversibleBoundaryCrossed ? "变更未完全核实, 请检查现场, 禁止自动重试" : "写入前检查失败",
                    },
                };
            }

            record = record with { UpdatedAtUtc = DateTimeOffset.UtcNow.ToString("O") };
            _journal.WriteAndFsyncOrThrow(record);
            if (!record.IrreversibleBoundaryCrossed && record.ErrorCode is
                "disk_existing_signature_detected" or "luks_last_usable_slot" or "luks_pbkdf_memory_exceeded")
            {
                throw new HostBridgeException(409, record.ErrorCode, record.Message);
            }

            return HostDiskOperationJournal.ToExecutionResult(record);
        }
    }

    /// <summary>
    /// 检查命令结束后的内核可见结果
    /// </summary>
    /// <param name="graph">复扫图</param>
    /// <param name="request">操作目标</param>
    /// <param name="created">产出路径</param>
    private static void VerifyResult(HostStorageDependencyGraph graph, HostDiskOperationSubmitRequest request, string? created)
    {
        var node = graph.FindNode(request.TargetDevicePath);
        var mapper = graph.FindNode("/dev/mapper/" + request.LuksMapperName);
        DiskExecution.Require(request.Kind switch
        {
            Kind.Mount => node?.DirectMounts.Any(m => m.MountPoint == request.MountPoint) == true,
            Kind.Unmount => node?.DirectMounts.All(m => m.MountPoint != request.MountPoint) == true,
            Kind.DeletePartition or Kind.StopRaid => node is null,
            Kind.CreatePartition => graph.FindNode(created) is not null,
            Kind.CreateRaid or Kind.AssembleRaid => graph.FindNode(created) is { Kind: "raid" } array
                && request.ExpectedSecondaryDigests!.Keys.All(path => graph.FindNode(path) is { } member
                    && array.Slaves.Contains(member.Name)),
            Kind.ManageRaidMember => node is { Kind: "raid" } && graph.FindNode(request.RaidMemberDevice) is { } member
                && request.RaidMemberAction switch
                {
                    "remove" => !node.Slaves.Contains(member.Name),
                    "mark-faulty" => !node.Slaves.Contains(member.Name)
                        || File.ReadAllText(Path.Combine(node.SysPath, "md", "dev-" + member.Name, "state"))
                            .Trim().Split(',').Contains("faulty"),
                    "replace" => graph.FindNode(request.RaidReplacementDevice) is { } replacement
                        && node.Slaves.Contains(replacement.Name),
                    _ => node.Slaves.Contains(member.Name),
                },
            Kind.EraseRaidSuperblocks => node is null || node.Kind != "raid",
            Kind.LuksOpen => node is not null && mapper?.Slaves.Contains(node.Name) == true,
            Kind.LuksClose => mapper is null,
            _ => node is not null,
        }, "disk_result_unverified");
    }

    /// <summary>
    /// 按雪花标识读取并对账
    /// </summary>
    /// <param name="operationId">正操作标识</param>
    /// <returns>无秘密的执行结果</returns>
    public HostDiskOperationExecutionResult GetOperation(long operationId) =>
        HostDiskOperationJournal.ToExecutionResult(_journal.GetAndReconcile(operationId)
            ?? throw new HostBridgeException(404, "disk_operation_not_found", "未找到存储操作"));

    /// <summary>
    /// 返回近期操作和中断对账结果
    /// </summary>
    /// <param name="limit">最大条数</param>
    /// <returns>按启动时间倒序的记录</returns>
    public HostDiskOperationExecutionResult[] ListOperations(int limit = 50) => _journal.ListRecent(limit);

    /// <summary>
    /// 在闭包锁内准备头备份并串行读取或销毁分块
    /// </summary>
    /// <param name="request">备份会话指令</param>
    /// <returns>句柄或有限数据块</returns>
    public async Task<HostLuksHeaderBackupResult> HandleHeaderBackupAsync(HostLuksHeaderBackupRequest request)
    {
        var initial = Context();
        var keys = initial.Graph.GetLockClosureKeys([request.DevicePath ?? "luks-header"]);
        using (HostDiskOperationLock.AcquireOrThrow(initial.Locks, keys))
        {
            var context = Context();
            if (request.Action == "prepare")
            {
                DiskExecution.Require(!string.IsNullOrEmpty(request.ExpectedIdentityDigest)
                    && keys.SequenceEqual(context.Graph.GetLockClosureKeys([request.DevicePath ?? ""])));
                await context.IdentityAsync(request.DevicePath ?? "", request.ExpectedIdentityDigest);
            }

            return await new HostLuksExecutor(context).ExecuteHeaderBackupAsync(request);
        }
    }

    /// <summary>
    /// 从标准输入读取单个源生成契约并输出脱敏结果
    /// </summary>
    /// <returns>成功为零, 非法请求或执行失败为非零</returns>
    public static async Task<int> RunOperationWorkerModeAsync()
    {
        try
        {
            var request = await JsonSerializer.DeserializeAsync(Console.OpenStandardInput(),
                HostBridgeJsonContext.GetRequiredTypeInfo<HostDiskOperationSubmitRequest>());
            if (request is null)
            {
                return 2;
            }

            var result = await new HostDiskOperationCoordinator().SubmitAsync(request);
            await JsonSerializer.SerializeAsync(Console.OpenStandardOutput(), result,
                HostBridgeJsonContext.GetRequiredTypeInfo<HostDiskOperationExecutionResult>());
            return result.State == State.Succeeded ? 0 : 1;
        }
        catch
        {
            return 2;
        }
    }
}
