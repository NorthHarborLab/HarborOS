import type { DesktopHostPorts } from "@desktop/contracts";
import { nativeClient } from "../hostServices/native";
import { parseHostPortsList, parsePortPreviewTicket } from "./json";
import { canOpenApp, type AppManifest } from "@desktop/core";
import { canUseModulePermission } from "../desktop/moduleAccess";
export function canUseHostPorts(
  running: AppManifest,
  installed: AppManifest | undefined,
  permissions: readonly string[],
  permission: string,
): boolean {
  return Boolean(
    installed &&
    running.hostPorts === true &&
    installed.hostPorts === true &&
    canOpenApp(running, permissions) &&
    canOpenApp(installed, permissions) &&
    canUseModulePermission(running, installed, permissions, "host.ports/read") &&
    canUseModulePermission(running, installed, permissions, permission),
  );
}
interface Listener {
  protocol: string;
  localAddress: string;
  port: number;
  state: string;
  pid?: number | null;
  processName: string;
  cwd?: string | null;
  isLoopback: boolean;
}
export function createHostPortsBridge(options: {
  signal: AbortSignal;
  active(): boolean;
  can(permission: string): boolean;
}): DesktopHostPorts {
  const api = nativeClient(options, "host.ports");
  const root = "/api/system/host/network";
  return {
    async list(q = {}) {
      const { listeningPorts, devPreviewOrigin } = await api.get<{
        devPreviewOrigin: string;
        listeningPorts: Listener[];
      }>(root);
      const canPreview = api.can("preview"),
        canManage = api.can("manage");
      const items = listeningPorts
        .map((p, index) => {
          const protocol = p.protocol.replace(/6$/, "");
          const addr = p.localAddress;
          const exposure = p.isLoopback
            ? "loopback"
            : /^(10\.|192\.168\.|172\.(1[6-9]|2\d|3[01])\.|f[cd][0-9a-f]{2}:|fe80:)/i.test(addr)
              ? "private"
              : "public";
          const isMistyBerryPort = [81, 82, 83].includes(p.port);
          const isProtected = isMistyBerryPort || !p.pid || p.pid <= 1;
          return {
            key: [p.protocol, addr, p.port, p.pid, index].join(":"),
            protocol,
            localAddress: addr,
            port: p.port,
            state: p.state,
            pid: p.pid ?? null,
            processName: p.processName || null,
            workingDirectory: p.cwd ?? null,
            ipFamily: addr.includes(":") ? "ipv6" : "ipv4",
            exposure,
            isProtected,
            isMistyBerryPort,
            canPreviewPort: canPreview && protocol === "tcp" && p.port >= 1024,
            canTerminate: canManage && !isProtected,
          };
        })
        .filter(
          (p) =>
            (!q.protocol || q.protocol === "all" || q.protocol === p.protocol) &&
            (!q.exposure || q.exposure === "all" || q.exposure === p.exposure) &&
            (!q.pid || p.pid === q.pid) &&
            (!q.search ||
              [p.localAddress, p.port, p.pid, p.processName]
                .join(" ")
                .toLowerCase()
                .includes(q.search.toLowerCase())),
        );
      return parseHostPortsList({
        hostAgentConnected: true,
        canPreview,
        canManage,
        allowSudo: canManage,
        sudoElevated: false,
        previewOrigin: devPreviewOrigin,
        items,
      });
    },
    async createPreviewTicket(port, input) {
      const targetPath = input?.path || "/";
      const t = await api.write<{
        port: number;
        ticket: string;
        previewOrigin: string;
        bootstrapUrl: string;
        expiresInSeconds: number;
      }>(root + "/preview-ticket", { port, redirectPath: targetPath }, "preview", "POST", false);
      const ticket = parsePortPreviewTicket({
        ...t,
        targetPath,
        expiresAt: new Date(Date.now() + t.expiresInSeconds * 1000).toISOString(),
      });
      if (new URL(ticket.bootstrapUrl).origin !== ticket.previewOrigin || ticket.port !== port)
        throw new Error("invalid_preview_ticket");
      return ticket;
    },
    async terminateProcess(pid, input) {
      const { signal, ok } = await api.signal(pid, input?.force);
      return { pid, signal, terminated: ok };
    },
  };
}
