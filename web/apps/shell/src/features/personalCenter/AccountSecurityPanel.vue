<script setup lang="ts">
import type { DesktopSelfState } from "@desktop/contracts";
import { Cpu, KeyRound, ShieldCheck } from "lucide-vue-next";
import { computed } from "vue";
import type { SupportedLocale } from "../settings/types";
import type { TpmStatusSummary } from "./definitions";

const props = defineProps<{
  state: DesktopSelfState;
  tpmStatus?: TpmStatusSummary | null;
  busy: boolean;
  locale: SupportedLocale;
}>();

const emit = defineEmits<{
  mfa: [];
  password: [];
}>();

const en = computed(() => props.locale === "en-US");

const tpmDetail = computed(() => {
  const tpm = props.tpmStatus;
  if (!tpm) return en.value ? "Checking hardware TPM 2.0…" : "正在探测硬件 TPM 2.0…";
  if (tpm.available) {
    const parts = [tpm.devicePath, tpm.manufacturer, tpm.firmwareVersion].filter(Boolean);
    return en.value ? `Ready (${parts.join(" · ")})` : `已就绪 (${parts.join(" · ")})`;
  }
  return tpm.error
    ? en.value
      ? `Unavailable (${tpm.error})`
      : `未就绪 (${tpm.error})`
    : en.value
      ? "Unavailable"
      : "未就绪";
});
</script>

<template>
  <section class="account-security-panel" aria-labelledby="pc-security-heading">
    <header class="profile-heading">
      <div>
        <h2 id="pc-security-heading">{{ en ? "Account Security" : "账号安全" }}</h2>
        <p>
          {{
            en
              ? "Manage your sign-in password, MFA, and hardware security status"
              : "管理登录密码与多因素认证，保护你的账号"
          }}
        </p>
      </div>
    </header>

    <div class="security-setting-row">
      <ShieldCheck :size="24" />
      <div>
        <h3>
          MFA
          {{
            state.mfaEmergencyDisabled
              ? en
                ? "Disabled (Emergency)"
                : "应急禁用"
              : state.mfaEnabled
                ? en
                  ? "Enabled"
                  : "已启用"
                : en
                  ? "Not Enabled"
                  : "未启用"
          }}
        </h3>
        <p v-if="state.mfaRequired" class="security-warning">
          {{ en ? "MFA is required for your role" : "当前角色要求 MFA" }}
        </p>
        <p v-else>
          {{
            en
              ? "Use an authenticator app for extra protection when signing in"
              : "使用身份验证器为登录提供额外保护"
          }}
        </p>
      </div>
      <button
        type="button"
        class="button secondary"
        data-testid="personal-center-manage-mfa"
        :disabled="busy"
        @click="emit('mfa')"
      >
        {{ en ? "Manage MFA" : "管理 MFA" }}
      </button>
    </div>

    <div class="security-setting-row">
      <KeyRound :size="24" />
      <div>
        <h3>{{ en ? "Sign-in Password" : "登录密码" }}</h3>
        <p>
          {{
            en
              ? "Changing your password updates your host Linux account via PAM and revokes other sessions."
              : "修改密码将通过 Linux PAM 同步更新当前宿主机系统账号的登录密码；更新后其他活动会话将失效。"
          }}
        </p>
      </div>
      <button
        type="button"
        class="button secondary"
        data-testid="personal-center-change-password"
        :disabled="busy"
        @click="emit('password')"
      >
        {{ en ? "Change Password" : "修改密码" }}
      </button>
    </div>

    <div class="security-setting-row" data-testid="personal-center-tpm-row">
      <Cpu :size="24" />
      <div>
        <h3>{{ en ? "TPM 2.0 Hardware Protection" : "TPM 2.0 硬件保护" }}</h3>
        <p>{{ tpmDetail }}</p>
      </div>
      <span
        class="pc-tpm-pill"
        :class="{ ready: tpmStatus?.available }"
        data-testid="personal-center-tpm-badge"
      >
        {{
          tpmStatus?.available
            ? en
              ? `TPM 2.0 ${tpmStatus.manufacturer || "Ready"}`
              : `TPM 2.0 ${tpmStatus.manufacturer || "已就绪"}`
            : en
              ? "Software"
              : "未就绪"
        }}
      </span>
    </div>

    <dl class="personal-fields">
      <div>
        <dt>{{ en ? "Session Limit" : "会话上限" }}</dt>
        <dd>{{ state.currentSessionLimit }}</dd>
      </div>
    </dl>
  </section>
</template>

<style scoped>
.pc-tpm-pill {
  display: inline-flex;
  align-items: center;
  padding: 3px 10px;
  border-radius: 999px;
  font-size: 12px;
  font-weight: 600;
  white-space: nowrap;
  color: var(--text-muted);
  background: var(--surface-muted);
  border: 1px solid var(--border);
}
.pc-tpm-pill.ready {
  color: var(--success);
  background: var(--success-soft);
  border-color: color-mix(in srgb, var(--success) 32%, var(--border));
}
</style>
