<script setup lang="ts">
import { createDesktopClient } from "@harbor/desktop-sdk";
import { bindModuleTheme } from "@harbor/desktop-sdk/ui/theme";
import { onBeforeUnmount, onMounted, ref } from "vue";
import { errorMessage, resource } from "./api";
import { setBackupLocale } from "./backupMessages";
import BackupWorkspace from "./components/BackupWorkspace.vue";

const client = createDesktopClient();
const theme = bindModuleTheme(client);
const canRead = ref(false);
const status = ref("正在连接工作台…");
let stopLocale: (() => void) | undefined;
let stopPermissions: (() => void) | undefined;

async function refreshAccess() {
  canRead.value = false;
  try {
    canRead.value = await client.permissions.can(resource, "read");
    status.value = "当前账号没有查看系统快照的权限";
  } catch (error) {
    status.value = errorMessage(error, "无法读取快照权限");
  }
}

onMounted(async () => {
  try {
    const context = await client.ready();
    theme.initialize(context);
    setBackupLocale(context.locale);
    stopLocale = client.locale.subscribe(setBackupLocale);
    stopPermissions = client.permissions.subscribe(refreshAccess);
    await refreshAccess();
  } catch (error) {
    status.value = errorMessage(error, "无法连接桌面工作台");
  }
});

onBeforeUnmount(() => {
  stopLocale?.();
  stopPermissions?.();
  theme.stop();
  client.destroy();
});
</script>

<template>
  <BackupWorkspace v-if="canRead" :client="client" />
  <p v-else role="status" class="access-state">{{ status }}</p>
</template>
