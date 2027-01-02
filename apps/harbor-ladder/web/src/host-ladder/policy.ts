import type { LadderPolicy, LadderRule, LadderProbe } from "@mistyberry/desktop-sdk";
export const layers = [
  "",
  "系统保护",
  "强制拒绝",
  "强制绑定",
  "应用组合",
  "指定目标",
  "应用绑定",
  "通用规则",
  "默认出口",
];
export const presets = ["全部直连", "全局代理", "智能分流", "仅指定代理", "严格白名单"];
export function layer(rule: LadderRule) {
  if (rule.outbound === "REJECT") return 2;
  if (rule.conditions.some((c) => c.kind.startsWith("PROCESS-") || c.kind === "UID")) return 4;
  return rule.general ? 7 : 5;
}
export function preset(policy: LadderPolicy, name: string, proxy: string, collection: string) {
  const draft = structuredClone(policy);
  draft.rules = draft.rules.filter((x) => !x.id?.startsWith("preset:"));
  draft.settings.outbound =
    name === "严格白名单"
      ? "REJECT"
      : name === "智能分流" || name === "全局代理"
        ? proxy
        : "DIRECT";
  function add(kind: string, value: string, title: string, outbound: string) {
    draft.rules.push({
      id: "preset:" + kind,
      name: title,
      enabled: true,
      matchAll: true,
      general: true,
      outbound,
      conditions: [{ kind, value, negate: false }],
    });
  }
  if (name === "智能分流") {
    add("GEOSITE", "cn", "国内域名", "DIRECT");
    add("GEOIP", "CN", "国内 IP", "DIRECT");
  }
  if (name === "仅指定代理") add("RULE-SET", collection, "指定代理范围", proxy);
  return draft;
}
export function probe(path = "", host = "", ip = ""): LadderProbe {
  return { path, host, ip, source: "", network: "TCP", port: 443, uid: "" };
}
export function ruleProbe(rule: LadderRule) {
  const result = probe();
  for (const c of rule.conditions.filter((x) => !x.negate)) {
    if (c.kind === "PROCESS-PATH" || c.kind === "PROCESS-NAME") result.path = c.value;
    if (c.kind === "DOMAIN" || c.kind === "DOMAIN-SUFFIX") result.host = c.value;
    if (c.kind === "IP-CIDR") result.ip = c.value.split("/")[0]!;
    if (c.kind === "SRC-IP-CIDR") result.source = c.value.split("/")[0]!;
    if (c.kind === "NETWORK") result.network = c.value;
    if (c.kind === "UID") result.uid = c.value;
    if (c.kind === "DST-PORT") result.port = parseInt(c.value);
  }
  return result;
}
export function references(policy: LadderPolicy, id: string) {
  return [
    ...policy.rules
      .filter((r) => r.conditions.some((c) => c.kind === "RULE-SET" && c.value === id))
      .map((r) => r.name),
    ...(policy.dnsPolicy?.rules ?? [])
      .filter((r) => r.kind === "RULE-SET" && r.value === id)
      .map(() => "DNS 管理"),
  ];
}
