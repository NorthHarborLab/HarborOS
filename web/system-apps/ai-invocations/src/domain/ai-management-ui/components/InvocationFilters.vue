<script setup lang="ts">
import type { DateRange, DateRangePreset } from "@mistyberry/desktop-sdk/ui/calendarPicker";
import DateRangePicker from "@mistyberry/desktop-sdk/ui/DateRangePicker.vue";
import { RotateCcw } from "lucide-vue-next";
import { computed } from "vue";
import { presetDateRange, type DatePreset } from "../definitions/dateRange";
import type { InvocationFilters } from "../definitions/types";

const props = defineProps<{
  busy?: boolean;
  filters: InvocationFilters;
  modelOptions: string[];
  showStatus: boolean;
}>();

const emit = defineEmits<{
  dateChange: [range: { startDate: string; endDate: string; preset: DatePreset }];
  reset: [];
  update: [key: "model" | "status", value: string];
}>();

const presetIds: Array<{ id: Exclude<DatePreset, "custom">; label: string }> = [
  { id: "today", label: "今天" },
  { id: "yesterday", label: "昨天" },
  { id: "last-7-days", label: "近 7 天" },
  { id: "last-30-days", label: "近 30 天" },
];

const datePresets: DateRangePreset[] = presetIds.map((item) => ({
  id: item.id,
  label: item.label,
  range: () => {
    const next = presetDateRange(item.id);
    return [next.startDate, next.endDate];
  },
}));

const resolvedModelOptions = computed(() => {
  const unique = new Set(props.modelOptions);
  if (props.filters.model) unique.add(props.filters.model);
  return [...unique].sort((left, right) => left.localeCompare(right));
});

function onDateRangeChange(value: DateRange, presetId?: string): void {
  const [startDate, endDate] = value;
  if (!startDate || !endDate) return;
  const matchedPreset = presetIds.some((item) => item.id === presetId)
    ? (presetId as Exclude<DatePreset, "custom">)
    : "custom";
  emit("dateChange", {
    startDate,
    endDate,
    preset: matchedPreset,
  });
}
</script>

<template>
  <section class="invocation-filter-bar" aria-label="调用筛选">
    <div class="filter-toolbar-row">
      <div class="date-inputs">
        <DateRangePicker
          aria-label="调用日期范围"
          :active-preset-id="filters.preset === 'custom' ? undefined : filters.preset"
          :clearable="false"
          :disabled="busy"
          :end="filters.endDate"
          :presets="datePresets"
          :start="filters.startDate"
          end-test-id="usage-to-date"
          start-test-id="usage-from-date"
          @change="onDateRangeChange"
        />
      </div>

      <label class="filter-field filter-field--model">
        <span>模型</span>
        <select
          aria-label="模型"
          data-testid="filter-model-select"
          :disabled="busy"
          :value="filters.model"
          @change="emit('update', 'model', ($event.target as HTMLSelectElement).value)"
        >
          <option value="">全部模型</option>
          <option v-for="item in resolvedModelOptions" :key="item" :value="item">{{ item }}</option>
        </select>
      </label>

      <label v-if="showStatus" class="filter-field filter-field--status">
        <span>状态</span>
        <select
          aria-label="状态"
          data-testid="filter-status-select"
          :disabled="busy"
          :value="filters.status"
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

      <button
        class="button filter-reset-btn"
        data-testid="reset-invocation-filters"
        type="button"
        :disabled="busy"
        @click="emit('reset')"
      >
        <RotateCcw :size="14" aria-hidden="true" />
        <span>重置</span>
      </button>

      <span class="filter-scope" :class="{ busy }">
        {{ busy ? "正在同步…" : "北京时间 · 当前账号" }}
      </span>
    </div>
  </section>
</template>
