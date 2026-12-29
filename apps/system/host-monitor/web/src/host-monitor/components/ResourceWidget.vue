<script setup lang="ts">
import type { MonitorFrame, MonitorSummary } from "@harbor/desktop-sdk";
import { Cpu, HardDrive, MemoryStick, Network } from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, ref, shallowRef } from "vue";
import { TELEMETRY_HISTORY_CAPACITY } from "../definitions/constants";
import type { HostDesktopClient } from "../definitions/types";
import {
  computeTotalNetworkRates,
  formatByteRate,
  formatBytes,
  formatFrequencyMhz,
  formatPercent,
} from "../helpers";
import { t } from "../i18n";
import { filterNetworks, useVirtualNetworks } from "../networks";
import SvgTrendChart from "./SvgTrendChart.vue";

const props = defineProps<{ client: HostDesktopClient; detail: boolean }>();
const sample = shallowRef<MonitorSummary>();
const showVirtual = useVirtualNetworks(props.client);
const networks = computed(() => filterNetworks(sample.value?.networks ?? [], showVirtual.value));
const rates = computed(() => computeTotalNetworkRates(networks.value));
const stateKey = ref<
  | "widgetWaiting"
  | "widgetPaused"
  | "widgetDisconnected"
  | "widgetUnavailable"
  | "widgetForbidden"
  | "widgetSubscribeUnavailable"
  | ""
>("widgetWaiting");
const state = computed(() => (stateKey.value ? t(stateKey.value) : ""));
const times: number[] = [];
const history = ref({ cpu: [] as number[], memory: [] as number[], disk: [] as number[] });
let disposed = false;
let stop: (() => void) | undefined;

function receive(frame: MonitorFrame) {
  if (frame.kind === "status") {
    stateKey.value = {
      paused: "widgetPaused",
      disconnected: "widgetDisconnected",
      unavailable: "widgetUnavailable",
      forbidden: "widgetForbidden",
    }[frame.state] as typeof stateKey.value;
    if (frame.state === "forbidden") {
      sample.value = undefined;
      times.length = 0;
      history.value = { cpu: [], memory: [], disk: [] };
    }
    return;
  }
  stateKey.value = "";
  const value = frame.sample;
  if (value.sampledAtUtc === sample.value?.sampledAtUtc) return;
  sample.value = value;
  const io = value.disks.reduce(
    (total, disk) => total + disk.readBytesPerSec + disk.writeBytesPerSec,
    0,
  );
  history.value.cpu.push(value.cpu.utilizationPercent);
  history.value.memory.push(value.memory.utilizationPercent);
  history.value.disk.push(io);
  const sampledAt = Date.parse(value.sampledAtUtc);
  times.push(sampledAt);
  while (
    times.length > TELEMETRY_HISTORY_CAPACITY ||
    (times.length > 1 && sampledAt - times[0]! > 60_000)
  ) {
    times.shift();
    for (const values of Object.values(history.value)) values.shift();
  }
}

const metrics = computed(() => {
  const value = sample.value;
  if (!value) return [];
  const { cpu, memory, disks } = value;
  return [
    {
      key: "cpu",
      name: "CPU",
      icon: Cpu,
      tone: "accent",
      value: formatPercent(cpu.utilizationPercent),
      extra: t("widgetCpuExtra", {
        freq: formatFrequencyMhz(cpu.currentMhz),
        cores: cpu.logicalProcessors,
        load: cpu.loadAvg1m,
      }),
      max: 100,
    },
    {
      key: "memory",
      name: t("memoryLabel"),
      icon: MemoryStick,
      tone: "success",
      value: formatPercent(memory.utilizationPercent),
      extra: `${formatBytes(memory.usedBytes)} / ${formatBytes(memory.totalBytes)}`,
      max: 100,
    },
    {
      key: "disk",
      name: t("diskLabel"),
      icon: HardDrive,
      tone: "warning",
      value: disks.length ? formatByteRate(history.value.disk.at(-1)) : "—",
      extra: disks.length
        ? t("widgetDiskExtra", {
            read: formatByteRate(disks.reduce((n, d) => n + d.readBytesPerSec, 0)),
            write: formatByteRate(disks.reduce((n, d) => n + d.writeBytesPerSec, 0)),
          })
        : t("widgetNoPhysicalDisk"),
      max: Math.max(1, ...history.value.disk),
    },
  ] as const;
});

async function open(metric: string) {
  await props.client.widgets.openApp({ metric });
  await props.client.widgets.closePopover();
}

function key(event: KeyboardEvent) {
  if (event.key === "Escape") void props.client.widgets.closePopover();
}

onMounted(async () => {
  window.addEventListener("keydown", key);
  try {
    const release = await props.client.hostMonitor.subscribe({ interval: 2000 }, receive);
    if (disposed) release();
    else stop = release;
  } catch {
    stateKey.value = "widgetSubscribeUnavailable";
  }
});

onBeforeUnmount(() => {
  disposed = true;
  stop?.();
  window.removeEventListener("keydown", key);
});
</script>
<template>
  <main class="resource-widget" :class="{ detail }">
    <div v-if="state" role="status">{{ state }}</div>
    <section v-if="sample" class="metrics">
      <button
        v-for="metric in metrics"
        :key="metric.key"
        type="button"
        :aria-label="t('widgetViewMetricAria', { name: metric.name })"
        @click="open(metric.key)"
      >
        <span class="reading"
          ><component :is="metric.icon" :size="16" />{{ metric.name
          }}<strong>{{ metric.value }}</strong></span
        >
        <SvgTrendChart
          variant="sparkline"
          :series="
            history[metric.key].length === 1
              ? [history[metric.key][0]!, history[metric.key][0]!]
              : history[metric.key]
          "
          :capacity="Math.max(2, history[metric.key].length)"
          :max-value="metric.max"
          :tone="metric.tone"
          :width="160"
          :height="40"
          :aria-label="t('widgetMetricTrendAria', { name: metric.name })"
        />
        <small>{{ metric.extra }}</small>
      </button>
      <button
        type="button"
        class="network"
        :aria-label="t('viewNetworkPerfAria')"
        @click="open('network')"
      >
        <span class="reading"><Network :size="16" />{{ t("networkLabel") }}</span>
        <span v-if="networks.length" class="speeds">
          <strong :aria-label="t('uploadAria')">↑ {{ formatByteRate(rates.txBytesPerSec) }}</strong>
          <strong :aria-label="t('downloadAria')"
            >↓ {{ formatByteRate(rates.rxBytesPerSec) }}</strong
          >
        </span>
        <span v-else class="hm-muted">{{ t("noNic") }}</span>
      </button>
    </section>
    <section v-if="detail && sample" class="breakdown">
      <p>
        {{
          t("widgetMemBreakdown", {
            avail: formatBytes(sample.memory.availableBytes),
            cached: formatBytes(sample.memory.cachedBytes),
          })
        }}
      </p>
      <article v-for="net in networks" :key="net.name">
        <strong>{{ net.name }}</strong>
        <span>{{ net.isUp ? t("enabledState") : t("inactiveState") }}</span>
        <p>
          {{
            t("widgetNetUpDown", {
              tx: formatByteRate(net.txBytesPerSec),
              rx: formatByteRate(net.rxBytesPerSec),
            })
          }}
        </p>
      </article>
      <article v-for="disk in sample.disks" :key="disk.name">
        <strong>{{ disk.name }} · {{ formatBytes(disk.sizeBytes) }}</strong>
        <span>{{ t("widgetDiskActive", { pct: formatPercent(disk.activePercent) }) }}</span>
        <p>
          {{
            t("widgetDiskRw", {
              read: formatByteRate(disk.readBytesPerSec),
              write: formatByteRate(disk.writeBytesPerSec),
            })
          }}
        </p>
        <p v-for="mount in disk.mounts" :key="mount.mountPoint">
          {{ mount.mountPoint }} · {{ formatBytes(mount.usedBytes) }} /
          {{ formatBytes(mount.totalBytes) }} · {{ formatPercent(mount.utilizationPercent) }}
        </p>
      </article>
    </section>
  </main>
</template>
<style scoped>
:global(html:has(.resource-widget)) {
  background: transparent;
}
.resource-widget {
  container-type: inline-size;
  display: flex;
  flex-direction: column;
  gap: 4px;
  height: 100%;
  padding: 2px 10px 12px;
  color: var(--text);
  font-size: 12px;
  font-variant-numeric: tabular-nums;
}
.metrics {
  display: grid;
  grid-template-rows: repeat(4, minmax(0, 1fr));
  flex: 1;
  gap: 4px;
  min-height: 0;
}
button {
  display: grid;
  align-items: center;
  grid-template-columns: 1.2fr 1fr;
  gap: 8px;
  text-align: left;
  padding: 3px 4px;
  border: none;
  border-radius: 6px;
  color: inherit;
  background: transparent;
  font: inherit;
  cursor: pointer;
}
button:hover {
  background: var(--control-hover);
}
button:active {
  background: var(--control-active);
}
.reading {
  display: flex;
  align-items: center;
  gap: 5px;
  white-space: nowrap;
}
.reading strong {
  margin-left: auto;
  font-weight: 600;
}
.reading svg {
  color: var(--accent);
  flex: none;
}
button:nth-child(2) svg {
  color: var(--success);
}
button:nth-child(3) svg {
  color: var(--warning);
}
small,
[role="status"],
.breakdown {
  color: var(--text-muted);
  font-size: 12px;
}
small {
  display: none;
}
:deep(.hm-chart-shell) {
  min-height: 0;
  min-width: 0;
}
:deep(.hm-chart-shell[data-variant="sparkline"] .hm-chart-frame) {
  background: transparent;
  border: 0;
}
.detail {
  overflow: auto;
}
.detail .metrics {
  flex: none;
  height: 270px;
}
.breakdown {
  padding: 0 8px;
  overflow-wrap: anywhere;
}
article {
  border-top: 1px solid var(--border);
  padding: 8px 0;
}
article strong {
  color: var(--text);
}
article span {
  float: right;
}
p {
  margin: 6px 0;
}
@container (max-width:225px) {
  button {
    grid-template-columns: 1fr;
    grid-template-rows: auto 1fr;
    gap: 2px;
    padding: 2px 4px;
  }
}
.network {
  grid-template-columns: auto 1fr;
  grid-template-rows: auto;
  padding-block: 0;
  gap: 4px;
}
.speeds {
  display: flex;
  justify-content: flex-end;
  gap: 6px;
  white-space: nowrap;
  font-weight: 600;
}
.speeds strong {
  font-weight: 600;
}
.speeds strong:last-child {
  color: var(--accent-text);
}
@container (max-width:275px) {
  .speeds {
    flex-direction: column;
    text-align: right;
    gap: 0;
    line-height: 15px;
  }
}
@container (min-width:330px) {
  button:not(.network) {
    grid-template-columns: 2fr 1fr;
    grid-template-rows: 1fr auto;
    gap: 3px 12px;
    padding: 4px 8px;
  }
  .reading {
    font-size: 14px;
  }
  small {
    display: block;
    grid-column: 1;
    grid-row: 2;
    white-space: nowrap;
    min-width: 0;
    text-overflow: ellipsis;
    overflow: hidden;
  }
  :deep(.hm-chart-shell) {
    grid-column: 2;
    grid-row: 1/3;
  }
}
</style>
