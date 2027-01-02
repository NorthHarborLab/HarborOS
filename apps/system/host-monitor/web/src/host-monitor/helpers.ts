import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import type { DesktopFocusPortIntent, DesktopRevealPathIntent } from "@mistyberry/desktop-sdk";
import { t } from "./i18n";
import type {
  HeatTier,
  HostMemoryMetrics,
  HostMonitorSnapshot,
  HostProcessItem,
  HostStartupItem,
  HostSudoStatus,
  HostUserMetric,
  MemoryCompositionSegment,
  ProcessSortField,
  ProcessSortOrder,
  ProcessStateFilter,
  SemanticTone,
  StartupStateFilter,
} from "./definitions/types";

import type { NetworkRate } from "./networks";

export interface VxeSortDescriptor {
  field?: string | null;
  order?: string | null;
}

export interface VxeSortQueryInput {
  sort?: VxeSortDescriptor;
  sorts?: readonly VxeSortDescriptor[];
}

export function processDisplayName(process: Pick<HostProcessItem, "name" | "commandLine">): string {
  const name = process.name.trim();
  const [executable, entry, argument] = process.commandLine.trim().split(/\s+/, 3);
  const binary = executable?.split("/").pop() ?? "";
  const runtime = /^(dotnet|node(js)?|python[\d.]*|java|ruby|php|bash|sh)$/;
  if (runtime.test(name) && name === binary) {
    const target = name === "java" && entry === "-jar" ? argument : entry;
    if (target && !target.startsWith("-") && /\.(dll|jar|[cm]?js|py|rb|php|sh)$/i.test(target)) {
      return target
        .split("/")
        .pop()!
        .replace(/\.(dll|jar)$/i, "");
    }
    if (entry === "-m" && argument && /^python/.test(name)) return argument;
  }
  // Linux comm can truncate a long executable. Keep explicit process titles intact.
  if (name.length >= 15 && binary.startsWith(name)) return binary;
  return name || binary || t("unnamedProcess");
}

export function formatBytes(bytes: number | null | undefined): string {
  if (bytes === null || bytes === undefined || !Number.isFinite(bytes) || bytes < 0) {
    return "—";
  }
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

export function formatByteRate(bytesPerSec: number | null | undefined): string {
  if (
    bytesPerSec === null ||
    bytesPerSec === undefined ||
    !Number.isFinite(bytesPerSec) ||
    bytesPerSec < 0
  ) {
    return "—";
  }
  if (bytesPerSec < 1) return "0 B/s";
  return `${formatBytes(bytesPerSec)}/s`;
}

export type HostTemperatureSensor = NonNullable<
  HostMonitorSnapshot["sensors"]
>["temperatures"][number];

const NON_CPU_SENSOR_PATTERN =
  /\b(?:nvme|nouveau|amdgpu|nvidia|radeon|i915|xe|iwlwifi|r8169|igc|e1000|mt79\w*|ath1\w*|spd5118|jc42|drivetemp|battery|bat\d*|ucsi|gpu|wifi|wlan|nic|eth\d*)\b/i;

const AMD_CPU_CHIP_PATTERN = /\b(?:k10temp|zenpower\d*|k8temp|fam15h_power)\b/i;
const INTEL_CPU_CHIP_PATTERN = /\bcoretemp\b/i;
const PRIMARY_CPU_THERMAL_PATTERN =
  /\b(?:x86_pkg_temp|cpu[_-]?thermal|cpu[_-]?pkg|cpu\s+package|tcpu|cputin)\b/i;
const SECONDARY_CPU_THERMAL_PATTERN = /\b(?:soc[_-]?thermal|peci|cpu)\b/i;
const ACPI_THERMAL_PATTERN = /\bacpitz\b/i;

function classifyCpuTemperaturePriority(sensor: HostTemperatureSensor): number {
  const combined = `${sensor.label} ${sensor.id}`.trim();
  if (!combined || NON_CPU_SENSOR_PATTERN.test(combined)) {
    return 0;
  }
  if (AMD_CPU_CHIP_PATTERN.test(combined)) {
    return /\b(?:tctl|tdie)\b/i.test(combined) ? 1 : 2;
  }
  if (INTEL_CPU_CHIP_PATTERN.test(combined)) {
    return /\bpackage\b/i.test(combined) ? 1 : 2;
  }
  if (PRIMARY_CPU_THERMAL_PATTERN.test(combined)) {
    return 1;
  }
  if (SECONDARY_CPU_THERMAL_PATTERN.test(combined)) {
    return 2;
  }
  if (ACPI_THERMAL_PATTERN.test(combined)) {
    return 3;
  }
  return 0;
}

export function isCpuTemperatureSensor(sensor: HostTemperatureSensor): boolean {
  const priority = classifyCpuTemperaturePriority(sensor);
  return priority === 1 || priority === 2;
}

export function resolveCpuTemperatureSensor(
  temperatures: readonly HostTemperatureSensor[] | undefined,
): HostTemperatureSensor | undefined {
  if (!temperatures || temperatures.length === 0) return undefined;
  let best: HostTemperatureSensor | undefined;
  let bestPriority = Number.POSITIVE_INFINITY;
  for (const sensor of temperatures) {
    if (!Number.isFinite(sensor.celsius)) continue;
    const priority = classifyCpuTemperaturePriority(sensor);
    if (priority > 0 && priority < bestPriority) {
      best = sensor;
      bestPriority = priority;
      if (bestPriority === 1) break;
    }
  }
  return best;
}

export function sortTemperatureSensors(
  temperatures: readonly HostTemperatureSensor[],
): HostTemperatureSensor[] {
  return [...temperatures].sort((left, right) => {
    const leftCpu = isCpuTemperatureSensor(left) ? 0 : 1;
    const rightCpu = isCpuTemperatureSensor(right) ? 0 : 1;
    return leftCpu - rightCpu;
  });
}

export function formatTemperature(value?: number | null) {
  return value == null ? "—" : value.toFixed(1) + " °C";
}

export function formatPercent(percent: number | null | undefined, digits = 1): string {
  if (percent === null || percent === undefined || !Number.isFinite(percent) || percent < 0) {
    return "—";
  }
  if (percent >= 100) return `${percent.toFixed(0)}%`;
  return `${percent.toFixed(digits)}%`;
}

export function formatFrequencyMhz(mhz: number | null | undefined): string {
  if (mhz === null || mhz === undefined || !Number.isFinite(mhz) || mhz <= 0) {
    return "—";
  }
  if (mhz >= 1000) {
    return `${(mhz / 1000).toFixed(2)} GHz`;
  }
  return `${Math.round(mhz)} MHz`;
}

export function formatUptimeDhms(uptimeSeconds: number | null | undefined): string {
  if (
    uptimeSeconds === null ||
    uptimeSeconds === undefined ||
    !Number.isFinite(uptimeSeconds) ||
    uptimeSeconds < 0
  ) {
    return "0:00:00:00";
  }
  const total = Math.floor(uptimeSeconds);
  const days = Math.floor(total / 86_400);
  const hours = Math.floor((total % 86_400) / 3_600);
  const minutes = Math.floor((total % 3_600) / 60);
  const seconds = total % 60;
  return `${days}:${String(hours).padStart(2, "0")}:${String(minutes).padStart(2, "0")}:${String(
    seconds,
  ).padStart(2, "0")}`;
}

export function formatCpuDurationSeconds(cpuTimeSeconds: number | null | undefined): string {
  if (
    cpuTimeSeconds === null ||
    cpuTimeSeconds === undefined ||
    !Number.isFinite(cpuTimeSeconds) ||
    cpuTimeSeconds < 0
  ) {
    return "—";
  }
  if (cpuTimeSeconds < 60) {
    return t("secondsShort", { sec: cpuTimeSeconds.toFixed(2) });
  }
  const totalSeconds = Math.floor(cpuTimeSeconds);
  const hours = Math.floor(totalSeconds / 3_600);
  const minutes = Math.floor((totalSeconds % 3_600) / 60);
  const seconds = totalSeconds % 60;
  if (hours > 0) {
    return `${String(hours).padStart(2, "0")}:${String(minutes).padStart(2, "0")}:${String(
      seconds,
    ).padStart(2, "0")}`;
  }
  const centis = Math.floor((cpuTimeSeconds - totalSeconds) * 10);
  return `${String(minutes).padStart(2, "0")}:${String(seconds).padStart(2, "0")}.${centis}`;
}

export function formatInteger(value: number | null | undefined): string {
  if (value === null || value === undefined || !Number.isFinite(value) || value < 0) {
    return "—";
  }
  return Math.round(value).toLocaleString("en-US");
}

export function formatIops(iops: number | null | undefined): string {
  if (iops === null || iops === undefined || !Number.isFinite(iops) || iops < 0) {
    return "—";
  }
  if (iops === 0) return "0 IOPS";
  return `${iops >= 100 ? Math.round(iops).toLocaleString("en-US") : iops.toFixed(1)} IOPS`;
}

export function formatLinkSpeedMbps(speedMbps: number | null | undefined): string {
  if (
    speedMbps === null ||
    speedMbps === undefined ||
    !Number.isFinite(speedMbps) ||
    speedMbps <= 0
  ) {
    return "—";
  }
  if (speedMbps >= 1000) {
    const gbps = speedMbps / 1000;
    return `${Number.isInteger(gbps) ? gbps.toFixed(0) : gbps.toFixed(1)} Gbps`;
  }
  return `${Math.round(speedMbps)} Mbps`;
}

export function formatDateTime(iso: string | null | undefined): string {
  if (!iso) return "—";
  const parsed = Date.parse(iso);
  if (!Number.isFinite(parsed)) return iso;
  return formatDesktopDateTime(parsed, { includeZoneLabel: false });
}

export function classifyCpuHeatTier(cpuPercent: number | null | undefined): HeatTier {
  if (
    cpuPercent === null ||
    cpuPercent === undefined ||
    !Number.isFinite(cpuPercent) ||
    cpuPercent < 1
  ) {
    return "none";
  }
  if (cpuPercent >= 50) return "critical";
  if (cpuPercent >= 20) return "high";
  if (cpuPercent >= 5) return "medium";
  return "low";
}

export function classifyMemoryHeatTier(memoryPercent: number | null | undefined): HeatTier {
  if (
    memoryPercent === null ||
    memoryPercent === undefined ||
    !Number.isFinite(memoryPercent) ||
    memoryPercent < 1.5
  ) {
    return "none";
  }
  if (memoryPercent >= 35) return "critical";
  if (memoryPercent >= 15) return "high";
  if (memoryPercent >= 5) return "medium";
  return "low";
}

export function classifyDiskRateHeatTier(totalBytesPerSec: number | null | undefined): HeatTier {
  if (
    totalBytesPerSec === null ||
    totalBytesPerSec === undefined ||
    !Number.isFinite(totalBytesPerSec) ||
    totalBytesPerSec < 16 * 1024
  ) {
    return "none";
  }
  if (totalBytesPerSec >= 50 * 1024 * 1024) return "critical";
  if (totalBytesPerSec >= 10 * 1024 * 1024) return "high";
  if (totalBytesPerSec >= 512 * 1024) return "medium";
  return "low";
}

export function resolveProcessDiskTotalRate(
  process: Pick<HostProcessItem, "diskReadBytesPerSec" | "diskWriteBytesPerSec">,
): number | null {
  if (process.diskReadBytesPerSec === null && process.diskWriteBytesPerSec === null) {
    return null;
  }
  return (
    Math.max(0, process.diskReadBytesPerSec ?? 0) + Math.max(0, process.diskWriteBytesPerSec ?? 0)
  );
}

export function classifyProcessState(rawState: string | null | undefined): {
  label: string;
  tone: SemanticTone;
  group: ProcessStateFilter;
} {
  const normalized = (rawState ?? "").trim();
  const upper = normalized.toUpperCase();
  const lower = normalized.toLowerCase();

  if (upper === "R" || lower === "running" || lower.startsWith("r ")) {
    return { label: t("stateRunning"), tone: "success", group: "running" };
  }
  if (upper === "Z" || lower === "zombie" || lower.startsWith("z ")) {
    return { label: t("stateZombie"), tone: "danger", group: "zombie" };
  }
  if (upper === "D" || lower === "disk-sleep" || lower === "uninterruptible") {
    return { label: t("stateIoWait"), tone: "warning", group: "sleeping" };
  }
  if (upper === "T" || lower === "stopped" || lower === "traced") {
    return { label: t("stateStopped"), tone: "warning", group: "sleeping" };
  }
  if (upper === "I" || lower === "idle") {
    return { label: t("stateIdleKernel"), tone: "neutral", group: "sleeping" };
  }
  if (upper === "S" || lower === "sleeping" || lower.startsWith("s ")) {
    return { label: t("stateSleeping"), tone: "neutral", group: "sleeping" };
  }
  return { label: normalized || t("stateUnknown"), tone: "neutral", group: "sleeping" };
}

export function formatNiceLabel(nice: number): string {
  if (nice <= -10) return t("niceHigh", { nice });
  if (nice < 0) return t("niceAboveNormal", { nice });
  if (nice === 0) return t("niceNormal");
  if (nice <= 9) return t("niceBelowNormal", { nice });
  return t("niceLow", { nice });
}

export function clampNiceValue(value: number): number {
  if (!Number.isFinite(value)) return 0;
  return Math.max(-20, Math.min(19, Math.round(value)));
}

export function buildMemoryCompositionSegments(
  memory: HostMemoryMetrics,
): MemoryCompositionSegment[] {
  const total = Math.max(1, memory.totalBytes);
  const free = Math.max(0, memory.freeBytes);
  const buffers = Math.max(0, memory.buffersBytes);
  const cached = Math.max(0, memory.cachedBytes);

  // Compute non-overlapping physical breakdown while honoring totalBytes ceiling
  const remainderAfterFree = Math.max(0, total - free);
  const clampedBuffers = Math.min(buffers, remainderAfterFree);
  const clampedCached = Math.min(cached, Math.max(0, remainderAfterFree - clampedBuffers));
  const activeUsed = Math.max(0, remainderAfterFree - clampedBuffers - clampedCached);

  const mkSegment = (
    key: MemoryCompositionSegment["key"],
    label: string,
    bytes: number,
  ): MemoryCompositionSegment => {
    const percent = Math.max(0, Math.min(100, (bytes / total) * 100));
    return {
      key,
      label,
      bytes,
      percent,
      tooltip: `${label}: ${formatBytes(bytes)} (${formatPercent(percent)})`,
    };
  };

  return [
    mkSegment("used", t("segUsed"), activeUsed),
    mkSegment("buffers", t("segBuffers"), clampedBuffers),
    mkSegment("cached", t("segCached"), clampedCached),
    mkSegment("free", t("segFree"), free),
  ];
}

export function computeTotalNetworkRates(networks: readonly NetworkRate[]): {
  rxBytesPerSec: number;
  txBytesPerSec: number;
} {
  const activeList = networks.filter((net) => !net.isLoopback && net.isUp);
  let rx = 0;
  let tx = 0;
  for (const net of activeList) {
    if (Number.isFinite(net.rxBytesPerSec) && net.rxBytesPerSec > 0) {
      rx += net.rxBytesPerSec;
    }
    if (Number.isFinite(net.txBytesPerSec) && net.txBytesPerSec > 0) {
      tx += net.txBytesPerSec;
    }
  }
  return { rxBytesPerSec: rx, txBytesPerSec: tx };
}

export function mapColumnToProcessSortField(
  field: string | null | undefined,
): ProcessSortField | undefined {
  if (!field) return undefined;
  const normalized = field.trim();
  if (normalized === "cpu" || normalized === "cpuPercent") return "cpu";
  if (
    normalized === "memory" ||
    normalized === "memoryRssBytes" ||
    normalized === "memoryPercent"
  ) {
    return "memory";
  }
  if (
    normalized === "disk" ||
    normalized === "diskReadBytesPerSec" ||
    normalized === "diskWriteBytesPerSec"
  ) {
    return "disk";
  }
  if (normalized === "pid") return "pid";
  if (normalized === "name") return "name";
  if (normalized === "threads") return "threads";
  return undefined;
}

export function resolveProcessSortQuery(input: VxeSortQueryInput = {}): {
  sortBy: ProcessSortField;
  sortOrder: ProcessSortOrder;
} {
  const candidates: VxeSortDescriptor[] = [];
  if (input.sorts && input.sorts.length > 0) {
    candidates.push(...input.sorts);
  }
  if (input.sort) {
    candidates.push(input.sort);
  }

  for (const candidate of candidates) {
    const sortBy = mapColumnToProcessSortField(candidate.field);
    const order = candidate.order?.trim().toLowerCase();
    if (sortBy && (order === "asc" || order === "desc")) {
      return { sortBy, sortOrder: order };
    }
  }

  return { sortBy: "cpu", sortOrder: "desc" };
}

export function sortUserMetrics(
  users: readonly HostUserMetric[],
  input: VxeSortQueryInput = {},
): HostUserMetric[] {
  const descriptor = input.sorts?.[0] ?? input.sort;
  const field = descriptor?.field?.trim() ?? "cpuPercent";
  const order = descriptor?.order?.trim().toLowerCase() === "asc" ? "asc" : "desc";
  const factor = order === "asc" ? 1 : -1;

  return [...users].sort((left, right) => {
    let cmp = 0;
    if (field === "username") {
      cmp = left.username.localeCompare(right.username, undefined, { sensitivity: "base" });
    } else if (field === "uid") {
      cmp = left.uid - right.uid;
    } else if (field === "processCount") {
      cmp = left.processCount - right.processCount;
    } else if (field === "threadCount") {
      cmp = left.threadCount - right.threadCount;
    } else if (field === "memoryBytes" || field === "memoryPercent") {
      cmp = left.memoryBytes - right.memoryBytes;
    } else {
      cmp = left.cpuPercent - right.cpuPercent;
    }
    if (cmp !== 0) return cmp * factor;
    return left.username.localeCompare(right.username, undefined, { sensitivity: "base" });
  });
}

export function classifyStartupAutostart(unitFileState: string): {
  label: string;
  tone: SemanticTone;
  isEnabled: boolean;
  canToggle: boolean;
} {
  const normalized = unitFileState.trim().toLowerCase();
  if (normalized === "enabled") {
    return { label: t("startupFilterEnabled"), tone: "success", isEnabled: true, canToggle: true };
  }
  if (normalized === "enabled-runtime") {
    return { label: t("unitEnabledRuntime"), tone: "success", isEnabled: true, canToggle: true };
  }
  if (normalized === "disabled") {
    return {
      label: t("startupFilterDisabled"),
      tone: "neutral",
      isEnabled: false,
      canToggle: true,
    };
  }
  if (normalized === "static") {
    return { label: t("unitStatic"), tone: "info", isEnabled: false, canToggle: false };
  }
  if (normalized === "masked" || normalized === "masked-runtime") {
    return { label: t("unitMasked"), tone: "danger", isEnabled: false, canToggle: false };
  }
  if (normalized === "indirect" || normalized === "generated") {
    return {
      label: normalized === "indirect" ? t("unitIndirect") : t("unitGenerated"),
      tone: "info",
      isEnabled: false,
      canToggle: false,
    };
  }
  return {
    label: unitFileState || t("stateUnknown"),
    tone: "neutral",
    isEnabled: false,
    canToggle: false,
  };
}

export function classifyStartupRuntime(
  activeState: string,
  subState?: string,
): {
  label: string;
  tone: SemanticTone;
} {
  const active = activeState.trim().toLowerCase();
  const sub = (subState ?? "").trim();
  if (active === "active") {
    if (sub.toLowerCase() === "exited") {
      return { label: t("runtimeActiveExited"), tone: "info" };
    }
    return {
      label: sub ? t("runtimeRunningSub", { sub }) : t("stateRunning"),
      tone: "success",
    };
  }
  if (active === "failed") {
    return { label: t("runtimeFailed"), tone: "danger" };
  }
  if (active === "activating" || active === "reloading" || active === "deactivating") {
    return { label: sub ? `${active} (${sub})` : t("runtimeChanging"), tone: "warning" };
  }
  return { label: t("runtimeInactive"), tone: "neutral" };
}

export function filterAndSortStartupItems(
  items: readonly HostStartupItem[],
  filter: StartupStateFilter,
  search: string,
  sortInput: VxeSortQueryInput = {},
): HostStartupItem[] {
  const kw = search.trim().toLowerCase();
  const filtered = items.filter((item) => {
    const autostart = classifyStartupAutostart(item.unitFileState);
    if (filter === "enabled" && !autostart.isEnabled) return false;
    if (filter === "disabled" && item.unitFileState.trim().toLowerCase() !== "disabled") {
      return false;
    }
    if (filter === "running" && item.activeState.trim().toLowerCase() !== "active") {
      return false;
    }
    if (!kw) return true;
    return (
      item.unitName.toLowerCase().includes(kw) ||
      item.description.toLowerCase().includes(kw) ||
      item.unitFileState.toLowerCase().includes(kw)
    );
  });

  const descriptor = sortInput.sorts?.[0] ?? sortInput.sort;
  const field = descriptor?.field?.trim() ?? "unitName";
  const order = descriptor?.order?.trim().toLowerCase();
  const factor = order === "desc" ? -1 : 1;

  return filtered.sort((left, right) => {
    let cmp = 0;
    if (field === "unitFileState") {
      cmp = left.unitFileState.localeCompare(right.unitFileState, undefined, {
        sensitivity: "base",
      });
    } else if (field === "activeState") {
      cmp = left.activeState.localeCompare(right.activeState, undefined, { sensitivity: "base" });
    } else if (field === "cpuUsagePercent") {
      cmp = (left.cpuUsagePercent ?? -1) - (right.cpuUsagePercent ?? -1);
    } else if (field === "memoryCurrentBytes") {
      cmp = (left.memoryCurrentBytes ?? -1) - (right.memoryCurrentBytes ?? -1);
    } else {
      cmp = left.unitName.localeCompare(right.unitName, undefined, { sensitivity: "base" });
    }
    if (cmp !== 0) return cmp * factor;
    return left.unitName.localeCompare(right.unitName, undefined, { sensitivity: "base" });
  });
}

export function computeSudoRemainingSeconds(
  status: HostSudoStatus | undefined,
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
      message.includes("sudo"))
  ) {
    return true;
  }
  return false;
}

export function errorMessage(error: unknown, fallback: string): string {
  if (error instanceof Error && error.message.trim()) return error.message;
  return fallback;
}

export interface ProcessSudoRetryOptions<T> {
  isCurrentlyElevated: () => boolean;
  requestElevation: (reason: string) => Promise<HostSudoStatus>;
  onElevated?: (status: HostSudoStatus) => void;
  reason: string;
  operation: (useSudo: boolean) => Promise<T>;
}

/**
 * Executes a process control operation (terminate / setPriority).
 * Own-user processes succeed directly without Sudo prompt when not elevated;
 * if the backend rejects with `403 sudo_elevation_required`, automatically prompts
 * for Sudo elevation once and retries with `useSudo = true`.
 */
export async function executeProcessActionWithAutoSudo<T>(
  options: ProcessSudoRetryOptions<T>,
): Promise<T> {
  const initialSudo = options.isCurrentlyElevated();
  try {
    return await options.operation(initialSudo);
  } catch (error) {
    if (isSudoElevationRequiredError(error)) {
      const status = await options.requestElevation(options.reason);
      options.onElevated?.(status);
      return await options.operation(true);
    }
    throw error;
  }
}

export interface AlwaysSudoAutoElevateOptions<T> {
  isCurrentlyElevated: () => boolean;
  requestElevation: (reason: string) => Promise<HostSudoStatus>;
  onElevated?: (status: HostSudoStatus) => void;
  reason: string;
  operation: () => Promise<T>;
}

/**
 * Executes a systemd startup unit toggle operation that always requires Sudo elevation.
 */
export async function executeStartupToggleWithAutoSudo<T>(
  options: AlwaysSudoAutoElevateOptions<T>,
): Promise<T> {
  let elevatedInTurn = false;
  if (!options.isCurrentlyElevated()) {
    const status = await options.requestElevation(options.reason);
    options.onElevated?.(status);
    elevatedInTurn = true;
  }
  try {
    return await options.operation();
  } catch (error) {
    if (!elevatedInTurn && isSudoElevationRequiredError(error)) {
      const status = await options.requestElevation(options.reason);
      options.onElevated?.(status);
      return await options.operation();
    }
    throw error;
  }
}

function sanitizeProcPath(rawPath: string | null | undefined): string | null {
  if (!rawPath) return null;
  const stripped = rawPath
    .trim()
    .replace(/\s+\(deleted\)$/i, "")
    .trim();
  if (!stripped || !stripped.startsWith("/") || /[\0\r\n]/.test(stripped)) {
    return null;
  }
  if (stripped === "/") return "/";
  return stripped.replace(/\/+$/, "") || "/";
}

export function normalizeProcessDirectory(dirPath: string | null | undefined): string | null {
  return sanitizeProcPath(dirPath);
}

export function extractExecutableParentDirectory(
  exePath: string | null | undefined,
): string | null {
  const clean = sanitizeProcPath(exePath);
  if (!clean || clean === "/") return null;
  const lastSlash = clean.lastIndexOf("/");
  if (lastSlash <= 0) return "/";
  return clean.slice(0, lastSlash);
}

export interface ProcessPathCarrier {
  cwd?: string | null;
  executablePath?: string | null;
  exePath?: string | null;
}

/**
 * Resolves the directory to open in `local-files` for a process:
 * prefers non-empty `cwd`, falling back to the parent directory of `executablePath` / `exePath`.
 */
export function resolveProcessTargetDirectory(
  detail: ProcessPathCarrier | null | undefined,
): string | null {
  if (!detail) return null;
  const cwdDir = normalizeProcessDirectory(detail.cwd);
  if (cwdDir) return cwdDir;
  return extractExecutableParentDirectory(detail.executablePath ?? detail.exePath);
}

export function buildFocusProcessPortsIntent(pid: number): DesktopFocusPortIntent {
  return {
    intent: "focus-port",
    pid,
  };
}

export function buildRevealProcessDirectoryIntent(targetDir: string): DesktopRevealPathIntent {
  return {
    intent: "reveal-path",
    path: targetDir,
  };
}
