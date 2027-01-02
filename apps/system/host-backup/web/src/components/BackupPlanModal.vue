<script setup lang="ts">
import {
  AppIcon,
  CronExpressionInput,
  FormModal,
  TimeZoneSelect,
  type AppFeedbackController,
  type DesktopHostBackup,
  type DesktopHostBackupPlan,
  type DesktopHostBackupTargets,
  type DesktopSaveHostBackupPlanInput,
} from "@mistyberry/desktop-sdk";
import { computed, ref, watch } from "vue";
import { t } from "../backupMessages";
import { initialPlanDraft, planToDraft, preparePlan } from "../definitions/fields";
import type { BackupPlanDraft } from "../definitions/types";
import PathBrowserModal from "./PathBrowserModal.vue";

const props = defineProps<{
  open: boolean;
  busy: boolean;
  api: DesktopHostBackup;
  feedback: AppFeedbackController;
  databases: string[];
  targets?: DesktopHostBackupTargets;
  editingPlan?: DesktopHostBackupPlan;
}>();
const emit = defineEmits<{
  cancel: [];
  submit: [input: DesktopSaveHostBackupPlanInput, planId: string | null];
}>();

const draft = ref<BackupPlanDraft>({ ...initialPlanDraft, selectedDatabases: [] });
const browsing = ref(false);
const prepared = computed(() => preparePlan(draft.value));

watch(
  () => props.open,
  (open) => {
    if (open) reset();
  },
);

async function submit() {
  if (props.busy) return;
  if (!prepared.value.input) {
    await props.feedback.tip.error(prepared.value.error);
    return;
  }
  emit("submit", prepared.value.input, draft.value.id);
}

function onPathPicked(path: string) {
  const existing = draft.value.paths.trim();
  draft.value.paths = existing ? `${existing}\n${path}` : path;
  browsing.value = false;
}

function reset() {
  if (props.editingPlan) draft.value = planToDraft(props.editingPlan);
  else draft.value = { ...initialPlanDraft, selectedDatabases: [] };
}
</script>

<template>
  <FormModal
    :open="open"
    :title="draft.id ? t('editPlanModalTitle') : t('newPlanModalTitle')"
    :confirm-text="t('savePlanConfirm')"
    :busy-text="t('savePlanBusy')"
    :busy="busy"
    @reset="reset"
    @cancel="emit('cancel')"
    @confirm="submit"
  >
    <div class="form-grid-2">
      <label class="field">
        {{ t("colPlanName") }}
        <input
          v-model="draft.name"
          maxlength="128"
          :placeholder="t('planNamePlaceholder')"
          :disabled="busy"
        />
      </label>
      <div class="field field-align-end">
        <label class="database-option">
          <input v-model="draft.enabled" type="checkbox" :disabled="busy" />
          {{ t("enablePlanOption") }}
        </label>
      </div>

      <div class="field span-2">
        <div class="checkbox-row">
          <label class="database-option">
            <input v-model="draft.includeDatabases" type="checkbox" :disabled="busy" />
            {{ t("includePlanDatabases", { count: databases.length }) }}
          </label>
        </div>
      </div>

      <div class="field">
        <div class="field-inline">
          <span>{{ t("planCustomPathsLabel") }}</span>
          <button type="button" class="button" :disabled="busy" @click="browsing = true">
            <AppIcon name="lucide:folder-search" :size="14" />{{ t("browse") }}
          </button>
        </div>
        <textarea v-model="draft.paths" rows="3" placeholder="/srv/app/config" :disabled="busy" />
        <small>{{ t("workspace") }}</small>
      </div>

      <label class="field">
        {{ t("planExcludeRulesLabel") }}
        <textarea
          v-model="draft.excludes"
          rows="3"
          placeholder="*.log&#10;node_modules"
          :disabled="busy"
        />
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
          <option value="none">{{ t("hostKey") }}</option>
          <option value="password">{{ t("passwordSecretOption") }}</option>
        </select>
      </label>

      <label v-if="draft.encryptionMode === 'password'" class="field span-2">
        {{ t("passwordSecretRefLabel") }}
        <input
          v-model="draft.passwordSecretReference"
          list="backup-secret-list"
          placeholder="secrets/backup/default"
          :disabled="busy"
        />
        <datalist id="backup-secret-list">
          <option
            v-for="opt in targets?.secretOptions ?? []"
            :key="opt.reference"
            :value="opt.reference"
          >
            {{ opt.displayName }}
          </option>
        </datalist>
      </label>

      <div class="field span-2">
        <div class="checkbox-row">
          <label class="database-option">
            <input v-model="draft.scheduleEnabled" type="checkbox" :disabled="busy" />
            {{ t("enableScheduleOption") }}
          </label>
        </div>
      </div>

      <template v-if="draft.scheduleEnabled">
        <div class="field span-2">
          <small>{{ t("schedule") }}</small>
        </div>
        <label class="field">
          {{ t("scheduleKindLabel") }}
          <select v-model="draft.scheduleKind" :disabled="busy">
            <option value="cron">{{ t("scheduleKindCron") }}</option>
            <option value="interval">{{ t("scheduleKindInterval") }}</option>
          </select>
        </label>
        <div v-if="draft.scheduleKind === 'cron'" class="field span-2">
          <label for="backup-plan-cron">{{ t("cronExpressionLabel") }}</label>
          <CronExpressionInput
            v-model="draft.cronExpression"
            input-id="backup-plan-cron"
            :time-zone="draft.timeZoneId"
            dialect="unix-5-6"
            placeholder="0 3 * * *"
            :disabled="busy"
          />
        </div>
        <label v-else class="field">
          {{ t("intervalMinutesLabel") }}
          <input
            v-model.number="draft.intervalMinutes"
            type="number"
            min="1"
            max="525600"
            :disabled="busy"
          />
        </label>
        <div class="field span-2">
          <label for="backup-plan-timezone">{{ t("timeZoneLabel") }}</label>
          <TimeZoneSelect
            v-model="draft.timeZoneId"
            input-id="backup-plan-timezone"
            :placeholder="t('timeZonePlaceholder')"
            :disabled="busy"
          />
        </div>
      </template>

      <label class="field">
        {{ t("cooldownSecondsLabel") }}
        <input
          v-model.number="draft.cooldownSeconds"
          type="number"
          min="0"
          max="604800"
          :disabled="busy"
        />
      </label>

      <label class="field">
        {{ t("autoRetentionLabel") }}
        <input
          v-model.number="draft.retentionKeepLatest"
          type="number"
          min="1"
          max="2147483647"
          :placeholder="t('keepAllPlaceholder')"
          :disabled="busy"
        />
      </label>

      <label class="field">
        {{ t("minFreeSpaceLabel") }}
        <input
          v-model.number="draft.guardMinFreeSpaceMiB"
          type="number"
          min="1"
          :placeholder="t('noLimitPlaceholder')"
          :disabled="busy"
        />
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
