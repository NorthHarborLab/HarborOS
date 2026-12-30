import type { MonitorSummary } from "@desktop/contracts";
import type {
  DesktopHostCpuCoreSnapshot,
  DesktopHostCpuSnapshot,
  DesktopHostDiskMount,
  DesktopHostDiskSnapshot,
  DesktopHostMemorySnapshot,
  DesktopHostMonitorSnapshot,
  DesktopHostMonitorUserSummary,
  DesktopHostNetworkSnapshot,
  DesktopHostProcessDetail,
  DesktopHostProcessItem,
  DesktopHostSetProcessPriorityResult,
  DesktopHostStartupItem,
  DesktopHostStartupList,
  DesktopHostTerminateProcessResult,
  DesktopHostToggleStartupResult,
} from "@desktop/contracts";

function asRecord(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) {
    throw new Error("宿主机监控响应格式无效");
  }
  return value as Record<string, unknown>;
}

function asString(value: unknown): string {
  if (typeof value !== "string") throw new Error("宿主机监控响应字符串字段无效");
  return value;
}

function asNumber(value: unknown): number {
  if (typeof value !== "number" || !Number.isFinite(value)) {
    throw new Error("宿主机监控响应数值字段无效");
  }
  return value;
}

function asNumberOrZero(value: unknown): number {
  if (value === null || value === undefined) return 0;
  return asNumber(value);
}

function asBool(value: unknown): boolean {
  if (typeof value !== "boolean") throw new Error("宿主机监控响应布尔字段无效");
  return value;
}

function asNullableString(value: unknown): string | null {
  if (value === null || value === undefined) return null;
  return asString(value);
}

function asNullableNumber(value: unknown): number | null {
  if (value === null || value === undefined) return null;
  return asNumber(value);
}

function asStringArray(value: unknown): string[] {
  if (!Array.isArray(value)) throw new Error("宿主机监控响应字符串数组字段无效");
  return value.map(asString);
}

function asNumberArray(value: unknown): number[] {
  if (!Array.isArray(value)) throw new Error("宿主机监控响应数值数组字段无效");
  return value.map(asNumber);
}

function parseCpuCoreSnapshot(value: unknown): DesktopHostCpuCoreSnapshot {
  const r = asRecord(value);
  return {
    index: asNumber(r.index),
    utilizationPercent: asNumber(r.utilizationPercent),
    mhz: asNumberOrZero(r.mhz),
  };
}

function parseCpuSnapshot(value: unknown): DesktopHostCpuSnapshot {
  const r = asRecord(value);
  if (!Array.isArray(r.cores)) throw new Error("宿主机 CPU 逻辑核列表无效");
  return {
    modelName: asString(r.modelName),
    architecture: asString(r.architecture),
    physicalCores: asNumber(r.physicalCores),
    logicalProcessors: asNumber(r.logicalProcessors),
    utilizationPercent: asNumber(r.utilizationPercent),
    currentMhz: asNumberOrZero(r.currentMhz),
    loadAvg1m: asNumber(r.loadAvg1m ?? r.loadAvg1),
    loadAvg5m: asNumber(r.loadAvg5m ?? r.loadAvg5),
    loadAvg15m: asNumber(r.loadAvg15m ?? r.loadAvg15),
    uptimeSeconds: asNumber(r.uptimeSeconds),
    processCount: asNumber(r.processCount),
    runningCount: asNumber(r.runningCount),
    threadCount: asNumber(r.threadCount),
    contextSwitchesPerSec: asNumber(r.contextSwitchesPerSec),
    interruptsPerSec: asNumber(r.interruptsPerSec),
    cores: r.cores.map(parseCpuCoreSnapshot),
  };
}

function parseMemorySnapshot(value: unknown): DesktopHostMemorySnapshot {
  const r = asRecord(value);
  return {
    totalBytes: asNumber(r.totalBytes),
    usedBytes: asNumber(r.usedBytes),
    availableBytes: asNumber(r.availableBytes),
    freeBytes: asNumber(r.freeBytes),
    buffersBytes: asNumber(r.buffersBytes),
    cachedBytes: asNumber(r.cachedBytes),
    sharedBytes: asNumber(r.sharedBytes),
    utilizationPercent: asNumber(r.utilizationPercent),
    swapTotalBytes: asNumber(r.swapTotalBytes),
    swapUsedBytes: asNumber(r.swapUsedBytes),
    swapFreeBytes: asNumber(r.swapFreeBytes),
  };
}

function parseDiskMount(value: unknown): DesktopHostDiskMount {
  const r = asRecord(value);
  return {
    device: asNullableString(r.device) ?? "",
    mountPoint: asString(r.mountPoint),
    fileSystem: asNullableString(r.fileSystem) ?? "",
    totalBytes: asNumber(r.totalBytes),
    usedBytes: asNumber(r.usedBytes),
    availableBytes: asNumber(r.availableBytes),
    utilizationPercent: asNumber(r.utilizationPercent),
  };
}

function parseDiskSnapshot(value: unknown): DesktopHostDiskSnapshot {
  const r = asRecord(value);
  if (!Array.isArray(r.mounts)) throw new Error("宿主机磁盘挂载点列表无效");
  return {
    name: asString(r.name),
    model: asNullableString(r.model),
    isRotational: asBool(r.isRotational),
    sizeBytes: asNumber(r.sizeBytes),
    readBytesPerSec: asNumber(r.readBytesPerSec),
    writeBytesPerSec: asNumber(r.writeBytesPerSec),
    readsPerSec: asNumber(r.readsPerSec),
    writesPerSec: asNumber(r.writesPerSec),
    activePercent: asNumber(r.activePercent),
    mounts: r.mounts.map(parseDiskMount),
  };
}

function parseNetworkSnapshot(value: unknown): DesktopHostNetworkSnapshot {
  const r = asRecord(value);
  return {
    name: asString(r.name),
    isUp: asBool(r.isUp),
    isLoopback: asBool(r.isLoopback),
    isPhysical: r.isPhysical == null ? false : asBool(r.isPhysical),
    macAddress: asNullableString(r.macAddress),
    ipv4Addresses: asStringArray(r.ipv4Addresses),
    ipv6Addresses: asStringArray(r.ipv6Addresses),
    speedMbps: asNullableNumber(r.speedMbps),
    mtu: asNumber(r.mtu),
    rxBytesPerSec: asNumber(r.rxBytesPerSec),
    txBytesPerSec: asNumber(r.txBytesPerSec),
    rxTotalBytes: asNumber(r.rxTotalBytes),
    txTotalBytes: asNumber(r.txTotalBytes),
    rxPackets: asNumber(r.rxPackets),
    txPackets: asNumber(r.txPackets),
  };
}

function parseUserSummary(value: unknown): DesktopHostMonitorUserSummary {
  const r = asRecord(value);
  return {
    username: asString(r.username),
    uid: asNumber(r.uid),
    processCount: asNumber(r.processCount),
    threadCount: asNumber(r.threadCount),
    cpuPercent: asNumber(r.cpuPercent),
    memoryBytes: asNumber(r.memoryBytes ?? r.memoryRssBytes),
    memoryPercent: asNumber(r.memoryPercent),
  };
}

export function parseHostProcessItem(value: unknown): DesktopHostProcessItem {
  const r = asRecord(value);
  return {
    pid: asNumber(r.pid),
    ppid: asNumber(r.ppid),
    name: asString(r.name),
    state: asString(r.state),
    username: asString(r.username),
    uid: asNumber(r.uid),
    cpuPercent: asNumber(r.cpuPercent),
    memoryRssBytes: asNumber(r.memoryRssBytes),
    memoryPercent: asNumber(r.memoryPercent),
    memoryVmsBytes: asNumber(r.memoryVmsBytes),
    diskReadBytesPerSec: asNullableNumber(r.diskReadBytesPerSec),
    diskWriteBytesPerSec: asNullableNumber(r.diskWriteBytesPerSec),
    threads: asNumber(r.threads),
    nice: asNumber(r.nice),
    startTimeUtc: asNullableString(r.startTimeUtc),
    cpuTimeSeconds: asNumber(r.cpuTimeSeconds),
    unitName: asNullableString(r.unitName),
    commandLine: asNullableString(r.commandLine) ?? "",
    isProtected: asBool(r.isProtected),
  };
}

function parseSensors(value: unknown): DesktopHostMonitorSnapshot["sensors"] {
  if (value == null) return undefined;
  const r = asRecord(value);
  if (!Array.isArray(r.temperatures) || !Array.isArray(r.gpus))
    throw new Error("硬件传感器格式无效");
  return {
    temperatures: r.temperatures.map((item: unknown) => {
      const sensor = asRecord(item);
      return {
        id: asString(sensor.id),
        label: asString(sensor.label),
        celsius: asNumber(sensor.celsius),
      };
    }),
    gpus: r.gpus.map((item: unknown) => {
      const gpu = asRecord(item);
      return {
        id: asString(gpu.id),
        name: asString(gpu.name),
        driver: asString(gpu.driver),
        utilizationPercent: asNullableNumber(gpu.utilizationPercent),
        memoryUsedBytes: asNullableNumber(gpu.memoryUsedBytes),
        memoryTotalBytes: asNullableNumber(gpu.memoryTotalBytes),
        temperatureCelsius: asNullableNumber(gpu.temperatureCelsius),
      };
    }),
  };
}

export function parseMonitorSummary(value: unknown): MonitorSummary {
  const r = asRecord(value);
  if (!Array.isArray(r.disks)) throw new Error("磁盘指标格式无效");
  const networks = r.networks ?? [];
  if (!Array.isArray(networks)) throw new Error("网卡速率格式无效");
  return {
    sampledAtUtc: asString(r.sampledAtUtc),
    hostAgentConnected: asBool(r.hostAgentConnected),
    cpu: parseCpuSnapshot(r.cpu),
    memory: parseMemorySnapshot(r.memory),
    disks: r.disks.map(parseDiskSnapshot),
    networks: networks.map((item: unknown) => {
      const net = asRecord(item);
      return {
        name: asString(net.name),
        isUp: asBool(net.isUp),
        isLoopback: asBool(net.isLoopback),
        isPhysical: net.isPhysical == null ? false : asBool(net.isPhysical),
        rxBytesPerSec: asNumber(net.rxBytesPerSec),
        txBytesPerSec: asNumber(net.txBytesPerSec),
      };
    }),
  };
}
export function parseHostMonitorSnapshot(value: unknown): DesktopHostMonitorSnapshot {
  const r = asRecord(value);
  if (
    !Array.isArray(r.disks) ||
    !Array.isArray(r.networks) ||
    !Array.isArray(r.users) ||
    !Array.isArray(r.processes)
  ) {
    throw new Error("宿主机监控快照集合字段无效");
  }
  return {
    sampledAtUtc: asString(r.sampledAtUtc),
    hostAgentConnected: asBool(r.hostAgentConnected),
    canManage: asBool(r.canManage),
    allowSudo: asBool(r.allowSudo),
    sudoElevated: asBool(r.sudoElevated),
    protectedPids: asNumberArray(r.protectedPids),
    cpu: parseCpuSnapshot(r.cpu),
    memory: parseMemorySnapshot(r.memory),
    disks: r.disks.map(parseDiskSnapshot),
    sensors: parseSensors(r.sensors),
    networks: r.networks.map(parseNetworkSnapshot),
    users: r.users.map(parseUserSummary),
    processes: r.processes.map(parseHostProcessItem),
    totalProcesses: asNumber(r.totalProcesses),
  };
}

export function parseHostProcessDetail(value: unknown): DesktopHostProcessDetail {
  const outer = asRecord(value);
  const base =
    outer.process && typeof outer.process === "object" && !Array.isArray(outer.process)
      ? { ...(outer.process as Record<string, unknown>), ...outer }
      : outer;
  return {
    ...parseHostProcessItem(base),
    memorySharedBytes: asNumberOrZero(base.memorySharedBytes),
    executablePath: asNullableString(base.executablePath ?? base.exePath),
    cwd: asNullableString(base.cwd),
    openFileDescriptors: asNullableNumber(base.openFileDescriptors),
    diskReadTotalBytes: asNullableNumber(base.diskReadTotalBytes),
    diskWriteTotalBytes: asNullableNumber(base.diskWriteTotalBytes),
  };
}

export function parseHostTerminateProcessResult(value: unknown): DesktopHostTerminateProcessResult {
  const r = asRecord(value);
  return {
    pid: asNumber(r.pid),
    signal: asString(r.signal),
    ok: asBool(r.ok),
  };
}

export function parseHostSetProcessPriorityResult(
  value: unknown,
): DesktopHostSetProcessPriorityResult {
  const r = asRecord(value);
  return {
    pid: asNumber(r.pid),
    nice: asNumber(r.nice),
    ok: asBool(r.ok),
  };
}

export function parseHostStartupItem(value: unknown): DesktopHostStartupItem {
  const r = asRecord(value);
  return {
    unitName: asString(r.unitName),
    description: asString(r.description),
    activeState: asString(r.activeState),
    subState: asString(r.subState),
    unitFileState: asString(r.unitFileState),
    mainPid: asNumber(r.mainPid),
    memoryCurrentBytes: asNullableNumber(r.memoryCurrentBytes),
    cpuUsagePercent: asNullableNumber(r.cpuUsagePercent),
  };
}

export function parseHostStartupList(value: unknown): DesktopHostStartupList {
  const r = asRecord(value);
  if (!Array.isArray(r.items)) throw new Error("宿主机启动应用列表无效");
  return {
    items: r.items.map(parseHostStartupItem),
  };
}

export function parseHostToggleStartupResult(value: unknown): DesktopHostToggleStartupResult {
  const r = asRecord(value);
  return {
    unitName: asString(r.unitName),
    enabled: asBool(r.enabled),
    ok: asBool(r.ok),
  };
}
