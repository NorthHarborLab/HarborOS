import { sanitizeTelemetryValue } from "./telemetry";

export const CHART_WINDOW_MS = 60_000;
export const DEFAULT_SAMPLE_INTERVAL_MS = 2_000;
export const TELEMETRY_LIVE_BUFFER_CAPACITY = 72;

export interface ChartPriorWindow {
  end: number;
  ceiling: number;
}

export interface ChartSeriesDatum {
  id: string;
  value: [number, number | null];
}

export interface AlignedChartPoint {
  at: number;
  primary: number;
  secondary?: number;
}

export interface ChartWindowInput {
  times?: readonly number[];
  primary: readonly number[];
  secondary?: readonly number[];
  intervalMs?: number;
  adaptiveInterval?: boolean;
  fixedMax?: number;
  dynamicCeiling?: boolean;
  minCeiling?: number;
  prior?: ChartPriorWindow;
}

export interface ChartWindowView {
  start: number;
  end: number;
  span: number;
  ceiling: number;
  animate: boolean;
  durationMs: number;
  sampleCount: number;
  points: AlignedChartPoint[];
  primaryData: ChartSeriesDatum[];
  secondaryData?: ChartSeriesDatum[];
}

export interface ChartPlayheadState {
  displayEnd: number;
  latestSampleAt: number;
  emaCadenceMs: number;
  lastArrivalPerf: number;
  displayCeiling: number;
}

export interface CubicSegment {
  x0: number;
  y0: number;
  cp1x: number;
  cp1y: number;
  cp2x: number;
  cp2y: number;
  x1: number;
  y1: number;
}

export function windowStartIndex(points: readonly AlignedChartPoint[], start: number): number {
  let lo = 0;
  let hi = points.length;
  while (lo < hi) {
    const mid = (lo + hi) >>> 1;
    if (points[mid]!.at < start) lo = mid + 1;
    else hi = mid;
  }
  return Math.max(0, lo - 2);
}

export function alignSeriesPoints(
  times: readonly number[] | undefined,
  primary: readonly number[],
  secondary: readonly number[] | undefined,
  intervalMs: number,
): AlignedChartPoint[] {
  const count = Math.max(primary.length, secondary?.length ?? 0);
  if (!count) return [];

  const points: AlignedChartPoint[] = [];
  const hasTimes = Boolean(times && times.length > 0);
  const effectiveCount = hasTimes ? Math.min(count, times!.length) : count;

  for (let i = 0; i < effectiveCount; i += 1) {
    const tailOffset = i - effectiveCount;
    const rawTime = hasTimes ? times!.at(tailOffset) : (i + 1) * intervalMs;
    if (typeof rawTime !== "number" || !Number.isFinite(rawTime) || rawTime <= 0) continue;

    const pIdx = primary.length + tailOffset;
    const pVal = pIdx >= 0 ? sanitizeTelemetryValue(primary[pIdx]) : 0;

    let sVal: number | undefined;
    if (secondary) {
      const sIdx = secondary.length + tailOffset;
      sVal = sIdx >= 0 ? sanitizeTelemetryValue(secondary[sIdx]) : 0;
    }

    const prev = points.at(-1);
    if (prev && rawTime <= prev.at) {
      if (rawTime === prev.at) {
        points[points.length - 1] = { at: rawTime, primary: pVal, secondary: sVal };
      }
      continue;
    }
    points.push({ at: rawTime, primary: pVal, secondary: sVal });
  }

  return points;
}

export function inferCadenceMs(points: readonly AlignedChartPoint[], fallbackMs: number): number {
  if (points.length < 2) return fallbackMs;
  const delta = points.at(-1)!.at - points.at(-2)!.at;
  if (!Number.isFinite(delta) || delta <= 0 || delta > 6_500) return fallbackMs;
  if (delta <= 1_450) return 1_000;
  if (delta <= 3_500) return 2_000;
  return 5_000;
}

function buildSeriesData(
  points: readonly AlignedChartPoint[],
  pick: (point: AlignedChartPoint) => number,
  ceiling: number,
  clampToCeiling: boolean,
): ChartSeriesDatum[] {
  const data: ChartSeriesDatum[] = [];
  for (const point of points) {
    const raw = pick(point);
    const val = clampToCeiling ? Math.max(0, Math.min(ceiling, raw)) : Math.max(0, raw);
    data.push({ id: String(point.at), value: [point.at, val] });
  }
  return data;
}

/**
 * Computes a rolling 60-second time window with stable timestamp IDs,
 * left-edge clip retention, continuous curve segments, and smooth Y-axis ceiling decay.
 */
export function buildChartWindow(input: ChartWindowInput): ChartWindowView {
  const baseIntervalMs = Math.max(
    250,
    Math.round(
      input.intervalMs && Number.isFinite(input.intervalMs) && input.intervalMs > 0
        ? input.intervalMs
        : DEFAULT_SAMPLE_INTERVAL_MS,
    ),
  );
  const span = CHART_WINDOW_MS;
  const points = alignSeriesPoints(input.times, input.primary, input.secondary, baseIntervalMs);
  const intervalMs = input.adaptiveInterval
    ? inferCadenceMs(points, baseIntervalMs)
    : baseIntervalMs;
  const end = points.at(-1)?.at ?? 0;
  const start = end - span;
  const elapsed = input.prior ? end - input.prior.end : 0;
  const maxAnimateGap = Math.max(intervalMs * 3, 6_000);
  const animate = Boolean(input.prior && elapsed > 0 && elapsed <= maxAnimateGap);
  const left = (animate && input.prior ? input.prior.end : end) - span;
  const visible = points.length ? points.slice(windowStartIndex(points, left)) : [];

  let peak = 0;
  for (const point of visible) {
    if (point.at >= left) {
      peak = Math.max(peak, point.primary, point.secondary ?? 0);
    }
  }

  let ceiling: number;
  const clampToCeiling = !input.dynamicCeiling && input.fixedMax !== undefined;
  if (input.dynamicCeiling) {
    const floor = Math.max(3, input.minCeiling ?? 64 * 1024);
    const target = Math.max(floor, Math.ceil((peak * 1.12) / 3) * 3);
    ceiling =
      animate && input.prior
        ? Math.max(
            target,
            input.prior.ceiling *
              Math.pow(0.75, Math.min(1, elapsed / Math.max(1_000, intervalMs))),
          )
        : target;
  } else {
    const baseMax =
      input.fixedMax && Number.isFinite(input.fixedMax) && input.fixedMax > 0
        ? input.fixedMax
        : 100;
    ceiling = Math.max(baseMax, input.minCeiling ?? 0);
  }

  const primaryData = buildSeriesData(visible, (p) => p.primary, ceiling, clampToCeiling);
  const secondaryData = input.secondary
    ? buildSeriesData(visible, (p) => p.secondary ?? 0, ceiling, clampToCeiling)
    : undefined;

  return {
    start,
    end,
    span,
    ceiling,
    animate,
    durationMs: intervalMs,
    sampleCount: visible.length,
    points: visible,
    primaryData,
    secondaryData,
  };
}

export function createPlayheadState(
  intervalMs: number,
  initialCeiling: number,
): ChartPlayheadState {
  const safeInterval = Math.max(400, intervalMs);
  return {
    displayEnd: 0,
    latestSampleAt: 0,
    emaCadenceMs: Math.round(safeInterval * 1.08),
    lastArrivalPerf: 0,
    displayCeiling: Math.max(1, initialCeiling),
  };
}

/**
 * Updates the smooth playhead target when a new sample arrives without causing
 * abrupt position jumps during steady streaming or long backlogs after tab switches.
 */
export function ingestPlayheadSample(
  state: ChartPlayheadState,
  nextLatestAt: number,
  nowPerf: number,
  intervalMs: number,
  snap: boolean,
): void {
  if (!Number.isFinite(nextLatestAt) || nextLatestAt <= 0) {
    state.displayEnd = 0;
    state.latestSampleAt = 0;
    state.lastArrivalPerf = 0;
    return;
  }

  const safeInterval = Math.max(400, intervalMs);
  const sampleDelta = state.latestSampleAt > 0 ? nextLatestAt - state.latestSampleAt : 0;

  if (snap || state.latestSampleAt <= 0 || nextLatestAt < state.latestSampleAt) {
    state.displayEnd = nextLatestAt;
    state.latestSampleAt = nextLatestAt;
    state.emaCadenceMs = Math.round(safeInterval * 1.08);
    state.lastArrivalPerf = nowPerf;
    return;
  }

  if (sampleDelta === 0) return;

  const maxContinuousGap = Math.max(safeInterval * 4, 10_000);
  if (sampleDelta > maxContinuousGap) {
    // Returned after tab switch or pause: jump cleanly to the fresh timestamp
    // instead of replaying a long stale gap.
    state.displayEnd = nextLatestAt;
    state.latestSampleAt = nextLatestAt;
    state.emaCadenceMs = Math.round(safeInterval * 1.08);
    state.lastArrivalPerf = nowPerf;
    return;
  }

  const wallDelta = state.lastArrivalPerf > 0 ? nowPerf - state.lastArrivalPerf : sampleDelta;
  if (wallDelta >= 350 && wallDelta <= safeInterval * 2.5) {
    const measured = Math.max(safeInterval * 0.85, Math.min(safeInterval * 2.2, wallDelta));
    state.emaCadenceMs = state.emaCadenceMs * 0.65 + measured * 0.35;
  }

  state.latestSampleAt = nextLatestAt;
  state.lastArrivalPerf = nowPerf;

  const maxLag = Math.max(state.emaCadenceMs * 2.2, safeInterval * 2.5);
  if (state.latestSampleAt - state.displayEnd > maxLag) {
    state.displayEnd = state.latestSampleAt - state.emaCadenceMs;
  }
}

/**
 * Advances displayEnd and dynamic displayCeiling by dtMs at constant visual velocity,
 * with a gentle cushion near latestSampleAt so slightly delayed SSE ticks never stutter.
 * Returns true if further animation frames are needed.
 */
export function advancePlayhead(
  state: ChartPlayheadState,
  dtMs: number,
  targetCeiling: number,
  dynamicCeiling: boolean,
  reducedMotion: boolean,
): boolean {
  const safeTarget = Math.max(1, targetCeiling);
  if (reducedMotion) {
    state.displayEnd = state.latestSampleAt;
    state.displayCeiling = safeTarget;
    return false;
  }

  const dt = Math.min(100, Math.max(0, dtMs));
  let animating = false;

  const remaining = state.latestSampleAt - state.displayEnd;
  if (remaining > 0.5) {
    const cadence = Math.max(400, state.emaCadenceMs);
    let speed = 1;
    if (remaining > cadence * 1.15) {
      speed = Math.min(1.45, 1 + (remaining - cadence * 1.15) / (cadence * 1.8));
    } else if (remaining < cadence * 0.16) {
      // Soft cushion prevents dead stops when an SSE tick takes an extra 150-300ms.
      const ratio = remaining / (cadence * 0.16);
      speed = 0.55 + 0.45 * ratio;
    }
    const step = dt * speed;
    if (step >= remaining - 0.5) {
      state.displayEnd = state.latestSampleAt;
    } else {
      state.displayEnd += step;
      animating = true;
    }
  } else if (remaining < 0) {
    state.displayEnd = state.latestSampleAt;
  }

  if (dynamicCeiling) {
    const diff = safeTarget - state.displayCeiling;
    if (Math.abs(diff) > Math.max(1, safeTarget * 0.002)) {
      const tau = diff > 0 ? 110 : Math.max(700, state.emaCadenceMs * 0.85);
      const factor = 1 - Math.exp(-dt / tau);
      state.displayCeiling += diff * factor;
      animating = true;
    } else {
      state.displayCeiling = safeTarget;
    }
  } else {
    state.displayCeiling = safeTarget;
  }

  return animating;
}

/**
 * Computes Ladder-style horizontal monotone cubic Bezier segments (`tension = 0.16`)
 * that stay strictly bounded between neighboring sample values with zero overshoot.
 */
export function computeMonotoneCubicSegments(
  coords: ReadonlyArray<{ x: number; y: number }>,
): CubicSegment[] {
  const segments: CubicSegment[] = [];
  for (let i = 1; i < coords.length; i += 1) {
    const prev = coords[i - 1]!;
    const curr = coords[i]!;
    const dx = (curr.x - prev.x) * 0.16;
    const dy = curr.y - prev.y;
    if (dy === 0) {
      segments.push({
        x0: prev.x,
        y0: prev.y,
        cp1x: prev.x + dx,
        cp1y: prev.y,
        cp2x: curr.x - dx,
        cp2y: curr.y,
        x1: curr.x,
        y1: curr.y,
      });
      continue;
    }
    const tangent = (neighborDy: number) =>
      Math.sign(neighborDy) === Math.sign(dy)
        ? Math.sign(dy) * Math.min(Math.abs(neighborDy), Math.abs(dy)) * 0.16
        : 0;
    const startDy = tangent(prev.y - (coords[i - 2]?.y ?? prev.y));
    const endDy = tangent((coords[i + 1]?.y ?? curr.y) - curr.y);
    segments.push({
      x0: prev.x,
      y0: prev.y,
      cp1x: prev.x + dx,
      cp1y: prev.y + startDy,
      cp2x: curr.x - dx,
      cp2y: curr.y - endDy,
      x1: curr.x,
      y1: curr.y,
    });
  }
  return segments;
}
