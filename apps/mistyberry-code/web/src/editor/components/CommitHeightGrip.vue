<script setup lang="ts">
import { computed, inject, onBeforeUnmount, onMounted, ref } from "vue";
import { commitHeightKey, defaultCommitHeight } from "../workspace/layout";

const saved = inject(commitHeightKey, ref(defaultCommitHeight));
const grip = ref<HTMLElement>();
const minimum = 50;
const maximum = ref(defaultCommitHeight);
const draft = ref<number>();
const clamp = (height: number) => Math.round(Math.min(maximum.value, Math.max(minimum, height)));
const height = computed(() => clamp(draft.value ?? saved.value));
let drag: { id: number; start: number; height: number } | undefined;
let observer: ResizeObserver;
onMounted(() => {
  const box = grip.value!.parentElement!;
  const panel = box.parentElement!;
  const controls = box.querySelector(".dw-commit-footer")!;
  observer = new ResizeObserver(() => {
    // 窄栏给文件树保留最小高度，宽栏的树与输入框并排。
    const tree = getComputedStyle(panel).display === "grid" ? 0 : 104;
    maximum.value = Math.max(minimum, panel.clientHeight - controls.clientHeight - tree - 24);
  });
  observer.observe(panel);
  observer.observe(controls);
});
onBeforeUnmount(() => observer.disconnect());
function begin(event: PointerEvent) {
  if (event.button !== 0 || drag) return;
  grip.value!.setPointerCapture(event.pointerId);
  drag = { id: event.pointerId, start: event.clientY, height: height.value };
}
function move(event: PointerEvent) {
  if (drag?.id === event.pointerId) draft.value = clamp(drag.height + drag.start - event.clientY);
}
function finish(event: PointerEvent) {
  if (drag?.id !== event.pointerId) return;
  if (event.type === "pointerup" && draft.value !== undefined) saved.value = height.value;
  drag = undefined;
  draft.value = undefined;
}
function resize(event: KeyboardEvent) {
  if (event.key !== "ArrowUp" && event.key !== "ArrowDown") return;
  event.preventDefault();
  saved.value = clamp(height.value + (event.key === "ArrowUp" ? 18 : -18));
}
</script>
<template>
  <div
    ref="grip"
    class="dw-message-grip"
    role="separator"
    tabindex="0"
    title="上下拖动调整提交消息高度，双击恢复默认"
    aria-label="调整提交消息高度"
    aria-orientation="horizontal"
    :aria-valuemin="minimum"
    :aria-valuemax="maximum"
    :aria-valuenow="height"
    @pointerdown="begin"
    @pointermove="move"
    @pointerup="finish"
    @pointercancel="finish"
    @lostpointercapture="finish"
    @keydown="resize"
    @dblclick="saved = defaultCommitHeight"
  />
  <slot :height="height" />
</template>
<style scoped>
.dw-message-grip {
  flex: none;
  height: 10px;
  display: grid;
  place-items: center;
  margin: -6px -8px -4px;
  cursor: ns-resize;
  touch-action: none;
  user-select: none;
}
.dw-message-grip::before {
  content: "";
  width: 36px;
  height: 3px;
  border-radius: 2px;
  background: var(--border-strong);
}
.dw-message-grip:is(:hover, :focus-visible, :active)::before {
  background: var(--accent);
}
</style>
