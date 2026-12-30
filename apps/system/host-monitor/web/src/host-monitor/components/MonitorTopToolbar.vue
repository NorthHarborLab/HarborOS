<script setup lang="ts">
import {
  ArrowDown,
  ArrowUp,
  Cpu,
  HardDrive,
  LayoutGrid,
  Pause,
  Play,
  RefreshCw,
  Search,
  Shield,
  ShieldAlert,
  ShieldCheck,
  X,
} from "lucide-vue-next";
import { computed } from "vue";
import { REFRESH_RATE_OPTIONS } from "../definitions/constants";
import type { MonitorViewKey, PerformanceTargetKind, RefreshRateTier } from "../definitions/types";
import {
  classifyCpuHeatTier,
  classifyMemoryHeatTier,
  formatByteRate,
  formatPercent,
  formatTemperature,
} from "../helpers";
import { t } from "../i18n";

const props = defineProps<{
  activeView: MonitorViewKey;
  cpuPercent: number | null;
  cpuTemperatureCelsius?: number | null;
  memoryPercent: number | null;
  netRxBytesPerSec: number;
  netTxBytesPerSec: number;
  searchQuery: string;
  refreshRate: RefreshRateTier;
  paused: boolean;
  held: boolean;
  refreshBusy: boolean;
  sudoBusy: boolean;
  allowSudo: boolean;
  isSudoElevated: boolean;
  sudoCountdownLabel: string;
  streamState?: string;
}>();

const emit = defineEmits<{
  "update:searchQuery": [value: string];
  "submit-search": [];
  "clear-search": [];
  "select-refresh-rate": [rate: RefreshRateTier];
  "toggle-pause": [];
  "refresh-now": [];
  "add-widget": [];
  "request-sudo": [];
  "revoke-sudo": [];
  "quick-jump-performance": [kind: PerformanceTargetKind];
}>();

const searchPlaceholder = computed(() => {
  if (props.activeView === "users") return t("searchUsersPlaceholder");
  if (props.activeView === "startup") return t("searchStartupPlaceholder");
  return t("searchProcessesPlaceholder");
});

const cpuHeat = computed(() => classifyCpuHeatTier(props.cpuPercent));
const memHeat = computed(() => classifyMemoryHeatTier(props.memoryPercent));

function onInputSearch(event: Event): void {
  const target = event.target as HTMLInputElement;
  emit("update:searchQuery", target.value);
}
</script>

<template>
  <div class="hm-toolbar-inner" data-testid="host-monitor-top-toolbar">
    <div class="hm-telemetry-badges" role="group" :aria-label="t('telemetrySummaryAria')">
      <button
        type="button"
        class="hm-live-badge hm-num"
        :data-heat="cpuHeat"
        :aria-description="t('cpuBadgeDesc')"
        data-testid="toolbar-badge-cpu"
        @click="emit('quick-jump-performance', 'cpu')"
      >
        <Cpu :size="14" />
        <span class="hm-badge-key">CPU</span>
        <strong>{{ formatPercent(cpuPercent) }}</strong>
        <span v-if="cpuTemperatureCelsius != null" class="hm-badge-sep" aria-hidden="true">·</span>
        <span v-if="cpuTemperatureCelsius != null" class="hm-badge-temp">{{
          formatTemperature(cpuTemperatureCelsius)
        }}</span>
      </button>

      <button
        type="button"
        class="hm-live-badge hm-num"
        :data-heat="memHeat"
        :aria-description="t('memoryBadgeDesc')"
        data-testid="toolbar-badge-memory"
        @click="emit('quick-jump-performance', 'memory')"
      >
        <HardDrive :size="14" />
        <span class="hm-badge-key">{{ t("memoryLabel") }}</span>
        <strong>{{ formatPercent(memoryPercent) }}</strong>
      </button>

      <button
        type="button"
        class="hm-live-badge hm-net-badge hm-num"
        :aria-description="t('netBadgeDesc')"
        data-testid="toolbar-badge-network"
        @click="emit('quick-jump-performance', 'network')"
      >
        <span class="hm-net-dir up">
          <ArrowUp :size="14" />
          {{ formatByteRate(netTxBytesPerSec) }}
        </span>
        <span class="hm-net-sep" aria-hidden="true">·</span>
        <span class="hm-net-dir down">
          <ArrowDown :size="14" />
          {{ formatByteRate(netRxBytesPerSec) }}
        </span>
      </button>
    </div>

    <span v-if="streamState" class="hm-stream-pill" role="status">{{ streamState }}</span>

    <form class="hm-search-form" role="search" @submit.prevent="emit('submit-search')">
      <Search :size="14" aria-hidden="true" />
      <input
        :value="searchQuery"
        type="search"
        :placeholder="searchPlaceholder"
        :aria-label="t('globalSearchAria')"
        data-testid="host-monitor-search"
        @input="onInputSearch"
      />
      <button
        v-if="searchQuery"
        type="button"
        class="hm-search-clear"
        :aria-label="t('clearSearchAria')"
        @click="emit('clear-search')"
      >
        <X :size="14" />
      </button>
    </form>

    <div class="hm-toolbar-actions">
      <button
        type="button"
        class="button"
        :aria-label="t('addToDesktopAria')"
        :title="t('addToDesktopAria')"
        @click="emit('add-widget')"
      >
        <LayoutGrid :size="16" />
      </button>
      <div v-if="isSudoElevated" class="hm-sudo-elevated">
        <span class="hm-sudo-label hm-num">
          <ShieldCheck :size="14" />
          Sudo ({{ sudoCountdownLabel }})
        </span>
        <button
          type="button"
          class="hm-sudo-exit"
          :disabled="sudoBusy"
          @click="emit('revoke-sudo')"
        >
          {{ t("exitSudo") }}
        </button>
      </div>
      <button
        v-else-if="allowSudo"
        type="button"
        class="button"
        :disabled="sudoBusy"
        :aria-description="t('elevateSudoDesc')"
        data-testid="host-monitor-sudo-btn"
        @click="emit('request-sudo')"
      >
        <Shield :size="14" />
        {{ t("elevateSudo") }}
      </button>
      <span v-else class="hm-readonly-pill">
        <ShieldAlert :size="14" />
        {{ t("normalPermission") }}
      </span>

      <div
        class="hm-rate-switcher"
        role="group"
        :aria-label="t('rateSwitcherAria')"
        data-testid="host-monitor-rate-switcher"
      >
        <button
          v-for="rate in REFRESH_RATE_OPTIONS"
          :key="rate"
          type="button"
          class="hm-rate-btn hm-num"
          :class="{ active: refreshRate === rate }"
          :aria-pressed="refreshRate === rate"
          :aria-description="t('rateAutoRefreshDesc', { sec: rate / 1000 })"
          @click="emit('select-refresh-rate', rate)"
        >
          {{ t("rateSeconds", { sec: rate / 1000 }) }}
        </button>
        <button
          type="button"
          class="hm-rate-btn hm-pause-btn"
          :class="{ active: paused || held }"
          :aria-pressed="paused || held"
          :aria-description="paused ? t('resumeRefreshDesc') : t('pauseRefreshDesc')"
          @click="emit('toggle-pause')"
        >
          <Play v-if="paused" :size="14" /><Pause v-else :size="14" />
          {{ paused ? t("resume") : held ? t("frozen") : t("pause") }}
        </button>
      </div>

      <button
        type="button"
        class="button"
        :disabled="refreshBusy"
        :aria-description="t('refreshNowDesc')"
        data-testid="host-monitor-refresh-now"
        @click="emit('refresh-now')"
      >
        <RefreshCw :size="14" :class="{ 'hm-spin': refreshBusy }" />
        {{ t("refresh") }}
      </button>
    </div>
  </div>
</template>
