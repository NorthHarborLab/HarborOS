<script setup lang="ts">
withDefaults(defineProps<{ danger?: boolean; disabled?: boolean }>(), {
  danger: false,
  disabled: false,
});
</script>

<template>
  <button
    class="table-row-more-item"
    :class="{ danger }"
    type="button"
    role="menuitem"
    :disabled="disabled"
  >
    <slot />
  </button>
</template>

<style scoped>
.table-row-more-item {
  width: 100%;
  padding: 7px 9px;
  border: 0;
  border-radius: 6px;
  background: transparent;
  color: var(--text);
  cursor: pointer;
  font: inherit;
  text-align: left;
}
.table-row-more-item:hover:not(:disabled),
.table-row-more-item:focus-visible {
  background: var(--accent-subtle);
  outline: none;
}
.table-row-more-item:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: -2px;
}
.table-row-more-item.danger {
  color: var(--danger);
}
.table-row-more-item:disabled {
  cursor: not-allowed;
  opacity: 0.45;
}
</style>
