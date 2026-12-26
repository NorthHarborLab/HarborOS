<script setup lang="ts">
import { Cpu, HardDrive, MemoryStick, Network, Thermometer, Gpu } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import type {
  CpuChartMode,
  HostDiskMetrics,
  HostMonitorSnapshot,
  HostNetworkMetrics,
  PerformanceSelection,
  PerformanceTargetKind,
} from "../definitions/types";
import {
  buildMemoryCompositionSegments,
  formatByteRate,
  formatBytes,
  formatFrequencyMhz,
  formatInteger,
  formatIops,
  formatLinkSpeedMbps,
  formatPercent,
  formatTemperature,
  formatUptimeDhms,
} from "../helpers";
import { computeNiceRateCeiling, type TelemetryHistoryState } from "../telemetry";
import SensorPanel from "./SensorPanel.vue";
import SvgTrendChart from "./SvgTrendChart.vue";

const props = defineProps<{
  snapshot?: HostMonitorSnapshot;
  telemetry: TelemetryHistoryState;
  networks: HostNetworkMetrics[];
  requestedTarget?: PerformanceTargetKind;
}>();

const showVirtual = defineModel<boolean>("showVirtual", { required: true });
const temperatures = computed(() => props.snapshot?.sensors?.temperatures ?? []);
const gpus = computed(() => props.snapshot?.sensors?.gpus ?? []);
const hottest = computed(() =>
  temperatures.value.reduce<(typeof temperatures.value)[number] | undefined>(
    (max, sensor) => (!max || sensor.celsius > max.celsius ? sensor : max),
    undefined,
  ),
);
const firstGpu = computed(() => gpus.value[0]);

const selection = ref<PerformanceSelection>({ kind: "cpu" });
const cpuChartMode = ref<CpuChartMode>("overall");

const orderedNetworks = computed<HostNetworkMetrics[]>(() => {
  const list = props.networks;
  return [...list].sort((a, b) => {
    const aScore = (a.isUp ? 2 : 0) + (!a.isLoopback ? 1 : 0);
    const bScore = (b.isUp ? 2 : 0) + (!b.isLoopback ? 1 : 0);
    if (aScore !== bScore) return bScore - aScore;
    return a.name.localeCompare(b.name);
  });
});

watch(
  () => props.requestedTarget,
  (kind) => {
    if (!kind) return;
    if (kind !== "disk" && kind !== "network") {
      selection.value = { kind };
    } else if (kind === "disk") {
      const firstDisk = props.snapshot?.disks[0];
      selection.value = { kind: "disk", deviceId: firstDisk?.name };
    } else if (kind === "network") {
      const firstNet = orderedNetworks.value[0];
      selection.value = { kind: "network", deviceId: firstNet?.name };
    }
  },
  { immediate: true },
);

watch([() => props.snapshot, orderedNetworks], ([snap, networks]) => {
  if (!snap) return;
  if (selection.value.kind === "disk") {
    const exists = snap.disks.some((d) => d.name === selection.value.deviceId);
    if (!exists) {
      selection.value = snap.disks[0]
        ? { kind: "disk", deviceId: snap.disks[0].name }
        : { kind: "cpu" };
    }
  } else if (selection.value.kind === "network") {
    const exists = networks.some((n) => n.name === selection.value.deviceId);
    if (!exists) {
      const fallback = orderedNetworks.value[0];
      selection.value = { kind: "network", deviceId: fallback?.name };
    }
  }
});

const selectedDisk = computed<HostDiskMetrics | undefined>(() => {
  if (selection.value.kind !== "disk" || !props.snapshot) return undefined;
  return (
    props.snapshot.disks.find((d) => d.name === selection.value.deviceId) ?? props.snapshot.disks[0]
  );
});

const selectedDiskIndex = computed<number>(() => {
  if (!selectedDisk.value || !props.snapshot) return 0;
  const idx = props.snapshot.disks.findIndex((d) => d.name === selectedDisk.value?.name);
  return idx >= 0 ? idx : 0;
});

const selectedNetwork = computed<HostNetworkMetrics | undefined>(() => {
  if (selection.value.kind !== "network" || !props.snapshot) return undefined;
  return (
    orderedNetworks.value.find((n) => n.name === selection.value.deviceId) ??
    orderedNetworks.value[0]
  );
});

const memorySegments = computed(() =>
  props.snapshot ? buildMemoryCompositionSegments(props.snapshot.memory) : [],
);

const selectedDiskHistory = computed(() =>
  selectedDisk.value ? props.telemetry.disks[selectedDisk.value.name] : undefined,
);

const selectedDiskRateCeiling = computed(() =>
  computeNiceRateCeiling(
    selectedDiskHistory.value?.readBytesPerSec,
    selectedDiskHistory.value?.writeBytesPerSec,
  ),
);

const selectedNetworkHistory = computed(() =>
  selectedNetwork.value ? props.telemetry.networks[selectedNetwork.value.name] : undefined,
);

const selectedNetworkRateCeiling = computed(() =>
  computeNiceRateCeiling(
    selectedNetworkHistory.value?.rxBytesPerSec,
    selectedNetworkHistory.value?.txBytesPerSec,
  ),
);

function selectTarget(next: PerformanceSelection): void {
  selection.value = next;
}

function isTargetSelected(kind: PerformanceTargetKind, deviceId?: string): boolean {
  if (selection.value.kind !== kind) return false;
  if (kind === "cpu" || kind === "memory") return true;
  return selection.value.deviceId === deviceId;
}

function networkSparklineCeiling(netName: string): number {
  const hist = props.telemetry.networks[netName];
  return computeNiceRateCeiling(hist?.rxBytesPerSec, hist?.txBytesPerSec);
}
</script>

<template>
  <section
    class="hm-perf-layout"
    aria-label="宿主机硬件性能实时监控"
    data-testid="performance-workspace"
  >
    <template v-if="snapshot">
      <aside
        class="hm-perf-sidebar"
        role="tablist"
        aria-orientation="vertical"
        aria-label="硬件性能分项"
      >
        <button
          type="button"
          role="tab"
          class="hm-perf-nav-card"
          :class="{ active: isTargetSelected('cpu') }"
          :aria-selected="isTargetSelected('cpu')"
          data-testid="perf-item-cpu"
          @click="selectTarget({ kind: 'cpu' })"
        >
          <div class="hm-perf-thumb">
            <SvgTrendChart
              :series="telemetry.cpuTotal"
              :max-value="100"
              :width="84"
              :height="36"
              variant="sparkline"
              tone="accent"
              aria-label="CPU 缩略波形"
            />
          </div>
          <div class="hm-perf-nav-meta">
            <div class="hm-perf-nav-title">
              <Cpu :size="14" />
              <strong>CPU</strong>
            </div>
            <span class="hm-perf-nav-reading hm-num">
              {{ formatPercent(snapshot.cpu.utilizationPercent) }} ·
              {{ formatFrequencyMhz(snapshot.cpu.currentMhz) }}
            </span>
          </div>
        </button>

        <button
          type="button"
          role="tab"
          class="hm-perf-nav-card"
          :class="{ active: isTargetSelected('memory') }"
          :aria-selected="isTargetSelected('memory')"
          data-testid="perf-item-memory"
          @click="selectTarget({ kind: 'memory' })"
        >
          <div class="hm-perf-thumb">
            <SvgTrendChart
              :series="telemetry.memoryPercent"
              :max-value="100"
              :width="84"
              :height="36"
              variant="sparkline"
              tone="info"
              aria-label="内存缩略波形"
            />
          </div>
          <div class="hm-perf-nav-meta">
            <div class="hm-perf-nav-title">
              <MemoryStick :size="14" />
              <strong>内存</strong>
            </div>
            <span class="hm-perf-nav-reading hm-num">
              {{ formatBytes(snapshot.memory.usedBytes) }} /
              {{ formatBytes(snapshot.memory.totalBytes) }} ({{
                formatPercent(snapshot.memory.utilizationPercent, 0)
              }})
            </span>
          </div>
        </button>

        <button
          type="button"
          role="tab"
          class="hm-perf-nav-card"
          :class="{ active: selection.kind === 'gpu' }"
          :aria-selected="selection.kind === 'gpu'"
          data-testid="perf-item-gpu"
          @click="selectTarget({ kind: 'gpu' })"
        >
          <div class="hm-perf-thumb">
            <SvgTrendChart
              v-if="
                firstGpu &&
                (firstGpu.utilizationPercent != null || firstGpu.temperatureCelsius != null)
              "
              :series="
                telemetry.gpuUsage[firstGpu.id] ?? telemetry.gpuTemperature[firstGpu.id] ?? []
              "
              variant="sparkline"
              tone="info"
              :width="84"
              :height="36"
              aria-label="GPU 趋势"
            />
          </div>
          <div class="hm-perf-nav-meta">
            <div class="hm-perf-nav-title"><Gpu :size="14" /><strong>GPU</strong></div>
            <span class="hm-perf-nav-reading hm-num">{{
              firstGpu
                ? formatPercent(firstGpu.utilizationPercent) +
                  " · " +
                  formatTemperature(firstGpu.temperatureCelsius)
                : "暂无数据"
            }}</span>
          </div>
        </button>
        <button
          type="button"
          role="tab"
          class="hm-perf-nav-card"
          :class="{ active: selection.kind === 'temperature' }"
          :aria-selected="selection.kind === 'temperature'"
          data-testid="perf-item-temperature"
          @click="selectTarget({ kind: 'temperature' })"
        >
          <div class="hm-perf-thumb">
            <SvgTrendChart
              v-if="hottest"
              :series="telemetry.temperatures[hottest.id] ?? []"
              variant="sparkline"
              tone="warning"
              :width="84"
              :height="36"
              aria-label="温度趋势"
            />
          </div>
          <div class="hm-perf-nav-meta">
            <div class="hm-perf-nav-title"><Thermometer :size="14" /><strong>温度</strong></div>
            <span class="hm-perf-nav-reading hm-num">{{
              hottest ? "最高 " + formatTemperature(hottest.celsius) : "暂无数据"
            }}</span>
          </div>
        </button>
        <button
          v-for="(disk, idx) in snapshot.disks"
          :key="`disk-${disk.name}`"
          type="button"
          role="tab"
          class="hm-perf-nav-card"
          :class="{ active: isTargetSelected('disk', disk.name) }"
          :aria-selected="isTargetSelected('disk', disk.name)"
          :data-testid="`perf-item-disk-${disk.name}`"
          @click="selectTarget({ kind: 'disk', deviceId: disk.name })"
        >
          <div class="hm-perf-thumb">
            <SvgTrendChart
              :series="telemetry.disks[disk.name]?.activePercent ?? []"
              :max-value="100"
              :width="84"
              :height="36"
              variant="sparkline"
              tone="success"
              :aria-label="`磁盘 ${disk.name} 活动时间缩略波形`"
            />
          </div>
          <div class="hm-perf-nav-meta">
            <div class="hm-perf-nav-title">
              <HardDrive :size="14" />
              <strong class="hm-truncate">磁盘 {{ idx }} ({{ disk.name }})</strong>
            </div>
            <span class="hm-perf-nav-reading hm-num">
              {{ disk.isRotational ? "HDD" : "SSD" }} · {{ formatPercent(disk.activePercent, 0) }}
            </span>
          </div>
        </button>

        <label class="hm-network-toggle"
          ><input type="checkbox" v-model="showVirtual" />显示虚拟网卡</label
        >
        <span v-if="!orderedNetworks.length" class="hm-perf-nav-reading">未检测到可显示的网卡</span>
        <button
          v-for="net in orderedNetworks"
          :key="`net-${net.name}`"
          type="button"
          role="tab"
          class="hm-perf-nav-card"
          :class="{ active: isTargetSelected('network', net.name) }"
          :aria-selected="isTargetSelected('network', net.name)"
          :data-testid="`perf-item-network-${net.name}`"
          @click="selectTarget({ kind: 'network', deviceId: net.name })"
        >
          <div class="hm-perf-thumb">
            <SvgTrendChart
              :series="telemetry.networks[net.name]?.rxBytesPerSec ?? []"
              :secondary-series="telemetry.networks[net.name]?.txBytesPerSec ?? []"
              :max-value="networkSparklineCeiling(net.name)"
              :width="84"
              :height="36"
              variant="sparkline"
              tone="accent"
              secondary-tone="warning"
              :aria-label="`网络 ${net.name} 吞吐缩略波形`"
            />
          </div>
          <div class="hm-perf-nav-meta">
            <div class="hm-perf-nav-title">
              <Network :size="14" />
              <strong class="hm-truncate"
                >{{ net.name }}{{ net.isPhysical ? "" : " · 虚拟" }}</strong
              >
            </div>
            <span class="hm-perf-nav-reading hm-num hm-net-reading">
              <span>↑ {{ formatByteRate(net.txBytesPerSec) }}</span>
              <span>↓ {{ formatByteRate(net.rxBytesPerSec) }}</span>
            </span>
          </div>
        </button>
      </aside>

      <div class="hm-perf-canvas">
        <!-- CPU DETAIL PANEL -->
        <template v-if="selection.kind === 'cpu'">
          <header class="hm-perf-header">
            <div class="hm-perf-heading">
              <h2>CPU</h2>
              <span class="hm-perf-subtitle">
                {{ snapshot.cpu.modelName }} ({{ snapshot.cpu.architecture }})
              </span>
            </div>

            <div
              class="hm-seg-toggle"
              role="group"
              aria-label="CPU 视图模式切换"
              data-testid="cpu-chart-mode-toggle"
            >
              <button
                type="button"
                class="hm-seg-btn"
                :class="{ active: cpuChartMode === 'overall' }"
                :aria-pressed="cpuChartMode === 'overall'"
                data-testid="cpu-mode-overall"
                @click="cpuChartMode = 'overall'"
              >
                总体利用率
              </button>
              <button
                type="button"
                class="hm-seg-btn hm-num"
                :class="{ active: cpuChartMode === 'logical' }"
                :aria-pressed="cpuChartMode === 'logical'"
                data-testid="cpu-mode-logical"
                @click="cpuChartMode = 'logical'"
              >
                逻辑处理器 ({{ snapshot.cpu.cores.length || snapshot.cpu.logicalProcessors }} 核)
              </button>
            </div>
          </header>

          <div v-if="cpuChartMode === 'overall'" class="hm-perf-main-chart">
            <SvgTrendChart
              :series="telemetry.cpuTotal"
              :max-value="100"
              :width="720"
              :height="210"
              tone="accent"
              top-left-label="% 利用率"
              top-right-label="100%"
              :show-time-axis="true"
              aria-label="CPU 60 秒总体利用率面积折线图"
            />
          </div>

          <div
            v-else
            class="hm-logical-cores-grid"
            data-testid="cpu-logical-cores-grid"
            aria-label="逻辑处理器实时多核波形网格"
          >
            <div
              v-for="core in snapshot.cpu.cores"
              :key="`core-${core.index}`"
              class="hm-core-card"
            >
              <div class="hm-core-card-head hm-num">
                <strong class="hm-mono">CPU {{ core.index }}</strong>
                <span>{{ formatPercent(core.utilizationPercent) }}</span>
              </div>
              <SvgTrendChart
                :series="telemetry.cpuCores[core.index] ?? []"
                :max-value="100"
                :width="220"
                :height="68"
                variant="mini"
                tone="accent"
                :aria-label="`逻辑核 CPU ${core.index} 利用率波形`"
              />
              <div class="hm-core-card-foot hm-num hm-muted">
                {{ formatFrequencyMhz(core.mhz) }}
              </div>
            </div>
          </div>

          <div class="hm-metrics-grid">
            <div class="hm-stat-block">
              <span class="hm-stat-label">利用率</span>
              <strong class="hm-stat-primary hm-num">
                {{ formatPercent(snapshot.cpu.utilizationPercent) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">当前速度</span>
              <strong class="hm-stat-primary hm-num">
                {{ formatFrequencyMhz(snapshot.cpu.currentMhz) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">正常运行时间 (天:时:分:秒)</span>
              <strong class="hm-stat-primary hm-mono hm-num">
                {{ formatUptimeDhms(snapshot.cpu.uptimeSeconds) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">负载均衡 (1m / 5m / 15m)</span>
              <strong class="hm-stat-value hm-mono hm-num">
                {{ snapshot.cpu.loadAvg1m.toFixed(2) }} / {{ snapshot.cpu.loadAvg5m.toFixed(2) }} /
                {{ snapshot.cpu.loadAvg15m.toFixed(2) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">进程数 / 运行中</span>
              <strong class="hm-stat-value hm-num">
                {{ formatInteger(snapshot.cpu.processCount) }} /
                {{ formatInteger(snapshot.cpu.runningCount) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">总线程数</span>
              <strong class="hm-stat-value hm-num">
                {{ formatInteger(snapshot.cpu.threadCount) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">上下文切换 / 秒</span>
              <strong class="hm-stat-value hm-num">
                {{ formatInteger(snapshot.cpu.contextSwitchesPerSec) }} /s
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">硬件中断 / 秒</span>
              <strong class="hm-stat-value hm-num">
                {{ formatInteger(snapshot.cpu.interruptsPerSec) }} /s
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">物理内核 / 逻辑处理器</span>
              <strong class="hm-stat-value hm-num">
                {{ snapshot.cpu.physicalCores }} 核 / {{ snapshot.cpu.logicalProcessors }} 逻辑核
              </strong>
            </div>
          </div>
        </template>

        <!-- MEMORY DETAIL PANEL -->
        <template v-else-if="selection.kind === 'memory'">
          <header class="hm-perf-header">
            <div class="hm-perf-heading">
              <h2>内存</h2>
              <span class="hm-perf-subtitle hm-num">
                总容量 {{ formatBytes(snapshot.memory.totalBytes) }}
              </span>
            </div>
            <span class="hm-perf-headline-val hm-num">
              {{ formatPercent(snapshot.memory.utilizationPercent) }}
            </span>
          </header>

          <div class="hm-perf-main-chart">
            <SvgTrendChart
              :series="telemetry.memoryPercent"
              :max-value="100"
              :width="720"
              :height="196"
              tone="info"
              top-left-label="内存使用量"
              :top-right-label="formatBytes(snapshot.memory.totalBytes)"
              :show-time-axis="true"
              aria-label="内存 60 秒使用率面积折线图"
            />
          </div>

          <section class="hm-composition-section" aria-label="内存组成比例条">
            <div class="hm-composition-head hm-num">
              <span>内存组成（悬停各分段查看精确字节）</span>
              <span>{{ formatBytes(snapshot.memory.totalBytes) }}</span>
            </div>
            <div class="hm-composition-bar" data-testid="memory-composition-bar">
              <div
                v-for="seg in memorySegments"
                :key="seg.key"
                class="hm-composition-seg"
                :data-seg="seg.key"
                :style="{ width: `${seg.percent}%` }"
              />
            </div>
            <div class="hm-composition-legend hm-num">
              <div v-for="seg in memorySegments" :key="`leg-${seg.key}`" class="hm-legend-item">
                <span class="hm-legend-swatch" :data-seg="seg.key" aria-hidden="true" />
                <span class="hm-legend-name">{{ seg.label }}</span>
                <strong>{{ formatBytes(seg.bytes) }}</strong>
              </div>
            </div>
          </section>

          <div class="hm-metrics-grid">
            <div class="hm-stat-block">
              <span class="hm-stat-label">使用中 (Total - Available)</span>
              <strong class="hm-stat-primary hm-num">
                {{ formatBytes(snapshot.memory.usedBytes) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">可用 (Available)</span>
              <strong class="hm-stat-primary hm-num">
                {{ formatBytes(snapshot.memory.availableBytes) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">页缓存 (Cached + SReclaimable)</span>
              <strong class="hm-stat-value hm-num">
                {{ formatBytes(snapshot.memory.cachedBytes) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">缓冲区 (Buffers)</span>
              <strong class="hm-stat-value hm-num">
                {{ formatBytes(snapshot.memory.buffersBytes) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">共享内存 (Shmem)</span>
              <strong class="hm-stat-value hm-num">
                {{ formatBytes(snapshot.memory.sharedBytes) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">物理完全空闲 (MemFree)</span>
              <strong class="hm-stat-value hm-num">
                {{ formatBytes(snapshot.memory.freeBytes) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">已提交交换区 (Swap)</span>
              <strong class="hm-stat-value hm-num">
                {{
                  snapshot.memory.swapTotalBytes > 0
                    ? `${formatBytes(snapshot.memory.swapUsedBytes)} / ${formatBytes(snapshot.memory.swapTotalBytes)}`
                    : "未启用 (0 B)"
                }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">剩余 Swap</span>
              <strong class="hm-stat-value hm-num">
                {{ formatBytes(snapshot.memory.swapFreeBytes) }}
              </strong>
            </div>
          </div>
        </template>

        <!-- DISK DETAIL PANEL -->
        <template v-else-if="selection.kind === 'disk' && selectedDisk">
          <header class="hm-perf-header">
            <div class="hm-perf-heading">
              <h2>磁盘 {{ selectedDiskIndex }} ({{ selectedDisk.name }})</h2>
              <span class="hm-perf-subtitle">
                {{
                  selectedDisk.model ||
                  (selectedDisk.isRotational ? "HDD 机械存储设备" : "SSD / NVMe 固态存储设备")
                }}
              </span>
            </div>
            <div class="hm-dual-legend hm-num">
              <span class="hm-curve-key" data-tone="success">
                读取 {{ formatByteRate(selectedDisk.readBytesPerSec) }}
              </span>
              <span class="hm-curve-key" data-tone="warning">
                写入 {{ formatByteRate(selectedDisk.writeBytesPerSec) }}
              </span>
            </div>
          </header>

          <div class="hm-disk-charts-grid">
            <div class="hm-perf-main-chart">
              <SvgTrendChart
                :series="selectedDiskHistory?.readBytesPerSec ?? []"
                :secondary-series="selectedDiskHistory?.writeBytesPerSec ?? []"
                :max-value="selectedDiskRateCeiling"
                :width="560"
                :height="176"
                tone="success"
                secondary-tone="warning"
                top-left-label="磁盘传输速率 (读取 / 写入)"
                :top-right-label="formatByteRate(selectedDiskRateCeiling)"
                :show-time-axis="true"
                :aria-label="`磁盘 ${selectedDisk.name} 读写速率双曲线图`"
              />
            </div>

            <div class="hm-perf-main-chart">
              <SvgTrendChart
                :series="selectedDiskHistory?.activePercent ?? []"
                :max-value="100"
                :width="320"
                :height="176"
                tone="accent"
                top-left-label="活动时间"
                top-right-label="100%"
                :show-time-axis="true"
                :aria-label="`磁盘 ${selectedDisk.name} 活动时间百分比曲线`"
              />
            </div>
          </div>

          <div class="hm-metrics-grid">
            <div class="hm-stat-block">
              <span class="hm-stat-label">活动时间</span>
              <strong class="hm-stat-primary hm-num">
                {{ formatPercent(selectedDisk.activePercent) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">读取速率</span>
              <strong class="hm-stat-primary hm-num">
                {{ formatByteRate(selectedDisk.readBytesPerSec) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">写入速率</span>
              <strong class="hm-stat-primary hm-num">
                {{ formatByteRate(selectedDisk.writeBytesPerSec) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">读取 IOPS</span>
              <strong class="hm-stat-value hm-num">
                {{ formatIops(selectedDisk.readsPerSec) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">写入 IOPS</span>
              <strong class="hm-stat-value hm-num">
                {{ formatIops(selectedDisk.writesPerSec) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">物理容量 / 介质</span>
              <strong class="hm-stat-value hm-num">
                {{ formatBytes(selectedDisk.sizeBytes) }} ·
                {{ selectedDisk.isRotational ? "HDD" : "SSD / NVMe" }}
              </strong>
            </div>
          </div>

          <section
            v-if="selectedDisk.mounts.length > 0"
            class="hm-mounts-section"
            aria-label="挂载分区使用率列表"
          >
            <h3>挂载分区容量与使用率</h3>
            <div class="hm-mounts-list">
              <div
                v-for="mnt in selectedDisk.mounts"
                :key="`${mnt.device}-${mnt.mountPoint}`"
                class="hm-mount-card"
              >
                <div class="hm-mount-head">
                  <strong class="hm-mono">{{ mnt.mountPoint }}</strong>
                  <span class="hm-muted hm-mono">
                    {{ mnt.device }} {{ mnt.fileSystem ? `(${mnt.fileSystem})` : "" }}
                  </span>
                  <span class="hm-mount-usage hm-num">
                    {{ formatBytes(mnt.usedBytes) }} / {{ formatBytes(mnt.totalBytes) }} ({{
                      formatPercent(mnt.utilizationPercent)
                    }})
                  </span>
                </div>
                <div class="hm-bar-track" aria-hidden="true">
                  <span
                    class="hm-bar-fill"
                    :data-danger="mnt.utilizationPercent >= 88 ? 'true' : undefined"
                    :style="{
                      transform: `scaleX(${Math.max(0, Math.min(1, mnt.utilizationPercent / 100))})`,
                    }"
                  />
                </div>
              </div>
            </div>
          </section>
        </template>

        <SensorPanel
          v-else-if="selection.kind === 'temperature' || selection.kind === 'gpu'"
          :kind="selection.kind"
          :telemetry="telemetry"
          :temperatures="temperatures"
          :gpus="gpus"
        />
        <p v-else-if="selection.kind === 'network' && !selectedNetwork" class="hm-muted">
          当前没有可显示的网卡，可在左侧开启“显示虚拟网卡”。
        </p>
        <!-- NETWORK DETAIL PANEL -->
        <template v-else-if="selection.kind === 'network' && selectedNetwork">
          <header class="hm-perf-header">
            <div class="hm-perf-heading">
              <div class="hm-perf-title-inline">
                <h2>{{ selectedNetwork.name }}</h2>
                <span
                  class="hm-status-pill"
                  :data-tone="selectedNetwork.isUp ? 'success' : 'neutral'"
                >
                  {{ selectedNetwork.isUp ? "已连接 (UP)" : "未激活 (DOWN)" }}
                </span>
                <span v-if="selectedNetwork.isLoopback" class="hm-status-pill" data-tone="info">
                  本地环回
                </span>
              </div>
              <span class="hm-perf-subtitle hm-mono">
                {{ selectedNetwork.ipv4Addresses[0] || selectedNetwork.macAddress || "网络接口" }}
              </span>
            </div>

            <div class="hm-dual-legend hm-num">
              <span class="hm-curve-key" data-tone="accent">
                ↓ 接收 {{ formatByteRate(selectedNetwork.rxBytesPerSec) }}
              </span>
              <span class="hm-curve-key" data-tone="warning">
                ↑ 发送 {{ formatByteRate(selectedNetwork.txBytesPerSec) }}
              </span>
            </div>
          </header>

          <div class="hm-perf-main-chart">
            <SvgTrendChart
              :series="selectedNetworkHistory?.rxBytesPerSec ?? []"
              :secondary-series="selectedNetworkHistory?.txBytesPerSec ?? []"
              :max-value="selectedNetworkRateCeiling"
              :width="720"
              :height="200"
              tone="accent"
              secondary-tone="warning"
              top-left-label="网络实时吞吐量 (接收 ↓ Rx / 发送 ↑ Tx)"
              :top-right-label="formatByteRate(selectedNetworkRateCeiling)"
              :show-time-axis="true"
              :aria-label="`网卡 ${selectedNetwork.name} 收发吞吐双曲线图`"
            />
          </div>

          <div class="hm-metrics-grid">
            <div class="hm-stat-block">
              <span class="hm-stat-label">发送速率 (↑ Tx)</span>
              <strong class="hm-stat-primary hm-num">
                {{ formatByteRate(selectedNetwork.txBytesPerSec) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">接收速率 (↓ Rx)</span>
              <strong class="hm-stat-primary hm-num">
                {{ formatByteRate(selectedNetwork.rxBytesPerSec) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">链路速率 / MTU</span>
              <strong class="hm-stat-value hm-num">
                {{ formatLinkSpeedMbps(selectedNetwork.speedMbps) }} · MTU {{ selectedNetwork.mtu }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">IPv4 地址</span>
              <strong class="hm-stat-value hm-mono hm-break">
                {{ selectedNetwork.ipv4Addresses.join(", ") || "—" }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">IPv6 地址</span>
              <strong class="hm-stat-value hm-mono hm-break">
                {{ selectedNetwork.ipv6Addresses.join(", ") || "—" }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">MAC 地址</span>
              <strong class="hm-stat-value hm-mono">
                {{ selectedNetwork.macAddress || "—" }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">累计发送流量 / 包数</span>
              <strong class="hm-stat-value hm-num">
                {{ formatBytes(selectedNetwork.txTotalBytes) }} ({{
                  formatInteger(selectedNetwork.txPackets)
                }}
                包)
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">累计接收流量 / 包数</span>
              <strong class="hm-stat-value hm-num">
                {{ formatBytes(selectedNetwork.rxTotalBytes) }} ({{
                  formatInteger(selectedNetwork.rxPackets)
                }}
                包)
              </strong>
            </div>
          </div>
        </template>
      </div>
    </template>

    <div v-else class="hm-empty-state" role="status">正在采样宿主机硬件性能指标…</div>
  </section>
</template>
