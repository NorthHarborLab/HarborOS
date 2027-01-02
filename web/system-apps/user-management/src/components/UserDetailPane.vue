<script setup lang="ts">
import type { DesktopEnumDictionaries } from "@mistyberry/desktop-sdk";
import EnumTag from "@mistyberry/desktop-sdk/ui/EnumTag.vue";
import {
  KeyRound,
  LaptopMinimalCheck,
  Monitor,
  ShieldCheck,
  Terminal,
  UserRound,
} from "lucide-vue-next";
import { computed } from "vue";
import type { GovernanceAccess, GovernanceKind } from "../definitions/governance";
import type { PersonAction } from "../definitions/permissions";
import type { LookupItem, PersonRow } from "../definitions/types";
import { rowActions, type MoreAction } from "../definitions/rowActions";
import {
  fieldText,
  formatUidGid,
  isRootAccount,
  loginTime,
  roleSummary,
  sessionPolicy,
  userInitial,
  userName,
  userStatus,
} from "../definitions/format";
import RowMoreActionsMenu from "./RowMoreActionsMenu.vue";

const props = defineProps<{
  user: PersonRow;
  roles: LookupItem[];
  canReadRoles: boolean;
  dictionaries: DesktopEnumDictionaries;
  actions: Record<PersonAction, boolean>;
  access: Record<GovernanceKind, GovernanceAccess>;
  busy: boolean;
}>();
defineEmits<{ edit: []; toggle: []; select: [action: MoreAction]; menu: [open: boolean] }>();
const available = computed(() => rowActions(props.user, props.actions, props.access));
const root = computed(() => isRootAccount(props.user));
const identity = computed(() => formatUidGid(props.user));
const rolesLabel = computed(() => roleSummary(props.user.roleIds, props.canReadRoles));
const roleNames = computed(() => new Map(props.roles.map((role) => [role.id, role.name])));
function privilege(value: boolean | undefined, enabled: string, disabled: string) {
  if (value === undefined) return "无查看权限";
  return value ? enabled : disabled;
}
const profile = [
  { key: "username", label: "用户名", style: "mono" },
  { key: "displayName", label: "显示名称", style: "" },
  { key: "email", label: "邮箱", style: "" },
  { key: "phoneNumber", label: "手机号", style: "tabular-value" },
  { key: "birthday", label: "生日", style: "tabular-value" },
] as const;
</script>
<template>
  <section class="user-detail-pane" aria-label="用户档案">
    <header class="user-hero-card">
      <div class="user-identity">
        <span
          class="user-avatar"
          :class="{ root, muted: user.isArchived || user.isActive === false }"
          aria-hidden="true"
          >{{ userInitial(user) }}</span
        >
        <div class="identity-copy">
          <div class="hero-line">
            <h2 class="user-hero-name">{{ userName(user) }}</h2>
            <EnumTag
              :dictionaries="dictionaries"
              dictionary="enum.identity-user-status"
              :value="userStatus(user)"
            />
            <span v-if="root" class="linux-pill root">root</span>
            <span v-if="user.isSuperAdmin" class="linux-pill super-admin">超级管理员</span>
            <span v-if="user.allowSudo" class="linux-pill sudo">Sudo</span>
          </div>
          <div class="hero-line hero-meta tabular-value">
            <code v-if="user.username !== undefined">@{{ user.username }}</code>
            <span v-else>用户名无查看权限</span>
            <code
              v-if="
                user.linuxUid !== undefined && user.linuxGid !== undefined && user.linuxUid >= 0
              "
              >UID:GID {{ identity }}</code
            >
            <span v-if="user.lastLoginAt !== undefined"
              >{{ user.lastLoginAt ? "上次登录 " : "" }}{{ loginTime(user.lastLoginAt) }}</span
            >
          </div>
        </div>
      </div>
      <div
        v-if="available.edit || available.toggle || available.more.length"
        class="user-hero-actions"
        role="group"
        aria-label="用户操作"
      >
        <button
          v-if="available.edit"
          type="button"
          class="button"
          :disabled="busy"
          @click="$emit('edit')"
        >
          编辑
        </button>
        <button
          v-if="available.toggle"
          type="button"
          class="button"
          :disabled="busy"
          @click="$emit('toggle')"
        >
          {{ user.isActive ? "停用" : "启用" }}
        </button>
        <RowMoreActionsMenu
          v-if="available.more.length"
          :items="available.more"
          :disabled="busy"
          @open="$emit('menu', $event)"
          @select="$emit('select', $event)"
        />
      </div>
    </header>
    <div class="user-bento-grid">
      <section>
        <h3><UserRound :size="14" />基本资料与联系方式</h3>
        <dl>
          <div v-for="item in profile" :key="item.key">
            <dt>{{ item.label }}</dt>
            <dd :class="[item.style, { 'empty-value': user[item.key] === undefined }]">
              {{ fieldText(user[item.key]) }}
            </dd>
          </div>
        </dl>
      </section>
      <section>
        <h3><Terminal :size="14" />宿主机 Linux 账号</h3>
        <dl>
          <div>
            <dt>UID : GID</dt>
            <dd
              class="mono tabular-value"
              :class="{ 'empty-value': user.linuxUid === undefined || user.linuxGid === undefined }"
            >
              {{ identity }} <span v-if="root" class="linux-pill root">root</span>
            </dd>
          </div>
          <div>
            <dt>主目录</dt>
            <dd class="mono" :class="{ 'empty-value': user.homeDirectory === undefined }">
              {{ fieldText(user.homeDirectory) }}
            </dd>
          </div>
          <div>
            <dt>登录 Shell</dt>
            <dd class="mono" :class="{ 'empty-value': user.loginShell === undefined }">
              {{ fieldText(user.loginShell) }}
            </dd>
          </div>
          <div>
            <dt>宿主机用户组</dt>
            <dd v-if="user.linuxGroups === undefined" class="empty-value">无查看权限</dd>
            <dd v-else-if="!user.linuxGroups.length">—</dd>
            <dd v-else class="linux-pill-list">
              <span v-for="group in user.linuxGroups" :key="group" class="linux-pill neutral">{{
                group
              }}</span>
            </dd>
          </div>
        </dl>
      </section>
      <section>
        <h3><ShieldCheck :size="14" />可用软件与访问控制</h3>
        <dl>
          <div>
            <dt>已授权软件</dt>
            <dd v-if="rolesLabel" class="empty-value">{{ rolesLabel }}</dd>
            <dd v-else class="linux-pill-list">
              <span v-for="id in user.roleIds" :key="id" class="linux-pill role">{{
                roleNames.get(id) || "名称不可用"
              }}</span>
            </dd>
          </div>
          <div>
            <dt>工作台特权</dt>
            <dd class="privileges">
              <span
                >超级管理员
                <strong :class="{ 'empty-value': user.isSuperAdmin === undefined }">{{
                  privilege(user.isSuperAdmin, "已开启", "未开启")
                }}</strong></span
              >
              <span
                >Sudo 提权
                <strong :class="{ 'empty-value': user.allowSudo === undefined }">{{
                  privilege(user.allowSudo, "允许", "未授权")
                }}</strong></span
              >
            </dd>
          </div>
          <div>
            <dt>并发会话策略</dt>
            <dd
              class="tabular-value"
              :class="{ 'empty-value': user.allowMultipleSessions === undefined }"
            >
              {{ sessionPolicy(user) }}
            </dd>
          </div>
        </dl>
      </section>
      <section>
        <h3><KeyRound :size="14" />登录活动与安全治理</h3>
        <dl>
          <div>
            <dt>上次登录时间</dt>
            <dd class="tabular-value" :class="{ 'empty-value': user.lastLoginAt === undefined }">
              {{ loginTime(user.lastLoginAt) }}
            </dd>
          </div>
          <div>
            <dt>上次登录 IP</dt>
            <dd
              class="mono tabular-value"
              :class="{ 'empty-value': user.lastLoginIp === undefined }"
            >
              {{ fieldText(user.lastLoginIp) }}
            </dd>
          </div>
        </dl>
        <div v-if="access.sessions.read || access.devices.read" class="governance-links">
          <button
            v-if="access.sessions.read"
            class="button"
            type="button"
            :disabled="busy"
            @click="$emit('select', 'sessions')"
          >
            <Monitor :size="14" />查看用户会话
          </button>
          <button
            v-if="access.devices.read"
            class="button"
            type="button"
            :disabled="busy"
            @click="$emit('select', 'devices')"
          >
            <LaptopMinimalCheck :size="14" />查看信任设备
          </button>
        </div>
      </section>
    </div>
  </section>
</template>
<style scoped>
.user-detail-pane {
  background: var(--canvas);
  flex: 1;
  min-width: 0;
  min-height: 0;
  overflow-y: auto;
  overflow-x: hidden;
  padding: 14px 16px;
  container-type: inline-size;
  font-size: 13px;
  line-height: 20px;
  overflow-wrap: anywhere;
}
@media (prefers-reduced-motion: no-preference) {
  .user-detail-pane {
    animation: reveal 120ms ease-out;
  }
}
@keyframes reveal {
  from {
    opacity: 0.55;
  }
  to {
    opacity: 1;
  }
}
.user-hero-card,
.user-bento-grid > section {
  background: var(--surface);
  border: 1px solid var(--border);
  border-radius: 8px;
  padding: 14px 16px;
  min-width: 0;
}
.user-hero-card,
.user-identity,
.hero-line,
.user-hero-actions,
.governance-links,
h3 {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}
.user-hero-card {
  justify-content: space-between;
  gap: 12px;
  margin-bottom: 12px;
}
.user-identity {
  flex: 1 1 280px;
  min-width: 0;
  flex-wrap: nowrap;
  gap: 12px;
}
.user-hero-actions {
  margin-left: auto;
}
.identity-copy {
  min-width: 0;
}
.user-avatar {
  width: 44px;
  height: 44px;
  border-radius: 10px;
  font-size: 20px;
}
.user-hero-name {
  margin: 0;
  font-size: 18px;
  line-height: 24px;
  font-weight: 600;
  color: var(--text-strong);
}
.hero-meta {
  margin-top: 4px;
  gap: 2px 12px;
  font-size: 12px;
  color: var(--text-muted);
}
.user-bento-grid {
  display: grid;
  grid-template-columns: 1fr;
  gap: 12px;
}
@container (min-width:600px) {
  .user-bento-grid {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
}
h3 {
  font-size: 14px;
  font-weight: 600;
  color: var(--text-strong);
  margin: 0 0 6px;
}
h3 svg {
  color: var(--accent-text);
}
dl,
dd {
  margin: 0;
}
dl > div {
  display: grid;
  grid-template-columns: 80px minmax(0, 1fr);
  align-items: baseline;
  gap: 10px;
  min-height: 44px;
  padding: 10px 0;
}
dl > div + div,
.governance-links {
  border-top: 1px solid var(--border);
}
dt {
  color: var(--text-muted);
  white-space: nowrap;
}
.mono {
  font-family: var(--font-mono);
}
.linux-pill-list .linux-pill {
  display: block;
  max-width: 100%;
  white-space: normal;
  border-radius: 11px;
  overflow-wrap: anywhere;
}
.role {
  font-weight: 500;
  color: var(--accent-text);
  border-color: var(--accent-border);
  background: var(--accent-subtle);
}
.privileges {
  display: flex;
  flex-wrap: wrap;
  gap: 4px 16px;
}
.privileges span {
  white-space: nowrap;
  flex: none;
}
.privileges strong {
  font-weight: 600;
  margin-left: 4px;
}
.governance-links {
  padding-top: 14px;
}
</style>
