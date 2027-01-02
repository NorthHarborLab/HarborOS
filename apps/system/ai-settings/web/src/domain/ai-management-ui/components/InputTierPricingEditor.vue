<script setup lang="ts">
import type { DesktopAiTokenInputTier } from "@mistyberry/desktop-sdk";
import { Plus, Trash2 } from "lucide-vue-next";
import { normalizePositiveInteger, normalizeTokenPrice } from "../definitions/settingsRules";
import { t } from "../i18n";

const props = defineProps<{
  disabled?: boolean;
  items: DesktopAiTokenInputTier[];
}>();
const emit = defineEmits<{
  update: [value: DesktopAiTokenInputTier[]];
}>();

function patchTier<K extends keyof DesktopAiTokenInputTier>(
  index: number,
  key: K,
  value: DesktopAiTokenInputTier[K],
): void {
  emit(
    "update",
    props.items.map((item, position) => (position === index ? { ...item, [key]: value } : item)),
  );
}

function patchPrice(
  index: number,
  key: keyof DesktopAiTokenInputTier["prices"],
  value: string,
): void {
  const tier = props.items[index];
  if (!tier) return;
  patchTier(index, "prices", { ...tier.prices, [key]: value });
}

function addTier(): void {
  if (props.items.length >= 32) return;
  const prices = props.items.at(-1)?.prices ?? {
    inputCacheHitPerMillion: "",
    inputCacheMissPerMillion: "",
    outputPerMillion: "",
  };
  emit("update", [...props.items, { maxInputTokens: "", prices: { ...prices } }]);
}

function removeTier(index: number): void {
  emit(
    "update",
    props.items.filter((_, position) => position !== index),
  );
}
</script>

<template>
  <section class="tier-pricing-editor" aria-labelledby="tier-pricing-title">
    <div class="schedule-pricing-heading">
      <div>
        <strong id="tier-pricing-title">{{ t("inputTierTitle") }}</strong>
        <p>{{ t("inputTierDesc") }}</p>
      </div>
      <button
        class="button"
        type="button"
        data-testid="add-token-input-tier"
        :disabled="disabled || items.length >= 32"
        @click="addTier"
      >
        <Plus :size="14" />{{ t("addTier") }}
      </button>
    </div>

    <div v-if="items.length" class="tier-pricing-list">
      <section
        v-for="(tier, index) in items"
        :key="index"
        class="tier-pricing-row"
        data-testid="token-input-tier"
      >
        <header>
          <strong>{{ t("tierHeading", { index: index + 1 }) }}</strong>
          <button
            class="icon-button danger-icon"
            type="button"
            data-testid="remove-token-input-tier"
            :disabled="disabled"
            :aria-label="t('removeTierAria', { index: index + 1 })"
            @click="removeTier(index)"
          >
            <Trash2 :size="14" />
          </button>
        </header>
        <div class="tier-pricing-grid">
          <label class="field tier-upper-bound">
            <span>{{ t("fieldTierMaxInputTokens") }}</span>
            <input
              :value="tier.maxInputTokens"
              :disabled="disabled"
              data-testid="token-input-tier-max"
              inputmode="numeric"
              maxlength="19"
              :placeholder="t('tierMaxPlaceholder')"
              @input="patchTier(index, 'maxInputTokens', ($event.target as HTMLInputElement).value)"
              @blur="
                patchTier(
                  index,
                  'maxInputTokens',
                  normalizePositiveInteger(($event.target as HTMLInputElement).value),
                )
              "
            />
          </label>
          <label class="field">
            <span>{{ t("fieldCacheHitPrice") }}</span>
            <input
              :value="tier.prices.inputCacheHitPerMillion"
              :disabled="disabled"
              data-testid="token-input-tier-cache-hit"
              inputmode="decimal"
              maxlength="26"
              @input="
                patchPrice(
                  index,
                  'inputCacheHitPerMillion',
                  ($event.target as HTMLInputElement).value,
                )
              "
              @blur="
                patchPrice(
                  index,
                  'inputCacheHitPerMillion',
                  normalizeTokenPrice(($event.target as HTMLInputElement).value),
                )
              "
            />
          </label>
          <label class="field">
            <span>{{ t("fieldCacheMissPrice") }}</span>
            <input
              :value="tier.prices.inputCacheMissPerMillion"
              :disabled="disabled"
              data-testid="token-input-tier-cache-miss"
              inputmode="decimal"
              maxlength="26"
              @input="
                patchPrice(
                  index,
                  'inputCacheMissPerMillion',
                  ($event.target as HTMLInputElement).value,
                )
              "
              @blur="
                patchPrice(
                  index,
                  'inputCacheMissPerMillion',
                  normalizeTokenPrice(($event.target as HTMLInputElement).value),
                )
              "
            />
          </label>
          <label class="field">
            <span>{{ t("fieldOutputPrice") }}</span>
            <input
              :value="tier.prices.outputPerMillion"
              :disabled="disabled"
              data-testid="token-input-tier-output"
              inputmode="decimal"
              maxlength="26"
              @input="
                patchPrice(index, 'outputPerMillion', ($event.target as HTMLInputElement).value)
              "
              @blur="
                patchPrice(
                  index,
                  'outputPerMillion',
                  normalizeTokenPrice(($event.target as HTMLInputElement).value),
                )
              "
            />
          </label>
        </div>
      </section>
    </div>
    <div v-else class="schedule-empty">
      <strong>{{ t("noInputTiersTitle") }}</strong>
      <span>{{ t("noInputTiersDesc") }}</span>
    </div>
  </section>
</template>
