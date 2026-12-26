using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Harbor.HostBridge.Disks;
using Harbor.HostBridge.Firewall;
using Harbor.HostBridge.Ladder;
using Harbor.HostBridge.Tpm2;

namespace Harbor.HostBridge;

/// <summary>
/// 描述内核发往宿主机特权守护进程的单次 RPC 请求信封
/// </summary>
/// <param name="RequestId">调用方生成的请求追踪标识</param>
/// <param name="Operation">目标特权操作名称</param>
/// <param name="PayloadJson">可选源生成序列化后的参数 JSON 文本</param>
public sealed record HostRpcRequest(
    string RequestId,
    string Operation,
    string? PayloadJson = null);

/// <summary>
/// 描述宿主机特权守护进程返回的单次 RPC 响应信封
/// </summary>
/// <param name="RequestId">对应的请求追踪标识</param>
/// <param name="Ok">操作是否成功完成</param>
/// <param name="StatusCode">映射的 HTTP 语义状态码</param>
/// <param name="ErrorCode">失败时的稳定错误标识</param>
/// <param name="ErrorMessage">失败时的可读错误原因</param>
/// <param name="ResultJson">成功时可选源生成序列化后的结果 JSON 文本</param>
public sealed record HostRpcResponse(
    string RequestId,
    bool Ok,
    int StatusCode,
    string? ErrorCode = null,
    string? ErrorMessage = null,
    string? ResultJson = null);

/// <summary>
/// 描述宿主机特权守护进程的运行健康与身份状态快照
/// </summary>
/// <param name="Version">守护进程构建版本号</param>
/// <param name="Pid">守护进程操作系统 PID</param>
/// <param name="EffectiveUid">守护进程当前有效 Linux UID</param>
/// <param name="OsDescription">宿主机操作系统内核描述</param>
/// <param name="UptimeMs">守护进程自启动以来的运行毫秒数</param>
public sealed record HostAgentStatus(
    string Version,
    int Pid,
    uint EffectiveUid,
    string OsDescription,
    long UptimeMs);

/// <summary>
/// 表示通过 Linux SO_PEERCRED 读取的 Unix 域套接字对端进程凭据
/// </summary>
/// <param name="Pid">对端进程号</param>
/// <param name="Uid">对端有效用户标识</param>
/// <param name="Gid">对端有效组标识</param>
public readonly record struct UnixPeerCredentials(
    int Pid,
    uint Uid,
    uint Gid);

/// <summary>
/// 为宿主机桥接契约提供 Native AOT 零反射 JSON 序列化元数据上下文
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false)]
[JsonSerializable(typeof(HostMonitorSnapshotQuery))]
[JsonSerializable(typeof(HostResourceSnapshot))]
[JsonSerializable(typeof(HostCpuMetrics))]
[JsonSerializable(typeof(HostCpuCoreMetrics))]
[JsonSerializable(typeof(HostMemoryMetrics))]
[JsonSerializable(typeof(HostDiskMetrics))]
[JsonSerializable(typeof(HostDiskMountMetrics))]
[JsonSerializable(typeof(HostNetworkMetrics))]
[JsonSerializable(typeof(HostSensorMetrics))]
[JsonSerializable(typeof(HostTemperature))]
[JsonSerializable(typeof(HostGpuMetrics))]
[JsonSerializable(typeof(HostUserResourceSummary))]
[JsonSerializable(typeof(HostProcessSummary))]
[JsonSerializable(typeof(HostProcessDetail))]
[JsonSerializable(typeof(HostProcessDetailQuery))]
[JsonSerializable(typeof(HostProcessPriorityPayload))]
[JsonSerializable(typeof(HostProcessPriorityResult))]
[JsonSerializable(typeof(HostPtyStartPayload))]
[JsonSerializable(typeof(HostPtyHandshakeResponse))]
[JsonSerializable(typeof(HostFileOperationKind))]
[JsonSerializable(typeof(HostFileOperationRequest))]
[JsonSerializable(typeof(HostFileOperationResponse))]
[JsonSerializable(typeof(HostFilePlaceItem))]
[JsonSerializable(typeof(HostFileMountItem))]
[JsonSerializable(typeof(HostFilePlacesResult))]
[JsonSerializable(typeof(HostFileBreadcrumbItem))]
[JsonSerializable(typeof(HostFileEntryItem))]
[JsonSerializable(typeof(HostFileListResult))]
[JsonSerializable(typeof(HostFileTreeNodeItem))]
[JsonSerializable(typeof(HostFilePropertiesResult))]
[JsonSerializable(typeof(HostFileSizeResult))]
[JsonSerializable(typeof(HostFileTransferResult))]
[JsonSerializable(typeof(HostFileDeleteResult))]
[JsonSerializable(typeof(HostFileSetPermissionsResult))]
[JsonSerializable(typeof(HostFileContentResult))]
[JsonSerializable(typeof(HostFileWriteContentResult))]
[JsonSerializable(typeof(HostFileRangeResult))]
[JsonSerializable(typeof(HostFileWriteRangeResult))]
[JsonSerializable(typeof(HostAudioState))]
[JsonSerializable(typeof(HostAudioPayload))]
[JsonSerializable(typeof(HostWifiNetwork))]
[JsonSerializable(typeof(HostWifiState))]
[JsonSerializable(typeof(HostWifiRequest))]
[JsonSerializable(typeof(HostSocketInodeEntry))]
[JsonSerializable(typeof(HostSdkExecPayload))]
[JsonSerializable(typeof(HostSdkExecResult))]
[JsonSerializable(typeof(HostDockerProxyPayload))]
[JsonSerializable(typeof(HostDockerProxyResult))]
[JsonSerializable(typeof(HostProcessStreamStartPayload))]
[JsonSerializable(typeof(HostProcessStreamFrame))]
[JsonSerializable(typeof(LadderSettings))]
[JsonSerializable(typeof(LadderAppBinding))]
[JsonSerializable(typeof(LadderAppBinding[]))]
[JsonSerializable(typeof(LadderGroup))]
[JsonSerializable(typeof(LadderGroup[]))]
[JsonSerializable(typeof(LadderCondition))]
[JsonSerializable(typeof(LadderCondition[]))]
[JsonSerializable(typeof(LadderRule))]
[JsonSerializable(typeof(LadderRule[]))]
[JsonSerializable(typeof(LadderPolicy))]
[JsonSerializable(typeof(LadderNode))]
[JsonSerializable(typeof(LadderNode[]))]
[JsonSerializable(typeof(LadderApp))]
[JsonSerializable(typeof(LadderApp[]))]
[JsonSerializable(typeof(LadderConnection))]
[JsonSerializable(typeof(LadderConnection[]))]
[JsonSerializable(typeof(LadderRuntime))]
[JsonSerializable(typeof(LadderRequest))]
[JsonSerializable(typeof(LadderResult))]
[JsonSerializable(typeof(LadderRuleSet))]
[JsonSerializable(typeof(LadderRuleSet[]))]
[JsonSerializable(typeof(LadderDnsPolicy))]
[JsonSerializable(typeof(LadderDnsRule))]
[JsonSerializable(typeof(LadderDnsRule[]))]
[JsonSerializable(typeof(LadderProbe))]
[JsonSerializable(typeof(LadderStep))]
[JsonSerializable(typeof(LadderStep[]))]
[JsonSerializable(typeof(LadderTrace))]
[JsonSerializable(typeof(LadderTrace[]))]
[JsonSerializable(typeof(LadderEvaluation))]
[JsonSerializable(typeof(Dictionary<string, int>))]
[JsonSerializable(typeof(HostSocketInodeEntry[]))]
[JsonSerializable(typeof(HostRpcRequest))]
[JsonSerializable(typeof(HostRpcResponse))]
[JsonSerializable(typeof(HostAgentStatus))]
[JsonSerializable(typeof(HostOperationResult))]
[JsonSerializable(typeof(HostLinuxUserRecord))]
[JsonSerializable(typeof(HostLinuxUserRecord[]))]
[JsonSerializable(typeof(HostLinuxUsersQueryPayload))]
[JsonSerializable(typeof(CreateLinuxUserRequest))]
[JsonSerializable(typeof(UpdateLinuxUserRequest))]
[JsonSerializable(typeof(HostLinuxPasswordPayload))]
[JsonSerializable(typeof(HostLinuxLockPayload))]
[JsonSerializable(typeof(HostProcessSignalPayload))]
[JsonSerializable(typeof(HostServiceQueryPayload))]
[JsonSerializable(typeof(HostServiceEntry))]
[JsonSerializable(typeof(HostServiceEntry[]))]
[JsonSerializable(typeof(HostServiceDetailPayload))]
[JsonSerializable(typeof(HostServiceDetailEntry))]
[JsonSerializable(typeof(HostServiceLogsPayload))]
[JsonSerializable(typeof(HostServiceActionPayload))]
[JsonSerializable(typeof(HostActionResultPayload))]
[JsonSerializable(typeof(HostAptQueryPayload))]
[JsonSerializable(typeof(HostAptPackageEntry))]
[JsonSerializable(typeof(HostAptPackageEntry[]))]
[JsonSerializable(typeof(HostAptSourceEntry))]
[JsonSerializable(typeof(HostAptSourceEntry[]))]
[JsonSerializable(typeof(HostAptActionPayload))]
[JsonSerializable(typeof(HostAptDependencySpec))]
[JsonSerializable(typeof(HostAptDependencySpec[]))]
[JsonSerializable(typeof(HostAptDependencyStatus))]
[JsonSerializable(typeof(HostAptDependencyStatus[]))]
[JsonSerializable(typeof(HostAptSatisfyPayload))]
[JsonSerializable(typeof(HostJournalQueryPayload))]
[JsonSerializable(typeof(HostJournalEntry))]
[JsonSerializable(typeof(HostJournalEntry[]))]
[JsonSerializable(typeof(HostJournalVacuumPayload))]
[JsonSerializable(typeof(HostToolchainEntry))]
[JsonSerializable(typeof(HostToolchainEntry[]))]
[JsonSerializable(typeof(HostAgentWorkerCommand))]
[JsonSerializable(typeof(HostFirewallRulePayload))]
[JsonSerializable(typeof(HostFirewallRulePayload[]))]
[JsonSerializable(typeof(HostFirewallApplyPayload))]
[JsonSerializable(typeof(HostFirewallPendingPayload))]
[JsonSerializable(typeof(HostFirewallDaemonStatusPayload))]
[JsonSerializable(typeof(HostDiskSafetyState))]
[JsonSerializable(typeof(HostBlockDeviceIdentity))]
[JsonSerializable(typeof(HostDiskToolCapabilities))]
[JsonSerializable(typeof(HostDiskFreeRegion))]
[JsonSerializable(typeof(HostDiskFreeRegion[]))]
[JsonSerializable(typeof(HostDiskMountUsage))]
[JsonSerializable(typeof(HostDiskMountUsage[]))]
[JsonSerializable(typeof(HostManagedFstabEntry))]
[JsonSerializable(typeof(HostManagedFstabEntry[]))]
[JsonSerializable(typeof(HostBlockNodeSnapshot))]
[JsonSerializable(typeof(HostBlockNodeSnapshot[]))]
[JsonSerializable(typeof(HostMdRaidMemberSnapshot))]
[JsonSerializable(typeof(HostMdRaidMemberSnapshot[]))]
[JsonSerializable(typeof(HostMdRaidArraySnapshot))]
[JsonSerializable(typeof(HostMdRaidArraySnapshot[]))]
[JsonSerializable(typeof(HostLuksKeySlotSummary))]
[JsonSerializable(typeof(HostLuksKeySlotSummary[]))]
[JsonSerializable(typeof(HostLuksVolumeSnapshot))]
[JsonSerializable(typeof(HostLuksVolumeSnapshot[]))]
[JsonSerializable(typeof(HostStorageTopologySnapshot))]
[JsonSerializable(typeof(HostSmartAssessmentStatus))]
[JsonSerializable(typeof(HostSmartPowerPolicy))]
[JsonSerializable(typeof(HostSmartRawAttribute))]
[JsonSerializable(typeof(HostSmartRawAttribute[]))]
[JsonSerializable(typeof(HostSmartDeviceReport))]
[JsonSerializable(typeof(HostSmartDeviceReport[]))]
[JsonSerializable(typeof(IReadOnlyList<HostSmartDeviceReport>))]
[JsonSerializable(typeof(HostSmartReadRequest))]
[JsonSerializable(typeof(HostSmartSelfTestRequest))]
[JsonSerializable(typeof(HostDiskOperationKind))]
[JsonSerializable(typeof(HostDiskOperationState))]
[JsonSerializable(typeof(HostDiskMountOptionFlags))]
[JsonSerializable(typeof(HostDiskOperationPreviewRequest))]
[JsonSerializable(typeof(HostDiskOperationPreviewResult))]
[JsonSerializable(typeof(HostDiskOperationSubmitRequest))]
[JsonSerializable(typeof(HostDiskOperationJournalRecord))]
[JsonSerializable(typeof(HostDiskOperationExecutionResult))]
[JsonSerializable(typeof(HostDiskOperationExecutionResult[]))]
[JsonSerializable(typeof(IReadOnlyList<HostDiskOperationExecutionResult>))]
[JsonSerializable(typeof(HostLuksHeaderBackupRequest))]
[JsonSerializable(typeof(HostLuksHeaderBackupResult))]
[JsonSerializable(typeof(HostTpmStatusPayload))]
[JsonSerializable(typeof(HostTpmSealRequest))]
[JsonSerializable(typeof(HostTpmSealResult))]
[JsonSerializable(typeof(HostTpmUnsealRequest))]
[JsonSerializable(typeof(HostTpmUnsealResult))]
[JsonSerializable(typeof(HostFirewallRule))]
[JsonSerializable(typeof(HostFirewallRule[]))]
[JsonSerializable(typeof(IReadOnlyList<HostFirewallRule>))]
[JsonSerializable(typeof(HostFirewallChain))]
[JsonSerializable(typeof(HostFirewallChain[]))]
[JsonSerializable(typeof(IReadOnlyList<HostFirewallChain>))]
[JsonSerializable(typeof(HostFirewallTableSummary))]
[JsonSerializable(typeof(HostFirewallTableSummary[]))]
[JsonSerializable(typeof(IReadOnlyList<HostFirewallTableSummary>))]
[JsonSerializable(typeof(HostFirewallPendingRollback))]
[JsonSerializable(typeof(HostFirewallState))]
[JsonSerializable(typeof(HostFirewallRuleInput))]
[JsonSerializable(typeof(HostFirewallRuleInput[]))]
[JsonSerializable(typeof(IReadOnlyList<HostFirewallRuleInput>))]
[JsonSerializable(typeof(HostFirewallProtectionContext))]
[JsonSerializable(typeof(HostFirewallChangeSetRequest))]
[JsonSerializable(typeof(HostFirewallPreviewResult))]
[JsonSerializable(typeof(HostFirewallApplyResult))]
[JsonSerializable(typeof(HostFirewallRollbackActionResult))]
[JsonSerializable(typeof(HostFirewallConfirmPayload))]
[JsonSerializable(typeof(HostFirewallRollbackPayload))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(IReadOnlyDictionary<string, string>))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(IReadOnlyList<string>))]
[JsonSerializable(typeof(int[]))]
[JsonSerializable(typeof(IReadOnlyList<int>))]
[JsonSerializable(typeof(long[]))]
[JsonSerializable(typeof(IReadOnlyList<long>))]
public sealed partial class HostBridgeJsonContext : JsonSerializerContext
{
    /// <summary>
    /// 从源生成 JSON 上下文解析已登记契约的强类型元数据
    /// </summary>
    /// <typeparam name="T">目标契约类型</typeparam>
    /// <returns>零反射 JSON 类型元数据</returns>
    public static JsonTypeInfo<T> GetRequiredTypeInfo<T>()
    {
        if (Default.GetTypeInfo(typeof(T)) is JsonTypeInfo<T> typed)
        {
            return typed;
        }

        throw new InvalidOperationException($"Type '{typeof(T).FullName}' is not registered in {nameof(HostBridgeJsonContext)}");
    }
}
