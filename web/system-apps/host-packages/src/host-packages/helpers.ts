import {
  formatCountdownMmSs as formatSdkCountdownMmSs,
  formatUtcToDesktopDateTime,
  formatUtcToDesktopTime,
} from "@mistyberry/desktop-sdk";
import type {
  DesktopHostInstalledPackageItem,
  DesktopHostPackageJob,
  DesktopHostPackageJobAction,
  DesktopHostPackageJobLogLine,
  DesktopHostPackageJobStatus,
  DesktopHostPackageSortField,
  DesktopHostPackageSortOrder,
  DesktopHostUpgradablePackageItem,
  DesktopSudoStatus,
} from "@mistyberry/desktop-sdk";

export type PackageViewTab = "installed" | "upgradable" | "repository" | "sources";

export type SemanticTone = "success" | "danger" | "warning" | "info" | "neutral";

export interface VxeSortDescriptor {
  field?: string | null;
  order?: string | null;
}

export interface VxeSortQueryInput {
  sort?: VxeSortDescriptor;
  sorts?: readonly VxeSortDescriptor[];
}

export interface PackageJobActionMeta {
  action: DesktopHostPackageJobAction;
  label: string;
  commandHint: string;
  requiresConfirm: boolean;
  danger: boolean;
}

const JOB_ACTION_META: Readonly<Record<DesktopHostPackageJobAction, PackageJobActionMeta>> = {
  update: {
    action: "update",
    label: "刷新软件源索引",
    commandHint: "apt-get update",
    requiresConfirm: false,
    danger: false,
  },
  install: {
    action: "install",
    label: "安装软件包",
    commandHint: "apt-get install -y",
    requiresConfirm: false,
    danger: false,
  },
  upgrade: {
    action: "upgrade",
    label: "升级软件包",
    commandHint: "apt-get install --only-upgrade -y",
    requiresConfirm: false,
    danger: false,
  },
  remove: {
    action: "remove",
    label: "卸载软件包",
    commandHint: "apt-get remove -y",
    requiresConfirm: true,
    danger: true,
  },
  "upgrade-all": {
    action: "upgrade-all",
    label: "一键升级全部可更新包",
    commandHint: "apt-get upgrade --with-new-pkgs -y",
    requiresConfirm: true,
    danger: false,
  },
};

export function getPackageJobActionMeta(action: DesktopHostPackageJobAction): PackageJobActionMeta {
  return JOB_ACTION_META[action];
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

export function formatBackendLabel(backend: string | null | undefined): string {
  const normalized = (backend ?? "").trim().toLowerCase();
  if (normalized === "apt" || normalized === "dpkg") return "APT";
  if (normalized === "dnf") return "DNF";
  if (normalized === "yum") return "YUM";
  if (normalized === "apk") return "APK";
  if (normalized === "pacman") return "PACMAN";
  return normalized ? normalized.toUpperCase() : "PKG";
}

export function classifyInstalledStatus(status: string | null | undefined): {
  tone: SemanticTone;
  label: string;
} {
  const raw = (status ?? "").trim();
  const lower = raw.toLowerCase();
  if (lower === "ii" || lower === "installed") {
    return { tone: "success", label: raw === "ii" ? "已安装 (ii)" : "已安装" };
  }
  if (lower === "rc") {
    return { tone: "warning", label: "残留配置 (rc)" };
  }
  if (lower === "hi" || lower === "hold") {
    return { tone: "info", label: `锁定保留 (${raw})` };
  }
  if (lower.startsWith("i") && lower.length === 2) {
    return { tone: "warning", label: `待配置 (${raw})` };
  }
  return { tone: "neutral", label: raw || "—" };
}

export function mapColumnToPackageSortField(
  field: string | null | undefined,
): DesktopHostPackageSortField | undefined {
  if (!field) return undefined;
  const normalized = field.trim();
  if (normalized === "name") return "name";
  if (normalized === "version") return "version";
  if (
    normalized === "size" ||
    normalized === "installedSize" ||
    normalized === "installedSizeBytes"
  ) {
    return "size";
  }
  return undefined;
}

export function resolveInstalledSortQuery(input: VxeSortQueryInput = {}): {
  sortBy: DesktopHostPackageSortField;
  sortOrder: DesktopHostPackageSortOrder;
} {
  const candidates: VxeSortDescriptor[] = [];
  if (input.sorts && input.sorts.length > 0) {
    candidates.push(...input.sorts);
  }
  if (input.sort) {
    candidates.push(input.sort);
  }

  for (const candidate of candidates) {
    const sortBy = mapColumnToPackageSortField(candidate.field);
    const order = candidate.order?.trim().toLowerCase();
    if (sortBy && (order === "asc" || order === "desc")) {
      return { sortBy, sortOrder: order };
    }
  }

  return { sortBy: "name", sortOrder: "asc" };
}

export function sortInstalledPackages(
  items: readonly DesktopHostInstalledPackageItem[],
  sortBy: DesktopHostPackageSortField,
  sortOrder: DesktopHostPackageSortOrder,
): DesktopHostInstalledPackageItem[] {
  const descending = sortOrder === "desc";
  const copy = [...items];
  copy.sort((left, right) => {
    let cmp = 0;
    if (sortBy === "size" || sortBy === "installedSize") {
      cmp = left.installedSizeBytes - right.installedSizeBytes;
      if (cmp !== 0) return descending ? -cmp : cmp;
    } else if (sortBy === "version") {
      cmp = left.version.localeCompare(right.version, undefined, {
        numeric: true,
        sensitivity: "base",
      });
      if (cmp !== 0) return descending ? -cmp : cmp;
    } else {
      cmp = left.name.localeCompare(right.name, undefined, { sensitivity: "base" });
      return descending ? -cmp : cmp;
    }
    return left.name.localeCompare(right.name, undefined, { sensitivity: "base" });
  });
  return copy;
}

export function sortUpgradablePackages(
  items: readonly DesktopHostUpgradablePackageItem[],
): DesktopHostUpgradablePackageItem[] {
  const copy = [...items];
  copy.sort((left, right) => {
    if (left.isSecurity !== right.isSecurity) {
      return left.isSecurity ? -1 : 1;
    }
    return left.name.localeCompare(right.name, undefined, { sensitivity: "base" });
  });
  return copy;
}

export function isTerminalPackageJobStatus(status: DesktopHostPackageJobStatus): boolean {
  return status === "succeeded" || status === "failed" || status === "cancelled";
}

export function classifyPackageJobStatus(status: DesktopHostPackageJobStatus): {
  tone: SemanticTone;
  label: string;
  terminal: boolean;
} {
  if (status === "queued") return { tone: "info", label: "排队中", terminal: false };
  if (status === "running") return { tone: "warning", label: "执行中", terminal: false };
  if (status === "succeeded") return { tone: "success", label: "执行成功", terminal: true };
  if (status === "failed") return { tone: "danger", label: "执行失败", terminal: true };
  return { tone: "neutral", label: "已取消", terminal: true };
}

export function formatJobHeadline(job: Pick<DesktopHostPackageJob, "action" | "packages">): string {
  const meta = getPackageJobActionMeta(job.action);
  if (job.action === "update" || job.action === "upgrade-all" || job.packages.length === 0) {
    return `${meta.label} (${meta.commandHint})`;
  }
  const preview =
    job.packages.length <= 3
      ? job.packages.join(", ")
      : `${job.packages.slice(0, 3).join(", ")} 等 ${job.packages.length} 项`;
  return `${meta.label}：${preview}`;
}

export function mergeStreamingJobLogs(
  existing: readonly DesktopHostPackageJobLogLine[],
  snapshot: Pick<DesktopHostPackageJob, "logs" | "nextSeq">,
  previousCursorSeq: number,
  maxLines = 5_000,
): {
  lines: DesktopHostPackageJobLogLine[];
  nextCursorSeq: number;
} {
  let maxSeq = Math.max(previousCursorSeq, snapshot.nextSeq);
  if (snapshot.logs.length === 0) {
    return { lines: [...existing], nextCursorSeq: maxSeq };
  }

  const seen = new Set<number>();
  const combined: DesktopHostPackageJobLogLine[] = [];
  for (const line of existing) {
    seen.add(line.seq);
    combined.push(line);
    if (line.seq > maxSeq) maxSeq = line.seq;
  }
  for (const line of snapshot.logs) {
    if (line.seq > maxSeq) maxSeq = line.seq;
    if (!seen.has(line.seq)) {
      seen.add(line.seq);
      combined.push(line);
    }
  }

  combined.sort((a, b) => a.seq - b.seq);
  const trimmed =
    combined.length > maxLines ? combined.slice(combined.length - maxLines) : combined;

  return {
    lines: trimmed,
    nextCursorSeq: maxSeq,
  };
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
  return formatSdkCountdownMmSs(totalSeconds);
}

export function formatDateTime(iso: string | null | undefined): string {
  return formatUtcToDesktopDateTime(iso);
}

export function formatLogTimeHms(iso: string | null | undefined): string {
  return formatUtcToDesktopTime(iso);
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

export function isConflictError(error: unknown): boolean {
  if (!error || typeof error !== "object") return false;
  const record = error as { code?: unknown; status?: unknown };
  if (record.status === 409) return true;
  const code = typeof record.code === "string" ? record.code.toLowerCase() : "";
  return code.includes("conflict") || code.includes("busy") || code.includes("job_already_running");
}

export function formatPackageErrorMessage(error: unknown, fallback: string): string {
  if (isConflictError(error)) {
    if (error instanceof Error && error.message.trim()) {
      return `软件包事务冲突 (409)：${error.message}`;
    }
    return "当前已有正在执行的软件包变更作业或 dpkg/apt 锁冲突，请稍后重试";
  }
  if (error instanceof Error && error.message.trim()) return error.message;
  return fallback;
}

export interface PackageSudoAutoRetryOptions<T> {
  requestElevation: (reason: string) => Promise<DesktopSudoStatus>;
  onElevated?: (status: DesktopSudoStatus) => void;
  reason: string;
  operation: () => Promise<T>;
}

/**
 * Executes a privileged package job mutation (`update` / `install` / `upgrade` / `remove` / `upgrade-all`).
 * When rejected with `sudo_elevation_required`, automatically requests Sudo elevation and retries once.
 */
export async function executePackageMutationWithSudo<T>(
  options: PackageSudoAutoRetryOptions<T>,
): Promise<T> {
  try {
    return await options.operation();
  } catch (error) {
    if (isSudoElevationRequiredError(error)) {
      const status = await options.requestElevation(options.reason);
      options.onElevated?.(status);
      return await options.operation();
    }
    throw error;
  }
}
