<script setup lang="ts">
import { computed, nextTick, onMounted, onBeforeUnmount, reactive, ref, watch } from "vue";
import {
  animateElementFromTo,
  clearMotionStyles,
  finishElementMotion,
  type MotionHandle,
} from "@desktop/ui/motionEngine";
import MotionTransition from "@desktop/ui/MotionTransition.vue";
import WindowControls from "@desktop/ui/WindowControls.vue";
import { useMotion } from "@desktop/ui/useMotion";
import { RotateCw, AlertTriangle, Info, Pin, PanelsTopLeft, Settings } from "lucide-vue-next";
import AppIcon from "@desktop/ui/AppIcon.vue";
import {
  clampBounds,
  resizeBounds,
  restoredDragBounds,
  windowZIndex,
  snapBounds,
  dragSnapTarget,
  snapSides,
  TASKBAR_HEIGHT,
} from "@desktop/core";
import { useDesktopDrag, type ResizeEdge } from "../features/desktop/useDesktopDrag";
import { snapLabels } from "../features/desktop/snapLayouts";
import type { Bounds, DesktopWindow, SnapSide } from "@desktop/core";
import { useAuthStore } from "../features/auth/store";
import { getShellLabels } from "../features/settings/i18n";
import ModuleInfo from "./ModuleInfo.vue";
const props = defineProps<{
  item: DesktopWindow;
  mediaPolicy?: string;
  src: string;
  allowedOrigins: readonly string[];
  updateAvailable: boolean;
}>();
const emit = defineEmits<{
  focus: [];
  minimize: [];
  maximize: [];
  snap: [side: SnapSide | "restore"];
  close: [];
  reload: [];
  toggleTop: [];
  settings: [];
  bounds: [Bounds];
  restoreDrag: [Bounds];
  loaded: [HTMLIFrameElement];
}>();
const auth = useAuthStore();
const labels = computed(() => getShellLabels(auth.user?.preferredLocale));
const frame = ref<HTMLIFrameElement>();
const sandbox = computed(() => {
  return "allow-scripts allow-same-origin allow-forms allow-downloads";
});
const frameSrcCheck = computed<{ valid: boolean; reason?: string }>(() => {
  if (props.src === "about:blank") return { valid: true };
  try {
    const parsed = new URL(props.src);
    if (parsed.protocol !== "http:" && parsed.protocol !== "https:") {
      return { valid: false, reason: labels.value.frameProtocol };
    }
    if (parsed.username || parsed.password) {
      return { valid: false, reason: labels.value.frameCredentials };
    }
    if (typeof window !== "undefined" && parsed.origin === window.location.origin) {
      return { valid: false, reason: labels.value.frameIsolation };
    }
    if (
      !props.allowedOrigins?.includes(parsed.origin) ||
      parsed.origin !== new URL(props.item.app.entryUrl).origin
    ) {
      return { valid: false, reason: labels.value.frameOrigin };
    }
    return { valid: true };
  } catch {
    return { valid: false, reason: labels.value.frameUrl };
  }
});
const safeFrameSrc = computed(() => (frameSrcCheck.value.valid ? props.src : "about:blank"));
const frameReady = ref(props.src.startsWith("about:blank"));
let mountFrame = 0;
onMounted(() => {
  if (frameReady.value) return;
  mountFrame = requestAnimationFrame(() => {
    mountFrame = requestAnimationFrame(() => {
      frameReady.value = true;
    });
  });
});
const dragging = ref(false);
const informationOpen = ref(false);
const layoutOpen = ref(false);
const snapTarget = ref<SnapSide | "top">();
const viewportSize = ref({ width: innerWidth, height: innerHeight });
const layoutGroups = [snapSides.slice(0, 2), snapSides.slice(2)];
const canSnap = (side: SnapSide) =>
  Boolean(snapBounds(side, viewportSize.value, props.item.app.minSize));
const snapPreview = computed(() => {
  const target = snapTarget.value;
  if (!target) return undefined;
  const bounds =
    target === "top"
      ? {
          x: 0,
          y: 0,
          width: viewportSize.value.width,
          height: viewportSize.value.height - TASKBAR_HEIGHT,
        }
      : snapBounds(target, viewportSize.value, props.item.app.minSize);
  return bounds
    ? {
        left: `${bounds.x}px`,
        top: `${bounds.y}px`,
        width: `${bounds.width}px`,
        height: `${bounds.height}px`,
      }
    : undefined;
});
function chooseLayout(side: SnapSide | "restore") {
  layoutOpen.value = false;
  emit("snap", side);
}
function updateViewport() {
  viewportSize.value = { width: innerWidth, height: innerHeight };
}
window.addEventListener("resize", updateViewport);

const motion = useMotion();
const windowElement = ref<HTMLElement>();
const visible = ref(!props.item.minimized);
watch(
  () => props.item.minimized,
  async (minimized) => {
    clearBoundsTween();
    if (!minimized) visible.value = true;
    await nextTick();
    if (!windowElement.value || props.item.minimized !== minimized) return;
    if (minimized)
      motion.leave(
        windowElement.value,
        () => {
          if (props.item.minimized) visible.value = false;
        },
        "window",
      );
    else motion.enter(windowElement.value, undefined, "window");
  },
);
const visualBounds = reactive({ ...props.item.bounds });
let boundsAnimation: MotionHandle | undefined;
function clearBoundsTween() {
  boundsAnimation?.kill();
  boundsAnimation = undefined;
  if (windowElement.value) {
    clearMotionStyles(windowElement.value, ["transform", "transformOrigin", "willChange"]);
  }
}
watch(
  () => ({ ...props.item.bounds, maximized: props.item.maximized, snapped: props.item.snapped }),
  (next, previous) => {
    if (dragging.value) return;
    clearBoundsTween();
    const { x, y, width, height } = next;
    const from = { ...visualBounds };
    Object.assign(visualBounds, { x, y, width, height });
    if (
      previous &&
      (from.x !== x || from.y !== y || from.width !== width || from.height !== height) &&
      (next.maximized !== previous.maximized || next.snapped !== previous.snapped) &&
      !motion.reduced.value &&
      windowElement.value &&
      width > 0 &&
      height > 0
    ) {
      // Animate maximize/restore/snap on the compositor layer instead of tweening layout bounds.
      const element = windowElement.value;
      // Finish an interrupted enter before taking ownership of transform.
      if (element.dataset.motion === "enter") {
        finishElementMotion(element);
      }
      if (!element.isConnected || windowElement.value !== element) return;
      const dx = from.x - x;
      const dy = from.y - y;
      const scaleX = Math.max(0.2, from.width / width);
      const scaleY = Math.max(0.2, from.height / height);
      element.style.transformOrigin = "0 0";
      element.style.willChange = "transform";
      boundsAnimation = animateElementFromTo(
        element,
        { x: dx, y: dy, scaleX, scaleY },
        {
          x: 0,
          y: 0,
          scaleX: 1,
          scaleY: 1,
          duration: 0.24,
          ease: "power3.out",
          overwrite: "auto",
          clearProps: ["transform", "transformOrigin", "willChange"],
          onComplete: () => {
            boundsAnimation = undefined;
          },
        },
      );
    }
  },
);
watch(motion.reduced, (reduced) => {
  if (reduced && !dragging.value) {
    clearBoundsTween();
    Object.assign(visualBounds, props.item.bounds);
  }
});
const displayBounds = computed(() => props.item.compactBounds ?? visualBounds);
const style = computed(() => ({
  left: `${displayBounds.value.x}px`,
  top: `${displayBounds.value.y}px`,
  width: `${displayBounds.value.width}px`,
  height: `${displayBounds.value.height}px`,
  zIndex: windowZIndex(props.item),
}));
const edges: ResizeEdge[] = ["n", "ne", "e", "se", "s", "sw", "w", "nw"];
const drag = useDesktopDrag();
const interactive = "button, input, select, textarea, a, [contenteditable], [role=button]";
function start(event: PointerEvent, edge?: ResizeEdge) {
  const element = windowElement.value;
  if (
    !element ||
    event.button !== 0 ||
    (event.target instanceof Element && event.target.closest(interactive))
  )
    return;
  event.preventDefault();
  if (edge) emit("focus");
  const restore = !edge && (props.item.maximized || Boolean(props.item.snapped));
  let origin = event;
  let initial = { ...props.item.bounds };
  let finalBounds = initial;
  drag(event, {
    edge,
    threshold: restore ? 6 : 0,
    start(point) {
      // Finish an interrupted enter before taking ownership of transform.
      if (element.dataset.motion === "enter") {
        finishElementMotion(element);
      }
      clearBoundsTween();
      dragging.value = true;
      if (restore) {
        initial = restoredDragBounds(
          props.item,
          viewportSize.value,
          point.clientX,
          point.clientY,
          event.clientY - initial.y,
        );
        origin = point;
        emit("restoreDrag", initial);
      }
      finalBounds = initial;
      Object.assign(visualBounds, initial);
      if (!edge) element.style.willChange = "transform";
    },
    update(point) {
      const dx = point.clientX - origin.clientX;
      const dy = point.clientY - origin.clientY;
      const viewport = viewportSize.value;
      const minimum = props.item.app.minSize;
      if (edge) {
        finalBounds = resizeBounds(initial, dx, dy, edge, minimum, viewport);
        Object.assign(visualBounds, finalBounds);
        return;
      }
      snapTarget.value = dragSnapTarget(point.clientX, point.clientY, viewport, minimum);
      finalBounds = clampBounds(
        { ...initial, x: initial.x + dx, y: initial.y + dy },
        viewport,
        minimum,
      );
      element.style.transform = `translate3d(${finalBounds.x - initial.x}px, ${finalBounds.y - initial.y}px, 0)`;
    },
    finish(released) {
      const target = released && snapTarget.value;
      snapTarget.value = undefined;
      element.style.transform = "";
      element.style.willChange = "";
      Object.assign(visualBounds, finalBounds);
      if (target === "top") emit("maximize");
      else if (target) emit("snap", target);
      else emit("bounds", finalBounds);
      dragging.value = false;
    },
  });
}
function loaded() {
  if (frame.value && frameSrcCheck.value.valid) emit("loaded", frame.value);
}
function maximizeFromTitlebar(event: MouseEvent) {
  if (event.target instanceof Element && event.target.closest(interactive)) return;
  emit("maximize");
}
onBeforeUnmount(() => {
  // Release the browsing context before the window chrome finishes its leave animation.
  frame.value?.remove();
  frame.value = undefined;
  cancelAnimationFrame(mountFrame);
  window.removeEventListener("resize", updateViewport);
  clearBoundsTween();
});
</script>
<template>
  <section
    ref="windowElement"
    class="desktop-window"
    :class="{
      'is-maximized': item.maximized && !item.compactBounds,
      'is-headerless': item.headerless,
      'is-dragging': dragging,
      'is-minimized': !visible,
    }"
    :inert="item.minimized"
    :aria-hidden="item.minimized ? true : undefined"
    :style="style"
    :aria-label="item.title"
    @pointerdown="emit('focus')"
  >
    <header
      v-if="!item.headerless"
      class="window-titlebar"
      @pointerdown="start($event)"
      @dblclick="maximizeFromTitlebar"
    >
      <AppIcon
        :app-id="item.app.id"
        :name="item.app.icon"
        :src="item.app.iconUrl"
        :size="16"
      /><span class="window-title"
        >{{ item.title }}<span v-if="item.dirty" aria-label="有未保存内容"> ·</span></span
      ><span class="version-label">{{ item.app.version }}</span
      ><button v-if="updateAvailable" class="update-button" @click="emit('reload')">
        更新可用
      </button>
      <div class="window-controls">
        <button
          v-if="item.settingsEnabled"
          type="button"
          :class="{ active: item.settingsActive }"
          :aria-label="item.settingsLabel || '设置'"
          :aria-pressed="Boolean(item.settingsActive)"
          data-testid="window-settings-button"
          @dblclick.stop
          @click="emit('settings')"
        >
          <Settings :size="14" />
        </button>
        <button
          aria-label="窗口布局"
          :aria-expanded="layoutOpen"
          @dblclick.stop
          @click="layoutOpen = !layoutOpen"
        >
          <PanelsTopLeft :size="14" />
        </button>
        <button
          :class="{ active: item.alwaysOnTop }"
          :aria-label="item.alwaysOnTop ? '取消保持最前' : '保持最前'"
          :aria-pressed="item.alwaysOnTop"
          @dblclick.stop
          @click="emit('toggleTop')"
        >
          <Pin :size="14" />
        </button>
        <button
          aria-label="模块信息"
          :aria-expanded="informationOpen"
          @dblclick.stop
          @click="informationOpen = !informationOpen"
        >
          <Info :size="14" />
        </button>
        <WindowControls
          :maximized="item.maximized"
          minimizable
          close-label="关闭窗口"
          restore-label="还原"
          @minimize="emit('minimize')"
          @maximize="emit('maximize')"
          @close="emit('close')"
        />
      </div>
    </header>
    <MotionTransition
      ><div
        v-if="layoutOpen && !item.headerless"
        class="window-layout-menu"
        role="group"
        aria-label="窗口布局选项"
        @keydown.esc="layoutOpen = false"
      >
        <div class="snap-layouts">
          <div v-for="group in layoutGroups" :key="group.length" class="snap-grid">
            <button
              v-for="side in group"
              :key="side"
              :aria-label="snapLabels[side]"
              :aria-pressed="item.snapped === side"
              :disabled="!canSnap(side)"
              @click="chooseLayout(side)"
            ></button>
          </div>
        </div>
        <button :disabled="!item.snapped && !item.maximized" @click="chooseLayout('restore')">
          还原窗口
        </button>
        <p v-if="!snapSides.every(canSnap)">灰色布局小于应用最小尺寸</p>
      </div></MotionTransition
    >
    <MotionTransition
      ><ModuleInfo
        v-if="informationOpen && !item.headerless"
        :app="item.app"
        @close="informationOpen = false"
    /></MotionTransition>
    <div class="window-content">
      <slot
        ><iframe
          v-if="frameReady && frameSrcCheck.valid && safeFrameSrc !== 'about:blank'"
          ref="frame"
          :allow="mediaPolicy"
          :src="safeFrameSrc"
          :aria-label="item.title"
          :sandbox="sandbox"
          referrerpolicy="no-referrer"
          loading="eager"
          @load="loaded"
      /></slot>
      <div v-if="!frameSrcCheck.valid" class="window-overlay" role="alert">
        <AlertTriangle :size="32" />
        <h3>{{ labels.frameError }}</h3>
        <p>{{ frameSrcCheck.reason }}</p>
      </div>
      <div
        v-else-if="item.status === 'loading' || (!frameReady && src !== 'about:blank')"
        class="window-overlay"
      >
        <span class="spinner" />
        <p>正在打开 {{ item.app.name }}…</p>
      </div>
      <div v-else-if="item.status === 'failed'" class="window-overlay">
        <AlertTriangle :size="32" />
        <h3>应用暂时无法打开</h3>
        <p>{{ item.error }}</p>
        <button class="button primary" @click="emit('reload')"><RotateCw :size="16" />重试</button>
      </div>
    </div>
    <template v-if="!item.maximized && !item.compactBounds"
      ><div
        v-for="edge in edges"
        :key="edge"
        class="resize-handle"
        :class="`resize-${edge}`"
        @pointerdown.stop="start($event, edge)"
    /></template>
    <Teleport to="body"
      ><MotionTransition
        ><div
          v-if="snapPreview"
          class="snap-preview"
          :style="snapPreview"
          aria-hidden="true" /></MotionTransition
    ></Teleport>
  </section>
</template>

<style scoped>
/* Keep the layout box and browsing context alive: display:none can collapse virtual lists. */
.desktop-window.is-minimized {
  visibility: hidden;
  pointer-events: none;
}

.snap-preview {
  position: fixed;
  z-index: 9990;
  pointer-events: none;
  border: 2px solid var(--accent);
  background: color-mix(in srgb, var(--accent) 16%, transparent);
  border-radius: 8px;
  box-sizing: border-box;
}
.window-layout-menu {
  position: absolute;
  top: 44px;
  right: 80px;
  z-index: 5;
  width: 220px;
  padding: 6px;
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--surface-elevated);
  box-shadow: var(--shadow-elevated);
}
.window-layout-menu button {
  display: block;
  width: 100%;
  border: 0;
  border-radius: 6px;
  background: transparent;
  color: var(--text);
  padding: 8px 10px;
  text-align: left;
  cursor: pointer;
}
.window-layout-menu button:hover:not(:disabled) {
  background: var(--control-hover);
}
.window-layout-menu button:disabled {
  opacity: 0.45;
  cursor: default;
}
.snap-layouts {
  display: flex;
  gap: 12px;
  padding: 8px;
}
.snap-grid {
  display: grid;
  grid-template-columns: repeat(2, 1fr);
  gap: 4px;
  flex: 1;
  height: 68px;
}
.window-layout-menu .snap-grid button {
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  background: var(--surface-subtle);
}
.window-layout-menu
  .snap-grid
  button:is(:hover, :focus-visible, [aria-pressed="true"]):not(:disabled) {
  background: var(--accent);
  border-color: var(--accent);
}
.window-layout-menu .snap-grid button:active:not(:disabled) {
  background: var(--accent-pressed);
}
.window-layout-menu p {
  color: var(--text-muted);
  font-size: 12px;
  padding: 0 10px;
}

.desktop-window {
  position: absolute;
  min-width: 0;
  min-height: 0;
}
.window-titlebar {
  user-select: none;
  touch-action: none;
}
.window-controls button.active {
  color: var(--accent-text);
  background: var(--accent-soft);
}
.window-controls button.active:hover {
  background: var(--control-hover);
}
.window-controls button:active {
  color: var(--text-strong);
  background: var(--control-active);
}
.resize-handle {
  touch-action: none;
}
</style>
