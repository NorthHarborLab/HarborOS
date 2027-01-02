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
import type { GovernanceAccess, GovernanceKind } from "../definitions/governance";
import type { PersonAction } from "../definitions/permissions";
import { rowActions, type MoreAction } from "../definitions/rowActions";
import type { LookupItem, PersonRow } from "../definitions/types";
import { t } from "../i18n";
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
  if (value === undefined) return t("noViewPermission");
  return value ? enabled : disabled;
}
const profile = computed(
  () =>
    [
      { key: "username", label: t("fieldUsername"), style: "mono" },
      { key: "displayName", label: t("fieldDisplayName"), style: "" },
      { key: "email", label: t("fieldEmail"), style: "" },
      { key: "phoneNumber", label: t("fieldPhone"), style: "tabular-value" },
      { key: "birthday", label: t("fieldBirthday"), style: "tabular-value" },
    ] as const,
);
</script>
<template>
  <section class="user-detail-pane" :aria-label="t('userProfileAria')">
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
            <span v-if="user.isSuperAdmin" class="linux-pill super-admin">{{
              t("superAdminFull")
            }}</span>
            <span v-if="user.allowSudo" class="linux-pill sudo">Sudo</span>
          </div>
          <div class="hero-line hero-meta tabular-value">
            <code v-if="user.username !== undefined">@{{ user.username }}</code>
            <span v-else>{{ t("usernameHidden") }}</span>
            <code
              v-if="
                user.linuxUid !== undefined && user.linuxGid !== undefined && user.linuxUid >= 0
              "
              >UID:GID {{ identity }}</code
            >
            <span v-if="user.lastLoginAt !== undefined"
              >{{ user.lastLoginAt ? t("lastLoginPrefix") : ""
              }}{{ loginTime(user.lastLoginAt) }}</span
            >
          </div>
        </div>
      </div>
      <div
        v-if="available.edit || available.toggle || available.more.length"
        class="user-hero-actions"
        role="group"
        :aria-label="t('userActionsAria')"
      >
        <button
          v-if="available.edit"
          type="button"
          class="button"
          :disabled="busy"
          @click="$emit('edit')"
        >
          {{ t("edit") }}
        </button>
        <button
          v-if="available.toggle"
          type="button"
          class="button"
          :disabled="busy"
          @click="$emit('toggle')"
        >
          {{ user.isActive ? t("disable") : t("enable") }}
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
        <h3><UserRound :size="14" />{{ t("basicAndContactSection") }}</h3>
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
        <h3><Terminal :size="14" />{{ t("hostLinuxSection") }}</h3>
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
            <dt>{{ t("homeDirectoryLabel") }}</dt>
            <dd class="mono" :class="{ 'empty-value': user.homeDirectory === undefined }">
              {{ fieldText(user.homeDirectory) }}
            </dd>
          </div>
          <div>
            <dt>{{ t("loginShellLabel") }}</dt>
            <dd class="mono" :class="{ 'empty-value': user.loginShell === undefined }">
              {{ fieldText(user.loginShell) }}
            </dd>
          </div>
          <div>
            <dt>{{ t("linuxGroupsLabel") }}</dt>
            <dd v-if="user.linuxGroups === undefined" class="empty-value">
              {{ t("noViewPermission") }}
            </dd>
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
        <h3><ShieldCheck :size="14" />{{ t("appsAndAccessSection") }}</h3>
        <dl>
          <div>
            <dt>{{ t("authorizedAppsLabel") }}</dt>
            <dd v-if="rolesLabel" class="empty-value">{{ rolesLabel }}</dd>
            <dd v-else class="linux-pill-list">
              <span v-for="id in user.roleIds" :key="id" class="linux-pill role">{{
                roleNames.get(id) || t("nameUnavailable")
              }}</span>
            </dd>
          </div>
          <div>
            <dt>{{ t("workbenchPrivilegesLabel") }}</dt>
            <dd class="privileges">
              <span
                >{{ t("superAdminFull") }}
                <strong :class="{ 'empty-value': user.isSuperAdmin === undefined }">{{
                  privilege(user.isSuperAdmin, t("enabledStatus"), t("disabledStatus"))
                }}</strong></span
              >
              <span
                >{{ t("sudoPrivilegeLabel") }}
                <strong :class="{ 'empty-value': user.allowSudo === undefined }">{{
                  privilege(user.allowSudo, t("allowedStatus"), t("unauthorizedStatus"))
                }}</strong></span
              >
            </dd>
          </div>
          <div>
            <dt>{{ t("concurrentSessionPolicyLabel") }}</dt>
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
        <h3><KeyRound :size="14" />{{ t("loginActivitySection") }}</h3>
        <dl>
          <div>
            <dt>{{ t("lastLoginTimeLabel") }}</dt>
            <dd class="tabular-value" :class="{ 'empty-value': user.lastLoginAt === undefined }">
              {{ loginTime(user.lastLoginAt) }}
            </dd>
          </div>
          <div>
            <dt>{{ t("lastLoginIpLabel") }}</dt>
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
            <Monitor :size="14" />{{ t("viewUserSessions") }}
          </button>
          <button
            v-if="access.devices.read"
            class="button"
            type="button"
            :disabled="busy"
            @click="$emit('select', 'devices')"
          >
            <LaptopMinimalCheck :size="14" />{{ t("viewTrustedDevices") }}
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
