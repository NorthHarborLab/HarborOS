<script setup lang="ts">
import { EmptyState, type AppFeedbackController } from "@mistyberry/desktop-sdk";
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
import { computed, watch } from "vue";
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
import {
  isEmbeddingKind,
  isMediaKind,
  isTranslationKind,
  type AiTestCatalog,
  type AiTestConfiguration,
  type AiTestDefinition,
} from "../definitions/testTypes";
import { TRANSLATION_LANGUAGES } from "../definitions/translation";
import { t, translationLanguageLabel } from "../i18n";

const props = defineProps<{
  catalog: AiTestCatalog;
  configuration: AiTestConfiguration;
  contextTurnCount: number;
  definition: AiTestDefinition;
  disabled: boolean;
  feedback: AppFeedbackController;
  selectedEmbeddingProtocol: PlaygroundEmbeddingProtocol;
  thinkingAvailable: boolean;
}>();

const emit = defineEmits<{
  reset: [];
  update: [value: AiTestConfiguration];
}>();

const mediaMode = computed(() => isMediaKind(props.definition.id));
const embeddingMode = computed(() => isEmbeddingKind(props.definition.id));
const translationMode = computed(() => isTranslationKind(props.definition.id));
const chatMode = computed(() => !mediaMode.value && !embeddingMode.value && !translationMode.value);
const activeCandidate = computed(() =>
  selectedCatalogModel(props.catalog, props.configuration.model),
);
const isOpenAiImageModel = computed(
  () =>
    props.definition.id === "image-generation" &&
    activeCandidate.value?.protocol === "openai-compatible",
);
const imageSizePresets = computed(() => {
  const presets = supportedImageSizePresets(props.catalog.candidates, props.configuration.model);
  return isOpenAiImageModel.value ? presets.filter((item) => item.includes("x")) : presets;
});
const videoDuration = computed(() =>
  supportedVideoDurationRange(props.catalog.candidates, props.configuration.model),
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
  try {
    update("uploadedImage", await readUploadedImage(file));
  } catch (reason) {
    await props.feedback.notifyError(reason, t("upload.readFailed"));
  }
}
</script>

<template>
  <aside class="configuration-pane" :aria-label="t('config.ariaLabel')">
    <div class="configuration-scroll">
      <section class="config-section">
        <div class="section-label"><Bot :size="16" />{{ t("config.sectionModel") }}</div>
        <label class="control-field">
          <span>{{ t("config.testModel") }}</span>
          <select
            data-testid="test-model"
            name="model"
            :value="configuration.model"
            :disabled="disabled || catalog.candidates.length === 0"
            @change="update('model', targetValue($event))"
          >
            <option value="auto">{{ t("config.autoFirstAvailable") }}</option>
            <option v-for="model in catalog.candidates" :key="model.id" :value="model.id">
              {{ modelLabel(model) }}
            </option>
          </select>
          <small v-if="catalog.candidates.length" class="tabular-nums">
            {{ t("config.matchingModelCount", { count: catalog.candidates.length }) }}
          </small>
        </label>
        <EmptyState
          v-if="!catalog.candidates.length"
          compact
          icon="lucide:bot"
          :title="t('config.noMatchingModelsTitle')"
          :description="t('issue.noEnabledModel')"
        />
      </section>

      <section v-if="chatMode" class="config-section">
        <div class="section-label">
          <BrainCircuit :size="16" />{{ t("config.sectionGeneration") }}
        </div>
        <label class="switch-field" :class="{ disabled: disabled || !thinkingAvailable }">
          <span>
            <strong>{{ t("config.enableThinking") }}</strong>
            <small v-if="thinkingAvailable">{{ t("config.thinkingSeparateHint") }}</small>
            <small v-else>{{ t("config.thinkingUnsupportedHint") }}</small>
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
            <strong>{{ t("config.sseStream") }}</strong>
            <small>{{
              configuration.transport === "stream"
                ? t("config.sseStreamOnHint")
                : t("config.sseStreamOffHint")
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
          <span>{{ t("config.maxOutputTokens") }}</span>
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
          <small>{{ t("config.maxOutputTokensHint") }}</small>
        </label>
      </section>

      <section v-if="translationMode" class="config-section translation-parameters">
        <div class="section-label">
          <Languages :size="16" />{{ t("config.sectionTranslation") }}
        </div>
        <label class="control-field">
          <span>{{ t("config.sourceLanguage") }}</span>
          <select
            data-testid="test-translation-source"
            :value="configuration.translationSourceLanguage"
            :disabled="disabled"
            @change="update('translationSourceLanguage', targetValue($event))"
          >
            <option value="">{{ t("config.autoDetect") }}</option>
            <option v-for="[code] in TRANSLATION_LANGUAGES" :key="code" :value="code">
              {{ translationLanguageLabel(code) }}
            </option>
          </select>
        </label>
        <label class="control-field">
          <span>{{ t("config.targetLanguage") }}</span>
          <select
            data-testid="test-translation-target"
            :value="configuration.translationTargetLanguage"
            :disabled="disabled"
            required
            @change="update('translationTargetLanguage', targetValue($event))"
          >
            <option disabled value="">{{ t("config.chooseTargetLanguagePlaceholder") }}</option>
            <option v-for="[code] in TRANSLATION_LANGUAGES" :key="code" :value="code">
              {{ translationLanguageLabel(code) }}
            </option>
          </select>
        </label>
        <label class="control-field">
          <span>{{ t("config.maxOutputTokens") }}</span>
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
          <small>{{ t("config.translationMaxTokensHint") }}</small>
        </label>
        <small class="section-help">{{ t("config.translationHelp") }}</small>
      </section>

      <section v-if="mediaMode" class="config-section media-parameters">
        <div class="section-label">
          <Images v-if="definition.id === 'image-generation'" :size="16" />
          <Video v-else-if="definition.id === 'video-generation'" :size="16" />
          <Box v-else :size="16" />
          {{ t("config.sectionMedia") }}
        </div>
        <template v-if="definition.id === 'image-generation'">
          <label class="control-field">
            <span>{{ t("config.imageSize") }}</span>
            <input
              data-testid="media-size"
              list="ai-media-size-options"
              maxlength="9"
              :placeholder="
                isOpenAiImageModel
                  ? t('config.imageSizePlaceholderOpenAi')
                  : t('config.imageSizePlaceholderDefault')
              "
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
            <small v-if="isOpenAiImageModel">{{ t("config.imageSizeOpenAiHint") }}</small>
            <small v-else>
              {{ t("config.imageSizeDefaultHint", { presets: imageSizePresets.join(", ") }) }}
            </small>
          </label>
          <label v-if="!isOpenAiImageModel" class="control-field">
            <span>{{ t("config.watermark") }}</span>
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
              <option value="true">{{ t("config.watermarkOn") }}</option>
              <option value="false">{{ t("config.watermarkOff") }}</option>
              <option value="default">{{ t("config.providerDefault") }}</option>
            </select>
          </label>
        </template>
        <template v-else-if="definition.id === 'video-generation'">
          <div class="compact-field-grid">
            <label class="control-field">
              <span>{{ t("config.videoResolution") }}</span>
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
              <span>{{ t("config.videoRatio") }}</span>
              <select
                data-testid="media-ratio"
                :value="configuration.mediaRatio"
                :disabled="disabled"
                @change="update('mediaRatio', mediaRatioValue($event))"
              >
                <option value="adaptive">{{ t("config.ratioAdaptive") }}</option>
                <option v-for="ratio in ['1:1', '4:3', '3:4', '16:9', '9:16', '21:9']" :key="ratio">
                  {{ ratio }}
                </option>
              </select>
            </label>
          </div>
          <label class="control-field">
            <span>{{ t("config.videoDuration") }}</span>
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
              {{
                t("config.videoDurationKnownHint", {
                  min: videoDuration.minimum,
                  max: videoDuration.maximum,
                })
              }}
            </small>
            <small v-else>{{ t("config.videoDurationUnknownHint") }}</small>
          </label>
          <div class="compact-field-grid">
            <label class="control-field">
              <span>{{ t("config.randomSeed") }}</span>
              <input
                data-testid="media-seed"
                type="number"
                min="-1"
                max="2147483647"
                step="1"
                :placeholder="t('config.providerDefault')"
                :value="configuration.mediaSeed ?? ''"
                :disabled="disabled"
                @input="update('mediaSeed', nullableInteger($event))"
              />
            </label>
            <label class="control-field">
              <span>{{ t("config.watermark") }}</span>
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
                <option value="true">{{ t("config.watermarkOn") }}</option>
                <option value="false">{{ t("config.watermarkOff") }}</option>
                <option value="default">{{ t("config.providerDefault") }}</option>
              </select>
            </label>
          </div>
        </template>
        <label v-else class="control-field">
          <span>{{ t("config.inputImageHttpsUrl") }}</span>
          <input
            data-testid="media-input-image-url"
            type="url"
            maxlength="2048"
            placeholder="https://example.com/source.png"
            :value="configuration.mediaInputImageUrl"
            :disabled="disabled"
            @input="update('mediaInputImageUrl', targetValue($event))"
          />
          <small>{{ t("config.3dInputHint") }}</small>
        </label>
        <small class="section-help">{{ t("config.mediaAsyncHelp") }}</small>
      </section>

      <section v-if="embeddingMode" class="config-section embedding-parameters">
        <div class="section-label"><ImageIcon :size="16" />{{ t("config.sectionEmbedding") }}</div>
        <div class="segmented-control" data-testid="embedding-input-type">
          <button
            type="button"
            :class="{ active: configuration.embeddingInputType === 'text' }"
            :disabled="disabled"
            @click="selectEmbeddingInputType('text')"
          >
            {{ t("config.inputText") }}
          </button>
          <button
            type="button"
            :class="{ active: configuration.embeddingInputType === 'image' }"
            :disabled="disabled"
            @click="selectEmbeddingInputType('image')"
          >
            {{ t("config.inputImage") }}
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
            <Upload :size="16" />{{ t("config.chooseImageFile") }}
          </label>
          <div v-if="configuration.uploadedImage" class="upload-summary">
            <img :src="configuration.uploadedImage.dataUrl" :alt="t('config.embeddingImageAlt')" />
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
              :aria-label="t('config.removeEmbeddingImage')"
              :title="t('config.removeEmbeddingImage')"
              :disabled="disabled"
              @click="update('uploadedImage', undefined)"
            >
              <X :size="16" />
            </button>
          </div>
          <small>{{ t("config.embeddingImageHint") }}</small>
        </div>
        <p v-if="selectedEmbeddingProtocol === 'openai-text'" class="section-help">
          {{ t("config.openaiEmbeddingHelp") }}
        </p>
        <p v-else-if="selectedEmbeddingProtocol === 'ark-text'" class="section-help">
          {{ t("config.arkTextEmbeddingHelp") }}
        </p>
        <label v-if="selectedEmbeddingProtocol === 'ark-multimodal'" class="control-field">
          <span>{{ t("config.embeddingDimensions") }}</span>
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
          <span>
            <strong>{{ t("config.returnSparse") }}</strong>
            <small>{{ t("config.returnSparseHint") }}</small>
          </span>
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
          <span>
            <strong>{{ t("config.returnMultiVector") }}</strong>
            <small>{{ t("config.returnMultiVectorHint") }}</small>
          </span>
          <input
            data-testid="embedding-multi-vector"
            type="checkbox"
            :checked="configuration.embeddingMultiVector"
            :disabled="disabled"
            @change="update('embeddingMultiVector', inputTarget($event).checked)"
          />
        </label>
        <label v-if="selectedEmbeddingProtocol === 'ark-multimodal'" class="control-field">
          <span>{{ t("config.embeddingInstructions") }}</span>
          <textarea
            data-testid="embedding-instructions"
            rows="3"
            :placeholder="t('config.embeddingInstructionsPlaceholder')"
            :value="configuration.embeddingInstructions"
            :disabled="disabled"
            @input="update('embeddingInstructions', targetValue($event))"
          ></textarea>
        </label>
      </section>

      <section v-if="chatMode" class="config-section">
        <div class="section-label">
          <MessageSquareText :size="16" />{{ t("config.sectionContext") }}
        </div>
        <label class="switch-field" :class="{ disabled }">
          <span>
            <strong>{{ t("config.carryContext") }}</strong>
            <small>{{ t("config.contextTurnCount", { count: contextTurnCount }) }}</small>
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
          <span>{{ t("config.systemPrompt") }}</span>
          <textarea
            data-testid="test-system-prompt"
            rows="4"
            maxlength="1000000"
            :placeholder="t('config.systemPromptPlaceholder')"
            :value="configuration.system"
            :disabled="disabled"
            @input="update('system', targetValue($event))"
          ></textarea>
          <small>{{ t("config.systemPromptHint") }}</small>
        </label>
      </section>

      <section v-if="definition.id === 'vision'" class="config-section">
        <div class="section-label">
          <ImageIcon :size="16" />{{ t("config.sectionCurrentImage") }}
        </div>
        <div class="segmented-control" data-testid="test-image-source">
          <button
            type="button"
            :class="{ active: configuration.imageSource === 'url' }"
            :disabled="disabled"
            @click="update('imageSource', 'url')"
          >
            {{ t("config.imageSourceUrl") }}
          </button>
          <button
            type="button"
            :class="{ active: configuration.imageSource === 'upload' }"
            :disabled="disabled"
            @click="update('imageSource', 'upload')"
          >
            {{ t("config.imageSourceUpload") }}
          </button>
        </div>
        <label v-if="configuration.imageSource === 'url'" class="control-field">
          <span>{{ t("config.imageHttpsUrl") }}</span>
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
            <Upload :size="16" />{{ t("config.chooseImageFile") }}
          </label>
          <div v-if="configuration.uploadedImage" class="upload-summary">
            <img :src="configuration.uploadedImage.dataUrl" :alt="t('chat.pendingImageAlt')" />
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
              :aria-label="t('config.removeImage')"
              :title="t('config.removeImage')"
              :disabled="disabled"
              @click="update('uploadedImage', undefined)"
            >
              <X :size="16" />
            </button>
          </div>
          <small>{{ t("config.visionUploadHint") }}</small>
        </div>
        <label class="control-field">
          <span>{{ t("config.imageDetail") }}</span>
          <select
            data-testid="test-image-detail"
            :value="configuration.detail"
            :disabled="disabled"
            @change="update('detail', detailValue($event))"
          >
            <option value="auto">{{ t("config.detailAuto") }}</option>
            <option value="low">{{ t("config.detailLow") }}</option>
            <option value="high">{{ t("config.detailHigh") }}</option>
          </select>
          <small>{{ t("config.detailHint") }}</small>
        </label>
      </section>
    </div>

    <footer class="configuration-footer">
      <button class="button secondary" type="button" :disabled="disabled" @click="emit('reset')">
        <RotateCcw :size="16" />{{ t("config.reset") }}
      </button>
    </footer>
  </aside>
</template>
