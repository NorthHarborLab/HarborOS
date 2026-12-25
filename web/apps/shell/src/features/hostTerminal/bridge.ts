import type { DesktopHostTerminal } from "@desktop/contracts";
import type { DesktopUpdateRemoteHostInput } from "@desktop/contracts";
import { nativeClient, required, unavailable } from "../hostServices/native";
import { profiles, remoteHost, type Profile } from "./profiles";
import { parseTerminalTicket } from "./json";
import { canOpenApp, type AppManifest } from "@desktop/core";
import { canUseModulePermission } from "../desktop/moduleAccess";
export function canUseHostTerminal(
  running: AppManifest,
  installed: AppManifest | undefined,
  permissions: readonly string[],
  permission: string,
): boolean {
  return Boolean(
    installed &&
    running.hostTerminal === true &&
    installed.hostTerminal === true &&
    canOpenApp(running, permissions) &&
    canOpenApp(installed, permissions) &&
    canUseModulePermission(running, installed, permissions, "host.terminal/read") &&
    canUseModulePermission(running, installed, permissions, permission),
  );
}

export function createHostTerminalBridge(options: {
  signal: AbortSignal;
  active(): boolean;
  can(permission: string): boolean;
  origin?: () => string;
}): DesktopHostTerminal {
  const api = nativeClient(options, "host.terminal");
  const remote = nativeClient(options, "host.remote");
  const list = async () => (await api.get<{ items: Profile[] }>(profiles)).items;
  async function save(i: DesktopUpdateRemoteHostInput, id?: string) {
    remote.check("manage");
    let ref = i.secretReference;
    if (id && ref === undefined)
      ref = required((await list()).find((p) => p.id === id)).secretKeyRef ?? "";
    const body = {
      name: i.name,
      host: i.host,
      port: i.port ?? 22,
      username: i.username,
      authKind: i.authType === "private-key" ? "key" : "password",
      secretKeyRef: ref || null,
      defaultDirectory: i.defaultCwd || "~",
    };
    return remoteHost(
      await remote.write<Profile>(
        id ? profiles + "/" + encodeURIComponent(id) : profiles,
        body,
        "manage",
        id ? "PUT" : "POST",
      ),
    );
  }
  return {
    async remoteHosts() {
      const items = (await list()).map(remoteHost);
      return {
        items,
        total: items.length,
        hostAgentConnected: true,
        canConnect: api.can("connect"),
        canManageRemote: remote.can("manage"),
      };
    },
    async secretOptions() {
      const refs = new Set((await list()).map((p) => p.secretKeyRef));
      return [...refs].flatMap((reference) => (reference ? [{ reference, label: reference }] : []));
    },
    createRemoteHost: (i) => save(i),
    updateRemoteHost: (id, i) => save(i, id),
    async deleteRemoteHost(id) {
      await remote.write(profiles + "/" + encodeURIComponent(id), undefined, "manage", "DELETE");
      return { deleted: true };
    },
    async probeRemoteHost() {
      api.check("connect");
      return unavailable();
    },
    async createTerminalTicket(i) {
      api.check("connect");
      if (i.targetKind === "docker-exec" || (i.targetKind === "remote" && !i.remoteHostId))
        return unavailable();
      const t = await api.write<{ ticket: string; wsPath: string; targetLabel: string }>(
        "/api/system/terminal/ticket",
        {
          profileId: i.targetKind === "remote" ? i.remoteHostId : null,
          cols: i.cols ?? 100,
          rows: i.rows ?? 28,
        },
        "connect",
        "POST",
        false,
      );
      if (
        !t.wsPath.startsWith("/api/system/terminal/ws?") ||
        new URLSearchParams(t.wsPath.split("?")[1]).get("ticket") !== t.ticket
      )
        throw new Error("invalid_terminal_ticket");
      return parseTerminalTicket(
        {
          ...t,
          title: t.targetLabel,
          targetKind: i.targetKind,
          expiresAt: new Date(Date.now() + 60000).toISOString(),
        },
        options.origin?.(),
      );
    },
  };
}
