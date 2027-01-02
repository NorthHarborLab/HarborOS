import {
  desktopLocale,
  isMistyBerryBackendError,
  openAppIntent,
  type createDesktopClient,
  type DesktopSudoStatus,
} from "@mistyberry/desktop-sdk";
import type {
  DiagnoseInput,
  DiagnoseResponse,
  NetworkOverview,
  NicApplyInput,
  WireGuardClientConfigResponse,
  WireGuardImportInput,
  WireGuardImportResponse,
  WireGuardInterfaceInput,
  WireGuardPeerCreateResponse,
  WireGuardPeerInput,
} from "./types";

const ROLLBACK_TOKEN_SESSION_KEY = "mistyberry.host-network.rollback-token";

export type HostNetworkDesktopClient = ReturnType<typeof createDesktopClient>;

function unwrapOverview(payload: unknown): NetworkOverview {
  if (
    payload &&
    typeof payload === "object" &&
    "overview" in payload &&
    (payload as { overview?: unknown }).overview &&
    typeof (payload as { overview?: unknown }).overview === "object"
  ) {
    return normalizeOverview((payload as { overview: NetworkOverview }).overview);
  }
  return normalizeOverview(payload as NetworkOverview);
}

function normalizeOverview(raw: NetworkOverview): NetworkOverview {
  return {
    hostAgentConnected: Boolean(raw.hostAgentConnected),
    caller: {
      username: raw.caller?.username ?? "",
      isAdmin: Boolean(raw.caller?.isAdmin),
      sudoActive: Boolean(raw.caller?.sudoActive),
    },
    primaryPersistenceBackend: raw.primaryPersistenceBackend || "unmanaged",
    managementInterfaces: Array.isArray(raw.managementInterfaces) ? raw.managementInterfaces : [],
    pendingRollback: raw.pendingRollback ?? null,
    interfaces: Array.isArray(raw.interfaces) ? raw.interfaces : [],
    wireGuardProfiles: Array.isArray(raw.wireGuardProfiles)
      ? raw.wireGuardProfiles.map((p) => ({
          ...p,
          addresses: Array.isArray(p.addresses) ? p.addresses : [],
          dnsServers: Array.isArray(p.dnsServers) ? p.dnsServers : [],
          peers: Array.isArray(p.peers)
            ? p.peers.map((peer) => ({
                ...peer,
                allowedIps: Array.isArray(peer.allowedIps) ? peer.allowedIps : [],
              }))
            : [],
        }))
      : [],
    routes: Array.isArray(raw.routes) ? raw.routes : [],
    dnsServers: Array.isArray(raw.dnsServers) ? raw.dnsServers : [],
    sampledAtMs: typeof raw.sampledAtMs === "number" ? raw.sampledAtMs : Date.now(),
  };
}

export interface HostNetworkApi {
  getOverview(): Promise<NetworkOverview>;
  applyNic(name: string, input: NicApplyInput): Promise<NetworkOverview>;
  confirmRollback(rollbackToken: string): Promise<NetworkOverview>;
  revertRollback(rollbackToken?: string | null): Promise<NetworkOverview>;
  createWireGuardInterface(input: WireGuardInterfaceInput): Promise<NetworkOverview>;
  updateWireGuardInterface(id: string, input: WireGuardInterfaceInput): Promise<NetworkOverview>;
  toggleWireGuardInterface(
    id: string,
    enabled: boolean,
    version?: number,
  ): Promise<NetworkOverview>;
  deleteWireGuardInterface(id: string, version: number): Promise<NetworkOverview>;
  importWireGuardConfig(id: string, input: WireGuardImportInput): Promise<WireGuardImportResponse>;
  createWireGuardPeer(id: string, input: WireGuardPeerInput): Promise<WireGuardPeerCreateResponse>;
  updateWireGuardPeer(
    id: string,
    peerId: string,
    input: WireGuardPeerInput,
  ): Promise<NetworkOverview>;
  deleteWireGuardPeer(id: string, peerId: string): Promise<NetworkOverview>;
  getWireGuardClientConfig(id: string, peerId: string): Promise<WireGuardClientConfigResponse>;
  diagnose(input: DiagnoseInput): Promise<DiagnoseResponse>;
  openFirewallPortPrefill(port: number): Promise<void>;
}

export function createHostNetworkApi(client: HostNetworkDesktopClient): HostNetworkApi {
  const backend = client.appBackend;
  const enc = encodeURIComponent;
  const localeHeaders = () => ({ "Accept-Language": desktopLocale.value });

  return {
    async getOverview(): Promise<NetworkOverview> {
      const raw = await backend.getJson<NetworkOverview>("/overview", {
        headers: localeHeaders(),
      });
      return unwrapOverview(raw);
    },
    async applyNic(name: string, input: NicApplyInput): Promise<NetworkOverview> {
      const raw = await backend.postJson<unknown>(`/nics/${enc(name)}/apply`, input, {
        headers: localeHeaders(),
      });
      return unwrapOverview(raw);
    },
    async confirmRollback(rollbackToken: string): Promise<NetworkOverview> {
      const raw = await backend.postJson<unknown>(
        "/rollback/confirm",
        { rollbackToken },
        { headers: localeHeaders() },
      );
      return unwrapOverview(raw);
    },
    async revertRollback(rollbackToken?: string | null): Promise<NetworkOverview> {
      const raw = await backend.postJson<unknown>(
        "/rollback/revert",
        { ...(rollbackToken ? { rollbackToken } : {}) },
        { headers: localeHeaders() },
      );
      return unwrapOverview(raw);
    },
    async createWireGuardInterface(input: WireGuardInterfaceInput): Promise<NetworkOverview> {
      const raw = await backend.postJson<unknown>("/wireguard/interfaces", input, {
        headers: localeHeaders(),
      });
      return unwrapOverview(raw);
    },
    async updateWireGuardInterface(
      id: string,
      input: WireGuardInterfaceInput,
    ): Promise<NetworkOverview> {
      const raw = await backend.putJson<unknown>(`/wireguard/interfaces/${enc(id)}`, input, {
        headers: localeHeaders(),
      });
      return unwrapOverview(raw);
    },
    async toggleWireGuardInterface(
      id: string,
      enabled: boolean,
      version?: number,
    ): Promise<NetworkOverview> {
      const raw = await backend.postJson<unknown>(
        `/wireguard/interfaces/${enc(id)}/toggle`,
        {
          enabled,
          ...(version !== undefined ? { version } : {}),
        },
        { headers: localeHeaders() },
      );
      return unwrapOverview(raw);
    },
    async deleteWireGuardInterface(id: string, version: number): Promise<NetworkOverview> {
      const raw = await backend.deleteJson<unknown>(`/wireguard/interfaces/${enc(id)}`, {
        query: { version },
        headers: localeHeaders(),
      });
      return unwrapOverview(raw);
    },
    async importWireGuardConfig(
      id: string,
      input: WireGuardImportInput,
    ): Promise<WireGuardImportResponse> {
      const targetId = id.trim() || "new";
      const raw = await backend.postJson<{
        overview: NetworkOverview;
        warnings?: string[];
      }>(`/wireguard/interfaces/${enc(targetId)}/import`, input, {
        headers: localeHeaders(),
      });
      return {
        overview: unwrapOverview(raw.overview ?? raw),
        warnings: Array.isArray(raw.warnings) ? raw.warnings.filter(Boolean) : [],
      };
    },
    async createWireGuardPeer(
      id: string,
      input: WireGuardPeerInput,
    ): Promise<WireGuardPeerCreateResponse> {
      const raw = await backend.postJson<{
        overview: NetworkOverview;
        peerId: string;
        clientConfigText?: string | null;
        fileName?: string | null;
      }>(`/wireguard/interfaces/${enc(id)}/peers`, input, {
        headers: localeHeaders(),
      });
      return {
        overview: unwrapOverview(raw.overview ?? raw),
        peerId: raw.peerId ?? "",
        clientConfigText: raw.clientConfigText ?? null,
        fileName: raw.fileName ?? null,
      };
    },
    async updateWireGuardPeer(
      id: string,
      peerId: string,
      input: WireGuardPeerInput,
    ): Promise<NetworkOverview> {
      const raw = await backend.putJson<unknown>(
        `/wireguard/interfaces/${enc(id)}/peers/${enc(peerId)}`,
        input,
        { headers: localeHeaders() },
      );
      return unwrapOverview(raw);
    },
    async deleteWireGuardPeer(id: string, peerId: string): Promise<NetworkOverview> {
      const raw = await backend.deleteJson<unknown>(
        `/wireguard/interfaces/${enc(id)}/peers/${enc(peerId)}`,
        { headers: localeHeaders() },
      );
      return unwrapOverview(raw);
    },
    async getWireGuardClientConfig(
      id: string,
      peerId: string,
    ): Promise<WireGuardClientConfigResponse> {
      return backend.getJson<WireGuardClientConfigResponse>(
        `/wireguard/interfaces/${enc(id)}/peers/${enc(peerId)}/client-config`,
        { headers: localeHeaders() },
      );
    },
    async diagnose(input: DiagnoseInput): Promise<DiagnoseResponse> {
      return backend.postJson<DiagnoseResponse>("/diagnose", input, {
        headers: localeHeaders(),
      });
    },
    async openFirewallPortPrefill(port: number): Promise<void> {
      await openAppIntent(client, "host-firewall", {
        intent: "prefill-firewall-port",
        port,
        protocol: "udp",
      });
    },
  };
}

export function computeSudoRemainingSeconds(
  status: DesktopSudoStatus | undefined,
  nowMs = Date.now(),
): number {
  if (!status || !status.elevated) return 0;
  if (status.elevatedUntil) {
    const parsed = Date.parse(status.elevatedUntil);
    if (Number.isFinite(parsed)) {
      return Math.max(0, Math.ceil((parsed - nowMs) / 1_000));
    }
  }
  return Math.max(0, Math.trunc(status.remainingSeconds));
}

export function isUserCancelledError(error: unknown): boolean {
  if (!error || typeof error !== "object") return false;
  return (error as { code?: unknown }).code === "USER_CANCELLED";
}

export function isSudoElevationRequiredError(error: unknown): boolean {
  if (isMistyBerryBackendError(error)) {
    const lower = error.code.toLowerCase();
    if (lower === "sudo_elevation_required" || lower === "sudo-elevation-required") {
      return true;
    }
  }
  if (!error || typeof error !== "object") return false;
  const record = error as { code?: unknown; status?: unknown; message?: unknown };
  const code = typeof record.code === "string" ? record.code.toLowerCase() : "";
  if (code === "sudo_elevation_required" || code === "sudo-elevation-required") {
    return true;
  }
  const msg = typeof record.message === "string" ? record.message.toLowerCase() : "";
  return record.status === 403 && (msg.includes("sudo") || msg.includes("提权"));
}

export async function executeWithSudoAutoElevation<T>(options: {
  isCurrentlyElevated: () => boolean;
  requestElevation: (reason: string) => Promise<DesktopSudoStatus>;
  onElevated?: (status: DesktopSudoStatus) => void;
  reason: string;
  operation: () => Promise<T>;
}): Promise<T> {
  let elevatedHere = false;
  if (!options.isCurrentlyElevated()) {
    const status = await options.requestElevation(options.reason);
    options.onElevated?.(status);
    elevatedHere = true;
  }
  try {
    return await options.operation();
  } catch (error) {
    if (!elevatedHere && isSudoElevationRequiredError(error)) {
      const status = await options.requestElevation(options.reason);
      options.onElevated?.(status);
      return await options.operation();
    }
    throw error;
  }
}

export function saveCachedRollbackToken(
  token: string | null | undefined,
  expiresAtMs: number,
): void {
  if (!token || !token.trim()) return;
  try {
    if (typeof sessionStorage === "undefined") return;
    sessionStorage.setItem(
      ROLLBACK_TOKEN_SESSION_KEY,
      JSON.stringify({ token: token.trim(), expiresAtMs }),
    );
  } catch {
    // Ignore sandboxed sessionStorage errors
  }
}

export function readCachedRollbackToken(nowMs = Date.now()): string | null {
  try {
    if (typeof sessionStorage === "undefined") return null;
    const raw = sessionStorage.getItem(ROLLBACK_TOKEN_SESSION_KEY);
    if (!raw) return null;
    const parsed = JSON.parse(raw) as { token?: unknown; expiresAtMs?: unknown };
    if (typeof parsed.token !== "string" || !parsed.token.trim()) return null;
    if (typeof parsed.expiresAtMs === "number" && parsed.expiresAtMs <= nowMs) {
      sessionStorage.removeItem(ROLLBACK_TOKEN_SESSION_KEY);
      return null;
    }
    return parsed.token.trim();
  } catch {
    return null;
  }
}

export function clearCachedRollbackToken(): void {
  try {
    if (typeof sessionStorage === "undefined") return;
    sessionStorage.removeItem(ROLLBACK_TOKEN_SESSION_KEY);
  } catch {
    // Ignore sandboxed sessionStorage errors
  }
}

export function triggerTextFileDownload(fileName: string, content: string): void {
  if (typeof document === "undefined") return;
  const safeName = fileName.trim() || "wg-client.conf";
  const blob = new Blob([content], { type: "text/plain;charset=utf-8" });
  const url = URL.createObjectURL(blob);
  const link = document.createElement("a");
  link.href = url;
  link.download = safeName;
  link.style.display = "none";
  document.body.appendChild(link);
  try {
    link.click();
  } finally {
    link.remove();
    setTimeout(() => URL.revokeObjectURL(url), 1_000);
  }
}
