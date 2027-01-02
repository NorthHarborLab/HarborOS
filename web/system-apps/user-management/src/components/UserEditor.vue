<script setup lang="ts">
import DatePicker from "@mistyberry/desktop-sdk/ui/DatePicker.vue";
import { formatDesktopDate } from "@mistyberry/desktop-sdk/ui/dateTime";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed } from "vue";
import { LOGIN_SHELL_OPTIONS, POSIX_USERNAME_PATTERN } from "../definitions/constants";
import { formatUidGid, isRootAccount, loginTime } from "../definitions/format";
import type { LookupItem, PersonDraft, PersonRow } from "../definitions/types";
import UserLookupSelect from "./UserLookupSelect.vue";

const props = defineProps<{
  open: boolean;
  busy: boolean;
  creating: boolean;
  modelValue: PersonDraft;
  user?: PersonRow;
  currentUser?: { isSuperAdmin?: boolean };
  editableFields: string[];
  readableFields: string[];
  roles: LookupItem[];
  error?: string;
}>();
const emit = defineEmits<{
  "update:modelValue": [value: PersonDraft];
  cancel: [];
  reset: [];
  submit: [];
}>();

const editable = (field: string): boolean => props.editableFields.includes(field);
const visible = (field: string): boolean => editable(field) || props.readableFields.includes(field);
const actorIsSuperAdmin = computed(() => Boolean(props.currentUser?.isSuperAdmin));
const canEditSuperAdmin = computed(() => actorIsSuperAdmin.value && editable("isSuperAdmin"));
const canEditAllowSudo = computed(() => actorIsSuperAdmin.value && editable("allowSudo"));
const hasBasic = computed(() =>
  ["username", "displayName", "phoneNumber", "email", "birthday"].some(visible),
);
const hasLinuxHost = computed(
  () =>
    props.creating ||
    [
      "linuxUid",
      "linuxGid",
      "homeDirectory",
      "loginShell",
      "linuxGroups",
      "isSuperAdmin",
      "allowSudo",
    ].some(visible),
);
const shellOptions = computed(() => {
  const current = props.modelValue.loginShell.trim();
  if (current && !LOGIN_SHELL_OPTIONS.includes(current as (typeof LOGIN_SHELL_OPTIONS)[number])) {
    return [...LOGIN_SHELL_OPTIONS, current];
  }
  return [...LOGIN_SHELL_OPTIONS];
});
const homePlaceholder = computed(() => {
  const name = props.modelValue.username.trim();
  return name ? `留空默认 /home/${name}` : "留空默认 /home/<用户名>";
});
const hasMembership = computed(() => visible("roleIds"));
const hasAccess = computed(() =>
  ["maxSessions", "allowMultipleSessions", ...(!props.creating ? ["isActive"] : [])].some(visible),
);
const hasLogin = computed(() => !props.creating && ["lastLoginAt", "lastLoginIp"].some(visible));
const today = computed(() => formatDesktopDate(new Date()));
const usernameError = computed(() =>
  props.creating &&
  editable("username") &&
  props.modelValue.username &&
  !POSIX_USERNAME_PATTERN.test(props.modelValue.username)
    ? "须符合 POSIX 规范：小写字母或下划线开头，仅含 a-z、0-9、_、-，最长 32 位"
    : "",
);
const homeDirectoryError = computed(() => {
  const home = props.modelValue.homeDirectory.trim();
  if (editable("homeDirectory") && home && (!home.startsWith("/") || home.length > 512)) {
    return "主目录必须是以 / 开头的绝对路径（最长 512 字符）";
  }
  return "";
});
const phoneError = computed(() =>
  editable("phoneNumber") &&
  props.modelValue.phoneNumber.trim() &&
  !/^\+?[0-9]{7,15}$/.test(props.modelValue.phoneNumber.trim())
    ? "请输入 7 至 15 位数字，可使用 + 国际区号"
    : "",
);
const birthdayError = computed(() =>
  editable("birthday") && props.modelValue.birthday > today.value ? "生日不能晚于今天" : "",
);
const invalid = computed(() => {
  const value = props.modelValue;
  if (
    props.creating &&
    editable("username") &&
    (!value.username || !POSIX_USERNAME_PATTERN.test(value.username))
  )
    return true;
  if (
    editable("displayName") &&
    ((!props.creating && !value.displayName.trim()) || value.displayName.length > 100)
  )
    return true;
  if (editable("email") && value.email.trim().length > 254) return true;
  if (phoneError.value || birthdayError.value || homeDirectoryError.value) return true;
  if (
    editable("loginShell") &&
    value.loginShell.trim() &&
    (!value.loginShell.trim().startsWith("/") || value.loginShell.trim().length > 128)
  )
    return true;
  if (
    editable("maxSessions") &&
    (!Number.isInteger(value.maxSessions) || value.maxSessions < 1 || value.maxSessions > 100)
  )
    return true;
  return false;
});

function patch<K extends keyof PersonDraft>(key: K, value: PersonDraft[K]): void {
  emit("update:modelValue", { ...props.modelValue, [key]: value });
}
</script>

<template>
  <FormModal
    :open="open"
    :title="creating ? '新建用户' : '编辑用户'"
    :busy="busy"
    :confirm-disabled="invalid"
    confirm-text="保存"
    class="user-editor-modal"
    @cancel="emit('cancel')"
    @reset="emit('reset')"
    @confirm="emit('submit')"
  >
    <div class="user-form-grid desktop-form-grid">
      <div v-if="creating" class="linux-account-notice desktop-form-field-full">
        MistyBerry 系统账号：通过 OS 级软件开关控制该账号允许访问的应用与 Sudo 提权权限。
      </div>
      <h3 v-if="hasBasic" class="user-section-title desktop-form-field-full">基本资料</h3>
      <label v-if="visible('username')" class="field">
        <span>用户名<span v-if="creating" class="required-mark"> *</span></span>
        <input
          :value="modelValue.username"
          :disabled="!creating || !editable('username')"
          :required="creating"
          maxlength="32"
          autocomplete="off"
          placeholder="例如 devops_01"
          :aria-invalid="Boolean(usernameError)"
          @input="patch('username', ($event.target as HTMLInputElement).value)"
        />
        <small v-if="usernameError" class="field-error">{{ usernameError }}</small>
        <small v-else>POSIX 宿主机账号名（^[a-z_][a-z0-9_-]{0,31}$），创建后不可更改</small>
      </label>
      <label v-if="visible('displayName')" class="field">
        <span>显示名称</span>
        <input
          :value="modelValue.displayName"
          :disabled="!editable('displayName')"
          :required="!creating"
          maxlength="100"
          :placeholder="creating ? '未填写时使用用户名' : ''"
          @input="patch('displayName', ($event.target as HTMLInputElement).value)"
        />
      </label>
      <label v-if="visible('phoneNumber')" class="field">
        <span>手机号 <span class="field-optional">选填</span></span>
        <input
          :value="modelValue.phoneNumber"
          :disabled="!editable('phoneNumber')"
          type="tel"
          maxlength="16"
          autocomplete="off"
          placeholder="请输入手机号，可含国际区号"
          :aria-invalid="Boolean(phoneError)"
          @input="patch('phoneNumber', ($event.target as HTMLInputElement).value)"
        />
        <small v-if="phoneError" class="field-error">{{ phoneError }}</small>
      </label>
      <label v-if="visible('email')" class="field">
        <span>邮箱 <span class="field-optional">选填</span></span>
        <input
          :value="modelValue.email"
          :disabled="!editable('email')"
          type="email"
          maxlength="254"
          autocomplete="off"
          placeholder="请输入邮箱"
          @input="patch('email', ($event.target as HTMLInputElement).value)"
        />
      </label>
      <div v-if="visible('birthday')" class="field">
        <span>生日 <span class="field-optional">选填</span></span>
        <DatePicker
          :model-value="modelValue.birthday"
          :disabled="!editable('birthday')"
          aria-label="生日"
          :max="today"
          :aria-invalid="Boolean(birthdayError)"
          @update:model-value="patch('birthday', $event)"
        />
        <small v-if="birthdayError" class="field-error">{{ birthdayError }}</small>
      </div>
      <h3 v-if="hasLinuxHost" class="user-section-title desktop-form-field-full">
        宿主机账号与工作台特权
      </h3>
      <div
        v-if="!creating && user && user.linuxUid !== undefined && user.linuxUid >= 0"
        class="linux-meta-bar desktop-form-field-full"
      >
        <div class="linux-meta-item">
          <span class="linux-meta-label">UID:GID</span>
          <strong class="tabular-value">{{ formatUidGid(user) }}</strong>
          <span v-if="isRootAccount(user)" class="linux-pill root">root</span>
        </div>
        <div v-if="user.linuxGroups?.length" class="linux-meta-item">
          <span class="linux-meta-label">宿主机用户组</span>
          <div class="linux-pill-list">
            <span v-for="group in user.linuxGroups" :key="group" class="linux-pill neutral">{{
              group
            }}</span>
          </div>
        </div>
      </div>
      <label v-if="creating || visible('loginShell')" class="field">
        <span>登录 Shell</span>
        <select
          :value="modelValue.loginShell"
          :disabled="!editable('loginShell')"
          class="mono-input"
          @change="patch('loginShell', ($event.target as HTMLSelectElement).value)"
        >
          <option v-for="shell in shellOptions" :key="shell" :value="shell">
            {{ shell }}
          </option>
        </select>
        <small>对应宿主机 /etc/passwd 登录 Shell</small>
      </label>
      <label v-if="creating || visible('homeDirectory')" class="field">
        <span>主目录 <span v-if="creating" class="field-optional">选填</span></span>
        <input
          :value="modelValue.homeDirectory"
          :disabled="!editable('homeDirectory')"
          maxlength="512"
          autocomplete="off"
          class="mono-input"
          :placeholder="homePlaceholder"
          :aria-invalid="Boolean(homeDirectoryError)"
          @input="patch('homeDirectory', ($event.target as HTMLInputElement).value)"
        />
        <small v-if="homeDirectoryError" class="field-error">{{ homeDirectoryError }}</small>
        <small v-else>工作台本机文件默认起始路径（$HOME）</small>
      </label>
      <div
        v-if="creating || visible('isSuperAdmin')"
        class="field privilege-check-card"
        data-testid="super-admin-field"
      >
        <label class="check-field">
          <input
            :checked="modelValue.isSuperAdmin"
            :disabled="!canEditSuperAdmin"
            type="checkbox"
            @change="patch('isSuperAdmin', ($event.target as HTMLInputElement).checked)"
          />
          <span>设为超级管理员 (isSuperAdmin)</span>
        </label>
        <small v-if="!actorIsSuperAdmin" class="privilege-guard-hint"
          >仅超级管理员可变更此权限</small
        >
        <small v-else>拥有平台全部资源授权与最高安全策略管理权限</small>
      </div>
      <div
        v-if="creating || visible('allowSudo')"
        class="field privilege-check-card"
        data-testid="allow-sudo-field"
      >
        <label class="check-field">
          <input
            :checked="modelValue.allowSudo"
            :disabled="!canEditAllowSudo"
            type="checkbox"
            @change="patch('allowSudo', ($event.target as HTMLInputElement).checked)"
          />
          <span>允许 Sudo 提权 (allowSudo)</span>
        </label>
        <small v-if="!actorIsSuperAdmin" class="privilege-guard-hint"
          >仅超级管理员可变更此权限</small
        >
        <small v-else>允许通过本人 Linux 密码二次验证开启短时 Sudo 提权运维</small>
      </div>
      <h3 v-if="hasMembership" class="user-section-title desktop-form-field-full">可用软件授权</h3>
      <UserLookupSelect
        v-if="visible('roleIds')"
        class="desktop-form-field-full"
        label="允许使用的软件"
        :items="roles"
        :model-value="modelValue.roleIds"
        :disabled="!editable('roleIds')"
        @update:model-value="patch('roleIds', $event)"
      />
      <h3 v-if="hasAccess" class="user-section-title desktop-form-field-full">访问控制</h3>
      <label v-if="visible('maxSessions')" class="field">
        <span>最大并发会话数</span>
        <input
          :value="modelValue.maxSessions"
          :disabled="!editable('maxSessions') || !modelValue.allowMultipleSessions"
          type="number"
          min="1"
          max="100"
          step="1"
          @input="patch('maxSessions', Number(($event.target as HTMLInputElement).value))"
        />
        <small>{{
          modelValue.allowMultipleSessions
            ? "降低上限会撤销超出数量的最旧会话"
            : "关闭多会话时，仅保留一个活动会话"
        }}</small>
      </label>
      <div class="user-access-options">
        <label v-if="visible('allowMultipleSessions')" class="check-field"
          ><input
            :checked="modelValue.allowMultipleSessions"
            :disabled="!editable('allowMultipleSessions')"
            type="checkbox"
            @change="patch('allowMultipleSessions', ($event.target as HTMLInputElement).checked)"
          /><span>允许多个会话</span></label
        >
        <label v-if="!creating && visible('isActive')" class="check-field"
          ><input
            :checked="modelValue.isActive"
            :disabled="!editable('isActive')"
            type="checkbox"
            @change="patch('isActive', ($event.target as HTMLInputElement).checked)"
          /><span>账号启用（同步 Linux 锁定状态）</span></label
        >
      </div>
      <section
        v-if="hasLogin"
        class="user-login-record desktop-form-field-full"
        aria-label="登录记录"
      >
        <h3>
          登录记录 <small>登录成功后由系统自动记录；密码重置将同步修改宿主机 Linux 登录密码</small>
        </h3>
        <dl>
          <div v-if="visible('lastLoginAt')">
            <dt>上次登录时间</dt>
            <dd>{{ loginTime(user?.lastLoginAt) }}</dd>
          </div>
          <div v-if="visible('lastLoginIp')">
            <dt>上次登录 IP</dt>
            <dd>{{ user?.lastLoginIp || "—" }}</dd>
          </div>
        </dl>
      </section>
      <p v-if="error" class="form-error desktop-form-field-full" role="alert">{{ error }}</p>
    </div>
  </FormModal>
</template>
