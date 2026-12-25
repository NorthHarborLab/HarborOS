<script setup lang="ts">
import { computed, ref, watch } from "vue";
import type { DesktopBuckets, DesktopBucketSummary } from "@desktop/contracts";
import FormModal from "./FormModal.vue";
import TextInput from "./TextInput.vue";
import { formatBytes } from "./formatters";

const props = withDefaults(
  defineProps<{
    open: boolean;
    buckets: DesktopBuckets;
    title?: string;
    selectedKey?: string | null;
    requireRead?: boolean;
    requireWrite?: boolean;
  }>(),
  {
    title: "选择逻辑桶",
    selectedKey: null,
    requireRead: false,
    requireWrite: false,
  },
);

const emit = defineEmits<{
  cancel: [];
  select: [bucket: DesktopBucketSummary];
}>();

const loading = ref(false);
const error = ref("");
const items = ref<DesktopBucketSummary[]>([]);
const search = ref("");
const activeKey = ref<string | null>(null);

const filtered = computed(() => {
  const term = search.value.trim().toLowerCase();
  return items.value.filter((item) => {
    if (props.requireRead && !item.canRead) return false;
    if (props.requireWrite && !item.canWrite) return false;
    if (!term) return true;
    return (
      item.name.toLowerCase().includes(term) ||
      item.key.toLowerCase().includes(term) ||
      (item.description ?? "").toLowerCase().includes(term)
    );
  });
});

const selectedBucket = computed(
  () => filtered.value.find((item) => item.key === activeKey.value) ?? null,
);

function accessLabel(bucket: DesktopBucketSummary): string {
  if (bucket.writeOnlyDropBox) return "仅上传";
  if (bucket.canRead && bucket.canWrite && bucket.canDelete) return "完全控制";
  if (bucket.canRead && bucket.canWrite) return "读写";
  if (bucket.canRead) return "只读";
  return "无权限";
}

function providerLabel(kind: string): string {
  switch (kind) {
    case "local":
      return "本地存储";
    case "cloudflare-r2":
      return "Cloudflare R2";
    case "tencent-cos":
      return "腾讯云 COS";
    case "alibaba-oss":
      return "阿里云 OSS";
    case "s3-compatible":
      return "S3 兼容";
    default:
      return kind;
  }
}

async function load() {
  loading.value = true;
  error.value = "";
  try {
    items.value = await props.buckets.list();
    if (props.selectedKey && filtered.value.some((item) => item.key === props.selectedKey)) {
      activeKey.value = props.selectedKey;
    } else {
      activeKey.value = filtered.value[0]?.key ?? null;
    }
  } catch (reason) {
    error.value = reason instanceof Error ? reason.message : "加载逻辑桶列表失败";
  } finally {
    loading.value = false;
  }
}

watch(
  () => props.open,
  (isOpen) => {
    if (isOpen) {
      search.value = "";
      void load();
    }
  },
  { immediate: true },
);

function confirm() {
  if (selectedBucket.value) {
    emit("select", selectedBucket.value);
  }
}
</script>

<template>
  <FormModal
    :open="open"
    :title="title"
    :busy="loading"
    :confirm-disabled="!selectedBucket"
    confirm-text="确定"
    :show-reset="false"
    @cancel="emit('cancel')"
    @confirm="confirm"
  >
    <div class="bucket-picker">
      <div class="bucket-picker-toolbar">
        <TextInput v-model="search" placeholder="搜索逻辑桶名称、代码或说明" />
      </div>

      <p v-if="error" class="bucket-picker-error" role="alert">{{ error }}</p>
      <p v-else-if="loading" class="bucket-picker-empty">正在加载可用逻辑桶…</p>
      <p v-else-if="filtered.length === 0" class="bucket-picker-empty">
        暂无符合条件的逻辑桶，请联系管理员授权或前往对象存储创建。
      </p>

      <div v-else class="bucket-picker-list" role="listbox" aria-label="可用逻辑桶">
        <button
          v-for="item in filtered"
          :key="item.key"
          type="button"
          role="option"
          class="bucket-picker-item"
          :class="{ selected: item.key === activeKey }"
          :aria-selected="item.key === activeKey"
          @click="activeKey = item.key"
          @dblclick="
            activeKey = item.key;
            confirm();
          "
        >
          <div class="bucket-picker-item-head">
            <strong class="bucket-picker-item-name">{{ item.name }}</strong>
            <span class="bucket-picker-badge">{{ accessLabel(item) }}</span>
          </div>
          <div class="bucket-picker-item-meta">
            <span>{{ item.key }}</span>
            <span>{{ providerLabel(item.providerKind) }}</span>
            <span>单文件上限 {{ formatBytes(Number(item.maxFileBytes) || 0) }}</span>
          </div>
          <p v-if="item.description" class="bucket-picker-item-desc">{{ item.description }}</p>
        </button>
      </div>
    </div>
  </FormModal>
</template>

<style scoped>
.bucket-picker {
  display: flex;
  flex-direction: column;
  gap: 10px;
  min-width: 440px;
}

.bucket-picker-toolbar {
  display: flex;
  gap: 8px;
}

.bucket-picker-list {
  display: flex;
  flex-direction: column;
  gap: 6px;
  max-height: 340px;
  overflow: auto;
  padding-right: 2px;
}

.bucket-picker-item {
  display: flex;
  flex-direction: column;
  gap: 4px;
  width: 100%;
  padding: 10px 12px;
  text-align: left;
  color: var(--text);
  background: var(--panel);
  border: 1px solid var(--border);
  border-radius: 6px;
  cursor: pointer;
  transition:
    background-color 0.14s ease,
    border-color 0.14s ease;
}

.bucket-picker-item:hover {
  background: var(--surface-hover, color-mix(in srgb, var(--accent) 6%, var(--panel)));
}

.bucket-picker-item.selected {
  border-color: var(--accent);
  background: color-mix(in srgb, var(--accent) 10%, var(--panel));
}

.bucket-picker-item-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.bucket-picker-item-name {
  font-size: 13px;
  font-weight: 600;
}

.bucket-picker-badge {
  font-size: 11px;
  line-height: 18px;
  padding: 0 7px;
  border-radius: 999px;
  color: var(--accent);
  background: color-mix(in srgb, var(--accent) 12%, transparent);
}

.bucket-picker-item-meta {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
  font-size: 12px;
  color: var(--muted);
}

.bucket-picker-item-desc {
  margin: 0;
  font-size: 12px;
  color: var(--muted);
}

.bucket-picker-empty,
.bucket-picker-error {
  margin: 8px 0;
  font-size: 13px;
  color: var(--muted);
}

.bucket-picker-error {
  color: var(--danger, #c42b1c);
}
</style>
