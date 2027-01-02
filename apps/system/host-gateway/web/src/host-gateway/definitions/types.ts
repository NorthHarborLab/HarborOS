import type {
  createDesktopClient,
  DesktopHostAcmeChallengeType,
  DesktopHostAcmeDnsProvider,
  DesktopHostAcmeProvider,
  DesktopHostHeaderRule,
  DesktopHostLoadBalancingPolicy,
  DesktopHostProxyCorsPolicy,
  DesktopHostProxyRoute,
  DesktopHostProxySite,
  DesktopHostTlsCertificate,
  DesktopIssueAcmeCertInput,
  DesktopOpenProxyPortIntent,
  DesktopSaveHostProxySiteInput,
} from "@mistyberry/desktop-sdk";

export type Client = ReturnType<typeof createDesktopClient>;
export type Site = DesktopHostProxySite;
export type Certificate = DesktopHostTlsCertificate;
export type HeaderRule = DesktopHostHeaderRule;
export type ProxyRouteDraft = Required<DesktopHostProxyRoute>;
export type CorsDraft = Required<DesktopHostProxyCorsPolicy>;
export type SiteDraft = Required<DesktopSaveHostProxySiteInput> & {
  domainAliases: string[];
  extraUpstreams: string[];
  loadBalancingPolicy: DesktopHostLoadBalancingPolicy;
  allowCidrs: string[];
  denyCidrs: string[];
  cors: CorsDraft;
  requestHeaders: HeaderRule[];
  responseHeaders: HeaderRule[];
  routes: ProxyRouteDraft[];
};
export type SiteEditorAutoAcme = {
  enabled: boolean;
  email: string;
  provider: DesktopHostAcmeProvider;
  challengeType: DesktopHostAcmeChallengeType;
  dnsProvider: DesktopHostAcmeDnsProvider;
  dnsSecretReference: string;
  autoRenew: boolean;
  renewBeforeDays: number;
};
export type Tab = "sites" | "certificates" | "preview";
export type CertificateDialogKind = "acme" | "generate" | "import";
export type Dialog =
  | { kind: "site"; site?: Site; intent?: DesktopOpenProxyPortIntent }
  | { kind: CertificateDialogKind }
  | { kind: "deleteSite" | "toggle"; target: Site }
  | { kind: "deleteCertificate" | "toggleAutoRenew"; target: Certificate };
export type Confirmation = Extract<Dialog, { target: Site | Certificate }>;
export type {
  DesktopHostAcmeChallengeType as AcmeChallengeType,
  DesktopHostAcmeDnsProvider as AcmeDnsProvider,
  DesktopHostAcmeProvider as AcmeProvider,
  DesktopHostGatewayEngine as Engine,
  DesktopHostGatewayOverview as Overview,
  DesktopIssueAcmeCertInput as AcmeIssueInput,
  DesktopHostLoadBalancingPolicy as LoadBalancingPolicy,
} from "@mistyberry/desktop-sdk";
export type SaveSitePayload = {
  draft: SiteDraft;
  autoAcme?: DesktopIssueAcmeCertInput;
};
