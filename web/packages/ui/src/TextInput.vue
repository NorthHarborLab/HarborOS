<script setup lang="ts">
defineOptions({ inheritAttrs: false });
const model = defineModel<string>({ default: "" });
withDefaults(defineProps<{ invalid?: boolean }>(), { invalid: false });
</script>

<template>
  <input
    v-model="model"
    v-bind="$attrs"
    class="desktop-text-input"
    :aria-invalid="invalid || undefined"
  />
</template>

<style scoped>
.desktop-text-input {
  width: 100%;
  min-width: 0;
  min-height: 36px;
  padding: 7px 10px;
  color: var(--text);
  caret-color: var(--accent);
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  outline: 0;
  font: inherit;
  line-height: 1.4;
  transition:
    border-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out),
    background-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out);
}

.desktop-text-input::placeholder {
  color: var(--text-subtle);
}

.desktop-text-input:hover:not(:disabled):not(:read-only) {
  border-color: color-mix(in srgb, var(--accent) 38%, var(--border-strong));
}

.desktop-text-input:focus-visible {
  border-color: var(--accent);
  box-shadow: 0 0 0 3px var(--focus-ring);
}

.desktop-text-input[aria-invalid="true"] {
  border-color: var(--danger);
}

.desktop-text-input:disabled,
.desktop-text-input:read-only {
  color: var(--text-muted);
  background: var(--surface-muted);
  cursor: default;
}
</style>
