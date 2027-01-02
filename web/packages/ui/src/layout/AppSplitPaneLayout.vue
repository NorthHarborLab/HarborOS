<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import AppIcon from "../AppIcon.vue";
import AppLoadingOverlay from "../AppLoadingOverlay.vue";
import { createTranslator } from "../locale";
import AppContextBar from "./AppContextBar.vue";
import type { AppSplitPaneLayoutProps } from "./types";

const props = withDefaults(defineProps<AppSplitPaneLayoutProps>(), {
  listWidth: 280,
  minListWidth: 200,
  maxListWidth: 480,
  collapseBreakpoint: 600,
  activePane: undefined,
  hasSelection: undefined,
  resizable: false,
  loading: false,
  detailLoading: false,
});

const emit = defineEmits<{
  "update:activePane": [pane: "list" | "detail"];
  "update:listWidth": [width: number];
  back: [];
}>();

const t = createTranslator({
  backToList: {
    "zh-CN": "返回列表",
    "en-US": "Back to list",
  },
  resizeDivider: {
    "zh-CN": "调整左右分栏宽度",
    "en-US": "Resize master and detail panes",
  },
});

const rootRef = ref<HTMLElement>();
const containerWidth = ref(1024);
const internalPane = ref<"list" | "detail">(props.hasSelection ? "detail" : "list");
const currentListWidth = ref<number>(
  typeof props.listWidth === "number" ? props.listWidth : 280,
);

watch(
  () => props.listWidth,
  (next) => {
    if (typeof next === "number" && Number.isFinite(next)) {
      currentListWidth.value = next;
    }
  },
);

watch(
  () => props.hasSelection,
  (selected) => {
    if (props.activePane === undefined && selected !== undefined) {
      internalPane.value = selected ? "detail" : "list";
    }
  },
);

const isSingleColumn = computed(
  () =>
    props.collapseBreakpoint > 0 &&
    containerWidth.value > 0 &&
    containerWidth.value < props.collapseBreakpoint,
);

const resolvedPane = computed<"list" | "detail">(() => props.activePane ?? internalPane.value);

const listStyle = computed(() => {
  if (isSingleColumn.value) return undefined;
  const widthValue =
    typeof props.listWidth === "string" && !props.resizable
      ? props.listWidth
      : `${Math.min(props.maxListWidth, Math.max(props.minListWidth, currentListWidth.value))}px`;
  return { width: widthValue };
});

const resolvedBackLabel = computed(() => props.backLabel || t("backToList"));

function openDetail() {
  internalPane.value = "detail";
  emit("update:activePane", "detail");
}

function backToList() {
  internalPane.value = "list";
  emit("update:activePane", "list");
  emit("back");
}

let resizeObserver: ResizeObserver | undefined;
let draggingCleanup: (() => void) | undefined;

function startResize(event: PointerEvent) {
  if (!props.resizable || isSingleColumn.value || !rootRef.value) return;
  event.preventDefault();
  const startX = event.clientX;
  const startWidth = currentListWidth.value;
  const onMove = (moveEvent: PointerEvent) => {
    const delta = moveEvent.clientX - startX;
    const clamped = Math.min(
      props.maxListWidth,
      Math.max(props.minListWidth, Math.round(startWidth + delta)),
    );
    currentListWidth.value = clamped;
    emit("update:listWidth", clamped);
  };
  const onUp = () => {
    window.removeEventListener("pointermove", onMove);
    window.removeEventListener("pointerup", onUp);
    draggingCleanup = undefined;
  };
  window.addEventListener("pointermove", onMove);
  window.addEventListener("pointerup", onUp);
  draggingCleanup = onUp;
}

onMounted(() => {
  const el = rootRef.value;
  if (!el) return;
  if (el.clientWidth > 0) containerWidth.value = el.clientWidth;
  if (typeof ResizeObserver === "function") {
    resizeObserver = new ResizeObserver((entries) => {
      for (const entry of entries) {
        const w = entry.contentRect?.width ?? el.clientWidth;
        if (w > 0) containerWidth.value = w;
      }
    });
    resizeObserver.observe(el);
  }
});

onBeforeUnmount(() => {
  resizeObserver?.disconnect();
  draggingCleanup?.();
});

defineExpose({
  isSingleColumn,
  activePane: resolvedPane,
  openDetail,
  backToList,
});
</script>

<template>
  <div
    ref="rootRef"
    class="mistyberry-split-pane-layout"
    :class="{ 'is-single-column': isSingleColumn }"
  >
    <AppContextBar v-if="$slots.toolbar">
      <slot name="toolbar" :is-collapsed="isSingleColumn" :active-pane="resolvedPane" />
    </AppContextBar>

    <div class="mistyberry-split-pane-layout__body">
      <aside
        v-show="!isSingleColumn || resolvedPane === 'list'"
        class="mistyberry-split-pane-layout__list"
        :style="listStyle"
      >
        <div v-if="$slots['list-header']" class="mistyberry-split-pane-layout__pane-header">
          <slot
            name="list-header"
            :is-collapsed="isSingleColumn"
            :open-detail="openDetail"
          />
        </div>
        <div class="mistyberry-split-pane-layout__list-content">
          <slot
            name="list"
            :is-collapsed="isSingleColumn"
            :open-detail="openDetail"
          />
        </div>
      </aside>

      <div
        v-if="resizable && !isSingleColumn"
        class="mistyberry-split-pane-layout__splitter"
        role="separator"
        aria-orientation="vertical"
        :aria-label="t('resizeDivider')"
        @pointerdown="startResize"
      />

      <section
        v-show="!isSingleColumn || resolvedPane === 'detail'"
        class="mistyberry-split-pane-layout__detail"
      >
        <div
          v-if="$slots['detail-header'] || isSingleColumn"
          class="mistyberry-split-pane-layout__pane-header"
        >
          <button
            v-if="isSingleColumn"
            type="button"
            class="button mistyberry-split-pane-layout__back"
            @click="backToList"
          >
            <AppIcon name="lucide:arrow-left" :size="14" />
            <span>{{ resolvedBackLabel }}</span>
          </button>
          <slot
            name="detail-header"
            :is-collapsed="isSingleColumn"
            :back-to-list="backToList"
          />
        </div>

        <div class="mistyberry-split-pane-layout__detail-content">
          <slot
            v-if="hasSelection === false && $slots.empty"
            name="empty"
          />
          <slot
            v-else
            name="detail"
            :is-collapsed="isSingleColumn"
            :back-to-list="backToList"
          >
            <slot :is-collapsed="isSingleColumn" :back-to-list="backToList" />
          </slot>
        </div>

        <AppLoadingOverlay :visible="detailLoading" :text="loadingText" />
      </section>
    </div>

    <AppLoadingOverlay :visible="loading" :text="loadingText" />
  </div>
</template>

<style scoped>
.mistyberry-split-pane-layout {
  position: relative;
  display: flex;
  flex-direction: column;
  width: 100%;
  height: 100%;
  min-width: 0;
  min-height: 0;
  background-color: var(--surface);
  color: var(--text);
}

.mistyberry-split-pane-layout__body {
  display: flex;
  flex: 1 1 auto;
  min-width: 0;
  min-height: 0;
}

.mistyberry-split-pane-layout__list {
  display: flex;
  flex-direction: column;
  flex: none;
  min-width: 0;
  min-height: 0;
  background-color: var(--surface-muted);
  border-right: 1px solid var(--border);
}

.mistyberry-split-pane-layout.is-single-column .mistyberry-split-pane-layout__list {
  flex: 1 1 auto;
  width: 100%;
  border-right: 0;
}

.mistyberry-split-pane-layout__pane-header {
  display: flex;
  align-items: center;
  gap: 8px;
  flex: none;
  min-height: 42px;
  padding: 4px 12px;
  border-bottom: 1px solid var(--border);
}

.mistyberry-split-pane-layout__list-content {
  display: flex;
  flex-direction: column;
  flex: 1 1 auto;
  min-width: 0;
  min-height: 0;
  overflow: auto;
}

.mistyberry-split-pane-layout__splitter {
  flex: none;
  width: 4px;
  margin-left: -2px;
  margin-right: -2px;
  z-index: 2;
  cursor: col-resize;
  background-color: transparent;
  transition: background-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out);
}

.mistyberry-split-pane-layout__splitter:hover {
  background-color: var(--accent);
}

.mistyberry-split-pane-layout__detail {
  position: relative;
  display: flex;
  flex-direction: column;
  flex: 1 1 auto;
  min-width: 0;
  min-height: 0;
  background-color: var(--surface);
}

.mistyberry-split-pane-layout__detail-content {
  display: flex;
  flex-direction: column;
  flex: 1 1 auto;
  min-width: 0;
  min-height: 0;
  overflow: auto;
}

.mistyberry-split-pane-layout__back {
  min-height: 30px;
  padding: 0 10px;
  font-size: 12px;
}
</style>
