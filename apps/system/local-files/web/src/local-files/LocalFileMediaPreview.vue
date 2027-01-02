<script setup lang="ts">
import { EmptyState, useAppFeedback } from "@mistyberry/desktop-sdk";
import {
  FileAudio,
  FileVideo2,
  Grid2x2,
  Maximize2,
  RefreshCw,
  RotateCcw,
  ZoomIn,
  ZoomOut,
} from "lucide-vue-next";
import { computed, onBeforeUnmount, ref, watch } from "vue";
import { operationMessage } from "../operationMessages";
import { formatBytes } from "./format";
import {
  clampImageZoom,
  describeMediaPlaybackError,
  formatImageResolution,
  formatMediaDuration,
  IMAGE_ZOOM_MAX,
  IMAGE_ZOOM_MIN,
  stepImageZoom,
  type MediaPreviewKind,
} from "./mediaPreview";

const props = defineProps<{
  active: boolean;
  mediaKind: MediaPreviewKind;
  src: string;
  name: string;
  formatLabel: string;
  contentType?: string;
  sizeBytes: number;
}>();

const emit = defineEmits<{
  reload: [];
}>();

const feedback = useAppFeedback();
const fitMode = ref<"contain" | "manual">("contain");
const zoomPercent = ref(100);
const checkerboard = ref(true);
const mediaError = ref("");
const naturalWidth = ref(0);
const naturalHeight = ref(0);
const durationSeconds = ref<number | null>(null);

const audioRef = ref<HTMLAudioElement>();
const videoRef = ref<HTMLVideoElement>();

const resolutionText = computed(() =>
  formatImageResolution(naturalWidth.value, naturalHeight.value),
);
const durationText = computed(() => formatMediaDuration(durationSeconds.value));

function releaseMediaElement(el: HTMLMediaElement | undefined): void {
  if (!el) return;
  try {
    el.pause();
    el.removeAttribute("src");
    el.load();
  } catch {
    // Safe teardown
  }
}

function stopAndReleaseMedia(): void {
  releaseMediaElement(audioRef.value);
  releaseMediaElement(videoRef.value);
}

function resetPresentationState(): void {
  mediaError.value = "";
  naturalWidth.value = 0;
  naturalHeight.value = 0;
  durationSeconds.value = null;
  fitMode.value = "contain";
  zoomPercent.value = 100;
}

watch(
  () => props.active,
  (isActive) => {
    if (!isActive) {
      stopAndReleaseMedia();
    }
  },
);

watch(
  () => [props.src, props.mediaKind] as const,
  () => {
    resetPresentationState();
  },
);

onBeforeUnmount(() => {
  stopAndReleaseMedia();
});

function zoomIn(): void {
  fitMode.value = "manual";
  zoomPercent.value = stepImageZoom(zoomPercent.value, "in");
}

function zoomOut(): void {
  fitMode.value = "manual";
  zoomPercent.value = stepImageZoom(zoomPercent.value, "out");
}

function setActualSize(): void {
  fitMode.value = "manual";
  zoomPercent.value = clampImageZoom(100);
}

function resetZoom(): void {
  fitMode.value = "contain";
  zoomPercent.value = 100;
}

function onImageLoad(event: Event): void {
  const img = event.target as HTMLImageElement | null;
  if (!img) return;
  mediaError.value = "";
  naturalWidth.value = img.naturalWidth || 0;
  naturalHeight.value = img.naturalHeight || 0;
}

function onImageError(): void {
  mediaError.value = describeMediaPlaybackError("image");
  void feedback.tip.error(mediaError.value);
}

function onAudioMetadata(event: Event): void {
  const audio = event.target as HTMLAudioElement | null;
  if (!audio) return;
  mediaError.value = "";
  durationSeconds.value = Number.isFinite(audio.duration) ? audio.duration : null;
}

function onVideoMetadata(event: Event): void {
  const video = event.target as HTMLVideoElement | null;
  if (!video) return;
  mediaError.value = "";
  naturalWidth.value = video.videoWidth || 0;
  naturalHeight.value = video.videoHeight || 0;
  durationSeconds.value = Number.isFinite(video.duration) ? video.duration : null;
}

function onHtmlMediaError(event: Event): void {
  const el = event.target as HTMLMediaElement | null;
  const code = el?.error?.code;
  mediaError.value = describeMediaPlaybackError(props.mediaKind, code);
  void feedback.tip.error(mediaError.value);
}
</script>

<template>
  <div class="lf-media-preview" :data-media-kind="mediaKind" data-testid="local-file-media-preview">
    <!-- IMAGE PREVIEW -->
    <template v-if="mediaKind === 'image'">
      <div class="lf-media-toolbar">
        <div class="lf-inline-row">
          <button
            type="button"
            class="lf-btn"
            :class="{ active: fitMode === 'contain' }"
            data-testid="local-file-image-fit"
            @click="resetZoom"
          >
            <Maximize2 :size="14" />
            <span>自适应</span>
          </button>

          <button
            type="button"
            class="lf-btn"
            :disabled="fitMode === 'manual' && zoomPercent <= IMAGE_ZOOM_MIN"
            aria-label="缩小"
            data-testid="local-file-image-zoom-out"
            @click="zoomOut"
          >
            <ZoomOut :size="14" />
          </button>

          <span class="lf-meta-pill num" data-testid="local-file-image-zoom-label">
            {{ fitMode === "contain" ? "自适应" : `${zoomPercent}%` }}
          </span>

          <button
            type="button"
            class="lf-btn"
            :disabled="fitMode === 'manual' && zoomPercent >= IMAGE_ZOOM_MAX"
            aria-label="放大"
            data-testid="local-file-image-zoom-in"
            @click="zoomIn"
          >
            <ZoomIn :size="14" />
          </button>

          <button
            type="button"
            class="lf-btn lf-num"
            :class="{ active: fitMode === 'manual' && zoomPercent === 100 }"
            data-testid="local-file-image-actual"
            @click="setActualSize"
          >
            1:1
          </button>

          <button
            type="button"
            class="lf-btn"
            aria-description="重置缩放"
            data-testid="local-file-image-reset"
            @click="resetZoom"
          >
            <RotateCcw :size="14" />
            <span>重置</span>
          </button>
        </div>

        <span class="lf-preview-spacer" />

        <div class="lf-inline-row">
          <span v-if="resolutionText" class="lf-meta-pill num" data-testid="local-file-image-res">
            {{ resolutionText }}
          </span>
          <span class="lf-meta-pill num">{{ formatBytes(sizeBytes) }}</span>
          <button
            type="button"
            class="lf-btn"
            :class="{ active: checkerboard }"
            data-testid="local-file-image-checkerboard"
            @click="checkerboard = !checkerboard"
          >
            <Grid2x2 :size="14" />
            <span>透明棋盘格</span>
          </button>
        </div>
      </div>

      <div
        class="lf-image-viewport"
        :class="{ checkerboard, 'manual-zoom': fitMode === 'manual' }"
        data-testid="local-file-image-viewport"
      >
        <EmptyState
          v-if="mediaError"
          icon="lucide:image-off"
          :title="operationMessage('mediaPreviewFailedTitle')"
          :description="mediaError"
        >
          <template #action>
            <button type="button" class="lf-btn primary" @click="emit('reload')">
              <RefreshCw :size="14" />
              <span>{{ operationMessage("reloadImage") }}</span>
            </button>
          </template>
        </EmptyState>

        <img
          v-else-if="src"
          :src="src"
          :alt="name"
          class="lf-preview-image"
          :class="{ contain: fitMode === 'contain' }"
          :style="
            fitMode === 'manual'
              ? {
                  width:
                    naturalWidth > 0
                      ? `${Math.round((naturalWidth * zoomPercent) / 100)}px`
                      : `${zoomPercent}%`,
                  maxWidth: 'none',
                  maxHeight: 'none',
                }
              : undefined
          "
          data-testid="local-file-image-element"
          @load="onImageLoad"
          @error="onImageError"
        />
      </div>
    </template>

    <!-- AUDIO PREVIEW -->
    <template v-else-if="mediaKind === 'audio'">
      <div class="lf-audio-stage">
        <div class="lf-audio-card">
          <div class="lf-audio-emblem">
            <FileAudio :size="32" />
          </div>

          <div class="lf-audio-meta">
            <h3 class="lf-audio-title">{{ name }}</h3>
            <div class="lf-audio-pills">
              <span class="lf-meta-pill">{{ formatLabel }}</span>
              <span v-if="contentType" class="lf-meta-pill mono">{{ contentType }}</span>
              <span class="lf-meta-pill num">{{ formatBytes(sizeBytes) }}</span>
              <span v-if="durationSeconds !== null" class="lf-meta-pill num">
                时长 {{ durationText }}
              </span>
            </div>
          </div>

          <audio
            v-if="active && src && !mediaError"
            ref="audioRef"
            :src="src"
            controls
            preload="metadata"
            class="lf-audio-player"
            data-testid="local-file-audio-element"
            @loadedmetadata="onAudioMetadata"
            @error="onHtmlMediaError"
          />

          <EmptyState
            v-if="mediaError"
            compact
            icon="lucide:file-audio"
            :title="operationMessage('mediaPreviewFailedTitle')"
            :description="mediaError"
          >
            <template #action>
              <button type="button" class="lf-btn" @click="emit('reload')">
                <RefreshCw :size="14" />
                <span>{{ operationMessage("retryMedia") }}</span>
              </button>
            </template>
          </EmptyState>
        </div>
      </div>
    </template>

    <!-- VIDEO PREVIEW -->
    <template v-else>
      <div class="lf-media-toolbar">
        <div class="lf-inline-row">
          <FileVideo2 :size="16" class="lf-muted" />
          <span class="lf-meta-pill">{{ formatLabel }}</span>
          <span v-if="contentType" class="lf-meta-pill mono">{{ contentType }}</span>
          <span v-if="resolutionText" class="lf-meta-pill num">{{ resolutionText }}</span>
          <span v-if="durationSeconds !== null" class="lf-meta-pill num">
            时长 {{ durationText }}
          </span>
          <span class="lf-meta-pill num">{{ formatBytes(sizeBytes) }}</span>
        </div>
        <span class="lf-preview-spacer" />
        <span class="lf-meta-pill info">HTTP Range 流式拖动</span>
      </div>

      <div class="lf-video-stage">
        <EmptyState
          v-if="mediaError"
          icon="lucide:video-off"
          :title="operationMessage('mediaPreviewFailedTitle')"
          :description="mediaError"
        >
          <template #action>
            <button type="button" class="lf-btn primary" @click="emit('reload')">
              <RefreshCw :size="14" />
              <span>{{ operationMessage("reconnectVideo") }}</span>
            </button>
          </template>
        </EmptyState>

        <video
          v-else-if="active && src"
          ref="videoRef"
          :src="src"
          controls
          playsinline
          preload="metadata"
          class="lf-video-player"
          data-testid="local-file-video-element"
          @loadedmetadata="onVideoMetadata"
          @error="onHtmlMediaError"
        />
      </div>
    </template>
  </div>
</template>
