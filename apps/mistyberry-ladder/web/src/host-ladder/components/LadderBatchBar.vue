<script setup lang="ts">
import { computed } from "vue";
import { Activity, RefreshCw } from "lucide-vue-next";
import { batchText as t, type BatchOptions } from "../batch";

const props = defineProps<{ batch: BatchOptions; selected: Set<string> }>();
const emit = defineEmits<{ run: [ids: string[]] }>();
const nodes = computed(() => props.batch.kind === "nodes");
const picked = computed(() => props.batch.ids.filter((id) => props.selected.has(id)));
const targets = computed(() => (picked.value.length ? picked.value : props.batch.ids));
const action = computed(() =>
  nodes.value
    ? t(picked.value.length ? "selectedNodes" : "allNodes")
    : t(picked.value.length ? "selectedFeeds" : "allFeeds"),
);
</script>

<template>
  <div class="row push batch-tools">
    <button v-if="batch.cancel" type="button" class="text-action" @click="batch.cancel">
      {{ t("cancel") }}
    </button>
    <button
      type="button"
      class="button"
      :title="batch.stopped ? t('stopped') : nodes ? t('latency') : t('updates')"
      :disabled="batch.busy || batch.stopped || !targets.length"
      @click="emit('run', [...targets])"
    >
      <component :is="nodes ? Activity : RefreshCw" :size="14" />
      {{ action }} ({{ targets.length }})
    </button>
  </div>
</template>

<style scoped>
.batch-tools {
  gap: 8px;
}
</style>
