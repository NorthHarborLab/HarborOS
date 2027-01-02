<script setup lang="ts">
import type {
  DesktopAiTokenPricingPeriod,
  DesktopAiTokenPricingTimeOfUse,
} from "@mistyberry/desktop-sdk";
import TimeZoneSelect from "@mistyberry/desktop-sdk/ui/TimeZoneSelect.vue";
import { Plus, Trash2 } from "lucide-vue-next";
import { ref, watch } from "vue";
import {
  createTokenPricingPeriod,
  normalizeTokenPrice,
  parseExcludedDates,
} from "../definitions/settingsRules";

const props = defineProps<{
  item: DesktopAiTokenPricingTimeOfUse;
  disabled?: boolean;
}>();
const emit = defineEmits<{
  update: [value: DesktopAiTokenPricingTimeOfUse];
}>();

const weekdayOptions = [
  [1, "周一"],
  [2, "周二"],
  [3, "周三"],
  [4, "周四"],
  [5, "周五"],
  [6, "周六"],
  [7, "周日"],
] as const;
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
        <strong id="schedule-pricing-title">时段规则</strong>
        <p>按请求发起时刻匹配时段；未命中规则时使用默认价格</p>
      </div>
      <button
        class="button"
        type="button"
        data-testid="add-token-pricing-period"
        :disabled="disabled || item.periods.length >= 32"
        @click="addPeriod"
      >
        <Plus :size="15" />添加时段
      </button>
    </div>

    <div class="schedule-meta-grid">
      <div class="field">
        <label for="token-pricing-time-zone-input">计价时区</label>
        <TimeZoneSelect
          :model-value="item.timeZone"
          input-id="token-pricing-time-zone-input"
          test-id="token-pricing-time-zone"
          aria-label="计价时区"
          :disabled="disabled"
          placeholder="例如 Asia/Shanghai"
          @update:model-value="patchSchedule('timeZone', $event)"
        />
        <small>填写 UTC 或 IANA 时区；星期与排除日期都按此时区解释</small>
      </div>
      <label class="field">
        <span>排除日期</span>
        <textarea
          :value="excludedDatesText"
          :disabled="disabled"
          data-testid="token-pricing-excluded-dates"
          rows="4"
          spellcheck="false"
          placeholder="2026-10-01&#10;2026-10-02"
          @input="updateExcludedDates"
        ></textarea>
        <small>每行或逗号分隔 YYYY-MM-DD。排除日全天使用默认价格，跨夜时段尾段也不例外</small>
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
            <strong>时段 {{ index + 1 }}</strong>
            <span>{{ period.name || "未命名" }}</span>
          </div>
          <button
            class="icon-button danger-icon"
            type="button"
            data-testid="remove-token-pricing-period"
            :disabled="disabled"
            :aria-label="`删除时段 ${index + 1} ${period.name || period.id}`"
            @click="removePeriod(index)"
          >
            <Trash2 :size="15" />
          </button>
        </header>
        <div class="schedule-period-grid">
          <label class="field schedule-period-name">
            <span>规则名称</span>
            <input
              :value="period.name"
              :disabled="disabled"
              maxlength="80"
              placeholder="例如 工作日晚高峰"
              @input="patchPeriod(index, 'name', ($event.target as HTMLInputElement).value)"
            />
          </label>
          <fieldset class="weekday-field">
            <legend>适用星期</legend>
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
            <span>开始时间</span>
            <input
              :value="period.startTime"
              :disabled="disabled"
              type="time"
              step="60"
              @input="patchPeriod(index, 'startTime', ($event.target as HTMLInputElement).value)"
            />
          </label>
          <label class="field">
            <span>结束时间</span>
            <input
              :value="period.endTime"
              :disabled="disabled"
              type="time"
              step="60"
              @input="patchPeriod(index, 'endTime', ($event.target as HTMLInputElement).value)"
            />
          </label>
          <label class="field">
            <span>缓存命中输入价（每百万 Tokens）</span>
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
            <span>缓存未命中输入价（每百万 Tokens）</span>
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
            <span>输出价（每百万 Tokens）</span>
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
        <p class="schedule-period-help">
          开始时间包含、结束时间不包含；结束早于开始表示跨至次日，星期归属开始日
        </p>
      </section>
    </div>
    <div v-else class="schedule-empty">
      <strong>尚未配置时段</strong>
      <span>至少添加一条规则后才能保存；未命中的时间使用上方默认价格</span>
    </div>
  </section>
</template>
