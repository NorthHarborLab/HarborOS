<script setup lang="ts">
import type { DesktopAiModel } from "@mistyberry/desktop-sdk";
import { computed, ref, watch } from "vue";
import { normalizeTokenPrice } from "../definitions/settingsRules";
import { t } from "../i18n";

type EmbeddingPricing = NonNullable<DesktopAiModel["embeddingPricing"]>;

const props = defineProps<{
  disabled?: boolean;
  item?: EmbeddingPricing | null;
  protocol?: DesktopAiModel["embeddingProtocol"];
}>();
const emit = defineEmits<{
  patch: [key: keyof EmbeddingPricing, value: string];
  toggle: [enabled: boolean];
}>();

const commonCurrencies = ["CNY", "USD", "EUR", "HKD", "JPY", "GBP"] as const;
const customCurrency = ref(false);
const enabled = computed(() => props.item !== null && props.item !== undefined);
const currencySelection = computed(() => {
  if (customCurrency.value) return "custom";
  const currency = props.item?.currency ?? "";
  return isCommonCurrency(currency) ? currency : "custom";
});

watch(
  () => props.item?.currency,
  (currency) => {
    if (currency === undefined) customCurrency.value = false;
    else if (currency) customCurrency.value = !isCommonCurrency(currency);
  },
  { immediate: true },
);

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
        <strong id="embedding-pricing-title">{{ t("embeddingPricingTitle") }}</strong>
        <p>{{ t("embeddingPricingDesc") }}</p>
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
        {{ t("enableEmbeddingPricing") }}
      </label>
    </div>

    <div v-if="item" class="token-pricing-fields embedding-pricing-fields">
      <label class="field">
        <span>{{ t("fieldCurrency") }}</span>
        <select
          :value="currencySelection"
          :disabled="disabled"
          data-testid="embedding-pricing-currency"
          @change="changeCurrency"
        >
          <option v-for="currency in commonCurrencies" :key="currency" :value="currency">
            {{ currency }}
          </option>
          <option value="custom">{{ t("customCurrencyOption") }}</option>
        </select>
      </label>
      <label v-if="customCurrency" class="field">
        <span>{{ t("fieldCustomCurrency") }}</span>
        <input
          :value="item.currency"
          :disabled="disabled"
          autocomplete="off"
          maxlength="3"
          :placeholder="t('customCurrencyPlaceholder')"
          @input="changeCustomCurrency"
        />
      </label>
      <label class="field">
        <span>{{ t("fieldTextInputPrice") }}</span>
        <input
          :value="item.textPerMillion"
          :disabled="disabled"
          data-testid="embedding-pricing-text"
          inputmode="decimal"
          maxlength="26"
          :placeholder="t('pricePlaceholderHalf')"
          @input="patchPrice('textPerMillion', $event)"
          @blur="normalizePrice('textPerMillion', $event)"
        />
      </label>
      <label class="field">
        <span>{{ t("fieldImageInputPrice") }}</span>
        <input
          :value="item.imagePerMillion"
          :disabled="disabled"
          data-testid="embedding-pricing-image"
          inputmode="decimal"
          maxlength="26"
          :placeholder="t('pricePlaceholderMiss')"
          @input="patchPrice('imagePerMillion', $event)"
          @blur="normalizePrice('imagePerMillion', $event)"
        />
        <small v-if="protocol === 'ark-text'">{{ t("arkTextImagePriceHint") }}</small>
      </label>
    </div>
    <p v-else class="pricing-empty">{{ t("embeddingPricingEmpty") }}</p>
  </section>
</template>
