<script setup lang="ts">
import {
  isValidIanaTimeZone,
  validateCronExpression,
  type DesktopLocalTrashPolicyUpdate,
  type DesktopStorageAdmin,
  type DesktopStorageCacheStatus,
} from "@harbor/desktop-sdk";
import CronExpressionInput from "@harbor/desktop-sdk/ui/CronExpressionInput.vue";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import TimeZoneSelect from "@harbor/desktop-sdk/ui/TimeZoneSelect.vue";
import { computed, reactive, ref, watch } from "vue";
import { errorMessage, formatBytes } from "./format";

const props = defineProps<{
  open: boolean;
  api: DesktopStorageAdmin;
  canPurge: boolean;
  canViewCache?: boolean;
  canClearCache?: boolean;
}>();
const emit = defineEmits<{ close: []; saved: [message: string] }>();

const loading = ref(false);
const saving = ref(false);
const clearingCache = ref(false);
const error = ref("");
const cacheStatus = ref<DesktopStorageCacheStatus | null>(null);
const form = reactive<DesktopLocalTrashPolicyUpdate>({
  enabled: true,
  retentionDays: 30,
  scheduleKind: "cron",
  intervalSeconds: 86400,
  cronExpression: "0 30 3 * * ?",
  timeZoneId: "Asia/Shanghai",
  revision: null,
});
const snapshot = ref("");

const valid = computed(() => {
  if (!isValidIanaTimeZone(form.timeZoneId)) return false;
  if (form.retentionDays < 1 || form.retentionDays > 3650) return false;
  if (form.scheduleKind === "interval") {
    return form.intervalSeconds >= 60 && form.intervalSeconds <= 31_536_000;
  }
  return validateCronExpression(form.cronExpression).valid;
});

const cacheHitRate = computed(() => {
  const status = cacheStatus.value;
  if (!status) return "0%";
  const total = status.hitCount + status.missCount;
  if (total === 0) return "—";
  return `${Math.round((status.hitCount / total) * 100)}%`;
});

async function load() {
  loading.value = true;
  error.value = "";
  try {
    const data = await props.api.localTrashPolicy();
    form.enabled = data.enabled;
    form.retentionDays = data.retentionDays;
    form.scheduleKind = data.scheduleKind;
    form.intervalSeconds = data.intervalSeconds;
    form.cronExpression = data.cronExpression ?? "0 30 3 * * ?";
    form.timeZoneId = data.timeZoneId;
    form.revision = data.revision;
    snapshot.value = JSON.stringify(form);
    if (props.canViewCache) {
      cacheStatus.value = await props.api.cacheStatus().catch(() => null);
    } else {
      cacheStatus.value = null;
    }
  } catch (cause) {
    error.value = errorMessage(cause, "读取自动清理策略失败");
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

async function clearCacheNow() {
  if (!props.canClearCache || clearingCache.value) return;
  clearingCache.value = true;
  error.value = "";
  try {
    const result = await props.api.clearCache();
    cacheStatus.value = await props.api.cacheStatus().catch(() => cacheStatus.value);
    emit(
      "saved",
      `已清空 ${result.removedCount} 个远端对象缓存，释放 ${formatBytes(Number(result.freedBytes) || 0)}`,
    );
  } catch (cause) {
    error.value = errorMessage(cause, "清空远端对象缓存失败");
  } finally {
    clearingCache.value = false;
  }
}

async function submit() {
  if (!props.canPurge || !valid.value || saving.value) return;
  saving.value = true;
  error.value = "";
  try {
    const saved = await props.api.updateLocalTrashPolicy({
      ...form,
      cronExpression: form.scheduleKind === "cron" ? form.cronExpression?.trim() || null : null,
      timeZoneId: form.timeZoneId.trim(),
    });
    form.revision = saved.revision;
    snapshot.value = JSON.stringify(form);
    emit("saved", "回收站自动清理策略已保存");
    emit("close");
  } catch (cause) {
    error.value = errorMessage(cause, "保存自动清理策略失败");
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <FormModal
    :open="open"
    title="文件管理设置"
    confirm-text="保存策略"
    :maximizable="false"
    :busy="loading || saving"
    :confirm-disabled="!canPurge || loading || !valid"
    :draft-error="error"
    @cancel="emit('close')"
    @reset="reset"
    @confirm="submit"
  >
    <div class="lf-form-stack">
      <label class="lf-inline-row" style="gap: 8px">
        <input
          v-model="form.enabled"
          class="square-switch-input"
          type="checkbox"
          :disabled="!canPurge || saving"
        />
        <span>启用回收站定时清理</span>
      </label>
      <label class="lf-form-stack">
        <span>保留天数（1 - 3650）</span>
        <input
          v-model.number="form.retentionDays"
          type="number"
          min="1"
          max="3650"
          :disabled="!canPurge || saving"
        />
      </label>
      <label class="lf-form-stack">
        <span>触发方式</span>
        <select v-model="form.scheduleKind" :disabled="!canPurge || saving">
          <option value="cron">Cron 表达式</option>
          <option value="interval">固定间隔</option>
        </select>
      </label>
      <div v-if="form.scheduleKind === 'cron'" class="lf-form-stack">
        <label for="local-trash-cron">Cron 表达式</label>
        <CronExpressionInput
          v-model="form.cronExpression"
          input-id="local-trash-cron"
          :time-zone="form.timeZoneId"
          placeholder="0 30 3 * * ?"
          :disabled="!canPurge || saving"
        />
      </div>
      <label v-else class="lf-form-stack">
        <span>清理间隔（秒）</span>
        <input
          v-model.number="form.intervalSeconds"
          type="number"
          min="60"
          max="31536000"
          :disabled="!canPurge || saving"
        />
      </label>
      <div class="lf-form-stack">
        <label for="local-trash-timezone">时区标识</label>
        <TimeZoneSelect
          v-model="form.timeZoneId"
          input-id="local-trash-timezone"
          placeholder="Asia/Shanghai"
          :disabled="!canPurge || saving"
        />
      </div>

      <div v-if="cacheStatus" class="lf-cache-panel">
        <div class="lf-cache-panel-head">
          <strong>远端对象只读缓存</strong>
          <span class="lf-muted">{{ cacheStatus.enabled ? "已启用" : "已关闭" }}</span>
        </div>
        <div class="lf-cache-panel-meta lf-num">
          <span>
            已用 {{ formatBytes(Number(cacheStatus.blobBytes) || 0) }} /
            {{ formatBytes(Number(cacheStatus.maxTotalBytes) || 0) }}
          </span>
          <span>{{ cacheStatus.blobCount }} 个对象</span>
          <span>命中率 {{ cacheHitRate }}</span>
        </div>
        <button
          v-if="canClearCache"
          type="button"
          class="lf-btn"
          :disabled="clearingCache || cacheStatus.blobCount === 0"
          @click="clearCacheNow"
        >
          {{ clearingCache ? "正在清空…" : "清空只读缓存" }}
        </button>
      </div>
    </div>
  </FormModal>
</template>
