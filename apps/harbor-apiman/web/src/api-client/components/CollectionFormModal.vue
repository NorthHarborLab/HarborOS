<script setup lang="ts">
import { t } from "../locale";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { computed, reactive, ref, watch } from "vue";
import type { DesktopApiCollection } from "../definitions/types";

const props = defineProps<{
  open: boolean;
  editing: DesktopApiCollection | null;
  busy: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  submit: [
    payload: {
      id: string | null;
      version: number | null;
      name: string;
      description: string | null;
      sortOrder: number;
    },
  ];
}>();

interface CollectionDraft {
  name: string;
  sortOrder: number;
  description: string;
}

const form = reactive<CollectionDraft>({
  name: "",
  sortOrder: 0,
  description: "",
});

const snapshot = ref<CollectionDraft>({
  name: "",
  sortOrder: 0,
  description: "",
});

const validationError = ref<string | null>(null);

function captureFromEditing(target: DesktopApiCollection | null): CollectionDraft {
  if (!target) {
    return { name: "", sortOrder: 0, description: "" };
  }
  return {
    name: target.name,
    sortOrder: target.sortOrder,
    description: target.description ?? "",
  };
}

function applyDraft(source: CollectionDraft): void {
  form.name = source.name;
  form.sortOrder = source.sortOrder;
  form.description = source.description;
  validationError.value = null;
}

watch(
  () => [props.open, props.editing] as const,
  ([isOpen, target]) => {
    if (isOpen) {
      const initial = captureFromEditing(target);
      snapshot.value = { ...initial };
      applyDraft(initial);
    }
  },
  { immediate: true },
);

const modalTitle = computed(() => (props.editing ? t("编辑请求集合") : t("新建请求集合")));

function handleReset(): void {
  applyDraft(snapshot.value);
}

function handleConfirm(): void {
  const cleanName = form.name.trim();
  if (!cleanName) {
    validationError.value = t("集合名称不能为空");
    return;
  }
  if (cleanName.length > 128) {
    validationError.value = t("集合名称长度不能超过 128 个字符");
    return;
  }
  const sortNum = Number.isFinite(form.sortOrder)
    ? Math.max(0, Math.min(1_000_000, Math.round(form.sortOrder)))
    : 0;
  validationError.value = null;
  emit("submit", {
    id: props.editing?.id ?? null,
    version: props.editing?.version ?? null,
    name: cleanName,
    description: form.description.trim() || null,
    sortOrder: sortNum,
  });
}
</script>

<template>
  <FormModal
    :open="open"
    :title="modalTitle"
    :busy="busy"
    :maximizable="false"
    :confirm-text="editing ? t('保存修改') : t('创建集合')"
    @cancel="emit('cancel')"
    @reset="handleReset"
    @confirm="handleConfirm"
  >
    <div class="ac-modal-stack">
      <p v-if="validationError" class="ac-form-error" role="alert">{{ validationError }}</p>

      <label class="field">
        <span class="ac-field-label">{{ t("集合名称 *") }}</span>
        <input
          v-model="form.name"
          type="text"
          maxlength="128"
          :placeholder="t('例如：身份认证服务联调 / 本地网关回归')"
          :disabled="busy"
        />
      </label>

      <label class="field">
        <span class="ac-field-label">{{ t("排序序号") }}</span>
        <input
          v-model.number="form.sortOrder"
          type="number"
          min="0"
          max="1000000"
          class="ac-num"
          :disabled="busy"
        />
      </label>

      <label class="field">
        <span class="ac-field-label">{{ t("集合说明") }}</span>
        <textarea
          v-model="form.description"
          rows="3"
          maxlength="1024"
          :placeholder="t('可选：说明请求集合关联的微服务、鉴权要求或测试场景')"
          :disabled="busy"
        />
      </label>
    </div>
  </FormModal>
</template>
