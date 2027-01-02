using System.Text.Json.Serialization;
using MistyBerry.HostBridge.Network;

namespace MistyBerry.Kernel.Contracts;

/// <summary>
/// 描述受保护系统软件包在开机或守护进程启动时向内核请求幂等对账恢复 WireGuard 虚拟网卡的载荷
/// </summary>
/// <param name="UpInterfaces">重启前处于启用状态, 需强制以无确认模式幂等拉起的 WireGuard 接口配置数组</param>
/// <param name="DownInterfaceNames">重启前处于停用状态, 需确保清理拆除策略路由与虚拟接口的名称数组</param>
public sealed record HostWireGuardReconcileRequest(
    HostWireGuardApplyRequest[]? UpInterfaces = null,
    string[]? DownInterfaceNames = null);

/// <summary>
/// 描述内核完成开机或守护进程重启 WireGuard 状态对账恢复后的响应载荷
/// </summary>
/// <param name="AppliedCount">本次幂等拉起或热同步的 WireGuard 接口数量</param>
/// <param name="RemovedCount">本次幂等清理确认下线的 WireGuard 接口数量</param>
/// <param name="Snapshot">对账恢复完成后的宿主机完整网络快照</param>
public sealed record HostWireGuardReconcileResponse(
    int AppliedCount,
    int RemovedCount,
    HostNetSnapshot Snapshot);

/// <summary>
/// 为 MistyBerry.Kernel 主 JSON 上下文补充注册宿主机网卡管理与 WireGuard SDK 网关契约的零反射元数据
/// </summary>
[JsonSerializable(typeof(HostWireGuardReconcileRequest))]
[JsonSerializable(typeof(HostWireGuardReconcileResponse))]
[JsonSerializable(typeof(HostNetSnapshotQuery))]
[JsonSerializable(typeof(HostWireGuardPeerRuntimeSnapshot))]
[JsonSerializable(typeof(HostWireGuardPeerRuntimeSnapshot[]))]
[JsonSerializable(typeof(HostWireGuardRuntimeSnapshot))]
[JsonSerializable(typeof(HostNetInterfaceSnapshot))]
[JsonSerializable(typeof(HostNetInterfaceSnapshot[]))]
[JsonSerializable(typeof(HostNetRouteEntry))]
[JsonSerializable(typeof(HostNetRouteEntry[]))]
[JsonSerializable(typeof(HostNetPendingRollback))]
[JsonSerializable(typeof(HostNetSnapshot))]
[JsonSerializable(typeof(HostNetNicApplyRequest))]
[JsonSerializable(typeof(HostNetApplyResult))]
[JsonSerializable(typeof(HostNetRollbackTokenPayload))]
[JsonSerializable(typeof(HostWireGuardKeygenRequest))]
[JsonSerializable(typeof(HostWireGuardKeyPair))]
[JsonSerializable(typeof(HostWireGuardPeerSpec))]
[JsonSerializable(typeof(HostWireGuardPeerSpec[]))]
[JsonSerializable(typeof(HostWireGuardApplyRequest))]
[JsonSerializable(typeof(HostWireGuardApplyRequest[]))]
[JsonSerializable(typeof(HostWireGuardDownRequest))]
[JsonSerializable(typeof(HostNetDiagnoseRequest))]
[JsonSerializable(typeof(HostNetDiagnoseResult))]
public sealed partial class KernelJsonContext
{
}

/// <summary>
/// 为内核 SDK 套接字 /sdk/v1/host/net/* 网关提供忽略空值与大小写不敏感反序列化的零反射 JSON 上下文
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false)]
[JsonSerializable(typeof(HostWireGuardReconcileRequest))]
[JsonSerializable(typeof(HostWireGuardReconcileResponse))]
[JsonSerializable(typeof(HostNetSnapshotQuery))]
[JsonSerializable(typeof(HostWireGuardPeerRuntimeSnapshot))]
[JsonSerializable(typeof(HostWireGuardPeerRuntimeSnapshot[]))]
[JsonSerializable(typeof(HostWireGuardRuntimeSnapshot))]
[JsonSerializable(typeof(HostNetInterfaceSnapshot))]
[JsonSerializable(typeof(HostNetInterfaceSnapshot[]))]
[JsonSerializable(typeof(HostNetRouteEntry))]
[JsonSerializable(typeof(HostNetRouteEntry[]))]
[JsonSerializable(typeof(HostNetPendingRollback))]
[JsonSerializable(typeof(HostNetSnapshot))]
[JsonSerializable(typeof(HostNetNicApplyRequest))]
[JsonSerializable(typeof(HostNetApplyResult))]
[JsonSerializable(typeof(HostNetRollbackTokenPayload))]
[JsonSerializable(typeof(HostWireGuardKeygenRequest))]
[JsonSerializable(typeof(HostWireGuardKeyPair))]
[JsonSerializable(typeof(HostWireGuardPeerSpec))]
[JsonSerializable(typeof(HostWireGuardPeerSpec[]))]
[JsonSerializable(typeof(HostWireGuardApplyRequest))]
[JsonSerializable(typeof(HostWireGuardApplyRequest[]))]
[JsonSerializable(typeof(HostWireGuardDownRequest))]
[JsonSerializable(typeof(HostNetDiagnoseRequest))]
[JsonSerializable(typeof(HostNetDiagnoseResult))]
internal sealed partial class HostNetworkSdkJsonContext : JsonSerializerContext;
