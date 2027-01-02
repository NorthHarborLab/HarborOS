<script setup lang="ts">
import type {
  AppFeedbackController,
  DesktopAiModel,
  DesktopAiPrice,
  DesktopAiProvider,
  DesktopAiTokenInputTier,
  DesktopAiTokenPricing,
  DesktopAiTokenPricingTimeOfUse,
} from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { RefreshCw } from "lucide-vue-next";
import { computed, reactive, ref, watch } from "vue";
import {
  displayedMaxOutputTokenParameter,
  hasCapability,
  identity,
  mediaPricingKinds,
  tokenPricingForMode,
  tokenPricingWithInputTiers,
  validateModel,
  validateProvider,
} from "../definitions/settingsRules";
import type { SettingsRow, SettingsSection } from "../definitions/types";
import { t } from "../i18n";
import CapabilitiesInput from "./CapabilitiesInput.vue";
import EmbeddingPricingEditor from "./EmbeddingPricingEditor.vue";
import ModelPricingEditor from "./ModelPricingEditor.vue";
import SpeechSettingsEditor from "./SpeechSettingsEditor.vue";
import TokenPricingEditor from "./TokenPricingEditor.vue";

const props = defineProps<{
  open: boolean;
  section: SettingsSection;
  row?: SettingsRow;
  defaultProviderCode?: string;
  providers: DesktopAiProvider[];
  existingIdentities: string[];
  saving: boolean;
  editable: boolean;
  pricingReadable: boolean;
  pricingEditable: boolean;
  feedback: AppFeedbackController;
  providerSecretRecords: string[];
  providerSecretRecordsLoading: boolean;
}>();
const emit = defineEmits<{
  cancel: [];
  save: [row: SettingsRow];
  refreshProviderSecretRecords: [];
}>();

const provider = reactive<DesktopAiProvider>(providerDefaults());
const model = reactive<DesktopAiModel>(modelDefaults());
const initial = ref("");
const mediaPricingErrors = ref<string[]>([]);

const editing = computed(() => props.row !== undefined);
const title = computed(() => {
  if (props.section === "models") {
    if (!props.editable && editing.value) return t("viewModelTitle");
    return editing.value ? t("editModelTitle") : t("createModelTitle");
  }
  if (!props.editable && editing.value) return t("viewProvider");
  return editing.value ? t("editProvider") : t("createProviderTitle");
});
const current = computed<SettingsRow>(() => {
  if (props.section === "models") return model;
  return provider;
});
const modelMediaPricingKinds = computed(() => mediaPricingKinds(model.capabilities));
const mediaModel = computed(() => modelMediaPricingKinds.value.length > 0);
const embeddingModel = computed(() => hasCapability(model.capabilities, "Embedding"));
const speechProvider = computed(() => provider.protocol === "volcengine-speech");
const selectedProviderProtocol = computed(
  () => props.providers.find((item) => item.code === model.provider)?.protocol,
);
const speechModel = computed(() => selectedProviderProtocol.value === "volcengine-speech");
const missingSelectedProvider = computed(
  () => Boolean(model.provider) && !props.providers.some((item) => item.code === model.provider),
);
const embeddingProtocol = computed({
  get: () => model.embeddingProtocol ?? "",
  set: (value: "" | "ark-multimodal" | "ark-text") => {
    model.embeddingProtocol = value || null;
  },
});
const maxOutputTokenParameter = computed({
  get: () => displayedMaxOutputTokenParameter(model.maxOutputTokenParameter),
  set: (value: NonNullable<DesktopAiModel["maxOutputTokenParameter"]>) => {
    model.maxOutputTokenParameter = value;
  },
});
const selectableSecretRecords = computed(() => {
  const records = [...props.providerSecretRecords];
  const currentRecord = provider.secretReference?.trim();
  if (currentRecord && !records.includes(currentRecord)) records.unshift(currentRecord);
  return records;
});
const errors = computed(() => {
  const messages =
    props.section === "models"
      ? validateModel(model, props.providers)
      : validateProvider(provider, !editing.value);
  if (!editing.value && props.existingIdentities.includes(identity(current.value))) {
    messages.push(t("errDuplicateIdentity"));
  }
  if (props.section === "models" && mediaModel.value && props.pricingReadable) {
    messages.push(...mediaPricingErrors.value);
  }
  return messages;
});

watch(
  () => props.open,
  (open) => {
    if (!open) return;
    mediaPricingErrors.value = [];
    if (props.section === "models") {
      copy(model, (props.row as DesktopAiModel) ?? modelDefaults());
      if (!props.row) changeModelProvider();
    } else {
      copy(provider, (props.row as DesktopAiProvider) ?? providerDefaults());
    }
    initial.value = JSON.stringify(current.value);
  },
  { immediate: true },
);
watch(mediaModel, (enabled) => {
  if (!enabled) mediaPricingErrors.value = [];
});

function changeProviderProtocol(): void {
  if (speechProvider.value) {
    provider.baseUrl = "https://openspeech.bytedance.com/";
    provider.capabilities = "SpeechSynthesis";
    provider.allowInsecureHttp = false;
    provider.timeoutSeconds = 120;
  } else if (hasCapability(provider.capabilities, "SpeechSynthesis")) {
    provider.capabilities = "Text, Streaming";
    provider.baseUrl = "";
  }
}

function changeModelProvider(): void {
  if (speechModel.value) {
    model.capabilities = "SpeechSynthesis";
    model.upstreamModel = "seed-tts-2.0";
    model.speech ??= { voices: [{ id: "zh_female_vv_uranus_bigtts", name: "Vivi 2.0" }] };
    model.tokenPricing = null;
    model.pricing = [];
    model.embeddingPricing = null;
    model.embeddingProtocol = null;
  } else if (hasCapability(model.capabilities, "SpeechSynthesis")) {
    model.capabilities = "Text, Streaming";
    model.upstreamModel = "";
    delete model.speech;
  }
  if (selectedProviderProtocol.value === "openai-compatible") {
    model.embeddingProtocol = null;
  }
}

function providerDefaults(): DesktopAiProvider {
  return {
    allowInsecureHttp: false,
    baseUrl: "",
    capabilities: "Text, Streaming",
    code: "",
    displayName: "",
    enabled: true,
    maxDataImageBytes: 1_500_000,
    protocol: "openai-compatible",
    secretReference: null,
    timeoutSeconds: 90,
  };
}

function modelDefaults(): DesktopAiModel {
  const preferredProvider =
    props.defaultProviderCode &&
    props.providers.some((item) => item.code === props.defaultProviderCode)
      ? props.defaultProviderCode
      : (props.providers[0]?.code ?? "");
  return {
    capabilities: "Text, Streaming",
    embeddingPricing: null,
    embeddingProtocol: null,
    enabled: true,
    id: "",
    maxConcurrent: 2,
    maxOutputTokenParameter: "max_completion_tokens",
    pricing: [],
    provider: preferredProvider,
    requestsPerMinute: 60,
    tokenPricing: null,
    upstreamModel: "",
  };
}

function copy<T extends object>(target: T, value: T): void {
  for (const key of Object.keys(target) as Array<keyof T>) delete target[key];
  Object.assign(target, JSON.parse(JSON.stringify(value)) as T);
}

function reset(): void {
  mediaPricingErrors.value = [];
  const value = JSON.parse(initial.value) as SettingsRow;
  if (props.section === "models") copy(model, value as DesktopAiModel);
  else copy(provider, value as DesktopAiProvider);
}

async function submit(): Promise<void> {
  if (!props.editable) return;
  if (errors.value.length > 0) {
    await props.feedback.tip.error(errors.value[0]!);
    return;
  }
  const value = JSON.parse(JSON.stringify(current.value)) as SettingsRow;
  if ("code" in value) Reflect.deleteProperty(value, "apiKey");
  if ("id" in value && mediaPricingKinds(value.capabilities).length === 0) delete value.pricing;
  if ("id" in value && !hasCapability(value.capabilities, "Embedding")) {
    delete value.embeddingProtocol;
    delete value.embeddingPricing;
  }
  emit("save", value);
}

function toggleTokenPricing(enabled: boolean): void {
  model.tokenPricing = enabled
    ? {
        currency: "USD",
        inputCacheHitPerMillion: "",
        inputCacheMissPerMillion: "",
        outputPerMillion: "",
      }
    : null;
}

function toggleEmbeddingPricing(enabled: boolean): void {
  model.embeddingPricing = enabled
    ? { currency: "USD", imagePerMillion: "", textPerMillion: "" }
    : null;
}

function patchEmbeddingPricing(
  key: keyof NonNullable<DesktopAiModel["embeddingPricing"]>,
  value: string,
): void {
  if (!model.embeddingPricing) return;
  model.embeddingPricing = { ...model.embeddingPricing, [key]: value };
}

function patchTokenPricing(key: keyof DesktopAiTokenPricing, value: string): void {
  if (!model.tokenPricing) return;
  model.tokenPricing = { ...model.tokenPricing, [key]: value };
}

function patchTokenPricingSchedule(value: DesktopAiTokenPricingTimeOfUse): void {
  if (!model.tokenPricing) return;
  model.tokenPricing = { ...model.tokenPricing, timeOfUse: value };
}

function patchTokenPricingTiers(value: DesktopAiTokenInputTier[]): void {
  if (!model.tokenPricing) return;
  model.tokenPricing = tokenPricingWithInputTiers(model.tokenPricing, value);
}

function changeTokenPricingMode(mode: "fixed" | "scheduled" | "tiered"): void {
  if (!model.tokenPricing) return;
  model.tokenPricing = tokenPricingForMode(model.tokenPricing, mode);
}

function patchPrice(
  index: number,
  key: keyof DesktopAiPrice,
  value: DesktopAiPrice[keyof DesktopAiPrice],
): void {
  const prices = model.pricing ?? (model.pricing = []);
  prices[index] = { ...prices[index]!, [key]: value };
}

function addPrice(): void {
  const imageOnly =
    modelMediaPricingKinds.value.length === 1 && modelMediaPricingKinds.value[0] === "image";
  const openAiImage = imageOnly && selectedProviderProtocol.value === "openai-compatible";
  (model.pricing ?? (model.pricing = [])).push({
    currency: openAiImage ? "USD" : "CNY",
    matchParameters: {},
    model: model.upstreamModel,
    unit: imageOnly && !openAiImage ? "requests" : "output_tokens",
    unitPrice: "0",
    unitQuantity: imageOnly && !openAiImage ? "1" : "1000000",
  });
}
</script>

<template>
  <FormModal
    :open="open"
    :busy="saving"
    :busy-text="t('processingBusy')"
    :title="title"
    :confirm-text="t('saveAction')"
    :show-reset="editable"
    :confirm-disabled="!editable"
    @cancel="emit('cancel')"
    @reset="reset"
    @confirm="submit"
  >
    <fieldset class="editor-fields" :disabled="!editable">
      <div v-if="section === 'providers'" class="form-grid desktop-form-grid">
        <label class="field">
          <span>{{ t("fieldProviderCode") }}</span>
          <input
            v-model.trim="provider.code"
            name="code"
            :disabled="editing"
            autocomplete="off"
            required
          />
          <small>{{ t("providerCodeHint") }}</small>
        </label>
        <label class="field">
          <span>{{ t("fieldDisplayName") }}</span>
          <input
            v-model.trim="provider.displayName"
            name="displayName"
            autocomplete="off"
            :placeholder="t('providerDisplayNamePlaceholder')"
          />
        </label>
        <label class="field wide desktop-form-field-full">
          <span>{{ t("fieldBaseUrl") }}</span>
          <input v-model.trim="provider.baseUrl" name="baseUrl" type="url" required />
          <small v-if="provider.protocol === 'ark'">{{ t("baseUrlHintArk") }}</small>
          <small v-else-if="provider.protocol === 'dashscope'">{{
            t("baseUrlHintDashscope")
          }}</small>
          <small v-else-if="speechProvider">{{ t("baseUrlHintSpeech") }}</small>
          <small v-else>{{ t("baseUrlHintDefault") }}</small>
        </label>
        <label class="field">
          <span>{{ t("fieldProtocol") }}</span>
          <select v-model="provider.protocol" name="protocol" @change="changeProviderProtocol">
            <option value="openai-compatible">{{ t("protocolOpenAi") }}</option>
            <option value="ark">{{ t("protocolArk") }}</option>
            <option value="dashscope">{{ t("protocolDashscope") }}</option>
            <option value="volcengine-speech">{{ t("protocolSpeech") }}</option>
          </select>
        </label>
        <div class="field secret-record-field">
          <span>{{ t("fieldSecretRecord") }}</span>
          <div class="secret-record-control">
            <select
              v-model="provider.secretReference"
              name="secretReference"
              :aria-label="t('fieldSecretRecord')"
              :disabled="providerSecretRecordsLoading"
              required
            >
              <option v-if="!provider.secretReference" disabled :value="null">
                {{ t("selectSecretRecordPlaceholder") }}
              </option>
              <option v-for="path in selectableSecretRecords" :key="path" :value="path">
                {{ path }}
              </option>
            </select>
            <button
              class="button secret-record-refresh"
              type="button"
              :disabled="providerSecretRecordsLoading || saving"
              :aria-label="t('refreshSecretRecordAria')"
              @click="emit('refreshProviderSecretRecords')"
            >
              <RefreshCw :size="14" :class="{ spinning: providerSecretRecordsLoading }" />
              {{ providerSecretRecordsLoading ? t("loadingShort") : t("refresh") }}
            </button>
          </div>
          <small>{{ t("secretRecordHint") }}</small>
          <small
            v-if="
              provider.secretReference && !providerSecretRecords.includes(provider.secretReference)
            "
          >
            {{ t("secretRecordMissingNotice") }}
          </small>
        </div>
        <label class="field">
          <span>{{ t("fieldTimeoutSeconds") }}</span>
          <input
            v-model.number="provider.timeoutSeconds"
            name="timeoutSeconds"
            type="number"
            min="1"
            max="240"
            :disabled="speechProvider"
          />
          <small v-if="speechProvider">{{ t("speechFixedTimeoutHint") }}</small>
        </label>
        <label v-if="!speechProvider" class="field">
          <span>{{ t("fieldMaxDataImageBytes") }}</span>
          <input
            v-model.number="provider.maxDataImageBytes"
            name="maxDataImageBytes"
            type="number"
            min="1"
            max="1500000"
          />
        </label>
        <div class="field switch-field">
          <span>{{ t("fieldRuntimeStatus") }}</span>
          <label>
            <input v-model="provider.enabled" name="enabled" class="switch" type="checkbox" />
            {{ t("enableProviderLabel") }}
          </label>
        </div>
        <div v-if="!speechProvider" class="field switch-field">
          <span>{{ t("fieldTestEndpoint") }}</span>
          <label>
            <input
              v-model="provider.allowInsecureHttp"
              name="allowInsecureHttp"
              class="switch"
              type="checkbox"
            />{{ t("allowInsecureHttpLabel") }}
          </label>
          <small>{{ t("allowInsecureHttpHint") }}</small>
        </div>
      </div>

      <div v-else class="form-grid desktop-form-grid">
        <label class="field">
          <span>{{ t("fieldModelId") }}</span>
          <input
            v-model.trim="model.id"
            name="id"
            :disabled="editing"
            autocomplete="off"
            required
          />
          <small>{{ t("modelIdHint") }}</small>
        </label>
        <label class="field">
          <span>{{ t("fieldModelProvider") }}</span>
          <select v-model="model.provider" name="provider" required @change="changeModelProvider">
            <option disabled value="">{{ t("selectProviderOption") }}</option>
            <option v-if="missingSelectedProvider" :value="model.provider">
              {{ model.provider }}
            </option>
            <option v-for="item in providers" :key="item.code" :value="item.code">
              {{ item.displayName || item.code }} · {{ item.code }}
            </option>
          </select>
        </label>
        <label class="field">
          <span>{{ t("fieldUpstreamModel") }}</span>
          <input v-model.trim="model.upstreamModel" name="upstreamModel" maxlength="200" required />
          <small v-if="speechModel">{{ t("upstreamSpeechHint") }}</small>
          <small v-else>{{ t("upstreamDefaultHint") }}</small>
        </label>
        <label v-if="!speechModel" class="field">
          <span>{{ t("fieldMaxOutputTokenParam") }}</span>
          <select v-model="maxOutputTokenParameter" name="maxOutputTokenParameter">
            <option value="max_tokens">{{ t("maxTokensStandardOption") }}</option>
            <option value="max_completion_tokens">{{ t("maxCompletionTokensOption") }}</option>
          </select>
          <small>{{ t("maxOutputTokenParamHint") }}</small>
        </label>
        <div class="field wide desktop-form-field-full">
          <span>{{ t("fieldModelCapabilities") }}</span>
          <CapabilitiesInput v-model="model.capabilities" :disabled="speechModel" />
        </div>
        <label v-if="embeddingModel && selectedProviderProtocol === 'ark'" class="field">
          <span>{{ t("fieldEmbeddingProtocol") }}</span>
          <select
            v-model="embeddingProtocol"
            name="embeddingProtocol"
            data-testid="embedding-protocol"
          >
            <option value="">{{ t("embeddingProtocolCompat") }}</option>
            <option value="ark-text">{{ t("embeddingProtocolArkText") }}</option>
            <option value="ark-multimodal">{{ t("embeddingProtocolArkMultimodal") }}</option>
          </select>
          <small>{{ t("embeddingProtocolArkHint") }}</small>
        </label>
        <div v-else-if="embeddingModel" class="field">
          <span>{{ t("fieldEmbeddingProtocol") }}</span>
          <input :value="t('embeddingProtocolOpenAiValue')" readonly />
          <small>{{ t("embeddingProtocolOpenAiHint") }}</small>
        </div>
        <label class="field">
          <span>{{ t("fieldMaxConcurrent") }}</span>
          <input
            v-model.number="model.maxConcurrent"
            name="maxConcurrent"
            type="number"
            min="1"
            max="1000"
          />
          <small>{{ t("maxConcurrentHint") }}</small>
        </label>
        <label class="field">
          <span>{{ t("fieldRpm") }}</span>
          <input
            v-model.number="model.requestsPerMinute"
            name="requestsPerMinute"
            type="number"
            min="1"
            max="100000"
          />
          <small>{{ t("rpmHint") }}</small>
        </label>
        <div class="field switch-field">
          <span>{{ t("fieldRuntimeStatus") }}</span>
          <label>
            <input v-model="model.enabled" name="modelEnabled" class="switch" type="checkbox" />
            {{ t("enableModelLabel") }}
          </label>
        </div>
        <TokenPricingEditor
          v-if="pricingReadable && !speechModel"
          class="desktop-form-field-full"
          :item="model.tokenPricing"
          :disabled="!pricingEditable"
          @toggle="toggleTokenPricing"
          @patch="patchTokenPricing"
          @patch-schedule="patchTokenPricingSchedule"
          @patch-tiers="patchTokenPricingTiers"
          @mode="changeTokenPricingMode"
        />
        <SpeechSettingsEditor
          v-if="speechModel"
          v-model="model.speech"
          :pricing-readable="pricingReadable"
          :pricing-editable="pricingEditable"
        />
        <EmbeddingPricingEditor
          v-if="embeddingModel && pricingReadable"
          class="desktop-form-field-full"
          :item="model.embeddingPricing"
          :protocol="model.embeddingProtocol"
          :disabled="!pricingEditable"
          @toggle="toggleEmbeddingPricing"
          @patch="patchEmbeddingPricing"
        />
        <ModelPricingEditor
          v-if="mediaModel && pricingReadable"
          class="desktop-form-field-full"
          :items="model.pricing ?? []"
          :kinds="modelMediaPricingKinds"
          :protocol="selectedProviderProtocol"
          :disabled="!pricingEditable"
          :feedback="feedback"
          @add="addPrice"
          @patch="patchPrice"
          @remove="model.pricing?.splice($event, 1)"
          @errors="mediaPricingErrors = $event"
        />
      </div>
    </fieldset>
  </FormModal>
</template>
