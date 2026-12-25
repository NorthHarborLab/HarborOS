<script setup lang="ts">
import { ref } from "vue";
import { X, RotateCcw } from "lucide-vue-next";
import type { ActiveFilterItem } from "./activeFilters";

const props = defineProps<{
  items: readonly ActiveFilterItem[];
  disabled?: boolean;
  onChange: () => Promise<void> | void;
}>();
const busy = ref(false);
const error = ref("");

async function clear(items: readonly ActiveFilterItem[]): Promise<void> {
  if (busy.value || props.disabled) return;
  busy.value = true;
  error.value = "";
  try {
    for (const item of items) item.clear();
    await props.onChange();
  } catch {
    error.value = "筛选已更新，但加载失败，请刷新表格重试";
  } finally {
    busy.value = false;
  }
}
</script>

<template>
  <div
    v-if="items.length || error"
    class="desktop-active-filters"
    aria-label="当前筛选条件"
    :aria-busy="busy"
  >
    <span v-if="items.length" class="desktop-active-filters__label">已选条件</span>
    <span v-for="item in items" :key="item.key" class="desktop-active-filters__item">
      <span class="desktop-active-filters__text">{{ item.label }}：{{ item.value }}</span>
      <button
        type="button"
        :disabled="busy || disabled"
        :aria-label="`删除筛选条件：${item.label}`"
        @click="clear([item])"
      >
        <X :size="13" aria-hidden="true" />
      </button>
    </span>
    <button
      v-if="items.length"
      class="desktop-active-filters__reset"
      type="button"
      :disabled="busy || disabled"
      @click="clear([...items])"
    >
      <RotateCcw :size="13" aria-hidden="true" />重置筛选
    </button>
    <span v-if="error" role="alert">{{ error }}</span>
  </div>
</template>

<style scoped>
.desktop-active-filters {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 6px;
  padding: 6px 0;
  min-width: 0;
  max-height: 132px;
  overflow: auto;
  font-size: 12px;
  color: var(--text);
}
.desktop-active-filters__label {
  color: var(--text-muted);
}
.desktop-active-filters__item {
  display: inline-flex;
  align-items: center;
  max-width: 100%;
  min-width: 0;
  border: 1px solid var(--border);
  border-radius: 4px;
  background: var(--surface-muted);
}
.desktop-active-filters__text {
  min-width: 0;
  max-width: 360px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  padding: 4px 6px;
}
.desktop-active-filters button {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 4px;
  flex-shrink: 0;
  min-height: 26px;
  padding: 4px 6px;
  border: 0;
  border-radius: 4px;
  background: transparent;
  color: inherit;
  cursor: pointer;
  font: inherit;
}
.desktop-active-filters button:hover {
  color: var(--accent-text);
  background: var(--control-hover);
}
.desktop-active-filters button:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: -2px;
}
.desktop-active-filters button:disabled {
  opacity: 0.55;
  cursor: not-allowed;
}
.desktop-active-filters .desktop-active-filters__reset {
  color: var(--accent-text);
}
</style>
