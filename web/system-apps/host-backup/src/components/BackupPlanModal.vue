<script setup lang="ts">
import type {
  DesktopHostBackup,
  DesktopHostBackupPlan,
  DesktopHostBackupTargets,
  DesktopSaveHostBackupPlanInput,
} from "@mistyberry/desktop-sdk";
import CronExpressionInput from "@mistyberry/desktop-sdk/ui/CronExpressionInput.vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import TimeZoneSelect from "@mistyberry/desktop-sdk/ui/TimeZoneSelect.vue";
import { FolderSearch } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import { initialPlanDraft, planToDraft, preparePlan } from "../definitions/fields";
import type { BackupPlanDraft } from "../definitions/types";
import PathBrowserModal from "./PathBrowserModal.vue";

const props = defineProps<{
  open: boolean;
  busy: boolean;
  api: DesktopHostBackup;
  databases: string[];
  targets?: DesktopHostBackupTargets;
  editingPlan?: DesktopHostBackupPlan;
  presetTriggerDeviceId?: string;
  error: string;
}>();
const emit = defineEmits<{
  cancel: [];
  submit: [input: DesktopSaveHostBackupPlanInput, planId: string | null];
}>();

const draft = ref<BackupPlanDraft>({ ...initialPlanDraft, selectedDatabases: [] });
const browsingFor = ref<"source" | "special" | null>(null);
const prepared = computed(() => preparePlan(draft.value));
const mountedDevices = computed(
  () => props.targets?.blockDevices.filter((d) => !!d.mountPoint) ?? [],
);

watch(
  () => props.open,
  (open) => {
    if (!open) return;
    if (props.editingPlan) {
      draft.value = planToDraft(props.editingPlan);
    } else {
      draft.value = {
        ...initialPlanDraft,
        selectedDatabases: [],
        deviceTriggerEnabled: !!props.presetTriggerDeviceId,
        triggerDeviceId: props.presetTriggerDeviceId ?? "",
        targetDeviceId: props.presetTriggerDeviceId ?? "",
        destinationKind: props.presetTriggerDeviceId ? "special-path" : "local",
      };
    }
  },
);

function submit() {
  if (prepared.value.input && !props.busy) {
    emit("submit", prepared.value.input, draft.value.id);
  }
}

function onPathPicked(path: string) {
  if (browsingFor.value === "source") {
    const existing = draft.value.paths.trim();
    draft.value.paths = existing ? `${existing}\n${path}` : path;
  } else if (browsingFor.value === "special") {
    draft.value.targetPath = path;
  }
  browsingFor.value = null;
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
          <label class="database-option">
            <input v-model="draft.guardRequireDeviceOnline" type="checkbox" :disabled="busy" />
            要求目标/触发设备在线已挂载
          </label>
        </div>
      </div>

      <div class="field">
        <div class="field-inline">
          <span>自定义源路径（每行一条）</span>
          <button type="button" class="button" :disabled="busy" @click="browsingFor = 'source'">
            <FolderSearch :size="14" />浏览
          </button>
        </div>
        <textarea v-model="draft.paths" rows="3" placeholder="/srv/app/config" :disabled="busy" />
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
          <option value="special-path">U盘 / 特殊路径</option>
          <option value="oss">OSS 逻辑桶</option>
          <option value="sftp">SFTP 远端主机</option>
        </select>
      </label>

      <label class="field">
        加密模式
        <select v-model="draft.encryptionMode" :disabled="busy">
          <option value="none">不加密</option>
          <option value="password">口令加密（引用密钥库）</option>
          <option value="tpm2" :disabled="!targets?.tpmAvailable">
            硬件 TPM 2.0{{ targets?.tpmAvailable ? "" : "（不可用）" }}
          </option>
        </select>
      </label>

      <template v-if="draft.destinationKind === 'special-path'">
        <label class="field">
          目标设备选择器（by-id / UUID / USB ID）
          <input
            v-model="draft.targetDeviceId"
            list="backup-device-list"
            placeholder="留空则使用绝对路径"
            :disabled="busy"
          />
          <datalist id="backup-device-list">
            <option
              v-for="dev in targets?.blockDevices ?? []"
              :key="dev.devicePath"
              :value="dev.deviceIds[0] || dev.usbId || dev.filesystemUuid || dev.devicePath"
            >
              {{ dev.label || dev.model || dev.devicePath }}
            </option>
          </datalist>
        </label>
        <div class="field">
          <div class="field-inline">
            <span>{{ draft.targetDeviceId ? "设备内子目录" : "绝对目录路径" }}</span>
            <button
              v-if="!draft.targetDeviceId"
              type="button"
              class="button"
              :disabled="busy"
              @click="browsingFor = 'special'"
            >
              <FolderSearch :size="14" />浏览
            </button>
          </div>
          <input
            v-model="draft.targetPath"
            :placeholder="draft.targetDeviceId ? 'mistyberry-backups' : '/mnt/usb/backups'"
            :disabled="busy"
          />
        </div>
      </template>

      <label v-if="draft.destinationKind === 'oss'" class="field span-2">
        目标 OSS 逻辑桶
        <select v-model="draft.ossBucketKey" :disabled="busy">
          <option value="">请选择逻辑桶</option>
          <option v-for="b in targets?.ossBuckets ?? []" :key="b.bucketKey" :value="b.bucketKey">
            {{ b.name }} ({{ b.bucketKey }})
          </option>
        </select>
      </label>

      <template v-if="draft.destinationKind === 'sftp'">
        <label class="field">
          SFTP 远程主机
          <select v-model="draft.sftpRemoteHostId" :disabled="busy">
            <option value="">请选择远程主机</option>
            <option
              v-for="h in targets?.sftpHosts ?? []"
              :key="h.id"
              :value="h.id"
              :disabled="!h.fingerprintPinned"
            >
              {{ h.name }} ({{ h.host }}:{{ h.port }}){{ h.fingerprintPinned ? "" : " [未钉扎]" }}
            </option>
          </select>
        </label>
        <label class="field">
          远端 SFTP 目录
          <input v-model="draft.targetPath" placeholder="/var/backups/mistyberry" :disabled="busy" />
        </label>
      </template>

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
          <label class="database-option">
            <input v-model="draft.deviceTriggerEnabled" type="checkbox" :disabled="busy" />
            设备插入边沿触发
          </label>
          <label class="database-option">
            <input v-model="draft.pathChangeTriggerEnabled" type="checkbox" :disabled="busy" />
            源路径变更静默触发
          </label>
        </div>
      </div>

      <template v-if="draft.scheduleEnabled">
        <div class="field span-2">
          <small
            >保存方案后，定时计划会自动同步至任务中心（仅展示运行状态与历史，请在当前页面修改或停用）。</small
          >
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

      <label v-if="draft.deviceTriggerEnabled" class="field">
        触发设备 ID 选择器（by-id / UUID / USB VID:PID）
        <input
          v-model="draft.triggerDeviceId"
          list="backup-mounted-list"
          placeholder="如 0781:5591 或 usb-SanDisk_..."
          :disabled="busy"
        />
        <datalist id="backup-mounted-list">
          <option
            v-for="dev in mountedDevices"
            :key="dev.devicePath"
            :value="dev.deviceIds[0] || dev.usbId || dev.filesystemUuid || dev.devicePath"
          >
            {{ dev.label || dev.model || dev.devicePath }}
          </option>
        </datalist>
      </label>

      <label v-if="draft.pathChangeTriggerEnabled" class="field">
        路径变更静默窗口（秒）
        <input
          v-model.number="draft.quietWindowSeconds"
          type="number"
          min="1"
          max="86400"
          :disabled="busy"
        />
      </label>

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
        CPU 最高阈值守卫（可选，%）
        <input
          v-model.number="draft.guardMaxCpuPercent"
          type="number"
          min="1"
          max="100"
          placeholder="留空不限制"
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
    :open="browsingFor !== null"
    :api="api"
    :title="browsingFor === 'special' ? '选择备份写入目录' : '选择监控与备份源路径'"
    @cancel="browsingFor = null"
    @select="onPathPicked"
  />
</template>
