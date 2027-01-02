<script setup lang="ts">
import type {
  DesktopStorageBucket,
  DesktopStorageBucketCreate,
  DesktopStorageBucketDefaultAccess,
  DesktopStorageBucketUpdate,
  DesktopStorageProfile,
} from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, reactive, ref, watch } from "vue";
import { bytesToMiB, mibToByteString } from "../format";

const props = defineProps<{
  open: boolean;
  editing: DesktopStorageBucket | null;
  profiles: DesktopStorageProfile[];
  busy: boolean;
  error: string;
}>();

const emit = defineEmits<{
  cancel: [];
  saveCreate: [input: DesktopStorageBucketCreate];
  saveUpdate: [id: string, input: DesktopStorageBucketUpdate];
}>();

const form = reactive({
  key: "",
  name: "",
  description: "",
  profileName: "",
  maxFileMiB: 256,
  defaultGrantSeconds: 300,
  maximumGrantSeconds: 3600,
  defaultAccess: "private" as DesktopStorageBucketDefaultAccess,
  allowBackupTarget: false,
  enabled: true,
});
const snapshot = ref("");

const isEdit = computed(() => props.editing !== null);
const valid = computed(
  () =>
    (isEdit.value || /^[a-z0-9][a-z0-9-]{1,79}$/.test(form.key.trim())) &&
    form.name.trim().length > 0 &&
    form.profileName.trim().length > 0 &&
    form.maxFileMiB >= 1 &&
    form.maxFileMiB <= 5120 &&
    form.defaultGrantSeconds >= 1 &&
    form.maximumGrantSeconds >= form.defaultGrantSeconds &&
    form.maximumGrantSeconds <= 86_400,
);

function resetFromProps() {
  if (props.editing) {
    form.key = props.editing.key;
    form.name = props.editing.name;
    form.description = props.editing.description ?? "";
    form.profileName = props.editing.profileName;
    form.maxFileMiB = bytesToMiB(props.editing.maxFileBytes);
    form.defaultGrantSeconds = props.editing.defaultGrantSeconds;
    form.maximumGrantSeconds = props.editing.maximumGrantSeconds;
    form.defaultAccess = props.editing.defaultAccess;
    form.allowBackupTarget = props.editing.allowBackupTarget;
    form.enabled = props.editing.enabled;
  } else {
    form.key = "";
    form.name = "";
    form.description = "";
    form.profileName = props.profiles[0]?.name ?? "";
    form.maxFileMiB = 256;
    form.defaultGrantSeconds = 300;
    form.maximumGrantSeconds = 3600;
    form.defaultAccess = "private";
    form.allowBackupTarget = false;
    form.enabled = true;
  }
  snapshot.value = JSON.stringify(form);
}

watch(
  () => [props.open, props.editing, props.profiles.length],
  ([isOpen]) => {
    if (isOpen) resetFromProps();
  },
  { immediate: true },
);

function reset() {
  if (snapshot.value) Object.assign(form, JSON.parse(snapshot.value));
}

function submit() {
  if (!valid.value || props.busy) return;
  const common = {
    name: form.name.trim(),
    description: form.description.trim() || null,
    profileName: form.profileName.trim(),
    maxFileBytes: mibToByteString(form.maxFileMiB),
    defaultGrantSeconds: Math.round(form.defaultGrantSeconds),
    maximumGrantSeconds: Math.round(form.maximumGrantSeconds),
    defaultAccess: form.defaultAccess,
    allowBackupTarget: form.allowBackupTarget,
    enabled: form.enabled,
  };
  if (props.editing) {
    emit("saveUpdate", props.editing.id, { ...common, version: props.editing.version });
  } else {
    emit("saveCreate", { ...common, key: form.key.trim() });
  }
}
</script>

<template>
  <FormModal
    :open="open"
    :title="isEdit ? `编辑逻辑桶 · ${editing?.key}` : '新建逻辑桶'"
    :busy="busy"
    :confirm-disabled="!valid"
    :confirm-text="isEdit ? '保存更改' : '创建逻辑桶'"
    :draft-error="error"
    @cancel="emit('cancel')"
    @reset="reset"
    @confirm="submit"
  >
    <div class="os-form-stack">
      <div class="os-form-grid">
        <label class="os-field">
          <span>逻辑桶代码（小写字母、数字与连字符）</span>
          <input
            v-model="form.key"
            type="text"
            placeholder="例如：team-archive"
            maxlength="80"
            :disabled="isEdit || busy"
            data-testid="bucket-key-input"
            required
          />
        </label>
        <label class="os-field">
          <span>显示名称</span>
          <input
            v-model="form.name"
            type="text"
            placeholder="例如：团队归档"
            maxlength="120"
            :disabled="busy"
            data-testid="bucket-name-input"
            required
          />
        </label>
      </div>

      <label class="os-field">
        <span>用途说明（可选）</span>
        <textarea
          v-model="form.description"
          rows="2"
          maxlength="300"
          placeholder="简要说明该逻辑桶的业务归属与用途，将在 MistyBerry File 与逻辑桶选择器中展示"
          :disabled="busy"
        />
      </label>

      <div class="os-form-grid">
        <label class="os-field">
          <span>底层存储供应商</span>
          <select v-model="form.profileName" :disabled="busy" data-testid="bucket-profile-select">
            <option v-if="!profiles.length" value="" disabled>请先配置已启用的存储供应商</option>
            <option v-for="profile in profiles" :key="profile.name" :value="profile.name">
              {{ profile.name }} ({{ profile.provider }})
            </option>
          </select>
        </label>
        <label class="os-field">
          <span>单文件上限（MiB，最高 5120）</span>
          <input
            v-model.number="form.maxFileMiB"
            type="number"
            min="1"
            max="5120"
            :disabled="busy"
          />
        </label>
      </div>

      <label class="os-field">
        <span>默认访问策略</span>
        <select v-model="form.defaultAccess" :disabled="busy" data-testid="bucket-default-access">
          <option value="private">仅显式授权用户可见（私有）</option>
          <option value="all-users-read">全员默认只读（可为特定用户额外授予写/删或拒绝）</option>
        </select>
      </label>

      <div class="os-form-grid">
        <label class="os-check-row">
          <input v-model="form.allowBackupTarget" type="checkbox" :disabled="busy" />
          <span>允许 MistyBerry Backup 选为备份目标</span>
        </label>
        <label class="os-check-row">
          <input v-model="form.enabled" type="checkbox" :disabled="busy" />
          <span>启用逻辑桶</span>
        </label>
      </div>

      <details class="os-advanced">
        <summary>高级设置（分享链接与临时授权有效期）</summary>
        <div class="os-form-grid os-advanced-body">
          <label class="os-field">
            <span>默认有效期（秒）</span>
            <input
              v-model.number="form.defaultGrantSeconds"
              type="number"
              min="1"
              max="86400"
              :disabled="busy"
            />
          </label>
          <label class="os-field">
            <span>最大有效期（秒）</span>
            <input
              v-model.number="form.maximumGrantSeconds"
              type="number"
              min="1"
              max="86400"
              :disabled="busy"
            />
          </label>
        </div>
      </details>

      <p v-if="!isEdit" class="os-hint">
        创建成功后将自动为您授予该逻辑桶的完全控制权（读写并可删除），随后可在「用户权限」中为其他成员分配权限。
      </p>
    </div>
  </FormModal>
</template>
