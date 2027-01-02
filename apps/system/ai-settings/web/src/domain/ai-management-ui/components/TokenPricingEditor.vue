<script setup lang="ts">
import type {
  DesktopAiTokenInputTier,
  DesktopAiTokenPricing,
  DesktopAiTokenPricingTimeOfUse,
} from "@mistyberry/desktop-sdk";
import { computed, ref, watch } from "vue";
import { normalizeTokenPrice } from "../definitions/settingsRules";
import { t } from "../i18n";
import InputTierPricingEditor from "./InputTierPricingEditor.vue";
import TimeOfUsePricingEditor from "./TimeOfUsePricingEditor.vue";

const props = defineProps<{
  item?: DesktopAiTokenPricing | null;
  disabled?: boolean;
}>();
const emit = defineEmits<{
  toggle: [enabled: boolean];
  patch: [key: keyof DesktopAiTokenPricing, value: string];
  patchSchedule: [value: DesktopAiTokenPricingTimeOfUse];
  patchTiers: [value: DesktopAiTokenInputTier[]];
  mode: [value: "fixed" | "scheduled" | "tiered"];
}>();

const commonCurrencies = ["CNY", "USD", "EUR", "HKD", "JPY", "GBP"] as const;
const customCurrency = ref(false);
const enabled = computed(() => props.item !== null && props.item !== undefined);
const pricingMode = computed(() => {
  if (props.item?.inputTiers != null) return "tiered";
  return props.item?.timeOfUse ? "scheduled" : "fixed";
});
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

function normalizePrice(key: keyof DesktopAiTokenPricing, event: Event): void {
  emit("patch", key, normalizeTokenPrice((event.target as HTMLInputElement).value));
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
</script>

<template>
  <section class="pricing-editor token-pricing-editor" aria-labelledby="token-pricing-title">
    <div class="pricing-heading">
      <div>
        <strong id="token-pricing-title">{{ t("tokenPricingTitle") }}</strong>
        <p>{{ t("tokenPricingDesc") }}</p>
      </div>
      <label class="token-pricing-toggle">
        <input
          :checked="enabled"
          :disabled="disabled"
          class="switch"
          type="checkbox"
          @change="emit('toggle', ($event.target as HTMLInputElement).checked)"
        />
        {{ t("enableTokenPricing") }}
      </label>
    </div>

    <template v-if="item">
      <label class="field pricing-mode-field">
        <span>{{ t("fieldTokenPricingMode") }}</span>
        <select
          :value="pricingMode"
          :disabled="disabled"
          data-testid="token-pricing-mode"
          @change="
            emit(
              'mode',
              ($event.target as HTMLSelectElement).value as 'fixed' | 'scheduled' | 'tiered',
            )
          "
        >
          <option value="fixed">{{ t("pricingModeFixedOption") }}</option>
          <option value="scheduled">{{ t("pricingModeScheduledOption") }}</option>
          <option value="tiered">{{ t("pricingModeTieredOption") }}</option>
        </select>
      </label>

      <div
        class="default-pricing-block"
        :class="{ 'tier-compatibility-block': pricingMode === 'tiered' }"
      >
        <header>
          <strong>
            {{
              pricingMode === "scheduled"
                ? t("defaultPriceHeading")
                : pricingMode === "tiered"
                  ? t("pricingCurrencyHeading")
                  : t("fixedPriceHeading")
            }}
          </strong>
          <span v-if="pricingMode === 'scheduled'">{{ t("scheduledFallbackHint") }}</span>
          <span v-else-if="pricingMode === 'tiered'">{{ t("tieredFallbackHint") }}</span>
        </header>
        <div class="token-pricing-fields">
          <label class="field">
            <span>{{ t("fieldCurrency") }}</span>
            <select :value="currencySelection" :disabled="disabled" @change="changeCurrency">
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
              :aria-label="t('fieldCustomCurrency')"
              autocomplete="off"
              maxlength="3"
              :placeholder="t('customCurrencyPlaceholder')"
              @input="changeCustomCurrency"
            />
          </label>
          <label v-if="pricingMode !== 'tiered'" class="field">
            <span>{{ t("fieldCacheHitPrice") }}</span>
            <input
              :value="item.inputCacheHitPerMillion"
              :disabled="disabled"
              :aria-label="t('fieldCacheHitPrice')"
              inputmode="decimal"
              maxlength="26"
              :placeholder="t('pricePlaceholderHit')"
              @input="
                emit('patch', 'inputCacheHitPerMillion', ($event.target as HTMLInputElement).value)
              "
              @blur="normalizePrice('inputCacheHitPerMillion', $event)"
            />
          </label>
          <label v-if="pricingMode !== 'tiered'" class="field">
            <span>{{ t("fieldCacheMissPrice") }}</span>
            <input
              :value="item.inputCacheMissPerMillion"
              :disabled="disabled"
              :aria-label="t('fieldCacheMissPrice')"
              inputmode="decimal"
              maxlength="26"
              :placeholder="t('pricePlaceholderMiss')"
              @input="
                emit('patch', 'inputCacheMissPerMillion', ($event.target as HTMLInputElement).value)
              "
              @blur="normalizePrice('inputCacheMissPerMillion', $event)"
            />
          </label>
          <label v-if="pricingMode !== 'tiered'" class="field">
            <span>{{ t("fieldOutputPrice") }}</span>
            <input
              :value="item.outputPerMillion"
              :disabled="disabled"
              :aria-label="t('fieldOutputPrice')"
              inputmode="decimal"
              maxlength="26"
              :placeholder="t('pricePlaceholderOut')"
              @input="emit('patch', 'outputPerMillion', ($event.target as HTMLInputElement).value)"
              @blur="normalizePrice('outputPerMillion', $event)"
            />
          </label>
        </div>
      </div>

      <TimeOfUsePricingEditor
        v-if="item.timeOfUse"
        :item="item.timeOfUse"
        :disabled="disabled"
        @update="emit('patchSchedule', $event)"
      />
      <InputTierPricingEditor
        v-if="item.inputTiers != null"
        :items="item.inputTiers"
        :disabled="disabled"
        @update="emit('patchTiers', $event)"
      />
    </template>
    <p v-else class="pricing-empty">{{ t("tokenPricingEmpty") }}</p>
  </section>
</template>
