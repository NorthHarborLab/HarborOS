<script setup lang="ts">
import type {
  DesktopCreateHostBackupInput,
  DesktopHostBackup,
  DesktopHostBackupTargets,
} from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { FolderSearch } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import { initialDraft, prepareBackup } from "../definitions/fields";
import type { BackupDraft } from "../definitions/types";
import PathBrowserModal from "./PathBrowserModal.vue";

const props = defineProps<{
  open: boolean;
  busy: boolean;
  api: DesktopHostBackup;
  databases: string[];
  targets?: DesktopHostBackupTargets;
  maxSourceBytes: number;
  error: string;
}>();
const emit = defineEmits<{
  cancel: [];
  submit: [input: DesktopCreateHostBackupInput];
  reset: [];
}>();

const draft = ref<BackupDraft>({ ...initialDraft, selectedDatabases: [] });
const browsingFor = ref<"source" | "special" | null>(null);
const prepared = computed(() => prepareBackup(draft.value, props.databases.length));
const maxMiB = computed(() => Math.max(1, Math.round(props.maxSourceBytes / (1024 * 1024))));
const mountedDevices = computed(
  () => props.targets?.blockDevices.filter((d) => !!d.mountPoint) ?? [],
);

watch(
  () => props.open,
  (open) => {
    if (open) {
      draft.value = { ...initialDraft, selectedDatabases: [] };
    }
  },
);

function reset() {
  draft.value = { ...initialDraft, selectedDatabases: [] };
  emit("reset");
}

function submit() {
  if (prepared.value.input && !props.busy) emit("submit", prepared.value.input);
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

function toggleDb(name: string, checked: boolean) {
  const next = new Set(draft.value.selectedDatabases);
  if (checked) next.add(name);
  else next.delete(name);
  draft.value.selectedDatabases = [...next];
}
</script>

<template>
  <FormModal
    :open="open"
    title="立即创建 MistyBerry Backup 备份包"
    confirm-text="创建备份包"
    busy-text="正在备份…"
    :busy="busy"
    :confirm-disabled="!prepared.input"
    @reset="reset"
    @cancel="emit('cancel')"
    @confirm="submit"
  >
    <div class="form-grid-2">
      <label class="field">
        备份名称
        <input
          v-model="draft.name"
          maxlength="128"
          placeholder="留空时使用自动生成的标识"
          :disabled="busy"
        />
      </label>
      <label class="field">
        符号链接策略
        <select v-model="draft.symlinkPolicy" :disabled="busy">
          <option value="skip">跳过目录内的符号链接</option>
          <option value="reject">遇到符号链接立即拒绝</option>
        </select>
      </label>

      <div class="field span-2">
        <label class="database-option">
          <input v-model="draft.includeDatabases" type="checkbox" :disabled="busy" />
          在线无锁备份 SQLite 数据库（检测到 {{ databases.length }} 个，不勾选具体库则备份全部）
        </label>
        <div v-if="draft.includeDatabases && databases.length" class="checkbox-row">
          <label v-for="db in databases" :key="db" class="database-option">
            <input
              type="checkbox"
              :checked="draft.selectedDatabases.includes(db)"
              :disabled="busy"
              @change="toggleDb(db, ($event.target as HTMLInputElement).checked)"
            />
            <span class="mono">{{ db }}</span>
          </label>
        </div>
      </div>

      <div class="field">
        <div class="field-inline">
          <span>自定义备份源路径（每行一个绝对路径）</span>
          <button type="button" class="button" :disabled="busy" @click="browsingFor = 'source'">
            <FolderSearch :size="14" />浏览
          </button>
        </div>
        <textarea
          v-model="draft.paths"
          rows="4"
          placeholder="/srv/app/config&#10;/home/hope/notes"
          :disabled="busy"
        />
        <small>合计上限 {{ maxMiB }} MiB，自动拒绝系统伪文件系统与敏感私钥目录。</small>
      </div>

      <label class="field">
        排除规则（可选，每行一条）
        <textarea
          v-model="draft.excludes"
          rows="4"
          placeholder="*.log&#10;node_modules&#10;dist"
          :disabled="busy"
        />
        <small>支持 *、? 通配符及目录片段名匹配。</small>
      </label>

      <label class="field">
        存储目标
        <select v-model="draft.destinationKind" :disabled="busy">
          <option value="local">本地受控备份仓库</option>
          <option value="special-path">U盘 / 特殊目录路径</option>
          <option value="oss">OSS 逻辑桶（MistyBerry.Storage）</option>
          <option value="sftp">SFTP 远端主机（MistyBerry Terminal）</option>
        </select>
      </label>

      <label class="field">
        加密方式
        <select v-model="draft.encryptionMode" :disabled="busy">
          <option value="none">不加密（.tar.gz）</option>
          <option value="password">手动密码加密（.hbk · AES-256-GCM）</option>
          <option value="tpm2" :disabled="!targets?.tpmAvailable">
            硬件 TPM 2.0 加密{{ targets?.tpmAvailable ? "" : "（当前设备不可用）" }}
          </option>
        </select>
      </label>

      <template v-if="draft.destinationKind === 'special-path'">
        <label class="field">
          选择已挂载设备（可选）
          <select v-model="draft.targetDeviceId" :disabled="busy">
            <option value="">不绑定设备，使用绝对目录</option>
            <option
              v-for="dev in mountedDevices"
              :key="dev.devicePath"
              :value="dev.deviceIds[0] || dev.usbId || dev.filesystemUuid || dev.devicePath"
            >
              {{ dev.label || dev.model || dev.devicePath }} ({{ dev.mountPoint }})
            </option>
          </select>
        </label>
        <div class="field">
          <div class="field-inline">
            <span>{{ draft.targetDeviceId ? "设备内子目录" : "特殊目标绝对目录" }}</span>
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
            :placeholder="draft.targetDeviceId ? 'mistyberry-backups' : '/mnt/usb-backup/mistyberry'"
            :disabled="busy"
          />
        </div>
      </template>

      <label v-if="draft.destinationKind === 'oss'" class="field span-2">
        目标对象存储逻辑桶
        <select v-model="draft.ossBucketKey" :disabled="busy">
          <option value="">请选择已启用的逻辑桶</option>
          <option v-for="b in targets?.ossBuckets ?? []" :key="b.bucketKey" :value="b.bucketKey">
            {{ b.name }} ({{ b.bucketKey }} · {{ b.profileName }})
          </option>
        </select>
      </label>

      <template v-if="draft.destinationKind === 'sftp'">
        <label class="field">
          SFTP 远程主机（须已钉扎指纹）
          <select v-model="draft.sftpRemoteHostId" :disabled="busy">
            <option value="">请选择远程主机</option>
            <option
              v-for="h in targets?.sftpHosts ?? []"
              :key="h.id"
              :value="h.id"
              :disabled="!h.fingerprintPinned"
            >
              {{ h.name }} ({{ h.username }}@{{ h.host }}:{{ h.port }}){{
                h.fingerprintPinned ? "" : " [未钉扎]"
              }}
            </option>
          </select>
        </label>
        <label class="field">
          远端 SFTP 目录
          <input v-model="draft.targetPath" placeholder="/var/backups/mistyberry" :disabled="busy" />
        </label>
      </template>

      <label v-if="draft.encryptionMode === 'password'" class="field span-2">
        手动加密密码（至少 8 个字符，服务端不保存明文）
        <input
          v-model="draft.password"
          type="password"
          autocomplete="new-password"
          placeholder="请妥善保存，遗失无法恢复"
          :disabled="busy"
        />
      </label>

      <label class="field span-2">
        自动保留最近 N 份手动备份（可选）
        <input
          v-model.number="draft.keep"
          type="number"
          min="1"
          max="2147483647"
          step="1"
          placeholder="留空保留全部"
          :disabled="busy"
        />
        <small v-if="draft.keep !== ''" class="warning">
          创建成功后将自动清理超出保留份数的同目标手动旧备份，删除后无法恢复。
        </small>
      </label>

      <div v-if="prepared.error || error" role="alert" class="span-2">
        {{ prepared.error || error }}
      </div>
    </div>
  </FormModal>

  <PathBrowserModal
    :open="browsingFor !== null"
    :api="api"
    :title="browsingFor === 'special' ? '选择备份写入目录' : '选择备份源路径'"
    @cancel="browsingFor = null"
    @select="onPathPicked"
  />
</template>
