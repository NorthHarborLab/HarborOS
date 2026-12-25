<script setup lang="ts">
import DateRangePicker from "@harbor/desktop-sdk/ui/DateRangePicker.vue";
import type { DatePreset } from "../definitions/dateRange";
import type { InvocationFilters } from "../definitions/types";

defineProps<{
  busy?: boolean;
  filters: InvocationFilters;
  modelOptions: string[];
  sceneOptions: string[];
  showStatus: boolean;
}>();
const emit = defineEmits<{
  apply: [];
  preset: [value: Exclude<DatePreset, "custom">];
  reset: [];
  update: [key: "endDate" | "model" | "scene" | "startDate" | "status", value: string];
}>();

const presets: Array<{ label: string; value: Exclude<DatePreset, "custom"> }> = [
  { label: "今天", value: "today" },
  { label: "昨天", value: "yesterday" },
  { label: "近 7 天", value: "last-7-days" },
  { label: "近 30 天", value: "last-30-days" },
];
</script>

<template>
  <section class="invocation-filter-bar" aria-label="调用筛选">
    <div class="date-filter-row">
      <div class="date-presets" aria-label="快捷日期">
        <button
          v-for="item in presets"
          :key="item.value"
          class="filter-chip"
          :class="{ active: filters.preset === item.value }"
          type="button"
          :disabled="busy"
          @click="emit('preset', item.value)"
        >
          {{ item.label }}
        </button>
        <button
          class="filter-chip"
          :class="{ active: filters.preset === 'custom' }"
          type="button"
          :disabled="busy"
          @click="emit('update', 'startDate', filters.startDate)"
        >
          自定义
        </button>
      </div>
      <div class="date-inputs">
        <DateRangePicker
          aria-label="调用日期范围"
          :start="filters.startDate"
          :end="filters.endDate"
          :disabled="busy"
          start-test-id="usage-from-date"
          end-test-id="usage-to-date"
          @update:start="emit('update', 'startDate', $event)"
          @update:end="emit('update', 'endDate', $event)"
        />
      </div>
      <span class="filter-scope">北京时间 · 当前账号</span>
    </div>
    <div class="dimension-filter-row">
      <label class="filter-field">
        <span>业务</span>
        <input
          list="invocation-scenes"
          placeholder="全部业务或历史编码"
          :value="filters.scene"
          :disabled="busy"
          @input="emit('update', 'scene', ($event.target as HTMLInputElement).value)"
        />
        <datalist id="invocation-scenes">
          <option v-for="item in sceneOptions" :key="item" :value="item" />
        </datalist>
      </label>
      <label class="filter-field">
        <span>模型</span>
        <input
          list="invocation-models"
          placeholder="全部模型或历史编码"
          :value="filters.model"
          :disabled="busy"
          @input="emit('update', 'model', ($event.target as HTMLInputElement).value)"
        />
        <datalist id="invocation-models">
          <option v-for="item in modelOptions" :key="item" :value="item" />
        </datalist>
      </label>
      <label v-if="showStatus" class="filter-field">
        <span>状态</span>
        <select
          aria-label="状态"
          :value="filters.status"
          :disabled="busy"
          @change="emit('update', 'status', ($event.target as HTMLSelectElement).value)"
        >
          <option value="">全部状态</option>
          <option value="pending">排队中</option>
          <option value="processing">执行中</option>
          <option value="succeeded">已完成</option>
          <option value="failed">失败</option>
          <option value="unknown">未知</option>
        </select>
      </label>
      <div class="filter-actions">
        <button
          class="button primary"
          type="button"
          data-testid="apply-invocation-filters"
          :disabled="busy"
          @click="emit('apply')"
        >
          {{ busy ? "查询中" : "查询" }}
        </button>
        <button class="button" type="button" :disabled="busy" @click="emit('reset')">重置</button>
      </div>
    </div>
  </section>
</template>
