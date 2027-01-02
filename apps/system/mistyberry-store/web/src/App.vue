<script setup lang="ts">
import {
  AppLoadingOverlay,
  EmptyState,
  useAppLoading,
  useMistyBerryDesktop,
} from "@mistyberry/desktop-sdk";
import { watch } from "vue";
import PackageManagerApp from "./mistyberry-store/PackageManagerApp.vue";
import { t } from "./mistyberry-store/i18n";

const { client, context, isReady, error, feedback } = useMistyBerryDesktop();
const bootLoading = useAppLoading({ delayMs: 100, initialLoading: true });

watch([isReady, error], ([ready, err]) => {
  if (ready || err) {
    bootLoading.reset();
  }
  if (err) {
    void feedback.notifyError(err, t("connectHostFailed"));
  }
});
</script>

<template>
  <PackageManagerApp v-if="context" :client="client" :context="context" />
  <div v-else-if="error" class="store-boot-fallback">
    <EmptyState
      icon="lucide:cloud-off"
      :title="t('connectHostFailed')"
      :description="t('connectHostFailedDesc')"
    />
  </div>
  <AppLoadingOverlay v-else :visible="bootLoading.visible.value" :text="t('loadingStore')" />
</template>
