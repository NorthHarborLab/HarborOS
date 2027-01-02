<script setup lang="ts">
import {
  formatBytes,
  isValidIanaTimeZone,
  validateCronExpression,
  type DesktopStorageAdmin,
  type DesktopStorageCacheStatus,
  type DesktopStorageMaintenancePolicyUpdate,
} from "@mistyberry/desktop-sdk";
import CronExpressionInput from "@mistyberry/desktop-sdk/ui/CronExpressionInput.vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import TimeZoneSelect from "@mistyberry/desktop-sdk/ui/TimeZoneSelect.vue";
import { computed, reactive, ref, watch } from "vue";
import { operationMessage, type OperationMessageKey } from "../operationMessages";

const props = defineProps<{
  open: boolean;
  api: DesktopStorageAdmin;
  canViewCache: boolean;
  canClearCache: boolean;
  canReadPolicy: boolean;
  canEditPolicy: boolean;
}>();

const emit = defineEmits<{
  close: [];
  notifySuccess: [message: string];
  notifyError: [reason: unknown, fallbackKey: OperationMessageKey];
}>();

const loading = ref(false);
const saving = ref(false);
const clearing = ref(false);
const cache = ref<DesktopStorageCacheStatus | null>(null);
const policyLoaded = ref(false);
const form = reactive<DesktopStorageMaintenancePolicyUpdate>({
  sessionCleanupEnabled: true,
  scheduleKind: "interval",
  intervalSeconds: 1800,
  cronExpression: null,
  timeZoneId: "Asia/Shanghai",
  revision: null,
});

const hitRate = computed(() => {
  if (!cache.value) return "—";
  const total = cache.value.hitCount + cache.value.missCount;
  if (total === 0) return "—";
  return `${Math.round((cache.value.hitCount / total) * 100)}%`;
});

const policyValid = computed(() => {
  if (!policyLoaded.value) return false;
  if (!isValidIanaTimeZone(form.timeZoneId)) return false;
  if (form.scheduleKind === "interval") {
    return form.intervalSeconds >= 60 && form.intervalSeconds <= 31_536_000;
  }
  return validateCronExpression(form.cronExpression).valid;
});

async function load() {
  loading.value = true;
  try {
    const tasks: Promise<void>[] = [];
    if (props.canViewCache) {
      tasks.push(
        props.api
          .cacheStatus()
          .then((status) => {
            cache.value = status;
          })
          .catch(() => {
            cache.value = null;
          }),
      );
    }
    if (props.canReadPolicy) {
      tasks.push(
        props.api
          .maintenancePolicy()
          .then((policy) => {
            form.sessionCleanupEnabled = policy.sessionCleanupEnabled;
            form.scheduleKind = policy.scheduleKind;
            form.intervalSeconds = policy.intervalSeconds;
            form.cronExpression = policy.cronExpression ?? "0 */30 * * * ?";
            form.timeZoneId = policy.timeZoneId;
            form.revision = policy.revision;
            policyLoaded.value = true;
          })
          .catch(() => {
            policyLoaded.value = false;
          }),
      );
    }
    await Promise.all(tasks);
  } catch (reason) {
    emit("notifyError", reason, "settingsLoadFailed");
  } finally {
    loading.value = false;
  }
}

watch(
  () => props.open,
  (isOpen) => {
    if (isOpen) void load();
  },
);

async function clearCacheNow() {
  if (!props.canClearCache || clearing.value) return;
  clearing.value = true;
  try {
    const result = await props.api.clearCache();
    cache.value = await props.api.cacheStatus().catch(() => cache.value);
    emit(
      "notifySuccess",
      operationMessage(
        "cacheCleared",
        result.removedCount,
        formatBytes(Number(result.freedBytes) || 0),
      ),
    );
  } catch (reason) {
    emit("notifyError", reason, "cacheClearFailed");
  } finally {
    clearing.value = false;
  }
}

async function submit() {
  if (!props.canEditPolicy || !policyValid.value || saving.value) {
    emit("close");
    return;
  }
  saving.value = true;
  try {
    const updated = await props.api.updateMaintenancePolicy({
      ...form,
      cronExpression: form.scheduleKind === "cron" ? form.cronExpression?.trim() || null : null,
      timeZoneId: form.timeZoneId.trim(),
    });
    form.revision = updated.revision;
    emit("notifySuccess", operationMessage("policySaved"));
    emit("close");
  } catch (reason) {
    emit("notifyError", reason, "policySaveFailed");
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <FormModal
    :open="open"
    title="缓存与后台清理设置"
    :busy="loading || saving"
    :confirm-text="canEditPolicy && policyLoaded ? '保存清理策略' : '完成'"
    :confirm-disabled="canEditPolicy && policyLoaded && !policyValid"
    :show-reset="false"
    :maximizable="false"
    @cancel="emit('close')"
    @confirm="submit"
  >
    <div class="os-form-stack">
      <div v-if="cache" class="os-cache-card" data-testid="storage-cache-card">
        <div class="os-cache-card-head">
          <strong>远端对象只读磁盘缓存</strong>
          <span class="os-pill" :class="{ accent: cache.enabled }">
            {{ cache.enabled ? "已启用" : "已关闭" }}
          </span>
        </div>
        <div class="os-cache-stats os-num">
          <span>
            占用 {{ formatBytes(Number(cache.blobBytes) || 0) }} /
            {{ formatBytes(Number(cache.maxTotalBytes) || 0) }}
          </span>
          <span>对象数 {{ cache.blobCount }}</span>
          <span>命中 {{ cache.hitCount }} / 未命中 {{ cache.missCount }}（{{ hitRate }}）</span>
          <span>单文件缓存上限 {{ formatBytes(Number(cache.maxSingleFileBytes) || 0) }}</span>
        </div>
        <div>
          <button
            v-if="canClearCache"
            type="button"
            class="button"
            :disabled="clearing || cache.blobCount === 0"
            data-testid="storage-cache-clear"
            @click="clearCacheNow"
          >
            {{ clearing ? "正在清空…" : "清空只读缓存" }}
          </button>
        </div>
      </div>

      <template v-if="policyLoaded">
        <label class="os-check-row">
          <input
            v-model="form.sessionCleanupEnabled"
            type="checkbox"
            :disabled="!canEditPolicy || saving"
          />
          <span>启用过期上传会话与孤儿分片自动清理</span>
        </label>
        <label class="os-field">
          <span>触发方式</span>
          <select v-model="form.scheduleKind" :disabled="!canEditPolicy || saving">
            <option value="interval">固定间隔</option>
            <option value="cron">Cron 表达式</option>
          </select>
        </label>
        <div v-if="form.scheduleKind === 'cron'" class="os-field">
          <label for="os-maintenance-cron">Cron 表达式</label>
          <CronExpressionInput
            v-model="form.cronExpression"
            input-id="os-maintenance-cron"
            :time-zone="form.timeZoneId"
            placeholder="0 */30 * * * ?"
            :disabled="!canEditPolicy || saving"
          />
        </div>
        <label v-else class="os-field">
          <span>清理间隔（秒）</span>
          <input
            v-model.number="form.intervalSeconds"
            type="number"
            min="60"
            max="31536000"
            :disabled="!canEditPolicy || saving"
          />
        </label>
        <div class="os-field">
          <label for="os-maintenance-tz">时区标识</label>
          <TimeZoneSelect
            v-model="form.timeZoneId"
            input-id="os-maintenance-tz"
            placeholder="Asia/Shanghai"
            :disabled="!canEditPolicy || saving"
          />
        </div>
      </template>
    </div>
  </FormModal>
</template>
