<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { createTranslator } from "@mistyberry/desktop-sdk/ui/locale";
import { Server, ArrowRightLeft, Maximize, Minus, Plus } from "lucide-vue-next";
import AppIcon from "./AppIcon.vue";
import { appText } from "../definitions/columns";
import type { Application, RouteRate } from "../definitions/types";
import { bytes } from "../telemetry";
import { flowData, flowViewport, mapSize, maxZoom, minZoom } from "../flow";

const props = defineProps<{
  items: Application[];
  rates?: RouteRate[];
  selected?: Application;
  label: (id: string) => string;
  delays: Record<string, number>;
  manage: boolean;
  defaultExit: string;
}>();
const emit = defineEmits<{ select: [app: Application]; edit: [app: Application] }>();
const t = createTranslator({
  clear: { "zh-CN": "清除出口筛选", "en-US": "Clear filter" },
  live: { "zh-CN": "切换到实时流向", "en-US": "Show live traffic" },
  configured: { "zh-CN": "切换到配置关系", "en-US": "Show policies" },
  edit: { "zh-CN": "更改出口", "en-US": "Change exit" },
  reduce: { "zh-CN": "缩小", "en-US": "Zoom out" },
  enlarge: { "zh-CN": "放大", "en-US": "Zoom in" },
  fit: { "zh-CN": "适应窗口", "en-US": "Fit to window" },
  reset: { "zh-CN": "重置缩放", "en-US": "Reset zoom" },
  empty: { "zh-CN": "暂无活动连接", "en-US": "No active connections" },
  unmatched: { "zh-CN": "暂无应用", "en-US": "No applications" },
  tip: { "zh-CN": "按住 Ctrl 或 ⌘ 并滚动缩放", "en-US": "Ctrl or ⌘ + scroll to zoom" },
});
const configured = ref(false);
const focus = ref("");
const zoom = ref(1);
const viewport = ref<HTMLElement>();
const width = ref(0);
const height = ref(0);
const scrollTop = ref(0);
let observer: ResizeObserver | undefined;
const graph = computed(() =>
  flowData(props.items, props.rates ?? [], configured.value, props.defaultExit, focus.value),
);
watch(graph, ({ exits }) => {
  if (focus.value && !exits.some((exit) => exit.id === focus.value)) focus.value = "";
});
const size = computed(() =>
  mapSize(width.value, height.value, graph.value.rows.length, graph.value.exits.length, zoom.value),
);
const layout = computed(() => flowViewport(graph.value, size.value, scrollTop.value / zoom.value));
const selected = computed(
  () => graph.value.rows.find(({ app }) => app.path === props.selected?.path)?.app,
);
onMounted(() => {
  if (!viewport.value) return;
  observer = new ResizeObserver(([entry]) => {
    if (!entry) return;
    width.value = entry.contentRect.width;
    height.value = entry.contentRect.height;
  });
  observer.observe(viewport.value);
});
onBeforeUnmount(() => observer?.disconnect());

async function scale(value: number, event?: WheelEvent) {
  const el = viewport.value;
  if (!el) return;
  const { left, top } = el.getBoundingClientRect();
  const x = event ? event.clientX - left : el.clientWidth / 2;
  const y = event ? event.clientY - top : el.clientHeight / 2;
  const relativeX = (el.scrollLeft + x) / (size.value.width * zoom.value);
  const relativeY = (el.scrollTop + y) / (size.value.height * zoom.value);
  zoom.value = Math.max(minZoom, Math.min(maxZoom, value));
  await nextTick();
  el.scrollLeft = relativeX * size.value.width * zoom.value - x;
  el.scrollTop = relativeY * size.value.height * zoom.value - y;
}
function wheel(event: WheelEvent) {
  if (!event.ctrlKey && !event.metaKey) return;
  event.preventDefault();
  void scale(zoom.value - Math.sign(event.deltaY) * 0.1, event);
}
function color(exit: { id: string; index: number }) {
  if (exit.id === "DIRECT") return "var(--text-muted)";
  if (exit.id === "REJECT") return "var(--danger)";
  return ["var(--accent)", "var(--upload)", "var(--violet)", "var(--warning)", "var(--success)"][
    exit.index % 5
  ];
}
function speed(down: number, up: number) {
  return "↓ " + bytes(down) + "/s   ↑ " + bytes(up) + "/s";
}
</script>
<template>
  <div class="flow">
    <div class="row map-tools">
      <strong>{{ appText("name") }}</strong>
      <div class="row zoom" :title="t('tip')">
        <button
          class="plain"
          :aria-label="t('reduce')"
          :disabled="zoom <= minZoom"
          @click="scale(zoom - 0.1)"
        >
          <Minus :size="14" />
        </button>
        <button class="plain reset" :title="t('reset')" :aria-label="t('reset')" @click="scale(1)">
          {{ Math.round(zoom * 100) }}%
        </button>
        <button
          class="plain"
          :aria-label="t('enlarge')"
          :disabled="zoom >= maxZoom"
          @click="scale(zoom + 0.1)"
        >
          <Plus :size="14" />
        </button>
        <button class="plain" :title="t('fit')" :aria-label="t('fit')" @click="scale(size.fit)">
          <Maximize :size="14" />
        </button>
      </div>
      <button v-if="focus" class="text-action" @click="focus = ''">{{ t("clear") }}</button>
      <button
        class="text-action push"
        @click="
          configured = !configured;
          focus = '';
        "
      >
        <ArrowRightLeft :size="14" />{{ t(configured ? "live" : "configured") }}
      </button>
      <strong>{{ appText(configured ? "binding" : "actual") }}</strong>
    </div>
    <div
      ref="viewport"
      class="flow-scroll"
      @wheel="wheel"
      @scroll.passive="scrollTop = viewport?.scrollTop ?? 0"
    >
      <div
        class="stage"
        :style="{ width: size.width * zoom + 'px', height: size.height * zoom + 'px' }"
      >
        <div
          class="map"
          :style="{
            width: size.width + 'px',
            height: size.height + 'px',
            transform: 'scale(' + zoom + ')',
          }"
        >
          <div class="flow-column" :style="layout.left">
            <button
              v-for="{ app, down, up } in graph.rows"
              :key="app.path"
              :class="{ chosen: app.path === selected?.path }"
              @click="emit('select', app)"
              :title="app.path"
            >
              <AppIcon :name="app.icon || app.name" />
              <span
                >{{ app.name
                }}<small v-if="!configured">{{ speed(down, up) }}</small
                ><small v-else>{{ appText("traffic") }} · {{ bytes(app.total) }}</small></span
              >
            </button>
          </div>
          <svg :viewBox="'0 0 100 ' + size.height" preserveAspectRatio="none" aria-hidden="true">
            <path
              v-for="line in layout.links"
              :key="line.key"
              :d="line.d"
              fill="none"
              :stroke="color(line.exit)"
              :stroke-width="
                (line.app.path === selected?.path ? 2.5 : 1.2) +
                Math.min(4, Math.log2(1 + line.down + line.up) / 5)
              "
              :opacity="line.app.path === selected?.path ? 1 : line.down + line.up ? 0.8 : 0.46"
              vector-effect="non-scaling-stroke"
            >
              <title>
                {{ line.app.name }} → {{ label(line.exit.id) }}
                {{ configured ? "" : speed(line.down, line.up) }}
              </title>
            </path>
          </svg>
          <div class="flow-column" :style="layout.right">
            <button
              v-for="exit in graph.exits"
              :key="exit.id"
              :class="{ chosen: focus === exit.id }"
              :title="label(exit.id)"
              :aria-pressed="focus === exit.id"
              @click="focus = focus === exit.id ? '' : exit.id"
            >
              <Server :style="{ color: color(exit) }" />
              <span
                >{{ label(exit.id) }}
                <small v-if="!configured">{{ speed(exit.down, exit.up) }}</small>
                <small v-if="delays[exit.id]">{{ delays[exit.id] }} ms</small>
              </span>
            </button>
          </div>
        </div>
      </div>
      <small v-if="!graph.exits.length" class="flow-empty">{{
        t(configured ? "unmatched" : "empty")
      }}</small>
    </div>
    <div v-if="selected" class="row flow-footer">
      <AppIcon :name="selected.name" :size="22" />
      <strong>{{ selected.name }}</strong
      ><small>{{ selected.path }}</small>
      <small class="flow-usage"
        >{{ appText("traffic") }} · {{ bytes(selected.total) }} (↓ {{ bytes(selected.download) }} / ↑
        {{ bytes(selected.upload) }})</small
      >
      <button
        v-if="manage"
        :disabled="!selected.path"
        class="text-action push"
        @click="emit('edit', selected)"
      >
        {{ t("edit") }}
      </button>
    </div>
  </div>
</template>
<style scoped>
.map-tools {
  flex-wrap: wrap;
  padding-block-end: 8px;
}
.zoom {
  gap: 0;
  border: 1px solid var(--border);
  border-radius: 6px;
}
.zoom .plain {
  height: 28px;
  width: 30px;
}
.zoom .reset {
  width: 52px;
  font-size: 13px;
}
.flow-scroll {
  position: relative;
  overscroll-behavior: contain;
}
.stage {
  position: relative;
  overflow: clip;
}
.map {
  position: absolute;
  inset: 0 auto auto 0;
  transform-origin: top left;
  grid-template-columns: min(33%, 460px) minmax(0, 1fr) min(33%, 460px);
}
.flow-column {
  display: grid;
  grid-auto-rows: minmax(0, 1fr);
  align-items: center;
  min-width: 0;
}
.flow-column button {
  height: 72px;
  min-width: 0;
  padding: 6px 12px;
  gap: 10px;
}
.flow-column small {
  white-space: pre;
}
.flow-empty {
  position: absolute;
  right: 12%;
  top: 50%;
}
.flow-footer strong {
  overflow: hidden;
  text-overflow: ellipsis;
  flex-shrink: 0;
  max-width: 40%;
}
.flow-usage {
  flex-shrink: 0;
  font-variant-numeric: tabular-nums;
}
</style>
