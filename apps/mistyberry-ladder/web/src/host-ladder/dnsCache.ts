import { createTranslator } from "@mistyberry/desktop-sdk/ui/locale";

export type DnsKey = { host: string; type: "A" | "AAAA" };
export type DnsAnswer = { addresses: string[]; ttl: number; cached: boolean };
export type DnsRecord = DnsKey & Omit<DnsAnswer, "cached"> & { hits: number };
export type DnsSnapshot = { available: boolean; connected: boolean; items: DnsRecord[] };

export function dnsRows(items: DnsRecord[], filter: string, elapsedSeconds: number) {
  const text = filter.trim().toLowerCase();
  return items
    .filter((item) =>
      [item.host, item.type, ...item.addresses].some((v) => v.toLowerCase().includes(text)),
    )
    .map((item) => ({
      ...item,
      id: item.host + "/" + item.type,
      address: item.addresses.join(", "),
      ttl: item.ttl - Math.max(0, Math.floor(elapsedSeconds)),
    }))
    .filter((item) => item.ttl > 0);
}

export const dnsText = createTranslator({
  rules: { "zh-CN": "解析规则", "en-US": "DNS rules" },
  cache: { "zh-CN": "本地缓存", "en-US": "Local cache" },
  native: { "zh-CN": "内核缓存命中", "en-US": "Engine cache hits" },
  domain: { "zh-CN": "域名", "en-US": "Domain" },
  type: { "zh-CN": "类型", "en-US": "Type" },
  address: { "zh-CN": "解析地址", "en-US": "IP addresses" },
  ttl: { "zh-CN": "剩余 TTL（秒）", "en-US": "TTL left (s)" },
  count: { "zh-CN": "命中", "en-US": "Hits" },
  action: { "zh-CN": "操作", "en-US": "Action" },
  find: { "zh-CN": "查找域名、地址或类型", "en-US": "Find a domain, IP or type" },
  remove: { "zh-CN": "删除", "en-US": "Delete" },
  removed: { "zh-CN": "已删除本地缓存记录", "en-US": "Local entry deleted" },
  clear: { "zh-CN": "清空本地缓存", "en-US": "Clear local cache" },
  flush: { "zh-CN": "清空内核 DNS 缓存", "en-US": "Flush engine DNS cache" },
  refresh: { "zh-CN": "刷新列表", "en-US": "Refresh list" },
  query: { "zh-CN": "查询并缓存", "en-US": "Look up and cache" },
  hit: { "zh-CN": "本地命中", "en-US": "Local hit" },
  fetched: { "zh-CN": "内核应答", "en-US": "Engine reply" },
  empty: { "zh-CN": "未返回该类型的地址", "en-US": "No address of this type" },
  hint: {
    "zh-CN":
      "这里的查询和节点归属共用内存缓存。仅使用已发布的解析策略，按最短 TTL 保留，最长 24 小时。删除本地记录不会清空内核。",
    "en-US":
      "These queries and node locations share an in-memory cache. The active policy is used. Entries expire at the shortest TTL or 24 hours. Deletion leaves the engine cache intact.",
  },
  nativeHint: {
    "zh-CN":
      "只展示已观察到的 Mihomo A / AAAA 缓存命中，剩余时间据内核日志估算。内核不提供完整列表或单条删除。不会重新查询业务域名。",
    "en-US":
      "Shows observed Mihomo A / AAAA cache hits with estimated lifetimes. The engine offers neither a full list nor individual deletion. No domains are queried again.",
  },
  waiting: { "zh-CN": "等待内核事件", "en-US": "Waiting for events" },
  connected: { "zh-CN": "正在观察", "en-US": "Observing" },
  unavailable: {
    "zh-CN": "需要运行中的 Mihomo 和已启用的内置 DNS。",
    "en-US": "Requires a running Mihomo engine with built-in DNS enabled.",
  },
  failed: { "zh-CN": "读取缓存失败，正在重试", "en-US": "Could not read the cache. Retrying" },
  confirmLocal: {
    "zh-CN": "清除本机 Ladder 共用的全部本地查询结果。下次查询会重新询问内核。",
    "en-US": "Clear all shared Ladder results on this host. The next lookup will ask the engine.",
  },
  confirmNative: {
    "zh-CN":
      "清除运行中内核的 DNS 缓存和 Ladder 本地结果。所有应用可能需要重新解析。保留 Fake-IP 映射。",
    "en-US":
      "Clear engine DNS and local Ladder results. All applications may need to resolve domains again. Fake-IP mappings are preserved.",
  },
  cleared: { "zh-CN": "本地缓存已清空", "en-US": "Local cache cleared" },
  flushed: { "zh-CN": "内核和本地 DNS 缓存已清空", "en-US": "Engine and local DNS caches flushed" },
});
