<script setup lang="ts">
import type { PackageText } from "./catalog";

defineProps<{ text?: PackageText; summary: string }>();
</script>

<template>
  <span class="hp-summary-text">
    <span v-if="text?.source === 'machine'" class="hp-translation-label">机译</span>
    {{ text?.summaryZh || summary || text?.summary || "—" }}
  </span>
</template>
