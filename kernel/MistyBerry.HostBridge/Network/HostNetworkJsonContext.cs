using System.Text.Json.Serialization;
using MistyBerry.HostBridge.Network;

namespace MistyBerry.HostBridge;

/// <summary>
/// 为宿主机网卡管理, 持久化配置回滚与 WireGuard 组网契约注册 Native AOT 零反射 JSON 序列化元数据
/// </summary>
[JsonSerializable(typeof(HostNetSnapshotQuery))]
[JsonSerializable(typeof(HostWireGuardPeerRuntimeSnapshot))]
[JsonSerializable(typeof(HostWireGuardPeerRuntimeSnapshot[]))]
[JsonSerializable(typeof(IReadOnlyList<HostWireGuardPeerRuntimeSnapshot>))]
[JsonSerializable(typeof(HostWireGuardRuntimeSnapshot))]
[JsonSerializable(typeof(HostNetInterfaceSnapshot))]
[JsonSerializable(typeof(HostNetInterfaceSnapshot[]))]
[JsonSerializable(typeof(IReadOnlyList<HostNetInterfaceSnapshot>))]
[JsonSerializable(typeof(HostNetRouteEntry))]
[JsonSerializable(typeof(HostNetRouteEntry[]))]
[JsonSerializable(typeof(IReadOnlyList<HostNetRouteEntry>))]
[JsonSerializable(typeof(HostNetPendingRollback))]
[JsonSerializable(typeof(HostNetSnapshot))]
[JsonSerializable(typeof(HostNetNicApplyRequest))]
[JsonSerializable(typeof(HostNetApplyResult))]
[JsonSerializable(typeof(HostNetRollbackTokenPayload))]
[JsonSerializable(typeof(HostWireGuardKeygenRequest))]
[JsonSerializable(typeof(HostWireGuardKeyPair))]
[JsonSerializable(typeof(HostWireGuardPeerSpec))]
[JsonSerializable(typeof(HostWireGuardPeerSpec[]))]
[JsonSerializable(typeof(IReadOnlyList<HostWireGuardPeerSpec>))]
[JsonSerializable(typeof(HostWireGuardApplyRequest))]
[JsonSerializable(typeof(HostWireGuardApplyRequest[]))]
[JsonSerializable(typeof(IReadOnlyList<HostWireGuardApplyRequest>))]
[JsonSerializable(typeof(HostWireGuardDownRequest))]
[JsonSerializable(typeof(HostNetDiagnoseRequest))]
[JsonSerializable(typeof(HostNetDiagnoseResult))]
public sealed partial class HostBridgeJsonContext
{
}
