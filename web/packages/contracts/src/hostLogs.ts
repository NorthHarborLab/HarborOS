export interface DesktopHostLogSources {
  journaldAvailable: boolean;
  hostAgentConnected: boolean;
  units: string[];
}
export interface DesktopHostLogItem {
  cursor: string;
  timestamp: string;
  unit: string;
  priority: string;
  pid: number | null;
  identifier: string;
  message: string;
}
export interface DesktopHostLogQueryResult {
  journaldAvailable: boolean;
  notice: string | null;
  totalReturned: number;
  items: DesktopHostLogItem[];
}
export interface DesktopHostToolchain {
  id: string;
  name: string;
  category: string;
  installed: boolean;
  version: string | null;
  executablePath: string | null;
  hint: string | null;
}
export interface DesktopHostRegistry {
  ecosystem: string;
  source: string;
  configPath: string;
}
export interface DesktopHostToolchainSnapshot {
  osDescription: string;
  kernelVersion: string;
  architecture: string;
  capturedAt: string;
  installedCount: number;
  totalProbed: number;
  toolchains: DesktopHostToolchain[];
  registries: DesktopHostRegistry[];
}
export interface DesktopHostLogQuery {
  unit?: string;
  priority?: "all" | "err" | "warning" | "info" | "debug";
  sinceMinutes?: number;
  search?: string;
  limit?: number;
}
export interface DesktopHostLogBackup {
  archivePath: string;
  sizeBytes: number;
}
export interface DesktopHostLogCleanup {
  retainDays: number;
  confirmed: true;
}
export interface DesktopHostLogMaintenanceSchedule {
  logCleanupEnabled: boolean;
  retainDays: number;
  backupBeforeCleanup: boolean;
  logScheduleKind: "interval" | "cron";
  logIntervalSeconds: number;
  logCronExpression: string | null;
  partitionsEnabled: boolean;
  deliveryHistoryRetentionDays: number;
  partitionScheduleKind: "interval" | "cron";
  partitionIntervalSeconds: number;
  partitionCronExpression: string | null;
  timeZoneId: string;
  revision: string;
  updatedAtUtc: string;
  logNextRunAt?: string | null;
  logLastStatus?: string | null;
  logLastSucceededAt?: string | null;
  partitionNextRunAt?: string | null;
  partitionLastStatus?: string | null;
  partitionLastSucceededAt?: string | null;
  synced?: boolean;
}
export interface DesktopUpdateHostLogMaintenanceScheduleInput {
  logCleanupEnabled: boolean;
  retainDays: number;
  backupBeforeCleanup: boolean;
  logScheduleKind: "interval" | "cron";
  logIntervalSeconds: number;
  logCronExpression: string | null;
  partitionsEnabled: boolean;
  deliveryHistoryRetentionDays: number;
  partitionScheduleKind: "interval" | "cron";
  partitionIntervalSeconds: number;
  partitionCronExpression: string | null;
  timeZoneId: string;
  revision?: string | null;
}
export interface DesktopHostLogs {
  backup(): Promise<DesktopHostLogBackup>;
  cleanup(input: DesktopHostLogCleanup): Promise<{ retainDays: number }>;
  schedule(): Promise<DesktopHostLogMaintenanceSchedule>;
  updateSchedule(
    input: DesktopUpdateHostLogMaintenanceScheduleInput,
  ): Promise<DesktopHostLogMaintenanceSchedule>;
  sources(): Promise<DesktopHostLogSources>;
  query(query?: DesktopHostLogQuery): Promise<DesktopHostLogQueryResult>;
  toolchains(): Promise<DesktopHostToolchainSnapshot>;
}
export type DesktopHostLogsMethod = `hostLogs.${keyof DesktopHostLogs}`;
