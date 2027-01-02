<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, ref, watch } from "vue";
import { getNicePriorityPresets } from "../definitions/constants";
import type { HostProcessItem } from "../definitions/types";
import { clampNiceValue, formatNiceLabel } from "../helpers";
import { t } from "../i18n";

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
const presets = computed(() => getNicePriorityPresets());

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
    :title="
      process
        ? t('adjustPriorityTitleWithProc', { name: process.name, pid: process.pid })
        : t('adjustPriorityTitle')
    "
    :busy="busy"
    :maximizable="false"
    :show-reset="true"
    :confirm-disabled="!process || draftNice === process.nice"
    :confirm-text="t('applyPriority')"
    @cancel="emit('cancel')"
    @reset="resetSnapshot"
    @confirm="submitPriority"
  >
    <div v-if="process" class="hm-modal-stack">
      <div class="hm-priority-summary">
        <div>
          <span class="hm-field-caption">{{ t("currentNiceLabel") }}</span>
          <strong class="hm-mono hm-num">{{ formatNiceLabel(process.nice) }}</strong>
        </div>
        <div>
          <span class="hm-field-caption">{{ t("targetNiceLabel") }}</span>
          <strong class="hm-mono hm-num hm-accent-strong">{{ formatNiceLabel(draftNice) }}</strong>
        </div>
      </div>

      <div class="field">
        <label>{{ t("presetTiersLabel") }}</label>
        <div class="hm-nice-presets" role="group" :aria-label="t('presetTiersAria')">
          <button
            v-for="preset in presets"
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
        <label for="hm-nice-range">{{ t("exactNiceSliderLabel") }}</label>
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
            :aria-label="t('exactNiceNumberAria')"
            @input="onSliderInput"
          />
        </div>
      </div>

      <small v-if="requiresRootHint" class="hm-form-hint">
        {{ t("prioritySudoHint") }}
      </small>
    </div>
  </FormModal>
</template>
