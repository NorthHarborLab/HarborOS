<script setup lang="ts">
import { X } from "lucide-vue-next";
import type { WorkspaceView } from "./layout";

defineProps<{ view: WorkspaceView }>();
defineEmits<{ hide: [id: string] }>();
</script>
<template>
  <button
    type="button"
    class="hw-icon"
    :title="'收起' + view.label"
    :aria-label="'收起' + view.label"
    @pointerdown.stop
    @click="$emit('hide', view.id)"
  >
    <X :size="16" />
  </button>
</template>
