<script setup lang="ts">
import { AppLoadingState } from "@mistyberry/desktop-sdk";
import { Cpu, Gpu, HardDrive, MemoryStick, Network, Thermometer } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import type {
  CpuChartMode,
  HostDiskMetrics,
  HostMonitorSnapshot,
  HostNetworkMetrics,
  PerformanceSelection,
  PerformanceTargetKind,
  RefreshRateTier,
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
  resolveCpuTemperatureSensor,
} from "../helpers";
import { t } from "../i18n";
import type { TelemetryHistoryState } from "../telemetry";
import SensorPanel from "./SensorPanel.vue";
import SvgTrendChart from "./SvgTrendChart.vue";

const props = defineProps<{
  snapshot?: HostMonitorSnapshot;
  telemetry: TelemetryHistoryState;
  networks: HostNetworkMetrics[];
  refreshRate?: RefreshRateTier;
  requestedTarget?: PerformanceTargetKind;
}>();

const showVirtual = defineModel<boolean>("showVirtual", { required: true });
const temperatures = computed(() => props.snapshot?.sensors?.temperatures ?? []);
const gpus = computed(() => props.snapshot?.sensors?.gpus ?? []);
const cpuTemperature = computed(() => resolveCpuTemperatureSensor(temperatures.value));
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

const selectedNetworkHistory = computed(() =>
  selectedNetwork.value ? props.telemetry.networks[selectedNetwork.value.name] : undefined,
);

function selectTarget(next: PerformanceSelection): void {
  selection.value = next;
}

function isTargetSelected(kind: PerformanceTargetKind, deviceId?: string): boolean {
  if (selection.value.kind !== kind) return false;
  if (kind === "cpu" || kind === "memory") return true;
  return selection.value.deviceId === deviceId;
}
</script>

<template>
  <section
    class="hm-perf-layout"
    :aria-label="t('perfWorkspaceAria')"
    data-testid="performance-workspace"
  >
    <template v-if="snapshot">
      <aside
        class="hm-perf-sidebar"
        role="tablist"
        aria-orientation="vertical"
        :aria-label="t('perfSidebarAria')"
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
              :times="telemetry.times"
              :sample-interval-ms="refreshRate"
              :series="telemetry.cpuTotal"
              series-key="spark-cpu"
              :max-value="100"
              :width="84"
              :height="36"
              variant="sparkline"
              tone="accent"
              :aria-label="t('cpuSparklineAria')"
            />
          </div>
          <div class="hm-perf-nav-meta">
            <div class="hm-perf-nav-title">
              <Cpu :size="14" />
              <strong>CPU</strong>
            </div>
            <span class="hm-perf-nav-reading hm-num">
              {{ formatPercent(snapshot.cpu.utilizationPercent) }} ·
              {{ formatFrequencyMhz(snapshot.cpu.currentMhz)
              }}<template v-if="cpuTemperature">
                ·
                <span class="hm-nowrap">{{
                  formatTemperature(cpuTemperature.celsius)
                }}</span></template
              >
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
              :times="telemetry.times"
              :sample-interval-ms="refreshRate"
              :series="telemetry.memoryPercent"
              series-key="spark-memory"
              :max-value="100"
              :width="84"
              :height="36"
              variant="sparkline"
              tone="info"
              :aria-label="t('memorySparklineAria')"
            />
          </div>
          <div class="hm-perf-nav-meta">
            <div class="hm-perf-nav-title">
              <MemoryStick :size="14" />
              <strong>{{ t("memoryLabel") }}</strong>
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
              :times="telemetry.times"
              :sample-interval-ms="refreshRate"
              :series="
                telemetry.gpuUsage[firstGpu.id] ?? telemetry.gpuTemperature[firstGpu.id] ?? []
              "
              :series-key="`spark-gpu-${firstGpu.id}`"
              variant="sparkline"
              tone="info"
              :width="84"
              :height="36"
              :aria-label="t('gpuTrendAria')"
            />
          </div>
          <div class="hm-perf-nav-meta">
            <div class="hm-perf-nav-title"><Gpu :size="14" /><strong>GPU</strong></div>
            <span class="hm-perf-nav-reading hm-num">{{
              firstGpu
                ? formatPercent(firstGpu.utilizationPercent) +
                  " · " +
                  formatTemperature(firstGpu.temperatureCelsius)
                : t("noData")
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
              :times="telemetry.times"
              :sample-interval-ms="refreshRate"
              :series="telemetry.temperatures[hottest.id] ?? []"
              :series-key="`spark-temp-${hottest.id}`"
              :max-value="Math.max(100, hottest.celsius)"
              variant="sparkline"
              tone="warning"
              :width="84"
              :height="36"
              :aria-label="t('tempTrendAria')"
            />
          </div>
          <div class="hm-perf-nav-meta">
            <div class="hm-perf-nav-title">
              <Thermometer :size="14" /><strong>{{ t("temperature") }}</strong>
            </div>
            <span class="hm-perf-nav-reading hm-num">{{
              hottest ? t("hottestTemp", { temp: formatTemperature(hottest.celsius) }) : t("noData")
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
              :times="telemetry.times"
              :sample-interval-ms="refreshRate"
              :series="telemetry.disks[disk.name]?.activePercent ?? []"
              :series-key="`spark-disk-${disk.name}`"
              :max-value="100"
              :width="84"
              :height="36"
              variant="sparkline"
              tone="success"
              :aria-label="t('diskSparklineAria', { name: disk.name })"
            />
          </div>
          <div class="hm-perf-nav-meta">
            <div class="hm-perf-nav-title">
              <HardDrive :size="14" />
              <strong class="hm-truncate">{{
                t("diskIndexedTitle", { idx, name: disk.name })
              }}</strong>
            </div>
            <span class="hm-perf-nav-reading hm-num">
              {{ disk.isRotational ? "HDD" : "SSD" }} · {{ formatPercent(disk.activePercent, 0) }}
            </span>
          </div>
        </button>

        <label class="hm-network-toggle"
          ><input v-model="showVirtual" type="checkbox" />{{ t("showVirtualNics") }}</label
        >
        <span v-if="!orderedNetworks.length" class="hm-perf-nav-reading">{{
          t("noVisibleNics")
        }}</span>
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
              :times="telemetry.times"
              :sample-interval-ms="refreshRate"
              :series="telemetry.networks[net.name]?.rxBytesPerSec ?? []"
              :secondary-series="telemetry.networks[net.name]?.txBytesPerSec ?? []"
              :series-key="`spark-net-${net.name}`"
              :dynamic-ceiling="true"
              :min-ceiling="64 * 1024"
              :width="84"
              :height="36"
              variant="sparkline"
              tone="accent"
              secondary-tone="warning"
              :aria-label="t('netSparklineAria', { name: net.name })"
            />
          </div>
          <div class="hm-perf-nav-meta">
            <div class="hm-perf-nav-title">
              <Network :size="14" />
              <strong class="hm-truncate"
                >{{ net.name }}{{ net.isPhysical ? "" : t("virtualSuffix") }}</strong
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
              :aria-label="t('cpuModeToggleAria')"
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
                {{ t("overallUtilization") }}
              </button>
              <button
                type="button"
                class="hm-seg-btn hm-num"
                :class="{ active: cpuChartMode === 'logical' }"
                :aria-pressed="cpuChartMode === 'logical'"
                data-testid="cpu-mode-logical"
                @click="cpuChartMode = 'logical'"
              >
                {{
                  t("logicalProcessorsCount", {
                    count: snapshot.cpu.cores.length || snapshot.cpu.logicalProcessors,
                  })
                }}
              </button>
            </div>
          </header>

          <div v-if="cpuChartMode === 'overall'" class="hm-perf-main-chart">
            <SvgTrendChart
              :times="telemetry.times"
              :sample-interval-ms="refreshRate"
              :series="telemetry.cpuTotal"
              series-key="main-cpu"
              :max-value="100"
              :width="720"
              :height="210"
              tone="accent"
              value-kind="percent"
              :primary-name="t('utilization')"
              :top-left-label="t('percentUtilization')"
              top-right-label="100%"
              :show-time-axis="true"
              :aria-label="t('cpuMainChartAria')"
            />
          </div>

          <div
            v-else
            class="hm-logical-cores-grid"
            data-testid="cpu-logical-cores-grid"
            :aria-label="t('logicalCoresGridAria')"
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
                :times="telemetry.times"
                :sample-interval-ms="refreshRate"
                :series="telemetry.cpuCores[core.index] ?? []"
                :series-key="`core-${core.index}`"
                :max-value="100"
                :width="220"
                :height="68"
                variant="mini"
                tone="accent"
                value-kind="percent"
                :primary-name="`CPU ${core.index}`"
                :aria-label="t('logicalCoreChartAria', { idx: core.index })"
              />
              <div class="hm-core-card-foot hm-num hm-muted">
                {{ formatFrequencyMhz(core.mhz) }}
              </div>
            </div>
          </div>

          <div class="hm-metrics-grid">
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("utilization") }}</span>
              <strong class="hm-stat-primary hm-num">
                {{ formatPercent(snapshot.cpu.utilizationPercent) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("currentSpeed") }}</span>
              <strong class="hm-stat-primary hm-num">
                {{ formatFrequencyMhz(snapshot.cpu.currentMhz) }}
              </strong>
            </div>
            <div class="hm-stat-block" data-testid="cpu-temperature-stat">
              <span class="hm-stat-label">{{ t("cpuTemperature") }}</span>
              <strong class="hm-stat-primary hm-num" :title="cpuTemperature?.label">
                {{ formatTemperature(cpuTemperature?.celsius) }}
              </strong>
              <span v-if="cpuTemperature" class="hm-stat-sub hm-truncate">
                {{ cpuTemperature.label }}
              </span>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("uptimeLabel") }}</span>
              <strong class="hm-stat-primary hm-mono hm-num">
                {{ formatUptimeDhms(snapshot.cpu.uptimeSeconds) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("loadAverageLabel") }}</span>
              <strong class="hm-stat-value hm-mono hm-num">
                {{ snapshot.cpu.loadAvg1m.toFixed(2) }} / {{ snapshot.cpu.loadAvg5m.toFixed(2) }} /
                {{ snapshot.cpu.loadAvg15m.toFixed(2) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("processesRunningLabel") }}</span>
              <strong class="hm-stat-value hm-num">
                {{ formatInteger(snapshot.cpu.processCount) }} /
                {{ formatInteger(snapshot.cpu.runningCount) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("totalThreadsLabel") }}</span>
              <strong class="hm-stat-value hm-num">
                {{ formatInteger(snapshot.cpu.threadCount) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("ctxSwitchesPerSec") }}</span>
              <strong class="hm-stat-value hm-num">
                {{ formatInteger(snapshot.cpu.contextSwitchesPerSec) }} /s
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("interruptsPerSec") }}</span>
              <strong class="hm-stat-value hm-num">
                {{ formatInteger(snapshot.cpu.interruptsPerSec) }} /s
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("coresSummaryLabel") }}</span>
              <strong class="hm-stat-value hm-num">
                {{
                  t("coresSummaryValue", {
                    phys: snapshot.cpu.physicalCores,
                    logical: snapshot.cpu.logicalProcessors,
                  })
                }}
              </strong>
            </div>
          </div>
        </template>

        <template v-else-if="selection.kind === 'memory'">
          <header class="hm-perf-header">
            <div class="hm-perf-heading">
              <h2>{{ t("memoryLabel") }}</h2>
              <span class="hm-perf-subtitle hm-num">
                {{ t("totalCapacity", { size: formatBytes(snapshot.memory.totalBytes) }) }}
              </span>
            </div>
            <span class="hm-perf-headline-val hm-num">
              {{ formatPercent(snapshot.memory.utilizationPercent) }}
            </span>
          </header>

          <div class="hm-perf-main-chart">
            <SvgTrendChart
              :times="telemetry.times"
              :sample-interval-ms="refreshRate"
              :series="telemetry.memoryPercent"
              series-key="main-memory"
              :max-value="100"
              :width="720"
              :height="196"
              tone="info"
              value-kind="percent"
              :primary-name="t('memoryLabel')"
              :top-left-label="t('memoryUsageChartTop')"
              :top-right-label="formatBytes(snapshot.memory.totalBytes)"
              :show-time-axis="true"
              :aria-label="t('memoryMainChartAria')"
            />
          </div>

          <section class="hm-composition-section" :aria-label="t('memoryCompositionAria')">
            <div class="hm-composition-head hm-num">
              <span>{{ t("memoryCompositionHead") }}</span>
              <span>{{ formatBytes(snapshot.memory.totalBytes) }}</span>
            </div>
            <div class="hm-composition-bar" data-testid="memory-composition-bar">
              <div
                v-for="seg in memorySegments"
                :key="seg.key"
                class="hm-composition-seg"
                :data-seg="seg.key"
                :title="seg.tooltip"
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
              <span class="hm-stat-label">{{ t("memInUseLabel") }}</span>
              <strong class="hm-stat-primary hm-num">
                {{ formatBytes(snapshot.memory.usedBytes) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("memAvailableLabel") }}</span>
              <strong class="hm-stat-primary hm-num">
                {{ formatBytes(snapshot.memory.availableBytes) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("memCachedLabel") }}</span>
              <strong class="hm-stat-value hm-num">
                {{ formatBytes(snapshot.memory.cachedBytes) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("memBuffersLabel") }}</span>
              <strong class="hm-stat-value hm-num">
                {{ formatBytes(snapshot.memory.buffersBytes) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("memSharedLabel") }}</span>
              <strong class="hm-stat-value hm-num">
                {{ formatBytes(snapshot.memory.sharedBytes) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("memFreeLabel") }}</span>
              <strong class="hm-stat-value hm-num">
                {{ formatBytes(snapshot.memory.freeBytes) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("memSwapLabel") }}</span>
              <strong class="hm-stat-value hm-num">
                {{
                  snapshot.memory.swapTotalBytes > 0
                    ? `${formatBytes(snapshot.memory.swapUsedBytes)} / ${formatBytes(snapshot.memory.swapTotalBytes)}`
                    : t("swapDisabled")
                }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("memSwapFreeLabel") }}</span>
              <strong class="hm-stat-value hm-num">
                {{ formatBytes(snapshot.memory.swapFreeBytes) }}
              </strong>
            </div>
          </div>
        </template>

        <template v-else-if="selection.kind === 'disk' && selectedDisk">
          <header class="hm-perf-header">
            <div class="hm-perf-heading">
              <h2>
                {{ t("diskIndexedTitle", { idx: selectedDiskIndex, name: selectedDisk.name }) }}
              </h2>
              <span class="hm-perf-subtitle">
                {{
                  selectedDisk.model ||
                  (selectedDisk.isRotational ? t("hddFallbackModel") : t("ssdFallbackModel"))
                }}
              </span>
            </div>
            <div class="hm-dual-legend hm-num">
              <span class="hm-curve-key" data-tone="success">
                {{ t("readRateLegend", { rate: formatByteRate(selectedDisk.readBytesPerSec) }) }}
              </span>
              <span class="hm-curve-key" data-tone="warning">
                {{ t("writeRateLegend", { rate: formatByteRate(selectedDisk.writeBytesPerSec) }) }}
              </span>
            </div>
          </header>

          <div class="hm-disk-charts-grid">
            <div class="hm-perf-main-chart">
              <SvgTrendChart
                :times="telemetry.times"
                :sample-interval-ms="refreshRate"
                :series="selectedDiskHistory?.readBytesPerSec ?? []"
                :secondary-series="selectedDiskHistory?.writeBytesPerSec ?? []"
                :series-key="`disk-rw-${selectedDisk.name}`"
                :dynamic-ceiling="true"
                :min-ceiling="64 * 1024"
                :show-ceiling-label="true"
                :width="560"
                :height="176"
                tone="success"
                secondary-tone="warning"
                value-kind="bytesPerSec"
                :primary-name="t('diskReadSeries')"
                :secondary-name="t('diskWriteSeries')"
                :top-left-label="t('diskTransferChartTop')"
                :show-time-axis="true"
                :aria-label="t('diskTransferChartAria', { name: selectedDisk.name })"
              />
            </div>

            <div class="hm-perf-main-chart">
              <SvgTrendChart
                :times="telemetry.times"
                :sample-interval-ms="refreshRate"
                :series="selectedDiskHistory?.activePercent ?? []"
                :series-key="`disk-active-${selectedDisk.name}`"
                :max-value="100"
                :width="320"
                :height="176"
                tone="accent"
                value-kind="percent"
                :primary-name="t('activeTime')"
                :top-left-label="t('activeTime')"
                top-right-label="100%"
                :show-time-axis="true"
                :aria-label="t('diskActiveChartAria', { name: selectedDisk.name })"
              />
            </div>
          </div>

          <div class="hm-metrics-grid">
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("activeTime") }}</span>
              <strong class="hm-stat-primary hm-num">
                {{ formatPercent(selectedDisk.activePercent) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("readRateLabel") }}</span>
              <strong class="hm-stat-primary hm-num">
                {{ formatByteRate(selectedDisk.readBytesPerSec) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("writeRateLabel") }}</span>
              <strong class="hm-stat-primary hm-num">
                {{ formatByteRate(selectedDisk.writeBytesPerSec) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("readIopsLabel") }}</span>
              <strong class="hm-stat-value hm-num">
                {{ formatIops(selectedDisk.readsPerSec) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("writeIopsLabel") }}</span>
              <strong class="hm-stat-value hm-num">
                {{ formatIops(selectedDisk.writesPerSec) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("capacityMediaLabel") }}</span>
              <strong class="hm-stat-value hm-num">
                {{ formatBytes(selectedDisk.sizeBytes) }} ·
                {{ selectedDisk.isRotational ? "HDD" : "SSD / NVMe" }}
              </strong>
            </div>
          </div>

          <section
            v-if="selectedDisk.mounts.length > 0"
            class="hm-mounts-section"
            :aria-label="t('mountsSectionAria')"
          >
            <h3>{{ t("mountsSectionTitle") }}</h3>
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
          :refresh-rate="refreshRate"
        />

        <p v-else-if="selection.kind === 'network' && !selectedNetwork" class="hm-muted">
          {{ t("noVisibleNetworkHint") }}
        </p>

        <template v-else-if="selection.kind === 'network' && selectedNetwork">
          <header class="hm-perf-header">
            <div class="hm-perf-heading">
              <div class="hm-perf-title-inline">
                <h2>{{ selectedNetwork.name }}</h2>
                <span
                  class="hm-status-pill"
                  :data-tone="selectedNetwork.isUp ? 'success' : 'neutral'"
                >
                  {{ selectedNetwork.isUp ? t("netConnectedUp") : t("netDown") }}
                </span>
                <span v-if="selectedNetwork.isLoopback" class="hm-status-pill" data-tone="info">
                  {{ t("loopbackPill") }}
                </span>
              </div>
              <span class="hm-perf-subtitle hm-mono">
                {{
                  selectedNetwork.ipv4Addresses[0] ||
                  selectedNetwork.macAddress ||
                  t("networkInterfaceFallback")
                }}
              </span>
            </div>

            <div class="hm-dual-legend hm-num">
              <span class="hm-curve-key" data-tone="accent">
                {{ t("rxRateLegend", { rate: formatByteRate(selectedNetwork.rxBytesPerSec) }) }}
              </span>
              <span class="hm-curve-key" data-tone="warning">
                {{ t("txRateLegend", { rate: formatByteRate(selectedNetwork.txBytesPerSec) }) }}
              </span>
            </div>
          </header>

          <div class="hm-perf-main-chart">
            <SvgTrendChart
              :times="telemetry.times"
              :sample-interval-ms="refreshRate"
              :series="selectedNetworkHistory?.rxBytesPerSec ?? []"
              :secondary-series="selectedNetworkHistory?.txBytesPerSec ?? []"
              :series-key="`net-rate-${selectedNetwork.name}`"
              :dynamic-ceiling="true"
              :min-ceiling="64 * 1024"
              :show-ceiling-label="true"
              :width="720"
              :height="200"
              tone="accent"
              secondary-tone="warning"
              value-kind="bytesPerSec"
              :primary-name="t('netRxSeries')"
              :secondary-name="t('netTxSeries')"
              :top-left-label="t('netThroughputTop')"
              :show-time-axis="true"
              :aria-label="t('netThroughputAria', { name: selectedNetwork.name })"
            />
          </div>

          <div class="hm-metrics-grid">
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("txRateLabel") }}</span>
              <strong class="hm-stat-primary hm-num">
                {{ formatByteRate(selectedNetwork.txBytesPerSec) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("rxRateLabel") }}</span>
              <strong class="hm-stat-primary hm-num">
                {{ formatByteRate(selectedNetwork.rxBytesPerSec) }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("linkSpeedMtuLabel") }}</span>
              <strong class="hm-stat-value hm-num">
                {{ formatLinkSpeedMbps(selectedNetwork.speedMbps) }} · MTU {{ selectedNetwork.mtu }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("ipv4Label") }}</span>
              <strong class="hm-stat-value hm-mono hm-break">
                {{ selectedNetwork.ipv4Addresses.join(", ") || "—" }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("ipv6Label") }}</span>
              <strong class="hm-stat-value hm-mono hm-break">
                {{ selectedNetwork.ipv6Addresses.join(", ") || "—" }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("macLabel") }}</span>
              <strong class="hm-stat-value hm-mono">
                {{ selectedNetwork.macAddress || "—" }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("totalTxPacketsLabel") }}</span>
              <strong class="hm-stat-value hm-num">
                {{
                  t("packetsUnit", {
                    bytes: formatBytes(selectedNetwork.txTotalBytes),
                    packets: formatInteger(selectedNetwork.txPackets),
                  })
                }}
              </strong>
            </div>
            <div class="hm-stat-block">
              <span class="hm-stat-label">{{ t("totalRxPacketsLabel") }}</span>
              <strong class="hm-stat-value hm-num">
                {{
                  t("packetsUnit", {
                    bytes: formatBytes(selectedNetwork.rxTotalBytes),
                    packets: formatInteger(selectedNetwork.rxPackets),
                  })
                }}
              </strong>
            </div>
          </div>
        </template>
      </div>
    </template>

    <AppLoadingState v-else :text="t('samplingPerfMetrics')" />
  </section>
</template>
