export type DesktopHostPackageSortField = "name" | "size" | "installedSize" | "version";

export type DesktopHostPackageSortOrder = "asc" | "desc";

export type DesktopHostPackageJobAction =
  | "update"
  | "install"
  | "upgrade"
  | "remove"
  | "upgrade-all";

export type DesktopHostPackageJobStatus =
  | "queued"
  | "running"
  | "succeeded"
  | "failed"
  | "cancelled";

export interface DesktopHostPackageOverview {
  hostAgentConnected: boolean;
  backend: string;
  available: boolean;
  osPrettyName: string | null;
  architecture: string | null;
  installedCount: number;
  upgradableCount: number;
  securityUpgradableCount: number;
  installedSizeBytes: number | null;
  lastUpdatedAt: string | null;
  rebootRequired: boolean;
  canManage: boolean;
}

export interface DesktopHostPackageInstalledQuery {
  search?: string;
  sortBy?: DesktopHostPackageSortField;
  sortOrder?: DesktopHostPackageSortOrder;
  page?: number;
  pageSize?: number;
}

export interface DesktopHostInstalledPackageItem {
  name: string;
  version: string;
  installedSizeBytes: number;
  status: string;
  architecture: string;
  summary: string;
  protected: boolean;
}

export interface DesktopHostInstalledPackageList {
  items: DesktopHostInstalledPackageItem[];
  total: number;
  page: number;
  pageSize: number;
}

export interface DesktopHostUpgradablePackageItem {
  name: string;
  currentVersion: string;
  candidateVersion: string;
  architecture: string;
  repository: string | null;
  isSecurity: boolean;
  summary: string | null;
}

export interface DesktopHostUpgradablePackageList {
  items: DesktopHostUpgradablePackageItem[];
  total: number;
  securityCount: number;
}

export interface DesktopHostRepositoryPackageItem {
  name: string;
  summary: string;
  version: string | null;
  architecture: string | null;
  installed: boolean;
  installedVersion: string | null;
}

export interface DesktopHostRepositorySearchResult {
  query: string;
  items: DesktopHostRepositoryPackageItem[];
  total: number;
}

export interface DesktopHostPackageDetail {
  name: string;
  version: string;
  candidateVersion: string | null;
  installedVersion: string | null;
  installed: boolean;
  protected: boolean;
  architecture: string;
  section: string | null;
  priority: string | null;
  maintainer: string | null;
  homepage: string | null;
  installedSizeBytes: number | null;
  downloadSizeBytes: number | null;
  depends: string[];
  summary: string;
  description: string;
  rawOutput: string | null;
}

export interface DesktopHostPackageJobStartInput {
  action: DesktopHostPackageJobAction;
  packages?: string[];
}

export interface DesktopHostPackageJobLogLine {
  seq: number;
  timestamp: string;
  stream: "stdout" | "stderr" | "system";
  line: string;
}

export interface DesktopHostPackageJob {
  jobId: string;
  action: DesktopHostPackageJobAction;
  packages: string[];
  status: DesktopHostPackageJobStatus;
  startedAt: string;
  completedAt: string | null;
  exitCode: number | null;
  errorMessage: string | null;
  nextSeq: number;
  logs: DesktopHostPackageJobLogLine[];
}

export interface DesktopAptSource {
  id: string;
  revision: string;
  file: string;
  types: string;
  uri: string;
  suites: string;
  components: string;
  signedBy: string;
  enabled: boolean;
  editable: boolean;
}

export type DesktopAptSourceChange =
  | {
      action: "add";
      uri: string;
      suites: string;
      components: string;
      signedBy: string;
      types: string;
    }
  | {
      action: "edit";
      id: string;
      revision: string;
      uri: string;
      suites: string;
      components: string;
    }
  | { action: "enable" | "disable" | "delete"; id: string; revision: string };

export interface DesktopHostPackages {
  sources(): Promise<DesktopAptSource[]>;
  changeSource(input: DesktopAptSourceChange): Promise<void>;
  overview(): Promise<DesktopHostPackageOverview>;
  installed(query?: DesktopHostPackageInstalledQuery): Promise<DesktopHostInstalledPackageList>;
  upgradable(search?: string): Promise<DesktopHostUpgradablePackageList>;
  search(query: string, limit?: number): Promise<DesktopHostRepositorySearchResult>;
  detail(name: string): Promise<DesktopHostPackageDetail>;
  startJob(input: DesktopHostPackageJobStartInput): Promise<DesktopHostPackageJob>;
  getJob(jobId: string, afterSeq?: number): Promise<DesktopHostPackageJob>;
}

export type DesktopHostPackagesMethod = `hostPackages.${keyof DesktopHostPackages}`;
