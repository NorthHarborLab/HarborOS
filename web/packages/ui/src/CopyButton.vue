<script setup lang="ts">
import { Check, Copy } from "lucide-vue-next";
import { onBeforeUnmount, ref } from "vue";
import { copyTextToClipboard } from "./clipboard";

const props = withDefaults(
  defineProps<{
    value: string;
    label?: string;
    copiedLabel?: string;
    ariaLabel?: string;
    disabled?: boolean;
    size?: "compact" | "default";
    iconOnly?: boolean;
  }>(),
  {
    label: "复制",
    copiedLabel: "已复制",
    disabled: false,
    size: "compact",
    iconOnly: false,
  },
);

const emit = defineEmits<{
  copied: [value: string];
  failed: [value: string];
}>();

const copied = ref(false);
let resetTimer: ReturnType<typeof setTimeout> | undefined;

async function handleCopy() {
  if (props.disabled || !props.value) return;
  const ok = await copyTextToClipboard(props.value);
  if (resetTimer !== undefined) clearTimeout(resetTimer);
  if (ok) {
    copied.value = true;
    emit("copied", props.value);
    resetTimer = setTimeout(() => {
      copied.value = false;
      resetTimer = undefined;
    }, 1500);
  } else {
    emit("failed", props.value);
  }
}

onBeforeUnmount(() => {
  if (resetTimer !== undefined) clearTimeout(resetTimer);
});
</script>

<template>
  <button
    type="button"
    class="mistyberry-copy-btn"
    :class="[`is-${size}`, { 'is-copied': copied, 'is-icon-only': iconOnly }]"
    :disabled="disabled || !value"
    :aria-label="ariaLabel || (copied ? copiedLabel : label)"
    @click="handleCopy"
  >
    <Check v-if="copied" :size="14" aria-hidden="true" />
    <Copy v-else :size="14" aria-hidden="true" />
    <span v-if="!iconOnly">{{ copied ? copiedLabel : label }}</span>
  </button>
</template>

<style scoped>
.mistyberry-copy-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  flex: none;
  color: var(--text);
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  font-size: 12px;
  line-height: 1;
  white-space: nowrap;
  cursor: pointer;
  transition:
    background-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out),
    border-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out),
    color var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out);
}
.mistyberry-copy-btn.is-default {
  min-height: 32px;
  padding: 0 12px;
}
.mistyberry-copy-btn.is-compact {
  min-height: 26px;
  padding: 0 8px;
}
.mistyberry-copy-btn.is-icon-only.is-compact {
  width: 26px;
  padding: 0;
}
.mistyberry-copy-btn.is-icon-only.is-default {
  width: 32px;
  padding: 0;
}
.mistyberry-copy-btn > svg {
  display: block;
  flex: none;
}
.mistyberry-copy-btn:hover:not(:disabled) {
  background: var(--control-hover);
}
.mistyberry-copy-btn:focus-visible {
  outline: none;
  border-color: var(--accent);
  box-shadow: 0 0 0 3px var(--focus-ring);
}
.mistyberry-copy-btn.is-copied {
  color: var(--success);
  background: var(--success-soft);
  border-color: color-mix(in srgb, var(--success) 35%, transparent);
}
.mistyberry-copy-btn:disabled {
  opacity: 0.45;
  cursor: not-allowed;
}
</style>
