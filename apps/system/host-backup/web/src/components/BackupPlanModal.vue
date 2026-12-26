<script setup lang="ts">
import type {
  DesktopHostBackup,
  DesktopHostBackupPlan,
  DesktopHostBackupTargets,
  DesktopSaveHostBackupPlanInput,
} from "@harbor/desktop-sdk";
import CronExpressionInput from "@harbor/desktop-sdk/ui/CronExpressionInput.vue";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import TimeZoneSelect from "@harbor/desktop-sdk/ui/TimeZoneSelect.vue";
import { FolderSearch } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import { initialPlanDraft, planToDraft, preparePlan } from "../definitions/fields";
import type { BackupPlanDraft } from "../definitions/types";
import { t } from "../backupMessages";
import PathBrowserModal from "./PathBrowserModal.vue";

const props = defineProps<{
  open: boolean;
  busy: boolean;
  api: DesktopHostBackup;
  databases: string[];
  targets?: DesktopHostBackupTargets;
  editingPlan?: DesktopHostBackupPlan;
  error: string;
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

function submit() {
  if (prepared.value.input && !props.busy) {
    emit("submit", prepared.value.input, draft.value.id);
  }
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
    :title="draft.id ? '编辑自动备份方案' : '新建自动与条件备份方案'"
    confirm-text="保存方案"
    busy-text="正在保存…"
    :busy="busy"
    :confirm-disabled="!prepared.input"
    @reset="reset"
    @cancel="emit('cancel')"
    @confirm="submit"
  >
    <div class="form-grid-2">
      <label class="field">
        方案名称
        <input
          v-model="draft.name"
          maxlength="128"
          placeholder="例如：每日库与配置异地备份"
          :disabled="busy"
        />
      </label>
      <div class="field" style="justify-content: end">
        <label class="database-option">
          <input v-model="draft.enabled" type="checkbox" :disabled="busy" />
          启用该自动方案
        </label>
      </div>

      <div class="field span-2">
        <div class="checkbox-row">
          <label class="database-option">
            <input v-model="draft.includeDatabases" type="checkbox" :disabled="busy" />
            包含 SQLite 数据库在线快照（{{ databases.length }} 个）
          </label>
        </div>
      </div>

      <div class="field">
        <div class="field-inline">
          <span>自定义源路径（每行一条）</span>
          <button type="button" class="button" :disabled="busy" @click="browsing = true">
            <FolderSearch :size="14" />浏览
          </button>
        </div>
        <textarea v-model="draft.paths" rows="3" placeholder="/srv/app/config" :disabled="busy" />
        <small>{{ t("workspace") }}</small>
      </div>

      <label class="field">
        排除规则（每行一条）
        <textarea
          v-model="draft.excludes"
          rows="3"
          placeholder="*.log&#10;node_modules"
          :disabled="busy"
        />
      </label>

      <label class="field">
        存储目标
        <select v-model="draft.destinationKind" :disabled="busy">
          <option value="local">本地受控备份仓库</option>
        </select>
      </label>

      <label class="field">
        加密模式
        <select v-model="draft.encryptionMode" :disabled="busy">
          <option value="none">{{ t("hostKey") }}</option>
          <option value="password">口令加密（引用密钥库）</option>
        </select>
      </label>

      <label v-if="draft.encryptionMode === 'password'" class="field span-2">
        加密口令密钥引用（密钥库，禁止填明文密码）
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
            启用定时触发
          </label>
        </div>
      </div>

      <template v-if="draft.scheduleEnabled">
        <div class="field span-2">
          <small>{{ t("schedule") }}</small>
        </div>
        <label class="field">
          定时策略类型
          <select v-model="draft.scheduleKind" :disabled="busy">
            <option value="cron">Cron 表达式（5/6 段）</option>
            <option value="interval">固定间隔（分钟）</option>
          </select>
        </label>
        <div v-if="draft.scheduleKind === 'cron'" class="field span-2">
          <label for="backup-plan-cron">Cron 表达式</label>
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
          间隔分钟数
          <input
            v-model.number="draft.intervalMinutes"
            type="number"
            min="1"
            max="525600"
            :disabled="busy"
          />
        </label>
        <div class="field span-2">
          <label for="backup-plan-timezone">时区标识</label>
          <TimeZoneSelect
            v-model="draft.timeZoneId"
            input-id="backup-plan-timezone"
            placeholder="UTC 或 Asia/Shanghai"
            :disabled="busy"
          />
        </div>
      </template>

      <label class="field">
        自动触发冷却期（秒）
        <input
          v-model.number="draft.cooldownSeconds"
          type="number"
          min="0"
          max="604800"
          :disabled="busy"
        />
      </label>

      <label class="field">
        自动保留最新份数
        <input
          v-model.number="draft.retentionKeepLatest"
          type="number"
          min="1"
          max="2147483647"
          placeholder="留空保留全部"
          :disabled="busy"
        />
      </label>

      <label class="field">
        最小可用空间守卫（可选，MiB）
        <input
          v-model.number="draft.guardMinFreeSpaceMiB"
          type="number"
          min="1"
          placeholder="留空不限制"
          :disabled="busy"
        />
      </label>

      <div v-if="prepared.error || error" role="alert" class="span-2">
        {{ prepared.error || error }}
      </div>
    </div>
  </FormModal>

  <PathBrowserModal
    :open="browsing"
    :api="api"
    title="选择备份源路径"
    @cancel="browsing = false"
    @select="onPathPicked"
  />
</template>
