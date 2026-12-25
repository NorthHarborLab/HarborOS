<script setup lang="ts">
import { computed, onMounted, ref } from "vue";
import { Pencil, RefreshCw } from "lucide-vue-next";
import FormModal from "@desktop/ui/FormModal.vue";
import TimeZoneSelect from "@desktop/ui/TimeZoneSelect.vue";
import { request } from "../auth/api";
import { useSudoStore } from "../sudo/store";
import { getShellLabels, isEnglish } from "./i18n";
import {
  resolveBackendTimeZoneId,
  validateSystemSettings,
  type SupportedLocale,
  type SystemSettingsModel,
} from "./types";

const props = defineProps<{
  isAdmin: boolean;
  locale: SupportedLocale;
}>();

const sudo = useSudoStore();
const en = computed(() => isEnglish(props.locale));
const labels = computed(() => getShellLabels(props.locale));

const settings = ref<SystemSettingsModel>();
const loading = ref(false);
const error = ref("");
const success = ref("");

const editorOpen = ref(false);
const saving = ref(false);
const draftError = ref("");
const draft = ref<SystemSettingsModel>();

const cards = computed(() => {
  const s = settings.value;
  if (!s) return [];
  return [
    {
      key: "sessionDurationHours",
      label: en.value ? "Session Duration" : "会话有效期",
      value: en.value ? `${s.sessionDurationHours} h` : `${s.sessionDurationHours} 小时`,
      desc: en.value ? "1–8760 hours" : "单次登录会话最长有效时长（1–8760 小时）",
    },
    {
      key: "maxSessions",
      label: en.value ? "Max Concurrent Sessions" : "最大并发会话",
      value: String(s.maxSessions),
      desc: en.value ? "Maximum active sessions per account" : "单个账号允许同时保持的活跃会话数",
    },
    {
      key: "sudoElevationTtlMinutes",
      label: en.value ? "Sudo Elevation TTL" : "Sudo 提权有效时长",
      value: en.value ? `${s.sudoElevationTtlMinutes} min` : `${s.sudoElevationTtlMinutes} 分钟`,
      desc: en.value ? "1–120 minutes" : "管理员短时提权令牌有效时长（1–120 分钟）",
    },
    {
      key: "requireMfaForSudo",
      label: en.value ? "Require MFA for Sudo" : "Sudo 要求动态口令",
      value: s.requireMfaForSudo
        ? en.value
          ? "Enabled"
          : "已启用"
        : en.value
          ? "Disabled"
          : "未启用",
      desc: en.value
        ? "Require TOTP verification when elevating privileges"
        : "开启后执行 Sudo 提权需校验 TOTP 动态验证码",
    },
    {
      key: "loginFailureLimit",
      label: en.value ? "Login Failure Limit" : "登录失败锁定阈值",
      value: String(s.loginFailureLimit),
      desc: en.value ? "1–100 attempts" : "连续密码错误后触发账号锁定（1–100 次）",
    },
    {
      key: "loginLockMinutes",
      label: en.value ? "Login Lock Duration" : "登录锁定时长",
      value: en.value ? `${s.loginLockMinutes} min` : `${s.loginLockMinutes} 分钟`,
      desc: en.value ? "1–1440 minutes" : "触发锁定后的等待时长（1–1440 分钟）",
    },
    {
      key: "passwordMinLength",
      label: en.value ? "Minimum Password Length" : "密码最小长度",
      value: en.value ? `${s.passwordMinLength} chars` : `${s.passwordMinLength} 位`,
      desc: en.value ? "8–128 characters" : "本地账号密码最小长度（8–128 位）",
    },
    {
      key: "auditRetentionDays",
      label: en.value ? "Audit Retention" : "审计日志保留天数",
      value: en.value ? `${s.auditRetentionDays} days` : `${s.auditRetentionDays} 天`,
      desc: en.value ? "1–3650 days" : "按月归档审计库的保留周期（1–3650 天）",
    },
    {
      key: "packageIdleTimeoutSeconds",
      label: en.value ? "Package Backend Idle Timeout" : "软件包后端空闲回收",
      value: en.value ? `${s.packageIdleTimeoutSeconds} s` : `${s.packageIdleTimeoutSeconds} 秒`,
      desc: en.value ? "10–86400 seconds" : "按需唤醒后端空闲回收时长（10–86400 秒）",
    },
    {
      key: "defaultLocale",
      label: en.value ? "System Default Language" : "系统默认语言",
      value: s.defaultLocale === "en-US" ? "English (en-US)" : "简体中文 (zh-CN)",
      desc: en.value ? "Default locale for new sessions" : "未指定语言时的默认界面语言",
    },
    {
      key: "defaultTimeZoneId",
      label: en.value ? "System Default Time Zone" : "系统默认时区",
      value: s.defaultTimeZoneId,
      desc: en.value ? "Default IANA time zone" : "系统默认 IANA 时区标识",
    },
  ];
});

async function load(): Promise<void> {
  if (loading.value) return;
  loading.value = true;
  error.value = "";
  try {
    settings.value = await request<SystemSettingsModel>("/api/system/settings");
  } catch (caught) {
    error.value =
      caught instanceof Error
        ? caught.message
        : en.value
          ? "Failed to load security settings."
          : "读取系统安全策略失败。";
  } finally {
    loading.value = false;
  }
}

function openEditor(): void {
  if (!settings.value || !props.isAdmin) return;
  draft.value = { ...settings.value };
  draftError.value = "";
  success.value = "";
  editorOpen.value = true;
}

function resetDraft(): void {
  if (settings.value) draft.value = { ...settings.value };
  draftError.value = "";
}

async function savePolicy(): Promise<void> {
  if (!draft.value || saving.value) return;
  const payload: SystemSettingsModel = {
    ...draft.value,
    defaultTimeZoneId: resolveBackendTimeZoneId(draft.value.defaultTimeZoneId),
  };
  const validation = validateSystemSettings(payload, props.locale);
  if (validation) {
    draftError.value = validation;
    return;
  }
  saving.value = true;
  draftError.value = "";
  try {
    if (!sudo.isElevated) {
      await sudo.requestElevation({
        appName: en.value ? "Settings · Security Policy" : "设置 · 安全策略",
        reason: en.value
          ? "Sudo elevation is required to modify global OS security policy."
          : "修改全局系统安全策略需要完成 Sudo 管理员提权验证。",
      });
    }
    await request<SystemSettingsModel>("/api/system/settings", {
      method: "PUT",
      body: JSON.stringify(payload),
    });
    settings.value = await request<SystemSettingsModel>("/api/system/settings");
    editorOpen.value = false;
    success.value = en.value ? "Security policy saved." : "安全策略已保存并读回确认。";
  } catch (caught) {
    draftError.value =
      caught instanceof Error
        ? caught.message
        : en.value
          ? "Failed to save security policy."
          : "保存安全策略失败。";
  } finally {
    saving.value = false;
  }
}

onMounted(() => {
  void load();
});
</script>

<template>
  <section
    id="settings-panel-security"
    class="settings-pane"
    role="tabpanel"
    aria-labelledby="settings-tab-security"
    data-testid="settings-panel-security"
  >
    <header class="pane-header">
      <div>
        <h2>{{ labels.tabs.security }}</h2>
        <p>
          {{
            en
              ? "Global session, Sudo elevation, password, audit retention and default locale policies."
              : "Sudo 提权策略、密码与会话安全、审计保留周期及默认区域全局配置"
          }}
        </p>
      </div>
      <div class="header-actions">
        <button
          type="button"
          class="btn secondary"
          data-testid="settings-refresh-security"
          :disabled="loading || saving"
          @click="load"
        >
          <RefreshCw :size="14" />{{ labels.refresh }}
        </button>
        <button
          v-if="isAdmin && settings"
          type="button"
          class="btn primary"
          data-testid="settings-edit-security"
          :disabled="loading || saving"
          @click="openEditor"
        >
          <Pencil :size="14" />{{ labels.editPolicy }}
        </button>
      </div>
    </header>

    <div v-if="error" class="pane-alert error" role="alert">{{ error }}</div>
    <div v-else-if="success" class="pane-alert success" role="status">{{ success }}</div>

    <div v-if="settings" class="security-grid">
      <article v-for="card in cards" :key="card.key" class="security-card">
        <div class="security-card-head">
          <span>{{ card.label }}</span>
          <strong>{{ card.value }}</strong>
        </div>
        <small>{{ card.desc }}</small>
      </article>
    </div>
    <div v-else class="empty-state">
      {{
        loading
          ? en
            ? "Loading security policy…"
            : "正在读取安全策略…"
          : en
            ? "Unable to load security policy"
            : "暂时无法读取安全策略"
      }}
    </div>

    <FormModal
      v-if="draft"
      :open="editorOpen"
      :title="en ? 'Edit Security Policy' : '编辑安全策略'"
      :busy="saving"
      :draft-error="draftError"
      @cancel="editorOpen = false"
      @reset="resetDraft"
      @confirm="savePolicy"
    >
      <div class="policy-form-grid">
        <label class="field">
          <span>{{ en ? "Session Duration (hours)" : "会话有效期（小时）" }}</span>
          <input v-model.number="draft.sessionDurationHours" type="number" min="1" max="8760" />
        </label>
        <label class="field">
          <span>{{ en ? "Max Concurrent Sessions" : "最大并发会话" }}</span>
          <input v-model.number="draft.maxSessions" type="number" min="1" />
        </label>
        <label class="field">
          <span>{{ en ? "Sudo TTL (minutes)" : "Sudo 提权时长（分钟）" }}</span>
          <input v-model.number="draft.sudoElevationTtlMinutes" type="number" min="1" max="120" />
        </label>
        <label class="field field-toggle">
          <span>{{ en ? "Require MFA for Sudo" : "Sudo 要求动态口令" }}</span>
          <label class="toggle-box">
            <input v-model="draft.requireMfaForSudo" type="checkbox" />
            <strong>{{
              draft.requireMfaForSudo ? (en ? "Enabled" : "已开启") : en ? "Disabled" : "已关闭"
            }}</strong>
          </label>
        </label>
        <label class="field">
          <span>{{ en ? "Login Failure Limit" : "登录失败锁定阈值" }}</span>
          <input v-model.number="draft.loginFailureLimit" type="number" min="1" max="100" />
        </label>
        <label class="field">
          <span>{{ en ? "Login Lock Duration (minutes)" : "登录锁定时长（分钟）" }}</span>
          <input v-model.number="draft.loginLockMinutes" type="number" min="1" max="1440" />
        </label>
        <label class="field">
          <span>{{ en ? "Minimum Password Length" : "密码最小长度" }}</span>
          <input v-model.number="draft.passwordMinLength" type="number" min="8" max="128" />
        </label>
        <label class="field">
          <span>{{ en ? "Audit Retention (days)" : "审计日志保留天数" }}</span>
          <input v-model.number="draft.auditRetentionDays" type="number" min="1" max="3650" />
        </label>
        <label class="field">
          <span>{{ en ? "Backend Idle Timeout (s)" : "后端空闲回收（秒）" }}</span>
          <input
            v-model.number="draft.packageIdleTimeoutSeconds"
            type="number"
            min="10"
            max="86400"
          />
        </label>
        <label class="field">
          <span>{{ en ? "System Default Language" : "系统默认语言" }}</span>
          <select v-model="draft.defaultLocale">
            <option value="zh-CN">简体中文 (zh-CN)</option>
            <option value="en-US">English (en-US)</option>
          </select>
        </label>
        <div class="field field-span-2">
          <span>{{ en ? "System Default Time Zone" : "系统默认时区" }}</span>
          <TimeZoneSelect
            v-model="draft.defaultTimeZoneId"
            :aria-label="en ? 'System Default Time Zone' : '系统默认时区'"
            :include-system="false"
          />
        </div>
      </div>
    </FormModal>
  </section>
</template>

<style scoped>
.settings-pane {
  display: flex;
  flex-direction: column;
  gap: 16px;
  min-height: 100%;
}
.pane-header {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 12px;
}
.pane-header h2 {
  margin: 0;
  color: var(--text-strong);
  font-size: 18px;
  font-weight: 600;
}
.pane-header p {
  margin: 4px 0 0;
  color: var(--text-muted);
  font-size: 13px;
}
.header-actions {
  display: flex;
  gap: 8px;
  flex: none;
}
.btn {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  height: 32px;
  padding: 0 12px;
  border-radius: 4px;
  border: 1px solid var(--border-strong);
  background: var(--control);
  color: var(--text);
  font-size: 13px;
  cursor: pointer;
}
.btn.primary {
  border-color: var(--accent);
  background: var(--accent);
  color: var(--on-accent);
}
.btn.primary:hover:not(:disabled) {
  background: var(--accent-hover);
}
.btn.secondary:hover:not(:disabled) {
  background: var(--control-hover);
}
.btn:disabled {
  opacity: 0.55;
  cursor: default;
}
.pane-alert {
  padding: 10px 12px;
  border-radius: 6px;
  font-size: 13px;
}
.pane-alert.error {
  color: var(--danger);
  background: var(--danger-subtle);
  border: 1px solid var(--danger-border);
}
.pane-alert.success {
  color: var(--accent-text);
  background: var(--accent-soft);
  border: 1px solid color-mix(in srgb, var(--accent) 30%, transparent);
}
.security-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 10px;
}
.security-card {
  display: grid;
  gap: 4px;
  padding: 12px 14px;
  border-radius: 6px;
  border: 1px solid var(--border);
  background: var(--surface-subtle);
}
.security-card-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}
.security-card-head span {
  color: var(--text);
  font-size: 13px;
}
.security-card-head strong {
  color: var(--text-strong);
  font-size: 13px;
  font-variant-numeric: tabular-nums;
}
.security-card small {
  color: var(--text-muted);
  font-size: 12px;
}
.policy-form-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px;
}
.field {
  display: grid;
  gap: 6px;
  font-size: 13px;
  color: var(--text);
}
.field-span-2 {
  grid-column: span 2;
}
.field input,
.field select {
  height: 32px;
  padding: 0 10px;
  border-radius: 4px;
  border: 1px solid var(--border-strong);
  background: var(--control);
  color: var(--text);
}
.toggle-box {
  display: inline-flex;
  align-items: center;
  gap: 8px;
  height: 32px;
}
.empty-state {
  padding: 32px;
  text-align: center;
  color: var(--text-muted);
  font-size: 13px;
}
@media (max-width: 720px) {
  .security-grid,
  .policy-form-grid {
    grid-template-columns: 1fr;
  }
  .field-span-2 {
    grid-column: span 1;
  }
}
</style>
