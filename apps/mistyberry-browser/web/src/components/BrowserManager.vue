<script setup lang="ts">
import { nextTick, ref, watch } from "vue";
import { AppIcon, AppSidebarLayout, type AppNavItem } from "@mistyberry/desktop-sdk";
import type { BrowserSectionId } from "../types";
import { t } from "../i18n";

const props = defineProps<{
  visible: boolean;
  overBrowser: boolean;
  custom: boolean;
  section: BrowserSectionId;
  items: readonly (AppNavItem & { id: BrowserSectionId })[];
}>();
const emit = defineEmits<{ navigate: [section: BrowserSectionId]; return: [] }>();
const windowRoot = ref<HTMLElement>();
const sidebar = ref<{ isCollapsed: boolean; setCollapsed: (value: boolean) => void }>();

const collapsed = ref(false);

function rememberSidebarPreference(next: boolean) {
  // A temporary narrow menu must not force the icon rail on a larger window.
  if (!next || (windowRoot.value && windowRoot.value.clientWidth >= 640)) collapsed.value = next;
}

function closeNarrowMenu() {
  if (
    windowRoot.value &&
    windowRoot.value.clientWidth < 520 &&
    sidebar.value?.isCollapsed === false
  ) {
    sidebar.value.setCollapsed(true);
    return true;
  }
  return false;
}

function select(id: string) {
  const item = props.items.find((item) => item.id === id);
  if (!item) return;
  closeNarrowMenu();
  emit("navigate", item.id);
}
function dismiss() {
  if (props.overBrowser) emit("return");
}
watch(
  () => props.visible,
  async (visible) => {
    if (!visible || !props.overBrowser) return;
    await nextTick();
    windowRoot.value
      ?.querySelector<HTMLElement>('[role="tab"][aria-selected="true"]')
      ?.focus({ preventScroll: true });
  },
);
</script>

<template>
  <div
    v-show="visible"
    class="manager-layer"
    :class="{ 'over-browser': overBrowser }"
    @click.self="dismiss"
    @keydown.esc="closeNarrowMenu() || dismiss()"
  >
    <section
      ref="windowRoot"
      class="browser-manager"
      :aria-label="t('managerName')"
      :role="overBrowser ? 'dialog' : 'region'"
      :aria-modal="overBrowser || undefined"
    >
      <header v-if="custom || overBrowser" class="manager-titlebar">
        <slot v-if="!overBrowser" name="title" />
        <template v-else>
          <div class="manager-caption">
            <AppIcon name="lucide:compass" :size="18" />{{ t("managerName") }}
          </div>
          <button type="button" class="button manager-return" @click="dismiss">
            <AppIcon name="lucide:panel-top-close" :size="16" />
            {{ t("backToBrowser") }}
          </button>
        </template>
      </header>
      <AppSidebarLayout
        ref="sidebar"
        class="manager-pages"
        :model-value="section"
        :collapsed="collapsed"
        @update:collapsed="rememberSidebarPreference"
        :items="items"
        :aria-label="t('sectionsLabel')"
        :content-padding="false"
        @update:model-value="select"
      >
        <template v-if="section !== 'sessions' && section !== 'scout'" #toolbar>
          <slot name="toolbar" />
        </template>
        <slot />
      </AppSidebarLayout>
    </section>
  </div>
</template>
<style scoped>
.manager-layer {
  position: absolute;
  inset: 0;
  display: grid;
  grid-template: minmax(0, 1fr) / minmax(0, 1fr);
  place-items: center;
  min-height: 0;
  min-width: 0;
  background: var(--canvas);
}
.manager-layer.over-browser {
  z-index: 32;
  background: color-mix(in srgb, var(--shadow-color) 65%, transparent);
  padding: 14px;
}
.browser-manager {
  display: flex;
  flex-direction: column;
  width: 100%;
  height: 100%;
  min-width: 0;
  min-height: 0;
  background: var(--canvas);
  overflow: hidden;
}
.over-browser .browser-manager {
  width: min(100%, 940px);
  height: min(100%, 604px);
  border-radius: 8px;
  border: 1px solid var(--border-strong);
  box-shadow: var(--shadow-elevated);
}
.manager-titlebar {
  display: flex;
  align-items: center;
  gap: 8px;
  flex: none;
  min-height: 44px;
  padding: 4px 6px 4px 12px;
  background: var(--surface);
  border-bottom: 1px solid var(--border);
}
.manager-titlebar :deep(.manager-caption) {
  display: flex;
  flex: 1;
  gap: 9px;
  align-items: center;
  align-self: stretch;
  font: 600 14px var(--font-sans);
  color: var(--text);
  background: none;
  padding: 0;
  border: 0;
  user-select: none;
}
.manager-titlebar :deep(.manager-caption svg) {
  color: var(--accent-text);
}
.manager-titlebar :deep(button.manager-caption) {
  cursor: grab;
  touch-action: none;
}
.manager-titlebar :deep(button.manager-caption:active) {
  cursor: grabbing;
}
.manager-titlebar :deep(button.manager-caption:focus-visible) {
  outline: 2px solid var(--accent);
  outline-offset: -2px;
}
.manager-titlebar .manager-return {
  margin-inline-end: 6px;
}
.manager-pages {
  flex: 1;
  min-height: 0;
  height: auto;
  container: manager-frame / inline-size;
}
.manager-pages :deep(.mistyberry-sidebar-layout__stage) {
  container: manager-content / inline-size;
}
.manager-pages :deep(.mistyberry-sidebar-layout__page) {
  background: var(--canvas);
}
.manager-pages :deep(.context-row) {
  min-height: 34px;
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 0;
  flex-wrap: wrap;
}
.manager-pages :deep(.context-row__right) {
  margin-inline-start: auto;
}
.manager-pages :deep(.section-page) {
  width: min(100%, 1060px);
  margin-inline: auto;
}
.manager-pages :deep(.section-page > *) {
  flex-shrink: 0;
}
@container manager-content (max-width: 520px) {
  .manager-pages :deep(.context-row__grow) {
    flex-wrap: wrap;
    max-width: 100%;
  }
  .manager-pages :deep(.context-row .button) {
    max-width: 100%;
    white-space: normal;
    min-height: 32px;
    height: auto;
  }
  .manager-pages :deep(.security-card__top) {
    flex-wrap: wrap;
  }
}
@container manager-frame (width < 520px) {
  /* Keep the narrow page at its icon-rail width while the menu is open. */
  .manager-pages:not(.is-collapsed) :deep(.mistyberry-sidebar-layout__rail) {
    position: absolute;
    inset: 0 auto 0 0;
    z-index: 2;
    background: var(--surface-elevated);
    box-shadow: var(--shadow-elevated);
  }
  .manager-pages:not(.is-collapsed) :deep(.mistyberry-sidebar-layout__stage) {
    margin-inline-start: 52px;
  }
}
@media (max-width: 640px) {
  .manager-layer.over-browser {
    padding: 0;
  }
}
</style>
