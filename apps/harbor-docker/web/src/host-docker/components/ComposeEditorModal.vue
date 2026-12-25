<script setup lang="ts">
import { t } from "../i18n";
import type {
  DesktopHostDockerSaveStackInput,
  DesktopHostDockerStackDetail,
} from "@harbor/desktop-sdk";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { AlertTriangle, FileCode2, RefreshCw } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import { DEFAULT_COMPOSE_TEMPLATE } from "../definitions/constants";
import {
  detectStackOptimisticConflict,
  errorMessage,
  formatDateTime,
  validateStackNameInput,
  type StackVersionSnapshot,
} from "../helpers";

const props = defineProps<{
  open: boolean;
  mode: "create" | "edit";
  initialDetail?: DesktopHostDockerStackDetail;
  loading: boolean;
  saving: boolean;
  canManage: boolean;
  fetchLatestDetail: (name: string) => Promise<DesktopHostDockerStackDetail>;
}>();

const emit = defineEmits<{
  cancel: [];
  save: [payload: { name: string; input: DesktopHostDockerSaveStackInput; deployUp: boolean }];
}>();

const editorTab = ref<"compose" | "env">("compose");
const stackName = ref("");
const composeContent = ref(DEFAULT_COMPOSE_TEMPLATE);
const envContent = ref("");
const deployAfterSave = ref(false);
const validationError = ref<string | null>(null);

// Optimistic concurrency snapshot & conflict state
const baselineSnapshot = ref<StackVersionSnapshot | null>(null);
const conflictRemote = ref<DesktopHostDockerStackDetail | null>(null);
const checkingVersion = ref(false);

function captureInitialState(): void {
  editorTab.value = "compose";
  validationError.value = null;
  conflictRemote.value = null;
  deployAfterSave.value = props.mode === "create" && !props.initialDetail;

  if (props.mode === "edit" && props.initialDetail) {
    stackName.value = props.initialDetail.name;
    composeContent.value = props.initialDetail.content;
    envContent.value = props.initialDetail.envContent ?? "";
    baselineSnapshot.value = {
      updatedAt: props.initialDetail.updatedAt,
      content: props.initialDetail.content,
      envContent: props.initialDetail.envContent,
    };
  } else {
    stackName.value = props.initialDetail?.name ?? "";
    composeContent.value = props.initialDetail?.content ?? DEFAULT_COMPOSE_TEMPLATE;
    envContent.value = "";
    baselineSnapshot.value = null;
  }
}

watch(
  () => [props.open, props.mode, props.initialDetail] as const,
  ([open]) => {
    if (open) {
      captureInitialState();
    }
  },
  { immediate: true },
);

const lineCount = computed(() => {
  const active = editorTab.value === "compose" ? composeContent.value : envContent.value;
  if (!active) return 0;
  return active.split("\n").length;
});

const modalTitle = computed(() => {
  if (props.mode === "create") return t("新建 Docker Compose 项目栈");
  const prefix = props.canManage ? t("编辑 Compose 编排栈") : t("查看 Compose 编排栈");
  return stackName.value ? `${prefix} — ${stackName.value}` : prefix;
});

function handleReset(): void {
  captureInitialState();
}

function adoptConflictRemote(): void {
  const latest = conflictRemote.value;
  if (!latest) return;
  composeContent.value = latest.content;
  envContent.value = latest.envContent ?? "";
  baselineSnapshot.value = {
    updatedAt: latest.updatedAt,
    content: latest.content,
    envContent: latest.envContent,
  };
  conflictRemote.value = null;
  validationError.value = null;
}

function emitSaveNow(): void {
  const trimmedName = stackName.value.trim();
  emit("save", {
    name: trimmedName,
    input: {
      content: composeContent.value,
      envContent: envContent.value.trim() ? envContent.value : null,
    },
    deployUp: deployAfterSave.value,
  });
}

async function handleSubmit(): Promise<void> {
  if (!props.canManage) {
    emit("cancel");
    return;
  }
  validationError.value = null;

  const nameErr = validateStackNameInput(stackName.value);
  if (nameErr) {
    validationError.value = nameErr;
    return;
  }
  if (!composeContent.value.trim()) {
    validationError.value = t("compose.yaml 编排内容不能为空");
    editorTab.value = "compose";
    return;
  }

  // Optimistic version check before saving an existing stack
  if (props.mode === "edit" && baselineSnapshot.value && !conflictRemote.value) {
    checkingVersion.value = true;
    try {
      const latest = await props.fetchLatestDetail(stackName.value.trim());
      const hasConflict = detectStackOptimisticConflict(baselineSnapshot.value, {
        updatedAt: latest.updatedAt,
        content: latest.content,
        envContent: latest.envContent,
      });
      if (hasConflict) {
        conflictRemote.value = latest;
        return;
      }
    } catch (error) {
      validationError.value = errorMessage(error, t("校验远程 Compose 编排版本失败"));
      return;
    } finally {
      checkingVersion.value = false;
    }
  }

  conflictRemote.value = null;
  emitSaveNow();
}
</script>

<template>
  <FormModal
    :open="open"
    :title="modalTitle"
    :busy="saving || checkingVersion"
    :confirm-disabled="loading"
    :maximizable="true"
    :show-reset="canManage && !loading"
    :confirm-text="
      !canManage
        ? t('关闭')
        : conflictRemote
          ? t('确认覆盖保存')
          : deployAfterSave
            ? t('保存并部署 (up -d)')
            : t('保存编排')
    "
    :busy-text="t('正在校验并保存…')"
    class="hd-large-modal"
    @cancel="emit('cancel')"
    @reset="handleReset"
    @confirm="handleSubmit"
  >
    <template v-if="mode === 'edit' && initialDetail?.updatedAt" #title-extra>
      <span class="hd-mini-tag hd-num">
        {{ t("基线版本:") }}
        {{ formatDateTime(baselineSnapshot?.updatedAt ?? initialDetail.updatedAt) }}
      </span>
    </template>

    <div v-if="loading" class="hd-empty-state">{{ t("正在读取受控 Compose 编排文件…") }}</div>

    <div v-else class="hd-editor-shell">
      <div v-if="validationError" class="hd-alert danger" role="alert">
        <AlertTriangle :size="16" />
        <span>{{ validationError }}</span>
      </div>

      <div v-if="conflictRemote" class="hd-alert warning" role="alert">
        <AlertTriangle :size="16" />
        <div style="flex: 1; display: flex; flex-direction: column; gap: 6px">
          <span>
            <strong>{{ t("检测到并发版本变更：") }}</strong
            >{{ t("磁盘上的") }}
            <code class="hd-inline-code">{{ conflictRemote.composeFile }}</code>
            {{ t("已在") }}
            {{ formatDateTime(conflictRemote.updatedAt) }}
            {{ t("被其他会话更新。您可以加载最新内容后再编辑，或点击底部「确认覆盖保存」。") }}
          </span>
          <div>
            <button type="button" class="button" @click="adoptConflictRemote">
              <RefreshCw :size="14" />
              {{ t("加载最新远程内容") }}
            </button>
          </div>
        </div>
      </div>

      <div v-if="mode === 'create'" class="field">
        <label for="hd-compose-stack-name">{{ t("项目栈名称 (Stack Name)") }}</label>
        <input
          id="hd-compose-stack-name"
          v-model="stackName"
          type="text"
          name="stackName"
          maxlength="64"
          :placeholder="t('例如: monitoring-stack 或 redis_cache')"
          autocomplete="off"
        />
        <span class="hd-field-hint">
          {{ t("将在宿主机受控 Compose 根目录下创建独立子目录并原子写入") }}
          <code class="hd-inline-code">compose.yaml</code>。
        </span>
      </div>

      <div class="hd-editor-toolbar">
        <div class="hd-pills" role="tablist" :aria-label="t('编排文件切换')">
          <button
            type="button"
            role="tab"
            class="hd-pill hd-mono"
            :class="{ active: editorTab === 'compose' }"
            :aria-selected="editorTab === 'compose'"
            @click="editorTab = 'compose'"
          >
            <FileCode2 :size="14" />
            {{ initialDetail?.composeFile || "compose.yaml" }}
          </button>
          <button
            type="button"
            role="tab"
            class="hd-pill hd-mono"
            :class="{ active: editorTab === 'env' }"
            :aria-selected="editorTab === 'env'"
            @click="editorTab = 'env'"
          >
            {{ t(".env 环境变量") }}
          </button>
        </div>

        <span v-if="initialDetail?.directory" class="hd-muted hd-mono hd-truncate">
          {{ initialDetail.directory }}
        </span>

        <span class="hd-muted hd-num" style="margin-left: auto">{{ lineCount }} {{ t("行") }}</span>
      </div>

      <textarea
        v-if="editorTab === 'compose'"
        v-model="composeContent"
        class="hd-code-textarea"
        name="composeContent"
        spellcheck="false"
        :readonly="!canManage"
        :aria-label="t('compose.yaml 编排内容')"
        placeholder="services:&#10;  web:&#10;    image: nginx:stable-alpine"
      />
      <textarea
        v-else
        v-model="envContent"
        class="hd-code-textarea"
        name="envContent"
        spellcheck="false"
        :readonly="!canManage"
        :aria-label="t('.env 环境变量内容')"
        :placeholder="t('# 可选环境变量键值对，每行一个 KEY=VALUE\nTZ=Asia/Shanghai')"
      />

      <label v-if="canManage" class="square-switch-row">
        <input v-model="deployAfterSave" type="checkbox" class="square-switch-input" />
        <strong>{{ t("保存后立即启动流式部署作业 (docker compose up -d)") }}</strong>
      </label>
    </div>
  </FormModal>
</template>
