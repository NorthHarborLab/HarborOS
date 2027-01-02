<script setup lang="ts">
import type {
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
  conflict: boolean;
  feedback: string;
  providerSecretRecords: string[];
  providerSecretRecordsError: string;
  providerSecretRecordsLoading: boolean;
}>();
const emit = defineEmits<{
  cancel: [];
  save: [row: SettingsRow];
  refreshConflict: [];
  refreshProviderSecretRecords: [];
}>();

const provider = reactive<DesktopAiProvider>(providerDefaults());
const model = reactive<DesktopAiModel>(modelDefaults());
const initial = ref("");
const tokenPricingValid = ref(true);
const mediaPricingValid = ref(true);
const embeddingPricingValid = ref(true);
const pricingValid = computed(
  () => tokenPricingValid.value && mediaPricingValid.value && embeddingPricingValid.value,
);

const editing = computed(() => props.row !== undefined);
const title = computed(() => {
  const action = !props.editable && editing.value ? "查看" : editing.value ? "编辑" : "新建";
  if (props.section === "models") return `${action}模型`;
  return `${action}供应商`;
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
  if (!editing.value && props.existingIdentities.includes(identity(current.value)))
    messages.push("该标识已存在");
  return messages;
});

watch(
  () => props.open,
  (open) => {
    if (!open) return;
    tokenPricingValid.value = true;
    mediaPricingValid.value = true;
    embeddingPricingValid.value = true;
    if (props.section === "models") {
      copy(model, (props.row as DesktopAiModel) ?? modelDefaults());
      if (!props.row) changeModelProvider();
    } else copy(provider, (props.row as DesktopAiProvider) ?? providerDefaults());
    initial.value = JSON.stringify(current.value);
  },
  { immediate: true },
);
watch(mediaModel, (enabled) => {
  if (!enabled) mediaPricingValid.value = true;
});
watch(embeddingModel, (enabled) => {
  if (!enabled) embeddingPricingValid.value = true;
});
watch(speechModel, (enabled) => {
  if (enabled) tokenPricingValid.value = true;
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
  tokenPricingValid.value = true;
  mediaPricingValid.value = true;
  embeddingPricingValid.value = true;
  const value = JSON.parse(initial.value) as SettingsRow;
  if (props.section === "models") copy(model, value as DesktopAiModel);
  else copy(provider, value as DesktopAiProvider);
}

function submit(): void {
  if (errors.value.length > 0 || !pricingValid.value) return;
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
    :title="title"
    :show-reset="editable"
    :confirm-disabled="!editable || errors.length > 0 || !pricingValid"
    @cancel="emit('cancel')"
    @reset="reset"
    @confirm="submit"
  >
    <div v-if="conflict" class="conflict-banner" role="alert">
      <div>
        <strong>配置已被其他管理员更新</strong>
        <span>当前草稿仍然保留。刷新最新版本并检查差异后，可以再次保存</span>
      </div>
      <button class="button" type="button" :disabled="saving" @click="emit('refreshConflict')">
        刷新最新版本
      </button>
    </div>
    <div v-else-if="feedback" class="save-feedback" role="alert">
      {{ feedback }}
    </div>

    <fieldset class="editor-fields" :disabled="!editable">
      <div v-if="section === 'providers'" class="form-grid desktop-form-grid">
        <label class="field">
          <span>供应商代码</span>
          <input
            v-model.trim="provider.code"
            name="code"
            :disabled="editing"
            autocomplete="off"
            required
          />
          <small>创建后不可更改，用于模型归属与引用</small>
        </label>
        <label class="field">
          <span>显示名称</span>
          <input
            v-model.trim="provider.displayName"
            name="displayName"
            autocomplete="off"
            placeholder="例如：OpenAI 主账号"
          />
        </label>
        <label class="field wide desktop-form-field-full">
          <span>基础地址</span>
          <input v-model.trim="provider.baseUrl" name="baseUrl" type="url" required />
          <small v-if="provider.protocol === 'ark'"
            >火山方舟使用 https://ark.cn-beijing.volces.com/</small
          >
          <small v-else-if="provider.protocol === 'dashscope'">
            阿里云百炼使用 https://dashscope.aliyuncs.com/ 或国际站地址
          </small>
          <small v-else-if="speechProvider"
            >火山语音使用 https://openspeech.bytedance.com/，密钥需已开通对应语音资源</small
          >
          <small v-else>
            填写包含 API 基础路径的地址，例如 https://api.openai.com/v1；系统会追加调用路径
          </small>
        </label>
        <label class="field">
          <span>协议</span>
          <select v-model="provider.protocol" name="protocol" @change="changeProviderProtocol">
            <option value="openai-compatible">OpenAI 兼容</option>
            <option value="ark">火山方舟</option>
            <option value="dashscope">阿里云百炼</option>
            <option value="volcengine-speech">火山语音</option>
          </select>
        </label>
        <div class="field secret-record-field">
          <span>API Key 密钥记录</span>
          <div class="secret-record-control">
            <select
              v-model="provider.secretReference"
              name="secretReference"
              aria-label="API Key 密钥记录"
              :disabled="providerSecretRecordsLoading"
              required
            >
              <option v-if="!provider.secretReference" disabled :value="null">
                请选择密钥记录
              </option>
              <option v-for="path in selectableSecretRecords" :key="path" :value="path">
                {{ path }}
              </option>
            </select>
            <button
              class="button secret-record-refresh"
              type="button"
              :disabled="providerSecretRecordsLoading || saving"
              aria-label="刷新 API Key 密钥记录"
              @click="emit('refreshProviderSecretRecords')"
            >
              <RefreshCw :size="14" :class="{ spinning: providerSecretRecordsLoading }" />
              {{ providerSecretRecordsLoading ? "加载中" : "刷新" }}
            </button>
          </div>
          <small>在“密钥管理 → 服务密钥”中创建记录并填写固定字段 apiKey，再返回此处刷新</small>
          <small
            v-if="
              provider.secretReference && !providerSecretRecords.includes(provider.secretReference)
            "
          >
            当前引用不在最新目录中，本次不修改即可继续保留
          </small>
          <small v-if="providerSecretRecordsError" class="form-error" role="alert">
            密钥记录加载失败：{{ providerSecretRecordsError }}，请稍后刷新重试
          </small>
        </div>
        <label class="field">
          <span>请求超时（秒）</span>
          <input
            v-model.number="provider.timeoutSeconds"
            name="timeoutSeconds"
            type="number"
            min="1"
            max="240"
            :disabled="speechProvider"
          />
          <small v-if="speechProvider">语音合成当前使用固定 120 秒超时</small>
        </label>
        <label v-if="!speechProvider" class="field">
          <span>Data Image 上限（字节）</span>
          <input
            v-model.number="provider.maxDataImageBytes"
            name="maxDataImageBytes"
            type="number"
            min="1"
            max="1500000"
          />
        </label>
        <div class="field switch-field">
          <span>运行状态</span>
          <label
            ><input
              v-model="provider.enabled"
              name="enabled"
              class="switch"
              type="checkbox"
            />启用供应商</label
          >
        </div>
        <div v-if="!speechProvider" class="field switch-field">
          <span>测试端点</span>
          <label>
            <input
              v-model="provider.allowInsecureHttp"
              name="allowInsecureHttp"
              class="switch"
              type="checkbox"
            />允许受控 HTTP
          </label>
          <small>仍受服务端全局安全开关限制</small>
        </div>
      </div>

      <div v-else class="form-grid desktop-form-grid">
        <label class="field">
          <span>逻辑模型 ID</span>
          <input
            v-model.trim="model.id"
            name="id"
            :disabled="editing"
            autocomplete="off"
            required
          />
          <small>调用方与测试台引用的稳定标识，创建后不可更改</small>
        </label>
        <label class="field">
          <span>所属供应商</span>
          <select v-model="model.provider" name="provider" required @change="changeModelProvider">
            <option disabled value="">选择已接入供应商</option>
            <option v-if="missingSelectedProvider" :value="model.provider">
              {{ model.provider }}
            </option>
            <option v-for="item in providers" :key="item.code" :value="item.code">
              {{ item.displayName || item.code }} · {{ item.code }}
            </option>
          </select>
        </label>
        <label class="field">
          <span>上游模型 ID</span>
          <input v-model.trim="model.upstreamModel" name="upstreamModel" maxlength="200" required />
          <small v-if="speechModel">语音资源标识，当前支持 seed-tts-2.0</small>
          <small v-else>发送给供应商接口的真实模型标识</small>
        </label>
        <label v-if="!speechModel" class="field">
          <span>输出上限参数</span>
          <select v-model="maxOutputTokenParameter" name="maxOutputTokenParameter">
            <option value="max_tokens">标准兼容（max_tokens）</option>
            <option value="max_completion_tokens">新版 OpenAI（max_completion_tokens）</option>
          </select>
          <small>用于兼容供应商 API 限制输出 Token；默认使用新版 OpenAI 参数</small>
        </label>
        <div class="field wide desktop-form-field-full">
          <span>模型能力</span>
          <CapabilitiesInput v-model="model.capabilities" :disabled="speechModel" />
        </div>
        <label v-if="embeddingModel && selectedProviderProtocol === 'ark'" class="field">
          <span>向量接口协议</span>
          <select
            v-model="embeddingProtocol"
            name="embeddingProtocol"
            data-testid="embedding-protocol"
          >
            <option value="">兼容多模态（旧配置）</option>
            <option value="ark-text">方舟文本向量（/api/v3/embeddings）</option>
            <option value="ark-multimodal">方舟多模态向量</option>
          </select>
          <small>文本协议仅接受纯文本，不发送维度、指令、稀疏或多向量参数</small>
        </label>
        <div v-else-if="embeddingModel" class="field">
          <span>向量接口协议</span>
          <input value="OpenAI 标准文本向量（/embeddings）" readonly />
          <small>固定调用标准 OpenAI /embeddings 文本向量接口并按模型原生维度返回</small>
        </div>
        <label class="field">
          <span>每身份最大并发</span>
          <input
            v-model.number="model.maxConcurrent"
            name="maxConcurrent"
            type="number"
            min="1"
            max="1000"
          />
          <small>每个调用身份单独计算并发分区</small>
        </label>
        <label class="field">
          <span>每身份每分钟请求</span>
          <input
            v-model.number="model.requestsPerMinute"
            name="requestsPerMinute"
            type="number"
            min="1"
            max="100000"
          />
          <small>每个调用身份单独计算 RPM 分区</small>
        </label>
        <div class="field switch-field">
          <span>运行状态</span>
          <label
            ><input
              v-model="model.enabled"
              name="modelEnabled"
              class="switch"
              type="checkbox"
            />启用模型</label
          >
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
          @valid="tokenPricingValid = $event"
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
          @valid="embeddingPricingValid = $event"
        />
        <ModelPricingEditor
          v-if="mediaModel && pricingReadable"
          class="desktop-form-field-full"
          :items="model.pricing ?? []"
          :kinds="modelMediaPricingKinds"
          :protocol="selectedProviderProtocol"
          :disabled="!pricingEditable"
          @add="addPrice"
          @patch="patchPrice"
          @remove="model.pricing?.splice($event, 1)"
          @valid="mediaPricingValid = $event"
        />
      </div>

      <ul v-if="editable && errors.length" class="validation-summary" role="alert">
        <li v-for="message in errors" :key="message">{{ message }}</li>
      </ul>
    </fieldset>
  </FormModal>
</template>
