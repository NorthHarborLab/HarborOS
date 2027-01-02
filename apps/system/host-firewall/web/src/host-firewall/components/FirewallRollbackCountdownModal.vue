<script setup lang="ts">
import { useMotion } from "@mistyberry/desktop-sdk/ui/useMotion";
import { AlertTriangle, CheckCircle2, RotateCcw, ShieldAlert } from "lucide-vue-next";
import { computed, nextTick, ref, useId, watch } from "vue";
import type { RollbackCountdownSnapshot } from "../definitions/types";

const props = defineProps<{
  snapshot: RollbackCountdownSnapshot;
  progress: number;
  busy?: boolean;
}>();

const emit = defineEmits<{
  confirm: [];
  rollback: [];
}>();

const motion = useMotion();
const dialogRef = ref<HTMLDialogElement>();
const confirmBtnRef = ref<HTMLButtonElement>();
const titleId = useId();

const hasConfirmToken = computed(() => Boolean(props.snapshot.rollbackToken));

watch(
  () => props.snapshot.open,
  async (open) => {
    await nextTick();
    const el = dialogRef.value;
    if (!el || props.snapshot.open !== open) return;
    if (open) {
      if (!el.open) el.showModal();
      confirmBtnRef.value?.focus({ preventScroll: true });
      motion.enter(el, undefined, "dialog");
    } else if (el.open) {
      motion.leave(
        el,
        () => {
          if (!props.snapshot.open && el.open) el.close();
        },
        "dialog",
      );
    }
  },
  { immediate: true },
);

function preventAccidentalDismiss(event: Event): void {
  // Block Escape key so users never accidentally dismiss the 30s dead-man's switch prompt
  event.preventDefault();
}
</script>

<template>
  <dialog
    ref="dialogRef"
    class="form-modal hf-countdown-modal"
    :aria-labelledby="titleId"
    data-testid="rollback-countdown-modal"
    @cancel="preventAccidentalDismiss"
  >
    <div class="form-modal-form">
      <header class="modal-title">
        <div class="hf-countdown-title-wrap">
          <ShieldAlert :size="18" />
          <h2 :id="titleId">30 秒防自锁死确认保护中</h2>
        </div>
        <span class="hf-status-pill hf-num" data-tone="warning">
          剩余 {{ snapshot.remainingSeconds }} 秒
        </span>
      </header>

      <div class="modal-body hf-countdown-body">
        <p class="hf-countdown-lead" data-testid="countdown-lead-copy">
          请检查管理连接是否正常，并在
          <strong class="hf-countdown-seconds hf-num">{{ snapshot.remainingSeconds }}</strong>
          秒内确认保留新规则。超时将自动恢复原规则。
        </p>

        <div
          class="hf-progress-track"
          role="progressbar"
          aria-label="自动回滚剩余时间"
          :aria-valuemin="0"
          :aria-valuemax="snapshot.totalSeconds"
          :aria-valuenow="snapshot.remainingSeconds"
        >
          <div
            class="hf-progress-fill"
            :data-urgent="snapshot.remainingSeconds <= 10 ? 'true' : undefined"
            :style="{ transform: `scaleX(${progress})` }"
          />
        </div>

        <div v-if="snapshot.recoveredFromServer" class="hf-callout-card info" role="status">
          <AlertTriangle :size="16" />
          <span v-if="hasConfirmToken">
            检测到服务端存在尚未确认的防火墙变更，已自动恢复倒计时确认窗口。
          </span>
          <span v-else>
            检测到服务端存在其他会话发起的待确认防火墙变更（当前窗口未持有一次性确认令牌）。您可点击【立即回滚】恢复上一份规则，或等待倒计时结束自动回滚。
          </span>
        </div>

        <div v-if="snapshot.expired" class="hf-callout-card warning" role="status">
          <AlertTriangle :size="16" />
          <span>倒计时已结束，MistyBerry.HostAgent 正在自动恢复变更前的安全规则快照…</span>
        </div>
      </div>

      <footer class="modal-footer">
        <button
          type="button"
          class="button hf-danger-btn"
          :disabled="busy"
          data-testid="countdown-rollback-btn"
          @click="emit('rollback')"
        >
          <RotateCcw :size="14" />
          立即回滚
        </button>
        <span class="spacer" />
        <button
          ref="confirmBtnRef"
          type="button"
          class="button primary"
          :disabled="busy || snapshot.expired || !hasConfirmToken"
          data-testid="countdown-confirm-btn"
          @click="emit('confirm')"
        >
          <CheckCircle2 :size="14" />
          {{ busy ? "处理中…" : "确认保留新规则" }}
        </button>
      </footer>
    </div>
  </dialog>
</template>
