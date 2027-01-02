<script setup lang="ts">
import {
  createTranslator,
  desktopLocale,
  useDesktopTimeZone,
  type LadderRuntime,
  type LadderNode,
} from "@mistyberry/desktop-sdk";
import { BarChart, LineChart, PieChart } from "echarts/charts";
import { GridComponent, TooltipComponent } from "echarts/components";
import { init, use, type ECharts } from "echarts/core";
import { CanvasRenderer } from "echarts/renderers";
import { ArrowDown, ArrowUp } from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, ref, shallowRef, watch } from "vue";
import type { Application, Point, RouteRate } from "../definitions/types";
import { nodeSummary, healthText } from "../health";
import {
  activeOutbounds,
  BANDWIDTH_SLOT_COUNT,
  compactExitLabel,
  createAppBandwidthTracker,
  type BandwidthBoardView,
  type BandwidthSlot,
} from "../overview";
import { rateGap, rateLine, rateWindow, sampleInterval } from "../rateWindow";
import AppIcon from "./AppIcon.vue";
import RateInterval from "./RateInterval.vue";

use([BarChart, LineChart, PieChart, GridComponent, TooltipComponent, CanvasRenderer]);

type Counter = { download: number; upload: number };
type Traffic = {
  day: Counter;
  month: Counter;
  total: Counter;
  since: number;
  updated: number;
  zone: string;
};
const props = defineProps<{
  runtime: LadderRuntime & { traffic?: Traffic };
  points: Point[];
  rateNow?: number;
  routes: RouteRate[];
  apps?: Application[];
  minutes: number;
  nodes: LadderNode[];
  label: (id: string) => string;
}>();
const emit = defineEmits<{ minutes: [value: number] }>();
const t = createTranslator({
  applications: { "zh-CN": "应用带宽排行", "en-US": "Top apps by bandwidth" },
  applicationHint: {
    "zh-CN": "固定显示七个应用，按平滑上下行带宽排序；无实时流量时保留在榜并显示 0 B/s",
    "en-US": "Always shows seven apps by smoothed bandwidth; idle apps stay listed at 0 B/s",
  },
  idle: { "zh-CN": "暂无应用流量", "en-US": "No application traffic" },
  cumulative: { "zh-CN": "累计流量", "en-US": "Total traffic" },
  unnamed: { "zh-CN": "未识别进程", "en-US": "Unknown process" },
  health: { "zh-CN": "节点健康", "en-US": "Proxy health" },
  noNodes: { "zh-CN": "暂无节点", "en-US": "No proxies" },
  traffic: { "zh-CN": "网络速率", "en-US": "Network speed" },
  down: { "zh-CN": "下载", "en-US": "Download" },
  up: { "zh-CN": "上传", "en-US": "Upload" },
  session: { "zh-CN": "本次运行", "en-US": "This session" },
  day: { "zh-CN": "今日流量", "en-US": "Today" },
  month: { "zh-CN": "本月流量", "en-US": "This month" },
  total: { "zh-CN": "累计流量", "en-US": "All time" },
  zone: { "zh-CN": "统计时区", "en-US": "Accounting time zone" },
  since: { "zh-CN": "开始计量", "en-US": "Tracking since" },
  updated: { "zh-CN": "最后采样", "en-US": "Last sampled" },
  stale: { "zh-CN": "采样延迟", "en-US": "Delayed" },
  now: { "zh-CN": "现在", "en-US": "Now" },
  minutesAgo: { "zh-CN": " 分钟前", "en-US": " min ago" },
  elapsed: { "zh-CN": "{m}分{s}秒前", "en-US": "{m}m {s}s ago" },
  seconds: { "zh-CN": " 秒前", "en-US": "s ago" },
  active: { "zh-CN": "各出口活动连接", "en-US": "Active by exit" },
  noData: { "zh-CN": "暂无活动连接", "en-US": "No active connections" },
  unknown: { "zh-CN": "未知出口", "en-US": "Unknown" },
  more: { "zh-CN": "其他", "en-US": "Others" },
  DIRECT: { "zh-CN": "直连", "en-US": "Direct" },
  REJECT: { "zh-CN": "拒绝连接", "en-US": "Blocked" },
});
const number = computed(
  () => new Intl.NumberFormat(desktopLocale.value, { maximumFractionDigits: 1 }),
);
function bytes(value: number) {
  const units = ["B", "KB", "MB", "GB", "TB"];
  const index = Math.min(units.length - 1, Math.floor(Math.log2(Math.max(1, value)) / 10));
  return number.value.format(value / 1024 ** index) + " " + units[index];
}
function rate(value: number) {
  return bytes(value) + "/s";
}
function ago(value: number) {
  const seconds = Math.round(Math.abs(value) / 1000);
  if (!seconds) return t("now");
  if (seconds % 60 === 0) return number.value.format(seconds / 60) + t("minutesAgo");
  if (seconds < 60) return seconds + t("seconds");
  return t("elapsed")
    .replace("{m}", String(Math.floor(seconds / 60)))
    .replace("{s}", String(seconds % 60));
}
function exitName(id: string | null): string {
  if (id === null) return t("more");
  if (!id) return t("unknown");
  if (id === "DIRECT" || id === "REJECT") return t(id);
  return props.label(id);
}
const rows = computed(() =>
  activeOutbounds(props.runtime.connections).map(({ id, value }) => ({
    name: exitName(id),
    value,
  })),
);
const tracker = createAppBandwidthTracker(BANDWIDTH_SLOT_COUNT);
const fallbackCandidates = computed(() =>
  props.runtime.apps.map((app) => ({
    ...app,
    binding: "",
    count: 0,
    total: 0,
  })),
);
const bandwidthView = shallowRef<BandwidthBoardView>(
  tracker.update(
    props.routes,
    props.apps ?? fallbackCandidates.value,
    props.runtime.running,
    t("unnamed"),
  ),
);
function refreshBandwidthBoard(advance = true) {
  bandwidthView.value = tracker.update(
    props.routes,
    props.apps ?? fallbackCandidates.value,
    props.runtime.running,
    t("unnamed"),
    advance,
  );
}
const speeds = computed(() => bandwidthView.value.rows);
const bandwidthCeiling = computed(() => Math.max(1, bandwidthView.value.ceiling));
function barScale(value: number) {
  if (value <= 0) return "scaleX(0)";
  return `scaleX(${Math.min(1, value / bandwidthCeiling.value).toFixed(4)})`;
}
function bandwidthTitle(row: BandwidthSlot) {
  if (row.placeholder) return "";
  const lines = [
    row.path ? `${row.name} (${row.path})` : row.name,
    `${t("down")}: ${rate(row.down)} · ${t("up")}: ${rate(row.up)}`,
    `${t("cumulative")}: ${bytes(row.totalBytes)}`,
  ];
  return lines.join("\n");
}
const healthRows = computed(() => {
  const { available, offline, pending } = nodeSummary({
    nodes: props.nodes,
    runtime: props.runtime,
  });
  return [
    { name: healthText("available"), value: available, color: "--success" },
    { name: healthText("offline"), value: offline, color: "--danger" },
    {
      name: healthText(props.runtime.running ? "pending" : "stopped"),
      value: pending,
      color: "--text-muted",
    },
  ];
});
const nodesTotal = computed(() => healthRows.value.reduce((sum, row) => sum + row.value, 0));
const periods = ["day", "month", "total"] as const;
const totals = computed(() => props.runtime.traffic);
const { resolvedTimeZone } = useDesktopTimeZone();
const clock = computed(
  () =>
    new Intl.DateTimeFormat(desktopLocale.value, {
      timeZone: resolvedTimeZone.value,
      dateStyle: "medium",
      timeStyle: "short",
    }),
);
const metricsTitle = computed(() => {
  const data = totals.value;
  return data
    ? [
        t("zone") + " · " + data.zone,
        t("since") + " · " + clock.value.format(data.since),
        t("updated") + " · " + clock.value.format(data.updated),
      ].join("\n")
    : "";
});
const stale = computed(
  () =>
    props.runtime.running &&
    totals.value &&
    (props.rateNow ?? Date.now()) - totals.value.updated > 15000,
);
function currentRate(direction: "down" | "up") {
  const point = props.points.at(-1);
  if (
    props.rateNow !== undefined &&
    (!props.runtime.running || !point || props.rateNow - point.at > rateGap)
  )
    return "—";
  return rate(point?.[direction] ?? 0);
}
const directions = ["down", "up"] as const;
const speedHost = ref<HTMLElement>();
const exitHost = ref<HTMLElement>();
const healthHost = ref<HTMLElement>();
let health: ECharts | undefined;
let speed: ECharts | undefined;
let exits: ECharts | undefined;
let resize: ResizeObserver | undefined;
let theme: MutationObserver | undefined;
let motion: MediaQueryList | undefined;

let previous: { end: number; ceiling: number } | undefined;
function curves(view: ReturnType<typeof rateWindow>) {
  return directions.map((direction) => ({
    id: direction,
    type: "line" as const,
    name: t(direction),
    data: rateLine(view, direction),
    connectNulls: false,
    clip: true,
    emphasis: { disabled: true },
    showSymbol: props.points.length === 1,
    symbol: "circle",
    symbolSize: 5,
    smooth: 0.16,
    smoothMonotone: "x" as const,
    areaStyle: { opacity: direction === "down" ? 0.12 : 0.04 },
    lineStyle: { width: 2, type: direction === "up" ? ("dashed" as const) : ("solid" as const) },
  }));
}

function drawSpeed(reset = false) {
  if (!speed || !speedHost.value || document.hidden) return;
  const { token, textStyle, tooltip } = chartTheme(speedHost.value);
  const splitLine = { lineStyle: { color: token("--border") } };
  const width = speed.getWidth();
  const view = rateWindow(
    props.points,
    props.minutes,
    width - 96,
    reset ? undefined : previous,
    props.rateNow,
  );
  previous = props.points.length ? { end: view.end, ceiling: view.ceiling } : undefined;
  const span = view.end - view.start;
  const divisions =
    width < 395 ? 2 : props.minutes % 5 === 0 && width >= 470 ? 5 : props.minutes % 3 === 0 ? 3 : 4;
  // 采样轴使用绝对时间，旧点沿原轨迹滚动，新点从右侧进入。独立的刻度轴固定在屏幕上。
  speed.setOption(
    {
      animation: view.animate && !motion?.matches,
      animationDuration: 0,
      animationDurationUpdate: sampleInterval,
      animationEasingUpdate: "linear",
      animationThreshold: 3200,
      textStyle,
      color: [token("--accent"), token("--upload")],
      tooltip: {
        ...tooltip,
        trigger: "axis",
        axisPointer: {
          animation: false,
          label: { formatter: ({ value }: { value: number }) => ago(view.end - value) },
        },
        valueFormatter: (value: number | null) =>
          value == null || !Number.isFinite(value) ? "—" : rate(value),
      },
      grid: {
        left: 88,
        right: 19,
        top: 10,
        bottom: 23,
        outerBoundsMode: "none",
      },
      xAxis: [
        { type: "value", show: false, min: view.start, max: view.end, splitLine: { show: false } },
        {
          type: "value",
          min: -span,
          max: 0,
          position: "bottom",
          interval: span / divisions,
          axisPointer: { show: false },
          axisTick: { show: false },
          axisLine: { show: false },
          splitLine,
          axisLabel: { formatter: ago, color: token("--text-muted"), hideOverlap: true },
        },
      ],
      yAxis: {
        type: "value",
        min: 0,
        max: view.ceiling,
        interval: view.ceiling / 3,
        axisTick: { show: false },
        axisLine: { show: false },
        splitLine,
        axisLabel: { formatter: rate, color: token("--text-muted"), hideOverlap: true },
      },
      series: curves(view),
    },
    { lazyUpdate: !reset },
  );
}

function chartTheme(element: HTMLElement) {
  const styles = getComputedStyle(element);
  const token = (name: string) => styles.getPropertyValue(name).trim();
  const textStyle = { fontFamily: styles.fontFamily, fontSize: 12, color: token("--text") };
  const tooltip = {
    confine: true,
    renderMode: "richText" as const,
    backgroundColor: token("--surface-elevated"),
    borderColor: token("--border-strong"),
    textStyle,
    transitionDuration: 0,
  };
  return { token, textStyle, tooltip };
}

function render() {
  if (!speed || !exits || !speedHost.value || document.hidden) return;
  drawSpeed(true);
  renderExits();
  renderHealth();
}

function renderExits() {
  if (!exits || !exitHost.value || document.hidden) return;
  const { token, textStyle, tooltip } = chartTheme(exitHost.value);
  const names = rows.value.map((row) => row.name);
  const wrap = Math.max(8, Math.floor((exits.getWidth() - 32) / 13));
  exits.setOption({
    animation: !motion?.matches,
    animationDuration: 0,
    animationDurationUpdate: 220,
    animationEasingUpdate: "cubicOut",
    textStyle,
    tooltip: {
      ...tooltip,
      trigger: "item",
      formatter: ({ name, value }: { name: string; value: number }) => {
        const lines = Array.from(name).map((char, i) => (i && i % wrap === 0 ? "\n" + char : char));
        const share = new Intl.NumberFormat(desktopLocale.value, {
          style: "percent",
          maximumFractionDigits: 1,
        }).format(value / props.runtime.connections.length);
        return lines.join("") + "\n" + number.value.format(value) + " · " + share;
      },
    },
    grid: { left: 0, right: 40, top: 4, bottom: 0, outerBoundsMode: "same" },
    xAxis: { type: "value", show: false },
    yAxis: {
      inverse: true,
      type: "category",
      data: names,
      axisTick: { show: false },
      axisLine: { show: false },
      axisLabel: {
        color: token("--text"),
        interval: 0,
        formatter: (name: string) => compactExitLabel(name, names),
        width: Math.floor(exits.getWidth() * 0.43),
        overflow: "truncate",
      },
    },
    series: [
      {
        type: "bar",
        data: rows.value,
        barMaxWidth: 12,
        showBackground: true,
        backgroundStyle: { color: token("--surface-subtle"), borderRadius: 3 },
        itemStyle: { color: token("--accent"), borderRadius: 3 },
        label: {
          show: true,
          position: "right",
          color: token("--text-strong"),
          formatter: ({ value }: { value: number }) => number.value.format(value),
        },
      },
    ],
  });
}

function renderHealth() {
  if (!health || !healthHost.value || document.hidden) return;
  const { token, textStyle, tooltip } = chartTheme(healthHost.value);
  health.setOption({
    animation: !motion?.matches,
    animationDuration: 0,
    animationDurationUpdate: 220,
    textStyle,
    color: healthRows.value.map((row) => token(row.color)),
    tooltip: { ...tooltip, trigger: "item", formatter: "{b} · {c} ({d}%)" },
    series: [
      {
        type: "pie",
        radius: ["60%", "88%"],
        label: { show: false },
        labelLine: { show: false },
        stillShowZeroSum: false,
        data: healthRows.value.map(({ name, value }) => ({ name, value })),
        itemStyle: { borderWidth: 2, borderColor: token("--surface") },
      },
    ],
  });
}

watch([() => props.points, () => props.rateNow], () => drawSpeed(), { flush: "post" });
watch(
  [() => props.routes, () => props.runtime.running],
  () => refreshBandwidthBoard(true),
  { flush: "post" },
);
watch(
  () => props.apps,
  () => refreshBandwidthBoard(false),
  { flush: "post" },
);
watch(
  healthRows,
  (next, previous) => {
    if (next.some((row, i) => row.name !== previous[i]?.name || row.value !== previous[i]?.value))
      renderHealth();
  },
  { flush: "post" },
);

watch(
  rows,
  (next, prev) => {
    if (
      next.length !== prev.length ||
      next.some((row, i) => row.name !== prev[i]?.name || row.value !== prev[i]?.value)
    ) {
      renderExits();
    }
  },
  { flush: "post" },
);
watch(
  () => props.minutes,
  () => drawSpeed(true),
  { flush: "post" },
);
watch(
  desktopLocale,
  () => {
    refreshBandwidthBoard(false);
    render();
  },
  { flush: "post" },
);
onMounted(() => {
  if (!speedHost.value || !exitHost.value || !healthHost.value) return;
  motion = window.matchMedia("(prefers-reduced-motion: reduce)");
  motion.addEventListener("change", render);
  document.addEventListener("visibilitychange", render);
  resize = new ResizeObserver(() => {
    if (
      !speedHost.value?.clientWidth ||
      !exitHost.value?.clientWidth ||
      !healthHost.value?.clientWidth
    )
      return;
    health ??= init(healthHost.value);
    health.resize();
    speed ??= init(speedHost.value);
    exits ??= init(exitHost.value);
    speed.resize();
    exits.resize();
    render();
  });
  resize.observe(speedHost.value);
  resize.observe(exitHost.value);
  resize.observe(healthHost.value);
  theme = new MutationObserver(render);
  theme.observe(document.documentElement, { attributeFilter: ["data-theme", "style", "class"] });
});
onBeforeUnmount(() => {
  motion?.removeEventListener("change", render);
  document.removeEventListener("visibilitychange", render);
  resize?.disconnect();
  theme?.disconnect();
  speed?.dispose();
  exits?.dispose();
  health?.dispose();
});
</script>

<template>
  <div class="overview-charts" :class="{ metered: totals }">
    <div v-if="totals" class="usage panel" :title="metricsTitle">
      <div v-for="period in periods" :key="period" class="period">
        <header>
          <span>{{ t(period) }}</span>
          <small v-if="period === 'total' && stale" class="late">{{ t("stale") }}</small>
          <strong>{{ bytes(totals[period].download + totals[period].upload) }}</strong>
        </header>
        <div class="breakdown">
          <small
            ><ArrowDown :aria-label="t('down')" class="down" :size="14" />{{
              bytes(totals[period].download)
            }}</small
          >
          <small
            ><ArrowUp :aria-label="t('up')" class="up" :size="14" />{{
              bytes(totals[period].upload)
            }}</small
          >
        </div>
      </div>
    </div>
    <section class="panel">
      <header class="speed-heading">
        <h2>{{ t("traffic") }}</h2>
        <div v-for="key in directions" :key="key" class="metric">
          <component
            :is="key === 'down' ? ArrowDown : ArrowUp"
            :size="16"
            :class="key"
            aria-hidden="true"
          />
          <span>{{ t(key) }}</span>
          <strong>{{ currentRate(key) }}</strong>
          <small v-if="!totals"
            >{{ t("session") }}
            {{ bytes(key === "down" ? runtime.download : runtime.upload) }}</small
          >
        </div>
        <RateInterval :minutes="minutes" @change="emit('minutes', $event)" />
      </header>
      <div ref="speedHost" class="plot" role="img" :aria-label="t('traffic')" />
    </section>
    <section class="panel">
      <header>
        <h2>{{ t("active") }}</h2>
        <strong
          >{{ runtime.connections.length >= 1024 ? "≥ " : ""
          }}{{ number.format(runtime.connections.length) }}</strong
        >
      </header>
      <div
        class="plot"
        ref="exitHost"
        role="img"
        :aria-label="
          rows.map((row) => row.name + ' ' + number.format(row.value)).join(', ') || t('noData')
        "
      />
      <small v-if="!rows.length" class="empty">{{ t("noData") }}</small>
    </section>
    <section class="panel">
      <header>
        <h2 :title="t('applicationHint')">{{ t("applications") }}</h2>
        <div class="metric legend" v-for="direction in directions" :key="direction">
          <i :class="direction" />{{ t(direction) }}
        </div>
      </header>
      <div
        class="bandwidth-board"
        role="list"
        :aria-label="
          speeds
            .filter((row) => !row.placeholder)
            .map((row) => row.name + ' ' + rate(row.up + row.down))
            .join(', ') || t('idle')
        "
      >
        <div
          v-for="row in speeds"
          :key="row.slot"
          class="bandwidth-row"
          :class="{ placeholder: row.placeholder, idle: row.down + row.up === 0 }"
          role="listitem"
          :title="bandwidthTitle(row)"
        >
          <div class="bandwidth-app">
            <AppIcon v-if="!row.placeholder" :size="16" :name="row.icon || row.name" />
            <span class="bandwidth-name">{{ row.name }}</span>
          </div>
          <div class="bandwidth-track" aria-hidden="true">
            <i
              class="bar bandwidth-fill up-fill"
              :style="{ transform: barScale(row.down + row.up) }"
            />
            <i class="bar bandwidth-fill down-fill" :style="{ transform: barScale(row.down) }" />
          </div>
          <strong class="bandwidth-rate">{{
            row.placeholder ? "0 B/s" : rate(row.down + row.up)
          }}</strong>
        </div>
      </div>
    </section>
    <section class="panel">
      <header>
        <h2>{{ t("health") }}</h2>
        <strong>{{ nodesTotal }}</strong>
      </header>
      <div class="health-chart" :class="{ unavailable: !nodesTotal }">
        <div ref="healthHost" class="plot" aria-hidden="true" />
        <div class="health-legend">
          <div v-for="row in healthRows" :key="row.name">
            <i :style="{ color: 'var(' + row.color + ')' }" />
            {{ row.name }} <strong>{{ row.value }}</strong>
          </div>
        </div>
      </div>
      <small v-if="!nodesTotal" class="empty">{{ t("noNodes") }}</small>
    </section>
  </div>
</template>

<style scoped>
.overview-charts {
  display: grid;
  grid-template-columns: minmax(0, 1fr) max(260px, 34%);
  grid-template-rows: repeat(2, minmax(220px, 1fr));
  gap: 10px;
  min-height: 0;
  flex: 1;
  overflow: auto;
  font-variant-numeric: tabular-nums;
}
.panel {
  position: relative;
  container-type: inline-size;
  padding: 12px 14px;
}
.overview-charts.metered {
  grid-template-rows: auto repeat(2, minmax(220px, 1fr));
}
.usage.panel {
  display: grid;
  grid-column: 1 / -1;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  padding: 8px 0;
}
.period {
  padding-inline: 16px;
  font-size: 13px;
}
.period + .period {
  border-left: 1px solid var(--border);
}
.period header {
  flex-wrap: wrap;
  gap: 2px 8px;
  margin-bottom: 2px;
}
.period strong {
  font-size: 15px;
}
.breakdown,
.breakdown small {
  display: flex;
  align-items: center;
  gap: 4px;
  white-space: nowrap;
}
.breakdown {
  justify-content: space-between;
  flex-wrap: wrap;
}
.late {
  color: var(--warning);
}
@container (width < 760px) {
  .period {
    padding-inline: 8px;
  }
}
header,
.metric {
  display: flex;
  align-items: center;
  white-space: nowrap;
  gap: 6px;
}
header {
  justify-content: space-between;
  gap: 12px;
  margin-bottom: 6px;
}
.metric {
  font-size: 13px;
  flex-wrap: wrap;
  row-gap: 0;
}
.speed-heading .metric {
  display: grid;
  grid-template-columns: auto auto auto;
  gap: 4px;
}
.speed-heading .metric small {
  grid-column: 1/-1;
  margin: 0;
}
@container (width < 560px) {
  .speed-heading .metric small {
    display: none;
  }
}
@container (width < 530px) {
  .speed-heading {
    display: grid;
    grid-template-columns: 1fr 1fr;
    gap: 4px 8px;
  }
  .speed-heading :deep(.rate-interval) {
    grid-column: 2;
    grid-row: 1;
    justify-self: end;
  }
  .speed-heading .metric:nth-child(3) {
    justify-self: end;
  }
}
@container (width < 340px) {
  .speed-heading .metric {
    font-size: 12px;
    grid-template-columns: auto auto;
    justify-content: start;
  }
  .speed-heading .metric span {
    position: absolute;
    width: 1px;
    height: 1px;
    overflow: hidden;
    clip-path: inset(50%);
  }
}
.metric small {
  width: 100%;
  margin-left: 22px;
}
.down {
  color: var(--accent);
}
.up {
  color: var(--upload);
}
.plot {
  min-height: 0;
  flex: 1;
}
.bandwidth-board {
  display: grid;
  grid-template-rows: repeat(7, minmax(22px, 1fr));
  align-items: center;
  gap: 4px;
  min-height: 0;
  flex: 1;
  padding-top: 2px;
}
.bandwidth-row {
  display: grid;
  grid-template-columns: minmax(100px, 28%) minmax(0, 1fr) 82px;
  align-items: center;
  gap: 10px;
  min-width: 0;
}
.bandwidth-app {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
  font-size: 13px;
  color: var(--text);
}
.bandwidth-row.placeholder .bandwidth-app {
  color: var(--text-subtle);
}
.bandwidth-name {
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.bandwidth-track {
  position: relative;
  height: 12px;
  border-radius: 3px;
  overflow: hidden;
  background: var(--surface-subtle);
}
.bandwidth-fill {
  position: absolute;
  inset: 0;
  transform-origin: left center;
  transition: transform 220ms var(--motion-ease-standard, cubic-bezier(0.2, 0, 0, 1));
  will-change: transform;
}
.up-fill {
  background: var(--upload);
}
.down-fill {
  background: var(--accent);
}
.bandwidth-rate {
  text-align: right;
  font-size: 12px;
  font-weight: 600;
  color: var(--text-strong);
  white-space: nowrap;
  font-variant-numeric: tabular-nums;
}
.bandwidth-row.idle .bandwidth-rate {
  font-weight: 400;
  color: var(--text-muted);
}
@media (prefers-reduced-motion: reduce) {
  .bandwidth-fill {
    transition: none;
  }
}
.empty {
  position: absolute;
  top: 54%;
  align-self: center;
}
@container (width < 450px) {
  header {
    flex-wrap: wrap;
    gap: 4px 8px;
  }
}
@container (width < 270px) {
  h2 {
    font-size: 14px;
  }
}
.legend:first-of-type {
  margin-left: auto;
}
.legend i,
.health-legend i {
  display: inline-block;
  width: 10px;
  height: 10px;
  border-radius: 3px;
  background: currentColor;
}
.health-chart {
  display: grid;
  flex: 1;
  min-height: 0;
  grid-template-columns: minmax(0, 1fr) auto;
  gap: 8px;
}
.health-chart.unavailable {
  visibility: hidden;
}
.health-legend {
  display: grid;
  align-content: center;
  gap: 14px;
  font-size: 13px;
}
.health-legend > div {
  display: flex;
  align-items: center;
  gap: 6px;
}
.health-legend strong {
  margin-left: auto;
  padding-left: 8px;
}
@media (max-width: 760px) {
  .overview-charts,
  .overview-charts.metered {
    grid-template-columns: minmax(0, 1fr);
    grid-template-rows: none;
    grid-auto-rows: 230px;
  }
  .overview-charts.metered {
    grid-template-rows: auto;
  }
}
</style>
