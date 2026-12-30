<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import {
  ChevronDown,
  ChevronUp,
  ExternalLink,
  LayoutPanelLeft,
  Mic,
  MicOff,
  PanelRightOpen,
  Send,
  Sparkles,
  Square,
  Volume2,
  X,
} from "lucide-vue-next";
import { useMotion } from "@desktop/ui/useMotion";
import { getGovernanceLabels } from "../features/governance/i18n";
import type {
  CompanionVoiceVisualState,
  MindCompanionScreenCardDto,
  MindCompanionTurnDto,
} from "../features/companion/types";

const props = defineProps<{
  visible: boolean;
  collapsed: boolean;
  draft: string;
  voiceState: CompanionVoiceVisualState;
  isListening: boolean;
  isBusy: boolean;
  audioLevel: number;
  vitalFluxPercent: number;
  brainCoreMode: string;
  briefTurn: MindCompanionTurnDto | null;
  primaryCard: MindCompanionScreenCardDto | null;
  locale?: string;
}>();

const emit = defineEmits<{
  "update:draft": [value: string];
  "update:collapsed": [value: boolean];
  "send-text": [];
  "toggle-voice": [];
  "interrupt-voice": [];
  "replay-brief": [turn: MindCompanionTurnDto];
  "dismiss-brief": [];
  "run-card": [card: MindCompanionScreenCardDto];
  "open-dock": [];
  "open-studio": [];
}>();

const govLabels = computed(() => getGovernanceLabels(props.locale));
const waveCanvasRef = ref<HTMLCanvasElement>();
const motion = useMotion();
let rafId = 0;
let phase = 0;

const statusHint = computed(() => {
  if (props.voiceState === "listening") return govLabels.value.mindHudListening;
  if (props.voiceState === "thinking") return govLabels.value.mindHudThinking;
  if (props.voiceState === "speaking" || props.voiceState === "prelude")
    return govLabels.value.mindHudSpeaking;
  return "";
});

function drawWaveFrame(animated: boolean): void {
  const canvas = waveCanvasRef.value;
  if (!canvas) return;
  const ctx = canvas.getContext("2d");
  if (!ctx) return;

  const width = 68;
  const height = 22;
  const dpr = typeof window !== "undefined" ? Math.min(2, window.devicePixelRatio || 1) : 1;
  if (canvas.width !== width * dpr || canvas.height !== height * dpr) {
    canvas.width = width * dpr;
    canvas.height = height * dpr;
  }
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  ctx.clearRect(0, 0, width, height);

  const styles = typeof window !== "undefined" ? getComputedStyle(canvas) : null;
  const accentColor = styles?.getPropertyValue("--accent").trim() || "currentColor";
  const infoColor = styles?.getPropertyValue("--info").trim() || accentColor;

  const activeAmp =
    props.voiceState === "listening"
      ? 3.5 + props.audioLevel * 5.5
      : props.voiceState === "speaking" || props.voiceState === "prelude"
        ? 5.2
        : props.voiceState === "thinking"
          ? 2.8
          : 1.4;

  if (animated) {
    phase += props.voiceState === "idle" ? 0.03 : 0.14;
  }

  for (let layer = 0; layer < 2; layer += 1) {
    ctx.beginPath();
    ctx.lineWidth = layer === 0 ? 1.6 : 1.1;
    ctx.strokeStyle = layer === 0 ? accentColor : infoColor;
    ctx.globalAlpha = layer === 0 ? 0.92 : 0.48;
    for (let x = 0; x <= width; x += 2) {
      const norm = x / width;
      const env = Math.sin(norm * Math.PI);
      const y =
        height / 2 +
        Math.sin(norm * Math.PI * 3.2 + phase + layer * 1.3) * activeAmp * env;
      if (x === 0) ctx.moveTo(x, y);
      else ctx.lineTo(x, y);
    }
    ctx.stroke();
  }
  ctx.globalAlpha = 1;
}

function syncWaveLoop(): void {
  if (rafId && typeof cancelAnimationFrame === "function") {
    cancelAnimationFrame(rafId);
    rafId = 0;
  }
  if (!props.visible || props.collapsed) return;
  if (motion.reduced.value || props.voiceState === "idle") {
    drawWaveFrame(false);
    return;
  }
  const tick = () => {
    drawWaveFrame(true);
    if (props.visible && !props.collapsed && !motion.reduced.value && props.voiceState !== "idle") {
      rafId = requestAnimationFrame(tick);
    } else {
      rafId = 0;
    }
  };
  rafId = requestAnimationFrame(tick);
}

watch(
  () => [props.visible, props.collapsed, props.voiceState, motion.reduced.value] as const,
  () => {
    syncWaveLoop();
  },
  { flush: "post" },
);

function onInputKeydown(event: KeyboardEvent): void {
  if (event.isComposing) return;
  if (event.key === "Enter" && !event.shiftKey) {
    event.preventDefault();
    emit("send-text");
  }
}

onMounted(() => {
  syncWaveLoop();
});

onBeforeUnmount(() => {
  if (rafId && typeof cancelAnimationFrame === "function") {
    cancelAnimationFrame(rafId);
    rafId = 0;
  }
});
</script>

<template>
  <section
    v-if="visible"
    class="companion-voice-hud"
    :class="{
      'is-collapsed': collapsed,
      'is-active': voiceState !== 'idle',
    }"
    :data-voice-state="voiceState"
    data-testid="companion-voice-hud"
    :aria-label="govLabels.mindHudTitle"
  >
    <!-- Concise 2-Line Spoken Brief Card Floating Above Capsule -->
    <div
      v-if="!collapsed && briefTurn"
      class="hud-brief-card"
      data-testid="companion-hud-brief"
    >
      <div class="hud-brief-main">
        <span class="hud-core-tag">{{ briefTurn.brainCoreUsed }}</span>
        <p class="hud-brief-text">
          {{ briefTurn.spokenBrief || briefTurn.content }}
        </p>
      </div>
      <div class="hud-brief-actions">
        <button
          v-if="primaryCard && (primaryCard.choreographyJson || primaryCard.targetAppId)"
          type="button"
          class="hud-action-chip is-primary"
          data-testid="companion-hud-arrange"
          @click="emit('run-card', primaryCard)"
        >
          <LayoutPanelLeft :size="12" />
          <span>{{ govLabels.mindHudArrange }}</span>
        </button>
        <button
          type="button"
          class="hud-icon-btn"
          :aria-label="govLabels.mindHudReplay"
          :title="govLabels.mindHudReplay"
          @click="emit('replay-brief', briefTurn)"
        >
          <Volume2 :size="13" />
        </button>
        <button
          type="button"
          class="hud-icon-btn"
          :aria-label="govLabels.close"
          :title="govLabels.close"
          @click="emit('dismiss-brief')"
        >
          <X :size="13" />
        </button>
      </div>
    </div>

    <!-- Collapsed Micro-Pill Mode -->
    <div v-if="collapsed" class="hud-micro-pill">
      <button
        type="button"
        class="hud-pill-expand"
        data-testid="companion-hud-expand"
        :aria-label="govLabels.mindHudExpand"
        :title="govLabels.mindHudExpand"
        @click="emit('update:collapsed', false)"
      >
        <Sparkles :size="14" />
        <span>{{ govLabels.mindHudTitle }}</span>
        <span class="hud-flux-badge tabular-nums">{{ vitalFluxPercent }}%</span>
        <ChevronUp :size="13" />
      </button>
      <button
        type="button"
        class="hud-icon-btn"
        :class="{ 'is-recording': isListening }"
        data-testid="companion-hud-pill-mic"
        :aria-label="isListening ? govLabels.mindHudStopTalk : govLabels.mindHudTalk"
        :title="isListening ? govLabels.mindHudStopTalk : govLabels.mindHudTalk"
        @click="emit('toggle-voice')"
      >
        <MicOff v-if="isListening" :size="14" />
        <Mic v-else :size="14" />
      </button>
    </div>

    <!-- Full Spatial Acoustic + Text Input Capsule -->
    <div v-else class="hud-capsule-bar">
      <div class="hud-wave-cluster">
        <span class="hud-orb-dot" :data-state="voiceState" />
        <canvas
          ref="waveCanvasRef"
          class="hud-wave-canvas"
          width="68"
          height="22"
          aria-hidden="true"
        />
        <span class="hud-flux-badge tabular-nums" :title="brainCoreMode">
          {{ vitalFluxPercent }}%
        </span>
      </div>

      <div class="hud-input-wrap">
        <input
          type="text"
          class="hud-text-input"
          data-testid="companion-hud-input"
          :value="draft"
          :placeholder="statusHint || govLabels.mindHudPlaceholder"
          :aria-label="govLabels.mindHudPlaceholder"
          @input="emit('update:draft', ($event.target as HTMLInputElement).value)"
          @keydown="onInputKeydown"
        />
      </div>

      <div class="hud-controls">
        <button
          v-if="voiceState === 'speaking' || voiceState === 'prelude'"
          type="button"
          class="hud-icon-btn is-warn"
          data-testid="companion-hud-interrupt"
          :aria-label="govLabels.mindHudInterrupt"
          :title="govLabels.mindHudInterrupt"
          @click="emit('interrupt-voice')"
        >
          <Square :size="13" />
        </button>

        <button
          type="button"
          class="hud-icon-btn"
          :class="{ 'is-recording': isListening }"
          data-testid="companion-hud-mic"
          :aria-pressed="isListening"
          :aria-label="isListening ? govLabels.mindHudStopTalk : govLabels.mindHudTalk"
          :title="isListening ? govLabels.mindHudStopTalk : govLabels.mindHudTalk"
          @click="emit('toggle-voice')"
        >
          <MicOff v-if="isListening" :size="14" />
          <Mic v-else :size="14" />
        </button>

        <button
          type="button"
          class="hud-send-btn"
          data-testid="companion-hud-send"
          :disabled="!draft.trim() || isBusy"
          :aria-label="govLabels.mindHudSend"
          :title="govLabels.mindHudSend"
          @click="emit('send-text')"
        >
          <Send :size="13" />
        </button>

        <span class="hud-sep" aria-hidden="true" />

        <button
          type="button"
          class="hud-icon-btn"
          data-testid="companion-hud-open-dock"
          :aria-label="govLabels.mindHudOpenDock"
          :title="govLabels.mindHudOpenDock"
          @click="emit('open-dock')"
        >
          <PanelRightOpen :size="14" />
        </button>

        <button
          type="button"
          class="hud-icon-btn"
          data-testid="companion-hud-open-studio"
          :aria-label="govLabels.mindHudOpenStudio"
          :title="govLabels.mindHudOpenStudio"
          @click="emit('open-studio')"
        >
          <ExternalLink :size="14" />
        </button>

        <button
          type="button"
          class="hud-icon-btn"
          data-testid="companion-hud-collapse"
          :aria-label="govLabels.mindHudCollapse"
          :title="govLabels.mindHudCollapse"
          @click="emit('update:collapsed', true)"
        >
          <ChevronDown :size="14" />
        </button>
      </div>
    </div>
  </section>
</template>

<style scoped>
.companion-voice-hud {
  position: fixed;
  left: 50%;
  bottom: calc(var(--taskbar-height, 40px) + 10px);
  transform: translateX(-50%);
  z-index: 9975;
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 8px;
  max-width: min(680px, calc(100vw - 32px));
  pointer-events: none;
}
.hud-brief-card,
.hud-capsule-bar,
.hud-micro-pill {
  pointer-events: auto;
  background: var(--surface-glass);
  backdrop-filter: blur(24px) saturate(180%);
  border: 1px solid var(--border);
  box-shadow: var(--shadow-elevated);
  color: var(--text);
}
.companion-voice-hud.is-active .hud-capsule-bar {
  border-color: var(--accent-border);
}
.hud-brief-card {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  width: min(640px, calc(100vw - 32px));
  padding: 8px 12px;
  border-radius: 8px;
}
.hud-brief-main {
  display: flex;
  align-items: flex-start;
  gap: 8px;
  min-width: 0;
  flex: 1;
}
.hud-core-tag {
  flex: none;
  padding: 1px 6px;
  border-radius: 999px;
  background: var(--accent-soft);
  color: var(--accent-text);
  font-family: var(--font-mono);
  font-size: 10px;
  font-weight: 600;
}
.hud-brief-text {
  margin: 0;
  font-size: 12px;
  line-height: 1.45;
  color: var(--text-strong);
  display: -webkit-box;
  -webkit-line-clamp: 2;
  -webkit-box-orient: vertical;
  overflow: hidden;
}
.hud-brief-actions {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  flex: none;
}
.hud-action-chip {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  height: 26px;
  padding: 0 10px;
  border: 1px solid transparent;
  border-radius: 4px;
  background: var(--accent);
  color: var(--on-accent);
  font-size: 11px;
  font-weight: 600;
  cursor: pointer;
}
.hud-micro-pill {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  height: 34px;
  padding: 0 6px 0 10px;
  border-radius: 999px;
}
.hud-pill-expand {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  height: 28px;
  padding: 0 4px;
  border: 0;
  background: transparent;
  color: var(--text-strong);
  font-family: var(--font-sans);
  font-size: 12px;
  font-weight: 600;
  cursor: pointer;
}
.hud-capsule-bar {
  display: flex;
  align-items: center;
  gap: 8px;
  width: min(660px, calc(100vw - 32px));
  height: 42px;
  padding: 0 8px 0 12px;
  border-radius: 8px;
}
.hud-wave-cluster {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  flex: none;
}
.hud-orb-dot {
  width: 8px;
  height: 8px;
  border-radius: 999px;
  background: var(--accent);
}
.hud-orb-dot[data-state="listening"] {
  background: var(--info);
}
.hud-orb-dot[data-state="thinking"] {
  background: var(--warning);
}
.hud-orb-dot[data-state="speaking"],
.hud-orb-dot[data-state="prelude"] {
  background: var(--success);
}
.hud-wave-canvas {
  width: 68px;
  height: 22px;
  color: var(--accent);
}
.hud-flux-badge {
  padding: 1px 6px;
  border-radius: 999px;
  background: var(--surface-muted);
  color: var(--text-muted);
  font-family: var(--font-mono);
  font-size: 11px;
  font-weight: 600;
  font-variant-numeric: tabular-nums;
}
.hud-input-wrap {
  flex: 1;
  min-width: 0;
}
.hud-text-input {
  width: 100%;
  height: 30px;
  padding: 0 10px;
  border: 1px solid var(--border);
  border-radius: 4px;
  background: var(--surface);
  color: var(--text-strong);
  font-family: var(--font-sans);
  font-size: 12px;
  outline: none;
}
.hud-text-input:focus {
  border-color: var(--accent);
}
.hud-controls {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  flex: none;
}
.hud-icon-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 28px;
  height: 28px;
  padding: 0;
  border: 1px solid transparent;
  border-radius: 4px;
  background: transparent;
  color: var(--text-muted);
  cursor: pointer;
}
.hud-icon-btn:hover {
  background: var(--control-hover);
  color: var(--text-strong);
}
.hud-icon-btn.is-recording {
  background: var(--info-soft);
  border-color: var(--accent-border);
  color: var(--info);
}
.hud-icon-btn.is-warn {
  background: var(--warning-soft);
  color: var(--warning);
}
.hud-send-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 28px;
  height: 28px;
  padding: 0;
  border: 0;
  border-radius: 4px;
  background: var(--accent);
  color: var(--on-accent);
  cursor: pointer;
}
.hud-send-btn:disabled {
  opacity: 0.45;
  cursor: not-allowed;
}
.hud-sep {
  width: 1px;
  height: 16px;
  background: var(--border);
  margin: 0 2px;
}
.tabular-nums {
  font-variant-numeric: tabular-nums;
}
</style>
