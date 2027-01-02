import { provideExtensions } from "./extensions/center";
import {
  createDesktopClient,
  encodeAppIntent,
  openAppIntent,
  useAppFeedback,
  useAppLoading,
  type DesktopOpenParams,
} from "@mistyberry/desktop-sdk";
import { bindModuleTheme } from "@mistyberry/desktop-sdk/ui/theme";
import { computed, onBeforeUnmount, ref, watch } from "vue";
import { useEditorText } from "./workspace/layout";
import { QUICK_OPEN_SCAN_LIMITS, STORAGE_KEYS } from "./definitions/constants";
import type {
  DesktopDevEditorSearchFileMatch,
  DesktopDevEditorSearchResult,
  DesktopDevEditorTreeEntry,
  DesktopDevEditorWorkspaceItem,
  EditorCursorPosition,
  EditorTabItem,
  EntryModalDraft,
  FlattenedTreeRow,
  ManagedWorkspaceEntry,
  PendingEditorReveal,
  QuickOpenCandidate,
  ReplaceConfirmTarget,
  SavedWorkspaceRecord,
  SearchFormState,
  TreeDirectoryNodeState,
  WorkspaceOption,
} from "./definitions/types";
import {
  EditorNavigationHistory,
  type EditorNavigationLocation,
} from "./helpers/navigationHistory";
import {
  ancestorDirectoriesOf,
  normalizeRelativeEntryPath,
  normalizeRootPath,
  parentDirectoryOf,
  resolveOpenWorkspaceIntent,
  validateInspectRootInput,
} from "./helpers/pathAndIntent";
import { toMonacoRevealTarget } from "./helpers/searchAndShortcuts";
import {
  applyConflictDetected,
  applyDiskReload,
  applyWriteSuccess,
  buildTabDisambiguatedLabels,
  createTabFromFile,
  formatEditorError,
  hasAnyDirtyTab,
  isEditorConflictError,
  isEditorForbiddenError,
  makeTabKey,
  remapTabsAfterRename,
  selectNextActiveTabKey,
  updateTabContent,
  updateTabLineEnding,
} from "./helpers/tabState";

interface ExternalWorkspaceRecord {
  rootPath: string;
  name: string;
  branch: string | null;
  isGitRepository: boolean;
  canWrite: boolean;
  matchedProjectId: string | null;
  matchedWorkspaceId: string | null;
}

const fallbackEditorStorage = new Map<string, string>();
const fallbackSavedWorkspaces = new Map<string, SavedWorkspaceRecord[]>();

function normalizeSavedWorkspaces(raw: unknown): SavedWorkspaceRecord[] {
  if (!Array.isArray(raw)) return [];
  const seen = new Set<string>();
  const list: SavedWorkspaceRecord[] = [];
  for (const item of raw) {
    if (!item || typeof item !== "object" || Array.isArray(item)) continue;
    const record = item as Record<string, unknown>;
    const normalizedPath =
      typeof record.rootPath === "string" ? normalizeRootPath(record.rootPath) : "";
    if (!normalizedPath || normalizedPath === "/" || seen.has(normalizedPath)) continue;
    seen.add(normalizedPath);
    const fallbackName = normalizedPath.split("/").filter(Boolean).pop() ?? normalizedPath;
    list.push({
      rootPath: normalizedPath,
      name:
        typeof record.name === "string" && record.name.trim() ? record.name.trim() : fallbackName,
      pinned: record.pinned === true,
      lastOpenedAt:
        typeof record.lastOpenedAt === "string" && record.lastOpenedAt
          ? record.lastOpenedAt
          : new Date(0).toISOString(),
      branch: typeof record.branch === "string" ? record.branch : null,
      isGitRepository: record.isGitRepository === true,
    });
  }
  return list.slice(0, 50);
}

async function readSavedWorkspaces(
  client: ReturnType<typeof createDesktopClient>,
): Promise<SavedWorkspaceRecord[]> {
  try {
    const entry = await client.storage.get<SavedWorkspaceRecord[]>(STORAGE_KEYS.savedWorkspaces);
    if (Array.isArray(entry?.value)) {
      const normalized = normalizeSavedWorkspaces(entry.value);
      fallbackSavedWorkspaces.set(STORAGE_KEYS.savedWorkspaces, normalized);
      return normalized;
    }
    return fallbackSavedWorkspaces.get(STORAGE_KEYS.savedWorkspaces) ?? [];
  } catch {
    return fallbackSavedWorkspaces.get(STORAGE_KEYS.savedWorkspaces) ?? [];
  }
}

async function writeSavedWorkspaces(
  client: ReturnType<typeof createDesktopClient>,
  records: SavedWorkspaceRecord[],
): Promise<void> {
  const normalized = normalizeSavedWorkspaces(records);
  fallbackSavedWorkspaces.set(STORAGE_KEYS.savedWorkspaces, normalized);
  try {
    await client.storage.set(STORAGE_KEYS.savedWorkspaces, normalized, { ttlMs: null });
  } catch {
    // Ignore storage errors in isolated preview environments.
  }
}

async function readStoredString(
  client: ReturnType<typeof createDesktopClient>,
  key: string,
): Promise<string | null> {
  try {
    const entry = await client.storage.get<string>(key);
    if (typeof entry?.value === "string") return entry.value;
    return fallbackEditorStorage.get(key) ?? null;
  } catch {
    return fallbackEditorStorage.get(key) ?? null;
  }
}

async function writeStoredString(
  client: ReturnType<typeof createDesktopClient>,
  key: string,
  value: string | null,
): Promise<void> {
  try {
    if (value === null) {
      fallbackEditorStorage.delete(key);
      await client.storage.remove(key);
    } else {
      fallbackEditorStorage.set(key, value);
      await client.storage.set(key, value, { ttlMs: null });
    }
  } catch {
    // Ignore storage errors in isolated preview environments.
  }
}

export interface EditorHost {
  client: ReturnType<typeof createDesktopClient>;
  workspaceId: string;
  rootPath: string;
  writable: boolean;
  active: boolean;
  visible: boolean;
  allowSelection: boolean;
}

export function useCodeStudio(host: () => EditorHost | undefined, saved: () => void) {
  const client = host()?.client ?? createDesktopClient();
  const theme = host() ? null : bindModuleTheme(client);
  const feedback = useAppFeedback(client);
  const loading = useAppLoading({ delayMs: 100 });
  const t = useEditorText();

  function pushNotice(kind: "success" | "error" | "info" | "warning", message: string): void {
    const trimmed = message.trim();
    if (!trimmed) return;
    void feedback.tip[kind](trimmed.slice(0, 500)).catch(() => undefined);
  }

  function notifySuccess(message: string): void {
    pushNotice("success", message);
  }

  function notifyError(message: string): void {
    pushNotice("error", message);
  }

  const ready = ref(false);
  const canRead = ref(false);
  const branchPermission = ref(false);
  const manageProject = ref(false);
  const terminalAllowed = ref(false);
  const hasWritePermission = ref(false);
  const workspaceCanWrite = ref(false);
  const canWrite = computed(
    () =>
      canRead.value &&
      hasWritePermission.value &&
      workspaceCanWrite.value &&
      (!host() || (host()?.active && host()?.writable) === true),
  );
  const bindingError = ref(false);
  let permissionGeneration = 0;

  const workspacesLoading = ref(false);
  const registeredWorkspaces = ref<DesktopDevEditorWorkspaceItem[]>([]);
  const externalWorkspaces = ref<ExternalWorkspaceRecord[]>([]);
  const savedWorkspaces = ref<SavedWorkspaceRecord[]>([]);
  const lastRootPath = ref<string>("");
  const workspaceManagerOpen = ref(false);
  const workspaceManagerStartup = ref(false);
  const workspaceManagerBusy = ref(false);
  const uploadModalOpen = ref(false);
  const uploadTargetDir = ref("");
  const currentRootPath = ref<string>("");
  const reviewRevision = ref(0);
  const extensions = host() ? undefined : provideExtensions(() => currentRootPath.value);
  const currentBranch = ref<string | null>(null);

  const showIgnored = ref(false);

  const treeMap = ref<Record<string, TreeDirectoryNodeState>>({});
  const selectedTreePath = ref<string>("");
  const selectedTreeKind = ref<"file" | "directory">("directory");
  const treeLoadingRoot = ref(false);

  const discoveredFiles = ref<Record<string, { name: string; gitStatus: string | null }>>({});

  const tabs = ref<EditorTabItem[]>([]);
  const activeTabKey = ref<string | null>(null);
  const openingFilePath = ref<string | null>(null);
  const pendingReveal = ref<PendingEditorReveal | null>(null);
  const navHistory = new EditorNavigationHistory();
  const canNavigateBack = ref(false);
  const canNavigateForward = ref(false);
  let revealRevision = 0;

  function syncNavigationFlags(): void {
    canNavigateBack.value = navHistory.canGoBack;
    canNavigateForward.value = navHistory.canGoForward;
  }

  function activeNavigationLocation(): EditorNavigationLocation | null {
    const tab = activeTab.value;
    if (!tab) return null;
    return {
      rootPath: tab.rootPath,
      relativePath: tab.relativePath,
      lineNumber: tab.cursor.lineNumber,
      column: tab.cursor.column,
    };
  }
  let navigation = 0;
  let cursorSettlesAt = 0;

  // Open custom directory FormModal
  const openDirModalOpen = ref(false);
  const openDirBusy = ref(false);
  const openDirDraft = ref("");
  const openDirInitial = ref("");

  // Create / Rename entry FormModal
  const entryModalOpen = ref(false);
  const entryModalBusy = ref(false);
  const entryModalDraft = ref<EntryModalDraft>({
    mode: "create-file",
    targetPath: "",
    fromRelativePath: "",
  });
  const entryModalInitial = ref<EntryModalDraft>({
    mode: "create-file",
    targetPath: "",
    fromRelativePath: "",
  });

  // 桌面确认返回前，工作区、文件内容和替换条件仍可能变化。
  const confirming = ref(false);
  const deleteBusy = ref(false);
  async function confirmAction(title: string, content: string, label: string) {
    if (confirming.value) return false;
    const root = currentRootPath.value;
    const generation = permissionGeneration;
    confirming.value = true;
    try {
      const answer = await feedback.message.confirm({
        type: "warning",
        title,
        content,
        buttons: [
          { id: "cancel", label: t("取消", "Cancel"), variant: "secondary", autofocus: true },
          { id: "apply", label, variant: "danger" },
        ],
      });
      return (
        answer.buttonId === "apply" &&
        generation === permissionGeneration &&
        root === currentRootPath.value
      );
    } catch (error) {
      void feedback.notifyError(
        error,
        t("无法打开确认对话框", "Could not open the confirmation dialog"),
      );
      return false;
    } finally {
      confirming.value = false;
    }
  }

  // Global search & replace state
  const searchForm = ref<SearchFormState>({
    query: "",
    replacement: "",
    caseSensitive: false,
    wholeWord: false,
    isRegex: false,
    includePattern: "",
    excludePattern: "",
    showReplace: false,
  });
  const searchLoading = ref(false);
  const replaceBusy = ref(false);
  const searchResult = ref<DesktopDevEditorSearchResult | null>(null);
  const collapsedSearchFiles = ref<Record<string, boolean>>({});

  // Quick Open (Ctrl+P)
  const quickOpenVisible = ref(false);
  const quickOpenQuery = ref("");
  const quickOpenScanning = ref(false);
  let quickOpenScanToken = 0;

  const workspaceOptions = computed<WorkspaceOption[]>(() => {
    const seen = new Set<string>();
    const options: WorkspaceOption[] = [];
    for (const item of registeredWorkspaces.value) {
      if (seen.has(item.rootPath)) continue;
      seen.add(item.rootPath);
      const branchText = item.branch ? ` [${item.branch}]` : "";
      options.push({
        key: `ws:${item.workspaceId}`,
        rootPath: item.rootPath,
        label: `${item.projectName} / ${item.workspaceName}${branchText}`,
        projectName: item.projectName,
        workspaceName: item.workspaceName,
        branch: item.branch,
        isPrimary: item.isPrimary,
        isExternal: false,
        projectId: item.projectId,
        workspaceId: item.workspaceId,
      });
    }
    for (const ext of externalWorkspaces.value) {
      if (seen.has(ext.rootPath)) continue;
      seen.add(ext.rootPath);
      const branchText = ext.branch ? ` [${ext.branch}]` : "";
      options.push({
        key: `ext:${ext.rootPath}`,
        rootPath: ext.rootPath,
        label: `[目录] ${ext.name}${branchText} — ${ext.rootPath}`,
        projectName: ext.name,
        workspaceName: ext.rootPath,
        branch: ext.branch,
        isPrimary: false,
        isExternal: true,
        projectId: ext.matchedProjectId,
        workspaceId: ext.matchedWorkspaceId,
      });
    }
    for (const saved of savedWorkspaces.value) {
      if (seen.has(saved.rootPath)) continue;
      seen.add(saved.rootPath);
      const branchText = saved.branch ? ` [${saved.branch}]` : "";
      options.push({
        key: `saved:${saved.rootPath}`,
        rootPath: saved.rootPath,
        label: `[目录] ${saved.name}${branchText} — ${saved.rootPath}`,
        projectName: saved.name,
        workspaceName: saved.rootPath,
        branch: saved.branch ?? null,
        isPrimary: false,
        isExternal: true,
        projectId: null,
        workspaceId: null,
      });
    }
    return options;
  });

  const managedWorkspaces = computed<ManagedWorkspaceEntry[]>(() => {
    const savedByPath = new Map(savedWorkspaces.value.map((item) => [item.rootPath, item]));
    const entries: ManagedWorkspaceEntry[] = [];
    const seen = new Set<string>();

    for (const item of registeredWorkspaces.value) {
      if (seen.has(item.rootPath)) continue;
      seen.add(item.rootPath);
      const saved = savedByPath.get(item.rootPath);
      entries.push({
        key: `ws:${item.workspaceId}`,
        rootPath: item.rootPath,
        name:
          item.workspaceName && item.workspaceName !== item.projectName
            ? `${item.projectName} / ${item.workspaceName}`
            : item.projectName,
        projectName: item.projectName,
        workspaceName: item.workspaceName,
        branch: item.branch,
        isPrimary: item.isPrimary,
        isExternal: false,
        pinned: saved?.pinned ?? false,
        lastOpenedAt: saved?.lastOpenedAt ?? null,
        projectId: item.projectId,
        workspaceId: item.workspaceId,
      });
    }

    for (const ext of externalWorkspaces.value) {
      if (seen.has(ext.rootPath)) continue;
      seen.add(ext.rootPath);
      const saved = savedByPath.get(ext.rootPath);
      entries.push({
        key: `ext:${ext.rootPath}`,
        rootPath: ext.rootPath,
        name: saved?.name ?? ext.name,
        projectName: ext.name,
        workspaceName: ext.rootPath,
        branch: ext.branch,
        isPrimary: false,
        isExternal: true,
        pinned: saved?.pinned ?? false,
        lastOpenedAt: saved?.lastOpenedAt ?? null,
        projectId: ext.matchedProjectId,
        workspaceId: ext.matchedWorkspaceId,
      });
    }

    for (const saved of savedWorkspaces.value) {
      if (seen.has(saved.rootPath)) continue;
      seen.add(saved.rootPath);
      entries.push({
        key: `saved:${saved.rootPath}`,
        rootPath: saved.rootPath,
        name: saved.name,
        projectName: saved.name,
        workspaceName: saved.rootPath,
        branch: saved.branch ?? null,
        isPrimary: false,
        isExternal: true,
        pinned: saved.pinned,
        lastOpenedAt: saved.lastOpenedAt,
        projectId: null,
        workspaceId: null,
      });
    }

    return entries.sort((a, b) => {
      if (a.pinned !== b.pinned) return a.pinned ? -1 : 1;
      const aTime = a.lastOpenedAt ? Date.parse(a.lastOpenedAt) : 0;
      const bTime = b.lastOpenedAt ? Date.parse(b.lastOpenedAt) : 0;
      if (aTime !== bTime) return bTime - aTime;
      if (a.isExternal !== b.isExternal) return a.isExternal ? 1 : -1;
      return a.name.localeCompare(b.name, "zh-CN");
    });
  });

  const currentWorkspace = computed<WorkspaceOption | null>(
    () => workspaceOptions.value.find((item) => item.rootPath === currentRootPath.value) ?? null,
  );

  const visibleTabs = computed<EditorTabItem[]>(() =>
    tabs.value.filter((tab) => tab.rootPath === currentRootPath.value),
  );

  const activeTab = computed<EditorTabItem | null>(() => {
    if (!activeTabKey.value) return null;
    const matched = visibleTabs.value.find((tab) => tab.key === activeTabKey.value);
    return matched ?? null;
  });

  const tabDisambiguatedDirs = computed<Record<string, string>>(() =>
    buildTabDisambiguatedLabels(visibleTabs.value),
  );

  const hasAnyDirty = computed<boolean>(() => hasAnyDirtyTab(tabs.value));
  const editableDirtyTabs = computed<EditorTabItem[]>(() =>
    visibleTabs.value.filter((tab) => tab.dirty && canEditTab(tab)),
  );
  const hasSavedTabs = computed<boolean>(() => visibleTabs.value.some((tab) => !tab.dirty));

  watch(
    hasAnyDirty,
    (dirty) => {
      if (!ready.value || host()) return;
      void client.window.setDirty(dirty).catch(() => undefined);
    },
    { flush: "sync" },
  );

  function canEditTab(tab: EditorTabItem | null | undefined): boolean {
    if (!tab) return false;
    if (!canWrite.value) return false;
    if (tab.readOnly || tab.isBinary || tab.isTooLarge) return false;
    return true;
  }

  const activeTabEditable = computed<boolean>(() => canEditTab(activeTab.value));
  const showReadOnlyBadge = computed<boolean>(() => {
    if (!currentRootPath.value) return false;
    if (!canWrite.value) return true;
    return Boolean(activeTab.value && activeTab.value.readOnly);
  });

  const flattenedTreeRows = computed<FlattenedTreeRow[]>(() => {
    const rows: FlattenedTreeRow[] = [];
    const rootNode = treeMap.value[""];
    if (!rootNode) return rows;

    const walk = (items: DesktopDevEditorTreeEntry[], depth: number) => {
      for (const entry of items) {
        if (!showIgnored.value && entry.isIgnored) continue;
        const dirNode = entry.kind === "directory" ? treeMap.value[entry.relativePath] : undefined;
        const expanded = Boolean(dirNode?.expanded);
        const loading = Boolean(dirNode?.loading);
        rows.push({ entry, depth, expanded, loading });
        if (entry.kind === "directory" && expanded && dirNode?.items) {
          walk(dirNode.items, depth + 1);
        }
      }
    };

    walk(rootNode.items, 0);
    return rows;
  });

  const quickOpenCandidates = computed<QuickOpenCandidate[]>(() => {
    const openSet = new Set(visibleTabs.value.map((tab) => tab.relativePath));
    const map = new Map<string, QuickOpenCandidate>();
    for (const tab of visibleTabs.value) {
      map.set(tab.relativePath, {
        relativePath: tab.relativePath,
        name: tab.name,
        directory: parentDirectoryOf(tab.relativePath),
        isOpenTab: true,
        gitStatus: tab.gitStatus,
      });
    }
    for (const [relativePath, meta] of Object.entries(discoveredFiles.value)) {
      if (map.has(relativePath)) continue;
      map.set(relativePath, {
        relativePath,
        name: meta.name,
        directory: parentDirectoryOf(relativePath),
        isOpenTab: openSet.has(relativePath),
        gitStatus: meta.gitStatus,
      });
    }
    return [...map.values()];
  });

  async function refreshPermissions(): Promise<void> {
    const generation = ++permissionGeneration;
    const [readAllowed, writeAllowed, manage, execute, terminal, connect] = await Promise.all([
      client.permissions.can("dev.editor/read").catch(() => false),
      client.permissions.can("dev.editor/write").catch(() => false),
      !host() && client.permissions.can("dev.project/manage").catch(() => false),
      !host() && client.permissions.can("dev.session/execute").catch(() => false),
      !host() && client.permissions.can("host.terminal/read").catch(() => false),
      !host() && client.permissions.can("host.terminal/connect").catch(() => false),
    ]);
    if (generation !== permissionGeneration) return;
    canRead.value = readAllowed;
    hasWritePermission.value = writeAllowed;
    branchPermission.value = manage || execute;
    manageProject.value = manage;
    terminalAllowed.value = terminal && connect;
  }

  async function refreshWorkspaces(): Promise<void> {
    if (!canRead.value) return;
    workspacesLoading.value = true;
    try {
      const list = await client.devEditor.workspaces();
      registeredWorkspaces.value = list.items;
      workspaceCanWrite.value = list.canWrite;
    } catch (error) {
      notifyError(formatEditorError(error, "读取研发工作区列表失败"));
    } finally {
      workspacesLoading.value = false;
    }
  }

  function recordDiscoveredEntries(items: readonly DesktopDevEditorTreeEntry[]): void {
    const next = { ...discoveredFiles.value };
    let changed = false;
    for (const item of items) {
      if (item.kind === "file" && (!item.isIgnored || showIgnored.value)) {
        next[item.relativePath] = { name: item.name, gitStatus: item.gitStatus };
        changed = true;
      }
    }
    if (changed) {
      discoveredFiles.value = next;
    }
  }

  async function loadTreeDirectory(
    relativePath: string,
    options?: { expand?: boolean; silent?: boolean },
  ): Promise<DesktopDevEditorTreeEntry[]> {
    const rootPath = currentRootPath.value;
    if (!rootPath || !canRead.value) return [];

    const includeIgnored = showIgnored.value;
    const existing = treeMap.value[relativePath];
    treeMap.value = {
      ...treeMap.value,
      [relativePath]: {
        relativePath,
        expanded: options?.expand ?? existing?.expanded ?? relativePath === "",
        loading: true,
        loaded: existing?.loaded ?? false,
        items: existing?.items ?? [],
      },
    };
    if (relativePath === "") treeLoadingRoot.value = true;

    try {
      const result = await client.devEditor.tree({
        rootPath,
        relativePath,
        includeIgnored,
      });
      if (currentRootPath.value !== rootPath || includeIgnored !== showIgnored.value) return [];
      if (relativePath === "" || result.branch != null) {
        currentBranch.value = result.branch ?? null;
      }
      treeMap.value = {
        ...treeMap.value,
        [relativePath]: {
          relativePath,
          expanded: options?.expand ?? treeMap.value[relativePath]?.expanded ?? relativePath === "",
          loading: false,
          loaded: true,
          items: result.items,
        },
      };
      recordDiscoveredEntries(result.items);
      return result.items;
    } catch (error) {
      if (currentRootPath.value === rootPath) {
        treeMap.value = {
          ...treeMap.value,
          [relativePath]: {
            relativePath,
            expanded: false,
            loading: false,
            loaded: false,
            items: existing?.items ?? [],
          },
        };
      }
      if (!options?.silent) {
        notifyError(formatEditorError(error, "加载目录树失败"));
      }
      return [];
    } finally {
      if (relativePath === "") treeLoadingRoot.value = false;
    }
  }

  async function refreshTree(silent = false): Promise<void> {
    if (!currentRootPath.value) return;
    const expandedDirs = Object.values(treeMap.value)
      .filter((node) => node.relativePath !== "" && node.expanded)
      .map((node) => node.relativePath)
      .sort((a, b) => a.length - b.length);

    await loadTreeDirectory("", { expand: true, silent });
    for (const dir of expandedDirs) {
      await loadTreeDirectory(dir, { expand: true, silent: true });
    }
  }

  watch(showIgnored, () => {
    discoveredFiles.value = {};
    void refreshTree(true);
  });

  async function toggleDirectoryEntry(entry: DesktopDevEditorTreeEntry): Promise<void> {
    if (entry.kind !== "directory") return;
    selectedTreePath.value = entry.relativePath;
    selectedTreeKind.value = "directory";
    const node = treeMap.value[entry.relativePath];
    if (node?.expanded) {
      treeMap.value = {
        ...treeMap.value,
        [entry.relativePath]: {
          ...node,
          expanded: false,
        },
      };
      return;
    }
    if (node?.loaded) {
      treeMap.value = {
        ...treeMap.value,
        [entry.relativePath]: {
          ...node,
          expanded: true,
        },
      };
      return;
    }
    await loadTreeDirectory(entry.relativePath, { expand: true });
  }

  async function ensureAncestorsExpanded(relativePath: string): Promise<void> {
    const dirs = ancestorDirectoriesOf(relativePath);
    for (const dir of dirs) {
      const node = treeMap.value[dir];
      if (!node?.loaded) {
        await loadTreeDirectory(dir, { expand: true, silent: true });
      } else if (!node.expanded) {
        treeMap.value = {
          ...treeMap.value,
          [dir]: { ...node, expanded: true },
        };
      }
    }
  }

  async function activateWorkspace(rootPath: string): Promise<boolean> {
    const normalized = normalizeRootPath(rootPath);
    if (host() && normalized !== host()?.rootPath) return false;
    if (!normalized || normalized === "/") {
      notifyError("工作区目录路径无效");
      return false;
    }
    return loading.withLoading(
      async () => {
        if (currentRootPath.value && currentRootPath.value !== normalized) {
          navHistory.clear();
          syncNavigationFlags();
        }

        let matchedRegistered = registeredWorkspaces.value.find(
          (item) => item.rootPath === normalized,
        );
        let matchedExternal = externalWorkspaces.value.find((item) => item.rootPath === normalized);

        if (host() && (!matchedRegistered || matchedRegistered.workspaceId !== host()?.workspaceId))
          return false;
        if (!matchedRegistered && !matchedExternal) {
          try {
            const inspected = await client.devEditor.inspectPath(normalized);
            const extRecord: ExternalWorkspaceRecord = {
              rootPath: inspected.rootPath,
              name: inspected.name,
              branch: inspected.branch,
              isGitRepository: inspected.isGitRepository,
              canWrite: inspected.canWrite,
              matchedProjectId: inspected.matchedProjectId,
              matchedWorkspaceId: inspected.matchedWorkspaceId,
            };
            externalWorkspaces.value = [
              extRecord,
              ...externalWorkspaces.value.filter((item) => item.rootPath !== inspected.rootPath),
            ];
            matchedExternal = extRecord;
            workspaceCanWrite.value = inspected.canWrite;
            matchedRegistered = registeredWorkspaces.value.find(
              (item) => item.rootPath === inspected.rootPath,
            );
          } catch (error) {
            notifyError(formatEditorError(error, `无法打开目录 ${normalized}`));
            return false;
          }
        } else if (matchedExternal) {
          workspaceCanWrite.value = matchedExternal.canWrite;
        }

        const effectiveRoot =
          matchedRegistered?.rootPath ?? matchedExternal?.rootPath ?? normalized;
        const switchingRoot = currentRootPath.value !== effectiveRoot;
        currentRootPath.value = effectiveRoot;
        currentBranch.value = matchedRegistered?.branch ?? matchedExternal?.branch ?? null;
        if (!host()) {
          lastRootPath.value = effectiveRoot;
          void writeStoredString(client, STORAGE_KEYS.lastRootPath, effectiveRoot);
          const existingSaved = savedWorkspaces.value.find(
            (item) => item.rootPath === effectiveRoot,
          );
          const displayName =
            matchedRegistered?.projectName ??
            matchedExternal?.name ??
            existingSaved?.name ??
            effectiveRoot.split("/").filter(Boolean).pop() ??
            effectiveRoot;
          const nextRecord: SavedWorkspaceRecord = {
            rootPath: effectiveRoot,
            name: displayName,
            pinned: existingSaved?.pinned ?? false,
            lastOpenedAt: new Date().toISOString(),
            branch: currentBranch.value,
            isGitRepository: matchedExternal?.isGitRepository ?? Boolean(currentBranch.value),
          };
          savedWorkspaces.value = [
            nextRecord,
            ...savedWorkspaces.value.filter((item) => item.rootPath !== effectiveRoot),
          ].slice(0, 50);
          void writeSavedWorkspaces(client, savedWorkspaces.value);
        }

        if (switchingRoot) {
          quickOpenScanToken += 1;
          treeMap.value = {};
          discoveredFiles.value = {};
          selectedTreePath.value = "";
          selectedTreeKind.value = "directory";
          searchResult.value = null;
          collapsedSearchFiles.value = {};
          const existingTabsForRoot = tabs.value.filter((tab) => tab.rootPath === effectiveRoot);
          activeTabKey.value = existingTabsForRoot[0]?.key ?? null;
          await loadTreeDirectory("", { expand: true });
        }
        return true;
      },
      t("正在加载工作区…", "Loading workspace…"),
    );
  }

  function openWorkspaceManager(startup = false): void {
    if (host()) return;
    workspaceManagerStartup.value = startup;
    workspaceManagerOpen.value = true;
  }

  function closeWorkspaceManager(): void {
    if (workspaceManagerBusy.value) return;
    workspaceManagerOpen.value = false;
    workspaceManagerStartup.value = false;
  }

  async function selectManagedWorkspace(rootPath: string): Promise<void> {
    if (host() || workspaceManagerBusy.value) return;
    workspaceManagerBusy.value = true;
    try {
      const ok = await activateWorkspace(rootPath);
      if (ok) {
        workspaceManagerOpen.value = false;
        workspaceManagerStartup.value = false;
      }
    } finally {
      workspaceManagerBusy.value = false;
    }
  }

  function toggleWorkspacePin(rootPath: string): void {
    if (host()) return;
    const normalized = normalizeRootPath(rootPath);
    if (!normalized) return;
    const existing = savedWorkspaces.value.find((item) => item.rootPath === normalized);
    const matched = managedWorkspaces.value.find((item) => item.rootPath === normalized);
    const nextRecord: SavedWorkspaceRecord = {
      rootPath: normalized,
      name:
        existing?.name ??
        matched?.name ??
        normalized.split("/").filter(Boolean).pop() ??
        normalized,
      pinned: !(existing?.pinned ?? false),
      lastOpenedAt: existing?.lastOpenedAt ?? new Date(0).toISOString(),
      branch: matched?.branch ?? existing?.branch ?? null,
      isGitRepository: existing?.isGitRepository ?? Boolean(matched?.branch),
    };
    savedWorkspaces.value = [
      nextRecord,
      ...savedWorkspaces.value.filter((item) => item.rootPath !== normalized),
    ].slice(0, 50);
    void writeSavedWorkspaces(client, savedWorkspaces.value);
  }

  function removeSavedWorkspace(rootPath: string): void {
    if (host()) return;
    const normalized = normalizeRootPath(rootPath);
    const matchedReg = registeredWorkspaces.value.find((item) => item.rootPath === normalized);
    savedWorkspaces.value = savedWorkspaces.value.filter((item) => item.rootPath !== normalized);
    externalWorkspaces.value = externalWorkspaces.value.filter(
      (item) => item.rootPath !== normalized,
    );
    registeredWorkspaces.value = registeredWorkspaces.value.filter(
      (item) => item.rootPath !== normalized,
    );
    void writeSavedWorkspaces(client, savedWorkspaces.value);

    const extClient = client as unknown as {
      deleteSharedWorkspace?: (idOrPath: string) => Promise<unknown>;
    };
    const deleteTarget = matchedReg?.workspaceId || normalized;
    if (deleteTarget && typeof extClient.deleteSharedWorkspace === "function") {
      void extClient
        .deleteSharedWorkspace(deleteTarget)
        .then(() => {
          notifySuccess(`已从工作空间列表移除 ${normalized}`);
        })
        .catch(() => {
          // 忽略未登记目录的注销错误
        });
    }

    if (currentRootPath.value === normalized) {
      const next = workspaceOptions.value[0]?.rootPath ?? "";
      if (next) {
        void activateWorkspace(next);
      } else {
        currentRootPath.value = "";
        currentBranch.value = null;
        treeMap.value = {};
        activeTabKey.value = null;
      }
    }
  }

  function addDirectoryFromManager(): void {
    workspaceManagerOpen.value = false;
    workspaceManagerStartup.value = false;
    openInspectDirectoryModal();
  }

  function openUploadFilesModal(targetDir?: string): void {
    if (!canWrite.value || !currentRootPath.value) return;
    uploadTargetDir.value = (targetDir ?? "").trim();
    uploadModalOpen.value = true;
  }

  function closeUploadFilesModal(): void {
    uploadModalOpen.value = false;
  }

  async function completeUploadFiles(message: string, targetDir: string): Promise<void> {
    uploadModalOpen.value = false;
    notifySuccess(message);
    if (targetDir) {
      await ensureAncestorsExpanded(targetDir);
      await loadTreeDirectory(targetDir, { expand: true, silent: true });
    }
    await refreshTree(true);
    saved();
  }

  function openInspectDirectoryModal(): void {
    if (host()) return;
    const initial = currentRootPath.value || workspaceOptions.value[0]?.rootPath || "/home";
    openDirInitial.value = initial;
    openDirDraft.value = initial;
    openDirModalOpen.value = true;
  }

  function resetInspectDirectoryModal(): void {
    openDirDraft.value = openDirInitial.value;
  }

  function closeInspectDirectoryModal(): void {
    if (openDirBusy.value) return;
    openDirModalOpen.value = false;
  }

  async function confirmInspectDirectoryModal(): Promise<void> {
    if (host()) return;
    if (openDirBusy.value) return;
    const validationError = validateInspectRootInput(openDirDraft.value);
    if (validationError) {
      notifyError(validationError);
      return;
    }

    openDirBusy.value = true;
    try {
      const inspected = await client.devEditor.inspectPath(openDirDraft.value.trim());
      const extRecord: ExternalWorkspaceRecord = {
        rootPath: inspected.rootPath,
        name: inspected.name,
        branch: inspected.branch,
        isGitRepository: inspected.isGitRepository,
        canWrite: inspected.canWrite,
        matchedProjectId: inspected.matchedProjectId,
        matchedWorkspaceId: inspected.matchedWorkspaceId,
      };
      externalWorkspaces.value = [
        extRecord,
        ...externalWorkspaces.value.filter((item) => item.rootPath !== inspected.rootPath),
      ];
      workspaceCanWrite.value = inspected.canWrite;
      openDirModalOpen.value = false;
      await activateWorkspace(inspected.rootPath);
      notifySuccess(`已切换至工作区目录 ${inspected.rootPath}`);
    } catch (error) {
      void feedback.notifyError(
        error,
        t("校验并打开宿主机目录失败", "Could not open the host directory"),
      );
    } finally {
      openDirBusy.value = false;
    }
  }

  function emitEditorReveal(line?: number, column?: number, matchLength?: number): void {
    const target = toMonacoRevealTarget({ line, column, matchLength });
    pendingReveal.value = {
      lineNumber: target.lineNumber,
      column: target.column,
      matchLength,
      revision: ++revealRevision,
    };
  }

  async function openFileTab(
    relativePath: string,
    reveal?: { line?: number; column?: number; matchLength?: number; valid?: () => boolean },
  ): Promise<void> {
    const rootPath = currentRootPath.value;
    if (!rootPath || !canRead.value) return;

    const ticket = ++navigation;
    const generation = permissionGeneration;
    const valid = () =>
      ticket === navigation &&
      generation === permissionGeneration &&
      canRead.value &&
      currentRootPath.value === rootPath &&
      (!reveal?.valid || reveal.valid());
    // Monaco 0.52 的光标高亮使用 50ms 延迟。快速跳转应等当前光标事件结束，避免销毁尚在处理的模型。
    const remaining = cursorSettlesAt - performance.now();
    if (remaining > 0) await new Promise((resolve) => setTimeout(resolve, remaining));
    if (!valid()) return;
    const normalizedRel = normalizeRelativeEntryPath(relativePath);
    if (!normalizedRel.ok) {
      notifyError(normalizedRel.error ?? "文件相对路径无效");
      return;
    }

    const validPath = normalizedRel.value;
    selectedTreePath.value = validPath;
    selectedTreeKind.value = "file";

    const beforeLocation = activeNavigationLocation();
    if (beforeLocation) {
      navHistory.syncCurrent(beforeLocation);
    }

    const key = makeTabKey(rootPath, validPath);
    const existing = tabs.value.find((tab) => tab.key === key);
    if (existing) {
      activeTabKey.value = key;
      if (reveal && (reveal.line !== undefined || reveal.column !== undefined)) {
        emitEditorReveal(reveal.line, reveal.column, reveal.matchLength);
      }
      navHistory.record(
        {
          rootPath,
          relativePath: validPath,
          lineNumber: reveal?.line ?? existing.cursor.lineNumber,
          column: reveal?.column ?? existing.cursor.column,
        },
        { explicit: true },
      );
      syncNavigationFlags();
      void ensureAncestorsExpanded(validPath);
      return;
    }

    openingFilePath.value = validPath;
    try {
      const file = await client.devEditor.readFile(rootPath, validPath);
      if (!valid()) return;
      if (
        !canRead.value ||
        currentRootPath.value !== rootPath ||
        file.rootPath !== rootPath ||
        file.relativePath !== validPath
      )
        return;
      const alreadyOpened = tabs.value.find(
        (tab) => tab.key === makeTabKey(file.rootPath, file.relativePath),
      );
      let targetTab: EditorTabItem;
      if (alreadyOpened) {
        activeTabKey.value = alreadyOpened.key;
        targetTab = alreadyOpened;
      } else {
        const created = createTabFromFile(file);
        tabs.value = [...tabs.value, created];
        activeTabKey.value = created.key;
        targetTab = created;
      }
      if (reveal && (reveal.line !== undefined || reveal.column !== undefined)) {
        emitEditorReveal(reveal.line, reveal.column, reveal.matchLength);
      }
      navHistory.record(
        {
          rootPath: targetTab.rootPath,
          relativePath: targetTab.relativePath,
          lineNumber: reveal?.line ?? targetTab.cursor.lineNumber,
          column: reveal?.column ?? targetTab.cursor.column,
        },
        { explicit: true },
      );
      syncNavigationFlags();
      void ensureAncestorsExpanded(file.relativePath);
    } catch (error) {
      notifyError(formatEditorError(error, `读取文件 ${validPath} 失败`));
    } finally {
      if (openingFilePath.value === validPath) {
        openingFilePath.value = null;
      }
    }
  }

  async function activateTab(tabKey: string): Promise<void> {
    const ticket = ++navigation;
    const remaining = cursorSettlesAt - performance.now();
    if (remaining > 0) await new Promise((resolve) => setTimeout(resolve, remaining));
    if (ticket !== navigation || !canRead.value) return;
    if (visibleTabs.value.some((tab) => tab.key === tabKey)) {
      const beforeLocation = activeNavigationLocation();
      if (beforeLocation) {
        navHistory.syncCurrent(beforeLocation);
      }
      activeTabKey.value = tabKey;
      const tab = tabs.value.find((item) => item.key === tabKey);
      if (tab) {
        selectedTreePath.value = tab.relativePath;
        selectedTreeKind.value = "file";
        navHistory.record(
          {
            rootPath: tab.rootPath,
            relativePath: tab.relativePath,
            lineNumber: tab.cursor.lineNumber,
            column: tab.cursor.column,
          },
          { explicit: true },
        );
        syncNavigationFlags();
      }
    }
  }

  function hasBlockingNavigationModal(): boolean {
    return Boolean(
      workspaceManagerOpen.value ||
      openDirModalOpen.value ||
      entryModalOpen.value ||
      confirming.value ||
      uploadModalOpen.value,
    );
  }

  async function navigateHistory(direction: "back" | "forward"): Promise<boolean> {
    if (!canRead.value) return false;
    if (quickOpenVisible.value) {
      if (direction === "back") {
        quickOpenVisible.value = false;
        return true;
      }
      return false;
    }
    if (hasBlockingNavigationModal()) return false;
    const moved = await navHistory.step(
      direction,
      async (target) => {
        if (!currentRootPath.value || target.rootPath !== currentRootPath.value) return false;
        await openFileTab(target.relativePath, {
          line: target.lineNumber,
          column: target.column,
        });
        return activeTab.value?.relativePath === target.relativePath;
      },
      activeNavigationLocation(),
    );
    syncNavigationFlags();
    return moved;
  }

  function onEditorContentChange(tabKey: string, nextContent: string): void {
    cursorSettlesAt = performance.now() + 64;
    const idx = tabs.value.findIndex((tab) => tab.key === tabKey);
    if (idx === -1) return;
    const current = tabs.value[idx]!;
    if (!canEditTab(current)) return;
    if (current.content === nextContent) return;
    const copy = tabs.value.slice();
    copy[idx] = updateTabContent(current, nextContent);
    tabs.value = copy;
  }

  function onEditorCursorChange(tabKey: string, position: EditorCursorPosition): void {
    cursorSettlesAt = performance.now() + 64;
    const idx = tabs.value.findIndex((tab) => tab.key === tabKey);
    if (idx === -1) return;
    const current = tabs.value[idx]!;
    if (
      current.cursor.lineNumber === position.lineNumber &&
      current.cursor.column === position.column
    ) {
      return;
    }
    const copy = tabs.value.slice();
    copy[idx] = { ...current, cursor: position };
    tabs.value = copy;
    if (tabKey === activeTabKey.value) {
      navHistory.record(
        {
          rootPath: current.rootPath,
          relativePath: current.relativePath,
          lineNumber: position.lineNumber,
          column: position.column,
        },
        { explicit: false },
      );
      syncNavigationFlags();
    }
  }

  function toggleActiveTabLineEnding(): void {
    const tab = activeTab.value;
    if (!tab || !canEditTab(tab)) return;
    const idx = tabs.value.findIndex((item) => item.key === tab.key);
    if (idx === -1) return;
    const nextEnding = tab.lineEnding === "lf" ? "crlf" : "lf";
    const copy = tabs.value.slice();
    copy[idx] = updateTabLineEnding(tab, nextEnding);
    tabs.value = copy;
  }

  function patchTab(tabKey: string, updater: (tab: EditorTabItem) => EditorTabItem): void {
    const idx = tabs.value.findIndex((tab) => tab.key === tabKey);
    if (idx === -1) return;
    const copy = tabs.value.slice();
    copy[idx] = updater(copy[idx]!);
    tabs.value = copy;
  }

  async function saveTab(
    tabKey: string,
    options?: { forceOverwrite?: boolean; silentSuccess?: boolean },
  ): Promise<boolean> {
    const tab = tabs.value.find((item) => item.key === tabKey);
    if (!tab || tab.saving || !canEditTab(tab)) return false;
    if (!tab.dirty && !options?.forceOverwrite && !tab.conflict) return true;

    const contentToSave = tab.content;
    const lineEndingToSave = tab.lineEnding;
    const expectedEtag = options?.forceOverwrite ? null : tab.etag || null;

    patchTab(tabKey, (current) => ({ ...current, saving: true }));
    try {
      const result = await client.devEditor.writeFile({
        rootPath: tab.rootPath,
        relativePath: tab.relativePath,
        content: contentToSave,
        expectedEtag,
        lineEnding: lineEndingToSave,
      });
      patchTab(tabKey, (current) => {
        const applied = applyWriteSuccess(current, contentToSave, lineEndingToSave, result);
        if (current.content !== contentToSave) {
          return updateTabContent(applied, current.content);
        }
        return applied;
      });
      const parentDir = parentDirectoryOf(tab.relativePath);
      if (tab.rootPath === currentRootPath.value) {
        void loadTreeDirectory(parentDir, { expand: true, silent: true });
      }
      saved();
      if (!options?.silentSuccess) {
        notifySuccess(`已保存 ${tab.relativePath}`);
      }
      return true;
    } catch (error) {
      if (isEditorConflictError(error)) {
        const message = formatEditorError(
          error,
          "检测到磁盘文件已被外部修改（409 ETag 冲突），请对比差异、重新加载或强制覆盖",
        );
        patchTab(tabKey, (current) => applyConflictDetected(current, message));
        notifyError(`${tab.name}: ${message}`);
        return false;
      }
      if (isEditorForbiddenError(error)) {
        await refreshPermissions();
      }
      patchTab(tabKey, (current) => ({ ...current, saving: false }));
      notifyError(formatEditorError(error, `保存 ${tab.relativePath} 失败`));
      return false;
    }
  }

  async function saveActiveTab(): Promise<void> {
    if (!activeTab.value) return;
    await saveTab(activeTab.value.key);
  }

  async function saveAllDirtyTabs(): Promise<void> {
    const targets = editableDirtyTabs.value.slice();
    if (targets.length === 0) return;
    let savedCount = 0;
    for (const tab of targets) {
      const ok = await saveTab(tab.key, { silentSuccess: true });
      if (ok) savedCount += 1;
    }
    if (savedCount > 0) {
      notifySuccess(`已全部保存 ${savedCount} 个文件`);
    }
  }

  async function compareConflictWithDisk(tabKey: string): Promise<void> {
    const tab = tabs.value.find((item) => item.key === tabKey);
    if (!tab) return;
    patchTab(tabKey, (current) => ({ ...current, diffLoading: true }));
    try {
      const latestDisk = await client.devEditor.readFile(tab.rootPath, tab.relativePath);
      patchTab(tabKey, (current) => ({
        ...current,
        diffLoading: false,
        viewMode: "diff",
        diffSource: "conflict",
        conflict: {
          message:
            current.conflict?.message ??
            "磁盘文件已被外部修改，左侧为磁盘最新内容，右侧为当前未保存编辑内容",
          detectedAt: current.conflict?.detectedAt ?? new Date().toISOString(),
          diskContent: latestDisk.content,
          diskEtag: latestDisk.etag,
        },
      }));
    } catch (error) {
      patchTab(tabKey, (current) => ({ ...current, diffLoading: false }));
      notifyError(formatEditorError(error, "读取磁盘最新内容用于冲突对比失败"));
    }
  }

  async function reloadTabFromDisk(tabKey: string): Promise<void> {
    const tab = tabs.value.find((item) => item.key === tabKey);
    if (!tab) return;
    patchTab(tabKey, (current) => ({ ...current, saving: true }));
    try {
      const latestDisk = await client.devEditor.readFile(tab.rootPath, tab.relativePath);
      patchTab(tabKey, (current) => applyDiskReload(current, latestDisk));
      notifySuccess(`已重新加载磁盘最新版本：${tab.relativePath}`);
    } catch (error) {
      patchTab(tabKey, (current) => ({ ...current, saving: false }));
      notifyError(formatEditorError(error, "重新加载磁盘版本失败"));
    }
  }

  async function forceOverwriteConflictTab(tabKey: string): Promise<void> {
    await saveTab(tabKey, { forceOverwrite: true });
  }

  async function toggleHeadDiff(): Promise<void> {
    const tab = activeTab.value;
    if (!tab || tab.isBinary || tab.isTooLarge || tab.diffLoading) return;

    if (tab.viewMode === "diff" && tab.diffSource === "head") {
      patchTab(tab.key, (current) => ({ ...current, viewMode: "code" }));
      return;
    }

    patchTab(tab.key, (current) => ({ ...current, diffLoading: true }));
    try {
      const diff = await client.devEditor.fileDiff(tab.rootPath, tab.relativePath);
      patchTab(tab.key, (current) => ({
        ...current,
        diffLoading: false,
        headDiff: diff,
        diffSource: "head",
        viewMode: "diff",
      }));
    } catch (error) {
      patchTab(tab.key, (current) => ({ ...current, diffLoading: false }));
      notifyError(formatEditorError(error, "读取 Git HEAD 差异对比失败"));
    }
  }

  function removeTabsImmediately(keysToClose: readonly string[]): void {
    if (keysToClose.length === 0) return;
    const closeSet = new Set(keysToClose);
    let nextActive = activeTabKey.value;
    let currentList = visibleTabs.value.slice();
    for (const key of keysToClose) {
      if (!closeSet.has(key)) continue;
      nextActive = selectNextActiveTabKey(currentList, key, nextActive);
      currentList = currentList.filter((item) => item.key !== key);
    }
    tabs.value = tabs.value.filter((item) => !closeSet.has(item.key));
    activeTabKey.value = nextActive;
  }

  async function requestCloseTabs(keysToClose: readonly string[]): Promise<void> {
    const targetTabs = tabs.value.filter((tab) => keysToClose.includes(tab.key));
    if (targetTabs.length === 0) return;
    const count = targetTabs.filter((tab) => tab.dirty).length;
    if (!count) {
      removeTabsImmediately(keysToClose);
      return;
    }
    const accepted = await confirmAction(
      t("放弃未保存更改", "Discard unsaved changes"),
      t(
        `关闭这 ${count} 个未保存的文件将丢失修改，是否继续？`,
        `Discard unsaved changes to ${count} file(s) and close them?`,
      ),
      t("放弃更改并关闭", "Discard and close"),
    );
    if (!accepted) return;
    if (targetTabs.some((tab) => !tabs.value.includes(tab))) {
      notifyError(t("文件已变化，请重新确认关闭", "Files changed. Review them before closing."));
      return;
    }
    removeTabsImmediately(keysToClose);
  }

  function requestCloseTab(tabKey: string): void {
    void requestCloseTabs([tabKey]);
  }

  function requestCloseOtherTabs(keepTabKey: string): void {
    const others = visibleTabs.value.filter((tab) => tab.key !== keepTabKey).map((tab) => tab.key);
    void requestCloseTabs(others);
  }

  function requestCloseSavedTabs(): void {
    const savedKeys = visibleTabs.value.filter((tab) => !tab.dirty).map((tab) => tab.key);
    removeTabsImmediately(savedKeys);
  }

  // Explorer Create / Rename / Delete Modals
  function resolveDefaultCreateParent(explicitDir?: string): string {
    if (explicitDir !== undefined) return explicitDir;
    if (!selectedTreePath.value) return "";
    if (selectedTreeKind.value === "directory") return selectedTreePath.value;
    return parentDirectoryOf(selectedTreePath.value);
  }

  function openCreateEntryModal(kind: "file" | "directory", parentDir?: string): void {
    if (!canWrite.value || !currentRootPath.value) return;
    const baseDir = resolveDefaultCreateParent(parentDir);
    const prefix = baseDir ? `${baseDir}/` : "";
    const initial: EntryModalDraft = {
      mode: kind === "file" ? "create-file" : "create-directory",
      targetPath: prefix,
      fromRelativePath: "",
    };
    entryModalInitial.value = { ...initial };
    entryModalDraft.value = { ...initial };
    entryModalOpen.value = true;
  }

  function openRenameEntryModal(entry: DesktopDevEditorTreeEntry): void {
    if (!canWrite.value || !currentRootPath.value) return;
    const initial: EntryModalDraft = {
      mode: "rename",
      targetPath: entry.relativePath,
      fromRelativePath: entry.relativePath,
    };
    entryModalInitial.value = { ...initial };
    entryModalDraft.value = { ...initial };
    entryModalOpen.value = true;
  }

  function resetEntryModal(): void {
    entryModalDraft.value = { ...entryModalInitial.value };
  }

  function closeEntryModal(): void {
    if (entryModalBusy.value) return;
    entryModalOpen.value = false;
  }

  async function confirmEntryModal(): Promise<void> {
    if (entryModalBusy.value || !currentRootPath.value || !canWrite.value) return;
    const parsedTarget = normalizeRelativeEntryPath(entryModalDraft.value.targetPath);
    if (!parsedTarget.ok) {
      notifyError(
        parsedTarget.error ??
          t("请输入合法的工作区相对路径", "Enter a valid workspace-relative path"),
      );
      return;
    }

    const rootPath = currentRootPath.value;
    const mode = entryModalDraft.value.mode;
    if (mode === "rename" && parsedTarget.value === entryModalDraft.value.fromRelativePath) {
      pushNotice("info", t("新路径与原路径相同，无需修改", "The new path is unchanged"));
      return;
    }

    entryModalBusy.value = true;
    try {
      if (mode === "create-file" || mode === "create-directory") {
        const kind = mode === "create-file" ? "file" : "directory";
        const created = await client.devEditor.createEntry({
          rootPath,
          relativePath: parsedTarget.value,
          kind,
          ...(kind === "file" ? { initialContent: "" } : {}),
        });
        entryModalOpen.value = false;
        const parentDir = parentDirectoryOf(created.relativePath);
        await ensureAncestorsExpanded(created.relativePath);
        await loadTreeDirectory(parentDir, { expand: true, silent: true });
        if (created.kind === "file") {
          await openFileTab(created.relativePath);
          notifySuccess(`已创建并打开文件 ${created.relativePath}`);
        } else {
          selectedTreePath.value = created.relativePath;
          selectedTreeKind.value = "directory";
          notifySuccess(`已创建文件夹 ${created.relativePath}`);
        }
      } else {
        const fromPath = entryModalDraft.value.fromRelativePath;
        const renamed = await client.devEditor.renameEntry({
          rootPath,
          fromRelativePath: fromPath,
          toRelativePath: parsedTarget.value,
        });
        entryModalOpen.value = false;

        const oldActiveTab = activeTab.value;
        tabs.value = remapTabsAfterRename(tabs.value, rootPath, fromPath, renamed.relativePath);
        if (oldActiveTab && oldActiveTab.rootPath === rootPath) {
          if (oldActiveTab.relativePath === fromPath) {
            activeTabKey.value = makeTabKey(rootPath, renamed.relativePath);
          } else if (oldActiveTab.relativePath.startsWith(`${fromPath}/`)) {
            const suffix = oldActiveTab.relativePath.slice(fromPath.length + 1);
            activeTabKey.value = makeTabKey(rootPath, `${renamed.relativePath}/${suffix}`);
          }
        }
        discoveredFiles.value = {};
        await refreshTree(true);
        await ensureAncestorsExpanded(renamed.relativePath);
        notifySuccess(`已重命名为 ${renamed.relativePath}`);
      }
    } catch (error) {
      void feedback.notifyError(
        error,
        t("执行文件条目变更失败", "Could not update the file or folder"),
      );
    } finally {
      entryModalBusy.value = false;
    }
  }

  async function openDeleteEntryModal(target: DesktopDevEditorTreeEntry): Promise<void> {
    const rootPath = currentRootPath.value;
    if (!canWrite.value || !rootPath || deleteBusy.value) return;
    const kind =
      target.kind === "directory"
        ? t("文件夹及其全部内容", "folder and all its contents")
        : t("文件", "file");
    const confirmed = await confirmAction(
      t("确认删除", "Confirm deletion"),
      t(
        `永久删除${kind}「${target.relativePath}」？此操作不可撤销。`,
        `Permanently delete the ${kind} “${target.relativePath}”? This cannot be undone.`,
      ),
      t("确认删除", "Delete"),
    );
    if (!confirmed || !canWrite.value) return;
    deleteBusy.value = true;
    try {
      await client.devEditor.deleteEntry({
        rootPath,
        relativePath: target.relativePath,
      });

      const folderPrefix = `${target.relativePath}/`;
      const affectedKeys = tabs.value
        .filter(
          (tab) =>
            tab.rootPath === rootPath &&
            (tab.relativePath === target.relativePath || tab.relativePath.startsWith(folderPrefix)),
        )
        .map((tab) => tab.key);
      removeTabsImmediately(affectedKeys);

      const nextTree = { ...treeMap.value };
      for (const key of Object.keys(nextTree)) {
        if (key === target.relativePath || key.startsWith(folderPrefix)) {
          delete nextTree[key];
        }
      }
      treeMap.value = nextTree;
      discoveredFiles.value = {};

      const parentDir = parentDirectoryOf(target.relativePath);
      await loadTreeDirectory(parentDir, { expand: true, silent: true });
      notifySuccess(`已删除 ${target.relativePath}`);
    } catch (error) {
      notifyError(formatEditorError(error, `删除 ${target.relativePath} 失败`));
    } finally {
      deleteBusy.value = false;
    }
  }

  // Global Search & Replace
  async function runGlobalSearch(): Promise<void> {
    const rootPath = currentRootPath.value;
    const query = searchForm.value.query;
    if (!rootPath || !canRead.value) return;
    if (!query.trim()) {
      searchResult.value = null;
      return;
    }

    searchLoading.value = true;
    try {
      const includePattern = searchForm.value.includePattern.trim();
      const excludePattern = searchForm.value.excludePattern.trim();
      const res = await client.devEditor.search({
        rootPath,
        query,
        isRegex: searchForm.value.isRegex,
        caseSensitive: searchForm.value.caseSensitive,
        wholeWord: searchForm.value.wholeWord,
        includePattern: includePattern || null,
        excludePattern: excludePattern || null,
        maxResults: 500,
      });
      if (currentRootPath.value !== rootPath) return;
      searchResult.value = res;
      collapsedSearchFiles.value = {};
    } catch (error) {
      notifyError(formatEditorError(error, "执行工作区全局搜索失败"));
    } finally {
      searchLoading.value = false;
    }
  }

  function toggleSearchFileCollapse(relativePath: string): void {
    collapsedSearchFiles.value = {
      ...collapsedSearchFiles.value,
      [relativePath]: !collapsedSearchFiles.value[relativePath],
    };
  }

  function requestReplaceAll(): void {
    if (!canWrite.value || !searchResult.value || searchResult.value.totalMatches === 0) return;
    void confirmReplace({
      scope: "all",
      relativePath: null,
      matchCount: searchResult.value.totalMatches,
      fileCount: searchResult.value.filesMatched,
    });
  }

  function requestReplaceInFile(fileMatch: DesktopDevEditorSearchFileMatch): void {
    if (!canWrite.value || fileMatch.matches.length === 0) return;
    void confirmReplace({
      scope: "file",
      relativePath: fileMatch.relativePath,
      matchCount: fileMatch.matches.length,
      fileCount: 1,
    });
  }

  async function confirmReplace(target: ReplaceConfirmTarget): Promise<void> {
    const rootPath = currentRootPath.value;
    if (!rootPath || !canWrite.value || replaceBusy.value) return;
    const form = { ...searchForm.value };
    const { query, replacement } = form;
    if (!query) return;
    const scope =
      target.relativePath ?? t(`${target.fileCount} 个文件`, `${target.fileCount} files`);
    const accepted = await confirmAction(
      t("确认执行批量替换", "Confirm replacement"),
      t(
        `在 ${scope} 中将「${query}」替换为「${replacement}」，预计 ${target.matchCount} 处。是否继续？`,
        `Replace “${query}” with “${replacement}” in ${scope} (about ${target.matchCount} matches)?`,
      ),
      t("确认替换", "Replace"),
    );
    if (!accepted || !canWrite.value) return;
    if (JSON.stringify(form) !== JSON.stringify(searchForm.value)) {
      notifyError(
        t("替换条件已变化，请重新确认", "Replacement options changed. Review and confirm again."),
      );
      return;
    }
    replaceBusy.value = true;
    try {
      const includePattern = searchForm.value.includePattern.trim();
      const excludePattern = searchForm.value.excludePattern.trim();
      const res = await client.devEditor.replace({
        rootPath,
        query,
        replacement: searchForm.value.replacement,
        isRegex: searchForm.value.isRegex,
        caseSensitive: searchForm.value.caseSensitive,
        wholeWord: searchForm.value.wholeWord,
        includePattern: includePattern || null,
        excludePattern: excludePattern || null,
        relativePaths:
          target.scope === "file" && target.relativePath ? [target.relativePath] : null,
      });

      for (const modifiedRelPath of res.modifiedPaths) {
        const openKey = makeTabKey(rootPath, modifiedRelPath);
        const openTab = tabs.value.find((item) => item.key === openKey);
        if (!openTab) continue;
        if (!openTab.dirty) {
          const fresh = await client.devEditor
            .readFile(rootPath, modifiedRelPath)
            .catch(() => null);
          if (fresh) {
            patchTab(openKey, (current) => applyDiskReload(current, fresh));
          }
        } else {
          patchTab(openKey, (current) =>
            applyConflictDetected(
              current,
              "该文件已被全局替换更新磁盘内容，而当前标签仍有未保存编辑",
            ),
          );
        }
      }

      notifySuccess(
        `已完成替换：共修改 ${res.filesModified} 个文件、${res.replacementsCount} 处匹配`,
      );
      await Promise.all([runGlobalSearch(), refreshTree(true)]);
    } catch (error) {
      notifyError(formatEditorError(error, "执行批量替换失败"));
    } finally {
      replaceBusy.value = false;
    }
  }

  // Quick Open (Ctrl+P)
  async function scanWorkspaceForQuickOpen(): Promise<void> {
    const rootPath = currentRootPath.value;
    if (!rootPath || !canRead.value) return;
    const token = ++quickOpenScanToken;
    quickOpenScanning.value = true;
    try {
      const queue: string[] = [""];
      const visited = new Set<string>();
      while (
        queue.length > 0 &&
        visited.size < QUICK_OPEN_SCAN_LIMITS.maxDirectories &&
        Object.keys(discoveredFiles.value).length < QUICK_OPEN_SCAN_LIMITS.maxFiles
      ) {
        if (token !== quickOpenScanToken || currentRootPath.value !== rootPath) return;
        const dir = queue.shift()!;
        if (visited.has(dir)) continue;
        visited.add(dir);

        const cached = treeMap.value[dir];
        let entries: DesktopDevEditorTreeEntry[];
        if (cached?.loaded) {
          entries = cached.items;
          recordDiscoveredEntries(entries);
        } else {
          const result = await client.devEditor
            .tree({ rootPath, relativePath: dir, includeIgnored: false })
            .catch(() => null);
          if (!result || token !== quickOpenScanToken || currentRootPath.value !== rootPath) {
            continue;
          }
          entries = result.items;
          recordDiscoveredEntries(entries);
        }

        for (const entry of entries) {
          if (entry.kind === "directory" && !entry.isIgnored && entry.hasChildren) {
            queue.push(entry.relativePath);
          }
        }
      }
    } finally {
      if (token === quickOpenScanToken) {
        quickOpenScanning.value = false;
      }
    }
  }

  function openQuickOpenModal(): void {
    if (!currentRootPath.value || !canRead.value) return;
    quickOpenQuery.value = "";
    quickOpenVisible.value = true;
    void scanWorkspaceForQuickOpen();
  }

  function closeQuickOpenModal(): void {
    quickOpenVisible.value = false;
  }

  async function selectQuickOpenPath(rawInput: string): Promise<void> {
    const trimmed = rawInput.trim();
    if (!trimmed) return;
    const lineColMatch = /^(.+?):(\d+)(?::(\d+))?$/.exec(trimmed);
    const filePart = lineColMatch?.[1] ?? trimmed;
    const line = lineColMatch?.[2] ? Number(lineColMatch[2]) : undefined;
    const column = lineColMatch?.[3] ? Number(lineColMatch[3]) : undefined;
    quickOpenVisible.value = false;
    await openFileTab(filePart, line ? { line, column } : undefined);
  }

  // Cross-app outgoing intents
  async function launchTerminalInWorkspace(): Promise<void> {
    if (!currentRootPath.value) return;
    try {
      await openAppIntent(client, "host-terminal", {
        intent: "open-local-cwd",
        cwd: currentRootPath.value,
      });
    } catch (error) {
      notifyError(formatEditorError(error, "唤起宿主机终端应用失败"));
    }
  }

  async function launchAiWorkbench(): Promise<void> {
    if (!currentRootPath.value) return;
    try {
      await openAppIntent(client, "dev-workbench", {
        intent: "open-project-path",
        rootPath: currentRootPath.value,
      });
    } catch (error) {
      notifyError(formatEditorError(error, "唤起 MistyBerry Agent失败"));
    }
  }

  async function launchPortsPreview(): Promise<void> {
    try {
      const encoded = encodeAppIntent({ intent: "focus-port" });
      await client.window.open("host-ports", encoded);
    } catch (error) {
      notifyError(formatEditorError(error, "唤起端口预览应用失败"));
    }
  }

  // Incoming intent handler (startup context.params + runtime client.onWindowOpened)
  async function handleIncomingParams(params?: DesktopOpenParams | null): Promise<boolean> {
    if (typeof params?.mindWorkspace === "string") {
      try {
        if (!canRead.value || host()) return true;
        const list = await client.devEditor.workspaces();
        const entry = list.items.find((item) => item.workspaceId === params.mindWorkspace);
        if (!entry || !canRead.value) throw Error("workspace");
        registeredWorkspaces.value = list.items;
        workspaceCanWrite.value = list.canWrite;
        if (!(await activateWorkspace(entry.rootPath)) ||
          currentWorkspace.value?.workspaceId !== params.mindWorkspace || !canRead.value)
          throw Error("workspace");
        reviewRevision.value++;
      } catch {
        notifyError(t("无法打开已授权工作区", "The authorized workspace is unavailable."));
      }
      return true;
    }
    const target = resolveOpenWorkspaceIntent(params);
    if (!target) return false;

    const activated = await activateWorkspace(target.rootPath);
    if (!activated) return false;

    if (target.rejectedFilePathReason) {
      notifyError(target.rejectedFilePathReason);
      return true;
    }

    if (target.relativePath) {
      await openFileTab(target.relativePath, {
        line: target.line,
        column: target.column,
      });
    }
    return true;
  }

  let stopPermissionListener: (() => void) | undefined;
  let stopWindowOpenedListener: (() => void) | undefined;
  let stopNavigationListener: (() => void) | undefined;

  async function connectWorkspace() {
    const target = host();
    if (!target) return;
    const generation = ++permissionGeneration;
    canRead.value = false;
    bindingError.value = false;
    hasWritePermission.value = false;
    workspaceCanWrite.value = false;
    quickOpenScanToken++;
    quickOpenVisible.value = false;
    entryModalOpen.value = false;
    if (!target.active) return;
    ready.value = false;
    try {
      const list = await client.devEditor.workspaces();
      if (generation !== permissionGeneration) return;
      const entry = list.items.find(
        (item) => item.workspaceId === target.workspaceId && item.rootPath === target.rootPath,
      );
      if (!entry) throw new Error("当前项目未出现在可读编辑器工作区中，请刷新工作区和权限");
      registeredWorkspaces.value = [entry];
      workspaceCanWrite.value = list.canWrite;
      hasWritePermission.value = true;
      canRead.value = true;
      if (currentRootPath.value === entry.rootPath) await refreshTree();
      else if (!(await activateWorkspace(entry.rootPath))) throw new Error("未能绑定当前工作区");
    } catch (error) {
      if (generation !== permissionGeneration) return;
      canRead.value = false;
      bindingError.value = true;
      void feedback.notifyError(
        error,
        t("读取编辑器工作区失败", "Could not load the editor workspace"),
      );
    } finally {
      if (generation === permissionGeneration) ready.value = true;
    }
  }
  watch(
    () => host()?.active,
    () => void connectWorkspace(),
    { flush: "sync" },
  );
  watch(
    () => host()?.writable,
    (value) => {
      if (value && host()?.active && !workspaceCanWrite.value) void connectWorkspace();
    },
  );
  async function initialize(): Promise<void> {
    stopNavigationListener?.();
    stopNavigationListener = client.navigation?.onNavigate(({ direction }) => {
      if (host() && (!host()?.visible || !host()?.active)) return;
      void navigateHistory(direction);
    });
    if (host()) {
      await connectWorkspace();
      return;
    }
    stopPermissionListener = client.on("permissions-changed", () => {
      void refreshPermissions();
    });
    stopWindowOpenedListener = client.onWindowOpened((params) => {
      void handleIncomingParams(params);
    });

    try {
      await loading.withLoading(
        async () => {
          const context = await client.ready();
          theme?.initialize(context);
          extensions?.start(context);
          await refreshPermissions();
          ready.value = true;

          if (!canRead.value) return;
          const [storedRoot, storedWorkspaces] = await Promise.all([
            readStoredString(client, STORAGE_KEYS.lastRootPath),
            readSavedWorkspaces(client),
            refreshWorkspaces(),
          ]);
          lastRootPath.value = storedRoot ?? "";
          savedWorkspaces.value = storedWorkspaces;

          const handledIntent = await handleIncomingParams(context.params);
          if (!handledIntent) {
            openWorkspaceManager(true);
          }
        },
        t("正在初始化工作台…", "Initializing studio…"),
      );
    } catch (error) {
      notifyError(formatEditorError(error, "初始化 MistyBerry Code 宿主连接失败"));
    }
  }

  onBeforeUnmount(() => {
    quickOpenScanToken += 1;
    stopPermissionListener?.();
    stopWindowOpenedListener?.();
    stopNavigationListener?.();
    ++permissionGeneration;
    ++navigation;
    theme?.stop();
  });

  return {
    client,
    bindingError,
    connectWorkspace,
    feedback,
    loading,
    pushNotice,
    ready,
    canRead,
    canWrite,
    branchPermission,
    manageProject,
    terminalAllowed,
    hasWritePermission,
    showReadOnlyBadge,
    workspacesLoading,
    workspaceOptions,
    managedWorkspaces,
    lastRootPath,
    workspaceManagerOpen,
    workspaceManagerStartup,
    workspaceManagerBusy,
    uploadModalOpen,
    uploadTargetDir,
    currentRootPath,
    reviewRevision,
    currentWorkspace,
    currentBranch,
    showIgnored,
    treeLoadingRoot,
    flattenedTreeRows,
    selectedTreePath,
    selectedTreeKind,
    tabs,
    visibleTabs,
    activeTabKey,
    activeTab,
    activeTabEditable,
    tabDisambiguatedDirs,
    hasAnyDirty,
    editableDirtyTabs,
    hasSavedTabs,
    openingFilePath,
    pendingReveal,
    openDirModalOpen,
    openDirBusy,
    openDirDraft,
    entryModalOpen,
    entryModalBusy,
    entryModalDraft,
    searchForm,
    searchLoading,
    replaceBusy,
    searchResult,
    collapsedSearchFiles,
    quickOpenVisible,
    quickOpenQuery,
    quickOpenScanning,
    quickOpenCandidates,
    initialize,
    refreshWorkspaces,
    activateWorkspace,
    openWorkspaceManager,
    closeWorkspaceManager,
    selectManagedWorkspace,
    toggleWorkspacePin,
    removeSavedWorkspace,
    addDirectoryFromManager,
    openUploadFilesModal,
    closeUploadFilesModal,
    completeUploadFiles,
    refreshTree,
    toggleDirectoryEntry,
    openInspectDirectoryModal,
    resetInspectDirectoryModal,
    closeInspectDirectoryModal,
    confirmInspectDirectoryModal,
    openFileTab,
    activateTab,
    canNavigateBack,
    canNavigateForward,
    navigateHistory,
    onEditorContentChange,
    onEditorCursorChange,
    toggleActiveTabLineEnding,
    saveTab,
    saveActiveTab,
    saveAllDirtyTabs,
    compareConflictWithDisk,
    reloadTabFromDisk,
    forceOverwriteConflictTab,
    toggleHeadDiff,
    requestCloseTab,
    requestCloseOtherTabs,
    requestCloseSavedTabs,
    openCreateEntryModal,
    openRenameEntryModal,
    resetEntryModal,
    closeEntryModal,
    confirmEntryModal,
    openDeleteEntryModal,
    runGlobalSearch,
    toggleSearchFileCollapse,
    requestReplaceAll,
    requestReplaceInFile,
    openQuickOpenModal,
    closeQuickOpenModal,
    selectQuickOpenPath,
    launchTerminalInWorkspace,
    launchAiWorkbench,
    launchPortsPreview,
    handleIncomingParams,
  };
}

export type CodeStudioStore = ReturnType<typeof useCodeStudio>;
