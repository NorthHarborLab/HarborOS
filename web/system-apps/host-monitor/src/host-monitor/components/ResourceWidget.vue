<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, shallowRef } from "vue";
import type { MonitorSummary, MonitorFrame } from "@mistyberry/desktop-sdk";
import { Network, Cpu, MemoryStick, HardDrive } from "lucide-vue-next";
import { filterNetworks, useVirtualNetworks } from "../networks";
import {
  computeTotalNetworkRates,
  formatByteRate,
  formatBytes,
  formatFrequencyMhz,
  formatPercent,
} from "../helpers";
import type { HostDesktopClient } from "../definitions/types";
import SvgTrendChart from "./SvgTrendChart.vue";
import { TELEMETRY_HISTORY_CAPACITY } from "../definitions/constants";
const props = defineProps<{ client: HostDesktopClient; detail: boolean }>();
const sample = shallowRef<MonitorSummary>();
const showVirtual = useVirtualNetworks(props.client);
const networks = computed(() => filterNetworks(sample.value?.networks ?? [], showVirtual.value));
const rates = computed(() => computeTotalNetworkRates(networks.value));
const state = ref("等待资源数据…");
const times: number[] = [];
const history = ref({ cpu: [] as number[], memory: [] as number[], disk: [] as number[] });
let disposed = false;
let stop: (() => void) | undefined;
function receive(frame: MonitorFrame) {
  if (frame.kind === "status") {
    state.value = {
      paused: "已暂停",
      disconnected: "连接中断，正在重连",
      unavailable: "监控暂不可用",
      forbidden: "无访问权限",
    }[frame.state];
    if (frame.state === "forbidden") {
      sample.value = undefined;
      times.length = 0;
      history.value = { cpu: [], memory: [], disk: [] };
    }
    return;
  }
  state.value = "";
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
      extra:
        formatFrequencyMhz(cpu.currentMhz) +
        " · " +
        cpu.logicalProcessors +
        " 线程 · 负载 " +
        cpu.loadAvg1m,
      max: 100,
    },
    {
      key: "memory",
      name: "内存",
      icon: MemoryStick,
      tone: "success",
      value: formatPercent(memory.utilizationPercent),
      extra: formatBytes(memory.usedBytes) + " / " + formatBytes(memory.totalBytes),
      max: 100,
    },
    {
      key: "disk",
      name: "磁盘",
      icon: HardDrive,
      tone: "warning",
      value: disks.length ? formatByteRate(history.value.disk.at(-1)) : "—",
      extra: disks.length
        ? "读取 " +
          formatByteRate(disks.reduce((n, d) => n + d.readBytesPerSec, 0)) +
          " · 写入 " +
          formatByteRate(disks.reduce((n, d) => n + d.writeBytesPerSec, 0))
        : "未发现物理磁盘",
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
    state.value = "监控订阅不可用";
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
        :aria-label="'查看' + metric.name + '性能'"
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
          :aria-label="metric.name + '趋势'"
        />
        <small>{{ metric.extra }}</small>
      </button>
      <button class="network" aria-label="查看网络性能" @click="open('network')">
        <span class="reading"><Network :size="16" />网络</span>
        <span class="speeds" v-if="networks.length">
          <strong aria-label="上传">↑ {{ formatByteRate(rates.txBytesPerSec) }}</strong>
          <strong aria-label="下载">↓ {{ formatByteRate(rates.rxBytesPerSec) }}</strong>
        </span>
        <span v-else class="hm-muted">暂无网卡</span>
      </button>
    </section>
    <section v-if="detail && sample" class="breakdown">
      <p>
        可用内存 {{ formatBytes(sample.memory.availableBytes) }} · 缓存
        {{ formatBytes(sample.memory.cachedBytes) }}
      </p>
      <article v-for="net in networks" :key="net.name">
        <strong>{{ net.name }}</strong>
        <span>{{ net.isUp ? "已启用" : "未激活" }}</span>
        <p>
          上传 {{ formatByteRate(net.txBytesPerSec) }} · 下载
          {{ formatByteRate(net.rxBytesPerSec) }}
        </p>
      </article>
      <article v-for="disk in sample.disks" :key="disk.name">
        <strong>{{ disk.name }} · {{ formatBytes(disk.sizeBytes) }}</strong>
        <span>活动 {{ formatPercent(disk.activePercent) }}</span>
        <p>
          读 {{ formatByteRate(disk.readBytesPerSec) }} · 写
          {{ formatByteRate(disk.writeBytesPerSec) }}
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
