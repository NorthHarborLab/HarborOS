<script setup lang="ts">
import { computed, onBeforeUnmount, ref, watch } from "vue";
import {
  AppSidebarLayout,
  createTranslator,
  useAppFeedback,
  useAppLoading,
  useMistyBerryDesktop,
  type AppNavItem,
} from "@mistyberry/desktop-sdk";

const { client, context, isWidget, isReady } = useMistyBerryDesktop();
const feedback = useAppFeedback(client);
const loading = useAppLoading({ initialLoading: true });

const t = createTranslator({
  navOverview: { "zh-CN": "运行概览", "en-US": "Overview" },
  navFiles: { "zh-CN": "打开路径", "en-US": "Opened File" },
  refresh: { "zh-CN": "刷新状态", "en-US": "Refresh" },
  loadingText: { "zh-CN": "正在同步后端状态", "en-US": "Syncing backend status" },
  statusLabel: { "zh-CN": "后端运行摘要", "en-US": "Backend summary" },
  waitingStatus: { "zh-CN": "等待状态响应", "en-US": "Waiting for status response" },
  fileLabel: { "zh-CN": "最近关联文件路径", "en-US": "Last opened file path" },
  noFile: { "zh-CN": "尚未接收文件关联打开请求", "en-US": "No file handler intent received yet" },
  refreshedTip: { "zh-CN": "状态已刷新", "en-US": "Status refreshed" },
  refreshFailed: { "zh-CN": "读取后端状态失败", "en-US": "Failed to fetch backend status" },
});

const activeTab = ref("overview");
const sidebarCollapsed = ref(false);
const statusSummary = ref("");
const openedFilePath = ref("");

const navItems = computed<readonly AppNavItem[]>(() => [
  { id: "overview", label: t("navOverview"), icon: "lucide:activity" },
  { id: "files", label: t("navFiles"), icon: "lucide:file-text" },
]);

function applyOpenedParams(params: unknown) {
  if (
    params &&
    typeof params === "object" &&
    "intent" in params &&
    params.intent === "show-path" &&
    "filePath" in params &&
    typeof params.filePath === "string"
  ) {
    openedFilePath.value = params.filePath;
    activeTab.value = "files";
  }
}

async function refresh(notifyOnSuccess = false) {
  await loading.withLoading(async () => {
    try {
      const res = await client.appBackend.request({ method: "GET", path: "/status" });
      if (res.status === 200) {
        statusSummary.value = res.bodyText;
        if (notifyOnSuccess) {
          await feedback.tip.success(t("refreshedTip"));
        }
      } else {
        await feedback.tip.error(t("refreshFailed"));
      }
    } catch (error) {
      await feedback.notifyError(error, t("refreshFailed"));
    }
  }, t("loadingText"));
}

const stopOpened = client.on("window-opened", applyOpenedParams);

watch(
  isReady,
  (ready) => {
    if (ready) {
      applyOpenedParams(context.value?.params);
      void refresh(false);
    }
  },
  { immediate: true },
);

onBeforeUnmount(() => {
  stopOpened();
});
</script>

<template>
  <section v-if="isWidget" class="widget-card">
    <span class="field-label">{{ t("statusLabel") }}</span>
    <output class="mono-value" aria-live="polite">{{ statusSummary || t("waitingStatus") }}</output>
  </section>

  <AppSidebarLayout
    v-else
    v-model="activeTab"
    v-model:collapsed="sidebarCollapsed"
    :items="navItems"
    :loading="loading.visible.value"
    :loading-text="loading.text.value"
    persistence-key="__APP_ID__:sidebar"
  >
    <template #toolbar>
      <div class="toolbar-actions">
        <button
          type="button"
          class="button primary"
          :disabled="loading.isLoading.value"
          @click="refresh(true)"
        >
          {{ t("refresh") }}
        </button>
      </div>
    </template>

    <div v-if="activeTab === 'overview'" class="panel-card">
      <span class="field-label">{{ t("statusLabel") }}</span>
      <output class="mono-value" aria-live="polite">{{ statusSummary || t("waitingStatus") }}</output>
    </div>

    <div v-else class="panel-card">
      <span class="field-label">{{ t("fileLabel") }}</span>
      <output class="mono-value" aria-live="polite">{{ openedFilePath || t("noFile") }}</output>
    </div>
  </AppSidebarLayout>
</template>

<style scoped>
.toolbar-actions {
  display: flex;
  align-items: center;
  justify-content: flex-end;
  width: 100%;
}

.panel-card {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 16px;
  background: var(--surface);
  border: 1px solid var(--border);
  border-radius: 8px;
}

.widget-card {
  display: flex;
  flex-direction: column;
  gap: 4px;
  padding: 10px 12px;
  color: var(--text);
}

.field-label {
  font-size: 12px;
  color: var(--text-muted);
}

.mono-value {
  font-family: var(--font-mono);
  font-size: 13px;
  color: var(--text);
  overflow-wrap: anywhere;
}
</style>
