<script setup lang="ts">
import { computed } from "vue";
import { ArrowUp, ArrowDown } from "lucide-vue-next";
import type { GitTracking } from "../helpers/gitLog";

const props = defineProps<{ tracking: GitTracking; commit?: boolean }>();
const hint = computed(() => {
  const { ahead, behind, upstream } = props.tracking;
  if (props.commit) return `此提交尚未推送到 ${upstream}`;
  const counts = [ahead > 0 && `${ahead} 个提交未推送`, behind > 0 && `${behind} 个提交待拉取`];
  return `相对 ${upstream}，${counts.filter(Boolean).join("，")}`;
});
</script>

<template>
  <span
    v-if="tracking.upstream && (tracking.ahead > 0 || tracking.behind > 0)"
    class="git-sync-badge"
    :class="{ 'git-outgoing': commit }"
    :title="hint"
    :aria-label="hint"
    role="img"
  >
    <template v-if="tracking.ahead > 0">
      <ArrowUp :size="13" aria-hidden="true" />{{ commit ? "未推送" : tracking.ahead }}
    </template>
    <template v-if="!commit && tracking.behind > 0">
      <ArrowDown :size="13" aria-hidden="true" />{{ tracking.behind }}
    </template>
  </span>
</template>

<style scoped>
.git-sync-badge {
  display: inline-flex;
  align-items: center;
  flex: none;
  gap: 2px;
  padding: 0 5px;
  height: 18px;
  color: var(--accent-text);
  background: color-mix(in srgb, var(--accent) 13%, var(--surface));
  border-radius: 4px;
  font-size: 11px;
  font-weight: 600;
  line-height: 1;
  font-variant-numeric: tabular-nums;
  white-space: nowrap;
}
.git-sync-badge svg + svg {
  margin-left: 4px;
}
</style>
