<script setup lang="ts">
import { CalendarDays } from "lucide-vue-next";
import { computed, nextTick, ref, useId, watch } from "vue";
import { dayKey } from "./discover";
import { useLibrary } from "./library";
import {
  dateTarget,
  type keyLength,
  keyOffset,
  type ScrollMetrics,
  sectionAt,
  thumbSize,
  trackFraction,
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
// Keep space for the first year above its mark even when everything fits.
const size = computed(() => thumbSize(trackHeight.value, props.scroll) || 40);
const travel = computed(() => trackHeight.value - size.value);
const range = computed(() => props.scroll.range || span.value);
const inset = computed(() => (props.scroll.range ? props.scroll.inset : 0));
function center(fraction: number) {
  return size.value / 2 + fraction * travel.value;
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
const drag = ref<{ pointer: number; grab?: number }>();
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
  const onTrack = bounds.right - event.clientX <= 16;
  const grab = y - fraction.value * travel.value;
  const onThumb = onTrack && props.scroll.range > 0 && grab >= 0 && grab <= size.value;
  if (event.type === "pointerdown") {
    drag.value = { pointer: event.pointerId, grab: onThumb ? grab : undefined };
  }
  // Grabbing the thumb preserves the exact contact point. Date labels are
  // separate targets so a long day can be scrolled without snapping to its start.
  const hit =
    !onTrack &&
    drag.value?.grab === undefined &&
    marks.value.find((mark) => Math.abs(center(mark.position) - 10 - y) <= 12);
  if (hit) {
    hover.value = { position: hit.position, date: hit.index };
    return;
  }
  const position =
    !drag.value && onThumb
      ? fraction.value
      : trackFraction(y, trackHeight.value, size.value, drag.value?.grab);
  hover.value = { position };
}
function start(event: PointerEvent) {
  if (!event.isPrimary || event.button !== 0) return;
  event.preventDefault();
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
      :class="{ dragging: drag }"
      :style="{
        height: trackHeight + 'px',
        '--position': position * travel + 'px',
      }"
      aria-orientation="vertical"
      :aria-label="lib.t('按时间浏览已加载的照片', 'Browse loaded photos by date')"
      :aria-valuemin="0"
      :aria-valuemax="100"
      :aria-valuenow="Math.round(position * 100)"
      :aria-valuetext="drag ? preview.title : current.title"
      @keydown="key"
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
        :class="{ active: current.key.startsWith(mark.year) }"
        :style="{ top: center(mark.position) + 'px' }"
      >
        {{ mark.year }}
      </span>
      <span
        v-if="scroll.range"
        aria-hidden="true"
        class="indicator"
        :style="{ top: center(hover?.position ?? fraction) + 'px' }"
      ></span>
      <span v-if="scroll.range" class="thumb" aria-hidden="true" :style="{ height: size + 'px' }">
        <span class="grip"></span>
      </span>
      <span
        aria-hidden="true"
        class="hint"
        :class="{ visible: hover !== undefined }"
        :style="{ top: center(hover?.position ?? fraction) + 'px' }"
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
  border-radius: 4px;
}
.track:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 4px;
}
.track::before {
  content: "";
  position: absolute;
  inset-block: 0;
  right: 0;
  width: 10px;
  background:
    repeating-linear-gradient(to bottom, var(--scrollbar-thumb) 0 1px, transparent 1px 45px),
    repeating-linear-gradient(to bottom, var(--border-strong) 0 1px, transparent 1px 9px) right
      top / 5px 100% no-repeat;
}
.tick,
.hint,
.indicator {
  position: absolute;
  pointer-events: none;
}
.tick {
  right: 15px;
  transform: translateY(calc(-100% - 2px));
  z-index: 1;
  padding: 0 2px;
  background: var(--surface);
  color: var(--text-muted);
  font-size: 12px;
  line-height: 16px;
}
.tick.active {
  color: var(--text-strong);
  font-weight: 600;
}
.indicator {
  inset-inline: -4px 0;
  border-top: 2px solid var(--accent);
}
.thumb {
  position: absolute;
  cursor: grab;
  top: var(--position);
  right: 0;
  width: 10px;
  display: grid;
  place-items: center;
  border-radius: 5px;
  background: var(--scrollbar-thumb);
  color: var(--surface);
}
.grip {
  display: grid;
  align-items: center;
  width: 6px;
  height: 9px;
  border-block: 1px solid;
}
.grip::before {
  content: "";
  border-top: 1px solid;
}
.track:is(:hover, :focus-visible, .dragging) .thumb {
  width: 12px;
  background: var(--scrollbar-thumb-active);
  color: var(--on-accent);
}
.track.dragging {
  cursor: grabbing;
}
@media (forced-colors: active) {
  .thumb {
    forced-color-adjust: none;
    --scrollbar-thumb: Highlight;
    --scrollbar-thumb-active: Highlight;
    --surface: HighlightText;
    --on-accent: HighlightText;
  }
}
.hint {
  right: calc(100% + 4px);
  transform: translateY(calc(-100% - 3px));
  display: none;
  padding: 4px 9px;
  border-radius: 4px;
  background: var(--text-strong);
  color: var(--surface);
  white-space: nowrap;
  font-size: 12px;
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
