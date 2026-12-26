<script setup lang="ts">
import { computed, ref, useId, watch } from "vue";
import {
  CalendarDays,
  ChevronLeft,
  ChevronRight,
  ChevronsLeft,
  ChevronsRight,
  X,
} from "lucide-vue-next";
import {
  calendarMonth,
  inCalendarBounds,
  localToday,
  matchDateRangePreset,
  orderedRange,
  resolveDateRangePreset,
  validCalendarValue,
  type DateRange,
  type DateRangePickerProps,
  type DateRangePreset,
} from "./calendarPicker";
import { useCalendarPopover } from "./useCalendarPopover";

defineOptions({ inheritAttrs: false });
const props = defineProps<
  Omit<DateRangePickerProps, "modelValue"> & { range?: boolean; modelValue?: string | DateRange }
>();
const emit = defineEmits<{ commit: [value: DateRange, presetId?: string] }>();
const { root, panel, portal, show, close } = useCalendarPopover();
const panelId = useId();
const timed = computed(() => props.mode === "datetime" || props.enableTime);
const label = computed(() => props.ariaLabel || (props.range ? "日期区间" : "日期"));
const hasPresets = computed(() => Boolean(props.range && props.presets?.length));
const matchedPreset = computed(() =>
  props.range
    ? matchDateRangePreset(props.presets, props.start, props.end, props.activePresetId)
    : undefined,
);
const today = ref("");
const month = ref("");
const months = computed(() =>
  props.range
    ? [calendarMonth(month.value, 0), calendarMonth(month.value, 1)]
    : [calendarMonth(month.value, 0)],
);
const weekdays = ["日", "一", "二", "三", "四", "五", "六"];
const startDay = ref("");
const endDay = ref("");
const preview = ref("");
const pickingEnd = ref(false);
const startTime = ref("");
const endTime = ref("");
const selection = computed<DateRange>(() =>
  pickingEnd.value && preview.value
    ? orderedRange(startDay.value, preview.value)
    : [startDay.value, endDay.value],
);
const startValue = computed(() =>
  timed.value ? startDay.value + "T" + startTime.value : startDay.value,
);
const endValue = computed(() => (timed.value ? endDay.value + "T" + endTime.value : endDay.value));
const valid = (value: string) => validCalendarValue(value, timed.value, props.min, props.max);
const complete = computed(
  () => valid(startValue.value) && (!props.range || (!pickingEnd.value && valid(endValue.value))),
);
const text = ref("");
watch(
  () => props.start,
  (value) => {
    text.value = value ?? "";
  },
  { immediate: true },
);
watch(
  () => props.disabled,
  (disabled) => {
    if (disabled) close();
  },
);

function toggle() {
  if (props.disabled) return;
  if (portal.value) return close();
  today.value = localToday();
  startDay.value = props.start?.slice(0, 10) ?? "";
  endDay.value = props.end?.slice(0, 10) ?? "";
  startTime.value = props.start?.slice(11, 16) || "00:00";
  endTime.value = props.end?.slice(11, 16) || "23:59";
  pickingEnd.value = false;
  preview.value = "";
  const initial = startDay.value || endDay.value || today.value;
  const day = validCalendarValue(initial, false) ? initial : today.value;
  const bounded =
    props.min && day < props.min.slice(0, 10)
      ? props.min
      : props.max && day > props.max.slice(0, 10)
        ? props.max
        : day;
  month.value = validCalendarValue(bounded.slice(0, 10), false)
    ? bounded.slice(0, 7)
    : today.value.slice(0, 7);
  if (props.range && month.value === "9999-12") month.value = "9999-11";
  void show();
}
function navigate(offset: number) {
  const next = calendarMonth(month.value, offset).key;
  if (next >= "0001-01" && next <= (props.range ? "9999-11" : "9999-12")) month.value = next;
}
function choose(day: string) {
  if (!props.range) startDay.value = day;
  else if (!pickingEnd.value) {
    startDay.value = day;
    endDay.value = "";
    preview.value = "";
    pickingEnd.value = true;
    return;
  } else {
    [startDay.value, endDay.value] = orderedRange(startDay.value, day);
    pickingEnd.value = false;
  }
  if (!timed.value) confirm();
}
function confirm() {
  if (!complete.value) return;
  emit(
    "commit",
    props.range ? orderedRange(startValue.value, endValue.value) : [startValue.value, ""],
  );
  close(true);
}
function isPresetActive(preset: DateRangePreset): boolean {
  if (pickingEnd.value) return false;
  if (props.activePresetId) {
    return (
      props.activePresetId === preset.id &&
      startDay.value === (props.start?.slice(0, 10) ?? "") &&
      endDay.value === (props.end?.slice(0, 10) ?? "")
    );
  }
  const [from, to] = resolveDateRangePreset(preset);
  return startDay.value === from.slice(0, 10) && endDay.value === to.slice(0, 10);
}
function choosePreset(preset: DateRangePreset) {
  const [from, to] = resolveDateRangePreset(preset);
  startDay.value = from.slice(0, 10);
  endDay.value = to.slice(0, 10);
  pickingEnd.value = false;
  preview.value = "";
  if (timed.value) {
    startTime.value = from.slice(11, 16) || "00:00";
    endTime.value = to.slice(11, 16) || "23:59";
    if (validCalendarValue(startDay.value, false)) {
      month.value = startDay.value.slice(0, 7);
      if (props.range && month.value === "9999-12") month.value = "9999-11";
    }
    if (valid(startValue.value) && valid(endValue.value)) {
      emit("commit", orderedRange(startValue.value, endValue.value), preset.id);
      close(true);
    }
    return;
  }
  emit("commit", [startDay.value, endDay.value], preset.id);
  close(true);
}
function clear() {
  text.value = "";
  emit("commit", ["", ""]);
  close(true);
}
function input(event: Event) {
  if (!(event.target instanceof HTMLInputElement)) return;
  text.value = event.target.value;
  if (valid(text.value) || (props.clearable && !text.value)) emit("commit", [text.value, ""]);
}
function moveFocus(event: KeyboardEvent) {
  const target = event.target;
  if (!(target instanceof HTMLButtonElement)) return;
  const offsets: Record<string, number> = {
    ArrowLeft: -1,
    ArrowRight: 1,
    ArrowUp: -7,
    ArrowDown: 7,
  };
  const offset = offsets[event.key];
  if (!offset || !panel.value) return;
  event.preventDefault();
  const buttons = Array.from(
    panel.value.querySelectorAll<HTMLButtonElement>(".calendar-days button:enabled"),
  );
  const next = buttons[buttons.indexOf(target) + offset];
  next?.focus();
  if (next && pickingEnd.value) preview.value = next.getAttribute("aria-label") ?? "";
}
function dayClass(day: ReturnType<typeof calendarMonth>["days"][number]) {
  const [from, to] = selection.value;
  const selected = !day.outside && (day.value === from || day.value === to);
  const inside = !day.outside && props.range && from && day.value >= from && day.value <= to;
  return {
    outside: day.outside,
    selected,
    inside,
    today: !day.outside && day.value === today.value,
    first: inside && (day.day === 1 || day.value === from),
    last: inside && (day.last || day.value === to),
  };
}
</script>

<template>
  <div ref="root" class="calendar-input" :class="{ disabled, open: portal }" @click="toggle">
    <CalendarDays :size="16" aria-hidden="true" />
    <button
      v-if="range"
      type="button"
      class="calendar-trigger"
      v-bind="$attrs"
      :aria-label="label"
      :disabled="disabled"
      aria-haspopup="dialog"
      :aria-expanded="Boolean(portal)"
      :aria-controls="portal ? panelId : undefined"
    >
      <span v-if="matchedPreset" class="calendar-preset-badge">{{ matchedPreset.label }}</span>
      <span class="calendar-range-dates">
        <span :data-testid="startTestId" :class="{ empty: !start }">{{
          start?.replace("T", " ") || placeholderStart || placeholder || "开始日期"
        }}</span>
        <span aria-hidden="true">—</span>
        <span :data-testid="endTestId" :class="{ empty: !end }">{{
          end?.replace("T", " ") || placeholderEnd || placeholder || "结束日期"
        }}</span>
      </span>
    </button>
    <input
      v-else
      type="text"
      class="calendar-trigger"
      v-bind="$attrs"
      :aria-label="label"
      :value="text"
      :placeholder="placeholder || (timed ? '选择日期和时间' : '选择日期')"
      :disabled="disabled"
      aria-haspopup="dialog"
      :aria-expanded="Boolean(portal)"
      :aria-controls="portal ? panelId : undefined"
      autocomplete="off"
      @input="input"
      @blur="text = start ?? ''"
      @keydown.down.prevent="toggle"
      @keydown.enter.prevent="toggle"
    />
    <button
      v-if="clearable && !disabled && (start || end)"
      type="button"
      class="calendar-clear"
      aria-label="清空日期"
      @click.stop="clear"
    >
      <X :size="14" />
    </button>
  </div>
  <Teleport v-if="portal" :to="portal">
    <div
      ref="panel"
      :id="panelId"
      class="calendar-panel"
      :class="{ dual: range, 'with-presets': hasPresets }"
      role="dialog"
      :aria-label="label"
      popover="manual"
      @keydown.esc.stop.prevent="close(true)"
    >
      <div class="calendar-body">
        <div v-if="hasPresets" class="calendar-presets" role="group" aria-label="快捷日期">
          <button
            v-for="preset in presets"
            :key="preset.id"
            type="button"
            class="calendar-preset-btn"
            :class="{ active: isPresetActive(preset) }"
            :data-testid="`date-preset-${preset.id}`"
            @click="choosePreset(preset)"
          >
            {{ preset.label }}
          </button>
        </div>
        <div class="calendar-months">
          <div v-for="(page, index) in months" :key="index" class="calendar-month">
            <div class="calendar-navigation">
              <div v-if="!index" class="calendar-prev">
                <button type="button" aria-label="上一年" @click="navigate(-12)">
                  <ChevronsLeft :size="16" />
                </button>
                <button type="button" aria-label="上一月" @click="navigate(-1)">
                  <ChevronLeft :size="16" />
                </button>
              </div>
              <strong aria-live="polite">{{ page.title }}</strong>
              <div v-if="index === months.length - 1" class="calendar-next">
                <button type="button" aria-label="下一月" @click="navigate(1)">
                  <ChevronRight :size="16" />
                </button>
                <button type="button" aria-label="下一年" @click="navigate(12)">
                  <ChevronsRight :size="16" />
                </button>
              </div>
            </div>
            <div class="calendar-week">
              <span v-for="day in weekdays" :key="day">{{ day }}</span>
            </div>
            <div class="calendar-days" @keydown="moveFocus" @mouseleave="preview = ''">
              <button
                v-for="day in page.days"
                :key="day.value"
                type="button"
                :class="dayClass(day)"
                :aria-label="day.outside ? undefined : day.value"
                :aria-hidden="day.outside || undefined"
                :aria-pressed="!day.outside && selection.includes(day.value)"
                :aria-current="day.value === today && !day.outside ? 'date' : undefined"
                :disabled="day.outside || !inCalendarBounds(day.value, min, max)"
                @mouseenter="
                  pickingEnd &&
                  (preview = !day.outside && inCalendarBounds(day.value, min, max) ? day.value : '')
                "
                @click="choose(day.value)"
              >
                <span>{{ day.day }}</span>
              </button>
            </div>
          </div>
        </div>
      </div>
      <div v-if="timed" class="calendar-times">
        <label>{{ range ? "开始时间" : "时间" }}<input v-model="startTime" type="time" /></label>
        <template v-if="range"
          ><span>—</span><label>结束时间<input v-model="endTime" type="time" /></label
        ></template>
        <button type="button" class="button primary" :disabled="!complete" @click="confirm">
          确定
        </button>
      </div>
    </div>
  </Teleport>
</template>
<style scoped src="./calendarPicker.css"></style>
