<script setup lang="ts">
import DatePicker from "@desktop/ui/DatePicker.vue";
import FormModal from "@desktop/ui/FormModal.vue";
import { computed, reactive, ref, watch } from "vue";
import type { SupportedLocale } from "../settings/types";
import AvatarCropper from "./AvatarCropper.vue";
import {
  businessToday,
  contactRules,
  personalDetailsError,
  type PersonalDetailsDraft,
} from "./definitions";

const props = defineProps<{
  open: boolean;
  busy: boolean;
  displayName: string;
  email: string;
  phoneNumber: string;
  birthday: string;
  hasAvatar: boolean;
  avatarUrl: string;
  locale: SupportedLocale;
  error?: string;
}>();

const emit = defineEmits<{
  cancel: [];
  save: [value: PersonalDetailsDraft & { avatar?: File; removeAvatar: boolean }];
}>();

const en = computed(() => props.locale === "en-US");
const fileInput = ref<HTMLInputElement>();
const cropper = ref<InstanceType<typeof AvatarCropper>>();
const sourceFile = ref<File>();
const cropReady = ref(false);
const processing = ref(false);
const editorError = ref("");
const locked = computed(() => props.busy || processing.value);
const draft = reactive<PersonalDetailsDraft & { avatar?: File; removeAvatar: boolean }>({
  displayName: "",
  email: "",
  phoneNumber: "",
  birthday: "",
  avatar: undefined,
  removeAvatar: false,
});
let snapshot: PersonalDetailsDraft = {
  displayName: "",
  email: "",
  phoneNumber: "",
  birthday: "",
};
let revision = 0;

const detailsError = computed(() => personalDetailsError(draft, props.locale));
const valid = computed(
  () => !detailsError.value && !editorError.value && (!sourceFile.value || cropReady.value),
);

watch(
  () => props.open,
  (open) => {
    revision++;
    if (!open) {
      sourceFile.value = undefined;
      return;
    }
    snapshot = {
      displayName: props.displayName,
      email: props.email,
      phoneNumber: props.phoneNumber,
      birthday: props.birthday,
    };
    reset();
  },
);

function reset() {
  if (locked.value) return;
  revision++;
  sourceFile.value = undefined;
  editorError.value = "";
  cropReady.value = false;
  Object.assign(draft, snapshot, { avatar: undefined, removeAvatar: false });
  if (fileInput.value) fileInput.value.value = "";
}

function select(event: Event) {
  if (locked.value) return;
  const file = (event.target as HTMLInputElement).files?.[0];
  if (!file) return;
  editorError.value = "";
  if (!["image/png", "image/jpeg"].includes(file.type) || file.size > 2 * 1024 * 1024) {
    editorError.value = en.value
      ? "Choose a PNG or JPEG image up to 2 MB."
      : "请选择不超过 2 MB 的 PNG 或 JPEG 图片";
    return;
  }
  cropReady.value = false;
  sourceFile.value = file;
  draft.removeAvatar = false;
}

async function editCurrentAvatar() {
  if (locked.value || !props.avatarUrl) return;
  const current = ++revision;
  processing.value = true;
  editorError.value = "";
  try {
    const response = await fetch(props.avatarUrl);
    if (!response.ok) {
      throw new Error(
        en.value ? "Could not load current avatar." : "无法读取当前头像，请重新选择图片",
      );
    }
    const blob = await response.blob();
    if (current !== revision || !props.open) return;
    sourceFile.value = new File([blob], "current-avatar", { type: blob.type });
    draft.removeAvatar = false;
    cropReady.value = false;
  } catch (error) {
    if (current === revision) {
      editorError.value =
        error instanceof Error
          ? error.message
          : en.value
            ? "Failed to load avatar."
            : "读取头像失败";
    }
  } finally {
    processing.value = false;
  }
}

function removeAvatar() {
  sourceFile.value = undefined;
  draft.avatar = undefined;
  editorError.value = "";
  if (fileInput.value) fileInput.value.value = "";
}

async function submit() {
  if (locked.value || !valid.value) return;
  const name = draft.displayName.trim();
  if (!name || name.length > 100) return;
  processing.value = true;
  const current = revision;
  try {
    const file = sourceFile.value ? await cropper.value?.exportAvatar() : undefined;
    if (current !== revision || !props.open) return;
    if (sourceFile.value && !file) {
      throw new Error(en.value ? "Image is not ready yet." : "图片尚未准备好，请稍后重试");
    }
    emit("save", {
      displayName: name,
      email: draft.email.trim(),
      phoneNumber: draft.phoneNumber.trim(),
      birthday: draft.birthday,
      avatar: file,
      removeAvatar: draft.removeAvatar,
    });
  } catch (error) {
    editorError.value =
      error instanceof Error
        ? error.message
        : en.value
          ? "Failed to crop avatar."
          : "裁剪头像失败，请重新选择图片";
  } finally {
    processing.value = false;
  }
}
</script>

<template>
  <FormModal
    class="profile-editor"
    :open="open"
    :title="en ? 'Edit Profile' : '编辑个人资料'"
    :confirm-text="en ? 'Save' : '保存'"
    :busy="locked"
    :confirm-disabled="!valid"
    :draft-error="editorError || detailsError || error || ''"
    @cancel="emit('cancel')"
    @reset="reset"
    @confirm="submit"
  >
    <div class="personal-details-form">
      <label class="form-field name-field">
        <span>{{ en ? "Display Name" : "显示名称" }}</span>
        <input
          v-model="draft.displayName"
          name="displayName"
          maxlength="100"
          required
          autocomplete="nickname"
          :disabled="locked"
        />
      </label>
      <label class="form-field">
        <span>{{ en ? "Email (optional)" : "电子邮箱（选填）" }}</span>
        <input
          v-model="draft.email"
          name="email"
          type="email"
          autocomplete="email"
          :maxlength="contactRules.email.max"
          :disabled="locked"
        />
      </label>
      <label class="form-field">
        <span>{{ en ? "Phone (optional)" : "手机号（选填）" }}</span>
        <input
          v-model="draft.phoneNumber"
          type="tel"
          name="phoneNumber"
          :maxlength="contactRules.phoneNumber.max"
          autocomplete="tel"
          :placeholder="en ? 'e.g. +14155550100' : '例如：13800138000'"
          :disabled="locked"
        />
        <small>
          {{
            en
              ? "Contact only; not used for sign-in or password recovery"
              : "仅作联系方式，不用于登录或找回密码"
          }}
        </small>
      </label>
      <div class="form-field">
        <span>{{ en ? "Birthday (optional)" : "生日（选填）" }}</span>
        <DatePicker
          v-model="draft.birthday"
          name="birthday"
          :aria-label="en ? 'Birthday (optional)' : '生日（选填）'"
          :max="businessToday()"
          :disabled="locked"
        />
      </div>
      <label class="form-field">
        <span>{{ en ? "Update Avatar" : "更新头像" }}</span>
        <input
          ref="fileInput"
          name="avatar"
          type="file"
          accept="image/png,image/jpeg"
          :disabled="locked || draft.removeAvatar"
          @change="select"
        />
        <small>{{ en ? "PNG or JPEG, max 2 MB" : "PNG 或 JPEG，最大 2 MB" }}</small>
      </label>
    </div>
    <div v-if="avatarUrl && !sourceFile && !draft.removeAvatar" class="existing-avatar">
      <img :src="avatarUrl" :alt="en ? 'Current avatar' : '当前头像'" />
      <button type="button" class="button secondary" :disabled="locked" @click="editCurrentAvatar">
        {{ en ? "Adjust Current Avatar" : "调整当前头像" }}
      </button>
    </div>
    <AvatarCropper
      v-if="sourceFile && !draft.removeAvatar"
      ref="cropper"
      :file="sourceFile"
      :disabled="locked"
      :locale="locale"
      @ready="cropReady = $event"
      @error="editorError = $event"
    />
    <label v-if="hasAvatar" class="check-field">
      <input
        v-model="draft.removeAvatar"
        name="removeAvatar"
        type="checkbox"
        :disabled="locked"
        @change="removeAvatar"
      />
      <span>{{ en ? "Remove current avatar" : "移除现有头像" }}</span>
    </label>
  </FormModal>
</template>

<style scoped>
.personal-details-form {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  align-items: start;
  gap: 14px 16px;
  margin-bottom: 14px;
}
.personal-details-form .form-field {
  display: flex;
  flex-direction: column;
  min-width: 0;
  margin: 0;
  gap: 6px;
  font-size: 13px;
  line-height: 18px;
  color: var(--text-strong);
}
.personal-details-form .form-field > input {
  min-height: 34px;
  padding: 6px 10px;
  border: 1px solid var(--border-strong);
  border-radius: 6px;
  background: var(--control);
  color: var(--text-strong);
}
.personal-details-form .form-field > small {
  color: var(--text-muted);
  font-size: 11px;
  line-height: 16px;
}
.existing-avatar {
  display: flex;
  align-items: center;
  gap: 12px;
  margin: 8px 0 12px;
}
.existing-avatar img {
  width: 56px;
  height: 56px;
  border-radius: 50%;
  object-fit: cover;
  border: 1px solid var(--border);
}
.check-field {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-top: 10px;
  font-size: 13px;
  color: var(--text);
}
@media (max-width: 640px) {
  .personal-details-form {
    grid-template-columns: 1fr;
  }
}
</style>
