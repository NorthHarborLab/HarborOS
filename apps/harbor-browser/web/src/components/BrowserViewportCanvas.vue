<script setup lang="ts">
import { AppIcon, AppLoadingOverlay, useAppLoading } from "@harbor/desktop-sdk";
import { computed, onBeforeUnmount, onMounted, ref, shallowRef, watch } from "vue";
import { t } from "../i18n";
import type { BrowserSession, MindCursorOverlayState } from "../types";
import {
  createViewportSessionController,
  type FallbackImageLike,
  type ImageBitmapCloseable,
  type WebSocketLike,
} from "../viewportController";
import { mapRemotePointToCanvasOverlay } from "../viewportProtocol";

const props = defineProps<{
  session: BrowserSession;
  createStreamTicket: (sessionId: string) => Promise<{ wsUrl: string; directUrl: string }>;
  webSocketFactory?: (url: string) => WebSocketLike;
}>();

const emit = defineEmits<{
  "session-updated": [session: BrowserSession];
  "stream-error": [payload: { code: string; message: string }];
  "auto-takeover": [];
}>();

const stageRef = ref<HTMLElement>();
const videoRef = ref<HTMLVideoElement>();
const canvasRef = ref<HTMLCanvasElement>();
const imeInputRef = ref<HTMLTextAreaElement>();

const streamLoading = useAppLoading({ delayMs: 100 });
const connectionState = ref<"connecting" | "connected" | "disconnected">("connecting");
const hasRenderedFrame = ref(false);
const containerSize = ref({
  width: props.session.viewportWidth,
  height: props.session.viewportHeight,
});
const imeAnchor = ref({ x: 24, y: 24 });
const mindCursor = shallowRef<MindCursorOverlayState | null>(null);

let capturedPointer: { id: number; button: number } | null = null;
let pendingDraw: number | null = null;
let activeDrawableSource: ImageBitmap | HTMLImageElement | null = null;
let resizeObserver: ResizeObserver | null = null;

const showMindCursor = computed(() => {
  const cursor = mindCursor.value;
  if (!cursor || !cursor.active || props.session.takeoverActive) {
    return false;
  }
  return true;
});

const mindCursorStyle = computed(() => {
  const cursor = mindCursor.value;
  if (!cursor) {
    return {};
  }
  const pos = mapRemotePointToCanvasOverlay(
    cursor.x,
    cursor.y,
    containerSize.value.width,
    containerSize.value.height,
    props.session.viewportWidth,
    props.session.viewportHeight,
  );
  return {
    transform: `translate3d(${pos.leftPx}px, ${pos.topPx}px, 0)`,
  };
});

const imeInputStyle = computed(() => ({
  transform: `translate3d(${imeAnchor.value.x}px, ${imeAnchor.value.y}px, 0)`,
}));

function clearCanvasSurface(): void {
  const canvas = canvasRef.value;
  if (!canvas) {
    return;
  }
  const ctx = canvas.getContext("2d");
  if (ctx) {
    ctx.clearRect(0, 0, canvas.width, canvas.height);
  }
}

function scheduleDraw(): void {
  if (pendingDraw !== null) {
    return;
  }
  pendingDraw = requestAnimationFrame(() => {
    pendingDraw = null;
    const canvas = canvasRef.value;
    if (!canvas || !activeDrawableSource) {
      return;
    }
    // Let CSS contain the remote viewport. Window size and DPR never increase the backing store.
    const ctx = canvas.getContext("2d");
    if (ctx) {
      ctx.drawImage(activeDrawableSource, 0, 0, canvas.width, canvas.height);
      hasRenderedFrame.value = true;
    }
  });
}

const controller = createViewportSessionController({
  createStreamTicket: (sid) => props.createStreamTicket(sid),
  getSession: () => props.session,
  getVideoElement: () => videoRef.value,
  getStageBounds: () => stageRef.value?.getBoundingClientRect() ?? null,
  webSocketFactory: props.webSocketFactory,
  callbacks: {
    onConnectionStateChange: (nextState) => {
      connectionState.value = nextState;
    },
    onLoadingStart: () => streamLoading.start(t("loadingViewport")),
    onLoadingReset: () => streamLoading.reset(),
    onSessionUpdated: (updated) => emit("session-updated", updated),
    onMindCursorChange: (cursor) => {
      mindCursor.value = cursor;
    },
    onStreamError: (err) => emit("stream-error", err),
    onAutoTakeover: () => emit("auto-takeover"),
    onFrameReady: (source: ImageBitmapCloseable | FallbackImageLike) => {
      activeDrawableSource = source as unknown as ImageBitmap | HTMLImageElement;
      scheduleDraw();
    },
    onDesktopVideo: (frame) => {
      const canvas = canvasRef.value;
      if (!canvas) return;
      canvas.getContext("2d")?.drawImage(frame, 0, 0, canvas.width, canvas.height);
      hasRenderedFrame.value = true;
    },
    onStripe: (image, y) => {
      const ctx = canvasRef.value?.getContext("2d");
      if (!ctx) return;
      ctx.drawImage(image as unknown as ImageBitmap | HTMLImageElement, 0, y);
      hasRenderedFrame.value = true;
    },
    onFrameCleared: () => {
      if (pendingDraw !== null) {
        cancelAnimationFrame(pendingDraw);
        pendingDraw = null;
      }
      activeDrawableSource = null;
      hasRenderedFrame.value = false;
      clearCanvasSurface();
    },
  },
});

function focusImeTextarea(localX?: number, localY?: number): void {
  if (typeof localX === "number" && typeof localY === "number") {
    imeAnchor.value = {
      x: Math.max(4, Math.round(localX)),
      y: Math.max(4, Math.round(localY)),
    };
  }
  imeInputRef.value?.focus({ preventScroll: true });
}

function handlePointerDown(event: PointerEvent): void {
  if (!event.isPrimary || capturedPointer) {
    return;
  }
  const local = controller.handlePointerDown(event);
  if (local) {
    // Prevent the subsequent native mousedown from blurring the IME target.
    event.preventDefault();
    capturedPointer = { id: event.pointerId, button: event.button };
    stageRef.value?.setPointerCapture(event.pointerId);
    focusImeTextarea(local.localX, local.localY);
  }
}

function handlePointerUp(event: PointerEvent): void {
  if (capturedPointer?.id !== event.pointerId) {
    return;
  }
  const button = capturedPointer.button;
  capturedPointer = null;
  controller.handlePointerUp(event, button);
}

function handlePointerMove(event: PointerEvent): void {
  if (event.isPrimary) {
    controller.handlePointerMove(event);
  }
}

function handleWheel(event: WheelEvent): void {
  controller.handleWheel(event);
}

function handleCompositionStart(): void {
  controller.handleCompositionStart();
}

function handleCompositionEnd(event: CompositionEvent): void {
  const committed = event.data || imeInputRef.value?.value || "";
  if (imeInputRef.value) {
    imeInputRef.value.value = "";
  }
  controller.handleCompositionEnd(committed);
}

function handleKeyDown(event: KeyboardEvent): void {
  controller.handleKeyDown(event);
}

function handleKeyUp(event: KeyboardEvent): void {
  if (imeInputRef.value && !controller.isComposing()) {
    imeInputRef.value.value = "";
  }
  controller.handleKeyUp(event);
}

function handleTextareaInput(): void {
  if (controller.isComposing() || !imeInputRef.value) {
    return;
  }
  const pendingValue = imeInputRef.value.value;
  imeInputRef.value.value = "";
  controller.handleFallbackInput(pendingValue);
}

function reconnect(): void {
  void controller.connect(props.session.id);
}

watch(
  () => props.session.id,
  (nextId) => {
    capturedPointer = null;
    imeInputRef.value?.blur();
    void controller.connect(nextId);
  },
  { immediate: true },
);

watch([() => props.session.viewportWidth, () => props.session.viewportHeight], scheduleDraw);

onMounted(() => {
  const stage = stageRef.value;
  if (stage) {
    const rect = stage.getBoundingClientRect();
    if (rect.width > 0 && rect.height > 0) {
      containerSize.value = { width: Math.round(rect.width), height: Math.round(rect.height) };
    }
    if (typeof ResizeObserver !== "undefined") {
      resizeObserver = new ResizeObserver((entries) => {
        const entry = entries[0];
        if (!entry) {
          return;
        }
        const width = Math.round(entry.contentRect.width);
        const height = Math.round(entry.contentRect.height);
        controller.resizeViewport(width, height);
        if (width > 0 && height > 0) {
          containerSize.value = { width, height };
        }
      });
      resizeObserver.observe(stage);
    }
  }
});

onBeforeUnmount(() => {
  resizeObserver?.disconnect();
  resizeObserver = null;
  controller.dispose();
});

defineExpose({
  reconnect,
  focusImeTextarea,
});
</script>

<template>
  <div
    ref="stageRef"
    class="viewport-stage"
    :class="{ 'is-privacy-curtain': session.takeoverActive }"
    @pointerdown="handlePointerDown"
    @pointerup="handlePointerUp"
    @pointercancel="handlePointerUp"
    @lostpointercapture="handlePointerUp"
    @pointermove="handlePointerMove"
    @wheel="handleWheel"
    @contextmenu.prevent
  >
    <canvas
      ref="canvasRef"
      class="viewport-canvas"
      :width="session.viewportWidth"
      :height="session.viewportHeight"
      role="img"
      :aria-label="t('viewportCanvasAria')"
    />

    <video
      ref="videoRef"
      class="viewport-video"
      muted
      playsinline
      disablepictureinpicture
      aria-hidden="true"
    />

    <textarea
      ref="imeInputRef"
      class="viewport-ime-input"
      :style="imeInputStyle"
      :aria-label="t('viewportImeAria')"
      autocapitalize="off"
      autocomplete="off"
      autocorrect="off"
      spellcheck="false"
      rows="1"
      @compositionstart="handleCompositionStart"
      @compositionend="handleCompositionEnd"
      @keydown="handleKeyDown"
      @keyup="handleKeyUp"
      @input="handleTextareaInput"
    />

    <div
      v-if="session.takeoverActive"
      class="privacy-curtain-badge"
      role="status"
      aria-live="polite"
    >
      <AppIcon name="lucide:shield-check" :size="14" />
      <span>{{ t("privacyCurtainOverlayBadge") }}</span>
    </div>

    <div
      v-if="showMindCursor && mindCursor"
      class="mind-cursor-overlay"
      :style="mindCursorStyle"
      aria-hidden="true"
    >
      <span class="mind-cursor-dot" />
      <span class="mind-cursor-pill">
        <AppIcon name="lucide:bot" :size="14" />
        <span>{{ mindCursor.label || session.mindSummary || t("mindCursorFallbackLabel") }}</span>
      </span>
    </div>

    <div
      v-if="
        (!hasRenderedFrame || connectionState === 'disconnected') && !streamLoading.visible.value
      "
      class="viewport-placeholder"
      role="status"
      aria-live="polite"
    >
      <div class="viewport-placeholder__card">
        <AppIcon
          :name="connectionState === 'disconnected' ? 'lucide:wifi-off' : 'lucide:monitor'"
          :size="24"
        />
        <p class="viewport-placeholder__title">
          {{
            connectionState === "disconnected"
              ? t("viewportDisconnected")
              : t("viewportWaitingFrames")
          }}
        </p>
        <p class="viewport-placeholder__url">{{ session.currentUrl }}</p>
        <button
          v-if="connectionState === 'disconnected'"
          type="button"
          class="button secondary"
          @pointerdown.stop
          @click.stop="reconnect"
        >
          <AppIcon name="lucide:refresh-cw" :size="14" />
          <span>{{ t("viewportReconnectBtn") }}</span>
        </button>
      </div>
    </div>

    <AppLoadingOverlay :visible="streamLoading.visible.value" :text="streamLoading.text.value" />
  </div>
</template>
