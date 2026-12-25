export type DesktopHostServiceStateFilter =
  | "all"
  | "running"
  | "failed"
  | "inactive"
  | "enabled"
  | "favorites";

export type DesktopHostServiceControlAction =
  | "start"
  | "stop"
  | "restart"
  | "reload"
  | "enable"
  | "disable";

export type DesktopHostServiceSortField =
  | "favorite"
  | "unitName"
  | "activeState"
  | "unitFileState"
  | "memory"
  | "cpu";

export type DesktopHostServiceSortOrder = "asc" | "desc";

export interface DesktopHostServiceListQuery {
  search?: string;
  state?: DesktopHostServiceStateFilter;
  sortBy?: DesktopHostServiceSortField;
  sortOrder?: DesktopHostServiceSortOrder;
  page?: number;
  pageSize?: number;
}

export interface DesktopHostServiceItem {
  unitName: string;
  displayName: string;
  description: string;
  loadState: string;
  activeState: string;
  subState: string;
  unitFileState: string;
  mainPid: number;
  memoryCurrentBytes: number | null;
  cpuUsageNanoseconds: number | null;
  cpuUsagePercent: number | null;
  activeSince: string | null;
  favorite: boolean;
  canControl: boolean;
}

export interface DesktopHostServiceSummary {
  total: number;
  running: number;
  failed: number;
  enabled: number;
  favorites: number;
  totalMemoryBytes?: number;
}

export interface DesktopHostServiceList {
  hostAgentConnected: boolean;
  summary: DesktopHostServiceSummary;
  items: DesktopHostServiceItem[];
  total: number;
  page: number;
  pageSize: number;
}

export interface DesktopHostServiceDetail {
  service: DesktopHostServiceItem;
  fragmentPath: string | null;
  execMainStatus: number | null;
  cpuTimeMs: number | null;
  unitFileContent: string;
}

export interface DesktopHostServiceLogsQuery {
  lines?: number;
  search?: string;
}

export interface DesktopHostServiceLogEntry {
  timestamp: string;
  priority: string;
  pid: number | null;
  message: string;
}

export interface DesktopHostServiceLogs {
  unitName: string;
  items: DesktopHostServiceLogEntry[];
  notice: string | null;
}

export interface DesktopHostServices {
  list(query?: DesktopHostServiceListQuery): Promise<DesktopHostServiceList>;
  detail(unitName: string): Promise<DesktopHostServiceDetail>;
  logs(unitName: string, query?: DesktopHostServiceLogsQuery): Promise<DesktopHostServiceLogs>;
  control(
    unitName: string,
    action: DesktopHostServiceControlAction,
  ): Promise<DesktopHostServiceItem>;
  daemonReload(): Promise<{ reloaded: boolean }>;
  setFavorite(
    unitName: string,
    favorite: boolean,
  ): Promise<{ unitName: string; favorite: boolean }>;
}

export type DesktopHostServicesMethod = `hostServices.${keyof DesktopHostServices}`;
