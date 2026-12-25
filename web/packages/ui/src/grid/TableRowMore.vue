<script setup lang="ts">
import MotionTransition from "../MotionTransition.vue";
import { ChevronDown } from "lucide-vue-next";
import { nextTick, onBeforeUnmount, ref, shallowRef, watch } from "vue";

const root = ref<HTMLElement>();
const popup = ref<HTMLElement>();
const open = ref(false);
const portalTarget = shallowRef<HTMLElement | string>("body");
const position = ref({ left: "0px", top: "0px" });
type ScrollPosition = { left: number; top: number };
let openingScrollSnapshot = new Map<EventTarget, ScrollPosition>();
onBeforeUnmount(() => popup.value?.hidePopover());

function close(): void {
  open.value = false;
  openingScrollSnapshot.clear();
}

function captureOpeningScroll(element: HTMLElement): Map<EventTarget, ScrollPosition> {
  const snapshot = new Map<EventTarget, ScrollPosition>();
  for (let current: HTMLElement | null = element; current; current = current.parentElement)
    snapshot.set(current, { left: current.scrollLeft, top: current.scrollTop });
  const scrollingElement = document.scrollingElement;
  if (scrollingElement)
    snapshot.set(document, {
      left: scrollingElement.scrollLeft,
      top: scrollingElement.scrollTop,
    });
  snapshot.set(window, { left: window.scrollX, top: window.scrollY });
  return snapshot;
}

function scrollPosition(target: EventTarget): ScrollPosition | undefined {
  if (target === window) return { left: window.scrollX, top: window.scrollY };
  if (target === document) {
    const scrollingElement = document.scrollingElement;
    return scrollingElement
      ? { left: scrollingElement.scrollLeft, top: scrollingElement.scrollTop }
      : undefined;
  }
  return target instanceof HTMLElement
    ? { left: target.scrollLeft, top: target.scrollTop }
    : undefined;
}

function scroll(event: Event): void {
  if (!openingScrollSnapshot.has(event.target ?? window)) return close();
  for (const [target, initial] of openingScrollSnapshot) {
    const current = scrollPosition(target);
    if (!current || current.left !== initial.left || current.top !== initial.top) return close();
  }
}

async function toggle(): Promise<void> {
  if (open.value) return close();
  const trigger = root.value;
  const bounds = trigger?.getBoundingClientRect();
  if (!trigger || !bounds) return close();
  openingScrollSnapshot = captureOpeningScroll(trigger);
  open.value = true;
  // Keep the menu inside its modal's interactive subtree, above clipped table content.
  portalTarget.value = root.value?.closest<HTMLElement>("dialog[open]") ?? "body";
  position.value = {
    left: `${Math.max(8, Math.min(innerWidth - 140, bounds.right - 132))}px`,
    top: `${bounds.bottom + 6}px`,
  };
  await nextTick();
  if (!open.value) return;
  popup.value?.showPopover();
  const menuBounds = popup.value?.getBoundingClientRect();
  if (menuBounds) {
    position.value = {
      left: `${Math.max(8, Math.min(innerWidth - menuBounds.width - 8, bounds.right - menuBounds.width))}px`,
      top: `${Math.max(8, menuBounds.bottom > innerHeight - 8 ? bounds.top - menuBounds.height - 6 : bounds.bottom + 6)}px`,
    };
  }
  // Teleported menus must not scroll the desktop or the table while taking keyboard focus.
  popup.value
    ?.querySelector<HTMLButtonElement>("button:not(:disabled)")
    ?.focus({ preventScroll: true });
}

function outside(event: PointerEvent): void {
  if (!(event.target instanceof Node)) return;
  if (!root.value?.contains(event.target) && !popup.value?.contains(event.target)) close();
}

function keydown(event: KeyboardEvent): void {
  if (!open.value || event.key !== "Escape") return;
  event.preventDefault();
  close();
  root.value?.querySelector<HTMLButtonElement>("button")?.focus({ preventScroll: true });
}

watch(open, (value, _previous, onCleanup) => {
  if (!value) return;
  window.addEventListener("pointerdown", outside, true);
  window.addEventListener("keydown", keydown);
  window.addEventListener("resize", close);
  window.addEventListener("scroll", scroll, true);
  onCleanup(() => {
    window.removeEventListener("pointerdown", outside, true);
    window.removeEventListener("keydown", keydown);
    window.removeEventListener("resize", close);
    window.removeEventListener("scroll", scroll, true);
  });
});
</script>

<template>
  <span ref="root" class="table-row-more">
    <button
      data-row-more-trigger
      type="button"
      :aria-expanded="open"
      aria-haspopup="menu"
      @click="toggle"
    >
      更多 <ChevronDown :size="13" />
    </button>
  </span>
  <Teleport :to="portalTarget">
    <MotionTransition>
      <div
        v-if="open"
        ref="popup"
        popover="manual"
        data-row-more-content
        class="table-row-more__content"
        role="menu"
        :style="position"
        @click="($event.target as HTMLElement).closest('button') && close()"
      >
        <slot />
      </div>
    </MotionTransition>
  </Teleport>
</template>

<style scoped>
.table-row-more {
  display: inline-flex;
  flex-shrink: 0;
}
.table-row-more > button {
  display: inline-flex;
  flex-shrink: 0;
  height: 28px;
  align-items: center;
  gap: 4px;
  padding: 0 8px;
  border: 0;
  border-radius: 4px;
  background: transparent;
  color: var(--accent-text);
  cursor: pointer;
  font: inherit;
  white-space: nowrap;
  transition: background-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease);
}
.table-row-more > button:hover {
  background: var(--accent-subtle);
}
.table-row-more > button:focus-visible {
  background: var(--accent-subtle);
  outline: 2px solid var(--accent);
  outline-offset: 2px;
}
.table-row-more__content {
  position: fixed;
  inset: auto;
  z-index: 10000;
  display: grid;
  min-width: 132px;
  margin: 0;
  padding: 5px;
  border: 1px solid var(--border-strong);
  border-radius: 8px;
  background: var(--surface-elevated);
  color: var(--text);
  box-shadow: var(--shadow-elevated);
}
</style>
