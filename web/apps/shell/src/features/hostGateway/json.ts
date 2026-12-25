import type {
  DesktopGatewaySecretOption,
  DesktopHostGatewayApplyResult,
  DesktopHostGatewayConfigPreview,
  DesktopHostGatewayDeletion,
  DesktopHostGatewayOverview,
  DesktopHostGatewayRenewalSchedule,
  DesktopHostHeaderRule,
  DesktopHostProxyCorsPolicy,
  DesktopHostProxyRoute,
  DesktopHostProxySite,
  DesktopHostTlsCertificate,
} from "@desktop/contracts";
import { record, text, flag, integer, list, choice } from "../hostShared/json";

function parseHeaderRule(value: unknown): DesktopHostHeaderRule {
  const item = record(value);
  return { name: text(item.name), value: text(item.value) };
}
function parseCors(value: unknown): Required<DesktopHostProxyCorsPolicy> {
  if (!value || typeof value !== "object") {
    return {
      enabled: false,
      allowOrigins: [],
      allowMethods: [],
      allowHeaders: [],
      allowCredentials: false,
    };
  }
  const item = record(value);
  return {
    enabled: item.enabled === undefined ? false : flag(item.enabled),
    allowOrigins: item.allowOrigins == null ? [] : list(item.allowOrigins, text),
    allowMethods: item.allowMethods == null ? [] : list(item.allowMethods, text),
    allowHeaders: item.allowHeaders == null ? [] : list(item.allowHeaders, text),
    allowCredentials: item.allowCredentials === undefined ? false : flag(item.allowCredentials),
  };
}
function parseRoute(value: unknown): Required<DesktopHostProxyRoute> {
  const item = record(value);
  return {
    pathPrefix: text(item.pathPrefix),
    upstreams: list(item.upstreams, text),
    stripPrefix: item.stripPrefix === undefined ? false : flag(item.stripPrefix),
    enableWebSocket: item.enableWebSocket === undefined ? true : flag(item.enableWebSocket),
    disableBuffering: item.disableBuffering === undefined ? false : flag(item.disableBuffering),
  };
}
function parseSecretOption(value: unknown): DesktopGatewaySecretOption {
  const item = record(value);
  return {
    reference: text(item.reference),
    label: text(item.label),
    path: text(item.path),
  };
}
export function parseProxySite(value: unknown): DesktopHostProxySite {
  const item = record(value);
  return {
    id: text(item.id),
    name: text(item.name),
    domain: text(item.domain),
    listenPort: integer(item.listenPort),
    upstreamUrl: text(item.upstreamUrl),
    enableTls: flag(item.enableTls),
    forceHttps: flag(item.forceHttps),
    certificateId: item.certificateId === null ? null : text(item.certificateId),
    certificateName: item.certificateName === null ? null : text(item.certificateName),
    enableWebSocket: flag(item.enableWebSocket),
    maxBodySizeMb: integer(item.maxBodySizeMb),
    enabled: flag(item.enabled),
    description: item.description === null ? null : text(item.description),
    version: integer(item.version),
    updatedAt: text(item.updatedAt),
    domainAliases: item.domainAliases == null ? [] : list(item.domainAliases, text),
    extraUpstreams: item.extraUpstreams == null ? [] : list(item.extraUpstreams, text),
    loadBalancingPolicy:
      item.loadBalancingPolicy === undefined
        ? "round_robin"
        : choice(item.loadBalancingPolicy, "round_robin", "least_conn", "ip_hash"),
    connectTimeoutSeconds:
      item.connectTimeoutSeconds === undefined ? 10 : integer(item.connectTimeoutSeconds),
    readWriteTimeoutSeconds:
      item.readWriteTimeoutSeconds === undefined ? 60 : integer(item.readWriteTimeoutSeconds),
    tlsSkipVerify: item.tlsSkipVerify === undefined ? false : flag(item.tlsSkipVerify),
    preserveHostHeader:
      item.preserveHostHeader === undefined ? true : flag(item.preserveHostHeader),
    disableBuffering: item.disableBuffering === undefined ? false : flag(item.disableBuffering),
    enableHttp3: item.enableHttp3 === undefined ? false : flag(item.enableHttp3),
    enableCompression: item.enableCompression === undefined ? true : flag(item.enableCompression),
    enableHsts: item.enableHsts === undefined ? false : flag(item.enableHsts),
    allowCidrs: item.allowCidrs == null ? [] : list(item.allowCidrs, text),
    denyCidrs: item.denyCidrs == null ? [] : list(item.denyCidrs, text),
    cors: parseCors(item.cors),
    requestHeaders: item.requestHeaders == null ? [] : list(item.requestHeaders, parseHeaderRule),
    responseHeaders:
      item.responseHeaders == null ? [] : list(item.responseHeaders, parseHeaderRule),
    routes: item.routes == null ? [] : list(item.routes, parseRoute),
  };
}
export function parseTlsCertificate(value: unknown): DesktopHostTlsCertificate {
  const item = record(value);
  return {
    id: text(item.id),
    name: text(item.name),
    domains: list(item.domains, text),
    sourceKind: choice(item.sourceKind, "self-signed", "imported", "acme"),
    issuer: text(item.issuer),
    subject: text(item.subject),
    thumbprintSha256: text(item.thumbprintSha256),
    notBefore: text(item.notBefore),
    notAfter: text(item.notAfter),
    daysRemaining: integer(item.daysRemaining),
    isExpired: flag(item.isExpired),
    version: integer(item.version),
    createdAt: text(item.createdAt),
    autoRenew: item.autoRenew === undefined ? false : flag(item.autoRenew),
    renewBeforeDays: item.renewBeforeDays === undefined ? 30 : integer(item.renewBeforeDays),
    acmeProvider:
      item.acmeProvider == null
        ? null
        : choice(item.acmeProvider, "letsencrypt", "letsencrypt-staging"),
    acmeEmail: item.acmeEmail == null ? null : text(item.acmeEmail),
    acmeChallengeType:
      item.acmeChallengeType == null ? null : choice(item.acmeChallengeType, "http-01", "dns-01"),
    acmeDnsProvider:
      item.acmeDnsProvider == null
        ? null
        : choice(item.acmeDnsProvider, "cloudflare", "aliyun", "dnspod"),
    acmeDnsSecretReference:
      item.acmeDnsSecretReference == null ? null : text(item.acmeDnsSecretReference),
    lastRenewedAt: item.lastRenewedAt == null ? null : text(item.lastRenewedAt),
    lastRenewalError: item.lastRenewalError == null ? null : text(item.lastRenewalError),
  };
}
export function parseGatewayOverview(value: unknown): DesktopHostGatewayOverview {
  const item = record(value);
  return {
    canManage: flag(item.canManage),
    hostAgentConnected: flag(item.hostAgentConnected),
    builtinInstalled: item.builtinInstalled === undefined ? true : flag(item.builtinInstalled),
    builtinVersion:
      item.builtinVersion === undefined ? ".NET 11 Kestrel" : text(item.builtinVersion),
    builtinActive: item.builtinActive === undefined ? false : flag(item.builtinActive),
    builtinListeningPorts:
      item.builtinListeningPorts == null ? [] : list(item.builtinListeningPorts, integer),
    caddyInstalled: flag(item.caddyInstalled),
    caddyVersion: item.caddyVersion === null ? null : text(item.caddyVersion),
    caddyActive: flag(item.caddyActive),
    nginxInstalled: flag(item.nginxInstalled),
    nginxVersion: item.nginxVersion === null ? null : text(item.nginxVersion),
    nginxActive: flag(item.nginxActive),
    preferredEngine: choice(item.preferredEngine, "builtin", "caddy", "nginx"),
    sites: list(item.sites, parseProxySite),
    certificates: list(item.certificates, parseTlsCertificate),
    secretOptions: item.secretOptions == null ? [] : list(item.secretOptions, parseSecretOption),
  };
}
export function parseGatewayConfigPreview(value: unknown): DesktopHostGatewayConfigPreview {
  const item = record(value);
  return {
    engine: choice(item.engine, "builtin", "caddy", "nginx"),
    configFileTarget: text(item.configFileTarget),
    content: text(item.content),
    activeSiteCount: integer(item.activeSiteCount),
  };
}
export function parseGatewayApplyResult(value: unknown): DesktopHostGatewayApplyResult {
  const item = record(value);
  return {
    applied: flag(item.applied),
    engine: choice(item.engine, "builtin", "caddy", "nginx"),
    reloaded: flag(item.reloaded),
    message: text(item.message),
  };
}
export function parseGatewayDeletion(value: unknown): DesktopHostGatewayDeletion {
  const item = record(value);
  return {
    deleted: choice(item.deleted, true),
  };
}
export function parseGatewayRenewalSchedule(value: unknown): DesktopHostGatewayRenewalSchedule {
  const item = record(value);
  return {
    enabled: flag(item.enabled),
    scheduleKind: choice(item.scheduleKind, "interval", "cron"),
    intervalSeconds: integer(item.intervalSeconds),
    cronExpression: item.cronExpression == null ? null : text(item.cronExpression),
    timeZoneId: text(item.timeZoneId),
    defaultRenewBeforeDays: integer(item.defaultRenewBeforeDays),
    revision: text(item.revision),
    updatedAtUtc: text(item.updatedAtUtc),
    nextRunAt: item.nextRunAt == null ? null : text(item.nextRunAt),
    lastAttemptAt: item.lastAttemptAt == null ? null : text(item.lastAttemptAt),
    lastSucceededAt: item.lastSucceededAt == null ? null : text(item.lastSucceededAt),
    lastStatus: item.lastStatus == null ? null : text(item.lastStatus),
    lastErrorMessage: item.lastErrorMessage == null ? null : text(item.lastErrorMessage),
    synced: typeof item.synced === "boolean" ? item.synced : undefined,
  };
}
