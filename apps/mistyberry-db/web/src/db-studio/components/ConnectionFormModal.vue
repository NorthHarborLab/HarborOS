<script setup lang="ts">
import { t } from "../locale";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { Eye, EyeOff, FolderOpen, KeyRound, Loader2, ShieldCheck } from "lucide-vue-next";
import type { DbStudioApi } from "../api";
import { computed, ref, watch } from "vue";
import AdhocSqliteModal from "./AdhocSqliteModal.vue";
import { ENGINE_META, ENV_COLOR_OPTIONS, SSL_MODE_OPTIONS } from "../definitions/constants";
import type {
  ConnectionFormDraft,
  ConnectionPasswordMode,
  DbEnvColor,
  DesktopDbAvailableSecret,
  DesktopDbConnectionInput,
  DesktopDbEngine,
} from "../definitions/types";
import {
  countVisibleConnectionFormFields,
  createEmptyConnectionDraft,
  validateAndBuildConnectionPayload,
} from "../helpers/connectionForm";

const props = defineProps<{
  api: DbStudioApi;
  open: boolean;
  busy: boolean;
  editing: boolean;
  initial: ConnectionFormDraft;
}>();

const emit = defineEmits<{
  cancel: [];
  submit: [payload: { id?: string; version?: number; input: DesktopDbConnectionInput }];
  error: [message: string];
}>();

const draft = ref<ConnectionFormDraft>(createEmptyConnectionDraft());
const pickerOpen = ref(false);
const showPassword = ref(false);
const availableSecrets = ref<DesktopDbAvailableSecret[]>([]);
const loadingSecrets = ref(false);
let snapshot: ConnectionFormDraft = createEmptyConnectionDraft();

const selectedFile = ref("");
function selectFile(token: string, name: string): void {
  draft.value.sqliteFilePath = token;
  selectedFile.value = name;
  pickerOpen.value = false;
}

const activePasswordMode = computed<ConnectionPasswordMode>(
  () => draft.value.passwordMode ?? "direct",
);

function setPasswordMode(mode: ConnectionPasswordMode): void {
  draft.value.passwordMode = mode;
  if (mode === "secret" && availableSecrets.value.length === 0 && !loadingSecrets.value) {
    void loadAvailableSecrets();
  }
}

async function loadAvailableSecrets(): Promise<void> {
  if (typeof props.api.listSecrets !== "function" || loadingSecrets.value) return;
  loadingSecrets.value = true;
  try {
    availableSecrets.value = await props.api.listSecrets();
  } catch {
    availableSecrets.value = [];
  } finally {
    loadingSecrets.value = false;
  }
}

async function pickSecret(): Promise<void> {
  try {
    const selected = await props.api.pickSecret();
    if (selected) {
      draft.value.passwordMode = "secret";
      draft.value.passwordSecretReference = selected.secretKey;
      void loadAvailableSecrets();
    }
  } catch {
    emit("error", t("无法打开系统密钥库"));
  }
}

function handleQuickSecretSelect(value: string): void {
  if (!value) return;
  draft.value.passwordSecretReference = value;
}

const visibleFieldCount = computed(() => countVisibleConnectionFormFields(draft.value.engine));
const useTwoColumns = computed(() => visibleFieldCount.value > 6);

function loadSnapshot(source: ConnectionFormDraft): void {
  selectedFile.value = source.sqliteFilePath ? t("已授权文件") : "";
  showPassword.value = false;
  const normalized: ConnectionFormDraft = {
    ...source,
    passwordMode: source.passwordMode ?? "direct",
    password: source.password ?? "",
  };
  snapshot = { ...normalized };
  draft.value = { ...normalized };
}

watch(
  () => props.open,
  (isOpen) => {
    if (isOpen) {
      loadSnapshot(props.initial);
      if (draft.value.engine !== "sqlite") {
        void loadAvailableSecrets();
      }
    }
  },
  { immediate: true },
);

function handleEngineChange(nextEngine: DesktopDbEngine): void {
  draft.value.engine = nextEngine;
  draft.value.sslMode = nextEngine === "redis" ? "disable" : "prefer";
  const defaultPort = ENGINE_META[nextEngine].defaultPort;
  if (defaultPort !== null) {
    draft.value.port = String(defaultPort);
    if (!draft.value.host.trim()) {
      draft.value.host = "127.0.0.1";
    }
    if (availableSecrets.value.length === 0 && !loadingSecrets.value) {
      void loadAvailableSecrets();
    }
  }
}

function handleEnvColorChange(nextEnv: DbEnvColor): void {
  draft.value.envColor = nextEnv;
}

function handleReset(): void {
  loadSnapshot(snapshot);
}

function handleSubmit(): void {
  if (props.busy) return;
  const check = validateAndBuildConnectionPayload(draft.value);
  if (!check.ok) {
    emit("error", check.error);
    return;
  }
  emit("submit", {
    id: draft.value.id,
    version: draft.value.version,
    input: check.payload,
  });
}

function formatSecretOptionLabel(sec: DesktopDbAvailableSecret): string {
  const scopePrefix = sec.scope === "personal" ? `[${t("个人")}]` : `[${t("服务")}]`;
  const cleanName = sec.name.replace(/^(?:个人\s*·\s*|Personal\s*·\s*)/i, "");
  return cleanName && cleanName !== sec.secretKey
    ? `${scopePrefix} ${cleanName} (${sec.secretKey})`
    : `${scopePrefix} ${sec.secretKey}`;
}
</script>

<template>
  <FormModal
    class="db-connection-modal"
    :open="open"
    :busy="busy"
    :title="editing ? t('编辑数据库连接档案') : t('新建数据库连接档案')"
    :confirm-text="editing ? t('保存更改') : t('创建连接')"
    @cancel="emit('cancel')"
    @reset="handleReset"
    @confirm="handleSubmit"
  >
    <div
      class="desktop-form-grid db-conn-form-grid"
      :class="{ 'is-two-column': useTwoColumns, 'is-single-column': !useTwoColumns }"
    >
      <label class="db-field">
        <span>{{ t("连接显示名称") }}</span>
        <input
          v-model="draft.name"
          type="text"
          maxlength="100"
          :disabled="busy"
          autocomplete="off"
          data-testid="conn-input-name"
          :placeholder="t('例如：生产只读库 / 本地 Redis 缓存')"
        />
      </label>

      <label class="db-field">
        <span>{{ t("数据库引擎") }}</span>
        <select
          :value="draft.engine"
          :disabled="busy"
          data-testid="conn-select-engine"
          @change="
            handleEngineChange(($event.target as HTMLSelectElement).value as DesktopDbEngine)
          "
        >
          <option value="postgres">PostgreSQL</option>
          <option value="mysql">MySQL / MariaDB</option>
          <option value="sqlite">{{ t("SQLite（宿主机文件）") }}</option>
          <option value="redis">Redis</option>
        </select>
      </label>

      <label class="db-field">
        <span>{{ t("连接分组（可选）") }}</span>
        <input
          v-model="draft.groupName"
          type="text"
          maxlength="64"
          :disabled="busy"
          autocomplete="off"
          data-testid="conn-input-group"
          :placeholder="t('例如：生产集群 / 核心业务 / 本地开发')"
        />
      </label>

      <label class="db-field">
        <span>
          {{ t("环境颜色标识") }}
          <span
            v-if="draft.envColor !== 'none'"
            class="db-env-dot"
            :data-env="draft.envColor"
            aria-hidden="true"
          />
        </span>
        <select
          :value="draft.envColor"
          :disabled="busy"
          data-testid="conn-select-env-color"
          @change="handleEnvColorChange(($event.target as HTMLSelectElement).value as DbEnvColor)"
        >
          <option v-for="opt in ENV_COLOR_OPTIONS" :key="opt.value" :value="opt.value">
            {{ opt.label }}
          </option>
        </select>
      </label>

      <template v-if="draft.engine === 'sqlite'">
        <div class="db-field desktop-form-field-full">
          <span>{{ t("SQLite 授权文件") }}</span>
          <div class="db-file-tools">
            <input
              :aria-label="t('SQLite 授权文件')"
              :value="selectedFile"
              readonly
              type="text"
              class="db-mono"
              maxlength="4096"
              :disabled="busy"
              autocomplete="off"
              :placeholder="t('使用系统文件选择器授权')"
            />
            <button type="button" class="button" :disabled="busy" @click="pickerOpen = true">
              <FolderOpen :size="16" />{{ t("浏览…") }}
            </button>
          </div>
        </div>
      </template>

      <template v-else>
        <label class="db-field">
          <span>{{ t("主机地址 (Host / IP)") }}</span>
          <input
            v-model="draft.host"
            type="text"
            class="db-mono"
            maxlength="255"
            :disabled="busy"
            autocomplete="off"
            :placeholder="t('127.0.0.1 或 db.internal')"
          />
        </label>

        <label class="db-field">
          <span>{{ t("端口 (Port)") }}</span>
          <input
            v-model="draft.port"
            type="number"
            class="db-mono db-tabular"
            min="1"
            max="65535"
            :disabled="busy"
            :placeholder="String(ENGINE_META[draft.engine].defaultPort ?? 5432)"
          />
        </label>

        <label v-if="draft.engine === 'redis'" class="db-field">
          <span>{{ t("Redis 逻辑库编号 (0–63)") }}</span>
          <input
            v-model="draft.redisDatabase"
            type="number"
            class="db-mono db-tabular"
            min="0"
            max="63"
            :disabled="busy"
            placeholder="0"
          />
        </label>

        <label v-else class="db-field">
          <span>{{ t("数据库名称 (Database)") }}</span>
          <input
            v-model="draft.database"
            type="text"
            class="db-mono"
            maxlength="255"
            :disabled="busy"
            autocomplete="off"
            :placeholder="t('例如：postgres 或 app_main')"
          />
        </label>

        <label class="db-field">
          <span>{{ t("登录用户名（可选）") }}</span>
          <input
            v-model="draft.username"
            type="text"
            class="db-mono"
            maxlength="128"
            :disabled="busy"
            autocomplete="off"
            :placeholder="t('例如：readonly_user')"
          />
        </label>

        <div class="db-field desktop-form-field-full db-password-mode-box">
          <div class="db-password-mode-head">
            <span>{{ t("密码认证方式") }}</span>
            <div class="db-segmented" role="tablist" :aria-label="t('密码认证方式')">
              <button
                type="button"
                role="tab"
                class="db-segment-btn"
                :class="{ 'is-active': activePasswordMode === 'direct' }"
                :aria-selected="activePasswordMode === 'direct'"
                :disabled="busy"
                data-testid="conn-pwd-mode-direct"
                @click="setPasswordMode('direct')"
              >
                <KeyRound :size="14" />
                <span>{{ t("直接输入密码") }}</span>
              </button>
              <button
                type="button"
                role="tab"
                class="db-segment-btn"
                :class="{ 'is-active': activePasswordMode === 'secret' }"
                :aria-selected="activePasswordMode === 'secret'"
                :disabled="busy"
                data-testid="conn-pwd-mode-secret"
                @click="setPasswordMode('secret')"
              >
                <ShieldCheck :size="14" />
                <span>{{ t("引用密钥库条目") }}</span>
              </button>
            </div>
          </div>

          <template v-if="activePasswordMode === 'direct'">
            <div class="db-password-input-wrap">
              <input
                v-model="draft.password"
                :type="showPassword ? 'text' : 'password'"
                maxlength="1024"
                :disabled="busy"
                autocomplete="new-password"
                data-testid="conn-input-password"
                :placeholder="
                  editing && draft.passwordSecretReference
                    ? t('留空则保持原已绑定密钥不变，输入新密码则更新')
                    : t('输入数据库密码（自动加密托管至系统密钥库，留空表示无密码）')
                "
              />
              <button
                type="button"
                class="db-icon-btn"
                :disabled="busy"
                :aria-label="showPassword ? t('隐藏密码') : t('显示密码')"
                :title="showPassword ? t('隐藏密码') : t('显示密码')"
                data-testid="conn-btn-toggle-password"
                @click="showPassword = !showPassword"
              >
                <EyeOff v-if="showPassword" :size="14" />
                <Eye v-else :size="14" />
              </button>
            </div>

            <div
              v-if="editing && draft.passwordSecretReference && !draft.password"
              class="db-bound-secret-note"
            >
              <span>{{ t("已绑定密钥引用") }}:</span>
              <code class="db-mono">{{ draft.passwordSecretReference }}</code>
              <button
                type="button"
                class="table-row-action"
                :disabled="busy"
                @click="draft.passwordSecretReference = ''"
              >
                {{ t("清除已绑定密钥") }}
              </button>
            </div>
          </template>

          <template v-else>
            <div v-if="availableSecrets.length > 0 || loadingSecrets" class="db-secret-quick-row">
              <select
                :value="
                  availableSecrets.some((s) => s.secretKey === draft.passwordSecretReference)
                    ? draft.passwordSecretReference
                    : ''
                "
                :disabled="busy || loadingSecrets"
                :aria-label="t('从已授权密钥快速选取（可选）')"
                data-testid="conn-select-authorized-secret"
                @change="handleQuickSecretSelect(($event.target as HTMLSelectElement).value)"
              >
                <option value="">
                  {{ loadingSecrets ? t("正在读取可用密钥…") : t("— 从已授权密钥列表选取 —") }}
                </option>
                <option v-for="sec in availableSecrets" :key="sec.secretKey" :value="sec.secretKey">
                  {{ formatSecretOptionLabel(sec) }}
                </option>
              </select>
              <Loader2 v-if="loadingSecrets" :size="14" class="db-spin db-muted-icon" />
            </div>

            <div class="db-file-tools">
              <input
                v-model="draft.passwordSecretReference"
                type="text"
                maxlength="512"
                :disabled="busy"
                autocomplete="off"
                class="db-mono"
                data-testid="conn-input-secret-ref"
                :placeholder="t('填写密钥键名（如 personal:db-pwd 或 db-prod）')"
              />
              <button
                type="button"
                class="button"
                :disabled="busy"
                data-testid="conn-btn-pick-secret"
                @click="pickSecret"
              >
                <KeyRound :size="14" />
                <span>{{ t("选择系统密钥…") }}</span>
              </button>
              <button
                v-if="draft.passwordSecretReference"
                type="button"
                class="button"
                :disabled="busy"
                @click="draft.passwordSecretReference = ''"
              >
                {{ t("清除") }}
              </button>
            </div>
          </template>
        </div>

        <label class="db-field">
          <span>{{ t("TLS / SSL 传输加密模式") }}</span>
          <select v-model="draft.sslMode" :disabled="busy">
            <option
              v-for="opt in SSL_MODE_OPTIONS.filter(
                (item) =>
                  draft.engine !== 'redis' ||
                  ['disable', 'verify-full', 'require'].includes(item.value),
              )"
              :key="opt.value"
              :value="opt.value"
            >
              {{ opt.label }}
            </option>
          </select>
        </label>
      </template>

      <div class="db-field desktop-form-field-full">
        <span>{{ t("连接只读安全锁") }}</span>
        <label class="square-switch-row">
          <input
            v-model="draft.readOnly"
            type="checkbox"
            class="square-switch-input"
            :disabled="busy"
          />
          <strong>{{ draft.readOnly ? t("已开启") : t("已关闭") }}</strong>
          <span>{{ draft.readOnly ? t("禁止写入和 DDL") : t("写入前需要二次确认") }}</span>
        </label>
      </div>
    </div>

    <p v-if="draft.engine !== 'sqlite'" class="db-form-help">
      {{
        t(
          "直接输入的密码将由后端自动加密存入系统密钥库，连接档案仅保存密钥引用；也可直接引用个人密钥（personal:）或服务密钥。",
        )
      }}
    </p>
  </FormModal>
  <AdhocSqliteModal
    :api="api"
    :open="open && pickerOpen"
    @error="emit('error', $event)"
    @cancel="pickerOpen = false"
    @submit="selectFile"
  />
</template>
