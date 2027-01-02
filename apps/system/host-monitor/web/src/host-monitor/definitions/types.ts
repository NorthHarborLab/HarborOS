import type {
  createDesktopClient,
  DesktopHostMonitorHistory,
  DesktopHostMonitorHistoryPoint,
  DesktopHostMonitorSnapshot,
  DesktopHostProcessDetail,
  DesktopHostStartupItem,
  DesktopSudoStatus,
} from "@mistyberry/desktop-sdk";

export type HostDesktopClient = ReturnType<typeof createDesktopClient>;
export type HostMonitorHistory = DesktopHostMonitorHistory;
export type HostMonitorHistoryPoint = DesktopHostMonitorHistoryPoint;
export type HostMonitorSnapshot = DesktopHostMonitorSnapshot;
export type HostMonitorSnapshotQuery = NonNullable<
  Parameters<HostDesktopClient["hostMonitor"]["snapshot"]>[0]
>;
export type ProcessSortField = NonNullable<HostMonitorSnapshotQuery["sortBy"]>;
export type ProcessSortOrder = NonNullable<HostMonitorSnapshotQuery["sortOrder"]>;

export type HostCpuMetrics = HostMonitorSnapshot["cpu"];
export type HostCpuCoreMetric = HostCpuMetrics["cores"][number];
export type HostMemoryMetrics = HostMonitorSnapshot["memory"];
export type HostDiskMetrics = HostMonitorSnapshot["disks"][number];
export type HostDiskMount = HostDiskMetrics["mounts"][number];
export type HostNetworkMetrics = HostMonitorSnapshot["networks"][number];
export type HostUserMetric = HostMonitorSnapshot["users"][number];
export type HostProcessItem = HostMonitorSnapshot["processes"][number];
export type HostProcessDetail = DesktopHostProcessDetail;
export type HostStartupItem = DesktopHostStartupItem;
export type HostSudoStatus = DesktopSudoStatus;

export type MonitorViewKey = "processes" | "performance" | "users" | "startup";

export type RefreshRateTier = 1000 | 2000 | 5000;

export type ProcessStateFilter = "all" | "running" | "sleeping" | "zombie";

export type StartupStateFilter = "all" | "enabled" | "disabled" | "running";

export type CpuChartMode = "overall" | "logical";

export type PerformanceTargetKind = "cpu" | "memory" | "disk" | "network" | "gpu" | "temperature";

export interface PerformanceSelection {
  kind: PerformanceTargetKind;
  deviceId?: string;
}

export type SemanticTone = "success" | "warning" | "danger" | "info" | "neutral";

export type HeatTier = "none" | "low" | "medium" | "high" | "critical";

export interface MemoryCompositionSegment {
  key: "used" | "buffers" | "cached" | "free";
  label: string;
  bytes: number;
  percent: number;
  tooltip: string;
}

export interface NicePriorityPreset {
  key: string;
  label: string;
  nice: number;
  description: string;
}
