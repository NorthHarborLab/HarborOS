<script setup lang="ts">
import { useMotion } from "@mistyberry/desktop-sdk/ui/useMotion";
import { AlertTriangle, CheckCircle2, RotateCcw, ShieldAlert } from "lucide-vue-next";
import { nextTick, ref, useId, watch } from "vue";
import { t } from "../i18n";
import type { RollbackCountdownState } from "../types";

const props = defineProps<{
  state: RollbackCountdownState;
  progress: number;
  busy?: boolean;
}>();

const emit = defineEmits<{
  confirm: [];
  revert: [];
}>();

const motion = useMotion();
const dialogRef = ref<HTMLDialogElement>();
const confirmBtnRef = ref<HTMLButtonElement>();
const titleId = useId();

watch(
  () => props.state.open,
  async (open) => {
    await nextTick();
    const el = dialogRef.value;
    if (!el || props.state.open !== open) return;
    if (open) {
      if (!el.open) el.showModal();
      confirmBtnRef.value?.focus({ preventScroll: true });
      motion.enter(el, undefined, "dialog");
    } else if (el.open) {
      motion.leave(
        el,
        () => {
          if (!props.state.open && el.open) el.close();
        },
        "dialog",
      );
    }
  },
  { immediate: true },
);

function preventEscapeClose(event: Event): void {
  event.preventDefault();
}
</script>

<template>
  <dialog
    ref="dialogRef"
    class="form-modal hn-countdown-modal"
    :aria-labelledby="titleId"
    data-testid="network-rollback-modal"
    @cancel="preventEscapeClose"
  >
    <div class="form-modal-form">
      <header class="modal-title">
        <div class="hn-countdown-title">
          <ShieldAlert :size="18" aria-hidden="true" />
          <h2 :id="titleId">{{ t("rollbackModalTitle") }}</h2>
        </div>
        <span class="hn-badge warning hn-num">
          {{ t("rollbackRemainingBadge", { seconds: state.remainingSeconds }) }}
        </span>
      </header>

      <div class="modal-body hn-countdown-body">
        <p class="hn-countdown-lead hn-num">
          {{ t("rollbackLeadText", { seconds: state.remainingSeconds }) }}
        </p>

        <div
          class="hn-progress-track"
          role="progressbar"
          :aria-label="t('rollbackProgressAria')"
          :aria-valuemin="0"
          :aria-valuemax="state.totalSeconds"
          :aria-valuenow="state.remainingSeconds"
        >
          <div
            class="hn-progress-fill"
            :data-urgent="state.remainingSeconds <= 10 ? 'true' : undefined"
            :style="{ transform: `scaleX(${progress})` }"
          />
        </div>

        <p v-if="state.reason" class="hn-hint-box">
          {{ t("rollbackReasonLabel", { reason: state.reason }) }}
        </p>

        <div v-if="state.expired" class="hn-hint-box warning" role="status">
          <AlertTriangle :size="16" aria-hidden="true" />
          <span>{{ t("rollbackExpiredHint") }}</span>
        </div>
      </div>

      <footer class="modal-footer">
        <button
          type="button"
          class="button hn-danger-solid"
          :disabled="busy"
          data-testid="rollback-revert-btn"
          @click="emit('revert')"
        >
          <RotateCcw :size="14" aria-hidden="true" />
          <span>{{ t("rollbackRevertNowBtn") }}</span>
        </button>
        <span class="hn-spacer" />
        <button
          ref="confirmBtnRef"
          type="button"
          class="button primary"
          :disabled="busy || state.expired || !state.rollbackToken"
          data-testid="rollback-confirm-btn"
          @click="emit('confirm')"
        >
          <CheckCircle2 :size="14" aria-hidden="true" />
          <span>{{ busy ? t("saving") : t("rollbackConfirmKeepBtn") }}</span>
        </button>
      </footer>
    </div>
  </dialog>
</template>
