<script setup lang="ts">
import { ref, useId, watch, onBeforeUnmount, nextTick } from "vue";
const props = defineProps<{
  label: string;
  disabled?: boolean;
  warning?: boolean;
  testId?: string;
}>();
const emit = defineEmits<{ open: [] }>();
const anchor = ref<HTMLButtonElement>();
const panel = ref<HTMLElement>();
const id = useId();
const open = ref(false);
let observer: ResizeObserver | undefined;
function position() {
  const button = anchor.value,
    menu = panel.value;
  if (!button || !menu || !menu.matches(":popover-open")) return;
  const rect = button.getBoundingClientRect();
  const pane = button.closest(".dw-center-pane")?.getBoundingClientRect();
  const min = Math.max(8, (pane?.left ?? 0) + 8);
  const max = Math.min(innerWidth - 8, (pane?.right ?? innerWidth) - 8);
  menu.style.maxWidth = Math.max(120, max - min) + "px";
  const width = menu.offsetWidth;
  menu.style.left =
    Math.max(min, Math.min(max - width, rect.left + (rect.width - width) / 2)) + "px";
  menu.style.bottom = Math.max(8, innerHeight - rect.top + 7) + "px";
  menu.style.maxHeight = Math.max(60, rect.top - 16) + "px";
}
function stop() {
  observer?.disconnect();
  window.removeEventListener("resize", position);
  document.removeEventListener("scroll", position, true);
}
function toggle() {
  open.value = !!panel.value?.matches(":popover-open");
  stop();
  if (!open.value) return;
  emit("open");
  observer = new ResizeObserver(position);
  if (panel.value) observer.observe(panel.value);
  if (anchor.value) observer.observe(anchor.value);
  const pane = anchor.value?.closest(".dw-center-pane");
  if (pane) observer.observe(pane);
  window.addEventListener("resize", position);
  document.addEventListener("scroll", position, true);
  void nextTick(position);
}
function close() {
  panel.value?.hidePopover();
  anchor.value?.focus();
}
watch(
  () => props.disabled,
  (v) => {
    if (v) panel.value?.hidePopover();
  },
);
onBeforeUnmount(stop);
</script>
<template>
  <button
    type="button"
    ref="anchor"
    :data-testid="testId"
    class="dw-choice"
    :class="{ 'dw-choice-warning': warning }"
    :aria-label="label"
    :popovertarget="id"
    :aria-expanded="open"
    :disabled="disabled"
  >
    <slot name="button" />
  </button>
  <div
    :id="id"
    ref="panel"
    popover="auto"
    class="dw-choice-popover"
    role="group"
    :aria-label="label"
    @toggle="toggle"
  >
    <slot :close="close" />
  </div>
</template>
