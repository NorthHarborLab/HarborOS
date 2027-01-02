<script setup lang="ts">
import ExtensionPanel from "./extensions/ExtensionPanel.vue";
import "./code-studio.css";
import { AppLoadingOverlay, AppPageTransition } from "@mistyberry/desktop-sdk";
import { useWindowSettings } from "@mistyberry/desktop-sdk/ui/useWindowSettings";
import BranchCreateModal from "./components/BranchCreateModal.vue";
import type {
  DesktopDevGitBranchOperationResult,
  DesktopDevGitSyncResult,
  DesktopDevGitFileStatus,
} from "@mistyberry/desktop-sdk";
import {
  normalizeHostPath,
  validateBranchCreateDraft,
  type BranchCreateErrors,
} from "./helpers/gitReview";
import { confirmGitAction, provideGitMenu } from "./helpers/gitMenu";
import GitMenus from "./components/GitMenus.vue";
import GitLogDock from "./components/GitLogDock.vue";
import GitPatch from "./components/GitPatch.vue";
import type { GitPatchFile } from "./helpers/gitLog";
import {
  GitBranch,
  Blocks,
  Bug,
  Files,
  Search,
  ShieldAlert,
  Terminal,
  GitFork,
  PanelsTopLeft,
  CircleAlert,
} from "lucide-vue-next";
import {
  defineAsyncComponent,
  computed,
  nextTick,
  onBeforeUnmount,
  onMounted,
  provide,
  ref,
  shallowRef,
  watch,
} from "vue";
import CodeStudioModals from "./components/CodeStudioModals.vue";
import ProjectExplorerPane from "./components/ProjectExplorerPane.vue";
import MonacoWorkspacePane from "./components/MonacoWorkspacePane.vue";
import QuickOpenModal from "./components/QuickOpenModal.vue";
import SearchSidebar from "./components/SearchSidebar.vue";
import StatusBar from "./components/StatusBar.vue";
import TopToolbar from "./components/TopToolbar.vue";
import UploadFilesModal from "./components/UploadFilesModal.vue";
import WorkspaceManagerModal from "./components/WorkspaceManagerModal.vue";
import ServicesDebugDock, { type CodeRunApi } from "./components/ServicesDebugDock.vue";
import Workspace from "./workspace/DockWorkspace.vue";
import type {
  DapAdapterItem,
  DapBreakpoint,
  DapSessionClient,
  DapVariable,
} from "./helpers/dapClient";
import type { CodeStudioExtendedClient } from "../codeBackendClient";
import type { CodeVisionModelTarget } from "./helpers/codeVision";
import type { ActiveTabEnhancementContext, DiscoveredUnitTest } from "./helpers/editorEnhancements";
import {
  noTestsExecuted,
  prepareTestWorkspace,
  resolveOwningCSharpTestProject,
  vstestFilter,
} from "./helpers/singleUnitTest";
import { runJavaScriptTest } from "./helpers/runJavaScriptTest";
import type { LspServerItem } from "./helpers/lspClient";
import { useExtensions } from "./extensions/center";
import { languageToolsKey, type LanguageTools } from "./extensions/languagePacks";
import {
  useWorkspace,
  useEditorText,
  editorPrefsKey,
  type EditorTypographyPreferences,
} from "./workspace/layout";
import DirectoryChanges from "./components/DirectoryChanges.vue";
import EditorRepository from "./components/EditorRepository.vue";

import type { editor } from "monaco-editor";
import { matchCodeStudioShortcut } from "./helpers/searchAndShortcuts";
import { useCodeStudio, type EditorHost } from "./useCodeStudio";

import type { ProjectLocation, ProjectState } from "./helpers/useProjectChecking";
import type { InlineEdit } from "./helpers/inlineEdit";
import type { EditorSelection } from "./helpers/selection";
import type { DebugSources } from "./helpers/debugSources";
import { normalizeRelativeEntryPath } from "./helpers/pathAndIntent";
const props = defineProps<{
  host?: EditorHost;
  debugEnabled?: boolean;
  debugReveal?: { path: string; root: string; line: number; revision: number };
}>();
const emit = defineEmits<{
  debugSources: [value: DebugSources];
  dirty: [value: boolean];
  quote: [value: EditorSelection];
  edit: [value: InlineEdit];
  saved: [];
}>();
const WorkspaceTerminal = defineAsyncComponent(() => import("./components/WorkspaceTerminal.vue"));
const revision = ref(0);
const studio = useCodeStudio(
  () => props.host,
  () => {
    revision.value++;
    emit("saved");
  },
);
const workspace = useWorkspace(
  props.host ? "embedded" : "code",
  [
    {
      id: "explorer",
      label: "资源管理器",
      icon: Files,
      edge: "left",
      initial: !props.host,
      keep: true,
    },
    { id: "search", label: "全局搜索与替换", icon: Search, edge: "left", keep: true },
    { id: "git", label: "源代码管理", icon: GitFork, edge: "right" },
    { id: "tabs", label: "打开的编辑器", icon: PanelsTopLeft, edge: "right" },
    ...(!props.host
      ? [
          {
            id: "terminal",
            label: "工作区终端",
            icon: Terminal,
            edge: "bottom" as const,
            transient: true,
            keep: true,
          },
          { id: "extensions", label: "扩展", icon: Blocks, edge: "left" as const, keep: true },
          { id: "debug", label: "服务", icon: Bug, edge: "bottom" as const, keep: true },
          { id: "gitLog", label: "Git 日志", icon: GitBranch, edge: "bottom" as const },
        ]
      : []),
    { id: "problems", label: "问题", icon: CircleAlert, edge: "bottom" },
  ],
  studio.client.storage,
);
if (!props.host) {
  useWindowSettings(studio.client, {
    enabled: () => studio.ready.value && studio.canRead.value,
    active: () => Boolean(workspace.settings.value),
    label: "工作区设置",
    onTrigger: () => {
      if (workspace.settings.value) workspace.settings.value = undefined;
      else workspace.openSettings();
    },
  });
}
watch(studio.reviewRevision, () => workspace.show("git"));
watch(studio.hasAnyDirty, (dirty) => emit("dirty", dirty), { flush: "sync" });
const terminalTarget = computed(() => {
  const w = studio.currentWorkspace.value;
  if (!w?.projectId || !w.workspaceId || !studio.terminalAllowed.value || !studio.canRead.value)
    return;
  return { id: w.workspaceId, projectId: w.projectId, root: w.rootPath };
});
const terminalVisible = computed(() => workspace.visible("terminal"));
const connected = ref(false);
watch(
  [terminalTarget, terminalVisible, () => workspace.enabled("terminal")],
  ([target, visible, enabled], [prev]) => {
    if (!enabled || !target || prev?.id !== target.id || prev.root !== target.root)
      connected.value = false;
    if (target && visible) connected.value = true;
  },
  { immediate: true },
);
const gitMenu = provideGitMenu();
const menuWorkspace = computed(() =>
  props.host ? undefined : studio.currentWorkspace.value?.workspaceId,
);
watch(
  () => workspace.layout.value.explorer.showIgnored,
  (value) => {
    studio.showIgnored.value = value;
  },
  { immediate: true },
);
const explorerChanges = ref<DesktopDevGitFileStatus[]>([]);
// 源代码管理已打开时复用它的快照。只打开文件树时也要补全磁盘上消失的路径。
watch(
  [
    menuWorkspace,
    studio.currentRootPath,
    () => workspace.visible("explorer"),
    () => workspace.visible("git"),
    revision,
    studio.canRead,
  ],
  async ([id, root, visible, gitOpen, , allowed], [previousId, previousRoot], onCleanup) => {
    if (id !== previousId || root !== previousRoot || !allowed) explorerChanges.value = [];
    if (!id || !root || !visible || gitOpen || !allowed) return;
    let cancelled = false;
    onCleanup(() => {
      cancelled = true;
    });
    const status = await studio.client.devWorkbench.gitStatus(id).catch(() => null);
    if (cancelled) return;
    explorerChanges.value =
      status &&
      (!status.workspaceId || status.workspaceId === id) &&
      (!status.worktreePath || normalizeHostPath(status.worktreePath) === normalizeHostPath(root))
        ? status.files
        : [];
  },
  { immediate: true },
);
function refreshExplorer() {
  revision.value++;
  void studio.refreshTree();
  void probeWorkspaceToolchains(studio.currentRootPath.value, studio.canRead.value);
}
const canManageGit = computed(() => !!menuWorkspace.value && studio.branchPermission.value);
function gitSynced(result: DesktopDevGitSyncResult) {
  if (result.operation === "pull") {
    patch.value = undefined;
    studio.requestCloseSavedTabs();
  }
  studio.currentBranch.value = result.status.branchName ?? null;
  studio.pushNotice("success", result.summary || t("同步完成", "Sync completed"));
  revision.value++;
  void studio.refreshTree();
}
function gitBranchDone(result: DesktopDevGitBranchOperationResult) {
  if (
    result.operation === "merge" ||
    result.operation === "merge-abort" ||
    result.operation === "rebase" ||
    result.operation === "rebase-abort" ||
    result.operation === "rebase-continue" ||
    result.operation === "cherry-pick" ||
    result.operation === "cherry-pick-abort" ||
    result.operation === "cherry-pick-continue"
  ) {
    patch.value = undefined;
    studio.requestCloseSavedTabs();
  }
  studio.currentBranch.value = result.status.branchName ?? null;
  studio.pushNotice("success", result.summary || t("分支操作已完成", "Branch operation completed"));
  revision.value++;
  void studio.refreshWorkspaces();
  void studio.refreshTree();
}
const commitDraft = ref(""),
  rebase = ref(false),
  upstream = ref(false);
function repositoryChanged(branch: string | null, close: boolean) {
  if (close) {
    studio.requestCloseSavedTabs();
    patch.value = undefined;
  }
  studio.currentBranch.value = branch;
  revision.value++;
  void studio.refreshTree();
}
const patch = ref<GitPatchFile>();
const breakpoints = ref<DapBreakpoint[]>([]);
const stoppedLocation = ref<{ relativePath: string; line: number } | null>(null);
const lspServers = ref<LspServerItem[]>([]);
const dapAdapters = ref<DapAdapterItem[]>([]);
const debugDockRef = ref<InstanceType<typeof ServicesDebugDock>>();
const debugContext = shallowRef<{
  isPaused: boolean;
  rootPath: string;
  activeFrameId: number | null;
  client: DapSessionClient | null;
  stoppedLocation: { relativePath: string; line: number } | null;
  localVariables: DapVariable[];
}>({
  isPaused: false,
  rootPath: "",
  activeFrameId: null,
  client: null,
  stoppedLocation: null,
  localVariables: [],
});
const extensions = useExtensions();
const installedThemes = computed(
  () =>
    extensions?.active.value.flatMap((x) =>
      x.themes.map((t, i) => ({ id: `${x.id}/${i}`, label: t.label })),
    ) ?? [],
);
const editorPrefs = computed<EditorTypographyPreferences>({
  get: () => workspace.layout.value.editor,
  set: (next) => {
    workspace.layout.value.editor = next;
  },
});
provide(editorPrefsKey, editorPrefs);
const languageToolsApi = shallowRef<LanguageTools | undefined>(studio.client.devEditor);
provide(languageToolsKey, {
  api: languageToolsApi,
  visible: () => workspace.visible("extensions"),
});
const t = useEditorText();
const extendedClient = studio.client as CodeStudioExtendedClient;
const codeRunApi = computed<CodeRunApi>(() => {
  if (extendedClient.codeRun) return extendedClient.codeRun;
  return {
    listTargets: async () => ({ items: [] }),
    openRunStream: async () => {
      throw new Error("当前宿主未接入运行流接口");
    },
  };
});

async function fetchGitBlame(target: CodeVisionModelTarget) {
  if (props.host || !studio.canRead.value) return null;
  return extendedClient.gitBlame(
    studio.currentWorkspace.value?.workspaceId ?? undefined,
    target.relativePath,
    target.rootPath,
  );
}

async function fetchGitHeadContent(ctx: ActiveTabEnhancementContext) {
  if (props.host || !studio.canRead.value) return null;
  return extendedClient.gitHeadContent(
    studio.currentWorkspace.value?.workspaceId ?? undefined,
    ctx.relativePath,
    ctx.rootPath,
  );
}

async function loadCommitDetail(sha: string) {
  const wsId = studio.currentWorkspace.value?.workspaceId || studio.currentRootPath.value;
  if (!wsId || props.host || !studio.canRead.value) return null;
  return studio.client.devWorkbench.gitCommitDetail(wsId, sha);
}

function showIdeNotice({
  kind,
  message,
}: {
  kind: "success" | "error" | "info" | "warning";
  message: string;
}) {
  studio.pushNotice(kind, message);
}

let testRuns = new AbortController();
watch([studio.currentRootPath, studio.canWrite], () => {
  testRuns.abort();
  testRuns = new AbortController();
});

async function runSingleUnitTest(test: DiscoveredUnitTest, ctx: ActiveTabEnhancementContext) {
  if (props.host || !studio.canWrite.value || studio.currentRootPath.value !== ctx.rootPath) {
    showIdeNotice({
      kind: "warning",
      message: t("当前工作区无法运行单测", "Cannot run tests in this workspace"),
    });
    return { succeeded: false };
  }
  const { signal } = testRuns;
  const failed = (reason?: string | null) => {
    if (!signal.aborted)
      showIdeNotice({
        kind: "error",
        message:
          t(`单测失败：${test.name}`, `Test failed: ${test.name}`) + (reason ? "\n" + reason : ""),
      });
  };
  const unmatched = () => {
    if (!signal.aborted)
      showIdeNotice({
        kind: "error",
        message: t(`未匹配到可执行的单测：${test.name}`, `No runnable tests matched: ${test.name}`),
      });
  };
  try {
    await prepareTestWorkspace(() => studio.visibleTabs.value, studio.saveAllDirtyTabs);
    signal.throwIfAborted();
  } catch (error) {
    if (!signal.aborted)
      showIdeNotice({
        kind: "error",
        message: error instanceof Error ? error.message : String(error),
      });
    return { succeeded: false };
  }
  showIdeNotice({
    kind: "info",
    message: t(`正在运行单测：${test.name}…`, `Running test: ${test.name}…`),
  });
  try {
    if (test.framework === "csharp") {
      const targets = await codeRunApi.value.listTargets(ctx.rootPath).catch(() => ({ items: [] }));
      signal.throwIfAborted();
      const targetRelativePath = resolveOwningCSharpTestProject(targets.items, ctx.relativePath);
      const res = await studio.client.devEditor.testSolution({
        rootPath: ctx.rootPath,
        ...(targetRelativePath ? { targetRelativePath } : {}),
        filter: vstestFilter(test.fullyQualifiedName),
      });
      if (noTestsExecuted(res)) {
        unmatched();
        return { ...res, succeeded: false };
      }
      if (res.succeeded && !signal.aborted) {
        showIdeNotice({
          kind: "success",
          message: t(
            `单测通过：${test.name} (${res.durationMs} ms)`,
            `Test passed: ${test.name} (${res.durationMs} ms)`,
          ),
        });
      } else if (!res.succeeded) {
        failed(res.cases?.find((item) => item.outcome === "failed")?.errorMessage);
      }
      return res;
    }
    const result = await runJavaScriptTest(
      codeRunApi.value,
      ctx.rootPath,
      ctx.relativePath,
      test.fullyQualifiedName || test.name,
      signal,
      Boolean(test.isParameterized),
    );
    if (result.reason === "no-tests-matched") {
      unmatched();
    } else if (result.succeeded && !signal.aborted) {
      showIdeNotice({
        kind: "success",
        message: t(`单测通过：${test.name}`, `Test passed: ${test.name}`),
      });
    } else if (!result.succeeded) {
      failed(t(`退出码 ${result.exitCode}`, `Exit code ${result.exitCode}`));
    }
    return result;
  } catch (error) {
    failed(error instanceof Error ? error.message : String(error));
    return { succeeded: false };
  }
}

function toggleBreakpoint(relativePath: string, line: number) {
  const idx = breakpoints.value.findIndex(
    (bp) => bp.relativePath === relativePath && bp.line === line,
  );
  if (idx >= 0) {
    breakpoints.value = breakpoints.value.filter((_, i) => i !== idx);
  } else {
    breakpoints.value = [...breakpoints.value, { relativePath, line, enabled: true }];
  }
}

function updateBreakpoint(payload: {
  relativePath: string;
  line: number;
  enabled?: boolean;
  condition?: string;
}) {
  breakpoints.value = breakpoints.value.map((bp) =>
    bp.relativePath === payload.relativePath && bp.line === payload.line
      ? {
          ...bp,
          ...(payload.enabled !== undefined ? { enabled: payload.enabled } : {}),
          ...(payload.condition !== undefined ? { condition: payload.condition } : {}),
        }
      : bp,
  );
}

function removeBreakpoint(relativePath: string, line: number) {
  breakpoints.value = breakpoints.value.filter(
    (bp) => !(bp.relativePath === relativePath && bp.line === line),
  );
}

async function probeWorkspaceToolchains(rootPath: string, readable: boolean) {
  if (!rootPath || !readable || props.host) return;
  try {
    const res = await studio.client.devEditor.listLspServers(rootPath);
    if (studio.currentRootPath.value === rootPath) {
      lspServers.value = res.items;
    }
  } catch {
    // 忽略探测异常，回退内置浏览器检查器
  }
  try {
    const res = await studio.client.devEditor.listDapAdapters(rootPath);
    if (studio.currentRootPath.value === rootPath) {
      dapAdapters.value = res.items;
    }
  } catch {
    // 忽略探测异常
  }
}

watch(
  [studio.currentRootPath, studio.canRead],
  async ([rootPath, readable]) => {
    breakpoints.value = [];
    stoppedLocation.value = null;
    lspServers.value = [];
    dapAdapters.value = [];
    await probeWorkspaceToolchains(rootPath, readable);
  },
  { immediate: true },
);
const compareRequest = ref<{ base: string; target: string; revision: number } | null>(null);
let compareRevision = 0;
function startBranchCompare(base: string, target: string) {
  compareRequest.value = { base, target, revision: ++compareRevision };
  workspace.show("gitLog");
}
const changing = ref(false);
const branchForm = ref<{ id: string; start?: string }>();
const branchDraft = ref({ branch: "", startPoint: "" });
const branchErrors = ref<BranchCreateErrors>({});
function resetBranch() {
  branchErrors.value = {};
  branchDraft.value = { branch: "", startPoint: branchForm.value?.start ?? "" };
}
const blocked = computed(() =>
  studio.hasAnyDirty.value
    ? "请先保存编辑器中的修改"
    : studio.visibleTabs.value.some((tab) => tab.saving)
      ? "正在保存文件"
      : "",
);
async function branchDialog(start?: string, target?: string) {
  const id = studio.currentWorkspace.value?.workspaceId;
  if (!id || blocked.value || changing.value || !studio.branchPermission.value) return;

  if (!target) {
    branchForm.value = { id, start };
    resetBranch();
    return;
  }
  changing.value = true;
  try {
    const ok = await confirmGitAction(
      studio.client.message,
      "切换本地分支",
      "检出分支「" + target + "」？切换成功后将关闭当前工作区已保存的标签页。",
      "检出",
    );
    if (!ok || id !== menuWorkspace.value) return;
    if (blocked.value || !canManageGit.value) throw new Error(blocked.value || "无分支操作权限");
    await switchBranch(id, target, false);
  } catch (e) {
    studio.pushNotice(
      "error",
      e instanceof Error ? e.message : t("无法检出该分支", "Unable to checkout branch"),
    );
  } finally {
    changing.value = false;
  }
}
watch(studio.currentRootPath, () => {
  commitDraft.value = "";
  patch.value = undefined;
  compareRequest.value = null;
  branchForm.value = undefined;
});
async function checkout() {
  const form = branchForm.value;
  if (!form || changing.value || form.id !== studio.currentWorkspace.value?.workspaceId) return;
  if (!studio.branchPermission.value || blocked.value) {
    branchErrors.value = { branch: blocked.value || "无分支操作权限" };
    return;
  }
  const check = validateBranchCreateDraft(branchDraft.value);
  branchErrors.value = check.errors;
  if (!check.valid) return;
  changing.value = true;
  try {
    await switchBranch(
      form.id,
      branchDraft.value.branch.trim(),
      true,
      branchDraft.value.startPoint.trim() || undefined,
    );
  } catch (e) {
    branchErrors.value = {
      branch: e instanceof Error ? e.message : "无法切换分支，请检查本地修改与分支名称。",
    };
  } finally {
    changing.value = false;
  }
}
async function switchBranch(id: string, branch: string, createNew: boolean, startPoint?: string) {
  const status = await studio.client.devWorkbench.gitCheckout(id, {
    branch,
    createNew,
    startPoint,
  });
  if (studio.currentWorkspace.value?.workspaceId !== id) return;
  branchForm.value = undefined;
  patch.value = undefined;
  studio.requestCloseSavedTabs();
  studio.currentBranch.value = status.branchName ?? null;
  revision.value++;
  await studio.refreshTree();
}
const debugAllowed = computed(
  () =>
    props.host?.active &&
    props.debugEnabled &&
    studio.canRead.value &&
    studio.currentRootPath.value === props.host.rootPath,
);
watch(
  () => props.debugReveal?.revision,
  () => {
    const target = props.debugReveal;
    if (!target || !Number.isSafeInteger(target.line) || target.line < 1) return;
    const normalized = normalizeRelativeEntryPath(target.path);
    if (!normalized.ok || normalized.value !== target.path) return;
    // 光标稳定前可能切换工作区或关闭标签，定位时也必须保持在已打开的缓冲区内。
    const valid = () =>
      !!debugAllowed.value &&
      props.debugReveal?.revision === target.revision &&
      target.root === studio.currentRootPath.value &&
      studio.visibleTabs.value.some(
        (tab) => tab.relativePath === target.path && !tab.isBinary && !tab.isTooLarge,
      );
    if (valid()) void studio.openFileTab(target.path, { line: target.line, column: 1, valid });
  },
);
const root = ref<HTMLElement>();
const checking = ref(false);
const projectEnabled = ref(false);

const nativeState = ref<ProjectState>({ label: "待命", detail: "" });
const nativeLanguage = ref<string>();
const nativeEnabled = computed(() => {
  const tab = studio.activeTab.value;
  return (
    !!tab &&
    tab.language === nativeLanguage.value &&
    (tab.language === "python" || /\.cs$/i.test(tab.relativePath))
  );
});

const projectRevision = ref(0);
const projectState = ref<ProjectState>({ label: "待命", detail: "" });
watch(
  [studio.currentRootPath, studio.canRead, checking],
  ([root, read, enabled], [oldRoot]) => {
    if (root !== oldRoot || !read || !enabled) projectEnabled.value = false;
    if (root !== oldRoot || !read) {
      nativeLanguage.value = undefined;
      nativeState.value = { label: "待命", detail: "" };
    }
    if (!read) {
      checking.value = false;
      syntaxChecking.value = false;
      projectState.value = { label: "待命", detail: "" };
    }
  },
  { flush: "sync" },
);
function toggleProject() {
  if (!studio.canRead.value) return;
  if (usesSyntax.value) {
    const enabling = !nativeEnabled.value;
    if (enabling) {
      syntaxChecking.value = true;
      projectRevision.value++;
    }
    nativeLanguage.value = enabling ? studio.activeTab.value?.language : undefined;
    return;
  }
  const enabling = !projectEnabled.value;
  if (enabling) {
    checking.value = true;
    projectRevision.value++;
  }
  projectEnabled.value = enabling;
}
function nativeFailure(message: string) {
  nativeLanguage.value = undefined;
  studio.pushNotice("error", message);
}
function projectFailure(message: string) {
  projectEnabled.value = false;
  studio.pushNotice("error", t("项目分析已停止，", "Project analysis stopped: ") + message);
}
function openDefinition(location: ProjectLocation) {
  if (location.valid()) void studio.openFileTab(location.path, location);
}

const syntaxChecking = ref(false);
watch(
  syntaxChecking,
  (enabled) => {
    if (!enabled) nativeLanguage.value = undefined;
  },
  { flush: "sync" },
);
const usesSyntax = computed(() =>
  ["csharp", "python"].includes(studio.activeTab.value?.language ?? ""),
);
function toggleChecking() {
  const active = usesSyntax.value ? syntaxChecking : checking;
  active.value = !active.value;
}
const problems = ref<editor.IMarker[]>([]);
function checkError(kind: "syntax" | "script") {
  if (kind === "syntax") {
    syntaxChecking.value = false;
    studio.pushNotice(
      "error",
      t(
        "本地语法检查不可用，请确认 Worker 和语言包可加载，或稍后重试",
        "Local syntax check unavailable. Verify worker and language pack can load.",
      ),
    );
    return;
  }
  checking.value = false;
  studio.pushNotice(
    "error",
    t(
      "无法分析 Vue 脚本，已停用本地类型检查",
      "Unable to analyze Vue script; local type checking disabled",
    ),
  );
}
const pane = ref<InstanceType<typeof MonacoWorkspacePane>>();
function quoteSelection() {
  if (!props.host?.allowSelection || !props.host.visible || !props.host.active) return;
  const selected = pane.value?.captureSelection();
  if (selected) emit("quote", selected);
  else
    studio.pushNotice(
      "error",
      t(
        "请选择当前文件中的代码，最多 120 行、8192 个字符",
        "Select code in the active file (up to 120 lines and 8192 characters)",
      ),
    );
}
function editSelection(next = false) {
  if (
    !props.host?.allowSelection ||
    !props.host.visible ||
    !props.host.active ||
    !props.host.writable
  )
    return;
  const selected = pane.value?.captureEdit(next);
  if (selected) emit("edit", selected);
  else
    studio.pushNotice(
      "error",
      next
        ? t(
            "请先处理文件冲突，并在可写代码中选择不超过 8192 个字符的光标行",
            "Resolve file conflicts first and select a cursor line under 8192 characters in a writable file",
          )
        : t(
            "请在可写文件的代码视图中选择最多 120 行、8192 个字符，先处理保存冲突",
            "Select up to 120 lines and 8192 characters in a writable code view after resolving conflicts",
          ),
    );
}
async function focusGlobalSearch() {
  if (!workspace.enabled("search")) {
    studio.pushNotice(
      "error",
      t(
        "请先在工作区设置中开启全局搜索与替换",
        "Enable global search & replace in workspace settings first",
      ),
    );
    return;
  }
  workspace.show("search");
  await nextTick();
  root.value?.querySelector<HTMLInputElement>(".cs-search-form .cs-composite-input")?.focus();
}
async function editChange(path: string) {
  patch.value = undefined;
  const rootPath = studio.currentRootPath.value;
  await studio.openFileTab(path);
  const tab = studio.activeTab.value;
  if (tab?.rootPath === rootPath && tab.relativePath === path && tab.diffSource === "head")
    exitActiveDiffView();
}
async function compareFile(path: string) {
  patch.value = undefined;
  if (workspace.width.value < 640) workspace.hide("git");
  const before = studio.currentRootPath.value;
  await studio.openFileTab(path);
  const tab = studio.activeTab.value;
  if (tab?.rootPath === before && tab.relativePath === path && tab.viewMode !== "diff")
    await studio.toggleHeadDiff();
}
function revealProblem(marker: editor.IMarker) {
  const tab = studio.activeTab.value;
  if (tab)
    void studio.openFileTab(tab.relativePath, {
      line: marker.startLineNumber,
      column: marker.startColumn,
    });
}
function exitActiveDiffView(): void {
  const current = studio.activeTab.value;
  if (!current) return;
  const idx = studio.tabs.value.findIndex((item) => item.key === current.key);
  if (idx === -1) return;
  const copy = studio.tabs.value.slice();
  copy[idx] = {
    ...copy[idx]!,
    viewMode: "code",
  };
  studio.tabs.value = copy;
}

function onGlobalKeyDown(event: KeyboardEvent): void {
  if (
    event.defaultPrevented ||
    !studio.canRead.value ||
    (props.host &&
      (!props.host.visible ||
        !props.host.active ||
        !(event.target instanceof Node) ||
        !root.value?.contains(event.target)))
  )
    return;
  const action = matchCodeStudioShortcut(event);
  if (!action) {
    if (debugContext.value.isPaused && !event.ctrlKey && !event.metaKey && !event.altKey) {
      if (event.key === "F5") {
        event.preventDefault();
        debugDockRef.value?.continueDebug();
      } else if (event.key === "F10") {
        event.preventDefault();
        debugDockRef.value?.stepOver();
      } else if (event.key === "F11" && event.shiftKey) {
        event.preventDefault();
        debugDockRef.value?.stepOut();
      } else if (event.key === "F11") {
        event.preventDefault();
        debugDockRef.value?.stepInto();
      }
    }
    return;
  }
  event.preventDefault();
  switch (action) {
    case "quick-open":
      studio.openQuickOpenModal();
      break;
    case "save":
      void studio.saveActiveTab();
      break;
    case "save-all":
      void studio.saveAllDirtyTabs();
      break;
    case "global-search":
      focusGlobalSearch();
      break;
    case "toggle-diff":
      void studio.toggleHeadDiff();
      break;
    case "navigate-back":
      void studio.navigateHistory("back");
      break;
    case "navigate-forward":
      void studio.navigateHistory("forward");
      break;
  }
}

onMounted(() => {
  window.addEventListener("keydown", onGlobalKeyDown);
  void studio.initialize();
});

onBeforeUnmount(() => {
  testRuns.abort();
  window.removeEventListener("keydown", onGlobalKeyDown);
});
</script>

<template>
  <div ref="root" class="cs-root" :class="{ 'cs-embedded': !!host }">
    <template v-if="!host || host.active">
      <div
        v-if="host && (!studio.ready.value || studio.bindingError.value)"
        class="cs-permission-wall"
        role="status"
      >
        <span v-if="!studio.bindingError.value">{{
          t("正在连接当前工作区…", "Connecting to workspace…")
        }}</span>
        <button
          v-if="studio.bindingError.value"
          type="button"
          class="button"
          @click="studio.connectWorkspace"
        >
          {{ t("重试", "Retry") }}
        </button>
      </div>
      <template v-else>
        <GitMenus
          ref="gitMenu"
          :api="studio.client.devWorkbench"
          :workspace-id="menuWorkspace"
          :current="studio.currentBranch.value"
          :writable="canManageGit"
          :busy="changing"
          :blocked="blocked"
          close-saved
          :rebase="rebase"
          :set-upstream="upstream"
          :remotes="!!menuWorkspace && workspace.enabled('git')"
          @remotes="
            workspace.layout.value.gitTab = 'branches';
            workspace.show('git');
          "
          :log-enabled="workspace.enabled('gitLog')"
          @log="workspace.show('gitLog')"
          @compare="startBranchCompare"
          @create="branchDialog($event)"
          @checkout="branchDialog(undefined, $event)"
          @refresh="revision++"
          @syncing="changing = $event"
          @done="gitSynced"
          @branch-done="gitBranchDone"
          @error="studio.pushNotice('error', $event)"
        />
        <AppLoadingOverlay
          :visible="!host && studio.loading.visible.value"
          :text="studio.loading.text.value"
        />

        <!-- 42px 紧凑顶部上下文工具栏 -->
        <TopToolbar
          v-if="studio.canRead.value"
          :editor-prefs="editorPrefs"
          :themes="installedThemes"
          :embedded="!!host"
          :can-quote="!!host?.allowSelection"
          @quote="quoteSelection"
          @edit="editSelection()"
          @next-edit="editSelection(true)"
          :workspaces-loading="studio.workspacesLoading.value"
          :workspace-options="studio.workspaceOptions.value"
          :current-root-path="studio.currentRootPath.value"
          :can-read="studio.canRead.value"
          :can-write="studio.canWrite.value"
          :show-read-only-badge="studio.showReadOnlyBadge.value"
          :active-tab="studio.activeTab.value"
          :active-tab-editable="studio.activeTabEditable.value"
          @select-workspace="studio.activateWorkspace"
          @refresh-workspaces="studio.refreshWorkspaces"
          @open-workspaces="studio.openWorkspaceManager(false)"
          @open-directory="studio.openInspectDirectoryModal"
          @quick-open="studio.openQuickOpenModal"
          @toggle-diff="studio.toggleHeadDiff"
          @open-ai="studio.launchAiWorkbench"
          @update:editor-prefs="editorPrefs = $event"
        />

        <AppPageTransition
          :page-key="studio.ready.value && !studio.canRead.value ? 'denied' : 'workspace'"
          direction="fade"
        >
          <!-- 无读取权限兜底状态卡片 -->
          <div v-if="studio.ready.value && !studio.canRead.value" class="cs-permission-wall">
            <div class="cs-status-card">
              <div class="cs-status-card-header">
                <div class="cs-status-card-heading">
                  <ShieldAlert :size="18" />
                  <h2 class="cs-status-card-title">无法访问 MistyBerry Code</h2>
                </div>
                <span class="cs-status-pill is-danger">权限受限</span>
              </div>
              <small class="cs-status-card-desc">
                当前账号未获授
                <code>dev.editor/read</code>
                权限，请联系系统管理员在权限管理中分配 MistyBerry Code 读取权限。
              </small>
            </div>
          </div>

          <Workspace
            v-else
            :state="workspace"
            :badges="{ problems: problems.length, tabs: studio.editableDirtyTabs.value.length }"
          >
            <template #extensions>
              <ExtensionPanel :lsp-servers="lspServers" :dap-adapters="dapAdapters" />
            </template>
            <template #debug>
              <ServicesDebugDock
                ref="debugDockRef"
                :root-path="studio.currentRootPath.value"
                :can-write="studio.canWrite.value"
                :api="studio.client.devEditor"
                :run-api="codeRunApi"
                :active-file-path="studio.activeTab.value?.relativePath ?? null"
                :breakpoints="breakpoints"
                :lsp-servers="lspServers"
                @toggle-breakpoint="toggleBreakpoint"
                @update-breakpoint="updateBreakpoint"
                @remove-breakpoint="removeBreakpoint"
                @open-file="(path) => studio.openFileTab(path)"
                @reveal-frame="
                  (loc) =>
                    studio.openFileTab(loc.relativePath, { line: loc.line, column: loc.column })
                "
                @debug-context="debugContext = $event"
                @stopped-location="stoppedLocation = $event"
              />
            </template>
            <template #explorer>
              <ProjectExplorerPane
                :api="studio.client.devEditor"
                :current-root-path="studio.currentRootPath.value"
                :workspace-title="studio.currentWorkspace.value?.projectName ?? ''"
                :can-write="studio.canWrite.value"
                v-model:preferences="workspace.layout.value.explorer"
                :changes="explorerChanges"
                :loading-root="studio.treeLoadingRoot.value"
                :rows="studio.flattenedTreeRows.value"
                :selected-path="studio.selectedTreePath.value"
                :active-file-path="studio.activeTab.value?.relativePath ?? null"
                :revision="revision"
                @refresh="refreshExplorer"
                @refresh-explorer="refreshExplorer"
                @create-file="studio.openCreateEntryModal('file', $event)"
                @create-directory="studio.openCreateEntryModal('directory', $event)"
                @upload-files="studio.openUploadFilesModal($event)"
                @toggle-dir="studio.toggleDirectoryEntry"
                @open-file="
                  (path, reveal) =>
                    studio.openFileTab(
                      path,
                      reveal ? { line: reveal.line, column: reveal.column } : undefined,
                    )
                "
                @rename="studio.openRenameEntryModal"
                @delete="studio.openDeleteEntryModal"
              /> </template
            ><template #search>
              <SearchSidebar
                :current-root-path="studio.currentRootPath.value"
                :can-write="studio.canWrite.value"
                :form="studio.searchForm.value"
                :loading="studio.searchLoading.value"
                :replace-busy="studio.replaceBusy.value"
                :result="studio.searchResult.value"
                :collapsed-files="studio.collapsedSearchFiles.value"
                @update:form="studio.searchForm.value = $event"
                @search="studio.runGlobalSearch"
                @toggle-file="studio.toggleSearchFileCollapse"
                @open-match="
                  studio.openFileTab($event.relativePath, {
                    line: $event.match.line,
                    column: $event.match.column,
                    matchLength: $event.match.matchLength,
                  })
                "
                @replace-file="studio.requestReplaceInFile"
                @replace-all="studio.requestReplaceAll"
              />
            </template>
            <template v-if="patch" #review
              ><GitPatch :file="patch" @close="patch = undefined"
            /></template>
            <template #gitLog>
              <GitLogDock
                :api="studio.client.devWorkbench"
                :workspace-id="studio.currentWorkspace.value?.workspaceId"
                :revision="revision"
                :writable="studio.branchPermission.value"
                :action-busy="changing"
                :blocked="blocked"
                :compare-request="compareRequest"
                @clear-compare="compareRequest = null"
                @preview="patch = $event"
                @create="branchDialog($event)"
                @checkout="branchDialog(undefined, $event)"
              />
            </template>
            <template #git>
              <EditorRepository
                v-if="menuWorkspace && studio.currentWorkspace.value?.projectId"
                :key="menuWorkspace + studio.currentRootPath.value"
                :id="menuWorkspace"
                :project-id="studio.currentWorkspace.value.projectId"
                :root="studio.currentRootPath.value"
                :client="studio.client"
                :preferences="workspace.layout.value.commit"
                v-model:tab="workspace.layout.value.gitTab"
                v-model:draft="commitDraft"
                v-model:rebase="rebase"
                v-model:upstream="upstream"
                :busy="changing"
                :blocked="blocked"
                :writable="canManageGit"
                :manage="studio.manageProject.value"
                :revision="revision"
                :log-enabled="workspace.enabled('gitLog')"
                @log="workspace.show('gitLog')"
                @busy="changing = $event"
                @edit="editChange"
                @compare="compareFile"
                @patch="patch = $event"
                @status="explorerChanges = $event?.files ?? []"
                @refresh="repositoryChanged"
                @error="studio.pushNotice('error', $event)"
                @create="branchDialog($event)"
                @checkout="branchDialog(undefined, $event)"
                @agent="studio.launchAiWorkbench"
              />
              <DirectoryChanges
                v-else
                :root="studio.currentRootPath.value"
                :reader="studio.client.devEditor"
                :revision="revision"
                :active-path="studio.activeTab.value?.relativePath"
                @edit="editChange"
                @compare="compareFile"
              />
            </template>
            <template #tabs>
              <p v-if="!studio.visibleTabs.value.length" class="hw-note">尚未打开文件。</p>
              <button
                v-for="tab in studio.visibleTabs.value"
                :key="tab.key"
                type="button"
                class="cs-file-link"
                :aria-pressed="tab.key === studio.activeTab.value?.key"
                :title="tab.relativePath"
                @click="studio.activateTab(tab.key)"
              >
                <Files :size="14" /><span>{{ tab.relativePath }}</span
                ><b v-if="tab.dirty">未保存</b>
              </button>
            </template>
            <template #terminal>
              <WorkspaceTerminal
                v-if="terminalTarget && connected"
                :key="terminalTarget.id + terminalTarget.root"
                :target="terminalTarget"
                :visible="terminalVisible"
                :api="studio.client.devWorkbench"
                @hide="workspace.hide('terminal')"
                @close="
                  connected = false;
                  workspace.hide('terminal');
                "
              />
              <p v-else-if="!studio.currentRootPath.value" class="hw-note">请先打开工作区。</p>
              <p v-else-if="!studio.terminalAllowed.value" class="hw-note">
                需要终端读取和连接权限。
              </p>
              <div v-else class="hw-note">
                此目录未登记为项目工作区。<button
                  class="button"
                  type="button"
                  @click="studio.launchTerminalInWorkspace"
                >
                  在此打开宿主机终端
                </button>
              </div>
            </template>
            <template #problems>
              <p v-if="!problems.length" class="hw-note">
                {{
                  !studio.activeTab.value
                    ? "请先打开文件。"
                    : (usesSyntax ? syntaxChecking : checking)
                      ? "当前文件没有诊断信息。"
                      : "在状态栏开启当前文件的语法或类型检查。"
                }}
              </p>
              <button
                v-for="(problem, index) in problems"
                :key="index"
                type="button"
                class="cs-file-link"
                :title="problem.message"
                @click="revealProblem(problem)"
              >
                <CircleAlert :size="14" /><span>{{ problem.message }}</span
                ><b>{{ problem.startLineNumber }}:{{ problem.startColumn }}</b>
              </button>
            </template>
            <template #default>
              <MonacoWorkspacePane
                :search-enabled="workspace.enabled('search')"
                :debug-enabled="debugAllowed"
                @debug-sources="emit('debugSources', $event)"
                :native-enabled="nativeEnabled"
                @native-state="nativeState = $event"
                @native-error="nativeFailure"
                :project-reader="studio.client.devEditor"
                :project-enabled="projectEnabled"
                :project-revision="projectRevision"
                :git-revision="revision"
                :invoke-ai="extendedClient.invokeIdeAi"
                :read-workspace-file="
                  (rootPath, relativePath) =>
                    studio.client.devEditor.readFile(rootPath, relativePath)
                "
                :write-workspace-file="(input) => studio.client.devEditor.writeFile(input)"
                :fetch-git-blame="fetchGitBlame"
                :fetch-git-head-content="fetchGitHeadContent"
                :load-commit-detail="loadCommitDetail"
                :run-unit-test="runSingleUnitTest"
                @ide-notice="showIdeNotice"
                @disk-files-modified="
                  revision++;
                  void studio.refreshTree();
                "
                @project-state="projectState = $event"
                @project-open="openDefinition"
                @editor-error="studio.pushNotice('error', $event)"
                @project-error="projectFailure"
                ref="pane"
                :checking="checking"
                :syntax-checking="syntaxChecking"
                @problems="problems = $event"
                @check-error="checkError"
                :embedded="!!host"
                @quote="quoteSelection"
                @edit="editSelection()"
                @next-edit="editSelection(true)"
                :current-root-path="studio.currentRootPath.value"
                :can-read="studio.canRead.value"
                :can-write="studio.canWrite.value"
                :tabs="studio.visibleTabs.value"
                :active-tab="studio.activeTab.value"
                :active-tab-editable="studio.activeTabEditable.value"
                :has-saved-tabs="studio.hasSavedTabs.value"
                :disambiguated-dirs="studio.tabDisambiguatedDirs.value"
                :pending-reveal="studio.pendingReveal.value"
                :can-navigate-back="studio.canNavigateBack.value"
                :can-navigate-forward="studio.canNavigateForward.value"
                :breakpoints="breakpoints"
                :stopped-location="stoppedLocation"
                :lsp-api="host ? undefined : studio.client.devEditor"
                :lsp-servers="lspServers"
                :editor-prefs="editorPrefs"
                :debug-context="debugContext"
                @toggle-breakpoint="toggleBreakpoint"
                @activate-tab="studio.activateTab"
                @close-tab="studio.requestCloseTab"
                @close-other-tabs="studio.requestCloseOtherTabs"
                @close-saved-tabs="studio.requestCloseSavedTabs"
                @content-change="studio.onEditorContentChange($event.tabKey, $event.content)"
                @cursor-change="studio.onEditorCursorChange($event.tabKey, $event.position)"
                @compare-conflict="studio.compareConflictWithDisk"
                @reload-disk="studio.reloadTabFromDisk"
                @force-overwrite="studio.forceOverwriteConflictTab"
                @exit-diff="exitActiveDiffView"
                @quick-open="studio.openQuickOpenModal"
                @open-workspaces="studio.openWorkspaceManager(false)"
                @open-directory="studio.openInspectDirectoryModal"
                :editable-dirty-count="studio.editableDirtyTabs.value.length"
                @save-all="studio.saveAllDirtyTabs"
                @save="studio.saveActiveTab"
                @global-search="focusGlobalSearch"
                @navigate-back="studio.navigateHistory('back')"
                @navigate-forward="studio.navigateHistory('forward')"
              /> </template
          ></Workspace>
        </AppPageTransition>
        <BranchCreateModal
          :open="!!branchForm"
          :current-branch="studio.currentBranch.value"
          :busy="changing"
          v-model:draft="branchDraft"
          :errors="branchErrors"
          @cancel="branchForm = undefined"
          @reset="resetBranch"
          @submit="checkout"
        />

        <!-- 26px 底部状态栏 -->
        <StatusBar
          v-if="studio.canRead.value"
          :project-enabled="usesSyntax ? nativeEnabled : projectEnabled"
          :project-state="usesSyntax ? nativeState : projectState"
          @toggle-project="toggleProject"
          @refresh-project="projectRevision++"
          :checking="usesSyntax ? syntaxChecking : checking"
          :syntax-mode="usesSyntax"
          :problems="problems.length"
          @toggle-check="toggleChecking"
          @next-problem="pane?.nextProblem()"
          :current-root-path="studio.currentRootPath.value"
          :current-branch="studio.currentBranch.value"
          :can-write="studio.canWrite.value"
          :active-tab="studio.activeTab.value"
          :active-tab-editable="studio.activeTabEditable.value"
          @toggle-line-ending="studio.toggleActiveTabLineEnding"
        />

        <!-- 快速跳转文件 (Ctrl+P) -->
        <QuickOpenModal
          v-if="studio.canRead.value"
          :open="studio.quickOpenVisible.value"
          :query="studio.quickOpenQuery.value"
          :scanning="studio.quickOpenScanning.value"
          :candidates="studio.quickOpenCandidates.value"
          @update:query="studio.quickOpenQuery.value = $event"
          @select="studio.selectQuickOpenPath"
          @close="studio.closeQuickOpenModal"
        />

        <!-- 工作空间管理与启动选择器 -->
        <WorkspaceManagerModal
          v-if="!host && studio.canRead.value"
          :open="studio.workspaceManagerOpen.value"
          :startup="studio.workspaceManagerStartup.value"
          :loading="studio.workspacesLoading.value"
          :busy="studio.workspaceManagerBusy.value"
          :current-root-path="studio.currentRootPath.value"
          :last-root-path="studio.lastRootPath.value"
          :items="studio.managedWorkspaces.value"
          @open="studio.selectManagedWorkspace"
          @add-directory="studio.addDirectoryFromManager"
          @refresh="studio.refreshWorkspaces"
          @toggle-pin="studio.toggleWorkspacePin"
          @remove="studio.removeSavedWorkspace"
          @close="studio.closeWorkspaceManager"
        />

        <!-- 上传本地文件或从服务器目录复制文件 -->
        <UploadFilesModal
          v-if="studio.canRead.value && studio.canWrite.value && studio.currentRootPath.value"
          :open="studio.uploadModalOpen.value"
          :root-path="studio.currentRootPath.value"
          :target-directory="studio.uploadTargetDir.value"
          :roots="studio.workspaceOptions.value"
          :reader="studio.client.devEditor"
          @close="studio.closeUploadFilesModal"
          @done="studio.completeUploadFiles"
        />

        <!-- 统一 FormModal 业务弹窗组 -->
        <CodeStudioModals
          :reader="studio.client.devEditor"
          :roots="studio.workspaceOptions.value"
          v-if="studio.canRead.value"
          :open-dir-modal-open="studio.openDirModalOpen.value"
          :open-dir-busy="studio.openDirBusy.value"
          :open-dir-draft="studio.openDirDraft.value"
          :entry-modal-open="studio.entryModalOpen.value"
          :entry-modal-busy="studio.entryModalBusy.value"
          :entry-modal-draft="studio.entryModalDraft.value"
          @update:open-dir-draft="studio.openDirDraft.value = $event"
          @reset-open-dir="studio.resetInspectDirectoryModal"
          @close-open-dir="studio.closeInspectDirectoryModal"
          @confirm-open-dir="studio.confirmInspectDirectoryModal"
          @update:entry-target-path="
            studio.entryModalDraft.value = {
              ...studio.entryModalDraft.value,
              targetPath: $event,
            }
          "
          @reset-entry="studio.resetEntryModal"
          @close-entry="studio.closeEntryModal"
          @confirm-entry="studio.confirmEntryModal"
        />
      </template>
    </template>
  </div>
</template>
