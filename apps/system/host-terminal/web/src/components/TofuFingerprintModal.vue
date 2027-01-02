<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { Fingerprint, ShieldAlert, ShieldCheck } from "lucide-vue-next";
import { computed } from "vue";
import { formatHostEndpoint } from "../definitions/hostHelpers";
import type { TofuVerificationPrompt } from "../definitions/types";
import { operationMessage } from "../operationMessages";

const props = defineProps<{
  prompt: TofuVerificationPrompt | null;
  busy: boolean;
  canManageRemote: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  trust: [prompt: TofuVerificationPrompt];
}>();

const canConfirmTrust = computed(() => {
  if (!props.prompt) return false;
  if (props.prompt.mismatch && !props.canManageRemote) return false;
  return true;
});

const modalTitle = computed(() => {
  if (!props.prompt) return "核验 SSH 主机公钥指纹";
  return props.prompt.mismatch
    ? "警告：远程主机 SSH 公钥指纹发生变更"
    : "首次连接主机公钥指纹核验 (TOFU)";
});

const confirmButtonText = computed(() => {
  if (!props.prompt) return "确认信任";
  if (props.prompt.mismatch) {
    return "替换钉扎指纹并重连";
  }
  return props.prompt.source === "terminal" ? "信任指纹并立即连接终端" : "信任并绑定主机指纹";
});

function onConfirm(): void {
  if (!props.prompt || !canConfirmTrust.value || props.busy) return;
  emit("trust", props.prompt);
}
</script>

<template>
  <FormModal
    class="ht-compact-modal"
    :open="Boolean(prompt)"
    :busy="busy"
    :title="modalTitle"
    :confirm-text="confirmButtonText"
    :confirm-disabled="!canConfirmTrust"
    :show-reset="false"
    :maximizable="false"
    busy-text="正在绑定指纹并验证…"
    @cancel="emit('cancel')"
    @confirm="onConfirm"
  >
    <div v-if="prompt" class="ht-modal-stack" data-testid="tofu-fingerprint-modal">
      <div class="ht-tofu-summary" :data-mismatch="prompt.mismatch ? 'true' : 'false'">
        <ShieldAlert v-if="prompt.mismatch" :size="16" />
        <Fingerprint v-else :size="16" />
        <div class="ht-tofu-summary-body">
          <strong>
            {{
              prompt.mismatch
                ? operationMessage("tofuMismatchLead")
                : operationMessage("tofuFirstLead")
            }}
          </strong>
          <p class="ht-confirm-desc">
            {{ operationMessage("tofuVerifyCmdPrefix") }}
            <code class="ht-inline-code">ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub</code>
          </p>
        </div>
      </div>

      <div class="ht-kv-grid">
        <div class="ht-kv-card">
          <span class="ht-kv-label">目标远程主机</span>
          <strong>{{ prompt.host.name }}</strong>
        </div>
        <div class="ht-kv-card">
          <span class="ht-kv-label">连接端点与算法</span>
          <strong class="ht-mono ht-num">
            {{ formatHostEndpoint(prompt.host) }}
            <template v-if="prompt.hostKeyAlgorithm"> ({{ prompt.hostKeyAlgorithm }})</template>
          </strong>
        </div>

        <div v-if="prompt.mismatch && prompt.pinnedFingerprint" class="ht-kv-card span-2">
          <span class="ht-kv-label">原已钉扎公钥指纹</span>
          <code class="ht-fp-box muted ht-mono">{{ prompt.pinnedFingerprint }}</code>
        </div>

        <div class="ht-kv-card span-2">
          <span class="ht-kv-label">本次服务端呈现 SHA-256 公钥指纹</span>
          <code class="ht-fp-box highlight ht-mono" data-testid="tofu-server-fingerprint">
            {{ prompt.serverFingerprint }}
          </code>
        </div>
      </div>

      <p v-if="prompt.mismatch && !canManageRemote" class="ht-security-note is-danger">
        <ShieldAlert :size="14" />
        <span>{{ operationMessage("tofuManageRequiredNote") }}</span>
      </p>
      <p v-else class="ht-security-note">
        <ShieldCheck :size="14" />
        <span>{{ operationMessage("tofuStrictCheckNote") }}</span>
      </p>
    </div>
  </FormModal>
</template>
