<script setup lang="ts">
import type { DesktopAiSpeechSettings } from "@mistyberry/desktop-sdk";
import { computed } from "vue";

const props = defineProps<{
  modelValue?: DesktopAiSpeechSettings | null;
  pricingReadable: boolean;
  pricingEditable: boolean;
}>();
const emit = defineEmits<{ "update:modelValue": [value: DesktopAiSpeechSettings] }>();
const value = computed(() => props.modelValue ?? { voices: [] });
function addVoice(): void {
  emit("update:modelValue", {
    ...value.value,
    voices: [...value.value.voices, { id: "", name: "" }],
  });
}
function patchVoice(index: number, key: "id" | "name", text: string): void {
  emit("update:modelValue", {
    ...value.value,
    voices: value.value.voices.map((voice, position) =>
      position === index ? { ...voice, [key]: text } : voice,
    ),
  });
}
function removeVoice(index: number): void {
  emit("update:modelValue", {
    ...value.value,
    voices: value.value.voices.filter((_, position) => position !== index),
  });
}
function togglePricing(enabled: boolean): void {
  emit("update:modelValue", {
    ...value.value,
    clearPricing: !enabled,
    pricing: enabled ? { currency: "CNY", perThousandCharacters: "" } : null,
  });
}
function changePrice(event: Event): void {
  if (!value.value.pricing) return;
  emit("update:modelValue", {
    ...value.value,
    clearPricing: false,
    pricing: {
      ...value.value.pricing,
      perThousandCharacters: (event.target as HTMLInputElement).value,
    },
  });
}
function changeCurrency(event: Event): void {
  const currency = (event.target as HTMLSelectElement).value;
  if (!value.value.pricing || (currency !== "CNY" && currency !== "USD")) return;
  emit("update:modelValue", {
    ...value.value,
    clearPricing: false,
    pricing: { ...value.value.pricing, currency },
  });
}
</script>

<template>
  <section class="pricing-editor desktop-form-field-full" aria-label="语音音色与报价">
    <div class="pricing-heading">
      <div>
        <strong>可用音色</strong>
        <p>填写该语音资源已授权的音色，运营人员按显示名称选择</p>
      </div>
      <button class="button" type="button" :disabled="value.voices.length >= 64" @click="addVoice">
        添加音色
      </button>
    </div>
    <div
      v-for="(voice, index) in value.voices"
      :key="index"
      class="form-grid desktop-form-grid voice-row"
    >
      <label class="field"
        ><span>音色名称 {{ index + 1 }}</span>
        <input
          :value="voice.name"
          maxlength="100"
          required
          @input="patchVoice(index, 'name', ($event.target as HTMLInputElement).value)"
        />
      </label>
      <label class="field"
        ><span>音色标识 {{ index + 1 }}</span>
        <input
          :value="voice.id"
          maxlength="120"
          required
          @input="patchVoice(index, 'id', ($event.target as HTMLInputElement).value.trim())"
        />
      </label>
      <button
        class="button"
        type="button"
        :aria-label="`移除音色 ${index + 1}`"
        @click="removeVoice(index)"
      >
        移除音色
      </button>
    </div>
    <p v-if="value.voices.length === 0" class="hint">至少添加一个已授权音色</p>
    <template v-if="pricingReadable">
      <label class="token-pricing-toggle"
        ><input
          class="switch"
          type="checkbox"
          :checked="!!value.pricing"
          :disabled="!pricingEditable"
          @change="togglePricing(($event.target as HTMLInputElement).checked)"
        />启用配音成本估算</label
      >
      <div v-if="value.pricing" class="form-grid desktop-form-grid">
        <label class="field"
          ><span>配音报价币种</span>
          <select
            :value="value.pricing.currency"
            :disabled="!pricingEditable"
            @change="changeCurrency"
          >
            <option value="CNY">CNY</option>
            <option value="USD">USD</option>
          </select>
        </label>
        <label class="field"
          ><span>每千计费字符价格</span>
          <input
            :value="value.pricing.perThousandCharacters"
            :disabled="!pricingEditable"
            inputmode="decimal"
            maxlength="23"
            required
            @input="changePrice"
          />
        </label>
      </div>
      <p class="hint">未配置报价时费用为未知；报价用于预算估算，不等同于供应商结算账单</p>
    </template>
  </section>
</template>

<style scoped>
.voice-row {
  margin-block: 12px;
}
</style>
