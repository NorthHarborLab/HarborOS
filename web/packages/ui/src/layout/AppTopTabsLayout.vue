<script setup lang="ts">
import { computed, onBeforeUnmount, useId } from "vue";
import AppIcon from "../AppIcon.vue";
import AppLoadingOverlay from "../AppLoadingOverlay.vue";
import AppPageTransition from "../AppPageTransition.vue";
import { createTranslator } from "../locale";
import type { AppNavItem, AppTopTabsLayoutProps } from "./types";
import { useAppLayout } from "./useAppLayout";

const props = withDefaults(defineProps<AppTopTabsLayoutProps>(), {
  modelValue: undefined,
  animated: true,
  transitionDirection: "horizontal",
  loading: false,
  contentPadding: true,
});

const emit = defineEmits<{
  "update:modelValue": [id: string];
  select: [item: AppNavItem];
}>();

const t = createTranslator({
  tabsAriaLabel: {
    "zh-CN": "视图标签页",
    "en-US": "View tabs",
  },
});

const baseId = useId();
const buttonRefs = new Map<string, HTMLButtonElement>();

function setButtonRef(id: string, element: unknown) {
  if (typeof HTMLButtonElement !== "undefined" && element instanceof HTMLButtonElement) {
    buttonRefs.set(id, element);
  } else if (element && typeof (element as { focus?: unknown }).focus === "function") {
    buttonRefs.set(id, element as HTMLButtonElement);
  } else {
    buttonRefs.delete(id);
  }
}

onBeforeUnmount(() => {
  buttonRefs.clear();
});

const layout = useAppLayout({
  items: () => props.items,
  activeId: () => props.modelValue,
  collapsible: false,
  onSelect: (id, item) => {
    emit("update:modelValue", id);
    emit("select", item);
  },
});

const visibleItems = layout.visibleItems;
const activeId = layout.activeId;
const activeItem = layout.activeItem;
const resolvedAriaLabel = computed(() => props.ariaLabel || t("tabsAriaLabel"));

function handleKeydown(event: KeyboardEvent, currentItemId: string) {
  const next = layout.navigateByKey(event.key, "horizontal", currentItemId);
  if (!next) return;
  event.preventDefault();
  buttonRefs.get(next.id)?.focus({ preventScroll: true });
}

defineExpose({
  activeId,
  activeItem,
  select: layout.select,
});
</script>

<template>
  <div class="mistyberry-top-tabs-layout">
    <header class="mistyberry-top-tabs-layout__bar">
      <div v-if="$slots.leading" class="mistyberry-top-tabs-layout__leading">
        <slot name="leading" />
      </div>

      <div
        class="mistyberry-top-tabs-layout__tablist"
        role="tablist"
        aria-orientation="horizontal"
        :aria-label="resolvedAriaLabel"
      >
        <button
          v-for="item in visibleItems"
          :id="`${baseId}-tab-${item.id}`"
          :key="item.id"
          :ref="(el) => setButtonRef(item.id, el)"
          type="button"
          role="tab"
          class="mistyberry-top-tabs-layout__tab"
          :class="{ 'is-active': activeId === item.id }"
          :aria-selected="activeId === item.id"
          :aria-controls="`${baseId}-panel`"
          :title="item.title"
          :disabled="item.disabled"
          :tabindex="activeId === item.id ? 0 : -1"
          @click="layout.select(item.id)"
          @keydown="handleKeydown($event, item.id)"
        >
          <AppIcon v-if="item.icon" :name="item.icon" :size="16" />
          <span class="mistyberry-top-tabs-layout__label">{{ item.label }}</span>
          <span
            v-if="item.badge !== undefined && item.badge !== ''"
            class="mistyberry-top-tabs-layout__badge"
          >
            {{ item.badge }}
          </span>
          <span class="mistyberry-top-tabs-layout__indicator" aria-hidden="true" />
        </button>
      </div>

      <div v-if="$slots.actions" class="mistyberry-top-tabs-layout__actions">
        <slot name="actions" :active-id="activeId" :active-item="activeItem" />
      </div>
    </header>

    <div v-if="$slots.toolbar" class="mistyberry-top-tabs-layout__subtoolbar">
      <slot name="toolbar" :active-id="activeId" :active-item="activeItem" />
    </div>

    <section
      :id="`${baseId}-panel`"
      role="tabpanel"
      :aria-labelledby="activeId ? `${baseId}-tab-${activeId}` : undefined"
      class="mistyberry-top-tabs-layout__content"
      :class="{ 'is-padded': contentPadding }"
    >
      <AppPageTransition
        :page-key="activeId"
        :direction="transitionDirection"
        :disabled="!animated"
      >
        <div class="mistyberry-top-tabs-layout__page">
          <slot :active-id="activeId" :active-item="activeItem" />
        </div>
      </AppPageTransition>
      <AppLoadingOverlay :visible="loading" :text="loadingText" />
    </section>
  </div>
</template>

<style scoped>
.mistyberry-top-tabs-layout {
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

.mistyberry-top-tabs-layout__bar {
  display: flex;
  align-items: center;
  gap: 8px;
  flex: none;
  min-height: 42px;
  padding: 0 12px;
  background-color: var(--surface-muted);
  border-bottom: 1px solid var(--border);
}

.mistyberry-top-tabs-layout__leading {
  display: flex;
  align-items: center;
  gap: 8px;
  flex: none;
}

.mistyberry-top-tabs-layout__tablist {
  display: flex;
  align-items: center;
  gap: 4px;
  flex: 1 1 auto;
  min-width: 0;
  overflow-x: auto;
  scrollbar-width: none;
}

.mistyberry-top-tabs-layout__tablist::-webkit-scrollbar {
  display: none;
}

.mistyberry-top-tabs-layout__tab {
  position: relative;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  flex: none;
  min-height: 34px;
  padding: 0 12px;
  font-family: var(--font-sans);
  font-size: 13px;
  font-weight: 400;
  line-height: 1;
  color: var(--text-muted);
  white-space: nowrap;
  background: transparent;
  border: 0;
  border-radius: 6px;
  cursor: pointer;
  transition:
    background-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out),
    color var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out);
}

.mistyberry-top-tabs-layout__tab:hover:not(:disabled) {
  color: var(--text);
  background-color: var(--control-hover);
}

.mistyberry-top-tabs-layout__tab.is-active {
  font-weight: 600;
  color: var(--text-strong);
  background-color: var(--surface);
}

.mistyberry-top-tabs-layout__tab:disabled {
  color: var(--text-subtle);
  opacity: 0.55;
  cursor: not-allowed;
}

.mistyberry-top-tabs-layout__tab:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: -2px;
  box-shadow: none;
}

.mistyberry-top-tabs-layout__indicator {
  position: absolute;
  bottom: 0;
  left: 50%;
  width: 16px;
  height: 3px;
  margin-left: -8px;
  background-color: var(--accent);
  border-radius: 999px;
  transform: scaleX(0);
  transform-origin: center;
  opacity: 0;
  transition:
    transform var(--motion-normal, 160ms) var(--motion-ease-standard, ease-out),
    opacity var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out);
}

.mistyberry-top-tabs-layout__tab.is-active .mistyberry-top-tabs-layout__indicator {
  transform: scaleX(1);
  opacity: 1;
}

.mistyberry-top-tabs-layout__badge {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-width: 18px;
  height: 18px;
  padding: 0 5px;
  font-size: 11px;
  font-weight: 600;
  font-variant-numeric: tabular-nums;
  color: var(--text-muted);
  background-color: var(--surface-subtle);
  border-radius: 999px;
}

.mistyberry-top-tabs-layout__tab.is-active .mistyberry-top-tabs-layout__badge {
  color: var(--accent-text);
  background-color: var(--accent-soft);
}

.mistyberry-top-tabs-layout__actions {
  display: flex;
  align-items: center;
  gap: 8px;
  flex: none;
  margin-left: auto;
}

.mistyberry-top-tabs-layout__subtoolbar {
  flex: none;
  border-bottom: 1px solid var(--border);
}

.mistyberry-top-tabs-layout__content {
  position: relative;
  display: flex;
  flex-direction: column;
  flex: 1 1 auto;
  min-width: 0;
  min-height: 0;
  overflow: auto;
}

.mistyberry-top-tabs-layout__content.is-padded .mistyberry-top-tabs-layout__page {
  padding: 16px;
}

.mistyberry-top-tabs-layout__page {
  display: flex;
  flex-direction: column;
  flex: 1 1 auto;
  min-width: 0;
  min-height: 0;
}

@media (prefers-reduced-motion: reduce) {
  .mistyberry-top-tabs-layout__tab,
  .mistyberry-top-tabs-layout__indicator {
    transition: none;
  }
}
</style>
