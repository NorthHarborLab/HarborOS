import { localAccount, terminalSecretOptions } from "../hostShared/metadata";
import type { useSudoStore } from "../sudo/store";
import type { DesktopHostTerminal, DesktopRemoteHostProbeResult } from "@desktop/contracts";
import type { DesktopUpdateRemoteHostInput } from "@desktop/contracts";
import { nativeClient, required, unavailable } from "../hostServices/native";
import { profiles, remoteHost, type Profile } from "./profiles";
import { parseTerminalTicket, parseRemoteHostProbeResult } from "./json";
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
  coordinator?: Pick<ReturnType<typeof useSudoStore>, "isElevated" | "status" | "requestElevation">;
  appName?: string;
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
      const [rows, me] = await Promise.all([list(), localAccount(api)]);
      const items = rows.map(remoteHost);
      const sudo = options.coordinator;
      return {
        items,
        total: items.length,
        hostAgentConnected: me.hostAgentConnected ?? sudo?.status?.hostAgentConnected ?? false,
        localUsername: me.username,
        localHomePath: me.homeDirectory,
        allowSudo: me.allowSudo ?? sudo?.status?.allowSudo ?? false,
        sudoElevated: sudo?.isElevated ?? me.sudoActive,
        canConnect: api.can("connect"),
        canManageRemote: remote.can("manage"),
      };
    },
    secretOptions: () => terminalSecretOptions(api),
    createRemoteHost: (i) => save(i),
    updateRemoteHost: (id, i) => save(i, id),
    async deleteRemoteHost(id) {
      await remote.write(profiles + "/" + encodeURIComponent(id), undefined, "manage", "DELETE");
      return { deleted: true };
    },
    async probeRemoteHost(id, input) {
      const probe = await api.write<
        Partial<DesktopRemoteHostProbeResult> & { ok?: boolean; banner?: string }
      >(profiles + "/" + encodeURIComponent(id) + "/probe", input, "connect");
      return parseRemoteHostProbeResult({
        ...probe,
        reachable: probe.reachable ?? probe.ok,
        message: probe.message ?? probe.banner,
      });
    },
    async createTerminalTicket(i) {
      api.check("connect");
      if (i.targetKind === "remote" && !i.remoteHostId) return unavailable();
      if (i.sudo && options.coordinator && !options.coordinator.isElevated) {
        const status = await options.coordinator.requestElevation({
          appName: options.appName,
          signal: options.signal,
        });
        if (!status.elevated) throw Object.assign(new Error("sudo_required"), { status: 403 });
      }
      const t = await api.write<{ ticket: string; wsPath: string; targetLabel: string }>(
        "/api/system/terminal/ticket",
        {
          targetKind: i.targetKind,
          sudo: Boolean(i.sudo),
          cwd: i.cwd ?? null,
          shell: i.shell ?? null,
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
