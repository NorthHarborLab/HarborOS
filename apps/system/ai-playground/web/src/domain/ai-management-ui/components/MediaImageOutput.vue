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
  <div class="media-image-output" data-testid="media-image-output">
    <div v-if="content.loading.value" class="media-video-state" data-testid="media-image-loading">
      <LoaderCircle :size="18" class="spinning" />
      <span>正在安全加载图片…</span>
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
      <img
        data-testid="media-output-image"
        :src="content.objectUrl.value"
        alt="AI 生成图片"
        @error="content.reportDisplayError('图片无法预览，可下载后查看或重试加载')"
      />
      <div class="media-video-actions">
        <span v-if="content.displayError.value" role="alert">
          {{ content.displayError.value }}
        </span>
        <button
          v-if="content.displayError.value"
          class="button secondary compact"
          type="button"
          data-testid="media-output-retry"
          @click.stop="content.load(taskId, outputIndex)"
        >
          <RefreshCw :size="14" />重试加载
        </button>
        <a
          class="button secondary compact"
          data-testid="media-output-download"
          :href="content.objectUrl.value"
          :download="content.fileName.value || 'ai-image.png'"
          @click.stop
        >
          <Download :size="14" />下载图片
        </a>
      </div>
    </template>
  </div>
</template>
