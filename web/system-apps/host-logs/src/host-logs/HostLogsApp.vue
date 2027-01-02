<script setup lang="ts">
import { createDesktopClient, type DesktopOpenParams } from "@mistyberry/desktop-sdk";
import FeedbackToast from "@mistyberry/desktop-sdk/ui/FeedbackToast.vue";
import { bindModuleTheme } from "@mistyberry/desktop-sdk/ui/theme";
import { useToastFeedback } from "@mistyberry/desktop-sdk/ui/useToastFeedback";
import { useWindowSettings } from "@mistyberry/desktop-sdk/ui/useWindowSettings";
import { Blocks, PanelLeftClose, PanelLeftOpen, ScrollText } from "lucide-vue-next";
import { defineAsyncComponent, onBeforeUnmount, onMounted, ref } from "vue";
import { createLogsApi, errorMessage } from "./api";
import JournalWorkspace from "./components/JournalWorkspace.vue";
import LogScheduleModal from "./components/LogScheduleModal.vue";
import { defaultFilters } from "./definitions/constants";
import type { View } from "./definitions/types";
import { intentFilters } from "./journal";

const ToolsWorkspace = defineAsyncComponent(() => import("./components/ToolsWorkspace.vue"));
const client = createDesktopClient();
const theme = bindModuleTheme(client);
const api = createLogsApi(client);
const view = ref<View>("journal");
const navCollapsed = ref(false);
const filters = ref({ ...defaultFilters });
const allowed = ref(false);
const canManage = ref(false);
const scheduleOpen = ref(false);
const toast = useToastFeedback();
const status = ref("正在连接桌面…");
let revision = 0;
let closed = false;

useWindowSettings(client, {
  enabled: () => allowed.value,
  open: scheduleOpen,
  label: "定时清理与日分区维护",
});

function receive(params?: DesktopOpenParams) {
  const next = intentFilters(params);
  if (!next) return;
  filters.value = next;
  view.value = "journal";
}

async function checkPermission() {
  const current = ++revision;
  try {
    canManage.value = false;
    const [access, manage] = await Promise.all([api.canRead(), api.canManage().catch(() => false)]);
    if (current !== revision) return;
    allowed.value = access;
    canManage.value = access && manage;
    status.value = access ? "" : "缺少日志读取权限（host.logs/read）";
    if (!access) {
      scheduleOpen.value = false;
      filters.value = { ...defaultFilters };
    }
  } catch (error) {
    if (current !== revision) return;
    allowed.value = false;
    scheduleOpen.value = false;
    status.value = errorMessage(error, "无法确认读取权限");
  }
}

function close() {
  closed = true;
  revision++;
  allowed.value = false;
  scheduleOpen.value = false;
  status.value = "桌面会话已结束";
}

onMounted(async () => {
  client.on("session-ended", close);
  try {
    const context = await client.ready();
    if (closed) return;
    theme.initialize(context);
    receive(context.params);
    client.onWindowOpened(receive);
    client.on("permissions-changed", checkPermission);
    await checkPermission();
  } catch (error) {
    if (!closed) status.value = errorMessage(error, "连接桌面失败");
  }
});
onBeforeUnmount(() => {
  close();
  theme.stop();
  client.destroy();
});
</script>

<template>
  <main class="logs-app">
    <FeedbackToast :notice="toast.notice.value" @dismiss="toast.dismiss" />
    <p v-if="!allowed" class="empty" role="status">{{ status }}</p>
    <template v-else>
      <aside
        class="logs-nav-rail"
        :class="{ collapsed: navCollapsed }"
        aria-label="系统日志功能导航"
      >
        <nav class="logs-nav-list" role="tablist" aria-orientation="vertical" aria-label="主视图">
          <button
            type="button"
            role="tab"
            class="logs-nav-item"
            :aria-selected="view === 'journal'"
            aria-description="日志流"
            @click="view = 'journal'"
          >
            <span class="logs-nav-indicator" aria-hidden="true" />
            <ScrollText :size="16" aria-hidden="true" />
            <span v-if="!navCollapsed" class="logs-nav-label">日志流</span>
          </button>
          <button
            type="button"
            role="tab"
            class="logs-nav-item"
            :aria-selected="view === 'tools'"
            aria-description="工具链与包源"
            @click="view = 'tools'"
          >
            <span class="logs-nav-indicator" aria-hidden="true" />
            <Blocks :size="16" aria-hidden="true" />
            <span v-if="!navCollapsed" class="logs-nav-label">工具链与包源</span>
          </button>
        </nav>
        <div class="logs-nav-footer">
          <button
            type="button"
            class="logs-rail-toggle"
            :aria-label="navCollapsed ? '展开左侧导航栏' : '收起左侧导航栏'"
            :aria-expanded="!navCollapsed"
            @click="navCollapsed = !navCollapsed"
          >
            <PanelLeftOpen v-if="navCollapsed" :size="16" aria-hidden="true" />
            <PanelLeftClose v-else :size="16" aria-hidden="true" />
            <span v-if="!navCollapsed">收起导航</span>
          </button>
        </div>
      </aside>
      <div class="logs-main">
        <header aria-label="视图工具栏" class="view-bar">
          <span class="view-context">{{
            view === "journal" ? "Journald 结构化日志流" : "宿主机开发工具链与包源巡检"
          }}</span>
          <div id="view-actions"></div>
        </header>
        <JournalWorkspace
          v-if="view === 'journal'"
          v-model="filters"
          :logs="api.logs"
          :elevate="api.elevate"
          :can-manage="canManage"
        />
        <ToolsWorkspace v-else :api="api" />
      </div>
    </template>
    <LogScheduleModal
      :open="scheduleOpen"
      :logs="api.logs"
      :elevate="api.elevate"
      :can-manage="canManage"
      @close="scheduleOpen = false"
      @saved="toast.feedback('success').value = $event"
    />
  </main>
</template>
