<script setup lang="ts">
import { desktopLocale, FormModal, type AppFeedbackController } from "@mistyberry/desktop-sdk";
import { Archive, Trash2 } from "lucide-vue-next";
import { computed, onBeforeUnmount, ref } from "vue";
import { errorMessage, type LogsApi } from "../api";
import { t } from "../i18n";

const props = defineProps<{
  logs: LogsApi["logs"];
  elevate: LogsApi["elevate"];
  connected: boolean;
  feedback: AppFeedbackController;
}>();
const emit = defineEmits<{ cleaned: [] }>();

const operation = ref<"backup" | "cleanup">("backup");
const visible = ref(false);
const cleaning = computed(() => operation.value === "cleanup");
const retainDays = ref(30);
const confirmed = ref(false);
const backupFirst = ref(true);
const pending = ref<"elevate" | "backup" | "cleanup">();
const error = ref("");

const busyText = computed(() => {
  if (pending.value === "elevate") return t("phaseElevate");
  if (pending.value === "backup") return t("phaseBackup");
  if (pending.value === "cleanup") return t("phaseCleanup");
  return undefined;
});

const unavailable = computed(() => !props.connected || Boolean(pending.value));
const disabled = computed(() => unavailable.value || (cleaning.value && !confirmed.value));
const draftError = computed(() => {
  if (!props.connected) return t("agentDisconnected");
  return error.value;
});

let disposed = false;
onBeforeUnmount(() => {
  disposed = true;
});

function reset() {
  retainDays.value = 30;
  confirmed.value = false;
  backupFirst.value = true;
  error.value = "";
}

function open(action: "backup" | "cleanup") {
  reset();
  operation.value = action;
  visible.value = true;
}

async function submit() {
  if (disabled.value || !visible.value) return;
  error.value = "";
  const outcomes: string[] = [];
  try {
    pending.value = "elevate";
    await props.elevate(cleaning.value ? t("elevateCleanupReason") : t("elevateBackupReason"));
    if (disposed) return;

    if (!cleaning.value || backupFirst.value) {
      pending.value = "backup";
      const backup = await props.logs.backup();
      if (disposed) return;
      outcomes.push(
        t("backupSavedMsg", {
          path: backup.archivePath,
          size: backup.sizeBytes.toLocaleString(desktopLocale.value),
        }),
      );
    }

    if (cleaning.value) {
      if (!props.connected) throw new Error(t("agentDisconnected"));
      pending.value = "cleanup";
      const result = await props.logs.cleanup({ retainDays: retainDays.value, confirmed: true });
      if (disposed) return;
      outcomes.push(t("cleanupDoneMsg", { days: result.retainDays }));
      emit("cleaned");
    }

    visible.value = false;
    if (outcomes.length) {
      void props.feedback.tip.success(outcomes.join(" "));
    }
  } catch (cause) {
    const fallback =
      pending.value === "backup"
        ? cleaning.value
          ? t("failBackupBeforeCleanup")
          : t("failBackup")
        : pending.value === "cleanup"
          ? t("failCleanup")
          : t("failElevate");
    const msg = errorMessage(cause, fallback);
    error.value = outcomes.length ? `${outcomes.join(" ")} · ${msg}` : msg;
    if (cleaning.value && outcomes.length) backupFirst.value = false;
    confirmed.value = false;
  } finally {
    pending.value = undefined;
  }
}
</script>

<template>
  <button
    type="button"
    class="button"
    :disabled="unavailable"
    :title="connected ? t('backupTitle') : t('requiresAgent')"
    @click="open('backup')"
  >
    <Archive :size="14" />{{ t("backupBtn") }}
  </button>
  <button
    type="button"
    class="button cleanup"
    :disabled="unavailable"
    :title="connected ? t('cleanupTitle') : t('requiresAgent')"
    @click="open('cleanup')"
  >
    <Trash2 :size="14" />{{ t("cleanupBtn") }}
  </button>

  <FormModal
    :open="visible"
    :title="cleaning ? t('cleanupTitle') : t('backupTitle')"
    :confirm-text="cleaning ? t('confirmCleanupBtn') : t('startBackupBtn')"
    :confirm-disabled="disabled"
    :busy="!!pending"
    :busy-text="busyText"
    :show-reset="cleaning"
    :maximizable="false"
    :draft-error="draftError"
    initial-focus="cancel"
    @cancel="visible = false"
    @reset="reset"
    @confirm="submit"
  >
    <p>{{ t("maintenanceScopeNote") }}</p>
    <template v-if="cleaning">
      <label class="retention">
        {{ t("retainRecentLabel") }}
        <select v-model="retainDays" :disabled="!!pending" @change="confirmed = false">
          <option v-for="days in [1, 3, 7, 14, 30, 60, 90, 180, 365]" :key="days" :value="days">
            {{ t("daysOption", { days }) }}
          </option>
        </select>
      </label>
      <p class="danger">{{ t("cleanupDangerNote") }}</p>
      <label class="live">
        <input v-model="backupFirst" type="checkbox" :disabled="!!pending" />{{
          t("backupFirstCheck")
        }}
      </label>
      <label class="live">
        <input v-model="confirmed" type="checkbox" :disabled="!!pending" />{{
          t("confirmCleanupCheck")
        }}
      </label>
    </template>
    <p v-if="!cleaning || backupFirst">
      {{ t("backupPathPrefix") }}
      <code>/var/backups/mistyberry-journal</code>
      {{ t("backupPathSuffix") }}
    </p>
  </FormModal>
</template>
