<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, reactive, ref, watch, nextTick } from "vue";
import { dayKey, representative, stacks } from "./discover";
import { Check, Heart, Layers } from "lucide-vue-next";
import MediaView from "./MediaView.vue";
import PhotoTimeRail from "./PhotoTimeRail.vue";
import { keyLength, type ScrollMetrics, type TimeGroup } from "./time-rail";
import { identity, useLibrary, type Asset } from "./library";

const props = defineProps<{
  items: Asset[];
  period: "day" | "month" | "year";
  flat?: boolean;
  collapse?: boolean;
  more: boolean;
}>();
const selected = defineModel<string[]>({ required: true });
const emit = defineEmits<{ open: [item: Asset]; load: [] }>();
const lib = useLibrary();
const box = ref<HTMLElement>();
const scroll = reactive<ScrollMetrics>({ top: 0, range: 0, viewport: 600, inset: 0 });
const width = ref(800),
  sticky = ref(0),
  top = ref(0);
// The last few dates can all fit in the final viewport. Keep the selected
// heading active when the scroll container cannot bring it all the way up.
const pinned = ref<{ key: string; offset: number; scroll: number }>();
const columns = computed(() =>
  Math.max(2, Math.floor((width.value + 4) / { day: 147, month: 110, year: 78 }[props.period])),
);
const expanded = ref(new Set<string>());
watch(
  () => props.collapse,
  () => expanded.value.clear(),
);
function toggle(key: string) {
  if (!expanded.value.delete(key)) expanded.value.add(key);
}
const grouped = computed(() => {
  const hidden = new Set<Asset>();
  const covers = new Map<string, number>();
  if (props.collapse)
    for (const group of stacks(props.items)) {
      const cover = representative(group);
      const key = identity(cover);
      covers.set(key, group.length);
      if (!expanded.value.has(key)) for (const x of group) if (x !== cover) hidden.add(x);
    }
  return { hidden, covers };
});
const sections = computed(() => {
  const unit = props.period;
  const zone = lib.zone;
  const hidden = grouped.value.hidden;
  const flat = props.flat;
  const format = new Intl.DateTimeFormat(lib.en ? "en-US" : "zh-CN", {
    year: "numeric",
    month: unit === "year" ? undefined : "long",
    day: unit === "day" ? "numeric" : undefined,
    timeZone: zone,
  });
  const groups = new Map<string, Asset[]>();
  for (const item of props.items) {
    if (hidden.has(item)) continue;
    const key = flat ? "" : dayKey(item.taken ?? item.modified, zone).slice(0, keyLength[unit]);
    if (!groups.has(key)) groups.set(key, []);
    groups.get(key)!.push(item);
  }
  return Array.from(groups, ([key, items]) => ({
    key,
    items,
    title: flat
      ? lib.t("照片与视频", "Photos and videos")
      : format.format(items[0]!.taken ?? items[0]!.modified),
  }));
});
const layout = computed(() => {
  const rows: { top: number; title: string; count: number; items: Asset[] }[] = [];
  const dates: TimeGroup[] = [];
  const span = (width.value + 4) / columns.value;
  let y = 0;
  let last = "";
  for (const { key, title, items } of sections.value) {
    last = title;
    if (key) dates.push({ key, title, top: y });
    rows.push({ top: y, title, count: items.length, items: [] });
    y += 48;
    for (let i = 0; i < items.length; i += columns.value) {
      rows.push({ top: y, title: "", count: 0, items: items.slice(i, i + columns.value) });
      y += span;
    }
  }
  return { rows, total: y, last, dates };
});
const windowRows = computed(() => {
  const { rows } = layout.value;
  let lo = 0,
    hi = rows.length;
  while (lo < hi) {
    const mid = (lo + hi) >> 1;
    if (rows[mid]!.top < top.value - 380) lo = mid + 1;
    else hi = mid;
  }
  let end = lo;
  while (end < rows.length && rows[end]!.top < top.value + scroll.viewport + 220) end++;
  return rows.slice(lo, end);
});
function measure() {
  const el = box.value;
  if (!el || !parent) return;
  if (pinned.value && parent.scrollTop !== pinned.value.scroll) pinned.value = undefined;
  width.value = el.clientWidth;
  scroll.viewport = parent.clientHeight;
  scroll.range = Math.max(0, parent.scrollHeight - scroll.viewport);
  scroll.top = Math.max(0, Math.min(scroll.range, parent.scrollTop));
  sticky.value = selected.value.length
    ? (parent.querySelector<HTMLElement>(".tools:has(b)")?.offsetHeight ?? 0)
    : 0;
  top.value = parent.getBoundingClientRect().top - el.getBoundingClientRect().top;
  scroll.inset = scroll.top - top.value - sticky.value;
  if (props.more && top.value + scroll.viewport + 650 >= layout.value.total) emit("load");
}
function scrollToFraction(fraction: number) {
  if (!parent) return;
  pinned.value = undefined;
  parent.scrollTop = fraction * scroll.range;
  measure();
}
function jump(offset: number) {
  if (!parent || !box.value) return;
  pinned.value = undefined;
  if (offset === 0) parent.scrollTop = 0;
  else
    parent.scrollTop +=
      offset -
      sticky.value +
      box.value.getBoundingClientRect().top -
      parent.getBoundingClientRect().top;
  measure();
  if (offset > top.value + sticky.value + 1 && offset > 0) {
    const heading = layout.value.dates.find((date) => date.top === offset);
    if (heading) pinned.value = { key: heading.key, offset, scroll: parent.scrollTop };
  }
}
// A date found near the page boundary may be clamped to the old scroll limit.
// Finish the jump after appending rows unless the user has already scrolled away.
watch(
  layout,
  (next, previous) => {
    const target = pinned.value;
    pinned.value = undefined;
    if (!target || parent?.scrollTop !== target.scroll || next.total <= previous.total) return;
    const heading = next.dates.find((date) => date.key === target.key);
    if (heading) jump(heading.top);
  },
  { flush: "post" },
);
let parent: HTMLElement | null = null;
const observer = new ResizeObserver(measure);
onMounted(() => {
  parent = box.value!.closest("main");
  parent!.addEventListener("scroll", measure, { passive: true });
  observer.observe(box.value!);
  observer.observe(parent!);
  measure();
});
watch(
  () => [props.more, layout.value.total, !!selected.value.length],
  () => nextTick(measure),
);
onBeforeUnmount(() => {
  parent?.removeEventListener("scroll", measure);
  observer.disconnect();
});
</script>
<template>
  <div class="timeline-view">
    <div ref="box" class="timeline" :style="{ height: layout.total + 'px' }">
      <div v-for="row in windowRows" :key="row.top" class="strip" :style="{ top: row.top + 'px' }">
        <h2 v-if="row.title">
          {{ row.title }}
          <small>{{ row.count }}{{ lib.next && row.title === layout.last ? "+" : "" }}</small>
        </h2>
        <div
          v-else
          class="tiles"
          :style="{ gridTemplateColumns: 'repeat(' + columns + ',minmax(0,1fr))' }"
        >
          <article
            v-for="item in row.items"
            :key="identity(item)"
            :class="{ chosen: selected.includes(identity(item)) }"
          >
            <button class="tile" :aria-label="item.path" @click="emit('open', item)">
              <MediaView :item="item" />
            </button>
            <small v-if="item.detail?.rating" class="stars">{{
              "★".repeat(item.detail.rating)
            }}</small>
            <button
              v-if="grouped.covers.has(identity(item))"
              class="stack-cover"
              :aria-expanded="expanded.has(identity(item))"
              :aria-label="lib.t('展开或折叠相似照片', 'Expand or collapse stack')"
              @click="toggle(identity(item))"
            >
              <Layers :size="14" />{{ grouped.covers.get(identity(item)) }}
            </button>
            <Heart v-if="item.favorite" class="liked" :size="15" fill="currentColor" />
            <label class="check"
              ><input
                v-model="selected"
                type="checkbox"
                :value="identity(item)"
                :aria-label="lib.t('选择 ', 'Select ') + item.path" /><Check :size="15"
            /></label>
          </article>
        </div>
      </div>
    </div>
    <PhotoTimeRail
      v-if="!flat && layout.dates.length"
      :dates="layout.dates"
      :period="period"
      :offset="pinned?.offset ?? Math.max(0, top + sticky)"
      :height="Math.min(layout.total, Math.max(128, scroll.viewport - Math.max(-top, sticky) - 16))"
      :scroll="scroll"
      :total="layout.total"
      :more="more"
      :style="{ top: sticky + 8 + 'px' }"
      @jump="jump"
      @scroll-to="scrollToFraction"
      @load="emit('load')"
    />
  </div>
</template>
<style scoped>
.timeline-view {
  display: grid;
  grid-template-columns: minmax(0, 1fr) auto;
  align-items: start;
  overflow-anchor: none;
}
.timeline {
  position: relative;
  overflow-anchor: none;
}
.strip {
  position: absolute;
  left: 0;
  right: 0;
}
h2 {
  padding-top: 14px;
  font-size: 16px;
}
h2 small {
  display: inline;
  margin-left: 6px;
  font-weight: 400;
}
.stars {
  position: absolute;
  bottom: 6px;
  left: 6px;
  pointer-events: none;
  color: var(--text-strong);
  background: var(--surface-glass);
  border: 1px solid var(--border);
  border-radius: 4px;
  padding: 0 5px;
}
.stack-cover {
  position: absolute;
  bottom: 5px;
  right: 5px;
  color: var(--text-strong);
  background: var(--surface-glass);
  border: 1px solid var(--border);
  padding: 3px 6px;
  min-height: 24px;
  gap: 4px;
}
.liked {
  position: absolute;
  right: 9px;
  top: 10px;
  color: var(--on-danger);
  filter: drop-shadow(0 1px 2px var(--backdrop));
  pointer-events: none;
}
</style>
