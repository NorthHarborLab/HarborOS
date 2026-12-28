<script setup lang="ts">
import { CalendarDays } from "lucide-vue-next";
import { computed, nextTick, ref, useId, watch } from "vue";
import { dayKey } from "./discover";
import { useLibrary } from "./library";
import {
  dateTarget,
  type keyLength,
  keyOffset,
  sectionAt,
  timeMarks,
  type TimeGroup,
} from "./time-rail";

const props = defineProps<{
  dates: TimeGroup[];
  period: keyof typeof keyLength;
  offset: number;
  height: number;
  total: number;
  more: boolean;
}>();
const emit = defineEmits<{ jump: [offset: number]; load: [] }>();
const lib = useLibrary();
const span = computed(() => Math.max(1, props.dates.at(-1)!.top, props.total - props.height));
const trackHeight = computed(() => props.height - 62);
const locale = computed(() => (lib.en ? "en-US" : "zh-CN"));
const compact = computed(
  () =>
    new Intl.DateTimeFormat(locale.value, {
      month: props.period === "day" ? "numeric" : "short",
      day: props.period === "day" ? "numeric" : undefined,
      timeZone: lib.zone,
    }),
);
const marks = computed(() =>
  timeMarks(props.dates, span.value, trackHeight.value).map((mark) => {
    const date = props.dates[mark.index]!;
    const year = mark.year || props.period === "year";
    return {
      ...mark,
      text: !mark.label ? "" : year ? date.key.slice(0, 4) : compact.value.format(date.stamp),
    };
  }),
);
const active = computed(() => sectionAt(props.dates, props.offset + 0.5));
const current = computed(() => props.dates[active.value]!);
const fraction = computed(() => Math.min(1, props.offset / span.value));
const hover = ref<number>();
const preview = computed(() =>
  hover.value === undefined
    ? current.value
    : props.dates[sectionAt(props.dates, hover.value * span.value + 0.5)]!,
);
const dragging = ref(false);

function point(event: PointerEvent) {
  const track = event.currentTarget as HTMLElement;
  const bounds = track.getBoundingClientRect();
  const y = event.clientY - bounds.top;
  // Make the full height of a date label clickable while keeping the line precise.
  const hit =
    bounds.right - event.clientX > 16 &&
    marks.value.find((mark) => mark.label && Math.abs(mark.position * bounds.height - y) <= 12);
  hover.value = hit ? hit.position : Math.min(1, Math.max(0, y / bounds.height));
}
function start(event: PointerEvent) {
  if (!event.isPrimary || event.button !== 0) return;
  event.preventDefault();
  const track = event.currentTarget as HTMLElement;
  track.focus({ preventScroll: true });
  track.setPointerCapture(event.pointerId);
  dragging.value = true;
  point(event);
}
function release() {
  dragging.value = false;
  hover.value = undefined;
}
function commit(event: PointerEvent) {
  if (!dragging.value || !event.isPrimary) return;
  point(event);
  const y = hover.value! * span.value;
  // Preview during scrubbing and mount only the destination thumbnails on release.
  emit("jump", y - preview.value.top < props.height ? preview.value.top : y);
  release();
}
function key(event: KeyboardEvent) {
  const destination = keyOffset(
    event.key,
    props.dates,
    Math.min(props.offset, span.value),
    props.height,
    span.value,
  );
  if (destination === undefined) return;
  event.preventDefault();
  release();
  emit("jump", destination);
}

const picker = ref<HTMLDialogElement>();
const heading = useId();
const title = computed(() => lib.t("按日期定位", "Jump to date"));
const input = ref("");
const looking = ref(false);
const message = ref("");
const requested = new Set<string>();
function openPicker() {
  input.value = current.value.key;
  message.value = "";
  picker.value?.showModal();
}
function findDate() {
  requested.clear();
  looking.value = true;
  message.value = "";
}
function stop() {
  looking.value = false;
  picker.value?.close();
}
watch([() => props.period, () => lib.zone], stop);
watch(
  () => lib.revision,
  () => {
    if (!looking.value) return;
    looking.value = false;
    message.value = lib.t("照片库已更新，请重新定位。", "The library changed. Search again.");
  },
);
watch(
  [looking, () => props.dates, () => props.more, () => lib.next, () => lib.loading],
  (_, __, onCleanup) => {
    if (!looking.value) return;
    const last = lib.items.at(-1);
    const oldest = last ? dayKey(last.taken ?? last.modified, lib.zone) : "";
    const target = dateTarget(
      props.dates,
      String(input.value).padStart(4, "0"),
      oldest,
      lib.next,
      requested,
    );
    // Filters can already be fetching the next page. A visible match can be
    // selected immediately, but an in-flight cursor is not a failed retry.
    if (lib.loading && (target === "next" || target === "stalled")) return;
    if (target === "next") {
      if (!props.more) return;
      const cursor = lib.next!;
      // Yield between pages so cancellation and paint are never queued behind the scan.
      const timer = window.setTimeout(async () => {
        requested.add(cursor);
        emit("load");
        await nextTick();
        if (looking.value && !lib.loading && lib.next === cursor) failed();
      }, 50);
      onCleanup(() => window.clearTimeout(timer));
      return;
    }
    if (target === "stalled") return failed();
    if (target === "missing") {
      looking.value = false;
      message.value = lib.t(
        "当前结果中没有这个日期的照片或视频。",
        "No photos or videos for this date in the current results.",
      );
      return;
    }
    stop();
    emit("jump", target);
  },
  { flush: "post" },
);
function failed() {
  looking.value = false;
  message.value = lib.t(
    "无法继续加载，请刷新后重试。",
    "Could not load more. Refresh and try again.",
  );
}
</script>
<template>
  <aside
    class="time-rail"
    :aria-label="lib.t('照片时间轴', 'Photo timeline')"
    :style="{ height: height + 'px' }"
  >
    <button
      class="calendar"
      type="button"
      :aria-label="title"
      :title="title"
      aria-haspopup="dialog"
      @click="openPicker"
    >
      <CalendarDays :size="16" />{{ current.key.slice(0, 4) }}
    </button>
    <div
      role="slider"
      tabindex="0"
      class="track"
      :class="{ dragging }"
      :style="{
        height: trackHeight + 'px',
        '--position': (dragging ? hover! : fraction) * 100 + '%',
      }"
      aria-orientation="vertical"
      :aria-label="lib.t('按时间浏览已加载的照片', 'Browse loaded photos by date')"
      :aria-valuemin="0"
      :aria-valuemax="100"
      :aria-valuenow="Math.round(fraction * 100)"
      :aria-valuetext="current.title"
      @keydown="key"
      @pointerdown="start"
      @pointermove="point"
      @pointerup="commit"
      @pointerleave="!dragging && release()"
      @lostpointercapture="release"
      @pointercancel="release"
    >
      <span
        v-for="mark in marks"
        :key="mark.index"
        aria-hidden="true"
        class="tick"
        :class="{ major: mark.label, active: mark.index === active }"
        :style="{ top: mark.position * 100 + '%' }"
      >
        {{ mark.text }}
      </span>
      <span class="thumb"></span>
      <span
        aria-hidden="true"
        class="hint"
        :class="{ visible: hover !== undefined }"
        :style="{ top: (hover ?? fraction) * 100 + '%' }"
        >{{ preview.title }}</span
      >
    </div>
    <dialog
      ref="picker"
      :aria-labelledby="heading"
      @cancel="looking = false"
      @close="looking = false"
    >
      <form @submit.prevent="findDate">
        <h2 :id="heading">{{ title }}</h2>
        <label>
          {{
            period === "day"
              ? lib.t("日期", "Date")
              : period === "month"
                ? lib.t("月份", "Month")
                : lib.t("年份", "Year")
          }}
          <input
            v-model="input"
            :type="period === 'day' ? 'date' : period === 'month' ? 'month' : 'number'"
            :min="period === 'year' ? 1 : undefined"
            :max="period === 'year' ? 9999 : undefined"
            required
            autofocus
            :disabled="looking"
            @input="message = ''"
          />
        </label>
        <small role="status" aria-live="polite">
          <template v-if="looking">
            {{
              lib.t("正在查找，已加载 ", "Searching, loaded ") +
              lib.items.length.toLocaleString(locale) +
              lib.t(" 项", " items")
            }}
          </template>
          <template v-else>{{
            message ||
            lib.t(
              "在当前结果中查找，较早的日期将按需加载。",
              "Search current results. Earlier dates load on demand.",
            )
          }}</template>
        </small>
        <footer>
          <button type="button" @click="stop">{{ lib.t("取消", "Cancel") }}</button>
          <button class="primary" type="submit" :disabled="looking">
            {{ looking ? lib.t("查找中…", "Searching…") : lib.t("定位", "Go") }}
          </button>
        </footer>
      </form>
    </dialog>
  </aside>
</template>
<style scoped>
.time-rail {
  position: sticky;
  z-index: 1;
  width: 66px;
  margin-inline-start: clamp(8px, 1.2vw, 20px);
  font-variant-numeric: tabular-nums;
}
.calendar {
  width: 100%;
  padding-inline: 0;
  border-color: transparent;
  background: transparent;
  font-size: 13px;
  font-weight: 600;
  color: var(--accent-text);
}
.track {
  position: relative;
  margin-block-start: 16px;
  cursor: pointer;
  touch-action: none;
  user-select: none;
  border-radius: 4px;
}
.track:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 4px;
}
.track::before,
.track::after {
  content: "";
  position: absolute;
  right: 8px;
  width: 2px;
  height: 100%;
  background: var(--border-strong);
}
.track::after {
  height: var(--position);
  background: var(--accent);
}
.tick,
.hint,
.thumb {
  position: absolute;
  transform: translateY(-50%);
  pointer-events: none;
}
.tick {
  right: 8px;
  display: flex;
  align-items: center;
  gap: 6px;
  font-size: 12px;
  color: var(--text-muted);
}
.tick::after {
  content: "";
  width: 6px;
  height: 1px;
  background: var(--border-strong);
}
.tick.major::after {
  width: 11px;
  background: currentColor;
}
.tick.active {
  color: var(--accent-text);
  font-weight: 600;
}
.thumb {
  right: 3px;
  top: var(--position);
  z-index: 1;
  width: 12px;
  height: 12px;
  background: var(--accent);
  border-radius: 50%;
  border: 2px solid var(--surface);
  box-shadow: 0 0 0 1px var(--accent);
}
.track:hover .thumb,
.track:focus-visible .thumb,
.track.dragging .thumb {
  background: var(--accent-hover);
}
.hint {
  right: calc(100% + 4px);
  display: none;
  padding: 6px 12px;
  border-radius: 5px;
  background: var(--accent);
  color: var(--on-accent);
  white-space: nowrap;
  font-size: 13px;
  font-weight: 600;
}
.hint.visible,
.track:focus-visible .hint {
  display: block;
}
dialog {
  width: min(360px, 92vw);
}
input {
  flex: 1;
  min-width: 0;
}
</style>
