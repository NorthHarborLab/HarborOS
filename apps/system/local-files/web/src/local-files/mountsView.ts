import type { DesktopLocalFileMount } from "@mistyberry/desktop-sdk";
import { normalizeHomeBoundPath } from "./homeScope";

export type MountUsageSeverity = "normal" | "warning" | "danger";

export interface MountMetrics {
  mount: DesktopLocalFileMount;
  usedBytes: number;
  freeBytes: number;
  totalBytes: number;
  usedPercent: number;
  severity: MountUsageSeverity;
  severityLabel: string;
}

export interface MountSummaryTotals {
  mountCount: number;
  totalBytes: number;
  usedBytes: number;
  freeBytes: number;
  usedPercent: number;
}

export function computeMountPercent(usedBytes: number, totalBytes: number): number {
  if (!Number.isFinite(totalBytes) || totalBytes <= 0) return 0;
  if (!Number.isFinite(usedBytes) || usedBytes <= 0) return 0;
  return Math.min(100, Math.max(0, Math.round((usedBytes / totalBytes) * 100)));
}

export function classifyMountSeverity(usedPercent: number): MountUsageSeverity {
  if (usedPercent >= 90) return "danger";
  if (usedPercent >= 75) return "warning";
  return "normal";
}

export function formatMountSeverityLabel(severity: MountUsageSeverity): string {
  if (severity === "danger") return "空间告急";
  if (severity === "warning") return "高负载";
  return "正常";
}

export function buildMountMetrics(mount: DesktopLocalFileMount): MountMetrics {
  const totalBytes =
    Number.isFinite(mount.totalBytes) && mount.totalBytes > 0 ? mount.totalBytes : 0;
  const freeBytes = Number.isFinite(mount.freeBytes) && mount.freeBytes > 0 ? mount.freeBytes : 0;
  const rawUsed =
    Number.isFinite(mount.usedBytes) && mount.usedBytes >= 0
      ? mount.usedBytes
      : Math.max(0, totalBytes - freeBytes);
  const usedBytes = totalBytes > 0 ? Math.min(totalBytes, rawUsed) : rawUsed;
  const usedPercent = computeMountPercent(usedBytes, totalBytes);
  const severity = classifyMountSeverity(usedPercent);

  return {
    mount,
    usedBytes,
    freeBytes,
    totalBytes,
    usedPercent,
    severity,
    severityLabel: formatMountSeverityLabel(severity),
  };
}

export function filterMounts(
  mounts: readonly DesktopLocalFileMount[],
  rawQuery: string,
): DesktopLocalFileMount[] {
  const query = rawQuery.trim().toLowerCase();
  if (!query) return [...mounts];

  return mounts.filter((item) => {
    return (
      item.name.toLowerCase().includes(query) ||
      item.mountPath.toLowerCase().includes(query) ||
      item.fileSystem.toLowerCase().includes(query)
    );
  });
}

/**
 * Finds the longest matching `mountPath` ancestor for `currentPath` so the
 * active drive/mount card can be highlighted accurately (e.g. `/home/hope`
 * matches `/home` over `/`).
 */
export function findActiveMountPath(
  mounts: readonly DesktopLocalFileMount[],
  currentPath: string,
): string | null {
  const trimmedCurrent = currentPath.trim();
  if (!trimmedCurrent.startsWith("/")) return null;
  const normalizedCurrent =
    trimmedCurrent === "/" ? "/" : normalizeHomeBoundPath(trimmedCurrent) || "/";

  let bestMatch: string | null = null;
  let bestLength = -1;

  for (const item of mounts) {
    const rawMount = item.mountPath.trim();
    if (!rawMount.startsWith("/")) continue;
    const normalizedMount = rawMount === "/" ? "/" : normalizeHomeBoundPath(rawMount) || "/";

    const matches =
      normalizedMount === "/"
        ? normalizedCurrent.startsWith("/")
        : normalizedCurrent === normalizedMount ||
          normalizedCurrent.startsWith(`${normalizedMount}/`);

    if (matches && normalizedMount.length > bestLength) {
      bestMatch = item.mountPath;
      bestLength = normalizedMount.length;
    }
  }

  return bestMatch;
}

export function summarizeMounts(mounts: readonly DesktopLocalFileMount[]): MountSummaryTotals {
  let totalBytes = 0;
  let usedBytes = 0;
  let freeBytes = 0;

  for (const item of mounts) {
    const metrics = buildMountMetrics(item);
    totalBytes += metrics.totalBytes;
    usedBytes += metrics.usedBytes;
    freeBytes += metrics.freeBytes;
  }

  return {
    mountCount: mounts.length,
    totalBytes,
    usedBytes,
    freeBytes,
    usedPercent: computeMountPercent(usedBytes, totalBytes),
  };
}
