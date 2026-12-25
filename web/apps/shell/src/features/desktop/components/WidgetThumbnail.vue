<script setup lang="ts">
import { Check, Cpu, HardDrive, MemoryStick, Network } from "lucide-vue-next";
import type { DesktopWidgetDefinition } from "@desktop/contracts";
import type { AppManifest } from "@desktop/core";
import AppIcon from "@desktop/ui/AppIcon.vue";

defineProps<{
  app: AppManifest;
  widget: DesktopWidgetDefinition;
  value: string;
  added?: boolean;
}>();
const selected = defineModel<string>({ required: true });

// Illustrations only. Browsing the gallery must not start an app or subscribe to its data.
const metrics = [
  {
    label: "CPU",
    icon: Cpu,
    tone: "var(--accent)",
    path: "M0 19 L10 16 16 18 25 8 34 13 42 11 49 16 58 14 68 3 76 8 84 6 94 16 102 13 110 17 120 10",
  },
  {
    label: "内存",
    icon: MemoryStick,
    tone: "var(--success)",
    path: "M0 13 L12 12 23 13 34 10 46 11 54 10 64 12 79 12 90 8 100 9 112 7 120 8",
  },
  {
    label: "磁盘",
    icon: HardDrive,
    tone: "var(--warning)",
    path: "M0 21 L11 19 20 20 30 17 37 18 45 6 52 16 64 20 76 19 85 15 93 4 101 18 112 20 120 17",
  },
  {
    label: "网络",
    icon: Network,
    tone: "var(--accent)",
    path: "M0 19 L10 16 19 20 28 5 40 17 52 7 64 19 72 13 82 16 90 6 98 16 106 9 120 19",
  },
];
</script>

<template>
  <label class="thumbnail">
    <input v-model="selected" type="radio" name="desktop-widget" :value="value" :disabled="added" />
    <span class="preview" aria-hidden="true">
      <template v-if="app.hostMonitor && widget.id === 'resource-monitor'">
        <span
          v-for="metric in metrics"
          :key="metric.label"
          class="metric"
          :style="{ color: metric.tone }"
        >
          <component :is="metric.icon" :size="16" />
          <span>{{ metric.label }}</span>
          <svg viewBox="0 0 120 26" preserveAspectRatio="none">
            <path :d="metric.path + ' V26 H0 Z'" fill="currentColor" opacity=".14" />
            <path
              :d="metric.path"
              fill="none"
              stroke="currentColor"
              stroke-width="1.6"
              stroke-linejoin="round"
              vector-effect="non-scaling-stroke"
            />
          </svg>
        </span>
      </template>
      <AppIcon v-else :name="widget.icon" :size="44" />
    </span>
    <span class="caption">
      <span class="description">
        <strong>{{ widget.name }}</strong>
        <span
          >{{ app.name }} · {{ widget.defaultSize.columns }} × {{ widget.defaultSize.rows }}</span
        >
      </span>
      <span v-if="added" class="added"><Check :size="14" />已添加</span>
      <span v-else-if="selected === value" class="check" aria-hidden="true"
        ><Check :size="14" :stroke-width="3"
      /></span>
    </span>
  </label>
</template>

<style scoped>
.thumbnail {
  position: relative;
  display: block;
  min-width: 0;
  border: 1px solid var(--border-strong);
  border-radius: 8px;
  background: var(--surface);
  cursor: pointer;
}
.thumbnail input {
  position: absolute;
  inset: 0;
  margin: 0;
  width: 100%;
  height: 100%;
  opacity: 0;
  cursor: inherit;
}
.thumbnail:hover:has(:enabled) {
  border-color: var(--accent);
  box-shadow: var(--shadow-soft);
}
.thumbnail:has(:checked:enabled) {
  border-color: var(--accent);
  box-shadow: 0 0 0 1px var(--accent);
}
.thumbnail:has(:focus-visible) {
  outline: 3px solid var(--focus-ring);
  outline-offset: 2px;
}
.thumbnail:has(:disabled) {
  cursor: not-allowed;
}
.preview {
  display: grid;
  place-items: center;
  gap: 4px;
  height: 138px;
  padding: 16px 18px;
  border-radius: 7px 7px 0 0;
  background: var(--surface-muted);
  color: var(--accent);
}
.metric {
  display: grid;
  width: 100%;
  align-items: center;
  grid-template-columns: 16px 40px minmax(0, 1fr);
  gap: 8px;
}
.metric span {
  color: var(--text);
  font-size: 12px;
}
.metric svg:last-child {
  width: 100%;
  height: 22px;
}
.caption,
.added,
.check {
  display: flex;
  align-items: center;
}
.caption {
  justify-content: space-between;
  gap: 10px;
  padding: 10px 14px;
  border-top: 1px solid var(--border);
  font-size: 12px;
  color: var(--text-muted);
}
.description {
  min-width: 0;
}
.description > * {
  display: block;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}
.description strong {
  color: var(--text-strong);
  font-size: 14px;
  font-weight: 600;
}
.added {
  gap: 4px;
  flex: none;
  color: var(--success);
}
.check {
  justify-content: center;
  width: 20px;
  height: 20px;
  border-radius: 50%;
  background: var(--accent);
  color: var(--on-accent);
}
</style>
