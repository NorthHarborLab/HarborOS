import {
  createTranslator,
  type DesktopEnumDictionaries,
  type DesktopEnumDictionary,
  type DesktopLocaleCode,
} from "@mistyberry/desktop-sdk";
import type { InterfaceKind, PersistenceBackend, WireGuardMode } from "./types";

export const NETWORK_DICTIONARY = {
  navAriaLabel: {
    "zh-CN": "网卡管理导航",
    "en-US": "Network management navigation",
  },
  navInterfaces: {
    "zh-CN": "物理与系统网卡",
    "en-US": "Network Interfaces",
  },
  navWireGuard: {
    "zh-CN": "WireGuard 组网",
    "en-US": "WireGuard VPN",
  },
  navRouting: {
    "zh-CN": "路由表与连通诊断",
    "en-US": "Routing & Diagnostics",
  },
  loadingNetwork: {
    "zh-CN": "正在读取宿主机网络与 WireGuard 状态…",
    "en-US": "Loading host network & WireGuard status…",
  },
  loadFailedTitle: {
    "zh-CN": "无法读取宿主机网络状态",
    "en-US": "Unable to load host network status",
  },
  retry: {
    "zh-CN": "重试",
    "en-US": "Retry",
  },
  refresh: {
    "zh-CN": "刷新",
    "en-US": "Refresh",
  },
  save: {
    "zh-CN": "保存并应用",
    "en-US": "Save & Apply",
  },
  saving: {
    "zh-CN": "应用中…",
    "en-US": "Applying…",
  },
  cancel: {
    "zh-CN": "取消",
    "en-US": "Cancel",
  },
  close: {
    "zh-CN": "关闭",
    "en-US": "Close",
  },
  edit: {
    "zh-CN": "编辑",
    "en-US": "Edit",
  },
  delete: {
    "zh-CN": "删除",
    "en-US": "Delete",
  },
  copy: {
    "zh-CN": "复制",
    "en-US": "Copy",
  },
  copied: {
    "zh-CN": "已复制",
    "en-US": "Copied",
  },
  copyFailedManualHint: {
    "zh-CN": "当前浏览器限制自动写入剪贴板，请直接选中文本框内容手动复制",
    "en-US": "Clipboard access is restricted; please select and copy the text manually",
  },
  hostAgentConnected: {
    "zh-CN": "宿主代理在线",
    "en-US": "Host Agent Online",
  },
  hostAgentOffline: {
    "zh-CN": "宿主代理离线",
    "en-US": "Host Agent Offline",
  },
  readOnlyAdminHint: {
    "zh-CN": "只读视图（仅管理员提权后可修改）",
    "en-US": "Read-only (Admin Sudo required to edit)",
  },
  summaryPhysicalNics: {
    "zh-CN": "物理网卡 {count}",
    "en-US": "Physical NICs {count}",
  },
  summaryActiveWg: {
    "zh-CN": "活跃隧道 {active}/{total}",
    "en-US": "Active WG {active}/{total}",
  },
  summaryPersistence: {
    "zh-CN": "持久化：{backend}",
    "en-US": "Persistence: {backend}",
  },
  sudoElevatedCountdown: {
    "zh-CN": "已提权 {time}（退出）",
    "en-US": "Sudo {time} (Revoke)",
  },
  sudoElevateBtn: {
    "zh-CN": "Sudo 提权",
    "en-US": "Elevate Sudo",
  },
  sudoReasonManual: {
    "zh-CN": "提权以管理宿主机持久化网卡配置与 WireGuard 隧道",
    "en-US": "Elevate Sudo to manage host network persistence and WireGuard tunnels",
  },
  sudoReasonApplyNic: {
    "zh-CN": "修改物理网卡 {name} 的持久化网络配置",
    "en-US": "Apply persistent network configuration to NIC {name}",
  },
  sudoReasonWgMutate: {
    "zh-CN": "变更宿主机 WireGuard 虚拟组网配置",
    "en-US": "Modify host WireGuard virtual network configuration",
  },
  sudoReasonWgClientConfig: {
    "zh-CN": "导出 WireGuard 客户端接入配置与密钥二维码",
    "en-US": "Export WireGuard client configuration and QR code",
  },
  sudoReasonRollback: {
    "zh-CN": "确认或回滚宿主机防失联网络配置",
    "en-US": "Confirm or revert host anti-lockout network configuration",
  },
  sudoElevatedToast: {
    "zh-CN": "Sudo 短时提权已激活",
    "en-US": "Short-lived Sudo elevation activated",
  },
  sudoRevokedToast: {
    "zh-CN": "已主动退出 Sudo 提权状态",
    "en-US": "Sudo elevation revoked",
  },

  // Persistence backends
  backendNetworkManager: {
    "zh-CN": "NetworkManager",
    "en-US": "NetworkManager",
  },
  backendSystemdNetworkd: {
    "zh-CN": "systemd-networkd",
    "en-US": "systemd-networkd",
  },
  backendNetplan: {
    "zh-CN": "netplan",
    "en-US": "netplan",
  },
  backendIfupdown: {
    "zh-CN": "ifupdown",
    "en-US": "ifupdown",
  },
  backendUnmanaged: {
    "zh-CN": "未托管",
    "en-US": "Unmanaged",
  },

  // Interface kinds & states
  kindPhysical: {
    "zh-CN": "物理网卡",
    "en-US": "Physical",
  },
  kindWireguard: {
    "zh-CN": "WireGuard",
    "en-US": "WireGuard",
  },
  kindBridge: {
    "zh-CN": "网桥 Bridge",
    "en-US": "Bridge",
  },
  kindTun: {
    "zh-CN": "TUN/TAP",
    "en-US": "TUN/TAP",
  },
  kindVlan: {
    "zh-CN": "VLAN 子接口",
    "en-US": "VLAN",
  },
  kindVeth: {
    "zh-CN": "容器瞬态 veth",
    "en-US": "Container veth",
  },
  kindLoopback: {
    "zh-CN": "回环接口",
    "en-US": "Loopback",
  },
  kindVirtual: {
    "zh-CN": "虚拟接口",
    "en-US": "Virtual",
  },
  stateUp: {
    "zh-CN": "UP 已启用",
    "en-US": "UP",
  },
  stateDown: {
    "zh-CN": "DOWN 已停用",
    "en-US": "DOWN",
  },
  carrierConnected: {
    "zh-CN": "物理载波已连接",
    "en-US": "Carrier Linked",
  },
  carrierDisconnected: {
    "zh-CN": "无载波信号",
    "en-US": "No Carrier",
  },
  mgmtProtectedBadge: {
    "zh-CN": "管理网卡保护",
    "en-US": "Mgmt Protected",
  },
  mgmtProtectedDesc: {
    "zh-CN": "当前网卡承载管理访问端口，受防自锁死预检与 30 秒超时自动回滚保护",
    "en-US":
      "Carries active management traffic; protected by anti-lockout precheck & 30s auto-rollback",
  },

  // Interfaces workspace
  searchInterfacesPlaceholder: {
    "zh-CN": "搜索网卡名、IP、MAC、网关…",
    "en-US": "Search interface, IP, MAC, gateway…",
  },
  showTransientVethLabel: {
    "zh-CN": "显示容器/瞬态接口 (veth*)",
    "en-US": "Show container/veth* interfaces",
  },
  emptyInterfacesTitle: {
    "zh-CN": "没有匹配的网卡接口",
    "en-US": "No matching network interfaces",
  },
  selectInterfacePrompt: {
    "zh-CN": "在左侧选择一张网卡以查看实时链路指标与持久化配置",
    "en-US": "Select a network interface on the left to inspect link metrics and persistence",
  },
  configureNicBtn: {
    "zh-CN": "配置物理网卡",
    "en-US": "Configure NIC",
  },
  jumpToWgTabBtn: {
    "zh-CN": "在 WireGuard 组网中管理",
    "en-US": "Manage in WireGuard VPN",
  },
  sectionLinkHardware: {
    "zh-CN": "链路与硬件属性",
    "en-US": "Link & Hardware",
  },
  sectionIpAddressing: {
    "zh-CN": "IP 地址、网关与 DNS",
    "en-US": "IP Addressing, Gateway & DNS",
  },
  sectionTrafficCounters: {
    "zh-CN": "累计流量与丢包统计",
    "en-US": "Traffic & Packet Counters",
  },
  fieldOperState: {
    "zh-CN": "运行状态",
    "en-US": "Operational State",
  },
  fieldMacAddress: {
    "zh-CN": "MAC 地址",
    "en-US": "MAC Address",
  },
  fieldMtu: {
    "zh-CN": "MTU 字节",
    "en-US": "MTU",
  },
  fieldLinkSpeed: {
    "zh-CN": "协商速率",
    "en-US": "Negotiated Speed",
  },
  speedMbpsValue: {
    "zh-CN": "{speed} Mbps",
    "en-US": "{speed} Mbps",
  },
  fieldPersistenceBackend: {
    "zh-CN": "持久化后端",
    "en-US": "Persistence Backend",
  },
  fieldIpv4Mode: {
    "zh-CN": "IPv4 模式",
    "en-US": "IPv4 Mode",
  },
  fieldIpv4Cidrs: {
    "zh-CN": "IPv4 CIDR 地址",
    "en-US": "IPv4 CIDR Addresses",
  },
  fieldGatewayIpv4: {
    "zh-CN": "IPv4 默认网关",
    "en-US": "IPv4 Default Gateway",
  },
  fieldIpv6Cidrs: {
    "zh-CN": "IPv6 CIDR 地址",
    "en-US": "IPv6 CIDR Addresses",
  },
  fieldGatewayIpv6: {
    "zh-CN": "IPv6 默认网关",
    "en-US": "IPv6 Default Gateway",
  },
  fieldDnsServers: {
    "zh-CN": "DNS 服务器",
    "en-US": "DNS Servers",
  },
  fieldRxTraffic: {
    "zh-CN": "累计接收 (RX)",
    "en-US": "Received (RX)",
  },
  fieldTxTraffic: {
    "zh-CN": "累计发送 (TX)",
    "en-US": "Transmitted (TX)",
  },
  fieldRxHealth: {
    "zh-CN": "接收丢包 / 错误",
    "en-US": "RX Dropped / Errors",
  },
  fieldTxHealth: {
    "zh-CN": "发送丢包 / 错误",
    "en-US": "TX Dropped / Errors",
  },
  packetsUnit: {
    "zh-CN": "{count} 包",
    "en-US": "{count} pkts",
  },
  droppedErrorsValue: {
    "zh-CN": "丢包 {dropped} · 错误 {errors}",
    "en-US": "Dropped {dropped} · Errors {errors}",
  },
  modeDhcp: {
    "zh-CN": "DHCP 动态获取",
    "en-US": "DHCP Dynamic",
  },
  modeStatic: {
    "zh-CN": "静态 IP (Static)",
    "en-US": "Static IP",
  },
  modeUnknown: {
    "zh-CN": "未显式指定",
    "en-US": "Auto / Unspecified",
  },
  ipv6ModeAuto: {
    "zh-CN": "SLAAC / DHCPv6 自动",
    "en-US": "SLAAC / DHCPv6 Auto",
  },
  ipv6ModeStatic: {
    "zh-CN": "静态 IPv6",
    "en-US": "Static IPv6",
  },
  ipv6ModeDisabled: {
    "zh-CN": "禁用 IPv6",
    "en-US": "Disable IPv6",
  },

  // NIC Configuration Modal
  nicModalTitle: {
    "zh-CN": "配置物理网卡 — {name}",
    "en-US": "Configure Physical NIC — {name}",
  },
  nicLinkSwitchLabel: {
    "zh-CN": "启用物理网卡链路",
    "en-US": "Enable NIC Link",
  },
  nicSoleMgmtDisableHint: {
    "zh-CN": "该网卡为当前唯一承载管理连接的物理网卡，防自锁死机制禁止将其直接停用。",
    "en-US": "This is the sole management NIC; anti-lockout protection blocks disabling its link.",
  },
  nicIpv4CidrsLabel: {
    "zh-CN": "静态 IPv4 CIDR 列表（每行或逗号分隔多个，如 192.168.1.10/24）",
    "en-US": "Static IPv4 CIDRs (comma or newline separated, e.g. 192.168.1.10/24)",
  },
  nicIpv6CidrsLabel: {
    "zh-CN": "静态 IPv6 CIDR 列表（如 2001:db8::10/64）",
    "en-US": "Static IPv6 CIDRs (e.g. 2001:db8::10/64)",
  },
  nicDnsLabel: {
    "zh-CN": "DNS 服务器列表（逗号或换行分隔，如 223.5.5.5, 1.1.1.1）",
    "en-US": "DNS Servers (comma or newline separated, e.g. 1.1.1.1, 8.8.8.8)",
  },
  nicRollbackNotice: {
    "zh-CN":
      "保存后将同步写入宿主机持久化网络配置（{backend}）并立即应用。应用后将开启 30 秒防失联确认保护：若 30 秒内未收到确认，HostAgent 将自动回滚原配置文件与运行时路由。",
    "en-US":
      "Changes will be written to the host persistence backend ({backend}) and applied immediately with a 30-second anti-lockout confirmation timer. Unconfirmed changes revert automatically.",
  },
  nicAppliedToast: {
    "zh-CN": "网卡 {name} 配置已下发，请在 30 秒内确认保留",
    "en-US": "NIC {name} configuration applied; please confirm within 30 seconds",
  },
  nicAppliedConfirmedToast: {
    "zh-CN": "网卡 {name} 配置已持久化生效",
    "en-US": "NIC {name} configuration saved and applied",
  },

  // 30-second Rollback Countdown Modal
  rollbackModalTitle: {
    "zh-CN": "30 秒防失联确认保护中",
    "en-US": "30-Second Anti-Lockout Confirmation",
  },
  rollbackRemainingBadge: {
    "zh-CN": "剩余 {seconds} 秒",
    "en-US": "{seconds}s left",
  },
  rollbackLeadText: {
    "zh-CN":
      "网络变更已临时生效。若您当前仍能正常看到此窗口，请在 {seconds} 秒内点击「确认保留当前网络配置」；超时未确认将自动回滚恢复原网络配置。",
    "en-US":
      "Network changes are temporarily active. Verify connectivity and confirm within {seconds} seconds, or the host will automatically roll back to the previous configuration.",
  },
  rollbackProgressAria: {
    "zh-CN": "防失联自动回滚剩余时间",
    "en-US": "Time remaining before automatic network rollback",
  },
  rollbackReasonLabel: {
    "zh-CN": "待确认变更：{reason}",
    "en-US": "Pending change: {reason}",
  },
  rollbackExpiredHint: {
    "zh-CN": "倒计时已结束，宿主代理正在自动恢复变更前的持久化配置与运行时链路快照…",
    "en-US": "Timer expired. Host Agent is automatically restoring the previous network snapshot…",
  },
  rollbackRevertNowBtn: {
    "zh-CN": "立即回滚恢复",
    "en-US": "Revert Immediately",
  },
  rollbackConfirmKeepBtn: {
    "zh-CN": "确认保留当前网络配置",
    "en-US": "Confirm & Keep Configuration",
  },
  rollbackConfirmedToast: {
    "zh-CN": "已确认保留当前网络配置，临时回滚备份已清理",
    "en-US": "Network configuration confirmed and retained",
  },
  rollbackRevertedToast: {
    "zh-CN": "已回滚并恢复变更前的网络配置",
    "en-US": "Reverted to the previous network configuration",
  },
  rollbackTimeoutToast: {
    "zh-CN": "30 秒确认超时，正在自动恢复原网络配置",
    "en-US": "30s confirmation timed out; automatically restoring previous network state",
  },

  // WireGuard Workspace
  wgCreateInterfaceBtn: {
    "zh-CN": "新建虚拟网卡",
    "en-US": "New WG Interface",
  },
  wgImportConfBtn: {
    "zh-CN": "导入 .conf",
    "en-US": "Import .conf",
  },
  wgModeHub: {
    "zh-CN": "Hub 接入网关",
    "en-US": "Hub Gateway",
  },
  wgModeSiteToSite: {
    "zh-CN": "异地组网",
    "en-US": "Site-to-Site",
  },
  wgModeClient: {
    "zh-CN": "客户端导入",
    "en-US": "Client Tunnel",
  },
  wgModeHubDesc: {
    "zh-CN": "作为中心接入网关，为办公电脑、手机或无公网节点自动分配内网地址池并生成扫码配置",
    "en-US": "Act as central VPN hub with automatic IPAM pool and QR code client provisioning",
  },
  wgModeSiteToSiteDesc: {
    "zh-CN": "连接两个或多个机房/家庭局域网子网，实现点对点跨网段双向互通",
    "en-US": "Interconnect multiple remote LAN subnets with bidirectional site-to-site routing",
  },
  wgModeClientDesc: {
    "zh-CN": "作为客户端接入远端商业 VPN 或上级 WireGuard 网关节点",
    "en-US": "Connect this host as a client to an upstream WireGuard gateway",
  },
  wgEmptyTitle: {
    "zh-CN": "尚未创建任何 WireGuard 虚拟组网接口",
    "en-US": "No WireGuard interfaces configured yet",
  },
  wgEmptyDesc: {
    "zh-CN": "支持一键搭建 Hub 远程办公接入网关、跨机房异地组网或导入标准 WireGuard .conf 配置。",
    "en-US":
      "Create a Hub access gateway, site-to-site mesh link, or import a standard .conf file.",
  },
  wgSelectPrompt: {
    "zh-CN": "在左侧选择一个 WireGuard 虚拟网卡以管理公钥、NAT 转发及对端（Peers）",
    "en-US": "Select a WireGuard interface on the left to manage keys, NAT, and Peers",
  },
  wgPeersCountBadge: {
    "zh-CN": "在线 {online} / 共 {total} 节点",
    "en-US": "{online} / {total} peers online",
  },
  wgRebootPersistHint: {
    "zh-CN": "宿主机重启后自动恢复此状态",
    "en-US": "State automatically restored on host reboot",
  },
  wgToggleOn: {
    "zh-CN": "已启动",
    "en-US": "Active",
  },
  wgToggleOff: {
    "zh-CN": "已停止",
    "en-US": "Stopped",
  },
  wgToggledOnToast: {
    "zh-CN": "WireGuard 接口 {name} 已启动并持久化激活状态",
    "en-US": "WireGuard interface {name} started (persisted across reboots)",
  },
  wgToggledOffToast: {
    "zh-CN": "WireGuard 接口 {name} 已停止",
    "en-US": "WireGuard interface {name} stopped",
  },
  wgPublicKeyLabel: {
    "zh-CN": "本机接口公钥",
    "en-US": "Interface Public Key",
  },
  wgCopyPublicKey: {
    "zh-CN": "复制公钥",
    "en-US": "Copy Key",
  },
  wgListenPortLabel: {
    "zh-CN": "监听 UDP 端口",
    "en-US": "UDP Listen Port",
  },
  wgPortRandom: {
    "zh-CN": "自动临时端口",
    "en-US": "Ephemeral",
  },
  wgOpenFirewallIntentBtn: {
    "zh-CN": "去 MistyBerry FW 放行 UDP {port}",
    "en-US": "Allow UDP {port} in MistyBerry FW",
  },
  wgAddressesLabel: {
    "zh-CN": "隧道内网地址",
    "en-US": "Tunnel Addresses",
  },
  wgClientPoolLabel: {
    "zh-CN": "客户端地址池",
    "en-US": "Client IP Pool",
  },
  wgPublicEndpointLabel: {
    "zh-CN": "公网接入地址",
    "en-US": "Public Endpoint",
  },
  wgNatEnabledBadge: {
    "zh-CN": "NAT 内网穿透已开启",
    "en-US": "NAT Masquerade On",
  },
  wgNatDisabledBadge: {
    "zh-CN": "NAT 未开启",
    "en-US": "NAT Off",
  },
  wgLanForwardBadge: {
    "zh-CN": "允许访问宿主机局域网",
    "en-US": "LAN Forwarding On",
  },
  wgPeersSectionTitle: {
    "zh-CN": "对端节点管理 (Peers)",
    "en-US": "Peers",
  },
  wgAddPeerBtn: {
    "zh-CN": "新增对端节点",
    "en-US": "Add Peer",
  },
  wgEmptyPeersTitle: {
    "zh-CN": "暂无对端节点 (Peers)",
    "en-US": "No Peers configured",
  },
  wgEmptyPeersDesc: {
    "zh-CN": "点击「新增对端节点」自动分配内网 IP 并生成手机/电脑一键扫码接入配置。",
    "en-US":
      "Click Add Peer to allocate a tunnel IP and generate a scannable client QR configuration.",
  },
  colPeerName: {
    "zh-CN": "节点 / 设备名称",
    "en-US": "Peer / Device",
  },
  colPeerStatus: {
    "zh-CN": "握手状态",
    "en-US": "Status",
  },
  colPeerAllowedIps: {
    "zh-CN": "分配 IP / AllowedIPs",
    "en-US": "Assigned / Allowed IPs",
  },
  colPeerEndpoint: {
    "zh-CN": "远端 Endpoint",
    "en-US": "Endpoint",
  },
  colPeerHandshake: {
    "zh-CN": "最近握手",
    "en-US": "Latest Handshake",
  },
  colPeerTraffic: {
    "zh-CN": "累计上下行",
    "en-US": "Traffic (RX / TX)",
  },
  colActions: {
    "zh-CN": "操作",
    "en-US": "Actions",
  },
  peerOnline: {
    "zh-CN": "在线",
    "en-US": "Online",
  },
  peerIdle: {
    "zh-CN": "待握手",
    "en-US": "Idle",
  },
  peerDisabled: {
    "zh-CN": "已停用",
    "en-US": "Disabled",
  },
  peerNeverHandshaked: {
    "zh-CN": "尚未握手",
    "en-US": "Never",
  },
  peerActionQrExport: {
    "zh-CN": "扫码/导出配置",
    "en-US": "QR / Export",
  },
  peerPskBadge: {
    "zh-CN": "PSK 预共享密钥",
    "en-US": "PSK",
  },

  // Create / Edit WireGuard Interface Modal
  wgModalCreateTitle: {
    "zh-CN": "新建 WireGuard 虚拟网卡",
    "en-US": "Create WireGuard Interface",
  },
  wgModalEditTitle: {
    "zh-CN": "编辑 WireGuard 虚拟网卡 — {name}",
    "en-US": "Edit WireGuard Interface — {name}",
  },
  wgFieldInterfaceName: {
    "zh-CN": "内核接口名（wg 开头，如 wg0）",
    "en-US": "Interface Name (starts with wg, e.g. wg0)",
  },
  wgFieldDisplayName: {
    "zh-CN": "显示名称",
    "en-US": "Display Name",
  },
  wgDisplayNamePlaceholder: {
    "zh-CN": "例如：研发远程办公网关",
    "en-US": "e.g. Office Remote Access Hub",
  },
  wgFieldMode: {
    "zh-CN": "组网拓扑模式",
    "en-US": "Topology Mode",
  },
  wgFieldAddresses: {
    "zh-CN": "本机隧道地址 CIDR（多个用逗号分隔，如 10.66.66.1/24）",
    "en-US": "Interface Tunnel CIDRs (comma separated, e.g. 10.66.66.1/24)",
  },
  wgFieldClientPool: {
    "zh-CN": "客户端自动分配地址池 CIDR（如 10.66.66.0/24）",
    "en-US": "Client IPAM Pool CIDR (e.g. 10.66.66.0/24)",
  },
  wgFieldPublicEndpoint: {
    "zh-CN": "服务端公网 IP 或域名（用于自动生成客户端配置 Endpoint）",
    "en-US": "Public Hostname or IP (used in generated client configs)",
  },
  wgFieldClientDns: {
    "zh-CN": "下发给客户端的 DNS（可选，如 223.5.5.5, 1.1.1.1）",
    "en-US": "Client DNS Servers (optional, e.g. 1.1.1.1, 8.8.8.8)",
  },
  wgFieldNatMasquerade: {
    "zh-CN": "启用 NAT 动态伪装（允许对端借宿主机访问外网/内网）",
    "en-US": "Enable NAT Masquerade (MISTYBERRY-WG-NAT)",
  },
  wgFieldNatOutInterface: {
    "zh-CN": "NAT 出站网卡（留空自动匹配默认路由网卡）",
    "en-US": "NAT Outbound Interface (blank = default route NIC)",
  },
  wgAutoOutInterface: {
    "zh-CN": "自动匹配默认出站网卡",
    "en-US": "Auto (Default route interface)",
  },
  wgFieldAllowLanForward: {
    "zh-CN": "允许隧道流量转发至宿主机局域网 (MISTYBERRY-WG-FWD)",
    "en-US": "Allow LAN subnet forwarding (MISTYBERRY-WG-FWD)",
  },
  wgFieldEnableNow: {
    "zh-CN": "保存后立即启动隧道（并在重启后自动恢复）",
    "en-US": "Start tunnel immediately (and restore on reboot)",
  },
  wgFieldPrivateKeyOptional: {
    "zh-CN": "自定义本机私钥（留空由内核安全生成 X25519 密钥对，保存后不可查看明文）",
    "en-US": "Custom Private Key (leave blank to auto-generate X25519 keypair in vault)",
  },
  wgSavedToast: {
    "zh-CN": "WireGuard 虚拟网卡 {name} 已保存",
    "en-US": "WireGuard interface {name} saved",
  },
  wgConfirmDeleteTitle: {
    "zh-CN": "删除 WireGuard 虚拟网卡",
    "en-US": "Delete WireGuard Interface",
  },
  wgConfirmDeleteBody: {
    "zh-CN":
      "确定要永久删除「{name}」及其所有对端密钥配置吗？若接口正在运行将立即拆除隧道与转发规则。",
    "en-US":
      'Permanently delete "{name}" and all its peers? Active tunnels and NAT rules will be torn down immediately.',
  },
  wgDeletedToast: {
    "zh-CN": "WireGuard 虚拟网卡 {name} 已删除",
    "en-US": "WireGuard interface {name} deleted",
  },

  // Import .conf Modal
  wgImportModalTitle: {
    "zh-CN": "导入标准 WireGuard .conf 配置",
    "en-US": "Import WireGuard .conf Configuration",
  },
  wgImportLoadFileBtn: {
    "zh-CN": "从本地选择 .conf 文件",
    "en-US": "Load .conf File",
  },
  wgImportConfigLabel: {
    "zh-CN": "WireGuard .conf 内容（包含 [Interface] 与 [Peer] 段落）",
    "en-US": "WireGuard .conf Content ([Interface] and [Peer] sections)",
  },
  wgImportSecurityNote: {
    "zh-CN":
      "安全说明：为防御任意命令执行，配置中的 PreUp / PostUp / PreDown / PostDown 脚本指令将被自动剥离拦截；如需 NAT 转发请在导入后开启接口的「NAT 动态伪装」开关。",
    "en-US":
      "Security note: PreUp/PostUp/PreDown/PostDown shell hooks are automatically stripped; use the built-in NAT Masquerade switch instead.",
  },
  wgImportEmptyError: {
    "zh-CN": "请粘贴或导入包含 [Interface] 的有效 WireGuard .conf 配置内容",
    "en-US": "Please paste or load a valid WireGuard .conf containing [Interface]",
  },
  wgImportedToast: {
    "zh-CN": "已成功导入 WireGuard 接口 {name}",
    "en-US": "Imported WireGuard interface {name}",
  },

  // Add / Edit Peer Modal
  peerModalCreateTitle: {
    "zh-CN": "新增对端节点 (Peer) — {iface}",
    "en-US": "Add Peer — {iface}",
  },
  peerModalEditTitle: {
    "zh-CN": "编辑对端节点 — {name}",
    "en-US": "Edit Peer — {name}",
  },
  peerFieldName: {
    "zh-CN": "设备 / 节点名称",
    "en-US": "Device / Peer Name",
  },
  peerNamePlaceholder: {
    "zh-CN": "例如：MacBook-Pro 或 北京机房网关",
    "en-US": "e.g. MacBook-Pro or Branch-Router",
  },
  peerFieldAutoKeys: {
    "zh-CN": "自动生成客户端密钥对并从地址池分配内网 IP（支持扫码导出）",
    "en-US": "Auto-generate client keypair & allocate pool IP (enables QR export)",
  },
  peerFieldGeneratePsk: {
    "zh-CN": "自动附加 256-bit 预共享密钥 (PresharedKey) 增强抗量子安全性",
    "en-US": "Auto-generate 256-bit PresharedKey (post-quantum layer)",
  },
  peerFieldPublicKey: {
    "zh-CN": "对端公钥 (PublicKey, 44 位 Base64)",
    "en-US": "Peer PublicKey (44-char Base64)",
  },
  peerFieldPresharedKey: {
    "zh-CN": "预共享密钥 PresharedKey（可选，留空保持不变）",
    "en-US": "PresharedKey (optional, leave blank to keep unchanged)",
  },
  peerFieldAllowedIps: {
    "zh-CN": "允许路由网段 AllowedIPs（如 10.66.66.2/32 或远端子网 192.168.10.0/24）",
    "en-US": "AllowedIPs (e.g. 10.66.66.2/32 or remote LAN 192.168.10.0/24)",
  },
  peerFieldAllowedIpsAutoHint: {
    "zh-CN": "附加路由网段（可选，留空将仅自动分配地址池 /32 客户端地址）",
    "en-US": "Extra AllowedIPs (optional; leave blank to auto-assign a /32 pool IP)",
  },
  peerFieldEndpoint: {
    "zh-CN": "远端 Endpoint（可选，格式 host:port；移动办公客户端请留空）",
    "en-US": "Remote Endpoint (optional host:port; leave blank for roaming clients)",
  },
  peerFieldKeepalive: {
    "zh-CN": "NAT 保活间隔 PersistentKeepalive（秒，推荐 25，0 为关闭）",
    "en-US": "PersistentKeepalive (seconds, 25 recommended behind NAT)",
  },
  peerFieldEnabled: {
    "zh-CN": "启用此对端节点",
    "en-US": "Enable peer",
  },
  peerSavedToast: {
    "zh-CN": "对端节点「{name}」已保存并热同步生效",
    "en-US": 'Peer "{name}" saved and synced',
  },
  peerConfirmDeleteTitle: {
    "zh-CN": "移除对端节点",
    "en-US": "Remove WireGuard Peer",
  },
  peerConfirmDeleteBody: {
    "zh-CN": "确定要从 {iface} 移除对端节点「{name}」吗？移除后该设备将立即失去隧道访问权限。",
    "en-US": 'Remove peer "{name}" from {iface}? Its tunnel access will be revoked immediately.',
  },
  peerDeletedToast: {
    "zh-CN": "已移除对端节点「{name}」",
    "en-US": 'Removed peer "{name}"',
  },

  // QR Code & Client Config Modal
  qrModalTitle: {
    "zh-CN": "客户端接入配置 — {name}",
    "en-US": "Client Configuration — {name}",
  },
  qrScanHint: {
    "zh-CN":
      "打开手机 WireGuard App 点击「+」→「扫描二维码」即可一键离线导入（纯本地生成，零外部请求）",
    "en-US":
      "Open the WireGuard mobile app → '+' → 'Create from QR code' (generated 100% locally offline)",
  },
  qrSvgAriaLabel: {
    "zh-CN": "{name} WireGuard 客户端接入二维码",
    "en-US": "{name} WireGuard client configuration QR code",
  },
  qrCopyConfBtn: {
    "zh-CN": "复制 .conf 配置",
    "en-US": "Copy .conf",
  },
  qrDownloadConfBtn: {
    "zh-CN": "下载 {fileName}",
    "en-US": "Download {fileName}",
  },
  qrDownloadedToast: {
    "zh-CN": "已下载配置文件 {fileName}",
    "en-US": "Downloaded {fileName}",
  },

  // Routing & Diagnostics Workspace
  routingTableTitle: {
    "zh-CN": "宿主机内核路由表",
    "en-US": "Host Kernel Routing Table",
  },
  routingSearchPlaceholder: {
    "zh-CN": "筛选目标网段、网关、网卡、表名或协议…",
    "en-US": "Filter destination, gateway, interface, table, protocol…",
  },
  routingFilterAllFamilies: {
    "zh-CN": "全部协议族",
    "en-US": "All Families",
  },
  routingFilterAllIfaces: {
    "zh-CN": "全部出站网卡",
    "en-US": "All Interfaces",
  },
  colRouteFamily: {
    "zh-CN": "协议族",
    "en-US": "Family",
  },
  colRouteDestination: {
    "zh-CN": "目标网段 (Destination)",
    "en-US": "Destination",
  },
  colRouteGateway: {
    "zh-CN": "下一跳网关",
    "en-US": "Gateway",
  },
  colRouteInterface: {
    "zh-CN": "出站网卡",
    "en-US": "Interface",
  },
  colRouteTableProto: {
    "zh-CN": "路由表 / 协议",
    "en-US": "Table / Protocol",
  },
  colRouteMetric: {
    "zh-CN": "优先级 (Metric)",
    "en-US": "Metric",
  },
  routeDirectLink: {
    "zh-CN": "直连链路",
    "en-US": "On-link",
  },
  emptyRoutesTitle: {
    "zh-CN": "没有匹配的路由条目",
    "en-US": "No matching route entries",
  },
  globalDnsCardTitle: {
    "zh-CN": "全局生效 DNS 解析服务器",
    "en-US": "Global Effective DNS Servers",
  },
  noGlobalDns: {
    "zh-CN": "未检测到全局上游 DNS 配置",
    "en-US": "No global DNS resolvers detected",
  },
  diagnoseCardTitle: {
    "zh-CN": "受控连通性探测",
    "en-US": "Controlled Connectivity Probe",
  },
  diagnoseModeLabel: {
    "zh-CN": "探测方式",
    "en-US": "Probe Mode",
  },
  diagnoseModePing: {
    "zh-CN": "Ping (ICMP 连通与延迟)",
    "en-US": "Ping (ICMP Echo)",
  },
  diagnoseModeTcp: {
    "zh-CN": "TCP 端口握手探测",
    "en-US": "TCP Port Handshake",
  },
  diagnoseTargetLabel: {
    "zh-CN": "目标 IP 或域名",
    "en-US": "Target IP or Hostname",
  },
  diagnoseTargetPlaceholder: {
    "zh-CN": "例如：10.66.66.2 或 example.com",
    "en-US": "e.g. 10.66.66.2 or example.com",
  },
  diagnosePortLabel: {
    "zh-CN": "TCP 端口",
    "en-US": "TCP Port",
  },
  diagnoseSourceIfaceLabel: {
    "zh-CN": "指定出站源网卡（可选，如 wg0）",
    "en-US": "Source Outbound Interface (optional, e.g. wg0)",
  },
  diagnoseAutoIface: {
    "zh-CN": "默认路由自动选择",
    "en-US": "Auto (Kernel routing)",
  },
  diagnoseRunBtn: {
    "zh-CN": "开始探测",
    "en-US": "Run Probe",
  },
  diagnoseRunningBtn: {
    "zh-CN": "探测中…",
    "en-US": "Probing…",
  },
  diagnoseStatusPass: {
    "zh-CN": "可达",
    "en-US": "Reachable",
  },
  diagnoseStatusFail: {
    "zh-CN": "不可达 / 超时",
    "en-US": "Unreachable",
  },
  diagnoseLatencyBadge: {
    "zh-CN": "{ms} ms",
    "en-US": "{ms} ms",
  },
  diagnoseIdleHint: {
    "zh-CN": "输入目标 IP/域名（可选从 wg0 等隧道网卡出站）执行受控 ICMP 或 TCP 探测。",
    "en-US":
      "Enter a target IP/domain (optionally bound to wg0 or a NIC) to run a controlled probe.",
  },

  // Validation error messages
  errInvalidMtu: {
    "zh-CN": "请输入合法的 MTU 整数（576–9216；启用 IPv6 或 WireGuard 时需 ≥ 1280）",
    "en-US": "Enter a valid MTU integer (576–9216; >= 1280 when IPv6 or WireGuard is active)",
  },
  errStaticIpv4Required: {
    "zh-CN": "静态 IPv4 模式下至少需要填写一个合法的 IPv4 CIDR 地址",
    "en-US": "At least one IPv4 CIDR address is required in Static IPv4 mode",
  },
  errInvalidIpv4Cidr: {
    "zh-CN": "IPv4 CIDR 格式不合法（示例：192.168.1.10/24）",
    "en-US": "Invalid IPv4 CIDR format (example: 192.168.1.10/24)",
  },
  errInvalidGatewayIpv4: {
    "zh-CN": "IPv4 默认网关地址格式不合法",
    "en-US": "Invalid IPv4 default gateway address",
  },
  errStaticIpv6Required: {
    "zh-CN": "静态 IPv6 模式下至少需要填写一个合法的 IPv6 CIDR 地址",
    "en-US": "At least one IPv6 CIDR address is required in Static IPv6 mode",
  },
  errInvalidIpv6Cidr: {
    "zh-CN": "IPv6 CIDR 格式不合法（示例：2001:db8::10/64）",
    "en-US": "Invalid IPv6 CIDR format (example: 2001:db8::10/64)",
  },
  errInvalidGatewayIpv6: {
    "zh-CN": "IPv6 默认网关地址格式不合法",
    "en-US": "Invalid IPv6 default gateway address",
  },
  errInvalidDnsIp: {
    "zh-CN": "DNS 服务器列表中存在不合法的 IPv4/IPv6 地址",
    "en-US": "One or more DNS server entries are not valid IPv4/IPv6 addresses",
  },
  errManagementDisableBlocked: {
    "zh-CN": "安全拦截：禁止关闭当前唯一承载管理连接的物理网卡",
    "en-US": "Blocked: cannot disable the sole physical NIC carrying management traffic",
  },
  errInvalidWgInterfaceName: {
    "zh-CN": "WireGuard 接口名必须以 wg 开头，仅含字母、数字、下划线或连字符，总长不超过 15 字符",
    "en-US":
      "WireGuard name must start with 'wg' and contain up to 15 alphanumeric, '_' or '-' chars",
  },
  errDisplayNameRequired: {
    "zh-CN": "请输入虚拟网卡显示名称",
    "en-US": "Please enter a display name for the WireGuard interface",
  },
  errInvalidListenPort: {
    "zh-CN": "请输入合法的 UDP 监听端口（1–65535，Hub 接入网关模式必填）",
    "en-US": "Enter a valid UDP listen port (1–65535; required in Hub mode)",
  },
  errWgAddressesRequired: {
    "zh-CN": "请填写至少一个隧道内网 CIDR 地址（如 10.66.66.1/24）",
    "en-US": "Enter at least one tunnel CIDR address (e.g. 10.66.66.1/24)",
  },
  errInvalidIpCidr: {
    "zh-CN": "存在格式不合法的 IPv4 或 IPv6 CIDR 网段",
    "en-US": "One or more entries are not valid IPv4/IPv6 CIDR blocks",
  },
  errInvalidClientPoolCidr: {
    "zh-CN": "客户端地址池必须为合法的 IPv4 CIDR 网段（如 10.66.66.0/24）",
    "en-US": "Client IP pool must be a valid IPv4 CIDR subnet (e.g. 10.66.66.0/24)",
  },
  errInvalidPublicEndpoint: {
    "zh-CN": "公网接入地址格式不合法，请填写合法域名、公网 IP 或 host:port",
    "en-US": "Invalid public endpoint; enter a valid hostname, public IP, or host:port",
  },
  errInvalidWgPrivateKey: {
    "zh-CN": "自定义私钥不是合法的 32 字节 Base64 WireGuard 密钥（44 字符并以 = 结尾）",
    "en-US": "Private key must be a valid 32-byte Base64 WireGuard key (44 chars ending with '=')",
  },
  errPeerNameRequired: {
    "zh-CN": "请输入对端节点或设备名称",
    "en-US": "Please enter a peer or device name",
  },
  errInvalidWgPublicKey: {
    "zh-CN": "对端公钥不是合法的 32 字节 Base64 WireGuard 公钥（44 字符并以 = 结尾）",
    "en-US": "Public key must be a valid 32-byte Base64 WireGuard key (44 chars ending with '=')",
  },
  errInvalidWgPresharedKey: {
    "zh-CN": "预共享密钥不是合法的 32 字节 Base64 WireGuard 密钥",
    "en-US": "PresharedKey must be a valid 32-byte Base64 WireGuard key",
  },
  errAllowedIpsRequired: {
    "zh-CN": "请填写至少一个 AllowedIPs 路由网段",
    "en-US": "Please enter at least one AllowedIPs CIDR block",
  },
  errInvalidEndpoint: {
    "zh-CN": "远端 Endpoint 格式必须为 host:port 或 [ipv6]:port",
    "en-US": "Endpoint must be formatted as host:port or [ipv6]:port",
  },
  errInvalidKeepalive: {
    "zh-CN": "NAT 保活间隔须为 0–3600 之间的整数秒",
    "en-US": "PersistentKeepalive must be an integer between 0 and 3600 seconds",
  },
  errDiagnoseTargetInvalid: {
    "zh-CN": "请输入合法的目标 IPv4、IPv6 地址或标准域名",
    "en-US": "Please enter a valid target IPv4, IPv6 address, or RFC domain name",
  },
  errDiagnosePortRequired: {
    "zh-CN": "TCP 端口探测需要填写 1–65535 之间的目标端口号",
    "en-US": "TCP probe requires a valid port number between 1 and 65535",
  },
} as const;

export const t = createTranslator(NETWORK_DICTIONARY);

export function formatPersistenceBackendLabel(
  backend: PersistenceBackend | null | undefined,
): string {
  switch (backend) {
    case "network-manager":
      return t("backendNetworkManager");
    case "systemd-networkd":
      return t("backendSystemdNetworkd");
    case "netplan":
      return t("backendNetplan");
    case "ifupdown":
      return t("backendIfupdown");
    default:
      return t("backendUnmanaged");
  }
}

export function formatInterfaceKindLabel(kind: InterfaceKind): string {
  switch (kind) {
    case "physical":
      return t("kindPhysical");
    case "wireguard":
      return t("kindWireguard");
    case "bridge":
      return t("kindBridge");
    case "tun":
      return t("kindTun");
    case "vlan":
      return t("kindVlan");
    case "veth":
      return t("kindVeth");
    case "loopback":
      return t("kindLoopback");
    default:
      return t("kindVirtual");
  }
}

export function formatWireGuardModeLabel(mode: WireGuardMode): string {
  switch (mode) {
    case "hub":
      return t("wgModeHub");
    case "site-to-site":
      return t("wgModeSiteToSite");
    case "client":
      return t("wgModeClient");
  }
}

/** Provides reactive localized EnumTag dictionaries without requiring shell enum RPCs. */
export function createNetworkEnumDictionaries(locale: DesktopLocaleCode): DesktopEnumDictionaries {
  const version = `1.0.0-${locale}`;
  const table: Record<string, DesktopEnumDictionary> = {
    nicState: {
      key: "nicState",
      name: "NIC Link State",
      version,
      items: [
        { value: "up", label: t("stateUp"), color: "success" },
        { value: "down", label: t("stateDown"), color: "neutral" },
      ],
    },
    wgMode: {
      key: "wgMode",
      name: "WireGuard Topology Mode",
      version,
      items: [
        { value: "hub", label: t("wgModeHub"), color: "primary" },
        { value: "site-to-site", label: t("wgModeSiteToSite"), color: "info" },
        { value: "client", label: t("wgModeClient"), color: "neutral" },
      ],
    },
    peerStatus: {
      key: "peerStatus",
      name: "WireGuard Peer Status",
      version,
      items: [
        { value: "online", label: t("peerOnline"), color: "success" },
        { value: "idle", label: t("peerIdle"), color: "neutral" },
        { value: "disabled", label: t("peerDisabled"), color: "warning" },
      ],
    },
    ipFamily: {
      key: "ipFamily",
      name: "IP Family",
      version,
      items: [
        { value: "ipv4", label: "IPv4", color: "info" },
        { value: "ipv6", label: "IPv6", color: "primary" },
      ],
    },
    probeStatus: {
      key: "probeStatus",
      name: "Probe Status",
      version,
      items: [
        { value: "pass", label: t("diagnoseStatusPass"), color: "success" },
        { value: "fail", label: t("diagnoseStatusFail"), color: "danger" },
      ],
    },
  };

  return {
    get(key: string): Promise<DesktopEnumDictionary> {
      const found = table[key];
      if (found) return Promise.resolve(found);
      return Promise.resolve({ key, name: key, version, items: [] });
    },
  };
}
