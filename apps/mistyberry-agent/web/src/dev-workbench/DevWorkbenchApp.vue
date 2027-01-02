<script setup lang="ts">
import ExtensionPanel from "@mistyberry/dev-editor/extensions";
import {
  AppLoadingOverlay,
  AppPageTransition,
  type DesktopDevTask,
  type DesktopDevSession,
  type DesktopNotification,
} from "@mistyberry/desktop-sdk";
import { useProjectTeam } from "./useProjectTeam";
import { findTaskNotification, openTaskNotification } from "./helpers/taskNotifications";
import { formatErrorMessage } from "./helpers/validationAndState";
import { knowledgeSize } from "./helpers/knowledge";
import { attachmentSize } from "./helpers/attachments";
import { useWindowSettings } from "@mistyberry/desktop-sdk/ui/useWindowSettings";
import { tFeedback } from "./agentFeedback";
import DevMaintenanceModal from "./components/DevMaintenanceModal.vue";
import {
  X,
  Share2,
  ShieldCheck,
  ListChecks,
  MessagesSquare,
  CodeXml,
  Copy,
  FolderGit2,
  GitBranch,
  Globe,
  Boxes,
  GitFork,
  MessageSquareText,
  NotebookTabs,
  Blocks,
  Files,
  RefreshCw,
  ServerCog,
  Terminal,
} from "lucide-vue-next";
import {
  defineAsyncComponent,
  computed,
  onBeforeUnmount,
  onMounted,
  reactive,
  ref,
  shallowRef,
  watch,
} from "vue";
import { isAgentEnglish, tAgent } from "./agentLocale";
import { editingModel } from "./helpers/inlineEdit";
import { preventComposingSubmit } from "./helpers/keyboard";
import type { DebugSources, DebugReveal } from "./helpers/debugSources";
import type TerminalDock from "./components/TerminalDock.vue";
import DockWorkspace from "@mistyberry/dev-editor/workspace";
import { defaultLayout, useWorkspace } from "@mistyberry/dev-editor/layout";
import SessionNavigator from "./components/SessionNavigator.vue";
import FileNavigator from "./components/FileNavigator.vue";
import EditorDock from "./components/EditorDock.vue";
import WorkspaceBrowser from "./components/WorkspaceBrowser.vue";
import PhotosSearch from "./components/PhotosSearch.vue";

import AgentConversationPane from "./components/AgentConversationPane.vue";
import BranchCreateModal from "@mistyberry/dev-editor/git-branch";
import CommitDetailModal from "./components/CommitDetailModal.vue";
import DiffReviewModal from "./components/DiffReviewModal.vue";
import SideChat from "./components/SideChat.vue";
import { useSideChat } from "./useSideChat";
import SessionArtifacts from "./components/SessionArtifacts.vue";
import GitMenus from "@mistyberry/dev-editor/git-menus";
import { confirmGitAction, provideGitMenu } from "@mistyberry/dev-editor/helpers/gitMenu";
import type {
  DesktopDevGitBranchOperationResult,
  DesktopDevGitSyncResult,
} from "@mistyberry/desktop-sdk";
import GitLogDock from "@mistyberry/dev-editor/git-log";
import GitPatch from "@mistyberry/dev-editor/git-patch";
import type { GitPatchFile } from "@mistyberry/dev-editor/helpers/gitLog";
import type { CategorizedGitFile } from "./definitions/types";
import UnifiedDiffViewer from "./components/UnifiedDiffViewer.vue";
import GitReviewPane from "@mistyberry/dev-editor/git-review";
import NativeHistoryModal from "./components/NativeHistoryModal.vue";
import LeftNavigatorPane from "./components/LeftNavigatorPane.vue";
import ProjectDirectoryModal from "./components/ProjectDirectoryModal.vue";
import ProjectFormModal from "./components/ProjectFormModal.vue";
import RemoteFormModal from "@mistyberry/dev-editor/git-remote";
import SshKeyCenterModal from "@mistyberry/dev-editor/git-ssh";
import WorktreeFormModal from "./components/WorktreeFormModal.vue";
import { formatSessionStatusMeta } from "./definitions/constants";
import type { DesktopDevProject } from "./definitions/types";
import { useDevWorkbench } from "./useDevWorkbench";

const wb = useDevWorkbench();
const browserPanel = ref<InstanceType<typeof WorkspaceBrowser>>();
const conversation = ref<InstanceType<typeof AgentConversationPane>>();
const verificationScope = computed(() =>
  [wb.activeWorkspaceId.value, wb.activeSessionId.value, wb.composerParams.value.apiMode].join("/"),
);
const maintenanceOpen = ref(false);
function restoreDefaultDockLayout() {
  const current = dock.settings.value;
  if (!current) return;
  dock.settings.value = {
    ...defaultLayout(dock.views),
    commit: current.commit,
    explorer: current.explorer,
  };
}
function clearDockSettings() {
  dock.settings.value = undefined;
}
useWindowSettings(wb.client, {
  enabled: () => wb.ready.value && wb.canRead.value,
  open: maintenanceOpen,
  label: "工作区与后台任务设置",
});
const dockViews = reactive([
  {
    id: "projects",
    label: tAgent("项目与工作区", "Projects & Workspaces"),
    icon: FolderGit2,
    edge: "left" as const,
    initial: true,
    testId: "toggle-left-pane",
  },
  {
    id: "sessions",
    label: tAgent("会话", "Sessions"),
    icon: MessageSquareText,
    edge: "left" as const,
  },
  { id: "files", label: tAgent("资源管理器", "Explorer"), icon: Files, edge: "left" as const },
  {
    id: "git",
    label: tAgent("Git 源代码管理", "Source Control"),
    icon: GitFork,
    edge: "right" as const,
    initial: true,
    testId: "toggle-right-pane",
  },
  {
    id: "extensions",
    label: tAgent("扩展", "Extensions"),
    icon: Blocks,
    edge: "left" as const,
    keep: true,
  },
  { id: "gitLog", label: tAgent("Git 日志", "Git Log"), icon: GitBranch, edge: "bottom" as const },
  { id: "artifacts", label: tAgent("会话产物", "Artifacts"), icon: Boxes, edge: "right" as const },
  { id: "side", label: tAgent("侧聊", "Side Chat"), icon: MessagesSquare, edge: "right" as const },
  {
    id: "editor",
    label: tAgent("内嵌编辑器", "Editor"),
    icon: CodeXml,
    edge: "right" as const,
    keep: true,
    testId: "layout-ide",
  },
  {
    id: "terminal",
    label: tAgent("工作区终端", "Terminal"),
    icon: Terminal,
    edge: "bottom" as const,
    keep: true,
    transient: true,
    testId: "toggle-terminal",
  },
  {
    id: "tasks",
    label: tAgent("任务中心", "Tasks"),
    icon: ListChecks,
    edge: "bottom" as const,
    testId: "task-center",
    transient: true,
  },
  {
    id: "shares",
    label: tAgent("受限分享", "Shares"),
    icon: Share2,
    edge: "right" as const,
    testId: "share-center",
    transient: true,
  },
  {
    id: "forge",
    label: tAgent("代码托管", "Forge"),
    icon: NotebookTabs,
    edge: "bottom" as const,
    transient: true,
  },
]);
const dockViewLabels: Record<string, [string, string]> = {
  projects: ["项目与工作区", "Projects & Workspaces"],
  sessions: ["会话", "Sessions"],
  files: ["资源管理器", "Explorer"],
  git: ["Git 源代码管理", "Source Control"],
  extensions: ["扩展", "Extensions"],
  gitLog: ["Git 日志", "Git Log"],
  artifacts: ["会话产物", "Artifacts"],
  side: ["侧聊", "Side Chat"],
  editor: ["内嵌编辑器", "Editor"],
  terminal: ["工作区终端", "Terminal"],
  tasks: ["任务中心", "Tasks"],
  shares: ["受限分享", "Shares"],
  forge: ["代码托管", "Forge"],
};
watch(isAgentEnglish, () => {
  for (const view of dockViews) {
    const pair = dockViewLabels[view.id];
    if (pair) view.label = tAgent(pair[0], pair[1]);
  }
});
const dock = useWorkspace("agent", dockViews, wb.client.storage);
watch(
  () => dock.layout.value.gitTab,
  (tab) => {
    if (wb.rightActiveTab.value !== tab) wb.setRightActiveTab(tab);
  },
);
watch(wb.rightActiveTab, (tab) => {
  dock.layout.value.gitTab = tab;
});
const review = ref<GitPatchFile | "working">();
watch(wb.activeWorkspaceId, () => {
  review.value = undefined;
});
watch(wb.selectedDiffTarget, (target) => {
  if (!target && review.value === "working") review.value = undefined;
});
function previewChange(file?: CategorizedGitFile) {
  if (!file) return;
  wb.selectGitFile(file);
  review.value = "working";
  if (dock.width.value < 640) dock.hide("git");
}
function showRemotes() {
  dock.show("git");
  wb.setRightActiveTab("branches");
}
const editorVisible = computed(() => dock.visible("editor"));
const terminalPane = shallowRef<typeof TerminalDock>();
const terminalVisible = computed(() => dock.visible("terminal"));
const terminalTarget = computed(() => {
  const space = wb.activeWorkspace.value;
  if (
    !space ||
    !wb.canRead.value ||
    !wb.terminalAllowed.value ||
    space.projectId !== wb.activeProjectId.value ||
    !space.worktreePath ||
    space.existsOnDisk === false
  )
    return;
  return { projectId: space.projectId, id: space.id, root: space.worktreePath };
});
let terminalLoad = 0;
function closeTerminal() {
  terminalLoad++;
  dock.hide("terminal");
  terminalPane.value = undefined;
}
watch(() => JSON.stringify(terminalTarget.value), closeTerminal, { flush: "sync" });
watch(terminalVisible, async (visible) => {
  const load = ++terminalLoad;
  if (!visible || !terminalTarget.value || terminalPane.value) return;
  try {
    const component = await import("./components/TerminalDock.vue");
    if (load === terminalLoad && terminalTarget.value) terminalPane.value = component.default;
  } catch {
    if (load !== terminalLoad) return;
    closeTerminal();
    void wb.feedback.tip.error(tFeedback("terminalLoadFailed"));
  }
});
watch(
  () => dock.enabled("terminal"),
  (enabled) => {
    if (!enabled) closeTerminal();
  },
);
const editorReceiver = computed(() =>
  editingModel(wb.composerParams.value, wb.discovery.catalog.value, wb.canCustom.value),
);
function editApplied() {
  void wb.feedback.tip.success(tFeedback("editApplied"));
}
const dirtyEditor = ref(false);
const CheckpointDialog = defineAsyncComponent(() => import("./components/CheckpointDialog.vue"));
const ForgePanel = defineAsyncComponent(() => import("./components/ForgePanel.vue"));

watch(
  [wb.activeWorkspaceId, wb.activeProjectId, wb.forgeRead, wb.forgeWrite],
  () => {
    dock.hide("forge");
  },
  { flush: "sync" },
);
const checkpointsOpen = ref(false);
const IsolatedAgentDialog = defineAsyncComponent(
  () => import("./components/IsolatedAgentDialog.vue"),
);
const isolatedOpen = ref(false);
const ShareCenter = defineAsyncComponent(() => import("./components/ShareCenter.vue"));

const reviewApi = computed(() =>
  wb.canReviewThreads.value && wb.windowVisible.value ? wb.client.devWorkbench : undefined,
);
const ownerReviewApi = computed(() =>
  wb.sessionRead.value && wb.shareManage.value ? reviewApi.value : undefined,
);
const hasShares = computed(() => wb.shareManage.value || wb.shareRead.value);
watch(
  [
    wb.activeWorkspaceId,
    wb.windowVisible,
    wb.sessionRead,
    wb.canQuote,
    wb.canReviewThreads,
    wb.shareManage,
    wb.shareRead,
  ],
  () => {
    dock.hide("shares");
  },
  { flush: "sync" },
);
const TaskCenter = defineAsyncComponent(() => import("./components/TaskCenter.vue"));

async function teamSent(session: DesktopDevSession) {
  if (session.workspaceId === wb.activeWorkspaceId.value) await wb.onDispatched(session);
}
const teamBook = useProjectTeam(wb.client.devWorkbench, () => wb.customGranted.value);
watch(
  wb.activeProjectId,
  () => {
    if (!teamBook.dirty.value) teamBook.reset();
  },
  { flush: "sync" },
);

watch(
  [wb.canQuote, wb.goalGranted, wb.customGranted, wb.inboxRead, wb.inboxMark],
  () => {
    dock.hide("tasks");
    teamBook.reset();
  },
  { flush: "sync" },
);
function checkTaskSwitch(task: DesktopDevTask) {
  if (task.workspaceId !== wb.activeWorkspaceId.value) {
    if (dirtyEditor.value) throw new Error("请先保存当前工作区的编辑，再切换到其他工作区");
    if (terminalPane.value) throw new Error("切换工作区会断开终端，请先关闭当前工作区终端");
  }
  if (task.sessionId !== wb.activeSessionId.value && wb.goal.automatic.value)
    throw new Error("当前目标正在连续推进，请先暂停续发");
}
function refreshAfterMerge(workspaceId: string) {
  if (wb.activeWorkspaceId.value !== workspaceId) return;
  void wb.refreshGitStatus(true);
  void wb.refreshGitLog(true);
  void wb.refreshGitBranches(true);
}
async function openTask(task: DesktopDevTask) {
  checkTaskSwitch(task);
  await wb.openTask(task, () => checkTaskSwitch(task));
  dock.hide("tasks");
  dock.hide("editor");
}
let stopped = false;
let stopNotices: (() => void) | undefined;
let initialized = false;
let pendingNotice: string | undefined;
let reading = false;
async function visitNotification(item: DesktopNotification) {
  if (!wb.canQuote.value || !wb.inboxRead.value) throw new Error("当前无权打开研发会话通知");
  await openTaskNotification(
    wb.client.devWorkbench,
    wb.client.notifications,
    item,
    wb.customGranted.value,
    openTask,
    () => !stopped && wb.canQuote.value && wb.inboxRead.value,
    () => wb.inboxMark.value,
  );
}
async function openPending() {
  if (!initialized || reading || stopped) return;
  reading = true;
  try {
    while (pendingNotice && !stopped) {
      const id = pendingNotice;
      pendingNotice = undefined;
      try {
        if (!wb.inboxRead.value || !wb.canQuote.value) throw new Error("当前无权打开研发会话通知");
        const item = await findTaskNotification(
          wb.client.notifications,
          id,
          () => !stopped && !pendingNotice && wb.inboxRead.value,
        );
        if (item) await visitNotification(item);
      } catch (error) {
        if (!stopped)
          void wb.feedback.tip.error(formatErrorMessage(error, tFeedback("taskNoticeOpenFailed")));
      }
    }
  } finally {
    reading = false;
  }
}
const editorVersion = ref(0);
const gitMenu = provideGitMenu();
const gitCompareRequest = ref<{ base: string; target: string; revision: number } | null>(null);
let gitCompareRevision = 0;
function startGitBranchCompare(base: string, target: string) {
  gitCompareRequest.value = { base, target, revision: ++gitCompareRevision };
  dock.show("gitLog");
}
watch(wb.activeWorkspaceId, () => {
  gitCompareRequest.value = null;
});
const gitRevision = ref(0);
const gitBusy = computed(
  () =>
    wb.gitActionBusy.value || wb.committing.value || wb.branchSaving.value || !!wb.syncingOp.value,
);
async function checkoutBranch(name: string) {
  const id = wb.activeWorkspaceId.value;
  if (!id || gitBusy.value || !wb.canWriteGit.value) return;
  if (dirtyEditor.value) {
    void wb.feedback.tip.error(tFeedback("saveEditorFirst"));
    return;
  }
  try {
    if (
      !(await confirmGitAction(
        wb.feedback.message,
        "切换本地分支",
        "确认检出分支「" + name + "」？",
        "检出",
      ))
    )
      return;
    if (id !== wb.activeWorkspaceId.value || dirtyEditor.value || gitBusy.value) return;
    await wb.checkoutExistingBranch(name);
  } catch (e) {
    void wb.feedback.tip.error(formatErrorMessage(e, tFeedback("branchSwitchConfirmFailed")));
  }
}
function watchConfirmation<T extends object>(
  target: { value: T | null },
  describe: (item: T) => [string, string, string],
  execute: () => Promise<void>,
) {
  watch(
    () => target.value,
    async (item, _, onCleanup) => {
      if (!item) return;
      let active = true;
      onCleanup(() => {
        active = false;
      });
      const workspace = wb.activeWorkspaceId.value;
      const project = wb.activeProjectId.value;
      try {
        const [title, content, label] = describe(item);
        const answer = await wb.feedback.message.confirm({
          type: "warning",
          title,
          content,
          buttons: [
            {
              id: "cancel",
              label: tAgent("取消", "Cancel"),
              variant: "secondary",
              autofocus: true,
            },
            { id: "apply", label, variant: "danger" },
          ],
        });
        if (
          active &&
          answer.buttonId === "apply" &&
          target.value === item &&
          workspace === wb.activeWorkspaceId.value &&
          project === wb.activeProjectId.value
        )
          await execute();
      } catch (e) {
        void wb.feedback.notifyError(e, tAgent("操作确认失败", "Could not confirm the action"));
      } finally {
        if (target.value === item) target.value = null;
      }
    },
  );
}
watchConfirmation(
  wb.discardTarget,
  (item) => [item.title, item.description, "确认放弃"],
  wb.confirmDiscard,
);
watchConfirmation(
  wb.droppingStash,
  (item) => ["丢弃暂存记录", "永久删除暂存记录「" + item.stashRef + "」？此操作无法撤销。", "丢弃"],
  wb.confirmDropStash,
);
watchConfirmation(
  wb.deletingRemote,
  (item) => [
    "删除远程仓库配置",
    "从当前项目中移除远程仓库「" + item.name + "」的配置？",
    "删除配置",
  ],
  wb.confirmDeleteRemote,
);
watchConfirmation(
  wb.compactTarget,
  ({ title }) => [
    tAgent("压缩会话上下文", "Compact session context"),
    tAgent(
      `确认压缩「${title}」？引擎可能消耗模型额度并用摘要替换上下文，细节可能丢失。工作台会保留已记录的对话和工作区文件。`,
      `Compact “${title}”? This may use model credits and replace context with a summary that omits details. Recorded conversations and workspace files will be kept.`,
    ),
    tAgent("确认压缩", "Compact"),
  ],
  wb.confirmCompaction,
);
watchConfirmation(
  wb.deletingProject,
  ({ name }) => [
    tAgent("移除研发项目登记", "Remove project registration"),
    tAgent(
      `确认移除研发项目「${name}」？共享目录将从 MistyBerry Code 和 MistyBerry Agent 的工作区列表中移除，主仓库文件会保留。请先停止活动会话并移除并行工作树。`,
      `Remove “${name}” from the workspace lists in MistyBerry Code and MistyBerry Agent? Files in the main repository will be kept. Stop active sessions and remove parallel worktrees first.`,
    ),
    tAgent("确认移除", "Remove"),
  ],
  handleConfirmDeleteProject,
);
watchConfirmation(
  wb.deletingWorkspace,
  ({ name, branchName }) => [
    tAgent("移除并行 Git Worktree", "Remove parallel Git worktree"),
    tAgent(
      `确认移除并行工作区「${name}」（分支 ${branchName}）并清理其隔离工作树目录？`,
      `Remove workspace “${name}” on branch ${branchName} and delete its isolated worktree directory?`,
    ),
    tAgent("移除 Worktree", "Remove worktree"),
  ],
  wb.confirmDeleteWorkspace,
);
function refreshRepository() {
  gitRevision.value++;
  void wb.refreshGitStatus();
  if (wb.rightActiveTab.value === "branches") void wb.refreshGitBranches(true);
  if (wb.rightActiveTab.value === "history") void wb.refreshGitLog(true);
}
function gitSynced(result: DesktopDevGitSyncResult) {
  const id = wb.activeWorkspaceId.value;
  if (!id) return;
  wb.applyGitStatusSnapshot(result.status, id);
  if (result.operation === "pull" && !dirtyEditor.value) editorVersion.value++;
  if (result.operation === "push" && result.status.upstream) wb.pushSetUpstream.value = false;
  void wb.feedback.tip.success(result.summary || tFeedback("gitSyncCompleted"));
  gitRevision.value++;
  if (wb.rightActiveTab.value === "branches") void wb.refreshGitBranches(true);
  if (wb.rightActiveTab.value === "history") void wb.refreshGitLog(true);
}
function gitBranchDone(result: DesktopDevGitBranchOperationResult) {
  const id = wb.activeWorkspaceId.value;
  if (!id) return;
  wb.applyGitStatusSnapshot(result.status, id);
  if (
    !dirtyEditor.value &&
    result.operation !== "delete-branch" &&
    result.operation !== "delete-remote-branch" &&
    result.operation !== "rename-branch"
  ) {
    editorVersion.value++;
  }
  void wb.feedback.tip.success(result.summary || tFeedback("gitBranchCompleted"));
  gitRevision.value++;
  void wb.refreshGitBranches(true);
  if (wb.rightActiveTab.value === "history") void wb.refreshGitLog(true);
}
watch(wb.syncingOp, (next, prev) => {
  if (prev && !next) gitRevision.value++;
});
function restored(disk: boolean) {
  if (disk && !dirtyEditor.value) editorVersion.value++;
  void wb.refreshGitStatus(true);
}
const editorTarget = computed(() => {
  const space = wb.activeWorkspace.value;
  if (!space || !wb.editorRead.value || !wb.canRead.value) return null;
  return {
    id: space.id,
    root: space.worktreePath,
    key: JSON.stringify([space.id, space.worktreePath]),
  };
});
const isolatedTarget = computed(() => {
  const target = editorTarget.value;
  const workspace = wb.activeWorkspace.value;
  if (
    !wb.isolatedGranted.value ||
    !wb.windowVisible.value ||
    !target?.root ||
    !workspace ||
    workspace.existsOnDisk === false ||
    workspace.projectId !== wb.activeProjectId.value ||
    target.id !== wb.activeWorkspaceId.value
  )
    return;
  return target;
});
watch(
  [() => isolatedTarget.value?.key, wb.activeProjectId, wb.editorWrite, wb.documentAccessEpoch],
  () => {
    isolatedOpen.value = false;
  },
  { flush: "sync" },
);
const debugSources = shallowRef<DebugSources>();
const debugReveal = shallowRef<DebugReveal>();
const debugTarget = computed(() => {
  const terminal = terminalTarget.value;
  const editor = editorTarget.value;
  if (!terminal || !editor || terminal.id !== editor.id || terminal.root !== editor.root) return;
  return editor.key;
});
watch(
  [debugTarget, editorVersion],
  () => {
    debugSources.value = undefined;
    debugReveal.value = undefined;
  },
  { flush: "sync" },
);
watch(
  () => editorTarget.value?.key,
  () => {
    checkpointsOpen.value = false;
    if (!editorTarget.value) dock.hide("editor");
  },
  { flush: "sync" },
);
function revealDebug({ path, line }: Pick<DebugReveal, "path" | "line">) {
  const sources = debugSources.value;
  if (
    !dock.enabled("editor") ||
    !debugTarget.value ||
    !terminalVisible.value ||
    !sources ||
    sources.root !== editorTarget.value?.root ||
    !sources.files.some((file) => file.path === path && file.lines.includes(line))
  )
    return;
  dock.show("editor");
  debugReveal.value = {
    root: sources.root,
    path,
    line,
    revision: (debugReveal.value?.revision ?? 0) + 1,
  };
}
function updateDraft(text: string) {
  wb.promptDraft.value = text;
  void wb.feedback.tip.success(tFeedback("selectionAddedToDraft"));
}

const projectDirectoryRef = ref<{ reload(): Promise<void> }>();
const badges = computed(() => ({
  git: wb.categorizedGit.value.totalCount,
  editor: dirtyEditor.value ? 1 : 0,
  terminal: terminalPane.value && !terminalVisible.value ? 1 : 0,
}));
const unavailable = computed(() => ({
  files: editorTarget.value?.root ? undefined : "请选择有文件读取权限的工作区。",
  sessions: wb.activeWorkspaceId.value ? undefined : "选择项目和工作区后，可以浏览会话。",
  terminal: terminalTarget.value ? undefined : "请先选择可用的工作区，并确认具有终端连接权限。",
  tasks: wb.canQuote.value ? undefined : "请选择有会话读取与执行权限的工作区。",
  shares: hasShares.value ? undefined : "当前账号没有分享权限。",
  forge:
    wb.forgeRead.value && wb.activeWorkspaceId.value
      ? undefined
      : "请选择有代码托管读取权限的工作区。",
}));
function locateArtifact(sequence: number) {
  const id = wb.activeSessionId.value;
  if (!id || wb.sessionReadDenied.value) return;
  wb.messageTarget.value = { id, sequence };
}
const side = useSideChat(
  wb.cliWorkbenchApi,
  wb.activeWorkspaceId,
  wb.activeSessionId,
  wb.canQuote,
  computed(() => dock.visible("side")),
  wb.upsertSessionInList,
  wb.canCustom,
);
async function queryProjectsForGrid(): Promise<DesktopDevProject[]> {
  await wb.refreshProjects(wb.activeProjectId.value);
  return wb.projects.value;
}

async function handleSelectProjectFromDirectory(project: DesktopDevProject): Promise<void> {
  wb.projectDirectoryOpen.value = false;
  await wb.selectProject(project.id);
}

function handleEditProjectFromDirectory(project: DesktopDevProject): void {
  wb.projectDirectoryOpen.value = false;
  wb.openEditProject(project);
}

function handleCreateProjectFromDirectory(): void {
  wb.projectDirectoryOpen.value = false;
  wb.openCreateProject();
}

async function handleConfirmDeleteProject(): Promise<void> {
  await wb.confirmDeleteProject();
  await projectDirectoryRef.value?.reload();
}

function handleEditFileFromCommitDetail(filePath: string): void {
  wb.commitDetailModalOpen.value = false;
  void wb.openInCodeStudio(filePath);
}

onMounted(() => {
  stopNotices = wb.client.notifications.onOpen(({ notificationId }) => {
    pendingNotice = notificationId;
    void openPending();
  });
  void wb.initialize().then(() => {
    initialized = true;
    void openPending();
  });
});

onBeforeUnmount(() => {
  stopped = true;
  stopNotices?.();
});
</script>

<template>
  <main
    class="dw-app"
    data-testid="dev-workbench-app"
    @keydown.enter.capture="preventComposingSubmit"
  >
    <GitMenus
      ref="gitMenu"
      :api="wb.client.devWorkbench"
      :workspace-id="wb.activeWorkspaceId.value"
      :current="wb.gitStatus.value?.branchName ?? wb.activeWorkspace.value?.branchName"
      :writable="wb.canWriteGit.value"
      :busy="gitBusy"
      :blocked="dirtyEditor ? '请先保存编辑器中的修改' : ''"
      :log-enabled="dock.enabled('gitLog')"
      :remotes="dock.enabled('git')"
      :preferred-remote="wb.preferredRemoteName.value"
      :rebase="wb.pullRebase.value"
      :set-upstream="wb.pushSetUpstream.value"
      @log="dock.show('gitLog')"
      @compare="startGitBranchCompare"
      @remotes="showRemotes"
      @create="wb.openCreateBranchModal"
      @checkout="checkoutBranch"
      @syncing="wb.gitActionBusy.value = $event"
      @done="gitSynced"
      @branch-done="gitBranchDone"
      @refresh="refreshRepository"
      @error="wb.feedback.tip.error($event)"
    />
    <AppLoadingOverlay :visible="wb.loading.visible.value" :text="wb.loading.text.value" />

    <template v-if="wb.ready.value && wb.canRead.value">
      <!-- 紧凑 42px 顶部上下文栏（零重复大 h1 横幅 + 跨应用 Intent 双向联动） -->
      <header class="dw-topbar" aria-label="MistyBerry Agent 上下文工具栏">
        <div class="dw-topbar-left">
          <div class="dw-context-trail">
            <button
              type="button"
              class="dw-context-pill"
              aria-description="打开项目列表管理"
              @click="wb.projectDirectoryOpen.value = true"
            >
              <FolderGit2 :size="14" />
              <strong class="dw-truncate">
                {{ wb.activeProject.value?.name ?? tAgent("未绑定项目", "No project bound") }}
              </strong>
            </button>

            <template v-if="wb.activeWorkspace.value">
              <span class="dw-crumb-sep">/</span>
              <span
                class="dw-branch-chip dw-mono"
                tabindex="0"
                @contextmenu="gitMenu?.branch($event)"
                @keydown.shift.f10="gitMenu?.branch($event)"
              >
                <GitBranch :size="14" />
                <span>{{
                  wb.gitStatus.value?.branchName ?? wb.activeWorkspace.value.branchName
                }}</span>
              </span>
              <button
                type="button"
                class="dw-icon-action"
                aria-label="复制工作区路径"
                @click="wb.copyText(wb.activeWorkspace.value.worktreePath, '工作区路径')"
              >
                <Copy :size="14" />
              </button>
            </template>

            <template v-if="wb.activeSession.value">
              <span class="dw-crumb-sep">/</span>
              <span class="dw-session-crumb dw-truncate">
                {{ wb.activeSession.value.title }}
              </span>
              <span
                class="dw-tag"
                :data-tone="formatSessionStatusMeta(wb.activeSession.value.status).tone"
              >
                {{ formatSessionStatusMeta(wb.activeSession.value.status).label }}
              </span>
            </template>
          </div>
        </div>

        <div class="dw-topbar-right">
          <div class="dw-intent-group" role="group" aria-label="工作台快捷入口">
            <button
              v-if="isolatedTarget"
              class="button dw-toolbar-btn"
              type="button"
              aria-label="隔离 Agent"
              data-testid="isolated-agent"
              @click="isolatedOpen = true"
            >
              <ShieldCheck :size="14" /><span>{{ tAgent("隔离 Agent", "Isolated Agent") }}</span>
            </button>
            <button
              type="button"
              class="button dw-toolbar-btn"
              :disabled="!wb.activeWorkspace.value && !wb.activeProject.value"
              aria-description="在 MistyBerry Code (code-studio) 中打开当前工作区"
              data-testid="intent-open-code-studio"
              @click="wb.openInCodeStudio()"
            >
              <CodeXml :size="14" />
              <span>MistyBerry Code</span>
            </button>

            <button
              type="button"
              class="button dw-toolbar-btn"
              :disabled="!wb.activeWorkspace.value && !wb.activeProject.value"
              aria-description="在宿主机终端 (host-terminal) 中进入当前工作区目录"
              data-testid="intent-open-terminal"
              @click="wb.openInHostTerminal"
            >
              <Terminal :size="14" />
              <span>{{ tAgent("独立终端", "Terminal") }}</span>
            </button>

            <button
              type="button"
              class="button dw-toolbar-btn"
              aria-description="打开宿主机端口监听与开发预览中心 (host-ports)"
              data-testid="intent-open-ports"
              @click="wb.openInHostPorts()"
            >
              <Globe :size="14" />
              <span>{{ tAgent("端口预览", "Port Preview") }}</span>
            </button>
            <PhotosSearch />
            <WorkspaceBrowser
              v-if="wb.workspaceBrowserAllowed.value && wb.activeWorkspace.value"
              ref="browserPanel"
              :key="verificationScope"
              :workspace-id="wb.activeWorkspace.value.id"
              :workspace-name="wb.activeWorkspace.value.name"
              :session-id="
                wb.composerParams.value.apiMode === 'direct'
                  ? undefined
                  : wb.activeSession.value?.id
              "
              :can-share="
                wb.canExecuteSession.value &&
                wb.composerParams.value.apiMode !== 'direct' &&
                !wb.composerParams.value.projectKey &&
                !wb.activeSession.value?.archived
              "
              @summary="
                wb.promptDraft.value = [wb.promptDraft.value, $event].filter(Boolean).join('\n\n')
              "
              @attach="conversation?.attachEvidence($event)"
            />
          </div>

          <span class="dw-host-pill" :data-connected="wb.hostAgentConnected.value">
            <ServerCog :size="14" />
            <span>{{
              wb.hostAgentConnected.value
                ? tAgent("CLI 桥接就绪", "CLI Bridge Ready")
                : tAgent("本地回退模式", "Local Fallback")
            }}</span>
          </span>

          <button
            type="button"
            class="button dw-toolbar-btn"
            aria-description="刷新引擎、项目、会话与 Git 状态"
            data-testid="workbench-refresh-btn"
            @click="wb.refreshAll"
          >
            <RefreshCw :size="14" />
            <span>{{ tAgent("刷新", "Refresh") }}</span>
          </button>
        </div>
      </header>

      <DockWorkspace
        :state="dock"
        :badges="badges"
        :unavailable="unavailable"
        custom-settings-modal
        :settings-note="
          terminalPane
            ? '关闭工作区终端功能会断开当前连接。若要保留连接，请只收起面板。'
            : undefined
        "
      >
        <template #projects>
          <LeftNavigatorPane
            :engines="wb.engines.value"
            :engines-refreshing="wb.enginesRefreshing.value"
            :projects="wb.projects.value"
            :active-project-id="wb.activeProjectId.value"
            :active-project="wb.activeProject.value"
            :workspaces="wb.workspaces.value"
            :active-workspace-id="wb.activeWorkspaceId.value"
            :can-manage-project="wb.canManageProject.value"
            @refresh-engines="wb.refreshCli"
            @manage-engines="wb.openAiSettings('engines')"
            @select-project="wb.selectProject"
            @create-project="wb.openCreateProject()"
            @edit-project="wb.openEditProject()"
            @open-project-directory="wb.projectDirectoryOpen.value = true"
            @select-workspace="wb.selectWorkspace"
            @create-workspace="wb.openCreateWorkspace"
            @delete-workspace="wb.requestDeleteWorkspace"
          />
          <button
            v-if="dock.enabled('sessions') && wb.activeWorkspaceId.value"
            type="button"
            class="dw-session-link"
            @click="dock.show('sessions')"
          >
            <MessageSquareText :size="16" />{{ tAgent("浏览会话", "Browse Sessions") }} ({{
              wb.sessions.value.length
            }})
          </button>
        </template>
        <template #extensions><ExtensionPanel /></template>
        <template #files
          ><AppPageTransition :page-key="editorTarget?.key ?? 'none'"
            ><FileNavigator
              v-if="editorTarget"
              :key="editorTarget.key"
              :root="editorTarget.root"
              :reader="wb.client.devEditor"
              v-model:preferences="dock.layout.value.explorer"
              :changes="wb.gitStatus.value?.files ?? []"
              @refresh="wb.refreshGitStatus(true)"
              @open="wb.openInCodeStudio($event)" /></AppPageTransition
        ></template>
        <template #sessions
          ><AppPageTransition :page-key="wb.activeWorkspaceId.value ?? 'none'"
            ><SessionNavigator
              :active-workspace-id="wb.activeWorkspaceId.value"
              :can-execute-session="wb.canExecuteSession.value"
              :sessions="wb.sessions.value"
              :library-api="wb.client.devWorkbench"
              @session-changed="wb.applyOrganization"
              @reload-sessions="wb.refreshSessions(false)"
              :active-session-id="wb.activeSessionId.value"
              :session-read-denied="wb.sessionReadDenied.value"
              @select-session="wb.selectSession"
              @new-session="wb.startNewSessionDraft()"
              @open-history="wb.historyOpen.value = true"
          /></AppPageTransition>
        </template>
        <template #editor>
          <p v-if="!editorTarget" class="hw-note">
            {{
              tAgent(
                "请选择有编辑器读取权限的工作区。",
                "Select a workspace with editor read access.",
              )
            }}
          </p>
          <EditorDock
            :key="editorVersion"
            :client="wb.client"
            :visible="editorVisible && !!editorTarget"
            :target="editorTarget"
            :debug-enabled="!!debugTarget"
            :debug-reveal="debugReveal"
            @debug-sources="debugSources = $event"
            :session-id="wb.activeSessionId.value"
            :writable="wb.editorWrite.value"
            :receiver="editorReceiver"
            @publish="wb.upsertSessionInList"
            @applied="editApplied"
            :can-quote="wb.canReference.value && wb.canQuote.value"
            :draft="wb.promptDraft.value"
            @dirty="dirtyEditor = $event"
            @saved="wb.refreshGitStatus(true)"
            @draft="updateDraft"
          /> </template
        ><template #default
          ><AppPageTransition :page-key="wb.activeWorkspaceId.value ?? 'none'" direction="fade"
            ><AgentConversationPane
              ref="conversation"
              @locate-native="locateArtifact"
              :project="wb.activeProject.value"
              :workspace="wb.activeWorkspace.value"
              :session="wb.activeSession.value"
              :blocks="wb.coalescedBlocks.value"
              :message-target="wb.messageTarget.value"
              :loading="wb.sessionLoading.value"
              :running="wb.sessionRunning.value"
              :waiting-approval="wb.waitingApproval.value"
              :can-execute-session="wb.canExecuteSession.value"
              :can-approve-current="wb.canApproveCurrent.value"
              :sending-turn="wb.sendingTurn.value"
              :interrupting="wb.interrupting.value"
              :approving="wb.approving.value"
              :prompt-draft="wb.promptDraft.value"
              :attachments="wb.attachments.value"
              :can-media="wb.canMedia.value"
              :document-access-epoch="wb.documentAccessEpoch.value"
              :document-api="
                wb.canQuote.value && wb.windowVisible.value && wb.canWorkspaceTools.value
                  ? wb.client.devWorkbench
                  : undefined
              "
              :attachment-api="wb.canQuote.value ? wb.client.devWorkbench : undefined"
              @update:attachments="wb.attachments.value = $event"
              :quote-api="wb.canQuote.value ? wb.client.devWorkbench : undefined"
              :handoff-api="wb.canQuote.value ? wb.cliWorkbenchApi : undefined"
              :submit-segment="wb.submitSegment"
              @handoff="wb.stageHandoff"
              :sessions="wb.sessions.value"
              :can-list-hooks="wb.canListHooks.value"
              :can-list-agy-hooks="wb.canListAgyHooks.value"
              :can-manage-extensions="wb.canManageExtensions.value"
              :can-install-extensions="wb.canInstallExtensions.value"
              :extension-api="
                wb.canListExtensions.value && wb.windowVisible.value
                  ? wb.cliWorkbenchApi
                  : undefined
              "
              :knowledge-api="wb.canKnowledge.value ? wb.client.devWorkbench : undefined"
              :knowledge="wb.knowledge.value"
              @update:knowledge="wb.knowledge.value = $event"
              :quotes="wb.quotes.value"
              @update:quotes="wb.quotes.value = $event"
              :sources="wb.sources.value"
              :source-api="wb.canReference.value ? wb.client.devWorkbench : undefined"
              @update:sources="wb.sources.value = $event"
              :composer-params="wb.composerParams.value"
              :mcp-api="wb.canMcp.value ? wb.client.devWorkbench : undefined"
              v-model:mcp-tool="wb.mcpTool.value"
              :can-use-browser="wb.canUseBrowser.value"
              v-model:browser-enabled="wb.browserEnabled.value"
              @review-page="browserPanel?.suggest($event)"
              :can-workspace-tools="wb.canWorkspaceTools.value"
              :task-api="wb.canWorkspaceTools.value ? wb.client.devWorkbench : undefined"
              :edit-api="wb.canWorkspaceEdit.value ? wb.client.devWorkbench : undefined"
              :can-custom="wb.canCustom.value"
              :catalog="wb.discovery.catalog.value"
              :catalog-issue="wb.discovery.issue.value"
              :catalog-loading="wb.discovery.loading.value"
              @refresh-catalog="wb.discovery.refresh"
              @update:prompt-draft="wb.promptDraft.value = $event"
              @update:composer-params="wb.composerParams.value = $event"
              :answering="wb.answering.value"
              @answer="wb.answerInput"
              @steer="wb.steerTurn"
              @compact="wb.requestCompaction"
              :workflow-api="wb.canWorkflow.value ? wb.client.devWorkbench : undefined"
              @workflow-sent="wb.onDispatched"
              :goal="wb.canGoal.value ? wb.goal : undefined"
              :queue="wb.queue.current.value"
              :queue-automatic="wb.queue.automatic.value"
              :queue-busy="wb.queue.busy.value"
              :queue-issue="wb.queue.issue.value"
              @queue-edit="wb.queue.edit"
              @queue-refresh="wb.queue.reload"
              @enqueue="wb.sendPrompt(true)"
              @send="wb.sendPrompt()"
              @interrupt="wb.interruptCurrentTurn"
              @approve="wb.submitApproval"
              @switch-engine-new-session="wb.startNewSessionDraft($event)"
              @open-cli-settings="wb.openAiSettings('cli', $event)"
              @manage-ai="wb.openAiSettings($event)"
              @copy-code="wb.copyText($event, '代码片段')"
          /></AppPageTransition> </template
        ><template #side>
          <SideChat
            v-if="wb.canQuote.value && wb.activeWorkspaceId.value"
            :can-media="wb.canMedia.value"
            :can-reference="wb.canReference.value"
            :state="side"
            :workspace-id="wb.activeWorkspaceId.value"
            :api="wb.cliWorkbenchApi"
            :sessions="wb.sessions.value"
            :main-id="wb.activeSessionId.value"
            :can-custom="wb.canCustom.value"
            :main-engine="wb.composerParams.value.engine"
            :main-quotes="wb.quotes.value"
            :source-size="
              knowledgeSize(wb.knowledge.value?.items) +
              attachmentSize(wb.attachments.value) +
              wb.sources.value.reduce((total, item) => total + item.size, 0)
            "
            :allow-return="
              wb.composerParams.value.apiMode !== 'direct' &&
              !wb.composerParams.value.projectKey &&
              !wb.sendingTurn.value &&
              !wb.sessionLoading.value &&
              !wb.activeSession.value?.archived
            "
            @transfer="wb.quotes.value = [...wb.quotes.value, $event]"
            @open="wb.selectSession($event)"
            @copy="wb.copyText($event, '侧聊代码')"
          />
          <div v-else class="dw-pane-empty">
            {{
              tAgent(
                "请选择具有会话读取和执行权限的工作区",
                "Select a workspace with session read and execute access",
              )
            }}
          </div>
        </template>
        <template #artifacts>
          <AppPageTransition :page-key="wb.activeSessionId.value ?? 'none'">
            <SessionArtifacts
              :review-api="ownerReviewApi"
              :session-id="wb.activeSessionId.value!"
              :draft="wb.promptDraft.value"
              :can-review="
                wb.canQuote.value && !wb.activeSession.value?.archived && !wb.sendingTurn.value
              "
              :running="wb.sessionRunning.value || wb.sessionLoading.value"
              @feedback="
                wb.promptDraft.value = $event;
                void wb.feedback.tip.success(tFeedback('reviewAddedToDraft'));
              "
              v-if="!wb.sessionReadDenied.value && wb.activeSessionId.value"
              :key="wb.activeSessionId.value"
              :blocks="wb.coalescedBlocks.value"
              :workspace-id="wb.activeWorkspaceId.value || undefined"
              :api="wb.canQuote.value && wb.canReference.value ? wb.client.devWorkbench : undefined"
              @editor="wb.openInCodeStudio($event)"
              @locate="locateArtifact"
              @copy="wb.copyText($event, '产物内容')"
            />
            <div v-else class="dw-pane-empty">
              {{ tAgent("请选择有读取权限的会话", "Select a readable session") }}
            </div>
          </AppPageTransition>
        </template>
        <template v-if="review" #review>
          <template v-if="review === 'working'">
            <header>
              <strong>变更预览</strong
              ><button
                type="button"
                class="hw-icon"
                aria-label="关闭差异预览"
                @click="review = undefined"
              >
                <X :size="16" />
              </button>
            </header>
            <UnifiedDiffViewer
              :key="wb.selectedDiffTarget.value?.path"
              :target="wb.selectedDiffTarget.value"
              :diff="wb.currentDiff.value"
              :parsed="wb.parsedDiff.value"
              :loading="wb.diffLoading.value"
              allow-expand
              @expand="wb.diffModalOpen.value = true"
              @copy-diff="wb.copyText($event, 'Unified Diff')"
            />
          </template>
          <GitPatch v-else :file="review" @close="review = undefined" />
        </template>
        <template #gitLog>
          <GitLogDock
            :api="wb.cliWorkbenchApi"
            :workspace-id="wb.activeWorkspaceId.value"
            :revision="
              gitRevision +
              '|' +
              (wb.gitStatus.value?.headOid ?? '') +
              (wb.gitStatus.value?.branchName ?? '') +
              '|' +
              (wb.gitStatus.value?.upstream ?? '') +
              '|' +
              (wb.gitStatus.value?.ahead ?? 0) +
              '|' +
              (wb.gitStatus.value?.behind ?? 0)
            "
            :writable="wb.canWriteGit.value"
            :action-busy="gitBusy"
            :blocked="dirtyEditor ? '请先保存编辑器中的修改' : ''"
            :remotes="dock.enabled('git')"
            :compare-request="gitCompareRequest"
            @clear-compare="gitCompareRequest = null"
            @create="wb.openCreateBranchModal"
            @checkout="checkoutBranch"
            @preview="review = $event"
            @remotes="showRemotes"
          />
        </template>
        <template #git
          ><GitReviewPane
            :client="wb.client"
            :preferences="dock.layout.value.commit"
            :forge-available="
              dock.enabled('forge') && wb.forgeRead.value && !!wb.activeWorkspaceId.value
            "
            @forge="dock.show('forge')"
            :checkpoint-available="!!editorTarget?.root"
            @checkpoints="checkpointsOpen = true"
            :project="wb.activeProject.value"
            :workspace="wb.activeWorkspace.value"
            :active-tab="wb.rightActiveTab.value"
            :git-status="wb.gitStatus.value"
            :git-loading="wb.gitLoading.value"
            :git-action-busy="gitBusy"
            :syncing-op="wb.syncingOp.value"
            :pull-rebase="wb.pullRebase.value"
            :push-set-upstream="wb.pushSetUpstream.value"
            :can-write-git="wb.canWriteGit.value"
            :can-manage-project="wb.canManageProject.value"
            :staged-files="wb.categorizedGit.value.stagedFiles"
            :unstaged-files="wb.categorizedGit.value.unstagedFiles"
            :untracked-files="wb.categorizedGit.value.untrackedFiles"
            :total-count="wb.categorizedGit.value.totalCount"
            :selected-target="wb.selectedDiffTarget.value"
            :commit-message="wb.commitMessage.value"
            :auto-stage-all="wb.autoStageAll.value"
            :committing="wb.committing.value"
            :stashes="wb.stashes.value"
            :stash-loading="wb.stashLoading.value"
            :stash-drawer-open="wb.stashDrawerOpen.value"
            :commits="wb.gitCommits.value"
            :log-loading="wb.gitLogLoading.value"
            :selected-commit-hash="wb.activeCommitDetail.value?.hash ?? null"
            :branches="wb.gitBranches.value"
            :branches-loading="wb.gitBranchesLoading.value"
            :remotes="wb.gitRemotes.value"
            :remotes-loading="wb.gitRemotesLoading.value"
            :connection-test-result="wb.connectionTestResult.value"
            :testing-connection="wb.testingConnection.value"
            @update:active-tab="wb.setRightActiveTab"
            @update:pull-rebase="wb.setPullRebase"
            @update:push-set-upstream="wb.pushSetUpstream.value = $event"
            @refresh="wb.refreshGitStatus()"
            @fetch="wb.runGitFetch"
            @pull="wb.runGitPull"
            @push="wb.runGitPush"
            @quick-stash="wb.quickOpenStashSection"
            @copy-path="wb.copyText($event, '工作区路径')"
            :log-enabled="dock.enabled('gitLog')"
            @log="dock.show('gitLog')"
            @preview="previewChange"
            @edit-file="wb.openInCodeStudio($event.path)"
            @stage-paths="wb.stagePaths"
            @discard-file="wb.requestDiscardSingle"
            @stage-all="wb.stageAllFiles(false)"
            @unstage-all="wb.stageAllFiles(true)"
            @discard-all="wb.requestDiscardAll"
            @update:commit-message="wb.commitMessage.value = $event"
            @update:auto-stage-all="wb.autoStageAll.value = $event"
            @commit="wb.commitWorkspaceChanges"
            @toggle-stash-drawer="wb.toggleStashDrawer"
            @stash-push="wb.pushStash"
            @stash-apply="wb.applyStash"
            @stash-drop="wb.requestDropStash"
            @refresh-log="wb.refreshGitLog()"
            @select-commit="wb.openCommitDetail"
            @refresh-branches="wb.refreshGitBranches()"
            @open-create-branch="wb.openCreateBranchModal"
            @checkout-branch="checkoutBranch"
            @refresh-remotes="wb.refreshGitRemotes()"
            @open-add-remote="wb.openAddRemoteModal"
            @open-edit-remote="wb.openEditRemoteModal"
            @remove-remote="wb.requestDeleteRemote"
            @test-connection="wb.runTestGitConnection"
            @open-ssh-center="wb.openSshKeyCenter"
            @open-edit-project="wb.openEditProject()"
          /> </template
        ><template #terminal
          ><component
            v-if="terminalTarget && terminalPane"
            :is="terminalPane"
            :api="wb.cliWorkbenchApi"
            :sudo="wb.client.sudo"
            :view-container="wb.canViewContainer.value"
            :connect-container="wb.canConnectContainer.value"
            :target="terminalTarget"
            :reader="editorTarget ? wb.client.devEditor : undefined"
            :debug-sources="debugTarget ? debugSources : undefined"
            @reveal-debug="revealDebug"
            :dirty="dirtyEditor"
            :storage="wb.client.storage"
            :visible="terminalVisible"
            @hide="dock.hide('terminal')"
            @close="closeTerminal"
            @focus-port="wb.openInHostPorts"
          /> </template
        ><template #forge
          ><ForgePanel
            v-if="wb.forgeRead.value && wb.activeWorkspaceId.value"
            :key="wb.activeWorkspaceId.value"
            :api="wb.cliWorkbenchApi"
            :workspace-id="wb.activeWorkspaceId.value"
            :writable="wb.forgeWrite.value"
            :branch="wb.gitStatus.value?.branchName || ''"
          /> </template
        ><template #shares
          ><ShareCenter
            :review-api="reviewApi"
            v-if="hasShares && wb.windowVisible.value"
            :api="wb.cliWorkbenchApi"
            :manage="wb.shareManage.value"
            :receive="wb.shareRead.value"
            :read-session="wb.sessionRead.value"
            :workspace-id="wb.canQuote.value ? wb.activeWorkspaceId.value : undefined"
            :preferred="wb.activeSession.value?.id"
            :sessions="wb.sessions.value"
            @close="dock.hide('shares')"
          /> </template
        ><template #tasks
          ><TaskCenter
            v-if="wb.canQuote.value"
            :api="wb.client.devWorkbench"
            :goals="wb.goalGranted.value"
            :custom="wb.customGranted.value"
            :select="openTask"
            :can-merge="wb.canManageProject.value"
            @merged="refreshAfterMerge"
            :book="teamBook"
            :project-id="wb.activeProjectId.value"
            :automatic="wb.goal.automatic.value || wb.queue.automatic.value"
            :on-sent="teamSent"
            :inbox="wb.client.notifications"
            :can-read-inbox="wb.inboxRead.value"
            :can-mark="wb.inboxMark.value"
            :visit="visitNotification"
          />
        </template>
      </DockWorkspace>
    </template>
    <section v-else class="dw-app-empty" role="status">
      {{
        wb.ready.value
          ? tAgent(
              "当前账号没有 MistyBerry Agent 查看权限 (dev.project/read)",
              "This account lacks MistyBerry Agent read permission (dev.project/read)",
            )
          : tAgent("正在连接 MistyBerry Agent…", "Connecting to MistyBerry Agent…")
      }}
    </section>

    <IsolatedAgentDialog
      v-if="isolatedOpen && isolatedTarget"
      :key="isolatedTarget.key"
      :api="wb.client.devWorkbench"
      :editor="wb.client.devEditor"
      :workspace-id="isolatedTarget.id"
      :root="isolatedTarget.root"
      :current-path="debugSources?.root === isolatedTarget.root ? debugSources.active : undefined"
      :default-engine="wb.composerParams.value.engine === 'codex' ? 'codex' : 'agy'"
      :writable="wb.editorWrite.value"
      :dirty="dirtyEditor"
      @applied="restored(true)"
      @close="isolatedOpen = false"
    />
    <CheckpointDialog
      v-if="checkpointsOpen && editorTarget?.root"
      :key="editorTarget.key"
      :api="wb.client.devWorkbench"
      :workspace-id="editorTarget.id"
      :root="editorTarget.root"
      :files="wb.gitStatus.value?.files ?? []"
      :execute="wb.canExecuteSession.value"
      :writable="wb.editorWrite.value"
      :dirty="dirtyEditor"
      @restored="restored"
      @close="checkpointsOpen = false"
    />
    <!-- 新建 / 编辑研发项目 FormModal（支持项目级 Git 凭据绑定与两列响应式） -->
    <ProjectFormModal
      :open="wb.projectModalOpen.value"
      :busy="wb.projectSaving.value"
      :editing="wb.editingProject.value"
      :has-secondary-worktrees="wb.hasSecondaryWorktrees.value"
      :draft="wb.projectDraft.value"
      :errors="wb.projectErrors.value"
      :model-suggestions="wb.projectModelSuggestions.value"
      :secret-references="wb.secretReferences.value"
      :ssh-keys="wb.sshKeys.value"
      @update:draft="wb.projectDraft.value = $event"
      @open-ssh-center="wb.openSshKeyCenter"
      @reset="wb.resetProjectForm"
      @cancel="wb.closeProjectForm"
      @submit="wb.submitProjectForm"
    />

    <!-- SSH 密钥与凭据中心 FormModal -->
    <SshKeyCenterModal
      :open="wb.sshKeyCenterOpen.value"
      :ssh-directory="wb.sshDirectory.value"
      :keys="wb.sshKeys.value"
      :loading="wb.sshKeysLoading.value"
      :generating="wb.sshKeyGenerating.value"
      :can-manage-project="wb.canManageProject.value"
      :allow-pick-for-project="wb.projectModalOpen.value"
      :selected-project-key-name="wb.projectDraft.value.gitSshKeyName"
      :draft="wb.sshKeyDraft.value"
      :errors="wb.sshKeyErrors.value"
      @close="wb.sshKeyCenterOpen.value = false"
      @refresh="wb.refreshSshKeys()"
      @update:draft="wb.sshKeyDraft.value = $event"
      @generate="wb.generateNewSshKey"
      @copy-public-key="wb.copyText($event.publicKey, `SSH 公钥 (${$event.name})`)"
      @pick-for-project="wb.pickSshKeyForProjectDraft"
    />

    <!-- 项目列表管理 VxeGrid FormModal -->
    <NativeHistoryModal
      v-if="wb.historyOpen.value && wb.activeWorkspaceId.value && wb.canExecuteSession.value"
      :key="wb.activeWorkspaceId.value"
      :workspace-id="wb.activeWorkspaceId.value"
      :api="wb.client.devWorkbench"
      :initial="
        wb.composerParams.value.engine === 'custom' ? 'codex' : wb.composerParams.value.engine
      "
      @connected="wb.openLinkedSession"
      @cancel="wb.historyOpen.value = false"
    />
    <ProjectDirectoryModal
      ref="projectDirectoryRef"
      :open="wb.projectDirectoryOpen.value"
      :busy="wb.projectSaving.value"
      :active-project-id="wb.activeProjectId.value"
      :can-manage-project="wb.canManageProject.value"
      :load-projects="queryProjectsForGrid"
      @close="wb.projectDirectoryOpen.value = false"
      @create="handleCreateProjectFromDirectory"
      @select="handleSelectProjectFromDirectory"
      @edit="handleEditProjectFromDirectory"
      @remove="wb.requestDeleteProject"
    />

    <!-- 新建并行 Git Worktree FormModal -->
    <WorktreeFormModal
      :open="wb.workspaceModalOpen.value"
      :busy="wb.workspaceSaving.value"
      :project="wb.activeProject.value"
      :draft="wb.workspaceDraft.value"
      :errors="wb.workspaceErrors.value"
      @update:draft="wb.workspaceDraft.value = $event"
      @reset="wb.resetWorkspaceForm"
      @cancel="wb.closeWorkspaceForm"
      @submit="wb.submitWorkspaceForm"
    />

    <!-- 新建并检出本地分支 FormModal -->
    <BranchCreateModal
      :open="wb.branchModalOpen.value"
      :busy="wb.branchSaving.value"
      :current-branch="
        wb.gitStatus.value?.branchName ?? wb.activeWorkspace.value?.branchName ?? null
      "
      :draft="wb.branchDraft.value"
      :errors="wb.branchErrors.value"
      @update:draft="wb.branchDraft.value = $event"
      @reset="wb.resetBranchForm"
      @cancel="wb.closeBranchForm"
      @submit="wb.submitBranchForm"
    />

    <!-- 新增 / 修改 Git 远程仓库 FormModal -->
    <RemoteFormModal
      :open="wb.remoteModalOpen.value"
      :busy="wb.remoteSaving.value"
      :editing-remote-name="wb.editingRemoteName.value"
      :draft="wb.remoteDraft.value"
      :errors="wb.remoteErrors.value"
      @update:draft="wb.remoteDraft.value = $event"
      @reset="wb.resetRemoteForm"
      @cancel="wb.closeRemoteForm"
      @submit="wb.submitRemoteForm"
    />

    <!-- 单次历史提交详情与 Unified Diff 审阅 FormModal -->
    <CommitDetailModal
      :open="wb.commitDetailModalOpen.value"
      :detail="wb.activeCommitDetail.value"
      :loading="wb.commitDetailLoading.value"
      @close="wb.commitDetailModalOpen.value = false"
      @copy-hash="wb.copyText($event, '提交 SHA')"
      @copy-diff="wb.copyText($event, '提交 Unified Diff')"
      @edit-file="handleEditFileFromCommitDetail"
    />

    <!-- 放大 Unified Diff 审阅弹窗 FormModal -->
    <DiffReviewModal
      :open="wb.diffModalOpen.value"
      :target="wb.selectedDiffTarget.value"
      :diff="wb.currentDiff.value"
      :parsed="wb.parsedDiff.value"
      :loading="wb.diffLoading.value"
      @close="wb.diffModalOpen.value = false"
      @copy-diff="wb.copyText($event, 'Unified Diff')"
    />
    <DevMaintenanceModal
      :open="maintenanceOpen"
      :api="wb.client.devWorkbench"
      :can-manage="wb.canManageProject.value"
      :dock="dock"
      :settings-note="
        terminalPane ? '关闭工作区终端功能会断开当前连接。若要保留连接，请只收起面板。' : undefined
      "
      @restore-default="restoreDefaultDockLayout"
      @clear-workspace-settings="clearDockSettings"
      @close="maintenanceOpen = false"
      @saved="wb.feedback.tip.success($event)"
    />
  </main>
</template>
