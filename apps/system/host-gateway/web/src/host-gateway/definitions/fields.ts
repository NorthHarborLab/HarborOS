import {
  parseAppIntent,
  type DesktopHostAcmeChallengeType,
  type DesktopHostAcmeDnsProvider,
  type DesktopHostAcmeProvider,
  type DesktopIssueAcmeCertInput,
  type DesktopOpenParams,
  type DesktopOpenProxyPortIntent,
} from "@mistyberry/desktop-sdk";
import { t } from "../i18n";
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
    throw new Error(t("valInvalidDomain"));
  }
  if (value.startsWith("*.")) {
    if (!allowWildcard) {
      throw new Error(t("valWildcardNeedsDns01"));
    }
    const suffixParts = value.slice(2).split(".");
    if (suffixParts.length < 2 || suffixParts.some((part) => !domainLabelPattern.test(part))) {
      throw new Error(t("valWildcardFormat"));
    }
    return value.toLowerCase();
  }
  if (value.includes("*") || value.split(".").some((part) => !domainLabelPattern.test(part))) {
    throw new Error(t("valInvalidDomain"));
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
    throw new Error(t("valInvalidUpstream"));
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
  if (!name) throw new Error(t("valEnterSiteName"));
  const domain = validateDomain(draft.domain, true);
  const upstreamUrl = validateUpstream(draft.upstreamUrl);
  if (!Number.isInteger(draft.listenPort) || draft.listenPort < 1 || draft.listenPort > 65535) {
    throw new Error(t("valListenPortRange"));
  }
  if (draft.forceHttps && draft.enableTls && draft.listenPort === 80) {
    throw new Error(t("valForceHttpsPort"));
  }
  if (
    !Number.isInteger(draft.maxBodySizeMb) ||
    draft.maxBodySizeMb < 1 ||
    draft.maxBodySizeMb > 65536
  ) {
    throw new Error(t("valMaxBodyRange"));
  }
  if (
    !Number.isInteger(draft.connectTimeoutSeconds) ||
    draft.connectTimeoutSeconds < 1 ||
    draft.connectTimeoutSeconds > 300
  ) {
    throw new Error(t("valConnectTimeoutRange"));
  }
  if (
    !Number.isInteger(draft.readWriteTimeoutSeconds) ||
    draft.readWriteTimeoutSeconds < 1 ||
    draft.readWriteTimeoutSeconds > 3600
  ) {
    throw new Error(t("valReadWriteTimeoutRange"));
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
          throw new Error(t("valInvalidHeaderName", { label, key }));
        }
        if (!value || /[\0\r\n"';{}$\\]/.test(value)) {
          throw new Error(t("valInvalidHeaderValue", { label, key }));
        }
        return { name: key, value };
      });
  const requestHeaders = validateHeaders(draft.requestHeaders, t("valHeaderLabelReq"));
  const responseHeaders = validateHeaders(draft.responseHeaders, t("valHeaderLabelRes"));
  const routes = draft.routes.map((route) => {
    const prefix = route.pathPrefix.trim();
    if (!prefix.startsWith("/") || prefix.includes("..") || /[\s;{}'"\\$?#]/.test(prefix)) {
      throw new Error(t("valInvalidRoutePrefix", { prefix }));
    }
    const upstreams = [...new Set(route.upstreams.map(validateUpstream))];
    if (!upstreams.length) {
      throw new Error(t("valRouteNeedsUpstream", { prefix }));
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
    throw new Error(t("valCorsWildcardCredentials"));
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
  if (!name.trim() || !domains.length) throw new Error(t("valSelfSignedRequired"));
  if (domains.length > 100) throw new Error(t("valSanLimit"));
  if (!Number.isInteger(validityDays) || validityDays < 1 || validityDays > 3650) {
    throw new Error(t("valValidityDaysRange"));
  }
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
  if (!name) throw new Error(t("valEnterCertName"));
  if (!emailPattern.test(email)) throw new Error(t("valInvalidAcmeEmail"));
  const allowWildcard = params.challengeType === "dns-01";
  const rawDomains = splitList(params.domainsText);
  if (!rawDomains.length) throw new Error(t("valAcmeDomainRequired"));
  const domains = [...new Set(rawDomains.map((item) => validateDomain(item, allowWildcard)))];
  if (domains.length > 100) throw new Error(t("valAcmeDomainLimit"));
  if (
    !Number.isInteger(params.renewBeforeDays) ||
    params.renewBeforeDays < 1 ||
    params.renewBeforeDays > 89
  ) {
    throw new Error(t("valRenewBeforeRange"));
  }
  const secretRef = params.dnsSecretReference.trim();
  if (allowWildcard) {
    if (
      !secretRef ||
      secretRef.length > 256 ||
      !secretRefPattern.test(secretRef) ||
      secretRef.split("/").some((segment) => segment === "." || segment === "..")
    ) {
      throw new Error(t("valDns01SecretRef"));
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
  if (!name.trim()) throw new Error(t("valEnterCertName"));
  if (
    !/-----BEGIN CERTIFICATE-----[\s\S]+-----END CERTIFICATE-----/.test(certificatePem) ||
    !/-----BEGIN ((?:RSA |EC )?PRIVATE KEY)-----[\s\S]+-----END \1-----/.test(privateKeyPem)
  ) {
    throw new Error(t("valPemRequired"));
  }
  return {
    name: name.trim(),
    certificatePem: certificatePem.trim(),
    privateKeyPem: privateKeyPem.trim(),
  };
}
