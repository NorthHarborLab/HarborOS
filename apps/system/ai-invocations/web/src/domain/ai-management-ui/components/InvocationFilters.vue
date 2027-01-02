<script setup lang="ts">
import type { DateRange, DateRangePreset } from "@mistyberry/desktop-sdk/ui/calendarPicker";
import DateRangePicker from "@mistyberry/desktop-sdk/ui/DateRangePicker.vue";
import { RotateCcw } from "lucide-vue-next";
import { computed } from "vue";
import { presetDateRange, type DatePreset } from "../definitions/dateRange";
import type { InvocationFilters } from "../definitions/types";
import { t, useScopeStatusText } from "../i18n";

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

const { scopeText } = useScopeStatusText();

const presetIds = [
  "today",
  "yesterday",
  "last-7-days",
  "last-30-days",
] as const satisfies ReadonlyArray<Exclude<DatePreset, "custom">>;

const datePresets = computed<DateRangePreset[]>(() => [
  {
    id: "today",
    label: t("filters.today"),
    range: () => {
      const next = presetDateRange("today");
      return [next.startDate, next.endDate];
    },
  },
  {
    id: "yesterday",
    label: t("filters.yesterday"),
    range: () => {
      const next = presetDateRange("yesterday");
      return [next.startDate, next.endDate];
    },
  },
  {
    id: "last-7-days",
    label: t("filters.last7Days"),
    range: () => {
      const next = presetDateRange("last-7-days");
      return [next.startDate, next.endDate];
    },
  },
  {
    id: "last-30-days",
    label: t("filters.last30Days"),
    range: () => {
      const next = presetDateRange("last-30-days");
      return [next.startDate, next.endDate];
    },
  },
]);

const resolvedModelOptions = computed(() => {
  const unique = new Set(props.modelOptions);
  if (props.filters.model) unique.add(props.filters.model);
  return [...unique].sort((left, right) => left.localeCompare(right));
});

function onDateRangeChange(value: DateRange, presetId?: string): void {
  const [startDate, endDate] = value;
  if (!startDate || !endDate) return;
  const matchedPreset = presetIds.some((id) => id === presetId)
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
  <section class="invocation-filter-bar" :aria-label="t('filters.ariaLabel')">
    <div class="filter-toolbar-row">
      <div class="date-inputs">
        <DateRangePicker
          :aria-label="t('filters.dateRangeAria')"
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
        <span>{{ t("filters.model") }}</span>
        <select
          :aria-label="t('filters.model')"
          data-testid="filter-model-select"
          :disabled="busy"
          :value="filters.model"
          @change="emit('update', 'model', ($event.target as HTMLSelectElement).value)"
        >
          <option value="">{{ t("filters.allModels") }}</option>
          <option v-for="item in resolvedModelOptions" :key="item" :value="item">{{ item }}</option>
        </select>
      </label>

      <label v-if="showStatus" class="filter-field filter-field--status">
        <span>{{ t("filters.status") }}</span>
        <select
          :aria-label="t('filters.status')"
          data-testid="filter-status-select"
          :disabled="busy"
          :value="filters.status"
          @change="emit('update', 'status', ($event.target as HTMLSelectElement).value)"
        >
          <option value="">{{ t("filters.allStatuses") }}</option>
          <option value="pending">{{ t("status.pending") }}</option>
          <option value="processing">{{ t("status.processing") }}</option>
          <option value="succeeded">{{ t("status.succeeded") }}</option>
          <option value="failed">{{ t("status.failed") }}</option>
          <option value="unknown">{{ t("status.unknown") }}</option>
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
        <span>{{ t("common.reset") }}</span>
      </button>

      <span class="filter-scope" :class="{ busy }">
        {{ busy ? t("common.syncing") : scopeText }}
      </span>
    </div>
  </section>
</template>
