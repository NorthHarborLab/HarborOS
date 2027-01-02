<script setup lang="ts">
import {
  Activity,
  LayoutList,
  PanelLeftClose,
  PanelLeftOpen,
  Rocket,
  ServerCog,
  Users,
} from "lucide-vue-next";
import { MONITOR_NAV_ITEMS } from "../definitions/constants";
import type { MonitorViewKey } from "../definitions/types";

defineProps<{
  activeView: MonitorViewKey;
  collapsed: boolean;
  hostAgentConnected: boolean;
  processCount: number;
  userCount: number;
  startupCount: number;
}>();

const emit = defineEmits<{
  "select-view": [view: MonitorViewKey];
  "toggle-collapse": [];
}>();

function resolveNavCount(
  key: MonitorViewKey,
  counts: { processCount: number; userCount: number; startupCount: number },
): number | undefined {
  if (key === "processes" && counts.processCount > 0) return counts.processCount;
  if (key === "users" && counts.userCount > 0) return counts.userCount;
  if (key === "startup" && counts.startupCount > 0) return counts.startupCount;
  return undefined;
}
</script>

<template>
  <aside
    class="hm-nav-rail"
    :class="{ collapsed }"
    aria-label="MistyBerry Resources 主视图导航轨"
    data-testid="host-monitor-nav-rail"
  >
    <nav class="hm-nav-list" role="tablist" aria-orientation="vertical" aria-label="核心视图">
      <button
        v-for="item in MONITOR_NAV_ITEMS"
        :key="item.key"
        type="button"
        role="tab"
        class="hm-nav-item"
        :class="{ active: activeView === item.key }"
        :aria-selected="activeView === item.key"
        :aria-description="`${item.label} — ${item.description}`"
        :data-testid="`host-monitor-nav-${item.key}`"
        @click="emit('select-view', item.key)"
      >
        <span class="hm-nav-indicator" aria-hidden="true" />
        <LayoutList v-if="item.key === 'processes'" :size="16" />
        <Activity v-else-if="item.key === 'performance'" :size="16" />
        <Users v-else-if="item.key === 'users'" :size="16" />
        <Rocket v-else :size="16" />
        <span v-if="!collapsed" class="hm-nav-label">{{ item.label }}</span>
        <span
          v-if="
            !collapsed &&
            resolveNavCount(item.key, { processCount, userCount, startupCount }) !== undefined
          "
          class="hm-nav-count hm-num"
        >
          {{ resolveNavCount(item.key, { processCount, userCount, startupCount }) }}
        </span>
      </button>
    </nav>

    <div class="hm-nav-footer">
      <div class="hm-agent-dot-row" :data-connected="hostAgentConnected">
        <ServerCog :size="14" />
        <span v-if="!collapsed" class="hm-truncate">
          {{ hostAgentConnected ? "HostAgent 在线" : "本地回退采样" }}
        </span>
      </div>
      <button
        type="button"
        class="hm-rail-toggle"
        :aria-label="collapsed ? '展开左侧导航栏' : '折叠左侧导航栏'"
        :aria-expanded="!collapsed"
        data-testid="host-monitor-rail-toggle"
        @click="emit('toggle-collapse')"
      >
        <PanelLeftOpen v-if="collapsed" :size="16" />
        <PanelLeftClose v-else :size="16" />
        <span v-if="!collapsed" class="hm-rail-toggle-label">导航</span>
      </button>
    </div>
  </aside>
</template>
