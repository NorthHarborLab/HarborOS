import { TELEMETRY_HISTORY_CAPACITY } from "./definitions/constants";
import type { HostMonitorSnapshot } from "./definitions/types";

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

  const padded = padTelemetrySeries(series, capacity);
  const usableHeight = Math.max(1, height - paddingY * 2);
  const bottomY = roundCoord(height - paddingY);

  const points: SvgCoordinatePoint[] = padded.map((raw, index) => {
    const clamped = Math.max(0, Math.min(maxValue, raw));
    const x = roundCoord((index / (capacity - 1)) * width);
    const y = roundCoord(height - paddingY - (clamped / maxValue) * usableHeight);
    return { x, y, value: raw };
  });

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
        const midX = roundCoord((prev.x + curr.x) / 2);
        lineSegments += ` C ${midX} ${prev.y}, ${midX} ${curr.y}, ${curr.x} ${curr.y}`;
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
