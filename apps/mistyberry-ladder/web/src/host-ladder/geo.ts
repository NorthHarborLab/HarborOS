import { desktopLocale, type LadderPolicy, type LadderRule } from "@mistyberry/desktop-sdk";

export const common = [
  "GEOSITE,category-ads-all",
  "GEOSITE,gfw",
  "GEOSITE,cn",
  "GEOIP,cn",
  "GEOSITE,geolocation-!cn",
  "GEOIP,private",
  "GEOSITE,category-ai-!cn",
  "GEOSITE,github",
  "GEOSITE,google",
  "GEOSITE,apple",
  "GEOSITE,microsoft",
  "GEOSITE,youtube",
  "GEOSITE,telegram",
  "GEOSITE,netflix",
];

type Locale = typeof desktopLocale.value;
const titles: Record<string, Record<Locale, string>> = {
  "GEOSITE,category-ads-all": { "zh-CN": "广告与追踪", "en-US": "Ads and tracking" },
  "GEOSITE,gfw": { "zh-CN": "GFWList", "en-US": "GFWList" },
  "GEOSITE,cn": { "zh-CN": "国内域名", "en-US": "Mainland China domains" },
  "GEOIP,cn": { "zh-CN": "国内 IP", "en-US": "Mainland China IPs" },
  "GEOSITE,geolocation-!cn": { "zh-CN": "境外域名", "en-US": "Domains outside mainland China" },
  "GEOIP,private": { "zh-CN": "私有网段", "en-US": "Private networks" },
  "GEOSITE,category-ai-!cn": {
    "zh-CN": "海外 AI 服务",
    "en-US": "AI services outside mainland China",
  },
  "GEOSITE,category-social-media": { "zh-CN": "社交媒体", "en-US": "Social media" },
  "GEOSITE,category-games": { "zh-CN": "游戏", "en-US": "Games" },
  "GEOSITE,category-dev": { "zh-CN": "开发工具", "en-US": "Developer tools" },
  "GEOSITE,category-scholar": { "zh-CN": "学术资源", "en-US": "Academic resources" },
  "GEOSITE,category-porn": { "zh-CN": "成人内容", "en-US": "Adult content" },
  "GEOSITE,category-cryptocurrency": { "zh-CN": "加密货币", "en-US": "Cryptocurrency" },
  "GEOSITE,category-bank-cn": { "zh-CN": "国内银行", "en-US": "Mainland China banks" },
  "GEOSITE,category-media": { "zh-CN": "影音媒体", "en-US": "Audio and video" },
  "GEOSITE,category-cdn-!cn": { "zh-CN": "海外 CDN", "en-US": "CDNs outside mainland China" },
};
const regions = {
  "zh-CN": new Intl.DisplayNames(["zh-CN"], { type: "region" }),
  "en-US": new Intl.DisplayNames(["en-US"], { type: "region" }),
};

export function title(id: string, locale: Locale = desktopLocale.value): string {
  const category = id.split("@")[0]!;
  const code = category.split(",")[1]!;
  const label =
    titles[category]?.[locale] ??
    (category.startsWith("GEOIP,") && /^[a-z]{2}$/i.test(code)
      ? regions[locale].of(code.toUpperCase()) || code.toUpperCase()
      : code.replace(
          /(^|-)([a-z])/g,
          (_, prefix, letter) => (prefix ? " " : "") + letter.toUpperCase(),
        ));
  return id.includes("@") ? label + " · " + id.slice(category.length) : label;
}

export function single(rule: LadderRule) {
  const c = rule.conditions[0];
  return rule.conditions.length === 1 && c && !c.negate && ["GEOIP", "GEOSITE"].includes(c.kind)
    ? c.kind + "," + c.value.toLowerCase()
    : "";
}

export function geoPolicy(policy: LadderPolicy, changes: Record<string, string>) {
  const rules = policy.rules.slice();
  for (const [id, outbound] of Object.entries(changes)) {
    const index = rules.findIndex((r) => single(r) === id);
    if (index !== -1) {
      const old = rules[index]!;
      rules[index] = { ...old, enabled: !!outbound, outbound: outbound || old.outbound };
    } else if (outbound) {
      const [kind, value] = id.split(",") as [string, string];
      const rule: LadderRule = {
        id: "",
        name: title(id),
        enabled: true,
        matchAll: true,
        general: false,
        outbound,
        conditions: [{ kind, value, negate: false }],
      };
      // 域名优先, 不让 IP 解析结果抢先覆盖明确的站点规则
      const firstIp = rules.findIndex((r) => single(r).startsWith("GEOIP,"));
      if (kind === "GEOSITE" && firstIp >= 0) rules.splice(firstIp, 0, rule);
      else rules.push(rule);
    }
  }
  return { ...policy, rules };
}

export function missing(policy: LadderPolicy, counts: Record<string, number>) {
  return policy.rules
    .filter((r) => r.enabled)
    .flatMap((r) => r.conditions)
    .concat(
      (policy.dnsPolicy?.rules ?? [])
        .filter((r) => r.kind === "GEOSITE")
        .map((r) => ({ kind: r.kind, value: r.value, negate: false })),
    )
    .filter((c) => c.kind === "GEOIP" || c.kind === "GEOSITE")
    .map((c) => c.kind + "," + c.value.toLowerCase())
    .filter((id) => !(id in counts));
}
