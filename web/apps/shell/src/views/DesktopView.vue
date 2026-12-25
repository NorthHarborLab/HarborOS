<script setup lang="ts">
import { formatDesktopDate, formatDesktopDateTime, formatDesktopTime } from "@desktop/ui/dateTime";
import { computed, defineAsyncComponent, onBeforeUnmount, ref, watch } from "vue";
import { ListTodo, LayoutGrid, ShieldCheck, X } from "lucide-vue-next";
import DesktopWindows from "./DesktopWindows.vue";
import AppIcon from "@desktop/ui/AppIcon.vue";
import MotionTransition from "@desktop/ui/MotionTransition.vue";
import { vInteractive } from "@desktop/ui/interaction";
import FormModal from "@desktop/ui/FormModal.vue";
import GridSettingsDialog from "../features/desktop/components/GridSettingsDialog.vue";
import { defaultGrid, type GridSettings } from "../features/desktop/gridSettings";
import DesktopGrid from "../features/desktop/components/DesktopGrid.vue";
import WidgetThumbnail from "../features/desktop/components/WidgetThumbnail.vue";
import StartMenu from "../features/desktop/components/StartMenu.vue";
import { snapLabels } from "../features/desktop/snapLayouts";
import { snapSides, TASKBAR_HEIGHT, type AppManifest } from "@desktop/core";
import PreferencesDialog from "../features/preferences/PreferencesDialog.vue";
import { useAuthStore } from "../features/auth/store";
import { useDesktop } from "../features/desktop/useDesktop";
import { useNotificationStore } from "../features/notifications/store";
import { useDesktopFeedbackStore } from "../features/feedback/store";
import { useScreenLock } from "../features/builtins/lock/useScreenLock";
import SetLockPassword from "../features/builtins/lock/SetLockPassword.vue";
import LockScreen from "../features/builtins/lock/LockScreen.vue";
import QuickSettings from "../features/quickSettings/QuickSettings.vue";
import ClockPanel from "../features/desktop/components/ClockPanel.vue";
import DesktopContextMenu from "../features/desktop/components/DesktopContextMenu.vue";
import { useMemoReminders } from "../features/builtins/memos/useMemoReminders";
import MemoReminderHost from "../features/builtins/memos/MemoReminderHost.vue";
import MemoDetail from "../features/builtins/memos/MemoDetail.vue";
import type { StoredMemo } from "../features/builtins/memos/memoStore";
import CommandPalette from "../features/commands/CommandPalette.vue";
import { parseDeveloperCommand, type CommandEntry } from "../features/commands/commandRegistry";
import TaskCenter from "../features/tasks/TaskCenter.vue";
import { useDesktopTaskStore } from "../features/tasks/store";
import CommonServicesHost from "../features/common/CommonServicesHost.vue";
import DataUpdateNotices from "../features/desktop/components/DataUpdateNotices.vue";
import SystemFileDialogModal from "../features/dialogs/SystemFileDialogModal.vue";
import SudoElevationModal from "../features/sudo/SudoElevationModal.vue";
import { useSudoStore } from "../features/sudo/store";
const LocalDataDialog = defineAsyncComponent(
  () => import("../features/localData/LocalDataDialog.vue"),
);
const taskStore = useDesktopTaskStore();
const taskCenterOpen = ref(false);
const commandOpen = ref(false);
const commandQuery = ref("");
const auth = useAuthStore();
const sudo = useSudoStore();
const desktop = useDesktop();
const screenLock = useScreenLock({
  identity: () => desktop.identity.value,
  storage: () => desktop.lockStorage.value,
});
const {
  locked,
  hasPassword: hasLockPassword,
  setupOpen,
  setupMode,
  busy: lockBusy,
  error: lockError,
} = screenLock;
watch(
  () => desktop.status.value,
  (ready) => {
    if (ready === "ready") void screenLock.reloadVerifier();
  },
);
const notifications = useNotificationStore();
const feedback = useDesktopFeedbackStore();
const {
  windows,
  availableApps,
  shortcuts,
  layout,
  preferences,
  background,
  status,
  error,
  syncError,
  saving,
  pending,
  storageStatus,
  storageRows,
  preferencesOpen,
  storageOpen,
} = desktop;
const menuOpen = ref(false),
  aboutOpen = ref(false),
  clockOpen = ref(false);
const quickOpen = ref(false);
const devicePermissions = computed(() =>
  auth.permissions
    .filter((p) => p.startsWith("host.audio/") || p.startsWith("host.wifi/"))
    .join(","),
);
watch([menuOpen, clockOpen, taskCenterOpen, commandOpen], (visible) => {
  if (visible.some(Boolean)) quickOpen.value = false;
});
watch([locked, devicePermissions, status], () => {
  quickOpen.value = false;
});
watch(quickOpen, (visible) => {
  if (visible) {
    menuOpen.value = clockOpen.value = taskCenterOpen.value = false;
    closeDesktopMenu();
  }
});
const clockTrigger = ref<HTMLButtonElement>();
const calendarExpanded = ref(true);
const desktopElement = ref<HTMLElement>();
const desktopGrid = ref<InstanceType<typeof DesktopGrid>>();
const gridSettingsOpen = ref(false);
const gridSaving = ref(false);
watch([desktop.resolution, locked, status], () => {
  gridSettingsOpen.value = false;
  closeDesktopMenu();
});
function openGridSettings() {
  closeDesktopMenu();
  desktop.checkScreen();
  gridSettingsOpen.value = true;
}
async function saveGrid(grid: GridSettings) {
  const screen = desktop.resolution.value;
  desktop.checkScreen();
  if (screen !== desktop.resolution.value) return;
  gridSaving.value = true;
  try {
    if (await desktop.updateLayout({ ...layout.value, grid })) gridSettingsOpen.value = false;
  } finally {
    gridSaving.value = false;
  }
}
const widgetPicker = ref(false);
const selectedWidget = ref("");
const widgetChoices = computed(() =>
  availableApps.value.flatMap((app) =>
    (app.widgets ?? []).map((widget) => ({
      app,
      widget,
      key: app.id + ":" + widget.id,
      added: layout.value.widgets?.some((w) => w.appId === app.id && w.id === widget.id),
    })),
  ),
);
const choice = computed(() =>
  widgetChoices.value.find((w) => !w.added && w.key === selectedWidget.value),
);
function pickWidget() {
  closeDesktopMenu();
  selectedWidget.value = widgetChoices.value.find((w) => !w.added)?.key ?? "";
  widgetPicker.value = true;
}
function addWidget() {
  const value = choice.value;
  if (value && desktop.widgets.toggle(value.app, value.widget.id, true)) widgetPicker.value = false;
}
const selectedCount = ref(0);
const canCollect = ref(false);
function selectedChanged(count: number, collect: boolean) {
  selectedCount.value = count;
  canCollect.value = collect;
}
function undoDesktop() {
  closeDesktopMenu();
  desktop.edits.undo();
}
function redoDesktop() {
  closeDesktopMenu();
  desktop.edits.redo();
}
function desktopKey(event: KeyboardEvent) {
  showDesktopMenu(event);
  if (event.target === desktopElement.value) desktopGrid.value?.keyboard(event);
}
const contextPoint = ref<{ x: number; y: number; entryId?: string }>();
function closeDesktopMenu(restoreFocus = false) {
  contextPoint.value = undefined;
  if (restoreFocus) desktopElement.value?.focus({ preventScroll: true });
}
function showDesktopMenu(event: MouseEvent | KeyboardEvent) {
  if (status.value !== "ready" || locked.value || !(event.target instanceof Element)) return;
  const target = event.target;
  const entryId = target.closest<HTMLElement>(".shortcut-group[data-entry-id]")?.dataset.entryId;
  if (
    !entryId &&
    !target.matches(
      ".desktop, .desktop-grid-scroll, .desktop-grid, .desktop-grid-cell, .desktop-noise, .clock-dismiss",
    )
  )
    return;
  if (
    event instanceof KeyboardEvent &&
    event.key !== "ContextMenu" &&
    !(event.shiftKey && event.key === "F10")
  )
    return;
  event.preventDefault();
  if (entryId) desktopGrid.value?.prepareSelection(entryId);
  menuOpen.value = false;
  clockOpen.value = false;
  contextPoint.value =
    event instanceof MouseEvent && (event.clientX || event.clientY)
      ? { x: event.clientX, y: event.clientY, entryId }
      : { x: 32, y: 96, entryId };
}
function desktopIconAction(action: "open" | "rename" | "delete" | "properties" | "collect") {
  const id = contextPoint.value?.entryId;
  closeDesktopMenu();
  if (!id) return;
  if (
    action === "collect" ||
    ((action === "open" || action === "delete") && selectedCount.value > 1)
  )
    desktopGrid.value?.selectionAction(action);
  else desktopGrid.value?.entryAction(id, action);
}
function createDesktopFolder() {
  closeDesktopMenu();
  desktopGrid.value?.createFolder();
}
function openDesktopSettings() {
  closeDesktopMenu();
  showPreferences();
}
watch([menuOpen, preferencesOpen, storageOpen, aboutOpen, clockOpen], (values) => {
  if (values.some(Boolean)) closeDesktopMenu();
});
watch([menuOpen, preferencesOpen, storageOpen, aboutOpen], (values) => {
  if (values.some(Boolean)) clockOpen.value = false;
});
function openDesktopTab() {
  if (locked.value || status.value !== "ready") return;
  menuOpen.value = false;
  desktop.openTab();
}
function closeClock() {
  clockOpen.value = false;
  clockTrigger.value?.focus({ preventScroll: true });
}
function toggleClock() {
  if (clockOpen.value) {
    closeClock();
    return;
  }
  calendarExpanded.value = true;
  clockOpen.value = true;
  menuOpen.value = false;
}
watch(desktop.lockRequested, (requested) => {
  if (!requested) return;
  desktop.lockRequested.value = false;
  void requestLock();
});
watch(
  locked,
  (value) => {
    desktop.setLocked(value);
    if (!value) return;
    taskCenterOpen.value = false;
    commandOpen.value = false;
    menuOpen.value = false;
    aboutOpen.value = false;
    clockOpen.value = false;
    closeDesktopMenu();
    preferencesOpen.value = false;
    storageOpen.value = false;
  },
  { flush: "sync", immediate: true },
);
async function requestLock() {
  if (
    windows.some((item) => item.dirty) &&
    !(await feedback.question(
      "锁屏会重新加载应用，未保存内容将丢失，仍然锁屏？",
      "锁定桌面",
      "仍然锁定",
    ))
  )
    return;
  menuOpen.value = false;
  await screenLock.requestLock();
}
function configureLockFromPreferences() {
  preferencesOpen.value = false;
  void screenLock.openConfigure();
}
async function saveLockPassword(password: string, currentPassword?: string) {
  await screenLock.savePassword(password, currentPassword);
}
async function lockLogout() {
  try {
    await auth.logout();
  } catch {
    auth.error = "本机凭据已清除，但服务端会话撤销未完成";
  } finally {
    screenLock.reset();
  }
}
const now = ref(new Date());
const currentTime = () => now.value;
const memoReminders = useMemoReminders({
  identity: () => (status.value === "ready" ? desktop.identity.value : undefined),
  storage: desktop.wrapStorage,
  enabled: () => status.value === "ready" && !locked.value,
  now: currentTime,
});
const selectedMemoId = ref<string>();
const selectedMemo = computed(() =>
  memoReminders.items.value.find((memo) => memo.id === selectedMemoId.value),
);
watch([locked, () => desktop.identity.value?.accountId], () => {
  selectedMemoId.value = undefined;
});
function openMemo(id: string) {
  clockOpen.value = false;
  menuOpen.value = false;
  selectedMemoId.value = id;
}
function openMemoReminder(memo: StoredMemo) {
  openMemo(memo.id);
  void memoReminders.dismiss(memo);
}
const clock = setInterval(() => {
  now.value = new Date();
  desktop.checkScreen();
}, 1000);
onBeforeUnmount(() => clearInterval(clock));
const time = computed(() => formatDesktopTime(now.value, { includeSeconds: false }));
const date = computed(() => formatDesktopDate(now.value).replaceAll("-", "/"));
const inboxUnread = computed(() =>
  auth.can("notification.inbox/read") ? notifications.unread : 0,
);
const clockTitle = computed(() => {
  const dateTime = formatDesktopDateTime(now.value);
  return inboxUnread.value ? `${dateTime} · 站内信未读 ${inboxUnread.value} 条` : dateTime;
});
function dismissMenu(event: PointerEvent) {
  if (
    event.target instanceof Element &&
    !event.target.closest(".clock-panel, .taskbar-clock, .data-update-notices")
  )
    clockOpen.value = false;
  if (event.target instanceof Element && !event.target.closest(".start-menu, .start-button"))
    menuOpen.value = false;
}
function openFromMenu(app: AppManifest) {
  void desktop.open(app);
  menuOpen.value = false;
}
function showPreferences() {
  preferencesOpen.value = true;
  menuOpen.value = false;
}
function showStorage() {
  void desktop.inspectStorage();
  menuOpen.value = false;
}
function showAbout() {
  aboutOpen.value = true;
  menuOpen.value = false;
}
async function revokeSudoSession() {
  try {
    await sudo.revoke();
    await feedback.tip({ type: "info", content: "已退出当前会话的 Sudo 提权模式" });
  } catch (caught) {
    error.value = caught instanceof Error ? caught.message : "退出 Sudo 提权失败";
  }
}

async function logout() {
  if (
    (windows.some((w) => w.dirty) || pending.value) &&
    !(await feedback.question("有未保存或未同步内容，仍然退出？", "退出登录", "仍然退出"))
  )
    return;
  try {
    await auth.logout();
  } catch {
    auth.error = "本机凭据已清除，但服务端会话撤销未完成";
  } finally {
    screenLock.reset();
  }
}
const activeWindowId = computed(() => {
  const visible = windows.filter((item) => !item.minimized);
  if (!visible.length) return undefined;
  return visible.reduce((top, item) => (item.zIndex > top.zIndex ? item : top)).id;
});
function taskClick(id: string) {
  const item = windows.find((w) => w.id === id);
  if (!item) return;
  if (!item.minimized && item.id === activeWindowId.value) desktop.minimize(item);
  else desktop.focus(item);
}
const appBadges = computed(() =>
  Object.fromEntries(
    availableApps.value.map((app) => [
      app.id,
      notifications.badgeCount(app.notificationScope === "inbox" ? "" : app.id),
    ]),
  ),
);
const badge = (appId: string) => appBadges.value[appId] ?? 0;
const badgeText = (count: number) => (count > 99 ? "99+" : String(count));
async function openToast() {
  const item = notifications.toast;
  if (!item) return;
  const app = availableApps.value.find((value) => value.id === item.appId);
  if (app) await desktop.open(app, { notificationId: item.id });
  notifications.toast = undefined;
}
function showCommands(query = "") {
  if (locked.value || status.value !== "ready") return;
  commandQuery.value = query;
  commandOpen.value = true;
  menuOpen.value = false;
  clockOpen.value = false;
  taskCenterOpen.value = false;
}
function commandShortcut(event: KeyboardEvent) {
  if (
    (event.ctrlKey || event.metaKey) &&
    !event.altKey &&
    !event.shiftKey &&
    event.key.toLowerCase() === "k" &&
    !event.repeat
  ) {
    event.preventDefault();
    showCommands();
  }
}
window.addEventListener("keydown", commandShortcut);
onBeforeUnmount(() => window.removeEventListener("keydown", commandShortcut));
watch(desktop.commandRequest, (request) => showCommands(request.query));
function developerCommand(query: string): CommandEntry | undefined {
  const target = parseDeveloperCommand(query);
  if (!target) return;
  const app = availableApps.value.find((app) => app.id === target.appId);
  if (!app) return;
  return {
    id: "developer:" + app.id,
    group: "开发者命令",
    title: query.trim(),
    detail: app.name,
    run: async () => {
      await desktop.open(app, target.params);
    },
  };
}
const commandEntries = computed<CommandEntry[]>(() => {
  const recent = desktop.recentAppIds.value;
  const apps = [...availableApps.value]
    .sort((a, b) => {
      const left = recent.indexOf(a.id),
        right = recent.indexOf(b.id);
      return (left < 0 ? 100 : left) - (right < 0 ? 100 : right);
    })
    .map((app): CommandEntry => ({
      id: `app:${app.id}`,
      group: "应用",
      title: app.name,
      detail: recent.includes(app.id) ? "最近使用 · 应用" : "应用",
      keywords: [app.id],
      run: async () => {
        await desktop.open(app);
      },
    }));
  const opened = windows.map((item): CommandEntry => ({
    id: "window:" + item.id,
    group: "已打开窗口",
    title: item.title,
    keywords: [item.app.id, item.app.name],
    detail: item.minimized ? "已最小化" : "已打开窗口",
    run: () => desktop.focus(item),
  }));
  const active = windows.find((item) => item.id === activeWindowId.value);
  const layouts = active
    ? snapSides.map((side): CommandEntry => ({
        id: "snap:" + side,
        group: "窗口布局",
        title: "当前窗口" + snapLabels[side],
        detail: active.title,
        run: () => desktop.snap(active, side),
      }))
    : [];
  const activeSettings: CommandEntry[] = active?.settingsEnabled
    ? [
        {
          id: "window:settings:" + active.id,
          group: "已打开窗口",
          title: active.settingsLabel ? `打开${active.settingsLabel}` : "打开当前应用设置",
          detail: active.title,
          keywords: ["settings", "设置", active.app.id, active.app.name],
          run: () => desktop.openSettings(active),
        },
      ]
    : [];
  const common: CommandEntry[] = [
    {
      id: "desktop:theme",
      title: "切换深浅色主题",
      detail: "切换亮色或暗色模式",
      run: async () => {
        await desktop.persistPreferences({
          ...preferences.value,
          themeMode: desktop.theme.value.mode === "dark" ? "light" : "dark",
        });
      },
    },
    { id: "desktop:lock", title: "锁定屏幕", detail: "锁屏", run: requestLock },
    {
      id: "desktop:tasks",
      title: "任务与下载中心",
      detail: "桌面操作",
      run: () => {
        taskCenterOpen.value = true;
      },
    },
    {
      id: "desktop:preferences",
      title: "桌面设置",
      detail: "主题、外观与偏好",
      run: showPreferences,
    },
    {
      id: "desktop:storage",
      title: "应用数据与本地缓存",
      detail: "服务器双写与缓存管理",
      run: showStorage,
    },
    {
      id: "desktop:show",
      title: "显示桌面",
      detail: "收起或还原应用窗口",
      run: desktop.showDesktop,
    },
    {
      id: "desktop:refresh",
      title: "刷新应用目录",
      detail: "更新可用应用",
      run: desktop.refreshCatalog,
    },
    {
      id: "desktop:reminders",
      title: "提醒中心",
      detail: "查看所有应用的桌面提醒",
      run: () => (desktop.commonServices.reminderCenterOpen.value = true),
    },
    {
      id: "desktop:diagnostics",
      title: "桌面诊断与问题反馈",
      detail: "预览并下载脱敏诊断报告",
      run: () => (desktop.commonServices.feedbackOpen.value = true),
    },
  ];
  const registered = desktop.commandRegistry.commands.value.flatMap((command): CommandEntry[] => {
    const app = availableApps.value.find((entry) => entry.id === command.appId);
    return app
      ? [
          {
            id: `module:${command.key}`,
            group: "模块命令",
            title: command.title,
            detail: app.name,
            keywords: command.keywords,
            run: command.execute,
          },
        ]
      : [];
  });
  return [...opened, ...activeSettings, ...apps, ...layouts, ...common, ...registered];
});
</script>
<template>
  <section
    v-if="!desktop.identity.value"
    class="desktop"
    :style="{ background }"
    aria-label="桌面加载"
  >
    <div v-if="status === 'failed'" class="desktop-failure" role="alert">
      <h2>桌面暂时无法加载</h2>
      <p>{{ error }}</p>
      <button class="button primary" @click="desktop.initialize()">重新连接</button>
      <button class="button secondary" @click="logout">退出登录</button>
    </div>
    <div v-else class="desktop-loading" role="status"><span class="spinner" />正在连接桌面…</div>
  </section>
  <!-- 先读取本机锁状态，再挂载桌面；锁定时卸载内容，不能用遮罩或 v-show 替代。 -->
  <main
    v-if="desktop.identity.value && !locked"
    class="desktop"
    :style="{ background, '--taskbar-height': `${TASKBAR_HEIGHT}px` }"
    ref="desktopElement"
    tabindex="-1"
    @contextmenu="showDesktopMenu"
    @keydown="desktopKey"
    @pointerdown.capture="dismissMenu"
  >
    <div class="desktop-noise" />
    <div v-if="status === 'loading'" class="desktop-loading">
      <span class="spinner" />正在准备你的桌面…
    </div>
    <div v-else-if="status === 'failed'" class="desktop-failure">
      <h2>桌面暂时无法加载</h2>
      <p>{{ error }}</p>
      <button class="button primary" @click="desktop.initialize()">重新连接</button>
      <button class="button secondary" @click="desktop.rebuildLocalData()">重建本地数据库</button>
    </div>
    <DesktopGrid
      v-else
      :key="desktop.resolution.value"
      ref="desktopGrid"
      :apps="shortcuts"
      :widget-apps="locked ? [] : availableApps"
      :services="desktop.widgets"
      :layout="layout"
      :badges="appBadges"
      @change="desktop.updateLayout"
      @edit="desktop.applyDesktopEdit"
      @selection="selectedChanged"
      @undo="undoDesktop"
      @redo="redoDesktop"
      @open="desktop.open"
      @unpin="desktop.unpin"
    />
    <div v-if="storageStatus && !storageStatus.persistent" class="storage-warning" role="status">
      临时内存模式 · 关闭后不保留
    </div>
    <div v-if="error && status === 'ready'" class="desktop-toast" role="alert">
      {{ error
      }}<button class="icon-button" aria-label="关闭提示" @click="error = ''">
        <X :size="16" />
      </button>
    </div>
    <DesktopWindows
      :desktop="desktop"
      :memos="memoReminders.items.value"
      :current-time="currentTime"
      @open-memo="openMemo"
    />
    <MotionTransition
      ><StartMenu
        v-if="menuOpen"
        :apps="availableApps"
        :shortcut-app-ids="preferences.shortcutAppIds"
        :badges="appBadges"
        :user="auth.user"
        :is-highest-administrator="auth.isHighestAdministrator"
        @open="openFromMenu"
        @new-tab="openDesktopTab"
        @pin="desktop.pin"
        @close="menuOpen = false"
        @logout="logout"
        @lock="requestLock"
        @preferences="showPreferences"
        @storage="showStorage"
        @about="showAbout"
    /></MotionTransition>
    <MotionTransition>
      <DesktopContextMenu
        v-if="contextPoint"
        :key="`${contextPoint.x}:${contextPoint.y}:${contextPoint.entryId ?? ''}`"
        :x="contextPoint.x"
        :y="contextPoint.y"
        :icon="Boolean(contextPoint.entryId)"
        :selected-count="contextPoint.entryId ? selectedCount : 0"
        :can-collect="canCollect"
        :can-undo="desktop.edits.canUndo.value"
        :can-redo="desktop.edits.canRedo.value"
        @undo="undoDesktop"
        @redo="redoDesktop"
        @action="desktopIconAction"
        @close="closeDesktopMenu"
        @widgets="pickWidget"
        @grid-settings="openGridSettings"
        @create-folder="createDesktopFolder"
        @settings="openDesktopSettings"
      />
    </MotionTransition>
    <footer class="taskbar">
      <button
        class="start-button"
        v-interactive
        :disabled="status !== 'ready'"
        :class="{ active: menuOpen }"
        aria-label="开始菜单"
        :aria-expanded="menuOpen"
        @click="menuOpen = !menuOpen"
      >
        <LayoutGrid :size="24" />
      </button>
      <div class="taskbar-divider" />
      <div class="task-apps">
        <button
          v-for="item in windows"
          :key="item.id"
          class="task-app"
          v-interactive
          :class="{ running: !item.minimized, active: item.id === activeWindowId }"
          :aria-label="item.title"
          @click="taskClick(item.id)"
        >
          <AppIcon
            :app-id="item.app.id"
            :name="item.app.icon"
            :src="item.app.iconUrl"
            :size="20"
          /><span>{{ item.title }}</span>
          <span v-if="badge(item.app.id)" class="app-badge">{{
            badgeText(badge(item.app.id))
          }}</span>
        </button>
      </div>
      <div class="taskbar-status">
        <button
          v-if="sudo.isElevated"
          type="button"
          class="sudo-taskbar-pill"
          data-testid="sudo-taskbar-indicator"
          :disabled="sudo.revoking"
          aria-label="退出 Sudo 提权"
          aria-description="Sudo 管理员提权生效中，点击立即撤销"
          @click="revokeSudoSession"
        >
          <ShieldCheck :size="14" />
          <span>Sudo {{ sudo.remainingLabel }}</span>
        </button>
        <button
          class="icon-button"
          aria-label="任务与下载中心"
          :disabled="status !== 'ready'"
          :aria-expanded="taskCenterOpen"
          @click="taskCenterOpen = !taskCenterOpen"
        >
          <ListTodo :size="18" /><span v-if="taskStore.runningCount" class="app-badge">{{
            taskStore.runningCount
          }}</span>
        </button>
        <span
          v-if="notifications.offline"
          class="notification-offline"
          aria-description="通知将在网络恢复后自动重连"
          >通知离线</span
        >
        <QuickSettings
          v-if="
            status === 'ready' &&
            !locked &&
            (auth.can('host.audio/read') || auth.can('host.wifi/read'))
          "
          :key="auth.user?.sessionId + devicePermissions"
          v-model="quickOpen"
        />
        <button
          type="button"
          ref="clockTrigger"
          class="taskbar-clock"
          :class="{ active: clockOpen }"
          :aria-description="clockTitle"
          aria-label="日期和时间"
          aria-haspopup="dialog"
          aria-controls="desktop-clock-panel"
          :aria-expanded="clockOpen"
          @click="toggleClock"
          @keydown.esc.stop.prevent="closeClock"
        >
          <span v-if="inboxUnread" class="notification-badge">{{ badgeText(inboxUnread) }}</span>
          <time>{{ time }}</time>
          <span class="clock-date">{{ date }}</span>
        </button>
        <button class="show-desktop" aria-label="显示桌面" @click="desktop.showDesktop()" />
      </div>
    </footer>
    <div v-if="clockOpen" class="clock-dismiss" aria-hidden="true" />
    <MotionTransition preset="panel">
      <ClockPanel
        v-if="clockOpen"
        v-model:expanded="calendarExpanded"
        :apps="availableApps"
        :now="now"
        :memos="memoReminders.items.value"
        :calendar-storage="desktop.calendarStorage.value"
        @open-memo="openMemo"
        @close="closeClock"
    /></MotionTransition>
    <MemoReminderHost
      :memos="memoReminders.pending.value"
      :error="memoReminders.error.value"
      @open="openMemoReminder"
      @dismiss="memoReminders.dismiss"
    />
    <MemoDetail :memo="selectedMemo" @close="selectedMemoId = undefined" />
    <CommandPalette
      :open="commandOpen"
      :initial-query="commandQuery"
      :entries="commandEntries"
      :developer-command="developerCommand"
      @close="commandOpen = false"
    />
    <MotionTransition preset="drawer">
      <TaskCenter v-if="taskCenterOpen" :apps="availableApps" @close="taskCenterOpen = false" />
    </MotionTransition>
    <SystemFileDialogModal v-if="desktop.fileDialog.value" :dialog="desktop.fileDialog.value" />
    <SudoElevationModal />
    <CommonServicesHost :service="desktop.commonServices" />
    <DataUpdateNotices v-if="!locked" />
    <MotionTransition preset="toast"
      ><button
        v-if="notifications.toast"
        class="notification-toast"
        type="button"
        @click="openToast"
      >
        <strong>{{ notifications.toast.title ?? "新通知" }}</strong>
        <span>{{ notifications.toast.body ?? "点击查看" }}</span>
      </button></MotionTransition
    >
    <PreferencesDialog
      :open="preferencesOpen"
      :value="preferences"
      :busy="saving"
      :error="syncError"
      :has-lock-password="hasLockPassword"
      @close="preferencesOpen = false"
      @save="desktop.persistPreferences"
      @reload="desktop.reloadPreferences"
      @configure-lock="configureLockFromPreferences"
    />
    <LocalDataDialog
      v-if="storageOpen"
      :open="storageOpen"
      :coordinator="desktop.storageCoordinator"
      :rows="storageRows"
      :maintenance-busy="desktop.storageMaintenanceBusy.value"
      @close="storageOpen = false"
      @clear-app="desktop.clearAppData"
      @clear-all="desktop.clearLocalData"
      @rebuild="desktop.rebuildLocalData"
      @reload="desktop.reloadStorageFromServer"
      @inspect="desktop.inspectStorage"
    />
    <GridSettingsDialog
      :open="gridSettingsOpen && !locked"
      :resolution="desktop.resolution.value"
      :value="layout.grid ?? defaultGrid"
      :background="background"
      :busy="gridSaving"
      @save="saveGrid"
      @cancel="gridSettingsOpen = false"
    />
    <FormModal
      :open="widgetPicker && !locked"
      title="添加小组件"
      :class="{ 'single-widget-picker': widgetChoices.length <= 1 }"
      confirm-text="添加"
      :show-reset="false"
      :maximizable="false"
      :confirm-disabled="!choice"
      @confirm="addWidget"
      @cancel="widgetPicker = false"
    >
      <p v-if="!widgetChoices.length">当前可用的应用尚未提供小组件。</p>
      <div v-else class="widget-gallery" role="radiogroup" aria-label="选择小组件">
        <WidgetThumbnail
          v-for="item in widgetChoices"
          :key="item.key"
          v-model="selectedWidget"
          :value="item.key"
          :app="item.app"
          :widget="item.widget"
          :added="item.added"
        />
      </div>
    </FormModal>
    <FormModal
      :open="aboutOpen"
      title="关于 Harbor Desktop"
      :show-reset="false"
      :maximizable="false"
      confirm-text="知道了"
      @cancel="aboutOpen = false"
      @confirm="aboutOpen = false"
      ><img class="about-mark" src="/login-assets/harbor-mark.png" alt="Harbor Desktop Logo" />
      <h2>属于你的工作桌面</h2>
      <p class="section-description">Harbor Desktop 0.1.0</p>
      <p>应用独立运行，桌面保持轻盈。通过开始菜单打开应用，在任务栏之间自由切换。</p>
    </FormModal>
    <div class="small-screen">
      <img
        class="small-screen-mark"
        src="/login-assets/harbor-mark.png"
        alt="Harbor Desktop Logo"
      />
      <h2>请使用电脑浏览器</h2>
      <p>将窗口扩大至至少 1024 × 640，以使用完整桌面。</p>
    </div>
  </main>
  <SetLockPassword
    v-if="!locked"
    :open="setupOpen"
    :busy="lockBusy"
    :error="lockError"
    :mode="setupMode"
    @close="setupOpen = false"
    @save="saveLockPassword"
  />
  <LockScreen
    v-if="locked"
    :name="auth.user?.displayName ?? ''"
    :background="background"
    :busy="lockBusy"
    :error="lockError"
    @unlock="screenLock.unlock"
    @logout="lockLogout"
  />
</template>

<style scoped>
.form-modal.single-widget-picker {
  width: 340px;
}
.widget-gallery {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 220px), 1fr));
  gap: 16px;
}
</style>
