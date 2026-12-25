<script setup lang="ts">
import { computed, useId } from "vue";
import type { DesktopGridDensity } from "./savedViews";
const props = defineProps<{ modelValue: DesktopGridDensity; disabled?: boolean }>();
const emit = defineEmits<{ "update:modelValue": [value: DesktopGridDensity] }>();
const name = useId();
const choices = [
  { value: "compact", label: "紧凑" },
  { value: "standard", label: "标准" },
  { value: "comfortable", label: "宽松" },
] as const;
const position = computed(() => choices.findIndex((choice) => choice.value === props.modelValue));
</script>

<template>
  <div
    class="data-density-control"
    role="radiogroup"
    aria-label="数据密度"
    :style="{ '--density-position': position }"
  >
    <span class="density-slider" aria-hidden="true" />
    <label
      v-for="choice in choices"
      :key="choice.value"
      :class="{ selected: modelValue === choice.value, disabled }"
    >
      <input
        :name="name"
        type="radio"
        :value="choice.value"
        :checked="modelValue === choice.value"
        :disabled="disabled"
        @change="emit('update:modelValue', choice.value)"
      />
      <span>{{ choice.label }}</span>
    </label>
  </div>
</template>

<style scoped>
.data-density-control {
  position: relative;
  display: inline-grid;
  grid-template-columns: repeat(3, minmax(64px, 1fr));
  padding: 3px;
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  background: var(--control);
}
.density-slider {
  position: absolute;
  left: 3px;
  top: 3px;
  bottom: 3px;
  width: calc((100% - 6px) / 3);
  border-radius: 2px;
  background: var(--accent-soft);
  transform: translateX(calc(var(--density-position) * 100%));
  transition: transform var(--motion-fast, 120ms) var(--motion-ease-standard, ease);
}
label {
  position: relative;
  display: grid;
  place-items: center;
  min-height: 28px;
  padding: 4px 12px;
  color: var(--text-muted);
  cursor: pointer;
  font-size: 12px;
}
label.selected {
  color: var(--accent-text);
  font-weight: 600;
}
label.disabled {
  cursor: default;
  opacity: 0.55;
}
input {
  position: absolute;
  opacity: 0;
  inset: 0;
  width: 100%;
  height: 100%;
  margin: 0;
  z-index: 1;
  cursor: inherit;
}
label:has(input:focus-visible) {
  outline: 2px solid var(--accent);
  outline-offset: -2px;
  border-radius: 3px;
}
@media (prefers-reduced-motion: reduce) {
  .density-slider {
    transition: none;
  }
}
</style>
