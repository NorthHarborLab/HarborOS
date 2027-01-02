<script setup lang="ts">
import { AppLoadingState, EmptyState, type AppFeedbackController } from "@mistyberry/desktop-sdk";
import { Download, RefreshCw } from "lucide-vue-next";
import { onBeforeUnmount, watch } from "vue";
import { errorMessage } from "../api";
import { type MediaContentLoader, useMediaContent } from "../definitions/mediaContent";
import { t } from "../i18n";

const props = defineProps<{
  feedback: AppFeedbackController;
  loadContent: MediaContentLoader;
  outputIndex: number;
  taskId: string;
}>();

const content = useMediaContent(props.loadContent, errorMessage, (reason) => {
  void props.feedback.notifyError(reason, t("media.loadVideoFailedTitle"));
});

watch(
  () => [props.taskId, props.outputIndex] as const,
  ([taskId, outputIndex]) => void content.load(taskId, outputIndex),
  { immediate: true },
);

function handleVideoError(): void {
  const message = t("media.videoPlaybackError");
  content.reportDisplayError(message);
  void props.feedback.tip.error(message);
}

onBeforeUnmount(content.dispose);
</script>

<template>
  <div class="media-video-output" data-testid="media-video-output">
    <AppLoadingState
      v-if="content.loading.value"
      data-testid="media-video-loading"
      size="sm"
      :min-height="180"
      :text="t('media.loadingVideo')"
    />
    <EmptyState
      v-else-if="content.error.value"
      compact
      data-testid="media-output-error"
      icon="lucide:video"
      :title="t('media.loadVideoFailedTitle')"
      :description="content.error.value"
    >
      <template #action>
        <button
          class="button secondary compact"
          type="button"
          data-testid="media-output-retry"
          @click.stop="content.load(taskId, outputIndex)"
        >
          <RefreshCw :size="14" />{{ t("media.retryLoad") }}
        </button>
      </template>
    </EmptyState>
    <template v-else-if="content.objectUrl.value">
      <video
        data-testid="media-output-video"
        :src="content.objectUrl.value"
        controls
        preload="metadata"
        @error="handleVideoError"
      ></video>
      <div class="media-video-actions">
        <button
          v-if="content.displayError.value"
          class="button secondary compact"
          type="button"
          data-testid="media-output-retry"
          @click.stop="content.load(taskId, outputIndex)"
        >
          <RefreshCw :size="14" />{{ t("media.retryLoad") }}
        </button>
        <a
          class="button secondary compact"
          data-testid="media-output-download"
          :href="content.objectUrl.value"
          :download="content.fileName.value || 'ai-video.mp4'"
          @click.stop
        >
          <Download :size="14" />{{ t("media.downloadVideo") }}
        </a>
      </div>
    </template>
  </div>
</template>
