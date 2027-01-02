<script setup lang="ts">
import {
  CronExpressionInput,
  FormModal,
  SquareSwitch,
  TimeZoneSelect,
  useAppFeedback,
  type AppFeedbackController,
  type DesktopAuditSettings,
} from "@mistyberry/desktop-sdk";
import { RefreshCw, Settings2, Trash2 } from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, reactive, ref, watch } from "vue";
import { errorMessage, errorStatus } from "../api";
import {
  auditSettingsPatch,
  settingsDraft,
  validateAuditSettings,
  type AuditSettingsWriter,
} from "../definitions/settings";
import { t } from "../i18n";
import type { AuditDesktopClient } from "../useAuditManagement";
import AuditScheduleCard from "./AuditScheduleCard.vue";

const props = defineProps<{
  client: AuditDesktopClient;
  ready: boolean;
  canRead: boolean;
  canEdit: boolean;
  canCleanup: boolean;
  feedback?: AppFeedbackController;
}>();

const emit = defineEmits<{
  revokeAccess: [];
}>();

const feedback = props.feedback ?? useAppFeedback(props.client);
const loading = ref(false);
const saving = ref(false);
const editorOpen = ref(false);
const settings = ref<DesktopAuditSettings>({ editableFields: [], canCleanup: false });
const writer: AuditSettingsWriter = props.client.foundationAdmin;
const draft = reactive(settingsDraft({}));
let snapshot = settingsDraft({});
let revision = 0;
let disposed = false;

const editableFields = computed(() => (props.canEdit ? settings.value.editableFields : []));
const validationError = computed(() => validateAuditSettings(draft, editableFields.value));
const canEditRetention = computed(() => editableFields.value.includes("retentionDays"));
const canEditExport = computed(() => editableFields.value.includes("exportMaxRows"));
const canRunCleanup = computed(() => settings.value.canCleanup && props.canCleanup);
const retentionVisible = computed(() => settings.value.retentionDays !== undefined);

function openEditor(): void {
  snapshot = settingsDraft(settings.value);
  Object.assign(draft, snapshot);
  editorOpen.value = true;
}

async function loadSettings(): Promise<void> {
  if (!props.ready || (!props.canRead && !props.canEdit)) return;
  const request = ++revision;
  loading.value = true;
  try {
    const result = await props.client.foundationAdmin.getAuditSettings();
    if (request === revision) {
      settings.value = result;
    }
  } catch (caught) {
    if (request !== revision) return;
    settings.value = { editableFields: [], canCleanup: false };
    void feedback.tip.error(errorMessage(caught));
    if (errorStatus(caught) === 403) {
      emit("revokeAccess");
    }
  } finally {
    if (request === revision) {
      loading.value = false;
    }
  }
}

async function submitRetention(): Promise<void> {
  if (saving.value || loading.value) return;
  if (validationError.value) {
    void feedback.tip.error(validationError.value);
    return;
  }
  const patch = auditSettingsPatch(draft, editableFields.value);
  if (!patch) return;
  saving.value = true;
  try {
    await writer.updateAuditSettings(patch);
    editorOpen.value = false;
    void feedback.tip.success(t("retention.savedSuccess"));
    await loadSettings();
  } catch (caught) {
    void feedback.tip.error(
      errorStatus(caught) === 409 ? t("retention.conflictError") : errorMessage(caught),
    );
    if (errorStatus(caught) === 403) {
      editorOpen.value = false;
      await loadSettings();
    }
  } finally {
    saving.value = false;
  }
}

async function requestCleanup(): Promise<void> {
  if (saving.value || !canRunCleanup.value) return;
  const confirmed = await feedback.message.confirm({
    type: "warning",
    title: t("retention.cleanupConfirmTitle"),
    content: t("retention.cleanupConfirmBody"),
    buttons: [
      { id: "cancel", label: t("common.cancel"), variant: "secondary", autofocus: true },
      { id: "confirm", label: t("retention.cleanupConfirmAction"), variant: "danger" },
    ],
  });
  if (confirmed.buttonId !== "confirm" || disposed) return;
  await runCleanup();
}

async function runCleanup(): Promise<void> {
  if (saving.value || !canRunCleanup.value) return;
  saving.value = true;
  try {
    const result = await props.client.foundationAdmin.cleanupAudit();
    void feedback.tip.success(
      t("retention.cleanupSuccess", {
        events: result.eventsRemoved,
        exports: result.exportsRemoved,
      }),
    );
  } catch (caught) {
    void feedback.tip.error(
      errorStatus(caught) === 409 ? t("retention.cleanupBusyError") : errorMessage(caught),
    );
    if (errorStatus(caught) === 403) {
      await loadSettings();
    }
  } finally {
    saving.value = false;
  }
}

onMounted(loadSettings);
onBeforeUnmount(() => {
  disposed = true;
  revision++;
});
watch(
  () => [props.ready, props.canRead, props.canEdit, props.canCleanup],
  () => {
    editorOpen.value = false;
    settings.value = { editableFields: [], canCleanup: false };
    void loadSettings();
  },
);
</script>

<template>
  <section class="audit-retention-panel" data-testid="audit-retention-panel">
    <div class="retention-toolbar">
      <span class="retention-note">{{ t("retention.note") }}</span>
      <div class="retention-actions">
        <button type="button" class="button" :disabled="loading || saving" @click="loadSettings">
          <RefreshCw :size="14" />{{ t("common.refresh") }}
        </button>
        <button
          v-if="canEdit && settings.editableFields.length > 0"
          type="button"
          class="button primary"
          data-testid="edit-audit-settings"
          :disabled="loading || saving"
          @click="openEditor"
        >
          <Settings2 :size="14" />{{ t("retention.editConfig") }}
        </button>
        <button
          v-if="canRunCleanup"
          type="button"
          class="button danger"
          data-testid="cleanup-audit-settings"
          :disabled="loading || saving"
          @click="requestCleanup"
        >
          <Trash2 :size="14" />{{ t("retention.cleanupNow") }}
        </button>
      </div>
    </div>

    <div class="retention-cards" :aria-busy="loading">
      <article class="retention-card">
        <header>
          <h2>{{ t("retention.cardRetentionTitle") }}</h2>
          <strong>{{
            retentionVisible
              ? t("retention.daysUnit", { days: settings.retentionDays })
              : t("common.unauthorized")
          }}</strong>
        </header>
        <small>{{ t("retention.cardRetentionDesc") }}</small>
      </article>
      <article class="retention-card">
        <header>
          <h2>{{ t("retention.cardDeliveryTitle") }}</h2>
          <strong>{{
            retentionVisible && settings.deliveryHistoryRetentionDays !== undefined
              ? t("retention.daysUnit", { days: settings.deliveryHistoryRetentionDays })
              : t("common.unauthorized")
          }}</strong>
        </header>
        <small>{{ t("retention.cardDeliveryDesc") }}</small>
      </article>
      <article class="retention-card">
        <header>
          <h2>{{ t("retention.cardExportMaxTitle") }}</h2>
          <strong>{{
            settings.exportMaxRows === undefined
              ? t("common.unauthorized")
              : t("retention.rowsUnit", { rows: settings.exportMaxRows })
          }}</strong>
        </header>
        <small>{{ t("retention.cardExportMaxDesc") }}</small>
      </article>
      <AuditScheduleCard
        :title="t('retention.scheduleCleanupTitle')"
        task="mistyberry-audit.retention"
        :readable="retentionVisible"
        :enabled="settings.autoCleanupEnabled"
        :kind="settings.cleanupScheduleKind"
        :interval="settings.cleanupIntervalSeconds"
        :cron="settings.cleanupCronExpression"
        :zone="settings.timeZoneId"
        :next-at="settings.cleanupNextRunAt"
        :status="settings.cleanupLastStatus"
      />
      <AuditScheduleCard
        :title="t('retention.schedulePartitionTitle')"
        task="mistyberry-audit.partitions"
        :readable="retentionVisible"
        :enabled="settings.partitionsEnabled"
        :kind="settings.partitionScheduleKind"
        :interval="settings.partitionIntervalSeconds"
        :cron="settings.partitionCronExpression"
        :zone="settings.timeZoneId"
        :next-at="settings.partitionNextRunAt"
        :status="settings.partitionLastStatus"
      />
    </div>

    <FormModal
      class="audit-settings-dialog"
      :open="editorOpen"
      :busy="saving"
      :maximizable="false"
      :confirm-disabled="Boolean(validationError)"
      :title="t('retention.modalTitle')"
      :confirm-text="t('common.save')"
      @cancel="editorOpen = false"
      @reset="Object.assign(draft, snapshot)"
      @confirm="submitRetention"
    >
      <div class="retention-form-grid desktop-form-grid">
        <template v-if="canEditRetention">
          <label class="field">
            <span>{{ t("retention.retentionDaysLabel") }}</span>
            <input
              v-model.number="draft.retentionDays"
              name="retentionDays"
              type="number"
              required
              min="1"
              max="3650"
              step="1"
              :aria-label="t('retention.retentionDaysAria')"
            />
            <small class="field-hint">{{ t("retention.retentionRangeHint") }}</small>
          </label>
          <label class="field">
            <span>{{ t("retention.deliveryDaysLabel") }}</span>
            <input
              v-model.number="draft.deliveryHistoryRetentionDays"
              name="deliveryHistoryRetentionDays"
              type="number"
              required
              min="1"
              max="3650"
              :aria-label="t('retention.deliveryDaysLabel')"
            />
          </label>
        </template>
        <label v-if="canEditExport" class="field">
          <span>{{ t("retention.exportMaxRowsLabel") }}</span>
          <input
            v-model.number="draft.exportMaxRows"
            name="exportMaxRows"
            type="number"
            required
            min="1"
            max="10000"
            step="1"
            :aria-label="t('retention.exportMaxRowsLabel')"
          />
          <small class="field-hint">{{ t("retention.exportRangeHint") }}</small>
        </label>
        <template v-if="canEditRetention">
          <SquareSwitch
            v-model="draft.autoCleanupEnabled"
            name="autoCleanupEnabled"
            :label="t('retention.autoCleanupSwitch')"
          />
          <SquareSwitch
            v-model="draft.partitionsEnabled"
            name="partitionsEnabled"
            :label="t('retention.partitionsSwitch')"
          />
          <label class="field">
            <span>{{ t("retention.cleanupTriggerLabel") }}</span>
            <select v-model="draft.cleanupScheduleKind" name="cleanupScheduleKind">
              <option value="cron">{{ t("retention.modeCron") }}</option>
              <option value="interval">{{ t("retention.modeInterval") }}</option>
            </select>
          </label>
          <div v-if="draft.cleanupScheduleKind === 'cron'" class="field span-2">
            <label for="audit-cleanup-cron">{{ t("retention.cleanupCronLabel") }}</label>
            <CronExpressionInput
              v-model="draft.cleanupCronExpression"
              name="cleanupCronExpression"
              input-id="audit-cleanup-cron"
              :time-zone="draft.timeZoneId"
              placeholder="0 20 3 * * ?"
            />
          </div>
          <label v-else class="field">
            <span>{{ t("retention.cleanupIntervalLabel") }}</span>
            <input
              v-model.number="draft.cleanupIntervalSeconds"
              name="cleanupIntervalSeconds"
              type="number"
              required
              min="60"
              max="31536000"
              step="1"
            />
          </label>
          <label class="field">
            <span>{{ t("retention.partitionTriggerLabel") }}</span>
            <select v-model="draft.partitionScheduleKind" name="partitionScheduleKind">
              <option value="cron">{{ t("retention.modeCron") }}</option>
              <option value="interval">{{ t("retention.modeInterval") }}</option>
            </select>
          </label>
          <div v-if="draft.partitionScheduleKind === 'cron'" class="field span-2">
            <label for="audit-partition-cron">{{ t("retention.partitionCronLabel") }}</label>
            <CronExpressionInput
              v-model="draft.partitionCronExpression"
              name="partitionCronExpression"
              input-id="audit-partition-cron"
              :time-zone="draft.timeZoneId"
              placeholder="0 10 2 * * ?"
            />
          </div>
          <label v-else class="field">
            <span>{{ t("retention.partitionIntervalLabel") }}</span>
            <input
              v-model.number="draft.partitionIntervalSeconds"
              name="partitionIntervalSeconds"
              type="number"
              required
              min="60"
              max="31536000"
              step="1"
            />
          </label>
          <div class="field span-2">
            <label for="audit-timezone">{{ t("retention.timezoneLabel") }}</label>
            <TimeZoneSelect
              v-model="draft.timeZoneId"
              name="timeZoneId"
              input-id="audit-timezone"
              placeholder="Asia/Shanghai"
            />
          </div>
        </template>
        <small v-if="validationError" class="field-validation-hint span-2">
          {{ validationError }}
        </small>
      </div>
    </FormModal>
  </section>
</template>

<style scoped>
.retention-form-grid {
  align-items: start;
}
.retention-form-grid .span-2 {
  grid-column: 1 / -1;
}
.retention-form-grid .field {
  display: grid;
  gap: 6px;
  font-size: 13px;
}
.retention-form-grid .field input:not([type="checkbox"]):not([type="radio"]),
.retention-form-grid .field select {
  width: 100%;
  min-height: 34px;
  padding: 6px 10px;
  color: var(--text);
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
}
.field-validation-hint {
  color: var(--danger);
  font-size: 12px;
}
</style>
