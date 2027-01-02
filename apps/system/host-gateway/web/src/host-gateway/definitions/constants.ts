import type {
  DesktopHostAcmeChallengeType,
  DesktopHostAcmeDnsProvider,
  DesktopHostAcmeProvider,
  DesktopHostGatewayEngine,
  DesktopHostLoadBalancingPolicy,
} from "@mistyberry/desktop-sdk";
import { t } from "../i18n";

export const engineKeys: readonly DesktopHostGatewayEngine[] = ["builtin", "caddy", "nginx"];

export const engines: Record<DesktopHostGatewayEngine, string> = {
  get builtin() {
    return t("engineBuiltin");
  },
  caddy: "Caddy",
  nginx: "Nginx",
};

export function engineLabel(engine: DesktopHostGatewayEngine): string {
  if (engine === "builtin") return t("engineBuiltin");
  return engine === "caddy" ? "Caddy" : "Nginx";
}

export function engineShortLabel(engine: DesktopHostGatewayEngine): string {
  if (engine === "builtin") return t("engineBuiltinShort");
  return engineLabel(engine);
}

export function engineApplyLabel(engine: DesktopHostGatewayEngine): string {
  if (engine === "builtin") return t("engineBuiltinTarget");
  return engineLabel(engine);
}

export function getLoadBalancingPolicies(): ReadonlyArray<{
  id: DesktopHostLoadBalancingPolicy;
  label: string;
}> {
  return [
    { id: "round_robin", label: t("lbRoundRobin") },
    { id: "least_conn", label: t("lbLeastConn") },
    { id: "ip_hash", label: t("lbIpHash") },
  ];
}

export function getAcmeProviders(): ReadonlyArray<{
  id: DesktopHostAcmeProvider;
  label: string;
}> {
  return [
    { id: "letsencrypt", label: t("acmeLetsEncryptProd") },
    { id: "letsencrypt-staging", label: t("acmeLetsEncryptStaging") },
  ];
}

export function getAcmeChallengeTypes(): ReadonlyArray<{
  id: DesktopHostAcmeChallengeType;
  label: string;
}> {
  return [
    { id: "http-01", label: t("challengeHttp01") },
    { id: "dns-01", label: t("challengeDns01") },
  ];
}

export function getAcmeDnsProviders(): ReadonlyArray<{
  id: DesktopHostAcmeDnsProvider;
  label: string;
}> {
  return [
    { id: "cloudflare", label: t("dnsCloudflare") },
    { id: "aliyun", label: t("dnsAliyun") },
    { id: "dnspod", label: t("dnsDnspod") },
  ];
}
