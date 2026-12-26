<script setup lang="ts">
import { createDesktopClient, type DesktopContext } from "@harbor/desktop-sdk";
import { bindModuleTheme } from "@harbor/desktop-sdk/ui/theme";
import { onBeforeUnmount, ref, shallowRef } from "vue";
import PackageManagerApp from "./harbor-store/PackageManagerApp.vue";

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
  <PackageManagerApp v-if="context" :client="client" :context="context" />
  <p v-else-if="error" class="store-bootstrap-error" role="alert">{{ error }}</p>
</template>
