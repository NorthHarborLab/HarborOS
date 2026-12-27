<script setup lang="ts">
import { createDesktopClient } from "@harbor/desktop-sdk";
import { bindModuleTheme } from "@harbor/desktop-sdk/ui/theme";
import { onMounted, onBeforeUnmount, ref } from "vue";
import DiskWorkspace from "./components/DiskWorkspace.vue";
import { t } from "./text";
import { message } from "./rules";
const client = createDesktopClient();
const theme = bindModuleTheme(client);
const access = ref(false),
  status = ref("");
let stop: (() => void) | undefined,
  epoch = 0;
async function check() {
  const token = ++epoch;
  access.value = false;
  try {
    const allowed = await client.permissions.can("host.disk", "read");
    if (token === epoch) {
      access.value = allowed;
      status.value = t("当前账号没有磁盘查看权限");
    }
  } catch (e) {
    status.value = message(e);
  }
}
onMounted(async () => {
  try {
    theme.initialize(await client.ready());
    stop = client.permissions.subscribe(check);
    await check();
  } catch (e) {
    status.value = message(e);
  }
});
onBeforeUnmount(() => {
  epoch++;
  stop?.();
  theme.stop();
  client.destroy();
});
</script>
<template>
  <DiskWorkspace v-if="access" :client="client" />
  <p v-else role="status">{{ status || t("正在连接工作台…") }}</p>
</template>
