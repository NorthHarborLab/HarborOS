export type DesktopHostProcessSortField = "cpu" | "memory" | "disk" | "pid" | "name" | "threads";

export type DesktopHostProcessSortOrder = "asc" | "desc";

export interface DesktopHostMonitorSnapshotQuery {
  search?: string;
  user?: string;
  state?: string;
  sortBy?: DesktopHostProcessSortField;
  sortOrder?: DesktopHostProcessSortOrder;
  limit?: number;
}

export interface DesktopHostCpuCoreSnapshot {
  index: number;
  utilizationPercent: number;
  mhz: number;
}

export interface DesktopHostCpuSnapshot {
  modelName: string;
  architecture: string;
  physicalCores: number;
  logicalProcessors: number;
  utilizationPercent: number;
  currentMhz: number;
  loadAvg1m: number;
  loadAvg5m: number;
  loadAvg15m: number;
  uptimeSeconds: number;
  processCount: number;
  runningCount: number;
  threadCount: number;
  contextSwitchesPerSec: number;
  interruptsPerSec: number;
  cores: DesktopHostCpuCoreSnapshot[];
}

export interface DesktopHostMemorySnapshot {
  totalBytes: number;
  usedBytes: number;
  availableBytes: number;
  freeBytes: number;
  buffersBytes: number;
  cachedBytes: number;
  sharedBytes: number;
  utilizationPercent: number;
  swapTotalBytes: number;
  swapUsedBytes: number;
  swapFreeBytes: number;
}

export interface DesktopHostDiskMount {
  device: string;
  mountPoint: string;
  fileSystem: string;
  totalBytes: number;
  usedBytes: number;
  availableBytes: number;
  utilizationPercent: number;
}

export interface DesktopHostDiskSnapshot {
  name: string;
  model: string | null;
  isRotational: boolean;
  sizeBytes: number;
  readBytesPerSec: number;
  writeBytesPerSec: number;
  readsPerSec: number;
  writesPerSec: number;
  activePercent: number;
  mounts: DesktopHostDiskMount[];
}

export interface DesktopHostNetworkSnapshot {
  name: string;
  isUp: boolean;
  isLoopback: boolean;
  isPhysical?: boolean;
  macAddress: string | null;
  ipv4Addresses: string[];
  ipv6Addresses: string[];
  speedMbps: number | null;
  mtu: number;
  rxBytesPerSec: number;
  txBytesPerSec: number;
  rxTotalBytes: number;
  txTotalBytes: number;
  rxPackets: number;
  txPackets: number;
}

export interface DesktopHostMonitorUserSummary {
  username: string;
  uid: number;
  processCount: number;
  threadCount: number;
  cpuPercent: number;
  memoryBytes: number;
  memoryPercent: number;
}

export interface DesktopHostProcessItem {
  pid: number;
  ppid: number;
  name: string;
  state: string;
  username: string;
  uid: number;
  cpuPercent: number;
  memoryRssBytes: number;
  memoryPercent: number;
  memoryVmsBytes: number;
  diskReadBytesPerSec: number | null;
  diskWriteBytesPerSec: number | null;
  threads: number;
  nice: number;
  startTimeUtc: string | null;
  cpuTimeSeconds: number;
  unitName: string | null;
  commandLine: string;
  isProtected: boolean;
}

export interface DesktopHostSensors {
  temperatures: { id: string; label: string; celsius: number }[];
  gpus: {
    id: string;
    name: string;
    driver: string;
    utilizationPercent: number | null;
    memoryUsedBytes: number | null;
    memoryTotalBytes: number | null;
    temperatureCelsius: number | null;
  }[];
}
export interface DesktopHostMonitorSnapshot {
  sensors?: DesktopHostSensors;
  sampledAtUtc: string;
  hostAgentConnected: boolean;
  canManage: boolean;
  allowSudo: boolean;
  sudoElevated: boolean;
  protectedPids: number[];
  cpu: DesktopHostCpuSnapshot;
  memory: DesktopHostMemorySnapshot;
  disks: DesktopHostDiskSnapshot[];
  networks: DesktopHostNetworkSnapshot[];
  users: DesktopHostMonitorUserSummary[];
  processes: DesktopHostProcessItem[];
  totalProcesses: number;
}

export interface DesktopHostProcessDetail extends DesktopHostProcessItem {
  memorySharedBytes: number;
  executablePath: string | null;
  cwd: string | null;
  openFileDescriptors: number | null;
  diskReadTotalBytes: number | null;
  diskWriteTotalBytes: number | null;
}

export interface DesktopHostTerminateProcessInput {
  force?: boolean;
  sudo?: boolean;
}

export interface DesktopHostTerminateProcessResult {
  pid: number;
  signal: string;
  ok: boolean;
}

export interface DesktopHostSetProcessPriorityInput {
  nice: number;
  sudo?: boolean;
}

export interface DesktopHostSetProcessPriorityResult {
  pid: number;
  nice: number;
  ok: boolean;
}

export interface DesktopHostStartupItem {
  unitName: string;
  description: string;
  activeState: string;
  subState: string;
  unitFileState: string;
  mainPid: number;
  memoryCurrentBytes: number | null;
  cpuUsagePercent: number | null;
}

export interface DesktopHostStartupList {
  items: DesktopHostStartupItem[];
}

export interface DesktopHostToggleStartupInput {
  enabled: boolean;
}

export interface DesktopHostToggleStartupResult {
  unitName: string;
  enabled: boolean;
  ok: boolean;
}

export interface DesktopHostMonitorHistoryPoint {
  atMs: number;
  cpuPercent: number;
  cpuCores: number[];
  memoryPercent: number;
  memoryUsedBytes: number;
  disks: {
    name: string;
    readBytesPerSec: number;
    writeBytesPerSec: number;
    activePercent: number;
  }[];
  networks: {
    name: string;
    rxBytesPerSec: number;
    txBytesPerSec: number;
  }[];
  temperatures: {
    id: string;
    celsius: number;
  }[];
  gpus: {
    id: string;
    utilizationPercent: number | null;
    temperatureCelsius: number | null;
  }[];
}

export interface DesktopHostMonitorHistory {
  nowMs: number;
  intervalMs: number;
  capacitySeconds: number;
  points: DesktopHostMonitorHistoryPoint[];
}

export interface DesktopHostMonitor {
  snapshot(query?: DesktopHostMonitorSnapshotQuery): Promise<DesktopHostMonitorSnapshot>;
  history?(seconds?: number): Promise<DesktopHostMonitorHistory>;
  processDetail(pid: number): Promise<DesktopHostProcessDetail>;
  terminateProcess(
    pid: number,
    input?: DesktopHostTerminateProcessInput,
  ): Promise<DesktopHostTerminateProcessResult>;
  setProcessPriority(
    pid: number,
    input: DesktopHostSetProcessPriorityInput,
  ): Promise<DesktopHostSetProcessPriorityResult>;
  startupItems(): Promise<DesktopHostStartupList>;
  toggleStartup(
    unitName: string,
    input: DesktopHostToggleStartupInput,
  ): Promise<DesktopHostToggleStartupResult>;
}

export type DesktopHostMonitorMethod = `hostMonitor.${keyof DesktopHostMonitor}`;

export interface MonitorSubscription {
  interval: 0 | 1000 | 2000 | 5000;
  query?: DesktopHostMonitorSnapshotQuery;
}
export type MonitorSummary = Pick<
  DesktopHostMonitorSnapshot,
  "sampledAtUtc" | "hostAgentConnected" | "cpu" | "memory" | "disks"
> & {
  networks?: Pick<
    DesktopHostNetworkSnapshot,
    "name" | "isUp" | "isLoopback" | "isPhysical" | "rxBytesPerSec" | "txBytesPerSec"
  >[];
};
export type MonitorFrame =
  | { kind: "summary"; sample: MonitorSummary }
  | { kind: "snapshot"; sample: DesktopHostMonitorSnapshot }
  | { kind: "status"; state: "paused" | "disconnected" | "unavailable" | "forbidden" };

export interface DesktopHostMonitorClient extends DesktopHostMonitor {
  subscribe(
    options: MonitorSubscription,
    listener: (frame: MonitorFrame) => void,
  ): Promise<() => void>;
}
