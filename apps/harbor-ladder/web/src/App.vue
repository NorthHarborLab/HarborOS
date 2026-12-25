<script setup lang="ts">
import { createDesktopClient, type DesktopContext } from "@harbor/desktop-sdk";
import { bindModuleTheme } from "@harbor/desktop-sdk/ui/theme";
import { shallowRef, ref, onBeforeUnmount } from "vue";
import HostLadderApp from "./host-ladder/HostLadderApp.vue";
const client = createDesktopClient();
const context = shallowRef<DesktopContext>();
const error = ref("");
const theme = bindModuleTheme(client);
void client
  .ready()
  .then((value) => {
    theme.initialize(value);
    context.value = value;
  })
  .catch(() => {
    error.value = "连接桌面宿主失败";
  });
onBeforeUnmount(() => {
  theme.stop();
  client.destroy();
});
</script>
<template>
  <HostLadderApp v-if="context" :client="client" />
  <p v-else-if="error" role="alert">{{ error }}</p>
</template>
