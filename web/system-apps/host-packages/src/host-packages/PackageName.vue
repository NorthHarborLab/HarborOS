<script setup lang="ts">
import type { PackageText } from "./catalog";

defineProps<{ name: string; text?: PackageText }>();
defineEmits<{ open: [name: string] }>();
</script>

<template>
  <div class="hp-pkg-name-cell">
    <button
      type="button"
      class="hp-pkg-link hp-mono"
      :aria-description="name"
      @click="$emit('open', name)"
    >
      {{ name }}
    </button>
    <slot />
    <span v-if="text && text.nameZh !== name" class="hp-software-name hp-muted">{{
      text.nameZh
    }}</span>
  </div>
</template>
