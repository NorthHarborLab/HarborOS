<script lang="ts">
import { getShellLabels } from "../features/settings/i18n";
import type { DesktopCompanionState, DesktopCompanionStatus } from "@desktop/contracts";

export interface CompanionPresentation {
  visible: boolean;
  label: string;
  tone: "neutral" | "info" | "accent" | "warning";
  busy: boolean;
}

const STATUS_META: Record<DesktopCompanionStatus, Pick<CompanionPresentation, "tone" | "busy">> = {
  idle: { tone: "neutral", busy: false },
  listening: { tone: "info", busy: true },
  thinking: { tone: "accent", busy: true },
  working: { tone: "accent", busy: true },
  attention: { tone: "warning", busy: false },
  quiet: { tone: "neutral", busy: false },
};

export function companionPresentation(
  state?: DesktopCompanionState | null,
  locale?: string,
): CompanionPresentation {
  const labels = getShellLabels(locale).companion;
  if (!state || state.status === "quiet") {
    return { ...STATUS_META.quiet, label: labels.quiet, visible: false };
  }
  const meta = STATUS_META[state.status] ?? STATUS_META.idle;
  return { ...meta, label: labels[state.status], visible: true };
}
</script>

<script setup lang="ts">
import { computed } from "vue";
import { LoaderCircle, Sparkles } from "lucide-vue-next";

const props = defineProps<{
  state?: DesktopCompanionState;
  active?: boolean;
  locale?: string;
}>();

const emit = defineEmits<{
  toggle: [];
}>();

const presentation = computed(() => companionPresentation(props.state, props.locale));
const tooltip = computed(() => {
  if (!props.state) return "";
  return props.state.summary?.trim() || presentation.value.label;
});
</script>

<template>
  <button
    v-if="presentation.visible"
    type="button"
    tabindex="-1"
    class="companion-capsule"
    :class="[`tone-${presentation.tone}`, { active: active, 'is-busy': presentation.busy }]"
    :data-status="state?.status"
    data-testid="companion-capsule"
    :title="tooltip"
    :aria-label="`${getShellLabels(locale).assistant} ${presentation.label}`"
    :aria-description="tooltip"
    :aria-expanded="Boolean(active)"
    @pointerdown.prevent
    @click="emit('toggle')"
  >
    <span class="capsule-indicator" aria-hidden="true">
      <LoaderCircle
        v-if="state?.status === 'thinking' || state?.status === 'working'"
        :size="14"
        class="capsule-spin"
      />
      <span v-else class="capsule-dot" />
    </span>
    <Sparkles
      v-if="state?.status === 'listening' || state?.status === 'attention'"
      :size="14"
      aria-hidden="true"
    />
    <span class="capsule-label">{{ presentation.label }}</span>
    <span v-if="state?.badgeText" class="capsule-badge">{{ state.badgeText }}</span>
  </button>
</template>

<style scoped>
.companion-capsule {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  min-height: 28px;
  max-width: 220px;
  padding: 0 10px;
  border: 1px solid var(--border);
  border-radius: 6px;
  background: var(--control);
  color: var(--text);
  font-family: var(--font-sans);
  font-size: 12px;
  font-weight: 500;
  line-height: 1;
  white-space: nowrap;
  cursor: pointer;
  transition:
    background-color var(--motion-fast, 120ms)
      var(--motion-ease-standard, cubic-bezier(0.2, 0, 0, 1)),
    border-color var(--motion-fast, 120ms) var(--motion-ease-standard, cubic-bezier(0.2, 0, 0, 1)),
    color var(--motion-fast, 120ms) var(--motion-ease-standard, cubic-bezier(0.2, 0, 0, 1));
}
.companion-capsule:hover {
  background: var(--control-hover);
  border-color: var(--border-strong);
  color: var(--text-strong);
}
.companion-capsule:active {
  background: var(--control-active);
}
.companion-capsule.active {
  background: var(--accent-soft);
  border-color: var(--accent-border);
  color: var(--accent-text);
}
.companion-capsule.tone-info {
  background: var(--info-soft);
  border-color: color-mix(in srgb, var(--info) 32%, var(--border));
  color: var(--info);
}
.companion-capsule.tone-warning {
  background: var(--warning-soft);
  border-color: color-mix(in srgb, var(--warning) 36%, var(--border));
  color: var(--warning);
}
.companion-capsule.tone-accent {
  background: var(--accent-soft);
  border-color: var(--accent-border);
  color: var(--accent-text);
}
.capsule-indicator {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  flex: none;
}
.capsule-dot {
  width: 8px;
  height: 8px;
  border-radius: 999px;
  background: currentColor;
}
.tone-neutral .capsule-dot {
  background: var(--success);
}
.capsule-label {
  overflow: hidden;
  text-overflow: ellipsis;
}
.capsule-badge {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-width: 18px;
  height: 18px;
  padding: 0 5px;
  border-radius: 999px;
  background: var(--surface-subtle);
  color: var(--text-strong);
  font-size: 10px;
  font-weight: 600;
  font-variant-numeric: tabular-nums;
}
.capsule-spin {
  animation: capsule-rotate 800ms linear infinite;
}
@keyframes capsule-rotate {
  from {
    transform: rotate(0deg);
  }
  to {
    transform: rotate(360deg);
  }
}
@media (prefers-reduced-motion: reduce) {
  .companion-capsule {
    transition: none;
  }
  .capsule-spin {
    animation: none;
  }
}
</style>
