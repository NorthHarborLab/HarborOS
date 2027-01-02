<script setup lang="ts">
import { createDesktopClient } from "@mistyberry/desktop-sdk";
import { bindModuleTheme } from "@mistyberry/desktop-sdk/ui/theme";
import { onBeforeUnmount, onMounted, ref } from "vue";
import { errorMessage, resource } from "./api";
import BackupWorkspace from "./components/BackupWorkspace.vue";

const client = createDesktopClient();
const theme = bindModuleTheme(client);
const canRead = ref(false);
const status = ref("正在连接工作台…");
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
    theme.initialize(await client.ready());
    stopPermissions = client.permissions.subscribe(refreshAccess);
    await refreshAccess();
  } catch (error) {
    status.value = errorMessage(error, "无法连接桌面工作台");
  }
});

onBeforeUnmount(() => {
  stopPermissions?.();
  theme.stop();
  client.destroy();
});
</script>

<template>
  <BackupWorkspace v-if="canRead" :client="client" />
  <p v-else role="status" class="access-state">{{ status }}</p>
</template>
