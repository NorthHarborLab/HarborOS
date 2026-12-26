<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { KeyRound, Laptop, ShieldCheck, Trash2, Upload, UserRound } from "lucide-vue-next";
import { formatDesktopDateTime } from "@desktop/ui/dateTime";
import type { CurrentUser } from "../auth/types";
import { request, requestBlob } from "../auth/api";
import type { SupportedLocale } from "./types";

interface ProfilePayload {
  displayName: string;
  email: string | null;
  phone: string | null;
  birthday: string | null;
  notificationPolicyJson: string | null;
  hasAvatar: boolean;
  avatarMime: string | null;
  updatedAtMs: number | null;
}

interface SessionItem {
  id: string;
  userAgent: string;
  clientIp: string;
  createdAtMs: number;
  expiresAtMs: number;
  sudoUntilMs: number | null;
  isCurrent: boolean;
}

interface TpmStatusPayload {
  available: boolean;
  devicePath: string;
  manufacturer?: string | null;
  firmwareVersion?: string | null;
  error?: string | null;
}

const props = defineProps<{
  user?: CurrentUser;
  locale: SupportedLocale;
}>();

const emit = defineEmits<{
  updated: [];
}>();

const en = computed(() => props.locale === "en-US");
const loading = ref(false);
const saving = ref(false);
const avatarBusy = ref(false);
const notice = ref("");
const error = ref("");
const avatarUrl = ref("");
const hasAvatar = ref(false);
const avatarInput = ref<HTMLInputElement>();

const displayName = ref("");
const email = ref("");
const phone = ref("");
const birthday = ref("");
const notificationPolicyJson = ref<string | null>(null);

const sessions = ref<SessionItem[]>([]);
const revokingId = ref("");

const currentPassword = ref("");
const newPassword = ref("");
const confirmPassword = ref("");
const passwordBusy = ref(false);

const totpSecret = ref("");
const totpUri = ref("");
const totpCode = ref("");
const totpDisablePassword = ref("");
const totpBusy = ref(false);

const tpmStatus = ref<TpmStatusPayload>();

const initial = computed(() =>
  (displayName.value || props.user?.username || "U").slice(0, 1).toUpperCase(),
);

function setAvatarObjectUrl(blob: Blob | null): void {
  if (avatarUrl.value) {
    URL.revokeObjectURL(avatarUrl.value);
    avatarUrl.value = "";
  }
  if (blob) {
    avatarUrl.value = URL.createObjectURL(blob);
  }
}

async function loadAvatar(): Promise<void> {
  if (!hasAvatar.value) {
    setAvatarObjectUrl(null);
    return;
  }
  try {
    const blob = await requestBlob("/api/auth/avatar", {}, "image/png,image/jpeg");
    setAvatarObjectUrl(blob);
  } catch {
    setAvatarObjectUrl(null);
  }
}

async function loadAll(): Promise<void> {
  loading.value = true;
  error.value = "";
  try {
    const [profile, sessionList, tpm] = await Promise.all([
      request<ProfilePayload>("/api/auth/profile"),
      request<SessionItem[]>("/api/auth/sessions").catch(() => [] as SessionItem[]),
      request<TpmStatusPayload>("/api/system/tpm/status").catch(() => undefined),
    ]);
    displayName.value = profile.displayName || props.user?.displayName || props.user?.username || "";
    email.value = profile.email ?? "";
    phone.value = profile.phone ?? "";
    birthday.value = profile.birthday ?? "";
    notificationPolicyJson.value = profile.notificationPolicyJson ?? null;
    hasAvatar.value = Boolean(profile.hasAvatar);
    sessions.value = Array.isArray(sessionList) ? sessionList : [];
    tpmStatus.value = tpm;
    await loadAvatar();
  } catch (caught) {
    error.value =
      caught instanceof Error
        ? caught.message
        : en.value
          ? "Failed to load profile."
          : "读取个人资料失败。";
  } finally {
    loading.value = false;
  }
}

async function saveProfile(): Promise<void> {
  if (saving.value) return;
  const trimmedName = displayName.value.trim();
  if (!trimmedName) {
    error.value = en.value ? "Display name is required." : "显示名称不能为空。";
    return;
  }
  saving.value = true;
  error.value = "";
  notice.value = "";
  try {
    await request("/api/auth/profile", {
      method: "PUT",
      body: JSON.stringify({
        displayName: trimmedName,
        email: email.value.trim() || null,
        phone: phone.value.trim() || null,
        birthday: birthday.value.trim() || null,
        notificationPolicyJson: notificationPolicyJson.value,
      }),
    });
    notice.value = en.value ? "Profile saved." : "个人资料已保存。";
    emit("updated");
  } catch (caught) {
    error.value =
      caught instanceof Error
        ? caught.message
        : en.value
          ? "Failed to save profile."
          : "保存个人资料失败。";
  } finally {
    saving.value = false;
  }
}

async function uploadAvatarFile(event: Event): Promise<void> {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0];
  input.value = "";
  if (!file) return;
  if (!["image/png", "image/jpeg"].includes(file.type)) {
    error.value = en.value ? "Only PNG and JPEG images are supported." : "仅支持上传 PNG 或 JPEG 图片。";
    return;
  }
  if (file.size > 2 * 1024 * 1024) {
    error.value = en.value ? "Avatar must be smaller than 2 MB." : "头像文件不能超过 2 MB。";
    return;
  }
  avatarBusy.value = true;
  error.value = "";
  notice.value = "";
  try {
    await request("/api/auth/avatar", {
      method: "PUT",
      headers: { "Content-Type": file.type },
      body: file,
    });
    hasAvatar.value = true;
    setAvatarObjectUrl(file);
    notice.value = en.value ? "Avatar updated." : "头像已更新。";
    emit("updated");
  } catch (caught) {
    error.value =
      caught instanceof Error
        ? caught.message
        : en.value
          ? "Failed to upload avatar."
          : "上传头像失败。";
  } finally {
    avatarBusy.value = false;
  }
}

async function removeAvatar(): Promise<void> {
  avatarBusy.value = true;
  error.value = "";
  notice.value = "";
  try {
    await request("/api/auth/avatar", { method: "DELETE" });
    hasAvatar.value = false;
    setAvatarObjectUrl(null);
    notice.value = en.value ? "Avatar removed." : "头像已清除。";
    emit("updated");
  } catch (caught) {
    error.value =
      caught instanceof Error
        ? caught.message
        : en.value
          ? "Failed to remove avatar."
          : "清除头像失败。";
  } finally {
    avatarBusy.value = false;
  }
}

async function changePassword(): Promise<void> {
  if (passwordBusy.value) return;
  if (!currentPassword.value || !newPassword.value) {
    error.value = en.value ? "Enter current and new passwords." : "请输入当前密码与新密码。";
    return;
  }
  if (newPassword.value !== confirmPassword.value) {
    error.value = en.value ? "New passwords do not match." : "两次输入的新密码不一致。";
    return;
  }
  passwordBusy.value = true;
  error.value = "";
  notice.value = "";
  try {
    await request("/api/auth/password", {
      method: "POST",
      body: JSON.stringify({
        currentPassword: currentPassword.value,
        newPassword: newPassword.value,
      }),
    });
    currentPassword.value = "";
    newPassword.value = "";
    confirmPassword.value = "";
    notice.value = en.value ? "Password changed." : "登录密码已修改。";
  } catch (caught) {
    error.value =
      caught instanceof Error
        ? caught.message
        : en.value
          ? "Failed to change password."
          : "修改密码失败。";
  } finally {
    passwordBusy.value = false;
  }
}

async function startTotpSetup(): Promise<void> {
  totpBusy.value = true;
  error.value = "";
  notice.value = "";
  try {
    const res = await request<{ secretBase32: string; otpauthUri: string }>("/api/auth/totp/setup", {
      method: "POST",
    });
    totpSecret.value = res.secretBase32;
    totpUri.value = res.otpauthUri;
    totpCode.value = "";
  } catch (caught) {
    error.value =
      caught instanceof Error
        ? caught.message
        : en.value
          ? "Failed to initialize TOTP."
          : "初始化动态口令失败。";
  } finally {
    totpBusy.value = false;
  }
}

async function enableTotp(): Promise<void> {
  if (!totpCode.value.trim()) return;
  totpBusy.value = true;
  error.value = "";
  notice.value = "";
  try {
    await request("/api/auth/totp/enable", {
      method: "POST",
      body: JSON.stringify({ code: totpCode.value.trim() }),
    });
    totpSecret.value = "";
    totpUri.value = "";
    totpCode.value = "";
    notice.value = en.value ? "Two-factor authentication enabled." : "动态口令 (TOTP) 已启用。";
    emit("updated");
  } catch (caught) {
    error.value =
      caught instanceof Error
        ? caught.message
        : en.value
          ? "Invalid verification code."
          : "动态验证码无效。";
  } finally {
    totpBusy.value = false;
  }
}

async function disableTotp(): Promise<void> {
  if (!totpDisablePassword.value) return;
  totpBusy.value = true;
  error.value = "";
  notice.value = "";
  try {
    await request("/api/auth/totp/disable", {
      method: "POST",
      body: JSON.stringify({ password: totpDisablePassword.value }),
    });
    totpDisablePassword.value = "";
    notice.value = en.value ? "Two-factor authentication disabled." : "动态口令 (TOTP) 已停用。";
    emit("updated");
  } catch (caught) {
    error.value =
      caught instanceof Error
        ? caught.message
        : en.value
          ? "Failed to disable TOTP."
          : "停用动态口令失败。";
  } finally {
    totpBusy.value = false;
  }
}

async function revokeSession(id: string): Promise<void> {
  revokingId.value = id;
  error.value = "";
  try {
    await request(`/api/auth/sessions/${encodeURIComponent(id)}`, { method: "DELETE" });
    sessions.value = sessions.value.filter((item) => item.id !== id);
    notice.value = en.value ? "Session revoked." : "已撤销对应会话。";
  } catch (caught) {
    error.value =
      caught instanceof Error
        ? caught.message
        : en.value
          ? "Failed to revoke session."
          : "撤销会话失败。";
  } finally {
    revokingId.value = "";
  }
}

watch(
  () => props.user?.id,
  () => {
    void loadAll();
  },
);

onMounted(() => {
  void loadAll();
});

onBeforeUnmount(() => {
  setAvatarObjectUrl(null);
});
</script>

<template>
  <section id="settings-panel-profile" role="tabpanel" class="profile-pane" data-testid="profile-pane">
    <header class="pane-head">
      <div>
        <h2>{{ en ? "Personal Center" : "个人中心" }}</h2>
        <p>
          {{
            en
              ? "Manage your profile, avatar, password, two-factor authentication, and active sessions."
              : "管理你的个人资料、头像、Linux 登录密码、动态口令 (TOTP) 及活动会话。"
          }}
        </p>
      </div>
      <span
        v-if="tpmStatus"
        class="tpm-badge"
        :class="{ ready: tpmStatus.available }"
        data-testid="profile-tpm-badge"
      >
        <ShieldCheck :size="14" />
        {{
          tpmStatus.available
            ? `TPM 2.0 ${tpmStatus.manufacturer || ""}`.trim()
            : en
              ? "TPM 2.0 Unavailable"
              : "TPM 2.0 不可用"
        }}
      </span>
    </header>

    <div v-if="error" class="feedback error" role="alert">{{ error }}</div>
    <div v-if="notice" class="feedback ok" role="status">{{ notice }}</div>

    <div class="card identity-card">
      <div class="avatar-block">
        <span class="avatar-circle">
          <img v-if="avatarUrl" :src="avatarUrl" :alt="en ? 'Avatar' : '头像'" @error="setAvatarObjectUrl(null)" />
          <span v-else>{{ initial }}</span>
        </span>
        <div class="avatar-actions">
          <input
            ref="avatarInput"
            type="file"
            accept="image/png,image/jpeg"
            hidden
            @change="uploadAvatarFile"
          />
          <button
            type="button"
            class="button"
            :disabled="avatarBusy"
            @click="avatarInput?.click()"
          >
            <Upload :size="14" />{{ en ? "Upload Avatar" : "上传头像" }}
          </button>
          <button
            v-if="hasAvatar"
            type="button"
            class="button subtle"
            :disabled="avatarBusy"
            @click="removeAvatar"
          >
            <Trash2 :size="14" />{{ en ? "Remove" : "清除" }}
          </button>
        </div>
      </div>

      <dl v-if="user" class="linux-meta">
        <div>
          <dt>{{ en ? "Account" : "系统账号" }}</dt>
          <dd>@{{ user.username }}</dd>
        </div>
        <div v-if="user.linuxUid !== undefined">
          <dt>UID / GID</dt>
          <dd>{{ user.linuxUid }} / {{ user.linuxGid ?? "-" }}</dd>
        </div>
        <div v-if="user.homeDirectory">
          <dt>{{ en ? "Home" : "主目录" }}</dt>
          <dd>{{ user.homeDirectory }}</dd>
        </div>
        <div v-if="user.loginShell">
          <dt>Shell</dt>
          <dd>{{ user.loginShell }}</dd>
        </div>
      </dl>
    </div>

    <form class="card" @submit.prevent="saveProfile">
      <h3><UserRound :size="16" />{{ en ? "Basic Information" : "我的资料" }}</h3>
      <div class="form-grid">
        <label>
          <span>{{ en ? "Display Name" : "显示名称" }}</span>
          <input v-model="displayName" maxlength="128" :disabled="loading || saving" />
        </label>
        <label>
          <span>{{ en ? "Email" : "电子邮箱" }}</span>
          <input v-model="email" type="email" maxlength="254" :disabled="loading || saving" />
        </label>
        <label>
          <span>{{ en ? "Phone" : "联系电话" }}</span>
          <input v-model="phone" maxlength="64" :disabled="loading || saving" />
        </label>
        <label>
          <span>{{ en ? "Birthday" : "生日" }}</span>
          <input v-model="birthday" type="date" :disabled="loading || saving" />
        </label>
      </div>
      <div class="card-actions">
        <button type="submit" class="button primary" :disabled="loading || saving">
          {{ saving ? (en ? "Saving…" : "保存中…") : en ? "Save Profile" : "保存资料" }}
        </button>
      </div>
    </form>

    <div class="two-col">
      <form class="card" @submit.prevent="changePassword">
        <h3><KeyRound :size="16" />{{ en ? "Change Password" : "修改密码" }}</h3>
        <div class="form-stack">
          <label>
            <span>{{ en ? "Current Password" : "当前密码" }}</span>
            <input v-model="currentPassword" type="password" autocomplete="current-password" />
          </label>
          <label>
            <span>{{ en ? "New Password" : "新密码" }}</span>
            <input v-model="newPassword" type="password" autocomplete="new-password" />
          </label>
          <label>
            <span>{{ en ? "Confirm New Password" : "确认新密码" }}</span>
            <input v-model="confirmPassword" type="password" autocomplete="new-password" />
          </label>
        </div>
        <div class="card-actions">
          <button type="submit" class="button" :disabled="passwordBusy">
            {{ passwordBusy ? (en ? "Updating…" : "更新中…") : en ? "Update Password" : "更新密码" }}
          </button>
        </div>
      </form>

      <div class="card">
        <h3><ShieldCheck :size="16" />{{ en ? "Two-Factor Auth (TOTP)" : "动态口令 (TOTP)" }}</h3>
        <p class="muted">
          {{
            user?.mfaEnabled
              ? en
                ? "TOTP is currently enabled for this account."
                : "当前账号已开启动态口令二次验证。"
              : en
                ? "Protect sign-in and elevated actions with an authenticator app."
                : "绑定验证器应用后可为登录与高危操作提供二次保护。"
          }}
        </p>

        <template v-if="user?.mfaEnabled">
          <label class="inline-field">
            <span>{{ en ? "Password to disable" : "输入密码以停用" }}</span>
            <input v-model="totpDisablePassword" type="password" />
          </label>
          <div class="card-actions">
            <button
              type="button"
              class="button danger"
              :disabled="totpBusy || !totpDisablePassword"
              @click="disableTotp"
            >
              {{ en ? "Disable TOTP" : "停用动态口令" }}
            </button>
          </div>
        </template>
        <template v-else-if="totpSecret">
          <div class="totp-box">
            <small>{{ en ? "Secret Key" : "绑定密钥" }}</small>
            <code>{{ totpSecret }}</code>
            <label>
              <span>{{ en ? "6-digit Code" : "6 位验证码" }}</span>
              <input v-model="totpCode" maxlength="6" inputmode="numeric" />
            </label>
          </div>
          <div class="card-actions">
            <button
              type="button"
              class="button primary"
              :disabled="totpBusy || totpCode.trim().length < 6"
              @click="enableTotp"
            >
              {{ en ? "Verify & Enable" : "验证并启用" }}
            </button>
          </div>
        </template>
        <template v-else>
          <div class="card-actions">
            <button type="button" class="button" :disabled="totpBusy" @click="startTotpSetup">
              {{ en ? "Set Up TOTP" : "绑定动态口令" }}
            </button>
          </div>
        </template>
      </div>
    </div>

    <div class="card">
      <h3><Laptop :size="16" />{{ en ? "Active Sessions" : "活动会话" }}</h3>
      <p v-if="!sessions.length" class="muted">{{ en ? "No active sessions found." : "暂无其他活动会话。" }}</p>
      <ul v-else class="session-list">
        <li v-for="item in sessions" :key="item.id">
          <div class="session-copy">
            <strong>
              {{ item.clientIp || "local" }}
              <span v-if="item.isCurrent" class="current-pill">{{ en ? "Current" : "当前" }}</span>
            </strong>
            <small>{{ item.userAgent || "HarborOS Client" }}</small>
            <small>
              {{ formatDesktopDateTime(new Date(item.createdAtMs)) }} ·
              {{ en ? "Expires" : "过期" }} {{ formatDesktopDateTime(new Date(item.expiresAtMs)) }}
            </small>
          </div>
          <button
            v-if="!item.isCurrent"
            type="button"
            class="button subtle"
            :disabled="revokingId === item.id"
            @click="revokeSession(item.id)"
          >
            {{ en ? "Revoke" : "撤销" }}
          </button>
        </li>
      </ul>
    </div>
  </section>
</template>

<style scoped>
.profile-pane {
  display: flex;
  flex-direction: column;
  gap: 16px;
}
.pane-head {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 12px;
}
.pane-head h2 {
  margin: 0 0 4px;
  font-size: 20px;
  color: var(--text-strong);
}
.pane-head p {
  margin: 0;
  font-size: 13px;
  color: var(--text-muted);
}
.tpm-badge {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  flex: none;
  padding: 5px 10px;
  border-radius: 999px;
  font-size: 12px;
  font-weight: 500;
  background: var(--surface-muted);
  color: var(--text-muted);
  border: 1px solid var(--border);
}
.tpm-badge.ready {
  background: color-mix(in srgb, #107c10 14%, transparent);
  color: #107c10;
  border-color: color-mix(in srgb, #107c10 35%, transparent);
}
.feedback {
  padding: 8px 12px;
  border-radius: 6px;
  font-size: 13px;
}
.feedback.error {
  background: var(--danger-subtle);
  color: var(--danger);
}
.feedback.ok {
  background: color-mix(in srgb, #107c10 12%, transparent);
  color: #107c10;
}
.card {
  padding: 16px;
  border-radius: 8px;
  border: 1px solid var(--border);
  background: var(--surface);
  display: flex;
  flex-direction: column;
  gap: 12px;
}
.card h3 {
  display: flex;
  align-items: center;
  gap: 8px;
  margin: 0;
  font-size: 14px;
  color: var(--text-strong);
}
.identity-card {
  flex-direction: row;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 16px;
}
.avatar-block {
  display: flex;
  align-items: center;
  gap: 14px;
}
.avatar-circle {
  width: 64px;
  height: 64px;
  border-radius: 999px;
  overflow: hidden;
  display: grid;
  place-items: center;
  background: linear-gradient(140deg, color-mix(in srgb, var(--accent) 82%, var(--accent-shade)), var(--accent));
  color: var(--on-accent);
  font-size: 24px;
  font-weight: 600;
}
.avatar-circle img {
  width: 100%;
  height: 100%;
  object-fit: cover;
}
.avatar-actions {
  display: flex;
  gap: 8px;
}
.linux-meta {
  display: grid;
  grid-template-columns: repeat(2, minmax(120px, auto));
  gap: 8px 20px;
  margin: 0;
  font-size: 12px;
}
.linux-meta dt {
  color: var(--text-muted);
}
.linux-meta dd {
  margin: 2px 0 0;
  color: var(--text-strong);
  font-variant-numeric: tabular-nums;
}
.form-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px;
}
.two-col {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 16px;
}
.form-stack {
  display: flex;
  flex-direction: column;
  gap: 10px;
}
label {
  display: flex;
  flex-direction: column;
  gap: 4px;
  font-size: 12px;
  color: var(--text-muted);
}
label input {
  padding: 7px 10px;
  border-radius: 6px;
  border: 1px solid var(--border-strong);
  background: var(--control);
  color: var(--text);
  font-size: 13px;
}
.card-actions {
  display: flex;
  justify-content: flex-end;
  gap: 8px;
}
.button {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  padding: 6px 12px;
  border-radius: 6px;
  border: 1px solid var(--border-strong);
  background: var(--control);
  color: var(--text-strong);
  font-size: 12px;
  cursor: pointer;
}
.button.primary {
  background: var(--accent);
  border-color: var(--accent);
  color: var(--on-accent);
}
.button.danger {
  background: var(--danger);
  border-color: var(--danger);
  color: #fff;
}
.button.subtle {
  background: transparent;
}
.muted {
  margin: 0;
  font-size: 12px;
  color: var(--text-muted);
}
.totp-box {
  display: flex;
  flex-direction: column;
  gap: 8px;
}
.totp-box code {
  padding: 6px 8px;
  border-radius: 4px;
  background: var(--surface-muted);
  font-size: 12px;
  user-select: all;
  word-break: break-all;
}
.session-list {
  list-style: none;
  margin: 0;
  padding: 0;
  display: flex;
  flex-direction: column;
  gap: 8px;
}
.session-list li {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 8px 10px;
  border-radius: 6px;
  background: var(--surface-muted);
}
.session-copy {
  display: flex;
  flex-direction: column;
  gap: 2px;
  min-width: 0;
}
.session-copy strong {
  font-size: 13px;
  color: var(--text-strong);
}
.session-copy small {
  font-size: 11px;
  color: var(--text-muted);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.current-pill {
  margin-left: 6px;
  padding: 1px 6px;
  border-radius: 999px;
  font-size: 11px;
  background: var(--accent-soft);
  color: var(--accent-text);
}
@media (max-width: 760px) {
  .form-grid,
  .two-col {
    grid-template-columns: 1fr;
  }
}
</style>
