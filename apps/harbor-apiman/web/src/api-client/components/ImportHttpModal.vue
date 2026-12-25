<script setup lang="ts">
import { t } from "../locale";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { reactive, ref, watch } from "vue";
import type { DesktopApiImportHttpInput } from "../definitions/types";

const props = defineProps<{
  open: boolean;
  busy: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  submit: [input: DesktopApiImportHttpInput & { chooseFile?: boolean }];
}>();

interface ImportDraft {
  sourceMode: "paste" | "file";
  collectionName: string;
  content: string;
}

const sampleHttpScript = () =>
  [
    t("### 健康就绪探测"),
    "GET {{baseUrl}}/health/ready",
    "Accept: application/json",
    "",
    t("### 示例带密钥认证请求"),
    "POST {{baseUrl}}/api/demo",
    "Authorization: Bearer {{secret:secrets/dev/token}}",
    "Content-Type: application/json",
    "",
    '{"ping": true}',
  ].join("\n");

const form = reactive<ImportDraft>({
  sourceMode: "paste",
  collectionName: "",
  content: "",
});

const snapshot = ref<ImportDraft>({ ...form });
const validationError = ref<string | null>(null);

function applyDraft(source: ImportDraft): void {
  form.sourceMode = source.sourceMode;
  form.collectionName = source.collectionName;
  form.content = source.content;
  validationError.value = null;
}

watch(
  () => props.open,
  (isOpen) => {
    if (isOpen) {
      const initial: ImportDraft = {
        sourceMode: "paste",
        collectionName: "",
        content: "",
      };
      snapshot.value = { ...initial };
      applyDraft(initial);
    }
  },
  { immediate: true },
);

function fillExample(): void {
  form.sourceMode = "paste";
  form.content = sampleHttpScript();
  if (!form.collectionName.trim()) {
    form.collectionName = t("示例 .http 接口集合");
  }
}

function handleReset(): void {
  applyDraft(snapshot.value);
}

function handleConfirm(): void {
  const input: DesktopApiImportHttpInput = {};
  const cleanName = form.collectionName.trim();
  if (cleanName) {
    input.collectionName = cleanName;
  }

  if (form.sourceMode === "file") {
    emit("submit", { ...input, chooseFile: true });
    return;
  } else {
    if (!form.content.trim()) {
      validationError.value = t("请粘贴有效的 .http 脚本内容");
      return;
    }
    input.content = form.content;
  }

  validationError.value = null;
  emit("submit", input);
}
</script>

<template>
  <FormModal
    :open="open"
    :title="t('导入 .http 请求脚本集合')"
    :busy="busy"
    :confirm-text="t('执行导入')"
    @cancel="emit('cancel')"
    @reset="handleReset"
    @confirm="handleConfirm"
  >
    <div class="ac-modal-stack">
      <p v-if="validationError" class="ac-form-error" role="alert">{{ validationError }}</p>

      <div class="ac-kv-header">
        <div class="ac-seg-group">
          <button
            type="button"
            class="ac-seg-btn"
            :class="{ active: form.sourceMode === 'paste' }"
            :disabled="busy"
            @click="form.sourceMode = 'paste'"
          >
            {{ t("直接粘贴 .http 文本") }}
          </button>
          <button
            type="button"
            class="ac-seg-btn"
            :class="{ active: form.sourceMode === 'file' }"
            :disabled="busy"
            @click="form.sourceMode = 'file'"
          >
            {{ t("选择 .http / .rest 文件") }}
          </button>
        </div>

        <button
          v-if="form.sourceMode === 'paste'"
          type="button"
          class="table-row-action"
          :disabled="busy"
          @click="fillExample"
        >
          {{ t("填入标准示例") }}
        </button>
      </div>

      <label class="field">
        <span class="ac-field-label">{{ t("覆盖集合名称（可选）") }}</span>
        <input
          v-model="form.collectionName"
          type="text"
          maxlength="128"
          :placeholder="t('留空时自动取文件名或按当前时间命名')"
          :disabled="busy"
        />
      </label>

      <p v-if="form.sourceMode === 'file'" class="ac-field-help">
        {{ t("点击执行导入后，选择要授权的 .http 或 .rest 文件，最大 2 MiB。") }}
      </p>

      <label v-else class="field">
        <span class="ac-field-label">{{
          t(".http 脚本内容（支持 `### 标题` 分隔多条请求）*")
        }}</span>
        <textarea
          v-model="form.content"
          rows="10"
          class="ac-mono ac-code-textarea"
          :placeholder="t('### 查询列表\nGET {{baseUrl}}/api/items\nAccept: application/json')"
          :disabled="busy"
        />
      </label>
    </div>
  </FormModal>
</template>
