<script setup lang="ts">
import MotionTransition from "@mistyberry/desktop-sdk/ui/MotionTransition.vue";
import { ChevronDown } from "lucide-vue-next";
import { nextTick, ref, useId, watch } from "vue";
import type { MoreAction } from "../definitions/rowActions";
import { t } from "../i18n";

const props = defineProps<{
  disabled: boolean;
  items: readonly { key: MoreAction; label: string }[];
}>();
const emit = defineEmits<{ select: [action: MoreAction]; open: [value: boolean] }>();
const trigger = ref<HTMLButtonElement>();
const panel = ref<HTMLElement>();
const expanded = ref(false);
const menuId = useId();
const position = ref({ left: "0px", top: "0px" });

function close(restore = false) {
  if (!expanded.value) return;
  expanded.value = false;
  if (restore) trigger.value?.focus({ preventScroll: true });
}
function select(action: MoreAction) {
  close(true);
  emit("select", action);
}
function outside(event: Event) {
  const node = event.target;
  if (node instanceof Node && !trigger.value?.contains(node) && !panel.value?.contains(node)) {
    close();
  }
}
function dismiss() {
  close();
}
function scroll(event: Event) {
  if (event.target instanceof Node && panel.value?.contains(event.target)) return;
  close();
}
function keyboard(event: KeyboardEvent) {
  if (event.key === "Escape") {
    event.preventDefault();
    event.stopPropagation();
    close(true);
    return;
  }
  if (event.key === "Tab") {
    close(true);
    return;
  }
  const buttons = Array.from(panel.value?.querySelectorAll("button") ?? []);
  if (!buttons.length) return;
  const index = buttons.findIndex((button) => button === document.activeElement);
  const targets: Record<string, number> = {
    ArrowDown: (index + 1) % buttons.length,
    ArrowUp: (index + buttons.length - 1) % buttons.length,
    Home: 0,
    End: buttons.length - 1,
  };
  const next = targets[event.key];
  if (next !== undefined) {
    event.preventDefault();
    buttons[next]?.focus();
  }
}
async function open(last = false) {
  if (expanded.value || !props.items.length) return;
  expanded.value = true;
  await nextTick();
  const anchor = trigger.value?.getBoundingClientRect();
  const menu = panel.value;
  if (!expanded.value || !anchor || !menu) return;
  const { offsetWidth: width, offsetHeight: height } = menu;
  const below = anchor.bottom + 4;
  const left = anchor.left + width + 8 > innerWidth ? anchor.right - width : anchor.left;
  const top = below + height + 8 > innerHeight ? anchor.top - height - 4 : below;
  position.value = {
    left: Math.max(8, Math.min(left, innerWidth - width - 8)) + "px",
    top: Math.max(8, Math.min(top, innerHeight - height - 8)) + "px",
  };
  await nextTick();
  if (expanded.value) {
    menu
      .querySelector<HTMLButtonElement>(last ? "button:last-child" : "button")
      ?.focus({ preventScroll: true });
  }
}
watch(
  () => props.items.map((item) => item.key).join(),
  () => close(true),
);
watch(
  expanded,
  (value, _, cleanup) => {
    if (!value) return;
    emit("open", true);
    const controller = new AbortController();
    const options = { capture: true, signal: controller.signal };
    document.addEventListener("pointerdown", outside, options);
    document.addEventListener("focusin", outside, options);
    document.addEventListener("keydown", keyboard, options);
    window.addEventListener("scroll", scroll, options);
    window.addEventListener("resize", dismiss, options);
    cleanup(() => {
      controller.abort();
      emit("open", false);
    });
  },
  { flush: "sync" },
);
</script>
<template>
  <button
    ref="trigger"
    :disabled="disabled"
    type="button"
    class="button more-button"
    aria-haspopup="menu"
    :aria-controls="expanded ? menuId : undefined"
    :aria-expanded="expanded"
    @click="expanded ? close(true) : open()"
    @keydown.down.prevent="open()"
    @keydown.up.prevent="open(true)"
  >
    {{ t("more") }}<ChevronDown :size="14" aria-hidden="true" />
  </button>
  <Teleport to="body">
    <MotionTransition preset="panel">
      <div
        v-if="expanded"
        :id="menuId"
        ref="panel"
        role="menu"
        :aria-label="t('moreActionsAria')"
        class="more-menu"
        :style="position"
      >
        <button
          v-for="item in items"
          :key="item.key"
          role="menuitem"
          tabindex="-1"
          type="button"
          :data-danger="item.key === 'archive' || undefined"
          @click="select(item.key)"
        >
          {{ item.label }}
        </button>
      </div>
    </MotionTransition>
  </Teleport>
</template>
<style scoped>
.more-menu {
  position: fixed;
  z-index: 2000;
  display: grid;
  width: min(160px, calc(100vw - 16px));
  max-height: calc(100dvh - 16px);
  overflow: auto;
  padding: 4px;
  background: var(--surface-elevated);
  border: 1px solid var(--border);
  box-shadow: var(--shadow-soft);
  border-radius: 8px;
}
.more-menu button {
  display: inline-flex;
  align-items: center;
  justify-content: flex-start;
  line-height: 1;
  min-height: 32px;
  padding: 0 14px;
  background: transparent;
  border: 0;
  border-radius: 6px;
  color: var(--text);
  font-size: 13px;
}
.more-menu button:hover,
.more-menu button:focus-visible {
  background: var(--control-hover);
}
.more-menu button:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: -2px;
}
.more-menu button:active {
  background: var(--control-active);
}
.more-menu button[data-danger="true"] {
  color: var(--danger);
}
</style>
