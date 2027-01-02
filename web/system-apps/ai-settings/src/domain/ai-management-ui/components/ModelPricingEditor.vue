<script setup lang="ts">
import type { DesktopAiPrice } from "@mistyberry/desktop-sdk";
import { Plus, Trash2 } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import { type MediaPricingKind, validateMediaPricing } from "../definitions/settingsRules";

const props = defineProps<{
  items: DesktopAiPrice[];
  kinds: MediaPricingKind[];
  protocol?: string;
  disabled?: boolean;
}>();
const error = ref("");
const emit = defineEmits<{
  add: [];
  remove: [index: number];
  patch: [index: number, key: keyof DesktopAiPrice, value: DesktopAiPrice[keyof DesktopAiPrice]];
  valid: [value: boolean];
}>();
function match(index: number, text: string) {
  try {
    const value = JSON.parse(text) as unknown;
    if (
      !value ||
      Array.isArray(value) ||
      typeof value !== "object" ||
      Object.entries(value).some(([key, item]) => !key.trim() || typeof item !== "string")
    )
      throw new Error();
    emit("patch", index, "matchParameters", value as Record<string, string>);
    error.value = "";
    emit("valid", validationErrors.value.length === 0);
  } catch {
    error.value = `第 ${index + 1} 条匹配参数须为字符串键值对象`;
    emit("valid", false);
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
  ...(decimalValid.value ? [] : ["单价和计价数量必须使用非负十进制字符串，且计价数量大于 0"]),
  ...validateMediaPricing(props.items, props.kinds, allowImageTokenUnit.value),
]);
const unitOptions = computed(() => [
  ...(props.kinds.includes("image") ? [{ label: "图片张数（requests）", value: "requests" }] : []),
  ...(props.kinds.includes("video") || (props.kinds.includes("image") && allowImageTokenUnit.value)
    ? [{ label: "输出 Token（output_tokens）", value: "output_tokens" }]
    : []),
]);
const pricingTitle = computed(() => {
  if (props.kinds.length === 2) return "图片与视频成本费率";
  return props.kinds[0] === "image" ? "图片生成成本费率" : "视频生成成本费率";
});
watch(
  validationErrors,
  (errors) => {
    if (!error.value.startsWith("第 ")) error.value = errors[0] ?? "";
    emit("valid", errors.length === 0 && !error.value);
  },
  { deep: true, immediate: true },
);
</script>
<template>
  <div class="pricing-editor">
    <div class="pricing-heading">
      <div>
        <strong>{{ pricingTitle }}</strong>
        <p>用于后端媒体生成成本核算，不代表向客户收取的价格</p>
      </div>
      <button class="button" type="button" :disabled="disabled" @click="emit('add')">
        <Plus :size="15" />添加费率
      </button>
    </div>
    <p v-if="error" class="error">{{ error }}</p>
    <p v-if="items.length === 0" class="pricing-empty">当前媒体模型未配置成本费率</p>
    <div v-for="(item, i) in items" :key="i" class="pricing-row">
      <div class="pricing-row-title">
        <strong>费率 {{ i + 1 }}</strong>
        <button
          class="icon-button danger-icon"
          type="button"
          :disabled="disabled"
          aria-label="移除费率"
          @click="emit('remove', i)"
        >
          <Trash2 :size="15" />
        </button>
      </div>
      <label class="field">
        <span>上游模型</span>
        <input
          :value="item.model"
          :disabled="disabled"
          @input="emit('patch', i, 'model', ($event.target as HTMLInputElement).value)"
        />
      </label>
      <label class="field">
        <span>计量单位</span>
        <select
          :value="item.unit"
          :disabled="disabled"
          @change="emit('patch', i, 'unit', ($event.target as HTMLSelectElement).value)"
        >
          <option
            v-if="!unitOptions.some((option) => option.value === item.unit)"
            :value="item.unit"
          >
            当前旧值（{{ item.unit }}）
          </option>
          <option v-for="option in unitOptions" :key="option.value" :value="option.value">
            {{ option.label }}
          </option>
        </select>
      </label>
      <label class="field">
        <span>每份数量</span>
        <input
          :value="item.unitQuantity"
          :disabled="disabled"
          inputmode="decimal"
          @input="emit('patch', i, 'unitQuantity', ($event.target as HTMLInputElement).value)"
        />
      </label>
      <label class="field">
        <span>成本单价</span>
        <input
          :value="item.unitPrice"
          :disabled="disabled"
          inputmode="decimal"
          @input="emit('patch', i, 'unitPrice', ($event.target as HTMLInputElement).value)"
        />
      </label>
      <label class="field">
        <span>币种</span>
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
        <span>匹配参数（JSON 字符串键值）</span>
        <textarea
          :value="JSON.stringify(item.matchParameters)"
          :disabled="disabled"
          rows="2"
          @change="match(i, ($event.target as HTMLTextAreaElement).value)"
        ></textarea>
        <small v-if="item.unit === 'requests'">图片费率仅支持 size，例如 {"size":"2K"}</small>
        <small v-else> 视频费率支持 resolution、ratio、duration，例如 {"resolution":"720p"} </small>
      </label>
    </div>
  </div>
</template>
