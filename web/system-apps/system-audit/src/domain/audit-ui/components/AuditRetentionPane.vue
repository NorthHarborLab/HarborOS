<script setup lang="ts">
import type { DesktopAuditSettings } from "@mistyberry/desktop-sdk";
import AuditScheduleCard from "./AuditScheduleCard.vue";
import CronExpressionInput from "@mistyberry/desktop-sdk/ui/CronExpressionInput.vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import TimeZoneSelect from "@mistyberry/desktop-sdk/ui/TimeZoneSelect.vue";
import { RefreshCw, Settings2, Trash2 } from "lucide-vue-next";
import type { useToastFeedback } from "@mistyberry/desktop-sdk/ui/useToastFeedback";
import { computed, onBeforeUnmount, onMounted, reactive, ref, watch } from "vue";
import { errorMessage, errorStatus } from "../api";
import {
  auditSettingsPatch,
  settingsDraft,
  validateAuditSettings,
  type AuditSettingsWriter,
} from "../definitions/settings";
import type { AuditDesktopClient } from "../useAuditManagement";

const props = defineProps<{
  client: AuditDesktopClient;
  ready: boolean;
  canRead: boolean;
  canEdit: boolean;
  canCleanup: boolean;
  toast: ReturnType<typeof useToastFeedback>;
}>();

const emit = defineEmits<{
  revokeAccess: [];
}>();

const error = props.toast.feedback("error");
const loading = ref(false);
const saving = ref(false);
const editorOpen = ref(false);
const cleanupConfirm = ref(false);
const lastStatusSummary = ref("");
const settings = ref<DesktopAuditSettings>({ editableFields: [], canCleanup: false });
const writer: AuditSettingsWriter = props.client.foundationAdmin;
const draft = reactive(settingsDraft({}));
let snapshot = settingsDraft({});
let revision = 0;

const editableFields = computed(() => (props.canEdit ? settings.value.editableFields : []));
const validationError = computed(() => validateAuditSettings(draft, editableFields.value));
const canEditRetention = computed(() => editableFields.value.includes("retentionDays"));
const canEditExport = computed(() => editableFields.value.includes("exportMaxRows"));
const canRunCleanup = computed(() => settings.value.canCleanup && props.canCleanup);
const retentionVisible = computed(() => settings.value.retentionDays !== undefined);

function openEditor(): void {
  props.toast.dismiss();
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
    error.value = errorMessage(caught);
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
  if (saving.value || loading.value || validationError.value) return;
  const patch = auditSettingsPatch(draft, editableFields.value);
  if (!patch) return;
  saving.value = true;
  try {
    await writer.updateAuditSettings(patch);
    lastStatusSummary.value = "审计配置已保存";
    editorOpen.value = false;
    await loadSettings();
  } catch (caught) {
    error.value =
      errorStatus(caught) === 409 ? "审计配置已变化，请刷新后重试" : errorMessage(caught);
    if (errorStatus(caught) === 403) {
      editorOpen.value = false;
      await loadSettings();
    }
  } finally {
    saving.value = false;
  }
}

async function runCleanup(): Promise<void> {
  if (saving.value || !canRunCleanup.value) return;
  saving.value = true;
  try {
    const result = await props.client.foundationAdmin.cleanupAudit();
    lastStatusSummary.value = `已清理 ${result.eventsRemoved} 条事件和 ${result.exportsRemoved} 份导出`;
    cleanupConfirm.value = false;
  } catch (caught) {
    error.value =
      errorStatus(caught) === 409 ? "清理任务正在执行，请稍后重试" : errorMessage(caught);
    if (errorStatus(caught) === 403) {
      cleanupConfirm.value = false;
      await loadSettings();
    }
  } finally {
    saving.value = false;
  }
}

onMounted(loadSettings);
onBeforeUnmount(() => {
  revision++;
});
watch(
  () => [props.ready, props.canRead, props.canEdit, props.canCleanup],
  () => {
    editorOpen.value = false;
    cleanupConfirm.value = false;
    settings.value = { editableFields: [], canCleanup: false };
    lastStatusSummary.value = "";
    void loadSettings();
  },
);
</script>

<template>
  <section class="audit-retention-panel" data-testid="audit-retention-panel">
    <div class="retention-toolbar">
      <span class="retention-note">清理仅回收超过保留期限的审计记录和过期导出。</span>
      <div class="retention-actions">
        <button type="button" class="button" :disabled="loading || saving" @click="loadSettings">
          <RefreshCw :size="14" />刷新
        </button>
        <button
          v-if="canEdit && settings.editableFields.length > 0"
          type="button"
          class="button primary"
          data-testid="edit-audit-settings"
          :disabled="loading || saving"
          @click="openEditor"
        >
          <Settings2 :size="14" />编辑配置
        </button>
        <button
          v-if="canRunCleanup"
          type="button"
          class="button danger"
          data-testid="cleanup-audit-settings"
          :disabled="loading || saving"
          @click="cleanupConfirm = true"
        >
          <Trash2 :size="14" />立即清理
        </button>
      </div>
    </div>
    <div v-if="lastStatusSummary" class="retention-status-banner" role="status">
      {{ lastStatusSummary }}
    </div>
    <div class="retention-cards" :aria-busy="loading">
      <article class="retention-card">
        <header>
          <h2>审计记录保留期限</h2>
          <strong>{{ retentionVisible ? `${settings.retentionDays} 天` : "无权查看" }}</strong>
        </header>
        <small>超过保留期限的审计事件和过期导出文件将分批回收。</small>
      </article>
      <article class="retention-card">
        <header>
          <h2>投递历史保留期限</h2>
          <strong>{{
            retentionVisible && settings.deliveryHistoryRetentionDays !== undefined
              ? `${settings.deliveryHistoryRetentionDays} 天`
              : "无权查看"
          }}</strong>
        </header>
        <small>日分区维护时清理到期的投递历史，保留仍需投递或确认的记录。</small>
      </article>
      <article class="retention-card">
        <header>
          <h2>单次导出最大行数</h2>
          <strong>{{
            settings.exportMaxRows === undefined ? "无权查看" : `${settings.exportMaxRows} 行`
          }}</strong>
        </header>
        <small>导出结果超过上限时，请缩小时间范围或增加筛选条件。</small>
      </article>
      <AuditScheduleCard
        title="自动保留清理调度"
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
        title="日分区与投递归档维护"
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
      :confirm-disabled="Boolean(validationError)"
      title="编辑审计配置"
      confirm-text="保存"
      @cancel="editorOpen = false"
      @reset="Object.assign(draft, snapshot)"
      @confirm="submitRetention"
    >
      <div class="retention-form-grid desktop-form-grid">
        <template v-if="canEditRetention">
          <label class="field">
            <span>审计保留天数</span>
            <input
              v-model.number="draft.retentionDays"
              name="retentionDays"
              type="number"
              required
              min="1"
              max="3650"
              step="1"
              aria-label="保留天数"
            />
            <small class="field-hint">范围：1 至 3650 天</small>
          </label>
          <label class="field">
            <span>投递历史保留天数</span>
            <input
              v-model.number="draft.deliveryHistoryRetentionDays"
              name="deliveryHistoryRetentionDays"
              type="number"
              required
              min="1"
              max="3650"
              aria-label="投递历史保留天数"
            />
          </label>
        </template>
        <label v-if="canEditExport" class="field">
          <span>导出最大行数</span>
          <input
            v-model.number="draft.exportMaxRows"
            name="exportMaxRows"
            type="number"
            required
            min="1"
            max="10000"
            step="1"
            aria-label="导出最大行数"
          />
          <small class="field-hint">范围：1 至 10000 行</small>
        </label>
        <template v-if="canEditRetention">
          <label class="switch-row">
            <input v-model="draft.autoCleanupEnabled" name="autoCleanupEnabled" type="checkbox" />
            <span>启用自动保留清理</span>
          </label>
          <label class="switch-row">
            <input v-model="draft.partitionsEnabled" name="partitionsEnabled" type="checkbox" />
            <span>启用日分区自动维护</span>
          </label>
          <label class="field">
            <span>清理触发方式</span>
            <select v-model="draft.cleanupScheduleKind" name="cleanupScheduleKind">
              <option value="cron">Cron 表达式</option>
              <option value="interval">固定间隔</option>
            </select>
          </label>
          <div v-if="draft.cleanupScheduleKind === 'cron'" class="field span-2">
            <label for="audit-cleanup-cron">清理 Cron 表达式</label>
            <CronExpressionInput
              v-model="draft.cleanupCronExpression"
              name="cleanupCronExpression"
              input-id="audit-cleanup-cron"
              :time-zone="draft.timeZoneId"
              placeholder="0 20 3 * * ?"
            />
          </div>
          <label v-else class="field">
            <span>清理间隔（秒）</span>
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
            <span>分区触发方式</span>
            <select v-model="draft.partitionScheduleKind" name="partitionScheduleKind">
              <option value="cron">Cron 表达式</option>
              <option value="interval">固定间隔</option>
            </select>
          </label>
          <div v-if="draft.partitionScheduleKind === 'cron'" class="field span-2">
            <label for="audit-partition-cron">分区 Cron 表达式</label>
            <CronExpressionInput
              v-model="draft.partitionCronExpression"
              name="partitionCronExpression"
              input-id="audit-partition-cron"
              :time-zone="draft.timeZoneId"
              placeholder="0 10 2 * * ?"
            />
          </div>
          <label v-else class="field">
            <span>分区间隔（秒）</span>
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
            <label for="audit-timezone">调度时区</label>
            <TimeZoneSelect
              v-model="draft.timeZoneId"
              name="timeZoneId"
              input-id="audit-timezone"
              placeholder="Asia/Shanghai"
            />
          </div>
        </template>
        <small v-if="validationError" role="alert" class="field-error span-2">{{
          validationError
        }}</small>
      </div>
    </FormModal>

    <FormModal
      class="audit-cleanup-dialog"
      :open="cleanupConfirm"
      :busy="saving"
      :maximizable="false"
      :show-reset="false"
      title="确认清理过期数据"
      confirm-text="确认清理"
      initial-focus="cancel"
      @cancel="cleanupConfirm = false"
      @confirm="runCleanup"
    >
      <p class="confirm-copy">将按服务端单次批次上限立即清理已超过保留期限的审计事件与导出记录。</p>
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
.retention-form-grid .switch-row {
  display: inline-flex;
  align-items: center;
  gap: 8px;
  font-size: 13px;
  justify-content: flex-start;
  white-space: nowrap;
  cursor: pointer;
}
.retention-form-grid .switch-row input {
  flex: none;
  width: 18px;
  height: 18px;
  margin: 0;
  accent-color: var(--accent);
}
</style>
