import type {
  DesktopHostDockerContainerAction,
  DesktopHostDockerContainerSortField,
  DesktopHostDockerJobLogLine,
  DesktopHostDockerJobStatus,
  DesktopHostDockerPruneTarget,
  DesktopHostDockerSortOrder,
  DesktopHostDockerStackAction,
} from "@mistyberry/desktop-sdk";

export type SemanticTone = "success" | "danger" | "warning" | "info" | "neutral";

export type DockerWorkspaceTab =
  | "overview"
  | "stacks"
  | "containers"
  | "images"
  | "registry"
  | "networks-volumes"
  | "logs";

export type DockerStorageSubTab = "networks" | "volumes";

export interface DockerHostTargetOption {
  id: string;
  label: string;
  endpoint: string;
  kind: "local" | "remote";
  disabled?: boolean;
}

export interface ContainerActionMeta {
  action: DesktopHostDockerContainerAction;
  label: string;
  danger: boolean;
  requiresConfirm: boolean;
}

export interface StackActionMeta {
  action: DesktopHostDockerStackAction;
  label: string;
  commandHint: string;
  danger: boolean;
}

export interface PruneTargetMeta {
  target: DesktopHostDockerPruneTarget;
  label: string;
  description: string;
  danger: boolean;
}

export interface ContainerFilterState {
  onlyRunning: boolean;
  search: string;
  sortBy: DesktopHostDockerContainerSortField;
  sortOrder: DesktopHostDockerSortOrder;
}

export type StreamJobSourceKind = "stack" | "image";

export interface StreamJobTrackerState {
  sourceKind: StreamJobSourceKind;
  jobId: string;
  title: string;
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

export type TerminalSessionState = "idle" | "connecting" | "connected" | "exited" | "error";

export interface RegistryReference {
  reference: string;
  registry: string;
  repository: string;
  version: string;
  sizeBytes: number;
}
