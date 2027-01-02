<script setup lang="ts">
import {
  createTranslator,
  formatUtcToDesktopDateTime,
  isValidIanaTimeZone,
  useAppFeedback,
  validateCronExpression,
  type DesktopHostLadder,
  type LadderRefreshScheduleUpdate,
} from "@mistyberry/desktop-sdk";
import CronExpressionInput from "@mistyberry/desktop-sdk/ui/CronExpressionInput.vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import TimeZoneSelect from "@mistyberry/desktop-sdk/ui/TimeZoneSelect.vue";
import { computed, reactive, ref, watch } from "vue";
import type { Client } from "../definitions/types";

const props = defineProps<{
  client: Client;
  open: boolean;
  api: DesktopHostLadder;
  canManage: boolean;
}>();
const emit = defineEmits<{ close: []; saved: [message: string] }>();
const appFeedback = useAppFeedback(props.client);

const t = createTranslator({
  hint: {
    "zh-CN":
      "只刷新已到期的订阅和远程规则集。间隔为 0 的项目跳过。内容变化仅更新草稿，发布后生效。",
    "en-US":
      "Only due subscriptions and remote sets are refreshed. Items with interval 0 are skipped. Publish draft changes to apply.",
  },
  minute: {
    "zh-CN": "按所选时区计算，内核按分钟检查。",
    "en-US": "Scheduled in the selected time zone, checked at minute precision.",
  },
  unsynced: {
    "zh-CN": "内核计划未同步，请核对授权并重新保存。",
    "en-US": "Schedule not synced. Check permissions and save again.",
  },
  disabled: { "zh-CN": "定时刷新已关闭", "en-US": "Scheduled updates off" },
  next: { "zh-CN": "下次检查", "en-US": "Next check" },
  last: { "zh-CN": "上次检查", "en-US": "Last check" },
  idle: { "zh-CN": "没有到期项目", "en-US": "Nothing due" },
  success: { "zh-CN": "刷新成功", "en-US": "Updated" },
  failed: { "zh-CN": "刷新失败，保留原数据", "en-US": "Failed, previous data retained" },
  partial: { "zh-CN": "部分刷新成功", "en-US": "Partially updated" },
  conflict: {
    "zh-CN": "草稿已变化，等待下次检查",
    "en-US": "Draft changed. Will retry on next check.",
  },
  timeout: { "zh-CN": "检查超时", "en-US": "Check timed out" },
  waiting: { "zh-CN": "尚未执行", "en-US": "Not run yet" },
  counts: { "zh-CN": "成功 {ok} · 失败 {failed}", "en-US": "{ok} updated · {failed} failed" },
  saved: { "zh-CN": "定时刷新计划已同步到内核", "en-US": "Schedule registered with the kernel" },
  loadFailed: {
    "zh-CN": "读取自动刷新计划失败",
    "en-US": "Failed to load auto-refresh schedule",
  },
  saveFailed: {
    "zh-CN": "保存自动刷新计划失败",
    "en-US": "Failed to save auto-refresh schedule",
  },
});
const loading = ref(false);
const saving = ref(false);
const runtimeInfo = ref("");
const synced = ref(true);
const dialect = computed(() =>
  form.cronExpression?.trim().split(/\s+/).length === 5 ? "unix-5-6" : "quartz",
);
const form = reactive<LadderRefreshScheduleUpdate>({
  autoRefreshEnabled: true,
  scheduleKind: "interval",
  intervalSeconds: 300,
  cronExpression: "0 */15 * * * ?",
  timeZoneId: "Asia/Shanghai",
  revision: null,
});
const snapshot = ref("");

async function load() {
  loading.value = true;
  try {
    const data = (await props.api.refreshSchedule()) as Awaited<
      ReturnType<DesktopHostLadder["refreshSchedule"]>
    > & { lastRunAt?: string; succeeded?: number; failed?: number };
    synced.value = data.synced !== false;
    form.autoRefreshEnabled = data.autoRefreshEnabled;
    form.scheduleKind = data.scheduleKind;
    form.intervalSeconds = data.intervalSeconds;
    form.cronExpression = data.cronExpression ?? "0 */15 * * * ?";
    form.timeZoneId = data.timeZoneId;
    form.revision = data.revision;
    snapshot.value = JSON.stringify(form);
    const nextRun = formatUtcToDesktopDateTime(data.nextRunAt);
    const status = data.lastStatus;
    const result =
      status === "success" ||
      status === "failed" ||
      status === "partial" ||
      status === "idle" ||
      status === "timeout" ||
      status === "conflict"
        ? t(status)
        : t("waiting");
    const counts =
      data.succeeded || data.failed
        ? " · " +
          t("counts")
            .replace("{ok}", String(data.succeeded ?? 0))
            .replace("{failed}", String(data.failed ?? 0))
        : "";
    runtimeInfo.value = [
      data.autoRefreshEnabled ? (synced.value ? t("next") + " " + nextRun : "") : t("disabled"),
      t("last") + " " + formatUtcToDesktopDateTime(data.lastRunAt) + " · " + result + counts,
    ]
      .filter(Boolean)
      .join("\n");
  } catch (cause) {
    await appFeedback.notifyError(cause, t("loadFailed"));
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
  if (form.scheduleKind === "interval") {
    return form.intervalSeconds >= 60 && form.intervalSeconds <= 31_536_000;
  }
  const fields = form.cronExpression?.trim().split(/\s+/) ?? [];
  return (
    (fields.length === 5 || (fields.length === 6 && fields[0] === "0")) &&
    validateCronExpression(form.cronExpression, { dialect: dialect.value }).valid
  );
});

async function submit() {
  if (!props.canManage || !valid.value || saving.value) return;
  saving.value = true;
  try {
    await props.api.updateRefreshSchedule({
      ...form,
      cronExpression: form.scheduleKind === "cron" ? form.cronExpression?.trim() || null : null,
      timeZoneId: form.timeZoneId.trim(),
    });
    emit("saved", t("saved"));
    emit("close");
  } catch (cause) {
    await appFeedback.notifyError(cause, t("saveFailed"));
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <FormModal
    :open="open"
    title="自动刷新计划"
    confirm-text="保存计划"
    :maximizable="false"
    :busy="loading || saving"
    :confirm-disabled="!canManage || !valid || loading"
    @cancel="emit('close')"
    @reset="reset"
    @confirm="submit"
  >
    <div class="schedule-form-grid">
      <label class="switch-row span-2">
        <input v-model="form.autoRefreshEnabled" type="checkbox" :disabled="!canManage || saving" />
        <span>启用订阅与规则集自动刷新巡检</span>
      </label>
      <label class="field">
        <span>触发方式</span>
        <select v-model="form.scheduleKind" :disabled="!canManage || saving">
          <option value="interval">固定间隔</option>
          <option value="cron">Cron 表达式</option>
        </select>
      </label>
      <label v-if="form.scheduleKind === 'interval'" class="field">
        <span>检查间隔（秒）</span>
        <input
          v-model.number="form.intervalSeconds"
          type="number"
          min="60"
          max="31536000"
          :disabled="!canManage || saving"
        />
      </label>
      <div v-else class="field span-2">
        <label for="ladder-refresh-cron">Cron 表达式</label>
        <CronExpressionInput
          v-model="form.cronExpression"
          input-id="ladder-refresh-cron"
          :dialect="dialect"
          :time-zone="form.timeZoneId"
          placeholder="0 */15 * * * ?"
          :disabled="!canManage || saving"
        />
      </div>
      <div class="field span-2">
        <label for="ladder-refresh-timezone">时区标识</label>
        <TimeZoneSelect
          v-model="form.timeZoneId"
          input-id="ladder-refresh-timezone"
          placeholder="Asia/Shanghai"
          :disabled="!canManage || saving"
        />
      </div>
      <p class="runtime-hint span-2">{{ t("minute") }} {{ t("hint") }}</p>
      <p v-if="!synced" class="runtime-hint unsynced-note span-2">{{ t("unsynced") }}</p>
      <p v-if="runtimeInfo" class="runtime-hint span-2">{{ runtimeInfo }}</p>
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
  margin: 0;
  accent-color: var(--accent);
}
.runtime-hint {
  margin: 0;
  white-space: pre-line;
  color: var(--text-muted);
  font-size: 12px;
  font-variant-numeric: tabular-nums;
}
.unsynced-note {
  color: var(--warning);
}
</style>
