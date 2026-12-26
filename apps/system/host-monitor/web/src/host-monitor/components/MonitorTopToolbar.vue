<script setup lang="ts">
import {
  LayoutGrid,
  ArrowDown,
  ArrowUp,
  Cpu,
  HardDrive,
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
} from "../helpers";

const props = defineProps<{
  activeView: MonitorViewKey;
  cpuPercent: number | null;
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
  if (props.activeView === "users") return "按宿主机用户名筛选…";
  if (props.activeView === "startup") return "搜索 systemd 自启单元或描述…";
  return "搜索进程名、PID、用户或命令行…";
});

const cpuHeat = computed(() => classifyCpuHeatTier(props.cpuPercent));
const memHeat = computed(() => classifyMemoryHeatTier(props.memoryPercent));

function onInputSearch(event: Event): void {
  const target = event.target as HTMLInputElement;
  emit("update:searchQuery", target.value);
}
</script>

<template>
  <header class="hm-top-toolbar" data-testid="host-monitor-top-toolbar">
    <div class="hm-telemetry-badges" role="group" aria-label="整机实时资源摘要">
      <button
        type="button"
        class="hm-live-badge hm-num"
        :data-heat="cpuHeat"
        aria-description="点击查看 CPU 性能趋势与多核逻辑处理器波形"
        data-testid="toolbar-badge-cpu"
        @click="emit('quick-jump-performance', 'cpu')"
      >
        <Cpu :size="14" />
        <span class="hm-badge-key">CPU</span>
        <strong>{{ formatPercent(cpuPercent) }}</strong>
      </button>

      <button
        type="button"
        class="hm-live-badge hm-num"
        :data-heat="memHeat"
        aria-description="点击查看内存趋势与组成比例条"
        data-testid="toolbar-badge-memory"
        @click="emit('quick-jump-performance', 'memory')"
      >
        <HardDrive :size="14" />
        <span class="hm-badge-key">内存</span>
        <strong>{{ formatPercent(memoryPercent) }}</strong>
      </button>

      <button
        type="button"
        class="hm-live-badge hm-net-badge hm-num"
        aria-description="整机活跃网卡实时上下行总速率（点击查看网络性能）"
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

    <form class="hm-search-form" role="search" @submit.prevent="emit('submit-search')">
      <Search :size="14" aria-hidden="true" />
      <input
        :value="searchQuery"
        type="search"
        :placeholder="searchPlaceholder"
        aria-label="全局关键字搜索"
        data-testid="host-monitor-search"
        @input="onInputSearch"
      />
      <button
        v-if="searchQuery"
        type="button"
        class="hm-search-clear"
        aria-label="清空关键字"
        @click="emit('clear-search')"
      >
        <X :size="14" />
      </button>
    </form>

    <div class="hm-toolbar-actions">
      <button class="button" aria-label="添加到桌面" @click="emit('add-widget')">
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
          退出
        </button>
      </div>
      <button
        v-else-if="allowSudo"
        type="button"
        class="button"
        :disabled="sudoBusy"
        aria-description="开启短时 Sudo 提权以管理跨用户进程或自启服务"
        data-testid="host-monitor-sudo-btn"
        @click="emit('request-sudo')"
      >
        <Shield :size="14" />
        Sudo 提权
      </button>
      <span v-else class="hm-readonly-pill">
        <ShieldAlert :size="14" />
        普通权限
      </span>

      <div
        class="hm-rate-switcher"
        role="group"
        aria-label="刷新频率切换器"
        data-testid="host-monitor-rate-switcher"
      >
        <button
          v-for="rate in REFRESH_RATE_OPTIONS"
          :key="rate"
          type="button"
          class="hm-rate-btn hm-num"
          :class="{ active: refreshRate === rate }"
          :aria-pressed="refreshRate === rate"
          :aria-description="`每 ${rate / 1000} 秒自动刷新`"
          @click="emit('select-refresh-rate', rate)"
        >
          {{ rate / 1000 }}秒
        </button>
        <button
          type="button"
          class="hm-rate-btn hm-pause-btn"
          :class="{ active: paused || held }"
          :aria-pressed="paused || held"
          :aria-description="
            paused ? '恢复上次刷新频率' : '暂停自动刷新，按住 Ctrl 或 Pause 可临时冻结'
          "
          @click="emit('toggle-pause')"
        >
          <Play v-if="paused" :size="14" /><Pause v-else :size="14" />
          {{ paused ? "继续" : held ? "冻结" : "暂停" }}
        </button>
      </div>

      <button
        type="button"
        class="button"
        :disabled="refreshBusy"
        aria-description="立即采样并刷新当前视图"
        data-testid="host-monitor-refresh-now"
        @click="emit('refresh-now')"
      >
        <RefreshCw :size="14" :class="{ 'hm-spin': refreshBusy }" />
        刷新
      </button>
    </div>
  </header>
</template>
