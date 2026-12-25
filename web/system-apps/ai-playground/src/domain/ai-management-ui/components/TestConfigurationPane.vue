<script setup lang="ts">
import {
  Bot,
  Box,
  BrainCircuit,
  Image as ImageIcon,
  Images,
  Languages,
  MessageSquareText,
  RotateCcw,
  Upload,
  Video,
  X,
} from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import { readUploadedImage } from "../definitions/imageUpload";
import {
  supportedImageSizePresets,
  supportedVideoDurationRange,
} from "../definitions/mediaRequest";
import {
  modelLabel,
  selectedCatalogModel,
  type PlaygroundEmbeddingProtocol,
} from "../definitions/modelCatalog";
import { TRANSLATION_LANGUAGES } from "../definitions/translation";
import type {
  AiTestCatalog,
  AiTestConfiguration,
  AiTestDefinition,
} from "../definitions/testTypes";
import { isEmbeddingKind, isMediaKind, isTranslationKind } from "../definitions/testTypes";

const props = defineProps<{
  canInvoke: boolean;
  catalog: AiTestCatalog;
  configuration: AiTestConfiguration;
  contextTurnCount: number;
  definition: AiTestDefinition;
  disabled: boolean;
  error: string;
  issues: string[];
  loading: boolean;
  thinkingAvailable: boolean;
  selectedEmbeddingProtocol: PlaygroundEmbeddingProtocol;
}>();

const emit = defineEmits<{
  refresh: [];
  reset: [];
  update: [value: AiTestConfiguration];
}>();

const uploadError = ref("");
const mediaMode = computed(() => isMediaKind(props.definition.id));
const embeddingMode = computed(() => isEmbeddingKind(props.definition.id));
const translationMode = computed(() => isTranslationKind(props.definition.id));
const chatMode = computed(() => !mediaMode.value && !embeddingMode.value && !translationMode.value);
const imageSizePresets = computed(() => {
  const presets = supportedImageSizePresets(props.catalog.candidates, props.configuration.model);
  return isOpenAiImageModel.value ? presets.filter((item) => item.includes("x")) : presets;
});
const videoDuration = computed(() =>
  supportedVideoDurationRange(props.catalog.candidates, props.configuration.model),
);
const activeCandidate = computed(() =>
  selectedCatalogModel(props.catalog, props.configuration.model),
);
const isOpenAiImageModel = computed(
  () =>
    props.definition.id === "image-generation" &&
    activeCandidate.value?.protocol === "openai-compatible",
);

watch(
  isOpenAiImageModel,
  (openAi) => {
    if (openAi && props.configuration.mediaSize === "2K") {
      update("mediaSize", "1024x1024");
    }
  },
  { immediate: true },
);

watch(
  () => props.selectedEmbeddingProtocol,
  (protocol) => {
    if (protocol !== "ark-multimodal" && props.configuration.embeddingInputType === "image") {
      update("embeddingInputType", "text");
    }
  },
);

function update<Key extends keyof AiTestConfiguration>(
  key: Key,
  value: AiTestConfiguration[Key],
): void {
  emit("update", { ...props.configuration, [key]: value });
}

function inputTarget(event: Event): HTMLInputElement {
  return event.currentTarget as HTMLInputElement;
}

function targetValue(event: Event): string {
  return (event.currentTarget as HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement).value;
}

function detailValue(event: Event): AiTestConfiguration["detail"] {
  return targetValue(event) as AiTestConfiguration["detail"];
}

function resolutionValue(event: Event): AiTestConfiguration["mediaResolution"] {
  return targetValue(event) as AiTestConfiguration["mediaResolution"];
}

function embeddingDimensionsValue(event: Event): AiTestConfiguration["embeddingDimensions"] {
  return Number(targetValue(event)) as AiTestConfiguration["embeddingDimensions"];
}

function selectEmbeddingInputType(value: AiTestConfiguration["embeddingInputType"]): void {
  emit("update", {
    ...props.configuration,
    embeddingInputType: value,
    model:
      value === "image" && props.selectedEmbeddingProtocol !== "ark-multimodal"
        ? "auto"
        : props.configuration.model,
  });
}

function mediaRatioValue(event: Event): AiTestConfiguration["mediaRatio"] {
  return targetValue(event) as AiTestConfiguration["mediaRatio"];
}

function nullableInteger(event: Event): number | null {
  const input = inputTarget(event);
  return input.value === "" ? null : input.valueAsNumber;
}

function watermarkValue(event: Event): boolean | null {
  const value = targetValue(event);
  return value === "default" ? null : value === "true";
}

async function chooseImage(event: Event): Promise<void> {
  const input = event.currentTarget as HTMLInputElement;
  const file = input.files?.[0];
  input.value = "";
  if (!file) return;
  uploadError.value = "";
  try {
    update("uploadedImage", await readUploadedImage(file));
  } catch (reason) {
    uploadError.value = reason instanceof Error ? reason.message : "图片读取失败，请重新选择";
  }
}

function firstConfigurationIssue(): string {
  return (
    props.issues.find(
      (issue) =>
        issue !== "当前没有满足所选能力与响应方式的启用模型" &&
        issue !== "请输入测试内容" &&
        issue !== "请输入生成提示词" &&
        issue !== "请输入要转换为向量的文本" &&
        issue !== "请输入要翻译的文本" &&
        issue !== "请输入 3D 生成的图片 HTTPS URL" &&
        issue !== "请输入要识别的图片 HTTPS URL",
    ) ?? ""
  );
}
</script>

<template>
  <aside class="configuration-pane" aria-label="测试配置">
    <div v-if="error" class="inline-alert danger" role="alert">
      <span>{{ error }}</span>
      <button type="button" :disabled="disabled || loading" @click="emit('refresh')">重试</button>
    </div>
    <div v-else-if="!canInvoke" class="inline-alert warning" role="alert">
      {{
        mediaMode
          ? "当前账号需要媒体测试的创建与查看权限"
          : embeddingMode
            ? "当前账号没有执行向量测试的权限"
            : "当前账号没有执行 AI 测试的权限"
      }}
    </div>

    <div class="configuration-scroll">
      <section class="config-section">
        <div class="section-label"><Bot :size="15" />模型选择</div>
        <label class="control-field">
          <span>测试模型</span>
          <select
            data-testid="test-model"
            name="model"
            :value="configuration.model"
            :disabled="disabled || catalog.candidates.length === 0"
            @change="update('model', targetValue($event))"
          >
            <option value="auto">自动（首选可用模型）</option>
            <option v-for="model in catalog.candidates" :key="model.id" :value="model.id">
              {{ modelLabel(model) }}
            </option>
          </select>
          <small v-if="catalog.candidates.length" class="tabular-nums">
            共 {{ catalog.candidates.length }} 个启用模型满足当前能力
          </small>
        </label>
        <div v-if="!catalog.candidates.length" class="empty-model-notice" role="status">
          当前没有满足所选能力与响应方式的启用模型
        </div>
      </section>

      <section v-if="chatMode" class="config-section">
        <div class="section-label"><BrainCircuit :size="16" />生成方式</div>
        <label class="switch-field" :class="{ disabled: disabled || !thinkingAvailable }">
          <span>
            <strong>启用思考</strong>
            <small v-if="thinkingAvailable">思考过程与最终回答分开显示</small>
            <small v-else>当前可选模型不支持思考能力</small>
          </span>
          <input
            data-testid="test-thinking-enabled"
            type="checkbox"
            :checked="configuration.thinkingEnabled"
            :disabled="disabled || !thinkingAvailable"
            @change="update('thinkingEnabled', inputTarget($event).checked)"
          />
        </label>
        <label class="switch-field" :class="{ disabled }">
          <span>
            <strong>SSE 流式响应</strong>
            <small>{{
              configuration.transport === "stream"
                ? "逐步接收结果，可停止生成"
                : "使用普通 HTTPS 等待完整结果"
            }}</small>
          </span>
          <input
            data-testid="test-stream-enabled"
            type="checkbox"
            :checked="configuration.transport === 'stream'"
            :disabled="disabled"
            @change="update('transport', inputTarget($event).checked ? 'stream' : 'complete')"
          />
        </label>
        <label class="control-field">
          <span>最大输出 Tokens</span>
          <input
            data-testid="test-max-output-tokens"
            type="number"
            min="1"
            max="1000000"
            step="1"
            :value="configuration.maxOutputTokens"
            :disabled="disabled"
            @input="update('maxOutputTokens', inputTarget($event).valueAsNumber)"
          />
          <small>包含思考与回答的 Token，范围 1–1000000，上游实际限额可能更低</small>
        </label>
      </section>

      <section v-if="translationMode" class="config-section translation-parameters">
        <div class="section-label"><Languages :size="15" />翻译参数</div>
        <label class="control-field">
          <span>源语言</span>
          <select
            data-testid="test-translation-source"
            :value="configuration.translationSourceLanguage"
            :disabled="disabled"
            @change="update('translationSourceLanguage', targetValue($event))"
          >
            <option value="">自动识别</option>
            <option v-for="[code, label] in TRANSLATION_LANGUAGES" :key="code" :value="code">
              {{ label }}（{{ code }}）
            </option>
          </select>
        </label>
        <label class="control-field">
          <span>目标语言</span>
          <select
            data-testid="test-translation-target"
            :value="configuration.translationTargetLanguage"
            :disabled="disabled"
            required
            @change="update('translationTargetLanguage', targetValue($event))"
          >
            <option disabled value="">选择目标语言</option>
            <option v-for="[code, label] in TRANSLATION_LANGUAGES" :key="code" :value="code">
              {{ label }}（{{ code }}）
            </option>
          </select>
        </label>
        <label class="control-field">
          <span>最大输出 Tokens</span>
          <input
            data-testid="test-max-output-tokens"
            type="number"
            min="1"
            max="3000"
            step="1"
            :value="configuration.maxOutputTokens"
            :disabled="disabled"
            @input="update('maxOutputTokens', inputTarget($event).valueAsNumber)"
          />
          <small>范围 1–3000，上游实际限额可能更低</small>
        </label>
        <small class="section-help">每次只翻译当前输入，不携带系统提示或历史上下文。</small>
      </section>

      <section v-if="mediaMode" class="config-section media-parameters">
        <div class="section-label">
          <Images v-if="definition.id === 'image-generation'" :size="15" />
          <Video v-else-if="definition.id === 'video-generation'" :size="15" />
          <Box v-else :size="15" />
          生成参数
        </div>
        <template v-if="definition.id === 'image-generation'">
          <label class="control-field">
            <span>图片尺寸</span>
            <input
              data-testid="media-size"
              list="ai-media-size-options"
              maxlength="9"
              :placeholder="isOpenAiImageModel ? '例如 1024x1024' : '例如 2K 或 1024x1024'"
              :value="configuration.mediaSize"
              :disabled="disabled"
              @input="update('mediaSize', targetValue($event))"
            />
            <datalist id="ai-media-size-options">
              <option v-for="size in imageSizePresets" :key="size" :value="size"></option>
            </datalist>
            <div v-if="imageSizePresets.length > 0" class="size-preset-chips">
              <button
                v-for="size in imageSizePresets"
                :key="size"
                type="button"
                class="size-preset-chip tabular-nums"
                :class="{ active: configuration.mediaSize === size }"
                :disabled="disabled"
                @click="update('mediaSize', size)"
              >
                {{ size }}
              </button>
            </div>
            <small v-if="isOpenAiImageModel">
              支持 1024x1024（正方形）、1536x1024（横版）、1024x1536（竖版），默认输出无水印 PNG
            </small>
            <small v-else>兼容 {{ imageSizePresets.join("、") }}；也可输入 512–4096 的宽x高</small>
          </label>
          <label v-if="!isOpenAiImageModel" class="control-field">
            <span>水印</span>
            <select
              data-testid="media-watermark"
              :value="
                configuration.mediaWatermark === null
                  ? 'default'
                  : String(configuration.mediaWatermark)
              "
              :disabled="disabled"
              @change="update('mediaWatermark', watermarkValue($event))"
            >
              <option value="true">添加水印</option>
              <option value="false">不添加水印</option>
              <option value="default">供应商默认</option>
            </select>
          </label>
        </template>
        <template v-else-if="definition.id === 'video-generation'">
          <div class="compact-field-grid">
            <label class="control-field">
              <span>视频清晰度</span>
              <select
                data-testid="media-resolution"
                :value="configuration.mediaResolution"
                :disabled="disabled"
                @change="update('mediaResolution', resolutionValue($event))"
              >
                <option value="480p">480p</option>
                <option value="720p">720p</option>
                <option value="1080p">1080p</option>
              </select>
            </label>
            <label class="control-field">
              <span>画面比例</span>
              <select
                data-testid="media-ratio"
                :value="configuration.mediaRatio"
                :disabled="disabled"
                @change="update('mediaRatio', mediaRatioValue($event))"
              >
                <option value="adaptive">自适应</option>
                <option v-for="ratio in ['1:1', '4:3', '3:4', '16:9', '9:16', '21:9']" :key="ratio">
                  {{ ratio }}
                </option>
              </select>
            </label>
          </div>
          <label class="control-field">
            <span>视频时长（秒）</span>
            <input
              data-testid="media-duration"
              type="number"
              :min="videoDuration.minimum"
              :max="videoDuration.maximum"
              step="1"
              :value="configuration.mediaDuration"
              :disabled="disabled"
              @input="update('mediaDuration', inputTarget($event).valueAsNumber)"
            />
            <small v-if="videoDuration.modelKnown">
              当前模型支持 {{ videoDuration.minimum }}–{{ videoDuration.maximum }} 秒
            </small>
            <small v-else>具体时长范围请以所选模型的要求为准</small>
          </label>
          <div class="compact-field-grid">
            <label class="control-field">
              <span>随机种子</span>
              <input
                data-testid="media-seed"
                type="number"
                min="-1"
                max="2147483647"
                step="1"
                placeholder="供应商默认"
                :value="configuration.mediaSeed ?? ''"
                :disabled="disabled"
                @input="update('mediaSeed', nullableInteger($event))"
              />
            </label>
            <label class="control-field">
              <span>水印</span>
              <select
                data-testid="media-watermark"
                :value="
                  configuration.mediaWatermark === null
                    ? 'default'
                    : String(configuration.mediaWatermark)
                "
                :disabled="disabled"
                @change="update('mediaWatermark', watermarkValue($event))"
              >
                <option value="true">添加水印</option>
                <option value="false">不添加水印</option>
                <option value="default">供应商默认</option>
              </select>
            </label>
          </div>
        </template>
        <label v-else class="control-field">
          <span>输入图片 HTTPS URL</span>
          <input
            data-testid="media-input-image-url"
            type="url"
            maxlength="2048"
            placeholder="https://example.com/source.png"
            :value="configuration.mediaInputImageUrl"
            :disabled="disabled"
            @input="update('mediaInputImageUrl', targetValue($event))"
          />
          <small>首版使用固定中等细分与 GLB 格式，只接收可公开访问的 HTTPS 图片</small>
        </label>
        <small class="section-help"
          >媒体任务提交后异步处理；切换测试类型只停止本页跟踪，不会取消或重复生成。</small
        >
      </section>

      <section v-if="embeddingMode" class="config-section embedding-parameters">
        <div class="section-label"><ImageIcon :size="16" />向量输入</div>
        <div class="segmented-control" data-testid="embedding-input-type">
          <button
            type="button"
            :class="{ active: configuration.embeddingInputType === 'text' }"
            :disabled="disabled"
            @click="selectEmbeddingInputType('text')"
          >
            文本
          </button>
          <button
            type="button"
            :class="{ active: configuration.embeddingInputType === 'image' }"
            :disabled="disabled"
            @click="selectEmbeddingInputType('image')"
          >
            图片
          </button>
        </div>
        <div v-if="configuration.embeddingInputType === 'image'" class="upload-control">
          <input
            id="ai-test-embedding-file"
            data-testid="embedding-image-file"
            class="visually-hidden"
            type="file"
            accept="image/png,image/jpeg,image/webp"
            :disabled="disabled"
            @change="chooseImage"
          />
          <label
            class="button upload-button"
            for="ai-test-embedding-file"
            :aria-disabled="disabled"
          >
            <Upload :size="16" />选择 PNG、JPG 或 WebP
          </label>
          <div v-if="configuration.uploadedImage" class="upload-summary">
            <img :src="configuration.uploadedImage.dataUrl" alt="待转换向量的图片预览" />
            <span>
              <strong>{{ configuration.uploadedImage.name }}</strong>
              <small>
                {{ configuration.uploadedImage.width }} × {{ configuration.uploadedImage.height }} ·
                {{ Math.ceil(configuration.uploadedImage.size / 1024) }} KB
              </small>
            </span>
            <button
              class="icon-button"
              type="button"
              aria-label="移除向量图片"
              :disabled="disabled"
              @click="update('uploadedImage', undefined)"
            >
              <X :size="16" />
            </button>
          </div>
          <small>图片在浏览器校验后以 data URL 发送，文件不超过 1.5 MB</small>
        </div>
        <p v-if="selectedEmbeddingProtocol === 'openai-text'" class="section-help">
          当前模型使用标准 OpenAI /embeddings 文本向量接口，仅发送纯文本并按模型原生维度输出。
        </p>
        <p v-else-if="selectedEmbeddingProtocol === 'ark-text'" class="section-help">
          当前模型使用方舟文本向量接口，仅发送纯文本；向量维度与高级选项由服务端接口决定。
        </p>
        <label v-if="selectedEmbeddingProtocol === 'ark-multimodal'" class="control-field">
          <span>向量维度</span>
          <select
            data-testid="embedding-dimensions"
            :value="configuration.embeddingDimensions"
            :disabled="disabled"
            @change="update('embeddingDimensions', embeddingDimensionsValue($event))"
          >
            <option :value="1024">1024</option>
            <option :value="2048">2048</option>
          </select>
        </label>
        <label
          v-if="selectedEmbeddingProtocol === 'ark-multimodal'"
          class="switch-field"
          :class="{ disabled }"
        >
          <span><strong>返回稀疏向量</strong><small>同时返回非零索引与对应值</small></span>
          <input
            data-testid="embedding-sparse"
            type="checkbox"
            :checked="configuration.embeddingSparse"
            :disabled="disabled"
            @change="update('embeddingSparse', inputTarget($event).checked)"
          />
        </label>
        <label
          v-if="selectedEmbeddingProtocol === 'ark-multimodal'"
          class="switch-field"
          :class="{ disabled }"
        >
          <span><strong>返回多向量</strong><small>由支持该能力的模型返回分段向量</small></span>
          <input
            data-testid="embedding-multi-vector"
            type="checkbox"
            :checked="configuration.embeddingMultiVector"
            :disabled="disabled"
            @change="update('embeddingMultiVector', inputTarget($event).checked)"
          />
        </label>
        <label v-if="selectedEmbeddingProtocol === 'ark-multimodal'" class="control-field">
          <span>向量指令</span>
          <textarea
            data-testid="embedding-instructions"
            rows="3"
            placeholder="可选，例如：用于中文语义检索"
            :value="configuration.embeddingInstructions"
            :disabled="disabled"
            @input="update('embeddingInstructions', targetValue($event))"
          ></textarea>
        </label>
        <p v-if="uploadError" class="field-error" role="alert">{{ uploadError }}</p>
      </section>

      <section v-if="chatMode" class="config-section">
        <div class="section-label"><MessageSquareText :size="16" />对话上下文</div>
        <label class="switch-field" :class="{ disabled }">
          <span>
            <strong>携带上下文</strong>
            <small>当前 {{ contextTurnCount }} 轮有效对话</small>
          </span>
          <input
            data-testid="test-context-enabled"
            type="checkbox"
            :checked="configuration.contextEnabled"
            :disabled="disabled"
            @change="update('contextEnabled', inputTarget($event).checked)"
          />
        </label>
        <label class="control-field">
          <span>系统提示</span>
          <textarea
            data-testid="test-system-prompt"
            rows="4"
            maxlength="1000000"
            placeholder="可选，为模型设定角色和回答要求"
            :value="configuration.system"
            :disabled="disabled"
            @input="update('system', targetValue($event))"
          ></textarea>
          <small>作为请求中的第一条消息发送一次</small>
        </label>
      </section>

      <section v-if="definition.id === 'vision'" class="config-section">
        <div class="section-label"><ImageIcon :size="16" />当前图片</div>
        <div class="segmented-control" data-testid="test-image-source">
          <button
            type="button"
            :class="{ active: configuration.imageSource === 'url' }"
            :disabled="disabled"
            @click="update('imageSource', 'url')"
          >
            HTTPS URL
          </button>
          <button
            type="button"
            :class="{ active: configuration.imageSource === 'upload' }"
            :disabled="disabled"
            @click="update('imageSource', 'upload')"
          >
            本地上传
          </button>
        </div>
        <label v-if="configuration.imageSource === 'url'" class="control-field">
          <span>图片 HTTPS URL</span>
          <input
            data-testid="test-image-url"
            type="url"
            maxlength="10000"
            placeholder="https://example.com/image.png"
            :value="configuration.imageUrl"
            :disabled="disabled"
            @input="update('imageUrl', targetValue($event))"
          />
        </label>
        <div v-else class="upload-control">
          <input
            id="ai-test-image-file"
            data-testid="test-image-file"
            class="visually-hidden"
            type="file"
            accept="image/png,image/jpeg,image/webp"
            :disabled="disabled"
            @change="chooseImage"
          />
          <label class="button upload-button" for="ai-test-image-file" :aria-disabled="disabled">
            <Upload :size="16" />选择 PNG、JPG 或 WebP
          </label>
          <div v-if="configuration.uploadedImage" class="upload-summary">
            <img :src="configuration.uploadedImage.dataUrl" alt="待识别图片预览" />
            <span>
              <strong>{{ configuration.uploadedImage.name }}</strong>
              <small>
                {{ configuration.uploadedImage.width }} × {{ configuration.uploadedImage.height }} ·
                {{ Math.ceil(configuration.uploadedImage.size / 1024) }} KB
              </small>
            </span>
            <button
              class="icon-button"
              type="button"
              aria-label="移除图片"
              :disabled="disabled"
              @click="update('uploadedImage', undefined)"
            >
              <X :size="16" />
            </button>
          </div>
          <small>文件不超过 1.5 MB，并校验真实格式与尺寸</small>
        </div>
        <label class="control-field">
          <span>图片精度</span>
          <select
            data-testid="test-image-detail"
            :value="configuration.detail"
            :disabled="disabled"
            @change="update('detail', detailValue($event))"
          >
            <option value="auto">自动</option>
            <option value="low">低精度</option>
            <option value="high">高精度</option>
          </select>
          <small>携带上下文时，后续追问会再次发送本轮图片</small>
        </label>
        <p v-if="uploadError" class="field-error" role="alert">{{ uploadError }}</p>
      </section>

      <p v-if="firstConfigurationIssue()" class="field-error" role="alert">
        {{ firstConfigurationIssue() }}
      </p>
    </div>

    <footer class="configuration-footer">
      <button class="button secondary" type="button" :disabled="disabled" @click="emit('reset')">
        <RotateCcw :size="16" />重置配置
      </button>
    </footer>
  </aside>
</template>
