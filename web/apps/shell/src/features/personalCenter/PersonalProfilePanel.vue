<script setup lang="ts">
import type { DesktopSelfState, DesktopSudoStatus } from "@desktop/contracts";
import {
  ChevronRight,
  MessageSquare,
  Pencil,
  Shield,
  ShieldAlert,
  ShieldCheck,
  ShieldOff,
  Terminal,
} from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, ref } from "vue";
import type { SupportedLocale } from "../settings/types";
import {
  formatLinuxUidGid,
  hasLinuxHostIdentity,
  isLinuxRootUid,
  resolveSudoViewState,
} from "./definitions";
import TelegramAccount from "./TelegramAccount.vue";

const props = defineProps<{
  state: DesktopSelfState;
  sudoStatus?: DesktopSudoStatus | null;
  busy: boolean;
  sudoBusy?: boolean;
  locale: SupportedLocale;
}>();

const emit = defineEmits<{
  edit: [];
  security: [];
  elevateSudo: [];
  revokeSudo: [];
  bindTelegram: [];
  unbindTelegram: [];
}>();

const en = computed(() => props.locale === "en-US");
const nowMs = ref(Date.now());
let timer: ReturnType<typeof setInterval> | undefined;

onMounted(() => {
  timer = setInterval(() => {
    nowMs.value = Date.now();
  }, 1000);
});

onBeforeUnmount(() => {
  if (timer) clearInterval(timer);
});

const birthdayText = computed(
  () =>
    props.state.birthday?.replaceAll("-", " / ") ||
    (en.value ? "Not set (optional)" : "未设置（选填）"),
);
const needsAttention = computed(
  () => props.state.mfaEmergencyDisabled || (props.state.mfaRequired && !props.state.mfaEnabled),
);
const securitySummary = computed(() => {
  if (props.state.mfaEmergencyDisabled) {
    return en.value
      ? "MFA is temporarily disabled"
      : props.state.mfaRequired
        ? "当前角色要求 MFA，账号已应急禁用"
        : "账号 MFA 已应急禁用";
  }
  if (props.state.mfaEnabled) {
    return en.value ? "Multi-factor authentication enabled" : "已启用多因素认证";
  }
  return en.value
    ? props.state.mfaRequired
      ? "MFA is required for your role"
      : "Multi-factor authentication not enabled"
    : props.state.mfaRequired
      ? "当前角色要求 MFA，请完成绑定"
      : "尚未启用多因素认证";
});
const showLinuxSection = computed(() => hasLinuxHostIdentity(props.state));
const linuxUidGidText = computed(() => formatLinuxUidGid(props.state));
const isRoot = computed(() => isLinuxRootUid(props.state.linuxUid));
const sudoView = computed(() => resolveSudoViewState(props.state, props.sudoStatus, nowMs.value));
</script>

<template>
  <section class="personal-profile-panel" aria-labelledby="pc-profile-heading">
    <header class="profile-heading">
      <div>
        <h2 id="pc-profile-heading">{{ en ? "Basic Profile" : "基本资料" }}</h2>
        <p>
          {{
            en
              ? "Manage your avatar, contact details and personal information"
              : "管理你的头像、联系方式与个人信息"
          }}
        </p>
      </div>
      <button
        type="button"
        class="button primary"
        data-testid="personal-center-edit-profile"
        :disabled="busy"
        @click="emit('edit')"
      >
        <Pencil :size="16" />
        <span>{{ en ? "Edit Profile" : "编辑资料" }}</span>
      </button>
    </header>

    <dl class="personal-fields">
      <div>
        <dt>{{ en ? "Display Name" : "显示名称" }}</dt>
        <dd>{{ state.displayName }}</dd>
      </div>
      <div>
        <dt>{{ en ? "Username" : "用户名" }}</dt>
        <dd>{{ state.username }}</dd>
      </div>
      <div>
        <dt>{{ en ? "Email" : "电子邮箱" }}</dt>
        <dd>{{ state.email || (en ? "Not set" : "未设置") }}</dd>
      </div>
      <div>
        <dt>{{ en ? "Phone" : "手机号" }}</dt>
        <dd>{{ state.phoneNumber || (en ? "Not set (optional)" : "未设置（选填）") }}</dd>
      </div>
      <div>
        <dt>Telegram</dt>
        <dd>
          <TelegramAccount
            :state="state"
            :busy="busy"
            :locale="locale"
            @bind="emit('bindTelegram')"
            @unbind="emit('unbindTelegram')"
          />
        </dd>
      </div>
      <div>
        <dt>{{ en ? "Birthday" : "生日" }}</dt>
        <dd>{{ birthdayText }}</dd>
      </div>
    </dl>

    <section
      v-if="showLinuxSection"
      class="linux-host-group"
      aria-labelledby="pc-linux-host-heading"
      data-testid="linux-host-account-info"
    >
      <div class="linux-host-header">
        <Terminal :size="16" />
        <h3 id="pc-linux-host-heading">
          {{ en ? "Linux Host Account" : "Linux 宿主机账号信息" }}
        </h3>
      </div>
      <dl class="personal-fields linux-host-fields">
        <div>
          <dt>Linux UID / GID</dt>
          <dd class="linux-inline-row">
            <span class="linux-mono-value tabular-nums">{{ linuxUidGidText }}</span>
            <span v-if="isRoot" class="linux-badge root">root</span>
          </dd>
        </div>
        <div>
          <dt>{{ en ? "Home Directory" : "主目录 (Home)" }}</dt>
          <dd class="linux-mono-value">{{ state.homeDirectory || "—" }}</dd>
        </div>
        <div>
          <dt>{{ en ? "Login Shell" : "登录 Shell" }}</dt>
          <dd class="linux-mono-value">{{ state.loginShell || "—" }}</dd>
        </div>
        <div>
          <dt>{{ en ? "Supplementary Groups" : "宿主机附加组" }}</dt>
          <dd>
            <div v-if="state.linuxGroups?.length" class="linux-badge-list">
              <span v-for="group in state.linuxGroups" :key="group" class="linux-badge group">{{
                group
              }}</span>
            </div>
            <span v-else class="linux-muted-text">
              {{ en ? "No supplementary groups" : "未分配附加组" }}
            </span>
          </dd>
        </div>
        <div>
          <dt>{{ en ? "Privileges" : "工作台特权" }}</dt>
          <dd class="linux-privilege-row">
            <div class="linux-badge-list">
              <span v-if="sudoView.isSuperAdmin" class="linux-badge super-admin">
                {{ en ? "Super Admin" : "超级管理员" }}
              </span>
              <span v-if="sudoView.allowSudo" class="linux-badge sudo-grant">
                {{ en ? "Sudo Allowed" : "允许 Sudo 提权" }}
              </span>
              <span
                v-if="!sudoView.isSuperAdmin && !sudoView.allowSudo"
                class="linux-badge neutral"
              >
                {{ en ? "Standard Account" : "普通受限账号" }}
              </span>
            </div>
            <div
              v-if="sudoView.allowSudo"
              class="sudo-live-bar"
              data-testid="sudo-session-control"
            >
              <span v-if="sudoView.elevated" class="linux-badge sudo-active">
                {{ en ? "Elevated" : "当前已提权" }}
                <template v-if="sudoView.remainingLabel">
                  · {{ sudoView.remainingLabel }}
                </template>
              </span>
              <span v-else class="linux-badge neutral">
                {{ en ? "Not Elevated" : "未提权" }}
              </span>
              <button
                v-if="sudoView.elevated"
                type="button"
                class="button secondary sudo-action-btn"
                :disabled="busy || sudoBusy"
                data-testid="revoke-sudo-btn"
                @click="emit('revokeSudo')"
              >
                <ShieldOff :size="14" />
                <span>{{ en ? "Drop Sudo" : "退出提权" }}</span>
              </button>
              <button
                v-else
                type="button"
                class="button secondary sudo-action-btn"
                :disabled="busy || sudoBusy"
                data-testid="request-sudo-btn"
                @click="emit('elevateSudo')"
              >
                <Shield :size="14" />
                <span>{{ en ? "Elevate" : "立即提权" }}</span>
              </button>
            </div>
          </dd>
        </div>
      </dl>
    </section>

    <footer class="profile-security-summary">
      <div class="security-summary-message" :class="{ attention: needsAttention }">
        <ShieldAlert v-if="needsAttention" :size="36" />
        <ShieldCheck v-else :size="36" />
        <div>
          <strong>{{ securitySummary }}</strong>
          <p>
            {{
              en
                ? "Go to Account Security to manage password and MFA."
                : "前往账号安全管理密码与多因素认证。"
            }}
          </p>
        </div>
      </div>
      <div class="session-limit">
        <MessageSquare :size="20" />
        <div>
          <span>{{ en ? "Session Limit" : "会话上限" }}</span>
          <strong>{{ state.currentSessionLimit }}</strong>
        </div>
      </div>
      <button type="button" class="button secondary" @click="emit('security')">
        <span>{{ en ? "Manage Security" : "管理账号安全" }}</span>
        <ChevronRight :size="16" />
      </button>
    </footer>
  </section>
</template>

<style scoped>
dd {
  overflow-wrap: anywhere;
}
.pc-muted-readonly {
  color: var(--text-muted);
  font-size: 12px;
}
</style>
