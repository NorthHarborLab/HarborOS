<script setup lang="ts">
import {
  CronExpressionInput,
  FormModal,
  TimeZoneSelect,
  formatUtcToDesktopDateTime,
  isValidIanaTimeZone,
  validateCronExpression,
  type DesktopUpdateHostLogMaintenanceScheduleInput,
} from "@mistyberry/desktop-sdk";
import { computed, reactive, ref, watch } from "vue";
import { errorMessage, type LogsApi } from "../api";
import { t } from "../i18n";

const props = defineProps<{
  open: boolean;
  logs: LogsApi["logs"];
  elevate: LogsApi["elevate"];
  canManage: boolean;
}>();
const emit = defineEmits<{ close: []; saved: [message: string] }>();

const loading = ref(false);
const saving = ref(false);
const error = ref("");
const runtimeInfo = ref("");
const form = reactive<DesktopUpdateHostLogMaintenanceScheduleInput>({
  logCleanupEnabled: false,
  retainDays: 30,
  backupBeforeCleanup: true,
  logScheduleKind: "cron",
  logIntervalSeconds: 86400,
  logCronExpression: "0 0 3 * * ?",
  partitionsEnabled: true,
  deliveryHistoryRetentionDays: 90,
  partitionScheduleKind: "cron",
  partitionIntervalSeconds: 21600,
  partitionCronExpression: "0 15 2 * * ?",
  timeZoneId: "Asia/Shanghai",
  revision: null,
});
const snapshot = ref("");

async function load() {
  loading.value = true;
  error.value = "";
  try {
    const data = await props.logs.schedule();
    form.logCleanupEnabled = data.logCleanupEnabled;
    form.retainDays = data.retainDays;
    form.backupBeforeCleanup = data.backupBeforeCleanup;
    form.logScheduleKind = data.logScheduleKind;
    form.logIntervalSeconds = data.logIntervalSeconds;
    form.logCronExpression = data.logCronExpression ?? "0 0 3 * * ?";
    form.partitionsEnabled = data.partitionsEnabled;
    form.deliveryHistoryRetentionDays = data.deliveryHistoryRetentionDays;
    form.partitionScheduleKind = data.partitionScheduleKind;
    form.partitionIntervalSeconds = data.partitionIntervalSeconds;
    form.partitionCronExpression = data.partitionCronExpression ?? "0 15 2 * * ?";
    form.timeZoneId = data.timeZoneId;
    form.revision = data.revision;
    snapshot.value = JSON.stringify(form);
    const nextLog = formatUtcToDesktopDateTime(data.logNextRunAt);
    const nextPart = formatUtcToDesktopDateTime(data.partitionNextRunAt);
    runtimeInfo.value = t("scheduleRuntimeInfo", {
      nextLog,
      logStatus: data.logLastStatus ?? t("neverExecuted"),
      nextPart,
      partStatus: data.partitionLastStatus ?? t("neverExecuted"),
    });
  } catch (cause) {
    error.value = errorMessage(cause, t("loadScheduleFailed"));
  } finally {
    loading.value = false;
  }
}

watch(
  () => props.open,
  (open) => {
    if (open) void load();
  },
);

function reset() {
  if (snapshot.value) Object.assign(form, JSON.parse(snapshot.value));
  error.value = "";
}

const valid = computed(
  () =>
    isValidIanaTimeZone(form.timeZoneId) &&
    (form.logScheduleKind !== "cron" || validateCronExpression(form.logCronExpression).valid) &&
    (form.partitionScheduleKind !== "cron" ||
      validateCronExpression(form.partitionCronExpression).valid) &&
    form.retainDays >= 1 &&
    form.retainDays <= 3650 &&
    form.deliveryHistoryRetentionDays >= 1 &&
    form.deliveryHistoryRetentionDays <= 3650,
);

async function submit() {
  if (!props.canManage || !valid.value || saving.value) return;
  saving.value = true;
  error.value = "";
  try {
    await props.elevate(t("elevateScheduleReason"));
    await props.logs.updateSchedule({
      ...form,
      logCronExpression:
        form.logScheduleKind === "cron" ? form.logCronExpression?.trim() || null : null,
      partitionCronExpression:
        form.partitionScheduleKind === "cron" ? form.partitionCronExpression?.trim() || null : null,
      timeZoneId: form.timeZoneId.trim(),
    });
    emit("saved", t("scheduleSavedMsg"));
    emit("close");
  } catch (cause) {
    error.value = errorMessage(cause, t("saveScheduleFailed"));
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <FormModal
    :open="open"
    :title="t('scheduleSettingsLabel')"
    :confirm-text="t('savePlanBtn')"
    :maximizable="false"
    :busy="loading || saving"
    :confirm-disabled="!canManage || !valid || loading"
    :draft-error="error"
    @cancel="emit('close')"
    @reset="reset"
    @confirm="submit"
  >
    <div class="log-schedule-grid">
      <label class="switch-row">
        <input v-model="form.logCleanupEnabled" type="checkbox" :disabled="!canManage || saving" />
        <span>{{ t("enableAutoCleanup") }}</span>
      </label>
      <label class="switch-row">
        <input
          v-model="form.backupBeforeCleanup"
          type="checkbox"
          :disabled="!canManage || saving"
        />
        <span>{{ t("backupBeforeCleanupLabel") }}</span>
      </label>
      <label class="field">
        <span>{{ t("retainDaysLabel") }}</span>
        <input
          v-model.number="form.retainDays"
          type="number"
          min="1"
          max="3650"
          :disabled="!canManage || saving"
        />
      </label>
      <label class="field">
        <span>{{ t("cleanupTriggerKind") }}</span>
        <select v-model="form.logScheduleKind" :disabled="!canManage || saving">
          <option value="cron">{{ t("cronOption") }}</option>
          <option value="interval">{{ t("intervalOption") }}</option>
        </select>
      </label>
      <div v-if="form.logScheduleKind === 'cron'" class="field span-2">
        <label for="host-logs-cleanup-cron">{{ t("cleanupCronLabel") }}</label>
        <CronExpressionInput
          v-model="form.logCronExpression"
          input-id="host-logs-cleanup-cron"
          :time-zone="form.timeZoneId"
          placeholder="0 0 3 * * ?"
          :disabled="!canManage || saving"
        />
      </div>
      <label v-else class="field span-2">
        <span>{{ t("cleanupIntervalSecLabel") }}</span>
        <input
          v-model.number="form.logIntervalSeconds"
          type="number"
          min="60"
          :disabled="!canManage || saving"
        />
      </label>

      <label class="switch-row span-2">
        <input v-model="form.partitionsEnabled" type="checkbox" :disabled="!canManage || saving" />
        <span>{{ t("enablePartitionMaint") }}</span>
      </label>
      <label class="field">
        <span>{{ t("deliveryRetainDaysLabel") }}</span>
        <input
          v-model.number="form.deliveryHistoryRetentionDays"
          type="number"
          min="1"
          max="3650"
          :disabled="!canManage || saving"
        />
      </label>
      <label class="field">
        <span>{{ t("partitionTriggerKind") }}</span>
        <select v-model="form.partitionScheduleKind" :disabled="!canManage || saving">
          <option value="cron">{{ t("cronOption") }}</option>
          <option value="interval">{{ t("intervalOption") }}</option>
        </select>
      </label>
      <div v-if="form.partitionScheduleKind === 'cron'" class="field span-2">
        <label for="host-logs-partition-cron">{{ t("partitionCronLabel") }}</label>
        <CronExpressionInput
          v-model="form.partitionCronExpression"
          input-id="host-logs-partition-cron"
          :time-zone="form.timeZoneId"
          placeholder="0 15 2 * * ?"
          :disabled="!canManage || saving"
        />
      </div>
      <label v-else class="field">
        <span>{{ t("partitionIntervalSecLabel") }}</span>
        <input
          v-model.number="form.partitionIntervalSeconds"
          type="number"
          min="60"
          :disabled="!canManage || saving"
        />
      </label>
      <div class="field span-2">
        <label for="host-logs-timezone">{{ t("scheduleTimezoneLabel") }}</label>
        <TimeZoneSelect
          v-model="form.timeZoneId"
          input-id="host-logs-timezone"
          placeholder="Asia/Shanghai"
          :disabled="!canManage || saving"
        />
      </div>
      <p v-if="runtimeInfo" class="runtime-hint span-2">{{ runtimeInfo }}</p>
    </div>
  </FormModal>
</template>

<style scoped>
.log-schedule-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px;
}
.span-2 {
  grid-column: 1 / -1;
}
.field {
  display: grid;
  gap: 6px;
  font-size: 13px;
}
.field input,
.field select {
  width: 100%;
  min-height: 34px;
  padding: 6px 10px;
  color: var(--text);
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
}
.switch-row {
  display: inline-flex;
  align-items: center;
  gap: 8px;
  font-size: 13px;
  cursor: pointer;
}
.switch-row input {
  width: 18px;
  height: 18px;
  margin: 0;
  accent-color: var(--accent);
}
.runtime-hint {
  margin: 0;
  color: var(--text-muted);
  font-size: 12px;
  font-variant-numeric: tabular-nums;
}
@media (max-width: 720px) {
  .log-schedule-grid {
    grid-template-columns: minmax(0, 1fr);
  }
}
</style>
