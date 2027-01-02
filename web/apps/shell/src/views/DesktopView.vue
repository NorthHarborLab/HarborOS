<script setup lang="ts">
import type { DesktopNavigationDirection } from "@desktop/contracts";
import { isDesktopChoreographyPlan } from "@desktop/contracts";
import { formatDesktopDate, formatDesktopDateTime, formatDesktopTime } from "@desktop/ui/dateTime";
import { createTranslator, setDesktopLocale } from "@desktop/ui/locale";
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { ListTodo, LayoutGrid, ShieldCheck, X } from "lucide-vue-next";
import AiRoutingDialog from "../features/aiAdmin/AiRoutingDialog.vue";
import type { RoutingView } from "../features/desktop/useDesktop";
import AiBudgetDialog from "../features/aiAdmin/AiBudgetDialog.vue";
import { getShellLabels } from "../features/settings/i18n";
import DesktopWindows from "./DesktopWindows.vue";
import CompanionCapsule from "../components/CompanionCapsule.vue";
import CompanionVoiceHud from "../components/CompanionVoiceHud.vue";
import MicaOverlayHost from "../components/MicaOverlayHost.vue";
import { useMindCompanion } from "../features/companion/useMindCompanion";
import type { MindCompanionScreenCardDto } from "../features/companion/types";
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
import SystemSettingsModal from "../features/settings/SystemSettingsModal.vue";
import PersonalCenterModal from "../features/personalCenter/PersonalCenterModal.vue";
import type { SettingsTab, SupportedLocale } from "../features/settings/types";
import { useAuthStore } from "../features/auth/store";
import { useDesktop } from "../features/desktop/useDesktop";
import {
  installDesktopNavigationGuard,
  type DesktopNavigationGuard,
} from "../features/desktop/navigationGuard";
import { useNotificationStore } from "../features/notifications/store";
import { useDesktopFeedbackStore } from "../features/feedback/store";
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
import SecretPickerModal from "../features/dialogs/SecretPickerModal.vue";
import SudoElevationModal from "../features/sudo/SudoElevationModal.vue";
import { useSudoStore } from "../features/sudo/store";
import GovernanceCenterModal from "../features/governance/GovernanceCenterModal.vue";
import { useGovernanceStore } from "../features/governance/store";
import { getGovernanceLabels } from "../features/governance/i18n";
const governance = useGovernanceStore();
const govLabels = computed(() => getGovernanceLabels(auth.user?.preferredLocale));
const taskStore = useDesktopTaskStore();
const taskCenterOpen = ref(false);
const budgetOpen = ref(false);
const commandOpen = ref(false);
const commandQuery = ref("");
const overlayOpen = ref(false);
const overlayPinned = ref(false);
const auth = useAuthStore();
const sudo = useSudoStore();
function openAiLimits() {
  budgetOpen.value = true;
}
const routingView = ref<RoutingView>();
const desktop = useDesktop(openAiLimits, (view) => {
  routingView.value = view;
});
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
} = desktop;
const mindApp = computed(() => availableApps.value.find((app) => app.id === "mistyberry-mind"));
// Use the existing authorized, origin-checked window. No new session or public upload route.
const shareApp = computed(() =>
  availableApps.value.find(
    (app) =>
      app.id === "mistyberry-browser" &&
      app.mbpkgBackend &&
      app.intents?.some((item) => item.id === "mobile-share"),
  ),
);
const shareWindowId = ref<string>();
const openingShare = ref(false);
const shareWindow = computed(() =>
  windows.find(
    (item) =>
      item.id === shareWindowId.value &&
      !item.minimized &&
      item.app.id === shareApp.value?.id &&
      item.app.version === shareApp.value?.version,
  ),
);
async function openMobileShare() {
  if (!shareApp.value || openingShare.value) return;
  openingShare.value = true;
  try {
    shareWindowId.value = (await desktop.open(shareApp.value, { intent: "mobile-share" }))?.id;
  } finally {
    openingShare.value = false;
  }
}
const mindEnabled = computed(() => status.value === "ready" && Boolean(mindApp.value));
const mindHudVisible = computed(
  () =>
    mindEnabled.value && !windows.some((item) => item.app.id === "mistyberry-mind" && !item.minimized),
);
const mindCompanion = useMindCompanion({
  enabled: mindEnabled,
  locale: () => auth.user?.preferredLocale,
  onVoiceFallbackWarning: () => {
    void feedback.tip({ type: "warning", content: govLabels.value.mindHudVoiceFallback });
  },
  onError: (reason) => {
    const content = reason instanceof Error ? reason.message : govLabels.value.actionError;
    void feedback.tip({ type: "error", content });
  },
});
watch([mindHudVisible, overlayOpen], ([hudVisible, panelOpen]) => {
  // 工作条和侧栏共享麦克风，两个入口都隐藏后不再收音。
  if (!hudVisible && !panelOpen && mindCompanion.isListening.value) mindCompanion.interruptVoice();
});
async function openMindStudio() {
  if (mindApp.value) {
    await desktop.open(mindApp.value, { intent: "open-voice-console" });
  }
}
async function runMindCard(card: MindCompanionScreenCardDto) {
  try {
    if (card.choreographyJson) {
      const plan: unknown = JSON.parse(card.choreographyJson);
      if (!isDesktopChoreographyPlan(plan)) throw new Error("invalid_plan");
      const result = await desktop.choreograph(plan);
      if (!result.ok || result.rejectedAppIds.length) throw new Error("layout_failed");
      if (!card.targetReference) return;
    }
    if (card.targetAppId && card.targetIntent && card.targetReference) {
      await desktop.sendDesktopIntent({
        appId: card.targetAppId,
        intent: card.targetIntent,
        payload:
          card.targetAppId === "mistyberry-board"
            ? { workspaceId: card.targetReference }
            : { reference: card.targetReference },
      });
    } else {
      const target = availableApps.value.find((app) => app.id === card.targetAppId);
      if (target) await desktop.open(target);
    }
  } catch {
    void feedback.tip({ type: "error", content: govLabels.value.actionError });
  }
}
const menuOpen = ref(false),
  settingsOpen = ref(false),
  personalCenterOpen = ref(false),
  settingsTab = ref<SettingsTab>("personalization"),
  clockOpen = ref(false);
const settingsModalRef = ref<InstanceType<typeof SystemSettingsModal>>();
const personalCenterModalRef = ref<InstanceType<typeof PersonalCenterModal>>();
const quickOpen = ref(false);
function clearLegacyScreenLockFlags(): void {
  try {
    const keys: string[] = [];
    for (let i = 0; i < sessionStorage.length; i += 1) {
      const key = sessionStorage.key(i);
      if (key?.startsWith("mistyberry:screen-lock:active:v2:")) keys.push(key);
    }
    for (const key of keys) sessionStorage.removeItem(key);
  } catch {
    // Ignore storage access errors in restricted contexts.
  }
}
let navigationGuard: DesktopNavigationGuard | undefined;
watch(desktop.userInteractionRevision, () => {
  navigationGuard?.notifyUserInteraction();
});
onMounted(() => {
  clearLegacyScreenLockFlags();
  desktop.setLocked(false);
  navigationGuard = installDesktopNavigationGuard({
    onNavigate: (direction) => {
      void handleDesktopNavigation(direction);
    },
  });
});
onBeforeUnmount(() => {
  navigationGuard?.stop();
  navigationGuard = undefined;
});
watch(
  () => auth.user?.preferredLocale,
  (locale) => {
    setDesktopLocale(locale);
    document.documentElement.lang = locale === "en-US" ? "en-US" : "zh-CN";
  },
  { immediate: true },
);
const devicePermissions = computed(() =>
  auth.permissions
    .filter((p) => p.startsWith("host.audio/") || p.startsWith("host.wifi/"))
    .join(","),
);
watch([menuOpen, clockOpen, taskCenterOpen, commandOpen], (visible) => {
  if (visible.some(Boolean)) quickOpen.value = false;
});
watch([devicePermissions, status], () => {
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
watch([desktop.resolution, status], () => {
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
  if (status.value !== "ready" || !(event.target instanceof Element)) return;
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
function openPersonalCenter() {
  personalCenterOpen.value = true;
  settingsOpen.value = false;
  menuOpen.value = false;
  clockOpen.value = false;
  closeDesktopMenu();
}
function openSettings(tab: SettingsTab = "personalization") {
  settingsTab.value = tab;
  settingsOpen.value = true;
  personalCenterOpen.value = false;
  menuOpen.value = false;
  clockOpen.value = false;
  closeDesktopMenu();
}
function openDesktopSettings() {
  openSettings("personalization");
}
watch([menuOpen, settingsOpen, personalCenterOpen, clockOpen], (values) => {
  if (values.some(Boolean)) closeDesktopMenu();
});
watch([menuOpen, settingsOpen, personalCenterOpen], (values) => {
  if (values.some(Boolean)) clockOpen.value = false;
});
function openDesktopTab() {
  if (status.value !== "ready") return;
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
async function requestLock() {
  if (
    (windows.some((item) => item.dirty) || pending.value) &&
    !(await feedback.question(
      "锁屏将退出当前会话并返回登录页，未保存内容将丢失，仍然锁屏？",
      "锁屏",
      "锁定并退出",
    ))
  )
    return;
  menuOpen.value = false;
  settingsOpen.value = false;
  budgetOpen.value = false;
  routingView.value = undefined;
  personalCenterOpen.value = false;
  clockOpen.value = false;
  taskCenterOpen.value = false;
  commandOpen.value = false;
  overlayOpen.value = false;
  closeDesktopMenu();
  try {
    await auth.logout();
  } catch {
    auth.error = "本机凭据已清除，但服务端会话撤销未完成";
  } finally {
    clearLegacyScreenLockFlags();
  }
}
async function refreshLocale(nextLocale: SupportedLocale) {
  document.documentElement.lang = nextLocale;
  await auth.refreshAccess();
  await desktop.refreshCatalog();
}
const now = ref(new Date());
const currentTime = () => now.value;
const memoReminders = useMemoReminders({
  identity: () => (status.value === "ready" ? desktop.identity.value : undefined),
  storage: desktop.wrapStorage,
  enabled: () => status.value === "ready",
  now: currentTime,
});
const selectedMemoId = ref<string>();
const selectedMemo = computed(() =>
  memoReminders.items.value.find((memo) => memo.id === selectedMemoId.value),
);
watch(
  () => desktop.identity.value?.accountId,
  () => {
    selectedMemoId.value = undefined;
  },
);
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
const t = createTranslator({
  restoreHeader: { "zh-CN": "右键恢复系统标题栏", "en-US": "Right-click to restore the title bar" },
  share: { "zh-CN": "分享到探索舱", "en-US": "Share to Scout" },
  leaveShare: { "zh-CN": "退出分享", "en-US": "Close sharing" },
  desktopSize: {
    "zh-CN": "将窗口扩大至至少 1024 × 640，以使用完整桌面。",
    "en-US": "Use a window of at least 1024 × 640 for the full desktop.",
  },
  desktopOnly: { "zh-CN": "请使用电脑浏览器", "en-US": "Use a desktop browser" },
  elevate: { "zh-CN": "申请 Sudo 提权", "en-US": "Request Sudo elevation" },
  revoke: { "zh-CN": "取消 Sudo 提权", "en-US": "Revoke Sudo elevation" },
  countdown: { "zh-CN": "Sudo {time}", "en-US": "Sudo {time}" },
  taskbar: { "zh-CN": "桌面任务栏", "en-US": "Desktop taskbar" },
  governance: { "zh-CN": "右键打开{center}", "en-US": "Right-click to open {center}" },
  revoked: { "zh-CN": "已取消当前会话的 Sudo 提权", "en-US": "Sudo elevation revoked" },
  denied: { "zh-CN": "当前账号没有 Sudo 提权权限", "en-US": "This account cannot use Sudo" },
  elevateFailed: { "zh-CN": "申请 Sudo 提权失败", "en-US": "Could not request Sudo elevation" },
  revokeFailed: { "zh-CN": "取消 Sudo 提权失败", "en-US": "Could not revoke Sudo elevation" },
});
const sudoAction = computed(() => t(sudo.isElevated ? "revoke" : "elevate"));
const governanceHint = computed(() => t("governance", { center: govLabels.value.taskbarButton }));
const sudoPending = ref(false);
const sudoBusy = computed(() => sudoPending.value || sudo.revoking || sudo.promptOpen);
const sudoController = new AbortController();
onBeforeUnmount(() => sudoController.abort());

async function toggleSudoSession() {
  if (sudoBusy.value) return;
  const elevated = sudo.isElevated;
  const { signal } = sudoController;
  sudoPending.value = true;
  try {
    if (elevated) {
      await sudo.revoke(signal);
      await feedback.tip({ type: "info", content: t("revoked") });
    } else {
      await sudo.requestElevation({ appName: t("taskbar"), signal });
    }
  } catch (caught) {
    const code = caught instanceof Error && "code" in caught ? caught.code : undefined;
    if (signal.aborted || code === "USER_CANCELLED") return;
    const message =
      caught instanceof Error ? caught.message : t(elevated ? "revokeFailed" : "elevateFailed");
    await feedback.tip({
      type: "error",
      content: code === "sudo_not_permitted" ? t("denied") : message,
    });
  } finally {
    sudoPending.value = false;
  }
}
const activeWindowId = computed(() => {
  const visible = windows.filter((item) => !item.minimized);
  if (!visible.length) return undefined;
  return visible.reduce((top, item) => (item.zIndex > top.zIndex ? item : top)).id;
});
async function handleDesktopNavigation(direction: DesktopNavigationDirection): Promise<void> {
  if (settingsOpen.value) {
    await settingsModalRef.value?.handleNavigation(direction);
    return;
  }
  if (personalCenterOpen.value) {
    await personalCenterModalRef.value?.handleNavigation(direction);
    return;
  }
  if (direction === "back") {
    if (contextPoint.value) {
      closeDesktopMenu(true);
      return;
    }
    if (commandOpen.value) {
      commandOpen.value = false;
      return;
    }
    if (gridSettingsOpen.value) {
      gridSettingsOpen.value = false;
      return;
    }
    if (widgetPicker.value) {
      widgetPicker.value = false;
      return;
    }
    if (selectedMemoId.value) {
      selectedMemoId.value = undefined;
      return;
    }
    if (taskCenterOpen.value) {
      taskCenterOpen.value = false;
      return;
    }
    if (quickOpen.value) {
      quickOpen.value = false;
      return;
    }
    if (clockOpen.value) {
      closeClock();
      return;
    }
    if (menuOpen.value) {
      menuOpen.value = false;
      return;
    }
  }
  const activeId = activeWindowId.value;
  if (activeId) {
    desktop.navigateWindow(activeId, direction);
  }
}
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
  if (status.value !== "ready") return;
  if (!overlayPinned.value) overlayOpen.value = false;
  commandQuery.value = query;
  commandOpen.value = true;
  menuOpen.value = false;
  clockOpen.value = false;
  taskCenterOpen.value = false;
}
function toggleOverlay() {
  if (status.value !== "ready") return;
  overlayOpen.value = !overlayOpen.value;
  if (overlayOpen.value) {
    menuOpen.value = clockOpen.value = quickOpen.value = false;
    taskCenterOpen.value = commandOpen.value = false;
    closeDesktopMenu();
  }
}
function commandShortcut(event: KeyboardEvent) {
  if (
    event.altKey &&
    !event.ctrlKey &&
    !event.metaKey &&
    !event.shiftKey &&
    (event.code === "Space" || event.key === " ") &&
    !event.defaultPrevented &&
    !event.isComposing
  ) {
    if (status.value !== "ready") return;
    event.preventDefault();
    if (!event.repeat) toggleOverlay();
    return;
  }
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
    { id: "desktop:lock", title: "锁定屏幕", detail: "退出当前会话并返回登录页", run: requestLock },
    {
      id: "desktop:tasks",
      title: "任务与下载中心",
      detail: "桌面操作",
      run: () => {
        taskCenterOpen.value = true;
      },
    },
    {
      id: "desktop:settings:personalization",
      title: "设置 · 个性化",
      detail: "主题、强调色与壁纸",
      run: () => openSettings("personalization"),
    },
    {
      id: "desktop:settings:locale",
      title: "设置 · 语言与时区",
      detail: "界面语言与显示时区",
      run: () => openSettings("locale"),
    },
    {
      id: "desktop:settings:storage",
      title: "设置 · 应用数据",
      detail: "服务器双写与缓存管理",
      run: () => openSettings("storage"),
    },
    {
      id: "desktop:settings:status",
      title: "设置 · 服务状态",
      detail: "微内核 8 个基础子系统状态",
      run: () => openSettings("status"),
    },
    {
      id: "desktop:settings:security",
      title: "设置 · 安全策略",
      detail: "会话、Sudo 与系统默认参数",
      run: () => openSettings("security"),
    },
    {
      id: "desktop:settings:about",
      title: "设置 · 关于桌面",
      detail: "版本、运行环境与当前账号",
      run: () => openSettings("about"),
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
    {
      id: "desktop:governance",
      title: govLabels.value.commandTitle,
      detail: govLabels.value.commandDetail,
      run: () => void governance.openCenter(),
    },
  ];
  if (auth.isHighestAdministrator) {
    const labels = getShellLabels(auth.user?.preferredLocale);
    common.push({
      id: "desktop:ai-limits",
      title: "AI " + labels.aiLimits,
      detail: labels.aiLimitsDetail,
      keywords: ["AI", "budget", "limits", "限额", "用量", "预算"],
      run: openAiLimits,
    });
  }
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
      <button class="button secondary" @click="requestLock">锁屏</button>
    </div>
    <div v-else class="desktop-loading" role="status"><span class="spinner" />正在连接桌面…</div>
  </section>
  <main
    v-if="desktop.identity.value"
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
      :widget-apps="availableApps"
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
    <AiRoutingDialog
      v-if="routingView && auth.isHighestAdministrator"
      :key="routingView"
      :view="routingView"
      :apps="availableApps"
      :locale="auth.user?.preferredLocale"
      @close="routingView = undefined"
    />
    <AiBudgetDialog
      v-if="budgetOpen && auth.isHighestAdministrator"
      :apps="availableApps"
      :locale="auth.user?.preferredLocale"
      @close="budgetOpen = false"
    />
    <DesktopWindows
      :share-window-id="shareWindow?.id"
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
        @profile="openPersonalCenter"
        @settings="openSettings('personalization')"
        @lock="requestLock"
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
          :title="item.headerless ? t('restoreHeader') : undefined"
          @contextmenu="item.headerless && ($event.preventDefault(), desktop.restoreHeader(item))"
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
        <CompanionCapsule
          :locale="auth.user?.preferredLocale"
          :state="desktop.companionState.value"
          :active="overlayOpen"
          @toggle="toggleOverlay"
        />
        <button
          type="button"
          class="taskbar-sudo"
          :class="sudo.isElevated ? 'sudo-taskbar-pill' : 'icon-button'"
          data-testid="sudo-taskbar-button"
          :disabled="status !== 'ready' && !sudo.isElevated"
          :aria-disabled="sudoBusy || undefined"
          :aria-busy="sudoBusy"
          :aria-label="sudoAction"
          :aria-description="
            sudo.isElevated ? `${sudo.remainingLabel} · ${governanceHint}` : governanceHint
          "
          :aria-haspopup="sudo.isElevated ? undefined : 'dialog'"
          :title="`${sudoAction} · ${governanceHint}`"
          @click="toggleSudoSession"
          @contextmenu.prevent="!sudoBusy && governance.openCenter()"
        >
          <ShieldCheck :size="sudo.isElevated ? 14 : 18" aria-hidden="true" />
          <span v-if="sudo.isElevated" data-testid="sudo-taskbar-indicator">{{
            t("countdown", { time: sudo.remainingLabel })
          }}</span>
          <span
            v-if="governance.badgeCount > 0"
            class="app-badge"
            data-testid="governance-taskbar-badge"
            >{{ badgeText(governance.badgeCount) }}</span
          >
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
          v-if="status === 'ready' && (auth.can('host.audio/read') || auth.can('host.wifi/read'))"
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
    <CompanionVoiceHud
      :visible="mindHudVisible"
      v-model:collapsed="mindCompanion.hudCollapsed.value"
      v-model:draft="mindCompanion.draftText.value"
      :voice-state="mindCompanion.voiceState.value"
      :is-listening="mindCompanion.isListening.value"
      :is-busy="mindCompanion.isBusy.value"
      :audio-level="mindCompanion.audioLevel.value"
      :vital-flux-percent="mindCompanion.vitalFluxPercent.value"
      :brain-core-mode="mindCompanion.brainCoreMode.value"
      :brief-turn="mindCompanion.visibleHudBriefTurn.value"
      :primary-card="mindCompanion.primaryCardOf(mindCompanion.visibleHudBriefTurn.value)"
      :locale="auth.user?.preferredLocale"
      @send-text="() => void mindCompanion.submitTurn(undefined, 'text')"
      @toggle-voice="() => void mindCompanion.toggleVoiceTalk()"
      @interrupt-voice="mindCompanion.interruptVoice()"
      @replay-brief="(turn) => mindCompanion.replayBrief(turn)"
      @dismiss-brief="mindCompanion.dismissHudBrief()"
      @run-card="(card) => void runMindCard(card)"
      @open-dock="overlayOpen = true"
      @open-studio="() => void openMindStudio()"
    />
    <MicaOverlayHost
      v-model:open="overlayOpen"
      v-model:pinned="overlayPinned"
      v-model:mind-draft="mindCompanion.draftText.value"
      :locale="auth.user?.preferredLocale"
      :companion-state="desktop.companionState.value"
      :presence="desktop.presenceSnapshot.value"
      :proposals="desktop.companionProposals.value"
      :pending-governance-count="governance.badgeCount"
      :mind-enabled="mindEnabled"
      :mind-turns="mindCompanion.turns.value"
      :mind-voice-state="mindCompanion.voiceState.value"
      :mind-listening="mindCompanion.isListening.value"
      :mind-busy="mindCompanion.isBusy.value"
      :mind-voice-enabled="mindCompanion.voiceEnabled.value"
      :mind-brain-core="mindCompanion.brainCoreMode.value"
      @open-governance="governance.openCenter()"
      @decide-proposal="(id, decision) => void desktop.decideProposal(id, decision)"
      @arrange-proposal="(proposal) => void desktop.arrangeProposal(proposal)"
      @attach-references="(refs) => mindCompanion.setAttachedReferences(refs)"
      @send-mind-text="() => void mindCompanion.submitTurn(undefined, 'text')"
      @toggle-mind-voice="() => void mindCompanion.toggleVoiceTalk()"
      @interrupt-mind-voice="mindCompanion.interruptVoice()"
      @toggle-mind-voice-reply="() => void mindCompanion.toggleVoiceReplyEnabled()"
      @replay-mind-brief="(turn) => mindCompanion.replayBrief(turn)"
      @run-mind-card="(card) => void runMindCard(card)"
      @open-mind-studio="() => void openMindStudio()"
    />
    <GovernanceCenterModal :locale="auth.user?.preferredLocale" />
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
    <SecretPickerModal v-if="desktop.secretDialog.value" :dialog="desktop.secretDialog.value" />
    <SudoElevationModal />
    <CommonServicesHost :service="desktop.commonServices" />
    <DataUpdateNotices />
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
    <SystemSettingsModal
      ref="settingsModalRef"
      :open="settingsOpen"
      :tab="settingsTab"
      :preferences="preferences"
      :saving-preferences="saving"
      :preferences-error="syncError"
      :coordinator="desktop.storageCoordinator"
      :storage-rows="storageRows"
      :storage-busy="desktop.storageMaintenanceBusy.value"
      :user="auth.user"
      :is-admin="auth.isHighestAdministrator"
      :save-preferences="desktop.persistPreferences"
      :refresh-locale="refreshLocale"
      @update:tab="settingsTab = $event"
      @close="settingsOpen = false"
      @reload-preferences="desktop.reloadPreferences"
      @clear-app="desktop.clearAppData"
      @clear-all="desktop.clearLocalData"
      @rebuild-storage="desktop.rebuildLocalData"
      @reload-storage="desktop.reloadStorageFromServer"
      @inspect-storage="desktop.inspectStorage"
    />
    <PersonalCenterModal
      ref="personalCenterModalRef"
      :open="personalCenterOpen"
      :user="auth.user"
      @close="personalCenterOpen = false"
      @updated="() => void auth.refreshAccess()"
      @signed-out="() => void auth.logout()"
    />
    <GridSettingsDialog
      :open="gridSettingsOpen"
      :resolution="desktop.resolution.value"
      :value="layout.grid ?? defaultGrid"
      :background="background"
      :busy="gridSaving"
      @save="saveGrid"
      @cancel="gridSettingsOpen = false"
    />
    <FormModal
      :open="widgetPicker"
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
    <div class="small-screen" :class="{ 'is-sharing': shareWindow }">
      <div v-if="shareWindow" class="share-header">
        <strong>{{ t("share") }}</strong>
        <button type="button" class="button" @click="desktop.close(shareWindow)">
          {{ t("leaveShare") }}
        </button>
      </div>
      <template v-else>
        <img
          class="small-screen-mark mistyberry-mark"
          src="/login-assets/mistyberry-mark.png"
          alt="MistyBerry Desktop Logo"
        />
        <h2>{{ shareApp ? shareApp.name : t("desktopOnly") }}</h2>
        <button
          v-if="shareApp"
          type="button"
          class="button primary"
          :disabled="openingShare || status !== 'ready'"
          @click="openMobileShare"
        >
          {{ t("share") }}
        </button>
        <p>{{ t("desktopSize") }}</p>
      </template>
    </div>
  </main>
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
