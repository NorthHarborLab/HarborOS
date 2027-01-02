<script setup lang="ts">
import type { LadderState } from "@mistyberry/desktop-sdk";
import { computed } from "vue";
import { healthText as t, nodeSummary } from "../health";

const props = defineProps<{ state: LadderState }>();
const totals = computed(() => nodeSummary(props.state));
</script>

<template>
  <div v-if="state.runtime.running" class="row subbar health">
    <strong>{{ t("available") }} {{ totals.available }}</strong>
    <strong v-if="totals.offline" class="offline">{{ t("offline") }} {{ totals.offline }}</strong>
    <span v-if="totals.pending">{{ t("pending") }} {{ totals.pending }}</span>
    <small>{{
      t(totals.offline && !totals.available && !totals.pending ? "allDown" : "schedule")
    }}</small>
  </div>
</template>

<style scoped>
.health {
  flex-wrap: wrap;
  gap: 4px 14px;
  font-size: 12px;
}
.health strong {
  color: var(--success);
}
.health .offline {
  color: var(--danger);
}
</style>
