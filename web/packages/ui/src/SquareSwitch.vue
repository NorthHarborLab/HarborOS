<script setup lang="ts">
import { computed, useId, useSlots } from "vue";
import { createTranslator } from "./locale";

const props = withDefaults(
  defineProps<{
    modelValue?: boolean;
    disabled?: boolean;
    label?: string;
    onLabel?: string;
    offLabel?: string;
    showStatus?: boolean;
    ariaLabel?: string;
    id?: string;
    name?: string;
  }>(),
  {
    modelValue: false,
    disabled: false,
    showStatus: undefined,
  },
);

const emit = defineEmits<{
  "update:modelValue": [value: boolean];
  change: [value: boolean];
}>();

const slots = useSlots();
const generatedId = useId();
const inputId = computed(() => props.id || generatedId);

const t = createTranslator({
  on: {
    "zh-CN": "已开启",
    "en-US": "Enabled",
  },
  off: {
    "zh-CN": "已关闭",
    "en-US": "Disabled",
  },
});

const statusText = computed(() =>
  props.modelValue ? (props.onLabel ?? t("on")) : (props.offLabel ?? t("off")),
);

const shouldShowStatus = computed(() => {
  if (props.showStatus !== undefined) return props.showStatus;
  return !props.label && !slots.default;
});

function handleChange(event: Event) {
  if (props.disabled) return;
  const checked = (event.target as HTMLInputElement).checked;
  emit("update:modelValue", checked);
  emit("change", checked);
}
</script>

<template>
  <label
    class="mistyberry-square-switch square-switch-row"
    :class="{ 'is-disabled': disabled, 'is-checked': modelValue }"
    :for="inputId"
  >
    <input
      :id="inputId"
      :name="name"
      type="checkbox"
      role="switch"
      class="mistyberry-square-switch__input square-switch-input"
      :checked="modelValue"
      :aria-checked="modelValue"
      :aria-label="ariaLabel || label || statusText"
      :disabled="disabled"
      @change="handleChange"
    />
    <span v-if="$slots.default" class="mistyberry-square-switch__label">
      <slot />
    </span>
    <span v-else-if="label" class="mistyberry-square-switch__label">{{ label }}</span>
    <strong v-if="shouldShowStatus" class="mistyberry-square-switch__status">
      {{ statusText }}
    </strong>
  </label>
</template>

<style scoped>
.mistyberry-square-switch {
  display: inline-flex;
  align-items: center;
  justify-content: flex-start;
  gap: 8px;
  width: fit-content;
  min-height: 28px;
  cursor: pointer;
  user-select: none;
}

.mistyberry-square-switch.is-disabled {
  opacity: 0.55;
  cursor: not-allowed;
}

.mistyberry-square-switch__input {
  appearance: none;
  display: inline-grid;
  place-content: center;
  width: 18px;
  height: 18px;
  min-width: 18px;
  min-height: 18px;
  flex: none;
  padding: 0;
  margin: 0;
  background-color: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  cursor: inherit;
  transition:
    background-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out),
    border-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out);
}

.mistyberry-square-switch__input::before {
  content: "";
  width: 10px;
  height: 6px;
  border-left: 2px solid var(--on-accent);
  border-bottom: 2px solid var(--on-accent);
  transform: rotate(-45deg) scale(0);
  transform-origin: center;
  transition: transform var(--motion-instant, 80ms) var(--motion-ease-standard, ease-out);
}

.mistyberry-square-switch__input:hover:not(:disabled) {
  background-color: var(--control-hover);
}

.mistyberry-square-switch__input:checked {
  background-color: var(--accent);
  border-color: var(--accent);
}

.mistyberry-square-switch__input:checked:hover:not(:disabled) {
  background-color: var(--accent-hover);
  border-color: var(--accent-hover);
}

.mistyberry-square-switch__input:checked::before {
  transform: rotate(-45deg) scale(1) translate(1px, -1px);
}

.mistyberry-square-switch__input:focus-visible {
  outline: none;
  border-color: var(--accent);
  box-shadow: 0 0 0 3px var(--focus-ring);
}

.mistyberry-square-switch__label {
  font-size: 13px;
  line-height: 18px;
  color: var(--text);
  white-space: nowrap;
  flex: none;
}

.mistyberry-square-switch__status {
  white-space: nowrap;
  flex: none;
  font-size: 13px;
  font-weight: 500;
  line-height: 18px;
  color: var(--text);
}

@media (prefers-reduced-motion: reduce) {
  .mistyberry-square-switch__input,
  .mistyberry-square-switch__input::before {
    transition: none;
  }
}

@media (forced-colors: active) {
  .mistyberry-square-switch__input {
    border-color: ButtonText;
    background-color: Canvas;
  }

  .mistyberry-square-switch__input:checked {
    background-color: Highlight;
    border-color: Highlight;
  }

  .mistyberry-square-switch__input::before {
    border-color: HighlightText;
  }
}
</style>
