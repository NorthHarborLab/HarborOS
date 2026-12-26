<script setup lang="ts">
import { CircleAlert, Download, LoaderCircle, RefreshCw } from "lucide-vue-next";
import { onBeforeUnmount, watch } from "vue";
import { errorMessage } from "../api";
import { type MediaContentLoader, useMediaContent } from "../definitions/mediaContent";

const props = defineProps<{
  loadContent: MediaContentLoader;
  outputIndex: number;
  taskId: string;
}>();

const content = useMediaContent(props.loadContent, errorMessage);

watch(
  () => [props.taskId, props.outputIndex] as const,
  ([taskId, outputIndex]) => void content.load(taskId, outputIndex),
  { immediate: true },
);

onBeforeUnmount(content.dispose);
</script>

<template>
  <div class="media-video-output" data-testid="media-video-output">
    <div v-if="content.loading.value" class="media-video-state" data-testid="media-video-loading">
      <LoaderCircle :size="18" class="spinning" />
      <span>正在安全加载视频…</span>
    </div>
    <div
      v-else-if="content.error.value"
      class="media-video-state error"
      data-testid="media-output-error"
      role="alert"
    >
      <CircleAlert :size="18" />
      <span>{{ content.error.value }}</span>
      <button
        class="button secondary compact"
        type="button"
        data-testid="media-output-retry"
        @click.stop="content.load(taskId, outputIndex)"
      >
        <RefreshCw :size="14" />重试加载
      </button>
    </div>
    <template v-else-if="content.objectUrl.value">
      <video
        data-testid="media-output-video"
        :src="content.objectUrl.value"
        controls
        preload="metadata"
        @error="content.reportDisplayError('视频无法播放，可下载后查看或重试加载')"
      ></video>
      <div class="media-video-actions">
        <span v-if="content.displayError.value" role="alert">
          {{ content.displayError.value }}
        </span>
        <a
          class="button secondary compact"
          data-testid="media-output-download"
          :href="content.objectUrl.value"
          :download="content.fileName.value || 'ai-video.mp4'"
          @click.stop
        >
          <Download :size="14" />下载视频
        </a>
      </div>
    </template>
  </div>
</template>
