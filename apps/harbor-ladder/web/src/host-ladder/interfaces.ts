import { createTranslator, type LadderPolicy } from "@mistyberry/desktop-sdk";

export interface VirtualInterface {
  name: string;
  kind: string;
  up: boolean;
  defaultRoute: boolean;
  networks: string[];
  missing: string[];
  peers: Peer[];
}
export interface Peer {
  handshake?: number;
  address: string;
  port: number;
  outbound: string;
}

export const t = createTranslator({
  failed: {
    "zh-CN": "未能读取虚拟网卡，请检查主机权限与 iproute2 后刷新。",
    "en-US": "Unable to scan interfaces. Check host permissions and iproute2, then refresh.",
  },
  review: {
    "zh-CN": "请在「虚拟网卡」核对 {names} 的隧道网段和对端出口。",
    "en-US": "Review tunnel routes and peer routing for {names} in Virtual Interfaces.",
  },
  conflict: {
    "zh-CN": "{names} 可能与 TUN 冲突，请先在「虚拟网卡」检查默认路由或其他接管程序。",
    "en-US":
      "Check default routes and other TUN owners for {names} in Virtual Interfaces before enabling TUN.",
  },
  title: {
    "zh-CN": "保护隧道网段，单独选择外层连接的出口。保存草稿后需发布才会生效。",
    "en-US":
      "Keep tunnel routes on their interfaces and choose an exit for outer traffic. Publish the draft to apply.",
  },
  inactive: {
    "zh-CN": "透明分流需要在设置中选择 Mihomo 并开启 TUN。",
    "en-US": "Transparent routing requires Mihomo with TUN enabled in Settings.",
  },
  edit: { "zh-CN": "配置策略", "en-US": "Configure" },
  close: { "zh-CN": "收起", "en-US": "Collapse" },
  loading: { "zh-CN": "正在读取网卡和路由…", "en-US": "Reading interfaces and routes…" },
  empty: { "zh-CN": "没有匹配的虚拟网卡", "en-US": "No matching virtual interfaces" },
  up: { "zh-CN": "已启用", "en-US": "Up" },
  down: { "zh-CN": "已停用", "en-US": "Down" },
  covered: { "zh-CN": "草稿已保护", "en-US": "Protected in draft" },
  missing: { "zh-CN": "{count} 个网段未保护", "en-US": "{count} unprotected ranges" },
  noRoutes: { "zh-CN": "未发现可排除的路由", "en-US": "No eligible routes found" },
  defaultRoute: {
    "zh-CN": "发现默认或半网路由。请先检查全隧道模式或关闭出口节点，不能一键排除默认路由。",
    "en-US":
      "Default or split default route detected. Review full tunnel mode or disable the exit node. Default routes cannot be excluded here.",
  },
  anotherTun: {
    "zh-CN": "其他 TUN/TAP 会阻止 Ladder 启动透明接管。请先停用冲突程序或使用混合端口。",
    "en-US":
      "Another TUN/TAP blocks Ladder TUN. Stop the conflicting service or use the mixed port.",
  },
  wg: {
    "zh-CN":
      "内层流量保留 WireGuard 路由。公网握手只按目标 IP、UDP 端口分流，共用该地址和端口的连接也会命中。",
    "en-US":
      "Keep inner traffic on WireGuard. All traffic to the same peer IP and UDP port shares the rule.",
  },
  ts: {
    "zh-CN":
      "优先保护 Tailscale 地址和子网路由。可为 tailscaled 添加强制应用绑定。启用出口节点会阻止 TUN 启动。",
    "en-US":
      "Protect Tailscale and subnet routes. Optionally force an app binding for tailscaled. An exit node blocks TUN startup.",
  },
  protect: { "zh-CN": "仅保护网段", "en-US": "Protect routes only" },
  networks: {
    "zh-CN": "从 TUN 排除所选网段，影响所有应用。已保护项可在网络设置中查看。",
    "en-US":
      "Exclude selected ranges from TUN for all apps. Review existing exclusions in network settings.",
  },
  peer: { "zh-CN": "WireGuard 对端", "en-US": "WireGuard peer" },
  daemon: { "zh-CN": "绑定 tailscaled", "en-US": "Bind tailscaled" },
  current: { "zh-CN": "当前对端", "en-US": "Current peers" },
  never: { "zh-CN": "尚未握手", "en-US": "No handshake yet" },
  last: { "zh-CN": "上次握手 {time}", "en-US": "Last handshake {time}" },
  checkPeer: {
    "zh-CN": "{names} 有尚未握手的对端，请到「虚拟网卡」检查 UDP 出口和排除范围。",
    "en-US":
      "Peers on {names} have not completed a handshake. Review UDP routing and exclusions in Virtual Interfaces.",
  },
  none: {
    "zh-CN": "没有已知对端，请手动填写。",
    "en-US": "No peer found. Enter the endpoint manually.",
  },
  excluded: { "zh-CN": "已排除", "en-US": "Excluded" },
  unmatched: { "zh-CN": "无精确规则", "en-US": "No exact rule" },
  address: { "zh-CN": "对端 IP", "en-US": "Peer IP" },
  port: { "zh-CN": "UDP 端口", "en-US": "UDP port" },
  exit: { "zh-CN": "首选出口", "en-US": "Preferred exit" },
  direct: { "zh-CN": "直连", "en-US": "Direct" },
  fallback: {
    "zh-CN": "请确认出口支持 UDP。故障时可回退到自动策略，最终行为取决于全局故障设置。",
    "en-US": "Check UDP support. Failover can use Auto, then the global failure policy.",
  },
  existing: { "zh-CN": "草稿对端", "en-US": "Draft peers" },
  preview: { "zh-CN": "预览变更", "en-US": "Preview changes" },
  save: { "zh-CN": "保存草稿", "en-US": "Save draft" },
  noChange: { "zh-CN": "草稿已符合所选策略", "en-US": "Draft already matches this policy" },
  add: { "zh-CN": "新增排除", "en-US": "Add exclusion" },
  remove: { "zh-CN": "移除排除", "en-US": "Remove exclusion" },
  force: { "zh-CN": "强制绑定", "en-US": "Force binding" },
  shared: {
    "zh-CN": "该 IP 将进入 TUN。请核对同址的管理连接、代理节点和其他规则，尤其是拒绝与强制绑定。",
    "en-US":
      "This IP will enter TUN. Check management access, proxy nodes and higher-priority rules for the same address.",
  },
});

export function interfaceAdvice(items?: VirtualInterface[]) {
  if (!items) return t("failed");
  const conflicts = items.filter((d) => d.defaultRoute || d.kind === "tun");
  const silent = items.filter((d) => d.up && d.peers.some((p) => p.handshake === 0));
  const targets = conflicts.length
    ? conflicts
    : silent.length
      ? silent
      : items.filter((d) => d.missing.length || ["wireguard", "tailscale"].includes(d.kind));
  const names =
    targets
      .slice(0, 6)
      .map((d) => d.name)
      .join(", ") + (targets.length > 6 ? "…" : "");
  return names
    ? t(conflicts.length ? "conflict" : silent.length ? "checkPeer" : "review", { names })
    : "";
}

export function changes(before: LadderPolicy, after: LadderPolicy, label: (id: string) => string) {
  const lines: string[] = [];
  const exit = (id: string, old?: string) =>
    old ? " · " + label(old) + " → " + label(id) : " → " + label(id);
  for (const cidr of after.settings.exclusions)
    if (!before.settings.exclusions.includes(cidr)) lines.push(`+ ${t("add")} · ${cidr}`);
  for (const cidr of before.settings.exclusions)
    if (!after.settings.exclusions.includes(cidr)) lines.push(`− ${t("remove")} · ${cidr}`);
  for (const r of after.rules) {
    const old = before.rules.find((b) => b.id === r.id);
    if (!old || old.outbound !== r.outbound)
      lines.push(
        `${old ? "↻" : "+"} ${r.name} · ${r.conditions.map((c) => c.value).join(" · ")}${exit(r.outbound, old?.outbound)}`,
      );
  }
  for (const b of after.bindings) {
    const old = before.bindings.find((x) => x.path === b.path);
    if (!old || old.outbound !== b.outbound || old.forced !== b.forced)
      lines.push(`${t("force")} · ${b.path}${exit(b.outbound, old?.outbound)}`);
  }
  return lines;
}

// 从已保存的快捷规则恢复表单。手写规则只在输入完整地址和端口后由后端精确匹配。
export function draftPeers(policy: LadderPolicy, name: string): Peer[] {
  return policy.rules.flatMap((r) => {
    if (
      !r.enabled ||
      !r.matchAll ||
      r.general ||
      r.name !== name + " · WireGuard UDP" ||
      r.conditions.length !== 3 ||
      r.conditions.some((c) => c.negate)
    )
      return [];
    const value = (kind: string) => r.conditions.find((c) => c.kind === kind)?.value;
    const [address, prefix] = (value("IP-CIDR") ?? "").split("/");
    const port = Number(value("DST-PORT"));
    if (
      value("NETWORK")?.toUpperCase() !== "UDP" ||
      !address ||
      prefix !== (address.includes(":") ? "128" : "32") ||
      !Number.isInteger(port) ||
      port < 1 ||
      port > 65535
    )
      return [];
    return [{ address, port, outbound: r.outbound }];
  });
}
