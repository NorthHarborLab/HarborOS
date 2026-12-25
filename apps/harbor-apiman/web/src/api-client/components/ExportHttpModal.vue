<script setup lang="ts">
import { t } from "../locale";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { Check, Copy } from "lucide-vue-next";
import { reactive, ref, watch } from "vue";
import type { DesktopApiCollection, DesktopApiExportHttpResult } from "../definitions/types";

const props = defineProps<{
  open: boolean;
  collections: DesktopApiCollection[];
  initialCollectionId: string | null;
  lastResult: DesktopApiExportHttpResult | null;
  busy: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  submit: [payload: { collectionId: string; writeToFile: boolean }];
  copy: [text: string];
}>();

interface ExportDraft {
  collectionId: string;
  writeToFile: boolean;
}

const form = reactive<ExportDraft>({
  collectionId: "",
  writeToFile: false,
});

const snapshot = ref<ExportDraft>({ ...form });
const validationError = ref<string | null>(null);
const copied = ref(false);

function buildInitialDraft(): ExportDraft {
  const matched =
    (props.initialCollectionId &&
      props.collections.find((item) => item.id === props.initialCollectionId)?.id) ||
    props.collections[0]?.id ||
    "";
  return {
    collectionId: matched,
    writeToFile: false,
  };
}

function applyDraft(source: ExportDraft): void {
  form.collectionId = source.collectionId;
  form.writeToFile = source.writeToFile;

  validationError.value = null;
  copied.value = false;
}

watch(
  () => [props.open, props.initialCollectionId] as const,
  ([isOpen]) => {
    if (isOpen) {
      const initial = buildInitialDraft();
      snapshot.value = { ...initial };
      applyDraft(initial);
    }
  },
  { immediate: true },
);

function handleReset(): void {
  applyDraft(snapshot.value);
}

function handleConfirm(): void {
  if (!form.collectionId) {
    validationError.value = t("请先选择要导出的请求集合");
    return;
  }

  validationError.value = null;
  emit("submit", {
    collectionId: form.collectionId,
    writeToFile: form.writeToFile,
  });
}

function handleCopyContent(): void {
  if (!props.lastResult?.content) return;
  emit("copy", props.lastResult.content);
  copied.value = true;
}
</script>

<template>
  <FormModal
    :open="open"
    :title="t('导出请求集合为 .http 脚本')"
    :busy="busy"
    :confirm-disabled="collections.length === 0"
    :confirm-text="form.writeToFile ? t('导出并保存') : t('生成 .http 文本')"
    @cancel="emit('cancel')"
    @reset="handleReset"
    @confirm="handleConfirm"
  >
    <div class="ac-modal-stack">
      <p v-if="collections.length === 0" class="ac-muted-note">
        {{ t("当前工作区暂无已保存的请求集合，请先保存请求或导入集合后再导出。") }}
      </p>

      <p v-if="validationError" class="ac-form-error" role="alert">{{ validationError }}</p>

      <label class="field">
        <span class="ac-field-label">{{ t("选择导出集合 *") }}</span>
        <select v-model="form.collectionId" :disabled="busy || collections.length === 0">
          <option v-for="col in collections" :key="col.id" :value="col.id">
            {{ col.name }}（{{ col.requests.length }}{{ t("个请求）") }}
          </option>
        </select>
      </label>

      <div class="field">
        <span class="ac-field-label">{{ t("另存为文件") }}</span>
        <label class="square-switch-row">
          <input
            v-model="form.writeToFile"
            type="checkbox"
            class="square-switch-input"
            :disabled="busy || collections.length === 0"
          />
          <strong>{{ form.writeToFile ? t("已开启") : t("已关闭") }}</strong>
        </label>
      </div>

      <p v-if="form.writeToFile" class="ac-field-help">
        {{ t("选择保存位置后，写入保留密钥引用的 .http 文件。") }}
      </p>

      <div v-if="lastResult" class="ac-export-preview">
        <div class="ac-kv-header">
          <strong class="ac-section-subtitle"
            >{{ t("导出的标准 .http 文本")
            }}<span v-if="lastResult.savedFilePath" class="ac-saved-path ac-mono"
              >{{ t("（已写入") }}{{ lastResult.savedFilePath }}）
            </span>
          </strong>
          <button type="button" class="button" @click="handleCopyContent">
            <Check v-if="copied" :size="14" />
            <Copy v-else :size="14" />
            <span>{{ copied ? t("已复制") : t("复制 .http") }}</span>
          </button>
        </div>
        <textarea :value="lastResult.content" rows="9" readonly class="ac-mono ac-code-textarea" />
      </div>
    </div>
  </FormModal>
</template>
