<script setup lang="ts">
import { computed } from "vue";
import { createTranslator } from "./locale";

const props = withDefaults(
  defineProps<{
    visible?: boolean;
    loading?: boolean;
    text?: string;
    fullscreen?: boolean;
    blur?: boolean;
  }>(),
  {
    visible: undefined,
    loading: undefined,
    fullscreen: false,
    blur: true,
  },
);

const t = createTranslator({
  loading: {
    "zh-CN": "正在加载…",
    "en-US": "Loading…",
  },
});

const isShown = computed(() => Boolean(props.visible ?? props.loading ?? false));
const displayText = computed(() => (props.text?.trim() ? props.text : t("loading")));
</script>

<template>
  <div
    v-if="isShown"
    class="mistyberry-loading-overlay"
    :class="{
      'is-fullscreen': fullscreen,
      'is-blurred': blur,
    }"
    role="status"
    aria-busy="true"
    aria-live="polite"
  >
    <div class="mistyberry-loading-overlay__card">
      <span class="mistyberry-loading-spinner" aria-hidden="true" />
      <span class="mistyberry-loading-overlay__text">{{ displayText }}</span>
      <slot />
    </div>
  </div>
</template>

<style scoped>
.mistyberry-loading-overlay {
  position: absolute;
  inset: 0;
  z-index: 40;
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 16px;
  background: color-mix(in srgb, var(--canvas) 72%, transparent);
}

.mistyberry-loading-overlay.is-fullscreen {
  position: fixed;
  z-index: 200;
}

.mistyberry-loading-overlay.is-blurred {
  backdrop-filter: blur(8px) saturate(140%);
}

.mistyberry-loading-overlay__card {
  display: inline-flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 10px;
  min-width: 120px;
  max-width: min(320px, 100%);
  padding: 14px 20px;
  color: var(--text-strong);
  background: var(--surface-elevated);
  border: 1px solid var(--border);
  border-radius: 8px;
  box-shadow: var(--shadow-soft);
}

.mistyberry-loading-spinner {
  display: block;
  flex: none;
  width: 22px;
  height: 22px;
  border: 2px solid var(--border-strong);
  border-top-color: var(--accent);
  border-radius: 50%;
  animation: mistyberry-loading-spin 800ms linear infinite;
}

.mistyberry-loading-overlay__text {
  font-size: 13px;
  font-weight: 500;
  line-height: 18px;
  color: var(--text);
  text-align: center;
}

@keyframes mistyberry-loading-spin {
  to {
    transform: rotate(360deg);
  }
}

@media (forced-colors: active) {
  .mistyberry-loading-overlay__card {
    border-color: CanvasText;
    background: Canvas;
    color: CanvasText;
  }

  .mistyberry-loading-spinner {
    border-color: GrayText;
    border-top-color: Highlight;
  }
}
</style>
