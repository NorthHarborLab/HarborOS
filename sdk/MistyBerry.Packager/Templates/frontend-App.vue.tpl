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

const { client, context, isWidget, isReady, locale } = useMistyBerryDesktop();
const feedback = useAppFeedback(client);
const loading = useAppLoading();

const t = createTranslator({
  navOverview: { "zh-CN": "应用概览", "en-US": "Overview" },
  navFiles: { "zh-CN": "打开路径", "en-US": "Opened File" },
  pingAction: { "zh-CN": "发送桌面提示", "en-US": "Send Tip" },
  modeLabel: { "zh-CN": "纯前端沙箱环境", "en-US": "Frontend Sandbox" },
  fileLabel: { "zh-CN": "最近关联文件路径", "en-US": "Last opened file path" },
  noFile: { "zh-CN": "尚未接收文件关联打开请求", "en-US": "No file handler intent received yet" },
  tipSent: { "zh-CN": "纯前端组件运行正常", "en-US": "Frontend package is active" },
  tipFailed: { "zh-CN": "发送宿主提示失败", "en-US": "Failed to trigger host feedback" },
});

const activeTab = ref("overview");
const sidebarCollapsed = ref(false);
const openedFilePath = ref("");

const navItems = computed<readonly AppNavItem[]>(() => [
  { id: "overview", label: t("navOverview"), icon: "lucide:layout-grid" },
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

async function triggerTip() {
  await loading.withLoading(async () => {
    try {
      await feedback.tip.success(t("tipSent"));
    } catch (error) {
      await feedback.notifyError(error, t("tipFailed"));
    }
  });
}

const stopOpened = client.on("window-opened", applyOpenedParams);

watch(
  isReady,
  (ready) => {
    if (ready) {
      applyOpenedParams(context.value?.params);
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
    <span class="field-label">{{ t("modeLabel") }}</span>
    <output class="mono-value">{{ locale }}</output>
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
          @click="triggerTip"
        >
          {{ t("pingAction") }}
        </button>
      </div>
    </template>

    <div v-if="activeTab === 'overview'" class="panel-card">
      <span class="field-label">{{ t("modeLabel") }}</span>
      <output class="mono-value">__APP_ID__ ({{ locale }})</output>
    </div>

    <div v-else class="panel-card">
      <span class="field-label">{{ t("fileLabel") }}</span>
      <output class="mono-value">{{ openedFilePath || t("noFile") }}</output>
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
