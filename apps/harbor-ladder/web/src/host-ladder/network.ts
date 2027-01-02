import { createTranslator } from "@mistyberry/desktop-sdk/ui/locale";
import type { LadderDnsPolicy, LadderPolicy } from "@mistyberry/desktop-sdk";

export type Engine = { id: string; installed: boolean; active: boolean };
export type EnginePolicy = LadderPolicy & { engine?: string };
export const engineName = (id: string) => ({ mihomo: "Mihomo", xray: "Xray" })[id] ?? id;
export const networkText = createTranslator({
  engine: { "zh-CN": "代理内核", "en-US": "Proxy engine" },
  draft: { "zh-CN": "草稿内核", "en-US": "Draft engine" },
  missing: { "zh-CN": "未安装", "en-US": "Not installed" },
  offline: { "zh-CN": "未运行", "en-US": "Stopped" },
  adapter: {
    "zh-CN": "仅支持本机混合端口和部分规则。发布时检查兼容性，失败将恢复原配置。",
    "en-US": "Local mixed port and limited rules only. Incompatible changes are rolled back.",
  },
  independent: {
    "zh-CN": "由 systemd 独立运行，管理界面关闭后仍按已确认配置转发。",
    "en-US": "Runs under systemd. Confirmed routing remains active when the console closes.",
  },
  lan: {
    "zh-CN": "仅允许 /24 至 /32 私有网段，无密码验证。",
    "en-US": "Private /24 to /32 networks only. No authentication.",
  },
  bootstrap: { "zh-CN": "引导解析（仅 IP）", "en-US": "Bootstrap (IP only)" },
  cache: { "zh-CN": "DNS 缓存算法", "en-US": "DNS cache algorithm" },
  nodes: { "zh-CN": "代理节点域名上游", "en-US": "Proxy host DNS servers" },
  direct: { "zh-CN": "直连出口上游", "en-US": "Direct outbound DNS servers" },
  fallback: { "zh-CN": "备用上游", "en-US": "Fallback servers" },
  domains: { "zh-CN": "优先使用备用上游的域名", "en-US": "Domains preferring fallback servers" },
  bypass: {
    "zh-CN": "Fake-IP 例外（返回真实地址）",
    "en-US": "Fake-IP exceptions (real addresses)",
  },
  extra: { "zh-CN": "高级解析策略", "en-US": "Advanced DNS policy" },
  hint: {
    "zh-CN": "可选，每行一项。域名后缀使用 +.example.org。节点上游留空时使用引导地址。",
    "en-US":
      "Optional, one item per line. Use +.example.org for suffixes. Proxy hosts use bootstrap by default.",
  },
  category: {
    "zh-CN": "来自当前规则库，填写分类名，如 cn、gfw、google@cn。",
    "en-US": "Use a category in the selected data, such as cn, gfw or google@cn.",
  },
});
export const optionKeys = ["nodes", "direct", "fallback", "domains", "bypass"] as const;
type Field = (typeof optionKeys)[number];
export type DnsPolicy = LadderDnsPolicy & { options?: Record<Field, string[]> & { cache: string } };
export function dnsFields(dns: DnsPolicy) {
  const fields = {} as Record<Field, string>;
  for (const key of optionKeys) fields[key] = dns.options?.[key].join("\n") ?? "";
  return { fields, cache: dns.options?.cache ?? "lru" };
}
export function dnsOptions(input: ReturnType<typeof dnsFields>) {
  const values = {} as Record<Field, string[]>;
  for (const key of optionKeys) values[key] = input.fields[key].split(/\s+/).filter(Boolean);
  return { ...values, cache: input.cache };
}
export function shouldRestart(running: boolean, previous: string, selected: string) {
  return running && !!selected && previous !== selected;
}
