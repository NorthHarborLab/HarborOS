<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { processDisplayName } from "../helpers";
import { AlertTriangle } from "lucide-vue-next";
import type { HostProcessItem } from "../definitions/types";

defineProps<{
  open: boolean;
  process?: HostProcessItem;
  force: boolean;
  busy: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  confirm: [];
}>();
</script>

<template>
  <FormModal
    :open="open"
    :title="force ? '确认强制结束进程 (SIGKILL)' : '确认结束进程任务 (SIGTERM)'"
    :busy="busy"
    :maximizable="false"
    :show-reset="false"
    :confirm-text="force ? '强制结束 (SIGKILL)' : '结束任务 (SIGTERM)'"
    initial-focus="cancel"
    @cancel="emit('cancel')"
    @confirm="emit('confirm')"
  >
    <div v-if="process" class="hm-modal-stack">
      <p class="hm-modal-lead">
        即将向进程
        <code class="hm-inline-code">{{ processDisplayName(process) }}</code>
        （PID <strong class="hm-mono hm-num">{{ process.pid }}</strong
        >，所属用户 <code class="hm-inline-code">{{ process.username }}</code
        >）发送 <strong>{{ force ? "SIGKILL (9)" : "SIGTERM (15)" }}</strong> 信号。
      </p>

      <div v-if="process.commandLine" class="hm-cmd-preview hm-mono">
        {{ process.commandLine }}
      </div>

      <div class="hm-alert-banner" :class="force ? 'danger' : 'warning'" role="alert">
        <AlertTriangle :size="16" />
        <span v-if="force">
          强制结束（SIGKILL）将由 Linux
          内核立即回收该进程，不给进程任何刷盘或清理钩子机会，可能导致未保存的数据丢失。若属于跨用户进程，系统将自动请求
          Sudo 提权。
        </span>
        <span v-else> 优雅结束（SIGTERM）将通知进程主动释放资源并安全退出。 </span>
      </div>
    </div>
  </FormModal>
</template>
