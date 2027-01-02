<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { KeyRound, ShieldAlert, Terminal } from "lucide-vue-next";
import FormModal from "@desktop/ui/FormModal.vue";
import { useAuthStore } from "../auth/store";
import { useSudoStore } from "./store";

const auth = useAuthStore();
const sudo = useSudoStore();

const password = ref("");
const mfaCode = ref("");

watch(
  () => sudo.promptOpen,
  () => {
    password.value = "";
    mfaCode.value = "";
  },
);

const canSubmit = computed(() => {
  if (!password.value) return false;
  if (sudo.requireMfa && !/^\d{6}$/.test(mfaCode.value.trim())) return false;
  return true;
});

const accountBadge = computed(() => {
  const user = auth.user;
  if (!user) return "当前用户";
  return user.linuxUid !== undefined ? `${user.username} (UID ${user.linuxUid})` : user.username;
});

async function handleConfirm(): Promise<void> {
  const secret = password.value;
  const otp = mfaCode.value.trim();
  await sudo.submitElevation(secret, otp || undefined);
  if (!sudo.promptOpen) {
    password.value = "";
    mfaCode.value = "";
  }
}

function handleCancel(): void {
  password.value = "";
  mfaCode.value = "";
  sudo.cancelElevation();
}
</script>

<template>
  <FormModal
    :open="sudo.promptOpen"
    title="Sudo 管理员提权验证"
    :maximizable="false"
    :show-reset="false"
    :busy="sudo.busy"
    :confirm-disabled="!canSubmit"
    confirm-text="验证并提权"
    busy-text="验证中…"
    @cancel="handleCancel"
    @confirm="handleConfirm"
  >
    <div class="sudo-modal-content" data-testid="sudo-elevation-modal">
      <div class="sudo-banner">
        <span class="sudo-banner-icon" aria-hidden="true">
          <ShieldAlert :size="18" />
        </span>
        <div class="sudo-banner-copy">
          <strong>宿主安全隔离验证</strong>
          <p>Linux 登录密码仅由桌面宿主直连系统 PAM 校验，应用模块无法读取你的密码。</p>
        </div>
      </div>

      <div class="sudo-context-card">
        <div class="sudo-context-row">
          <span class="sudo-context-label"><Terminal :size="14" />宿主机账号</span>
          <code class="sudo-account-code">{{ accountBadge }}</code>
        </div>
        <div v-if="sudo.promptAppName" class="sudo-context-row">
          <span class="sudo-context-label">发起应用</span>
          <span class="sudo-context-value">{{ sudo.promptAppName }}</span>
        </div>
        <div v-if="sudo.promptReason" class="sudo-context-row">
          <span class="sudo-context-label">提权原因</span>
          <span class="sudo-context-value">{{ sudo.promptReason }}</span>
        </div>
      </div>

      <p
        v-if="sudo.status && !sudo.status.hostAgentConnected"
        class="sudo-agent-warning"
        role="status"
      >
        当前未连接 MistyBerry.HostAgent 特权守护进程，提权后跨用户或 root 级系统操作可能受限。
      </p>

      <label class="field">
        <span>当前 Linux 登录密码</span>
        <input
          v-model="password"
          type="password"
          name="sudoPassword"
          autocomplete="current-password"
          placeholder="输入宿主机 Linux 账号密码"
          :disabled="sudo.busy"
          required
        />
      </label>

      <label v-if="sudo.requireMfa" class="field">
        <span class="sudo-mfa-label"><KeyRound :size="14" />双因素动态验证码 (6 位)</span>
        <input
          v-model="mfaCode"
          type="text"
          name="sudoMfaCode"
          inputmode="numeric"
          autocomplete="one-time-code"
          maxlength="6"
          pattern="[0-9]{6}"
          class="sudo-mfa-input"
          placeholder="000000"
          :disabled="sudo.busy"
          required
        />
      </label>

      <p v-if="sudo.error" class="sudo-error" role="alert">{{ sudo.error }}</p>
    </div>
  </FormModal>
</template>

<style scoped>
.sudo-modal-content {
  display: flex;
  flex-direction: column;
  gap: 14px;
  font-family: var(--font-sans);
}

.sudo-banner {
  display: flex;
  align-items: flex-start;
  gap: 12px;
  padding: 12px 14px;
  border: 1px solid var(--accent-border);
  border-radius: 6px;
  background: var(--accent-soft);
}

.sudo-banner-icon {
  display: grid;
  flex: none;
  width: 32px;
  height: 32px;
  place-items: center;
  border-radius: 6px;
  background: var(--surface);
  border: 1px solid var(--border);
  color: var(--accent-text);
}

.sudo-banner-copy {
  min-width: 0;
  flex: 1;
}

.sudo-banner-copy strong {
  display: block;
  color: var(--text-strong);
  font-size: 13px;
  font-weight: 600;
  line-height: 18px;
}

.sudo-banner-copy p {
  margin: 4px 0 0;
  color: var(--text-muted);
  font-size: 12px;
  line-height: 18px;
}

.sudo-context-card {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 10px 12px;
  border: 1px solid var(--border);
  border-radius: 6px;
  background: var(--surface-muted);
}

.sudo-context-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  font-size: 12px;
  line-height: 18px;
}

.sudo-context-label {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  flex: none;
  color: var(--text-muted);
}

.sudo-context-label > svg {
  display: block;
  flex: none;
}

.sudo-context-value {
  color: var(--text-strong);
  font-weight: 500;
  text-align: right;
  overflow-wrap: anywhere;
}

.sudo-account-code {
  padding: 2px 6px;
  border: 1px solid var(--border);
  border-radius: 4px;
  background: var(--surface);
  color: var(--text-strong);
  font-family: var(--font-mono);
  font-size: 12px;
  font-variant-numeric: tabular-nums;
}

.sudo-agent-warning {
  margin: 0;
  padding: 8px 12px;
  border: 1px solid color-mix(in srgb, var(--warning) 36%, var(--border));
  border-radius: 6px;
  background: var(--warning-soft);
  color: var(--warning);
  font-size: 12px;
  line-height: 18px;
}

.field {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.field > span {
  color: var(--text-strong);
  font-size: 13px;
  font-weight: 500;
}

.sudo-mfa-label {
  display: inline-flex;
  align-items: center;
  gap: 6px;
}

.sudo-mfa-label > svg {
  display: block;
  flex: none;
}

.field input {
  width: 100%;
  min-height: 34px;
  padding: 6px 10px;
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  background: var(--control);
  color: var(--text);
  font-family: var(--font-sans);
  font-size: 13px;
}

.field input:focus-visible {
  outline: none;
  border-color: var(--accent);
  box-shadow: 0 0 0 3px var(--focus-ring);
}

.field input.sudo-mfa-input {
  font-family: var(--font-mono);
  font-variant-numeric: tabular-nums;
  letter-spacing: 0.16em;
}

.sudo-error {
  margin: 0;
  padding: 8px 12px;
  border: 1px solid color-mix(in srgb, var(--danger) 32%, var(--border));
  border-radius: 6px;
  background: var(--danger-soft);
  color: var(--danger);
  font-size: 12px;
  line-height: 18px;
}
</style>
