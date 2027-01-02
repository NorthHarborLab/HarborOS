<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { CheckCircle2, ShieldAlert } from "lucide-vue-next";
import { formatHostEndpoint } from "../definitions/hostHelpers";
import type { ProbeSnapshotDialogState } from "../definitions/types";
import { operationMessage } from "../operationMessages";

const props = defineProps<{
  snapshot: ProbeSnapshotDialogState | null;
  canConnect: boolean;
}>();

const emit = defineEmits<{
  close: [];
  "open-terminal": [state: ProbeSnapshotDialogState];
}>();

function onConfirm(): void {
  if (!props.snapshot || !props.canConnect) {
    emit("close");
    return;
  }
  emit("open-terminal", props.snapshot);
}
</script>

<template>
  <FormModal
    class="ht-compact-modal"
    :open="Boolean(snapshot)"
    title="远程主机连通性与指纹探测结果"
    :confirm-text="canConnect ? '打开 SSH 终端' : '关闭'"
    :show-reset="false"
    :maximizable="false"
    @cancel="emit('close')"
    @confirm="onConfirm"
  >
    <div v-if="snapshot" class="ht-modal-stack" data-testid="probe-result-modal">
      <div
        class="ht-probe-card"
        :data-verified="
          snapshot.result.authenticated || snapshot.result.trustedHostKey ? 'true' : 'false'
        "
      >
        <CheckCircle2
          v-if="snapshot.result.authenticated || snapshot.result.trustedHostKey"
          :size="16"
        />
        <ShieldAlert v-else :size="16" />
        <div class="ht-probe-card-body">
          <strong>
            {{
              snapshot.result.authenticated || snapshot.result.trustedHostKey
                ? operationMessage("probePassedSummary", snapshot.result.latencyMs ?? 0)
                : snapshot.result.message || operationMessage("probeFailedSummary")
            }}
          </strong>
          <p v-if="snapshot.result.errorCode" class="ht-probe-sub ht-mono">
            {{ operationMessage("probeErrorCode", snapshot.result.errorCode) }}
          </p>
        </div>
      </div>

      <div class="ht-kv-grid">
        <div class="ht-kv-card">
          <span class="ht-kv-label">主机名称</span>
          <strong>{{ snapshot.host.name }}</strong>
        </div>
        <div class="ht-kv-card">
          <span class="ht-kv-label">SSH 端点</span>
          <strong class="ht-mono ht-num">{{ formatHostEndpoint(snapshot.host) }}</strong>
        </div>
        <div class="ht-kv-card">
          <span class="ht-kv-label">发行版与架构</span>
          <strong>
            {{ snapshot.result.osPrettyName || "—" }}
            <template v-if="snapshot.result.architecture">
              ({{ snapshot.result.architecture }})
            </template>
          </strong>
        </div>
        <div class="ht-kv-card">
          <span class="ht-kv-label">Linux 内核版本</span>
          <strong class="ht-mono">{{ snapshot.result.kernelVersion || "—" }}</strong>
        </div>
        <div class="ht-kv-card">
          <span class="ht-kv-label">连续运行时长</span>
          <strong class="ht-num">{{ snapshot.result.uptimeSummary || "—" }}</strong>
        </div>
        <div class="ht-kv-card">
          <span class="ht-kv-label">平均负载 / 探测延迟</span>
          <strong class="ht-mono ht-num">
            {{ snapshot.result.loadAverage || "—" }}
            <template v-if="snapshot.result.latencyMs !== null">
              · {{ snapshot.result.latencyMs }} ms
            </template>
          </strong>
        </div>
        <div class="ht-kv-card span-2">
          <span class="ht-kv-label">
            已核验服务端公钥指纹
            <template v-if="snapshot.result.hostKeyAlgorithm">
              ({{ snapshot.result.hostKeyAlgorithm }})
            </template>
          </span>
          <code class="ht-fp-box ht-mono">
            {{ snapshot.result.serverFingerprint || snapshot.result.pinnedFingerprint || "—" }}
          </code>
        </div>
      </div>
    </div>
  </FormModal>
</template>
