<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { Shield } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import { NICE_PRIORITY_PRESETS } from "../definitions/constants";
import type { HostProcessItem } from "../definitions/types";
import { clampNiceValue, formatNiceLabel } from "../helpers";

const props = defineProps<{
  open: boolean;
  process?: HostProcessItem;
  busy: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  confirm: [nice: number];
}>();

const initialNice = ref(0);
const draftNice = ref(0);

watch(
  () => [props.open, props.process?.pid, props.process?.nice] as const,
  ([open]) => {
    if (!open || !props.process) return;
    const snap = clampNiceValue(props.process.nice);
    initialNice.value = snap;
    draftNice.value = snap;
  },
  { immediate: true },
);

const requiresRootHint = computed(() => {
  if (!props.process) return false;
  return draftNice.value < props.process.nice || draftNice.value < 0;
});

function selectPreset(nice: number): void {
  draftNice.value = clampNiceValue(nice);
}

function onSliderInput(event: Event): void {
  const target = event.target as HTMLInputElement;
  draftNice.value = clampNiceValue(Number(target.value));
}

function resetSnapshot(): void {
  draftNice.value = initialNice.value;
}

function submitPriority(): void {
  emit("confirm", clampNiceValue(draftNice.value));
}
</script>

<template>
  <FormModal
    :open="open"
    :title="process ? `调整进程优先级 — ${process.name} (PID ${process.pid})` : '调整进程优先级'"
    :busy="busy"
    :maximizable="false"
    :show-reset="true"
    :confirm-disabled="!process || draftNice === process.nice"
    confirm-text="应用优先级"
    @cancel="emit('cancel')"
    @reset="resetSnapshot"
    @confirm="submitPriority"
  >
    <div v-if="process" class="hm-modal-stack">
      <div class="hm-priority-summary">
        <div>
          <span class="hm-field-caption">当前 Nice 值</span>
          <strong class="hm-mono hm-num">{{ formatNiceLabel(process.nice) }}</strong>
        </div>
        <div>
          <span class="hm-field-caption">目标 Nice 值</span>
          <strong class="hm-mono hm-num hm-accent-strong">{{ formatNiceLabel(draftNice) }}</strong>
        </div>
      </div>

      <div class="field">
        <label>预设调度档位</label>
        <div class="hm-nice-presets" role="group" aria-label="Linux Nice 预设档位">
          <button
            v-for="preset in NICE_PRIORITY_PRESETS"
            :key="preset.key"
            type="button"
            class="hm-nice-preset-btn hm-num"
            :class="{ active: draftNice === preset.nice }"
            :aria-description="preset.description"
            @click="selectPreset(preset.nice)"
          >
            {{ preset.label }}
          </button>
        </div>
      </div>

      <div class="field">
        <label for="hm-nice-range">精确 Nice 值滑块（-20 最高优先级 .. +19 最低优先级）</label>
        <div class="hm-slider-row">
          <span class="hm-mono hm-num hm-muted">-20</span>
          <input
            id="hm-nice-range"
            type="range"
            min="-20"
            max="19"
            step="1"
            :value="draftNice"
            class="hm-range-input"
            data-testid="process-priority-slider"
            @input="onSliderInput"
          />
          <span class="hm-mono hm-num hm-muted">+19</span>
          <input
            type="number"
            min="-20"
            max="19"
            step="1"
            :value="draftNice"
            class="hm-nice-number hm-mono hm-num"
            aria-label="精确 Nice 数值"
            @input="onSliderInput"
          />
        </div>
      </div>

      <div v-if="requiresRootHint" class="hm-alert-banner info">
        <Shield :size="16" />
        <span>
          调高 Linux 进程调度权重（降低 Nice
          值）或修改其他用户进程需要管理员权限；若当前未提权，提交时将自动唤起 Sudo 验证。
        </span>
      </div>
    </div>
  </FormModal>
</template>
