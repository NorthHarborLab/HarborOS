<script setup lang="ts">
import type { DesktopHostBackup, DesktopHostBackupFsListing } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { ArrowUp, File, Folder } from "lucide-vue-next";
import { ref, watch } from "vue";
import { errorMessage } from "../api";
import { formatBytes } from "../definitions/columns";

const props = defineProps<{
  open: boolean;
  api: DesktopHostBackup;
  initialPath?: string;
  title?: string;
}>();
const emit = defineEmits<{
  cancel: [];
  select: [path: string];
}>();

const currentPath = ref("/");
const listing = ref<DesktopHostBackupFsListing>();
const loading = ref(false);
const error = ref("");

async function navigate(path?: string | null) {
  loading.value = true;
  error.value = "";
  try {
    const result = await props.api.browseFs(path ?? "/");
    listing.value = result;
    currentPath.value = result.currentPath;
  } catch (err) {
    error.value = errorMessage(err, "无法浏览指定目录");
  } finally {
    loading.value = false;
  }
}

watch(
  () => props.open,
  (open) => {
    if (open) void navigate(props.initialPath || "/");
  },
);

function selectCurrent() {
  if (currentPath.value) emit("select", currentPath.value);
}
</script>

<template>
  <FormModal
    :open="open"
    :title="title || '选择宿主机路径'"
    confirm-text="选用当前目录"
    :maximizable="false"
    :show-reset="false"
    :busy="loading"
    @cancel="emit('cancel')"
    @confirm="selectCurrent"
  >
    <div class="field-inline">
      <button
        type="button"
        class="button"
        :disabled="loading || !listing?.parentPath"
        @click="navigate(listing?.parentPath)"
      >
        <ArrowUp :size="14" />上级目录
      </button>
      <input
        v-model="currentPath"
        type="text"
        class="mono"
        style="
          flex: 1;
          height: 28px;
          padding: 0 8px;
          border: 1px solid var(--border-strong);
          border-radius: 4px;
          background: var(--control);
          color: var(--text);
        "
        @keydown.enter.prevent="navigate(currentPath)"
      />
      <button type="button" class="button" :disabled="loading" @click="navigate(currentPath)">
        跳转
      </button>
    </div>
    <div v-if="error" role="alert">{{ error }}</div>
    <div class="fs-list" role="list">
      <div v-if="loading && !listing" class="empty-note">正在读取目录…</div>
      <div v-else-if="!listing?.entries.length" class="empty-note">当前目录为空</div>
      <div
        v-for="entry in listing?.entries ?? []"
        :key="entry.fullPath"
        class="fs-row"
        role="listitem"
      >
        <Folder v-if="entry.isDirectory" :size="14" />
        <File v-else :size="14" />
        <span class="fs-row-name mono">{{ entry.name }}</span>
        <span v-if="entry.isSymlink" class="pill warn">软链接</span>
        <small v-if="!entry.isDirectory">{{ formatBytes(entry.sizeBytes) }}</small>
        <button
          v-if="entry.isDirectory && !entry.isSymlink"
          type="button"
          class="button"
          @click="navigate(entry.fullPath)"
        >
          进入
        </button>
        <button
          v-if="!entry.isSymlink"
          type="button"
          class="button"
          @click="emit('select', entry.fullPath)"
        >
          选择
        </button>
      </div>
    </div>
  </FormModal>
</template>
