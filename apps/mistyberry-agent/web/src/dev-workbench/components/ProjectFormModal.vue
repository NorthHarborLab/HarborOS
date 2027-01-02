<script setup lang="ts">
import { tAgent } from "../agentLocale";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { KeyRound } from "lucide-vue-next";
import { routeName, selectRoute, type EngineRoute } from "../helpers/engineRoutes";
import { computed } from "vue";
import {
  EFFORT_OPTIONS,
  ENGINE_OPTIONS,
  GIT_AUTH_MODE_OPTIONS,
  MODE_OPTIONS,
} from "../definitions/constants";
import type {
  DesktopDevEffortLevel,
  DesktopDevGitAuthMode,
  DesktopDevProject,
  DesktopDevSessionMode,
  DesktopDevSshKeyItem,
  ProjectFormDraft,
  ProjectFormErrors,
} from "../definitions/types";

const props = defineProps<{
  open: boolean;
  busy: boolean;
  editing: DesktopDevProject | null;
  hasSecondaryWorktrees: boolean;
  draft: ProjectFormDraft;
  errors: ProjectFormErrors;
  modelSuggestions: string[];
  secretReferences: string[];
  sshKeys: DesktopDevSshKeyItem[];
}>();

const emit = defineEmits<{
  "update:draft": [value: ProjectFormDraft];
  "open-ssh-center": [];
  reset: [];
  cancel: [];
  submit: [];
}>();

const selectedGitAuthOption = computed(
  () =>
    GIT_AUTH_MODE_OPTIONS.find((item) => item.value === props.draft.gitAuthMode) ??
    GIT_AUTH_MODE_OPTIONS[0],
);

const isSecretGitAuth = computed(
  () =>
    props.draft.gitAuthMode === "secret-ssh-key" ||
    props.draft.gitAuthMode === "secret-https-token",
);

const sshKeySelectOptions = computed(() => {
  const usable = props.sshKeys.filter((item) => item.hasPrivateKey);
  const keys = usable.length > 0 ? usable : props.sshKeys;
  const current = props.draft.gitSshKeyName.trim();
  const hasCurrent = keys.some((item) => item.name === current);
  return {
    items: keys,
    missingCurrent: current && !hasCurrent ? current : null,
  };
});

const gitSecretSelectOptions = computed(() => {
  const refs = props.secretReferences;
  const current = props.draft.gitSecretReference.trim();
  const hasCurrent = refs.includes(current);
  return {
    items: refs,
    missingCurrent: current && !hasCurrent ? current : null,
  };
});

function setEngine(event: Event) {
  const next = selectRoute((event.target as HTMLSelectElement).value as EngineRoute);
  emit("update:draft", {
    ...props.draft,
    defaultEngine: next.engine,
    defaultApiMode: next.apiMode,
    defaultModel: "",
    defaultMode: next.mode,
    defaultEffort: next.effort,
  });
}

function updateField<K extends keyof ProjectFormDraft>(key: K, value: ProjectFormDraft[K]): void {
  emit("update:draft", {
    ...props.draft,
    [key]: value,
  });
}

function onGitAuthModeChange(event: Event): void {
  const nextMode = (event.target as HTMLSelectElement).value as DesktopDevGitAuthMode;
  let nextSshKey = props.draft.gitSshKeyName;
  if (nextMode === "local-ssh-key" && !nextSshKey) {
    const firstKey =
      props.sshKeys.find((item) => item.hasPrivateKey)?.name ?? props.sshKeys[0]?.name ?? "";
    nextSshKey = firstKey;
  }
  let nextGitSecret = props.draft.gitSecretReference;
  if (
    (nextMode === "secret-ssh-key" || nextMode === "secret-https-token") &&
    !nextGitSecret &&
    props.secretReferences.length > 0
  ) {
    nextGitSecret = props.secretReferences[0] ?? "";
  }
  emit("update:draft", {
    ...props.draft,
    gitAuthMode: nextMode,
    gitSshKeyName: nextSshKey,
    gitSecretReference: nextGitSecret,
  });
}
</script>

<template>
  <FormModal
    class="dw-project-modal"
    :open="open"
    :title="editing ? `编辑研发项目 · ${editing.name}` : '绑定宿主机 Git 研发项目'"
    :busy="busy"
    :confirm-text="editing ? '保存修改' : '绑定项目'"
    busy-text="保存中…"
    @cancel="emit('cancel')"
    @reset="emit('reset')"
    @confirm="emit('submit')"
  >
    <div class="desktop-form-grid">
      <label class="dw-field">
        <span class="dw-field-label">项目名称 <em>*</em></span>
        <input
          type="text"
          maxlength="120"
          :disabled="busy"
          :value="draft.name"
          :aria-invalid="Boolean(errors.name)"
          placeholder="例如：MistyBerry 核心服务端"
          data-testid="project-name-input"
          @input="updateField('name', ($event.target as HTMLInputElement).value)"
        />
      </label>

      <label class="dw-field">
        <span class="dw-field-label">默认引擎 <em>*</em></span>
        <select
          :disabled="busy"
          :value="draft.defaultEngine === 'custom' ? draft.defaultApiMode : draft.defaultEngine"
          data-testid="project-engine-select"
          @change="setEngine"
        >
          <option value="assistant">{{ routeName("assistant") }}</option>
          <option value="direct">{{ routeName("direct") }}</option>
          <option v-for="eng in ENGINE_OPTIONS" :key="eng.value" :value="eng.value">
            {{ eng.label }}
          </option>
        </select>
      </label>

      <label class="dw-field desktop-form-field-full">
        <span class="dw-field-label">宿主机 Git 仓库绝对路径 <em>*</em></span>
        <input
          type="text"
          maxlength="1024"
          class="dw-mono"
          :disabled="busy || Boolean(editing)"
          :value="draft.rootPath"
          :aria-invalid="Boolean(errors.rootPath)"
          placeholder="/srv/repos/my-service"
          data-testid="project-rootpath-input"
          @input="updateField('rootPath', ($event.target as HTMLInputElement).value)"
        />
        <small v-if="editing" class="dw-field-hint">
          项目路径由系统共享工作区管理。要使用其他目录，请新建项目。
        </small>
        <small v-else class="dw-field-hint">
          请输入宿主机已存在的 Git 仓库绝对路径，系统将自动登记主工作区并校验目录隔离边界。
        </small>
      </label>

      <label class="dw-field">
        <span class="dw-field-label">默认模型（可选）</span>
        <input
          type="text"
          maxlength="128"
          list="dw-project-model-list"
          class="dw-mono"
          :disabled="busy"
          :value="draft.defaultModel"
          :aria-invalid="Boolean(errors.defaultModel)"
          placeholder="留空则使用 CLI 默认配置模型"
          data-testid="project-model-input"
          @input="updateField('defaultModel', ($event.target as HTMLInputElement).value)"
        />
        <datalist id="dw-project-model-list">
          <option v-for="m in modelSuggestions" :key="m" :value="m" />
        </datalist>
      </label>

      <label v-if="draft.defaultEngine !== 'custom'" class="dw-field">
        <span class="dw-field-label">默认推理强度</span>
        <select
          :disabled="busy"
          :value="draft.defaultEffort"
          data-testid="project-effort-select"
          @change="
            updateField(
              'defaultEffort',
              ($event.target as HTMLSelectElement).value as DesktopDevEffortLevel,
            )
          "
        >
          <option v-for="ef in EFFORT_OPTIONS" :key="ef.value" :value="ef.value">
            {{ ef.label }}
          </option>
        </select>
      </label>

      <label v-if="draft.defaultEngine !== 'custom'" class="dw-field">
        <span class="dw-field-label">默认执行模式</span>
        <select
          :disabled="busy"
          :value="draft.defaultMode"
          data-testid="project-mode-select"
          @change="
            updateField(
              'defaultMode',
              ($event.target as HTMLSelectElement).value as DesktopDevSessionMode,
            )
          "
        >
          <option
            v-if="
              draft.defaultEngine === 'deepseek-harness' ||
              draft.defaultEngine === 'opencode' ||
              draft.defaultEngine === 'cursor'
            "
            value="default"
          >
            {{ tAgent("原生模式（允许写入）", "Native mode (write access)") }}
          </option>
          <option
            v-for="md in MODE_OPTIONS.filter((item) =>
              draft.defaultEngine === 'deepseek-harness'
                ? false
                : ['opencode', 'cursor'].includes(draft.defaultEngine)
                  ? item.value === 'plan'
                  : true,
            )"
            :key="md.value"
            :value="md.value"
          >
            {{ md.label }}
          </option>
        </select>
      </label>

      <label class="dw-field">
        <span class="dw-field-label">API Key 密钥库引用（可选）</span>
        <input
          type="text"
          maxlength="512"
          list="dw-secret-references-list"
          class="dw-mono"
          :disabled="busy"
          :value="draft.apiKeySecretReference"
          :aria-invalid="Boolean(errors.apiKeySecretReference)"
          placeholder="不绑定（复用宿主机 CLI 本地登录凭据）"
          data-testid="project-secret-input"
          @input="updateField('apiKeySecretReference', ($event.target as HTMLInputElement).value)"
        />
        <datalist id="dw-secret-references-list">
          <option v-for="refItem in secretReferences" :key="refItem" :value="refItem" />
        </datalist>
      </label>

      <label class="dw-field">
        <span class="dw-field-label">Git 远程认证模式</span>
        <select
          :disabled="busy"
          :value="draft.gitAuthMode"
          data-testid="project-git-auth-mode-select"
          @change="onGitAuthModeChange"
        >
          <option v-for="opt in GIT_AUTH_MODE_OPTIONS" :key="opt.value" :value="opt.value">
            {{ opt.label }}
          </option>
        </select>
        <small v-if="selectedGitAuthOption" class="dw-field-hint">
          {{ selectedGitAuthOption.hint }}
        </small>
      </label>

      <!-- 本机 ~/.ssh 指定密钥下拉选择 + 快捷入口打开 SSH 密钥中心 -->
      <div v-if="draft.gitAuthMode === 'local-ssh-key'" class="dw-field">
        <div class="dw-field-label-row">
          <label class="dw-field-label" for="dw-project-ssh-key-select">
            本机 ~/.ssh 密钥 <em>*</em>
          </label>
          <button
            type="button"
            class="dw-text-link dw-inline-action-link"
            :disabled="busy"
            data-testid="project-open-ssh-center-btn"
            @click="emit('open-ssh-center')"
          >
            <KeyRound :size="12" />
            <span>SSH 密钥中心 / 生成新密钥</span>
          </button>
        </div>
        <select
          id="dw-project-ssh-key-select"
          class="dw-mono"
          :disabled="busy"
          :value="draft.gitSshKeyName"
          :aria-invalid="Boolean(errors.gitSshKeyName)"
          data-testid="project-ssh-key-select"
          @change="updateField('gitSshKeyName', ($event.target as HTMLSelectElement).value)"
        >
          <option value="">请选择本机 SSH 密钥…</option>
          <option
            v-if="sshKeySelectOptions.missingCurrent"
            :value="sshKeySelectOptions.missingCurrent"
          >
            {{ sshKeySelectOptions.missingCurrent }} (已配置)
          </option>
          <option v-for="key in sshKeySelectOptions.items" :key="key.name" :value="key.name">
            {{ key.name }} ({{ key.algorithm }})
          </option>
        </select>
        <small v-if="sshKeySelectOptions.items.length === 0" class="dw-field-hint">
          本机 ~/.ssh 尚未发现可用密钥，请点击右上角「SSH 密钥中心」在线生成 ed25519 密钥对。
        </small>
      </div>

      <!-- 密钥库凭据引用下拉选择 -->
      <label v-else-if="isSecretGitAuth" class="dw-field">
        <span class="dw-field-label">
          {{
            draft.gitAuthMode === "secret-ssh-key"
              ? "Git SSH 私钥密钥库引用"
              : "Git HTTPS Token 密钥库引用"
          }}
          <em>*</em>
        </span>
        <select
          class="dw-mono"
          :disabled="busy"
          :value="draft.gitSecretReference"
          :aria-invalid="Boolean(errors.gitSecretReference)"
          data-testid="project-git-secret-select"
          @change="updateField('gitSecretReference', ($event.target as HTMLSelectElement).value)"
        >
          <option value="">请选择密钥库记录…</option>
          <option
            v-if="gitSecretSelectOptions.missingCurrent"
            :value="gitSecretSelectOptions.missingCurrent"
          >
            {{ gitSecretSelectOptions.missingCurrent }}
          </option>
          <option v-for="refItem in gitSecretSelectOptions.items" :key="refItem" :value="refItem">
            {{ refItem }}
          </option>
        </select>
        <small v-if="secretReferences.length === 0" class="dw-field-hint">
          当前密钥库暂无可用凭据记录，请先在「密钥管理」模块创建对应秘密。
        </small>
      </label>
    </div>
  </FormModal>
</template>
