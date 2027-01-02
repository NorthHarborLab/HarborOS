<script setup lang="ts">
import { AppIcon, FormModal, SquareSwitch } from "@mistyberry/desktop-sdk";
import { reactive, watch } from "vue";
import { isValidOptionalHttpUrl, parseTagsCsv } from "../boardDomain";
import { t } from "../i18n";
import type { BoardWorkspace, CreateWorkspaceInput, UpdateWorkspaceInput } from "../types";

const props = defineProps<{
  open: boolean;
  busy?: boolean;
  workspace: BoardWorkspace | null;
  canDelete?: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  create: [input: CreateWorkspaceInput];
  update: [workspaceId: string, input: UpdateWorkspaceInput];
  delete: [workspace: BoardWorkspace];
  invalid: [message: string];
}>();

const draft = reactive({
  name: "",
  description: "",
  tagsText: "",
  linkedPath: "",
  linkedUrl: "",
  createDefaultSwimlanes: true,
  archived: false,
});

function populate() {
  if (props.workspace) {
    draft.name = props.workspace.name;
    draft.description = props.workspace.description;
    draft.tagsText = props.workspace.tags.join(", ");
    draft.linkedPath = props.workspace.linkedPath ?? "";
    draft.linkedUrl = props.workspace.linkedUrl ?? "";
    draft.createDefaultSwimlanes = true;
    draft.archived = props.workspace.status === "archived";
  } else {
    draft.name = "";
    draft.description = "";
    draft.tagsText = "";
    draft.linkedPath = "";
    draft.linkedUrl = "";
    draft.createDefaultSwimlanes = true;
    draft.archived = false;
  }
}

watch(
  () => [props.open, props.workspace] as const,
  ([open]) => {
    if (open) populate();
  },
  { immediate: true },
);

function handleSubmit() {
  const name = draft.name.trim();
  if (!name) {
    emit("invalid", t("errWorkspaceNameRequired"));
    return;
  }
  if (!isValidOptionalHttpUrl(draft.linkedUrl)) {
    emit("invalid", t("errInvalidLinkedUrl"));
    return;
  }
  const tags = parseTagsCsv(draft.tagsText);
  const linkedPath = draft.linkedPath.trim() || null;
  const linkedUrl = draft.linkedUrl.trim() || null;

  if (!props.workspace) {
    emit("create", {
      name,
      description: draft.description.trim(),
      tags,
      linkedPath,
      linkedUrl,
      createDefaultSwimlanes: draft.createDefaultSwimlanes,
    });
    return;
  }

  emit("update", props.workspace.workspaceId, {
    expectedRevision: props.workspace.revision,
    name,
    description: draft.description.trim(),
    status: draft.archived ? "archived" : "active",
    tags,
    linkedPath,
    linkedUrl,
    updateLinkedContext: true,
  });
}
</script>

<template>
  <FormModal
    :open="open"
    :title="workspace ? t('workspaceModalEditTitle') : t('workspaceModalCreateTitle')"
    :busy="busy"
    :busy-text="t('workingBusy')"
    :confirm-text="workspace ? t('saveAction') : t('createAction')"
    :maximizable="false"
    @cancel="emit('cancel')"
    @reset="populate"
    @confirm="handleSubmit"
  >
    <div class="board-form-grid">
      <label class="field board-form-span-all">
        <span class="field-label">{{ t("fieldWorkspaceName") }}</span>
        <input
          v-model="draft.name"
          type="text"
          maxlength="80"
          data-modal-title-field
          :placeholder="t('fieldWorkspaceNamePlaceholder')"
        />
      </label>

      <label class="field board-form-span-all">
        <span class="field-label">{{ t("fieldWorkspaceDescription") }}</span>
        <textarea
          v-model="draft.description"
          rows="3"
          maxlength="1000"
          :placeholder="t('fieldWorkspaceDescriptionPlaceholder')"
        />
        <p class="field-hint">{{ t("workspaceSemanticHint") }}</p>
      </label>

      <label class="field board-form-span-all">
        <span class="field-label">{{ t("fieldWorkspaceTags") }}</span>
        <input
          v-model="draft.tagsText"
          type="text"
          maxlength="240"
          :placeholder="t('fieldWorkspaceTagsPlaceholder')"
        />
      </label>

      <label class="field">
        <span class="field-label">{{ t("fieldLinkedPath") }}</span>
        <input
          v-model="draft.linkedPath"
          type="text"
          class="mono"
          maxlength="512"
          :placeholder="t('fieldLinkedPathPlaceholder')"
        />
      </label>

      <label class="field">
        <span class="field-label">{{ t("fieldLinkedUrl") }}</span>
        <input
          v-model="draft.linkedUrl"
          type="url"
          maxlength="1024"
          :placeholder="t('fieldLinkedUrlPlaceholder')"
        />
      </label>

      <div v-if="!workspace" class="field board-form-span-all">
        <SquareSwitch
          v-model="draft.createDefaultSwimlanes"
          :label="t('fieldWorkspaceSeedLanes')"
        />
      </div>

      <div v-else-if="!workspace.isDefault" class="field board-form-span-all">
        <SquareSwitch v-model="draft.archived" :label="t('fieldWorkspaceArchived')" />
      </div>
    </div>

    <template v-if="workspace && canDelete && !workspace.isDefault" #footer-actions>
      <button
        type="button"
        class="button danger-soft"
        :disabled="busy"
        @click="emit('delete', workspace)"
      >
        <AppIcon name="lucide:trash-2" :size="14" />
        <span>{{ t("deleteAction") }}</span>
      </button>
    </template>
  </FormModal>
</template>
