<script setup lang="ts">
import {
  formatUtcToDesktopDateTime,
  isValidIanaTimeZone,
  validateCronExpression,
  type DesktopHostGateway,
  type DesktopHostGatewayRenewalSchedule,
  type DesktopUpdateHostGatewayRenewalScheduleInput,
} from "@mistyberry/desktop-sdk";
import CronExpressionInput from "@mistyberry/desktop-sdk/ui/CronExpressionInput.vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import TimeZoneSelect from "@mistyberry/desktop-sdk/ui/TimeZoneSelect.vue";
import { computed, reactive, ref, watch } from "vue";
import { gatewayError } from "../api";
import { t } from "../i18n";

const props = defineProps<{
  open: boolean;
  api: DesktopHostGateway;
  canManage: boolean;
}>();
const emit = defineEmits<{
  close: [];
  saved: [message: string];
  error: [message: string];
}>();

const loading = ref(false);
const saving = ref(false);
const runtime = ref<DesktopHostGatewayRenewalSchedule>();
const form = reactive<DesktopUpdateHostGatewayRenewalScheduleInput>({
  enabled: true,
  scheduleKind: "interval",
  intervalSeconds: 3600,
  cronExpression: "0 0 * * * ?",
  timeZoneId: "Asia/Shanghai",
  defaultRenewBeforeDays: 30,
  revision: null,
});
const snapshot = ref("");

async function load() {
  loading.value = true;
  try {
    const data = await props.api.renewalSchedule();
    runtime.value = data;
    form.enabled = data.enabled;
    form.scheduleKind = data.scheduleKind;
    form.intervalSeconds = data.intervalSeconds;
    form.cronExpression = data.cronExpression ?? "0 0 * * * ?";
    form.timeZoneId = data.timeZoneId;
    form.defaultRenewBeforeDays = data.defaultRenewBeforeDays;
    form.revision = data.revision;
    snapshot.value = JSON.stringify(form);
  } catch (cause) {
    emit(
      "error",
      cause instanceof Error && cause.message ? gatewayError(cause) : t("scheduleLoadFailed"),
    );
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
}

const valid = computed(() => {
  if (!isValidIanaTimeZone(form.timeZoneId)) return false;
  if (form.defaultRenewBeforeDays < 1 || form.defaultRenewBeforeDays > 90) return false;
  if (form.scheduleKind === "interval") {
    return form.intervalSeconds >= 60 && form.intervalSeconds <= 31_536_000;
  }
  return validateCronExpression(form.cronExpression).valid;
});

async function submit() {
  if (!props.canManage || !valid.value || saving.value) return;
  saving.value = true;
  try {
    await props.api.updateRenewalSchedule({
      ...form,
      cronExpression: form.scheduleKind === "cron" ? form.cronExpression?.trim() || null : null,
      timeZoneId: form.timeZoneId.trim(),
    });
    emit("saved", t("scheduleUpdated"));
    emit("close");
  } catch (cause) {
    emit(
      "error",
      cause instanceof Error && cause.message ? gatewayError(cause) : t("scheduleSaveFailed"),
    );
  } finally {
    saving.value = false;
  }
}

function formatTime(value?: string | null) {
  return formatUtcToDesktopDateTime(value);
}
</script>

<template>
  <FormModal
    :open="open"
    :title="t('scheduleModalTitle')"
    :confirm-text="t('scheduleSaveBtn')"
    :maximizable="false"
    :busy="loading || saving"
    :confirm-disabled="!canManage || !valid || loading"
    @cancel="emit('close')"
    @reset="reset"
    @confirm="submit"
  >
    <div class="schedule-form-grid">
      <label class="switch-row span-2">
        <input v-model="form.enabled" type="checkbox" :disabled="!canManage || saving" />
        <span>{{ t("scheduleEnableCheck") }}</span>
      </label>
      <label class="field">
        <span>{{ t("scheduleTriggerKind") }}</span>
        <select v-model="form.scheduleKind" :disabled="!canManage || saving">
          <option value="interval">{{ t("scheduleKindInterval") }}</option>
          <option value="cron">{{ t("scheduleKindCron") }}</option>
        </select>
      </label>
      <label class="field">
        <span>{{ t("scheduleDefaultRenewDays") }}</span>
        <input
          v-model.number="form.defaultRenewBeforeDays"
          type="number"
          min="1"
          max="90"
          :disabled="!canManage || saving"
        />
      </label>
      <label v-if="form.scheduleKind === 'interval'" class="field">
        <span>{{ t("scheduleIntervalSeconds") }}</span>
        <input
          v-model.number="form.intervalSeconds"
          type="number"
          min="60"
          max="31536000"
          :disabled="!canManage || saving"
        />
      </label>
      <div v-else class="field span-2">
        <label for="gateway-renewal-cron">{{ t("scheduleKindCron") }}</label>
        <CronExpressionInput
          v-model="form.cronExpression"
          input-id="gateway-renewal-cron"
          :time-zone="form.timeZoneId"
          placeholder="0 0 * * * ?"
          :disabled="!canManage || saving"
        />
      </div>
      <div class="field span-2">
        <label for="gateway-renewal-timezone">{{ t("scheduleTimeZone") }}</label>
        <TimeZoneSelect
          v-model="form.timeZoneId"
          input-id="gateway-renewal-timezone"
          placeholder="Asia/Shanghai"
          :disabled="!canManage || saving"
        />
      </div>
      <p v-if="runtime" class="runtime-hint span-2">
        {{
          t("scheduleRuntimeSummary", {
            nextRun: formatTime(runtime.nextRunAt),
            lastStatus: runtime.lastStatus ?? t("scheduleNeverRun"),
            lastSuccess: formatTime(runtime.lastSucceededAt),
          })
        }}
      </p>
    </div>
  </FormModal>
</template>

<style scoped>
.schedule-form-grid {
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
  flex: none;
  margin: 0;
  accent-color: var(--accent);
}
.runtime-hint {
  margin: 0;
  color: var(--text-muted);
  font-size: 12px;
  font-variant-numeric: tabular-nums;
}
</style>
