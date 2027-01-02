<script setup lang="ts">
import { createDesktopClient, type DesktopContext } from "@mistyberry/desktop-sdk";
import { bindModuleTheme } from "@mistyberry/desktop-sdk/ui/theme";
import { defineAsyncComponent, onBeforeUnmount, shallowRef, ref } from "vue";
import ResourceWidget from "./host-monitor/components/ResourceWidget.vue";
const HostMonitorApp = defineAsyncComponent(() => import("./host-monitor/HostMonitorApp.vue"));
const client = createDesktopClient();
const theme = bindModuleTheme(client);
const context = shallowRef<DesktopContext>();
const error = ref("");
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
  <ResourceWidget
    v-if="context?.widget"
    :client="client"
    :detail="context.widget.mode === 'widget-popover'"
  />
  <HostMonitorApp v-else-if="context" :client="client" :params="context.params" />
  <p v-else-if="error" role="alert">{{ error }}</p>
</template>
