<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { ChevronDown, GripVertical, Pin, PinOff } from "lucide-vue-next";
import { clampBounds, TASKBAR_HEIGHT, windowZIndex, type Bounds } from "@desktop/core";
import type { DesktopWindow } from "../features/desktop/useDesktop";
import AppIcon from "@desktop/ui/AppIcon.vue";
import { useAuthStore } from "../features/auth/store";
import { getShellLabels } from "../features/settings/i18n";

const props = defineProps<{ item: DesktopWindow }>();
const emit = defineEmits<{
  focus: [];
  pin: [];
  move: [position: DesktopWindow["toolbarPosition"]];
  command: [id: string];
  bounds: [bounds: Bounds];
}>();
const auth = useAuthStore();
const labels = computed(() => getShellLabels(auth.user?.preferredLocale));
const bar = ref<HTMLElement>();
const visible = ref(true);
const pinned = computed(() => !!props.item.toolbarPinned);
const panel = ref<string>();
const choices = computed(() => props.item.toolbar?.find((item) => item.id === panel.value)?.menu);
const size = ref({ width: 0, height: 0 });
const viewport = ref({ width: innerWidth, height: innerHeight });
const layer = computed(() => windowZIndex(props.item));
const origin = computed(() => {
  const { x, y, width } = props.item.bounds;
  return clampBounds(
    {
      ...(props.item.toolbarPosition ?? {
        x: Math.round(x + (width - size.value.width) / 2),
        y: y + 8,
      }),
      ...size.value,
    },
    viewport.value,
    { width: 1, height: 1 },
  );
});
const style = computed(() => ({
  left: origin.value.x + "px",
  top: origin.value.y + "px",
  zIndex: layer.value,
}));
const menuStyle = computed(() => {
  const { x, y, height } = origin.value;
  const bottom = viewport.value.height - TASKBAR_HEIGHT - y - height;
  const above = bottom < 300 && y > bottom;
  return {
    left: Math.max(0, Math.min(x, viewport.value.width - 268)) + "px",
    ...(above ? { bottom: viewport.value.height - y - 4 + "px" } : { top: y + height - 4 + "px" }),
    maxHeight: Math.max(40, (above ? y : bottom) - 4) + "px",
    zIndex: layer.value,
  };
});
let drag: { id: number; x: number; y: number; bounds: Bounds; moveWindow: boolean } | undefined;
let timer: number | undefined;
let observer: ResizeObserver | undefined;
function show() {
  clearTimeout(timer);
  visible.value = true;
}
function deferHide() {
  clearTimeout(timer);
  if (drag || pinned.value || panel.value) return;
  timer = window.setTimeout(() => {
    if (
      !bar.value?.matches(":hover, :focus-visible") &&
      !bar.value?.querySelector(":focus-visible")
    )
      visible.value = false;
  }, 1500);
}
function reveal() {
  show();
  deferHide();
}
function dismiss() {
  panel.value = undefined;
  deferHide();
}
function activate(id: string) {
  dismiss();
  emit("command", id);
}
function begin(event: PointerEvent) {
  if (event.button !== 0 || !event.isPrimary) return;
  const moveWindow = event.shiftKey && !props.item.maximized && !props.item.snapped;
  (event.currentTarget as HTMLElement).setPointerCapture(event.pointerId);
  drag = {
    id: event.pointerId,
    x: event.clientX,
    y: event.clientY,
    bounds: { ...(moveWindow ? props.item.bounds : origin.value) },
    moveWindow,
  };
  dismiss();
}
function move(event: PointerEvent) {
  if (!drag || drag.id !== event.pointerId) return;
  const { bounds, x, y, moveWindow } = drag;
  const next = clampBounds(
    { ...bounds, x: bounds.x + event.clientX - x, y: bounds.y + event.clientY - y },
    viewport.value,
    { width: 1, height: 1 },
  );
  if (moveWindow) emit("bounds", next);
  else emit("move", { x: next.x, y: next.y });
}
function end() {
  drag = undefined;
  deferHide();
}
function nudge(dx: number, dy: number) {
  emit("move", { x: origin.value.x + dx, y: origin.value.y + dy });
}
function resize() {
  viewport.value = { width: innerWidth, height: innerHeight };
  dismiss();
}
function outside(event: PointerEvent) {
  if (event.target instanceof Node && !bar.value?.contains(event.target)) dismiss();
}
watch(
  () => props.item.minimized,
  (minimized) => {
    if (minimized) {
      end();
      dismiss();
    } else reveal();
  },
);
onMounted(() => {
  observer = new ResizeObserver(([entry]) => {
    if (entry && entry.target instanceof HTMLElement && entry.target.offsetWidth) {
      size.value = { width: entry.target.offsetWidth, height: entry.target.offsetHeight };
    }
  });
  if (bar.value) observer.observe(bar.value);
  window.addEventListener("resize", resize);
  window.addEventListener("pointerdown", outside, true);
  window.addEventListener("blur", dismiss);
  reveal();
});
onBeforeUnmount(() => {
  observer?.disconnect();
  clearTimeout(timer);
  window.removeEventListener("resize", resize);
  window.removeEventListener("pointerdown", outside, true);
  window.removeEventListener("blur", dismiss);
});
</script>

<template>
  <div class="window-toolbar-layer">
    <button
      v-if="!visible"
      type="button"
      class="toolbar-reveal"
      :style="{
        left: item.bounds.x + 12 + 'px',
        top: item.bounds.y + 'px',
        width: item.bounds.width - 24 + 'px',
        zIndex: layer,
      }"
      :aria-label="labels.showToolbar"
      @pointerenter="reveal"
      @focus="show"
      @click="reveal"
    />
    <div
      ref="bar"
      class="window-toolbar"
      role="toolbar"
      :aria-label="item.title"
      :style="style"
      :class="{ 'is-hidden': !visible }"
      :inert="!visible"
      @pointerdown="emit('focus')"
      @mouseenter="show"
      @mouseleave="deferHide"
      @focusin="show"
      @focusout="deferHide"
      @keydown.esc.prevent="dismiss"
    >
      <button
        type="button"
        class="toolbar-grip"
        :title="labels.moveToolbar"
        :aria-label="labels.moveToolbar"
        @dblclick.prevent="emit('move', undefined)"
        @pointerdown="begin"
        @pointermove="move"
        @lostpointercapture="end"
        @pointercancel="end"
        @keydown.left.prevent="nudge(-20, 0)"
        @keydown.right.prevent="nudge(20, 0)"
        @keydown.up.prevent="nudge(0, -20)"
        @keydown.down.prevent="nudge(0, 20)"
      >
        <GripVertical :size="16" />
      </button>
      <template v-for="button in item.toolbar" :key="button.id">
        <button
          type="button"
          :title="button.title"
          :aria-label="button.title"
          :aria-pressed="button.pressed"
          :aria-expanded="button.menu ? panel === button.id : undefined"
          :class="{ 'toolbar-close': button.icon === 'x' }"
          @click="
            button.menu
              ? (panel = panel === button.id ? undefined : button.id)
              : activate(button.id)
          "
        >
          <AppIcon :name="'lucide:' + button.icon" :size="16" />
          <span v-if="button.label">{{ button.label }}</span>
          <ChevronDown v-if="button.menu" :size="13" />
        </button>
      </template>
      <button
        type="button"
        class="toolbar-pin"
        :title="pinned ? labels.unpinToolbar : labels.pinToolbar"
        :aria-label="pinned ? labels.unpinToolbar : labels.pinToolbar"
        :aria-pressed="pinned"
        @click="
          emit('pin');
          dismiss();
        "
      >
        <PinOff v-if="pinned" :size="15" /><Pin v-else :size="15" />
      </button>
      <div v-if="choices" class="toolbar-menu" :style="menuStyle">
        <button
          v-for="entry in choices"
          :key="entry.id"
          type="button"
          :title="entry.title"
          @click="activate(entry.id)"
        >
          <span>{{ entry.title }}</span>
        </button>
      </div>
    </div>
  </div>
</template>
<style scoped>
.toolbar-reveal {
  position: fixed;
  height: 5px;
  border: 0;
  background: transparent;
  padding: 0;
}
.window-toolbar,
.toolbar-menu {
  position: fixed;
  display: flex;
  gap: 2px;
  padding: 4px;
  box-sizing: border-box;
  background: var(--surface-elevated);
  color: var(--text);
  border: 1px solid var(--border);
  border-radius: 10px;
  box-shadow: var(--shadow-elevated);
  max-width: 100vw;
}
.window-toolbar {
  align-items: center;
  user-select: none;
  transition: opacity var(--motion-fast, 120ms) var(--motion-ease-standard, ease);
}
.window-toolbar.is-hidden {
  opacity: 0;
  pointer-events: none;
  visibility: hidden;
}
.window-toolbar button {
  border: 0;
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  height: 30px;
  padding: 0 8px;
  color: inherit;
  background: transparent;
  cursor: pointer;
  border-radius: 5px;
  min-width: 0;
  font: inherit;
  font-size: 13px;
}
.window-toolbar span {
  overflow: hidden;
  white-space: nowrap;
  text-overflow: ellipsis;
  max-width: 116px;
}
.window-toolbar button:hover,
.window-toolbar button[aria-expanded="true"] {
  background: var(--control-hover);
}
.window-toolbar button[aria-pressed="true"] {
  color: var(--accent-text);
  background: var(--accent-soft);
}
.window-toolbar .toolbar-grip {
  cursor: grab;
  touch-action: none;
  color: var(--text-muted);
  padding: 0 4px;
}
.window-toolbar .toolbar-grip:active {
  cursor: grabbing;
}
.window-toolbar .toolbar-close {
  order: 1;
}
.window-toolbar .toolbar-close:hover {
  background: var(--danger-solid);
  color: var(--on-danger);
}
.toolbar-menu {
  flex-direction: column;
  width: min(264px, 100vw);
  overflow-y: auto;
}
.toolbar-menu button {
  flex: none;
  justify-content: flex-start;
}
.toolbar-menu span {
  max-width: 100%;
}
@media (max-width: 540px) {
  .window-toolbar > button > span {
    display: none;
  }
  .window-toolbar > button {
    padding: 0 5px;
    gap: 2px;
  }
}
</style>
