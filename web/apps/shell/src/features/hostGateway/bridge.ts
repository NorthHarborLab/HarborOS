import { secretOptions } from "../hostShared/metadata";
import type { DesktopHostGateway, DesktopHostGatewayOverview } from "@desktop/contracts";
import type { DesktopSaveHostProxySiteInput } from "@desktop/contracts";
import { nativeClient, unavailable } from "../hostServices/native";
import { parseProxySite } from "./json";
import { hostAccess, type HostAccess } from "../hostShared/access";
const resource = "host.gateway";
export const canUseHostGateway = hostAccess("hostGateway", resource);

interface Route {
  id: string;
  name: string;
  domain: string;
  pathPrefix: string;
  upstreamUrl: string;
  tlsMode: string;
  certSecretRef?: string | null;
  preserveHost: boolean;
  websocketEnabled: boolean;
  enabled: boolean;
  lastHealthStatus?: string | null;
  updatedAtMs: number;
}
function site(r: Route) {
  const enableTls = r.tlsMode !== "none";
  return parseProxySite({
    id: r.id,
    name: r.name,
    domain: r.domain,
    upstreamUrl: r.upstreamUrl,
    enabled: r.enabled,
    listenPort: enableTls ? 443 : 80,
    enableTls,
    forceHttps: false,
    certificateId: r.certSecretRef ?? null,
    certificateName: null,
    enableWebSocket: r.websocketEnabled,
    preserveHostHeader: r.preserveHost,
    maxBodySizeMb: 0,
    description: r.lastHealthStatus ?? null,
    version: r.updatedAtMs,
    updatedAt: new Date(r.updatedAtMs).toISOString(),
    routes: [
      { pathPrefix: r.pathPrefix, upstreams: [r.upstreamUrl], enableWebSocket: r.websocketEnabled },
    ],
  });
}
export function createHostGatewayBridge(options: HostAccess): DesktopHostGateway {
  const api = nativeClient(options, resource);
  const root = "/api/system/gateway";
  const routes = root + "/routes";
  const target = (id: string) => routes + "/" + encodeURIComponent(id);
  const list = async () => (await api.get<{ items: Route[] }>(routes)).items;
  async function save(i: DesktopSaveHostProxySiteInput, id?: string) {
    api.check("manage");
    if (
      (i.routes?.length ?? 0) > 1 ||
      i.extraUpstreams?.length ||
      i.allowCidrs?.length ||
      i.denyCidrs?.length
    )
      return unavailable();
    const body = {
      name: i.name,
      domain: i.domain,
      pathPrefix: i.routes?.[0]?.pathPrefix || "/",
      upstreamUrl: i.upstreamUrl,
      tlsMode: i.enableTls ? (i.certificateId ? "custom" : "auto") : "none",
      certSecretRef: i.enableTls ? i.certificateId || null : null,
      preserveHost: i.preserveHostHeader ?? true,
      websocketEnabled: i.enableWebSocket ?? true,
      enabled: i.enabled ?? true,
    };
    return site(
      await api.write<Route>(id ? target(id) : routes, body, "manage", id ? "PUT" : "POST"),
    );
  }
  return {
    async overview() {
      const sites = (await list()).map(site);
      const [status, secrets] = await Promise.all([
        api.get<Partial<DesktopHostGatewayOverview>>(root + "/status"),
        secretOptions(api),
      ]);
      return {
        hostAgentConnected: status.hostAgentConnected ?? false,
        builtinInstalled: status.builtinInstalled ?? false,
        builtinActive: status.builtinActive ?? false,
        builtinVersion: status.builtinVersion ?? "",
        builtinListeningPorts: status.builtinListeningPorts ?? [],
        caddyInstalled: status.caddyInstalled ?? false,
        caddyVersion: status.caddyVersion ?? null,
        caddyActive: status.caddyActive ?? false,
        nginxInstalled: status.nginxInstalled ?? false,
        nginxVersion: status.nginxVersion ?? null,
        nginxActive: status.nginxActive ?? false,
        preferredEngine:
          status.preferredEngine ??
          (status.nginxActive ? "nginx" : status.caddyActive ? "caddy" : "builtin"),
        canManage: api.can("manage"),
        sites,
        certificates: [],
        secretOptions: secrets,
      };
    },
    createSite: (i) => save(i),
    updateSite: (id, i) => save(i, id),
    async deleteSite(id) {
      await api.write(target(id), undefined, "manage", "DELETE");
      return { deleted: true };
    },
    async renderConfig(engine) {
      const preview = await api.get<{ engine: "caddy" | "nginx"; configText: string }>(
        root + "/config-preview",
        { engine: engine === "builtin" ? "caddy" : engine },
      );
      return {
        engine: preview.engine,
        content: preview.configText,
        configFileTarget: preview.engine === "nginx" ? "nginx.conf" : "Caddyfile",
        activeSiteCount: (
          preview.configText.match(
            preview.engine === "nginx" ? /^server \{/gm : /^\s*reverse_proxy /gm,
          ) ?? []
        ).length,
      };
    },
    async apply(engine) {
      api.check("manage");
      // The native gateway can probe saved routes, but cannot reload the web server.
      const results = [];
      for (const route of await list()) {
        if (route.enabled) {
          const r = await api.write<{
            id: string;
            healthy: boolean;
            statusCode: number;
            latencyMs: number;
            detail: string;
          }>(target(route.id) + "/probe");
          results.push(route.domain + " " + r.statusCode + " (" + r.latencyMs + " ms) " + r.detail);
        }
      }
      return {
        engine,
        applied: false,
        reloaded: false,
        message: ["probe_only", ...results].join("\n"),
      };
    },
    async renewalSchedule() {
      api.check();
      return {
        enabled: false,
        scheduleKind: "interval",
        intervalSeconds: 86400,
        cronExpression: null,
        timeZoneId: "UTC",
        defaultRenewBeforeDays: 30,
        revision: "",
        updatedAtUtc: "",
        synced: false,
      };
    },
    updateRenewalSchedule: unavailable,
    generateSelfSigned: unavailable,
    importCertificate: unavailable,
    issueAcme: unavailable,
    renewCertificate: unavailable,
    updateCertificateRenewal: unavailable,
    deleteCertificate: unavailable,
  };
}
