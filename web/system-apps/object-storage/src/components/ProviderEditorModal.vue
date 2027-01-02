<script setup lang="ts">
import type {
  DesktopStorageProvider,
  DesktopStorageProviderAccessMode,
  DesktopStorageProviderCreate,
  DesktopStorageProviderKind,
  DesktopStorageProviderUpdate,
} from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, reactive, ref, watch } from "vue";

const props = defineProps<{
  open: boolean;
  editing: DesktopStorageProvider | null;
  secretRecords: string[];
  canReadSecrets: boolean;
  busy: boolean;
  error: string;
}>();

const emit = defineEmits<{
  cancel: [];
  saveCreate: [input: DesktopStorageProviderCreate];
  saveUpdate: [id: string, input: DesktopStorageProviderUpdate];
}>();

const form = reactive({
  key: "",
  name: "",
  kind: "s3-compatible" as DesktopStorageProviderKind,
  endpoint: "",
  region: "auto",
  bucket: "",
  rootPath: "/data/storage",
  forcePathStyle: true,
  accessMode: "private" as DesktopStorageProviderAccessMode,
  secretReference: "",
  enabled: true,
});
const snapshot = ref("");

const isEdit = computed(() => props.editing !== null);
const isLocal = computed(() => form.kind === "local");
const needsEndpoint = computed(
  () => form.kind === "s3-compatible" || form.kind === "cloudflare-r2",
);

const valid = computed(() => {
  if (!isEdit.value && !/^[A-Za-z0-9_-]{2,100}$/.test(form.key.trim())) return false;
  if (!form.name.trim()) return false;
  if (isLocal.value) {
    return form.rootPath.trim().startsWith("/");
  }
  if (!form.region.trim() || !form.bucket.trim()) return false;
  if (needsEndpoint.value && !form.endpoint.trim().startsWith("https://")) return false;
  if (!isEdit.value && !form.secretReference.trim()) return false;
  return true;
});

function resetFromProps() {
  if (props.editing) {
    form.key = props.editing.key;
    form.name = props.editing.name;
    form.kind = props.editing.kind;
    form.endpoint = props.editing.endpoint ?? "";
    form.region = props.editing.region ?? "";
    form.bucket = props.editing.bucket ?? "";
    form.rootPath = props.editing.rootPath ?? "/data/storage";
    form.forcePathStyle = props.editing.forcePathStyle;
    form.accessMode = props.editing.accessMode;
    form.secretReference = props.editing.secretReference ?? "";
    form.enabled = props.editing.enabled;
  } else {
    form.key = "";
    form.name = "";
    form.kind = "s3-compatible";
    form.endpoint = "";
    form.region = "auto";
    form.bucket = "";
    form.rootPath = "/data/storage";
    form.forcePathStyle = true;
    form.accessMode = "private";
    form.secretReference = "";
    form.enabled = true;
  }
  snapshot.value = JSON.stringify(form);
}

watch(
  () => [props.open, props.editing],
  ([isOpen]) => {
    if (isOpen) resetFromProps();
  },
  { immediate: true },
);

function onKindChange() {
  if (form.kind === "local") {
    form.accessMode = "private";
    form.forcePathStyle = true;
  } else if (form.kind === "cloudflare-r2" && !form.region) {
    form.region = "auto";
  }
}

function reset() {
  if (snapshot.value) Object.assign(form, JSON.parse(snapshot.value));
}

function submit() {
  if (!valid.value || props.busy) return;
  const payload = {
    name: form.name.trim(),
    kind: form.kind,
    endpoint: isLocal.value ? null : form.endpoint.trim() || null,
    region: isLocal.value ? null : form.region.trim() || null,
    bucket: isLocal.value ? null : form.bucket.trim() || null,
    rootPath: isLocal.value ? form.rootPath.trim() : null,
    forcePathStyle: isLocal.value ? true : form.forcePathStyle,
    accessMode: isLocal.value ? ("private" as const) : form.accessMode,
    secretReference: isLocal.value ? null : form.secretReference.trim() || null,
    enabled: form.enabled,
  };
  if (props.editing) {
    emit("saveUpdate", props.editing.id, { ...payload, version: props.editing.version });
  } else {
    emit("saveCreate", { ...payload, key: form.key.trim() });
  }
}
</script>

<template>
  <FormModal
    :open="open"
    :title="isEdit ? `编辑存储供应商 · ${editing?.key}` : '新增存储供应商'"
    :busy="busy"
    :confirm-disabled="!valid"
    :confirm-text="isEdit ? '保存更改' : '创建供应商'"
    :draft-error="error"
    @cancel="emit('cancel')"
    @reset="reset"
    @confirm="submit"
  >
    <div class="os-form-stack">
      <div class="os-form-grid">
        <label class="os-field">
          <span>供应商代码</span>
          <input
            v-model="form.key"
            type="text"
            placeholder="例如：r2-main"
            maxlength="100"
            :disabled="isEdit || busy"
            data-testid="provider-key-input"
            required
          />
        </label>
        <label class="os-field">
          <span>显示名称</span>
          <input
            v-model="form.name"
            type="text"
            placeholder="例如：Cloudflare R2 主桶"
            maxlength="120"
            :disabled="busy"
            data-testid="provider-name-input"
            required
          />
        </label>
      </div>

      <div class="os-form-grid">
        <label class="os-field">
          <span>供应商类型</span>
          <select
            v-model="form.kind"
            :disabled="busy"
            data-testid="provider-kind-select"
            @change="onKindChange"
          >
            <option value="local">本地目录（Local）</option>
            <option value="s3-compatible">通用 S3 兼容</option>
            <option value="cloudflare-r2">Cloudflare R2</option>
            <option value="tencent-cos">腾讯云 COS</option>
            <option value="alibaba-oss">阿里云 OSS</option>
          </select>
        </label>
        <label class="os-field">
          <span>访问模式</span>
          <select v-model="form.accessMode" :disabled="busy || isLocal">
            <option value="private">完全私有（Private）</option>
            <option value="public-read">公共读私有写（Public Read）</option>
            <option value="public-read-write">公共读写（Public Read/Write）</option>
          </select>
        </label>
      </div>

      <template v-if="isLocal">
        <label class="os-field">
          <span>本地存储根目录（须位于部署允许根目录内）</span>
          <input
            v-model="form.rootPath"
            type="text"
            placeholder="/data/storage/archive"
            maxlength="500"
            :disabled="busy"
            required
          />
        </label>
      </template>

      <template v-else>
        <div class="os-form-grid">
          <label class="os-field">
            <span>物理存储桶名称</span>
            <input
              v-model="form.bucket"
              type="text"
              placeholder="例如：mistyberry-archive"
              maxlength="100"
              :disabled="busy"
              required
            />
          </label>
          <label class="os-field">
            <span>签名区域（Region）</span>
            <input
              v-model="form.region"
              type="text"
              placeholder="例如：auto / ap-beijing"
              maxlength="100"
              :disabled="busy"
              required
            />
          </label>
        </div>

        <label class="os-field">
          <span>HTTPS 端点{{ needsEndpoint ? "（必填）" : "（留空按区域自动生成）" }}</span>
          <input
            v-model="form.endpoint"
            type="url"
            placeholder="https://<account>.r2.cloudflarestorage.com"
            maxlength="500"
            :disabled="busy"
            :required="needsEndpoint"
          />
        </label>

        <label class="os-field">
          <span>密钥中心记录路径（MistyBerry.Secrets）</span>
          <select
            v-if="canReadSecrets && secretRecords.length"
            v-model="form.secretReference"
            :disabled="busy"
            data-testid="provider-secret-select"
          >
            <option value="" disabled>请选择包含 accessKey 与 secretKey 的密钥记录</option>
            <option v-for="recordPath in secretRecords" :key="recordPath" :value="recordPath">
              {{ recordPath }}
            </option>
          </select>
          <input
            v-else
            v-model="form.secretReference"
            type="text"
            placeholder="例如：storage/r2-main"
            maxlength="200"
            :disabled="busy"
            data-testid="provider-secret-input"
          />
        </label>

        <label class="os-check-row">
          <input v-model="form.forcePathStyle" type="checkbox" :disabled="busy" />
          <span>使用路径式寻址（ForcePathStyle，推荐 R2 / MinIO 开启）</span>
        </label>
      </template>

      <label class="os-check-row">
        <input v-model="form.enabled" type="checkbox" :disabled="busy" />
        <span>启用该存储供应商</span>
      </label>

      <p v-if="!isLocal" class="os-hint">
        远端对象存储凭据统一由密钥中心托管（记录字段需包含 accessKey 与
        secretKey），不在存储库中保存明文或副本。
      </p>
    </div>
  </FormModal>
</template>
