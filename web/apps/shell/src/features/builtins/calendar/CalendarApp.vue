<script setup lang="ts">
import { createSnowflakeId } from "@desktop/core";
import type { StorageService } from "@desktop/contracts";
import {
  CalendarDays,
  ChevronLeft,
  ChevronRight,
  Pencil,
  Plus,
  Trash2,
  Triangle,
} from "lucide-vue-next";
import { computed, onBeforeUnmount, ref, watch } from "vue";
import type { StoredMemo } from "../memos/memoStore";
import {
  CALENDAR_SCHEDULE_PREFIX,
  CALENDAR_VIEW_KEY,
  deleteCalendarSchedule,
  loadAllCalendarSchedules,
  readCalendarViewState,
  writeCalendarSchedule,
  writeCalendarViewState,
  type StoredCalendarSchedule,
} from "./calendarStore";
import {
  createMonthDays,
  dateKey,
  formatChineseDate,
  parseDateKey,
  reminderDateKey,
  reminderTime,
  sameLocalDate,
  shiftMonth,
  toLocalDate,
  WEEKDAY_LABELS,
  yearPageStart,
  type CalendarDay,
} from "./calendar";
import { dayLabel } from "./dayLabel";

type PickerLevel = "day" | "month" | "year";
const props = defineProps<{
  compact?: boolean;
  embedded?: boolean;
  now?: Date;
  memos?: readonly StoredMemo[];
  selectedDate?: string;
  storage?: StorageService;
}>();
const emit = defineEmits<{ openMemo: [id: string]; selectDate: [date: string] }>();
const today = ref(toLocalDate(props.now ?? new Date()));
const initialSelected = parseDateKey(props.selectedDate) ?? today.value;
const selected = ref({ ...initialSelected });
const visible = ref({ year: initialSelected.year, month: initialSelected.month });
const level = ref<PickerLevel>("day");
const yearPage = ref(yearPageStart(today.value.year));
const flyout = computed(() => props.compact && !props.embedded);
const standalone = computed(() => !props.compact && !props.embedded);

const schedules = ref<StoredCalendarSchedule[]>([]);
const editingId = ref<string | null>(null);
const formOpen = ref(false);
const formTitle = ref("");
const formTime = ref("");
const formNotes = ref("");
const scheduleError = ref("");
let unsubscribeStorage: (() => void) | undefined;

async function reloadSchedules() {
  if (!props.storage) {
    schedules.value = [];
    return;
  }
  try {
    schedules.value = await loadAllCalendarSchedules(props.storage);
    scheduleError.value = "";
  } catch (reason) {
    scheduleError.value = reason instanceof Error ? reason.message : "读取日程失败";
  }
}

async function hydrateViewState() {
  if (!props.storage || !standalone.value || props.selectedDate) return;
  try {
    const view = await readCalendarViewState(props.storage);
    const parsed = parseDateKey(view?.selectedDate);
    if (parsed) {
      selected.value = parsed;
      visible.value = { year: parsed.year, month: parsed.month };
    }
  } catch {
    // Keep default today selection if persisted state cannot be parsed.
  }
}

watch(
  () => props.storage,
  (store) => {
    unsubscribeStorage?.();
    unsubscribeStorage = undefined;
    if (!store) {
      schedules.value = [];
      return;
    }
    unsubscribeStorage = store.onChange?.((event) => {
      if (event.key === "*" || event.key.startsWith(CALENDAR_SCHEDULE_PREFIX)) {
        void reloadSchedules();
      } else if (standalone.value && event.key === CALENDAR_VIEW_KEY) {
        void hydrateViewState();
      }
    });
    void reloadSchedules();
    void hydrateViewState();
  },
  { immediate: true },
);

onBeforeUnmount(() => {
  unsubscribeStorage?.();
});

const schedulesByDate = computed(() => {
  const grouped = new Map<string, StoredCalendarSchedule[]>();
  for (const item of schedules.value) {
    const rows = grouped.get(item.date);
    if (rows) rows.push(item);
    else grouped.set(item.date, [item]);
  }
  return grouped;
});

const selectedSchedules = computed(() => schedulesByDate.value.get(dateKey(selected.value)) ?? []);

function startCreateSchedule() {
  editingId.value = null;
  formTitle.value = "";
  formTime.value = "";
  formNotes.value = "";
  scheduleError.value = "";
  formOpen.value = true;
}

function startEditSchedule(item: StoredCalendarSchedule) {
  editingId.value = item.id;
  formTitle.value = item.title;
  formTime.value = item.time ?? "";
  formNotes.value = item.notes ?? "";
  scheduleError.value = "";
  formOpen.value = true;
}

function cancelScheduleForm() {
  formOpen.value = false;
  editingId.value = null;
  scheduleError.value = "";
}

async function saveSchedule() {
  if (!props.storage) return;
  const title = formTitle.value.trim();
  if (!title) {
    scheduleError.value = "请输入日程标题";
    return;
  }
  const nowIso = new Date().toISOString();
  const existing = editingId.value
    ? schedules.value.find((item) => item.id === editingId.value)
    : undefined;
  const id = existing?.id ?? `sch-${createSnowflakeId()}`;
  try {
    await writeCalendarSchedule(
      props.storage,
      {
        id,
        title: title.slice(0, 100),
        date: dateKey(selected.value),
        time: /^\d{2}:\d{2}$/.test(formTime.value) ? formTime.value : null,
        notes: formNotes.value.trim().slice(0, 1000),
        createdAt: existing?.createdAt ?? nowIso,
        updatedAt: nowIso,
      },
      existing?.revision ?? null,
    );
    cancelScheduleForm();
    await reloadSchedules();
  } catch (reason) {
    scheduleError.value = reason instanceof Error ? reason.message : "保存日程失败";
  }
}

async function removeSchedule(item: StoredCalendarSchedule) {
  if (!props.storage) return;
  try {
    await deleteCalendarSchedule(props.storage, item);
    if (editingId.value === item.id) cancelScheduleForm();
    await reloadSchedules();
  } catch (reason) {
    scheduleError.value = reason instanceof Error ? reason.message : "删除日程失败";
  }
}

function persistSelectedDate(key: string) {
  if (!props.storage || !standalone.value) return;
  void writeCalendarViewState(props.storage, { selectedDate: key }).catch(() => undefined);
}
const days = computed(() =>
  createMonthDays(visible.value.year, visible.value.month).map((day) => ({
    ...day,
    label: flyout.value ? dayLabel(day) : "",
  })),
);
const months = Array.from({ length: 12 }, (_, index) => index + 1);
const years = computed(() => Array.from({ length: 12 }, (_, index) => yearPage.value + index));
const title = computed(() => {
  if (level.value === "year") return `${yearPage.value} – ${yearPage.value + 11}`;
  const value =
    level.value === "day"
      ? `${visible.value.year} 年 ${visible.value.month} 月`
      : `${visible.value.year} 年`;
  return flyout.value ? value.replaceAll(" ", "") : value;
});
const selectedDetail = computed(() => formatChineseDate(selected.value));
const remindersByDate = computed(() => {
  const grouped = new Map<string, StoredMemo[]>();
  for (const memo of props.memos ?? []) {
    if (memo.completed) continue;
    const reminderAt =
      "reminderAt" in memo && typeof memo.reminderAt === "string" ? memo.reminderAt : null;
    const key = reminderDateKey(reminderAt);
    if (!key) continue;
    const rows = grouped.get(key);
    if (rows) rows.push(memo);
    else grouped.set(key, [memo]);
  }
  return grouped;
});
const selectedMemos = computed(() =>
  [...(remindersByDate.value.get(dateKey(selected.value)) ?? [])].sort((left, right) =>
    (left.reminderAt ?? "").localeCompare(right.reminderAt ?? ""),
  ),
);

watch(
  () => props.now,
  (value) => {
    if (!value) return;
    const next = toLocalDate(value);
    if (sameLocalDate(next, today.value)) return;
    if (sameLocalDate(selected.value, today.value)) selected.value = { ...next };
    if (visible.value.year === today.value.year && visible.value.month === today.value.month)
      visible.value = { year: next.year, month: next.month };
    today.value = next;
  },
);

watch(
  () => props.selectedDate,
  (value) => {
    const next = parseDateKey(value);
    if (!next || sameLocalDate(next, selected.value)) return;
    selected.value = next;
    visible.value = { year: next.year, month: next.month };
  },
);

function move(offset: number) {
  if (level.value === "day") visible.value = shiftMonth(visible.value, offset);
  else if (level.value === "month") visible.value.year += offset;
  else yearPage.value += offset * 12;
}
function openPicker() {
  if (level.value === "day") level.value = "month";
  else if (level.value === "month") {
    yearPage.value = yearPageStart(visible.value.year);
    level.value = "year";
  }
}
function choose(day: CalendarDay) {
  selected.value = { year: day.year, month: day.month, day: day.day };
  if (!day.inCurrentMonth) visible.value = { year: day.year, month: day.month };
  persistSelectedDate(day.key);
  emit("selectDate", day.key);
}
function chooseMonth(month: number) {
  visible.value.month = month;
  level.value = "day";
}
function chooseYear(year: number) {
  visible.value.year = year;
  level.value = "month";
}
function goToday() {
  today.value = toLocalDate(props.now ?? new Date());
  selected.value = { ...today.value };
  visible.value = { year: today.value.year, month: today.value.month };
  yearPage.value = yearPageStart(today.value.year);
  level.value = "day";
  const key = dateKey(today.value);
  persistSelectedDate(key);
  emit("selectDate", key);
}
function navigationLabel(direction: "previous" | "next") {
  if (level.value === "day") return direction === "previous" ? "上个月" : "下个月";
  const unit = level.value === "month" ? "年" : "12 年";
  return `${direction === "previous" ? "上一" : "下一"}${unit}`;
}
defineExpose({ goToday });
</script>

<template>
  <section class="calendar-app" :class="{ compact, embedded, flyout }">
    <header class="calendar-toolbar">
      <div class="calendar-heading">
        <h2>
          <button
            type="button"
            class="picker-title"
            :disabled="level === 'year'"
            :aria-label="level === 'day' ? '选择月份' : level === 'month' ? '选择年份' : '年份范围'"
            @click="openPicker"
          >
            {{ title }}
          </button>
        </h2>
      </div>
      <div class="calendar-actions">
        <button type="button" :aria-label="navigationLabel('previous')" @click="move(-1)">
          <Triangle v-if="flyout" :size="10" fill="currentColor" />
          <ChevronLeft v-else :size="18" />
        </button>
        <button v-if="!flyout" type="button" class="today-button" @click="goToday">今天</button>
        <button type="button" :aria-label="navigationLabel('next')" @click="move(1)">
          <Triangle v-if="flyout" class="next-arrow" :size="10" fill="currentColor" />
          <ChevronRight v-else :size="18" />
        </button>
      </div>
    </header>
    <div class="calendar-content">
      <div v-if="level === 'day'" class="calendar-grid" role="grid" :aria-label="title">
        <span
          v-for="weekday in WEEKDAY_LABELS"
          :key="weekday"
          class="weekday"
          role="columnheader"
          >{{ weekday }}</span
        >
        <button
          v-for="day in days"
          :key="day.key"
          type="button"
          class="day"
          :class="{
            outside: !day.inCurrentMonth,
            today: sameLocalDate(day, today),
            selected: sameLocalDate(day, selected),
            weekend: !flyout && day.weekday > 4,
          }"
          :aria-label="`${formatChineseDate(day)}${day.label}${remindersByDate.has(day.key) || schedulesByDate.has(day.key) ? '，有日程或备忘提醒' : ''}`"
          :aria-pressed="sameLocalDate(day, selected)"
          @click="choose(day)"
        >
          <span>{{ day.day }}</span>
          <small v-if="day.label">{{ day.label }}</small>
          <i
            v-if="remindersByDate.has(day.key) || schedulesByDate.has(day.key)"
            class="reminder-dot"
            aria-hidden="true"
          />
        </button>
      </div>
      <div v-else class="picker-grid" :aria-label="title">
        <button
          v-for="value in level === 'month' ? months : years"
          :key="value"
          type="button"
          :class="{
            current:
              level === 'month'
                ? value === today.month && visible.year === today.year
                : value === today.year,
            selected: level === 'month' ? value === visible.month : value === visible.year,
          }"
          :aria-label="level === 'month' ? `${value} 月` : `${value} 年`"
          @click="level === 'month' ? chooseMonth(value) : chooseYear(value)"
        >
          {{ level === "month" ? `${value} 月` : value }}
        </button>
      </div>
      <aside
        v-if="!flyout || selectedMemos.length || selectedSchedules.length"
        class="date-detail"
        aria-live="polite"
      >
        <div v-if="!flyout" class="date-detail-heading">
          <CalendarDays :size="22" />
          <div class="date-summary">
            <span>已选择</span><strong>{{ selectedDetail }}</strong>
          </div>
          <button
            v-if="storage && standalone && !formOpen"
            type="button"
            class="schedule-add-button"
            @click="startCreateSchedule"
          >
            <Plus :size="14" />添加日程
          </button>
        </div>

        <form v-if="formOpen && standalone" class="schedule-form" @submit.prevent="saveSchedule">
          <div class="schedule-form-row">
            <input
              v-model="formTitle"
              type="text"
              maxlength="100"
              placeholder="日程标题"
              aria-label="日程标题"
            />
            <input v-model="formTime" type="time" aria-label="日程时间" />
          </div>
          <input
            v-model="formNotes"
            type="text"
            maxlength="1000"
            placeholder="备注（可选）"
            aria-label="日程备注"
          />
          <p v-if="scheduleError" class="schedule-error" role="alert">{{ scheduleError }}</p>
          <div class="schedule-form-actions">
            <button type="button" class="schedule-btn" @click="cancelScheduleForm">取消</button>
            <button type="submit" class="schedule-btn primary">保存日程</button>
          </div>
        </form>

        <div v-if="selectedSchedules.length" class="agenda" aria-label="当天个人日程">
          <div v-for="item in selectedSchedules" :key="item.id" class="schedule-item">
            <time>{{ item.time || "全天" }}</time>
            <div class="schedule-item-copy">
              <strong>{{ item.title }}</strong>
              <small v-if="item.notes">{{ item.notes }}</small>
            </div>
            <div v-if="storage && !flyout" class="schedule-item-actions">
              <button
                type="button"
                class="icon-action"
                aria-label="编辑日程"
                @click="startEditSchedule(item)"
              >
                <Pencil :size="13" />
              </button>
              <button
                type="button"
                class="icon-action danger"
                aria-label="删除日程"
                @click="removeSchedule(item)"
              >
                <Trash2 :size="13" />
              </button>
            </div>
          </div>
        </div>

        <div v-if="selectedMemos.length" class="agenda" aria-label="当天备忘提醒">
          <button
            v-for="memo in selectedMemos"
            :key="memo.id"
            type="button"
            @click="emit('openMemo', memo.id)"
          >
            <time :datetime="memo.reminderAt ?? undefined">{{
              reminderTime(memo.reminderAt)
            }}</time>
            <span>{{ memo.title }}</span>
            <ChevronRight :size="14" aria-hidden="true" />
          </button>
        </div>
        <span
          v-if="!selectedMemos.length && !selectedSchedules.length && !formOpen"
          class="agenda-empty"
          >无日程或提醒</span
        >
      </aside>
    </div>
  </section>
</template>

<style scoped>
.calendar-app {
  box-sizing: border-box;
  display: flex;
  flex-direction: column;
  width: 100%;
  height: 100%;
  min-width: 0;
  min-height: 0;
  padding: 20px;
  overflow: auto;
  color: var(--text);
  background: var(--surface-muted);
}
.calendar-toolbar {
  display: flex;
  flex: 0 0 auto;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  margin-bottom: 16px;
}
.calendar-heading {
  min-width: 0;
}
h2 {
  margin: 0;
}
.picker-title {
  max-width: 100%;
  margin: 3px 0 0;
  padding: 2px 5px;
  color: var(--text-strong);
  font: inherit;
  font-weight: 600;
  font-size: 18px;
  white-space: nowrap;
  background: transparent;
  border: 0;
  border-radius: 4px;
  cursor: pointer;
}
.picker-title:not(:disabled):hover {
  color: var(--accent-text);
  background: var(--control-hover);
}
.picker-title:disabled {
  cursor: default;
}
.calendar-actions {
  display: flex;
  flex: 0 0 auto;
  gap: 6px;
}
.calendar-actions button {
  display: grid;
  min-width: 34px;
  height: 34px;
  padding: 0 9px;
  place-items: center;
  color: var(--text);
  background: var(--surface-elevated);
  border: 1px solid var(--border);
  border-radius: 6px;
  cursor: pointer;
}
.calendar-actions button:hover {
  color: var(--accent-text);
  background: var(--accent-subtle);
  border-color: var(--accent-border);
}
.calendar-actions .today-button {
  color: var(--accent-text);
}
.calendar-content {
  flex: 1 0 auto;
  display: grid;
  grid-template-rows: minmax(300px, 1fr) auto;
  min-width: 0;
  min-height: 0;
  overflow: hidden;
  background: var(--surface-elevated);
  border: 1px solid var(--border);
  border-radius: 8px;
  box-shadow: var(--shadow-soft);
}
.calendar-grid {
  display: grid;
  grid-template-columns: repeat(7, minmax(0, 1fr));
  grid-template-rows: 34px repeat(6, minmax(42px, 1fr));
  min-width: 0;
  min-height: 300px;
  padding: 10px;
}
.weekday {
  display: grid;
  place-items: center;
  color: var(--text-muted);
  font-size: 12px;
}
.day {
  position: relative;
  display: grid;
  min-width: 0;
  margin: 2px;
  place-items: center;
  color: var(--text);
  font: inherit;
  font-variant-numeric: tabular-nums;
  background: transparent;
  border: 1px solid transparent;
  border-radius: 6px;
  cursor: pointer;
}
.day:hover {
  background: var(--control-hover);
  border-color: var(--border);
}
.day.outside {
  color: var(--text-subtle);
}
.day.weekend:not(.outside) {
  color: var(--accent-text);
}
.day.today {
  color: var(--accent-text);
  font-weight: 650;
  background: var(--accent-subtle);
}
.day.selected {
  color: var(--on-accent);
  background: var(--accent);
  border-color: var(--accent);
}
.reminder-dot {
  position: absolute;
  bottom: 5px;
  width: 5px;
  height: 5px;
  background: currentColor;
  border-radius: 50%;
}
.picker-grid {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  grid-template-rows: repeat(3, minmax(70px, 1fr));
  gap: 6px;
  min-height: 300px;
  padding: 12px;
}
.picker-grid button {
  color: var(--text);
  font: inherit;
  font-variant-numeric: tabular-nums;
  background: transparent;
  border: 1px solid transparent;
  border-radius: 6px;
  cursor: pointer;
}
.picker-grid button:hover {
  color: var(--accent-text);
  background: var(--control-hover);
  border-color: var(--border);
}
.picker-grid button.current {
  color: var(--accent-text);
  background: var(--accent-subtle);
}
.picker-grid button.selected {
  color: var(--on-accent);
  background: var(--accent);
  border-color: var(--accent);
}
.date-detail {
  display: flex;
  flex-direction: column;
  align-items: stretch;
  gap: 8px;
  min-height: 58px;
  padding: 9px 16px;
  color: var(--accent-text);
  background: var(--accent-subtle);
  border-top: 1px solid var(--border);
}
.date-detail-heading {
  display: flex;
  align-items: center;
  gap: 11px;
}
.date-summary {
  display: grid;
  gap: 2px;
}
.date-summary span,
.agenda-empty {
  color: var(--text-muted);
  font-size: 12px;
}
.date-summary strong {
  font-weight: 560;
  font-size: 14px;
}
.agenda {
  max-height: 180px;
  overflow-y: auto;
  display: grid;
  min-width: 0;
  gap: 5px;
}
.agenda button {
  display: grid;
  grid-template-columns: auto minmax(0, 1fr) auto;
  align-items: center;
  width: 100%;
  min-width: 0;
  gap: 6px;
  padding: 5px 8px;
  color: var(--text);
  font: inherit;
  font-size: 12px;
  background: var(--surface-elevated);
  border: 1px solid var(--border);
  border-radius: 6px;
  cursor: pointer;
}
.agenda button:hover {
  color: var(--accent-text);
  border-color: var(--accent-border);
}
.agenda time {
  color: var(--text-muted);
  font-variant-numeric: tabular-nums;
}
.agenda button span {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
@media (max-width: 560px) {
  .calendar-app {
    padding: 12px;
  }
  .calendar-toolbar {
    margin-bottom: 10px;
  }
}
.compact {
  height: auto;
  padding: 10px 16px;
  overflow: visible;
  background: transparent;
}
.compact .calendar-toolbar {
  gap: 8px;
  margin-bottom: 6px;
}
.compact .picker-title {
  font-size: 16px;
}
.compact .calendar-content {
  grid-template-rows: auto auto;
  background: transparent;
  border: 0;
  border-radius: 0;
  box-shadow: none;
}
.compact .calendar-grid {
  min-height: 0;
  padding: 0;
  grid-template-rows: 24px repeat(6, 34px);
}
.compact .picker-grid {
  min-height: 228px;
  padding: 0;
  grid-template-rows: repeat(3, 72px);
}
.compact .date-detail {
  margin-top: 6px;
  padding: 9px 12px;
  border: 0;
  border-radius: 6px;
}
.flyout {
  --day-size: 46px;
  --week-height: 40px;
  padding: 0 3px 4px;
}
.flyout .calendar-toolbar {
  height: 52px;
  padding: 0 6px 0 12px;
  margin: 0;
}
.flyout .picker-title {
  display: block;
  margin: 0;
  font-size: 14px;
  line-height: 20px;
}
.flyout .calendar-actions button {
  width: 44px;
  height: 36px;
  background: transparent;
  border: 0;
  color: var(--text-muted);
}
.flyout .calendar-actions button:hover {
  background: var(--control-hover);
}
.next-arrow {
  transform: rotate(180deg);
}
.flyout .calendar-grid {
  grid-template-rows: var(--week-height) repeat(6, var(--day-size));
}
.flyout .picker-grid {
  min-height: calc(var(--week-height) + 6 * var(--day-size));
  grid-template-rows: repeat(3, 1fr);
}
.flyout .weekday {
  font-size: 12px;
  line-height: 16px;
  color: var(--text-muted);
}
.flyout .day {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  place-self: center;
  width: min(100%, var(--day-size));
  aspect-ratio: 1;
  padding: 0;
  margin: 0;
  font-size: 14px;
  line-height: 18px;
  color: var(--text);
  border-radius: 50%;
}
.flyout .day small {
  font-size: 12px;
  font-weight: 400;
  line-height: 16px;
  white-space: nowrap;
}
.flyout .day:not(.outside, .today) small {
  color: var(--text-muted);
}
.flyout .day.outside {
  color: color-mix(in srgb, var(--text-muted) 70%, var(--text-subtle));
}
.flyout .day.today {
  color: var(--on-accent);
  background: var(--accent);
  font-weight: 600;
}
.flyout .day.selected:not(.today) {
  background: transparent;
  color: var(--text-strong);
  border-color: var(--accent);
}
.flyout .day:not(.today):hover {
  background: var(--control-hover);
}
.flyout .reminder-dot {
  top: 5px;
  right: 4px;
  background: var(--accent);
}
.flyout .today .reminder-dot {
  background: currentColor;
  right: 20%;
  top: 16%;
}
.flyout .date-detail {
  min-height: 0;
  margin: 4px 8px;
  padding: 0;
  background: transparent;
}
@media (max-height: 950px), (max-width: 390px) {
  .flyout {
    --day-size: 44px;
    --week-height: 36px;
  }
}
@media (max-height: 810px), (max-width: 340px) {
  .flyout {
    --day-size: 38px;
    --week-height: 32px;
  }
  .flyout .calendar-toolbar {
    height: 44px;
  }
}
@media (max-height: 680px) {
  .flyout {
    --day-size: 34px;
    --week-height: 26px;
  }
  .flyout .calendar-toolbar {
    height: 38px;
  }
  .flyout .day {
    line-height: 16px;
  }
}
.embedded {
  height: auto;
  padding: 0;
  overflow: visible;
  background: transparent;
}
.embedded .calendar-toolbar {
  padding: 12px 10px 8px;
  margin-bottom: 0;
  background: var(--surface-elevated);
  border: 1px solid var(--border);
  border-bottom: 0;
  border-radius: 4px 4px 0 0;
}
.embedded .picker-title {
  font-size: 15px;
}
.embedded .calendar-actions button {
  min-width: 30px;
  height: 30px;
  padding: 0 7px;
}
.embedded .calendar-content {
  grid-template-rows: auto auto;
  border-radius: 6px;
  box-shadow: none;
}
.embedded .calendar-grid,
.embedded .picker-grid {
  background: var(--surface-elevated);
  border: 1px solid var(--border);
  border-top: 0;
  border-radius: 0 0 4px 4px;
}
.embedded .calendar-grid {
  min-height: 0;
  padding: 6px;
  grid-template-rows: 24px repeat(6, 32px);
}
.embedded .day {
  margin: 1px;
  font-size: 12px;
}
.embedded .reminder-dot {
  bottom: 2px;
  width: 4px;
  height: 4px;
}
.embedded .picker-grid {
  min-height: 216px;
  padding: 6px;
  grid-template-rows: repeat(3, 64px);
}
.embedded .date-detail {
  padding: 16px 0 0;
  background: transparent;
  color: var(--text-strong);
}
.embedded .date-summary > span {
  display: none;
}
.embedded .date-detail-heading svg {
  display: none;
}
.embedded .agenda button span {
  display: -webkit-box;
  overflow: hidden;
  white-space: normal;
  -webkit-box-orient: vertical;
  -webkit-line-clamp: 2;
}
.schedule-add-button {
  margin-left: auto;
  display: inline-flex;
  align-items: center;
  gap: 4px;
  height: 28px;
  padding: 0 10px;
  color: var(--accent-text);
  background: var(--surface-elevated);
  border: 1px solid var(--accent-border);
  border-radius: 5px;
  font-size: 12px;
  cursor: pointer;
}
.schedule-add-button:hover {
  background: var(--control-hover);
}
.schedule-form {
  display: grid;
  gap: 6px;
  padding: 8px;
  background: var(--surface-elevated);
  border: 1px solid var(--border);
  border-radius: 6px;
}
.schedule-form-row {
  display: grid;
  grid-template-columns: minmax(0, 1fr) 110px;
  gap: 6px;
}
.schedule-form input {
  height: 30px;
  padding: 0 8px;
  color: var(--text);
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  font-size: 12px;
}
.schedule-form-actions {
  display: flex;
  justify-content: flex-end;
  gap: 6px;
}
.schedule-btn {
  height: 28px;
  padding: 0 10px;
  color: var(--text);
  background: var(--control);
  border: 1px solid var(--border);
  border-radius: 4px;
  font-size: 12px;
  cursor: pointer;
}
.schedule-btn.primary {
  color: var(--on-accent);
  background: var(--accent);
  border-color: var(--accent);
}
.schedule-error {
  margin: 0;
  color: var(--danger);
  font-size: 12px;
}
.schedule-item {
  display: grid;
  grid-template-columns: auto minmax(0, 1fr) auto;
  align-items: center;
  gap: 8px;
  padding: 5px 8px;
  color: var(--text);
  background: var(--surface-elevated);
  border: 1px solid var(--border);
  border-radius: 6px;
  font-size: 12px;
}
.schedule-item-copy {
  display: grid;
  min-width: 0;
}
.schedule-item-copy strong {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  font-weight: 500;
}
.schedule-item-copy small {
  color: var(--text-muted);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.schedule-item-actions {
  display: inline-flex;
  gap: 4px;
}
.icon-action {
  display: grid;
  place-items: center;
  width: 24px;
  height: 24px;
  padding: 0;
  color: var(--text-muted);
  background: transparent;
  border: 0;
  border-radius: 4px;
  cursor: pointer;
}
.icon-action:hover {
  background: var(--control-hover);
  color: var(--text);
}
.icon-action.danger:hover {
  color: var(--danger);
}
</style>
