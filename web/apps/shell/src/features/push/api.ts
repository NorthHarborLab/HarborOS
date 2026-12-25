import type { DesktopHostMonitorSnapshot, MonitorFrame } from "@desktop/contracts";
import { request } from "../auth/api";
import type { DesktopNotificationEvent } from "../notifications/types";

export interface DesktopPushEvent {
  version: 1;
  eventId: string;
  cursor: string;
  type:
    | "data.changed"
    | "control.changed"
    | "task.changed"
    | "reset"
    | "heartbeat"
    | "session.revoked";
  resource?: string;
  occurredAt: string;
  taskId?: string;
  resourceVersion?: string;
  operationId?: string;
  resources?: string[];
  permissionResource?: string;
  permissionAction?: string;
}
export interface DesktopPushVersion {
  resource: string;
  version: string;
  permissionResource?: string;
  permissionAction?: string;
  taskId?: string;
}
export interface DesktopPushVersions {
  version: 1;
  cursor: string;
  versions: DesktopPushVersion[];
  resources: string[];
}
export interface DesktopPushCallbacks {
  monitorHeader?: string;
  monitor?(event: MonitorFrame): void;
  notificationCursor: string;
  notification(event: DesktopNotificationEvent): void;
}

export function parsePushEvent(value: unknown): DesktopPushEvent {
  const data = (value && typeof value === "object" ? value : {}) as Record<string, unknown>;
  if (
    data.version !== 1 ||
    typeof data.eventId !== "string" ||
    typeof data.cursor !== "string" ||
    !/^\d+$/.test(data.cursor)
  ) {
    throw new Error("桌面推送事件格式无效");
  }
  if (data.type === "data.changed" && (typeof data.resource !== "string" || !data.resource)) {
    throw new Error("桌面推送事件缺少资源标识");
  }
  return data as unknown as DesktopPushEvent;
}

export function parsePushVersions(value: unknown): DesktopPushVersions {
  const data = (value && typeof value === "object" ? value : {}) as Record<string, unknown>;
  if (
    data.version !== 1 ||
    typeof data.cursor !== "string" ||
    !/^\d+$/.test(data.cursor) ||
    !Array.isArray(data.versions)
  ) {
    throw new Error("桌面推送版本快照无效");
  }
  const resources = Array.isArray(data.resources)
    ? [...new Set(data.resources.filter((item): item is string => typeof item === "string"))]
    : [];
  return {
    ...(data as unknown as DesktopPushVersions),
    resources,
  };
}

interface KernelResourcesDto {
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
  mounts: Array<{
    mountPoint: string;
    driveFormat: string;
    totalBytes: number;
    usedBytes: number;
    availableBytes: number;
  }>;
  interfaces: Array<{
    name: string;
    rxBytes: number;
    txBytes: number;
    rxBytesPerSec: number;
    txBytesPerSec: number;
  }>;
  sensors: Array<{ zone: string; label: string; celsius: number }>;
  processes: Array<{
    pid: number;
    name: string;
    state: string;
    rssBytes: number;
    cpuPercent: number;
    command: string;
    isProtected: boolean;
  }>;
  collectedAtMs: number;
}

function toMonitorSnapshot(r: KernelResourcesDto): DesktopHostMonitorSnapshot {
  const memPercent =
    r.memTotalBytes > 0 ? Math.round((r.memUsedBytes / r.memTotalBytes) * 1000) / 10 : 0;
  return {
    sampledAtUtc: new Date(r.collectedAtMs || Date.now()).toISOString(),
    hostAgentConnected: true,
    canManage: true,
    allowSudo: true,
    sudoElevated: false,
    protectedPids: r.processes.filter((p) => p.isProtected).map((p) => p.pid),
    sensors: {
      temperatures: r.sensors.map((s) => ({
        id: s.zone,
        label: s.label || s.zone,
        celsius: s.celsius,
      })),
      gpus: [],
    },
    cpu: {
      modelName: `${r.logicalCores} Logical Cores`,
      architecture: "x86_64",
      physicalCores: r.logicalCores,
      logicalProcessors: r.logicalCores,
      utilizationPercent: r.cpuPercent,
      currentMhz: 0,
      loadAvg1m: r.load1,
      loadAvg5m: r.load5,
      loadAvg15m: r.load15,
      uptimeSeconds: r.uptimeSeconds,
      processCount: r.processes.length,
      runningCount: r.processes.filter((p) => p.state === "R").length,
      threadCount: r.processes.length,
      contextSwitchesPerSec: 0,
      interruptsPerSec: 0,
      cores: [],
    },
    memory: {
      totalBytes: r.memTotalBytes,
      usedBytes: r.memUsedBytes,
      availableBytes: r.memAvailableBytes,
      freeBytes: r.memAvailableBytes,
      buffersBytes: 0,
      cachedBytes: 0,
      sharedBytes: 0,
      utilizationPercent: memPercent,
      swapTotalBytes: r.swapTotalBytes,
      swapUsedBytes: r.swapUsedBytes,
      swapFreeBytes: Math.max(0, r.swapTotalBytes - r.swapUsedBytes),
    },
    disks: r.mounts.map((m) => ({
      name: m.mountPoint,
      model: null,
      isRotational: false,
      sizeBytes: m.totalBytes,
      readBytesPerSec: 0,
      writeBytesPerSec: 0,
      readsPerSec: 0,
      writesPerSec: 0,
      activePercent: 0,
      mounts: [
        {
          device: m.mountPoint,
          mountPoint: m.mountPoint,
          fileSystem: m.driveFormat,
          totalBytes: m.totalBytes,
          usedBytes: m.usedBytes,
          availableBytes: m.availableBytes,
          utilizationPercent:
            m.totalBytes > 0 ? Math.round((m.usedBytes / m.totalBytes) * 1000) / 10 : 0,
        },
      ],
    })),
    networks: r.interfaces.map((n) => ({
      name: n.name,
      isUp: true,
      isLoopback: n.name === "lo",
      isPhysical: n.name !== "lo",
      macAddress: null,
      ipv4Addresses: [],
      ipv6Addresses: [],
      speedMbps: null,
      mtu: 1500,
      rxBytesPerSec: n.rxBytesPerSec,
      txBytesPerSec: n.txBytesPerSec,
      rxTotalBytes: n.rxBytes,
      txTotalBytes: n.txBytes,
      rxPackets: 0,
      txPackets: 0,
    })),
    users: [],
    processes: r.processes.map((p) => ({
      pid: p.pid,
      ppid: 0,
      name: p.name,
      state: p.state,
      username: "system",
      uid: 0,
      cpuPercent: p.cpuPercent,
      memoryRssBytes: p.rssBytes,
      memoryPercent:
        r.memTotalBytes > 0 ? Math.round((p.rssBytes / r.memTotalBytes) * 1000) / 10 : 0,
      memoryVmsBytes: p.rssBytes,
      diskReadBytesPerSec: null,
      diskWriteBytesPerSec: null,
      threads: 1,
      nice: 0,
      startTimeUtc: null,
      cpuTimeSeconds: 0,
      unitName: null,
      commandLine: p.command,
      isProtected: p.isProtected,
    })),
    totalProcesses: r.processes.length,
  };
}

export const desktopPushApi = {
  versions: async (_signal: AbortSignal): Promise<DesktopPushVersions> => {
    void _signal;
    return {
      version: 1,
      cursor: String(Date.now()),
      versions: [],
      resources: [],
    };
  },
  async events(
    _cursor: string,
    signal: AbortSignal,
    receive: (event: DesktopPushEvent) => void,
    callbacks?: DesktopPushCallbacks,
  ): Promise<void> {
    receive({
      version: 1,
      eventId: `hb-${Date.now()}`,
      cursor: String(Date.now()),
      type: "heartbeat",
      occurredAt: new Date().toISOString(),
      resources: [],
    });

    const pollMonitor = async () => {
      if (signal.aborted || !callbacks?.monitorHeader || !callbacks.monitor) return;
      try {
        const res = await request<KernelResourcesDto>("/api/system/host/resources", { signal });
        if (!signal.aborted) {
          callbacks.monitor({ kind: "snapshot", sample: toMonitorSnapshot(res) });
        }
      } catch {
        if (!signal.aborted) {
          callbacks.monitor({ kind: "status", state: "unavailable" });
        }
      }
    };

    let timer: ReturnType<typeof setInterval> | undefined;
    if (callbacks?.monitorHeader) {
      void pollMonitor();
      timer = setInterval(() => void pollMonitor(), 2500);
    }

    await new Promise<void>((resolve) => {
      const done = () => {
        if (timer) clearInterval(timer);
        resolve();
      };
      if (signal.aborted) done();
      else signal.addEventListener("abort", done, { once: true });
    });
  },
};
