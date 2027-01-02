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
  void props.feedback.notifyError(reason, t("media.loadImageFailedTitle"));
});

watch(
  () => [props.taskId, props.outputIndex] as const,
  ([taskId, outputIndex]) => void content.load(taskId, outputIndex),
  { immediate: true },
);

function handleImageError(): void {
  const message = t("media.imagePreviewError");
  content.reportDisplayError(message);
  void props.feedback.tip.error(message);
}

onBeforeUnmount(content.dispose);
</script>

<template>
  <div class="media-image-output" data-testid="media-image-output">
    <AppLoadingState
      v-if="content.loading.value"
      data-testid="media-image-loading"
      size="sm"
      :min-height="180"
      :text="t('media.loadingImage')"
    />
    <EmptyState
      v-else-if="content.error.value"
      compact
      data-testid="media-output-error"
      icon="lucide:image"
      :title="t('media.loadImageFailedTitle')"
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
      <img
        data-testid="media-output-image"
        :src="content.objectUrl.value"
        :alt="t('media.generatedImageAlt')"
        @error="handleImageError"
      />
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
          :download="content.fileName.value || 'ai-image.png'"
          @click.stop
        >
          <Download :size="14" />{{ t("media.downloadImage") }}
        </a>
      </div>
    </template>
  </div>
</template>
