using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using MistyBerry.HostBridge;
using MistyBerry.HostBridge.Disks;
using MistyBerry.HostBridge.Firewall;
using MistyBerry.HostBridge.Network;
using MistyBerry.HostBridge.Tpm2;

namespace MistyBerry.HostAgent;

/// <summary>
/// 按固定操作清单校验和执行已授权请求
/// </summary>
/// <param name="request">待处理请求</param>
internal sealed class HostOpsDispatcher(HostRpcRequest request)
{
    /// <summary>
    /// 使用源生成契约分发宿主机请求
    /// </summary>
    /// <param name="request">请求信封</param>
    /// <param name="ct">取消信号</param>
    /// <returns>请求对应的响应</returns>
    internal static Task<HostRpcResponse> DispatchAsync(HostRpcRequest request, CancellationToken ct) =>
        new HostOpsDispatcher(request).ExecuteAsync(ct);

    /// <summary>
    /// 执行单次请求
    /// </summary>
    /// <param name="ct">取消信号</param>
    /// <returns>执行响应</returns>
    private async Task<HostRpcResponse> ExecuteAsync(CancellationToken ct)
    {
        var json = HostBridgeJsonContext.Default;
        var invalid = new HostRpcResponse(request.RequestId, false, 400, "validation_failed");
        try
        {
            switch (request.Operation)
            {
                case "host.network.inodes":
                    return Reply(HostCommandRunner.SocketInodes(ct), json.HostSocketInodeEntryArray);
                case "host.desktop.audio":
                    return Reply(await HostDesktopDevices.AudioAsync(Read(json.HostAudioPayload), ct), json.HostAudioState);
                case "host.desktop.wifi":
                    return Reply(await HostDesktopDevices.WifiAsync(Read(json.HostWifiRequest), ct), json.HostWifiState);
                case "host.sdk.exec":
                    return Reply(await HostCommandRunner.ExecuteProgramAsync(Read(json.HostSdkExecPayload), ct), json.HostSdkExecResult);
                case "host.docker.proxy":
                    return Reply(await HostDockerProxy.SendAsync(Read(json.HostDockerProxyPayload), ct), json.HostDockerProxyResult);
                case "host.files.exec":
                    return Reply(new HostLocalFileExecutor(Read(json.HostFileOperationRequest)).Execute(ct),
                        json.HostFileOperationResponse);
                case "host.monitor.snapshot":
                    return Reply(await Resources.GetSnapshotAsync(Read(json.HostMonitorSnapshotQuery), true, ct),
                        json.HostResourceSnapshot);
                case "host.monitor.process-detail":
                    var query = Read(json.HostProcessDetailQuery);
                    var detail = await Resources.GetProcessDetailAsync(query.Pid, query.CallerPid, ct);
                    return detail == null ? new(request.RequestId, false, 404, "monitor_process_not_found")
                        : Reply(detail, json.HostProcessDetail);
                case "host.monitor.set-priority":
                    var priority = Read(json.HostProcessPriorityPayload);
                    return Reply(await Resources.SetProcessPriorityAsync(priority.Pid, priority.Nice, priority.ActorUid,
                        priority.Sudo, priority.CallerPid, ct), json.HostProcessPriorityResult);
                case "host.process.signal":
                    var signal = Read(json.HostProcessSignalPayload);
                    if (signal.Pid <= 2 || signal.Pid == Environment.ProcessId)
                    {
                        return new(request.RequestId, false, 403, "protected_pid");
                    }
                    if (signal.Signal is not ("SIGKILL" or "SIGTERM"))
                    {
                        return invalid;
                    }
                    var pid = signal.Pid.ToString(CultureInfo.InvariantCulture);
                    return Action(await HostCommandRunner.RunAsync("/bin/kill", [signal.Signal == "SIGKILL" ? "-KILL" : "-TERM", pid], ct),
                        pid, signal.Signal);
                case "host.process.control":
                    return Reply(ControlProcessGroup(Read(json.HostProcessControlPayload)), json.HostProcessControlResult);
                case "host.services.list":
                    return Reply(await HostCommandRunner.ServicesAsync(Read(json.HostServiceQueryPayload), ct), json.HostServiceEntryArray);
                case "host.services.detail":
                    var detailQuery = Read(json.HostServiceDetailPayload);
                    if (!HostCommandRunner.ValidUnit(detailQuery.Unit))
                    {
                        return invalid;
                    }
                    var serviceDetail = await HostSystemdInspector.Shared.GetDetailAsync(detailQuery.Unit, ct);
                    return serviceDetail == null ? new(request.RequestId, false, 404, "not_found")
                        : Reply(serviceDetail, json.HostServiceDetailEntry);
                case "host.services.logs":
                    var logs = Read(json.HostServiceLogsPayload);
                    return HostCommandRunner.ValidUnit(logs.Unit) ? Reply(await HostCommandRunner.LogsAsync(logs, ct), json.StringArray) : invalid;
                case "host.services.action":
                    var service = Read(json.HostServiceActionPayload);
                    if (service.Action == "daemon-reload")
                    {
                        return Action(await HostCommandRunner.RunAsync("systemctl", ["daemon-reload"], ct), "systemd", "daemon-reload");
                    }
                    if (!HostCommandRunner.ValidUnit(service.Unit) || service.Action is not ("start" or "stop" or "restart" or "reload" or "enable" or "disable"))
                    {
                        return invalid;
                    }
                    return Action(await HostCommandRunner.RunAsync("systemctl", [service.Action, service.Unit], ct), service.Unit, service.Action);
                case "host.services.daemon-reload":
                    return Action(await HostCommandRunner.RunAsync("systemctl", ["daemon-reload"], ct), "systemd", "daemon-reload");
                case "host.apt.packages":
                    return Reply(await HostCommandRunner.PackagesAsync(Read(json.HostAptQueryPayload), ct), json.HostAptPackageEntryArray);
                case "host.apt.sources":
                    return Reply(HostCommandRunner.Sources(), json.HostAptSourceEntryArray);
                case "host.apt.check-deps":
                case "host.apt.satisfy-deps":
                    var specs = Read(json.HostAptDependencySpecArray);
                    if (specs.Any(spec => spec is null))
                    {
                        return invalid;
                    }
                    if (request.Operation == "host.apt.check-deps")
                    {
                        return Reply(HostAptDependencyProbe.CheckDependencies(specs), json.HostAptDependencyStatusArray);
                    }
                    return Reply(await HostAptDependencyInstaller.SatisfyAsync(specs, ct), json.HostAptSatisfyPayload);
                case "host.apt.action":
                    var apt = Read(json.HostAptActionPayload);
                    if (!HostCommandRunner.ValidApt(apt))
                    {
                        return invalid;
                    }
                    string[] args = apt.Action switch
                    {
                        "update" => ["-q", "update"],
                        "upgrade" => ["-y", "-q", "-o", "Dpkg::Options::=--force-confdef", "-o",
                            "Dpkg::Options::=--force-confold", "upgrade"],
                        "install" => ["-y", "-q", "--no-install-recommends", "install", apt.PackageName!],
                        "remove" => ["-y", "-q", "remove", apt.PackageName!],
                        _ => throw new JsonException()
                    };
                    return Action(await HostAptDependencyInstaller.RunExclusiveAsync(
                        () => HostCommandRunner.RunAsync("/usr/bin/apt-get", args, ct, 120), ct), apt.PackageName ?? "", apt.Action);
                case "host.logs.query":
                    var journal = Read(json.HostJournalQueryPayload);
                    return HostCommandRunner.ValidJournal(journal) ? Reply(await HostCommandRunner.JournalAsync(journal, ct), json.HostJournalEntryArray) : invalid;
                case "host.logs.vacuum":
                    var size = Read(json.HostJournalVacuumPayload).MaxSizeMb;
                    if (size is < 16 or > 10240)
                    {
                        return invalid;
                    }
                    var target = size.ToString(CultureInfo.InvariantCulture) + "M";
                    return Action(await HostCommandRunner.RunAsync("journalctl", ["--vacuum-size=" + target], ct), target, "vacuum");
                case "host.toolchain.inspect":
                    return Reply(await HostCommandRunner.InspectAsync(ct), json.HostToolchainEntryArray);
                case "host.firewall.status":
                    return Reply(HostFirewallCoordinator.Shared.GetStatus(), json.HostFirewallDaemonStatusPayload);
                case "host.firewall.apply":
                    return Reply(await HostFirewallCoordinator.Shared.ApplyAsync(Read(json.HostFirewallApplyPayload)),
                        json.HostFirewallDaemonStatusPayload);
                case "host.firewall.confirm":
                    return Reply(HostFirewallCoordinator.Shared.Confirm(), json.HostFirewallDaemonStatusPayload);
                case "host.firewall.rollback":
                    return Reply(await HostFirewallCoordinator.Shared.RollbackAsync(), json.HostFirewallDaemonStatusPayload);
                case "host.firewall.live.state":
                    return Reply(await LiveFirewall.GetStateAsync(true, ct), json.HostFirewallState);
                case "host.firewall.live.preview":
                    return Reply(await LiveFirewall.PreviewAsync(Read(json.HostFirewallChangeSetRequest), ct),
                        json.HostFirewallPreviewResult);
                case "host.firewall.live.apply":
                    return Reply(await LiveFirewall.ApplyAsync(Read(json.HostFirewallChangeSetRequest), true, ct),
                        json.HostFirewallApplyResult);
                case "host.firewall.live.confirm":
                    return Reply(await LiveFirewall.ConfirmAsync(Read(json.HostFirewallConfirmPayload).RollbackToken, true, ct),
                        json.HostFirewallRollbackActionResult);
                case "host.firewall.live.rollback":
                    return Reply(await LiveFirewall.RollbackAsync(Read(json.HostFirewallRollbackPayload).RollbackToken, true, ct),
                        json.HostFirewallRollbackActionResult);
                case "host.disks.topology":
                    return Reply(new HostStorageTopologyInspector().InspectTopology(hostAgentConnected: true),
                        json.HostStorageTopologySnapshot);
                case "host.disks.smart":
                    return Reply(await new HostNativeSmartReader().ReadSmartAsync(Read(json.HostSmartReadRequest), ct),
                        json.HostSmartDeviceReportArray);
                case "host.disks.smart.selftest":
                    if (LinuxPeerCredentials.GetCurrentEffectiveUid() != 0)
                    {
                        return new(request.RequestId, false, 403, "smart_self_test_forbidden");
                    }
                    var selfTestReq = Read(json.HostSmartSelfTestRequest);
                    await new HostNativeSmartReader().TriggerSelfTestAsync(selfTestReq, ct);
                    return Reply(new HostActionResultPayload(true, selfTestReq.DevicePath, selfTestReq.Mode, 0,
                        "SMART 自检指令已下发", 0), json.HostActionResultPayload);
                case "host.disks.preview":
                    return Reply(await Disks.PreviewAsync(Read(json.HostDiskOperationPreviewRequest)),
                        json.HostDiskOperationPreviewResult);
                case "host.disks.submit":
                    if (LinuxPeerCredentials.GetCurrentEffectiveUid() != 0)
                    {
                        return new(request.RequestId, false, 403, "disk_operation_rejected");
                    }
                    return Reply(await Disks.SubmitAsync(Read(json.HostDiskOperationSubmitRequest)),
                        json.HostDiskOperationExecutionResult);
                case "host.disks.journal":
                    return Reply(LinuxPeerCredentials.GetCurrentEffectiveUid() == 0 ? Disks.ListOperations(50) : [],
                        json.HostDiskOperationExecutionResultArray);
                case "host.users.list":
                    var usersQuery = Read(json.HostLinuxUsersQueryPayload);
                    var users = new LinuxPasswdReader().ReadUsers(usersQuery.IncludeSystemAccounts).ToArray();
                    return Reply(users, json.HostLinuxUserRecordArray);
                case "host.users.create":
                    return Reply(await HostLinuxUserManager.CreateUserAsync(Read(json.CreateLinuxUserRequest), ct),
                        json.HostOperationResult);
                case "host.users.update":
                    return Reply(await HostLinuxUserManager.UpdateUserAsync(Read(json.UpdateLinuxUserRequest), ct),
                        json.HostOperationResult);
                case "host.users.password":
                    var pwdPayload = Read(json.HostLinuxPasswordPayload);
                    return Reply(await HostLinuxUserManager.SetPasswordAsync(pwdPayload.Username, pwdPayload.Password, ct),
                        json.HostOperationResult);
                case "host.users.lock":
                    var lockPayload = Read(json.HostLinuxLockPayload);
                    return Reply(await HostLinuxUserManager.SetUserLockAsync(lockPayload.Username, lockPayload.Locked, ct),
                        json.HostOperationResult);
                case "host.pam.auth":
                    var authPayload = Read(json.HostLinuxPasswordPayload);
                    return Reply(LinuxPamInterop.Authenticate(authPayload.Username, authPayload.Password),
                        json.HostOperationResult);
                case "host.tpm.status":
                    return Reply(await HostTpmService.GetStatusAsync(ct), json.HostTpmStatusPayload);
                case "host.tpm.seal":
                    return Reply(await HostTpmService.SealAsync(Read(json.HostTpmSealRequest), ct), json.HostTpmSealResult);
                case "host.tpm.unseal":
                    return Reply(await HostTpmService.UnsealAsync(Read(json.HostTpmUnsealRequest), ct), json.HostTpmUnsealResult);
                case "host.pam.chauthtok":
                    var chPayload = Read(json.HostLinuxPasswordPayload);
                    return Reply(LinuxPamInterop.ChangePassword(chPayload.Username, chPayload.Password, chPayload.NewPassword ?? string.Empty),
                        json.HostOperationResult);
                case "host.net.snapshot":
                    var netQuery = string.IsNullOrWhiteSpace(request.PayloadJson)
                        ? new HostNetSnapshotQuery()
                        : Read(json.HostNetSnapshotQuery);
                    return Reply(await HostNetwork.GetSnapshotAsync(netQuery, ct), json.HostNetSnapshot);
                case "host.net.nic.apply":
                    return Reply(await HostNetwork.ApplyNicAsync(Read(json.HostNetNicApplyRequest), ct),
                        json.HostNetApplyResult);
                case "host.net.rollback.confirm":
                    return Reply(await HostNetwork.ConfirmRollbackAsync(Read(json.HostNetRollbackTokenPayload), ct),
                        json.HostNetApplyResult);
                case "host.net.rollback.revert":
                    var revertPayload = string.IsNullOrWhiteSpace(request.PayloadJson)
                        ? new HostNetRollbackTokenPayload()
                        : Read(json.HostNetRollbackTokenPayload);
                    return Reply(await HostNetwork.RevertRollbackAsync(revertPayload, ct), json.HostNetApplyResult);
                case "host.net.wg.keygen":
                    var keygenReq = string.IsNullOrWhiteSpace(request.PayloadJson)
                        ? new HostWireGuardKeygenRequest()
                        : Read(json.HostWireGuardKeygenRequest);
                    return Reply(HostNetwork.GenerateWireGuardKeyPair(keygenReq), json.HostWireGuardKeyPair);
                case "host.net.wg.apply":
                    return Reply(await HostNetwork.ApplyWireGuardAsync(Read(json.HostWireGuardApplyRequest), ct),
                        json.HostNetApplyResult);
                case "host.net.wg.down":
                    return Reply(await HostNetwork.BringDownWireGuardAsync(Read(json.HostWireGuardDownRequest), ct),
                        json.HostNetApplyResult);
                case "host.net.diagnose":
                    return Reply(await HostNetwork.DiagnoseAsync(Read(json.HostNetDiagnoseRequest), ct),
                        json.HostNetDiagnoseResult);
                default:
                    return new(request.RequestId, false, 404, "host_operation_unknown");
            }
        }
        catch (HostBridgeException ex)
        {
            return new(request.RequestId, false, ex.StatusCode, ex.ErrorCode, ex.Message);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return invalid;
        }
        catch (UnauthorizedAccessException) when (request.Operation == "host.files.exec")
        {
            return new(request.RequestId, false, 403, "file_path_denied");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return new(request.RequestId, false, 502, "host_command_failed");
        }
    }

    /// <summary>
    /// 保留跨请求的采样基线
    /// </summary>
    private static HostResourceMonitor Resources { get; } = new();

    /// <summary>
    /// 共享真实系统根下的磁盘协调器和日志同步锁
    /// </summary>
    private static HostDiskOperationCoordinator Disks { get; } = new();

    /// <summary>
    /// 共享宿主机真实 iptables 多表无损引擎与自动回滚协调器
    /// </summary>
    private static FirewallRollbackCoordinator LiveFirewall { get; } = new();

    /// <summary>
    /// 共享宿主机物理网卡持久化适配, WireGuard 受控原语与 30 秒防失联回滚协调器
    /// </summary>
    private static HostNetworkRollbackCoordinator HostNetwork { get; } = new();

    /// <summary>
    /// 解码操作参数
    /// </summary>
    /// <typeparam name="T">参数类型</typeparam>
    /// <param name="type">参数元数据</param>
    /// <returns>强类型参数</returns>
    private T Read<T>(JsonTypeInfo<T> type) where T : class =>
        JsonSerializer.Deserialize(request.PayloadJson ?? "{}", type) ?? throw new JsonException();

    /// <summary>
    /// 包装命令执行结果
    /// </summary>
    /// <param name="result">执行结果</param>
    /// <param name="target">目标对象</param>
    /// <param name="action">动作名称</param>
    /// <returns>响应信封</returns>
    private HostRpcResponse Action(HostActionResultPayload result, string target, string action) =>
        Reply(result with { Target = target, Action = action }, HostBridgeJsonContext.Default.HostActionResultPayload);

    /// <summary>
    /// 序列化响应载荷
    /// </summary>
    /// <typeparam name="T">响应类型</typeparam>
    /// <param name="value">响应值</param>
    /// <param name="type">响应元数据</param>
    /// <returns>响应信封</returns>
    private HostRpcResponse Reply<T>(T value, JsonTypeInfo<T> type) =>
        new(request.RequestId, true, 200, ResultJson: JsonSerializer.Serialize(value, type));

    /// <summary>
    /// 通过原生 POSIX kill/getpgid 对非受保护目标进程或进程组执行亚毫秒级冻结, 恢复或强杀控制
    /// </summary>
    /// <param name="payload">进程控制载荷</param>
    /// <returns>信号投递结果</returns>
    private static HostProcessControlResult ControlProcessGroup(HostProcessControlPayload payload)
    {
        if (payload.Pid <= 2 || payload.Pid == Environment.ProcessId)
        {
            throw new HostBridgeException(403, "protected_pid", "禁止控制核心系统或守护进程自身");
        }

        var normalizedAction = payload.Action?.Trim().ToLowerInvariant();
        var sigNum = normalizedAction switch
        {
            "freeze" => 19,
            "resume" => 18,
            "kill-group" => 9,
            _ => throw new HostBridgeException(400, "validation_failed", "不支持的进程控制动作 (仅支持 freeze, resume, kill-group)"),
        };

        if (!OperatingSystem.IsLinux())
        {
            throw new HostBridgeException(501, "unsupported_platform", "进程组控制仅支持 Linux 平台");
        }

        if (IsProtectedTargetPid(payload.Pid))
        {
            throw new HostBridgeException(403, "protected_pid", "目标进程受内核保护, 禁止发送冻结或终止信号");
        }

        var pgid = LinuxProcessControl.GetProcessGroupId(payload.Pid);
        if (pgid < 0)
        {
            var errno = LinuxProcessControl.GetLastError();
            if (errno == 3)
            {
                throw new HostBridgeException(404, "monitor_process_not_found", $"目标进程 {payload.Pid} 不存在或已退出");
            }

            throw new HostBridgeException(502, "host_command_failed", $"读取进程 {payload.Pid} 进程组失败 (errno={errno})");
        }

        var selfPgid = LinuxProcessControl.GetProcessGroupId(Environment.ProcessId);
        var signalGroup = payload.UseProcessGroup && pgid > 1 && pgid != selfPgid;
        var targetId = signalGroup ? -pgid : payload.Pid;
        if (!LinuxProcessControl.TrySendSignal(targetId, sigNum, out var killErrno))
        {
            if (killErrno == 3)
            {
                throw new HostBridgeException(404, "monitor_process_not_found", $"目标进程 {payload.Pid} 已退出");
            }

            if (killErrno is 1 or 13)
            {
                throw new HostBridgeException(403, "host_process_control_denied", $"权限不足, 无法向进程 {payload.Pid} 发送信号 {sigNum}");
            }

            throw new HostBridgeException(502, "host_command_failed", $"投递信号 {sigNum} 失败 (errno={killErrno})");
        }

        return new HostProcessControlResult(
            Ok: true,
            TargetPid: payload.Pid,
            TargetPgid: signalGroup ? pgid : payload.Pid,
            Action: normalizedAction,
            SignalNumber: sigNum,
            Message: signalGroup ? $"已向进程组 -{pgid} 投递信号 {sigNum}" : $"已向进程 {payload.Pid} 投递信号 {sigNum}");
    }

    /// <summary>
    /// 通过读取 /proc 检查目标 PID 是否命中核心系统或 MistyBerry 守护进程防误杀规则
    /// </summary>
    /// <param name="pid">目标进程号</param>
    /// <returns>受保护进程时返回 true</returns>
    private static bool IsProtectedTargetPid(int pid)
    {
        var procDir = $"/proc/{pid}";
        if (!Directory.Exists(procDir))
        {
            return false;
        }

        try
        {
            var comm = File.Exists(Path.Combine(procDir, "comm"))
                ? File.ReadAllText(Path.Combine(procDir, "comm")).Trim()
                : string.Empty;
            var cmdlineRaw = File.Exists(Path.Combine(procDir, "cmdline"))
                ? File.ReadAllBytes(Path.Combine(procDir, "cmdline"))
                : [];
            var hasCmdline = cmdlineRaw.Length > 0;
            var cmdline = hasCmdline
                ? System.Text.Encoding.UTF8.GetString(cmdlineRaw).Replace('\0', ' ').Trim()
                : string.Empty;
            var ppid = 0;
            var statPath = Path.Combine(procDir, "stat");
            if (File.Exists(statPath))
            {
                var stat = File.ReadAllText(statPath);
                var closeParen = stat.LastIndexOf(')');
                if (closeParen > 0 && closeParen + 2 < stat.Length)
                {
                    var rest = stat[(closeParen + 2)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (rest.Length >= 2)
                    {
                        _ = int.TryParse(rest[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out ppid);
                    }
                }
            }

            return HostResourceMonitor.IsProtectedProcess(pid, ppid, comm, hasCmdline, cmdline);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
