<script setup lang="ts">
import { copyTextToClipboard, clipboardMessage } from "@harbor/desktop-sdk";
import { formatDesktopDateTime } from "@harbor/desktop-sdk/ui/dateTime";
import {
  AlertTriangle,
  ArchiveRestore,
  Bot,
  Box,
  BrainCircuit,
  Clock3,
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
  Copy,
  X,
} from "lucide-vue-next";
import { nextTick, ref, watch } from "vue";
import { readUploadedImage } from "../definitions/imageUpload";
import { safeMediaOutputsWithIndex } from "../definitions/mediaRequest";
import type { MediaContentLoader } from "../definitions/mediaContent";
import { isEmbeddingKind, isMediaKind, isTranslationKind } from "../definitions/testTypes";
import type {
  AiTestConfiguration,
  AiTestDefinition,
  AiTestTurn,
  UploadedImage,
} from "../definitions/testTypes";
import MediaImageOutput from "./MediaImageOutput.vue";
import MediaVideoOutput from "./MediaVideoOutput.vue";

const props = defineProps<{
  activeModelLabel?: string;
  canRun: boolean;
  canRestoreMedia: boolean;
  canStop: boolean;
  composer: string;
  definition: AiTestDefinition;
  embeddingInputType: AiTestConfiguration["embeddingInputType"];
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
const composerUploadError = ref("");
const composerUploading = ref(false);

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
  if (props.canRun) emit("run");
}

function phaseLabel(turn: AiTestTurn): string {
  if (isMediaKind(turn.kind)) {
    if (turn.result.status === "detached") return "已停止跟踪";
    if (turn.result.status === "unknown") return "状态未知";
    if (turn.media?.status === "pending") return "已提交";
    if (turn.media?.status === "processing") return "生成中";
  }
  if (turn.result.status === "running")
    return turn.result.phase === "thinking" ? "正在思考" : "正在回答";
  if (
    turn.result.status === "failed" ||
    turn.result.status === "cancelled" ||
    turn.result.status === "detached" ||
    turn.result.status === "unknown"
  )
    return "中断";
  return "完成";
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
  if (!mediaFieldReadable(turn, "cost")) return "无费用查看权限";
  if (!cost || cost.status !== "calculated" || cost.amount == null || !cost.currency)
    return "费用未知";
  return `${cost.currency} ${cost.amount}`;
}

function mediaUsageItems(turn: AiTestTurn): Array<{ label: string; value: string }> {
  if (!mediaFieldReadable(turn, "usage") || !turn.media?.usage) return [];
  const usage = turn.media.usage;
  return [
    usage.images == null ? undefined : { label: "图片", value: `${usage.images} 张` },
    usage.videoSeconds == null ? undefined : { label: "视频", value: `${usage.videoSeconds} 秒` },
    usage.outputTokens == null
      ? undefined
      : { label: "输出", value: `${usage.outputTokens} Tokens` },
  ].filter((item): item is { label: string; value: string } => Boolean(item));
}

function embeddingPreview(values: readonly number[]): string {
  return values.slice(0, 12).map(String).join(", ");
}

function embeddingCostText(turn: AiTestTurn): string {
  const cost = turn.embedding?.cost;
  if (!cost || cost.status !== "calculated" || cost.amount == null || !cost.currency)
    return "费用未知";
  return `${cost.currency} ${cost.amount}`;
}

function mediaUnitLabel(value: string): string {
  if (value === "requests") return "按次";
  if (value === "output_tokens") return "输出 Tokens";
  return value;
}

async function copyTaskId(taskId: string): Promise<void> {
  if (!(await copyTextToClipboard(taskId))) {
    copiedTaskId.value = "";
    window.alert(clipboardMessage("copyFailed"));
    return;
  }
  copiedTaskId.value = taskId;
}

function composerUploadAvailable(): boolean {
  return props.definition.id === "text" || props.definition.id === "vision";
}

async function chooseComposerImage(event: Event): Promise<void> {
  const input = event.currentTarget as HTMLInputElement;
  const file = input.files?.[0];
  input.value = "";
  if (!file) return;
  composerUploadError.value = "";
  composerUploading.value = true;
  try {
    emit("attachImage", await readUploadedImage(file));
  } catch (reason) {
    composerUploadError.value =
      reason instanceof Error ? reason.message : "图片读取失败，请重新选择";
  } finally {
    composerUploading.value = false;
  }
}
</script>

<template>
  <section class="chat-pane" aria-label="聊天测试">
    <header class="chat-heading">
      <div class="chat-heading-title">
        <h2>{{ definition.label.replace(" AI 测试", "") }}</h2>
        <span v-if="activeModelLabel" class="active-model-pill tabular-nums">
          {{ activeModelLabel }}
        </span>
        <p>{{ definition.description }}</p>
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
          <ArchiveRestore :size="14" />恢复已有任务
        </button>
        <button
          class="button secondary compact-toolbar-btn"
          type="button"
          data-testid="new-chat"
          :disabled="running"
          @click="emit('newChat')"
        >
          <MessageSquarePlus :size="14" />新会话
        </button>
        <button
          class="icon-button inspector-toggle-btn"
          :class="{ active: inspectorOpen !== false }"
          type="button"
          data-testid="toggle-inspector"
          :aria-expanded="inspectorOpen !== false"
          :aria-label="inspectorOpen !== false ? '收起参数与历史栏' : '展开参数与历史栏'"
          @click="emit('toggleInspector')"
        >
          <PanelRightClose v-if="inspectorOpen !== false" :size="15" />
          <PanelRightOpen v-else :size="15" />
        </button>
      </div>
    </header>

    <div ref="transcript" class="conversation" aria-live="polite">
      <div v-if="turns.length === 0" class="conversation-empty">
        <span class="empty-mark"><Bot :size="20" /></span>
        <h3>选择模型发起真实能力测试</h3>
        <p v-if="isMediaKind(definition.id)">
          选择支持当前生成能力的模型并填写参数。页面会跟踪异步任务，展示安全的媒体结果与服务端费用。
        </p>
        <p v-else-if="isEmbeddingKind(definition.id)">
          选择文本或图片输入并生成真实向量。页面只预览少量坐标，同时显示实际维度、用量与服务端费用。
        </p>
        <p v-else-if="isTranslationKind(definition.id)">
          选择源语言与目标语言翻译当前文本。每次请求独立处理，不携带对话历史。
        </p>
        <p v-else>选择可用模型并输入内容。结果会显示实际供应商、上游模型、Token 与响应耗时。</p>
      </div>

      <article v-for="turn in turns" :key="turn.id" class="conversation-turn">
        <div class="message-row user-message">
          <span class="message-avatar user-avatar" aria-hidden="true"
            ><UserRound :size="16"
          /></span>
          <div class="message-content">
            <div class="message-byline"><strong>你</strong></div>
            <p>
              {{
                turn.prompt ||
                (turn.kind === "3d-generation"
                  ? "根据输入图片生成 3D 模型"
                  : turn.kind === "embedding"
                    ? "将所选图片转换为向量"
                    : "")
              }}
            </p>
            <div v-if="turn.imageLabel" class="message-attachment">
              <img v-if="turn.imagePreview" :src="turn.imagePreview" alt="本轮识别图片" />
              <ImageIcon v-else :size="16" />
              <span>{{ turn.imageLabel }}</span>
            </div>
          </div>
        </div>

        <div class="message-row assistant-message">
          <span class="message-avatar ai-avatar" aria-hidden="true"><Bot :size="16" /></span>
          <div class="message-content">
            <div class="message-byline assistant-byline">
              <span>
                <strong>{{ turn.result.model || "自动模型" }}</strong>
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
                正在生成向量，请稍候
              </div>
              <template v-else-if="turn.embedding">
                <div class="embedding-heading">
                  <Network :size="16" />
                  <strong>{{ turn.embedding.dimensions }} 维向量</strong>
                  <small>{{ turn.embedding.data.length }} 组结果</small>
                </div>
                <div v-for="item in turn.embedding.data" :key="item.index" class="embedding-vector">
                  <span>结果 {{ item.index + 1 }}</span>
                  <code>{{ embeddingPreview(item.dense) }}</code>
                  <small>仅预览前 12 维，共 {{ item.dense.length }} 维</small>
                  <div class="embedding-vector-meta">
                    <span v-if="item.sparse">稀疏项 {{ item.sparse.length }}</span>
                    <span v-if="item.multiVector">多向量 {{ item.multiVector.length }} 组</span>
                  </div>
                </div>
                <div class="media-summary">
                  <span><small>输入</small>{{ turn.embedding.usage.inputTokens }} Tokens</span>
                  <span><small>总计</small>{{ turn.embedding.usage.totalTokens }} Tokens</span>
                  <span v-if="turn.embedding.usage.textTokens != null">
                    <small>文本</small>{{ turn.embedding.usage.textTokens }} Tokens
                  </span>
                  <span v-if="turn.embedding.usage.imageTokens != null">
                    <small>图片</small>{{ turn.embedding.usage.imageTokens }} Tokens
                  </span>
                  <span data-testid="embedding-cost">
                    <small>服务端费用</small>{{ embeddingCostText(turn) }}
                  </span>
                  <span><small>耗时</small>{{ formatDuration(turn.result.durationMs) }}</span>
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
                    :load-content="loadMediaContent"
                  />
                  <MediaVideoOutput
                    v-else-if="entry.output.type === 'video' && turn.media"
                    :task-id="turn.media.id"
                    :output-index="entry.index"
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
                    <Box :size="20" />在新窗口查看 3D 结果
                  </a>
                </template>
              </div>
              <div v-else-if="turn.result.status === 'running'" class="media-awaiting">
                媒体正在生成，页面会自动更新任务状态
              </div>
              <div
                v-else-if="
                  turn.result.status === 'succeeded' && !mediaFieldReadable(turn, 'outputs')
                "
                class="turn-note"
              >
                任务已完成，当前账号没有查看生成结果的权限
              </div>
              <div
                v-else-if="
                  turn.result.status === 'succeeded' && (turn.media?.outputs?.length ?? 0) > 0
                "
                class="turn-note"
              >
                服务端返回的媒体地址不可安全展示
              </div>
              <div class="media-summary">
                <span data-testid="media-cost"
                  ><small>服务端费用</small>{{ mediaCostText(turn) }}</span
                >
                <span v-for="item in mediaUsageItems(turn)" :key="item.label">
                  <small>{{ item.label }}</small
                  >{{ item.value }}
                </span>
              </div>
              <div v-if="turn.media?.id" class="media-task-reference">
                <span>任务 ID</span><code>{{ turn.media.id }}</code>
                <button
                  class="icon-button"
                  type="button"
                  :aria-label="copiedTaskId === turn.media.id ? '任务 ID 已复制' : '复制任务 ID'"
                  @click="copyTaskId(turn.media.id)"
                >
                  <Copy :size="14" />
                </button>
              </div>
              <details
                v-if="mediaFieldReadable(turn, 'cost') && turn.media?.cost"
                class="call-details media-call-details"
              >
                <summary>计费详情</summary>
                <div>
                  <span v-if="turn.media.cost.unitPrice != null">
                    <small>历史单价</small>{{ turn.media.cost.unitPrice }}
                  </span>
                  <span v-if="turn.media.cost.unitQuantity != null">
                    <small>计价数量</small>{{ turn.media.cost.unitQuantity }}
                  </span>
                  <span v-if="turn.media.cost.unit">
                    <small>计价单位</small>{{ mediaUnitLabel(turn.media.cost.unit) }}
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
                <summary><BrainCircuit :size="16" />思考过程</summary>
                <div>{{ turn.result.reasoning }}</div>
              </details>

              <div v-if="turn.result.output" class="answer" data-testid="test-answer">
                {{ turn.result.output }}
              </div>
              <div v-else-if="turn.result.status === 'running'" class="answer-placeholder">
                {{ turn.result.phase === "thinking" ? "正在整理思路…" : "正在等待模型返回文本…" }}
              </div>
              <div v-else-if="turn.result.status === 'empty'" class="empty-answer" role="status">
                <AlertTriangle :size="16" />
                <span>
                  请求已完成，但没有返回文本
                  <small v-if="turn.result.finishReason === 'length'">
                    输出可能达到上限，可适当增大最大输出 Tokens 后重新发送
                  </small>
                </span>
              </div>
            </template>
            <div v-if="turn.result.error" class="turn-error" role="alert">
              <span v-if="isMediaKind(turn.kind)" data-testid="media-error">{{
                turn.result.error
              }}</span>
              <template v-else>{{ turn.result.error }}</template>
            </div>
            <div v-else-if="turn.result.status === 'cancelled'" class="turn-note">
              生成已停止，本轮不会加入后续上下文
            </div>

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
                <small>输入</small>{{ turn.result.usage.inputTokens }} Tokens
              </span>
              <span v-if="turn.result.usage">
                <small>输出</small>{{ turn.result.usage.outputTokens }} Tokens
              </span>
              <span> <small>耗时</small>{{ formatDuration(turn.result.durationMs) }} </span>
              <span v-if="turn.result.firstTokenMs !== undefined">
                <small>首 Token</small>{{ formatDuration(turn.result.firstTokenMs) }}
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
                <summary>调用详情</summary>
                <div>
                  <span v-if="turn.result.usage">
                    <small>总计</small>{{ turn.result.usage.totalTokens }} Tokens
                  </span>
                  <span v-if="turn.result.usage?.cacheHitInputTokens != null">
                    <small>缓存命中</small>{{ turn.result.usage.cacheHitInputTokens }} Tokens
                  </span>
                  <span v-if="turn.result.usage?.cacheMissInputTokens != null">
                    <small>缓存未命中</small>{{ turn.result.usage.cacheMissInputTokens }} Tokens
                  </span>
                  <span v-if="turn.result.eventCount">
                    <small>事件</small>{{ turn.result.eventCount }}
                  </span>
                  <span v-if="turn.result.finishReason">
                    <small>结束原因</small>{{ turn.result.finishReason }}
                  </span>
                  <span v-if="turn.result.providerRequestId" class="request-id">
                    <small>请求 ID</small>{{ turn.result.providerRequestId }}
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
          <img :src="uploadedImage.dataUrl" alt="待识别图片预览" />
          <span>
            <strong>{{ uploadedImage.name }}</strong>
            <small>{{ Math.ceil(uploadedImage.size / 1024) }} KB</small>
          </span>
          <button
            class="icon-button"
            type="button"
            data-testid="chat-image-remove"
            aria-label="移除待识别图片"
            :disabled="running"
            @click="emit('attachImage', undefined)"
          >
            <X :size="16" />
          </button>
        </div>
        <div v-if="composerUploadError" class="composer-upload-error" role="alert">
          {{ composerUploadError }}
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
            :placeholder="
              isMediaKind(definition.id)
                ? definition.id === '3d-generation'
                  ? '可选，补充希望生成的 3D 效果…'
                  : '描述希望生成的画面、主体、风格与镜头…'
                : isEmbeddingKind(definition.id)
                  ? embeddingInputType === 'image'
                    ? '图片已在右侧选择，可直接生成向量'
                    : '输入要转换为向量的文本…'
                  : isTranslationKind(definition.id)
                    ? '输入要翻译的文本…'
                    : definition.id === 'vision'
                      ? '输入关于当前图片的问题…'
                      : '输入要测试的内容…'
            "
            :aria-label="isTranslationKind(definition.id) ? '待翻译文本' : '测试内容'"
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
                  aria-label="上传图片进行识别"
                >
                  <Upload :size="15" />
                </label>
              </template>
            </div>
            <button
              v-if="canStop"
              class="button stop-button"
              type="button"
              data-testid="stop-test"
              aria-label="停止生成"
              @click="emit('stop')"
            >
              <Square :size="14" fill="currentColor" />停止生成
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
              <Clock3 v-if="running" :size="15" class="spinning" />
              <Send v-else :size="15" />
              {{
                running
                  ? isMediaKind(definition.id)
                    ? "生成中"
                    : isEmbeddingKind(definition.id)
                      ? "生成向量中"
                      : isTranslationKind(definition.id)
                        ? "翻译中"
                        : "等待响应"
                  : isMediaKind(definition.id)
                    ? "开始生成"
                    : isEmbeddingKind(definition.id)
                      ? "生成向量"
                      : isTranslationKind(definition.id)
                        ? "开始翻译"
                        : "发送"
              }}
            </button>
          </div>
        </div>
        <div class="composer-help">
          <span>
            Enter
            {{
              isMediaKind(definition.id) || isEmbeddingKind(definition.id)
                ? "生成"
                : isTranslationKind(definition.id)
                  ? "翻译"
                  : "发送"
            }}
            · Shift + Enter 换行
          </span>
          <span v-if="definition.id === 'vision'">图片随本轮消息进入上下文</span>
        </div>
      </div>
    </footer>
  </section>
</template>
