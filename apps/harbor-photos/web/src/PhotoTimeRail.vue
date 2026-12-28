<script setup lang="ts">
import { CalendarDays } from "lucide-vue-next";
import { computed, nextTick, ref, useId, watch } from "vue";
import { dayKey } from "./discover";
import { useLibrary } from "./library";
import {
  dateTarget,
  type keyLength,
  keyOffset,
  railInset,
  railPoint,
  type ScrollMetrics,
  sectionAt,
  timeMarks,
  type TimeGroup,
} from "./time-rail";

const props = defineProps<{
  dates: TimeGroup[];
  period: keyof typeof keyLength;
  offset: number;
  height: number;
  scroll: ScrollMetrics;
  total: number;
  more: boolean;
}>();
const emit = defineEmits<{ jump: [offset: number]; scrollTo: [fraction: number]; load: [] }>();
const lib = useLibrary();
const span = computed(() => Math.max(1, props.dates.at(-1)!.top, props.total - props.height));
const trackHeight = computed(() => props.height - 52);
const travel = computed(() => Math.max(1, trackHeight.value - railInset * 2));
const range = computed(() => props.scroll.range || span.value);
const inset = computed(() => (props.scroll.range ? props.scroll.inset : 0));
function center(fraction: number) {
  return railInset + fraction * travel.value;
}
const locale = computed(() => (lib.en ? "en-US" : "zh-CN"));
const marks = computed(() => timeMarks(props.dates, range.value, travel.value, inset.value));
const active = computed(() => sectionAt(props.dates, props.offset + 0.5));
const current = computed(() => props.dates[active.value]!);
const fraction = computed(() =>
  props.scroll.range
    ? props.scroll.top / props.scroll.range
    : Math.min(1, props.offset / span.value),
);
const hover = ref<{ position: number; date?: number }>();
const drag = ref<{ pointer: number; fromLabel: boolean }>();
const pointerFocus = ref(false);
const cursorY = ref(0);
const position = computed(() =>
  drag.value && hover.value ? hover.value.position : fraction.value,
);
const preview = computed(() => {
  if (!hover.value) return current.value;
  const { position, date } = hover.value;
  return props.dates[date ?? sectionAt(props.dates, position * range.value - inset.value + 0.5)]!;
});

function point(event: PointerEvent) {
  if (!event.isPrimary || (drag.value && drag.value.pointer !== event.pointerId)) return;
  const bounds = (event.currentTarget as HTMLElement).getBoundingClientRect();
  const y = event.clientY - bounds.top;
  // Dragging from the ruler stays continuous even if the pointer crosses a year.
  const labels = (!drag.value || drag.value.fromLabel) && bounds.right - event.clientX > 16;
  const target = railPoint(y, travel.value, labels ? marks.value : []);
  if (event.type === "pointerdown") {
    drag.value = { pointer: event.pointerId, fromLabel: target.date !== undefined };
  }
  cursorY.value = center(target.position);
  hover.value = target;
}
function start(event: PointerEvent) {
  if (!event.isPrimary || event.button !== 0) return;
  event.preventDefault();
  pointerFocus.value = true;
  const track = event.currentTarget as HTMLElement;
  track.focus({ preventScroll: true });
  track.setPointerCapture(event.pointerId);
  point(event);
}
function release() {
  drag.value = undefined;
  hover.value = undefined;
}
watch(() => props.dates, release);
function commit(event: PointerEvent) {
  if (drag.value?.pointer !== event.pointerId) return;
  point(event);
  // Only mount thumbnails at the destination when the pointer is released.
  if (hover.value?.date !== undefined || !props.scroll.range) emit("jump", preview.value.top);
  else if (hover.value) emit("scrollTo", hover.value.position);
  release();
}
function key(event: KeyboardEvent) {
  pointerFocus.value = false;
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
  if (event.key === "End" && props.scroll.range) emit("scrollTo", 1);
  else emit("jump", destination);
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
      <CalendarDays :size="16" />
    </button>
    <div
      role="slider"
      tabindex="0"
      class="track"
      :class="{ dragging: drag, previewing: hover, 'pointer-focus': pointerFocus }"
      :style="{
        height: trackHeight + 'px',
        '--cursor': cursorY + 'px',
        '--position': center(hover?.position ?? fraction) + 'px',
      }"
      aria-orientation="vertical"
      :aria-label="lib.t('按时间浏览已加载的照片', 'Browse loaded photos by date')"
      :aria-valuemin="0"
      :aria-valuemax="100"
      :aria-valuenow="Math.round(position * 100)"
      :aria-valuetext="drag ? preview.title : current.title"
      @keydown="key"
      @blur="pointerFocus = false"
      @pointerenter="point"
      @pointerdown="start"
      @pointermove="point"
      @pointerup="commit"
      @pointerleave="!drag && release()"
      @lostpointercapture="release"
      @pointercancel="release"
    >
      <span
        v-for="mark in marks"
        :key="mark.index"
        aria-hidden="true"
        class="tick"
        :class="{
          active: current.key.startsWith(mark.year),
          nearby: hover && Math.abs(center(mark.position) - cursorY) < 46,
        }"
        :style="{ top: center(mark.position) + 'px' }"
      >
        {{ mark.year }}
      </span>
      <span v-if="scroll.range || hover" aria-hidden="true" class="indicator"></span>
      <span aria-hidden="true" class="hint">{{ preview.title }}</span>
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
  width: 50px;
  margin-inline-start: 4px;
  font-variant-numeric: tabular-nums;
}
.calendar {
  display: flex;
  width: 34px;
  margin: auto;
  padding-inline: 0;
  border-color: transparent;
  background: transparent;
  color: var(--text-muted);
}
.track {
  position: relative;
  margin-block-start: 6px;
  cursor: pointer;
  touch-action: none;
  user-select: none;
  --minor: var(--border-strong);
  --major: var(--text-muted);
  --highlight: var(--accent);
}
.track.dragging {
  cursor: grabbing;
}
.track::before,
.track::after {
  content: "";
  position: absolute;
  inset-block: 0;
  right: 0;
  pointer-events: none;
}
.track::before {
  width: 10px;
  background:
    repeating-linear-gradient(to bottom, var(--major) 0 1px, transparent 1px 40px),
    repeating-linear-gradient(to bottom, var(--minor) 0 1px, transparent 1px 8px) right top / 5px
      100% no-repeat;
}
/* Clip a second set of aligned ticks to a semicircle without moving the hit area. */
.track::after {
  width: 38px;
  background: repeating-linear-gradient(to bottom, var(--highlight) 0 1px, transparent 1px 8px);
  clip-path: circle(38px at 100% var(--cursor));
  opacity: 0.75;
  transform-origin: right;
  transform: scaleX(0);
}
.track.previewing::after {
  transform: scaleX(1);
}
.tick,
.hint,
.indicator {
  position: absolute;
  pointer-events: none;
}
.tick {
  right: 15px;
  transform: translateY(-50%);
  color: var(--text-muted);
  font-size: 12px;
  line-height: 16px;
}
.tick.active {
  color: var(--text-strong);
  font-weight: 600;
}
.tick.nearby {
  opacity: 0;
}
.indicator {
  right: 0;
  top: 0;
  width: 14px;
  border-top: 2px solid var(--highlight);
  transform-origin: right;
  transform: translateY(var(--position));
}
.previewing .indicator {
  /* Highlight the nearest tick without quantizing the actual scroll destination. */
  transform: translateY(var(--position)) scaleX(3);
  transform: translateY(round(nearest, var(--position), 8px)) scaleX(3);
}
@media (prefers-reduced-motion: no-preference) {
  .track::after {
    transition: transform var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out);
  }
  .tick {
    transition: opacity var(--motion-instant, 80ms);
  }
}
.hint {
  right: calc(100% + 4px);
  top: 0;
  transform: translateY(calc(var(--position) - 50%));
  display: none;
  padding: 4px 9px;
  border-radius: 4px;
  background: var(--text-strong);
  color: var(--surface);
  white-space: nowrap;
  font-size: 12px;
  line-height: 16px;
  font-weight: 600;
}
.previewing .hint {
  display: block;
}
.track:focus-visible {
  /* Keep the keyboard focus ring on the current date. */
  outline: none;
}
.track:focus-visible:not(.pointer-focus) .hint {
  display: block;
  outline: 2px solid var(--highlight);
  outline-offset: 2px;
}
@media (forced-colors: active) {
  .track {
    --major: CanvasText;
    --minor: CanvasText;
    --highlight: Highlight;
  }
  .track::before,
  .track::after,
  .indicator {
    forced-color-adjust: none;
  }
  .hint {
    border: 1px solid CanvasText;
  }
}
dialog {
  width: min(360px, 92vw);
}
input {
  flex: 1;
  min-width: 0;
}
</style>
