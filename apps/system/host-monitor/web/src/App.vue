<script setup lang="ts">
import {
  AppLoadingOverlay,
  AppSinglePageLayout,
  EmptyState,
  useAppLoading,
  useMistyBerryDesktop,
} from "@mistyberry/desktop-sdk";
import { defineAsyncComponent, watch } from "vue";
import ResourceWidget from "./host-monitor/components/ResourceWidget.vue";
import { t } from "./host-monitor/i18n";

const HostMonitorApp = defineAsyncComponent(() => import("./host-monitor/HostMonitorApp.vue"));

const bootLoading = useAppLoading({ delayMs: 100, initialLoading: true });
const { client, context, params, isWidget, isWidgetPopover, isReady, error, feedback } =
  useMistyBerryDesktop({
    onReady: () => {
      bootLoading.reset();
    },
  });

watch(error, (err) => {
  if (!err) return;
  bootLoading.reset();
  void feedback.notifyError(err, t("connectFailed"));
});
</script>

<template>
  <ResourceWidget
    v-if="isWidget || context?.widget"
    :client="client"
    :detail="isWidgetPopover || context?.widget?.mode === 'widget-popover'"
  />
  <HostMonitorApp v-else-if="isReady && context" :client="client" :params="params" />
  <AppSinglePageLayout v-else-if="error">
    <EmptyState icon="lucide:triangle-alert" :title="t('connectFailed')" />
  </AppSinglePageLayout>
  <AppLoadingOverlay v-else :visible="bootLoading.visible.value" :text="t('connectingWorkbench')" />
</template>
