<script setup lang="ts">
import ProfileDetails from "./ProfileDetails.vue";
import type { DesktopSelfState, DesktopSudoStatus } from "@harbor/desktop-sdk";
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
import {
  formatLinuxUidGid,
  hasLinuxHostIdentity,
  isLinuxRootUid,
  resolveSudoViewState,
} from "../definitions/personalDetails";

const props = defineProps<{
  state: DesktopSelfState;
  sudoStatus?: DesktopSudoStatus | null;
  busy: boolean;
  sudoBusy?: boolean;
}>();
const emit = defineEmits<{
  edit: [];
  bind: [];
  unbind: [];
  security: [];
  elevateSudo: [];
  revokeSudo: [];
}>();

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

const needsAttention = computed(
  () => props.state.mfaEmergencyDisabled || (props.state.mfaRequired && !props.state.mfaEnabled),
);
const securitySummary = computed(() => {
  if (props.state.mfaEmergencyDisabled)
    return props.state.mfaRequired ? "当前角色要求 MFA，账号已应急禁用" : "账号 MFA 已应急禁用";
  if (props.state.mfaEnabled) return "已启用多因素认证";
  return props.state.mfaRequired ? "当前角色要求 MFA，请完成绑定" : "尚未启用多因素认证";
});
const showLinuxSection = computed(() => hasLinuxHostIdentity(props.state));
const linuxUidGidText = computed(() => formatLinuxUidGid(props.state));
const isRoot = computed(() => isLinuxRootUid(props.state.linuxUid));
const sudoView = computed(() => resolveSudoViewState(props.state, props.sudoStatus, nowMs.value));
</script>
<template>
  <section class="personal-profile-panel" aria-labelledby="profile-heading">
    <header class="profile-heading">
      <div>
        <h2 id="profile-heading">基本资料</h2>
        <p>管理你的头像、联系方式与个人信息</p>
      </div>
      <button type="button" class="button primary" :disabled="busy" @click="emit('edit')">
        <Pencil :size="16" />编辑资料
      </button>
    </header>
    <ProfileDetails
      :state="state"
      :busy="busy || Boolean(sudoBusy)"
      @bind="emit('bind')"
      @unbind="emit('unbind')"
    />

    <section
      v-if="showLinuxSection"
      class="linux-host-group"
      aria-labelledby="linux-host-heading"
      data-testid="linux-host-account-info"
    >
      <div class="linux-host-header">
        <Terminal :size="16" />
        <h3 id="linux-host-heading">Linux 宿主机账号信息</h3>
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
          <dt>主目录 (Home)</dt>
          <dd class="linux-mono-value">{{ state.homeDirectory || "—" }}</dd>
        </div>
        <div>
          <dt>登录 Shell</dt>
          <dd class="linux-mono-value">{{ state.loginShell || "—" }}</dd>
        </div>
        <div>
          <dt>宿主机附加组</dt>
          <dd>
            <div v-if="state.linuxGroups?.length" class="linux-badge-list">
              <span v-for="group in state.linuxGroups" :key="group" class="linux-badge group">{{
                group
              }}</span>
            </div>
            <span v-else class="linux-muted-text">未分配附加组</span>
          </dd>
        </div>
        <div>
          <dt>工作台特权</dt>
          <dd class="linux-privilege-row">
            <div class="linux-badge-list">
              <span v-if="sudoView.isSuperAdmin" class="linux-badge super-admin">超级管理员</span>
              <span v-if="sudoView.allowSudo" class="linux-badge sudo-grant">允许 Sudo 提权</span>
              <span v-if="!sudoView.isSuperAdmin && !sudoView.allowSudo" class="linux-badge neutral"
                >普通受限账号</span
              >
            </div>
            <div v-if="sudoView.allowSudo" class="sudo-live-bar" data-testid="sudo-session-control">
              <span v-if="sudoView.elevated" class="linux-badge sudo-active">
                当前已提权<template v-if="sudoView.remainingLabel">
                  · {{ sudoView.remainingLabel }}</template
                >
              </span>
              <span v-else class="linux-badge neutral">未提权</span>
              <button
                v-if="sudoView.elevated"
                type="button"
                class="button secondary sudo-action-btn"
                :disabled="busy || sudoBusy"
                data-testid="revoke-sudo-btn"
                @click="emit('revokeSudo')"
              >
                <ShieldOff :size="14" />退出提权
              </button>
              <button
                v-else
                type="button"
                class="button secondary sudo-action-btn"
                :disabled="busy || sudoBusy"
                data-testid="request-sudo-btn"
                @click="emit('elevateSudo')"
              >
                <Shield :size="14" />立即提权
              </button>
            </div>
          </dd>
        </div>
      </dl>
    </section>

    <footer class="profile-security-summary">
      <div class="security-summary-message" :class="{ attention: needsAttention }">
        <ShieldAlert v-if="needsAttention" :size="36" /><ShieldCheck v-else :size="36" />
        <div>
          <strong>{{ securitySummary }}</strong>
          <p>前往账号安全管理密码与多因素认证。</p>
        </div>
      </div>
      <div class="session-limit">
        <MessageSquare :size="20" />
        <div>
          <span>会话上限</span><strong>{{ state.currentSessionLimit }}</strong>
        </div>
      </div>
      <button type="button" class="button secondary" @click="emit('security')">
        管理账号安全<ChevronRight :size="16" />
      </button>
    </footer>
  </section>
</template>
