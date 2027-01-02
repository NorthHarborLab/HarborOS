<script setup lang="ts">
import { computed, useSlots } from "vue";
import AppLoadingOverlay from "../AppLoadingOverlay.vue";
import AppContextBar from "./AppContextBar.vue";
import type { AppSinglePageLayoutProps } from "./types";

const props = withDefaults(defineProps<AppSinglePageLayoutProps>(), {
  loading: false,
  padded: true,
  scrollable: true,
});

const slots = useSlots();

const hasToolbar = computed(() =>
  Boolean(slots.toolbar || slots.left || slots.center || slots.right),
);

const innerStyle = computed(() => {
  if (props.maxWidth === undefined) return undefined;
  const maxWidth = typeof props.maxWidth === "number" ? `${props.maxWidth}px` : props.maxWidth;
  return { maxWidth, width: "100%", marginInline: "auto" };
});
</script>

<template>
  <div class="mistyberry-single-page-layout">
    <AppContextBar v-if="hasToolbar">
      <template v-if="$slots.left || $slots.toolbar" #left>
        <slot name="left">
          <slot name="toolbar" />
        </slot>
      </template>
      <template v-if="$slots.center" #center>
        <slot name="center" />
      </template>
      <template v-if="$slots.right" #right>
        <slot name="right" />
      </template>
    </AppContextBar>

    <div
      class="mistyberry-single-page-layout__body"
      :class="{ 'is-padded': padded, 'is-scrollable': scrollable }"
    >
      <div class="mistyberry-single-page-layout__inner" :style="innerStyle">
        <slot />
      </div>
    </div>

    <footer v-if="$slots.footer" class="mistyberry-single-page-layout__footer">
      <slot name="footer" />
    </footer>

    <AppLoadingOverlay :visible="loading" :text="loadingText" />
  </div>
</template>

<style scoped>
.mistyberry-single-page-layout {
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

.mistyberry-single-page-layout__body {
  display: flex;
  flex-direction: column;
  flex: 1 1 auto;
  min-width: 0;
  min-height: 0;
  overflow: hidden;
}

.mistyberry-single-page-layout__body.is-scrollable {
  overflow: auto;
}

.mistyberry-single-page-layout__body.is-padded {
  padding: 16px;
}

.mistyberry-single-page-layout__inner {
  display: flex;
  flex-direction: column;
  flex: 1 1 auto;
  min-width: 0;
  min-height: 0;
}

.mistyberry-single-page-layout__footer {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  flex: none;
  min-height: 40px;
  padding: 6px 12px;
  background-color: var(--surface-muted);
  border-top: 1px solid var(--border);
}
</style>
