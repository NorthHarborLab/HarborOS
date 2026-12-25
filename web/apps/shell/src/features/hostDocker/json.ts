import type {
  DesktopHostDockerContainerAction,
  DesktopHostDockerContainerActionResult,
  DesktopHostDockerContainerItem,
  DesktopHostDockerContainerList,
  DesktopHostDockerContainerLogs,
  DesktopHostDockerImageItem,
  DesktopHostDockerJobLogLine,
  DesktopHostDockerJobStatus,
  DesktopHostDockerLogEntry,
  DesktopHostDockerNetworkItem,
  DesktopHostDockerOverview,
  DesktopHostDockerPortBinding,
  DesktopHostDockerPruneResult,
  DesktopHostDockerPruneTarget,
  DesktopHostDockerRemoveImageResult,
  DesktopHostDockerStackDetail,
  DesktopHostDockerStackSummary,
  DesktopHostDockerStreamJob,
  DesktopHostDockerVolumeItem,
} from "@desktop/contracts";

function asRecord(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) {
    throw new Error("容器管理响应格式无效");
  }
  return value as Record<string, unknown>;
}

function asString(value: unknown): string {
  if (typeof value !== "string") throw new Error("容器管理响应字符串字段无效");
  return value;
}

function asNumber(value: unknown): number {
  if (typeof value !== "number" || !Number.isFinite(value)) {
    throw new Error("容器管理响应数值字段无效");
  }
  return value;
}

function asBool(value: unknown): boolean {
  if (typeof value !== "boolean") throw new Error("容器管理响应布尔字段无效");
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

function extractList(value: unknown, label: string): unknown[] {
  if (Array.isArray(value)) return value;
  const r = asRecord(value);
  if (Array.isArray(r.items)) return r.items;
  throw new Error(`${label}列表无效`);
}

export function parseHostDockerOverview(value: unknown): DesktopHostDockerOverview {
  const r = asRecord(value);
  return {
    hostAgentConnected: r.hostAgentConnected === undefined ? true : asBool(r.hostAgentConnected),
    available: r.available === undefined ? true : asBool(r.available),
    canManage: r.canManage === undefined ? false : asBool(r.canManage),
    serverVersion: asNullableString(r.serverVersion),
    apiVersion: asNullableString(r.apiVersion),
    operatingSystem: asNullableString(r.operatingSystem),
    architecture: asNullableString(r.architecture),
    kernelVersion: asNullableString(r.kernelVersion),
    storageDriver: asNullableString(r.storageDriver),
    cgroupVersion: asNullableString(r.cgroupVersion),
    rootDir: asNullableString(r.rootDir),
    containersTotal: r.containersTotal === undefined ? 0 : asNumber(r.containersTotal),
    containersRunning: r.containersRunning === undefined ? 0 : asNumber(r.containersRunning),
    containersPaused: r.containersPaused === undefined ? 0 : asNumber(r.containersPaused),
    containersStopped: r.containersStopped === undefined ? 0 : asNumber(r.containersStopped),
    imagesCount: r.imagesCount === undefined ? 0 : asNumber(r.imagesCount),
    networksCount: r.networksCount === undefined ? 0 : asNumber(r.networksCount),
    volumesCount: r.volumesCount === undefined ? 0 : asNumber(r.volumesCount),
    cpus: asNullableNumber(r.cpus),
    memoryTotalBytes: asNullableNumber(r.memoryTotalBytes),
    imagesSizeBytes: asNullableNumber(r.imagesSizeBytes),
    containersSizeBytes: asNullableNumber(r.containersSizeBytes),
    volumesSizeBytes: asNullableNumber(r.volumesSizeBytes),
    buildCacheSizeBytes: asNullableNumber(r.buildCacheSizeBytes),
    reclaimableBytes: asNullableNumber(r.reclaimableBytes),
  };
}

function parsePortBinding(value: unknown): DesktopHostDockerPortBinding {
  const r = asRecord(value);
  return {
    ip: asNullableString(r.ip),
    privatePort: asNumber(r.privatePort),
    publicPort: asNullableNumber(r.publicPort),
    protocol: r.protocol === undefined ? "tcp" : asString(r.protocol),
  };
}

export function parseHostDockerContainerItem(value: unknown): DesktopHostDockerContainerItem {
  const r = asRecord(value);
  const id = asString(r.id);
  return {
    id,
    shortId: r.shortId === undefined ? id.slice(0, 12) : asString(r.shortId),
    name: asString(r.name),
    image: asString(r.image),
    command: r.command === undefined ? "" : asString(r.command),
    state: asString(r.state),
    status: r.status === undefined ? asString(r.state) : asString(r.status),
    createdAt: r.createdAt === undefined ? "" : asString(r.createdAt),
    ports: Array.isArray(r.ports) ? r.ports.map(parsePortBinding) : [],
    composeProject: asNullableString(r.composeProject),
    composeService: asNullableString(r.composeService),
    cpuPercent: asNullableNumber(r.cpuPercent),
    memoryUsageBytes: asNullableNumber(r.memoryUsageBytes),
    memoryLimitBytes: asNullableNumber(r.memoryLimitBytes),
    memoryPercent: asNullableNumber(r.memoryPercent),
    networkRxBytes: asNullableNumber(r.networkRxBytes),
    networkTxBytes: asNullableNumber(r.networkTxBytes),
    protected: r.protected === undefined ? false : asBool(r.protected),
  };
}

export function parseHostDockerContainerList(value: unknown): DesktopHostDockerContainerList {
  if (Array.isArray(value)) {
    const items = value.map(parseHostDockerContainerItem);
    return { items, total: items.length };
  }
  const r = asRecord(value);
  if (!Array.isArray(r.items)) throw new Error("容器列表无效");
  const items = r.items.map(parseHostDockerContainerItem);
  return {
    items,
    total: r.total === undefined ? items.length : asNumber(r.total),
  };
}

export function parseHostDockerContainerActionResult(
  value: unknown,
): DesktopHostDockerContainerActionResult {
  const r = asRecord(value);
  const action = asString(r.action) as DesktopHostDockerContainerAction;
  return {
    id: asString(r.id),
    action,
    succeeded: r.succeeded === undefined ? true : asBool(r.succeeded),
    message: asNullableString(r.message),
  };
}

function parseDockerLogEntry(value: unknown): DesktopHostDockerLogEntry {
  const r = asRecord(value);
  return {
    timestamp: asNullableString(r.timestamp),
    stream: r.stream === "stderr" ? "stderr" : "stdout",
    message: asString(r.message),
  };
}

export function parseHostDockerContainerLogs(value: unknown): DesktopHostDockerContainerLogs {
  const r = asRecord(value);
  if (!Array.isArray(r.items)) throw new Error("容器日志列表无效");
  return {
    containerId: asString(r.containerId),
    items: r.items.map(parseDockerLogEntry),
    truncated: r.truncated === undefined ? false : asBool(r.truncated),
  };
}

export function parseHostDockerStackSummary(value: unknown): DesktopHostDockerStackSummary {
  const r = asRecord(value);
  return {
    name: asString(r.name),
    directory: r.directory === undefined ? "" : asString(r.directory),
    composeFile: r.composeFile === undefined ? "compose.yaml" : asString(r.composeFile),
    status: r.status === undefined ? "defined" : asString(r.status),
    runningServices: r.runningServices === undefined ? 0 : asNumber(r.runningServices),
    totalServices: r.totalServices === undefined ? 0 : asNumber(r.totalServices),
    updatedAt: asNullableString(r.updatedAt),
    managed: r.managed === undefined ? true : asBool(r.managed),
  };
}

export function parseHostDockerStacks(value: unknown): DesktopHostDockerStackSummary[] {
  return extractList(value, "Compose 项目").map(parseHostDockerStackSummary);
}

export function parseHostDockerStackDetail(value: unknown): DesktopHostDockerStackDetail {
  const r = asRecord(value);
  return {
    name: asString(r.name),
    directory: r.directory === undefined ? "" : asString(r.directory),
    composeFile: r.composeFile === undefined ? "compose.yaml" : asString(r.composeFile),
    content: asString(r.content),
    envContent: asNullableString(r.envContent),
    updatedAt: asNullableString(r.updatedAt),
    managed: r.managed === undefined ? true : asBool(r.managed),
  };
}

function parseDockerJobLogLine(value: unknown): DesktopHostDockerJobLogLine {
  const r = asRecord(value);
  const rawStream = r.stream === undefined ? "stdout" : asString(r.stream);
  const stream = rawStream === "stderr" || rawStream === "system" ? rawStream : ("stdout" as const);
  return {
    seq: asNumber(r.seq),
    timestamp: r.timestamp === undefined ? "" : asString(r.timestamp),
    stream,
    line: asString(r.line),
  };
}

export function parseHostDockerStreamJob(value: unknown): DesktopHostDockerStreamJob {
  const r = asRecord(value);
  const rawStatus = asString(r.status).toLowerCase();
  const status: DesktopHostDockerJobStatus =
    rawStatus === "queued" ||
    rawStatus === "running" ||
    rawStatus === "succeeded" ||
    rawStatus === "failed" ||
    rawStatus === "cancelled"
      ? rawStatus
      : rawStatus === "completed"
        ? "succeeded"
        : (() => {
            throw new Error("容器任务状态无效");
          })();
  const logs = Array.isArray(r.logs) ? r.logs.map(parseDockerJobLogLine) : [];
  const computedNext = logs.reduce((acc, item) => Math.max(acc, item.seq), 0);
  return {
    jobId: asString(r.jobId),
    target: r.target === undefined ? "" : asString(r.target),
    action: r.action === undefined ? "" : asString(r.action),
    status,
    startedAt: asString(r.startedAt),
    completedAt: asNullableString(r.completedAt),
    exitCode: asNullableNumber(r.exitCode),
    errorMessage: asNullableString(r.errorMessage),
    nextSeq: r.nextSeq === undefined ? computedNext : asNumber(r.nextSeq),
    logs,
  };
}

export function parseHostDockerImageItem(value: unknown): DesktopHostDockerImageItem {
  const r = asRecord(value);
  const id = asString(r.id);
  const cleanHex = id.startsWith("sha256:") ? id.slice(7) : id;
  return {
    id,
    shortId: r.shortId === undefined ? cleanHex.slice(0, 12) : asString(r.shortId),
    repoTags: Array.isArray(r.repoTags) ? r.repoTags.map(asString) : [],
    repoDigests: Array.isArray(r.repoDigests) ? r.repoDigests.map(asString) : [],
    sizeBytes: asNumber(r.sizeBytes),
    createdAt: r.createdAt === undefined ? "" : asString(r.createdAt),
    containersCount: r.containersCount === undefined ? 0 : asNumber(r.containersCount),
    dangling: r.dangling === undefined ? false : asBool(r.dangling),
  };
}

export function parseHostDockerImages(value: unknown): DesktopHostDockerImageItem[] {
  return extractList(value, "镜像").map(parseHostDockerImageItem);
}

export function parseHostDockerRemoveImageResult(
  value: unknown,
): DesktopHostDockerRemoveImageResult {
  const r = asRecord(value);
  return {
    id: r.id === undefined ? "" : asString(r.id),
    removed: r.removed === undefined ? true : asBool(r.removed),
    untagged: Array.isArray(r.untagged) ? r.untagged.map(asString) : [],
    deleted: Array.isArray(r.deleted) ? r.deleted.map(asString) : [],
  };
}

export function parseHostDockerPruneResult(value: unknown): DesktopHostDockerPruneResult {
  const r = asRecord(value);
  return {
    target: asString(r.target) as DesktopHostDockerPruneTarget,
    reclaimedBytes: r.reclaimedBytes === undefined ? 0 : asNumber(r.reclaimedBytes),
    deletedCount: r.deletedCount === undefined ? 0 : asNumber(r.deletedCount),
    deletedItems: Array.isArray(r.deletedItems) ? r.deletedItems.map(asString) : [],
  };
}

export function parseHostDockerNetworkItem(value: unknown): DesktopHostDockerNetworkItem {
  const r = asRecord(value);
  const id = asString(r.id);
  return {
    id,
    shortId: r.shortId === undefined ? id.slice(0, 12) : asString(r.shortId),
    name: asString(r.name),
    driver: r.driver === undefined ? "" : asString(r.driver),
    scope: r.scope === undefined ? "local" : asString(r.scope),
    internal: r.internal === undefined ? false : asBool(r.internal),
    subnet: asNullableString(r.subnet),
    gateway: asNullableString(r.gateway),
    containersCount: r.containersCount === undefined ? 0 : asNumber(r.containersCount),
    createdAt: asNullableString(r.createdAt),
    builtin: r.builtin === undefined ? false : asBool(r.builtin),
  };
}

export function parseHostDockerNetworks(value: unknown): DesktopHostDockerNetworkItem[] {
  return extractList(value, "容器网络").map(parseHostDockerNetworkItem);
}

export function parseHostDockerVolumeItem(value: unknown): DesktopHostDockerVolumeItem {
  const r = asRecord(value);
  return {
    name: asString(r.name),
    driver: r.driver === undefined ? "local" : asString(r.driver),
    mountpoint: r.mountpoint === undefined ? "" : asString(r.mountpoint),
    scope: r.scope === undefined ? "local" : asString(r.scope),
    sizeBytes: asNullableNumber(r.sizeBytes),
    containersCount: asNullableNumber(r.containersCount),
    createdAt: asNullableString(r.createdAt),
  };
}

export function parseHostDockerVolumes(value: unknown): DesktopHostDockerVolumeItem[] {
  return extractList(value, "数据卷").map(parseHostDockerVolumeItem);
}
