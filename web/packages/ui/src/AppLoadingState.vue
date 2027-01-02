<script setup lang="ts">
import { computed } from "vue";
import { createTranslator } from "./locale";

const props = withDefaults(
  defineProps<{
    text?: string;
    size?: "sm" | "md" | "lg";
    inline?: boolean;
    minHeight?: number | string;
  }>(),
  {
    size: "md",
    inline: false,
  },
);

const t = createTranslator({
  loading: {
    "zh-CN": "正在加载…",
    "en-US": "Loading…",
  },
});

const displayText = computed(() => (props.text?.trim() ? props.text : t("loading")));
const resolvedMinHeight = computed(() => {
  if (props.minHeight === undefined) return undefined;
  return typeof props.minHeight === "number" ? `${props.minHeight}px` : props.minHeight;
});
</script>

<template>
  <div
    class="mistyberry-loading-state"
    :class="[`is-${size}`, { 'is-inline': inline }]"
    :style="resolvedMinHeight ? { minHeight: resolvedMinHeight } : undefined"
    role="status"
    aria-busy="true"
    aria-live="polite"
  >
    <span class="mistyberry-loading-state__spinner" aria-hidden="true" />
    <span class="mistyberry-loading-state__text">{{ displayText }}</span>
    <slot />
  </div>
</template>

<style scoped>
.mistyberry-loading-state {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 10px;
  padding: 24px 16px;
  color: var(--text-muted);
}

.mistyberry-loading-state.is-inline {
  display: inline-flex;
  flex-direction: row;
  gap: 8px;
  padding: 4px 0;
}

.mistyberry-loading-state__spinner {
  display: block;
  flex: none;
  width: 20px;
  height: 20px;
  border: 2px solid var(--border-strong);
  border-top-color: var(--accent);
  border-radius: 50%;
  animation: mistyberry-inline-spin 800ms linear infinite;
}

.mistyberry-loading-state.is-sm .mistyberry-loading-state__spinner {
  width: 16px;
  height: 16px;
}

.mistyberry-loading-state.is-lg .mistyberry-loading-state__spinner {
  width: 28px;
  height: 28px;
}

.mistyberry-loading-state__text {
  font-size: 13px;
  line-height: 18px;
  color: var(--text-muted);
}

@keyframes mistyberry-inline-spin {
  to {
    transform: rotate(360deg);
  }
}

@media (forced-colors: active) {
  .mistyberry-loading-state__spinner {
    border-color: GrayText;
    border-top-color: Highlight;
  }
}
</style>
