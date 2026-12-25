import type { DesktopHostMonitor } from "@desktop/contracts";
import {
  nativeClient,
  serviceItem,
  required,
  unavailable,
  type ServiceList,
  type ActionResult,
} from "../hostServices/native";
import type {
  DesktopHostMonitorSnapshot,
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

interface Resources {
  hostname: string;
  osDescription: string;
  uptimeSeconds: number;
  logicalCores: number;
  cpuPercent: number;
  load1: number;
  load5: number;
  load15: number;
  memTotalBytes: number;
  memUsedBytes: number;
  memAvailableBytes: number;
  swapTotalBytes: number;
  swapUsedBytes: number;
  collectedAtMs: number;
  mounts: {
    mountPoint: string;
    driveFormat: string;
    totalBytes: number;
    usedBytes: number;
    availableBytes: number;
  }[];
  interfaces: {
    name: string;
    rxBytes: number;
    txBytes: number;
    rxBytesPerSec: number;
    txBytesPerSec: number;
  }[];
  sensors: { zone: string; label: string; celsius: number }[];
  processes: {
    pid: number;
    name: string;
    state: string;
    rssBytes: number;
    cpuPercent: number;
    command: string;
    isProtected: boolean;
  }[];
}
const percent = (n: number, total: number) => (total > 0 ? (n * 100) / total : 0);
export function createHostMonitorBridge(options: {
  signal: AbortSignal;
  active(): boolean;
  can(permission: string): boolean;
}): DesktopHostMonitor {
  const api = nativeClient(options, "host.monitor");
  async function snapshot(
    q: DesktopHostMonitorSnapshotQuery = {},
  ): Promise<DesktopHostMonitorSnapshot> {
    const d = await api.get<Resources>("/api/system/host/resources");
    const canManage = api.can("manage");
    const processes = d.processes.filter(
      (p) =>
        (!q.state || q.state === "all" || p.state === q.state) &&
        (!q.search ||
          [p.pid, p.name, p.command].join(" ").toLowerCase().includes(q.search.toLowerCase())),
    );
    const sort = q.sortBy;
    if (sort)
      processes.sort(
        (a, b) =>
          (q.sortOrder === "asc" ? 1 : -1) *
          (sort === "name"
            ? a.name.localeCompare(b.name)
            : sort === "pid"
              ? a.pid - b.pid
              : sort === "memory"
                ? a.rssBytes - b.rssBytes
                : a.cpuPercent - b.cpuPercent),
      );
    return {
      sampledAtUtc: new Date(d.collectedAtMs).toISOString(),
      hostAgentConnected: true,
      canManage,
      allowSudo: canManage,
      sudoElevated: false,
      protectedPids: d.processes.filter((p) => p.isProtected).map((p) => p.pid),
      cpu: {
        modelName: d.hostname,
        architecture: "",
        physicalCores: 0,
        logicalProcessors: d.logicalCores,
        utilizationPercent: d.cpuPercent,
        currentMhz: 0,
        loadAvg1m: d.load1,
        loadAvg5m: d.load5,
        loadAvg15m: d.load15,
        uptimeSeconds: d.uptimeSeconds,
        processCount: d.processes.length,
        runningCount: d.processes.filter((p) => p.state === "R").length,
        threadCount: 0,
        contextSwitchesPerSec: 0,
        interruptsPerSec: 0,
        cores: [],
      },
      memory: {
        totalBytes: d.memTotalBytes,
        usedBytes: d.memUsedBytes,
        availableBytes: d.memAvailableBytes,
        freeBytes: d.memAvailableBytes,
        buffersBytes: 0,
        cachedBytes: 0,
        sharedBytes: 0,
        utilizationPercent: percent(d.memUsedBytes, d.memTotalBytes),
        swapTotalBytes: d.swapTotalBytes,
        swapUsedBytes: d.swapUsedBytes,
        swapFreeBytes: d.swapTotalBytes - d.swapUsedBytes,
      },
      disks: d.mounts.map(({ driveFormat, mountPoint, totalBytes, usedBytes, availableBytes }) => ({
        name: mountPoint,
        model: null,
        isRotational: false,
        sizeBytes: totalBytes,
        readBytesPerSec: 0,
        writeBytesPerSec: 0,
        readsPerSec: 0,
        writesPerSec: 0,
        activePercent: 0,
        mounts: [
          {
            device: mountPoint,
            mountPoint,
            fileSystem: driveFormat,
            totalBytes,
            usedBytes,
            availableBytes,
            utilizationPercent: percent(usedBytes, totalBytes),
          },
        ],
      })),
      networks: d.interfaces.map((i) => ({
        name: i.name,
        isUp: true,
        isLoopback: i.name === "lo",
        macAddress: null,
        ipv4Addresses: [],
        ipv6Addresses: [],
        speedMbps: null,
        mtu: 0,
        rxBytesPerSec: i.rxBytesPerSec,
        txBytesPerSec: i.txBytesPerSec,
        rxTotalBytes: i.rxBytes,
        txTotalBytes: i.txBytes,
        rxPackets: 0,
        txPackets: 0,
      })),
      sensors: {
        temperatures: d.sensors.map((s) => ({ id: s.zone, label: s.label, celsius: s.celsius })),
        gpus: [],
      },
      users: [],
      totalProcesses: processes.length,
      processes: processes.slice(0, q.limit ?? processes.length).map((p) => ({
        pid: p.pid,
        ppid: 0,
        name: p.name,
        state: p.state,
        username: "",
        uid: -1,
        cpuPercent: p.cpuPercent,
        memoryRssBytes: p.rssBytes,
        memoryPercent: percent(p.rssBytes, d.memTotalBytes),
        memoryVmsBytes: 0,
        diskReadBytesPerSec: null,
        diskWriteBytesPerSec: null,
        threads: 0,
        nice: 0,
        startTimeUtc: null,
        cpuTimeSeconds: 0,
        unitName: null,
        commandLine: p.command,
        isProtected: p.isProtected,
      })),
    };
  }
  return {
    snapshot,
    async processDetail(pid) {
      return {
        ...required((await snapshot()).processes.find((p) => p.pid === pid)),
        memorySharedBytes: 0,
        executablePath: null,
        cwd: null,
        openFileDescriptors: null,
        diskReadTotalBytes: null,
        diskWriteTotalBytes: null,
      };
    },
    terminateProcess: (pid, input) => api.signal(pid, input?.force),
    setProcessPriority: unavailable,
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
