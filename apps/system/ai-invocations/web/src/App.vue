<script setup lang="ts">
import {
  AppLoadingOverlay,
  EmptyState,
  useAppFeedback,
  useAppLoading,
  type DesktopContext,
} from "@mistyberry/desktop-sdk";
import { defineAsyncComponent, onBeforeUnmount, onMounted, ref, shallowRef } from "vue";
import { connectAi } from "./domain/ai-management-ui/api";
import AiUsageWidget from "./domain/ai-management-ui/components/AiUsageWidget.vue";
import { t } from "./domain/ai-management-ui/i18n";

const InvocationsApp = defineAsyncComponent(
  () => import("./domain/ai-management-ui/InvocationsApp.vue"),
);

const client = connectAi();
const feedback = useAppFeedback(client);
const bootLoading = useAppLoading({ delayMs: 100, initialLoading: true });
const context = shallowRef<DesktopContext>();
const bootFailed = ref(false);

onMounted(async () => {
  try {
    context.value = await client.initialize();
  } catch (err) {
    bootFailed.value = true;
    await feedback.notifyError(err, t("app.connectHostFailed"));
  } finally {
    bootLoading.reset();
  }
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
  <div v-else-if="bootFailed" class="app-boot-stage">
    <EmptyState
      icon="lucide:plug-zap"
      :title="t('app.connectHostFailed')"
      :description="t('app.connectHostFailedDesc')"
    />
  </div>
  <div v-else class="app-boot-stage">
    <AppLoadingOverlay :visible="bootLoading.visible.value" :text="t('app.connectingHost')" />
  </div>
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
.app-boot-stage {
  position: relative;
  display: flex;
  align-items: center;
  justify-content: center;
  width: 100%;
  height: 100%;
  background: var(--canvas);
  color: var(--text);
}
</style>
