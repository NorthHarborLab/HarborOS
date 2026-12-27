<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch, nextTick } from "vue";
import { Check, Heart } from "lucide-vue-next";
import MediaView from "./MediaView.vue";
import { identity, useLibrary, type Asset } from "./library";

const props = defineProps<{ items: Asset[]; period: "day" | "month" | "year"; more: boolean }>();
const selected = defineModel<string[]>({ required: true });
const emit = defineEmits<{ open: [item: Asset]; load: [] }>();
const lib = useLibrary();
const box = ref<HTMLElement>();
const width = ref(800),
  height = ref(600),
  top = ref(0);
const columns = computed(() =>
  Math.max(2, Math.floor((width.value + 4) / { day: 147, month: 110, year: 78 }[props.period])),
);
const layout = computed(() => {
  const unit = props.period;
  const format = new Intl.DateTimeFormat(lib.en ? "en-US" : "zh-CN", {
    year: "numeric",
    month: unit === "year" ? undefined : "long",
    day: unit === "day" ? "numeric" : undefined,
    timeZone: lib.zone,
  });
  const groups = new Map<string, Asset[]>();
  for (const item of props.items) {
    const title = format.format(item.taken ?? item.modified);
    if (!groups.has(title)) groups.set(title, []);
    groups.get(title)!.push(item);
  }
  const rows: { top: number; title: string; count: number; items: Asset[] }[] = [];
  const span = (width.value + 4) / columns.value;
  let y = 0;
  let last = "";
  for (const [title, items] of groups) {
    last = title;
    rows.push({ top: y, title, count: items.length, items: [] });
    y += 48;
    for (let i = 0; i < items.length; i += columns.value) {
      rows.push({ top: y, title: "", count: 0, items: items.slice(i, i + columns.value) });
      y += span;
    }
  }
  return { rows, total: y, last };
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
  while (end < rows.length && rows[end]!.top < top.value + height.value + 220) end++;
  return rows.slice(lo, end);
});
function measure() {
  const el = box.value;
  if (!el || !parent) return;
  width.value = el.clientWidth;
  height.value = parent.clientHeight;
  top.value = parent.getBoundingClientRect().top - el.getBoundingClientRect().top;
  if (props.more && top.value + height.value + 650 >= layout.value.total) emit("load");
}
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
  () => [props.more, layout.value.total],
  () => nextTick(measure),
);
onBeforeUnmount(() => {
  parent?.removeEventListener("scroll", measure);
  observer.disconnect();
});
</script>
<template>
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
</template>
<style scoped>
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
.liked {
  position: absolute;
  right: 9px;
  top: 10px;
  color: white;
  filter: drop-shadow(0 1px 2px #333);
  pointer-events: none;
}
</style>
