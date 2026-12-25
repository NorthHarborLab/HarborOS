<script setup lang="ts">
import { t } from "../locale";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { reactive, ref, watch } from "vue";
import type { DesktopApiCollection } from "../definitions/types";

const props = defineProps<{
  open: boolean;
  collections: DesktopApiCollection[];
  initialName: string;
  initialCollectionId: string | null;
  initialSortOrder?: number;
  isSaveAs?: boolean;
  busy: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  submit: [
    payload: {
      mode: "existing" | "new-collection";
      collectionId: string;
      newCollectionName: string;
      requestName: string;
      sortOrder: number;
    },
  ];
}>();

interface SaveRequestDraft {
  mode: "existing" | "new-collection";
  collectionId: string;
  newCollectionName: string;
  requestName: string;
  sortOrder: number;
}

const form = reactive<SaveRequestDraft>({
  mode: "existing",
  collectionId: "",
  newCollectionName: "",
  requestName: "",
  sortOrder: 0,
});

const snapshot = ref<SaveRequestDraft>({ ...form });
const validationError = ref<string | null>(null);

function buildInitialDraft(): SaveRequestDraft {
  const hasCollections = props.collections.length > 0;
  const matchedCollection =
    (props.initialCollectionId &&
      props.collections.find((item) => item.id === props.initialCollectionId)?.id) ||
    props.collections[0]?.id ||
    "";
  return {
    mode: hasCollections ? "existing" : "new-collection",
    collectionId: matchedCollection,
    newCollectionName: hasCollections ? "" : t("默认接口集合"),
    requestName: props.initialName || t("未命名请求"),
    sortOrder: props.initialSortOrder ?? 0,
  };
}

function applyDraft(source: SaveRequestDraft): void {
  form.mode = source.mode;
  form.collectionId = source.collectionId;
  form.newCollectionName = source.newCollectionName;
  form.requestName = source.requestName;
  form.sortOrder = source.sortOrder;
  validationError.value = null;
}

watch(
  () => props.open,
  (isOpen) => {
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
  const cleanReqName = form.requestName.trim();
  if (!cleanReqName) {
    validationError.value = t("请求名称不能为空");
    return;
  }
  if (form.mode === "existing") {
    if (!form.collectionId) {
      validationError.value = t("请选择目标请求集合，或切换为同时新建集合");
      return;
    }
  } else if (!form.newCollectionName.trim()) {
    validationError.value = t("新建集合名称不能为空");
    return;
  }
  const sortOrder = Number.isFinite(form.sortOrder)
    ? Math.max(0, Math.min(1_000_000, Math.round(form.sortOrder)))
    : 0;
  validationError.value = null;
  emit("submit", {
    mode: form.mode,
    collectionId: form.collectionId,
    newCollectionName: form.newCollectionName.trim(),
    requestName: cleanReqName,
    sortOrder,
  });
}
</script>

<template>
  <FormModal
    :open="open"
    :title="isSaveAs ? t('另存请求至集合') : t('保存请求至集合')"
    :busy="busy"
    :maximizable="false"
    :confirm-text="t('保存请求')"
    @cancel="emit('cancel')"
    @reset="handleReset"
    @confirm="handleConfirm"
  >
    <div class="ac-modal-stack">
      <p v-if="validationError" class="ac-form-error" role="alert">{{ validationError }}</p>

      <label class="field">
        <span class="ac-field-label">{{ t("请求显示名称 *") }}</span>
        <input
          v-model="form.requestName"
          type="text"
          maxlength="128"
          :placeholder="t('例如：查询当前工作台就绪状态')"
          :disabled="busy"
        />
      </label>

      <div v-if="collections.length > 0" class="field">
        <span class="ac-field-label">{{ t("归属集合方式") }}</span>
        <div class="ac-seg-group">
          <button
            type="button"
            class="ac-seg-btn"
            :class="{ active: form.mode === 'existing' }"
            :disabled="busy"
            @click="form.mode = 'existing'"
          >
            {{ t("选择已有集合") }}
          </button>
          <button
            type="button"
            class="ac-seg-btn"
            :class="{ active: form.mode === 'new-collection' }"
            :disabled="busy"
            @click="form.mode = 'new-collection'"
          >
            {{ t("同时新建集合") }}
          </button>
        </div>
      </div>

      <label v-if="form.mode === 'existing' && collections.length > 0" class="field">
        <span class="ac-field-label">{{ t("目标集合 *") }}</span>
        <select v-model="form.collectionId" :disabled="busy">
          <option v-for="col in collections" :key="col.id" :value="col.id">
            {{ col.name }}（{{ col.requests.length }}{{ t("个请求）") }}
          </option>
        </select>
      </label>

      <label v-else class="field">
        <span class="ac-field-label">{{ t("新建集合名称 *") }}</span>
        <input
          v-model="form.newCollectionName"
          type="text"
          maxlength="128"
          :placeholder="t('例如：本地联调集合')"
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
    </div>
  </FormModal>
</template>
