import { t, locale, timeZone } from "./i18n";
import type {
  DesktopHostDockerContainerAction,
  DesktopHostDockerContainerItem,
  DesktopHostDockerContainerSortField,
  DesktopHostDockerJobLogLine,
  DesktopHostDockerJobStatus,
  DesktopHostDockerPortBinding,
  DesktopHostDockerSortOrder,
  DesktopHostDockerStreamJob,
  DesktopSudoStatus,
} from "@mistyberry/desktop-sdk";
import { CONTAINER_ACTION_META, STACK_ACTION_META } from "./definitions/constants";
import type {
  ContainerActionMeta,
  SemanticTone,
  StackActionMeta,
  StreamJobSourceKind,
  StreamJobTrackerState,
} from "./definitions/types";

export function formatBytes(bytes: number | null | undefined): string {
  if (bytes === null || bytes === undefined || !Number.isFinite(bytes) || bytes < 0) return "—";
  if (bytes === 0) return "0 B";
  const units = ["B", "KB", "MB", "GB", "TB"];
  const exponent = Math.min(Math.floor(Math.log(bytes) / Math.log(1024)), units.length - 1);
  const value = bytes / 1024 ** exponent;
  const formatted =
    exponent === 0
      ? String(Math.round(value))
      : value.toFixed(value >= 100 ? 0 : value >= 10 ? 1 : 2);
  return `${formatted} ${units[exponent]}`;
}

export function formatCpuPercent(cpuPercent: number | null | undefined): string {
  if (
    cpuPercent === null ||
    cpuPercent === undefined ||
    !Number.isFinite(cpuPercent) ||
    cpuPercent < 0
  ) {
    return "—";
  }
  return `${cpuPercent.toFixed(cpuPercent >= 100 ? 1 : 2)}%`;
}

export function formatMemoryUsage(
  usageBytes: number | null | undefined,
  limitBytes?: number | null,
  memoryPercent?: number | null,
): { primary: string; secondary: string } {
  if (
    usageBytes === null ||
    usageBytes === undefined ||
    !Number.isFinite(usageBytes) ||
    usageBytes < 0
  ) {
    return { primary: "—", secondary: "" };
  }
  const primary = formatBytes(usageBytes);
  const parts: string[] = [];
  if (
    limitBytes !== null &&
    limitBytes !== undefined &&
    Number.isFinite(limitBytes) &&
    limitBytes > 0
  ) {
    parts.push(`/ ${formatBytes(limitBytes)}`);
  }
  if (
    memoryPercent !== null &&
    memoryPercent !== undefined &&
    Number.isFinite(memoryPercent) &&
    memoryPercent >= 0
  ) {
    parts.push(`(${memoryPercent.toFixed(1)}%)`);
  }
  return { primary, secondary: parts.join(" ") };
}

export function formatDateTime(iso: string | null | undefined): string {
  if (!iso) return "—";
  const parsed = Date.parse(iso);
  if (!Number.isFinite(parsed)) return iso;
  return new Intl.DateTimeFormat(locale.value, {
    dateStyle: "short",
    timeStyle: "medium",
    timeZone: timeZone.value,
  }).format(parsed);
}

export function formatPortBinding(port: DesktopHostDockerPortBinding): string {
  const proto = (port.protocol || "tcp").toLowerCase();
  const suffix = proto === "tcp" ? "" : `/${proto}`;
  if (port.publicPort !== null && port.publicPort !== undefined && port.publicPort > 0) {
    const hostPrefix = port.ip && port.ip !== "0.0.0.0" && port.ip !== "::" ? `${port.ip}:` : "";
    return `${hostPrefix}${port.publicPort}→${port.privatePort}${suffix}`;
  }
  return `${port.privatePort}${suffix}`;
}

export function formatPortBindings(
  ports: readonly DesktopHostDockerPortBinding[],
  maxVisible = 3,
): { visible: string[]; overflowCount: number; fullText: string } {
  if (!ports.length) return { visible: [], overflowCount: 0, fullText: "—" };
  const seen = new Set<string>();
  const formatted: string[] = [];
  for (const item of ports) {
    const label = formatPortBinding(item);
    if (!seen.has(label)) {
      seen.add(label);
      formatted.push(label);
    }
  }
  const limit = Math.max(1, maxVisible);
  return {
    visible: formatted.slice(0, limit),
    overflowCount: Math.max(0, formatted.length - limit),
    fullText: formatted.join(", "),
  };
}

export function mapColumnToContainerSortField(
  columnField: string | null | undefined,
): DesktopHostDockerContainerSortField | null {
  switch (columnField) {
    case "name":
      return "name";
    case "state":
      return "state";
    case "cpuPercent":
    case "cpu":
      return "cpu";
    case "memoryUsageBytes":
    case "memory":
      return "memory";
    case "createdAt":
    case "created":
      return "created";
    default:
      return null;
  }
}

export function mapContainerSortFieldToColumn(sortBy: DesktopHostDockerContainerSortField): string {
  switch (sortBy) {
    case "cpu":
      return "cpuPercent";
    case "memory":
      return "memoryUsageBytes";
    case "created":
      return "createdAt";
    default:
      return sortBy;
  }
}

const STATE_RANK: Readonly<Record<string, number>> = {
  running: 1,
  restarting: 2,
  paused: 3,
  created: 4,
  removing: 5,
  exited: 6,
  dead: 7,
};

function compareNullableMetric(
  left: number | null | undefined,
  right: number | null | undefined,
  order: DesktopHostDockerSortOrder,
): number {
  const leftValid = left !== null && left !== undefined && Number.isFinite(left);
  const rightValid = right !== null && right !== undefined && Number.isFinite(right);
  if (!leftValid && !rightValid) return 0;
  // Null metrics (stopped containers) always sort after sampled running metrics so both
  // highest-CPU/memory (desc) and lowest-active-CPU/memory (asc) keep real readings on top.
  if (!leftValid) return 1;
  if (!rightValid) return -1;
  const diff = (left as number) - (right as number);
  return order === "desc" ? -diff : diff;
}

export function sortDockerContainers(
  items: readonly DesktopHostDockerContainerItem[],
  sortBy: DesktopHostDockerContainerSortField,
  sortOrder: DesktopHostDockerSortOrder,
): DesktopHostDockerContainerItem[] {
  const sign = sortOrder === "desc" ? -1 : 1;
  return [...items].sort((a, b) => {
    let cmp = 0;
    switch (sortBy) {
      case "cpu":
        cmp = compareNullableMetric(a.cpuPercent, b.cpuPercent, sortOrder);
        break;
      case "memory":
        cmp = compareNullableMetric(a.memoryUsageBytes, b.memoryUsageBytes, sortOrder);
        break;
      case "state": {
        const rankA = STATE_RANK[a.state.trim().toLowerCase()] ?? 99;
        const rankB = STATE_RANK[b.state.trim().toLowerCase()] ?? 99;
        cmp = (rankA - rankB) * sign;
        break;
      }
      case "created": {
        const timeA = Date.parse(a.createdAt);
        const timeB = Date.parse(b.createdAt);
        const safeA = Number.isFinite(timeA) ? timeA : 0;
        const safeB = Number.isFinite(timeB) ? timeB : 0;
        cmp = (safeA - safeB) * sign;
        break;
      }
      case "name":
      default:
        cmp =
          a.name.localeCompare(b.name, undefined, { numeric: true, sensitivity: "base" }) * sign;
        break;
    }
    if (cmp !== 0) return cmp;
    return a.name.localeCompare(b.name, undefined, { numeric: true, sensitivity: "base" });
  });
}

export function classifyContainerStateTone(state: string): SemanticTone {
  const normalized = state.trim().toLowerCase();
  if (normalized === "running") return "success";
  if (normalized === "paused" || normalized === "restarting") return "warning";
  if (normalized === "dead") return "danger";
  if (normalized === "created") return "info";
  return "neutral";
}

export function formatContainerStateLabel(state: string): string {
  const normalized = state.trim().toLowerCase();
  if (normalized === "running") return t("运行中");
  if (normalized === "paused") return t("已暂停");
  if (normalized === "restarting") return t("重启中");
  if (normalized === "exited") return t("已退出");
  if (normalized === "created") return t("已创建");
  if (normalized === "removing") return t("移除中");
  if (normalized === "dead") return t("异常终止");
  return state || t("未知");
}

export function isContainerRunning(item: DesktopHostDockerContainerItem): boolean {
  return item.state.trim().toLowerCase() === "running";
}

export function availableContainerLifecycleActions(
  item: DesktopHostDockerContainerItem,
): DesktopHostDockerContainerAction[] {
  const normalized = item.state.trim().toLowerCase();
  if (normalized === "running") {
    return ["stop", "restart"];
  }
  if (normalized === "paused") {
    return ["unpause", "stop", "restart"];
  }
  return ["start", "restart"];
}

export function getContainerActionMeta(
  action: DesktopHostDockerContainerAction,
): ContainerActionMeta {
  return CONTAINER_ACTION_META[action];
}

export function getStackActionMeta(action: keyof typeof STACK_ACTION_META): StackActionMeta {
  return STACK_ACTION_META[action];
}

export function classifyStackStatusTone(status: string): SemanticTone {
  const normalized = status.trim().toLowerCase();
  if (normalized === "running") return "success";
  if (normalized === "partial") return "warning";
  if (normalized === "defined") return "info";
  return "neutral";
}

export function formatStackStatusLabel(status: string): string {
  const normalized = status.trim().toLowerCase();
  if (normalized === "running") return t("全部运行");
  if (normalized === "partial") return t("部分运行");
  if (normalized === "stopped") return t("已停止");
  if (normalized === "defined") return t("已定义未启动");
  if (normalized === "empty") return t("空目录");
  return status || t("未知");
}

export function classifyJobStatusTone(status: DesktopHostDockerJobStatus): SemanticTone {
  switch (status) {
    case "succeeded":
      return "success";
    case "failed":
      return "danger";
    case "cancelled":
      return "warning";
    case "running":
    case "queued":
      return "info";
    default:
      return "neutral";
  }
}

export function formatJobStatusLabel(status: DesktopHostDockerJobStatus): string {
  switch (status) {
    case "queued":
      return t("排队中");
    case "running":
      return t("执行中");
    case "succeeded":
      return t("执行成功");
    case "failed":
      return t("执行失败");
    case "cancelled":
      return t("已取消");
    default:
      return status;
  }
}

export function isTerminalJobStatus(status: DesktopHostDockerJobStatus): boolean {
  return status === "succeeded" || status === "failed" || status === "cancelled";
}

const SAFE_STACK_NAME_PATTERN = /^[A-Za-z0-9][A-Za-z0-9_-]{0,63}$/;
const SAFE_IMAGE_REFERENCE_PATTERN = /^[A-Za-z0-9][A-Za-z0-9._:/@-]{0,255}$/;

export function validateStackNameInput(name: string): string | null {
  const trimmed = name.trim();
  if (!trimmed) return t("请输入 Compose 项目栈名称");
  if (trimmed === "." || trimmed === ".." || !SAFE_STACK_NAME_PATTERN.test(trimmed)) {
    return t("项目栈名称仅允许字母、数字、下划线与连字符，且须以字母或数字开头（1–64 字符）");
  }
  return null;
}

export function validateImageReferenceInput(reference: string): string | null {
  const trimmed = reference.trim();
  if (!trimmed) return t("请输入要拉取的镜像名称与标签（如 nginx:stable-alpine）");
  if (trimmed.includes("..") || /\s/.test(trimmed) || !SAFE_IMAGE_REFERENCE_PATTERN.test(trimmed)) {
    return t("镜像引用格式无效，禁止包含空白字符或非法参数");
  }
  return null;
}

export interface StackVersionSnapshot {
  updatedAt: string | null;
  content: string;
  envContent: string | null;
}

export function detectStackOptimisticConflict(
  baseline: StackVersionSnapshot,
  latestRemote: StackVersionSnapshot,
): boolean {
  if (baseline.updatedAt !== latestRemote.updatedAt) {
    return true;
  }
  return (
    baseline.content !== latestRemote.content ||
    (baseline.envContent ?? "") !== (latestRemote.envContent ?? "")
  );
}

export function createStreamJobTracker(
  sourceKind: StreamJobSourceKind,
  title: string,
  initial: DesktopHostDockerStreamJob,
): StreamJobTrackerState {
  return mergeStreamJobSnapshot(
    {
      sourceKind,
      jobId: initial.jobId,
      title,
      target: initial.target,
      action: initial.action,
      status: initial.status,
      startedAt: initial.startedAt,
      completedAt: initial.completedAt,
      exitCode: initial.exitCode,
      errorMessage: initial.errorMessage,
      nextSeq: 0,
      logs: [],
    },
    initial,
  );
}

export function mergeStreamJobSnapshot(
  current: StreamJobTrackerState,
  snapshot: DesktopHostDockerStreamJob,
): StreamJobTrackerState {
  const bySeq = new Map<number, DesktopHostDockerJobLogLine>();
  for (const line of current.logs) {
    bySeq.set(line.seq, line);
  }
  let highestSeq = current.nextSeq;
  for (const incoming of snapshot.logs) {
    bySeq.set(incoming.seq, incoming);
    if (incoming.seq > highestSeq) {
      highestSeq = incoming.seq;
    }
  }
  if (snapshot.nextSeq > highestSeq) {
    highestSeq = snapshot.nextSeq;
  }
  const mergedLogs = [...bySeq.values()].sort((a, b) => a.seq - b.seq);
  return {
    ...current,
    status: snapshot.status,
    completedAt: snapshot.completedAt,
    exitCode: snapshot.exitCode,
    errorMessage: snapshot.errorMessage,
    nextSeq: highestSeq,
    logs: mergedLogs,
  };
}

export interface PollDockerStreamJobOptions {
  initial: DesktopHostDockerStreamJob;
  sourceKind: StreamJobSourceKind;
  title: string;
  fetchNext: (jobId: string, afterSeq: number) => Promise<DesktopHostDockerStreamJob>;
  onUpdate: (state: StreamJobTrackerState) => void;
  intervalMs?: number;
  signal?: AbortSignal;
  sleep?: (ms: number, signal?: AbortSignal) => Promise<void>;
}

function defaultAbortableSleep(ms: number, signal?: AbortSignal): Promise<void> {
  if (signal?.aborted) return Promise.resolve();
  return new Promise((resolve) => {
    const timer = globalThis.setTimeout(() => {
      signal?.removeEventListener("abort", onAbort);
      resolve();
    }, ms);
    function onAbort() {
      globalThis.clearTimeout(timer);
      resolve();
    }
    signal?.addEventListener("abort", onAbort, { once: true });
  });
}

export async function pollDockerStreamJob(
  options: PollDockerStreamJobOptions,
): Promise<StreamJobTrackerState> {
  const intervalMs = Math.max(100, options.intervalMs ?? 650);
  const sleepFn = options.sleep ?? defaultAbortableSleep;
  let state = createStreamJobTracker(options.sourceKind, options.title, options.initial);
  options.onUpdate(state);

  while (!isTerminalJobStatus(state.status) && !options.signal?.aborted) {
    await sleepFn(intervalMs, options.signal);
    if (options.signal?.aborted) break;
    const snapshot = await options.fetchNext(state.jobId, state.nextSeq);
    state = mergeStreamJobSnapshot(state, snapshot);
    options.onUpdate(state);
  }
  return state;
}

export function computeSudoRemainingSeconds(
  status: DesktopSudoStatus | undefined,
  nowMs = Date.now(),
): number {
  if (!status || !status.elevated) return 0;
  if (status.elevatedUntil) {
    const parsed = Date.parse(status.elevatedUntil);
    if (Number.isFinite(parsed)) {
      return Math.max(0, Math.ceil((parsed - nowMs) / 1_000));
    }
  }
  return Math.max(0, Math.trunc(status.remainingSeconds));
}

export function formatCountdownMmSs(totalSeconds: number): string {
  const safe = Math.max(0, Math.trunc(totalSeconds));
  const minutes = Math.floor(safe / 60);
  const seconds = safe % 60;
  return `${String(minutes).padStart(2, "0")}:${String(seconds).padStart(2, "0")}`;
}

export function isUserCancelledError(error: unknown): boolean {
  if (!error || typeof error !== "object") return false;
  const code = (error as { code?: unknown }).code;
  return code === "USER_CANCELLED";
}

export function isSudoElevationRequiredError(error: unknown): boolean {
  if (!error || typeof error !== "object") return false;
  const record = error as { code?: unknown; status?: unknown; message?: unknown };
  const code = typeof record.code === "string" ? record.code.toLowerCase() : "";
  if (code === "sudo_elevation_required" || code === "sudo-elevation-required") {
    return true;
  }
  const message = typeof record.message === "string" ? record.message.toLowerCase() : "";
  if (
    record.status === 403 &&
    (message.includes("sudo_elevation_required") ||
      message.includes("sudo-elevation-required") ||
      message.includes("sudo 提权"))
  ) {
    return true;
  }
  return false;
}

export function errorMessage(error: unknown, fallback: string): string {
  if (error instanceof Error && error.message.trim()) return error.message;
  return fallback;
}

export interface SudoAutoElevateOptions<T> {
  isCurrentlyElevated: () => boolean;
  requestElevation: (reason: string) => Promise<DesktopSudoStatus>;
  onElevated?: (status: DesktopSudoStatus) => void;
  reason: string;
  operation: () => Promise<T>;
}

export async function executeWithSudoAutoElevation<T>(
  options: SudoAutoElevateOptions<T>,
): Promise<T> {
  let elevatedInThisTurn = false;

  if (!options.isCurrentlyElevated()) {
    const status = await options.requestElevation(options.reason);
    options.onElevated?.(status);
    elevatedInThisTurn = true;
  }

  try {
    return await options.operation();
  } catch (error) {
    if (!elevatedInThisTurn && isSudoElevationRequiredError(error)) {
      const status = await options.requestElevation(options.reason);
      options.onElevated?.(status);
      return await options.operation();
    }
    throw error;
  }
}
