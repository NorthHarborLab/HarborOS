import { openAppIntent } from "@mistyberry/desktop-sdk";
import { HOST_MONITOR_ACTIONS, HOST_MONITOR_RESOURCE } from "./definitions/permissions";
import type {
  HostDesktopClient,
  HostMonitorHistory,
  HostMonitorSnapshot,
  HostMonitorSnapshotQuery,
  HostProcessDetail,
  HostStartupItem,
  HostSudoStatus,
} from "./definitions/types";
import { buildFocusProcessPortsIntent, buildRevealProcessDirectoryIntent } from "./helpers";

export interface HostMonitorModuleApi {
  canRead(): Promise<boolean>;
  canManage(): Promise<boolean>;
  sudoStatus(): Promise<HostSudoStatus>;
  requestElevation(reason: string): Promise<HostSudoStatus>;
  revokeElevation(): Promise<HostSudoStatus>;
  snapshot(query?: HostMonitorSnapshotQuery): Promise<HostMonitorSnapshot>;
  history(seconds?: number): Promise<HostMonitorHistory>;
  processDetail(pid: number): Promise<HostProcessDetail>;
  terminateProcess(
    pid: number,
    input?: { force?: boolean; sudo?: boolean },
  ): Promise<{ pid: number; signal: string; ok: boolean }>;
  setProcessPriority(
    pid: number,
    input: { nice: number; sudo?: boolean },
  ): Promise<{ pid: number; nice: number; ok: boolean }>;
  startupItems(): Promise<{ items: HostStartupItem[] }>;
  toggleStartup(
    unitName: string,
    input: { enabled: boolean },
  ): Promise<{ unitName: string; enabled: boolean; ok: boolean }>;
  openProcessPorts(pid: number): Promise<void>;
  openProcessDirectory(targetDir: string): Promise<void>;
}

export function createHostMonitorModuleApi(client: HostDesktopClient): HostMonitorModuleApi {
  return {
    canRead: () => client.permissions.can(HOST_MONITOR_RESOURCE, HOST_MONITOR_ACTIONS.read),
    canManage: () => client.permissions.can(HOST_MONITOR_RESOURCE, HOST_MONITOR_ACTIONS.manage),
    sudoStatus: () => client.sudo.status(),
    requestElevation: (reason) => client.sudo.requestElevation(reason),
    revokeElevation: () => client.sudo.revoke(),
    snapshot: (query) => client.hostMonitor.snapshot(query),
    history: async (seconds) => {
      if (typeof client.hostMonitor.history !== "function") {
        return { nowMs: Date.now(), intervalMs: 1000, capacitySeconds: 300, points: [] };
      }
      return client.hostMonitor.history(seconds);
    },
    processDetail: (pid) => client.hostMonitor.processDetail(pid),
    terminateProcess: (pid, input) => client.hostMonitor.terminateProcess(pid, input),
    setProcessPriority: (pid, input) => client.hostMonitor.setProcessPriority(pid, input),
    startupItems: () => client.hostMonitor.startupItems(),
    toggleStartup: (unitName, input) => client.hostMonitor.toggleStartup(unitName, input),
    openProcessPorts: (pid) =>
      openAppIntent(client, "host-ports", buildFocusProcessPortsIntent(pid)),
    openProcessDirectory: (targetDir) =>
      openAppIntent(client, "local-files", buildRevealProcessDirectoryIntent(targetDir)),
  };
}
