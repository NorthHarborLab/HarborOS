<script setup lang="ts">
import { Play, RefreshCw, Search, Shield, ShieldCheck, X } from "lucide-vue-next";
import {
  AUTO_REFRESH_OPTIONS,
  EXPOSURE_FILTER_OPTIONS,
  PROTOCOL_FILTER_OPTIONS,
} from "../definitions/constants";
import type {
  AutoRefreshIntervalSec,
  DesktopHostPortExposureFilter,
  DesktopHostPortProtocolFilter,
} from "../definitions/types";

defineProps<{
  searchQuery: string;
  protocolFilter: DesktopHostPortProtocolFilter;
  exposureFilter: DesktopHostPortExposureFilter;
  pidFilter: number | null;
  quickPortDraft: string;
  autoRefreshSec: AutoRefreshIntervalSec;
  canPreview: boolean;
  canManage: boolean;
  allowSudo: boolean;
  isSudoElevated: boolean;
  sudoCountdownLabel: string;
  refreshBusy: boolean;
  previewBusy: boolean;
  sudoBusy: boolean;
}>();

const emit = defineEmits<{
  "update:searchQuery": [value: string];
  "submit-search": [];
  "clear-search": [];
  "update:protocolFilter": [value: DesktopHostPortProtocolFilter];
  "update:exposureFilter": [value: DesktopHostPortExposureFilter];
  "clear-pid": [];
  "update:quickPortDraft": [value: string];
  "submit-quick-preview": [];
  "update:autoRefreshSec": [value: AutoRefreshIntervalSec];
  "refresh-now": [];
  "request-sudo": [];
  "revoke-sudo": [];
}>();

function onExposureChange(event: Event): void {
  const value = (event.target as HTMLSelectElement).value as DesktopHostPortExposureFilter;
  emit("update:exposureFilter", value);
}
</script>

<template>
  <header class="hp-toolbar" data-testid="ports-top-toolbar">
    <form class="hp-search-box" role="search" @submit.prevent="emit('submit-search')">
      <Search :size="14" aria-hidden="true" />
      <input
        :value="searchQuery"
        type="search"
        placeholder="搜索端口、进程、命令行、地址…"
        aria-label="搜索端口、进程名、命令行或监听地址"
        data-testid="ports-search-input"
        @input="emit('update:searchQuery', ($event.target as HTMLInputElement).value)"
      />
      <button
        v-if="searchQuery"
        type="button"
        class="hp-inline-clear"
        aria-label="清空搜索"
        @click="emit('clear-search')"
      >
        <X :size="14" />
      </button>
    </form>

    <div class="hp-seg-group" role="group" aria-label="协议筛选">
      <button
        v-for="proto in PROTOCOL_FILTER_OPTIONS"
        :key="proto.key"
        type="button"
        class="hp-seg-btn"
        :class="{ active: protocolFilter === proto.key }"
        :aria-pressed="protocolFilter === proto.key"
        :data-testid="`protocol-filter-${proto.key}`"
        @click="emit('update:protocolFilter', proto.key)"
      >
        {{ proto.label }}
      </button>
    </div>

    <label class="hp-select-wrap">
      <span class="hp-sr-only">暴露范围筛选</span>
      <select
        :value="exposureFilter"
        class="hp-compact-select"
        aria-label="暴露范围筛选"
        data-testid="exposure-filter-select"
        @change="onExposureChange"
      >
        <option v-for="opt in EXPOSURE_FILTER_OPTIONS" :key="opt.key" :value="opt.key">
          {{ opt.key === "all" ? "暴露范围：全部" : opt.label }}
        </option>
      </select>
    </label>

    <button
      v-if="pidFilter !== null"
      type="button"
      class="hp-pid-chip hp-num"
      :aria-description="`当前仅显示 PID ${pidFilter} 的监听端口，点击清除`"
      data-testid="active-pid-chip"
      @click="emit('clear-pid')"
    >
      <span>PID {{ pidFilter }}</span>
      <X :size="14" />
    </button>

    <div class="hp-toolbar-right">
      <form
        v-if="canPreview"
        class="hp-quick-preview-form"
        aria-label="快速端口预览"
        @submit.prevent="emit('submit-quick-preview')"
      >
        <div class="hp-quick-input-box">
          <span class="hp-quick-prefix hp-mono">127.0.0.1:</span>
          <input
            :value="quickPortDraft"
            type="text"
            inputmode="numeric"
            placeholder="端口如 3000 / 5173"
            aria-label="输入本地端口号快速预览"
            class="hp-num"
            data-testid="quick-preview-input"
            @input="emit('update:quickPortDraft', ($event.target as HTMLInputElement).value)"
          />
        </div>
        <button
          type="submit"
          class="button primary"
          :disabled="previewBusy || !quickPortDraft.trim()"
          aria-description="立即为指定本机端口签发 :8082 跨源票据并打开 Web 预览"
          data-testid="quick-preview-submit"
        >
          <Play :size="14" />
          <span>快速预览</span>
        </button>
      </form>

      <div v-if="isSudoElevated" class="hp-sudo-chip">
        <span class="hp-sudo-label hp-num">
          <ShieldCheck :size="14" />
          <span>Sudo {{ sudoCountdownLabel }}</span>
        </span>
        <button
          type="button"
          class="hp-sudo-revoke"
          :disabled="sudoBusy"
          @click="emit('revoke-sudo')"
        >
          退出
        </button>
      </div>
      <button
        v-else-if="canManage && allowSudo"
        type="button"
        class="button"
        :disabled="sudoBusy"
        aria-description="开启短时 Sudo 提权以管理跨用户端口进程"
        @click="emit('request-sudo')"
      >
        <Shield :size="14" />
        <span>Sudo 提权</span>
      </button>

      <div class="hp-seg-group" role="group" aria-label="自动刷新间隔">
        <button
          v-for="tier in AUTO_REFRESH_OPTIONS"
          :key="tier.value"
          type="button"
          class="hp-seg-btn hp-num"
          :class="{ active: autoRefreshSec === tier.value }"
          :aria-pressed="autoRefreshSec === tier.value"
          :data-testid="`auto-refresh-${tier.value}`"
          @click="emit('update:autoRefreshSec', tier.value)"
        >
          {{ tier.label }}
        </button>
      </div>

      <button
        type="button"
        class="button"
        :disabled="refreshBusy"
        aria-description="立即刷新宿主机端口监听列表"
        data-testid="ports-refresh-btn"
        @click="emit('refresh-now')"
      >
        <RefreshCw :size="14" :class="{ 'hp-spin': refreshBusy }" />
        <span>刷新</span>
      </button>
    </div>
  </header>
</template>
