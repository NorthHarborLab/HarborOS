import type { DesktopRemoteHostItem } from "@desktop/contracts";
export const profiles = "/api/system/terminal/profiles";
export interface Profile {
  id: string;
  name: string;
  host: string;
  port: number;
  username: string;
  authKind: "key" | "password";
  secretKeyRef?: string | null;
  defaultDirectory: string;
  updatedAtMs: number;
}
export function remoteHost(p: Profile): DesktopRemoteHostItem {
  const updatedAt = new Date(p.updatedAtMs).toISOString();
  return {
    id: p.id,
    name: p.name,
    host: p.host,
    port: p.port,
    username: p.username,
    authType: p.authKind === "key" ? "private-key" : "password",
    secretReference: p.secretKeyRef ?? "",
    passphraseSecretReference: null,
    pinnedFingerprint: null,
    defaultCwd: p.defaultDirectory,
    defaultShell: null,
    tags: [],
    description: null,
    lastProbedAt: null,
    lastProbeStatus: null,
    lastOsSummary: null,
    version: p.updatedAtMs,
    createdAt: updatedAt,
    updatedAt,
  };
}
