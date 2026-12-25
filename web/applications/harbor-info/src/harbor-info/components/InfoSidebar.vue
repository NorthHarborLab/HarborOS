<script setup lang="ts">
import { Activity, ShieldCheck } from "lucide-vue-next";
import { ref } from "vue";
import type { AggregatedSystemStatus } from "../definitions/foundationModules";
import type { InfoTab } from "../definitions/types";

const props = defineProps<{ activeTab: InfoTab; aggregated?: AggregatedSystemStatus }>();
const emit = defineEmits<{ select: [tab: InfoTab] }>();
const status = ref<HTMLButtonElement>();
const security = ref<HTMLButtonElement>();

function navigate(event: KeyboardEvent) {
  let target: InfoTab;
  switch (event.key) {
    case "Home":
      target = "status";
      break;
    case "End":
      target = "security";
      break;
    case "ArrowUp":
    case "ArrowDown":
      target = props.activeTab === "status" ? "security" : "status";
      break;
    default:
      return;
  }
  event.preventDefault();
  emit("select", target);
  (target === "status" ? status : security).value?.focus();
}
</script>

<template>
  <nav
    class="info-sidebar"
    role="tablist"
    aria-orientation="vertical"
    aria-label="Harbor Info 功能导航"
    @keydown="navigate"
  >
    <button
      ref="status"
      id="tab-status"
      data-testid="tab-status"
      type="button"
      role="tab"
      :aria-selected="activeTab === 'status'"
      aria-controls="panel-status"
      :tabindex="activeTab === 'status' ? 0 : -1"
      @click="emit('select', 'status')"
    >
      <Activity :size="16" :stroke-width="1.75" aria-hidden="true" />服务状态
      <span v-if="aggregated" class="ready-count" aria-hidden="true"
        >{{ aggregated.foundationReadyCount }}/{{ aggregated.foundationTotal }}</span
      >
    </button>
    <button
      ref="security"
      id="tab-security"
      data-testid="tab-security"
      type="button"
      role="tab"
      :aria-selected="activeTab === 'security'"
      aria-controls="panel-security"
      :tabindex="activeTab === 'security' ? 0 : -1"
      @click="emit('select', 'security')"
    >
      <ShieldCheck :size="16" :stroke-width="1.75" aria-hidden="true" />安全策略
    </button>
  </nav>
</template>
