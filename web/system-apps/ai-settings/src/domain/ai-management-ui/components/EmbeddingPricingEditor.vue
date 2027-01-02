<script setup lang="ts">
import type { DesktopAiModel } from "@mistyberry/desktop-sdk";
import { computed, ref, watch } from "vue";
import { normalizeTokenPrice, validateEmbeddingPricing } from "../definitions/settingsRules";

type EmbeddingPricing = NonNullable<DesktopAiModel["embeddingPricing"]>;

const props = defineProps<{
  disabled?: boolean;
  item?: EmbeddingPricing | null;
  protocol?: DesktopAiModel["embeddingProtocol"];
}>();
const emit = defineEmits<{
  patch: [key: keyof EmbeddingPricing, value: string];
  toggle: [enabled: boolean];
  valid: [value: boolean];
}>();

const commonCurrencies = ["CNY", "USD", "EUR", "HKD", "JPY", "GBP"] as const;
const customCurrency = ref(false);
const enabled = computed(() => props.item !== null && props.item !== undefined);
const currencySelection = computed(() => {
  if (customCurrency.value) return "custom";
  const currency = props.item?.currency ?? "";
  return isCommonCurrency(currency) ? currency : "custom";
});
const error = computed(() => validateEmbeddingPricing(props.item)[0] ?? "");

watch(
  () => props.item?.currency,
  (currency) => {
    if (currency === undefined) customCurrency.value = false;
    else if (currency) customCurrency.value = !isCommonCurrency(currency);
  },
  { immediate: true },
);
watch(error, (message) => emit("valid", !message), { immediate: true });

function isCommonCurrency(value: string): value is (typeof commonCurrencies)[number] {
  return commonCurrencies.some((currency) => currency === value);
}

function changeCurrency(event: Event): void {
  const value = (event.target as HTMLSelectElement).value;
  customCurrency.value = value === "custom";
  if (!customCurrency.value) emit("patch", "currency", value);
  else if (isCommonCurrency(props.item?.currency ?? "")) emit("patch", "currency", "");
}

function changeCustomCurrency(event: Event): void {
  emit("patch", "currency", (event.target as HTMLInputElement).value.trim().toUpperCase());
}

function patchPrice(key: "imagePerMillion" | "textPerMillion", event: Event): void {
  emit("patch", key, (event.target as HTMLInputElement).value);
}

function normalizePrice(key: "imagePerMillion" | "textPerMillion", event: Event): void {
  emit("patch", key, normalizeTokenPrice((event.target as HTMLInputElement).value));
}
</script>

<template>
  <section
    class="pricing-editor embedding-pricing-editor"
    aria-labelledby="embedding-pricing-title"
  >
    <div class="pricing-heading">
      <div>
        <strong id="embedding-pricing-title">向量成本估算</strong>
        <p>按每百万输入 Tokens 配置上游成本，不在浏览器计算费用</p>
      </div>
      <label class="token-pricing-toggle">
        <input
          :checked="enabled"
          :disabled="disabled"
          class="switch"
          type="checkbox"
          data-testid="embedding-pricing-enabled"
          @change="emit('toggle', ($event.target as HTMLInputElement).checked)"
        />
        启用向量成本估算
      </label>
    </div>

    <div v-if="item" class="token-pricing-fields embedding-pricing-fields">
      <label class="field">
        <span>币种</span>
        <select
          :value="currencySelection"
          :disabled="disabled"
          data-testid="embedding-pricing-currency"
          @change="changeCurrency"
        >
          <option v-for="currency in commonCurrencies" :key="currency" :value="currency">
            {{ currency }}
          </option>
          <option value="custom">其他三位币种</option>
        </select>
      </label>
      <label v-if="customCurrency" class="field">
        <span>自定义币种代码</span>
        <input
          :value="item.currency"
          :disabled="disabled"
          autocomplete="off"
          maxlength="3"
          placeholder="例如 AUD"
          @input="changeCustomCurrency"
        />
      </label>
      <label class="field">
        <span>文本输入价（每百万 Tokens）</span>
        <input
          :value="item.textPerMillion"
          :disabled="disabled"
          data-testid="embedding-pricing-text"
          inputmode="decimal"
          maxlength="26"
          placeholder="例如 0.5"
          @input="patchPrice('textPerMillion', $event)"
          @blur="normalizePrice('textPerMillion', $event)"
        />
      </label>
      <label class="field">
        <span>图片输入价（每百万 Tokens）</span>
        <input
          :value="item.imagePerMillion"
          :disabled="disabled"
          data-testid="embedding-pricing-image"
          inputmode="decimal"
          maxlength="26"
          placeholder="例如 1.25"
          @input="patchPrice('imagePerMillion', $event)"
          @blur="normalizePrice('imagePerMillion', $event)"
        />
        <small v-if="protocol === 'ark-text'">文本协议不使用图片价格，仍保留以便切换协议</small>
      </label>
    </div>
    <p v-if="error" class="error" role="alert">{{ error }}</p>
    <p v-else-if="!item" class="pricing-empty">未配置时，向量调用成本会标记为未知</p>
  </section>
</template>
