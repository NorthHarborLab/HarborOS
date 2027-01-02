<script setup lang="ts">
import type { DesktopContext } from "@mistyberry/desktop-sdk";
import { defineAsyncComponent, onBeforeUnmount, ref, shallowRef } from "vue";
import { connectAi } from "./domain/ai-management-ui/api";
import AiUsageWidget from "./domain/ai-management-ui/components/AiUsageWidget.vue";

const InvocationsApp = defineAsyncComponent(
  () => import("./domain/ai-management-ui/InvocationsApp.vue"),
);

const client = connectAi();
const context = shallowRef<DesktopContext>();
const error = ref("");

void client
  .initialize()
  .then((value) => {
    context.value = value;
  })
  .catch(() => {
    error.value = "连接桌面宿主失败";
  });

onBeforeUnmount(() => {
  client.destroy();
});
</script>

<template>
  <AiUsageWidget
    v-if="context?.widget"
    :client="client"
    :detail="context.widget.mode === 'widget-popover'"
  />
  <InvocationsApp v-else-if="context" :client="client" :initial-params="context.params" />
  <p v-else-if="error" role="alert">{{ error }}</p>
</template>

<style>
*,
*::before,
*::after {
  box-sizing: border-box;
}
html,
body,
#app {
  width: 100%;
  height: 100%;
  margin: 0;
  padding: 0;
}
</style>
