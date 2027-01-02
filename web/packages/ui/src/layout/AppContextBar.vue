<script setup lang="ts">
import type { AppContextBarProps } from "./types";

withDefaults(defineProps<AppContextBarProps>(), {
  bordered: true,
  dense: false,
});
</script>

<template>
  <header
    class="mistyberry-context-bar"
    :class="{ 'is-bordered': bordered, 'is-dense': dense }"
    :aria-label="ariaLabel"
  >
    <div v-if="$slots.left || $slots.default" class="mistyberry-context-bar__section is-left">
      <slot name="left">
        <slot />
      </slot>
    </div>
    <div v-if="$slots.center" class="mistyberry-context-bar__section is-center">
      <slot name="center" />
    </div>
    <div v-if="$slots.right" class="mistyberry-context-bar__section is-right">
      <slot name="right" />
    </div>
  </header>
</template>

<style scoped>
.mistyberry-context-bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  flex: none;
  min-height: 42px;
  padding: 4px 12px;
  background-color: var(--surface);
  color: var(--text);
}

.mistyberry-context-bar.is-dense {
  min-height: 40px;
  padding: 3px 10px;
}

.mistyberry-context-bar.is-bordered {
  border-bottom: 1px solid var(--border);
}

.mistyberry-context-bar__section {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
}

.mistyberry-context-bar__section.is-left {
  flex: 1 1 auto;
}

.mistyberry-context-bar__section.is-center {
  flex: 0 1 auto;
  justify-content: center;
}

.mistyberry-context-bar__section.is-right {
  flex: 0 0 auto;
  margin-left: auto;
  justify-content: flex-end;
}
</style>
