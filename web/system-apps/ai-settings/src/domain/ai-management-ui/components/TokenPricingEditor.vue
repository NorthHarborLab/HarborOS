<script setup lang="ts">
import type {
  DesktopAiTokenInputTier,
  DesktopAiTokenPricing,
  DesktopAiTokenPricingTimeOfUse,
} from "@mistyberry/desktop-sdk";
import { computed, ref, watch } from "vue";
import { normalizeTokenPrice, validateTokenPricing } from "../definitions/settingsRules";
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
  valid: [value: boolean];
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
const error = computed(() => {
  if (!props.item) return "";
  return validateTokenPricing(props.item)[0] ?? "";
});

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
        <strong id="token-pricing-title">Token 成本估算</strong>
        <p>按每百万 Tokens 配置上游成本，仅用于后端估算，不代表客户售价</p>
      </div>
      <label class="token-pricing-toggle">
        <input
          :checked="enabled"
          :disabled="disabled"
          class="switch"
          type="checkbox"
          @change="emit('toggle', ($event.target as HTMLInputElement).checked)"
        />
        启用 Token 成本估算
      </label>
    </div>

    <template v-if="item">
      <label class="field pricing-mode-field">
        <span>Token 计价方式</span>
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
          <option value="fixed">固定价格</option>
          <option value="scheduled">按时段计价</option>
          <option value="tiered">按输入 Token 阶梯计价</option>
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
                ? "默认价格"
                : pricingMode === "tiered"
                  ? "计价币种"
                  : "固定价格"
            }}
          </strong>
          <span v-if="pricingMode === 'scheduled'">未命中时段或遇到排除日期时使用</span>
          <span v-else-if="pricingMode === 'tiered'"
            >实际价格只按下方阶梯匹配，超最后上界时标记未知</span
          >
        </header>
        <div class="token-pricing-fields">
          <label class="field">
            <span>币种</span>
            <select :value="currencySelection" :disabled="disabled" @change="changeCurrency">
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
              aria-label="自定义币种代码"
              autocomplete="off"
              maxlength="3"
              placeholder="例如 AUD"
              @input="changeCustomCurrency"
            />
          </label>
          <label v-if="pricingMode !== 'tiered'" class="field">
            <span>缓存命中输入价（每百万 Tokens）</span>
            <input
              :value="item.inputCacheHitPerMillion"
              :disabled="disabled"
              aria-label="缓存命中输入价（每百万 Tokens）"
              inputmode="decimal"
              maxlength="26"
              placeholder="例如 0.125"
              @input="
                emit('patch', 'inputCacheHitPerMillion', ($event.target as HTMLInputElement).value)
              "
              @blur="normalizePrice('inputCacheHitPerMillion', $event)"
            />
          </label>
          <label v-if="pricingMode !== 'tiered'" class="field">
            <span>缓存未命中输入价（每百万 Tokens）</span>
            <input
              :value="item.inputCacheMissPerMillion"
              :disabled="disabled"
              aria-label="缓存未命中输入价（每百万 Tokens）"
              inputmode="decimal"
              maxlength="26"
              placeholder="例如 1.25"
              @input="
                emit('patch', 'inputCacheMissPerMillion', ($event.target as HTMLInputElement).value)
              "
              @blur="normalizePrice('inputCacheMissPerMillion', $event)"
            />
          </label>
          <label v-if="pricingMode !== 'tiered'" class="field">
            <span>输出价（每百万 Tokens）</span>
            <input
              :value="item.outputPerMillion"
              :disabled="disabled"
              aria-label="输出价（每百万 Tokens）"
              inputmode="decimal"
              maxlength="26"
              placeholder="例如 10.50"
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
    <p v-if="error" class="error" role="alert">{{ error }}</p>
    <p v-else-if="!item" class="pricing-empty">未配置时，调用记录的 Token 成本会标记为未知</p>
  </section>
</template>
