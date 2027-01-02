import type {
  DesktopHostFirewallPolicy,
  DesktopHostFirewallProtocol,
  DesktopHostFirewallTarget,
} from "@mistyberry/desktop-sdk";
import type {
  PrimaryChainName,
  ScenarioPresetMeta,
  ScenarioPresetParams,
  SemanticTone,
  ServicePresetKey,
} from "./types";

export const PAGE_SIZE = 50;
export const DEFAULT_ROLLBACK_TIMEOUT_SECONDS = 30;
export const ROLLBACK_TOKEN_STORAGE_KEY = "mistyberry:host-firewall:pending-rollback:v1";

export interface ChainTabMeta {
  name: PrimaryChainName;
  label: string;
  shortRole: string;
  description: string;
  draftEditable: boolean;
}

export const PRIMARY_CHAIN_TABS: readonly ChainTabMeta[] = [
  {
    name: "INPUT",
    label: "入站规则",
    shortRole: "访问本机服务",
    description: "控制外部网络访问宿主机自身端口（如 Web、SSH、数据库、MistyBerry 管理台）",
    draftEditable: true,
  },
  {
    name: "DOCKER-USER",
    label: "Docker 规则",
    shortRole: "容器映射端口",
    description: "在 Docker 自动转发规则前优先过滤外部对容器映射端口 (-p) 的直连请求",
    draftEditable: false,
  },
  {
    name: "FORWARD",
    label: "转发规则",
    shortRole: "跨网卡/网桥转发",
    description: "内核网桥与容器网络数据包路由转发链（由系统与容器引擎自动维护，只读保护）",
    draftEditable: false,
  },
  {
    name: "OUTPUT",
    label: "出站规则",
    shortRole: "本机主动外联",
    description: "控制宿主机进程主动向外发起的网络连接",
    draftEditable: true,
  },
] as const;

export interface TargetOptionMeta {
  value: DesktopHostFirewallTarget;
  label: string;
  shortLabel: string;
  tone: SemanticTone;
  description: string;
}

export const TARGET_OPTIONS: readonly TargetOptionMeta[] = [
  {
    value: "ACCEPT",
    label: "放行 (ACCEPT)",
    shortLabel: "放行",
    tone: "success",
    description: "放行匹配的数据包正常通过",
  },
  {
    value: "DROP",
    label: "禁行 · 静默丢弃 (DROP)",
    shortLabel: "禁行",
    tone: "danger",
    description: "直接丢弃数据包且不回发任何响应，适合封禁公网扫描与恶意 IP",
  },
  {
    value: "REJECT",
    label: "禁行 · 拒绝并通知 (REJECT)",
    shortLabel: "禁行",
    tone: "danger",
    description: "拒绝连接并立即返回不可达响应，便于内网客户端快速感知拒绝状态",
  },
] as const;

export const POLICY_LABELS: Readonly<
  Record<DesktopHostFirewallPolicy, { label: string; shortLabel: string; tone: SemanticTone }>
> = {
  ACCEPT: { label: "默认允许 (ACCEPT)", shortLabel: "允许 ACCEPT", tone: "success" },
  DROP: { label: "默认丢弃 (DROP)", shortLabel: "丢弃 DROP", tone: "warning" },
};

export interface ServicePresetOption {
  key: ServicePresetKey;
  label: string;
  protocol: DesktopHostFirewallProtocol;
  ports: string;
  hint: string;
}

export const SERVICE_PRESET_OPTIONS: readonly ServicePresetOption[] = [
  {
    key: "web",
    label: "Web 网站服务 (HTTP 80 + HTTPS 443)",
    protocol: "tcp",
    ports: "80,443",
    hint: "同时开放标准网页与加密 HTTPS 访问端口",
  },
  {
    key: "https",
    label: "HTTPS 加密网页 (TCP 443)",
    protocol: "tcp",
    ports: "443",
    hint: "仅开放 TLS/HTTPS 加密网页服务端口",
  },
  {
    key: "http",
    label: "HTTP 标准网页 (TCP 80)",
    protocol: "tcp",
    ports: "80",
    hint: "开放 HTTP 明文或 ACME 证书校验端口",
  },
  {
    key: "ssh",
    label: "SSH 远程终端 (TCP 22)",
    protocol: "tcp",
    ports: "22",
    hint: "Linux 远程运维登录默认端口",
  },
  {
    key: "mistyberry",
    label: "MistyBerry 工作台 (TCP 8080, 8081)",
    protocol: "tcp",
    ports: "8080,8081",
    hint: "MistyBerry 桌面外壳与独立应用模块服务端口",
  },
  {
    key: "postgres",
    label: "PostgreSQL 数据库 (TCP 5432)",
    protocol: "tcp",
    ports: "5432",
    hint: "建议配合指定内网或 VPN 网段来源使用",
  },
  {
    key: "mysql",
    label: "MySQL / MariaDB 数据库 (TCP 3306)",
    protocol: "tcp",
    ports: "3306",
    hint: "建议仅对受信应用服务器或内网网段放行",
  },
  {
    key: "redis",
    label: "Redis 缓存服务 (TCP 6379)",
    protocol: "tcp",
    ports: "6379",
    hint: "严禁向公网全部来源裸露开放",
  },
  {
    key: "dns-udp",
    label: "DNS 域名解析 (UDP 53)",
    protocol: "udp",
    ports: "53",
    hint: "用于本机自建 DNS 缓存或内网解析服务",
  },
  {
    key: "icmp-ping",
    label: "ICMP Ping 连通探测",
    protocol: "icmp",
    ports: "",
    hint: "允许或拦截 ping 网络延迟与连通性检测报文",
  },
  {
    key: "custom",
    label: "自定义端口号或端口范围",
    protocol: "tcp",
    ports: "",
    hint: "支持单端口 8080、多端口 80,443 或连续区间 8000:8010",
  },
  {
    key: "all-traffic",
    label: "全部端口与协议（不限端口）",
    protocol: "all",
    ports: "",
    hint: "针对指定 IP/网段或网卡整机放行或整机封禁",
  },
] as const;

export const PROTOCOL_OPTIONS: ReadonlyArray<{
  value: DesktopHostFirewallProtocol;
  label: string;
}> = [
  { value: "tcp", label: "TCP 协议" },
  { value: "udp", label: "UDP 协议" },
  { value: "icmp", label: "ICMP (Ping/控制)" },
  { value: "all", label: "全部协议 (ALL)" },
];

export const CONNTRACK_STATE_OPTIONS: ReadonlyArray<{
  value: string;
  label: string;
}> = [
  { value: "ESTABLISHED", label: "已建立连接 (ESTABLISHED)" },
  { value: "RELATED", label: "关联连接 (RELATED)" },
  { value: "NEW", label: "新建连接 (NEW)" },
  { value: "INVALID", label: "异常无效包 (INVALID)" },
];

export const SCENARIO_PRESETS: readonly ScenarioPresetMeta[] = [
  {
    id: "web-services",
    title: "放行 Web 服务（TCP 80, 443）",
    shortLabel: "放行 Web 80/443",
    badge: "网站上线",
    targetChain: "INPUT",
    placement: "append",
    tone: "success",
    description:
      "一键开放 HTTP (80) 与 HTTPS (443) 网页访问端口，适合部署 Nginx、Caddy 或反向代理。",
  },
  {
    id: "subnet-port",
    title: "仅允许指定内网/VPN 网段访问某端口",
    shortLabel: "内网/VPN 专享端口",
    badge: "零信任内网",
    targetChain: "INPUT",
    placement: "append",
    tone: "info",
    description:
      "例如仅允许 WireGuard/Tailscale 网段（10.99.0.0/24）访问数据库或后台端口，并可自动拦截其他公网来源。",
  },
  {
    id: "block-ip",
    title: "封禁可疑 IP 或网段（置顶 DROP）",
    shortLabel: "封禁可疑 IP",
    badge: "紧急止血",
    targetChain: "INPUT",
    placement: "prepend",
    tone: "danger",
    description:
      "将指定恶意扫描 IP 或攻击网段置顶插入 INPUT 第 1 位并静默丢弃（DROP），优先于一切放行规则生效。",
  },
  {
    id: "loopback-established",
    title: "基础回包与本机回环防护（lo + ESTABLISHED,RELATED）",
    shortLabel: "回环与回包保护",
    badge: "安全基线",
    targetChain: "INPUT",
    placement: "prepend",
    tone: "info",
    description:
      "在切换默认策略为丢弃（DROP）前必备：放行本机内部进程回环通信（lo）及已建立连接的数据回包。",
  },
  {
    id: "docker-user-restrict",
    title: "限制 Docker 映射端口外部直连（写入 DOCKER-USER 链）",
    shortLabel: "限制 Docker 外部直连",
    badge: "容器防绕过",
    targetChain: "DOCKER-USER",
    placement: "prepend",
    tone: "warning",
    description:
      "解决 Docker -p 映射端口绕过 INPUT 链痛点：在 DOCKER-USER 链放行已建立回包与受信内网，拦截外部网卡直连。",
  },
] as const;

export function createDefaultScenarioParams(): ScenarioPresetParams {
  return {
    subnetCidr: "",
    targetPort: "5432",
    protocol: "tcp",
    dropOtherSources: true,
    suspiciousSource: "",
    suspiciousPorts: "",
    dockerAllowedSubnet: "10.99.0.0/24",
    dockerExternalInterface: "eth0",
    dockerContainerPorts: "",
  };
}
