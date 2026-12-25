<script setup lang="ts">
import { computed } from "vue";
import { ChevronRight } from "lucide-vue-next";
import { activity } from "../helpers/activity";
import type { CoalescedSessionBlock } from "../definitions/types";
const props = defineProps<{ reports: CoalescedSessionBlock[]; expanded: boolean }>();
defineEmits<{ toggle: [] }>();
const summaries = computed(() =>
  props.reports.map((report) => ({ id: report.id, ...activity(report).stats })),
);
</script>
<template>
  <div class="dw-turn-usage">
    <button type="button" :aria-expanded="expanded" @click="$emit('toggle')">
      <ChevronRight :size="12" aria-hidden="true" />
      模型用量<span v-if="summaries.at(-1)?.summary"> · {{ summaries.at(-1)?.summary }}</span>
    </button>
    <div v-if="expanded" class="dw-usage-detail">
      <section v-for="(entry, i) in summaries" :key="entry.id">
        <strong v-if="summaries.length > 1">记录 {{ i + 1 }}</strong>
        <dl v-if="entry.items.length" class="dw-usage">
          <div v-for="item in entry.items" :key="item.label">
            <dt>{{ item.label }}</dt>
            <dd>{{ item.value }}</dd>
          </div>
        </dl>
        <span v-else>未报告用量</span>
      </section>
    </div>
  </div>
</template>
