<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { AlertTriangle } from "lucide-vue-next";
import { ref, watch } from "vue";
import type { DesktopHostPortItem, TerminateSignalKind } from "../definitions/types";

const props = defineProps<{
  open: boolean;
  target: DesktopHostPortItem | null;
  busy: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  confirm: [payload: { item: DesktopHostPortItem; force: boolean }];
}>();

const selectedSignal = ref<TerminateSignalKind>("SIGTERM");

watch(
  () => props.open,
  (isOpen) => {
    if (isOpen) {
      selectedSignal.value = "SIGTERM";
    }
  },
);

function handleConfirm(): void {
  if (!props.target) return;
  emit("confirm", {
    item: props.target,
    force: selectedSignal.value === "SIGKILL",
  });
}
</script>

<template>
  <FormModal
    :open="open"
    title="终止监听端口归属进程"
    :busy="busy"
    :maximizable="false"
    :show-reset="false"
    :confirm-text="selectedSignal === 'SIGKILL' ? '强制终止 (SIGKILL)' : '优雅终止 (SIGTERM)'"
    initial-focus="cancel"
    @cancel="emit('cancel')"
    @confirm="handleConfirm"
  >
    <div v-if="target" class="hp-modal-stack">
      <p class="hp-modal-lead">
        即将终止监听端口
        <strong class="hp-mono hp-num"
          >{{ target.protocol.toUpperCase() }} :{{ target.port }}</strong
        >
        的归属进程
        <code class="hp-inline-code">{{ target.processName || "未知进程" }}</code>
        （PID <strong class="hp-mono hp-num">{{ target.pid }}</strong>
        <template v-if="target.username">
          ，所属用户 <code class="hp-inline-code">{{ target.username }}</code>
        </template>
        ）。
      </p>

      <div v-if="target.commandLine" class="hp-cmd-preview hp-mono">
        {{ target.commandLine }}
      </div>

      <fieldset class="hp-signal-fieldset">
        <legend class="hp-field-label">终止信号方式</legend>

        <label class="hp-signal-option" :class="{ selected: selectedSignal === 'SIGTERM' }">
          <input
            v-model="selectedSignal"
            type="radio"
            name="terminate-signal"
            value="SIGTERM"
            :disabled="busy"
          />
          <div class="hp-signal-copy">
            <strong>优雅终止 SIGTERM (15) · 推荐</strong>
            <small>通知进程主动关闭监听套接字、刷写缓存并安全退出。</small>
          </div>
        </label>

        <label class="hp-signal-option" :class="{ selected: selectedSignal === 'SIGKILL' }">
          <input
            v-model="selectedSignal"
            type="radio"
            name="terminate-signal"
            value="SIGKILL"
            :disabled="busy"
          />
          <div class="hp-signal-copy">
            <strong>强制终止 SIGKILL (9)</strong>
            <small>由 Linux 内核立即强制回收进程与端口，仅在进程僵死无响应时使用。</small>
          </div>
        </label>
      </fieldset>

      <div
        class="hp-alert-banner"
        :data-tone="selectedSignal === 'SIGKILL' ? 'danger' : 'warning'"
        role="alert"
      >
        <AlertTriangle :size="16" />
        <span v-if="selectedSignal === 'SIGKILL'">
          强制终止（SIGKILL）不会触发进程清理钩子，可能导致未刷盘数据丢失。若目标进程属于其他宿主机用户，系统将自动请求
          Sudo 提权后重试。
        </span>
        <span v-else>
          将发送 SIGTERM 请求进程优雅释放端口；若目标属于其他宿主机用户且当前未提权，将自动唤起 Sudo
          提权验证。
        </span>
      </div>
    </div>
  </FormModal>
</template>
