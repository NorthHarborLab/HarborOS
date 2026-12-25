<script setup lang="ts">
import { computed } from "vue";
import { ChevronRight, Wrench } from "lucide-vue-next";
import { activity } from "../helpers/activity";
import type { CoalescedSessionBlock } from "../definitions/types";
import AgentActivityCard from "./AgentActivityCard.vue";
const props = defineProps<{
  items: CoalescedSessionBlock[];
  expanded: boolean;
  toggles: Record<string, boolean>;
  target?: number;
}>();
defineEmits<{ toggle: [id: string, state: boolean] }>();
const failed = computed(() => props.items.filter((item) => activity(item).failed).length);
function isOpen(item: CoalescedSessionBlock) {
  return (
    props.toggles[item.id] ??
    (props.target != null && item.startSequence <= props.target && props.target <= item.endSequence)
  );
}
</script>
<template>
  <div class="dw-tool-group">
    <button
      type="button"
      :aria-expanded="expanded"
      @click="$emit('toggle', 'group:' + items[0]!.id, !expanded)"
    >
      <ChevronRight :size="14" aria-hidden="true" /><Wrench :size="14" aria-hidden="true" />
      {{ items.length }} 次工具调用
      <span v-if="failed" class="dw-group-failed">{{ failed }} 次失败</span>
    </button>
    <div v-if="expanded" class="dw-group-list">
      <AgentActivityCard
        v-for="item in items"
        :key="item.id"
        :block="item"
        :expanded="isOpen(item)"
        @toggle="$emit('toggle', item.id, !isOpen(item))"
      />
    </div>
  </div>
</template>
