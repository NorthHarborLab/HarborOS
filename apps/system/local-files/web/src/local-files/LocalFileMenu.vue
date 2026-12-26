<script setup lang="ts">
import { ref, watch, nextTick } from "vue";

const props = defineProps<{
  anchor: { x: number; y: number; trigger?: HTMLElement };
  label: string;
}>();
const emit = defineEmits<{ close: [] }>();
const menu = ref<HTMLElement>();
const left = ref(0);
const top = ref(0);

function items() {
  return [...(menu.value?.querySelectorAll<HTMLButtonElement>("button:not(:disabled)") ?? [])];
}

watch(
  () => props.anchor,
  async (anchor) => {
    await nextTick();
    if (!menu.value || props.anchor !== anchor) return;
    const { width, height } = menu.value.getBoundingClientRect();
    const trigger = anchor.trigger?.getBoundingClientRect();
    const x = trigger?.left ?? anchor.x;
    const y = trigger ? trigger.bottom + 4 : anchor.y;
    const spaceRight = window.innerWidth - width - 8;
    const spaceBelow = window.innerHeight - height - 8;
    left.value = Math.max(8, x <= spaceRight ? x : trigger ? spaceRight : x - width);
    top.value = Math.max(8, y <= spaceBelow ? y : (trigger ? trigger.top - 4 : y) - height);
    menu.value.scrollTop = 0;
    items()[0]?.focus({ preventScroll: true });
  },
  { immediate: true },
);

function onKey(event: KeyboardEvent) {
  if (event.key === "Escape" || event.key === "Tab") {
    if (event.key === "Escape") event.preventDefault();
    props.anchor.trigger?.focus();
    emit("close");
    return;
  }
  if (!["ArrowDown", "ArrowUp", "Home", "End"].includes(event.key)) return;
  event.preventDefault();
  const buttons = items();
  const index = buttons.findIndex((item) => item === document.activeElement);
  const next =
    event.key === "Home"
      ? 0
      : event.key === "End"
        ? buttons.length - 1
        : index + (event.key === "ArrowDown" ? 1 : -1);
  buttons.at(next % buttons.length)?.focus();
}
</script>

<template>
  <div
    ref="menu"
    class="lf-context-menu"
    role="group"
    :aria-label="label"
    :style="{ left: left + 'px', top: top + 'px' }"
    @contextmenu.prevent
    @keydown.stop="onKey"
    @click.stop="($event.target as Element).closest('button:not(:disabled)') && emit('close')"
  >
    <slot />
  </div>
</template>
