<script setup lang="ts">
import { EmptyState, copyTextToClipboard, type AppFeedbackController } from "@mistyberry/desktop-sdk";
import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import {
  ArchiveRestore,
  Bot,
  Box,
  BrainCircuit,
  Clock3,
  Copy,
  Image as ImageIcon,
  Images,
  MessageSquarePlus,
  Network,
  PanelRightClose,
  PanelRightOpen,
  Send,
  Square,
  Upload,
  UserRound,
  Video,
  X,
} from "lucide-vue-next";
import { computed, nextTick, ref, watch } from "vue";
import { readUploadedImage } from "../definitions/imageUpload";
import type { MediaContentLoader } from "../definitions/mediaContent";
import { safeMediaOutputsWithIndex } from "../definitions/mediaRequest";
import {
  isEmbeddingKind,
  isMediaKind,
  isTranslationKind,
  type AiTestConfiguration,
  type AiTestDefinition,
  type AiTestTurn,
  type UploadedImage,
} from "../definitions/testTypes";
import { kindDescription, kindShortLabel, t } from "../i18n";
import MediaImageOutput from "./MediaImageOutput.vue";
import MediaVideoOutput from "./MediaVideoOutput.vue";

const props = defineProps<{
  activeModelLabel?: string;
  canRestoreMedia: boolean;
  canRun: boolean;
  canStop: boolean;
  composer: string;
  definition: AiTestDefinition;
  embeddingInputType: AiTestConfiguration["embeddingInputType"];
  feedback: AppFeedbackController;
  inspectorOpen?: boolean;
  issues: string[];
  loadMediaContent: MediaContentLoader;
  running: boolean;
  turns: AiTestTurn[];
  uploadedImage?: UploadedImage;
}>();

const emit = defineEmits<{
  attachImage: [image: UploadedImage | undefined];
  newChat: [];
  restoreMedia: [];
  run: [];
  stop: [];
  toggleInspector: [];
  updateComposer: [value: string];
}>();

const transcript = ref<HTMLElement>();
const composing = ref(false);
const copiedTaskId = ref("");
const composerUploading = ref(false);

const emptyDescription = computed(() => {
  if (isMediaKind(props.definition.id)) return t("chat.emptyMediaDesc");
  if (isEmbeddingKind(props.definition.id)) return t("chat.emptyEmbeddingDesc");
  if (isTranslationKind(props.definition.id)) return t("chat.emptyTranslationDesc");
  return t("chat.emptyChatDesc");
});

const composerPlaceholder = computed(() => {
  if (isMediaKind(props.definition.id)) {
    return props.definition.id === "3d-generation"
      ? t("chat.placeholder3d")
      : t("chat.placeholderMedia");
  }
  if (isEmbeddingKind(props.definition.id)) {
    return props.embeddingInputType === "image"
      ? t("chat.placeholderEmbeddingImage")
      : t("chat.placeholderEmbeddingText");
  }
  if (isTranslationKind(props.definition.id)) return t("chat.placeholderTranslation");
  if (props.definition.id === "vision") return t("chat.placeholderVision");
  return t("chat.placeholderChat");
});

const submitLabel = computed(() => {
  if (props.running) {
    if (isMediaKind(props.definition.id)) return t("chat.btnRunningMedia");
    if (isEmbeddingKind(props.definition.id)) return t("chat.btnRunningEmbedding");
    if (isTranslationKind(props.definition.id)) return t("chat.btnRunningTranslation");
    return t("chat.btnRunningChat");
  }
  if (isMediaKind(props.definition.id)) return t("chat.btnSubmitMedia");
  if (isEmbeddingKind(props.definition.id)) return t("chat.btnSubmitEmbedding");
  if (isTranslationKind(props.definition.id)) return t("chat.btnSubmitTranslation");
  return t("chat.btnSubmitChat");
});

const shortcutHint = computed(() => {
  if (isMediaKind(props.definition.id) || isEmbeddingKind(props.definition.id))
    return t("chat.shortcutGenerate");
  if (isTranslationKind(props.definition.id)) return t("chat.shortcutTranslate");
  return t("chat.shortcutSend");
});

watch(
  () =>
    props.turns
      .map((turn) => `${turn.result.output.length}:${turn.result.reasoning.length}`)
      .map((value, index) => `${value}:${props.turns[index]?.media?.status ?? ""}`)
      .join("|"),
  async () => {
    await nextTick();
    transcript.value?.scrollTo({ behavior: "smooth", top: transcript.value.scrollHeight });
  },
);

function onKeydown(event: KeyboardEvent): void {
  if (event.key !== "Enter" || event.shiftKey || event.isComposing || composing.value) return;
  event.preventDefault();
  if (!props.running) emit("run");
}

function phaseLabel(turn: AiTestTurn): string {
  if (isMediaKind(turn.kind)) {
    if (turn.result.status === "detached") return t("chat.phaseDetached");
    if (turn.result.status === "unknown") return t("chat.phaseUnknown");
    if (turn.media?.status === "pending") return t("chat.phaseSubmitted");
    if (turn.media?.status === "processing") return t("chat.phaseGenerating");
  }
  if (turn.result.status === "running") {
    return turn.result.phase === "thinking" ? t("chat.phaseThinking") : t("chat.phaseResponding");
  }
  if (
    turn.result.status === "failed" ||
    turn.result.status === "cancelled" ||
    turn.result.status === "detached" ||
    turn.result.status === "unknown"
  ) {
    return t("chat.phaseInterrupted");
  }
  return t("chat.phaseCompleted");
}

function phaseClass(turn: AiTestTurn): string {
  if (
    turn.result.status === "failed" ||
    turn.result.status === "cancelled" ||
    turn.result.status === "detached" ||
    turn.result.status === "unknown"
  )
    return "interrupted";
  if (turn.result.status === "running") return "running";
  return "completed";
}

function turnPromptText(turn: AiTestTurn): string {
  if (turn.prompt) return turn.prompt;
  if (turn.kind === "3d-generation") return t("chat.default3dPrompt");
  if (turn.kind === "embedding") return t("chat.defaultEmbeddingImagePrompt");
  return "";
}

function formatDuration(value?: number): string {
  if (value === undefined) return "—";
  return value < 1000 ? `${value} ms` : `${(value / 1000).toFixed(2)} s`;
}

function inputValue(event: Event): string {
  return (event.currentTarget as HTMLTextAreaElement).value;
}

function mediaOutputs(turn: AiTestTurn) {
  return safeMediaOutputsWithIndex(turn.media, turn.mediaReadableFields);
}

function mediaFieldReadable(turn: AiTestTurn, field: string): boolean {
  return Boolean(turn.mediaReadableFields?.includes(field));
}

function mediaCostText(turn: AiTestTurn): string {
  const cost = turn.media?.cost;
  if (!mediaFieldReadable(turn, "cost")) return t("chat.costNoPermission");
  if (!cost || cost.status !== "calculated" || cost.amount == null || !cost.currency)
    return t("chat.costUnknown");
  return `${cost.currency} ${cost.amount}`;
}

function mediaUsageItems(turn: AiTestTurn): Array<{ label: string; value: string }> {
  if (!mediaFieldReadable(turn, "usage") || !turn.media?.usage) return [];
  const usage = turn.media.usage;
  return [
    usage.images == null
      ? undefined
      : { label: t("chat.metaImage"), value: t("chat.imagesValue", { count: usage.images }) },
    usage.videoSeconds == null
      ? undefined
      : {
          label: t("chat.metaVideo"),
          value: t("chat.videoSecondsValue", { count: usage.videoSeconds }),
        },
    usage.outputTokens == null
      ? undefined
      : {
          label: t("chat.metaOutput"),
          value: t("chat.tokensValue", { count: usage.outputTokens }),
        },
  ].filter((item): item is { label: string; value: string } => Boolean(item));
}

function embeddingPreview(values: readonly number[]): string {
  return values.slice(0, 12).map(String).join(", ");
}

function embeddingCostText(turn: AiTestTurn): string {
  const cost = turn.embedding?.cost;
  if (!cost || cost.status !== "calculated" || cost.amount == null || !cost.currency)
    return t("chat.costUnknown");
  return `${cost.currency} ${cost.amount}`;
}

function mediaUnitLabel(value: string): string {
  if (value === "requests") return t("chat.unitRequests");
  if (value === "output_tokens") return t("chat.unitOutputTokens");
  return value;
}

async function copyTaskId(taskId: string): Promise<void> {
  if (!(await copyTextToClipboard(taskId))) {
    copiedTaskId.value = "";
    await props.feedback.tip.error(t("chat.copyTaskIdFailed"));
    return;
  }
  copiedTaskId.value = taskId;
  await props.feedback.tip.success(t("chat.taskIdCopied"));
}

function composerUploadAvailable(): boolean {
  return props.definition.id === "text" || props.definition.id === "vision";
}

async function chooseComposerImage(event: Event): Promise<void> {
  const input = event.currentTarget as HTMLInputElement;
  const file = input.files?.[0];
  input.value = "";
  if (!file) return;
  composerUploading.value = true;
  try {
    emit("attachImage", await readUploadedImage(file));
  } catch (reason) {
    await props.feedback.notifyError(reason, t("upload.readFailed"));
  } finally {
    composerUploading.value = false;
  }
}
</script>

<template>
  <section class="chat-pane" :aria-label="t('chat.ariaLabel')">
    <header class="chat-heading">
      <div class="chat-heading-title">
        <h2>{{ kindShortLabel(definition.id) }}</h2>
        <span v-if="activeModelLabel" class="active-model-pill tabular-nums">
          {{ activeModelLabel }}
        </span>
        <p>{{ kindDescription(definition.id) }}</p>
      </div>
      <div class="chat-heading-actions">
        <button
          v-if="isMediaKind(definition.id)"
          class="button secondary compact-toolbar-btn"
          type="button"
          data-testid="media-restore-open"
          :disabled="!canRestoreMedia"
          @click="emit('restoreMedia')"
        >
          <ArchiveRestore :size="14" />{{ t("chat.restoreMedia") }}
        </button>
        <button
          class="button secondary compact-toolbar-btn"
          type="button"
          data-testid="new-chat"
          :disabled="running"
          @click="emit('newChat')"
        >
          <MessageSquarePlus :size="14" />{{ t("chat.newChat") }}
        </button>
        <button
          class="icon-button inspector-toggle-btn"
          :class="{ active: inspectorOpen !== false }"
          type="button"
          data-testid="toggle-inspector"
          :aria-expanded="inspectorOpen !== false"
          :aria-label="
            inspectorOpen !== false ? t('chat.collapseInspector') : t('chat.expandInspector')
          "
          :title="inspectorOpen !== false ? t('chat.collapseInspector') : t('chat.expandInspector')"
          @click="emit('toggleInspector')"
        >
          <PanelRightClose v-if="inspectorOpen !== false" :size="16" />
          <PanelRightOpen v-else :size="16" />
        </button>
      </div>
    </header>

    <div ref="transcript" class="conversation" aria-live="polite">
      <div v-if="turns.length === 0" class="conversation-empty-wrap">
        <EmptyState
          icon="lucide:bot"
          :title="t('chat.emptyTitle')"
          :description="emptyDescription"
        />
      </div>

      <article v-for="turn in turns" :key="turn.id" class="conversation-turn">
        <div class="message-row user-message">
          <span class="message-avatar user-avatar" aria-hidden="true">
            <UserRound :size="16" />
          </span>
          <div class="message-content">
            <div class="message-byline">
              <strong>{{ t("chat.you") }}</strong>
            </div>
            <p>{{ turnPromptText(turn) }}</p>
            <div v-if="turn.imageLabel" class="message-attachment">
              <img
                v-if="turn.imagePreview"
                :src="turn.imagePreview"
                :alt="t('chat.turnImageAlt')"
              />
              <ImageIcon v-else :size="16" />
              <span>{{ turn.imageLabel }}</span>
            </div>
          </div>
        </div>

        <div class="message-row assistant-message">
          <span class="message-avatar ai-avatar" aria-hidden="true">
            <Bot :size="16" />
          </span>
          <div class="message-content">
            <div class="message-byline assistant-byline">
              <span>
                <strong>{{ turn.result.model || t("chat.autoModel") }}</strong>
                <small v-if="turn.result.provider">{{ turn.result.provider }}</small>
              </span>
              <span class="run-state" :class="phaseClass(turn)">
                <i></i>{{ phaseLabel(turn) }}
              </span>
            </div>

            <div
              v-if="isEmbeddingKind(turn.kind)"
              class="embedding-result"
              data-testid="embedding-result"
            >
              <div v-if="turn.result.status === 'running'" class="media-awaiting">
                {{ t("chat.embeddingGenerating") }}
              </div>
              <template v-else-if="turn.embedding">
                <div class="embedding-heading">
                  <Network :size="16" />
                  <strong>
                    {{ t("chat.embeddingDimensions", { dimensions: turn.embedding.dimensions }) }}
                  </strong>
                  <small>
                    {{ t("chat.embeddingGroupCount", { count: turn.embedding.data.length }) }}
                  </small>
                </div>
                <div v-for="item in turn.embedding.data" :key="item.index" class="embedding-vector">
                  <span>{{ t("chat.embeddingResultIndex", { index: item.index + 1 }) }}</span>
                  <code>{{ embeddingPreview(item.dense) }}</code>
                  <small>
                    {{ t("chat.embeddingPreviewHint", { total: item.dense.length }) }}
                  </small>
                  <div class="embedding-vector-meta">
                    <span v-if="item.sparse">
                      {{ t("chat.embeddingSparseCount", { count: item.sparse.length }) }}
                    </span>
                    <span v-if="item.multiVector">
                      {{ t("chat.embeddingMultiVectorCount", { count: item.multiVector.length }) }}
                    </span>
                  </div>
                </div>
                <div class="media-summary">
                  <span>
                    <small>{{ t("chat.metaInput") }}</small>
                    {{ t("chat.tokensValue", { count: turn.embedding.usage.inputTokens }) }}
                  </span>
                  <span>
                    <small>{{ t("chat.metaTotal") }}</small>
                    {{ t("chat.tokensValue", { count: turn.embedding.usage.totalTokens }) }}
                  </span>
                  <span v-if="turn.embedding.usage.textTokens != null">
                    <small>{{ t("chat.metaText") }}</small>
                    {{ t("chat.tokensValue", { count: turn.embedding.usage.textTokens }) }}
                  </span>
                  <span v-if="turn.embedding.usage.imageTokens != null">
                    <small>{{ t("chat.metaImage") }}</small>
                    {{ t("chat.tokensValue", { count: turn.embedding.usage.imageTokens }) }}
                  </span>
                  <span data-testid="embedding-cost">
                    <small>{{ t("chat.metaServerCost") }}</small>
                    {{ embeddingCostText(turn) }}
                  </span>
                  <span>
                    <small>{{ t("chat.metaDuration") }}</small>
                    {{ formatDuration(turn.result.durationMs) }}
                  </span>
                </div>
              </template>
            </div>
            <div v-else-if="isMediaKind(turn.kind)" class="media-result" data-testid="media-result">
              <div class="media-status-line" data-testid="media-status">
                <Clock3 v-if="turn.result.status === 'running'" :size="16" class="spinning" />
                <Images v-else-if="turn.kind === 'image-generation'" :size="16" />
                <Video v-else-if="turn.kind === 'video-generation'" :size="16" />
                <Box v-else :size="16" />
                <span>{{ phaseLabel(turn) }}</span>
                <small v-if="mediaFieldReadable(turn, 'createdAt') && turn.media?.createdAt">
                  {{ formatDesktopDateTime(turn.media.createdAt, { includeZoneLabel: false }) }}
                </small>
              </div>
              <div v-if="mediaOutputs(turn).length" class="media-output-grid">
                <template
                  v-for="entry in mediaOutputs(turn)"
                  :key="`${turn.media?.id}:${entry.index}`"
                >
                  <MediaImageOutput
                    v-if="entry.output.type === 'image' && turn.media"
                    :task-id="turn.media.id"
                    :output-index="entry.index"
                    :feedback="feedback"
                    :load-content="loadMediaContent"
                  />
                  <MediaVideoOutput
                    v-else-if="entry.output.type === 'video' && turn.media"
                    :task-id="turn.media.id"
                    :output-index="entry.index"
                    :feedback="feedback"
                    :load-content="loadMediaContent"
                  />
                  <a
                    v-else-if="entry.output.type === '3d'"
                    class="media-3d-link"
                    data-testid="media-output-3d"
                    :href="entry.output.url"
                    target="_blank"
                    rel="noopener noreferrer"
                  >
                    <Box :size="20" />{{ t("chat.open3dResult") }}
                  </a>
                </template>
              </div>
              <div v-else-if="turn.result.status === 'running'" class="media-awaiting">
                {{ t("chat.mediaAwaiting") }}
              </div>
              <div
                v-else-if="
                  turn.result.status === 'succeeded' && !mediaFieldReadable(turn, 'outputs')
                "
                class="turn-note"
              >
                {{ t("chat.mediaNoOutputPermission") }}
              </div>
              <div
                v-else-if="
                  turn.result.status === 'succeeded' && (turn.media?.outputs?.length ?? 0) > 0
                "
                class="turn-note"
              >
                {{ t("chat.mediaUnsafeUrl") }}
              </div>
              <div class="media-summary">
                <span data-testid="media-cost">
                  <small>{{ t("chat.metaServerCost") }}</small>
                  {{ mediaCostText(turn) }}
                </span>
                <span v-for="item in mediaUsageItems(turn)" :key="item.label">
                  <small>{{ item.label }}</small>
                  {{ item.value }}
                </span>
              </div>
              <div v-if="turn.media?.id" class="media-task-reference">
                <span>{{ t("chat.taskIdLabel") }}</span>
                <code>{{ turn.media.id }}</code>
                <button
                  class="icon-button"
                  type="button"
                  :aria-label="
                    copiedTaskId === turn.media.id ? t('chat.taskIdCopied') : t('chat.copyTaskId')
                  "
                  :title="
                    copiedTaskId === turn.media.id ? t('chat.taskIdCopied') : t('chat.copyTaskId')
                  "
                  @click="copyTaskId(turn.media.id)"
                >
                  <Copy :size="14" />
                </button>
              </div>
              <details
                v-if="mediaFieldReadable(turn, 'cost') && turn.media?.cost"
                class="call-details media-call-details"
              >
                <summary>{{ t("chat.billingDetails") }}</summary>
                <div>
                  <span v-if="turn.media.cost.unitPrice != null">
                    <small>{{ t("chat.unitPrice") }}</small>
                    {{ turn.media.cost.unitPrice }}
                  </span>
                  <span v-if="turn.media.cost.unitQuantity != null">
                    <small>{{ t("chat.unitQuantity") }}</small>
                    {{ turn.media.cost.unitQuantity }}
                  </span>
                  <span v-if="turn.media.cost.unit">
                    <small>{{ t("chat.billingUnit") }}</small>
                    {{ mediaUnitLabel(turn.media.cost.unit) }}
                  </span>
                </div>
              </details>
            </div>
            <template v-else>
              <details
                v-if="turn.result.reasoning"
                class="reasoning-block"
                :open="turn.result.status === 'running'"
                data-testid="test-reasoning"
              >
                <summary><BrainCircuit :size="16" />{{ t("chat.reasoningTitle") }}</summary>
                <div>{{ turn.result.reasoning }}</div>
              </details>

              <div v-if="turn.result.output" class="answer" data-testid="test-answer">
                {{ turn.result.output }}
              </div>
              <div v-else-if="turn.result.status === 'running'" class="answer-placeholder">
                {{
                  turn.result.phase === "thinking"
                    ? t("chat.waitingThinking")
                    : t("chat.waitingText")
                }}
              </div>
              <p v-else-if="turn.result.status === 'empty'" class="turn-note">
                <span>{{ t("chat.emptyAnswer") }}</span>
                <template v-if="turn.result.finishReason === 'length'">
                  · {{ t("chat.emptyAnswerLengthHint") }}
                </template>
              </p>
            </template>
            <p v-if="turn.result.error" class="turn-status-meta">
              <span v-if="isMediaKind(turn.kind)" data-testid="media-error">{{
                turn.result.error
              }}</span>
              <template v-else>{{ turn.result.error }}</template>
            </p>
            <p v-else-if="turn.result.status === 'cancelled'" class="turn-note">
              {{ t("chat.cancelledNote") }}
            </p>

            <div
              v-if="
                !isMediaKind(turn.kind) &&
                !isEmbeddingKind(turn.kind) &&
                (turn.result.status !== 'running' || turn.result.usage)
              "
              class="result-metadata"
              data-testid="test-result-metadata"
            >
              <span v-if="turn.result.usage">
                <small>{{ t("chat.metaInput") }}</small>
                {{ t("chat.tokensValue", { count: turn.result.usage.inputTokens }) }}
              </span>
              <span v-if="turn.result.usage">
                <small>{{ t("chat.metaOutput") }}</small>
                {{ t("chat.tokensValue", { count: turn.result.usage.outputTokens }) }}
              </span>
              <span>
                <small>{{ t("chat.metaDuration") }}</small>
                {{ formatDuration(turn.result.durationMs) }}
              </span>
              <span v-if="turn.result.firstTokenMs !== undefined">
                <small>{{ t("chat.metaFirstToken") }}</small>
                {{ formatDuration(turn.result.firstTokenMs) }}
              </span>
              <details
                v-if="
                  turn.result.usage ||
                  turn.result.eventCount ||
                  turn.result.finishReason ||
                  turn.result.providerRequestId
                "
                class="call-details"
              >
                <summary>{{ t("chat.metaCallDetails") }}</summary>
                <div>
                  <span v-if="turn.result.usage">
                    <small>{{ t("chat.metaTotal") }}</small>
                    {{ t("chat.tokensValue", { count: turn.result.usage.totalTokens }) }}
                  </span>
                  <span v-if="turn.result.usage?.cacheHitInputTokens != null">
                    <small>{{ t("chat.metaCacheHit") }}</small>
                    {{ t("chat.tokensValue", { count: turn.result.usage.cacheHitInputTokens }) }}
                  </span>
                  <span v-if="turn.result.usage?.cacheMissInputTokens != null">
                    <small>{{ t("chat.metaCacheMiss") }}</small>
                    {{ t("chat.tokensValue", { count: turn.result.usage.cacheMissInputTokens }) }}
                  </span>
                  <span v-if="turn.result.eventCount">
                    <small>{{ t("chat.metaEvents") }}</small>
                    {{ turn.result.eventCount }}
                  </span>
                  <span v-if="turn.result.finishReason">
                    <small>{{ t("chat.metaFinishReason") }}</small>
                    {{ turn.result.finishReason }}
                  </span>
                  <span v-if="turn.result.providerRequestId" class="request-id">
                    <small>{{ t("chat.metaRequestId") }}</small>
                    {{ turn.result.providerRequestId }}
                  </span>
                </div>
              </details>
            </div>
          </div>
        </div>
      </article>
    </div>

    <footer class="composer-shell">
      <div class="composer-inner">
        <div v-if="uploadedImage" class="composer-attachment" data-testid="chat-image-preview">
          <img :src="uploadedImage.dataUrl" :alt="t('chat.pendingImageAlt')" />
          <span>
            <strong>{{ uploadedImage.name }}</strong>
            <small>{{ Math.ceil(uploadedImage.size / 1024) }} KB</small>
          </span>
          <button
            class="icon-button"
            type="button"
            data-testid="chat-image-remove"
            :aria-label="t('chat.removePendingImage')"
            :title="t('chat.removePendingImage')"
            :disabled="running"
            @click="emit('attachImage', undefined)"
          >
            <X :size="16" />
          </button>
        </div>
        <div class="composer-box" :class="{ busy: running }">
          <textarea
            data-testid="test-message-input"
            :value="composer"
            :disabled="
              running || (isEmbeddingKind(definition.id) && embeddingInputType === 'image')
            "
            rows="2"
            :maxlength="
              isMediaKind(definition.id) ? 8000 : isTranslationKind(definition.id) ? 4000 : 1000000
            "
            :placeholder="composerPlaceholder"
            :aria-label="
              isTranslationKind(definition.id)
                ? t('chat.inputAriaTranslation')
                : t('chat.inputAriaDefault')
            "
            @input="emit('updateComposer', inputValue($event))"
            @keydown="onKeydown"
            @compositionstart="composing = true"
            @compositionend="composing = false"
          ></textarea>
          <div class="composer-actions">
            <div class="composer-actions-left">
              <template v-if="composerUploadAvailable()">
                <input
                  id="chat-image-input"
                  class="visually-hidden"
                  data-testid="chat-image-input"
                  type="file"
                  accept="image/png,image/jpeg,image/webp"
                  :disabled="running || composerUploading"
                  @change="chooseComposerImage"
                />
                <label
                  class="icon-button composer-upload"
                  for="chat-image-input"
                  :aria-disabled="running || composerUploading"
                  :aria-label="t('chat.uploadImageAria')"
                  :title="t('chat.uploadImageAria')"
                >
                  <Upload :size="16" />
                </label>
              </template>
            </div>
            <button
              v-if="canStop"
              class="button stop-button"
              type="button"
              data-testid="stop-test"
              :aria-label="t('chat.stopGeneration')"
              @click="emit('stop')"
            >
              <Square :size="14" fill="currentColor" />{{ t("chat.stopGeneration") }}
            </button>
            <button
              v-else
              class="button primary send-button"
              type="button"
              :data-testid="
                isMediaKind(definition.id)
                  ? 'media-submit'
                  : isEmbeddingKind(definition.id)
                    ? 'embedding-submit'
                    : isTranslationKind(definition.id)
                      ? 'translation-submit'
                      : 'run-test'
              "
              :disabled="!canRun"
              :aria-description="issues[0]"
              @click="emit('run')"
            >
              <Clock3 v-if="running" :size="14" class="spinning" />
              <Send v-else :size="14" />
              {{ submitLabel }}
            </button>
          </div>
        </div>
        <div class="composer-help">
          <span>{{ shortcutHint }}</span>
          <span v-if="definition.id === 'vision'">{{ t("chat.visionContextHint") }}</span>
        </div>
      </div>
    </footer>
  </section>
</template>
