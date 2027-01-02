<script setup lang="ts">
import { SlidersHorizontal } from "lucide-vue-next";
import { computed, ref, useId, watch } from "vue";
import {
  buildCronForDaily,
  buildCronForInterval,
  buildCronForMonthDay,
  buildCronFromWeekDays,
  describeCronExpression,
  extractCronSegments,
  getCronPresets,
  getNextCronOccurrences,
  validateCronExpression,
  WEEKDAY_LABELS_CN,
  type CronDialect,
} from "./cron";
import { formatUtcToDesktopDateTime, isValidIanaTimeZone, useDesktopTimeZone } from "./dateTime";

type BuilderMode = "interval" | "daily" | "weekly" | "monthly" | "fields";

const props = withDefaults(
  defineProps<{
    modelValue?: string | null;
    timeZone?: string | null;
    dialect?: CronDialect;
    disabled?: boolean;
    required?: boolean;
    placeholder?: string;
    ariaLabel?: string;
    inputId?: string;
    testId?: string;
    showNextRuns?: boolean;
  }>(),
  {
    modelValue: "",
    dialect: "quartz",
    disabled: false,
    required: false,
    ariaLabel: "Cron 表达式",
    showNextRuns: true,
  },
);

const emit = defineEmits<{
  "update:modelValue": [value: string];
  change: [value: string];
}>();

const fallbackId = useId();
const effectiveId = computed(() => props.inputId || `cron-input-${fallbackId}`);
const builderOpen = ref(false);
const mode = ref<BuilderMode>("daily");
const intervalUnit = ref<"minute" | "hour">("minute");
const intervalStep = ref(15);
const dailyHour = ref(2);
const dailyMinute = ref(0);
const weeklyDays = ref<number[]>([1]);
const monthDay = ref(1);
const segments = ref<string[]>(["0", "0", "2", "*", "*", "?"]);

const { resolvedTimeZone: desktopResolvedZone } = useDesktopTimeZone();

const currentValue = computed(() => props.modelValue ?? "");
const effectivePlaceholder = computed(
  () => props.placeholder ?? (props.dialect === "unix-5-6" ? "0 3 * * *" : "0 0 2 * * ?"),
);
const presets = computed(() => getCronPresets(props.dialect));

const validation = computed(() =>
  validateCronExpression(currentValue.value, { dialect: props.dialect }),
);

const effectiveTimeZone = computed(() => {
  if (props.timeZone && isValidIanaTimeZone(props.timeZone)) return props.timeZone.trim();
  return desktopResolvedZone.value;
});

const summaryText = computed(() => {
  if (!currentValue.value.trim()) return "";
  return describeCronExpression(currentValue.value, { dialect: props.dialect });
});

const nextRuns = computed(() => {
  if (!props.showNextRuns || !validation.value.valid) return [];
  return getNextCronOccurrences(currentValue.value, {
    timeZone: effectiveTimeZone.value,
    count: 3,
    dialect: props.dialect,
  });
});

const nextRunLabel = computed(() => {
  const first = nextRuns.value[0];
  if (!first) return "";
  const execText = formatUtcToDesktopDateTime(first, {
    timeZone: effectiveTimeZone.value,
    includeZoneLabel: false,
  });
  if (effectiveTimeZone.value !== desktopResolvedZone.value) {
    const userText = formatUtcToDesktopDateTime(first, {
      timeZone: desktopResolvedZone.value,
      includeZoneLabel: true,
    });
    return `${execText} (${effectiveTimeZone.value} · 您所在时区 ${userText})`;
  }
  return `${execText} (${effectiveTimeZone.value})`;
});

const segmentLabels = [
  { label: "秒", placeholder: "0" },
  { label: "分", placeholder: "0" },
  { label: "时", placeholder: "2" },
  { label: "日", placeholder: "*" },
  { label: "月", placeholder: "*" },
  { label: "周", placeholder: "?" },
] as const;

const weekDayOrder = [1, 2, 3, 4, 5, 6, 0] as const;

function emitValue(next: string) {
  emit("update:modelValue", next);
  emit("change", next);
}

function onTextInput(event: Event) {
  emitValue((event.target as HTMLInputElement).value);
}

function syncBuilderFromExpression(raw: string) {
  const parts = extractCronSegments(raw, props.dialect);
  segments.value = [...parts];
  const min = parts[1] ?? "0";
  const hour = parts[2] ?? "0";
  const parsedHour = /^\d+$/.test(hour) ? Number(hour) : dailyHour.value;
  const parsedMin = /^\d+$/.test(min) ? Number(min) : dailyMinute.value;
  dailyHour.value = Math.max(0, Math.min(23, parsedHour));
  dailyMinute.value = Math.max(0, Math.min(59, parsedMin));
  const minStep = /^\*\/(\d+)$/.exec(min);
  const hourStep = /^\*\/(\d+)$/.exec(hour);
  if (minStep && hour === "*") {
    intervalUnit.value = "minute";
    intervalStep.value = Math.max(1, Math.min(59, Number(minStep[1])));
  } else if (hourStep && min === "0") {
    intervalUnit.value = "hour";
    intervalStep.value = Math.max(1, Math.min(23, Number(hourStep[1])));
  }
  if (/^\d+$/.test(parts[3] ?? "")) {
    monthDay.value = Math.max(1, Math.min(31, Number(parts[3])));
  }
}

watch(builderOpen, (isOpen) => {
  if (isOpen) {
    syncBuilderFromExpression(currentValue.value);
  }
});

function applyPreset(expression: string) {
  if (props.disabled) return;
  emitValue(expression);
  syncBuilderFromExpression(expression);
}

function applyInterval() {
  emitValue(buildCronForInterval(intervalUnit.value, intervalStep.value, props.dialect));
}

function applyDaily() {
  emitValue(buildCronForDaily(dailyHour.value, dailyMinute.value, props.dialect));
}

function toggleWeekDay(day: number) {
  const exists = weeklyDays.value.includes(day);
  const next = exists ? weeklyDays.value.filter((d) => d !== day) : [...weeklyDays.value, day];
  weeklyDays.value = next.length ? next : [day];
  emitValue(
    buildCronFromWeekDays(weeklyDays.value, dailyHour.value, dailyMinute.value, props.dialect),
  );
}

function applyWeekly() {
  emitValue(
    buildCronFromWeekDays(weeklyDays.value, dailyHour.value, dailyMinute.value, props.dialect),
  );
}

function applyMonthly() {
  emitValue(
    buildCronForMonthDay(monthDay.value, dailyHour.value, dailyMinute.value, props.dialect),
  );
}

function onSegmentInput(index: number, value: string) {
  const next = [...segments.value];
  next[index] = value.trim() || "*";
  segments.value = next;
  emitValue(next.join(" "));
}
</script>

<template>
  <div class="mistyberry-cron-editor">
    <div class="mistyberry-cron-row">
      <input
        :id="effectiveId"
        :value="currentValue"
        type="text"
        autocomplete="off"
        spellcheck="false"
        class="mistyberry-cron-input"
        :class="{ 'is-invalid': currentValue.trim().length > 0 && !validation.valid }"
        :data-testid="testId"
        :aria-label="ariaLabel"
        :aria-invalid="(currentValue.trim().length > 0 && !validation.valid) || undefined"
        :placeholder="effectivePlaceholder"
        :disabled="disabled"
        :required="required"
        @input="onTextInput"
      />
      <button
        type="button"
        class="mistyberry-cron-toggle"
        :class="{ active: builderOpen }"
        :aria-expanded="builderOpen"
        :disabled="disabled"
        @click="builderOpen = !builderOpen"
      >
        <SlidersHorizontal :size="14" />
        <span>{{ builderOpen ? "收起" : "快捷配置" }}</span>
      </button>
    </div>

    <div v-if="builderOpen && !disabled" class="mistyberry-cron-panel">
      <div class="mistyberry-cron-presets" role="group" aria-label="常用 Cron 预设">
        <button
          v-for="preset in presets"
          :key="preset.id"
          type="button"
          class="mistyberry-cron-chip"
          :class="{ active: currentValue.trim() === preset.expression }"
          @click="applyPreset(preset.expression)"
        >
          {{ preset.label }}
        </button>
      </div>

      <div class="mistyberry-cron-modes" role="tablist" aria-label="可视化编辑模式">
        <button
          type="button"
          role="tab"
          class="mistyberry-cron-tab"
          :class="{ active: mode === 'interval' }"
          :aria-selected="mode === 'interval'"
          @click="mode = 'interval'"
        >
          按间隔
        </button>
        <button
          type="button"
          role="tab"
          class="mistyberry-cron-tab"
          :class="{ active: mode === 'daily' }"
          :aria-selected="mode === 'daily'"
          @click="mode = 'daily'"
        >
          每天
        </button>
        <button
          type="button"
          role="tab"
          class="mistyberry-cron-tab"
          :class="{ active: mode === 'weekly' }"
          :aria-selected="mode === 'weekly'"
          @click="mode = 'weekly'"
        >
          每周
        </button>
        <button
          type="button"
          role="tab"
          class="mistyberry-cron-tab"
          :class="{ active: mode === 'monthly' }"
          :aria-selected="mode === 'monthly'"
          @click="mode = 'monthly'"
        >
          每月
        </button>
        <button
          type="button"
          role="tab"
          class="mistyberry-cron-tab"
          :class="{ active: mode === 'fields' }"
          :aria-selected="mode === 'fields'"
          @click="mode = 'fields'"
        >
          分段微调
        </button>
      </div>

      <div v-if="mode === 'interval'" class="mistyberry-cron-builder-row">
        <span>每</span>
        <input
          v-model.number="intervalStep"
          type="number"
          class="mistyberry-cron-num"
          min="1"
          :max="intervalUnit === 'minute' ? 59 : 23"
          @change="applyInterval"
        />
        <select v-model="intervalUnit" class="mistyberry-cron-select" @change="applyInterval">
          <option value="minute">分钟</option>
          <option value="hour">小时</option>
        </select>
        <span>执行一次</span>
        <button type="button" class="mistyberry-cron-apply" @click="applyInterval">应用</button>
      </div>

      <div v-else-if="mode === 'daily'" class="mistyberry-cron-builder-row">
        <span>每天</span>
        <input
          v-model.number="dailyHour"
          type="number"
          class="mistyberry-cron-num"
          min="0"
          max="23"
          aria-label="小时"
          @change="applyDaily"
        />
        <span>时</span>
        <input
          v-model.number="dailyMinute"
          type="number"
          class="mistyberry-cron-num"
          min="0"
          max="59"
          aria-label="分钟"
          @change="applyDaily"
        />
        <span>分执行</span>
        <button type="button" class="mistyberry-cron-apply" @click="applyDaily">应用</button>
      </div>

      <div v-else-if="mode === 'weekly'" class="mistyberry-cron-weekly">
        <div class="mistyberry-cron-weekdays">
          <button
            v-for="day in weekDayOrder"
            :key="day"
            type="button"
            class="mistyberry-cron-chip"
            :class="{ active: weeklyDays.includes(day) }"
            :aria-pressed="weeklyDays.includes(day)"
            @click="toggleWeekDay(day)"
          >
            {{ WEEKDAY_LABELS_CN[day] }}
          </button>
        </div>
        <div class="mistyberry-cron-builder-row">
          <span>执行时间</span>
          <input
            v-model.number="dailyHour"
            type="number"
            class="mistyberry-cron-num"
            min="0"
            max="23"
            aria-label="小时"
            @change="applyWeekly"
          />
          <span>时</span>
          <input
            v-model.number="dailyMinute"
            type="number"
            class="mistyberry-cron-num"
            min="0"
            max="59"
            aria-label="分钟"
            @change="applyWeekly"
          />
          <span>分</span>
          <button type="button" class="mistyberry-cron-apply" @click="applyWeekly">应用</button>
        </div>
      </div>

      <div v-else-if="mode === 'monthly'" class="mistyberry-cron-builder-row">
        <span>每月第</span>
        <input
          v-model.number="monthDay"
          type="number"
          class="mistyberry-cron-num"
          min="1"
          max="31"
          aria-label="日期"
          @change="applyMonthly"
        />
        <span>日</span>
        <input
          v-model.number="dailyHour"
          type="number"
          class="mistyberry-cron-num"
          min="0"
          max="23"
          aria-label="小时"
          @change="applyMonthly"
        />
        <span>时</span>
        <input
          v-model.number="dailyMinute"
          type="number"
          class="mistyberry-cron-num"
          min="0"
          max="59"
          aria-label="分钟"
          @change="applyMonthly"
        />
        <span>分执行</span>
        <button type="button" class="mistyberry-cron-apply" @click="applyMonthly">应用</button>
      </div>

      <div v-else class="mistyberry-cron-fields-grid">
        <div v-for="(seg, idx) in segmentLabels" :key="seg.label" class="mistyberry-cron-seg">
          <span>{{ seg.label }}</span>
          <input
            :value="segments[idx]"
            type="text"
            class="mistyberry-cron-seg-input"
            :placeholder="idx === 5 && dialect === 'unix-5-6' ? '*' : seg.placeholder"
            @change="onSegmentInput(idx, ($event.target as HTMLInputElement).value)"
          />
        </div>
      </div>
    </div>

    <div v-if="currentValue.trim()" class="mistyberry-cron-meta">
      <p v-if="!validation.valid" class="mistyberry-cron-error" role="alert">
        {{ validation.error }}
      </p>
      <template v-else>
        <p class="mistyberry-cron-desc">{{ summaryText }}</p>
        <p v-if="showNextRuns && nextRunLabel" class="mistyberry-cron-next">
          预计下次：{{ nextRunLabel }}
        </p>
      </template>
    </div>
  </div>
</template>

<style scoped>
.mistyberry-cron-editor {
  display: grid;
  gap: 6px;
  min-width: 0;
  width: 100%;
}
.mistyberry-cron-row {
  display: flex;
  align-items: stretch;
  gap: 6px;
  min-width: 0;
}
.mistyberry-cron-input {
  flex: 1 1 auto;
  min-width: 0;
  width: 100%;
  min-height: 34px;
  padding: 0 10px;
  color: var(--text);
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  font-family: var(--font-mono);
  font-size: 13px;
  line-height: 1.4;
  transition:
    border-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out),
    background-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out);
}
.mistyberry-cron-input::placeholder {
  color: var(--text-subtle);
}
.mistyberry-cron-input:hover:not(:disabled) {
  border-color: color-mix(in srgb, var(--accent) 42%, var(--border-strong));
}
.mistyberry-cron-input:focus-visible {
  outline: none;
  border-color: var(--accent);
  box-shadow: 0 0 0 3px var(--focus-ring);
}
.mistyberry-cron-input.is-invalid {
  border-color: var(--danger);
}
.mistyberry-cron-input:disabled {
  color: var(--text-muted);
  background: var(--surface-muted);
  opacity: 0.72;
  cursor: not-allowed;
}
.mistyberry-cron-toggle {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  flex: none;
  min-height: 34px;
  padding: 0 10px;
  color: var(--text);
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  font-size: 12px;
  line-height: 1;
  white-space: nowrap;
  cursor: pointer;
  transition:
    background-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out),
    border-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out);
}
.mistyberry-cron-toggle > svg {
  display: block;
  flex: none;
}
.mistyberry-cron-toggle:hover:not(:disabled) {
  background: var(--control-hover);
}
.mistyberry-cron-toggle.active {
  color: var(--accent-text);
  background: var(--accent-soft);
  border-color: var(--accent-border);
}
.mistyberry-cron-toggle:disabled {
  opacity: 0.45;
  cursor: not-allowed;
}
.mistyberry-cron-panel {
  display: grid;
  gap: 10px;
  padding: 10px;
  background: var(--surface-muted);
  border: 1px solid var(--border);
  border-radius: 6px;
}
.mistyberry-cron-presets,
.mistyberry-cron-weekdays {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}
.mistyberry-cron-chip {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-height: 26px;
  padding: 0 8px;
  color: var(--text);
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  font-size: 12px;
  line-height: 1;
  white-space: nowrap;
  cursor: pointer;
}
.mistyberry-cron-chip:hover {
  background: var(--control-hover);
}
.mistyberry-cron-chip.active {
  color: var(--accent-text);
  background: var(--accent-soft);
  border-color: var(--accent-border);
  font-weight: 500;
}
.mistyberry-cron-modes {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
  padding-bottom: 6px;
  border-bottom: 1px solid var(--border);
}
.mistyberry-cron-tab {
  min-height: 26px;
  padding: 0 10px;
  color: var(--text-muted);
  background: transparent;
  border: 1px solid transparent;
  border-radius: 4px;
  font-size: 12px;
  cursor: pointer;
}
.mistyberry-cron-tab:hover {
  color: var(--text);
  background: var(--control-hover);
}
.mistyberry-cron-tab.active {
  color: var(--text-strong);
  background: var(--control);
  border-color: var(--border-strong);
  font-weight: 600;
}
.mistyberry-cron-weekly {
  display: grid;
  gap: 8px;
}
.mistyberry-cron-builder-row {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 6px;
  font-size: 12px;
  color: var(--text);
}
.mistyberry-cron-num,
.mistyberry-cron-select,
.mistyberry-cron-seg-input {
  min-height: 30px;
  padding: 0 8px;
  color: var(--text);
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  font-size: 12px;
  font-variant-numeric: tabular-nums;
}
.mistyberry-cron-editor .mistyberry-cron-panel input.mistyberry-cron-num {
  width: 64px;
  min-width: 64px;
  flex: none;
}
.mistyberry-cron-apply {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-height: 28px;
  padding: 0 10px;
  color: var(--accent-text);
  background: var(--accent-soft);
  border: 1px solid var(--accent-border);
  border-radius: 4px;
  font-size: 12px;
  line-height: 1;
  cursor: pointer;
}
.mistyberry-cron-apply:hover {
  border-color: var(--accent);
}
.mistyberry-cron-fields-grid {
  display: grid;
  grid-template-columns: repeat(6, minmax(0, 1fr));
  gap: 6px;
}
.mistyberry-cron-seg {
  display: grid;
  gap: 4px;
  font-size: 11px;
  color: var(--text-muted);
}
.mistyberry-cron-seg-input {
  width: 100%;
  min-width: 0;
  font-family: var(--font-mono);
  text-align: center;
}
.mistyberry-cron-meta {
  display: grid;
  gap: 2px;
}
.mistyberry-cron-desc,
.mistyberry-cron-next,
.mistyberry-cron-error {
  margin: 0;
  font-size: 12px;
  line-height: 1.45;
  font-variant-numeric: tabular-nums;
}
.mistyberry-cron-desc {
  color: var(--text);
}
.mistyberry-cron-next {
  color: var(--text-muted);
}
.mistyberry-cron-error {
  color: var(--danger);
}
@media (max-width: 560px) {
  .mistyberry-cron-fields-grid {
    grid-template-columns: repeat(3, minmax(0, 1fr));
  }
}
</style>
