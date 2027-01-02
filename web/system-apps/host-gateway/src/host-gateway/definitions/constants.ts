export const engines = {
  builtin: "MistyBerry 内置 (.NET)",
  caddy: "Caddy",
  nginx: "Nginx",
} as const;

export const loadBalancingPolicies = [
  { id: "round_robin", label: "轮询 (round_robin)" },
  { id: "least_conn", label: "最少连接 (least_conn)" },
  { id: "ip_hash", label: "IP 哈希 (ip_hash)" },
] as const;

export const acmeProviders = [
  { id: "letsencrypt", label: "Let's Encrypt 正式环境" },
  { id: "letsencrypt-staging", label: "Let's Encrypt 测试环境 (Staging)" },
] as const;

export const acmeChallengeTypes = [
  { id: "http-01", label: "HTTP-01 自动路径验证" },
  { id: "dns-01", label: "DNS-01 域名解析验证（支持泛域名）" },
] as const;

export const acmeDnsProviders = [
  { id: "cloudflare", label: "Cloudflare DNS" },
  { id: "aliyun", label: "阿里云云解析" },
  { id: "dnspod", label: "腾讯云 DNSPod" },
] as const;

export const tabs = [
  { id: "sites", label: "反向代理站点" },
  { id: "certificates", label: "SSL 证书库" },
  { id: "preview", label: "网关配置预览" },
] as const;
