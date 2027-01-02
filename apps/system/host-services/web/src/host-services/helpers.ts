import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import type {
  DesktopHostServiceControlAction,
  DesktopHostServiceItem,
  DesktopHostServiceSortField,
  DesktopHostServiceSortOrder,
  DesktopHostServiceSummary,
  DesktopSudoStatus,
} from "@mistyberry/desktop-sdk";

export type SemanticTone = "success" | "danger" | "warning" | "info" | "neutral";

export type AutoRefreshIntervalSec = 0 | 3 | 5;

export const AUTO_REFRESH_OPTIONS: ReadonlyArray<{
  value: AutoRefreshIntervalSec;
  label: string;
}> = [
  { value: 0, label: "手动" },
  { value: 3, label: "3秒" },
  { value: 5, label: "5秒" },
];

export interface VxeSortDescriptor {
  field?: string | null;
  order?: string | null;
}

export interface VxeSortQueryInput {
  sort?: VxeSortDescriptor;
  sorts?: readonly VxeSortDescriptor[];
}

export interface ControlActionMeta {
  action: DesktopHostServiceControlAction;
  label: string;
  requiresConfirm: boolean;
  danger: boolean;
}

const CONTROL_ACTION_META: Readonly<Record<DesktopHostServiceControlAction, ControlActionMeta>> = {
  start: { action: "start", label: "启动", requiresConfirm: false, danger: false },
  stop: { action: "stop", label: "停止", requiresConfirm: true, danger: true },
  restart: { action: "restart", label: "重启", requiresConfirm: true, danger: false },
  reload: { action: "reload", label: "重载", requiresConfirm: false, danger: false },
  enable: { action: "enable", label: "启用自启", requiresConfirm: false, danger: false },
  disable: { action: "disable", label: "禁用自启", requiresConfirm: true, danger: true },
};

const CRITICAL_UNIT_PREFIXES = [
  "ssh.",
  "sshd.",
  "systemd-",
  "dbus.",
  "network",
  "NetworkManager.",
  "mistyberry-",
  "postgresql",
  "docker.",
  "containerd.",
];

export function getControlActionMeta(action: DesktopHostServiceControlAction): ControlActionMeta {
  return CONTROL_ACTION_META[action];
}

export function requiresServiceActionConfirm(action: DesktopHostServiceControlAction): boolean {
  return CONTROL_ACTION_META[action].requiresConfirm;
}

export function isCriticalSystemService(unitName: string): boolean {
  const normalized = unitName.trim().toLowerCase();
  return CRITICAL_UNIT_PREFIXES.some(
    (prefix) => normalized === prefix || normalized.startsWith(prefix.toLowerCase()),
  );
}

export function classifyServiceRuntimeTone(activeState: string, subState?: string): SemanticTone {
  const active = activeState.trim().toLowerCase();
  const sub = (subState ?? "").trim().toLowerCase();
  if (active === "failed" || sub === "failed") return "danger";
  if (
    active === "activating" ||
    active === "reloading" ||
    active === "deactivating" ||
    sub === "start-pre" ||
    sub === "start-post" ||
    sub === "reload" ||
    sub === "stop" ||
    sub === "auto-restart"
  ) {
    return "warning";
  }
  if (active === "active") return "success";
  return "neutral";
}

export function formatServiceRuntimeLabel(activeState: string, subState?: string): string {
  const active = activeState.trim().toLowerCase();
  const sub = (subState ?? "").trim();
  let stateText = activeState || "未知";
  if (active === "active") {
    stateText = sub.toLowerCase() === "exited" ? "活跃 (已退出)" : "运行中";
  } else if (active === "failed") {
    stateText = "失败";
  } else if (active === "activating") {
    stateText = "启动中";
  } else if (active === "reloading") {
    stateText = "重载中";
  } else if (active === "deactivating") {
    stateText = "停止中";
  } else if (active === "inactive") {
    stateText = "未运行";
  }
  if (sub && !(active === "active" && sub.toLowerCase() === "exited")) {
    return `${stateText} (${sub})`;
  }
  return stateText;
}

export function classifyUnitFileTone(unitFileState: string): SemanticTone {
  const normalized = unitFileState.trim().toLowerCase();
  if (normalized === "enabled" || normalized === "enabled-runtime") return "success";
  if (normalized === "masked" || normalized === "masked-runtime" || normalized === "bad") {
    return "danger";
  }
  if (normalized === "static" || normalized === "indirect" || normalized === "generated") {
    return "info";
  }
  return "neutral";
}

export function formatUnitFileLabel(unitFileState: string): string {
  const normalized = unitFileState.trim().toLowerCase();
  if (normalized === "enabled") return "已启用 (enabled)";
  if (normalized === "enabled-runtime") return "临时启用 (runtime)";
  if (normalized === "disabled") return "已禁用 (disabled)";
  if (normalized === "static") return "静态依赖 (static)";
  if (normalized === "masked") return "已屏蔽 (masked)";
  if (normalized === "indirect") return "间接关联 (indirect)";
  if (normalized === "generated") return "自动生成 (generated)";
  return unitFileState || "—";
}

export function computeInactiveCount(summary: DesktopHostServiceSummary): number {
  return Math.max(0, summary.total - summary.running - summary.failed);
}

export function resolveServiceMemoryBytes(
  item: Pick<DesktopHostServiceItem, "memoryCurrentBytes">,
): number | null {
  const candidate = item.memoryCurrentBytes;
  if (
    candidate === null ||
    candidate === undefined ||
    !Number.isFinite(candidate) ||
    candidate < 0
  ) {
    return null;
  }
  return candidate;
}

export function resolveTotalActiveMemoryBytes(
  summary: DesktopHostServiceSummary,
  items: readonly DesktopHostServiceItem[] = [],
): number {
  if (
    typeof summary.totalMemoryBytes === "number" &&
    Number.isFinite(summary.totalMemoryBytes) &&
    summary.totalMemoryBytes >= 0
  ) {
    return summary.totalMemoryBytes;
  }
  let sum = 0;
  for (const item of items) {
    const bytes = resolveServiceMemoryBytes(item);
    if (bytes !== null && bytes > 0) {
      sum += bytes;
    }
  }
  return sum;
}

export function formatBytes(bytes: number | null | undefined): string {
  if (bytes === null || bytes === undefined || !Number.isFinite(bytes) || bytes < 0) return "—";
  if (bytes === 0) return "0 B";
  const units = ["B", "KiB", "MiB", "GiB", "TiB"];
  const exponent = Math.min(Math.floor(Math.log(bytes) / Math.log(1024)), units.length - 1);
  const value = bytes / 1024 ** exponent;
  const formatted =
    exponent === 0
      ? String(Math.round(value))
      : value.toFixed(value >= 100 ? 0 : value >= 10 ? 1 : 2);
  return `${formatted} ${units[exponent]}`;
}

export function hasValidCpuPercent(percent: number | null | undefined): percent is number {
  return percent !== null && percent !== undefined && Number.isFinite(percent) && percent >= 0;
}

export function formatCpuPercent(percent: number | null | undefined): string {
  if (!hasValidCpuPercent(percent)) return "—";
  const formatted = percent >= 100 ? percent.toFixed(0) : percent.toFixed(1);
  return `${formatted}%`;
}

export function clampCpuBarRatio(percent: number | null | undefined): number {
  if (!hasValidCpuPercent(percent) || percent <= 0) return 0;
  return Math.max(0.03, Math.min(1, percent / 100));
}

export function classifyCpuLoadTone(percent: number | null | undefined): SemanticTone {
  if (!hasValidCpuPercent(percent) || percent === 0) return "neutral";
  if (percent >= 80) return "danger";
  if (percent >= 40) return "warning";
  return "info";
}

export function mapColumnToServiceSortField(
  field: string | null | undefined,
): DesktopHostServiceSortField | undefined {
  if (!field) return undefined;
  const normalized = field.trim();
  if (normalized === "favorite") return "favorite";
  if (normalized === "unitName") return "unitName";
  if (normalized === "activeState") return "activeState";
  if (normalized === "unitFileState") return "unitFileState";
  if (normalized === "memory" || normalized === "memoryCurrentBytes") {
    return "memory";
  }
  if (
    normalized === "cpu" ||
    normalized === "cpuUsagePercent" ||
    normalized === "cpuUsageNanoseconds"
  ) {
    return "cpu";
  }
  return undefined;
}

export function resolveServiceSortQuery(input: VxeSortQueryInput = {}): {
  sortBy: DesktopHostServiceSortField;
  sortOrder: DesktopHostServiceSortOrder;
} {
  const candidates: VxeSortDescriptor[] = [];
  if (input.sorts && input.sorts.length > 0) {
    candidates.push(...input.sorts);
  }
  if (input.sort) {
    candidates.push(input.sort);
  }

  for (const candidate of candidates) {
    const sortBy = mapColumnToServiceSortField(candidate.field);
    const order = candidate.order?.trim().toLowerCase();
    if (sortBy && (order === "asc" || order === "desc")) {
      return { sortBy, sortOrder: order };
    }
  }

  return { sortBy: "favorite", sortOrder: "desc" };
}

export function sortServiceItems(
  items: readonly DesktopHostServiceItem[],
  sortBy: DesktopHostServiceSortField,
  sortOrder: DesktopHostServiceSortOrder,
): DesktopHostServiceItem[] {
  const descending = sortOrder === "desc";
  const copy = [...items];
  copy.sort((left, right) => {
    let cmp = 0;
    if (sortBy === "unitName") {
      cmp = left.unitName.localeCompare(right.unitName, undefined, { sensitivity: "base" });
      return descending ? -cmp : cmp;
    }
    if (sortBy === "activeState") {
      cmp = left.activeState.localeCompare(right.activeState, undefined, { sensitivity: "base" });
      if (cmp !== 0) return descending ? -cmp : cmp;
    } else if (sortBy === "unitFileState") {
      cmp =
        Number(/^enabled/i.test(left.unitFileState)) -
        Number(/^enabled/i.test(right.unitFileState));
      if (cmp !== 0) return descending ? -cmp : cmp;
      cmp = left.unitFileState.localeCompare(right.unitFileState, undefined, {
        sensitivity: "base",
      });
      if (cmp !== 0) return cmp;
    } else if (sortBy === "memory") {
      const leftMem = resolveServiceMemoryBytes(left);
      const rightMem = resolveServiceMemoryBytes(right);
      if (leftMem === null && rightMem === null) {
        cmp = 0;
      } else if (leftMem === null) {
        return 1;
      } else if (rightMem === null) {
        return -1;
      } else {
        cmp = leftMem - rightMem;
        if (cmp !== 0) return descending ? -cmp : cmp;
      }
    } else if (sortBy === "cpu") {
      const leftCpu = hasValidCpuPercent(left.cpuUsagePercent) ? left.cpuUsagePercent : null;
      const rightCpu = hasValidCpuPercent(right.cpuUsagePercent) ? right.cpuUsagePercent : null;
      if (leftCpu === null && rightCpu === null) {
        cmp = 0;
      } else if (leftCpu === null) {
        return 1;
      } else if (rightCpu === null) {
        return -1;
      } else {
        cmp = leftCpu - rightCpu;
        if (cmp !== 0) return descending ? -cmp : cmp;
      }
    } else {
      const leftFav = left.favorite ? 1 : 0;
      const rightFav = right.favorite ? 1 : 0;
      cmp = leftFav - rightFav;
      if (cmp !== 0) return descending ? -cmp : cmp;
    }
    return left.unitName.localeCompare(right.unitName, undefined, { sensitivity: "base" });
  });
  return copy;
}

export function formatCpuTimeMs(cpuTimeMs: number | null | undefined): string {
  if (
    cpuTimeMs === null ||
    cpuTimeMs === undefined ||
    !Number.isFinite(cpuTimeMs) ||
    cpuTimeMs < 0
  ) {
    return "—";
  }
  if (cpuTimeMs < 1_000) return `${Math.round(cpuTimeMs)} ms`;
  const totalSeconds = cpuTimeMs / 1_000;
  if (totalSeconds < 60) return `${totalSeconds.toFixed(2)} s`;
  const minutes = Math.floor(totalSeconds / 60);
  const seconds = (totalSeconds % 60).toFixed(1);
  if (minutes < 60) return `${minutes}m ${seconds}s`;
  const hours = Math.floor(minutes / 60);
  const remMinutes = minutes % 60;
  return `${hours}h ${remMinutes}m`;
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

export function formatDateTime(iso: string | null | undefined): string {
  if (!iso) return "—";
  const parsed = Date.parse(iso);
  if (!Number.isFinite(parsed)) return iso;
  return formatDesktopDateTime(parsed, { includeZoneLabel: false });
}

export function classifyLogPriority(priority: string): { tone: SemanticTone; label: string } {
  const raw = priority.trim().toLowerCase();
  if (
    raw === "0" ||
    raw === "1" ||
    raw === "2" ||
    raw === "3" ||
    raw === "emerg" ||
    raw === "alert" ||
    raw === "crit" ||
    raw === "err" ||
    raw === "error"
  ) {
    return { tone: "danger", label: "ERR" };
  }
  if (raw === "4" || raw === "warn" || raw === "warning") {
    return { tone: "warning", label: "WARN" };
  }
  if (raw === "5" || raw === "notice") {
    return { tone: "info", label: "NOTICE" };
  }
  if (raw === "6" || raw === "info") {
    return { tone: "neutral", label: "INFO" };
  }
  if (raw === "7" || raw === "debug") {
    return { tone: "neutral", label: "DEBUG" };
  }
  return { tone: "neutral", label: priority.toUpperCase() || "LOG" };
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

export function moreControlActions(
  item: DesktopHostServiceItem,
): DesktopHostServiceControlAction[] {
  const active = item.activeState.trim().toLowerCase();
  const unitState = item.unitFileState.trim().toLowerCase();
  const actions: DesktopHostServiceControlAction[] = [];

  if (active === "active" || active === "activating" || active === "reloading") {
    actions.push("stop");
  } else {
    actions.push("start");
  }

  if (active === "active") {
    actions.push("reload");
  }

  if (unitState === "disabled") {
    actions.push("enable");
  } else if (unitState === "enabled" || unitState === "enabled-runtime") {
    actions.push("disable");
  }

  return actions;
}

export interface SudoAutoElevateOptions<T> {
  isCurrentlyElevated: () => boolean;
  requestElevation: (reason: string) => Promise<DesktopSudoStatus>;
  onElevated?: (status: DesktopSudoStatus) => void;
  reason: string;
  operation: () => Promise<T>;
}

/**
 * Executes a privileged host service operation.
 * - If not currently elevated in client state, requests Sudo elevation upfront.
 * - If server still rejects with `403 sudo_elevation_required` (e.g. session TTL just expired),
 *   requests Sudo elevation once and retries the operation seamlessly.
 */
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
