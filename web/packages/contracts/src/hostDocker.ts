import type { DesktopTerminalTicket } from "./hostTerminal";

export type DesktopHostDockerContainerSortField = "name" | "state" | "cpu" | "memory" | "created";

export type DesktopHostDockerSortOrder = "asc" | "desc";

export type DesktopHostDockerContainerAction =
  | "start"
  | "stop"
  | "restart"
  | "pause"
  | "unpause"
  | "remove";

export type DesktopHostDockerStackAction = "up" | "down" | "restart" | "pull" | "stop" | "start";

export type DesktopHostDockerPruneTarget =
  | "containers"
  | "images"
  | "networks"
  | "volumes"
  | "build-cache"
  | "system";

export type DesktopHostDockerJobStatus =
  | "queued"
  | "running"
  | "succeeded"
  | "failed"
  | "cancelled";

export interface DesktopHostDockerOverview {
  hostAgentConnected: boolean;
  available: boolean;
  canManage: boolean;
  serverVersion: string | null;
  apiVersion: string | null;
  operatingSystem: string | null;
  architecture: string | null;
  kernelVersion: string | null;
  storageDriver: string | null;
  cgroupVersion: string | null;
  rootDir: string | null;
  containersTotal: number;
  containersRunning: number;
  containersPaused: number;
  containersStopped: number;
  imagesCount: number;
  networksCount: number;
  volumesCount: number;
  cpus: number | null;
  memoryTotalBytes: number | null;
  imagesSizeBytes: number | null;
  containersSizeBytes: number | null;
  volumesSizeBytes: number | null;
  buildCacheSizeBytes: number | null;
  reclaimableBytes: number | null;
}

export interface DesktopHostDockerContainerQuery {
  all?: boolean;
  search?: string;
  sortBy?: DesktopHostDockerContainerSortField;
  sortOrder?: DesktopHostDockerSortOrder;
}

export interface DesktopHostDockerPortBinding {
  ip: string | null;
  privatePort: number;
  publicPort: number | null;
  protocol: string;
}

export interface DesktopHostDockerContainerItem {
  id: string;
  shortId: string;
  name: string;
  image: string;
  command: string;
  state: string;
  status: string;
  createdAt: string;
  ports: DesktopHostDockerPortBinding[];
  composeProject: string | null;
  composeService: string | null;
  cpuPercent: number | null;
  memoryUsageBytes: number | null;
  memoryLimitBytes: number | null;
  memoryPercent: number | null;
  networkRxBytes: number | null;
  networkTxBytes: number | null;
  protected: boolean;
}

export interface DesktopHostDockerContainerList {
  items: DesktopHostDockerContainerItem[];
  total: number;
}

export interface DesktopHostDockerContainerActionInput {
  action: DesktopHostDockerContainerAction;
  force?: boolean;
  removeVolumes?: boolean;
}

export interface DesktopHostDockerContainerActionResult {
  id: string;
  action: DesktopHostDockerContainerAction;
  succeeded: boolean;
  message: string | null;
}

export interface DesktopHostDockerLogsQuery {
  tail?: number;
  sinceSeconds?: number;
  timestamps?: boolean;
  search?: string;
}

export interface DesktopHostDockerLogEntry {
  timestamp: string | null;
  stream: "stdout" | "stderr";
  message: string;
}

export interface DesktopHostDockerContainerLogs {
  containerId: string;
  items: DesktopHostDockerLogEntry[];
  truncated: boolean;
}

export interface DesktopHostDockerExecTicketInput {
  shell?: string;
  user?: string;
  cwd?: string;
  cols?: number;
  rows?: number;
}

export interface DesktopHostDockerStackSummary {
  name: string;
  directory: string;
  composeFile: string;
  status: string;
  runningServices: number;
  totalServices: number;
  updatedAt: string | null;
  managed: boolean;
}

export interface DesktopHostDockerStackDetail {
  name: string;
  directory: string;
  composeFile: string;
  content: string;
  envContent: string | null;
  updatedAt: string | null;
  managed: boolean;
}

export interface DesktopHostDockerSaveStackInput {
  content: string;
  envContent?: string | null;
}

export interface DesktopHostDockerStartStackJobInput {
  action: DesktopHostDockerStackAction;
  removeOrphans?: boolean;
  forceRecreate?: boolean;
}

export interface DesktopHostDockerJobLogLine {
  seq: number;
  timestamp: string;
  stream: "stdout" | "stderr" | "system";
  line: string;
}

export interface DesktopHostDockerStreamJob {
  jobId: string;
  target: string;
  action: string;
  status: DesktopHostDockerJobStatus;
  startedAt: string;
  completedAt: string | null;
  exitCode: number | null;
  errorMessage: string | null;
  nextSeq: number;
  logs: DesktopHostDockerJobLogLine[];
}

export interface DesktopHostDockerImageItem {
  id: string;
  shortId: string;
  repoTags: string[];
  repoDigests: string[];
  sizeBytes: number;
  createdAt: string;
  containersCount: number;
  dangling: boolean;
}

export interface DesktopHostDockerPullImageInput {
  reference: string;
}

export interface DesktopHostDockerRemoveImageResult {
  id: string;
  removed: boolean;
  untagged: string[];
  deleted: string[];
}

export interface DesktopHostDockerPruneResult {
  target: DesktopHostDockerPruneTarget;
  reclaimedBytes: number;
  deletedCount: number;
  deletedItems: string[];
}

export interface DesktopHostDockerNetworkItem {
  id: string;
  shortId: string;
  name: string;
  driver: string;
  scope: string;
  internal: boolean;
  subnet: string | null;
  gateway: string | null;
  containersCount: number;
  createdAt: string | null;
  builtin: boolean;
}

export interface DesktopHostDockerVolumeItem {
  name: string;
  driver: string;
  mountpoint: string;
  scope: string;
  sizeBytes: number | null;
  containersCount: number | null;
  createdAt: string | null;
}

export interface DesktopHostDocker {
  overview(): Promise<DesktopHostDockerOverview>;
  containers(query?: DesktopHostDockerContainerQuery): Promise<DesktopHostDockerContainerList>;
  containerAction(
    id: string,
    input: DesktopHostDockerContainerActionInput,
  ): Promise<DesktopHostDockerContainerActionResult>;
  containerLogs(
    id: string,
    query?: DesktopHostDockerLogsQuery,
  ): Promise<DesktopHostDockerContainerLogs>;
  createExecTicket(
    id: string,
    input?: DesktopHostDockerExecTicketInput,
  ): Promise<DesktopTerminalTicket>;
  stacks(): Promise<DesktopHostDockerStackSummary[]>;
  readStack(name: string): Promise<DesktopHostDockerStackDetail>;
  saveStack(
    name: string,
    input: DesktopHostDockerSaveStackInput,
  ): Promise<DesktopHostDockerStackDetail>;
  startStackJob(
    name: string,
    input: DesktopHostDockerStartStackJobInput,
  ): Promise<DesktopHostDockerStreamJob>;
  getStackJob(jobId: string, afterSeq?: number): Promise<DesktopHostDockerStreamJob>;
  images(): Promise<DesktopHostDockerImageItem[]>;
  pullImage(input: DesktopHostDockerPullImageInput): Promise<DesktopHostDockerStreamJob>;
  getImageJob(jobId: string, afterSeq?: number): Promise<DesktopHostDockerStreamJob>;
  removeImage(id: string, force?: boolean): Promise<DesktopHostDockerRemoveImageResult>;
  prune(target: DesktopHostDockerPruneTarget): Promise<DesktopHostDockerPruneResult>;
  networks(): Promise<DesktopHostDockerNetworkItem[]>;
  volumes(): Promise<DesktopHostDockerVolumeItem[]>;
}

export type DesktopHostDockerMethod = `hostDocker.${keyof DesktopHostDocker}`;
