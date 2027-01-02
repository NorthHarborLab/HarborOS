<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { Fingerprint, ShieldAlert, ShieldCheck } from "lucide-vue-next";
import { computed } from "vue";
import { formatHostEndpoint } from "../definitions/hostHelpers";
import type { TofuVerificationPrompt } from "../definitions/types";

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
      <div class="ht-alert-banner" :class="prompt.mismatch ? 'danger' : 'warning'">
        <ShieldAlert v-if="prompt.mismatch" :size="16" />
        <Fingerprint v-else :size="16" />
        <div>
          <strong v-if="prompt.mismatch">
            检测到远端主机返回的公钥指纹与已钉扎记录不一致，可能存在主机重装或中间人攻击风险！
          </strong>
          <strong v-else> 首次连接该远程 Linux 主机，尚未绑定受信任的 SSH 主机公钥指纹。 </strong>
          <p class="ht-banner-sub">
            请在目标主机执行
            <code class="ht-inline-code">ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub</code>
            核对以下 SHA-256 指纹一致后再确认信任。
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

      <div v-if="prompt.mismatch && !canManageRemote" class="ht-alert-banner danger">
        <ShieldAlert :size="16" />
        <span>
          已钉扎公钥指纹变更需要
          <code class="ht-inline-code">host.remote/manage</code> 远程主机管理权限方可更新绑定。
        </span>
      </div>
      <div v-else class="ht-alert-banner info">
        <ShieldCheck :size="16" />
        <span>
          确认信任后，系统将钉扎该 SHA-256 指纹至主机档案并开启严格
          <code class="ht-inline-code">StrictHostKeyChecking=yes</code> 校验。
        </span>
      </div>
    </div>
  </FormModal>
</template>
