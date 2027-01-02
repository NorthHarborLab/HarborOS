<script setup lang="ts">
import {
  AppIcon,
  AppLoadingState,
  EmptyState,
  FormModal,
  type AppFeedbackController,
  type DesktopHostBackup,
  type DesktopHostBackupFsListing,
} from "@mistyberry/desktop-sdk";
import { ref, watch } from "vue";
import { t } from "../backupMessages";
import { formatBytes } from "../definitions/columns";

const props = defineProps<{
  open: boolean;
  api: DesktopHostBackup;
  feedback: AppFeedbackController;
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

async function navigate(path?: string | null) {
  loading.value = true;
  try {
    const result = await props.api.browseFs(path ?? "/");
    listing.value = result;
    currentPath.value = result.currentPath;
  } catch (err) {
    await props.feedback.notifyError(err, t("browseDirFailed"));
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
    :title="title || t('browserDefaultTitle')"
    :confirm-text="t('browserConfirmCurrent')"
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
        <AppIcon name="lucide:arrow-up" :size="14" />{{ t("browserParentDir") }}
      </button>
      <input
        v-model="currentPath"
        type="text"
        class="mono fs-path-input"
        :aria-label="t('browserPathAria')"
        @keydown.enter.prevent="navigate(currentPath)"
      />
      <button type="button" class="button" :disabled="loading" @click="navigate(currentPath)">
        {{ t("browserGo") }}
      </button>
    </div>
    <div class="fs-list" role="list">
      <AppLoadingState v-if="loading && !listing" compact :text="t('browserLoading')" />
      <EmptyState
        v-else-if="!listing?.entries.length"
        compact
        icon="lucide:folder-open"
        :title="t('browserEmpty')"
      />
      <div
        v-for="entry in listing?.entries ?? []"
        :key="entry.fullPath"
        class="fs-row"
        role="listitem"
      >
        <AppIcon :name="entry.isDirectory ? 'lucide:folder' : 'lucide:file'" :size="14" />
        <span class="fs-row-name mono">{{ entry.name }}</span>
        <span v-if="entry.isSymlink" class="pill warn">{{ t("browserSymlink") }}</span>
        <small v-if="!entry.isDirectory">{{ formatBytes(entry.sizeBytes) }}</small>
        <button
          v-if="entry.isDirectory && !entry.isSymlink"
          type="button"
          class="button compact"
          @click="navigate(entry.fullPath)"
        >
          {{ t("browserEnter") }}
        </button>
        <button
          v-if="!entry.isSymlink"
          type="button"
          class="button compact"
          @click="emit('select', entry.fullPath)"
        >
          {{ t("browserSelect") }}
        </button>
      </div>
    </div>
  </FormModal>
</template>
