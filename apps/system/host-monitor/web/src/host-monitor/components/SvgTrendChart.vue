<script setup lang="ts">
import { desktopLocale } from "@mistyberry/desktop-sdk";
import { computed, onBeforeUnmount, onMounted, ref, shallowRef, watch } from "vue";
import {
  getSharedChartTheme,
  isReducedMotionPreferred,
  scheduleChartAnimation,
  subscribeChartThemeOrVisibility,
  unscheduleChartAnimation,
  type SharedChartTheme,
} from "../chartScheduler";
import {
  advancePlayhead,
  alignSeriesPoints,
  CHART_WINDOW_MS,
  computeMonotoneCubicSegments,
  createPlayheadState,
  DEFAULT_SAMPLE_INTERVAL_MS,
  inferCadenceMs,
  ingestPlayheadSample,
  windowStartIndex,
  type AlignedChartPoint,
} from "../chartWindow";
import { TELEMETRY_HISTORY_CAPACITY } from "../definitions/constants";
import { formatByteRate, formatPercent, formatTemperature } from "../helpers";
import { t } from "../i18n";

export type ChartSemanticTone = "accent" | "success" | "warning" | "danger" | "info";
export type ChartValueKind = "percent" | "bytesPerSec" | "celsius";

interface HoverReadout {
  at: number;
  x: number;
  primary: number;
  secondary?: number;
}

const props = withDefaults(
  defineProps<{
    series: readonly number[];
    secondarySeries?: readonly number[];
    capacity?: number;
    times?: readonly number[];
    sampleIntervalMs?: number;
    adaptiveInterval?: boolean;
    maxValue?: number;
    dynamicCeiling?: boolean;
    minCeiling?: number;
    width?: number;
    height?: number;
    tone?: ChartSemanticTone;
    secondaryTone?: ChartSemanticTone;
    variant?: "full" | "mini" | "sparkline";
    topLeftLabel?: string;
    topRightLabel?: string;
    showCeilingLabel?: boolean;
    showTimeAxis?: boolean;
    primaryName?: string;
    secondaryName?: string;
    valueKind?: ChartValueKind;
    seriesKey?: string;
    ariaLabel?: string;
  }>(),
  {
    capacity: TELEMETRY_HISTORY_CAPACITY,
    sampleIntervalMs: DEFAULT_SAMPLE_INTERVAL_MS,
    adaptiveInterval: false,
    maxValue: undefined,
    dynamicCeiling: false,
    minCeiling: undefined,
    width: 600,
    height: 176,
    tone: "accent",
    secondaryTone: "warning",
    variant: "full",
    showCeilingLabel: false,
    showTimeAxis: false,
    primaryName: undefined,
    secondaryName: undefined,
    valueKind: "percent",
    seriesKey: undefined,
    ariaLabel: undefined,
  },
);

const host = ref<HTMLElement>();
const canvasRef = ref<HTMLCanvasElement>();
const ceilingLabelText = ref<string>("");
const hover = shallowRef<HoverReadout | undefined>(undefined);

let cssWidth = 0;
let cssHeight = 0;
let dpr = 1;
let lastFramePerf = 0;
let alignedPoints: AlignedChartPoint[] = [];
let hoverClientX: number | undefined;
let resizeObserver: ResizeObserver | undefined;
let stopThemeWatch: (() => void) | undefined;

const playhead = createPlayheadState(
  props.sampleIntervalMs,
  props.dynamicCeiling ? (props.minCeiling ?? 64 * 1024) : (props.maxValue ?? 100),
);

const resolvedAriaLabel = computed(() => props.ariaLabel || t("defaultChartAria"));

const resolvedTopRightLabel = computed(() => {
  if (props.showCeilingLabel && ceilingLabelText.value) {
    return ceilingLabelText.value;
  }
  return props.topRightLabel;
});

const tooltipStyle = computed((): Record<string, string> => {
  if (!hover.value || !cssWidth) return {};
  const flipLeft = hover.value.x > cssWidth * 0.58;
  return flipLeft
    ? { right: `${Math.max(8, Math.round(cssWidth - hover.value.x + 10))}px` }
    : { left: `${Math.max(8, Math.round(hover.value.x + 10))}px` };
});

function resolveToneColor(theme: SharedChartTheme, tone: ChartSemanticTone): string {
  switch (tone) {
    case "success":
      return theme.success;
    case "warning":
      return theme.warning;
    case "danger":
      return theme.danger;
    case "info":
      return theme.info;
    default:
      return theme.accent;
  }
}

function formatChartValue(value: number | null | undefined): string {
  if (value == null || !Number.isFinite(value)) return "—";
  if (props.valueKind === "bytesPerSec") return formatByteRate(value);
  if (props.valueKind === "celsius") return formatTemperature(value);
  return formatPercent(value);
}

function formatRelativeTime(diffMs: number): string {
  const seconds = Math.round(Math.abs(diffMs) / 1000);
  if (!seconds) return t("chartTimeNow");
  return t("chartTimeSecondsAgo", { sec: seconds });
}

function resolveIntervalMs(): number {
  const base = Math.max(
    250,
    Math.round(
      props.sampleIntervalMs && Number.isFinite(props.sampleIntervalMs)
        ? props.sampleIntervalMs
        : DEFAULT_SAMPLE_INTERVAL_MS,
    ),
  );
  return props.adaptiveInterval ? inferCadenceMs(alignedPoints, base) : base;
}

function computeTargetCeiling(visibleStart: number): number {
  if (!props.dynamicCeiling) {
    const fixed =
      props.maxValue && Number.isFinite(props.maxValue) && props.maxValue > 0
        ? props.maxValue
        : 100;
    return Math.max(fixed, props.minCeiling ?? 0);
  }
  const floor = Math.max(3, props.minCeiling ?? 64 * 1024);
  let peak = 0;
  for (const point of alignedPoints) {
    if (point.at >= visibleStart) {
      peak = Math.max(peak, point.primary, point.secondary ?? 0);
    }
  }
  return Math.max(floor, Math.ceil((peak * 1.12) / 3) * 3);
}

function syncCanvasSize(): boolean {
  const el = host.value;
  const canvas = canvasRef.value;
  if (!el || !canvas) return false;
  const w = el.clientWidth;
  const h = el.clientHeight;
  if (!w || !h) return false;
  const nextDpr = Math.min(3, Math.max(1, window.devicePixelRatio || 1));
  if (w !== cssWidth || h !== cssHeight || nextDpr !== dpr) {
    cssWidth = w;
    cssHeight = h;
    dpr = nextDpr;
    canvas.width = Math.max(1, Math.round(w * dpr));
    canvas.height = Math.max(1, Math.round(h * dpr));
  }
  return true;
}

function updateHoverReadout(start: number, end: number, padRight: number): void {
  if (
    props.variant === "sparkline" ||
    hoverClientX === undefined ||
    !alignedPoints.length ||
    !cssWidth
  ) {
    if (hover.value !== undefined) hover.value = undefined;
    return;
  }

  const plotW = Math.max(1, cssWidth - padRight);
  const clampedX = Math.max(0, Math.min(plotW, hoverClientX));
  const targetAt = start + (clampedX / plotW) * CHART_WINDOW_MS;

  let best: AlignedChartPoint | undefined;
  let bestDist = Number.POSITIVE_INFINITY;
  for (const point of alignedPoints) {
    if (point.at > end + 1) break;
    if (point.at < start - 1) continue;
    const dist = Math.abs(point.at - targetAt);
    if (dist < bestDist) {
      bestDist = dist;
      best = point;
    }
  }

  if (!best) {
    if (hover.value !== undefined) hover.value = undefined;
    return;
  }

  const x = ((best.at - start) / CHART_WINDOW_MS) * plotW;
  const prev = hover.value;
  if (
    !prev ||
    prev.at !== best.at ||
    Math.abs(prev.x - x) > 0.4 ||
    prev.primary !== best.primary ||
    prev.secondary !== best.secondary
  ) {
    hover.value = {
      at: best.at,
      x,
      primary: best.primary,
      secondary: best.secondary,
    };
  }
}

function drawSeriesCurve(
  ctx: CanvasRenderingContext2D,
  coords: ReadonlyArray<{ x: number; y: number }>,
  bottomY: number,
  color: string,
  lineWidth: number,
  areaOpacity: number,
  dashed: boolean,
): void {
  if (!coords.length) return;

  if (coords.length === 1) {
    const pt = coords[0]!;
    ctx.save();
    ctx.fillStyle = color;
    ctx.beginPath();
    ctx.arc(pt.x, pt.y, props.variant === "sparkline" ? 1.8 : 3, 0, Math.PI * 2);
    ctx.fill();
    ctx.restore();
    return;
  }

  const segments = computeMonotoneCubicSegments(coords);
  const first = coords[0]!;
  const last = coords[coords.length - 1]!;

  // Translucent area fill using semantic token + globalAlpha (zero hardcoded rgba).
  ctx.save();
  ctx.beginPath();
  ctx.moveTo(first.x, first.y);
  for (const seg of segments) {
    ctx.bezierCurveTo(seg.cp1x, seg.cp1y, seg.cp2x, seg.cp2y, seg.x1, seg.y1);
  }
  ctx.lineTo(last.x, bottomY);
  ctx.lineTo(first.x, bottomY);
  ctx.closePath();
  ctx.globalAlpha = areaOpacity;
  ctx.fillStyle = color;
  ctx.fill();
  ctx.restore();

  // Crisp smooth stroke.
  ctx.save();
  ctx.beginPath();
  ctx.moveTo(first.x, first.y);
  for (const seg of segments) {
    ctx.bezierCurveTo(seg.cp1x, seg.cp1y, seg.cp2x, seg.cp2y, seg.x1, seg.y1);
  }
  ctx.strokeStyle = color;
  ctx.lineWidth = lineWidth;
  ctx.lineJoin = "round";
  ctx.lineCap = "round";
  if (dashed) ctx.setLineDash([5, 3]);
  ctx.stroke();
  ctx.restore();
}

function paintCanvas(): void {
  const canvas = canvasRef.value;
  if (!canvas || !syncCanvasSize()) return;
  const ctx = canvas.getContext("2d");
  if (!ctx) return;

  const theme = getSharedChartTheme();
  const isSparkline = props.variant === "sparkline";
  const isMini = props.variant === "mini";
  const padY = isSparkline ? 2 : 3;
  const padRight = isSparkline ? 2 : 0;
  const plotW = Math.max(1, cssWidth - padRight);
  const plotH = Math.max(1, cssHeight - padY * 2);
  const bottomY = cssHeight - padY;

  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  ctx.clearRect(0, 0, cssWidth, cssHeight);

  // Fixed background gridlines (anchored in viewport, never jittering).
  if (!isSparkline) {
    const hDivs = isMini ? 2 : 4;
    const vDivs = isMini ? 4 : 6;
    ctx.save();
    ctx.strokeStyle = theme.border;
    ctx.lineWidth = 1;
    ctx.beginPath();
    for (let row = 1; row < hDivs; row += 1) {
      const y = Math.round((row / hDivs) * cssHeight) + 0.5;
      ctx.moveTo(0, y);
      ctx.lineTo(cssWidth, y);
    }
    for (let col = 1; col < vDivs; col += 1) {
      const x = Math.round((col / vDivs) * cssWidth) + 0.5;
      ctx.moveTo(x, 0);
      ctx.lineTo(x, cssHeight);
    }
    ctx.stroke();
    ctx.restore();
  }

  const end = playhead.displayEnd;
  const start = end - CHART_WINDOW_MS;
  const ceiling = Math.max(1, playhead.displayCeiling);
  const clampToCeiling = !props.dynamicCeiling && props.maxValue !== undefined;

  if (props.showCeilingLabel) {
    const nextLabel = formatChartValue(ceiling);
    if (nextLabel !== ceilingLabelText.value) {
      ceilingLabelText.value = nextLabel;
    }
  }

  if (!alignedPoints.length || end <= 0) {
    if (hover.value !== undefined) hover.value = undefined;
    return;
  }

  const startIdx = windowStartIndex(alignedPoints, start);
  const slice = alignedPoints.slice(startIdx);
  if (!slice.length) return;

  const toX = (at: number) => ((at - start) / CHART_WINDOW_MS) * plotW;
  const toY = (raw: number) => {
    const val = clampToCeiling ? Math.max(0, Math.min(ceiling, raw)) : Math.max(0, raw);
    const ratio = Math.max(0, Math.min(1, val / ceiling));
    return padY + (1 - ratio) * plotH;
  };

  ctx.save();
  ctx.beginPath();
  ctx.rect(0, 0, cssWidth, cssHeight);
  ctx.clip();

  if (props.secondarySeries) {
    const secondaryCoords = slice.map((p) => ({ x: toX(p.at), y: toY(p.secondary ?? 0) }));
    drawSeriesCurve(
      ctx,
      secondaryCoords,
      bottomY,
      resolveToneColor(theme, props.secondaryTone),
      isSparkline ? 1.25 : 1.75,
      0.08,
      true,
    );
  }

  const primaryCoords = slice.map((p) => ({ x: toX(p.at), y: toY(p.primary) }));
  const primaryColor = resolveToneColor(theme, props.tone);
  drawSeriesCurve(
    ctx,
    primaryCoords,
    bottomY,
    primaryColor,
    isSparkline ? 1.5 : 2,
    isSparkline ? 0.14 : 0.16,
    false,
  );

  updateHoverReadout(start, end, padRight);

  if (hover.value && !isSparkline) {
    const hx = Math.round(hover.value.x) + 0.5;
    ctx.save();
    ctx.strokeStyle = theme.border;
    ctx.lineWidth = 1;
    ctx.beginPath();
    ctx.moveTo(hx, 0);
    ctx.lineTo(hx, cssHeight);
    ctx.stroke();

    const drawDot = (val: number, color: string) => {
      const hy = toY(val);
      ctx.fillStyle = theme.surface;
      ctx.beginPath();
      ctx.arc(hover.value!.x, hy, 4, 0, Math.PI * 2);
      ctx.fill();
      ctx.fillStyle = color;
      ctx.beginPath();
      ctx.arc(hover.value!.x, hy, 2.75, 0, Math.PI * 2);
      ctx.fill();
    };

    if (props.secondarySeries && hover.value.secondary !== undefined) {
      drawDot(hover.value.secondary, resolveToneColor(theme, props.secondaryTone));
    }
    drawDot(hover.value.primary, primaryColor);
    ctx.restore();
  }

  ctx.restore();
}

function onAnimationFrame(nowPerf: number): boolean {
  const dt = lastFramePerf > 0 ? nowPerf - lastFramePerf : 16.67;
  lastFramePerf = nowPerf;
  const visibleStart = playhead.displayEnd - CHART_WINDOW_MS;
  const targetCeiling = computeTargetCeiling(visibleStart);
  const keepGoing = advancePlayhead(
    playhead,
    dt,
    targetCeiling,
    props.dynamicCeiling,
    isReducedMotionPreferred(),
  );
  paintCanvas();
  if (!keepGoing) {
    lastFramePerf = 0;
  }
  return keepGoing;
}

function syncFromProps(snap: boolean): void {
  const baseInterval = Math.max(
    250,
    Math.round(
      props.sampleIntervalMs && Number.isFinite(props.sampleIntervalMs)
        ? props.sampleIntervalMs
        : DEFAULT_SAMPLE_INTERVAL_MS,
    ),
  );
  alignedPoints = alignSeriesPoints(props.times, props.series, props.secondarySeries, baseInterval);
  const intervalMs = resolveIntervalMs();
  const latestAt = alignedPoints.at(-1)?.at ?? 0;
  const nowPerf = typeof performance !== "undefined" ? performance.now() : 0;
  const forceSnap = snap || isReducedMotionPreferred() || document.hidden;

  ingestPlayheadSample(playhead, latestAt, nowPerf, intervalMs, forceSnap);

  const targetCeiling = computeTargetCeiling(playhead.displayEnd - CHART_WINDOW_MS);
  if (forceSnap || !props.dynamicCeiling) {
    playhead.displayCeiling = targetCeiling;
  }

  if (document.hidden) {
    unscheduleChartAnimation(onAnimationFrame);
    lastFramePerf = 0;
    return;
  }

  paintCanvas();

  const needsAnimation =
    !isReducedMotionPreferred() &&
    (playhead.latestSampleAt - playhead.displayEnd > 0.5 ||
      (props.dynamicCeiling &&
        Math.abs(targetCeiling - playhead.displayCeiling) > Math.max(1, targetCeiling * 0.002)));

  if (needsAnimation) {
    if (lastFramePerf === 0) lastFramePerf = nowPerf;
    scheduleChartAnimation(onAnimationFrame);
  } else {
    unscheduleChartAnimation(onAnimationFrame);
    lastFramePerf = 0;
  }
}

function handlePointerMove(event: PointerEvent): void {
  if (props.variant === "sparkline" || !host.value) return;
  const rect = host.value.getBoundingClientRect();
  hoverClientX = event.clientX - rect.left;
  paintCanvas();
}

function handlePointerLeave(): void {
  hoverClientX = undefined;
  hover.value = undefined;
  paintCanvas();
}

watch(
  [
    () => props.series,
    () => props.series.length,
    () => props.series.at(-1),
    () => props.secondarySeries,
    () => props.secondarySeries?.length,
    () => props.secondarySeries?.at(-1),
    () => props.times,
    () => props.times?.length,
    () => props.times?.at(-1),
  ],
  () => syncFromProps(false),
  { flush: "post" },
);

watch(
  [
    () => props.seriesKey,
    () => props.variant,
    () => props.tone,
    () => props.secondaryTone,
    () => props.maxValue,
    () => props.dynamicCeiling,
    () => props.minCeiling,
    () => props.sampleIntervalMs,
    desktopLocale,
  ],
  ([nextKey, nextVariant], [prevKey, prevVariant]) => {
    const mustReset = nextKey !== prevKey || nextVariant !== prevVariant;
    if (mustReset) {
      playhead.latestSampleAt = 0;
      playhead.displayEnd = 0;
      playhead.lastArrivalPerf = 0;
      hover.value = undefined;
      hoverClientX = undefined;
    }
    syncFromProps(mustReset);
  },
  { flush: "post" },
);

onMounted(() => {
  if (!host.value) return;
  stopThemeWatch = subscribeChartThemeOrVisibility(() => {
    lastFramePerf = 0;
    syncFromProps(true);
  });
  resizeObserver = new ResizeObserver(() => {
    if (syncCanvasSize()) {
      paintCanvas();
    }
  });
  resizeObserver.observe(host.value);
  syncFromProps(true);
});

onBeforeUnmount(() => {
  unscheduleChartAnimation(onAnimationFrame);
  stopThemeWatch?.();
  resizeObserver?.disconnect();
});
</script>

<template>
  <div class="hm-chart-shell" :data-variant="variant">
    <div v-if="topLeftLabel || resolvedTopRightLabel" class="hm-chart-caption hm-num">
      <span>{{ topLeftLabel }}</span>
      <span>{{ resolvedTopRightLabel }}</span>
    </div>

    <div
      ref="host"
      class="hm-chart-frame"
      :data-tone="tone"
      @pointermove="handlePointerMove"
      @pointerleave="handlePointerLeave"
    >
      <canvas ref="canvasRef" class="hm-chart-plot" role="img" :aria-label="resolvedAriaLabel" />
      <div
        v-if="hover && variant !== 'sparkline'"
        class="hm-chart-tooltip hm-num"
        :style="tooltipStyle"
      >
        <div class="hm-chart-tooltip-time">
          {{ formatRelativeTime(playhead.displayEnd - hover.at) }}
        </div>
        <div class="hm-chart-tooltip-row">
          <span class="hm-chart-tooltip-dot" :data-tone="tone" aria-hidden="true" />
          <span v-if="primaryName" class="hm-chart-tooltip-name">{{ primaryName }}</span>
          <strong>{{ formatChartValue(hover.primary) }}</strong>
        </div>
        <div v-if="secondarySeries && hover.secondary !== undefined" class="hm-chart-tooltip-row">
          <span class="hm-chart-tooltip-dot" :data-tone="secondaryTone" aria-hidden="true" />
          <span v-if="secondaryName" class="hm-chart-tooltip-name">{{ secondaryName }}</span>
          <strong>{{ formatChartValue(hover.secondary) }}</strong>
        </div>
      </div>
    </div>

    <div v-if="showTimeAxis" class="hm-chart-axis hm-num">
      <span>{{ t("chartAxis60s") }}</span>
      <span>0</span>
    </div>
  </div>
</template>
