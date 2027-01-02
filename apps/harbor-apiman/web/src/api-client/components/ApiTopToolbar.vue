<script setup lang="ts">
import { t } from "../locale";
import {
  FileDown,
  FileUp,
  PanelLeftClose,
  PanelLeftOpen,
  Plus,
  Radio,
  RefreshCw,
  SlidersHorizontal,
} from "lucide-vue-next";
import type { DesktopApiEnvironment } from "../definitions/types";

defineProps<{
  sidebarCollapsed: boolean;
  environments: DesktopApiEnvironment[];
  activeEnvironmentId: string | null;
  refreshBusy: boolean;
}>();

const emit = defineEmits<{
  "toggle-sidebar": [];
  "new-http-tab": [];
  "new-stream-tab": [];
  "update:active-environment-id": [id: string | null];
  "open-env-modal": [];
  "open-import-modal": [];
  "open-export-modal": [];
  refresh: [];
}>();

function handleEnvChange(event: Event): void {
  const value = (event.target as HTMLSelectElement).value;
  emit("update:active-environment-id", value ? value : null);
}
</script>

<template>
  <header class="ac-toolbar" role="toolbar" :aria-label="t('MistyBerry ApiMan 上下文工具栏')">
    <button
      type="button"
      class="button ac-icon-btn"
      :aria-label="sidebarCollapsed ? t('展开导航栏') : t('收起导航栏')"
      @click="emit('toggle-sidebar')"
    >
      <PanelLeftOpen v-if="sidebarCollapsed" :size="16" />
      <PanelLeftClose v-else :size="16" />
    </button>

    <button
      type="button"
      class="button"
      data-testid="new-http-tab-btn"
      @click="emit('new-http-tab')"
    >
      <Plus :size="14" />
      <span>{{ t("新建 HTTP 请求") }}</span>
    </button>

    <button
      type="button"
      class="button"
      data-testid="new-stream-tab-btn"
      @click="emit('new-stream-tab')"
    >
      <Radio :size="14" />
      <span>{{ t("新建 SSE / WS 调试") }}</span>
    </button>

    <div class="ac-toolbar-right">
      <div class="ac-env-select-group">
        <select
          class="ac-compact-select"
          :value="activeEnvironmentId ?? ''"
          :aria-label="t('当前调试环境')"
          data-testid="active-env-select"
          @change="handleEnvChange"
        >
          <option value="">{{ t("无环境（直连）") }}</option>
          <option v-for="env in environments" :key="env.id" :value="env.id">
            {{ t("环境：") }}{{ env.name }} ({{ env.variables.length }})
          </option>
        </select>

        <button
          type="button"
          class="button"
          data-testid="manage-env-btn"
          @click="emit('open-env-modal')"
        >
          <SlidersHorizontal :size="14" />
          <span>{{ t("管理环境变量") }}</span>
        </button>
      </div>

      <button
        type="button"
        class="button"
        :aria-description="t('从粘贴文本或授权的 .http 文件导入集合')"
        @click="emit('open-import-modal')"
      >
        <FileUp :size="14" />
        <span>{{ t("导入 .http") }}</span>
      </button>

      <button
        type="button"
        class="button"
        :aria-description="t('导出请求集合为标准 .http 脚本')"
        @click="emit('open-export-modal')"
      >
        <FileDown :size="14" />
        <span>{{ t("导出 .http") }}</span>
      </button>

      <button
        type="button"
        class="button"
        :disabled="refreshBusy"
        :aria-description="t('刷新请求集合、环境与最近历史记录')"
        @click="emit('refresh')"
      >
        <RefreshCw :size="14" :class="{ 'ac-spin': refreshBusy }" />
        <span>{{ t("刷新") }}</span>
      </button>
    </div>
  </header>
</template>
