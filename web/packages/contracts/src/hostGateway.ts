export interface DesktopHostHeaderRule {
  name: string;
  value: string;
}
export interface DesktopHostProxyCorsPolicy {
  enabled?: boolean;
  allowOrigins?: string[] | null;
  allowMethods?: string[] | null;
  allowHeaders?: string[] | null;
  allowCredentials?: boolean;
}
export interface DesktopHostProxyRoute {
  pathPrefix: string;
  upstreams: string[];
  stripPrefix?: boolean;
  enableWebSocket?: boolean;
  disableBuffering?: boolean;
}
export interface DesktopGatewaySecretOption {
  reference: string;
  label: string;
  path: string;
}
export type DesktopHostLoadBalancingPolicy = "round_robin" | "least_conn" | "ip_hash";
export type DesktopHostAcmeProvider = "letsencrypt" | "letsencrypt-staging";
export type DesktopHostAcmeChallengeType = "http-01" | "dns-01";
export type DesktopHostAcmeDnsProvider = "cloudflare" | "aliyun" | "dnspod";
export interface DesktopHostProxySite {
  id: string;
  name: string;
  domain: string;
  listenPort: number;
  upstreamUrl: string;
  enableTls: boolean;
  forceHttps: boolean;
  certificateId: string | null;
  certificateName: string | null;
  enableWebSocket: boolean;
  maxBodySizeMb: number;
  enabled: boolean;
  description: string | null;
  version: number;
  updatedAt: string;
  domainAliases: string[];
  extraUpstreams: string[];
  loadBalancingPolicy: DesktopHostLoadBalancingPolicy;
  connectTimeoutSeconds: number;
  readWriteTimeoutSeconds: number;
  tlsSkipVerify: boolean;
  preserveHostHeader: boolean;
  disableBuffering: boolean;
  enableHttp3: boolean;
  enableCompression: boolean;
  enableHsts: boolean;
  allowCidrs: string[];
  denyCidrs: string[];
  cors: Required<DesktopHostProxyCorsPolicy>;
  requestHeaders: DesktopHostHeaderRule[];
  responseHeaders: DesktopHostHeaderRule[];
  routes: Required<DesktopHostProxyRoute>[];
}
export interface DesktopHostTlsCertificate {
  id: string;
  name: string;
  domains: string[];
  sourceKind: "self-signed" | "imported" | "acme";
  issuer: string;
  subject: string;
  thumbprintSha256: string;
  notBefore: string;
  notAfter: string;
  daysRemaining: number;
  isExpired: boolean;
  version: number;
  createdAt: string;
  autoRenew: boolean;
  renewBeforeDays: number;
  acmeProvider: DesktopHostAcmeProvider | null;
  acmeEmail: string | null;
  acmeChallengeType: DesktopHostAcmeChallengeType | null;
  acmeDnsProvider: DesktopHostAcmeDnsProvider | null;
  acmeDnsSecretReference: string | null;
  lastRenewedAt: string | null;
  lastRenewalError: string | null;
}
export interface DesktopHostGatewayOverview {
  canManage: boolean;
  hostAgentConnected: boolean;
  builtinInstalled: boolean;
  builtinVersion: string;
  builtinActive: boolean;
  builtinListeningPorts: number[];
  caddyInstalled: boolean;
  caddyVersion: string | null;
  caddyActive: boolean;
  nginxInstalled: boolean;
  nginxVersion: string | null;
  nginxActive: boolean;
  preferredEngine: DesktopHostGatewayEngine;
  sites: DesktopHostProxySite[];
  certificates: DesktopHostTlsCertificate[];
  secretOptions: DesktopGatewaySecretOption[];
}
export interface DesktopHostGatewayConfigPreview {
  engine: DesktopHostGatewayEngine;
  configFileTarget: string;
  content: string;
  activeSiteCount: number;
}
export interface DesktopHostGatewayApplyResult {
  applied: boolean;
  engine: DesktopHostGatewayEngine;
  reloaded: boolean;
  message: string;
}
export interface DesktopHostGatewayDeletion {
  deleted: true;
}
export type DesktopHostGatewayEngine = "builtin" | "caddy" | "nginx";
export interface DesktopSaveHostProxySiteInput {
  name: string;
  domain: string;
  listenPort: number;
  upstreamUrl: string;
  enableTls?: boolean;
  forceHttps?: boolean;
  certificateId?: string | null;
  enableWebSocket?: boolean;
  maxBodySizeMb?: number;
  enabled?: boolean;
  description?: string | null;
  domainAliases?: string[] | null;
  extraUpstreams?: string[] | null;
  loadBalancingPolicy?: DesktopHostLoadBalancingPolicy;
  connectTimeoutSeconds?: number;
  readWriteTimeoutSeconds?: number;
  tlsSkipVerify?: boolean;
  preserveHostHeader?: boolean;
  disableBuffering?: boolean;
  enableHttp3?: boolean;
  enableCompression?: boolean;
  enableHsts?: boolean;
  allowCidrs?: string[] | null;
  denyCidrs?: string[] | null;
  cors?: DesktopHostProxyCorsPolicy | null;
  requestHeaders?: DesktopHostHeaderRule[] | null;
  responseHeaders?: DesktopHostHeaderRule[] | null;
  routes?: DesktopHostProxyRoute[] | null;
}
export interface DesktopGenerateSelfSignedCertInput {
  name: string;
  domains: string[];
  validityDays?: number;
}
export interface DesktopImportTlsCertInput {
  name: string;
  certificatePem: string;
  privateKeyPem: string;
}
export interface DesktopIssueAcmeCertInput {
  name: string;
  domains: string[];
  email: string;
  provider?: DesktopHostAcmeProvider;
  challengeType?: DesktopHostAcmeChallengeType;
  dnsProvider?: DesktopHostAcmeDnsProvider | null;
  dnsSecretReference?: string | null;
  autoRenew?: boolean;
  renewBeforeDays?: number;
}
export interface DesktopUpdateCertRenewalInput {
  autoRenew: boolean;
  renewBeforeDays: number;
  version: number;
}
export interface DesktopHostGatewayRenewalSchedule {
  enabled: boolean;
  scheduleKind: "interval" | "cron";
  intervalSeconds: number;
  cronExpression: string | null;
  timeZoneId: string;
  defaultRenewBeforeDays: number;
  revision: string;
  updatedAtUtc: string;
  nextRunAt?: string | null;
  lastAttemptAt?: string | null;
  lastSucceededAt?: string | null;
  lastStatus?: string | null;
  lastErrorMessage?: string | null;
  synced?: boolean;
}
export interface DesktopUpdateHostGatewayRenewalScheduleInput {
  enabled: boolean;
  scheduleKind: "interval" | "cron";
  intervalSeconds: number;
  cronExpression: string | null;
  timeZoneId: string;
  defaultRenewBeforeDays: number;
  revision?: string | null;
}
export interface DesktopHostGateway {
  overview(): Promise<DesktopHostGatewayOverview>;
  renewalSchedule(): Promise<DesktopHostGatewayRenewalSchedule>;
  updateRenewalSchedule(
    input: DesktopUpdateHostGatewayRenewalScheduleInput,
  ): Promise<DesktopHostGatewayRenewalSchedule>;
  createSite(input: DesktopSaveHostProxySiteInput): Promise<DesktopHostProxySite>;
  updateSite(
    id: string,
    input: DesktopSaveHostProxySiteInput & { version: number },
  ): Promise<DesktopHostProxySite>;
  deleteSite(id: string, version: number): Promise<DesktopHostGatewayDeletion>;
  generateSelfSigned(input: DesktopGenerateSelfSignedCertInput): Promise<DesktopHostTlsCertificate>;
  importCertificate(input: DesktopImportTlsCertInput): Promise<DesktopHostTlsCertificate>;
  issueAcme(input: DesktopIssueAcmeCertInput): Promise<DesktopHostTlsCertificate>;
  renewCertificate(id: string, version?: number): Promise<DesktopHostTlsCertificate>;
  updateCertificateRenewal(
    id: string,
    input: DesktopUpdateCertRenewalInput,
  ): Promise<DesktopHostTlsCertificate>;
  deleteCertificate(id: string, version: number): Promise<DesktopHostGatewayDeletion>;
  renderConfig(engine: DesktopHostGatewayEngine): Promise<DesktopHostGatewayConfigPreview>;
  apply(engine: DesktopHostGatewayEngine): Promise<DesktopHostGatewayApplyResult>;
}
export type DesktopHostGatewayMethod = `hostGateway.${keyof DesktopHostGateway}`;
