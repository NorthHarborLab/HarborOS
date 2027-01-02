import {
  parseAppIntent,
  type DesktopHostAcmeChallengeType,
  type DesktopHostAcmeDnsProvider,
  type DesktopHostAcmeProvider,
  type DesktopIssueAcmeCertInput,
  type DesktopOpenParams,
  type DesktopOpenProxyPortIntent,
} from "@mistyberry/desktop-sdk";
import type { Site, SiteDraft } from "./types";

const domainLabelPattern = /^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$/i;
const headerNamePattern = /^[A-Za-z0-9-]+$/;
const forbiddenHeaders = new Set([
  "connection",
  "keep-alive",
  "proxy-authenticate",
  "proxy-authorization",
  "te",
  "trailer",
  "transfer-encoding",
  "upgrade",
  "content-length",
  "host",
]);
const emailPattern = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;
const secretRefPattern =
  /^[A-Za-z0-9\u4e00-\u9fff][A-Za-z0-9\u4e00-\u9fff._-]*(?:\/[A-Za-z0-9\u4e00-\u9fff._-]+)*$/u;

export function proxyIntent(params?: DesktopOpenParams | null) {
  const intent = parseAppIntent(params);
  return intent?.intent === "open-proxy-port" ? intent : undefined;
}

export function splitList(text: string) {
  return [
    ...new Set(
      text
        .split(/[\s,，;；]+/)
        .map((item) => item.trim())
        .filter(Boolean),
    ),
  ];
}

function validateDomain(raw: string, allowWildcard: boolean): string {
  const value = raw.trim();
  if (!value || value.length > 253) {
    throw new Error("请输入有效域名或 IPv4 地址，不含协议、端口或路径");
  }
  if (value.startsWith("*.")) {
    if (!allowWildcard) {
      throw new Error("当前验证方式不支持泛域名，请切换为 DNS-01 验证");
    }
    const suffixParts = value.slice(2).split(".");
    if (suffixParts.length < 2 || suffixParts.some((part) => !domainLabelPattern.test(part))) {
      throw new Error("泛域名必须为 *.example.com 形式");
    }
    return value.toLowerCase();
  }
  if (value.includes("*") || value.split(".").some((part) => !domainLabelPattern.test(part))) {
    throw new Error("请输入有效域名或 IPv4 地址，不含协议、端口或路径");
  }
  return value.toLowerCase();
}

function validateUpstream(raw: string): string {
  const value = raw.trim();
  if (
    !/^https?:\/\/(?:[a-z0-9.-]+|\[[a-f0-9:]+\])(?::[0-9]{1,5})?\/?$/i.test(value) ||
    !URL.canParse(value) ||
    new URL(value).port === "0"
  ) {
    throw new Error("上游地址应为 HTTP 或 HTTPS 源站，不含凭据、路径或参数");
  }
  return value;
}

export function siteDraft(site?: Site, intent?: DesktopOpenProxyPortIntent): SiteDraft {
  return {
    name: site?.name ?? "",
    domain: site?.domain ?? intent?.suggestedDomain ?? "",
    listenPort: site?.listenPort ?? 80,
    upstreamUrl: site?.upstreamUrl ?? (intent ? `http://127.0.0.1:${intent.upstreamPort}` : ""),
    enableTls: site?.enableTls ?? false,
    forceHttps: site?.forceHttps ?? false,
    certificateId: site?.certificateId ?? null,
    enableWebSocket: site?.enableWebSocket ?? true,
    maxBodySizeMb: site?.maxBodySizeMb ?? 50,
    enabled: site?.enabled ?? true,
    description: site?.description ?? null,
    domainAliases: [...(site?.domainAliases ?? [])],
    extraUpstreams: [...(site?.extraUpstreams ?? [])],
    loadBalancingPolicy: site?.loadBalancingPolicy ?? "round_robin",
    connectTimeoutSeconds: site?.connectTimeoutSeconds ?? 10,
    readWriteTimeoutSeconds: site?.readWriteTimeoutSeconds ?? 60,
    tlsSkipVerify: site?.tlsSkipVerify ?? false,
    preserveHostHeader: site?.preserveHostHeader ?? true,
    disableBuffering: site?.disableBuffering ?? false,
    enableHttp3: site?.enableHttp3 ?? false,
    enableCompression: site?.enableCompression ?? true,
    enableHsts: site?.enableHsts ?? false,
    allowCidrs: [...(site?.allowCidrs ?? [])],
    denyCidrs: [...(site?.denyCidrs ?? [])],
    cors: {
      enabled: site?.cors?.enabled ?? false,
      allowOrigins: [...(site?.cors?.allowOrigins ?? ["*"])],
      allowMethods: [...(site?.cors?.allowMethods ?? ["GET", "POST", "PUT", "DELETE", "OPTIONS"])],
      allowHeaders: [...(site?.cors?.allowHeaders ?? ["Authorization", "Content-Type"])],
      allowCredentials: site?.cors?.allowCredentials ?? false,
    },
    requestHeaders: (site?.requestHeaders ?? []).map((item) => ({ ...item })),
    responseHeaders: (site?.responseHeaders ?? []).map((item) => ({ ...item })),
    routes: (site?.routes ?? []).map((item) => ({
      ...item,
      upstreams: [...item.upstreams],
    })),
  };
}

export function siteInput(draft: SiteDraft): SiteDraft {
  const name = draft.name.trim();
  if (!name) throw new Error("请输入站点名称");
  const domain = validateDomain(draft.domain, true);
  const upstreamUrl = validateUpstream(draft.upstreamUrl);
  if (!Number.isInteger(draft.listenPort) || draft.listenPort < 1 || draft.listenPort > 65535) {
    throw new Error("监听端口必须为 1 至 65535 的整数");
  }
  if (draft.forceHttps && draft.enableTls && draft.listenPort === 80) {
    throw new Error("强制 HTTPS 需要使用非 80 端口");
  }
  if (
    !Number.isInteger(draft.maxBodySizeMb) ||
    draft.maxBodySizeMb < 1 ||
    draft.maxBodySizeMb > 65536
  ) {
    throw new Error("请求体上限必须为 1 至 65536 MB 的整数");
  }
  if (
    !Number.isInteger(draft.connectTimeoutSeconds) ||
    draft.connectTimeoutSeconds < 1 ||
    draft.connectTimeoutSeconds > 300
  ) {
    throw new Error("连接超时必须为 1 至 300 秒的整数");
  }
  if (
    !Number.isInteger(draft.readWriteTimeoutSeconds) ||
    draft.readWriteTimeoutSeconds < 1 ||
    draft.readWriteTimeoutSeconds > 3600
  ) {
    throw new Error("读写超时必须为 1 至 3600 秒的整数");
  }
  const domainAliases = [
    ...new Set(draft.domainAliases.map((d) => validateDomain(d, true))),
  ].filter((d) => d !== domain);
  const extraUpstreams = [...new Set(draft.extraUpstreams.map(validateUpstream))].filter(
    (u) => u !== upstreamUrl,
  );
  const validateHeaders = (headers: SiteDraft["requestHeaders"], label: string) =>
    headers
      .filter((item) => item.name.trim() || item.value.trim())
      .map((item) => {
        const key = item.name.trim();
        const value = item.value.trim();
        if (!headerNamePattern.test(key) || forbiddenHeaders.has(key.toLowerCase())) {
          throw new Error(`${label}名称不合法或属于受保护头部：${key}`);
        }
        if (!value || /[\0\r\n"';{}$\\]/.test(value)) {
          throw new Error(`${label} ${key} 的值包含非法控制字符或注入符号`);
        }
        return { name: key, value };
      });
  const requestHeaders = validateHeaders(draft.requestHeaders, "请求头");
  const responseHeaders = validateHeaders(draft.responseHeaders, "响应头");
  const routes = draft.routes.map((route) => {
    const prefix = route.pathPrefix.trim();
    if (!prefix.startsWith("/") || prefix.includes("..") || /[\s;{}'"\\$?#]/.test(prefix)) {
      throw new Error(`子路由前缀不合法：${prefix}`);
    }
    const upstreams = [...new Set(route.upstreams.map(validateUpstream))];
    if (!upstreams.length) {
      throw new Error(`子路由 ${prefix} 至少需要一个上游地址`);
    }
    return {
      pathPrefix: prefix.length > 1 && prefix.endsWith("/") ? prefix.slice(0, -1) : prefix,
      upstreams,
      stripPrefix: Boolean(route.stripPrefix),
      enableWebSocket: route.enableWebSocket ?? true,
      disableBuffering: Boolean(route.disableBuffering),
    };
  });
  const allowOrigins = (draft.cors.allowOrigins ?? []).map((item) => item.trim()).filter(Boolean);
  if (draft.cors.enabled && draft.cors.allowCredentials && allowOrigins.includes("*")) {
    throw new Error("启用 CORS 凭据时不允许使用通配源 *");
  }
  return {
    ...draft,
    name,
    domain,
    upstreamUrl,
    domainAliases,
    extraUpstreams,
    requestHeaders,
    responseHeaders,
    routes,
    allowCidrs: draft.allowCidrs.map((item) => item.trim()).filter(Boolean),
    denyCidrs: draft.denyCidrs.map((item) => item.trim()).filter(Boolean),
    cors: {
      ...draft.cors,
      allowOrigins: allowOrigins.length ? allowOrigins : ["*"],
      allowMethods: (draft.cors.allowMethods ?? [])
        .map((m) => m.trim().toUpperCase())
        .filter(Boolean),
      allowHeaders: (draft.cors.allowHeaders ?? []).map((h) => h.trim()).filter(Boolean),
    },
    description: draft.description?.trim() || null,
    forceHttps: draft.enableTls && draft.forceHttps,
    enableHttp3: draft.enableTls && draft.enableHttp3,
    enableHsts: draft.enableTls && draft.enableHsts,
    certificateId: draft.enableTls ? draft.certificateId : null,
  };
}

export function selfSignedInput(name: string, san: string, validityDays: number) {
  const domains = splitList(san);
  if (!name.trim() || !domains.length) throw new Error("请填写证书名称及至少一个域名或 IP 地址");
  if (domains.length > 100) throw new Error("SAN 最多允许 100 个域名或 IP 地址");
  if (!Number.isInteger(validityDays) || validityDays < 1 || validityDays > 3650)
    throw new Error("有效期必须为 1 至 3650 天的整数");
  return { name: name.trim(), domains, validityDays };
}

export function acmeCertInput(params: {
  name: string;
  domainsText: string;
  email: string;
  provider: DesktopHostAcmeProvider;
  challengeType: DesktopHostAcmeChallengeType;
  dnsProvider: DesktopHostAcmeDnsProvider;
  dnsSecretReference: string;
  autoRenew: boolean;
  renewBeforeDays: number;
}): DesktopIssueAcmeCertInput {
  const name = params.name.trim();
  const email = params.email.trim();
  if (!name) throw new Error("请输入证书名称");
  if (!emailPattern.test(email)) throw new Error("请输入有效的 ACME 联系邮箱");
  const allowWildcard = params.challengeType === "dns-01";
  const rawDomains = splitList(params.domainsText);
  if (!rawDomains.length) throw new Error("请填写至少一个需要签发证书的域名");
  const domains = [...new Set(rawDomains.map((item) => validateDomain(item, allowWildcard)))];
  if (domains.length > 100) throw new Error("单张 ACME 证书最多允许 100 个域名");
  if (
    !Number.isInteger(params.renewBeforeDays) ||
    params.renewBeforeDays < 1 ||
    params.renewBeforeDays > 89
  ) {
    throw new Error("提前续期天数必须为 1 至 89 的整数");
  }
  const secretRef = params.dnsSecretReference.trim();
  if (allowWildcard) {
    if (
      !secretRef ||
      secretRef.length > 256 ||
      !secretRefPattern.test(secretRef) ||
      secretRef.split("/").some((segment) => segment === "." || segment === "..")
    ) {
      throw new Error("DNS-01 验证必须选择或填写有效的密钥库引用路径");
    }
  }
  return {
    name,
    domains,
    email,
    provider: params.provider,
    challengeType: params.challengeType,
    dnsProvider: allowWildcard ? params.dnsProvider : null,
    dnsSecretReference: allowWildcard ? secretRef : null,
    autoRenew: params.autoRenew,
    renewBeforeDays: params.renewBeforeDays,
  };
}

export function pemInput(name: string, certificatePem: string, privateKeyPem: string) {
  if (!name.trim()) throw new Error("请输入证书名称");
  if (
    !/-----BEGIN CERTIFICATE-----[\s\S]+-----END CERTIFICATE-----/.test(certificatePem) ||
    !/-----BEGIN ((?:RSA |EC )?PRIVATE KEY)-----[\s\S]+-----END \1-----/.test(privateKeyPem)
  )
    throw new Error("请粘贴完整的 PEM 证书与对应的未加密私钥");
  return {
    name: name.trim(),
    certificatePem: certificatePem.trim(),
    privateKeyPem: privateKeyPem.trim(),
  };
}
