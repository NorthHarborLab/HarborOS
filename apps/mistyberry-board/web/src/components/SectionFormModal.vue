<script setup lang="ts">
import { AppIcon, FormModal } from "@mistyberry/desktop-sdk";
import { reactive, watch } from "vue";
import {
  MAX_SECTION_WIDTH,
  MIN_SECTION_HEIGHT,
  MIN_SECTION_WIDTH,
  clampSectionHeight,
  clampSectionWidth,
} from "../boardDomain";
import { getSectionColorLabel, t } from "../i18n";
import type {
  BoardSection,
  CreateSectionInput,
  SectionColor,
  TaskStatus,
  UpdateSectionInput,
} from "../types";

const props = defineProps<{
  open: boolean;
  busy?: boolean;
  section: BoardSection | null;
  canDelete?: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  create: [input: CreateSectionInput];
  update: [sectionId: string, input: UpdateSectionInput];
  delete: [section: BoardSection];
  invalid: [message: string];
}>();

const COLOR_OPTIONS: readonly SectionColor[] = [
  "neutral",
  "accent",
  "warning",
  "success",
  "danger",
  "info",
];

const draft = reactive<{
  name: string;
  boundStatusValue: "unbound" | TaskStatus;
  color: SectionColor;
  width: number;
  height: number;
}>({
  name: "",
  boundStatusValue: "unbound",
  color: "neutral",
  width: 312,
  height: 580,
});

function populate() {
  if (props.section) {
    draft.name = props.section.name;
    draft.boundStatusValue = props.section.boundStatus ?? "unbound";
    draft.color = props.section.color;
    draft.width = props.section.width;
    draft.height = props.section.height;
  } else {
    draft.name = "";
    draft.boundStatusValue = "unbound";
    draft.color = "accent";
    draft.width = 312;
    draft.height = 580;
  }
}

watch(
  () => [props.open, props.section] as const,
  ([open]) => {
    if (open) populate();
  },
  { immediate: true },
);

function handleSubmit() {
  const name = draft.name.trim();
  if (!name) {
    emit("invalid", t("errSectionNameRequired"));
    return;
  }
  const boundStatus: TaskStatus | null =
    draft.boundStatusValue === "unbound" ? null : draft.boundStatusValue;
  const width = clampSectionWidth(Number(draft.width) || 312);
  const height = Math.min(2400, clampSectionHeight(Number(draft.height) || 580));

  if (!props.section) {
    emit("create", {
      name,
      boundStatus,
      color: draft.color,
      width,
      height,
    });
    return;
  }

  emit("update", props.section.sectionId, {
    name,
    boundStatus,
    updateBoundStatus: true,
    color: draft.color,
    width,
    height,
  });
}
</script>

<template>
  <FormModal
    :open="open"
    :title="section ? t('sectionModalEditTitle') : t('sectionModalCreateTitle')"
    :busy="busy"
    :busy-text="t('workingBusy')"
    :confirm-text="section ? t('saveAction') : t('createAction')"
    :maximizable="false"
    @cancel="emit('cancel')"
    @reset="populate"
    @confirm="handleSubmit"
  >
    <div class="board-form-grid">
      <label class="field board-form-span-all">
        <span class="field-label">{{ t("fieldSectionName") }}</span>
        <input
          v-model="draft.name"
          type="text"
          maxlength="60"
          data-modal-title-field
          :placeholder="t('fieldSectionNamePlaceholder')"
        />
      </label>

      <label class="field">
        <span class="field-label">{{ t("fieldSectionBoundStatus") }}</span>
        <select v-model="draft.boundStatusValue">
          <option value="unbound">{{ t("statusUnbound") }}</option>
          <option value="todo">{{ t("statusTodo") }}</option>
          <option value="in_progress">{{ t("statusInProgress") }}</option>
          <option value="blocked">{{ t("statusBlocked") }}</option>
          <option value="done">{{ t("statusDone") }}</option>
          <option value="cancelled">{{ t("statusCancelled") }}</option>
        </select>
      </label>

      <label class="field">
        <span class="field-label">{{ t("fieldSectionColor") }}</span>
        <select v-model="draft.color">
          <option v-for="c in COLOR_OPTIONS" :key="c" :value="c">
            {{ getSectionColorLabel(c) }}
          </option>
        </select>
      </label>

      <p class="field-hint board-form-span-all">{{ t("sectionBoundStatusHelp") }}</p>

      <label class="field">
        <span class="field-label">{{ t("fieldSectionWidth") }}</span>
        <input
          v-model.number="draft.width"
          type="number"
          :min="MIN_SECTION_WIDTH"
          :max="MAX_SECTION_WIDTH"
          step="8"
        />
      </label>

      <label class="field">
        <span class="field-label">{{ t("fieldSectionHeight") }}</span>
        <input
          v-model.number="draft.height"
          type="number"
          :min="MIN_SECTION_HEIGHT"
          max="2400"
          step="8"
        />
      </label>
    </div>

    <template v-if="section" #footer-actions>
      <button
        type="button"
        class="button danger-soft"
        data-testid="delete-section-btn"
        :disabled="busy || canDelete === false"
        :title="canDelete === false ? t('cannotDeleteLastSectionHint') : undefined"
        @click="emit('delete', section)"
      >
        <AppIcon name="lucide:trash-2" :size="14" />
        <span>{{ t("deleteAction") }}</span>
      </button>
    </template>
  </FormModal>
</template>
