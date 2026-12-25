<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { Ellipsis, ChevronDown, ChevronRight, X } from "lucide-vue-next";
import AppIcon from "@desktop/ui/AppIcon.vue";
import MotionTransition from "@desktop/ui/MotionTransition.vue";
import { TASKBAR_HEIGHT } from "@desktop/core";
import type { WidgetPlacement } from "../layout";
import type { GridSettings } from "../gridSettings";
import type { WidgetItem, WidgetServices } from "../widgets";
import { useDesktopDrag } from "../useDesktopDrag";
import WidgetFrame from "./WidgetFrame.vue";
const props = defineProps<{
  item: WidgetItem;
  services: WidgetServices;
  columns: number;
  grid: GridSettings;
  areaWidth: number;
  areaHeight: number;
}>();
const root = ref<HTMLElement>(),
  popup = ref<HTMLElement>(),
  trigger = ref<HTMLButtonElement>();
const draft = ref<WidgetPlacement>();
const expanded = ref(false),
  menu = ref(false);
const position = ref({});
const menuPanel = ref<HTMLElement>();
const menuPosition = ref({});
const contentOnly = computed(() => props.item.definition.contentOnly === true);
const resizable = computed(() => {
  const { minSize, maxSize } = props.item.definition;
  return minSize.columns !== maxSize.columns || minSize.rows !== maxSize.rows;
});
const placement = computed(() => draft.value ?? props.item.placement);
const free = computed(() => props.item.definition.snapToGrid === false);
function boundedPosition(
  w: WidgetPlacement,
  x = w.position?.x ?? w.col * props.grid.cellWidth,
  y = w.position?.y ?? w.row * props.grid.cellHeight,
) {
  return {
    x: Math.max(
      0,
      Math.min(Math.round(x), Math.floor(props.areaWidth) - w.columns * props.grid.cellWidth),
    ),
    y: Math.max(
      0,
      Math.min(Math.round(y), Math.floor(props.areaHeight) - w.rows * props.grid.cellHeight),
    ),
  };
}
const style = computed(() => {
  const w = placement.value;
  if (!free.value)
    return {
      gridColumn: w.col + 1 + " / span " + w.columns,
      gridRow: w.row + 1 + " / span " + w.rows,
    };
  const { x, y } = boundedPosition(w);
  return {
    left: x + "px",
    top: y + "px",
    width: w.columns * props.grid.cellWidth - 8 + "px",
    height: w.rows * props.grid.cellHeight - 8 + "px",
  };
});
function show(open: boolean) {
  menu.value = false;
  const size = props.item.definition.popover;
  const bounds = root.value?.getBoundingClientRect();
  if (!open || !size || !bounds || draft.value) {
    expanded.value = false;
    return;
  }
  const width = Math.min(size.width, innerWidth - 16),
    height = Math.min(size.height, innerHeight - TASKBAR_HEIGHT - 16);
  const right = bounds.right + 8,
    left = bounds.left - width - 8;
  const x = right + width <= innerWidth - 8 ? right : left >= 8 ? left : bounds.left;
  const y =
    x !== bounds.left
      ? bounds.top
      : bounds.bottom + height + 16 <= innerHeight - TASKBAR_HEIGHT
        ? bounds.bottom + 8
        : bounds.top - height - 8;
  position.value = {
    left: Math.max(8, Math.min(innerWidth - width - 8, x)) + "px",
    top: Math.max(8, Math.min(innerHeight - TASKBAR_HEIGHT - height - 8, y)) + "px",
    width: width + "px",
    height: height + "px",
  };
  expanded.value = true;
}
function close() {
  show(false);
}
function outside(e: PointerEvent) {
  if (
    e.target instanceof Node &&
    !root.value?.contains(e.target) &&
    !popup.value?.contains(e.target)
  )
    close();
}
function key(e: KeyboardEvent) {
  if (e.key === "Escape") {
    close();
    trigger.value?.focus();
  }
}
watch(
  () => expanded.value || menu.value,
  (open, _, cleanup) => {
    if (!open) return;
    window.addEventListener("pointerdown", outside, true);
    window.addEventListener("keydown", key);
    window.addEventListener("resize", close);
    window.addEventListener("scroll", close, true);
    cleanup(() => {
      window.removeEventListener("pointerdown", outside, true);
      window.removeEventListener("keydown", key);
      window.removeEventListener("resize", close);
      window.removeEventListener("scroll", close, true);
    });
  },
);
function toggleMenu() {
  const next = !menu.value;
  close();
  menu.value = next;
}
watch(menuPanel, (panel) => {
  if (!panel || !contentOnly.value || !root.value || !trigger.value) return;
  // A one-cell widget may be narrower than its menu, even at the edge of the desktop.
  const grip = trigger.value.getBoundingClientRect();
  const bounds = root.value.getBoundingClientRect();
  const x = grip.left + (grip.width - panel.offsetWidth) / 2;
  const desktop = root.value.closest(".desktop-grid-scroll");
  if (!desktop) return;
  const area = desktop.getBoundingClientRect();
  const right = area.left + desktop.clientWidth;
  const bottom = area.top + desktop.clientHeight;
  const below = grip.bottom + panel.offsetHeight <= bottom;
  menuPosition.value = {
    left: Math.max(area.left, Math.min(right - panel.offsetWidth, x)) - bounds.left + "px",
    top: (below ? grip.bottom : grip.top - panel.offsetHeight) - bounds.top + "px",
  };
});
function reset() {
  close();
  props.services.place({ ...placement.value, ...props.item.definition.defaultSize });
}
function remove() {
  close();
  props.services.toggle(props.item.app, props.item.definition.id, false);
}
const drag = useDesktopDrag();
const resizing = ref(false);
function begin(down: PointerEvent, resize = false, left = false) {
  drag(down, {
    edge: resize ? (left ? "sw" : "se") : undefined,
    threshold: resize ? 0 : 4,
    start() {
      close();
      resizing.value = resize;
    },
    update(point) {
      updatePlacement(point.clientX - down.clientX, point.clientY - down.clientY, resize, left);
    },
    finish(released) {
      const value = draft.value;
      draft.value = undefined;
      resizing.value = false;
      if (released && value && JSON.stringify(value) !== JSON.stringify(props.item.placement))
        props.services.place(value);
    },
    click() {
      if (resize) return;
      if (contentOnly.value) toggleMenu();
      else show(!expanded.value);
    },
  });
}
function updatePlacement(deltaX: number, deltaY: number, resize: boolean, left: boolean) {
  const base = props.item.placement;
  if (free.value && !resize) {
    const { x, y } = boundedPosition(base);
    draft.value = {
      ...base,
      position: boundedPosition(base, x + deltaX, y + deltaY),
    };
    return;
  }
  const dx = Math.round(deltaX / props.grid.cellWidth),
    dy = Math.round(deltaY / props.grid.cellHeight);
  const { minSize: min, maxSize: max } = props.item.definition;
  if (resize) {
    const { x, y } = boundedPosition(base);
    const space = left ? x + base.columns * props.grid.cellWidth : props.areaWidth - x;
    const available = free.value
      ? Math.floor(space / props.grid.cellWidth)
      : left
        ? base.col + base.columns
        : props.columns - base.col;
    const columns = Math.max(
      min.columns,
      Math.min(max.columns, available, base.columns + (left ? -dx : dx)),
    );
    draft.value = {
      ...base,
      columns,
      col: left && !free.value ? base.col + base.columns - columns : base.col,
      rows: Math.max(min.rows, Math.min(max.rows, base.rows + dy)),
    };
    if (free.value) {
      const nextLeft = left ? x + (base.columns - columns) * props.grid.cellWidth : x;
      draft.value.position = boundedPosition(draft.value, nextLeft, y);
    }
  } else {
    draft.value = {
      ...base,
      col: Math.max(0, Math.min(props.columns - base.columns, base.col + dx)),
      row: Math.max(0, Math.min(255, base.row + dy)),
    };
  }
}
</script>
<template>
  <section
    ref="root"
    class="widget-card"
    :class="{ free, editing: draft, 'content-only': contentOnly, 'menu-open': menu }"
    :aria-label="item.definition.name"
    :style="style"
    @keydown.stop="key"
  >
    <header v-if="!contentOnly" @pointerdown="begin($event)">
      <AppIcon :name="item.definition.icon" :size="16" /><strong>{{ item.definition.name }}</strong>
      <button
        v-if="item.definition.popover"
        ref="trigger"
        :aria-label="expanded ? '收起详情' : '展开详情'"
        aria-haspopup="dialog"
        :aria-expanded="expanded"
        @pointerdown.stop
        @click="show(!expanded)"
      >
        <ChevronDown v-if="expanded" :size="16" />
        <ChevronRight v-else :size="16" />
      </button>
      <button aria-label="小组件菜单" @pointerdown.stop @click="toggleMenu">
        <Ellipsis :size="16" />
      </button>
    </header>
    <WidgetFrame :item="item" :services="services" @popover="show" />
    <button
      v-if="contentOnly"
      ref="trigger"
      class="widget-grip"
      aria-label="小组件菜单"
      :aria-expanded="menu"
      @pointerdown.stop="begin($event)"
      @click="!$event.detail && toggleMenu()"
      @contextmenu.stop.prevent="toggleMenu"
    />
    <div v-if="menu" ref="menuPanel" class="widget-options" :style="menuPosition">
      <button v-if="contentOnly && item.definition.popover" @click="show(true)">展开详情</button>
      <button v-if="resizable" @click="reset">恢复默认大小</button>
      <button @click="remove">移除小组件</button>
    </div>
    <span v-if="draft && (!free || resizing)" class="widget-size"
      >{{ draft.columns }} × {{ draft.rows }}</span
    >
    <span
      v-if="resizable"
      class="widget-resize-left"
      aria-label="从左侧调整大小"
      @pointerdown="begin($event, true, true)"
    />
    <span
      v-if="resizable"
      class="widget-resize"
      aria-label="调整大小"
      @pointerdown="begin($event, true)"
    />
  </section>
  <Teleport to="body">
    <MotionTransition>
      <section
        v-if="expanded"
        ref="popup"
        role="dialog"
        class="widget-detail"
        :aria-label="item.definition.name + '详情'"
        :style="position"
      >
        <header>
          <strong>{{ item.definition.name }}</strong
          ><button aria-label="关闭详情" @click="close"><X :size="16" /></button>
        </header>
        <WidgetFrame :item="item" :services="services" detail @popover="show" />
      </section>
    </MotionTransition>
  </Teleport>
</template>
<style scoped>
.widget-card,
.widget-detail,
.widget-options {
  color: var(--text);
  background: var(--surface-glass);
  backdrop-filter: blur(24px) saturate(180%);
  border: 1px solid var(--border);
  box-shadow: var(--shadow-soft);
  border-radius: 12px;
}
.widget-card,
.widget-detail {
  display: grid;
  grid-template-rows: 34px minmax(0, 1fr);
  grid-template-columns: minmax(0, 1fr);
  overflow: hidden;
}
.widget-card {
  position: relative;
  z-index: 2;
  margin: 4px;
  min-width: 0;
  min-height: 0;
}
.free {
  position: absolute;
  z-index: 3;
}
.content-only {
  grid-template-rows: minmax(0, 1fr);
  overflow: visible;
  border: 0;
  border-radius: 0;
  box-shadow: none;
  background: transparent;
  backdrop-filter: none;
}
.menu-open {
  z-index: 5;
}
.widget-grip {
  position: absolute;
  top: -4px;
  left: 50%;
  transform: translateX(-50%);
  width: 40px;
  height: 16px;
  cursor: grab;
  touch-action: none;
  opacity: 0;
}
.widget-grip::before {
  content: "";
  width: 28px;
  height: 4px;
  border-radius: 4px;
  background: var(--text-muted);
  box-shadow: 0 0 0 1px var(--surface);
}
.content-only:hover .widget-grip,
.widget-grip:focus-visible,
.widget-grip[aria-expanded="true"] {
  opacity: 1;
}
.widget-grip:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 2px;
}
.widget-detail {
  position: fixed;
  z-index: 10010;
  border-radius: 8px;
  box-shadow: var(--shadow-elevated);
}
header {
  display: flex;
  align-items: center;
  gap: 4px;
  padding: 0 6px 0 12px;
  user-select: none;
  font-size: 12px;
}
.widget-card header {
  touch-action: none;
  cursor: grab;
}
strong {
  flex: 1;
  overflow: hidden;
  white-space: nowrap;
  text-overflow: ellipsis;
  font-weight: 600;
}
button {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  line-height: 1;
  padding: 0;
  border: none;
  border-radius: 4px;
  background: transparent;
  color: inherit;
  width: 26px;
  height: 26px;
  cursor: pointer;
}
button:hover {
  background: var(--control-hover);
}
button:active {
  background: var(--control-active);
}
.widget-options {
  position: absolute;
  right: 6px;
  top: 32px;
  padding: 4px;
  border-radius: 8px;
  background: var(--surface-elevated);
  white-space: nowrap;
  z-index: 1;
}
.content-only .widget-options {
  width: max-content;
  right: auto;
}
.widget-options button {
  display: flex;
  width: 100%;
  height: 30px;
  padding: 0 14px;
}
.widget-resize-left,
.widget-resize {
  position: absolute;
  right: 0;
  bottom: 0;
  width: 22px;
  height: 22px;
  touch-action: none;
  cursor: nwse-resize;
}
.widget-resize-left {
  left: 0;
  right: auto;
  cursor: nesw-resize;
}
.editing {
  z-index: 4;
  outline: 2px solid var(--accent);
}
.editing header,
.editing .widget-grip {
  cursor: grabbing;
}
.widget-size {
  position: absolute;
  inset: 50% auto auto 50%;
  transform: translate(-50%, -50%);
  padding: 4px 8px;
  border-radius: 6px;
  background: var(--surface-elevated);
}
</style>
