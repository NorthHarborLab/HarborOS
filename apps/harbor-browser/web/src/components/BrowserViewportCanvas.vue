<script setup lang="ts">
import {
  AppIcon,
  type DesktopWindowDrag,
  AppLoadingOverlay,
  useAppLoading,
  useDesktopFormatters,
} from "@mistyberry/desktop-sdk";
import { computed, onBeforeUnmount, onMounted, ref, shallowRef, watch } from "vue";
import { createDesktopInput } from "../desktopInput";
import type { StreamSample } from "../streamMetrics";
import { t } from "../i18n";
import type { BrowserSession, DesktopWindowAction, MindCursorOverlayState } from "../types";
import {
  createViewportSessionController,
  type FallbackImageLike,
  type ImageBitmapCloseable,
  type WebSocketLike,
} from "../viewportController";
import { mapRemotePointToCanvasOverlay } from "../viewportProtocol";

const props = defineProps<{
  session: BrowserSession;
  maximized?: boolean;
  inactive?: boolean;
  trackDrag?: (point: DesktopWindowDrag) => void;
  showPerformance?: boolean;
  createStreamTicket: (sessionId: string) => Promise<{ wsUrl: string; directUrl: string }>;
  webSocketFactory?: (url: string) => WebSocketLike;
}>();

const emit = defineEmits<{
  "move-window": [dx: number, dy: number];
  "bookmark-page": [];
  history: [direction: "back" | "forward"];
  "desktop-window": [action: DesktopWindowAction];
  disconnected: [id: string];
  "session-updated": [session: BrowserSession];
  "stream-error": [payload: { code: string; message: string }];
  "auto-takeover": [];
  "audio-change": [on: boolean];
}>();

const sample = shallowRef<StreamSample>();
const format = useDesktopFormatters();
const metric = (value?: number) =>
  value == null ? "—" : format.formatNumber(value, { maximumFractionDigits: 2 });
let sampleFrame = 0;
let stripePaint = 0;
let sampledAt = 0;
function measure(now: number) {
  if (now - sampledAt >= 1000) {
    sampledAt = now;
    void controller.sampleMetrics().then((value) => {
      if (props.showPerformance && value) sample.value = value;
    });
  }
  sampleFrame = requestAnimationFrame(measure);
}

const stageRef = ref<HTMLElement>();
const videoRef = ref<HTMLVideoElement>();
const canvasRef = ref<HTMLCanvasElement>();
const imeInputRef = ref<HTMLTextAreaElement>();

const streamLoading = useAppLoading({ delayMs: 100 });
let pendingOpen: { sessionId: string; text: string } | undefined;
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
      controller.painted();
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
    onAudioChange: (on, failed) => {
      emit("audio-change", on);
      if (failed)
        emit("stream-error", { code: "audio_unavailable", message: t("audioUnavailable") });
    },
    onDesktopGesture: (message) => void desktopInput.acknowledge(message),
    onConnectionStateChange: (nextState) => {
      if (nextState !== "connected") desktopInput.reset();
      if (nextState === "disconnected") pendingOpen = undefined;
      if (nextState === "disconnected" && props.session.engine === "selkies")
        emit("disconnected", props.session.id);
      connectionState.value = nextState;
      cancelAnimationFrame(sampleFrame);
      if (nextState === "connected") {
        const pending = pendingOpen;
        pendingOpen = undefined;
        if (
          pending &&
          pending.sessionId === props.session.id &&
          !props.inactive &&
          props.session.mode === "personal"
        )
          controller.send({ type: "desktop-open", text: pending.text });
        sampledAt = performance.now();
        sampleFrame = requestAnimationFrame(measure);
      } else {
        sample.value = undefined;
      }
    },
    onLoadingStart: () => streamLoading.start(t("loadingViewport")),
    onLoadingReset: () => streamLoading.reset(),
    onDesktopWindow: (action) => emit("desktop-window", action),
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
      if (!stripePaint) {
        stripePaint = requestAnimationFrame(() => {
          stripePaint = 0;
          controller.painted();
        });
      }
    },
    onFrameCleared: () => {
      if (pendingDraw !== null) {
        cancelAnimationFrame(pendingDraw);
        pendingDraw = null;
      }
      cancelAnimationFrame(stripePaint);
      stripePaint = 0;
      activeDrawableSource = null;
      hasRenderedFrame.value = false;
      clearCanvasSurface();
    },
  },
});

const desktopInput = createDesktopInput({
  controller,
  enabled: () => props.session.engine === "selkies" && !props.inactive,
  native: () => props.session.engine === "native" && !props.inactive,
  input: () => imeInputRef.value,
  move: (x, y) => emit("move-window", x, y),
  track: (point) => {
    if (!props.trackDrag) return false;
    props.trackDrag(point);
    return true;
  },
  personal: () => props.session.mode === "personal",
  warn: (message) => emit("stream-error", { code: "clipboard", message }),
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

function suppressSideButton(event: MouseEvent) {
  if (event.button === 3 || event.button === 4) {
    event.preventDefault();
    event.stopPropagation();
    return true;
  }
  return false;
}
function handlePointerDown(event: PointerEvent): void {
  if (suppressSideButton(event)) {
    if (
      props.inactive ||
      capturedPointer ||
      !event.isPrimary ||
      connectionState.value !== "connected"
    )
      return;
    const direction = event.button === 3 ? "back" : "forward";
    if (props.session.engine === "selkies")
      controller.send({ type: "desktop-history", text: direction });
    else emit("history", direction);
    return;
  }
  if (event.isPrimary && capturedPointer?.id === event.pointerId) handlePointerUp(event);
  if (!event.isPrimary || capturedPointer) {
    return;
  }
  desktopInput.cancelDrag();
  const local = controller.handlePointerDown(event, () => desktopInput.start(event));
  if (local) {
    if (event.pointerType !== "mouse") event.preventDefault();
    capturedPointer = { id: event.pointerId, button: event.button };
    stageRef.value?.setPointerCapture(event.pointerId);
    focusImeTextarea(local.localX, local.localY);
  }
}

function handlePointerUp(event: PointerEvent): void {
  if (suppressSideButton(event)) return;
  if (capturedPointer?.id !== event.pointerId) {
    return;
  }
  const button = capturedPointer.button;
  capturedPointer = null;
  if (!desktopInput.pointer(event, true)) controller.handlePointerUp(event, button);
}

function handlePointerMove(event: PointerEvent): void {
  // Recover a release lost outside a cross-origin iframe before forwarding hover events.
  if (capturedPointer?.id === event.pointerId && !event.buttons) handlePointerUp(event);
  if (event.isPrimary && !desktopInput.pointer(event)) {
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
  if (
    props.session.engine !== "selkies" &&
    (event.ctrlKey || event.metaKey) &&
    !event.altKey &&
    !event.shiftKey &&
    event.key.toLowerCase() === "d"
  ) {
    event.preventDefault();
    if (!event.repeat && !props.inactive && event.isTrusted) emit("bookmark-page");
    return;
  }
  desktopInput.keyDown(event);
}

function handleKeyUp(event: KeyboardEvent): void {
  if (imeInputRef.value && !controller.isComposing()) {
    imeInputRef.value.value = "";
  }
  desktopInput.keyUp(event);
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
  () => props.showPerformance,
  () => {
    sample.value = undefined;
  },
);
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
watch(
  [
    connectionState,
    () => props.maximized,
    () => props.session.viewportWidth,
    () => props.session.viewportHeight,
  ],
  () => {
    if (connectionState.value === "connected" && props.session.engine === "selkies")
      controller.send({ type: "desktop-window", text: props.maximized ? "maximized" : "normal" });
  },
);

watch(
  () => props.inactive,
  (inactive) => {
    if (inactive) {
      pendingOpen = undefined;
      desktopInput.blur();
      desktopInput.reset();
    }
  },
);

onMounted(() => {
  window.addEventListener("blur", desktopInput.blur);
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
  desktopInput.cancelDrag();
  window.removeEventListener("blur", desktopInput.blur);
  resizeObserver?.disconnect();
  resizeObserver = null;
  cancelAnimationFrame(sampleFrame);
  controller.dispose();
});

defineExpose({
  toggleAudio: controller.toggleAudio,
  readAddress: desktopInput.readAddress,
  openAddress: (text: string) => {
    if (props.session.mode !== "personal" || props.inactive) return false;
    if (connectionState.value === "connecting") {
      pendingOpen = { sessionId: props.session.id, text };
      return true;
    }
    return controller.send({ type: "desktop-open", text });
  },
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
    @mouseup="suppressSideButton"
    @auxclick="suppressSideButton"
    @mousedown.prevent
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

    <aside
      v-if="showPerformance && connectionState === 'connected'"
      class="stream-metrics"
      @pointerdown.stop
      @pointerup.stop
      @pointermove.stop
      @mousedown.stop
      @mouseup.stop
      @wheel.stop
      @keydown.stop
      @keyup.stop
      :aria-label="t('performance')"
    >
      <div>
        <strong>{{ sample?.path ?? t("streamWaiting") }}</strong
        ><b>{{ metric(sample?.fps) }} FPS</b>
      </div>
      <dl>
        <dt>{{ t("streamView") }}</dt>
        <dd>
          {{ sample?.width ?? session.viewportWidth }} ×
          {{ sample?.height ?? session.viewportHeight }}
        </dd>
        <dt>{{ t("streamRate") }}</dt>
        <dd>{{ metric(sample?.mbps) }} Mbps</dd>
        <dt>{{ t("streamDecode") }}</dt>
        <dd>{{ sample?.decodeMs == null ? "—" : metric(sample.decodeMs) + " ms" }}</dd>
        <dt>{{ t("streamDelay") }}</dt>
        <dd>{{ sample?.rttMs == null ? "—" : metric(sample.rttMs) + " ms" }}</dd>
        <dt>
          {{
            t(
              session.engine === "selkies" && sample?.path === "JPEG"
                ? "stripeDrops"
                : "streamDrops",
            )
          }}
        </dt>
        <dd>{{ metric(sample?.dropped) }}</dd>
      </dl>
      <slot />
    </aside>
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
      @blur="desktopInput.blur"
      @paste="desktopInput.onPaste"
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
