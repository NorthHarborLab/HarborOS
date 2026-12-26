<script setup lang="ts">
import type { DesktopRemoteHostSecretOption } from "@harbor/desktop-sdk";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { KeyRound, RefreshCw } from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, ref, useId, watch } from "vue";
import {
  createEmptyRemoteHostDraft,
  isRemoteHostDraftEqual,
  validateRemoteHostDraft,
} from "../definitions/hostHelpers";
import type { RemoteHostFormDraft } from "../definitions/types";

import { client } from "../api";

const messages = {
  "zh-CN": {
    placeholder: "请选择密钥库加密凭据引用…",
    emptyHint: "当前未读取到可用密钥引用，请先在「密钥管理」模块创建加密凭据。",
    hint: "安全策略：本工作台绝不接收或持久化任何明文 SSH 私钥与口令，连接与 SFTP 传输期间仅在匿名内存描述符（memfd）中瞬时解密。",
  },
  "en-US": {
    placeholder: "Select a vault credential reference…",
    emptyHint:
      "No vault credentials found. Create an encrypted credential in Secret Management first.",
    hint: "Security policy: plaintext SSH keys and passwords are never stored; credentials are decrypted transiently in memfd during connection and SFTP.",
  },
};
const language = ref("zh-CN");
const labels = computed(() => messages[language.value.startsWith("en") ? "en-US" : "zh-CN"]);
const stopLocale = client.locale.subscribe((locale) => {
  language.value = locale;
});
onMounted(async () => {
  language.value = await client.locale.get().catch(() => language.value);
});
onBeforeUnmount(stopLocale);

const props = defineProps<{
  open: boolean;
  busy: boolean;
  editing: boolean;
  initial: RemoteHostFormDraft;
  secretOptions: DesktopRemoteHostSecretOption[];
  existingGroups: string[];
  serverError?: string;
}>();

const emit = defineEmits<{
  cancel: [];
  "refresh-secrets": [];
  submit: [draft: RemoteHostFormDraft];
}>();

const groupDatalistId = useId();
const draft = ref<RemoteHostFormDraft>(createEmptyRemoteHostDraft());
const snapshot = ref<RemoteHostFormDraft>(createEmptyRemoteHostDraft());
const fieldErrors = ref<Record<string, string>>({});

const isDirty = computed(() => !isRemoteHostDraftEqual(draft.value, snapshot.value));

const mergedSecretOptions = computed<DesktopRemoteHostSecretOption[]>(() => {
  const seen = new Set(props.secretOptions.map((opt) => opt.reference));
  const list = [...props.secretOptions];
  const currentPrimary = snapshot.value.secretReference.trim();
  if (currentPrimary && !seen.has(currentPrimary)) {
    seen.add(currentPrimary);
    list.unshift({ reference: currentPrimary, label: `${currentPrimary}（当前已绑定）` });
  }
  const currentPass = snapshot.value.passphraseSecretReference.trim();
  if (currentPass && !seen.has(currentPass)) {
    seen.add(currentPass);
    list.push({ reference: currentPass, label: `${currentPass}（当前已绑定）` });
  }
  return list;
});

function applySnapshot(source: RemoteHostFormDraft): void {
  const cloned: RemoteHostFormDraft = { ...source };
  snapshot.value = cloned;
  draft.value = { ...cloned };
  fieldErrors.value = {};
}

watch(
  () => props.open,
  (isOpen) => {
    if (isOpen) {
      applySnapshot(props.initial);
    }
  },
  { immediate: true },
);

function clearFieldError(key: string): void {
  if (fieldErrors.value[key]) {
    const next = { ...fieldErrors.value };
    delete next[key];
    fieldErrors.value = next;
  }
}

function resetToSnapshot(): void {
  draft.value = { ...snapshot.value };
  fieldErrors.value = {};
}

function handleConfirm(): void {
  if (props.busy) return;
  const errors = validateRemoteHostDraft(draft.value);
  fieldErrors.value = errors;
  if (Object.keys(errors).length > 0) {
    return;
  }
  emit("submit", { ...draft.value });
}
</script>

<template>
  <FormModal
    class="ht-host-form-modal"
    :open="open"
    :busy="busy"
    :title="editing ? '编辑远程 Linux 主机' : '新增远程 Linux 主机'"
    :confirm-text="editing ? '保存修改' : '创建主机'"
    :draft-dirty="isDirty"
    :draft-error="serverError"
    @cancel="emit('cancel')"
    @reset="resetToSnapshot"
    @confirm="handleConfirm"
  >
    <div class="desktop-form-grid">
      <label class="field">
        <span class="ht-field-label">主机显示名称 <em class="ht-req">*</em></span>
        <input
          v-model="draft.name"
          type="text"
          maxlength="128"
          autocomplete="off"
          placeholder="例如：生产数据库主节点 Node-01"
          :disabled="busy"
          data-testid="remote-host-name-input"
          @input="clearFieldError('name')"
        />
        <small v-if="fieldErrors.name" class="ht-field-error" role="alert">
          {{ fieldErrors.name }}
        </small>
      </label>

      <label class="field">
        <span class="ht-field-label">资产分组</span>
        <input
          v-model="draft.group"
          type="text"
          maxlength="32"
          autocomplete="off"
          :list="groupDatalistId"
          placeholder="例如：生产集群 / 测试环境 / 基础设施"
          :disabled="busy"
          data-testid="remote-host-group-input"
          @input="clearFieldError('group')"
        />
        <datalist :id="groupDatalistId">
          <option v-for="grp in existingGroups" :key="grp" :value="grp" />
        </datalist>
        <small v-if="fieldErrors.group" class="ht-field-error" role="alert">
          {{ fieldErrors.group }}
        </small>
      </label>

      <label class="field">
        <span class="ht-field-label">主机地址 / 域名 <em class="ht-req">*</em></span>
        <input
          v-model="draft.host"
          type="text"
          class="ht-mono"
          maxlength="255"
          autocomplete="off"
          placeholder="例如：10.99.0.22 或 db-01.internal"
          :disabled="busy"
          data-testid="remote-host-address-input"
          @input="clearFieldError('host')"
        />
        <small v-if="fieldErrors.host" class="ht-field-error" role="alert">
          {{ fieldErrors.host }}
        </small>
      </label>

      <label class="field">
        <span class="ht-field-label">SSH 端口 <em class="ht-req">*</em></span>
        <input
          v-model="draft.port"
          type="number"
          min="1"
          max="65535"
          step="1"
          class="ht-mono ht-num"
          placeholder="22"
          :disabled="busy"
          data-testid="remote-host-port-input"
          @input="clearFieldError('port')"
        />
        <small v-if="fieldErrors.port" class="ht-field-error" role="alert">
          {{ fieldErrors.port }}
        </small>
      </label>

      <label class="field">
        <span class="ht-field-label">登录用户名 <em class="ht-req">*</em></span>
        <input
          v-model="draft.username"
          type="text"
          class="ht-mono"
          maxlength="64"
          autocomplete="off"
          placeholder="例如：ubuntu 或 root"
          :disabled="busy"
          data-testid="remote-host-username-input"
          @input="clearFieldError('username')"
        />
        <small v-if="fieldErrors.username" class="ht-field-error" role="alert">
          {{ fieldErrors.username }}
        </small>
      </label>

      <label class="field">
        <span class="ht-field-label">认证方式 <em class="ht-req">*</em></span>
        <select
          v-model="draft.authType"
          :disabled="busy"
          data-testid="remote-host-auth-select"
          @change="clearFieldError('authType')"
        >
          <option value="private-key">SSH 私钥密钥库引用 (memfd 零磁盘残留)</option>
          <option value="password">密码密钥库引用</option>
        </select>
        <small v-if="fieldErrors.authType" class="ht-field-error" role="alert">
          {{ fieldErrors.authType }}
        </small>
      </label>

      <label class="field">
        <span class="ht-field-label-row">
          <span class="ht-field-label">
            {{ draft.authType === "private-key" ? "SSH 私钥密钥库引用" : "SSH 密码密钥库引用" }}
            <em class="ht-req">*</em>
          </span>
          <button
            type="button"
            class="ht-mini-action"
            :disabled="busy"
            data-testid="refresh-secret-options-btn"
            @click.prevent="emit('refresh-secrets')"
          >
            <RefreshCw :size="12" />
            <span>刷新密钥列表</span>
          </button>
        </span>
        <select
          v-model="draft.secretReference"
          class="ht-mono"
          :disabled="busy"
          data-testid="remote-host-secret-select"
          @change="clearFieldError('secretReference')"
        >
          <option value="">{{ labels.placeholder }}</option>
          <option v-for="opt in mergedSecretOptions" :key="opt.reference" :value="opt.reference">
            {{ opt.label }} ({{ opt.reference }})
          </option>
        </select>
        <small v-if="fieldErrors.secretReference" class="ht-field-error" role="alert">
          {{ fieldErrors.secretReference }}
        </small>
        <small v-else-if="mergedSecretOptions.length === 0" class="ht-field-hint">
          {{ labels.emptyHint }}
        </small>
      </label>

      <label v-if="draft.authType === 'private-key'" class="field">
        <span class="ht-field-label">私钥保护口令引用（可选）</span>
        <select
          v-model="draft.passphraseSecretReference"
          class="ht-mono"
          :disabled="busy"
          data-testid="remote-host-passphrase-select"
          @change="clearFieldError('passphraseSecretReference')"
        >
          <option value="">无私钥保护口令</option>
          <option v-for="opt in mergedSecretOptions" :key="opt.reference" :value="opt.reference">
            {{ opt.label }} ({{ opt.reference }})
          </option>
        </select>
        <small v-if="fieldErrors.passphraseSecretReference" class="ht-field-error" role="alert">
          {{ fieldErrors.passphraseSecretReference }}
        </small>
      </label>

      <label class="field">
        <span class="ht-field-label">默认工作目录（可选）</span>
        <input
          v-model="draft.defaultCwd"
          type="text"
          class="ht-mono"
          maxlength="256"
          autocomplete="off"
          placeholder="例如：/home/ubuntu 或 /srv/harbor"
          :disabled="busy"
          data-testid="remote-host-cwd-input"
          @input="clearFieldError('defaultCwd')"
        />
        <small v-if="fieldErrors.defaultCwd" class="ht-field-error" role="alert">
          {{ fieldErrors.defaultCwd }}
        </small>
      </label>

      <label class="field">
        <span class="ht-field-label">默认登录 Shell（可选）</span>
        <input
          v-model="draft.defaultShell"
          type="text"
          class="ht-mono"
          maxlength="128"
          autocomplete="off"
          placeholder="留空使用远端账户默认 Shell，或填 /bin/bash"
          :disabled="busy"
          data-testid="remote-host-shell-input"
          @input="clearFieldError('defaultShell')"
        />
        <small v-if="fieldErrors.defaultShell" class="ht-field-error" role="alert">
          {{ fieldErrors.defaultShell }}
        </small>
      </label>

      <label class="field">
        <span class="ht-field-label">附加资产标签（可选）</span>
        <input
          v-model="draft.extraTagsText"
          type="text"
          maxlength="160"
          autocomplete="off"
          placeholder="多个标签用逗号分隔，例如：k8s, postgresql"
          :disabled="busy"
        />
      </label>

      <label class="field desktop-form-field-full">
        <span class="ht-field-label">备注说明（可选）</span>
        <input
          v-model="draft.description"
          type="text"
          maxlength="500"
          autocomplete="off"
          placeholder="记录主机角色、维护窗口或所属业务系统说明"
          :disabled="busy"
          data-testid="remote-host-description-input"
          @input="clearFieldError('description')"
        />
        <small v-if="fieldErrors.description" class="ht-field-error" role="alert">
          {{ fieldErrors.description }}
        </small>
      </label>

      <div class="ht-alert-banner info desktop-form-field-full">
        <KeyRound :size="16" />
        <span>{{ labels.hint }}</span>
      </div>
    </div>
  </FormModal>
</template>
