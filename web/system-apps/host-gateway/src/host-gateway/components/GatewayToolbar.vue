<script setup lang="ts">
import { computed } from "vue";
import {
  Package,
  Plus,
  RefreshCw,
  Upload,
  ShieldPlus,
  ShieldCheck,
  RotateCw,
} from "lucide-vue-next";
import type { Dialog, Engine, Overview, Tab } from "../definitions/types";
import { engines } from "../definitions/constants";

const props = defineProps<{
  overview: Overview;
  activeTab: Tab;
  canManage: boolean;
  busy: boolean;
  engine: Engine;
}>();
const emit = defineEmits<{
  open: [dialog: Dialog];
  selectEngine: [engine: Engine];
  packages: [];
  apply: [];
  refresh: [];
}>();
const status = computed(() =>
  (Object.entries(engines) as [Engine, string][]).map(([key, label]) => {
    const installed = props.overview[`${key}Installed`];
    const active = installed && props.overview[`${key}Active`];
    const version = props.overview[`${key}Version`];
    return {
      key,
      label: key === "builtin" ? "内置 (.NET)" : label,
      fullLabel: label,
      version,
      active,
      installed,
      text: !installed ? "未安装" : active ? "运行中" : "就绪",
    };
  }),
);
const missing = computed(() => !props.overview.caddyInstalled || !props.overview.nginxInstalled);
</script>
<template>
  <header class="toolbar">
    <div class="engine-badges" role="group" aria-label="切换目标引擎">
      <button
        v-for="item in status"
        :key="item.key"
        type="button"
        class="badge engine-chip"
        :class="{
          active: engine === item.key,
          success: item.active,
          warning: !item.active && item.installed && item.key !== 'builtin',
        }"
        :aria-pressed="engine === item.key"
        :aria-description="item.version || item.fullLabel"
        @click="emit('selectEngine', item.key)"
      >
        {{ item.label }} · {{ item.text }}
      </button>
    </div>
    <button
      v-if="missing"
      aria-label="软件包管理"
      class="button"
      type="button"
      @click="emit('packages')"
    >
      <Package :size="16" /><span>软件包管理</span>
    </button>
    <span class="spacer" />
    <template v-if="canManage">
      <button
        v-if="activeTab === 'sites'"
        class="button primary"
        type="button"
        :disabled="busy"
        @click="emit('open', { kind: 'site' })"
      >
        <Plus :size="16" />新建反代站点
      </button>
      <template v-else-if="activeTab === 'certificates'">
        <button
          aria-label="申请 ACME 证书"
          class="button primary"
          type="button"
          :disabled="busy"
          @click="emit('open', { kind: 'acme' })"
        >
          <ShieldCheck :size="16" /><span>ACME 证书</span>
        </button>
        <button
          aria-label="生成自签名证书"
          class="button"
          type="button"
          :disabled="busy"
          @click="emit('open', { kind: 'generate' })"
        >
          <ShieldPlus :size="16" /><span>自签名</span>
        </button>
        <button
          aria-label="导入 PEM 证书"
          class="button"
          type="button"
          :disabled="busy"
          @click="emit('open', { kind: 'import' })"
        >
          <Upload :size="16" /><span>导入 PEM</span>
        </button>
      </template>
    </template>
    <button v-if="canManage" class="button" type="button" :disabled="busy" @click="emit('apply')">
      <RotateCw :size="16" />应用 {{ engine === "builtin" ? "内置引擎" : engines[engine] }}
    </button>
    <button
      aria-label="刷新"
      class="button"
      type="button"
      :disabled="busy"
      @click="emit('refresh')"
    >
      <RefreshCw :size="16" /><span>刷新</span>
    </button>
  </header>
</template>
