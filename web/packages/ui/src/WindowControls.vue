<script setup lang="ts">
import { Copy, Minus, Square, X } from "lucide-vue-next";
withDefaults(
  defineProps<{
    maximized: boolean;
    minimizable?: boolean;
    maximizable?: boolean;
    busy?: boolean;
    minimizeLabel?: string;
    maximizeLabel?: string;
    closeLabel?: string;
    restoreLabel?: string;
  }>(),
  {
    maximizable: true,
    minimizeLabel: "最小化",
    maximizeLabel: "最大化",
    closeLabel: "关闭",
    restoreLabel: "还原窗口",
  },
);
const emit = defineEmits<{ minimize: []; maximize: []; close: [] }>();
</script>
<template>
  <div class="window-chrome-controls" @dblclick.stop>
    <button
      v-if="minimizable"
      type="button"
      class="window-chrome-button"
      :aria-label="minimizeLabel"
      :title="minimizeLabel"
      :disabled="busy"
      @click="emit('minimize')"
    >
      <Minus :size="18" :stroke-width="1.5" />
    </button>
    <button
      v-if="maximizable"
      type="button"
      class="window-chrome-button"
      :aria-label="maximized ? restoreLabel : maximizeLabel"
      :title="maximized ? restoreLabel : maximizeLabel"
      :disabled="busy"
      @pointerdown.prevent
      @click="emit('maximize')"
    >
      <Copy v-if="maximized" :size="18" :stroke-width="1.5" /><Square
        v-else
        :size="18"
        :stroke-width="1.5"
      />
    </button>
    <button
      type="button"
      class="window-chrome-button window-chrome-close"
      :aria-label="closeLabel"
      :title="closeLabel"
      :disabled="busy"
      @click="emit('close')"
    >
      <X :size="18" :stroke-width="1.5" />
    </button>
  </div>
</template>
<style scoped>
.window-chrome-controls {
  display: flex;
  align-items: center;
  gap: 2px;
  flex: none;
}
.window-chrome-controls .window-chrome-button {
  display: grid;
  place-items: center;
  width: 40px;
  height: 32px;
  padding: 0;
  border: 0;
  border-radius: 4px;
  background: transparent;
  color: var(--text);
  cursor: pointer;
  transition:
    background-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease),
    color var(--motion-fast, 120ms) var(--motion-ease-standard, ease);
}
.window-chrome-controls .window-chrome-button:hover:not(:disabled) {
  background: var(--control-hover);
  color: var(--text-strong);
}
.window-chrome-controls .window-chrome-button:active:not(:disabled) {
  background: var(--control-active);
}
.window-chrome-controls .window-chrome-close:hover:not(:disabled) {
  background: var(--danger-solid);
  color: var(--on-danger);
}
.window-chrome-controls .window-chrome-close:active:not(:disabled) {
  background: var(--danger-solid-hover);
  color: var(--on-danger);
}
.window-chrome-controls .window-chrome-button:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: -2px;
}
.window-chrome-controls .window-chrome-button:disabled {
  opacity: 0.45;
  cursor: default;
}
</style>
