import { harborEnv } from "@harbor/app-sdk/svelte";
import { HarborApiError } from "./api";

async function requestJson<T>(path: string, init?: RequestInit): Promise<T> {
  const headers = new Headers(init?.headers);
  headers.set("Accept", "application/json");
  headers.set("Accept-Language", harborEnv.locale);
  if (init?.body !== undefined && !headers.has("Content-Type")) {
    headers.set("Content-Type", "application/json");
  }

  const resp = await fetch(path, {
    ...init,
    credentials: "include",
    headers,
  });

  if (resp.status === 204) {
    return undefined as T;
  }

  const text = await resp.text();
  let parsed: unknown = null;
  if (text) {
    try {
      parsed = JSON.parse(text);
    } catch {
      parsed = null;
    }
  }

  if (!resp.ok) {
    const err = parsed as { code?: string; message?: string } | null;
    throw new HarborApiError(
      resp.status,
      err?.code ?? `http_${resp.status}`,
      err?.message ?? `HTTP ${resp.status}`,
    );
  }

  return parsed as T;
}

export interface FileEntryDto {
  readonly name: string;
  readonly relativePath: string;
  readonly isDirectory: boolean;
  readonly sizeBytes: number;
  readonly modifiedAtMs: number;
  readonly extension: string;
}

export interface FileListResponse {
  readonly currentPath: string;
  readonly rootPath: string;
  readonly items: FileEntryDto[];
}

export interface FileTextDto {
  readonly relativePath: string;
  readonly content: string;
  readonly sizeBytes: number;
  readonly modifiedAtMs: number;
}

export interface StorageBucketDto {
  readonly id: string;
  readonly name: string;
  readonly provider: string;
  readonly endpoint: string;
  readonly bucketName: string;
  readonly region: string;
  readonly accessKeyId: string;
  readonly secretKeyRef: string | null;
  readonly prefix: string;
  readonly enabled: boolean;
  readonly updatedAtMs: number;
}

export interface StorageBucketInput {
  readonly name: string;
  readonly provider: string;
  readonly endpoint: string;
  readonly bucketName: string;
  readonly region: string;
  readonly accessKeyId: string;
  readonly secretKeyRef: string | null;
  readonly prefix: string;
  readonly enabled: boolean;
}

export interface HostMountUsageDto {
  readonly mountPoint: string;
  readonly driveFormat: string;
  readonly totalBytes: number;
  readonly usedBytes: number;
  readonly availableBytes: number;
}

export interface HostNetThroughputDto {
  readonly name: string;
  readonly rxBytes: number;
  readonly txBytes: number;
  readonly rxBytesPerSec: number;
  readonly txBytesPerSec: number;
}

export interface HostThermalSensorDto {
  readonly zone: string;
  readonly label: string;
  readonly celsius: number;
}

export interface HostProcessItemDto {
  readonly pid: number;
  readonly name: string;
  readonly state: string;
  readonly rssBytes: number;
  readonly cpuPercent: number;
  readonly command: string;
  readonly isProtected: boolean;
}

export interface HostResourcesSnapshotDto {
  readonly hostname: string;
  readonly osDescription: string;
  readonly uptimeSeconds: number;
  readonly logicalCores: number;
  readonly cpuPercent: number;
  readonly load1: number;
  readonly load5: number;
  readonly load15: number;
  readonly memTotalBytes: number;
  readonly memUsedBytes: number;
  readonly memAvailableBytes: number;
  readonly swapTotalBytes: number;
  readonly swapUsedBytes: number;
  readonly mounts: HostMountUsageDto[];
  readonly interfaces: HostNetThroughputDto[];
  readonly sensors: HostThermalSensorDto[];
  readonly processes: HostProcessItemDto[];
  readonly collectedAtMs: number;
}

export interface HostServiceEntry {
  readonly unit: string;
  readonly loadState: string;
  readonly activeState: string;
  readonly subState: string;
  readonly description: string;
  readonly enabledState: string;
}

export interface HostServiceListResponse {
  readonly items: HostServiceEntry[];
  readonly agentConnected: boolean;
}

export interface HostUnitLogsResponse {
  readonly unit: string;
  readonly lines: string[];
  readonly collectedAtMs: number;
}

export interface HostActionResultDto {
  readonly ok: boolean;
  readonly target: string;
  readonly action: string;
  readonly exitCode: number;
  readonly output: string;
  readonly durationMs: number;
}

export interface HostAptPackageEntry {
  readonly name: string;
  readonly version: string;
  readonly candidateVersion: string;
  readonly architecture: string;
  readonly status: string;
  readonly summary: string;
  readonly upgradable: boolean;
}

export interface HostAptSourceEntry {
  readonly filePath: string;
  readonly entry: string;
}

export interface AptOperationLogDto {
  readonly id: string;
  readonly action: string;
  readonly packageName: string;
  readonly actorUsername: string;
  readonly exitCode: number;
  readonly status: string;
  readonly outputText: string;
  readonly durationMs: number;
  readonly createdAtMs: number;
}

export interface HostJournalEntry {
  readonly timestampMs: number;
  readonly unit: string;
  readonly priority: string;
  readonly pid: number;
  readonly message: string;
}

export interface SystemJournalResponse {
  readonly entries: HostJournalEntry[];
  readonly collectedAtMs: number;
}

export interface HostToolchainEntry {
  readonly name: string;
  readonly category: string;
  readonly installed: boolean;
  readonly binaryPath: string;
  readonly version: string;
}

export interface NetworkInterfaceAddressDto {
  readonly name: string;
  readonly status: string;
  readonly macAddress: string;
  readonly addresses: string[];
  readonly isLoopback: boolean;
}

export interface ListeningPortDto {
  readonly protocol: string;
  readonly localAddress: string;
  readonly port: number;
  readonly state: string;
  readonly pid: number | null;
  readonly processName: string;
  readonly isLoopback: boolean;
}

export interface HostNetworkSnapshotDto {
  readonly interfaces: NetworkInterfaceAddressDto[];
  readonly listeningPorts: ListeningPortDto[];
  readonly devPreviewOrigin: string;
  readonly collectedAtMs: number;
}

export interface DevPreviewTicketDto {
  readonly port: number;
  readonly ticket: string;
  readonly previewOrigin: string;
  readonly bootstrapUrl: string;
  readonly expiresInSeconds: number;
}

export const hostApi = {
  // Harbor File & Object Storage Buckets
  listFiles: (path = "") =>
    requestJson<FileListResponse>(`/api/system/files/list?path=${encodeURIComponent(path)}`),
  readFileText: (path: string) =>
    requestJson<FileTextDto>(`/api/system/files/text?path=${encodeURIComponent(path)}`),
  saveFileText: (relativePath: string, content: string) =>
    requestJson<FileEntryDto>("/api/system/files/text", {
      method: "PUT",
      body: JSON.stringify({ relativePath, content }),
    }),
  createDirectory: (relativePath: string) =>
    requestJson<FileEntryDto>("/api/system/files/mkdir", {
      method: "POST",
      body: JSON.stringify({ relativePath }),
    }),
  renameFile: (sourcePath: string, targetName: string) =>
    requestJson<FileEntryDto>("/api/system/files/rename", {
      method: "POST",
      body: JSON.stringify({ sourcePath, targetName }),
    }),
  uploadFileBase64: (directoryPath: string, fileName: string, contentBase64: string) =>
    requestJson<FileEntryDto>("/api/system/files/upload", {
      method: "POST",
      body: JSON.stringify({ directoryPath, fileName, contentBase64 }),
    }),
  downloadUrl: (relativePath: string) =>
    `/api/system/files/download?path=${encodeURIComponent(relativePath)}`,
  zipEntry: (sourcePath: string, targetPath: string) =>
    requestJson<FileEntryDto>("/api/system/files/zip", {
      method: "POST",
      body: JSON.stringify({ sourcePath, targetPath }),
    }),
  unzipArchive: (sourcePath: string, targetPath: string) =>
    requestJson<FileListResponse>("/api/system/files/unzip", {
      method: "POST",
      body: JSON.stringify({ sourcePath, targetPath }),
    }),
  deleteFileEntry: (relativePath: string) =>
    requestJson<void>(`/api/system/files?path=${encodeURIComponent(relativePath)}`, {
      method: "DELETE",
    }),

  listBuckets: () => requestJson<{ items: StorageBucketDto[] }>("/api/system/files/buckets"),
  createBucket: (input: StorageBucketInput) =>
    requestJson<StorageBucketDto>("/api/system/files/buckets", {
      method: "POST",
      body: JSON.stringify(input),
    }),
  updateBucket: (id: string, input: StorageBucketInput) =>
    requestJson<StorageBucketDto>(`/api/system/files/buckets/${encodeURIComponent(id)}`, {
      method: "PUT",
      body: JSON.stringify(input),
    }),
  deleteBucket: (id: string) =>
    requestJson<void>(`/api/system/files/buckets/${encodeURIComponent(id)}`, {
      method: "DELETE",
    }),

  // Harbor Resources
  getResources: () => requestJson<HostResourcesSnapshotDto>("/api/system/host/resources"),
  signalProcess: (pid: number, signal: "SIGTERM" | "SIGKILL") =>
    requestJson<HostActionResultDto>(`/api/system/host/processes/${pid}/signal`, {
      method: "POST",
      body: JSON.stringify({ signal }),
    }),

  // Harbor Services (systemd)
  listServices: (search = "", state = "") => {
    const qs = new URLSearchParams();
    if (search) qs.set("search", search);
    if (state) qs.set("state", state);
    const suffix = qs.toString() ? `?${qs.toString()}` : "";
    return requestJson<HostServiceListResponse>(`/api/system/host/services${suffix}`);
  },
  getServiceLogs: (unit: string, lines = 120) =>
    requestJson<HostUnitLogsResponse>(
      `/api/system/host/services/${encodeURIComponent(unit)}/logs?lines=${lines}`,
    ),
  controlService: (
    unit: string,
    action: "start" | "stop" | "restart" | "enable" | "disable",
  ) =>
    requestJson<HostActionResultDto>(
      `/api/system/host/services/${encodeURIComponent(unit)}/action`,
      {
        method: "POST",
        body: JSON.stringify({ action }),
      },
    ),

  // Harbor Apt
  listAptPackages: (filter: "installed" | "upgradable" = "installed", search = "", limit = 200) => {
    const qs = new URLSearchParams({ filter, limit: String(limit) });
    if (search) qs.set("search", search);
    return requestJson<{ items: HostAptPackageEntry[] }>(
      `/api/system/host/apt/packages?${qs.toString()}`,
    );
  },
  listAptSources: () =>
    requestJson<{ items: HostAptSourceEntry[] }>("/api/system/host/apt/sources"),
  listAptHistory: () =>
    requestJson<{ items: AptOperationLogDto[] }>("/api/system/host/apt/history"),
  runAptAction: (action: "update" | "install" | "remove" | "upgrade", packageName?: string) =>
    requestJson<HostActionResultDto>("/api/system/host/apt/action", {
      method: "POST",
      body: JSON.stringify({ action, packageName: packageName ?? null }),
    }),

  // System Logs & Toolchain
  querySystemLogs: (params: { unit?: string; priority?: string; search?: string; lines?: number }) => {
    const qs = new URLSearchParams();
    if (params.unit) qs.set("unit", params.unit);
    if (params.priority) qs.set("priority", params.priority);
    if (params.search) qs.set("search", params.search);
    if (params.lines) qs.set("lines", String(params.lines));
    const suffix = qs.toString() ? `?${qs.toString()}` : "";
    return requestJson<SystemJournalResponse>(`/api/system/host/logs${suffix}`);
  },
  inspectToolchain: () =>
    requestJson<{ items: HostToolchainEntry[] }>("/api/system/host/toolchain"),
  vacuumJournal: (maxSizeMb: number) =>
    requestJson<HostActionResultDto>("/api/system/host/logs/vacuum", {
      method: "POST",
      body: JSON.stringify({ maxSizeMb }),
    }),

  // Harbor Network & :8082 DevPreview
  getNetworkSnapshot: () => requestJson<HostNetworkSnapshotDto>("/api/system/host/network"),
  issuePreviewTicket: (port: number, redirectPath = "/") =>
    requestJson<DevPreviewTicketDto>("/api/system/host/network/preview-ticket", {
      method: "POST",
      body: JSON.stringify({ port, redirectPath }),
    }),
};
