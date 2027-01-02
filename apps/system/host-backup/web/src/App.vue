<script setup lang="ts">
import {
  AppLoadingOverlay,
  EmptyState,
  createDesktopClient,
  useAppFeedback,
  useAppLoading,
  useMistyBerryDesktop,
} from "@mistyberry/desktop-sdk";
import { onBeforeUnmount, ref } from "vue";
import { resource } from "./api";
import { setBackupLocale, t } from "./backupMessages";
import BackupWorkspace from "./components/BackupWorkspace.vue";

type StatusMessageKey =
  | "connectingWorkspace"
  | "noReadPermission"
  | "readPermissionFailed"
  | "connectWorkspaceFailed";

const rawClient = createDesktopClient();
const feedback = useAppFeedback(rawClient);
const loading = useAppLoading({ delayMs: 100, initialLoading: true });
const canRead = ref(false);
const accessChecked = ref(false);
const statusKey = ref<StatusMessageKey>("connectingWorkspace");
let stopPermissions: (() => void) | undefined;

async function refreshAccess() {
  canRead.value = false;
  try {
    const allowed = await loading.withLoading(
      () => rawClient.permissions.can(resource, "read"),
      t("connectingWorkspace"),
    );
    canRead.value = allowed;
    if (!allowed) {
      statusKey.value = "noReadPermission";
    }
  } catch (error) {
    statusKey.value = "readPermissionFailed";
    await feedback.notifyError(error, t("readPermissionFailed"));
  } finally {
    accessChecked.value = true;
  }
}

const { client, readyPromise } = useMistyBerryDesktop({
  client: rawClient,
  destroyOnDispose: true,
  onReady: async (context) => {
    setBackupLocale(context.locale);
    stopPermissions = rawClient.permissions.subscribe(() => {
      void refreshAccess();
    });
    await refreshAccess();
    loading.stop();
  },
});

void readyPromise.catch(async (error: unknown) => {
  statusKey.value = "connectWorkspaceFailed";
  accessChecked.value = true;
  loading.reset();
  await feedback.notifyError(error, t("connectWorkspaceFailed"));
});

onBeforeUnmount(() => {
  stopPermissions?.();
  loading.reset();
});
</script>

<template>
  <div class="app-root">
    <BackupWorkspace v-if="canRead" :client="client" />
    <div v-else-if="accessChecked" role="status" class="access-state">
      <EmptyState icon="lucide:shield-alert" :title="t(statusKey)" />
    </div>
    <AppLoadingOverlay :visible="loading.visible.value" :text="t('connectingWorkspace')" />
  </div>
</template>
