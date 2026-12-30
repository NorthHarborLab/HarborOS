import { request } from "../auth/api";
import { requestUrl } from "../auth/requestUrl";
import {
  nativeClient,
  serviceItem,
  type ServiceList,
  type ActionResult,
} from "../hostServices/native";
import type {
  DesktopHostMonitor,
  DesktopHostMonitorHistory,
  DesktopHostMonitorSnapshot,
  DesktopHostProcessDetail,
  DesktopHostSetProcessPriorityResult,
  DesktopHostMonitorSnapshotQuery,
} from "@desktop/contracts";
import { canOpenApp, type AppManifest } from "@desktop/core";
import { canUseModulePermission } from "../desktop/moduleAccess";
export function canUseHostMonitor(
  running: AppManifest,
  installed: AppManifest | undefined,
  permissions: readonly string[],
  permission: string,
): boolean {
  return Boolean(
    installed &&
    running.hostMonitor === true &&
    installed.hostMonitor === true &&
    canOpenApp(running, permissions) &&
    canOpenApp(installed, permissions) &&
    canUseModulePermission(running, installed, permissions, "host.monitor/read") &&
    canUseModulePermission(running, installed, permissions, permission),
  );
}

const monitor = "/api/system/host/monitor";
type SnapshotQuery = DesktopHostMonitorSnapshotQuery & { summaryOnly?: boolean };
type SudoState = Pick<DesktopHostMonitorSnapshot, "allowSudo" | "sudoElevated">;
type Cpu = DesktopHostMonitorSnapshot["cpu"];
type User = DesktopHostMonitorSnapshot["users"][number];
type Sample = Omit<DesktopHostMonitorSnapshot, "users" | "cpu" | keyof SudoState> &
  Partial<SudoState> & {
    cpu:
      | Cpu
      | (Omit<Cpu, "loadAvg1m" | "loadAvg5m" | "loadAvg15m"> & {
          loadAvg1: number;
          loadAvg5: number;
          loadAvg15: number;
        });
    users: Array<User | (Omit<User, "memoryBytes"> & { memoryRssBytes: number })>;
  };

// Use the same host-to-SDK field mapping for live subscriptions and one-shot reads.
export async function monitorSnapshot(
  signal: AbortSignal,
  query: SnapshotQuery = {},
  sudo?: SudoState,
): Promise<DesktopHostMonitorSnapshot> {
  const { search, user, state, sortBy, sortOrder, limit, summaryOnly } = query;
  const data = await request<Sample>(
    requestUrl(monitor + "/snapshot", {
      search,
      user,
      state,
      sortBy,
      sortOrder,
      limit,
      summaryOnly,
    }),
    { method: "GET", signal },
    JSON.parse,
  );
  const { cpu } = data;
  return {
    ...data,
    allowSudo: data.allowSudo ?? sudo?.allowSudo ?? false,
    sudoElevated: data.sudoElevated ?? sudo?.sudoElevated ?? false,
    cpu:
      "loadAvg1m" in cpu
        ? cpu
        : { ...cpu, loadAvg1m: cpu.loadAvg1, loadAvg5m: cpu.loadAvg5, loadAvg15m: cpu.loadAvg15 },
    users: (data.users ?? []).map((user) =>
      "memoryBytes" in user ? user : { ...user, memoryBytes: user.memoryRssBytes },
    ),
    processes: data.processes ?? [],
  };
}

export function createHostMonitorBridge(options: {
  signal: AbortSignal;
  active(): boolean;
  can(permission: string): boolean;
  sudoState?(): SudoState;
}): DesktopHostMonitor & { snapshot(query?: SnapshotQuery): Promise<DesktopHostMonitorSnapshot> } {
  const api = nativeClient(options, "host.monitor");
  async function snapshot(query: SnapshotQuery = {}): Promise<DesktopHostMonitorSnapshot> {
    api.check();
    const data = await monitorSnapshot(options.signal, query, options.sudoState?.());
    api.check();
    return { ...data, canManage: api.can("manage") && (data.canManage ?? true) };
  }
  return {
    snapshot,
    history: (seconds) =>
      api.get<DesktopHostMonitorHistory>(requestUrl(monitor + "/history", { seconds })),
    processDetail: (pid) => api.get<DesktopHostProcessDetail>(monitor + "/processes/" + pid),
    terminateProcess: (pid, input) => api.signal(pid, input?.force),
    setProcessPriority: (pid, input) =>
      api.write<DesktopHostSetProcessPriorityResult>(
        monitor + "/processes/" + pid + "/priority",
        input,
      ),
    async startupItems() {
      return {
        items: (await api.get<ServiceList>("/api/system/host/services")).items.map(serviceItem),
      };
    },
    async toggleStartup(unitName, { enabled }) {
      const { ok } = await api.write<ActionResult>(
        "/api/system/host/services/" + encodeURIComponent(unitName) + "/action",
        { action: enabled ? "enable" : "disable" },
      );
      return { ok, unitName, enabled };
    },
  };
}
