import { TELEMETRY_HISTORY_CAPACITY } from "./definitions/constants";
import type {
  HostMonitorHistory,
  HostMonitorHistoryPoint,
  HostMonitorSnapshot,
} from "./definitions/types";

export interface DiskTelemetryHistory {
  readBytesPerSec: number[];
  writeBytesPerSec: number[];
  activePercent: number[];
}

export interface NetworkTelemetryHistory {
  rxBytesPerSec: number[];
  txBytesPerSec: number[];
}

export interface TelemetryHistoryState {
  sampleCount: number;
  times: number[];
  cpuTotal: number[];
  cpuCores: Record<number, number[]>;
  memoryPercent: number[];
  memoryUsedBytes: number[];
  temperatures: Record<string, number[]>;
  gpuUsage: Record<string, number[]>;
  gpuTemperature: Record<string, number[]>;
  disks: Record<string, DiskTelemetryHistory>;
  networks: Record<string, NetworkTelemetryHistory>;
}

export interface SvgCoordinatePoint {
  x: number;
  y: number;
  value: number;
}

export interface SvgChartGeometryOptions {
  width: number;
  height: number;
  maxValue?: number;
  capacity?: number;
  paddingY?: number;
  smooth?: boolean;
  times?: readonly number[];
}

export interface SvgChartPaths {
  points: SvgCoordinatePoint[];
  linePath: string;
  areaPath: string;
  maxValue: number;
  latestValue: number;
}

export interface SvgGridLines {
  horizontalY: number[];
  verticalX: number[];
}

export function sanitizeTelemetryValue(value: number | null | undefined): number {
  if (value === null || value === undefined || !Number.isFinite(value) || value < 0) {
    return 0;
  }
  return value;
}

export function appendTelemetrySample(
  series: readonly number[] | undefined,
  nextValue: number | null | undefined,
  capacity = TELEMETRY_HISTORY_CAPACITY,
): number[] {
  const safeCapacity = Math.max(2, Math.trunc(capacity));
  const clean = sanitizeTelemetryValue(nextValue);
  const current = series ? [...series] : [];
  current.push(clean);
  if (current.length > safeCapacity) {
    return current.slice(current.length - safeCapacity);
  }
  return current;
}

export function padTelemetrySeries(
  series: readonly number[] | undefined,
  capacity = TELEMETRY_HISTORY_CAPACITY,
): number[] {
  const safeCapacity = Math.max(2, Math.trunc(capacity));
  const source = (series ?? []).map((item) => sanitizeTelemetryValue(item));
  if (source.length >= safeCapacity) {
    return source.slice(source.length - safeCapacity);
  }
  const leadingZeros = new Array<number>(safeCapacity - source.length).fill(0);
  return [...leadingZeros, ...source];
}

export function createTelemetryHistory(): TelemetryHistoryState {
  return {
    sampleCount: 0,
    times: [],
    cpuTotal: [],
    cpuCores: {},
    memoryPercent: [],
    memoryUsedBytes: [],
    temperatures: {},
    gpuUsage: {},
    gpuTemperature: {},
    disks: {},
    networks: {},
  };
}

export function recordSnapshotTelemetry(
  previous: TelemetryHistoryState,
  snapshot: HostMonitorSnapshot,
  capacity = TELEMETRY_HISTORY_CAPACITY,
): TelemetryHistoryState {
  const nextCores: Record<number, number[]> = { ...previous.cpuCores };
  for (const core of snapshot.cpu.cores) {
    nextCores[core.index] = appendTelemetrySample(
      previous.cpuCores[core.index],
      core.utilizationPercent,
      capacity,
    );
  }

  const nextDisks: Record<string, DiskTelemetryHistory> = {};
  for (const disk of snapshot.disks) {
    const prevDisk = previous.disks[disk.name];
    nextDisks[disk.name] = {
      readBytesPerSec: appendTelemetrySample(
        prevDisk?.readBytesPerSec,
        disk.readBytesPerSec,
        capacity,
      ),
      writeBytesPerSec: appendTelemetrySample(
        prevDisk?.writeBytesPerSec,
        disk.writeBytesPerSec,
        capacity,
      ),
      activePercent: appendTelemetrySample(prevDisk?.activePercent, disk.activePercent, capacity),
    };
  }

  const nextNetworks: Record<string, NetworkTelemetryHistory> = {};
  for (const net of snapshot.networks) {
    const prevNet = previous.networks[net.name];
    nextNetworks[net.name] = {
      rxBytesPerSec: appendTelemetrySample(prevNet?.rxBytesPerSec, net.rxBytesPerSec, capacity),
      txBytesPerSec: appendTelemetrySample(prevNet?.txBytesPerSec, net.txBytesPerSec, capacity),
    };
  }

  const temperatures: Record<string, number[]> = {};
  const gpuUsage: Record<string, number[]> = {};
  const gpuTemperature: Record<string, number[]> = {};
  for (const sensor of snapshot.sensors?.temperatures ?? []) {
    temperatures[sensor.id] = appendTelemetrySample(
      previous.temperatures[sensor.id],
      sensor.celsius,
      capacity,
    );
  }
  for (const gpu of snapshot.sensors?.gpus ?? []) {
    if (gpu.utilizationPercent !== null)
      gpuUsage[gpu.id] = appendTelemetrySample(
        previous.gpuUsage[gpu.id],
        gpu.utilizationPercent,
        capacity,
      );
    if (gpu.temperatureCelsius !== null)
      gpuTemperature[gpu.id] = appendTelemetrySample(
        previous.gpuTemperature[gpu.id],
        gpu.temperatureCelsius,
        capacity,
      );
  }
  return {
    temperatures,
    gpuUsage,
    gpuTemperature,
    sampleCount: previous.sampleCount + 1,
    times: appendTelemetrySample(previous.times, Date.parse(snapshot.sampledAtUtc), capacity),
    cpuTotal: appendTelemetrySample(previous.cpuTotal, snapshot.cpu.utilizationPercent, capacity),
    cpuCores: nextCores,
    memoryPercent: appendTelemetrySample(
      previous.memoryPercent,
      snapshot.memory.utilizationPercent,
      capacity,
    ),
    memoryUsedBytes: appendTelemetrySample(
      previous.memoryUsedBytes,
      snapshot.memory.usedBytes,
      capacity,
    ),
    disks: nextDisks,
    networks: nextNetworks,
  };
}

export interface WidgetTelemetrySeries {
  cpu: number[];
  memory: number[];
  disk: number[];
}

function normalizeHistoryPoints(history: HostMonitorHistory): HostMonitorHistoryPoint[] {
  const byTime = new Map<number, HostMonitorHistoryPoint>();
  for (const point of history.points ?? []) {
    if (!point || !Number.isFinite(point.atMs) || point.atMs <= 0) continue;
    byTime.set(point.atMs, point);
  }
  return [...byTime.values()].sort((a, b) => a.atMs - b.atMs);
}

function tailAlignedValue(
  series: readonly number[] | undefined,
  totalTimes: number,
  timeIndex: number,
): number | undefined {
  if (!series || series.length === 0) return undefined;
  const idx = series.length - totalTimes + timeIndex;
  return idx >= 0 && idx < series.length ? series[idx] : undefined;
}

/**
 * Merges server-side 1Hz hardware history points with any newer in-flight live SSE samples,
 * producing an unbroken, strictly ascending telemetry state for all hardware panels.
 */
export function mergeHistoryIntoTelemetry(
  previous: TelemetryHistoryState,
  history: HostMonitorHistory,
  capacity = TELEMETRY_HISTORY_CAPACITY,
): TelemetryHistoryState {
  const safeCapacity = Math.max(2, Math.trunc(capacity));
  const sorted = normalizeHistoryPoints(history);
  if (!sorted.length) return previous;

  const lastHistoryAt = sorted[sorted.length - 1]!.atMs;
  const next: TelemetryHistoryState = createTelemetryHistory();

  for (const point of sorted) {
    next.times = appendTelemetrySample(next.times, point.atMs, safeCapacity);
    next.cpuTotal = appendTelemetrySample(next.cpuTotal, point.cpuPercent, safeCapacity);
    next.memoryPercent = appendTelemetrySample(
      next.memoryPercent,
      point.memoryPercent,
      safeCapacity,
    );
    next.memoryUsedBytes = appendTelemetrySample(
      next.memoryUsedBytes,
      point.memoryUsedBytes,
      safeCapacity,
    );

    for (let coreIdx = 0; coreIdx < point.cpuCores.length; coreIdx += 1) {
      next.cpuCores[coreIdx] = appendTelemetrySample(
        next.cpuCores[coreIdx],
        point.cpuCores[coreIdx],
        safeCapacity,
      );
    }

    for (const disk of point.disks) {
      const prevDisk = next.disks[disk.name];
      next.disks[disk.name] = {
        readBytesPerSec: appendTelemetrySample(
          prevDisk?.readBytesPerSec,
          disk.readBytesPerSec,
          safeCapacity,
        ),
        writeBytesPerSec: appendTelemetrySample(
          prevDisk?.writeBytesPerSec,
          disk.writeBytesPerSec,
          safeCapacity,
        ),
        activePercent: appendTelemetrySample(
          prevDisk?.activePercent,
          disk.activePercent,
          safeCapacity,
        ),
      };
    }

    for (const net of point.networks) {
      const prevNet = next.networks[net.name];
      next.networks[net.name] = {
        rxBytesPerSec: appendTelemetrySample(
          prevNet?.rxBytesPerSec,
          net.rxBytesPerSec,
          safeCapacity,
        ),
        txBytesPerSec: appendTelemetrySample(
          prevNet?.txBytesPerSec,
          net.txBytesPerSec,
          safeCapacity,
        ),
      };
    }

    for (const temp of point.temperatures) {
      next.temperatures[temp.id] = appendTelemetrySample(
        next.temperatures[temp.id],
        temp.celsius,
        safeCapacity,
      );
    }

    for (const gpu of point.gpus) {
      if (gpu.utilizationPercent !== null) {
        next.gpuUsage[gpu.id] = appendTelemetrySample(
          next.gpuUsage[gpu.id],
          gpu.utilizationPercent,
          safeCapacity,
        );
      }
      if (gpu.temperatureCelsius !== null) {
        next.gpuTemperature[gpu.id] = appendTelemetrySample(
          next.gpuTemperature[gpu.id],
          gpu.temperatureCelsius,
          safeCapacity,
        );
      }
    }
  }

  // Retain any live SSE samples that arrived strictly after the server history response.
  const prevLen = previous.times.length;
  for (let i = 0; i < prevLen; i += 1) {
    const at = previous.times[i]!;
    if (at <= lastHistoryAt + 400) continue;

    next.times = appendTelemetrySample(next.times, at, safeCapacity);
    const cpuVal = tailAlignedValue(previous.cpuTotal, prevLen, i);
    if (cpuVal !== undefined) {
      next.cpuTotal = appendTelemetrySample(next.cpuTotal, cpuVal, safeCapacity);
    }
    const memPct = tailAlignedValue(previous.memoryPercent, prevLen, i);
    if (memPct !== undefined) {
      next.memoryPercent = appendTelemetrySample(next.memoryPercent, memPct, safeCapacity);
    }
    const memBytes = tailAlignedValue(previous.memoryUsedBytes, prevLen, i);
    if (memBytes !== undefined) {
      next.memoryUsedBytes = appendTelemetrySample(next.memoryUsedBytes, memBytes, safeCapacity);
    }

    for (const [key, series] of Object.entries(previous.cpuCores)) {
      const idx = Number(key);
      const val = tailAlignedValue(series, prevLen, i);
      if (val !== undefined) {
        next.cpuCores[idx] = appendTelemetrySample(next.cpuCores[idx], val, safeCapacity);
      }
    }

    for (const [name, diskHist] of Object.entries(previous.disks)) {
      const r = tailAlignedValue(diskHist.readBytesPerSec, prevLen, i);
      const w = tailAlignedValue(diskHist.writeBytesPerSec, prevLen, i);
      const a = tailAlignedValue(diskHist.activePercent, prevLen, i);
      if (r !== undefined || w !== undefined || a !== undefined) {
        const prevDisk = next.disks[name];
        next.disks[name] = {
          readBytesPerSec: appendTelemetrySample(prevDisk?.readBytesPerSec, r ?? 0, safeCapacity),
          writeBytesPerSec: appendTelemetrySample(prevDisk?.writeBytesPerSec, w ?? 0, safeCapacity),
          activePercent: appendTelemetrySample(prevDisk?.activePercent, a ?? 0, safeCapacity),
        };
      }
    }

    for (const [name, netHist] of Object.entries(previous.networks)) {
      const rx = tailAlignedValue(netHist.rxBytesPerSec, prevLen, i);
      const tx = tailAlignedValue(netHist.txBytesPerSec, prevLen, i);
      if (rx !== undefined || tx !== undefined) {
        const prevNet = next.networks[name];
        next.networks[name] = {
          rxBytesPerSec: appendTelemetrySample(prevNet?.rxBytesPerSec, rx ?? 0, safeCapacity),
          txBytesPerSec: appendTelemetrySample(prevNet?.txBytesPerSec, tx ?? 0, safeCapacity),
        };
      }
    }

    for (const [id, series] of Object.entries(previous.temperatures)) {
      const val = tailAlignedValue(series, prevLen, i);
      if (val !== undefined) {
        next.temperatures[id] = appendTelemetrySample(next.temperatures[id], val, safeCapacity);
      }
    }

    for (const [id, series] of Object.entries(previous.gpuUsage)) {
      const val = tailAlignedValue(series, prevLen, i);
      if (val !== undefined) {
        next.gpuUsage[id] = appendTelemetrySample(next.gpuUsage[id], val, safeCapacity);
      }
    }

    for (const [id, series] of Object.entries(previous.gpuTemperature)) {
      const val = tailAlignedValue(series, prevLen, i);
      if (val !== undefined) {
        next.gpuTemperature[id] = appendTelemetrySample(next.gpuTemperature[id], val, safeCapacity);
      }
    }
  }

  next.sampleCount = Math.max(previous.sampleCount, next.times.length);
  return next;
}

/**
 * Merges server-side 1Hz history into the compact desktop widget series while preserving
 * any newer live frames already pushed over SSE.
 */
export function mergeHistoryIntoWidgetSeries(
  previousTimes: readonly number[],
  previousHistory: WidgetTelemetrySeries,
  history: HostMonitorHistory,
  capacity = TELEMETRY_HISTORY_CAPACITY,
): { times: number[]; history: WidgetTelemetrySeries } {
  const safeCapacity = Math.max(2, Math.trunc(capacity));
  const sorted = normalizeHistoryPoints(history);
  if (!sorted.length) {
    return {
      times: [...previousTimes],
      history: {
        cpu: [...previousHistory.cpu],
        memory: [...previousHistory.memory],
        disk: [...previousHistory.disk],
      },
    };
  }

  const lastHistoryAt = sorted[sorted.length - 1]!.atMs;
  const times: number[] = [];
  const cpu: number[] = [];
  const memory: number[] = [];
  const disk: number[] = [];

  for (const point of sorted) {
    times.push(point.atMs);
    cpu.push(sanitizeTelemetryValue(point.cpuPercent));
    memory.push(sanitizeTelemetryValue(point.memoryPercent));
    const io = point.disks.reduce(
      (sum, item) =>
        sum +
        sanitizeTelemetryValue(item.readBytesPerSec) +
        sanitizeTelemetryValue(item.writeBytesPerSec),
      0,
    );
    disk.push(io);
  }

  const prevLen = previousTimes.length;
  for (let i = 0; i < prevLen; i += 1) {
    const at = previousTimes[i]!;
    if (at <= lastHistoryAt + 400) continue;
    times.push(at);
    cpu.push(sanitizeTelemetryValue(tailAlignedValue(previousHistory.cpu, prevLen, i)));
    memory.push(sanitizeTelemetryValue(tailAlignedValue(previousHistory.memory, prevLen, i)));
    disk.push(sanitizeTelemetryValue(tailAlignedValue(previousHistory.disk, prevLen, i)));
  }

  if (times.length > safeCapacity) {
    const drop = times.length - safeCapacity;
    return {
      times: times.slice(drop),
      history: {
        cpu: cpu.slice(drop),
        memory: memory.slice(drop),
        disk: disk.slice(drop),
      },
    };
  }
  return { times, history: { cpu, memory, disk } };
}

const NICE_BINARY_CEILINGS: readonly number[] = [
  64 * 1024,
  128 * 1024,
  256 * 1024,
  512 * 1024,
  1024 * 1024,
  2 * 1024 * 1024,
  5 * 1024 * 1024,
  10 * 1024 * 1024,
  25 * 1024 * 1024,
  50 * 1024 * 1024,
  100 * 1024 * 1024,
  250 * 1024 * 1024,
  500 * 1024 * 1024,
  1024 * 1024 * 1024,
  2 * 1024 * 1024 * 1024,
  5 * 1024 * 1024 * 1024,
  10 * 1024 * 1024 * 1024,
];

export function computeNiceRateCeiling(
  primarySeries: readonly number[] | undefined,
  secondarySeries?: readonly number[],
  minCeiling = 64 * 1024,
): number {
  let peak = 0;
  for (const val of primarySeries ?? []) {
    const clean = sanitizeTelemetryValue(val);
    if (clean > peak) peak = clean;
  }
  for (const val of secondarySeries ?? []) {
    const clean = sanitizeTelemetryValue(val);
    if (clean > peak) peak = clean;
  }

  const target = Math.max(minCeiling, peak * 1.12);
  for (const step of NICE_BINARY_CEILINGS) {
    if (step >= target) return step;
  }
  return Math.ceil(target / (1024 * 1024 * 1024)) * (1024 * 1024 * 1024);
}

function roundCoord(value: number): number {
  return Math.round(value * 100) / 100;
}

export function buildSvgChartPaths(
  series: readonly number[] | undefined,
  options: SvgChartGeometryOptions,
): SvgChartPaths {
  const width = Math.max(10, options.width);
  const height = Math.max(10, options.height);
  const capacity = Math.max(2, Math.trunc(options.capacity ?? TELEMETRY_HISTORY_CAPACITY));
  const paddingY = Math.max(0, Math.min(height / 4, options.paddingY ?? 2));
  const maxValue = options.maxValue && options.maxValue > 0 ? options.maxValue : 100;
  const smooth = options.smooth ?? true;

  const times = options.times;
  const lastTime = times?.at(-1);
  const values =
    times && lastTime ? (series ?? []).slice(-capacity) : padTelemetrySeries(series, capacity);
  const usableHeight = Math.max(1, height - paddingY * 2);
  const bottomY = roundCoord(height - paddingY);

  const points: SvgCoordinatePoint[] = values
    .map((raw, index) => {
      const clamped = Math.max(0, Math.min(maxValue, raw));
      const at = times?.at(index - values.length);
      const x = roundCoord(
        width * (at && lastTime ? 1 - (lastTime - at) / 60_000 : index / (capacity - 1)),
      );
      const y = roundCoord(height - paddingY - (clamped / maxValue) * usableHeight);
      return { x, y, value: raw };
    })
    .filter(({ x }) => x >= 0 && x <= width);

  if (!points.length) return { points, linePath: "", areaPath: "", maxValue, latestValue: 0 };
  if (points.length === 1) points.unshift({ ...points[0]!, x: width - 2 });

  const first = points[0]!;
  const last = points[points.length - 1]!;

  let lineSegments = `M ${first.x} ${first.y}`;
  if (!smooth) {
    for (let i = 1; i < points.length; i += 1) {
      const pt = points[i]!;
      lineSegments += ` L ${pt.x} ${pt.y}`;
    }
  } else {
    for (let i = 1; i < points.length; i += 1) {
      const prev = points[i - 1]!;
      const curr = points[i]!;
      if (prev.y === curr.y) {
        lineSegments += ` L ${curr.x} ${curr.y}`;
      } else {
        // Match Ladder's horizontal smoothing. Keep controls inside each segment
        // so peaks and troughs cannot overshoot the sampled range.
        const dx = (curr.x - prev.x) * 0.16;
        const dy = curr.y - prev.y;
        const tangent = (neighbor: number) =>
          Math.sign(neighbor) === Math.sign(dy)
            ? Math.sign(dy) * Math.min(Math.abs(neighbor), Math.abs(dy)) * 0.16
            : 0;
        const start = tangent(prev.y - (points[i - 2]?.y ?? prev.y));
        const end = tangent((points[i + 1]?.y ?? curr.y) - curr.y);
        lineSegments += ` C ${roundCoord(prev.x + dx)} ${roundCoord(prev.y + start)}, ${roundCoord(curr.x - dx)} ${roundCoord(curr.y - end)}, ${curr.x} ${curr.y}`;
      }
    }
  }

  const areaPath = `${lineSegments} L ${last.x} ${bottomY} L ${first.x} ${bottomY} Z`;
  const latestRaw =
    series && series.length > 0 ? sanitizeTelemetryValue(series[series.length - 1]) : 0;

  return {
    points,
    linePath: lineSegments,
    areaPath,
    maxValue,
    latestValue: latestRaw,
  };
}

export function buildSvgGridLines(
  width: number,
  height: number,
  horizontalDivisions = 4,
  verticalDivisions = 6,
): SvgGridLines {
  const safeWidth = Math.max(10, width);
  const safeHeight = Math.max(10, height);
  const horizontalY: number[] = [];
  const verticalX: number[] = [];

  for (let row = 1; row < horizontalDivisions; row += 1) {
    horizontalY.push(roundCoord((row / horizontalDivisions) * safeHeight));
  }
  for (let col = 1; col < verticalDivisions; col += 1) {
    verticalX.push(roundCoord((col / verticalDivisions) * safeWidth));
  }

  return { horizontalY, verticalX };
}
