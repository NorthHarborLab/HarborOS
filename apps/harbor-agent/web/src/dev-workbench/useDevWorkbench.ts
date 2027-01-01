import { tAgent } from "./agentLocale";
import {
  apiMode,
  routeOf,
  selectRoute,
  userMessage,
  type AiSection,
  type EngineRoute,
} from "./helpers/engineRoutes";
import { agentClient, preview } from "../agentBackendClient";
import { provideExtensions } from "@harbor/dev-editor/extension-center";
import {
  attachmentReferences,
  checkAttachments,
  type DraftAttachment,
  type DocumentDecision,
} from "./helpers/attachments";
import { canStageHandoff, segmentRequest, type SegmentHandoff, type Handoff } from "./useHandoff";
import { knowledgeSize, type KnowledgeDecision, type DraftKnowledge } from "./helpers/knowledge";
import { quoteSize, type DraftQuote } from "./helpers/messageQuotes";
import type { DraftSource } from "./helpers/composerSources";
import { usePromptDrafts, useScopedDrafts } from "./usePromptDrafts";
import { createTurnSubmissions } from "./helpers/turnSubmission";
import { useSessionGoal } from "./useSessionGoal";
import { useSessionSync } from "./useSessionSync";
import { useTurnQueue } from "./useTurnQueue";
import { useEngineCatalog } from "./useEngineCatalog";
import {
  useAppFeedback,
  useAppLoading,
  type createDesktopClient,
  type DesktopDevBrowserPlan,
  type DesktopDevLiveResult,
  type DesktopDevMcpTool,
  type DesktopDevWorkbench,
  type DesktopDevTask,
  type DesktopDevBrowserReport,
} from "@harbor/desktop-sdk";
import { bindModuleTheme } from "@harbor/desktop-sdk/ui/theme";
import { computed, onBeforeUnmount, ref, shallowRef, watch } from "vue";
import {
  createDefaultBranchDraft,
  createDefaultProjectDraft,
  createDefaultRemoteDraft,
  createDefaultSshKeyDraft,
  createDefaultWorkspaceDraft,
  STORAGE_KEYS,
} from "./definitions/constants";
import type {
  BranchCreateDraft,
  BranchCreateErrors,
  CategorizedGitFile,
  ComposerParameters,
  DesktopDevEngineInfo,
  DesktopDevEngineKind,
  DesktopDevGitBranchItem,
  DesktopDevGitCommitDetail,
  DesktopDevGitCommitItem,
  DesktopDevGitConnectionTestResult,
  DesktopDevGitDiff,
  DesktopDevGitRemoteItem,
  DesktopDevGitStashItem,
  DesktopDevGitStatus,
  DesktopDevGitSyncOperation,
  DesktopDevProject,
  DesktopDevSession,
  DesktopDevSessionEvent,
  DesktopDevSshKeyItem,
  DesktopDevWorkspace,
  DesktopOpenParams,
  DiscardConfirmTarget,
  GitCollabTab,
  ProjectFormDraft,
  ProjectFormErrors,
  RemoteFormDraft,
  RemoteFormErrors,
  SelectedDiffTarget,
  SshKeyGenerateDraft,
  SshKeyGenerateErrors,
  WorkspaceFormDraft,
  WorkspaceFormErrors,
} from "./definitions/types";
import { commitSelection, stageSelection } from "@harbor/dev-editor/helpers/repositoryActions";
import { categorizeGitFiles, parseUnifiedDiff } from "./helpers/diffParser";
import {
  deriveGitFetchInput,
  deriveGitPullInput,
  deriveGitPushInput,
  deriveProjectPrefillFromPath,
  extractOpenProjectPathIntent,
  matchProjectOrWorkspaceByPath,
  shouldAutoSetUpstream,
} from "./helpers/gitSyncAndIntent";
import { coalesceSessionBlocks, mergeSessionEvents } from "./helpers/sessionEvents";
import {
  buildCreateProjectPayload,
  buildCreateWorkspacePayload,
  buildGenerateSshKeyPayload,
  buildGitCheckoutCreatePayload,
  buildSaveRemotePayload,
  buildUpdateProjectPayload,
  canApprovePendingSession,
  formatErrorMessage,
  isConflictError,
  isForbiddenError,
  isSessionActive,
  isSessionWaitingApproval,
  shortSha,
  validateBranchCreateDraft,
  validateProjectDraft,
  validateRemoteDraft,
  validateSshKeyGenerateDraft,
  validateWorkspaceDraft,
} from "./helpers/validationAndState";

const storageCache = new Map<string, string>();

function readStorageText(key: string): string | null {
  return storageCache.get(key) ?? null;
}

function writeStorageText(
  client: ReturnType<typeof createDesktopClient>,
  key: string,
  value: string | null,
): void {
  if (value === null) {
    storageCache.delete(key);
    void client.storage.remove(key).catch(() => undefined);
  } else {
    storageCache.set(key, value);
    void client.storage.set(key, value, { ttlMs: null }).catch(() => undefined);
  }
}

function readStorageBool(key: string, fallback: boolean): boolean {
  const raw = readStorageText(key);
  if (raw === "true") return true;
  if (raw === "false") return false;
  return fallback;
}

function readStorageMap(key: string): Record<string, string> {
  try {
    const raw = readStorageText(key);
    if (!raw) return {};
    const parsed = JSON.parse(raw) as unknown;
    if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) return {};
    const result: Record<string, string> = {};
    for (const [k, v] of Object.entries(parsed)) {
      if (typeof v === "string" && v) result[k] = v;
    }
    return result;
  } catch {
    return {};
  }
}

function writeStorageMapEntry(
  client: ReturnType<typeof createDesktopClient>,
  key: string,
  entryKey: string,
  entryValue: string | null,
): void {
  const current = readStorageMap(key);
  if (entryValue === null) delete current[entryKey];
  else current[entryKey] = entryValue;
  writeStorageText(client, key, JSON.stringify(current));
}

async function hydrateStorageCache(client: ReturnType<typeof createDesktopClient>): Promise<void> {
  const keys = [
    STORAGE_KEYS.pullRebase,
    STORAGE_KEYS.activeProjectId,
    STORAGE_KEYS.activeWorkspaceMap,
    STORAGE_KEYS.activeSessionMap,
  ];
  await Promise.all(
    keys.map(async (key) => {
      try {
        const entry = await client.storage.get<string>(key);
        if (typeof entry?.value === "string") {
          storageCache.set(key, entry.value);
        }
      } catch {
        // Keep in-memory default if storage read fails.
      }
    }),
  );
}

export function useDevWorkbench() {
  const client = agentClient;
  const theme = bindModuleTheme(client);
  const feedback = useAppFeedback(client);
  const loading = useAppLoading({ delayMs: 100 });

  function notifySuccess(msg: string): void {
    void feedback.tip.success(msg);
  }

  function notifyError(msg: string): void {
    void feedback.tip.error(msg);
  }

  const ready = ref(false);
  const canRead = ref(false);
  const canManageProject = ref(false);
  const forgeRead = ref(false);
  const forgeWrite = ref(false);
  const canViewContainer = ref(false);
  const canConnectContainer = ref(false);
  const terminalAllowed = ref(false);
  const inboxRead = ref(false);
  const inboxMark = ref(false);
  let permissionVersion = 0;
  const editorRead = ref(false);
  const editorWrite = ref(false);
  const isolatedGranted = ref(false);
  const canExecuteSession = ref(false);
  const canApproveSession = ref(false);
  const canWriteGit = computed(() => canManageProject.value || canExecuteSession.value);

  const hostAgentConnected = ref(true);
  const engines = ref<DesktopDevEngineInfo[]>([]);
  const customGranted = ref(false);
  const canCustom = computed(
    () =>
      canRead.value &&
      !sessionReadDenied.value &&
      customGranted.value &&
      canExecuteSession.value &&
      sessionRead.value &&
      engines.value.some((e) => e.engine === "custom" && e.available),
  );
  const secretReferences = ref<string[]>([]);

  const projects = ref<DesktopDevProject[]>([]);
  const activeProjectId = ref<string | null>(null);
  const workspaces = ref<DesktopDevWorkspace[]>([]);
  const workspacesByProjectCache = ref<Record<string, DesktopDevWorkspace[]>>({});
  const activeWorkspaceId = ref<string | null>(null);
  const sessions = ref<DesktopDevSession[]>([]);
  const activeSessionId = ref<string | null>(null);
  const sessionReadDenied = ref(false);

  const storedEvents = shallowRef<DesktopDevSessionEvent[]>([]);
  const coalescedBlocks = shallowRef<ReturnType<typeof coalesceSessionBlocks>>([]);
  const sessionEvents = computed({
    get: () => storedEvents.value,
    set: (events: DesktopDevSessionEvent[]) => {
      storedEvents.value = events;
      coalescedBlocks.value = coalesceSessionBlocks(events);
    },
  });
  function receiveEvents(incoming: DesktopDevSessionEvent[]) {
    const current = storedEvents.value;
    const previous = current.at(-1)?.sequence ?? 0;
    if (
      incoming.length &&
      incoming.every(
        (item, i) => Number.isSafeInteger(item.sequence) && item.sequence === previous + i + 1,
      )
    ) {
      storedEvents.value = current.concat(incoming);
      coalescedBlocks.value = coalesceSessionBlocks(incoming, coalescedBlocks.value);
      latestSequence.value = previous + incoming.length;
    } else {
      const merged = mergeSessionEvents(current, incoming);
      sessionEvents.value = merged.events;
      latestSequence.value = Math.max(latestSequence.value, merged.latestSequence);
    }
  }
  const latestSequence = ref(0);
  const sessionLoading = ref(false);
  const restoringSession = ref(false);
  const loadingConversation = computed(() => restoringSession.value || sessionLoading.value);
  const sendingTurn = ref(false);
  const interrupting = ref(false);
  const approving = ref(false);

  // Right pane Git collaboration state
  const rightActiveTab = ref<GitCollabTab>("changes");
  const gitStatus = ref<DesktopDevGitStatus | null>(null);
  const gitLoading = ref(false);
  const gitActionBusy = ref(false);
  const syncingOp = ref<DesktopDevGitSyncOperation | null>(null);
  const pullRebase = ref(readStorageBool(STORAGE_KEYS.pullRebase, false));
  const pushSetUpstream = ref(false);

  const selectedDiffTarget = ref<SelectedDiffTarget | null>(null);
  const currentDiff = ref<DesktopDevGitDiff | null>(null);
  const diffLoading = ref(false);
  const diffModalOpen = ref(false);
  const commitMessage = ref("");
  const autoStageAll = ref(false);
  const committing = ref(false);

  // Stash state
  const stashes = ref<DesktopDevGitStashItem[]>([]);
  const stashLoading = ref(false);
  const stashDrawerOpen = ref(false);
  const droppingStash = ref<DesktopDevGitStashItem | null>(null);

  // Commit history & Commit detail modal state
  const gitCommits = ref<DesktopDevGitCommitItem[]>([]);
  const gitLogLoading = ref(false);
  const commitDetailModalOpen = ref(false);
  const activeCommitDetail = ref<DesktopDevGitCommitDetail | null>(null);
  const commitDetailLoading = ref(false);

  // Branches & Remotes & Connection test state
  const gitBranches = ref<DesktopDevGitBranchItem[]>([]);
  const gitBranchesLoading = ref(false);
  const branchModalOpen = ref(false);
  const branchInitialSnapshot = ref<BranchCreateDraft>(createDefaultBranchDraft());
  const branchDraft = ref<BranchCreateDraft>(createDefaultBranchDraft());
  const branchErrors = ref<BranchCreateErrors>({});
  const branchSaving = ref(false);

  const gitRemotes = ref<DesktopDevGitRemoteItem[]>([]);
  const gitRemotesLoading = ref(false);
  const remoteModalOpen = ref(false);
  const editingRemoteName = ref<string | null>(null);
  const remoteInitialSnapshot = ref<RemoteFormDraft>(createDefaultRemoteDraft());
  const remoteDraft = ref<RemoteFormDraft>(createDefaultRemoteDraft());
  const remoteErrors = ref<RemoteFormErrors>({});
  const remoteSaving = ref(false);
  const deletingRemote = ref<DesktopDevGitRemoteItem | null>(null);

  const connectionTestResult = ref<DesktopDevGitConnectionTestResult | null>(null);
  const testingConnection = ref(false);

  // SSH Key & Credential Center state
  const sshKeyCenterOpen = ref(false);
  const sshDirectory = ref("~/.ssh");
  const sshKeys = ref<DesktopDevSshKeyItem[]>([]);
  const sshKeysLoading = ref(false);
  const sshKeyGenerating = ref(false);
  const sshKeyDraft = ref<SshKeyGenerateDraft>(createDefaultSshKeyDraft());
  const sshKeyErrors = ref<SshKeyGenerateErrors>({});

  // 只在完整加载历史后绑定目标，流事件不能替旧标签页确认接收方。
  const loadedSegment = ref<number>();
  const draftSessionId = computed(() =>
    activeSessionId.value && loadedSegment.value
      ? activeSessionId.value + "/" + loadedSegment.value
      : activeSessionId.value,
  );
  const promptDraft = usePromptDrafts(
    activeWorkspaceId,
    draftSessionId,
    computed(() => canRead.value && canExecuteSession.value && !sessionReadDenied.value),
  );
  const sessionRead = ref(false);
  const canQuote = computed(
    () => sessionRead.value && canRead.value && canExecuteSession.value && !sessionReadDenied.value,
  );
  const canListHooks = ref(false);
  const canListAgyHooks = ref(false);
  const canManageExtensions = ref(false);
  const canInstallExtensions = ref(false);
  const extensionsGranted = ref(false);
  const canListExtensions = computed(() => extensionsGranted.value && canQuote.value);
  const workflowGranted = ref(false);
  const canWorkflow = computed(
    () =>
      workflowGranted.value &&
      editorRead.value &&
      canQuote.value &&
      (activeSession.value?.engine === "custom"
        ? canCustom.value
        : !composerParams.value.projectKey),
  );
  const goalGranted = ref(false);
  const canGoal = computed(
    () =>
      goalGranted.value &&
      canQuote.value &&
      (activeSession.value?.engine !== "custom" || canCustom.value),
  );
  const knowledgeGranted = ref(false);
  const canKnowledge = computed(() => knowledgeGranted.value && canQuote.value);
  const knowledge = useScopedDrafts<DraftKnowledge | undefined>(
    activeWorkspaceId,
    draftSessionId,
    canKnowledge,
    undefined,
  );
  const attachments = useScopedDrafts<DraftAttachment[]>(
    activeWorkspaceId,
    draftSessionId,
    canQuote,
    [],
  );
  const quotes = useScopedDrafts<DraftQuote[]>(activeWorkspaceId, draftSessionId, canQuote, []);
  const canReference = computed(
    () => canRead.value && canExecuteSession.value && editorRead.value && !sessionReadDenied.value,
  );
  const sources = useScopedDrafts<DraftSource[]>(
    activeWorkspaceId,
    draftSessionId,
    canReference,
    [],
  );
  const messageTarget = ref<{ id: string; sequence: number }>();
  let selection = 0;
  let listing = 0;
  const submissions = createTurnSubmissions();
  const answering = ref(false);
  const composerParams = ref<ComposerParameters>({
    engine: "agy",
    model: "",
    effort: "high",
    mode: "accept-edits",
  });

  // Project FormModal state
  const projectModalOpen = ref(false);
  const projectDirectoryOpen = ref(false);
  const editingProject = ref<DesktopDevProject | null>(null);
  const projectInitialSnapshot = ref<ProjectFormDraft>(createDefaultProjectDraft());
  const projectDraft = ref<ProjectFormDraft>(createDefaultProjectDraft());
  const projectErrors = ref<ProjectFormErrors>({});
  const projectSaving = ref(false);
  const deletingProject = ref<DesktopDevProject | null>(null);

  // Workspace FormModal state
  const workspaceModalOpen = ref(false);
  const workspaceInitialSnapshot = ref<WorkspaceFormDraft>(createDefaultWorkspaceDraft());
  const workspaceDraft = ref<WorkspaceFormDraft>(createDefaultWorkspaceDraft());
  const workspaceErrors = ref<WorkspaceFormErrors>({});
  const workspaceSaving = ref(false);
  const deletingWorkspace = ref<DesktopDevWorkspace | null>(null);

  // Git discard confirmation modal
  const discardTarget = ref<DiscardConfirmTarget | null>(null);

  const activeProject = computed(
    () => projects.value.find((item) => item.id === activeProjectId.value) ?? null,
  );
  const extensions = provideExtensions(() => activeWorkspace.value?.worktreePath ?? "");
  const activeWorkspace = computed(
    () => workspaces.value.find((item) => item.id === activeWorkspaceId.value) ?? null,
  );
  const activeSession = computed(
    () => sessions.value.find((item) => item.id === activeSessionId.value) ?? null,
  );

  const hasSecondaryWorktrees = computed(() => workspaces.value.some((ws) => !ws.isPrimary));

  const sessionRunning = computed(() => isSessionActive(activeSession.value?.status));
  const waitingApproval = computed(() => isSessionWaitingApproval(activeSession.value));
  const canApproveCurrent = computed(() =>
    canApprovePendingSession(activeSession.value, canApproveSession.value),
  );

  const categorizedGit = computed(() => categorizeGitFiles(gitStatus.value));
  const parsedDiff = computed(() => parseUnifiedDiff(currentDiff.value?.diff ?? ""));

  const preferredRemoteName = computed(() => {
    const hasOrigin = gitRemotes.value.some((r) => r.name === "origin");
    if (hasOrigin) return "origin";
    return gitRemotes.value[0]?.name ?? "origin";
  });

  function availableModelsForEngine(engine: DesktopDevEngineKind): string[] {
    const probed = engines.value.find((item) => item.engine === engine)?.models ?? [];
    const available = discovery.catalog.value;
    if (available?.engine === engine) return available.models.map((model) => model.id);
    return probed;
  }

  const openingTask = ref(false);
  const enginesRefreshing = ref(false);
  const cliWorkbenchApi: DesktopDevWorkbench = client.devWorkbench;
  const discovery = useEngineCatalog(
    () => (openingTask.value ? undefined : activeWorkspace.value?.id),
    computed(
      () =>
        canExecuteSession.value && (composerParams.value.engine !== "custom" || canCustom.value),
    ),
    composerParams,
    (id, engine, refresh) =>
      engine !== "custom" && refresh
        ? client.devWorkbench.discoverEngine(id, engine, { refresh: true })
        : client.devWorkbench.discoverEngine(id, engine),
  );
  const browserGranted = ref(false);
  const workspaceBrowserAllowed = ref(false);
  const browserEnabled = ref(false);
  const windowVisible = ref(true);
  const shareRead = ref(false);
  const documentAccessEpoch = ref(0);
  const canReviewThreads = ref(false);
  const shareManage = ref(false);
  const mediaGranted = ref(false);
  const canMedia = computed(() => windowVisible.value && mediaGranted.value && canQuote.value);
  const mcpGranted = ref(false);
  const canMcp = computed(() => mcpGranted.value && canQuote.value && canApproveSession.value);
  const mcpTool = shallowRef<DesktopDevMcpTool>();
  watch(
    [
      canMcp,
      activeWorkspaceId,
      activeSessionId,
      browserEnabled,
      () => composerParams.value.engine,
      () => composerParams.value.projectKey,
      () => composerParams.value.mode,
      () => composerParams.value.model,
      () => discovery.selected.value?.id,
    ],
    () => {
      mcpTool.value = undefined;
    },
    { flush: "sync" },
  );
  const sessionBrowser = shallowRef<{
    api: Pick<DesktopDevWorkbench, "liveBrowser">;
    workspaceId: string;
    id: string;
    first: DesktopDevLiveResult;
    plan: DesktopDevBrowserPlan;
  }>();
  const browserReport = shallowRef<DesktopDevBrowserReport>();
  const canUseBrowser = computed(
    () =>
      browserGranted.value &&
      canQuote.value &&
      canApproveSession.value &&
      (composerParams.value.engine !== "custom" || canCustom.value),
  );
  let browserContext = 0;
  watch(
    [canUseBrowser, activeWorkspaceId, activeSessionId, canCustom],
    () => {
      browserContext++;
      sessionBrowser.value = undefined;
      browserEnabled.value = false;
      browserReport.value = undefined;
    },
    { flush: "sync" },
  );
  watch(
    [
      () => composerParams.value.engine,
      () => composerParams.value.projectKey,
      () => composerParams.value.workspaceTools,
      () => discovery.selected.value?.workspaceTools,
      () => composerParams.value.mode,
      () => composerParams.value.model,
    ],
    () => {
      browserEnabled.value = false;
    },
    { flush: "sync" },
  );
  const canWorkspaceTools = computed(
    () => canCustom.value && canReference.value && canApproveSession.value,
  );
  watch(
    [canWorkspaceTools, editorWrite],
    ([granted, writable]) => {
      const params = composerParams.value;
      if (params.engine === "custom" && (!granted || (!writable && params.mode === "accept-edits")))
        composerParams.value = { ...params, workspaceTools: false, mode: "plan" };
    },
    { flush: "sync" },
  );
  const canWorkspaceEdit = computed(() => canWorkspaceTools.value && editorWrite.value);
  watch(sessionRunning, (running, wasRunning) => {
    if (wasRunning && !running && activeSession.value?.engine === "custom") discovery.refresh();
  });
  const projectModelSuggestions = computed(() =>
    availableModelsForEngine(projectDraft.value.defaultEngine),
  );

  const checkingPermissions = ref(false);
  let stopWindowVisibility: (() => void) | undefined;
  let stopPermissionWatch: (() => void) | undefined;
  let stopStreamWatch: (() => void) | undefined;
  let stopWindowOpenedWatch: (() => void) | undefined;
  let initialLoadCompleted = false;
  let pendingOpenParams: DesktopOpenParams | null = null;

  async function refreshPermissions(version = ++permissionVersion): Promise<void> {
    const [
      readP,
      manageP,
      execS,
      approveS,
      readEditor,
      isolatedAccess,
      readS,
      custom,
      writeEditor,
      readTerminal,
      viewContainer,
      readDocker,
      manageDocker,
      connectTerminal,
      browser,
      workspaceBrowser,
      receiveAccess,
      reviewThreads,
      manageShares,
      mediaAccess,
      mcpAccess,
      hookAccess,
      agyHookAccess,
      extensionManage,
      extensionInstall,
      extensionAccess,
      workflowAccess,
      goalAccess,
      readForge,
      writeForge,
      projectKnowledge,
      preview,
      inboxAccess,
      inboxWrite,
    ] = await Promise.all([
      client.permissions.can("dev.project", "read"),
      client.permissions.can("dev.project", "manage"),
      client.permissions.can("dev.session", "execute"),
      client.permissions.can("dev.session", "approve"),
      client.permissions.can("dev.editor", "read").catch(() => false),
      client.permissions.can("dev.project", "isolated").catch(() => false),
      client.permissions.can("dev.session", "read").catch(() => false),
      client.permissions.can("dev.session", "custom").catch(() => false),
      client.permissions.can("dev.editor", "write").catch(() => false),
      client.permissions.can("host.terminal", "read").catch(() => false),
      client.permissions.can("dev.project", "container").catch(() => false),
      client.permissions.can("host.docker", "read").catch(() => false),
      client.permissions.can("host.docker", "manage").catch(() => false),
      client.permissions.can("host.terminal", "connect").catch(() => false),
      client.permissions.can("dev.session", "browser").catch(() => false),
      client.permissions.can("dev.project", "browser").catch(() => false),
      client.permissions.can("dev.share", "read").catch(() => false),
      client.permissions.can("dev.share", "review").catch(() => false),
      client.permissions.can("dev.share", "manage").catch(() => false),
      client.permissions.can("dev.session", "media").catch(() => false),
      client.permissions.can("dev.session", "mcp").catch(() => false),
      client.permissions.can("dev.session", "hooks").catch(() => false),
      client.permissions.can("dev.session", "agy-hooks").catch(() => false),
      client.permissions.can("dev.session", "extensions-manage").catch(() => false),
      client.permissions.can("dev.session", "extensions-install").catch(() => false),
      client.permissions.can("dev.session", "extensions").catch(() => false),
      client.permissions.can("dev.session", "workflow").catch(() => false),
      client.permissions.can("dev.session", "goal").catch(() => false),
      client.permissions.can("dev.project", "forge").catch(() => false),
      client.permissions.can("dev.project", "forge-write").catch(() => false),
      client.permissions.can("dev.project", "knowledge").catch(() => false),
      client.permissions.can("host.ports", "preview").catch(() => false),
      client.permissions.can("notification.inbox", "read").catch(() => false),
      client.permissions.can("notification.inbox", "mark-read").catch(() => false),
    ]);
    if (version !== permissionVersion) return;
    inboxRead.value = inboxAccess;
    inboxMark.value = inboxAccess && inboxWrite;
    shareRead.value = readP && receiveAccess;
    canReviewThreads.value = readP && reviewThreads;
    shareManage.value = readP && manageShares;
    mediaGranted.value = mediaAccess;
    mcpGranted.value = mcpAccess;
    canListHooks.value = extensionAccess && hookAccess;
    canListAgyHooks.value = extensionAccess && agyHookAccess;
    canManageExtensions.value = extensionAccess && extensionManage;
    canInstallExtensions.value = canManageExtensions.value && extensionInstall;
    extensionsGranted.value = extensionAccess;
    workflowGranted.value = workflowAccess;
    goalGranted.value = goalAccess;
    forgeRead.value = readP && readForge;
    forgeWrite.value = forgeRead.value && writeForge;
    knowledgeGranted.value = projectKnowledge;
    browserGranted.value = browser && preview;
    workspaceBrowserAllowed.value = readP && workspaceBrowser && preview;
    terminalAllowed.value = readP && readTerminal && connectTerminal;
    canViewContainer.value = terminalAllowed.value && viewContainer && readDocker;
    canConnectContainer.value = canViewContainer.value && manageDocker;
    canRead.value = readP;
    canManageProject.value = manageP;
    canExecuteSession.value = execS;
    canApproveSession.value = approveS;
    editorRead.value = readEditor;
    editorWrite.value = writeEditor;
    isolatedGranted.value = readP && readEditor && isolatedAccess;
    sessionRead.value = readS;
    customGranted.value = custom;
  }

  function upsertSessionInList(next: DesktopDevSession): void {
    const idx = sessions.value.findIndex((item) => item.id === next.id);
    if (idx === -1) {
      if (next.workspaceId === activeWorkspaceId.value) {
        sessions.value = [next, ...sessions.value];
      }
      return;
    }
    const copy = sessions.value.slice();
    const previous = copy[idx]!;
    copy[idx] = next.organizationEdits === undefined ? { ...previous, ...next } : next;
    sessions.value = copy;
  }

  function applyOrganization(next: DesktopDevSession) {
    if (next.workspaceId !== activeWorkspaceId.value || sessionReadDenied.value) return;
    const current = sessions.value.find((row) => row.id === next.id);
    if (!current || (current.organizationRevision ?? -1) > (next.organizationRevision ?? -1))
      return;
    ++listing;
    restoringSession.value = false;
    upsertSessionInList({
      ...current,
      title: next.title,
      favorite: next.favorite,
      archived: next.archived,
      organizationRevision: next.organizationRevision,
      organizationEdits: next.organizationEdits,
    });
  }

  const sync = useSessionSync(client.devWorkbench, {
    session: activeSession,
    allowed: computed(
      () =>
        canRead.value &&
        sessionRead.value &&
        !sessionReadDenied.value &&
        !checkingPermissions.value,
    ),
    visible: windowVisible,
    cursor: latestSequence,
    receive: receiveEvents,
    update: upsertSessionInList,
    denied() {
      ++selection;
      ++listing;
      sessionLoading.value = false;
      restoringSession.value = false;
      sessionReadDenied.value = true;
      sessions.value = [];
      activeSessionId.value = null;
      sessionEvents.value = [];
    },
    settled() {
      void refreshGitStatus(true);
      if (rightActiveTab.value === "history") void refreshGitLog(true);
    },
  });

  async function refreshEngines(force = false): Promise<void> {
    enginesRefreshing.value = true;
    try {
      const res = force
        ? await client.devWorkbench.engines({ refresh: true })
        : await client.devWorkbench.engines();
      hostAgentConnected.value = res.hostAgentConnected;
      engines.value = res.engines;
      secretReferences.value = res.secretReferences;
    } catch (error) {
      notifyError(formatErrorMessage(error, "探测本机 agy / codex 引擎状态失败"));
    } finally {
      enginesRefreshing.value = false;
    }
  }

  async function refreshCli(): Promise<void> {
    if (!canRead.value) return;
    if (canExecuteSession.value && activeWorkspace.value?.id) {
      discovery.refresh();
    }
    await refreshEngines(true);
    notifySuccess("已刷新本机 CLI 探测与引擎目录");
  }

  async function refreshSshKeys(silent = false): Promise<void> {
    if (!canRead.value) return;
    sshKeysLoading.value = true;
    try {
      const res = await client.devWorkbench.listSshKeys();
      sshDirectory.value = res.sshDirectory || "~/.ssh";
      sshKeys.value = res.items;
    } catch (error) {
      if (!silent) {
        notifyError(formatErrorMessage(error, "读取本机 ~/.ssh 公钥列表失败"));
      }
    } finally {
      sshKeysLoading.value = false;
    }
  }

  let diffRequest = 0;
  async function loadDiffForTarget(
    target: SelectedDiffTarget | null,
    silent = false,
  ): Promise<void> {
    const wsId = activeWorkspaceId.value;
    const request = ++diffRequest;
    currentDiff.value = null;
    if (!wsId || !target) {
      diffLoading.value = false;
      return;
    }
    diffLoading.value = true;
    try {
      const diff = await client.devWorkbench.gitDiff(wsId, {
        path: target.path,
        staged: target.staged,
      });
      if (
        activeWorkspaceId.value === wsId &&
        request === diffRequest &&
        selectedDiffTarget.value?.path === target.path &&
        selectedDiffTarget.value?.staged === target.staged
      ) {
        currentDiff.value = diff;
      }
    } catch (error) {
      if (!silent && request === diffRequest && activeWorkspaceId.value === wsId) {
        notifyError(formatErrorMessage(error, `读取文件差异失败: ${target.path}`));
      }
    } finally {
      if (request === diffRequest) diffLoading.value = false;
    }
  }

  function applyGitStatusSnapshot(status: DesktopDevGitStatus, wsId: string): void {
    gitStatus.value = status;
    if (shouldAutoSetUpstream(status)) {
      pushSetUpstream.value = true;
    }

    const activeBranch = status.branchName;
    if (activeBranch) {
      workspaces.value = workspaces.value.map((ws) =>
        ws.id === wsId ? { ...ws, branchName: activeBranch } : ws,
      );
    }

    const groups = categorizeGitFiles(status);
    // 新状态只提交索引，避免取消最后一个勾选后自动切换到全量提交。
    autoStageAll.value = false;

    const allEntries = [...groups.stagedFiles, ...groups.unstagedFiles, ...groups.untrackedFiles];
    const existingTarget = selectedDiffTarget.value;
    const matched = existingTarget
      ? (allEntries.find(
          (item) => item.path === existingTarget.path && item.stagedQuery === existingTarget.staged,
        ) ?? allEntries.find((item) => item.path === existingTarget.path))
      : undefined;

    if (matched) {
      const nextTarget: SelectedDiffTarget = {
        path: matched.path,
        staged: matched.stagedQuery,
        section: matched.section,
      };
      selectedDiffTarget.value = nextTarget;
      void loadDiffForTarget(nextTarget, true);
    } else {
      selectedDiffTarget.value = null;
      currentDiff.value = null;
    }
  }

  async function refreshGitStatus(silent = false): Promise<void> {
    const wsId = activeWorkspaceId.value;
    if (!wsId) {
      gitStatus.value = null;
      currentDiff.value = null;
      selectedDiffTarget.value = null;
      return;
    }
    gitLoading.value = true;
    try {
      const status = await client.devWorkbench.gitStatus(wsId);
      if (activeWorkspaceId.value !== wsId) return;
      applyGitStatusSnapshot(status, wsId);
      if (stashDrawerOpen.value || status.stashCount > 0) {
        void refreshGitStashes(true);
      }
    } catch (error) {
      if (!silent) {
        notifyError(formatErrorMessage(error, "读取工作区 Git 状态失败"));
      }
    } finally {
      gitLoading.value = false;
    }
  }

  async function refreshGitStashes(silent = false): Promise<void> {
    const wsId = activeWorkspaceId.value;
    if (!wsId) {
      stashes.value = [];
      return;
    }
    stashLoading.value = true;
    try {
      const res = await client.devWorkbench.gitStashes(wsId);
      if (activeWorkspaceId.value !== wsId) return;
      stashes.value = res.items;
    } catch (error) {
      if (!silent) {
        notifyError(formatErrorMessage(error, "读取 Git Stash 暂存栈失败"));
      }
    } finally {
      stashLoading.value = false;
    }
  }

  async function refreshGitLog(silent = false): Promise<void> {
    const wsId = activeWorkspaceId.value;
    if (!wsId) {
      gitCommits.value = [];
      return;
    }
    gitLogLoading.value = true;
    try {
      const res = await client.devWorkbench.gitLog(wsId, 80);
      if (activeWorkspaceId.value !== wsId) return;
      gitCommits.value = res.items;
    } catch (error) {
      if (!silent) {
        notifyError(formatErrorMessage(error, "读取 Git 提交历史拓扑失败"));
      }
    } finally {
      gitLogLoading.value = false;
    }
  }

  async function refreshGitBranches(silent = false): Promise<void> {
    const wsId = activeWorkspaceId.value;
    if (!wsId) {
      gitBranches.value = [];
      return;
    }
    gitBranchesLoading.value = true;
    try {
      const res = await client.devWorkbench.gitBranches(wsId);
      if (activeWorkspaceId.value !== wsId) return;
      gitBranches.value = res.items;
    } catch (error) {
      if (!silent) {
        notifyError(formatErrorMessage(error, "读取 Git 分支列表失败"));
      }
    } finally {
      gitBranchesLoading.value = false;
    }
  }

  async function refreshGitRemotes(silent = false): Promise<void> {
    const projId = activeProjectId.value;
    if (!projId) {
      gitRemotes.value = [];
      return;
    }
    gitRemotesLoading.value = true;
    try {
      const res = await client.devWorkbench.gitRemotes(projId);
      if (activeProjectId.value !== projId) return;
      gitRemotes.value = res.items;
    } catch (error) {
      if (!silent) {
        notifyError(formatErrorMessage(error, "读取项目 Git 远程仓库配置失败"));
      }
    } finally {
      gitRemotesLoading.value = false;
    }
  }

  function setRightActiveTab(tab: GitCollabTab): void {
    rightActiveTab.value = tab;

    if (!activeWorkspaceId.value) return;
    if (tab === "history") {
      void refreshGitLog(true);
    } else if (tab === "branches") {
      void Promise.all([refreshGitBranches(true), refreshGitRemotes(true)]);
    } else {
      void refreshGitStatus(true);
    }
  }

  function setPullRebase(value: boolean): void {
    pullRebase.value = value;
    writeStorageText(client, STORAGE_KEYS.pullRebase, String(value));
  }

  function toggleStashDrawer(): void {
    stashDrawerOpen.value = !stashDrawerOpen.value;
    if (stashDrawerOpen.value && activeWorkspaceId.value) {
      void refreshGitStashes(true);
    }
  }

  function quickOpenStashSection(): void {
    if (rightActiveTab.value !== "changes") {
      setRightActiveTab("changes");
      stashDrawerOpen.value = true;
      void refreshGitStashes(true);
      return;
    }
    toggleStashDrawer();
  }

  function applyComposerDefaultsFromProject(project: DesktopDevProject | null): void {
    const pinned = quotes.value.find((item) => item.target)?.target;
    if (!activeSessionId.value && pinned) {
      composerParams.value = { ...pinned };
      return;
    }
    if (!project) return;
    composerParams.value = {
      engine: project.defaultEngine,
      apiMode: apiMode(project),
      model: project.defaultModel ?? "",
      effort: project.defaultEffort,
      mode: project.defaultEngine === "custom" ? "plan" : project.defaultMode,
    };
  }

  async function selectSession(
    sessionId: string | null,
    sequence?: number,
    onLoaded?: () => void,
  ): Promise<void> {
    const request = ++selection;
    const workspace = activeWorkspaceId.value;
    messageTarget.value = undefined;
    sync.detach();
    sessionEvents.value = [];
    latestSequence.value = 0;
    sessionLoading.value = false;
    loadedSegment.value = undefined;
    activeSessionId.value = sessionId;
    if (activeWorkspaceId.value) {
      writeStorageMapEntry(
        client,
        STORAGE_KEYS.activeSessionMap,
        activeWorkspaceId.value,
        sessionId,
      );
    }

    if (!sessionId) {
      applyComposerDefaultsFromProject(activeProject.value);
      return;
    }

    sessionLoading.value = true;
    try {
      const detail = await client.devWorkbench.sessionDetail(sessionId);
      if (
        request !== selection ||
        activeSessionId.value !== sessionId ||
        detail.session.workspaceId !== workspace
      )
        return;
      upsertSessionInList(detail.session);
      const merged = mergeSessionEvents([], detail.events);
      loadedSegment.value = merged.events.reduce<number | undefined>(
        (last, event) => (event.kind === "segment" ? event.sequence : last),
        undefined,
      );
      sessionEvents.value = merged.events;
      latestSequence.value = Math.max(merged.latestSequence, detail.latestSequence);
      composerParams.value = {
        engine: detail.session.engine,
        apiMode: apiMode(detail.session),
        model: detail.session.model ?? "",
        effort: detail.session.effort ?? activeProject.value?.defaultEffort ?? "medium",
        mode: detail.session.engine === "custom" ? "plan" : detail.session.mode,
      };
      onLoaded?.();
      if (sequence !== undefined) messageTarget.value = { id: sessionId, sequence };
      sync.attach(sessionId);
    } catch (error) {
      if (request !== selection || activeSessionId.value !== sessionId) return;
      if (isForbiddenError(error)) {
        sessions.value = [];
        activeSessionId.value = null;
        sessionReadDenied.value = true;
      } else {
        notifyError(formatErrorMessage(error, "加载研发会话历史详情失败"));
      }
    } finally {
      if (request === selection) sessionLoading.value = false;
    }
  }

  async function refreshSessions(restoreSelection = true): Promise<void> {
    const generation = ++listing;
    restoringSession.value = false;
    const originalSelection = selection;
    const wsId = activeWorkspaceId.value;
    if (!wsId) {
      sessions.value = [];
      await selectSession(null);
      return;
    }
    try {
      restoringSession.value = restoreSelection;
      const list = await client.devWorkbench.sessions(wsId);
      if (generation !== listing || activeWorkspaceId.value !== wsId) return;
      sessionReadDenied.value = false;
      sessions.value = list;
      if (activeSessionId.value && !list.some((row) => row.id === activeSessionId.value)) {
        await selectSession(null);
        return;
      }

      if (!restoreSelection || originalSelection !== selection) return;
      const savedMap = readStorageMap(STORAGE_KEYS.activeSessionMap);
      const preferredId = activeSessionId.value ?? savedMap[wsId] ?? null;
      const target =
        (preferredId ? list.find((s) => s.id === preferredId && !s.archived) : undefined) ??
        list.find((row) => !row.archived) ??
        null;
      await selectSession(target?.id ?? null);
    } catch (error) {
      if (generation !== listing || activeWorkspaceId.value !== wsId) return;
      if (isForbiddenError(error)) {
        selection++;
        sessionLoading.value = false;
        sessionReadDenied.value = true;
        sessions.value = [];
        activeSessionId.value = null;
        sessionEvents.value = [];
      } else {
        notifyError(formatErrorMessage(error, "读取工作区研发会话列表失败"));
      }
    } finally {
      if (generation === listing) restoringSession.value = false;
    }
  }

  async function selectWorkspace(
    workspaceId: string | null,
    taskSessions?: DesktopDevSession[],
  ): Promise<void> {
    sync.detach();
    selection++;
    sessionLoading.value = false;
    messageTarget.value = undefined;
    sessions.value = [];
    activeWorkspaceId.value = workspaceId;
    activeSessionId.value = null;
    sessionEvents.value = [];
    latestSequence.value = 0;
    selectedDiffTarget.value = null;
    currentDiff.value = null;
    stashes.value = [];
    gitCommits.value = [];
    gitBranches.value = [];
    pushSetUpstream.value = false;

    if (activeProjectId.value) {
      writeStorageMapEntry(
        client,
        STORAGE_KEYS.activeWorkspaceMap,
        activeProjectId.value,
        workspaceId,
      );
    }

    if (!workspaceId) {
      gitStatus.value = null;
      sessions.value = [];
      return;
    }

    const tasks: Array<Promise<unknown>> = [refreshGitStatus(true)];
    if (taskSessions) {
      listing++;
      restoringSession.value = false;
      sessions.value = taskSessions;
    } else tasks.push(refreshSessions(true));
    if (rightActiveTab.value === "history") {
      tasks.push(refreshGitLog(true));
    } else if (rightActiveTab.value === "branches") {
      tasks.push(refreshGitBranches(true), refreshGitRemotes(true));
    }
    await loading.withLoading(() => Promise.all(tasks));
  }

  async function openTask(task: DesktopDevTask, guard?: () => void) {
    if (openingTask.value) throw new Error("正在打开任务，请稍候");
    openingTask.value = true;
    try {
      const { sessionId, workspaceId, projectId } = task;
      const original = selection;
      const version = permissionVersion;
      const [all, spaces, list] = await Promise.all([
        client.devWorkbench.projects(),
        client.devWorkbench.workspaces(projectId),
        client.devWorkbench.sessions(workspaceId),
      ]);
      if (
        !canQuote.value ||
        version !== permissionVersion ||
        original !== selection ||
        !all.some((item) => item.id === projectId) ||
        !spaces.some((item) => item.projectId === projectId && item.id === workspaceId) ||
        !list.some(
          (item) =>
            item.id === sessionId &&
            item.workspaceId === workspaceId &&
            item.projectId === projectId &&
            !item.archived,
        )
      )
        throw new Error("会话位置或权限已变化，请刷新任务中心");
      guard?.();
      projects.value = all;
      workspacesByProjectCache.value = { ...workspacesByProjectCache.value, [projectId]: spaces };
      workspaces.value = spaces;
      if (workspaceId !== activeWorkspaceId.value) {
        activeProjectId.value = projectId;
        writeStorageText(client, STORAGE_KEYS.activeProjectId, projectId);
        gitStatus.value = null;
        gitRemotes.value = [];
        connectionTestResult.value = null;
        await selectWorkspace(workspaceId, list);
      } else sessions.value = list;
      if (
        !canQuote.value ||
        version !== permissionVersion ||
        activeProjectId.value !== projectId ||
        activeWorkspaceId.value !== workspaceId ||
        !sessions.value.some((item) => item.id === sessionId && !item.archived)
      )
        throw new Error("任务所属工作区已变化，请重新选择");
      let sessionDetailLoaded = false;
      await selectSession(sessionId, task.noticeSequence || undefined, () => {
        sessionDetailLoaded =
          task.noticeSequence === undefined ||
          task.noticeSequence === 0 ||
          sessionEvents.value.some((row) => row.sequence === task.noticeSequence);
      });
      if (
        !canQuote.value ||
        activeSession.value?.id !== sessionId ||
        activeSession.value.archived ||
        !sessionDetailLoaded
      )
        throw new Error("未能打开任务对应的会话，请刷新后重试");
    } finally {
      openingTask.value = false;
    }
  }

  async function selectProject(
    projectId: string | null,
    preferredWorkspaceId?: string | null,
  ): Promise<void> {
    sync.detach();
    activeProjectId.value = projectId;
    writeStorageText(client, STORAGE_KEYS.activeProjectId, projectId);
    workspaces.value = [];
    activeWorkspaceId.value = null;
    sessions.value = [];
    activeSessionId.value = null;
    sessionEvents.value = [];
    gitStatus.value = null;
    currentDiff.value = null;
    gitRemotes.value = [];
    connectionTestResult.value = null;

    if (!projectId) return;
    applyComposerDefaultsFromProject(projects.value.find((item) => item.id === projectId) ?? null);

    try {
      await loading.withLoading(async () => {
        const wsList = await client.devWorkbench.workspaces(projectId);
        workspacesByProjectCache.value = {
          ...workspacesByProjectCache.value,
          [projectId]: wsList,
        };
        if (activeProjectId.value !== projectId) return;
        workspaces.value = wsList;

        const wsMap = readStorageMap(STORAGE_KEYS.activeWorkspaceMap);
        const savedWsId = preferredWorkspaceId ?? wsMap[projectId];
        const chosen =
          (savedWsId ? wsList.find((w) => w.id === savedWsId) : undefined) ??
          wsList.find((w) => w.isPrimary) ??
          wsList[0] ??
          null;
        await selectWorkspace(chosen?.id ?? null);
      });
    } catch (error) {
      notifyError(formatErrorMessage(error, "加载项目 Git Worktree 工作区失败"));
    }
  }

  async function refreshProjects(preferredProjectId?: string | null): Promise<void> {
    try {
      const list = await client.devWorkbench.projects();
      projects.value = list;
      const candidateId =
        preferredProjectId ??
        activeProjectId.value ??
        readStorageText(STORAGE_KEYS.activeProjectId);
      const chosen =
        (candidateId ? list.find((p) => p.id === candidateId) : undefined) ?? list[0] ?? null;
      if (chosen?.id !== activeProjectId.value || workspaces.value.length === 0) {
        await selectProject(chosen?.id ?? null);
      }
    } catch (error) {
      notifyError(formatErrorMessage(error, "加载研发项目列表失败"));
    }
  }

  async function refreshAll(): Promise<void> {
    if (!canRead.value) return;
    if (canExecuteSession.value && activeWorkspace.value?.id) {
      discovery.refresh();
    }
    await Promise.all([
      refreshEngines(true),
      refreshProjects(activeProjectId.value),
      refreshSshKeys(true),
    ]);
    if (activeWorkspaceId.value) {
      const tasks: Array<Promise<unknown>> = [
        refreshGitStatus(true),
        refreshSessions(false),
        activeSessionId.value ? sync.pull(activeSessionId.value) : Promise.resolve(),
      ];
      if (rightActiveTab.value === "history") {
        tasks.push(refreshGitLog(true));
      } else if (rightActiveTab.value === "branches") {
        tasks.push(refreshGitBranches(true), refreshGitRemotes(true));
      }
      await Promise.all(tasks);
    }
  }

  // Project Form Actions (with Git Credentials & Intent Prefill support)
  function openCreateProject(prefill?: { name?: string; rootPath?: string }): void {
    editingProject.value = null;
    const snap = createDefaultProjectDraft();
    const firstAvailableEngine =
      engines.value.find((e) => e.available && ["codex", "agy", "custom"].includes(e.engine))
        ?.engine ?? "agy";
    snap.defaultEngine = firstAvailableEngine;
    if (firstAvailableEngine === "custom") snap.defaultApiMode = "direct";
    if (prefill?.name) snap.name = prefill.name;
    if (prefill?.rootPath) snap.rootPath = prefill.rootPath;
    projectInitialSnapshot.value = { ...snap };
    projectDraft.value = { ...snap };
    projectErrors.value = {};
    projectModalOpen.value = true;
    void refreshSshKeys(true);
  }

  function openEditProject(project?: DesktopDevProject | null): void {
    const target = project ?? activeProject.value;
    if (!target) return;
    editingProject.value = target;
    const snap: ProjectFormDraft = {
      name: target.name,
      rootPath: target.rootPath,
      defaultEngine: target.defaultEngine,
      defaultApiMode: apiMode(target),
      defaultModel: target.defaultModel ?? "",
      defaultEffort: target.defaultEffort,
      defaultMode: target.defaultMode,
      apiKeySecretReference: target.apiKeySecretReference ?? "",
      gitAuthMode: target.gitAuthMode ?? "default",
      gitSshKeyName: target.gitSshKeyName ?? "",
      gitSecretReference: target.gitSecretReference ?? "",
    };
    projectInitialSnapshot.value = { ...snap };
    projectDraft.value = { ...snap };
    projectErrors.value = {};
    projectModalOpen.value = true;
    void refreshSshKeys(true);
  }

  function resetProjectForm(): void {
    projectDraft.value = { ...projectInitialSnapshot.value };
    projectErrors.value = {};
  }

  function closeProjectForm(): void {
    if (projectSaving.value) return;
    projectModalOpen.value = false;
  }

  async function submitProjectForm(): Promise<boolean> {
    if (projectSaving.value) return false;
    const check = validateProjectDraft(projectDraft.value);
    projectErrors.value = check.errors;
    if (!check.valid) {
      void feedback.tip.warning(Object.values(check.errors).filter(Boolean).join("\n"));
      return false;
    }

    projectSaving.value = true;
    try {
      if (editingProject.value) {
        const payload = buildUpdateProjectPayload(projectDraft.value, editingProject.value.version);
        const updated = await client.devWorkbench.updateProject(editingProject.value.id, payload);
        projectModalOpen.value = false;
        notifySuccess(`项目「${updated.name}」配置已更新`);
        await refreshProjects(updated.id);
        await selectProject(updated.id, activeWorkspaceId.value);
      } else {
        const payload = buildCreateProjectPayload(projectDraft.value);
        const created = await client.devWorkbench.createProject(payload);
        projectModalOpen.value = false;
        notifySuccess(`已绑定研发项目「${created.name}」`);
        await refreshProjects(created.id);
      }
      return true;
    } catch (error) {
      if (isConflictError(error)) {
        notifyError(formatErrorMessage(error, "项目配置发生并发或目录冲突，已刷新最新数据"));
        await refreshProjects(editingProject.value?.id ?? activeProjectId.value);
      } else {
        notifyError(formatErrorMessage(error, "保存研发项目失败"));
      }
      return false;
    } finally {
      projectSaving.value = false;
    }
  }

  function requestDeleteProject(project: DesktopDevProject): void {
    deletingProject.value = project;
  }

  async function confirmDeleteProject(): Promise<void> {
    const target = deletingProject.value;
    if (!target || projectSaving.value) return;
    projectSaving.value = true;
    try {
      await client.devWorkbench.deleteProject(target.id);
      deletingProject.value = null;
      const nextCache = { ...workspacesByProjectCache.value };
      delete nextCache[target.id];
      workspacesByProjectCache.value = nextCache;
      notifySuccess(`已移除研发项目「${target.name}」及其托管 Worktree`);
      if (activeProjectId.value === target.id) {
        activeProjectId.value = null;
      }
      await refreshProjects(null);
    } catch (error) {
      notifyError(formatErrorMessage(error, "删除研发项目失败"));
    } finally {
      projectSaving.value = false;
    }
  }

  // Parallel Git Worktree Form Actions
  function openCreateWorkspace(): void {
    if (!activeProject.value) return;
    const snap = createDefaultWorkspaceDraft();
    workspaceInitialSnapshot.value = { ...snap };
    workspaceDraft.value = { ...snap };
    workspaceErrors.value = {};
    workspaceModalOpen.value = true;
  }

  function resetWorkspaceForm(): void {
    workspaceDraft.value = { ...workspaceInitialSnapshot.value };
    workspaceErrors.value = {};
  }

  function closeWorkspaceForm(): void {
    if (workspaceSaving.value) return;
    workspaceModalOpen.value = false;
  }

  async function submitWorkspaceForm(): Promise<void> {
    const project = activeProject.value;
    if (!project || workspaceSaving.value) return;
    const check = validateWorkspaceDraft(workspaceDraft.value);
    workspaceErrors.value = check.errors;
    if (!check.valid) {
      void feedback.tip.warning(Object.values(check.errors).filter(Boolean).join("\n"));
      return;
    }

    workspaceSaving.value = true;
    try {
      const payload = buildCreateWorkspacePayload(workspaceDraft.value);
      const created = await client.devWorkbench.createWorkspace(project.id, payload);
      workspaceModalOpen.value = false;
      const nextList = [...workspaces.value, created];
      workspaces.value = nextList;
      workspacesByProjectCache.value = {
        ...workspacesByProjectCache.value,
        [project.id]: nextList,
      };
      notifySuccess(`已切出并行隔离 Worktree 分支「${created.branchName}」`);
      void refreshProjects(project.id);
      await selectWorkspace(created.id);
    } catch (error) {
      notifyError(formatErrorMessage(error, "创建并行 Git Worktree 失败"));
    } finally {
      workspaceSaving.value = false;
    }
  }

  function requestDeleteWorkspace(ws: DesktopDevWorkspace): void {
    if (ws.isPrimary) return;
    deletingWorkspace.value = ws;
  }

  async function confirmDeleteWorkspace(): Promise<void> {
    const target = deletingWorkspace.value;
    if (!target || target.isPrimary || workspaceSaving.value) return;
    workspaceSaving.value = true;
    try {
      await client.devWorkbench.deleteWorkspace(target.id);
      deletingWorkspace.value = null;
      const nextList = workspaces.value.filter((item) => item.id !== target.id);
      workspaces.value = nextList;
      if (activeProjectId.value) {
        workspacesByProjectCache.value = {
          ...workspacesByProjectCache.value,
          [activeProjectId.value]: nextList,
        };
      }
      notifySuccess(`已清理隔离 Worktree「${target.name}」`);
      if (activeWorkspaceId.value === target.id) {
        const primary = workspaces.value.find((w) => w.isPrimary) ?? workspaces.value[0] ?? null;
        await selectWorkspace(primary?.id ?? null);
      }
      if (activeProjectId.value) {
        void refreshProjects(activeProjectId.value);
      }
    } catch (error) {
      notifyError(formatErrorMessage(error, "移除隔离 Worktree 失败"));
    } finally {
      workspaceSaving.value = false;
    }
  }

  // Session & Streaming Turn Actions
  function hasNewDraft() {
    return (
      promptDraft.hasNewDraft() ||
      quotes.hasNewDraft() ||
      knowledge.hasNewDraft() ||
      sources.hasNewDraft() ||
      attachments.hasNewDraft()
    );
  }
  async function submitSegment(item: SegmentHandoff) {
    if (!canQuote.value || sessionLoading.value || sessionRunning.value || sendingTurn.value)
      throw new Error("会话状态已变化，请重新打开");
    const id = item.reference.sessionId;
    if (
      promptDraft.value ||
      attachments.value.length ||
      quotes.value.length ||
      sources.value.length ||
      knowledge.value
    )
      throw new Error("当前会话有未发送的草稿，请先发送或清空。也可以选择交接到新会话");
    const input = segmentRequest(item, activeSession.value, canCustom.value, latestSequence.value);
    const scope = "handoff:" + id;
    const { clientRequestId } = submissions.prepare(scope, input, input.expectedSequence);
    const selected = selection;
    const result = await client.devWorkbench.handoffSession(id, { ...input, clientRequestId });
    submissions.clear(scope, clientRequestId);
    if (selected !== selection || activeSessionId.value !== id) return;
    mcpTool.value = undefined;
    browserEnabled.value = false;
    upsertSessionInList(result);
    await selectSession(id);
  }
  async function stageHandoff(item: Handoff) {
    if (
      !canQuote.value ||
      sessionRunning.value ||
      sendingTurn.value ||
      !canStageHandoff(item, activeSession.value, canCustom.value)
    )
      return;
    if (hasNewDraft()) {
      notifyError("当前工作区已有新会话草稿，请先发送或清空该草稿");
      return;
    }
    const workspace = activeWorkspaceId.value;
    const expected = selection + 1;
    await selectSession(null);
    if (
      expected !== selection ||
      workspace !== activeWorkspaceId.value ||
      activeSessionId.value ||
      hasNewDraft() ||
      !canQuote.value ||
      (item.destination === "custom" && !canCustom.value)
    )
      return;
    composerParams.value = { ...item.target };
    quotes.value = [item];
    notifySuccess("交接片段已放入新会话，请填写指令并核对接收方后发送");
  }
  async function startNewSessionDraft(overrideEngine?: EngineRoute): Promise<void> {
    await selectSession(null);
    if (overrideEngine && !quotes.value.some((item) => item.target)) {
      composerParams.value = selectRoute(overrideEngine);
      browserEnabled.value = false;
      mcpTool.value = undefined;
    }
  }

  async function onDispatched(updated: DesktopDevSession) {
    upsertSessionInList(updated);
    sync.announce(updated.id);
    await sync.pull(updated.id);
  }
  const goal = useSessionGoal(
    client.devWorkbench,
    activeSessionId,
    canGoal,
    onDispatched,
    notifyError,
  );
  const queue = useTurnQueue(
    client.devWorkbench,
    activeSessionId,
    canExecuteSession,
    onDispatched,
    notifyError,
  );

  // 复用待发列表原有的定期快照。其他窗口或设备启动的轮次也能从空闲状态补齐。
  watch(queue.current, (snapshot) => {
    if (
      snapshot &&
      !sessionLoading.value &&
      !sessionRunning.value &&
      (snapshot.latestSequence > latestSequence.value || isSessionActive(snapshot.status))
    )
      sync.schedule();
  });

  const compactTarget = ref<{ sessionId: string; title: string; sequence: number } | null>(null);
  function requestCompaction() {
    const session = activeSession.value;
    if (
      !session?.externalSessionId ||
      sessionRunning.value ||
      !canExecuteSession.value ||
      sendingTurn.value ||
      queue.current.value?.items.length ||
      attachments.value.length ||
      quotes.value.length ||
      knowledge.value ||
      sources.value.length ||
      composerParams.value.projectKey ||
      latestSequence.value < 1
    )
      return;
    compactTarget.value = {
      sessionId: session.id,
      title: session.title,
      sequence: latestSequence.value,
    };
  }
  async function confirmCompaction() {
    const target = compactTarget.value;
    if (!target || sendingTurn.value) return;
    if (
      target.sessionId !== activeSessionId.value ||
      target.sequence !== latestSequence.value ||
      sessionRunning.value ||
      !canExecuteSession.value ||
      queue.current.value?.items.length ||
      attachments.value.length ||
      quotes.value.length ||
      knowledge.value ||
      sources.value.length ||
      composerParams.value.projectKey
    ) {
      compactTarget.value = null;
      notifyError("会话已变化，请核对最新上下文后再压缩");
      return;
    }
    const id = target.sessionId;
    const scope = `compact:${id}:${target.sequence}`;
    const { clientRequestId } = submissions.prepare(scope, { prompt: "/compact" }, target.sequence);
    sendingTurn.value = true;
    try {
      const updated = await client.devWorkbench.compactSession(
        id,
        clientRequestId,
        target.sequence,
      );
      submissions.clear(scope, clientRequestId);
      await onDispatched(updated);
    } catch (error) {
      if (activeSessionId.value === id) await sync.pull(id);
      notifyError(formatErrorMessage(error, "未能确认压缩请求，请核对最新会话"));
    } finally {
      sendingTurn.value = false;
      compactTarget.value = null;
    }
  }
  const historyOpen = ref(false);
  async function openLinkedSession(session: DesktopDevSession) {
    historyOpen.value = false;
    if (session.workspaceId !== activeWorkspaceId.value || !canExecuteSession.value) return;
    upsertSessionInList(session);
    await selectSession(session.id);
  }
  async function sendPrompt(enqueue = false): Promise<void> {
    const ws = activeWorkspace.value;
    const draft = promptDraft.value;
    const prompt = userMessage(draft, composerParams.value);
    if (
      !ws ||
      !prompt.trim() ||
      sendingTurn.value ||
      activeSession.value?.archived ||
      (!enqueue && sessionRunning.value) ||
      !canExecuteSession.value ||
      queue.busy.value
    ) {
      return;
    }

    const params = composerParams.value;
    const selectedTool = mcpTool.value;
    if (
      routeOf(params) === "direct" &&
      (selectedTool ||
        browserEnabled.value ||
        params.workspaceTools ||
        params.serviceTier ||
        knowledge.value ||
        sources.value.length ||
        attachments.value.length ||
        quotes.value.length ||
        loadedSegment.value)
    ) {
      notifyError(
        tAgent(
          "API 直连只接受本轮文本，请移除附加内容。",
          "Direct API accepts only this message. Remove other context.",
        ),
      );
      return;
    }
    if (
      selectedTool &&
      (!canMcp.value ||
        enqueue ||
        params.projectKey ||
        browserEnabled.value ||
        params.engine === "custom" ||
        params.mode === "auto" ||
        prompt === "/compact")
    ) {
      notifyError("项目 MCP 工具仅支持本机引擎的直接对话，请关闭自动模式和浏览器");
      return;
    }
    if (
      browserEnabled.value &&
      (!canUseBrowser.value ||
        enqueue ||
        params.projectKey ||
        (params.engine === "custom" &&
          (!discovery.selected.value?.workspaceTools ||
            params.workspaceTools ||
            params.mode !== "plan")) ||
        params.mode === "auto" ||
        prompt === "/compact")
    ) {
      notifyError(
        "请直接发送预览请求。自定义 AI 需选择支持工具的模型，使用计划模式并关闭工作区工具",
      );
      return;
    }
    if (params.engine === "custom" && (!canCustom.value || params.projectKey)) {
      notifyError("自定义 AI 未授权，请刷新权限");
      return;
    }
    if (
      loadingConversation.value ||
      discovery.issue.value ||
      (params.projectKey && !activeProject.value?.apiKeySecretReference)
    )
      return;
    if (
      params.workspaceTools &&
      (!canWorkspaceTools.value ||
        (params.mode === "accept-edits" && !canWorkspaceEdit.value) ||
        params.engine !== "custom" ||
        !discovery.selected.value?.workspaceTools)
    ) {
      notifyError("模型或权限已变化，请重新确认本轮工具");
      return;
    }
    const reviewed = knowledge.value;
    if (
      reviewed &&
      (!canKnowledge.value ||
        params.projectKey ||
        prompt === "/compact" ||
        reviewed.selection.projectId !== ws.projectId ||
        reviewed.selection.engine !== params.engine ||
        reviewed.selection.model !== discovery.selected.value?.id)
    ) {
      notifyError("请移除知识或重新核对接收模型");
      return;
    }
    const attached = sources.value;
    const excerpts = quotes.value;
    const files = attachments.value;
    if (files.length) {
      if (!canQuote.value || params.projectKey || prompt === "/compact") {
        notifyError("附件需要所选引擎支持普通对话，请先移除附件");
        return;
      }
      const issue = checkAttachments(
        files,
        params.engine,
        discovery.selected.value?.id,
        discovery.selected.value?.inputs,
        knowledgeSize(reviewed?.items) +
          quoteSize(excerpts) +
          attached.reduce((sum, item) => sum + item.size, 0),
      );
      if (issue) {
        notifyError(issue);
        return;
      }
    }
    if (
      excerpts.length &&
      (!canQuote.value ||
        params.projectKey ||
        prompt === "/compact" ||
        excerpts.some(
          (item) =>
            item.destination !== params.engine ||
            (item.target && item.target.model !== discovery.selected.value?.id),
        ))
    ) {
      notifyError("接收方已变化，请重新确认摘录和目标模型");
      return;
    }
    if (
      knowledgeSize(reviewed?.items) +
        quoteSize(excerpts) +
        attached.reduce((sum, item) => sum + item.size, 0) >
      32000
    ) {
      notifyError("引用合计超过 32000 个字符");
      return;
    }
    if (attached.length && (!canReference.value || params.projectKey || prompt === "/compact")) {
      notifyError("工作区引用需要所选引擎支持普通对话，请先移除引用");
      return;
    }
    if (prompt.length > 64_000) {
      notifyError("单轮指令最多 64000 个字符，请缩短后再发送");
      return;
    }
    sendingTurn.value = true;
    const native = !params.projectKey;
    const normalizedModel = native ? discovery.selected.value!.id : params.model.trim() || null;
    const protocol =
      native && params.serviceTier ? { native, serviceTier: params.serviceTier } : { native };
    const currentId = activeSessionId.value;
    const scope = currentId
      ? `${enqueue ? "queue" : "session"}:${currentId}`
      : `workspace:${ws.id}`;
    const options = {
      ...(currentId && loadedSegment.value ? { segment: loadedSegment.value } : {}),
      ...protocol,
      ...(reviewed ? { knowledge: reviewed.selection } : {}),
      ...(params.workspaceTools ? { workspaceTools: true as const } : {}),
      ...(selectedTool
        ? { mcpTool: { name: selectedTool.name, revision: selectedTool.revision } }
        : {}),
      ...(browserEnabled.value ? { browserPreview: true as const } : {}),
      ...(files.length ? { attachments: attachmentReferences(files) } : {}),
      ...(excerpts.length ? { quotes: excerpts.map((item) => item.reference) } : {}),
      ...(attached.length ? { references: attached.map((item) => item.reference) } : {}),
      model: normalizedModel,
      ...(params.engine === "custom"
        ? { apiMode: params.apiMode }
        : !native || discovery.selected.value?.efforts.includes(params.effort)
          ? { effort: params.effort }
          : {}),
      mode: params.mode,
    };
    const input = currentId
      ? { ...options, prompt }
      : { ...options, engine: params.engine, initialPrompt: prompt };
    let requestId: string | undefined;
    try {
      const { clientRequestId, expectedSequence } = submissions.prepare(
        scope,
        input,
        currentId ? latestSequence.value : undefined,
      );
      requestId = clientRequestId;
      if (enqueue) {
        if (!currentId || !(await queue.enqueue({ ...options, prompt, clientRequestId }))) return;
        submissions.clear(scope, clientRequestId);
        if (currentId !== activeSessionId.value) return;
        mcpTool.value = undefined;
        browserEnabled.value = false;
        if (composerParams.value === params)
          composerParams.value = {
            ...params,
            mode: params.engine === "custom" ? "plan" : params.mode,
            workspaceTools: false,
            serviceTier: undefined,
          };
        if (attachments.value === files) attachments.value = [];
        if (knowledge.value === reviewed) knowledge.value = undefined;
        if (quotes.value === excerpts) quotes.value = [];
        if (sources.value === attached) sources.value = [];
        if (promptDraft.value === draft) promptDraft.value = "";
        return;
      }
      if (!currentId) {
        const created = await client.devWorkbench.createSession(ws.id, {
          ...options,
          engine: params.engine,
          initialPrompt: prompt,
          clientRequestId,
        });
        submissions.clear(scope, clientRequestId);
        if (ws.id !== activeWorkspace.value?.id || activeSessionId.value) return;
        mcpTool.value = undefined;
        browserEnabled.value = false;
        if (composerParams.value === params)
          composerParams.value = {
            ...params,
            mode: params.engine === "custom" ? "plan" : params.mode,
            workspaceTools: false,
            serviceTier: undefined,
          };
        if (attachments.value === files) attachments.value = [];
        if (knowledge.value === reviewed) knowledge.value = undefined;
        if (quotes.value === excerpts) quotes.value = [];
        if (sources.value === attached) sources.value = [];
        if (promptDraft.value === draft) promptDraft.value = "";
        ++selection;
        sessions.value = [created, ...sessions.value.filter((s) => s.id !== created.id)];
        loadedSegment.value = undefined;
        activeSessionId.value = created.id;
        void refreshSessions(false);
        writeStorageMapEntry(client, STORAGE_KEYS.activeSessionMap, ws.id, created.id);
        sessionEvents.value = [];
        latestSequence.value = 0;
        sync.attach(created.id);
        await sync.pull(created.id);
      } else {
        const updated = await client.devWorkbench.sendTurn(currentId, {
          ...options,
          prompt,
          clientRequestId,
          expectedSequence,
        });
        submissions.clear(scope, clientRequestId);
        if (currentId !== activeSessionId.value) return;
        mcpTool.value = undefined;
        browserEnabled.value = false;
        if (composerParams.value === params)
          composerParams.value = {
            ...params,
            mode: params.engine === "custom" ? "plan" : params.mode,
            workspaceTools: false,
            serviceTier: undefined,
          };
        if (attachments.value === files) attachments.value = [];
        if (knowledge.value === reviewed) knowledge.value = undefined;
        if (quotes.value === excerpts) quotes.value = [];
        if (sources.value === attached) sources.value = [];
        if (promptDraft.value === draft) promptDraft.value = "";
        void refreshSessions(false);
        await onDispatched(updated);
      }
    } catch (error) {
      if (isConflictError(error) && requestId) {
        submissions.clear(scope, requestId);
        if (currentId && activeSessionId.value === currentId) await sync.pull(currentId);
      }
      notifyError(formatErrorMessage(error, "发送研发会话指令失败"));
    } finally {
      sendingTurn.value = false;
    }
  }

  async function answerInput(inputId: string, answers: string[][]): Promise<void> {
    const sessionId = activeSessionId.value;
    if (!sessionId || !canExecuteSession.value || answering.value || !sessionRunning.value) return;
    if (activeSession.value?.engine === "custom" && !canWorkspaceTools.value) return;
    answering.value = true;
    try {
      const updated = await client.devWorkbench.answerInput(sessionId, inputId, answers);
      if (activeSessionId.value === sessionId) upsertSessionInList(updated);
    } catch (error) {
      notifyError(
        isConflictError(error) ? "问题已失效，请核对最新会话" : "未能确认回答，请核对会话后重试",
      );
    } finally {
      if (activeSessionId.value === sessionId) await sync.pull(sessionId);
      answering.value = false;
    }
  }

  async function steerTurn(turnId: string): Promise<void> {
    if (knowledge.value || attachments.value.length || sources.value.length || quotes.value.length)
      return;
    const sessionId = activeSessionId.value;
    const prompt = promptDraft.value.trim();
    if (
      !sessionId ||
      !prompt ||
      !canExecuteSession.value ||
      !sessionRunning.value ||
      sendingTurn.value ||
      interrupting.value ||
      waitingApproval.value
    )
      return;
    const scope = `steer:${sessionId}:${turnId}`;
    sendingTurn.value = true;
    try {
      const { clientRequestId } = submissions.prepare(scope, { prompt });
      const updated = await client.devWorkbench.steerTurn(
        sessionId,
        turnId,
        clientRequestId,
        prompt,
      );
      submissions.clear(scope, clientRequestId);
      if (activeSessionId.value !== sessionId) return;
      upsertSessionInList(updated);
      if (promptDraft.value.trim() === prompt) promptDraft.value = "";
    } catch (error) {
      notifyError(formatErrorMessage(error, "追加指令未得到确认，请核对当前轮次"));
    } finally {
      if (activeSessionId.value === sessionId) await sync.pull(sessionId);
      sendingTurn.value = false;
    }
  }

  async function interruptCurrentTurn(): Promise<void> {
    const current = activeSession.value;
    if (!current || interrupting.value || !canExecuteSession.value) return;
    interrupting.value = true;
    try {
      const updated = await client.devWorkbench.interruptSession(current.id);
      upsertSessionInList(updated);
      sync.announce(current.id);
      await sync.pull(current.id);
      void refreshGitStatus(true);
      notifySuccess("已中断当前活动推理轮次");
    } catch (error) {
      if (isConflictError(error)) await sync.pull(current.id);
      notifyError(formatErrorMessage(error, "中断会话轮次失败"));
    } finally {
      interrupting.value = false;
    }
  }

  function endSessionBrowser(report?: DesktopDevBrowserReport, message?: string) {
    if (!sessionBrowser.value) return;
    sessionBrowser.value = undefined;
    if (!canUseBrowser.value) return;
    browserReport.value = report;
    if (message) notifyError(message);
  }

  async function approveBrowser(approvalId: string, plan: DesktopDevBrowserPlan, live = false) {
    const session = activeSession.value;
    const workspaceId = activeWorkspaceId.value;
    if (
      !workspaceId ||
      sessionBrowser.value ||
      !canUseBrowser.value ||
      approving.value ||
      !isSessionWaitingApproval(session) ||
      session.pendingApproval.approvalId !== approvalId ||
      session.pendingApproval.kind !== "browser-preview"
    )
      return;
    const context = browserContext;
    approving.value = true;
    try {
      if (live) {
        const api: Pick<DesktopDevWorkbench, "liveBrowser"> = {
          liveBrowser: (workspace, id, command) =>
            client.devWorkbench.liveSessionBrowser(session.id, workspace, id, command),
        };
        const first = await api.liveBrowser(workspaceId, approvalId, { kind: "start", plan });
        if (context !== browserContext || !canUseBrowser.value) {
          void api
            .liveBrowser(workspaceId, approvalId, {
              kind: "stop",
              controlId: first.controlId,
              sequence: first.sequence,
            })
            .catch(() => undefined);
          return;
        }
        sessionBrowser.value = { api, workspaceId, id: approvalId, first, plan };
        return;
      }
      const result = await client.devWorkbench.approveBrowser(session.id, approvalId, plan);
      if (context !== browserContext || !canUseBrowser.value) return;
      browserReport.value = result.report;
      if (result.session.latestSequence >= latestSequence.value)
        upsertSessionInList(result.session);
    } catch (error) {
      if (context === browserContext)
        notifyError(formatErrorMessage(error, "未取得完整报告，请核对实际操作结果，避免重复提交"));
    } finally {
      approving.value = false;
      if (context === browserContext && canUseBrowser.value) await sync.pull(session.id);
    }
  }

  async function submitApproval(
    approved: boolean,
    reason?: string,
    editRevision?: string,
    task?: { revision: string; shareOutput: boolean },
    expectedApprovalId?: string,
    choice?: KnowledgeDecision | DocumentDecision,
  ): Promise<void> {
    const current = activeSession.value;
    if (!isSessionWaitingApproval(current) || approving.value || !canApproveSession.value) {
      return;
    }
    const approvalId = current.pendingApproval.approvalId;
    if (expectedApprovalId && expectedApprovalId !== approvalId) {
      notifyError("审批已变化，请重新核对当前申请");
      return;
    }
    const decision = choice && "ids" in choice ? choice : undefined;
    const documentDecision = choice && "withhold" in choice ? choice : undefined;
    if (!!documentDecision !== (approved && current.pendingApproval.kind === "workspace-document"))
      return;
    if (
      documentDecision &&
      (!expectedApprovalId ||
        !windowVisible.value ||
        !canQuote.value ||
        current.workspaceId !== documentDecision.workspaceId ||
        activeWorkspaceId.value !== documentDecision.workspaceId ||
        current.model !== documentDecision.model ||
        current.engine !== "custom" ||
        !current.pendingApproval.command)
    )
      return;
    if (!!decision !== (approved && current.pendingApproval.kind === "workspace-knowledge")) return;
    if (
      decision &&
      (!expectedApprovalId ||
        !canKnowledge.value ||
        current.model !== decision.model ||
        current.engine !== "custom" ||
        !current.pendingApproval.command)
    )
      return;
    const mcp = approved && current.pendingApproval.kind === "project-mcp";
    if (mcp && (!expectedApprovalId || !canMcp.value || !current.pendingApproval.command)) return;
    if (approved && current.pendingApproval.kind === "browser-preview") return;
    if (approved && current.engine === "custom" && !canWorkspaceTools.value) return;
    const output = current.pendingApproval.kind === "workspace-output";
    const isTask = current.pendingApproval.kind === "workspace-run" || output;
    if (!!task !== (isTask && approved) || (task?.shareOutput && !output)) return;
    const edit = current.pendingApproval.kind === "workspace-edit";
    if (
      (editRevision && (!approved || !edit)) ||
      (edit && approved && (!editRevision || !canWorkspaceEdit.value))
    )
      return;
    approving.value = true;
    try {
      const trimmedReason = reason?.trim() ? reason.trim() : undefined;
      const updated = documentDecision
        ? await client.devWorkbench.approveDocument(current.id, approvalId, documentDecision)
        : decision
          ? await client.devWorkbench.approveKnowledge(current.id, approvalId, decision)
          : mcp
            ? await client.devWorkbench.approveMcp(current.id, approvalId)
            : await client.devWorkbench.approveAction(
                current.id,
                approvalId,
                approved,
                trimmedReason,
                editRevision,
                task,
              );
      upsertSessionInList(updated);
      notifySuccess(
        approved ? (edit ? "已提交批准，请查看文件写入结果" : "已批准本次操作") : "已拒绝本次操作",
      );
      await sync.pull(current.id);
      if (!sessionRunning.value) void refreshGitStatus(true);
    } catch (error) {
      if (isConflictError(error)) await sync.pull(current.id);
      notifyError(formatErrorMessage(error, "提交审批裁决失败"));
    } finally {
      approving.value = false;
    }
  }

  // Git Staging, Diff, Discard & Commit Actions
  function selectGitFile(item: CategorizedGitFile): void {
    const nextTarget: SelectedDiffTarget = {
      path: item.path,
      staged: item.stagedQuery,
      section: item.section,
    };
    selectedDiffTarget.value = nextTarget;
    void loadDiffForTarget(nextTarget);
  }

  async function stagePaths(paths: string[], unstage = false): Promise<void> {
    const wsId = activeWorkspaceId.value;
    if (!paths.length || committing.value || !wsId || gitActionBusy.value || !canWriteGit.value)
      return;
    gitActionBusy.value = true;
    try {
      await stageSelection(
        client.devWorkbench,
        wsId,
        paths,
        unstage,
        () => activeWorkspaceId.value === wsId && canWriteGit.value,
        (status) => applyGitStatusSnapshot(status, wsId),
      );
    } catch (error) {
      notifyError(formatErrorMessage(error, unstage ? "取消暂存失败" : "暂存文件失败"));
      if (activeWorkspaceId.value === wsId) await refreshGitStatus(true);
    } finally {
      gitActionBusy.value = false;
    }
  }

  async function stageAllFiles(unstage = false): Promise<void> {
    const wsId = activeWorkspaceId.value;
    if (!wsId || gitActionBusy.value || !canWriteGit.value) return;
    gitActionBusy.value = true;
    try {
      const status = await client.devWorkbench.gitStage(wsId, {
        all: true,
        unstage,
      });
      if (activeWorkspaceId.value === wsId) {
        applyGitStatusSnapshot(status, wsId);
      }
    } catch (error) {
      notifyError(formatErrorMessage(error, unstage ? "全部取消暂存失败" : "全量暂存失败"));
    } finally {
      gitActionBusy.value = false;
    }
  }

  function requestDiscardSingle(item: CategorizedGitFile): void {
    const isUntracked = item.section === "untracked";
    discardTarget.value = {
      mode: "single",
      path: item.path,
      includeUntracked: isUntracked,
      title: isUntracked ? "清理未跟踪新文件" : "放弃文件本地修改",
      description: isUntracked
        ? `确认永久删除工作区未跟踪文件「${item.path}」？此操作不可撤销。`
        : `确认放弃「${item.path}」在当前工作树中的未提交修改并还原至 HEAD？此操作不可撤销。`,
    };
  }

  function requestDiscardAll(): void {
    const hasUntracked = categorizedGit.value.untrackedFiles.length > 0;
    discardTarget.value = {
      mode: "all",
      includeUntracked: hasUntracked,
      title: "放弃当前工作区全部修改",
      description: hasUntracked
        ? "确认重置当前 Worktree 全部已修改文件并清理所有未跟踪新文件？此操作不可恢复。"
        : "确认重置当前 Worktree 全部未提交修改并还原至最新 HEAD？此操作不可恢复。",
    };
  }

  async function confirmDiscard(): Promise<void> {
    const target = discardTarget.value;
    const wsId = activeWorkspaceId.value;
    if (!target || !wsId || gitActionBusy.value || !canWriteGit.value) return;
    gitActionBusy.value = true;
    try {
      let nextStatus: DesktopDevGitStatus | null = null;
      if (target.mode === "all") {
        nextStatus = await client.devWorkbench.gitDiscard(wsId, {
          all: true,
          includeUntracked: target.includeUntracked,
        });
      } else if (target.path) {
        nextStatus = await client.devWorkbench.gitDiscard(wsId, {
          paths: [target.path],
          includeUntracked: target.includeUntracked,
        });
      }
      discardTarget.value = null;
      notifySuccess("已放弃指定的本地未提交变更");
      if (nextStatus && activeWorkspaceId.value === wsId) {
        applyGitStatusSnapshot(nextStatus, wsId);
      } else {
        await refreshGitStatus(true);
      }
    } catch (error) {
      notifyError(formatErrorMessage(error, "放弃工作区变更失败"));
    } finally {
      gitActionBusy.value = false;
    }
  }

  async function commitWorkspaceChanges(): Promise<void> {
    const wsId = activeWorkspaceId.value;
    if (!wsId || committing.value || gitActionBusy.value || !canWriteGit.value) return;
    const groups = categorizedGit.value;
    committing.value = true;
    try {
      const res = await commitSelection(
        client.devWorkbench,
        wsId,
        groups,
        commitMessage.value,
        autoStageAll.value,
        () => activeWorkspaceId.value === wsId && canWriteGit.value,
      );
      if (activeWorkspaceId.value !== wsId) return;
      commitMessage.value = "";
      notifySuccess(
        `已提交至 ${res.branchName ?? activeWorkspace.value?.branchName ?? "当前分支"} (${shortSha(res.commitSha)})`,
      );
      await refreshGitStatus(true);
    } catch (error) {
      notifyError(formatErrorMessage(error, "执行 Git Commit 提交失败"));
    } finally {
      committing.value = false;
    }
  }

  // Git Remote Sync Actions (Fetch / Pull / Push)
  async function runGitFetch(): Promise<void> {
    const wsId = activeWorkspaceId.value;
    if (!wsId || syncingOp.value || gitActionBusy.value || !canWriteGit.value) return;
    syncingOp.value = "fetch";
    try {
      const input = deriveGitFetchInput(gitStatus.value, preferredRemoteName.value, true);
      const res = await client.devWorkbench.gitFetch(wsId, input);
      if (activeWorkspaceId.value === wsId) {
        applyGitStatusSnapshot(res.status, wsId);
      }
      if (rightActiveTab.value === "history") void refreshGitLog(true);
      if (rightActiveTab.value === "branches") void refreshGitBranches(true);
      notifySuccess(res.summary || `已从 ${res.remoteName} 同步最新远程引用`);
    } catch (error) {
      notifyError(formatErrorMessage(error, "执行 Git Fetch 失败"));
    } finally {
      syncingOp.value = null;
    }
  }

  async function runGitPull(): Promise<void> {
    const wsId = activeWorkspaceId.value;
    if (!wsId || syncingOp.value || gitActionBusy.value || !canWriteGit.value) return;
    syncingOp.value = "pull";
    try {
      const input = deriveGitPullInput(
        gitStatus.value,
        pullRebase.value,
        preferredRemoteName.value,
      );
      const res = await client.devWorkbench.gitPull(wsId, input);
      if (activeWorkspaceId.value === wsId) {
        applyGitStatusSnapshot(res.status, wsId);
      }
      if (rightActiveTab.value === "history") void refreshGitLog(true);
      if (rightActiveTab.value === "branches") void refreshGitBranches(true);
      notifySuccess(res.summary || `已从 ${res.remoteName} 拉取更新`);
    } catch (error) {
      notifyError(formatErrorMessage(error, "执行 Git Pull 拉取失败"));
    } finally {
      syncingOp.value = null;
    }
  }

  async function runGitPush(): Promise<void> {
    const wsId = activeWorkspaceId.value;
    if (!wsId || syncingOp.value || gitActionBusy.value || !canWriteGit.value) return;
    syncingOp.value = "push";
    try {
      const input = deriveGitPushInput(
        gitStatus.value,
        pushSetUpstream.value,
        preferredRemoteName.value,
      );
      const res = await client.devWorkbench.gitPush(wsId, input);
      if (activeWorkspaceId.value === wsId) {
        applyGitStatusSnapshot(res.status, wsId);
        if (!shouldAutoSetUpstream(res.status)) {
          pushSetUpstream.value = false;
        }
      }
      if (rightActiveTab.value === "history") void refreshGitLog(true);
      if (rightActiveTab.value === "branches") void refreshGitBranches(true);
      notifySuccess(res.summary || `已推送至 ${res.remoteName}`);
    } catch (error) {
      notifyError(formatErrorMessage(error, "执行 Git Push 推送失败"));
    } finally {
      syncingOp.value = null;
    }
  }

  // Git Stash Actions
  async function pushStash(payload: { message: string; includeUntracked: boolean }): Promise<void> {
    const wsId = activeWorkspaceId.value;
    if (!wsId || gitActionBusy.value || !canWriteGit.value) return;
    gitActionBusy.value = true;
    try {
      const res = await client.devWorkbench.gitStashPush(wsId, {
        message: payload.message || null,
        includeUntracked: payload.includeUntracked,
      });
      stashes.value = res.items;
      stashDrawerOpen.value = true;
      notifySuccess("已将当前未提交修改压入 Stash 暂存栈");
      await refreshGitStatus(true);
    } catch (error) {
      notifyError(formatErrorMessage(error, "压入 Git Stash 暂存栈失败"));
    } finally {
      gitActionBusy.value = false;
    }
  }

  async function applyStash(payload: { index: number; pop: boolean }): Promise<void> {
    const wsId = activeWorkspaceId.value;
    if (!wsId || gitActionBusy.value || !canWriteGit.value) return;
    gitActionBusy.value = true;
    try {
      const res = await client.devWorkbench.gitStashApply(wsId, {
        index: payload.index,
        pop: payload.pop,
      });
      stashes.value = res.items;
      notifySuccess(payload.pop ? "已弹出并恢复 Stash 修改" : "已恢复 Stash 修改（保留栈记录）");
      await refreshGitStatus(true);
    } catch (error) {
      notifyError(formatErrorMessage(error, "恢复 Git Stash 暂存项失败"));
    } finally {
      gitActionBusy.value = false;
    }
  }

  function requestDropStash(stash: DesktopDevGitStashItem): void {
    droppingStash.value = stash;
  }

  async function confirmDropStash(): Promise<void> {
    const target = droppingStash.value;
    const wsId = activeWorkspaceId.value;
    if (!target || !wsId || gitActionBusy.value || !canWriteGit.value) return;
    gitActionBusy.value = true;
    try {
      const res = await client.devWorkbench.gitStashDrop(wsId, { index: target.index });
      stashes.value = res.items;
      droppingStash.value = null;
      notifySuccess(`已移除暂存记录 ${target.stashRef}`);
      await refreshGitStatus(true);
    } catch (error) {
      notifyError(formatErrorMessage(error, "丢弃 Git Stash 暂存项失败"));
    } finally {
      gitActionBusy.value = false;
    }
  }

  // Commit Detail Modal Actions
  async function openCommitDetail(commit: DesktopDevGitCommitItem): Promise<void> {
    const wsId = activeWorkspaceId.value;
    if (!wsId) return;
    commitDetailModalOpen.value = true;
    commitDetailLoading.value = true;
    activeCommitDetail.value = null;
    try {
      const detail = await client.devWorkbench.gitCommitDetail(wsId, commit.hash);
      if (activeWorkspaceId.value === wsId && commitDetailModalOpen.value) {
        activeCommitDetail.value = detail;
      }
    } catch (error) {
      commitDetailModalOpen.value = false;
      notifyError(formatErrorMessage(error, `读取提交 ${commit.shortHash} 详情失败`));
    } finally {
      commitDetailLoading.value = false;
    }
  }

  // Branch Create & Checkout Actions
  function openCreateBranchModal(startPoint?: string): void {
    const snap = createDefaultBranchDraft();
    if (startPoint) {
      snap.startPoint = startPoint;
      const slashIdx = startPoint.indexOf("/");
      if (slashIdx !== -1 && slashIdx < startPoint.length - 1) {
        snap.branch = startPoint.slice(slashIdx + 1);
      }
    }
    branchInitialSnapshot.value = { ...snap };
    branchDraft.value = { ...snap };
    branchErrors.value = {};
    branchModalOpen.value = true;
  }

  function resetBranchForm(): void {
    branchDraft.value = { ...branchInitialSnapshot.value };
    branchErrors.value = {};
  }

  function closeBranchForm(): void {
    if (branchSaving.value) return;
    branchModalOpen.value = false;
  }

  async function submitBranchForm(): Promise<void> {
    const wsId = activeWorkspaceId.value;
    if (!wsId || branchSaving.value || !canWriteGit.value) return;
    const check = validateBranchCreateDraft(branchDraft.value);
    branchErrors.value = check.errors;
    if (!check.valid) return;

    branchSaving.value = true;
    try {
      const payload = buildGitCheckoutCreatePayload(branchDraft.value);
      const status = await client.devWorkbench.gitCheckout(wsId, payload);
      branchModalOpen.value = false;
      if (activeWorkspaceId.value === wsId) {
        applyGitStatusSnapshot(status, wsId);
      }
      notifySuccess(`已新建并切换至分支「${payload.branch}」`);
      await Promise.all([refreshGitBranches(true), refreshGitLog(true)]);
    } catch (error) {
      notifyError(formatErrorMessage(error, "新建并切换分支失败"));
    } finally {
      branchSaving.value = false;
    }
  }

  async function checkoutExistingBranch(branchName: string): Promise<void> {
    const wsId = activeWorkspaceId.value;
    if (!wsId || gitActionBusy.value || !canWriteGit.value) return;
    gitActionBusy.value = true;
    try {
      const status = await client.devWorkbench.gitCheckout(wsId, {
        branch: branchName,
        createNew: false,
      });
      if (activeWorkspaceId.value === wsId) {
        applyGitStatusSnapshot(status, wsId);
      }
      notifySuccess(`已切换当前工作区至分支「${branchName}」`);
      await Promise.all([refreshGitBranches(true), refreshGitLog(true)]);
    } catch (error) {
      notifyError(formatErrorMessage(error, `切换至分支 ${branchName} 失败`));
    } finally {
      gitActionBusy.value = false;
    }
  }

  // Remote Management & Connection Test Actions
  function openAddRemoteModal(): void {
    editingRemoteName.value = null;
    const snap = createDefaultRemoteDraft();
    if (gitRemotes.value.some((r) => r.name === "origin")) {
      snap.name = "upstream";
    }
    remoteInitialSnapshot.value = { ...snap };
    remoteDraft.value = { ...snap };
    remoteErrors.value = {};
    remoteModalOpen.value = true;
  }

  function openEditRemoteModal(remote: DesktopDevGitRemoteItem): void {
    editingRemoteName.value = remote.name;
    const snap: RemoteFormDraft = {
      name: remote.name,
      url: remote.fetchUrl || remote.pushUrl,
    };
    remoteInitialSnapshot.value = { ...snap };
    remoteDraft.value = { ...snap };
    remoteErrors.value = {};
    remoteModalOpen.value = true;
  }

  function resetRemoteForm(): void {
    remoteDraft.value = { ...remoteInitialSnapshot.value };
    remoteErrors.value = {};
  }

  function closeRemoteForm(): void {
    if (remoteSaving.value) return;
    remoteModalOpen.value = false;
  }

  async function submitRemoteForm(): Promise<void> {
    const projId = activeProjectId.value;
    if (!projId || remoteSaving.value || !canManageProject.value) return;
    const check = validateRemoteDraft(remoteDraft.value);
    remoteErrors.value = check.errors;
    if (!check.valid) return;

    remoteSaving.value = true;
    try {
      const payload = buildSaveRemotePayload(remoteDraft.value);
      const res = await client.devWorkbench.gitSaveRemote(projId, payload);
      gitRemotes.value = res.items;
      remoteModalOpen.value = false;
      connectionTestResult.value = null;
      notifySuccess(`已保存远程仓库「${payload.name}」配置`);
    } catch (error) {
      notifyError(formatErrorMessage(error, "保存远程仓库配置失败"));
    } finally {
      remoteSaving.value = false;
    }
  }

  function requestDeleteRemote(remote: DesktopDevGitRemoteItem): void {
    deletingRemote.value = remote;
  }

  async function confirmDeleteRemote(): Promise<void> {
    const projId = activeProjectId.value;
    const target = deletingRemote.value;
    if (!projId || !target || remoteSaving.value || !canManageProject.value) return;
    remoteSaving.value = true;
    try {
      const res = await client.devWorkbench.gitRemoveRemote(projId, target.name);
      gitRemotes.value = res.items;
      if (connectionTestResult.value?.remoteName === target.name) {
        connectionTestResult.value = null;
      }
      deletingRemote.value = null;
      notifySuccess(`已删除远程仓库「${target.name}」`);
    } catch (error) {
      notifyError(formatErrorMessage(error, "删除远程仓库失败"));
    } finally {
      remoteSaving.value = false;
    }
  }

  async function runTestGitConnection(remoteName?: string): Promise<void> {
    const projId = activeProjectId.value;
    if (!projId || testingConnection.value) return;
    testingConnection.value = true;
    try {
      const targetRemote = remoteName ?? preferredRemoteName.value;
      const res = await client.devWorkbench.testGitConnection(projId, {
        remoteName: targetRemote,
      });
      if (activeProjectId.value !== projId) return;
      connectionTestResult.value = res;
      if (res.reachable) {
        notifySuccess(`远程 ${res.remoteName} 连通正常 (${res.latencyMs} ms)`);
      } else {
        notifyError(res.message || `远程 ${res.remoteName} 连接诊断未通过`);
      }
    } catch (error) {
      notifyError(formatErrorMessage(error, "测试远程仓库连接失败"));
    } finally {
      testingConnection.value = false;
    }
  }

  // SSH Key & Credential Center Actions
  function openSshKeyCenter(): void {
    sshKeyErrors.value = {};
    sshKeyCenterOpen.value = true;
    void refreshSshKeys(false);
  }

  async function generateNewSshKey(): Promise<void> {
    if (sshKeyGenerating.value || !canManageProject.value) return;
    const check = validateSshKeyGenerateDraft(sshKeyDraft.value);
    sshKeyErrors.value = check.errors;
    if (!check.valid) return;

    sshKeyGenerating.value = true;
    try {
      const payload = buildGenerateSshKeyPayload(sshKeyDraft.value);
      const created = await client.devWorkbench.generateSshKey(payload);
      await refreshSshKeys(true);
      if (projectModalOpen.value && projectDraft.value.gitAuthMode === "local-ssh-key") {
        projectDraft.value = {
          ...projectDraft.value,
          gitSshKeyName: created.name,
        };
      }
      notifySuccess(`已生成 ed25519 密钥对「${created.name}」，可一键复制公钥配置至代码托管平台`);
    } catch (error) {
      notifyError(formatErrorMessage(error, "生成 ed25519 SSH 密钥对失败"));
    } finally {
      sshKeyGenerating.value = false;
    }
  }

  function pickSshKeyForProjectDraft(keyName: string): void {
    projectDraft.value = {
      ...projectDraft.value,
      gitAuthMode: "local-ssh-key",
      gitSshKeyName: keyName,
    };
    sshKeyCenterOpen.value = false;
    notifySuccess(`已选定本机 SSH 密钥「${keyName}」`);
  }

  // Bidirectional Cross-App Intents
  async function openInCodeStudio(filePath?: string): Promise<void> {
    const rootPath = activeWorkspace.value?.worktreePath ?? activeProject.value?.rootPath;
    if (!rootPath) return;
    try {
      await client.intents.send({
        appId: "harbor-code",
        intent: "open-workspace",
        payload: {
          rootPath,
          ...(filePath ? { filePath } : {}),
        },
      });
    } catch (error) {
      notifyError(formatErrorMessage(error, "唤起 Harbor Code (code-studio) 失败"));
    }
  }

  async function openInHostTerminal(): Promise<void> {
    const cwd = activeWorkspace.value?.worktreePath ?? activeProject.value?.rootPath;
    if (!cwd) return;
    try {
      await client.window.openIntent("host-terminal", {
        intent: "open-local-cwd",
        cwd,
      });
    } catch (error) {
      notifyError(formatErrorMessage(error, "唤起宿主机终端 (host-terminal) 失败"));
    }
  }

  async function openInHostPorts(port?: number): Promise<void> {
    try {
      if (port) return await preview(client, port);
      await client.window.openIntent("host-ports", {
        intent: "focus-port",
        ...(port === undefined ? {} : { port }),
      });
    } catch (error) {
      notifyError(formatErrorMessage(error, "唤起端口预览中心 (host-ports) 失败"));
    }
  }

  async function openAiSettings(
    section: AiSection | "cli",
    engine?: "agy" | "codex",
  ): Promise<void> {
    try {
      await client.window.open("ai-settings", {
        section,
        ...(engine ? { engine } : {}),
      });
    } catch (error) {
      notifyError(formatErrorMessage(error, "唤起 AI 配置 (ai-settings) 失败"));
    }
  }

  async function ensureAllWorkspacesCached(): Promise<void> {
    const uncached = projects.value.filter(
      (proj) => workspacesByProjectCache.value[proj.id] === undefined,
    );
    if (uncached.length === 0) return;
    const fetched = await Promise.all(
      uncached.map(async (proj) => {
        try {
          const list = await client.devWorkbench.workspaces(proj.id);
          return [proj.id, list] as const;
        } catch {
          return [proj.id, [] as DesktopDevWorkspace[]] as const;
        }
      }),
    );
    const nextCache = { ...workspacesByProjectCache.value };
    for (const [projId, list] of fetched) {
      nextCache[projId] = list;
    }
    workspacesByProjectCache.value = nextCache;
  }

  async function handleIncomingOpenParams(params?: DesktopOpenParams | null): Promise<void> {
    if (!params) return;
    if (!initialLoadCompleted) {
      pendingOpenParams = params;
      return;
    }
    if (
      params.intent === "start-agent-session" ||
      params.commandId === "new-session" ||
      params.command === "new-session"
    ) {
      if (params.rootPath || params.path)
        await handleIncomingOpenParams({
          ...params,
          commandId: null,
          command: null,
          intent: "open-workspace",
        });
      await startNewSessionDraft();
      if (typeof params.prompt === "string") promptDraft.value = params.prompt;
      return;
    }
    if (
      typeof params.sessionId === "string" &&
      typeof params.projectId === "string" &&
      typeof params.workspaceId === "string"
    ) {
      await selectProject(params.projectId, params.workspaceId);
      await selectSession(params.sessionId);
      return;
    }
    const path = params.rootPath || params.path || params.filePath;
    const targetPath =
      typeof path === "string" &&
      path.startsWith("/") &&
      (params.intent === "open-workspace" ||
        params.intent === "open-with" ||
        params.intent === "open-in-agent" ||
        params.handlerId === "open-in-agent")
        ? path
        : extractOpenProjectPathIntent(params);
    if (!targetPath) return;

    if (!canRead.value) return;

    // 1. 先基于当前已缓存的工作区执行快速路径匹配，若未精确命中工作区则补全各项目 Worktree 路径及最新项目列表再匹配
    let matched = matchProjectOrWorkspaceByPath(
      targetPath,
      projects.value,
      workspacesByProjectCache.value,
    );
    if (
      (!matched || matched.relation !== "exact" || !matched.workspace) &&
      projects.value.length > 0
    ) {
      await ensureAllWorkspacesCached();
      matched = matchProjectOrWorkspaceByPath(
        targetPath,
        projects.value,
        workspacesByProjectCache.value,
      );
    }
    if (!matched) {
      try {
        projects.value = await client.devWorkbench.projects();
        if (projects.value.length > 0) {
          await ensureAllWorkspacesCached();
          matched = matchProjectOrWorkspaceByPath(
            targetPath,
            projects.value,
            workspacesByProjectCache.value,
          );
        }
      } catch {
        // 刷新项目列表失败时继续按预填路径处理
      }
    }

    if (matched) {
      projectModalOpen.value = false;
      if (activeProjectId.value !== matched.project.id) {
        await selectProject(matched.project.id, matched.workspace?.id ?? null);
      } else if (matched.workspace && activeWorkspaceId.value !== matched.workspace.id) {
        await selectWorkspace(matched.workspace.id);
      }
      return;
    }

    // 2. 尚未登记为研发项目：有项目管理权限时自动登记并直接打开该工作空间，失败时回退预填弹窗
    const prefill = deriveProjectPrefillFromPath(targetPath);
    if (!prefill) return;
    if (canManageProject.value) {
      const autoDraft = createDefaultProjectDraft();
      autoDraft.defaultEngine =
        engines.value.find((e) => e.available && ["codex", "agy", "custom"].includes(e.engine))
          ?.engine ?? "agy";
      if (autoDraft.defaultEngine === "custom") autoDraft.defaultApiMode = "direct";
      autoDraft.name = prefill.name;
      autoDraft.rootPath = prefill.rootPath;
      try {
        const created = await client.devWorkbench.createProject(
          buildCreateProjectPayload(autoDraft),
        );
        projectModalOpen.value = false;
        notifySuccess(`已自动关联并打开工作空间「${created.name}」`);
        await refreshProjects(created.id);
        return;
      } catch {
        openCreateProject(prefill);
      }
    } else {
      notifyError(`目录 ${prefill.rootPath} 尚未绑定为研发项目，且当前账号缺少项目管理权限`);
    }
  }

  async function copyText(value: string, label: string): Promise<void> {
    if (!value) return;
    try {
      await client.clipboard.writeText(value);
      notifySuccess(`已复制${label}`);
    } catch {
      notifyError(`复制${label}失败，请手动选择复制`);
    }
  }

  const stopIntent = client.intents.onReceive(({ intent, payload }) => {
    const params = payload && typeof payload === "object" ? (payload as DesktopOpenParams) : {};
    void handleIncomingOpenParams({ ...params, intent });
  });
  const stopCommand = client.on("command-executed", (value) => {
    if (value && typeof value === "object")
      void handleIncomingOpenParams({ commandId: (value as DesktopOpenParams).id ?? null });
  });

  async function initialize(): Promise<void> {
    stopWindowVisibility = client.on("visibility", (payload) => {
      if (
        payload &&
        typeof payload === "object" &&
        "visible" in payload &&
        typeof payload.visible === "boolean"
      ) {
        windowVisible.value = payload.visible;
      }
    });
    stopPermissionWatch = client.on("permissions-changed", () => {
      checkingPermissions.value = true;
      // 字段可见性可能单独改变, 在异步刷新动作之前移除已打开的摘录。
      documentAccessEpoch.value++;
      isolatedGranted.value = false;
      canViewContainer.value = false;
      canConnectContainer.value = false;
      extensionsGranted.value = false;
      canManageExtensions.value = false;
      canInstallExtensions.value = false;
      canListHooks.value = false;
      canListAgyHooks.value = false;
      shareRead.value = false;
      canReviewThreads.value = false;
      shareManage.value = false;
      const nextVersion = ++permissionVersion;
      void refreshPermissions(nextVersion)
        .then(async () => {
          if (nextVersion !== permissionVersion) return;
          checkingPermissions.value = false;
          if (!canRead.value || !sessionRead.value) {
            ++selection;
            ++listing;
            restoringSession.value = false;
            sessionLoading.value = false;
            sessions.value = [];
            sessionEvents.value = [];
            activeSessionId.value = null;
            sync.detach();
            return;
          }
          const selected = selection;
          await Promise.all([refreshEngines(), refreshSessions(false)]);
          if (
            nextVersion === permissionVersion &&
            selected === selection &&
            activeSessionId.value &&
            !sessionLoading.value
          ) {
            sync.attach(activeSessionId.value);
            await sync.pull(activeSessionId.value);
          }
        })
        .catch(() => {
          if (nextVersion !== permissionVersion) return;
          sessionRead.value = false;
          inboxRead.value = false;
          inboxMark.value = false;
          forgeRead.value = false;
          forgeWrite.value = false;
          terminalAllowed.value = false;
          browserGranted.value = false;
          workspaceBrowserAllowed.value = false;
          knowledgeGranted.value = false;
          customGranted.value = false;
          editorRead.value = false;
          editorWrite.value = false;
          notifyError("权限刷新失败，请重新打开工作台");
        });
    });

    stopWindowOpenedWatch = client.onWindowOpened((params) => {
      void handleIncomingOpenParams(params);
    });

    stopStreamWatch = client.devWorkbench.onSessionStream(sync.event);

    try {
      await loading.withLoading(async () => {
        const context = await client.ready();
        theme.initialize(context);
        extensions.start(context);
        await hydrateStorageCache(client);
        pullRebase.value = readStorageBool(STORAGE_KEYS.pullRebase, false);
        await refreshPermissions();
        ready.value = true;
        if (canRead.value) {
          await Promise.all([refreshEngines(), refreshProjects(null), refreshSshKeys(true)]);
        }
        initialLoadCompleted = true;
        const launchParams = pendingOpenParams ?? context.params ?? null;
        pendingOpenParams = null;
        if (launchParams) {
          await handleIncomingOpenParams(launchParams);
        }
      });
    } catch (error) {
      notifyError(formatErrorMessage(error, "连接 Harbor Agent 宿主失败"));
    }
  }

  onBeforeUnmount(() => {
    browserContext++;
    sessionBrowser.value = undefined;
    browserReport.value = undefined;
    stopIntent();
    stopCommand();
    stopWindowVisibility?.();
    stopPermissionWatch?.();
    stopWindowOpenedWatch?.();
    stopStreamWatch?.();
    theme.stop();
  });

  return {
    client,
    feedback,
    loading,
    ready,
    canRead,
    editorRead,
    editorWrite,
    isolatedGranted,
    forgeRead,
    forgeWrite,
    canViewContainer,
    canConnectContainer,
    terminalAllowed,
    inboxRead,
    inboxMark,
    knowledge,
    canKnowledge,
    workspaceBrowserAllowed,
    canManageProject,
    windowVisible,
    shareRead,
    documentAccessEpoch,
    canReviewThreads,
    shareManage,
    sessionRead,
    canMedia,
    canWorkflow,
    canListHooks,
    canListAgyHooks,
    canManageExtensions,
    canInstallExtensions,
    canListExtensions,
    canExecuteSession,
    canApproveSession,
    canWorkspaceTools,
    canWorkspaceEdit,
    canWriteGit,
    hostAgentConnected,
    engines,
    enginesRefreshing,
    cliWorkbenchApi,
    canCustom,
    secretReferences,
    projects,
    activeProjectId,
    activeProject,
    workspaces,
    activeWorkspaceId,
    activeWorkspace,
    hasSecondaryWorktrees,
    sessions,
    activeSessionId,
    activeSession,
    sessionReadDenied,
    messageTarget,
    applyOrganization,
    sessionEvents,
    latestSequence,
    coalescedBlocks,
    sessionLoading: loadingConversation,
    sessionRunning,
    waitingApproval,
    canApproveCurrent,
    sendingTurn,
    interrupting,
    approving,
    promptDraft,
    attachments,
    quotes,
    canQuote,
    sources,
    canReference,
    composerParams,
    discovery,
    projectModelSuggestions,
    rightActiveTab,
    gitStatus,
    gitLoading,
    gitActionBusy,
    syncingOp,
    pullRebase,
    pushSetUpstream,
    categorizedGit,
    selectedDiffTarget,
    currentDiff,
    parsedDiff,
    diffLoading,
    diffModalOpen,
    commitMessage,
    autoStageAll,
    committing,
    stashes,
    stashLoading,
    stashDrawerOpen,
    droppingStash,
    gitCommits,
    gitLogLoading,
    commitDetailModalOpen,
    activeCommitDetail,
    commitDetailLoading,
    gitBranches,
    gitBranchesLoading,
    branchModalOpen,
    branchDraft,
    branchErrors,
    branchSaving,
    gitRemotes,
    gitRemotesLoading,
    remoteModalOpen,
    editingRemoteName,
    remoteDraft,
    remoteErrors,
    remoteSaving,
    deletingRemote,
    connectionTestResult,
    testingConnection,
    sshKeyCenterOpen,
    sshDirectory,
    sshKeys,
    sshKeysLoading,
    sshKeyGenerating,
    sshKeyDraft,
    sshKeyErrors,
    projectModalOpen,
    projectDirectoryOpen,
    editingProject,
    projectDraft,
    projectErrors,
    projectSaving,
    deletingProject,
    workspaceModalOpen,
    workspaceDraft,
    workspaceErrors,
    workspaceSaving,
    deletingWorkspace,
    discardTarget,
    initialize,
    refreshAll,
    refreshCli,
    refreshProjects,
    selectProject,
    selectWorkspace,
    selectSession,
    refreshSessions,
    upsertSessionInList,
    setRightActiveTab,
    setPullRebase,
    toggleStashDrawer,
    quickOpenStashSection,
    openCreateProject,
    openEditProject,
    resetProjectForm,
    closeProjectForm,
    submitProjectForm,
    requestDeleteProject,
    confirmDeleteProject,
    openCreateWorkspace,
    resetWorkspaceForm,
    closeWorkspaceForm,
    submitWorkspaceForm,
    requestDeleteWorkspace,
    confirmDeleteWorkspace,
    startNewSessionDraft,
    submitSegment,
    stageHandoff,
    answerInput,
    answering,
    steerTurn,
    goal,
    canGoal,
    goalGranted,
    onDispatched,
    customGranted,
    openTask,
    queue,
    historyOpen,
    openLinkedSession,
    compactTarget,
    requestCompaction,
    confirmCompaction,
    sendPrompt,
    interruptCurrentTurn,
    submitApproval,
    canUseBrowser,
    browserReport,
    sessionBrowser,
    endSessionBrowser,
    canMcp,
    mcpTool,
    browserEnabled,
    approveBrowser,
    preferredRemoteName,
    applyGitStatusSnapshot,
    refreshGitStatus,
    refreshGitStashes,
    refreshGitLog,
    refreshGitBranches,
    refreshGitRemotes,
    refreshSshKeys,
    selectGitFile,
    stagePaths,
    stageAllFiles,
    requestDiscardSingle,
    requestDiscardAll,
    confirmDiscard,
    commitWorkspaceChanges,
    runGitFetch,
    runGitPull,
    runGitPush,
    pushStash,
    applyStash,
    requestDropStash,
    confirmDropStash,
    openCommitDetail,
    openCreateBranchModal,
    resetBranchForm,
    closeBranchForm,
    submitBranchForm,
    checkoutExistingBranch,
    openAddRemoteModal,
    openEditRemoteModal,
    resetRemoteForm,
    closeRemoteForm,
    submitRemoteForm,
    requestDeleteRemote,
    confirmDeleteRemote,
    runTestGitConnection,
    openSshKeyCenter,
    generateNewSshKey,
    pickSshKeyForProjectDraft,
    openInCodeStudio,
    openInHostTerminal,
    openInHostPorts,
    openAiSettings,
    handleIncomingOpenParams,
    copyText,
  };
}
