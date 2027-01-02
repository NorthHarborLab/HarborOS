<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, useId } from "vue";
import AppIcon from "../AppIcon.vue";
import AppLoadingOverlay from "../AppLoadingOverlay.vue";
import AppPageTransition from "../AppPageTransition.vue";
import { createTranslator } from "../locale";
import AppContextBar from "./AppContextBar.vue";
import type { AppNavItem, AppSidebarLayoutProps } from "./types";
import { useAppLayout } from "./useAppLayout";

const props = withDefaults(defineProps<AppSidebarLayoutProps>(), {
  modelValue: undefined,
  collapsed: undefined,
  defaultCollapsed: false,
  collapsible: true,
  autoCollapseWidth: 640,
  sidebarWidth: 204,
  collapsedWidth: 52,
  collapseButtonPosition: "bottom",
  animated: true,
  transitionDirection: "vertical",
  loading: false,
  contentPadding: true,
});

const emit = defineEmits<{
  "update:modelValue": [id: string];
  "update:collapsed": [collapsed: boolean];
  select: [item: AppNavItem];
}>();

const t = createTranslator({
  navAriaLabel: {
    "zh-CN": "应用侧边导航",
    "en-US": "Application navigation",
  },
  collapseSidebar: {
    "zh-CN": "收起侧栏",
    "en-US": "Collapse sidebar",
  },
  expandSidebar: {
    "zh-CN": "展开侧栏",
    "en-US": "Expand sidebar",
  },
});

const baseId = useId();
const rootRef = ref<HTMLElement>();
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

const layout = useAppLayout({
  items: () => props.items,
  activeId: () => props.modelValue,
  collapsed: () => props.collapsed,
  defaultCollapsed: props.defaultCollapsed,
  collapsible: () => props.collapsible,
  persistenceKey: () => props.persistenceKey,
  autoCollapseWidth: () => props.autoCollapseWidth,
  onSelect: (id, item) => {
    emit("update:modelValue", id);
    emit("select", item);
  },
  onCollapsedChange: (collapsed) => {
    emit("update:collapsed", collapsed);
  },
});

let stopObserver: (() => void) | undefined;
onMounted(() => {
  stopObserver = layout.observeContainer(rootRef.value);
});
onBeforeUnmount(() => {
  stopObserver?.();
  buttonRefs.clear();
});

const isCollapsed = layout.isCollapsed;
const activeId = layout.activeId;
const activeItem = layout.activeItem;
const groups = layout.groups;

const railStyle = computed(() => ({
  width: `${isCollapsed.value ? props.collapsedWidth : props.sidebarWidth}px`,
}));

const toggleLabel = computed(() =>
  isCollapsed.value ? t("expandSidebar") : t("collapseSidebar"),
);

const navLabel = computed(() => props.ariaLabel || t("navAriaLabel"));

function itemTooltip(item: AppNavItem): string | undefined {
  if (isCollapsed.value) {
    const base = item.title || item.label;
    return item.badge !== undefined && item.badge !== "" ? `${base} (${item.badge})` : base;
  }
  return item.title;
}

function handleKeydown(event: KeyboardEvent, currentItemId: string) {
  const next = layout.navigateByKey(event.key, "vertical", currentItemId);
  if (!next) return;
  event.preventDefault();
  buttonRefs.get(next.id)?.focus({ preventScroll: true });
}

defineExpose({
  activeId,
  activeItem,
  isCollapsed,
  select: layout.select,
  toggleCollapsed: layout.toggleCollapsed,
  setCollapsed: layout.setCollapsed,
});
</script>

<template>
  <div
    ref="rootRef"
    class="mistyberry-sidebar-layout"
    :class="{ 'is-collapsed': isCollapsed }"
    :data-collapsed="isCollapsed ? 'true' : 'false'"
  >
    <aside class="mistyberry-sidebar-layout__rail" :style="railStyle">
      <div
        v-if="collapsible && collapseButtonPosition === 'top'"
        class="mistyberry-sidebar-layout__toggle-row is-top"
      >
        <button
          type="button"
          class="mistyberry-sidebar-layout__toggle"
          :aria-label="toggleLabel"
          :aria-expanded="!isCollapsed"
          :title="toggleLabel"
          @click="layout.toggleCollapsed()"
        >
          <AppIcon
            :name="isCollapsed ? 'lucide:panel-left-open' : 'lucide:panel-left-close'"
            :size="16"
          />
          <span v-if="!isCollapsed" class="mistyberry-sidebar-layout__toggle-text">
            {{ toggleLabel }}
          </span>
        </button>
      </div>

      <div v-if="$slots['sidebar-header']" class="mistyberry-sidebar-layout__header">
        <slot name="sidebar-header" :collapsed="isCollapsed" />
      </div>

      <nav
        class="mistyberry-sidebar-layout__nav"
        role="tablist"
        aria-orientation="vertical"
        :aria-label="navLabel"
      >
        <div
          v-for="(group, groupIndex) in groups"
          :key="group.key"
          class="mistyberry-sidebar-layout__group"
        >
          <div
            v-if="group.label && !isCollapsed"
            class="mistyberry-sidebar-layout__group-title"
          >
            {{ group.label }}
          </div>
          <div
            v-else-if="isCollapsed && groupIndex > 0"
            class="mistyberry-sidebar-layout__group-divider"
            role="separator"
          />

          <button
            v-for="item in group.items"
            :id="`${baseId}-tab-${item.id}`"
            :key="item.id"
            :ref="(el) => setButtonRef(item.id, el)"
            type="button"
            role="tab"
            class="mistyberry-sidebar-layout__item"
            :class="{
              'is-active': activeId === item.id,
              'is-disabled': item.disabled,
            }"
            :aria-selected="activeId === item.id"
            :aria-controls="`${baseId}-panel`"
            :aria-label="isCollapsed ? item.title || item.label : undefined"
            :title="itemTooltip(item)"
            :disabled="item.disabled"
            :tabindex="activeId === item.id ? 0 : -1"
            @click="layout.select(item.id)"
            @keydown="handleKeydown($event, item.id)"
          >
            <span class="mistyberry-sidebar-layout__indicator" aria-hidden="true" />
            <slot
              name="item"
              :item="item"
              :active="activeId === item.id"
              :collapsed="isCollapsed"
            >
              <span
                v-if="item.icon || isCollapsed"
                class="mistyberry-sidebar-layout__icon"
                aria-hidden="true"
              >
                <AppIcon
                  :name="item.icon || 'lucide:layout-grid'"
                  :size="isCollapsed ? 18 : 16"
                />
                <span
                  v-if="isCollapsed && item.badge !== undefined && item.badge !== ''"
                  class="mistyberry-sidebar-layout__badge-dot"
                />
              </span>
              <span v-if="!isCollapsed" class="mistyberry-sidebar-layout__label">
                {{ item.label }}
              </span>
              <span
                v-if="!isCollapsed && item.badge !== undefined && item.badge !== ''"
                class="mistyberry-sidebar-layout__badge"
              >
                {{ item.badge }}
              </span>
            </slot>
          </button>
        </div>
      </nav>

      <div v-if="$slots['sidebar-footer']" class="mistyberry-sidebar-layout__footer">
        <slot name="sidebar-footer" :collapsed="isCollapsed" />
      </div>

      <div
        v-if="collapsible && collapseButtonPosition === 'bottom'"
        class="mistyberry-sidebar-layout__toggle-row is-bottom"
      >
        <button
          type="button"
          class="mistyberry-sidebar-layout__toggle"
          :aria-label="toggleLabel"
          :aria-expanded="!isCollapsed"
          :title="toggleLabel"
          @click="layout.toggleCollapsed()"
        >
          <AppIcon
            :name="isCollapsed ? 'lucide:panel-left-open' : 'lucide:panel-left-close'"
            :size="16"
          />
          <span v-if="!isCollapsed" class="mistyberry-sidebar-layout__toggle-text">
            {{ toggleLabel }}
          </span>
        </button>
      </div>
    </aside>

    <div class="mistyberry-sidebar-layout__stage">
      <AppContextBar v-if="$slots.toolbar" class="mistyberry-sidebar-layout__toolbar">
        <slot
          name="toolbar"
          :active-id="activeId"
          :active-item="activeItem"
          :collapsed="isCollapsed"
          :toggle-collapsed="layout.toggleCollapsed"
        />
      </AppContextBar>

      <section
        :id="`${baseId}-panel`"
        role="tabpanel"
        :aria-labelledby="activeId ? `${baseId}-tab-${activeId}` : undefined"
        class="mistyberry-sidebar-layout__content"
        :class="{ 'is-padded': contentPadding }"
      >
        <AppPageTransition
          :page-key="activeId"
          :direction="transitionDirection"
          :disabled="!animated"
        >
          <div class="mistyberry-sidebar-layout__page">
            <slot
              :active-id="activeId"
              :active-item="activeItem"
              :collapsed="isCollapsed"
            />
          </div>
        </AppPageTransition>
      </section>

      <AppLoadingOverlay :visible="loading" :text="loadingText" />
    </div>
  </div>
</template>

<style scoped>
.mistyberry-sidebar-layout {
  position: relative;
  display: flex;
  width: 100%;
  height: 100%;
  min-width: 0;
  min-height: 0;
  background-color: var(--canvas);
  color: var(--text);
}

.mistyberry-sidebar-layout__rail {
  display: flex;
  flex-direction: column;
  flex: none;
  min-height: 0;
  background-color: var(--surface-muted);
  border-right: 1px solid var(--border);
  user-select: none;
}

.mistyberry-sidebar-layout__header,
.mistyberry-sidebar-layout__footer {
  flex: none;
  padding: 8px;
}

.mistyberry-sidebar-layout.is-collapsed .mistyberry-sidebar-layout__header,
.mistyberry-sidebar-layout.is-collapsed .mistyberry-sidebar-layout__footer {
  padding: 6px;
}

.mistyberry-sidebar-layout__nav {
  display: flex;
  flex-direction: column;
  gap: 4px;
  flex: 1 1 auto;
  min-height: 0;
  padding: 8px 6px;
  overflow-x: hidden;
  overflow-y: auto;
}

.mistyberry-sidebar-layout__group {
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.mistyberry-sidebar-layout__group + .mistyberry-sidebar-layout__group {
  margin-top: 6px;
}

.mistyberry-sidebar-layout__group-title {
  padding: 6px 10px 4px;
  font-size: 12px;
  font-weight: 600;
  line-height: 16px;
  color: var(--text-muted);
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.mistyberry-sidebar-layout__group-divider {
  height: 1px;
  margin: 4px 8px;
  background-color: var(--border);
}

.mistyberry-sidebar-layout__item {
  position: relative;
  display: flex;
  align-items: center;
  gap: 10px;
  width: 100%;
  min-width: 36px;
  min-height: 36px;
  padding: 0 10px;
  font-family: var(--font-sans);
  font-size: 13px;
  font-weight: 400;
  line-height: 20px;
  color: var(--text);
  text-align: left;
  background-color: transparent;
  border: 0;
  border-radius: 6px;
  cursor: pointer;
  transition:
    background-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out),
    color var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out);
}

.mistyberry-sidebar-layout.is-collapsed .mistyberry-sidebar-layout__item {
  justify-content: center;
  padding: 0;
  min-width: 38px;
  min-height: 38px;
}

.mistyberry-sidebar-layout__item:hover:not(:disabled) {
  background-color: var(--control-hover);
}

.mistyberry-sidebar-layout__item:active:not(:disabled) {
  background-color: var(--control-active);
}

.mistyberry-sidebar-layout__item.is-active {
  font-weight: 600;
  color: var(--text-strong);
  background-color: var(--accent-soft);
}

.mistyberry-sidebar-layout__item:disabled {
  color: var(--text-subtle);
  opacity: 0.55;
  cursor: not-allowed;
}

.mistyberry-sidebar-layout__item:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: -2px;
  box-shadow: none;
}

.mistyberry-sidebar-layout__indicator {
  position: absolute;
  left: 2px;
  top: 50%;
  width: 3px;
  height: 16px;
  margin-top: -8px;
  background-color: var(--accent);
  border-radius: 999px;
  transform: scaleY(0);
  transform-origin: center;
  opacity: 0;
  transition:
    transform var(--motion-normal, 160ms) var(--motion-ease-standard, ease-out),
    opacity var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out),
    background-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out);
}

.mistyberry-sidebar-layout__item.is-active .mistyberry-sidebar-layout__indicator {
  transform: scaleY(1);
  opacity: 1;
}

.mistyberry-sidebar-layout__icon {
  position: relative;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  flex: none;
}

.mistyberry-sidebar-layout__icon :deep(svg) {
  display: block;
  flex: none;
}

.mistyberry-sidebar-layout__label {
  flex: 1 1 auto;
  min-width: 0;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.mistyberry-sidebar-layout__badge {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  flex: none;
  min-width: 18px;
  height: 18px;
  padding: 0 6px;
  font-size: 11px;
  font-weight: 600;
  line-height: 1;
  font-variant-numeric: tabular-nums;
  color: var(--text-muted);
  background-color: var(--surface-subtle);
  border-radius: 999px;
}

.mistyberry-sidebar-layout__item.is-active .mistyberry-sidebar-layout__badge {
  color: var(--accent-text);
  background-color: var(--surface);
}

.mistyberry-sidebar-layout__badge-dot {
  position: absolute;
  top: -2px;
  right: -3px;
  width: 6px;
  height: 6px;
  background-color: var(--accent);
  border-radius: 999px;
}

.mistyberry-sidebar-layout__toggle-row {
  flex: none;
  padding: 6px;
}

.mistyberry-sidebar-layout__toggle-row.is-top {
  border-bottom: 1px solid var(--border);
}

.mistyberry-sidebar-layout__toggle-row.is-bottom {
  border-top: 1px solid var(--border);
}

.mistyberry-sidebar-layout__toggle {
  display: flex;
  align-items: center;
  gap: 8px;
  width: 100%;
  min-width: 36px;
  min-height: 36px;
  padding: 0 10px;
  font-family: var(--font-sans);
  font-size: 12px;
  font-weight: 500;
  line-height: 1;
  color: var(--text-muted);
  background: transparent;
  border: 0;
  border-radius: 6px;
  cursor: pointer;
  transition:
    background-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out),
    color var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out);
}

.mistyberry-sidebar-layout.is-collapsed .mistyberry-sidebar-layout__toggle {
  justify-content: center;
  padding: 0;
}

.mistyberry-sidebar-layout__toggle:hover {
  color: var(--text);
  background-color: var(--control-hover);
}

.mistyberry-sidebar-layout__toggle:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: -2px;
  box-shadow: none;
}

.mistyberry-sidebar-layout__toggle-text {
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.mistyberry-sidebar-layout__stage {
  position: relative;
  display: flex;
  flex-direction: column;
  flex: 1 1 auto;
  min-width: 0;
  min-height: 0;
  background-color: var(--surface);
}

.mistyberry-sidebar-layout__content {
  display: flex;
  flex-direction: column;
  flex: 1 1 auto;
  min-width: 0;
  min-height: 0;
  overflow: auto;
}

.mistyberry-sidebar-layout__content.is-padded .mistyberry-sidebar-layout__page {
  padding: 16px;
}

.mistyberry-sidebar-layout__page {
  display: flex;
  flex-direction: column;
  flex: 1 1 auto;
  min-width: 0;
  min-height: 0;
}

@media (prefers-reduced-motion: reduce) {
  .mistyberry-sidebar-layout__item,
  .mistyberry-sidebar-layout__indicator,
  .mistyberry-sidebar-layout__toggle {
    transition: none;
  }
}
</style>
