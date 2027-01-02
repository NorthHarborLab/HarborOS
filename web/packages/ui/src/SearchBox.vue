<script setup lang="ts">
import { computed, onBeforeUnmount, ref } from "vue";
import AppIcon from "./AppIcon.vue";
import { createTranslator } from "./locale";

const props = withDefaults(
  defineProps<{
    modelValue?: string;
    placeholder?: string;
    ariaLabel?: string;
    clearable?: boolean;
    disabled?: boolean;
    loading?: boolean;
    compact?: boolean;
    debounceMs?: number;
  }>(),
  {
    modelValue: "",
    clearable: true,
    disabled: false,
    loading: false,
    compact: false,
    debounceMs: 0,
  },
);

const emit = defineEmits<{
  "update:modelValue": [value: string];
  search: [value: string];
  clear: [];
}>();

const t = createTranslator({
  placeholder: {
    "zh-CN": "搜索…",
    "en-US": "Search…",
  },
  ariaLabel: {
    "zh-CN": "搜索",
    "en-US": "Search",
  },
  clear: {
    "zh-CN": "清空搜索",
    "en-US": "Clear search",
  },
});

const inputRef = ref<HTMLInputElement>();
let debounceTimer: ReturnType<typeof setTimeout> | undefined;

const resolvedPlaceholder = computed(() => props.placeholder ?? t("placeholder"));
const resolvedAriaLabel = computed(() => props.ariaLabel ?? props.placeholder ?? t("ariaLabel"));

function clearTimer() {
  if (debounceTimer !== undefined) {
    clearTimeout(debounceTimer);
    debounceTimer = undefined;
  }
}

function handleInput(event: Event) {
  const next = (event.target as HTMLInputElement).value;
  emit("update:modelValue", next);
  clearTimer();
  if (props.debounceMs > 0) {
    debounceTimer = setTimeout(() => {
      debounceTimer = undefined;
      emit("search", next);
    }, props.debounceMs);
  }
}

function handleSubmit() {
  clearTimer();
  emit("search", props.modelValue);
}

function handleClear() {
  if (props.disabled) return;
  clearTimer();
  emit("update:modelValue", "");
  emit("clear");
  emit("search", "");
  inputRef.value?.focus({ preventScroll: true });
}

function focus() {
  inputRef.value?.focus({ preventScroll: true });
}

onBeforeUnmount(clearTimer);

defineExpose({
  focus,
  clear: handleClear,
  inputRef,
});
</script>

<template>
  <form
    role="search"
    class="mistyberry-search-box search-box"
    :class="{ 'is-compact': compact, 'is-disabled': disabled }"
    @submit.prevent="handleSubmit"
  >
    <span class="mistyberry-search-box__icon" aria-hidden="true">
      <span v-if="loading" class="mistyberry-search-box__spinner" />
      <AppIcon v-else name="lucide:search" :size="14" />
    </span>
    <input
      ref="inputRef"
      type="search"
      class="mistyberry-search-box__input"
      :value="modelValue"
      :placeholder="resolvedPlaceholder"
      :aria-label="resolvedAriaLabel"
      :disabled="disabled"
      autocomplete="off"
      @input="handleInput"
    />
    <button
      v-if="clearable && modelValue && !disabled"
      type="button"
      class="mistyberry-search-box__clear"
      :aria-label="t('clear')"
      :title="t('clear')"
      @click="handleClear"
    >
      <AppIcon name="lucide:x" :size="14" />
    </button>
  </form>
</template>

<style scoped>
.mistyberry-search-box {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  min-width: 160px;
  min-height: 32px;
  padding: 0 8px 0 10px;
  background-color: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  transition:
    border-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out),
    background-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out),
    box-shadow var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out);
}

.mistyberry-search-box.is-compact {
  min-height: 30px;
}

.mistyberry-search-box.is-disabled {
  opacity: 0.55;
  cursor: not-allowed;
}

.mistyberry-search-box:hover:not(.is-disabled):not(:focus-within) {
  border-color: var(--text-subtle);
}

.mistyberry-search-box:focus-within {
  border-color: var(--accent);
  box-shadow: 0 0 0 3px var(--focus-ring);
}

.mistyberry-search-box__icon {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  flex: none;
  width: 14px;
  height: 14px;
  color: var(--text-muted);
}

.mistyberry-search-box__spinner {
  display: block;
  width: 14px;
  height: 14px;
  border: 2px solid var(--border-strong);
  border-top-color: var(--accent);
  border-radius: 50%;
  animation: mistyberry-search-spin 800ms linear infinite;
}

.mistyberry-search-box__input {
  flex: 1 1 auto;
  width: 100%;
  min-width: 0;
  max-width: none;
  height: 28px;
  padding: 0;
  margin: 0;
  font-family: var(--font-sans);
  font-size: 13px;
  line-height: 20px;
  color: var(--text);
  background: transparent;
  border: 0;
  outline: none;
  box-shadow: none;
}

.mistyberry-search-box__input:focus,
.mistyberry-search-box__input:focus-visible {
  border: 0;
  outline: none;
  box-shadow: none;
}

.mistyberry-search-box__input::-webkit-search-cancel-button,
.mistyberry-search-box__input::-webkit-search-decoration {
  appearance: none;
  display: none;
}

.mistyberry-search-box__clear {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  flex: none;
  width: 24px;
  height: 24px;
  padding: 0;
  color: var(--text-muted);
  background: transparent;
  border: 0;
  border-radius: 4px;
  cursor: pointer;
  transition:
    background-color var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out),
    color var(--motion-fast, 120ms) var(--motion-ease-standard, ease-out);
}

.mistyberry-search-box__clear:hover {
  color: var(--text);
  background-color: var(--control-hover);
}

.mistyberry-search-box__clear:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 1px;
  box-shadow: none;
}

@keyframes mistyberry-search-spin {
  to {
    transform: rotate(360deg);
  }
}
</style>
