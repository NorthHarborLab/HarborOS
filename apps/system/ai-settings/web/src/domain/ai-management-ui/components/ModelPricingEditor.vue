<script setup lang="ts">
import type { AppFeedbackController, DesktopAiPrice } from "@mistyberry/desktop-sdk";
import { Plus, Trash2 } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import { type MediaPricingKind, validateMediaPricing } from "../definitions/settingsRules";
import { t } from "../i18n";

const props = defineProps<{
  items: DesktopAiPrice[];
  kinds: MediaPricingKind[];
  protocol?: string;
  disabled?: boolean;
  feedback?: AppFeedbackController;
}>();
const jsonMatchError = ref("");
const emit = defineEmits<{
  add: [];
  remove: [index: number];
  patch: [index: number, key: keyof DesktopAiPrice, value: DesktopAiPrice[keyof DesktopAiPrice]];
  errors: [messages: string[]];
}>();

async function match(index: number, text: string): Promise<void> {
  try {
    const value = JSON.parse(text) as unknown;
    if (
      !value ||
      Array.isArray(value) ||
      typeof value !== "object" ||
      Object.entries(value).some(([key, item]) => !key.trim() || typeof item !== "string")
    ) {
      throw new Error();
    }
    emit("patch", index, "matchParameters", value as Record<string, string>);
    jsonMatchError.value = "";
    emit("errors", validationErrors.value);
  } catch {
    const message = t("errMediaMatchJson", { index: index + 1 });
    jsonMatchError.value = message;
    emit("errors", [message, ...validationErrors.value]);
    await props.feedback?.tip.error(message);
  }
}

const decimalPattern = /^\d+(?:\.\d+)?$/;
const decimalValid = computed(() =>
  props.items.every(
    (item) =>
      decimalPattern.test(item.unitPrice) &&
      decimalPattern.test(item.unitQuantity) &&
      Number(item.unitQuantity) > 0,
  ),
);
const allowImageTokenUnit = computed(() => props.protocol === "openai-compatible");
const validationErrors = computed(() => [
  ...(decimalValid.value ? [] : [t("errMediaDecimalInvalid")]),
  ...validateMediaPricing(props.items, props.kinds, allowImageTokenUnit.value),
]);
const unitOptions = computed(() => [
  ...(props.kinds.includes("image") ? [{ label: t("unitImageRequests"), value: "requests" }] : []),
  ...(props.kinds.includes("video") || (props.kinds.includes("image") && allowImageTokenUnit.value)
    ? [{ label: t("unitOutputTokens"), value: "output_tokens" }]
    : []),
]);
const pricingTitle = computed(() => {
  if (props.kinds.length === 2) return t("mediaPricingImageVideoTitle");
  return props.kinds[0] === "image" ? t("mediaPricingImageTitle") : t("mediaPricingVideoTitle");
});

watch(
  validationErrors,
  (messages) => {
    emit("errors", jsonMatchError.value ? [jsonMatchError.value, ...messages] : messages);
  },
  { deep: true, immediate: true },
);
</script>

<template>
  <div class="pricing-editor">
    <div class="pricing-heading">
      <div>
        <strong>{{ pricingTitle }}</strong>
        <p>{{ t("mediaPricingDesc") }}</p>
      </div>
      <button class="button" type="button" :disabled="disabled" @click="emit('add')">
        <Plus :size="14" />{{ t("addRate") }}
      </button>
    </div>
    <p v-if="items.length === 0" class="pricing-empty">{{ t("mediaPricingEmpty") }}</p>
    <div v-for="(item, i) in items" :key="i" class="pricing-row">
      <div class="pricing-row-title">
        <strong>{{ t("rateHeading", { index: i + 1 }) }}</strong>
        <button
          class="icon-button danger-icon"
          type="button"
          :disabled="disabled"
          :aria-label="t('removeRateAria')"
          @click="emit('remove', i)"
        >
          <Trash2 :size="14" />
        </button>
      </div>
      <label class="field">
        <span>{{ t("fieldRateUpstreamModel") }}</span>
        <input
          :value="item.model"
          :disabled="disabled"
          @input="emit('patch', i, 'model', ($event.target as HTMLInputElement).value)"
        />
      </label>
      <label class="field">
        <span>{{ t("fieldRateUnit") }}</span>
        <select
          :value="item.unit"
          :disabled="disabled"
          @change="emit('patch', i, 'unit', ($event.target as HTMLSelectElement).value)"
        >
          <option
            v-if="!unitOptions.some((option) => option.value === item.unit)"
            :value="item.unit"
          >
            {{ t("legacyUnitOption", { unit: item.unit }) }}
          </option>
          <option v-for="option in unitOptions" :key="option.value" :value="option.value">
            {{ option.label }}
          </option>
        </select>
      </label>
      <label class="field">
        <span>{{ t("fieldUnitQuantity") }}</span>
        <input
          :value="item.unitQuantity"
          :disabled="disabled"
          inputmode="decimal"
          @input="emit('patch', i, 'unitQuantity', ($event.target as HTMLInputElement).value)"
        />
      </label>
      <label class="field">
        <span>{{ t("fieldUnitPrice") }}</span>
        <input
          :value="item.unitPrice"
          :disabled="disabled"
          inputmode="decimal"
          @input="emit('patch', i, 'unitPrice', ($event.target as HTMLInputElement).value)"
        />
      </label>
      <label class="field">
        <span>{{ t("fieldCurrency") }}</span>
        <select
          :value="item.currency"
          :disabled="disabled"
          @change="emit('patch', i, 'currency', ($event.target as HTMLSelectElement).value)"
        >
          <option value="CNY">CNY</option>
          <option value="USD">USD</option>
        </select>
      </label>
      <label class="field pricing-match">
        <span>{{ t("fieldMatchParameters") }}</span>
        <textarea
          :value="JSON.stringify(item.matchParameters)"
          :disabled="disabled"
          rows="2"
          @change="match(i, ($event.target as HTMLTextAreaElement).value)"
        ></textarea>
        <small v-if="item.unit === 'requests'">{{ t("matchParamsImageHint") }}</small>
        <small v-else>{{ t("matchParamsVideoHint") }}</small>
      </label>
    </div>
  </div>
</template>
