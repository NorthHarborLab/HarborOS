<script setup lang="ts">
import type {
  DesktopAiTokenPricingPeriod,
  DesktopAiTokenPricingTimeOfUse,
} from "@mistyberry/desktop-sdk";
import TimeZoneSelect from "@mistyberry/desktop-sdk/ui/TimeZoneSelect.vue";
import { Plus, Trash2 } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import {
  createTokenPricingPeriod,
  normalizeTokenPrice,
  parseExcludedDates,
} from "../definitions/settingsRules";
import { t } from "../i18n";

const props = defineProps<{
  item: DesktopAiTokenPricingTimeOfUse;
  disabled?: boolean;
}>();
const emit = defineEmits<{
  update: [value: DesktopAiTokenPricingTimeOfUse];
}>();

const weekdayOptions = computed(
  () =>
    [
      [1, t("weekday1")],
      [2, t("weekday2")],
      [3, t("weekday3")],
      [4, t("weekday4")],
      [5, t("weekday5")],
      [6, t("weekday6")],
      [7, t("weekday7")],
    ] as const,
);
const excludedDatesText = ref("");

watch(
  () => props.item.excludedDates,
  (dates) => {
    const current = parseExcludedDates(excludedDatesText.value);
    if (JSON.stringify(current) !== JSON.stringify(dates))
      excludedDatesText.value = dates.join("\n");
  },
  { immediate: true, deep: true },
);

function patchSchedule<K extends keyof DesktopAiTokenPricingTimeOfUse>(
  key: K,
  value: DesktopAiTokenPricingTimeOfUse[K],
): void {
  emit("update", { ...props.item, [key]: value });
}

function patchPeriod<K extends keyof DesktopAiTokenPricingPeriod>(
  index: number,
  key: K,
  value: DesktopAiTokenPricingPeriod[K],
): void {
  patchSchedule(
    "periods",
    props.item.periods.map((period, position) =>
      position === index ? { ...period, [key]: value } : period,
    ),
  );
}

function patchPeriodPrice(
  index: number,
  key: keyof DesktopAiTokenPricingPeriod["prices"],
  value: string,
): void {
  const period = props.item.periods[index];
  if (!period) return;
  patchPeriod(index, "prices", { ...period.prices, [key]: value });
}

function toggleDay(index: number, day: number, checked: boolean): void {
  const period = props.item.periods[index];
  if (!period) return;
  const days = checked
    ? [...new Set([...period.daysOfWeek, day])].sort((left, right) => left - right)
    : period.daysOfWeek.filter((value) => value !== day);
  patchPeriod(index, "daysOfWeek", days);
}

function addPeriod(): void {
  if (props.item.periods.length >= 32) return;
  patchSchedule("periods", [
    ...props.item.periods,
    createTokenPricingPeriod(props.item.periods.map((period) => period.id)),
  ]);
}

function removePeriod(index: number): void {
  patchSchedule(
    "periods",
    props.item.periods.filter((_, position) => position !== index),
  );
}

function updateExcludedDates(event: Event): void {
  const value = (event.target as HTMLTextAreaElement).value;
  excludedDatesText.value = value;
  patchSchedule("excludedDates", parseExcludedDates(value));
}
</script>

<template>
  <section class="schedule-pricing-editor" aria-labelledby="schedule-pricing-title">
    <div class="schedule-pricing-heading">
      <div>
        <strong id="schedule-pricing-title">{{ t("scheduleRulesTitle") }}</strong>
        <p>{{ t("scheduleRulesDesc") }}</p>
      </div>
      <button
        class="button"
        type="button"
        data-testid="add-token-pricing-period"
        :disabled="disabled || item.periods.length >= 32"
        @click="addPeriod"
      >
        <Plus :size="14" />{{ t("addPeriod") }}
      </button>
    </div>

    <div class="schedule-meta-grid">
      <div class="field">
        <label for="token-pricing-time-zone-input">{{ t("fieldBillingTimeZone") }}</label>
        <TimeZoneSelect
          :model-value="item.timeZone"
          input-id="token-pricing-time-zone-input"
          test-id="token-pricing-time-zone"
          :aria-label="t('fieldBillingTimeZone')"
          :disabled="disabled"
          :placeholder="t('timeZonePlaceholder')"
          @update:model-value="patchSchedule('timeZone', $event)"
        />
        <small>{{ t("billingTimeZoneHint") }}</small>
      </div>
      <label class="field">
        <span>{{ t("fieldExcludedDates") }}</span>
        <textarea
          :value="excludedDatesText"
          :disabled="disabled"
          data-testid="token-pricing-excluded-dates"
          rows="4"
          spellcheck="false"
          placeholder="2026-10-01&#10;2026-10-02"
          @input="updateExcludedDates"
        ></textarea>
        <small>{{ t("excludedDatesHint") }}</small>
      </label>
    </div>

    <div v-if="item.periods.length" class="schedule-period-list">
      <section
        v-for="(period, index) in item.periods"
        :key="period.id"
        class="schedule-period"
        data-testid="token-pricing-period"
      >
        <header>
          <div>
            <strong>{{ t("periodHeading", { index: index + 1 }) }}</strong>
            <span>{{ period.name || t("unnamedPeriod") }}</span>
          </div>
          <button
            class="icon-button danger-icon"
            type="button"
            data-testid="remove-token-pricing-period"
            :disabled="disabled"
            :aria-label="
              t('removePeriodAria', { index: index + 1, name: period.name || period.id })
            "
            @click="removePeriod(index)"
          >
            <Trash2 :size="14" />
          </button>
        </header>
        <div class="schedule-period-grid">
          <label class="field schedule-period-name">
            <span>{{ t("fieldRuleName") }}</span>
            <input
              :value="period.name"
              :disabled="disabled"
              maxlength="80"
              :placeholder="t('ruleNamePlaceholder')"
              @input="patchPeriod(index, 'name', ($event.target as HTMLInputElement).value)"
            />
          </label>
          <fieldset class="weekday-field">
            <legend>{{ t("fieldDaysOfWeek") }}</legend>
            <div class="weekday-options">
              <label v-for="[day, label] in weekdayOptions" :key="day">
                <input
                  type="checkbox"
                  :checked="period.daysOfWeek.includes(day)"
                  :disabled="disabled"
                  @change="toggleDay(index, day, ($event.target as HTMLInputElement).checked)"
                />
                {{ label }}
              </label>
            </div>
          </fieldset>
          <label class="field">
            <span>{{ t("fieldStartTime") }}</span>
            <input
              :value="period.startTime"
              :disabled="disabled"
              type="time"
              step="60"
              @input="patchPeriod(index, 'startTime', ($event.target as HTMLInputElement).value)"
            />
          </label>
          <label class="field">
            <span>{{ t("fieldEndTime") }}</span>
            <input
              :value="period.endTime"
              :disabled="disabled"
              type="time"
              step="60"
              @input="patchPeriod(index, 'endTime', ($event.target as HTMLInputElement).value)"
            />
          </label>
          <label class="field">
            <span>{{ t("fieldCacheHitPrice") }}</span>
            <input
              :value="period.prices.inputCacheHitPerMillion"
              :disabled="disabled"
              inputmode="decimal"
              maxlength="26"
              @input="
                patchPeriodPrice(
                  index,
                  'inputCacheHitPerMillion',
                  ($event.target as HTMLInputElement).value,
                )
              "
              @blur="
                patchPeriodPrice(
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
              :value="period.prices.inputCacheMissPerMillion"
              :disabled="disabled"
              inputmode="decimal"
              maxlength="26"
              @input="
                patchPeriodPrice(
                  index,
                  'inputCacheMissPerMillion',
                  ($event.target as HTMLInputElement).value,
                )
              "
              @blur="
                patchPeriodPrice(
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
              :value="period.prices.outputPerMillion"
              :disabled="disabled"
              inputmode="decimal"
              maxlength="26"
              @input="
                patchPeriodPrice(
                  index,
                  'outputPerMillion',
                  ($event.target as HTMLInputElement).value,
                )
              "
              @blur="
                patchPeriodPrice(
                  index,
                  'outputPerMillion',
                  normalizeTokenPrice(($event.target as HTMLInputElement).value),
                )
              "
            />
          </label>
        </div>
        <p class="schedule-period-help">{{ t("periodBoundaryHelp") }}</p>
      </section>
    </div>
    <div v-else class="schedule-empty">
      <strong>{{ t("noSchedulePeriodsTitle") }}</strong>
      <span>{{ t("noSchedulePeriodsDesc") }}</span>
    </div>
  </section>
</template>
