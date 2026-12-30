export type InterfaceKind =
  | "physical"
  | "wireguard"
  | "bridge"
  | "tun"
  | "vlan"
  | "veth"
  | "loopback"
  | "virtual"
  | (string & {});

export type PersistenceBackend =
  | "network-manager"
  | "systemd-networkd"
  | "netplan"
  | "ifupdown"
  | "unmanaged"
  | (string & {});

export type Ipv4ConfigMode = "dhcp" | "static" | "unknown" | (string & {});
export type Ipv6ConfigMode = "auto" | "static" | "disabled" | "unknown" | (string & {});
export type WireGuardMode = "hub" | "site-to-site" | "client";
export type DiagnoseMode = "ping" | "tcp";
export type NetworkNavTab = "interfaces" | "wireguard" | "routing";

export interface NetworkCallerInfo {
  username: string;
  isAdmin: boolean;
  sudoActive: boolean;
}

export interface PendingRollback {
  rollbackToken?: string | null;
  reason?: string | null;
  expiresAtUnixMs: number;
  remainingSeconds: number;
}

export interface HostWireGuardRuntimePeer {
  publicKey: string;
  hasPresharedKey: boolean;
  endpoint?: string | null;
  allowedIps: string[];
  latestHandshakeUnixSec: number;
  rxBytes: number;
  txBytes: number;
  persistentKeepaliveSec?: number | null;
}

export interface HostWireGuardRuntimeSnapshot {
  publicKey: string;
  listenPort?: number | null;
  fwMark?: string | number | null;
  peers: HostWireGuardRuntimePeer[];
}

export interface HostInterfaceSnapshot {
  name: string;
  kind: InterfaceKind;
  operState: string;
  isUp: boolean;
  carrier: boolean;
  macAddress?: string | null;
  mtu: number;
  speedMbps?: number | null;
  ipv4Addresses: string[];
  ipv6Addresses: string[];
  gatewayIpv4?: string | null;
  gatewayIpv6?: string | null;
  dnsServers: string[];
  rxBytes: number;
  txBytes: number;
  rxPackets: number;
  txPackets: number;
  rxErrors: number;
  txErrors: number;
  rxDropped: number;
  txDropped: number;
  persistenceBackend: PersistenceBackend;
  ipv4Mode: Ipv4ConfigMode;
  ipv6Mode?: Ipv6ConfigMode | null;
  isManagementInterface: boolean;
  wireGuard?: HostWireGuardRuntimeSnapshot | null;
}

export interface WireGuardPeer {
  id: string;
  name: string;
  publicKey: string;
  hasPresharedKey: boolean;
  hasClientPrivateKey: boolean;
  assignedIp?: string | null;
  allowedIps: string[];
  endpoint?: string | null;
  persistentKeepaliveSec?: number | null;
  enabled: boolean;
  latestHandshakeUnixSec: number;
  rxBytes: number;
  txBytes: number;
  isOnline: boolean;
}

export interface WireGuardProfile {
  id: string;
  interfaceName: string;
  displayName: string;
  mode: WireGuardMode;
  enabled: boolean;
  isUp: boolean;
  listenPort?: number | null;
  addresses: string[];
  clientPoolCidr?: string | null;
  mtu?: number | null;
  dnsServers: string[];
  publicEndpoint?: string | null;
  enableNatMasquerade: boolean;
  natOutInterface?: string | null;
  allowLanForwarding: boolean;
  tableMode?: string | null;
  customTable?: string | number | null;
  publicKey: string;
  rxBytes: number;
  txBytes: number;
  peers: WireGuardPeer[];
  version: number;
  updatedAtMs: number;
}

export interface HostRouteEntry {
  destination: string;
  gateway?: string | null;
  interfaceName: string;
  protocol?: string | null;
  metric?: number | null;
  scope?: string | null;
  table?: string | null;
  isIpv6: boolean;
}

export interface NetworkOverview {
  hostAgentConnected: boolean;
  caller: NetworkCallerInfo;
  primaryPersistenceBackend: PersistenceBackend;
  managementInterfaces: string[];
  pendingRollback: PendingRollback | null;
  interfaces: HostInterfaceSnapshot[];
  wireGuardProfiles: WireGuardProfile[];
  routes: HostRouteEntry[];
  dnsServers: string[];
  sampledAtMs: number;
}

export interface NicApplyInput {
  isUp: boolean;
  mtu: number;
  ipv4Mode: "dhcp" | "static";
  staticIpv4Cidrs: string[];
  gatewayIpv4: string | null;
  ipv6Mode: "auto" | "static" | "disabled";
  staticIpv6Cidrs: string[];
  gatewayIpv6: string | null;
  dnsServers: string[];
  requireConfirm: boolean;
}

export interface WireGuardInterfaceInput {
  interfaceName: string;
  displayName: string;
  mode: WireGuardMode;
  enabled: boolean;
  privateKey?: string | null;
  listenPort?: number | null;
  addresses: string[];
  clientPoolCidr?: string | null;
  mtu?: number | null;
  dnsServers: string[];
  publicEndpoint?: string | null;
  enableNatMasquerade: boolean;
  natOutInterface?: string | null;
  allowLanForwarding: boolean;
  tableMode?: string | null;
  customTable?: string | null;
  requireConfirm?: boolean;
  version?: number;
}

export interface WireGuardImportInput {
  interfaceName: string;
  displayName: string;
  configText: string;
  enabled: boolean;
}

export interface WireGuardImportResponse {
  overview: NetworkOverview;
  warnings: string[];
}

export interface WireGuardPeerInput {
  name: string;
  autoGenerateKeys?: boolean;
  publicKey?: string | null;
  presharedKey?: string | null;
  generatePresharedKey?: boolean;
  clearPresharedKey?: boolean;
  assignedIp?: string | null;
  allowedIps: string[];
  endpoint?: string | null;
  persistentKeepaliveSec?: number | null;
  enabled: boolean;
}

export interface WireGuardPeerCreateResponse {
  overview: NetworkOverview;
  peerId: string;
  clientConfigText?: string | null;
  fileName?: string | null;
}

export interface WireGuardClientConfigResponse {
  fileName: string;
  configText: string;
  canRenderQr: boolean;
}

export interface DiagnoseInput {
  mode: DiagnoseMode;
  target: string;
  port?: number | null;
  interfaceName?: string | null;
  timeoutSeconds?: number;
}

export interface DiagnoseResponse {
  ok: boolean;
  summary: string;
  output: string;
  latencyMs?: number | null;
}

export interface RollbackCountdownState {
  open: boolean;
  rollbackToken: string | null;
  reason: string | null;
  expiresAtMs: number;
  remainingSeconds: number;
  totalSeconds: number;
  expired: boolean;
}
