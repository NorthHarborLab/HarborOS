<script setup lang="ts">
import { createTranslator } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { ref } from "vue";
import { maxMinutes, validMinutes } from "../rateWindow";

const props = defineProps<{ minutes: number }>();
const emit = defineEmits<{ change: [minutes: number] }>();
const t = createTranslator({
  interval: { "zh-CN": "时间区间", "en-US": "Time range" },
  unit: { "zh-CN": " 分钟", "en-US": " min" },
  custom: { "zh-CN": "自定义", "en-US": "Custom" },
  title: { "zh-CN": "自定义时间区间", "en-US": "Custom time range" },
  minutes: { "zh-CN": "区间分钟数", "en-US": "Range in minutes" },
  apply: { "zh-CN": "应用", "en-US": "Apply" },
});
const open = ref(false),
  draft = ref(props.minutes);
function selectRange(event: Event) {
  const select = event.target as HTMLSelectElement;
  if (select.value === "custom") {
    select.value = String(props.minutes);
    draft.value = props.minutes;
    open.value = true;
  } else emit("change", Number(select.value));
}
function apply() {
  if (!validMinutes(draft.value)) return;
  emit("change", draft.value);
  open.value = false;
}
</script>
<template>
  <select
    :aria-label="t('interval')"
    class="rate-interval"
    :value="String(minutes)"
    @change="selectRange"
  >
    <option value="1">1{{ t("unit") }}</option>
    <option value="5">5{{ t("unit") }}</option>
    <option v-if="minutes !== 1 && minutes !== 5" :value="String(minutes)" disabled>
      {{ minutes }}{{ t("unit") }}
    </option>
    <option value="custom">{{ t("custom") }}</option>
  </select>
  <FormModal
    :open="open"
    :title="t('title')"
    :show-reset="false"
    :maximizable="false"
    :confirm-text="t('apply')"
    :confirm-disabled="!validMinutes(draft)"
    @confirm="apply"
    @cancel="open = false"
  >
    <label class="range-field">
      <span>{{ t("minutes") }} · 1–{{ maxMinutes }}</span>
      <input
        v-model.number="draft"
        type="number"
        :aria-label="t('minutes')"
        required
        min="1"
        :max="maxMinutes"
        step="1"
      />
    </label>
  </FormModal>
</template>
<style scoped>
.rate-interval {
  padding: 3px 6px;
  min-height: 28px;
  flex: none;
  font-size: 12px;
}
.range-field {
  display: grid;
  gap: 6px;
  min-width: 0;
  font-size: 13px;
}
</style>
