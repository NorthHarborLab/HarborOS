<script setup lang="ts">
import DatePicker from "@mistyberry/desktop-sdk/ui/DatePicker.vue";
import { formatDesktopDate } from "@mistyberry/desktop-sdk/ui/dateTime";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed } from "vue";
import { LOGIN_SHELL_OPTIONS, POSIX_USERNAME_PATTERN } from "../definitions/constants";
import { formatUidGid, isRootAccount, loginTime } from "../definitions/format";
import type { LookupItem, PersonDraft, PersonRow } from "../definitions/types";
import { t } from "../i18n";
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
  return name ? t("homePlaceholderNamed", { name }) : t("homePlaceholderDefault");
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
    ? t("usernamePosixError")
    : "",
);
const homeDirectoryError = computed(() => {
  const home = props.modelValue.homeDirectory.trim();
  if (editable("homeDirectory") && home && (!home.startsWith("/") || home.length > 512)) {
    return t("homeDirFormatError");
  }
  return "";
});
const phoneError = computed(() =>
  editable("phoneNumber") &&
  props.modelValue.phoneNumber.trim() &&
  !/^\+?[0-9]{7,15}$/.test(props.modelValue.phoneNumber.trim())
    ? t("phoneFormatError")
    : "",
);
const birthdayError = computed(() =>
  editable("birthday") && props.modelValue.birthday > today.value ? t("birthdayFutureError") : "",
);
const invalid = computed(() => {
  const value = props.modelValue;
  if (
    props.creating &&
    editable("username") &&
    (!value.username || !POSIX_USERNAME_PATTERN.test(value.username))
  ) {
    return true;
  }
  if (
    editable("displayName") &&
    ((!props.creating && !value.displayName.trim()) || value.displayName.length > 100)
  ) {
    return true;
  }
  if (editable("email") && value.email.trim().length > 254) return true;
  if (phoneError.value || birthdayError.value || homeDirectoryError.value) return true;
  if (
    editable("loginShell") &&
    value.loginShell.trim() &&
    (!value.loginShell.trim().startsWith("/") || value.loginShell.trim().length > 128)
  ) {
    return true;
  }
  if (
    editable("maxSessions") &&
    (!Number.isInteger(value.maxSessions) || value.maxSessions < 1 || value.maxSessions > 100)
  ) {
    return true;
  }
  return false;
});

function patch<K extends keyof PersonDraft>(key: K, value: PersonDraft[K]): void {
  emit("update:modelValue", { ...props.modelValue, [key]: value });
}
</script>

<template>
  <FormModal
    :open="open"
    :title="creating ? t('createUser') : t('editUserTitle')"
    :busy="busy"
    :confirm-disabled="invalid"
    :confirm-text="t('save')"
    class="user-editor-modal"
    @cancel="emit('cancel')"
    @reset="emit('reset')"
    @confirm="emit('submit')"
  >
    <div class="user-form-grid desktop-form-grid">
      <p v-if="creating" class="form-section-desc desktop-form-field-full">
        {{ t("creatingAccountDesc") }}
      </p>
      <h3 v-if="hasBasic" class="user-section-title desktop-form-field-full">
        {{ t("basicSectionTitle") }}
      </h3>
      <label v-if="visible('username')" class="field">
        <span>{{ t("fieldUsername") }}<span v-if="creating" class="required-mark"> *</span></span>
        <input
          :value="modelValue.username"
          :disabled="!creating || !editable('username')"
          :required="creating"
          maxlength="32"
          autocomplete="off"
          :placeholder="t('usernamePlaceholder')"
          :aria-invalid="Boolean(usernameError)"
          @input="patch('username', ($event.target as HTMLInputElement).value)"
        />
        <small v-if="usernameError" class="field-error">{{ usernameError }}</small>
        <small v-else>{{ t("usernamePosixHint") }}</small>
      </label>
      <label v-if="visible('displayName')" class="field">
        <span>{{ t("fieldDisplayName") }}</span>
        <input
          :value="modelValue.displayName"
          :disabled="!editable('displayName')"
          :required="!creating"
          maxlength="100"
          :placeholder="creating ? t('displayNameCreatingPlaceholder') : ''"
          @input="patch('displayName', ($event.target as HTMLInputElement).value)"
        />
      </label>
      <label v-if="visible('phoneNumber')" class="field">
        <span
          >{{ t("fieldPhone") }} <span class="field-optional">{{ t("optionalTag") }}</span></span
        >
        <input
          :value="modelValue.phoneNumber"
          :disabled="!editable('phoneNumber')"
          type="tel"
          maxlength="16"
          autocomplete="off"
          :placeholder="t('phonePlaceholder')"
          :aria-invalid="Boolean(phoneError)"
          @input="patch('phoneNumber', ($event.target as HTMLInputElement).value)"
        />
        <small v-if="phoneError" class="field-error">{{ phoneError }}</small>
      </label>
      <label v-if="visible('email')" class="field">
        <span
          >{{ t("fieldEmail") }} <span class="field-optional">{{ t("optionalTag") }}</span></span
        >
        <input
          :value="modelValue.email"
          :disabled="!editable('email')"
          type="email"
          maxlength="254"
          autocomplete="off"
          :placeholder="t('emailPlaceholder')"
          @input="patch('email', ($event.target as HTMLInputElement).value)"
        />
      </label>
      <div v-if="visible('birthday')" class="field">
        <span
          >{{ t("fieldBirthday") }} <span class="field-optional">{{ t("optionalTag") }}</span></span
        >
        <DatePicker
          :model-value="modelValue.birthday"
          :disabled="!editable('birthday')"
          :aria-label="t('fieldBirthday')"
          :max="today"
          :aria-invalid="Boolean(birthdayError)"
          @update:model-value="patch('birthday', $event)"
        />
        <small v-if="birthdayError" class="field-error">{{ birthdayError }}</small>
      </div>
      <h3 v-if="hasLinuxHost" class="user-section-title desktop-form-field-full">
        {{ t("hostAndPrivilegesSection") }}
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
          <span class="linux-meta-label">{{ t("linuxGroupsLabel") }}</span>
          <div class="linux-pill-list">
            <span v-for="group in user.linuxGroups" :key="group" class="linux-pill neutral">{{
              group
            }}</span>
          </div>
        </div>
      </div>
      <label v-if="creating || visible('loginShell')" class="field">
        <span>{{ t("loginShellLabel") }}</span>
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
        <small>{{ t("loginShellHint") }}</small>
      </label>
      <label v-if="creating || visible('homeDirectory')" class="field">
        <span
          >{{ t("homeDirectoryLabel") }}
          <span v-if="creating" class="field-optional">{{ t("optionalTag") }}</span></span
        >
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
        <small v-else>{{ t("homeDirHint") }}</small>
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
          <span>{{ t("setSuperAdminLabel") }}</span>
        </label>
        <small v-if="!actorIsSuperAdmin" class="privilege-guard-hint">{{
          t("onlySuperAdminCanChange")
        }}</small>
        <small v-else>{{ t("superAdminDesc") }}</small>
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
          <span>{{ t("allowSudoCheckboxLabel") }}</span>
        </label>
        <small v-if="!actorIsSuperAdmin" class="privilege-guard-hint">{{
          t("onlySuperAdminCanChange")
        }}</small>
        <small v-else>{{ t("allowSudoDesc") }}</small>
      </div>
      <h3 v-if="hasMembership" class="user-section-title desktop-form-field-full">
        {{ t("appGrantsSectionTitle") }}
      </h3>
      <UserLookupSelect
        v-if="visible('roleIds')"
        class="desktop-form-field-full"
        :label="t('allowedAppsLookupLabel')"
        :items="roles"
        :model-value="modelValue.roleIds"
        :disabled="!editable('roleIds')"
        @update:model-value="patch('roleIds', $event)"
      />
      <h3 v-if="hasAccess" class="user-section-title desktop-form-field-full">
        {{ t("accessControlSectionTitle") }}
      </h3>
      <label v-if="visible('maxSessions')" class="field">
        <span>{{ t("maxConcurrentSessionsLabel") }}</span>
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
          modelValue.allowMultipleSessions ? t("maxSessionsMultiHint") : t("maxSessionsSingleHint")
        }}</small>
      </label>
      <div class="user-access-options">
        <label v-if="visible('allowMultipleSessions')" class="check-field"
          ><input
            :checked="modelValue.allowMultipleSessions"
            :disabled="!editable('allowMultipleSessions')"
            type="checkbox"
            @change="patch('allowMultipleSessions', ($event.target as HTMLInputElement).checked)"
          /><span>{{ t("allowMultipleSessionsLabel") }}</span></label
        >
        <label v-if="!creating && visible('isActive')" class="check-field"
          ><input
            :checked="modelValue.isActive"
            :disabled="!editable('isActive')"
            type="checkbox"
            @change="patch('isActive', ($event.target as HTMLInputElement).checked)"
          /><span>{{ t("accountActiveLabel") }}</span></label
        >
      </div>
      <section
        v-if="hasLogin"
        class="user-login-record desktop-form-field-full"
        :aria-label="t('loginRecordsSectionTitle')"
      >
        <h3>
          {{ t("loginRecordsSectionTitle") }}
          <small>{{ t("loginRecordsHint") }}</small>
        </h3>
        <dl>
          <div v-if="visible('lastLoginAt')">
            <dt>{{ t("lastLoginTimeLabel") }}</dt>
            <dd>{{ loginTime(user?.lastLoginAt) }}</dd>
          </div>
          <div v-if="visible('lastLoginIp')">
            <dt>{{ t("lastLoginIpLabel") }}</dt>
            <dd>{{ user?.lastLoginIp || "—" }}</dd>
          </div>
        </dl>
      </section>
    </div>
  </FormModal>
</template>
