<script setup lang="ts">
import { defineAsyncComponent } from "vue";
import type { AppManifest } from "@desktop/core";
import type { StorageService } from "@desktop/contracts";
import type { BuiltinId } from "./registry";
import type { StoredMemo } from "./memos/memoStore";
defineProps<{
  id: BuiltinId;
  storage: StorageService;
  memos: readonly StoredMemo[];
  now?: Date;
  apps?: readonly AppManifest[];
  initialIntent?: string;
  initialFilePath?: string;
}>();
const emit = defineEmits<{ dirty: [boolean]; catalogChanged: []; openMemo: [id: string] }>();
const CalculatorApp = defineAsyncComponent(() => import("./calculator/CalculatorApp.vue"));
const CalendarApp = defineAsyncComponent(() => import("./calendar/CalendarApp.vue"));
const MemoListApp = defineAsyncComponent(() => import("./memos/MemoListApp.vue"));
const PackageManagerApp = defineAsyncComponent(() => import("../packages/PackageManagerApp.vue"));
</script>
<template>
  <CalculatorApp v-if="id === 'builtin-calculator'" :storage="storage" />
  <CalendarApp
    v-else-if="id === 'builtin-calendar'"
    :memos="memos"
    :now="now"
    :storage="storage"
    @open-memo="emit('openMemo', $event)"
  />
  <MemoListApp
    v-else-if="id === 'builtin-memos'"
    :storage="storage"
    @open-memo="emit('openMemo', $event)"
    @dirty="emit('dirty', $event)"
  />
  <PackageManagerApp
    v-else-if="id === 'builtin-package-manager'"
    :storage="storage"
    :apps="apps"
    :initial-intent="initialIntent"
    :initial-file-path="initialFilePath"
    @dirty="emit('dirty', $event)"
    @catalog-changed="emit('catalogChanged')"
  />
</template>
