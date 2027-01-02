<script setup lang="ts">
import {
  AppPageTransition,
  isValidIanaTimeZone,
  validateCronExpression,
  type DesktopDevMaintenanceSettingsUpdate,
  type DesktopDevWorkbench,
} from "@mistyberry/desktop-sdk";
import CronExpressionInput from "@mistyberry/desktop-sdk/ui/CronExpressionInput.vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import TimeZoneSelect from "@mistyberry/desktop-sdk/ui/TimeZoneSelect.vue";
import { defaultCommitPrompt, edges, labels, type WorkspaceState } from "@mistyberry/dev-editor/layout";
import { RotateCcw } from "lucide-vue-next";
import { computed, reactive, ref, watch } from "vue";
import { agentFeedback, tFeedback } from "../agentFeedback";

const props = defineProps<{
  open: boolean;
  api: DesktopDevWorkbench;
  canManage: boolean;
  dock: WorkspaceState;
  settingsNote?: string;
}>();
const emit = defineEmits<{
  close: [];
  saved: [message: string];
  restoreDefault: [];
  clearWorkspaceSettings: [];
}>();

const activeTab = ref<"workspace" | "maintenance">("workspace");
const loading = ref(false);
const saving = ref(false);
const runtimeInfo = ref("");
const form = reactive<DesktopDevMaintenanceSettingsUpdate>({
  goalScheduleEnabled: true,
  goalScheduleIntervalSeconds: 30,
  attachmentCleanupEnabled: true,
  attachmentCleanupIntervalSeconds: 3600,
  partitionsEnabled: true,
  deliveryHistoryRetentionDays: 90,
  partitionScheduleKind: "cron",
  partitionIntervalSeconds: 21600,
  partitionCronExpression: "0 30 2 * * ?",
  timeZoneId: "Asia/Shanghai",
  revision: null,
});
const snapshot = ref("");

const workspaceSettings = computed(() => props.dock.settings.value);
const viewRows = computed(() =>
  props.dock.views.flatMap((view) => {
    const draft = props.dock.settings.value?.views[view.id];
    return draft ? [{ view, draft }] : [];
  }),
);

async function load() {
  loading.value = true;
  try {
    const data = await props.api.maintenanceSettings();
    form.goalScheduleEnabled = data.goalScheduleEnabled;
    form.goalScheduleIntervalSeconds = data.goalScheduleIntervalSeconds;
    form.attachmentCleanupEnabled = data.attachmentCleanupEnabled;
    form.attachmentCleanupIntervalSeconds = data.attachmentCleanupIntervalSeconds;
    form.partitionsEnabled = data.partitionsEnabled;
    form.deliveryHistoryRetentionDays = data.deliveryHistoryRetentionDays;
    form.partitionScheduleKind = data.partitionScheduleKind;
    form.partitionIntervalSeconds = data.partitionIntervalSeconds;
    form.partitionCronExpression = data.partitionCronExpression ?? "0 30 2 * * ?";
    form.timeZoneId = data.timeZoneId;
    form.revision = data.revision;
    snapshot.value = JSON.stringify(form);
    runtimeInfo.value = `目标预约：${data.goalLastStatus ?? "未执行"} · 附件清理：${data.attachmentLastStatus ?? "未执行"} · 日分区：${data.partitionLastStatus ?? "未执行"}`;
  } catch (cause) {
    void agentFeedback.notifyError(cause, tFeedback("maintenanceLoadFailed"));
  } finally {
    loading.value = false;
  }
}

watch(
  () => props.dock.persistenceError.value,
  (val) => {
    if (val) void agentFeedback.tip.error(val);
  },
);

watch(
  () => props.open,
  (open) => {
    if (open) {
      props.dock.openSettings();
      void load();
    } else {
      emit("clearWorkspaceSettings");
    }
  },
);

function restoreDefaultLayout() {
  emit("restoreDefault");
}

function reset() {
  if (activeTab.value === "workspace") {
    props.dock.openSettings();
    return;
  }
  if (snapshot.value) Object.assign(form, JSON.parse(snapshot.value));
}

function close() {
  emit("clearWorkspaceSettings");
  emit("close");
}

const valid = computed(
  () =>
    isValidIanaTimeZone(form.timeZoneId) &&
    (form.partitionScheduleKind !== "cron" ||
      validateCronExpression(form.partitionCronExpression).valid) &&
    form.goalScheduleIntervalSeconds >= 5 &&
    form.goalScheduleIntervalSeconds <= 3600 &&
    form.attachmentCleanupIntervalSeconds >= 60 &&
    form.attachmentCleanupIntervalSeconds <= 86400 &&
    form.deliveryHistoryRetentionDays >= 1 &&
    form.deliveryHistoryRetentionDays <= 3650,
);

async function submit() {
  if (activeTab.value === "workspace") {
    props.dock.saveSettings();
    emit("close");
    return;
  }
  if (!props.canManage || !valid.value || saving.value) return;
  saving.value = true;
  try {
    await props.api.updateMaintenanceSettings({
      ...form,
      partitionCronExpression:
        form.partitionScheduleKind === "cron" ? form.partitionCronExpression?.trim() || null : null,
      timeZoneId: form.timeZoneId.trim(),
    });
    emit("clearWorkspaceSettings");
    emit("saved", tFeedback("maintenanceSaved"));
    emit("close");
  } catch (cause) {
    void agentFeedback.notifyError(cause, tFeedback("maintenanceSaveFailed"));
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <FormModal
    :open="open"
    title="工作区与后台任务设置"
    :confirm-text="activeTab === 'workspace' ? '应用' : '保存配置'"
    :busy="activeTab === 'maintenance' && (loading || saving)"
    :confirm-disabled="activeTab === 'maintenance' && (!canManage || !valid || loading)"
    @cancel="close"
    @reset="reset"
    @confirm="submit"
  >
    <div class="settings-shell">
      <div class="settings-tabs" role="tablist" aria-label="设置分类">
        <button
          type="button"
          role="tab"
          class="settings-tab"
          :class="{ active: activeTab === 'workspace' }"
          :aria-selected="activeTab === 'workspace'"
          @click="activeTab = 'workspace'"
        >
          工作区与视图
        </button>
        <button
          type="button"
          role="tab"
          class="settings-tab"
          :class="{ active: activeTab === 'maintenance' }"
          :aria-selected="activeTab === 'maintenance'"
          @click="activeTab = 'maintenance'"
        >
          后台自动任务
        </button>
      </div>

      <AppPageTransition :page-key="activeTab" direction="horizontal">
        <div v-if="activeTab === 'workspace' && workspaceSettings" class="hw-settings">
          <div class="hw-settings-intro">
            <span>勾选要显示的视图，拖动活动栏图标可排序或换边</span>
            <button type="button" class="button" @click="restoreDefaultLayout">
              <RotateCcw :size="14" />恢复默认布局
            </button>
          </div>
          <div class="hw-options">
            <div class="hw-setting">
              <label>
                <input
                  v-model="workspaceSettings.explorer.showIgnored"
                  class="square-switch-input"
                  type="checkbox"
                />
                显示忽略项
              </label>
            </div>
            <div class="hw-setting">
              <label>
                <input
                  v-model="workspaceSettings.explorer.gitColors"
                  class="square-switch-input"
                  type="checkbox"
                />
                按 Git 状态着色
              </label>
            </div>
          </div>
          <div v-if="dock.enabled('git')" class="hw-commit-settings">
            <label>
              提交消息 AI
              <select v-model="workspaceSettings.commit.engine" aria-label="提交消息 AI">
                <option value="codex">Codex</option>
                <option value="agy">Antigravity</option>
                <option value="custom">自定义 AI</option>
              </select>
            </label>
            <label>
              提交消息提示词
              <textarea
                v-model="workspaceSettings.commit.prompt"
                maxlength="2000"
                rows="3"
                :placeholder="defaultCommitPrompt"
                aria-label="提交消息提示词"
              />
            </label>
          </div>
          <p v-if="settingsNote" class="hw-note">{{ settingsNote }}</p>
          <div class="hw-options">
            <div v-for="{ view, draft } in viewRows" :key="view.id" class="hw-setting">
              <label>
                <input v-model="draft.enabled" class="square-switch-input" type="checkbox" />
                <component :is="view.icon" :size="16" />
                {{ view.label }}
              </label>
              <select
                v-model="draft.edge"
                :aria-label="view.label + '停靠位置'"
                :disabled="!draft.enabled"
              >
                <option v-for="edge in edges" :key="edge" :value="edge">{{ labels[edge] }}</option>
              </select>
            </div>
          </div>
        </div>

        <div v-else-if="activeTab === 'maintenance'" class="maintenance-grid">
          <label class="switch-row">
            <input
              v-model="form.goalScheduleEnabled"
              class="square-switch-input"
              type="checkbox"
              :disabled="!canManage || saving"
            />
            <span>启用目标预约自动巡检</span>
          </label>
          <label class="switch-row">
            <input
              v-model="form.attachmentCleanupEnabled"
              class="square-switch-input"
              type="checkbox"
              :disabled="!canManage || saving"
            />
            <span>启用过期聊天附件清理</span>
          </label>
          <label class="field">
            <span>目标预约检查间隔（秒）</span>
            <input
              v-model.number="form.goalScheduleIntervalSeconds"
              type="number"
              min="5"
              max="3600"
              :disabled="!canManage || saving"
            />
          </label>
          <label class="field">
            <span>附件清理间隔（秒）</span>
            <input
              v-model.number="form.attachmentCleanupIntervalSeconds"
              type="number"
              min="60"
              max="86400"
              :disabled="!canManage || saving"
            />
          </label>

          <label class="switch-row span-2">
            <input
              v-model="form.partitionsEnabled"
              class="square-switch-input"
              type="checkbox"
              :disabled="!canManage || saving"
            />
            <span>启用研发服务日分区与 Outbox 投递归档维护</span>
          </label>
          <label class="field">
            <span>投递历史保留天数</span>
            <input
              v-model.number="form.deliveryHistoryRetentionDays"
              type="number"
              min="1"
              max="3650"
              :disabled="!canManage || saving"
            />
          </label>
          <label class="field">
            <span>分区维护触发方式</span>
            <select v-model="form.partitionScheduleKind" :disabled="!canManage || saving">
              <option value="cron">Cron 表达式</option>
              <option value="interval">固定间隔</option>
            </select>
          </label>
          <div v-if="form.partitionScheduleKind === 'cron'" class="field span-2">
            <label for="dev-partition-cron">分区维护 Cron</label>
            <CronExpressionInput
              v-model="form.partitionCronExpression"
              input-id="dev-partition-cron"
              :time-zone="form.timeZoneId"
              placeholder="0 30 2 * * ?"
              :disabled="!canManage || saving"
            />
          </div>
          <label v-else class="field">
            <span>分区维护间隔（秒）</span>
            <input
              v-model.number="form.partitionIntervalSeconds"
              type="number"
              min="60"
              :disabled="!canManage || saving"
            />
          </label>
          <div class="field span-2">
            <label for="dev-maintenance-timezone">调度时区</label>
            <TimeZoneSelect
              v-model="form.timeZoneId"
              input-id="dev-maintenance-timezone"
              placeholder="Asia/Shanghai"
              :disabled="!canManage || saving"
            />
          </div>
          <p v-if="runtimeInfo" class="runtime-hint span-2">{{ runtimeInfo }}</p>
        </div>
      </AppPageTransition>
    </div>
  </FormModal>
</template>

<style scoped>
.settings-shell {
  display: grid;
  gap: 12px;
}
.settings-tabs {
  display: flex;
  gap: 6px;
  padding-bottom: 8px;
  border-bottom: 1px solid var(--border);
}
.settings-tab {
  min-height: 30px;
  padding: 0 12px;
  color: var(--text-muted);
  background: transparent;
  border: 1px solid transparent;
  border-radius: 4px;
  font-size: 13px;
  cursor: pointer;
}
.settings-tab:hover {
  color: var(--text);
  background: var(--control-hover);
}
.settings-tab.active {
  color: var(--text);
  background: var(--control);
  border-color: var(--border-strong);
  font-weight: 600;
}
.maintenance-grid {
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
  white-space: nowrap;
}
.runtime-hint {
  margin: 0;
  color: var(--text-muted);
  font-size: 12px;
  font-variant-numeric: tabular-nums;
}
@media (max-width: 720px) {
  .maintenance-grid {
    grid-template-columns: minmax(0, 1fr);
  }
}
</style>
