<script setup lang="ts">
import { tAgent } from "../agentLocale";
import { computed, ref } from "vue";
import { Check, ChevronRight, ChevronLeft, Zap } from "lucide-vue-next";
import type { DesktopDevEngineCatalog, DesktopDevEffortLevel as Effort } from "@mistyberry/desktop-sdk";
import ComposerPopover from "./ComposerPopover.vue";
type Model = DesktopDevEngineCatalog["models"][number];
const props = defineProps<{
  models: Model[];
  model?: Model;
  fallback: string;
  efforts: Effort[];
  effort: Effort;
  tier?: string;
  locked: boolean;
  fixed: boolean;
  manual: boolean;
  manualValue: string;
}>();
const emit = defineEmits<{
  model: [value: string];
  effort: [value: Effort];
  tier: [value?: string];
}>();
const picking = ref(false);
const names: Record<Effort, string> = {
  none: "关闭",
  off: tAgent("关闭", "Off"),
  low: "低",
  medium: "中",
  high: "高",
  xhigh: "很高",
  max: "最大",
  ultra: "超高",
  persistent: "持续",
};
const index = computed(() => props.efforts.indexOf(props.effort));
const strength = computed(() => (index.value >= 0 ? (names[props.effort] ?? props.effort) : ""));
const tiers = computed(() => (props.manual ? [] : (props.model?.serviceTiers ?? [])));
const title = computed(() => (props.manual ? props.fallback : props.model?.name || props.fallback));
const percent = computed(
  () => (100 * Math.max(0, index.value)) / Math.max(1, props.efforts.length - 1),
);
function speed(tier?: string) {
  return tier === "priority" ? "快速" : tier === "ultrafast" ? "极速" : tier || "标准";
}
function nextSpeed() {
  const options = [undefined, ...tiers.value];
  emit("tier", options[(options.indexOf(props.tier) + 1) % options.length]);
}
function setEffort(e: Event) {
  const value = props.efforts[Number((e.target as HTMLInputElement).value)];
  if (value) emit("effort", value);
}
</script>
<template>
  <ComposerPopover
    :label="'选择模型与推理强度 · ' + title + ' ' + strength + ' · ' + speed(tier)"
    :disabled="locked"
    test-id="composer-model-input"
    @open="picking = !manual && !fixed && (!model || (!efforts.length && !tiers.length))"
  >
    <template #button
      ><Zap
        v-if="tiers.length"
        :size="13"
        :class="{ 'dw-speed-on': tier }"
        :fill="tier ? 'currentColor' : 'none'"
      /><span class="dw-model-name">{{ title }}</span
      ><span v-if="strength" class="dw-choice-muted">{{ strength }}</span></template
    >
    <template #default="{ close }">
      <div v-if="picking && !fixed" class="dw-model-list">
        <button type="button" class="dw-choice-row" @click="picking = false">
          <ChevronLeft :size="14" />选择模型
        </button>
        <button
          v-for="item in models"
          :key="item.id"
          type="button"
          class="dw-choice-row"
          :aria-pressed="item.id === model?.id"
          @click="
            emit('model', item.id);
            picking = false;
          "
        >
          <span>{{ item.name }}</span
          ><Check v-if="item.id === model?.id" :size="15" />
        </button>
        <span v-if="!models.length">暂无可用模型</span>
      </div>
      <div v-else class="dw-model-sheet">
        <button
          v-if="tiers.length"
          type="button"
          class="dw-speed"
          :class="{ 'dw-speed-on': tier }"
          :aria-label="'本轮加速档 · ' + speed(tier)"
          @click="nextSpeed"
        >
          <Zap :size="15" :fill="tier ? 'currentColor' : 'none'" /><small v-if="tiers.length > 1">{{
            speed(tier)
          }}</small>
        </button>
        <strong v-if="efforts.length">{{ strength || "选择推理强度" }}</strong>
        <input
          v-if="manual"
          aria-label="推理模型名称"
          :value="manualValue"
          placeholder="项目默认"
          @input="emit('model', ($event.target as HTMLInputElement).value)"
          @keydown.enter="close()"
        />
        <button
          v-else
          type="button"
          class="dw-model-switch"
          :disabled="fixed"
          @click="picking = true"
        >
          {{ title }} <ChevronRight v-if="!fixed" :size="12" />
        </button>
        <div v-if="efforts.length > 1" class="dw-effort" :style="{ '--progress': percent + '%' }">
          <span
            v-for="(level, i) in efforts"
            :key="level"
            :style="{ left: (i * 100) / (efforts.length - 1) + '%' }"
          />
          <input
            type="range"
            min="0"
            :max="efforts.length - 1"
            step="1"
            :value="Math.max(0, index)"
            :aria-valuetext="strength"
            aria-label="推理强度"
            data-testid="composer-effort-select"
            @input="setEffort"
            @keydown.enter="close()"
          />
        </div>
      </div>
    </template>
  </ComposerPopover>
</template>
