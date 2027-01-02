<script setup lang="ts">
import {
  AppIcon,
  FormModal,
  type AppFeedbackController,
  type DesktopCreateHostBackupInput,
  type DesktopHostBackup,
} from "@mistyberry/desktop-sdk";
import { computed, ref, watch } from "vue";
import { t } from "../backupMessages";
import { initialDraft, prepareBackup } from "../definitions/fields";
import type { BackupDraft } from "../definitions/types";
import PathBrowserModal from "./PathBrowserModal.vue";

const props = defineProps<{
  open: boolean;
  busy: boolean;
  api: DesktopHostBackup;
  feedback: AppFeedbackController;
  databases: string[];
  maxSourceBytes: number;
}>();
const emit = defineEmits<{
  cancel: [];
  submit: [input: DesktopCreateHostBackupInput];
}>();

const draft = ref<BackupDraft>({ ...initialDraft, selectedDatabases: [] });
const browsing = ref(false);
const prepared = computed(() => prepareBackup(draft.value, props.databases.length));
const maxMiB = computed(() => Math.max(1, Math.round(props.maxSourceBytes / (1024 * 1024))));

watch(
  () => props.open,
  (open) => {
    if (!open) draft.value.password = "";
    if (open) {
      draft.value = { ...initialDraft, selectedDatabases: [] };
    }
  },
);

function reset() {
  draft.value = { ...initialDraft, selectedDatabases: [] };
}

async function submit() {
  if (props.busy) return;
  if (!prepared.value.input) {
    await props.feedback.tip.error(prepared.value.error);
    return;
  }
  emit("submit", prepared.value.input);
}

function onPathPicked(path: string) {
  const existing = draft.value.paths.trim();
  draft.value.paths = existing ? `${existing}\n${path}` : path;
  browsing.value = false;
}

function toggleDb(name: string, checked: boolean) {
  const next = new Set(draft.value.selectedDatabases);
  if (checked) next.add(name);
  else next.delete(name);
  draft.value.selectedDatabases = [...next];
}
</script>

<template>
  <FormModal
    :open="open"
    :title="t('createModalTitle')"
    :confirm-text="t('createModalConfirm')"
    :busy-text="t('createModalBusy')"
    :busy="busy"
    @reset="reset"
    @cancel="emit('cancel')"
    @confirm="submit"
  >
    <div class="form-grid-2">
      <label class="field">
        {{ t("fieldBackupName") }}
        <input
          v-model="draft.name"
          maxlength="128"
          :placeholder="t('fieldBackupNamePlaceholder')"
          :disabled="busy"
        />
      </label>
      <label class="field">
        {{ t("fieldSymlinkPolicy") }}
        <select v-model="draft.symlinkPolicy" :disabled="busy">
          <option value="skip">{{ t("symlinkSkip") }}</option>
          <option value="reject">{{ t("symlinkReject") }}</option>
        </select>
      </label>

      <div class="field span-2">
        <label class="database-option">
          <input v-model="draft.includeDatabases" type="checkbox" :disabled="busy" />
          {{ t("includeSqliteSnapshot", { count: databases.length }) }}
        </label>
        <div v-if="draft.includeDatabases && databases.length" class="checkbox-row">
          <label v-for="db in databases" :key="db" class="database-option">
            <input
              type="checkbox"
              :checked="draft.selectedDatabases.includes(db)"
              :disabled="busy"
              @change="toggleDb(db, ($event.target as HTMLInputElement).checked)"
            />
            <span class="mono">{{ db }}</span>
          </label>
        </div>
      </div>

      <div class="field">
        <div class="field-inline">
          <span>{{ t("customSourcePaths") }}</span>
          <button type="button" class="button" :disabled="busy" @click="browsing = true">
            <AppIcon name="lucide:folder-search" :size="14" />{{ t("browse") }}
          </button>
        </div>
        <textarea
          v-model="draft.paths"
          rows="4"
          placeholder="/srv/app/config&#10;/home/hope/notes"
          :disabled="busy"
        />
        <small>{{ t("customPathsHint", { workspace: t("workspace"), maxMiB }) }}</small>
      </div>

      <label class="field">
        {{ t("excludeRulesOptional") }}
        <textarea
          v-model="draft.excludes"
          rows="4"
          placeholder="*.log&#10;node_modules&#10;dist"
          :disabled="busy"
        />
        <small>{{ t("excludeRulesHint") }}</small>
      </label>

      <label class="field">
        {{ t("storageTarget") }}
        <select v-model="draft.destinationKind" :disabled="busy">
          <option value="local">{{ t("localControlledRepo") }}</option>
        </select>
      </label>

      <label class="field">
        {{ t("encryptionMethod") }}
        <select v-model="draft.encryptionMode" :disabled="busy">
          <option value="none">{{ t("hostKeyAesOption", { hostKey: t("hostKey") }) }}</option>
          <option value="password">{{ t("manualPasswordAesOption") }}</option>
        </select>
      </label>

      <label v-if="draft.encryptionMode === 'password'" class="field span-2">
        {{ t("manualPasswordLabel") }}
        <input
          v-model="draft.password"
          type="password"
          autocomplete="new-password"
          :placeholder="t('manualPasswordPlaceholder')"
          :disabled="busy"
        />
      </label>

      <label class="field span-2">
        {{ t("keepLatestManualLabel") }}
        <input
          v-model.number="draft.keep"
          type="number"
          min="1"
          max="2147483647"
          step="1"
          :placeholder="t('keepAllPlaceholder')"
          :disabled="busy"
        />
        <small v-if="draft.keep !== ''" class="warning">
          {{ t("keepLatestWarning") }}
        </small>
      </label>
    </div>
  </FormModal>

  <PathBrowserModal
    :open="browsing"
    :api="api"
    :feedback="feedback"
    :title="t('selectSourcePathTitle')"
    @cancel="browsing = false"
    @select="onPathPicked"
  />
</template>
